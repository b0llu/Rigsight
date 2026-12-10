using System.Runtime.InteropServices;
using Rigsight.Agent.Frames;
using Rigsight.Agent.Network;
using Rigsight.Core;
using Rigsight.Core.CloseUps;

namespace Rigsight.Agent.CloseUps;

/// <summary>
/// The programs' side of a close-up (issue #20): a real-time session of its own with four of Windows' providers, each
/// asked for only the events used: DirectX 12 building a pipeline (shader compiling, the game's processes only), a game
/// leaving or entering its direct path to the screen, Windows trimming a process's memory, and an app slow to take its
/// input. On only while a close-up records. A provider Windows refuses is said in the report.
/// </summary>
internal sealed unsafe class CloseUpEventsTrace : IDisposable
{
    internal static readonly Guid D3D12 = new("5D8087DD-3A9B-4F56-90DF-49196CDC4F11");
    internal static readonly Guid DxgKrnl = new("802EC45A-1E99-4B83-9920-87C98277BA9D");
    internal static readonly Guid KernelMemory = new("D1D93EF7-E1F2-4F45-9943-03D245FE6C00");
    internal static readonly Guid Win32k = new("8C416C79-D49B-4F01-A467-E56D3AA8234C");
    internal static readonly Guid SourceId = new("6A1E9C34-2B7F-4D58-8E03-5C9A7B1D2F46");

    /// <summary>CreatePipelineStateObject (155 start, 156 stop) and CreateStateObject (157, 158): keyword APIs.</summary>
    internal const ushort PsoStart = 155, PsoStop = 156, StateStart = 157, StateStop = 158;
    internal const ulong D3D12Keywords = 0x400;
    /// <summary>IndependentFlipTransition (267): Entering (a 4-byte boolean) first. Keyword Base.</summary>
    internal const ushort FlipTransition = 267;
    /// <summary>WorkingSetOutSwap start (4) and stop (5): ProcessId, Status, PagesProcessed. Keyword 0x80.</summary>
    internal const ushort TrimStart = 4, TrimStop = 5;
    /// <summary>InputProcessDelay (37): Flags, TimeSinceInputRemoveMs, TimeSinceOldestInputMs, ClassName, TopLevelClassName, ImagePath, …</summary>
    internal const ushort InputDelay = 37;
    /// <summary>Input waiting less than this isn't worth a line.</summary>
    internal const int InputLateMs = 30;

    private const uint FilterTypePid = 0x80000004, FilterTypeEventId = 0x80000200;
    private const int PropertiesSize = 120 + 2 * 256, LogFileSize = 448;
    internal const string TestPrefix = "Rigsight Close-up events.";

    private readonly string _name;
    private readonly CloseUpCollector _into;
    private readonly int _game;
    private readonly EventCallback _callback;
    private ulong _session, _trace;
    private Thread? _thread;
    private volatile bool _stopped;
    private long _events;
    private readonly Dictionary<int, long> _compiling = [];
    private readonly Dictionary<int, long> _trimming = [];

    public long Events => Interlocked.Read(ref _events);
    public HashSet<CloseUpMissing> Missing { get; } = [];

    private CloseUpEventsTrace(string name, CloseUpCollector into, int game)
    {
        _name = name;
        _into = into;
        _game = game;
        _callback = OnEvent;
    }

