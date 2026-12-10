using System.Diagnostics;
using System.Runtime.InteropServices;
using Rigsight.Agent.Drivers;
using Rigsight.Agent.Network;
using Rigsight.Core;
using Rigsight.Core.CloseUps;
using Rigsight.Core.Drivers;

namespace Rigsight.Agent.CloseUps;

/// <summary>
/// The kernel's side of a close-up (issue #20): a private "system logger" session of its own (not the one NT Kernel
/// Logger that profilers need), on only while a close-up records. Every thread switch and thread made ready, every
/// driver's DPC and interrupt, a sample of each core 1,000 times a second with its call stack, every drive read with
/// Windows' own timing and the file it was for, memory read back from the drive, and the threads and the game's modules
/// so addresses can be named. Needs admin rights. Each event goes to the <see cref="CloseUpCollector"/> on the trace's
/// thread. Parts Windows refuses are dropped one at a time and said in the report (<see cref="CloseUpMissing"/>).
/// </summary>
internal sealed unsafe class CloseUpKernelTrace : IDisposable
{
    internal static readonly Guid SessionGuid = RigsightPaths.InstanceSuffix.Length == 0
        ? new("8E2C4A71-3B6D-4F0E-9A55-2D7C1B0E6F38")
        : new(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes("Rigsight Close-up" + RigsightPaths.InstanceSuffix)));

    internal static readonly Guid ThreadGuid = new("3D6FA8D1-FE05-11D0-9DDA-00C04FD7BA7C");
    internal static readonly Guid ImageGuid = new("2CB15D1D-5FC1-11D2-ABE1-00A0C911F518");
    internal static readonly Guid DiskGuid = new("3D6FA8D4-FE05-11D0-9DDA-00C04FD7BA7C");
    internal static readonly Guid FileGuid = new("90CBDC39-4A3E-11D1-84F4-0000F80464E3");
    internal static readonly Guid FaultGuid = new("3D6FA8D3-FE05-11D0-9DDA-00C04FD7BA7C");
    internal static readonly Guid StackGuid = new("DEF2FE46-7BD6-4B80-BD94-F57FE20D0CE3");

    internal const byte OpCSwitch = 36, OpReady = 50, OpThreadStart = 1, OpThreadRundown = 3, OpImageLoad = 10, OpImageRundown = 3,
        OpSample = 46, OpStack = 32, OpRead = 10, OpWrite = 11, OpFileName = 0, OpFileCreate = 32, OpFileRundown = 36, OpHardFault = 32;

    private const uint FlagThread = 0x2, FlagImage = 0x4, FlagCSwitch = 0x10, FlagDpc = 0x20, FlagInterrupt = 0x40, FlagDiskIo = 0x100,
        FlagFileName = 0x200, FlagDispatcher = 0x800, FlagHardFaults = 0x2000, FlagProfile = 0x01000000;

    private const int PropertiesSize = 120 + 2 * 256;
    private const int LogFileSize = 448;
    internal const string TestPrefix = "Rigsight Close-up.";

    private readonly string _name;
    private readonly CloseUpCollector _into;
    private readonly EventCallback _callback;
    private ulong _session, _trace;
    private Thread? _thread;
    private volatile bool _stopped;
    private long _events;
    private readonly ExclusiveTime _exclusive = new(Environment.ProcessorCount);
    private readonly Dictionary<ulong, string> _routines = [];
    private ModuleMap _map = ModuleMap.Empty;
    private readonly long _filetimeAnchorQpc;
    private readonly DateTime _filetimeAnchor;
    // A sample waiting for its stack (the stack comes as its own event right after it): by the sample's time stamp.
    private readonly Dictionary<long, (int Cpu, int Tid, ulong Ip)> _waiting = [];

    public long Events => Interlocked.Read(ref _events);
    public bool Samples { get; private set; }
    public bool Switches { get; private set; }
    public bool Stacks { get; private set; }
    public volatile bool Ended;

    private CloseUpKernelTrace(string name, CloseUpCollector into)
    {
        _name = name;
        _into = into;
        _callback = OnEvent;
        _filetimeAnchorQpc = Stopwatch.GetTimestamp();
        _filetimeAnchor = DateTime.UtcNow;
    }

    public static CloseUpKernelTrace? Start(string name, CloseUpCollector into)
    {
        var trace = new CloseUpKernelTrace(name, into);
        try
        {
            if (trace.Open()) return trace;
        }
        catch (Exception ex)
        {
            Log.Error("closeups", ex);
        }
        trace.Dispose();
        return null;
    }

    private bool Open()
    {
        _map = ModuleMap.Read();
        _into.SetKernelModules(_map);
        Privilege.Enable("SeSystemProfilePrivilege", out _);
        IntPtr props = Marshal.AllocHGlobal(PropertiesSize);
        try
        {
            Control(props, 0, _name, EventTraceControlStop, 0);
            // Everything first; then without the samples, then without the switches too, if Windows refuses.
            uint all = FlagThread | FlagImage | FlagCSwitch | FlagDpc | FlagInterrupt | FlagDiskIo | FlagFileName | FlagDispatcher | FlagHardFaults | FlagProfile;
            foreach (uint flags in new[] { all, all & ~FlagProfile, all & ~FlagProfile & ~FlagCSwitch & ~FlagDispatcher })
            {
                InitProperties(props, flags);
                int rc = StartTraceW(out _session, _name, props);
                if (rc == 0)
                {
                    Samples = (flags & FlagProfile) != 0;
                    Switches = (flags & FlagCSwitch) != 0;
                    break;
                }
                Log.Write("closeups", $"Expected the close-up's kernel trace to start with flags 0x{flags:X}, Windows answered {rc}"
                    + (rc == 1450 ? $"; running now: {string.Join(", ", NetworkTrace.Running())}" : ""));
                _session = 0;
                if (rc is 5 or 1450) return false;
            }
            if (_session == 0) return false;
        }
        finally
        {
            Marshal.FreeHGlobal(props);
        }

        if (Samples)
        {
            // A call stack with each sample: what ran inside a driver's call, below Windows' own code.
            byte* ids = stackalloc byte[24];
            new Span<byte>(ids, 24).Clear();
            *(Guid*)ids = DriverTrace.PerfInfo;
            ids[16] = OpSample;
            int rc = TraceSetInformation(_session, 3 /* TraceStackTracingInfo */, ids, 24);
            Stacks = rc == 0;
            if (rc != 0) Log.Write("closeups", $"Expected call stacks with the samples, Windows answered {rc}: only the code each sample was in");
        }

        IntPtr logFile = Marshal.AllocHGlobal(LogFileSize);
        IntPtr loggerName = Marshal.StringToHGlobalUni(_name);
        try
        {
            new Span<byte>((void*)logFile, LogFileSize).Clear();
            byte* l = (byte*)logFile;
            *(IntPtr*)(l + 8) = loggerName;
            *(uint*)(l + 28) = ProcessTraceModeRealTime | ProcessTraceModeEventRecord | ProcessTraceModeRawTimestamp;
            *(IntPtr*)(l + 424) = Marshal.GetFunctionPointerForDelegate(_callback);
            _trace = OpenTraceW(logFile);
            if (_trace == InvalidTrace)
            {
                _trace = 0;
                Log.Write("closeups", $"Expected to open the close-up's kernel trace for reading, found error {Marshal.GetLastPInvokeError()}");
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
            Log.Write("closeups", $"The close-up's kernel trace stopped by itself ({rc}) after {Events} events");
            Ended = true;
        }) { IsBackground = true, Name = "Close-up kernel trace", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        Log.Write("closeups", $"Close-up kernel trace \"{_name}\" on: switches {(Switches ? "yes" : "no")}, samples {(Samples ? (Stacks ? "with stacks" : "without stacks") : "no")}, {_map.Count} drivers loaded");
        return true;
    }

    private void InitProperties(IntPtr props, uint flags)
    {
        new Span<byte>((void*)props, PropertiesSize).Clear();
        byte* b = (byte*)props;
        *(uint*)(b + 0) = PropertiesSize;
        *(Guid*)(b + 24) = SessionGuid;
        *(uint*)(b + 40) = 1;               // the precise clock
        *(uint*)(b + 44) = 0x20000;         // WNODE_FLAG_TRACED_GUID
        // Thread switches come at tens of thousands a second on a busy PC: 512 KB buffers, up to 128 of them (64 MB, taken only under load).
        *(uint*)(b + 48) = 512;
        *(uint*)(b + 52) = 16;
        *(uint*)(b + 56) = 128;
        *(uint*)(b + 64) = 0x100 | 0x02000000; // real time, system logger
        *(uint*)(b + 68) = 1;
        *(uint*)(b + 72) = flags;
        *(uint*)(b + 116) = 120;
    }

    private void Control(IntPtr props, ulong session, string? name, uint code, uint flags)
    {
        InitProperties(props, flags);
        ControlTraceW(session, name, props, code);
    }

    public static List<string> StopOthers(string own) => NetworkTrace.StopOthers(own, TestPrefix);

    public long Lost
    {
        get
        {
            if (_session == 0) return 0;
            IntPtr props = Marshal.AllocHGlobal(PropertiesSize);
            try
            {
                InitProperties(props, 0);
                if (ControlTraceW(_session, null, props, EventTraceControlQuery) != 0) return 0;
                byte* b = (byte*)props;
                return *(uint*)(b + 88) + (long)*(uint*)(b + 100);
            }
            finally
            {
                Marshal.FreeHGlobal(props);
            }
        }
    }

    // ── The trace's thread ────────────────────────────────────────────────

    private void OnEvent(IntPtr record)
    {
        Interlocked.Increment(ref _events);
        byte* r = (byte*)record;
        Guid provider = *(Guid*)(r + 24);
        byte opcode = r[45];
        long ts = *(long*)(r + 16);
        int cpu = DriverTrace.Cpu(*(ushort*)(r + 4), new ReadOnlySpan<byte>(r + 80, 2));
        var data = new ReadOnlySpan<byte>(*(byte**)(r + 96), *(ushort*)(r + 86));

        if (provider == ThreadGuid)
        {
            if (opcode == OpCSwitch && data.Length >= 16)
                _into.Switch(ts, cpu, Read32(data, 0), Read32(data, 4), (CuState)data[14], data[12]);
            else if (opcode == OpReady && data.Length >= 7)
                _into.Ready(ts, cpu, Read32(data, 0), *(int*)(r + 8), (data[6] & 1) != 0);
            else if (opcode is OpThreadStart or OpThreadRundown && data.Length >= 56)
                _into.Thread(Read32(data, 4), Read32(data, 0), MemoryMarshal.Read<ulong>(data[48..]));
            return;
        }
        if (provider == DriverTrace.PerfInfo)
        {
            if (opcode == OpSample && data.Length >= 12)
            {
                ulong ip = MemoryMarshal.Read<ulong>(data);
                int tid = Read32(data, 8);
                if (Stacks && ExtendedStack(r, out var ext))
                {
                    _into.Sample(ts, cpu, tid, ext);
                    return;
                }
                if (Stacks)
                {
                    if (_waiting.Count > 4096) FlushWaiting();
                    _waiting[ts] = (cpu, tid, ip);
                }
                else _into.Sample(ts, cpu, tid, [ip]);
                return;
            }
            if (DriverTrace.Decode(opcode, data, out var kind, out long start, out ulong routine, out _))
            {
                long own = _exclusive.Take(cpu, start, ts);
                if (own <= 0 || kind == DriverCall.ThreadedDpc) return;
                if (!_routines.TryGetValue(routine, out var file))
                {
                    file = _map.Find(routine);
                    if (_routines.Count > 8192) _routines.Clear();
                    _routines[routine] = file;
                }
                _into.Call(ts - own, ts, cpu, file, kind == DriverCall.Isr);
            }
            return;
        }
        if (provider == StackGuid && opcode == OpStack && data.Length >= 24)
        {
            long at = MemoryMarshal.Read<long>(data);
            if (_waiting.Remove(at, out var s))
            {
                int frames = (data.Length - 16) / 8;
                Span<ulong> stack = stackalloc ulong[Math.Min(frames, 64) + 1];
                stack[0] = s.Ip;
                int n = 1;
                for (int i = 0; i < frames && n < stack.Length; i++) stack[n++] = MemoryMarshal.Read<ulong>(data[(16 + i * 8)..]);
                _into.Sample(at, s.Cpu, s.Tid, stack[..n]);
            }
            return;
        }
        if (provider == DiskGuid && opcode is OpRead or OpWrite && data.Length >= 52)
        {
            long response = MemoryMarshal.Read<long>(data[40..]);
            _into.Read(ts - response, ts, Read32(data, 48), -1, (uint)Read32(data, 8), opcode == OpWrite, MemoryMarshal.Read<ulong>(data[24..]));
            return;
        }
        if (provider == FileGuid && opcode is OpFileName or OpFileCreate or OpFileRundown && data.Length > 10)
        {
            _into.FileName(MemoryMarshal.Read<ulong>(data), Text(data[8..]));
            return;
        }
        if (provider == FaultGuid && opcode == OpHardFault && data.Length >= 40)
        {
            long initial = MemoryMarshal.Read<long>(data);
            long start = initial > 100_000_000_000_000_000 // a file time (100 ns since 1601), not the counter
                ? _filetimeAnchorQpc + (long)((DateTime.FromFileTimeUtc(initial) - _filetimeAnchor).TotalSeconds * Stopwatch.Frequency)
                : initial;
            _into.Fault(Math.Min(start, ts), ts, Read32(data, 32), (uint)Read32(data, 36), MemoryMarshal.Read<ulong>(data[24..]));
            return;
        }
        if (provider == ImageGuid && opcode is OpImageLoad or OpImageRundown && data.Length > 58)
            _into.Image(Read32(data, 16), MemoryMarshal.Read<ulong>(data), MemoryMarshal.Read<ulong>(data[8..]), Text(data[56..]));
    }

    /// <summary>The call stack Windows put in the event's extended data (STACK_TRACE64), when it did.</summary>
    private static bool ExtendedStack(byte* r, out ulong[] stack)
    {
        stack = [];
        ushort count = *(ushort*)(r + 84);
        byte* items = *(byte**)(r + 88);
        for (int i = 0; i < count && items is not null; i++)
        {
            byte* item = items + i * 16;
            ushort type = *(ushort*)(item + 2), size = *(ushort*)(item + 6);
            byte* at = *(byte**)(item + 8);
            if (type != 6 || size < 16) continue; // EVENT_HEADER_EXT_TYPE_STACK_TRACE64
            int n = (size - 8) / 8;
            stack = new ulong[n];
            for (int k = 0; k < n; k++) stack[k] = *(ulong*)(at + 8 + k * 8);
            return true;
        }
        return false;
    }

    private void FlushWaiting()
    {
        foreach (var (ts, s) in _waiting) _into.Sample(ts, s.Cpu, s.Tid, [s.Ip]);
        _waiting.Clear();
    }

    private static int Read32(ReadOnlySpan<byte> d, int at) => MemoryMarshal.Read<int>(d[at..]);

    private static string Text(ReadOnlySpan<byte> utf16)
    {
        var chars = MemoryMarshal.Cast<byte, char>(utf16[..(utf16.Length & ~1)]);
        int end = chars.IndexOf('\0');
        return new string(end < 0 ? chars : chars[..end]);
    }

    public void Dispose()
    {
        _stopped = true;
        if (_session != 0)
        {
            IntPtr props = Marshal.AllocHGlobal(PropertiesSize);
            try { Control(props, _session, null, EventTraceControlStop, 0); }
            finally { Marshal.FreeHGlobal(props); }
            _session = 0;
        }
        if (_trace != 0)
        {
            CloseTrace(_trace);
            _trace = 0;
        }
        _thread?.Join(3000);
        FlushWaiting();
    }

    private const uint EventTraceControlQuery = 0, EventTraceControlStop = 1;
    private const uint ProcessTraceModeRealTime = 0x100, ProcessTraceModeRawTimestamp = 0x1000, ProcessTraceModeEventRecord = 0x10000000;
    private const ulong InvalidTrace = ulong.MaxValue;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void EventCallback(IntPtr record);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int StartTraceW(out ulong handle, string name, IntPtr properties);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int ControlTraceW(ulong handle, string? name, IntPtr properties, uint code);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern ulong OpenTraceW(IntPtr logFile);
    [DllImport("advapi32.dll")] private static extern int ProcessTrace(ulong* handles, uint count, IntPtr start, IntPtr end);
    [DllImport("advapi32.dll")] private static extern int CloseTrace(ulong handle);
    [DllImport("advapi32.dll")] private static extern int TraceSetInformation(ulong handle, int infoClass, void* info, int length);
}
