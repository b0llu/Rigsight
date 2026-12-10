namespace Rigsight.Core.CloseUps;

/// <summary>
/// What a close-up recorded (issue #20): the PC seen in far more detail for a few minutes, kept in memory and worked out
/// after Stop by <see cref="CloseUpAnalysis"/>. Every time is the precise counter's (QueryPerformanceCounter ticks, the
/// clock Windows' events carry with a raw time stamp); <see cref="AnchorQpc"/> and <see cref="AnchorUnixMs"/> tie it to the
/// wall clock. Filled by the agent's close-up recorder on its trace threads, read only after both have stopped.
/// </summary>
public sealed class CloseUpCapture
{
    /// <summary>Ticks a second of the precise counter.</summary>
    public long Frequency { get; init; } = 10_000_000;
    public long StartQpc { get; set; }
    public long EndQpc { get; set; }
    /// <summary>A counter value and the wall-clock time it was (Unix ms), read one after the other.</summary>
    public long AnchorQpc { get; set; }
    public double AnchorUnixMs { get; set; }

    /// <summary>The game recorded (0: the whole PC, no game in front), with its name and RigSight's number for it.</summary>
    public int GamePid { get; set; }
    public string? GameName { get; set; }
    /// <summary>The game's program, its full path (for its icon on the page).</summary>
    public string? GamePath { get; set; }
    public long GameApp { get; set; }

    /// <summary>Why it stopped.</summary>
    public CloseUpEnd End { get; set; } = CloseUpEnd.Stopped;

    /// <summary>Events Windows said it dropped (no buffer, or the reader late) across the recording's traces.</summary>
    public long Lost { get; set; }
    /// <summary>Events delivered in all.</summary>
    public long Events { get; set; }
    /// <summary>What the recording itself cost: the agent's CPU while it ran (% of the whole CPU), and its private memory peak (MB).</summary>
    public double CostCpuPct { get; set; }
    public double CostMemoryMb { get; set; }
    /// <summary>The game's frame rate in the 5 minutes before (0: not known), for the cost card.</summary>
    public double FpsBefore { get; set; }

    /// <summary>What couldn't be recorded (the trace kinds that didn't start), each a short key (<see cref="CloseUpMissing"/>).</summary>
    public HashSet<CloseUpMissing> Missing { get; } = [];

    public List<CuPresent> Presents { get; } = [];
    public List<CuSwitch> Switches { get; } = [];
    public List<CuReady> Readies { get; } = [];
    public List<CuCall> Calls { get; } = [];
    public List<CuSample> Samples { get; } = [];
    public List<CuIo> Reads { get; } = [];
    public List<CuIo> Faults { get; } = [];
    public List<CuSpan> Compiles { get; } = [];
    public List<CuPoint> Points { get; } = [];

    /// <summary>Names by number: the drivers of <see cref="CuCall.Driver"/>, and the modules of <see cref="CuSample.Modules"/>.</summary>
    public List<string> Drivers { get; } = [""];
    public List<CuModule> Modules { get; } = [new("", "")];
    /// <summary>Which process each thread belongs to, and where each thread started (a module number, 0: not known).</summary>
    public Dictionary<int, int> ThreadPid { get; } = [];
    public Dictionary<int, int> ThreadStart { get; } = [];
    /// <summary>Each process's file name ("CrimsonDesert.exe"), and each file object's path as Windows named it.</summary>
    public Dictionary<int, string> ProcessName { get; } = [];
    public Dictionary<ulong, string> Files { get; } = [];
    /// <summary>A driver file's maker as its file says ("Intel Corporation"), for the report; filled after Stop.</summary>
    public Dictionary<string, string> Makers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public double Ms(long ticks) => ticks * 1000.0 / Frequency;
    public double UnixMs(long qpc) => AnchorUnixMs + (qpc - AnchorQpc) * 1000.0 / Frequency;

    /// <summary>A driver's number, given once per file (0 is "no driver").</summary>
    public int Driver(string file)
    {
        int i = Drivers.IndexOf(file);
        if (i >= 0) return i;
        Drivers.Add(file);
        return Drivers.Count - 1;
    }

    /// <summary>A module's number, given once per path.</summary>
    public int Module(string file, string path)
    {
        for (int i = 1; i < Modules.Count; i++)
            if (string.Equals(Modules[i].Path, path, StringComparison.OrdinalIgnoreCase)) return i;
        Modules.Add(new CuModule(file, path));
        return Modules.Count - 1;
    }
}

public enum CloseUpEnd { Stopped, TimeUp, GameClosed, Failed }

/// <summary>A kind of event a close-up couldn't record, said in its report.</summary>
public enum CloseUpMissing { Switches, Samples, Drive, Compiles, Memory, Flips, Input, Frames }

/// <summary>A module seen: its file name ("nvwgf2umx.dll") and full path.</summary>
public readonly record struct CuModule(string File, string Path);

/// <summary>A present call starting on a swap chain (the game handing over a frame).</summary>
public readonly record struct CuPresent(long Qpc, int Pid, int Tid, ulong Chain);

/// <summary>A core switching threads: the one leaving, how it left (<see cref="CuState"/>) and why it waits.</summary>
public readonly record struct CuSwitch(long Qpc, int Cpu, int NewTid, int OldTid, CuState OldState, byte OldWaitReason);

/// <summary>A thread made ready to run, by another thread (<paramref name="ByTid"/>) or by a driver's deferred call.</summary>
public readonly record struct CuReady(long Qpc, int Cpu, int Tid, int ByTid, bool FromDpc);

/// <summary>A driver's DPC or interrupt (its own time, calls inside it taken out).</summary>
public readonly record struct CuCall(long Start, long End, int Cpu, int Driver, bool Isr);

/// <summary>
/// A sample of what a core was running: the thread, and the modules on its stack, innermost first (numbers into
/// <see cref="CloseUpCapture.Modules"/>, the first being the module the instruction was in).
/// </summary>
public readonly record struct CuSample(long Qpc, int Cpu, int Tid, int[] Modules);

/// <summary>A drive read or write (or memory read back from the drive), from its start to its end, by a thread.</summary>
public readonly record struct CuIo(long Start, long End, int Tid, int Pid, uint Bytes, bool Write, ulong File);

/// <summary>Something with a start and an end on a thread: a shader build (<see cref="CuSpanKind"/>).</summary>
public readonly record struct CuSpan(long Start, long End, int Tid, int Pid, CuSpanKind Kind);

public enum CuSpanKind { Compile }

/// <summary>Something at one moment: a memory trim, the game leaving or entering its direct path to the screen, input taken late, a mark, a sound dropout, the GPU's clock reasons.</summary>
public readonly record struct CuPoint(long Qpc, CuPointKind Kind, int Pid, long Value, string? Text = null);

public enum CuPointKind { Trim, LeftDirect, EnteredDirect, InputLate, Mark, SoundLost, GpuLimit }

/// <summary>A thread's state as it left a core (Windows' KTHREAD_STATE).</summary>
public enum CuState : byte { Initialized, Ready, Running, Standby, Terminated, Waiting, Transition, DeferredReady }