    public static CloseUpEventsTrace? Start(string name, CloseUpCollector into, int game)
    {
        var trace = new CloseUpEventsTrace(name, into, game);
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
        IntPtr props = Marshal.AllocHGlobal(PropertiesSize);
        try
        {
            Control(props, 0, _name, 1);
            InitProperties(props);
            int rc = StartTraceW(out _session, _name, props);
            if (rc != 0)
            {
                Log.Write("closeups", $"Expected the close-up's events trace \"{_name}\" to start, Windows answered {rc}");
                _session = 0;
                return false;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(props);
        }
        if (_game != 0 && Enable(D3D12, D3D12Keywords, [PsoStart, PsoStop, StateStart, StateStop], [_game]) != 0) Missing.Add(CloseUpMissing.Compiles);
        if (Enable(DxgKrnl, 0x1, [FlipTransition], null) != 0) Missing.Add(CloseUpMissing.Flips);
        if (Enable(KernelMemory, 0x80, [TrimStart, TrimStop], null) != 0) Missing.Add(CloseUpMissing.Memory);
        if (Enable(Win32k, 0x40000, [InputDelay], null) != 0) Missing.Add(CloseUpMissing.Input);

        IntPtr logFile = Marshal.AllocHGlobal(LogFileSize);
        IntPtr loggerName = Marshal.StringToHGlobalUni(_name);
        try
        {
            new Span<byte>((void*)logFile, LogFileSize).Clear();
            byte* l = (byte*)logFile;
            *(IntPtr*)(l + 8) = loggerName;
            *(uint*)(l + 28) = 0x100 | 0x10000000 | 0x1000; // real time, event records, raw time stamps
            *(IntPtr*)(l + 424) = Marshal.GetFunctionPointerForDelegate(_callback);
            _trace = OpenTraceW(logFile);
            if (_trace == ulong.MaxValue)
            {
                _trace = 0;
                Log.Write("closeups", $"Expected to open the close-up's events trace for reading, found error {Marshal.GetLastPInvokeError()}");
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
            ProcessTrace(&h, 1, IntPtr.Zero, IntPtr.Zero);
        }) { IsBackground = true, Name = "Close-up events trace" };
        _thread.Start();
        Log.Write("closeups", $"Close-up events trace \"{_name}\" on{(Missing.Count > 0 ? $", without {string.Join(", ", Missing)}" : "")}");
        return true;
    }

    private int Enable(Guid provider, ulong keywords, ushort[] ids, int[]? pids)
    {
        byte[] idFilter = PresentTrace.EventIdFilter(ids), pidFilter = PresentTrace.PidFilter(pids ?? []);
        byte* filters = stackalloc byte[2 * PresentTrace.FilterSize];
        byte* parameters = stackalloc byte[PresentTrace.ParametersSize];
        fixed (byte* idData = idFilter)
        fixed (byte* pidData = pidFilter)
        {
            PresentTrace.WriteFilter(new Span<byte>(filters, PresentTrace.FilterSize), (nint)idData, idFilter.Length, FilterTypeEventId);
            if (pids is not null) PresentTrace.WriteFilter(new Span<byte>(filters + PresentTrace.FilterSize, PresentTrace.FilterSize), (nint)pidData, pidFilter.Length, FilterTypePid);
            PresentTrace.WriteParameters(new Span<byte>(parameters, PresentTrace.ParametersSize), (nint)filters, pids is null ? 1 : 2, SourceId);
            int rc = EnableTraceEx2(_session, &provider, 1, 5 /* verbose */, keywords, 0, 0, (IntPtr)parameters);
            if (rc != 0) Log.Write("closeups", $"Expected provider {provider} on (events {string.Join(", ", ids)}), Windows answered {rc}");
            return rc;
        }
    }

    private void InitProperties(IntPtr props)
    {
        new Span<byte>((void*)props, PropertiesSize).Clear();
        byte* b = (byte*)props;
        *(uint*)(b + 0) = PropertiesSize;
        *(uint*)(b + 40) = 1;
        *(uint*)(b + 44) = 0x20000;
        *(uint*)(b + 48) = 64;
        *(uint*)(b + 52) = 4;
        *(uint*)(b + 56) = 32;
        *(uint*)(b + 64) = 0x100;
        *(uint*)(b + 68) = 1;
        *(uint*)(b + 116) = 120;
    }

    private void Control(IntPtr props, ulong session, string? name, uint code)
    {
        InitProperties(props);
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
                InitProperties(props);
                if (ControlTraceW(_session, null, props, 0) != 0) return 0;
                byte* b = (byte*)props;
                return *(uint*)(b + 88) + (long)*(uint*)(b + 100);
            }
            finally
            {
                Marshal.FreeHGlobal(props);
            }
        }
    }

    private void OnEvent(IntPtr record)
    {
        Interlocked.Increment(ref _events);
        byte* r = (byte*)record;
        Guid provider = *(Guid*)(r + 24);
        ushort id = *(ushort*)(r + 40);
        byte version = r[42];
        int tid = *(int*)(r + 8), pid = *(int*)(r + 12);
        long ts = *(long*)(r + 16);
        var data = new ReadOnlySpan<byte>(*(byte**)(r + 96), *(ushort*)(r + 86));

        if (provider == D3D12)
        {
            if (id is PsoStart or StateStart) _compiling[tid] = ts;
            else if (id is PsoStop or StateStop && _compiling.Remove(tid, out long start)) _into.Compile(start, ts, tid, pid);
        }
        else if (provider == DxgKrnl && id == FlipTransition && data.Length >= 4)
        {
            bool entering = MemoryMarshal.Read<int>(data) != 0;
            _into.Point(new CuPoint(ts, entering ? CuPointKind.EnteredDirect : CuPointKind.LeftDirect, pid, 0));
        }
        else if (provider == KernelMemory && data.Length >= 4)
        {
            int target = MemoryMarshal.Read<int>(data);
            if (id == TrimStart) _trimming[target] = ts;
            else if (id == TrimStop && data.Length >= 12)
            {
                long pages = version >= 1 && data.Length >= 16 ? MemoryMarshal.Read<long>(data[8..]) : MemoryMarshal.Read<uint>(data[8..]);
                _trimming.Remove(target);
                if (pages > 0) _into.Point(new CuPoint(ts, CuPointKind.Trim, target, pages * 4096));
            }
        }
        else if (provider == Win32k && id == InputDelay && data.Length >= 14)
        {
            int oldest = MemoryMarshal.Read<int>(data[8..]);
            if (oldest < InputLateMs) return;
            var rest = MemoryMarshal.Cast<byte, char>(data[12..(12 + ((data.Length - 12) & ~1))]);
            // ClassName, TopLevelClassName, then ImagePath: each ends with a 0.
            for (int i = 0; i < 2; i++)
            {
                int z = rest.IndexOf('\0');
                if (z < 0) return;
                rest = rest[(z + 1)..];
            }
            int end = rest.IndexOf('\0');
            string image = new(end < 0 ? rest : rest[..end]);
            _into.Point(new CuPoint(ts, CuPointKind.InputLate, pid, oldest, image));
        }
    }

    public void Dispose()
    {
        _stopped = true;
        if (_session != 0)
        {
            IntPtr props = Marshal.AllocHGlobal(PropertiesSize);
            try { Control(props, _session, null, 1); }
            finally { Marshal.FreeHGlobal(props); }
            _session = 0;
        }
        if (_trace != 0)
        {
            CloseTrace(_trace);
            _trace = 0;
        }
        _thread?.Join(2000);
        _ = _stopped;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void EventCallback(IntPtr record);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int StartTraceW(out ulong handle, string name, IntPtr properties);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int ControlTraceW(ulong handle, string? name, IntPtr properties, uint code);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern ulong OpenTraceW(IntPtr logFile);
    [DllImport("advapi32.dll")] private static extern int ProcessTrace(ulong* handles, uint count, IntPtr start, IntPtr end);
    [DllImport("advapi32.dll")] private static extern int CloseTrace(ulong handle);
    [DllImport("advapi32.dll")] private static extern int EnableTraceEx2(ulong handle, Guid* provider, uint control, byte level, ulong anyKeyword, ulong allKeyword, uint timeout, IntPtr parameters);
}
