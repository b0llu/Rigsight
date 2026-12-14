using System.Runtime.InteropServices;
using Rigsight.Core;

namespace Rigsight.Agent.Network;

/// <summary>What one process sent and received since the last <see cref="NetworkTrace.Take"/>, in bytes, by where it went.</summary>
internal sealed class NetCounts
{
    /// <summary>To and from the internet through a network card (Ethernet, Wi-Fi).</summary>
    public long Down, Up;
    /// <summary>To and from the internet through a virtual adapter (a VPN's tunnel, usually).</summary>
    public long TunnelDown, TunnelUp;
    /// <summary>To and from other devices on the local network (a NAS, another PC, the router).</summary>
    public long LanDown, LanUp;
    /// <summary>TCP sent again to the internet because it wasn't answered (issue #20, 9f), counted apart from <see cref="Up"/>.</summary>
    public long Resent;

    public long InternetDown => Down + TunnelDown;
    public long InternetUp => Up + TunnelUp;
    public bool IsEmpty => Down == 0 && Up == 0 && TunnelDown == 0 && TunnelUp == 0 && LanDown == 0 && LanUp == 0;
}

/// <summary>One process's traffic with one server: its address (an IPv4 one in <see cref="Lo"/>), port, and UDP or TCP.</summary>
internal readonly record struct FlowKey(int Pid, ulong Hi, ulong Lo, ushort Port, bool Udp);

/// <summary>One UDP packet with a server whose echoes are timed: when (UTC file time, 100 ns steps), which way, its size.</summary>
internal readonly record struct EchoPacket(FlowKey Server, long FileTime, bool Sent, int Size);

/// <summary>What went each way with one server since the last <see cref="NetworkTrace.TakeFlows"/>.</summary>
internal sealed class FlowCount
{
    public int SentPackets, ReceivedPackets;
    public long SentBytes, ReceivedBytes;
}

/// <summary>
/// Every byte each process sends and receives over TCP and UDP, from Windows' own kernel network events (the source
/// Resource Monitor reads), in a real-time trace session of our own. Needs admin rights; costs about 0.05% CPU at
/// 20,000 events a second (a 100 Mbps download). Events are added up by process as they come, on the trace's thread;
/// the sampler takes the totals once a second.
/// </summary>
internal sealed unsafe class NetworkTrace : IDisposable
{
    private static readonly Guid KernelNetwork = new("7DD42A49-5329-4832-8DFD-43D979153A88");
    private const ulong KeywordIpv4 = 0x10, KeywordIpv6 = 0x20;
    private const int PropertiesSize = 120 + 2 * 256; // EVENT_TRACE_PROPERTIES, then the session's name
    private const int LogFileSize = 448; // EVENT_TRACE_LOGFILEW (x64)

    private readonly string _name;
    private readonly Func<AddressBook> _addresses;
    private readonly EventCallback _callback; // kept alive while the trace runs
    private ulong _session, _trace;
    private Thread? _thread;
    private readonly Lock _gate = new();
    private Dictionary<int, NetCounts> _counts = [];
    private Dictionary<int, NetCounts> _spare = [];

    // Each process's servers (for the ping to the server a game or call uses): every UDP packet to or from the internet,
    // and TCP only for the processes asked for (an app picked with "Check its ping"); a download's TCP stays uncounted here.
    private Dictionary<FlowKey, FlowCount> _flows = [], _spareFlows = [];
    private volatile HashSet<int>? _tcpPids;

    /// <summary>The processes whose TCP servers are noted too (null: none).</summary>
    public void WatchTcp(HashSet<int>? pids) => _tcpPids = pids;

    // Each packet with the servers whose echoes are timed (a call's: see EchoTimer), keyed by server with Pid 0.
    private List<EchoPacket> _echoes = [], _spareEchoes = [];
    private volatile HashSet<FlowKey>? _echoServers;

    /// <summary>The UDP servers (Pid 0) whose every packet is kept for <see cref="TakeEchoes"/> (null: none).</summary>
    public void WatchEchoes(HashSet<FlowKey>? servers) => _echoServers = servers;

    /// <summary>The packets with the watched servers since the last call (taken on the sampler thread).</summary>
    public List<EchoPacket> TakeEchoes()
    {
        lock (_gate)
        {
            var taken = _echoes;
            _spareEchoes.Clear();
            _echoes = _spareEchoes;
            _spareEchoes = taken;
            return taken;
        }
    }

    /// <summary>Each process's traffic with each server since the last call (taken on the sampler thread).</summary>
    public Dictionary<FlowKey, FlowCount> TakeFlows()
    {
        lock (_gate)
        {
            var taken = _flows;
            _spareFlows.Clear();
            _flows = _spareFlows;
            _spareFlows = taken;
            return taken;
        }
    }
    private volatile bool _stopped;
    private long _events;

    /// <summary>Events delivered since the trace started, counted or not (see <see cref="TraceWatch"/>).</summary>
    public long Events => Interlocked.Read(ref _events);

    /// <summary>Windows ended the trace by itself (nobody stopped it): nothing more will come from this one.</summary>
    public volatile bool Ended;

    private NetworkTrace(string name, Func<AddressBook> addresses)
    {
        _name = name;
        _addresses = addresses;
        _callback = OnEvent;
    }

    /// <summary>The trace, started; null without admin rights, or when Windows refuses another session.</summary>
    public static NetworkTrace? Start(string name, Func<AddressBook> addresses)
    {
        var trace = new NetworkTrace(name, addresses);
        try
        {
            if (trace.Open()) return trace;
        }
        catch (Exception ex)
        {
            Log.Error("network", ex);
        }
        trace.Dispose();
        return null;
    }

    private bool Open()
    {
        IntPtr props = Marshal.AllocHGlobal(PropertiesSize);
        try
        {
            // A session left behind by an agent that didn't stop cleanly is stopped first, or the name is taken.
            Control(props, 0, _name, EventTraceControlStop);
            InitProperties(props);
            int rc = StartTraceW(out _session, _name, props);
            if (rc != 0)
            {
                Log.Write("network", rc == 5 ? "No admin rights: app network use can't be read" : $"Couldn't start the network trace ({rc})");
                _session = 0;
                return false;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(props);
        }

        var provider = KernelNetwork;
        int enabled = EnableTraceEx2(_session, &provider, 1 /* enable */, 4 /* information */, KeywordIpv4 | KeywordIpv6, 0, 0, IntPtr.Zero);
        if (enabled != 0)
        {
            Log.Write("network", $"Couldn't read Windows' network events ({enabled})");
            return false;
        }

        IntPtr logFile = Marshal.AllocHGlobal(LogFileSize);
        IntPtr loggerName = Marshal.StringToHGlobalUni(_name);
        try
        {
            new Span<byte>((void*)logFile, LogFileSize).Clear();
            byte* l = (byte*)logFile;
            *(IntPtr*)(l + 8) = loggerName;                                   // LoggerName
            *(uint*)(l + 28) = ProcessTraceModeRealTime | ProcessTraceModeEventRecord;
            *(IntPtr*)(l + 424) = Marshal.GetFunctionPointerForDelegate(_callback); // EventRecordCallback
            _trace = OpenTraceW(logFile);
            if (_trace == InvalidTrace)
            {
                _trace = 0;
                Log.Write("network", $"Couldn't open the network trace ({Marshal.GetLastPInvokeError()})");
                return false;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(logFile);
            Marshal.FreeHGlobal(loggerName);
        }

        ulong handle = _trace;
        _thread = new Thread(() =>
        {
            ulong h = handle;
            int rc = ProcessTrace(&h, 1, IntPtr.Zero, IntPtr.Zero);
            if (_stopped) return;
            Log.Write("network", $"The network trace stopped ({rc})");
            Ended = true;
        }) { IsBackground = true, Name = "Network trace" };
        _thread.Start();
        Log.Write("network", "Reading app network use");
        return true;
    }

    private void InitProperties(IntPtr props)
    {
        new Span<byte>((void*)props, PropertiesSize).Clear();
        byte* b = (byte*)props;
        *(uint*)(b + 0) = PropertiesSize;   // Wnode.BufferSize
        *(uint*)(b + 40) = 1;               // Wnode.ClientContext: the precise clock
        *(uint*)(b + 44) = 0x20000;         // Wnode.Flags: WNODE_FLAG_TRACED_GUID
        *(uint*)(b + 48) = 64;              // BufferSize (KB)
        *(uint*)(b + 52) = 2;               // MinimumBuffers
        *(uint*)(b + 56) = 16;              // MaximumBuffers
        *(uint*)(b + 64) = 0x100;           // LogFileMode: EVENT_TRACE_REAL_TIME_MODE
        *(uint*)(b + 68) = 1;               // FlushTimer (seconds)
        *(uint*)(b + 116) = 120;            // LoggerNameOffset
    }

    /// <summary>
    /// What Windows says it dropped since the trace started (see <see cref="Drivers.DriverTrace.Lost"/>): events it had no
    /// buffer for, plus whole buffers the reader was too late for. Anything but 0 means some bytes went uncounted.
    /// </summary>
    public long Lost
    {
        get
        {
            if (_session == 0) return 0;
            IntPtr props = Marshal.AllocHGlobal(PropertiesSize);
            try
            {
                InitProperties(props);
                if (ControlTraceW(_session, null, props, 0 /* query */) != 0) return 0;
                byte* b = (byte*)props;
                return *(uint*)(b + 88) + (long)*(uint*)(b + 100); // EventsLost + RealTimeBuffersLost
            }
            finally
            {
                Marshal.FreeHGlobal(props);
            }
        }
    }

    private void Control(IntPtr props, ulong session, string? name, uint code)
    {
        InitProperties(props);
        ControlTraceW(session, name, props, code);
    }

    /// <summary>The start of every test copy's trace name (a test copy adds its own suffix: "Rigsight Network.1A2B…").</summary>
    private const string TestPrefix = "Rigsight Network.";

    /// <summary>
    /// Stops the traces test copies of Rigsight left running (every "Rigsight Network.…" but <paramref name="own"/>): a
    /// test agent that was killed leaves its session behind with nobody reading it. Returns the names stopped.
    /// </summary>
    public static List<string> StopOthers(string own) => Sessions(own, stop: true);

    /// <summary>The same for another trace of ours whose test copies' names start with <paramref name="prefix"/> (the disk trace's).</summary>
    internal static List<string> StopOthers(string own, string prefix) => Sessions(own, stop: true, prefix);

    /// <summary>
    /// The names of every trace session running on the PC, for the log when app network use stays silent: another
    /// program's session can leave Windows' network events with nobody else getting them (issue #13: they stopped
    /// minutes after a network tool was installed and removed, until a restart), and only its name says which.
    /// </summary>
    public static List<string> Running() => Sessions(null, stop: false);

    private static List<string> Sessions(string? own, bool stop, string prefix = TestPrefix)
    {
        const int max = 64, nameBytes = 512, fileBytes = 2048, size = 120 + nameBytes + fileBytes;
        var stopped = new List<string>();
        IntPtr block = Marshal.AllocHGlobal(max * size), array = Marshal.AllocHGlobal(max * IntPtr.Size), props = Marshal.AllocHGlobal(PropertiesSize);
        try
        {
            new Span<byte>((void*)block, max * size).Clear();
            for (int i = 0; i < max; i++)
            {
                byte* b = (byte*)block + i * size;
                *(uint*)(b + 0) = size;                  // Wnode.BufferSize
                *(uint*)(b + 112) = 120 + nameBytes;     // LogFileNameOffset
                *(uint*)(b + 116) = 120;                 // LoggerNameOffset
                ((IntPtr*)array)[i] = (IntPtr)b;
            }
            int rc = QueryAllTracesW(array, max, out uint count);
            if (rc != 0 && rc != 234 /* more sessions than asked for */) return stopped;
            for (int i = 0; i < Math.Min(count, max); i++)
            {
                string? name = Marshal.PtrToStringUni((IntPtr)((byte*)block + i * size + 120));
                if (!stop)
                {
                    if (!string.IsNullOrEmpty(name)) stopped.Add(name);
                    continue;
                }
                if (name is null || !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || name.Equals(own, StringComparison.OrdinalIgnoreCase)) continue;
                new Span<byte>((void*)props, PropertiesSize).Clear();
                *(uint*)props = PropertiesSize;
                *(uint*)((byte*)props + 116) = 120;
                if (ControlTraceW(0, name, props, EventTraceControlStop) == 0) stopped.Add(name);
            }
        }
        catch (Exception ex)
        {
            Log.Error("network", ex);
        }
        finally
        {
            Marshal.FreeHGlobal(block);
            Marshal.FreeHGlobal(array);
            Marshal.FreeHGlobal(props);
        }
        return stopped;
    }

    /// <summary>Each process's bytes since the last call (taken on the sampler thread).</summary>
    public Dictionary<int, NetCounts> Take()
    {
        lock (_gate)
        {
            var taken = _counts;
            _spare.Clear();
            _counts = _spare;
            _spare = taken;
            return taken;
        }
    }

    // ── The trace's thread ────────────────────────────────────────────────

    private void OnEvent(IntPtr record)
    {
        Interlocked.Increment(ref _events);
        byte* r = (byte*)record;
        ushort id = *(ushort*)(r + 40);              // EventHeader.EventDescriptor.Id
        ushort length = *(ushort*)(r + 86);          // UserDataLength
        byte* data = *(byte**)(r + 96);              // UserData
        // TCP sent / received (IPv4 10, 11; IPv6 26, 27) and UDP (42, 43; 58, 59). TCP sent again (14, 30) is kept apart
        // (issue #20); the others (connects, TCP "copy" events that repeat a receive) aren't counted.
        if (id is 14 or 30)
        {
            if (length < (id == 30 ? 40 : 16)) return;
            int rpid = *(int*)data;
            long rsize = *(uint*)(data + 4);
            var rwhere = id == 30 ? _addresses().Classify6(data + 8, data + 24) : _addresses().Classify4(*(uint*)(data + 8), *(uint*)(data + 12));
            if (rwhere is not (Route.Internet or Route.Tunnel) || rsize <= 0) return;
            lock (_gate)
            {
                if (!_counts.TryGetValue(rpid, out var rc)) _counts[rpid] = rc = new NetCounts();
                rc.Resent += rsize;
            }
            return;
        }
        bool send, v6;
        switch (id)
        {
            case 10 or 42: send = true; v6 = false; break;
            case 11 or 43: send = false; v6 = false; break;
            case 26 or 58: send = true; v6 = true; break;
            case 27 or 59: send = false; v6 = true; break;
            default: return;
        }
        if (length < (v6 ? 40 : 16)) return;
        int pid = *(int*)data;
        long size = *(uint*)(data + 4);
        var where = v6 ? _addresses().Classify6(data + 8, data + 24) : _addresses().Classify4(*(uint*)(data + 8), *(uint*)(data + 12));
        if (where == Route.Self || size <= 0) return;

        bool udp = id is 42 or 43 or 58 or 59;
        bool flow = where is Route.Internet or Route.Tunnel && (udp || _tcpPids is { } watched && watched.Contains(pid)) && length >= (v6 ? 44 : 20);
        FlowKey key = default;
        if (flow)
        {
            // The server is the destination of what's sent and the source of what's received; ports are in network order.
            byte* remote = data + (v6 ? (send ? 8 : 24) : (send ? 8 : 12));
            ushort raw = *(ushort*)(data + (v6 ? (send ? 40 : 42) : (send ? 16 : 18)));
            ushort port = (ushort)((raw >> 8) | (raw << 8));
            key = v6 ? new FlowKey(pid, *(ulong*)remote, *(ulong*)(remote + 8), port, udp) : new FlowKey(pid, 0, *(uint*)remote, port, udp);
        }

        // The event's time: ProcessTrace gives it as a UTC file time, made from the precise clock (ClientContext 1).
        bool echo = flow && udp && _echoServers is { } servers && servers.Contains(key with { Pid = 0 });
        lock (_gate)
        {
            if (echo) _echoes.Add(new EchoPacket(key with { Pid = 0 }, *(long*)(r + 16), send, (int)size));
            if (flow)
            {
                if (!_flows.TryGetValue(key, out var f)) _flows[key] = f = new FlowCount();
                if (send) { f.SentPackets++; f.SentBytes += size; }
                else { f.ReceivedPackets++; f.ReceivedBytes += size; }
            }
            if (!_counts.TryGetValue(pid, out var c)) _counts[pid] = c = new NetCounts();
            switch (where)
            {
                case Route.Lan when send: c.LanUp += size; break;
                case Route.Lan: c.LanDown += size; break;
                case Route.Tunnel when send: c.TunnelUp += size; break;
                case Route.Tunnel: c.TunnelDown += size; break;
                case Route.Internet when send: c.Up += size; break;
                default: c.Down += size; break;
            }
        }
    }

    public void Dispose()
    {
        _stopped = true;
        if (_session != 0)
        {
            IntPtr props = Marshal.AllocHGlobal(PropertiesSize);
            try { Control(props, _session, null, EventTraceControlStop); }
            finally { Marshal.FreeHGlobal(props); }
            _session = 0;
        }
        if (_trace != 0)
        {
            CloseTrace(_trace);
            _trace = 0;
        }
        _thread?.Join(2000);
    }

    // ── Windows ───────────────────────────────────────────────────────────

    private const uint EventTraceControlStop = 1;
    private const uint ProcessTraceModeRealTime = 0x100, ProcessTraceModeEventRecord = 0x10000000;
    private const ulong InvalidTrace = ulong.MaxValue;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void EventCallback(IntPtr record);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int StartTraceW(out ulong handle, string name, IntPtr properties);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int ControlTraceW(ulong handle, string? name, IntPtr properties, uint code);
    [DllImport("advapi32.dll")] private static extern int EnableTraceEx2(ulong handle, Guid* provider, uint control, byte level, ulong anyKeyword, ulong allKeyword, uint timeout, IntPtr parameters);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern ulong OpenTraceW(IntPtr logFile);
    [DllImport("advapi32.dll")] private static extern int ProcessTrace(ulong* handles, uint count, IntPtr start, IntPtr end);
    [DllImport("advapi32.dll")] private static extern int CloseTrace(ulong handle);
    [DllImport("advapi32.dll")] private static extern int QueryAllTracesW(IntPtr propertyArray, uint count, out uint loggerCount);
}
