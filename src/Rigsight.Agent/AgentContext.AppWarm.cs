using System.Diagnostics;
using System.Runtime.InteropServices;
using Rigsight.Agent.Native;
using Rigsight.Agent.Sensors;
using Rigsight.Core;
using Rigsight.Core.Settings;
using Rigsight.Core.Startup;

namespace Rigsight.Agent;

// The window's files read back into Windows' memory when they are likely gone (see AppWarmPlan): the first open after a
// while waited seconds on the disk for them. Decided on the sampler thread every 10 seconds, read on a thread of its own at
// background priority, which stops when the window starts. No setting: it reads nothing new and keeps nothing in the
// agent's own memory.
internal sealed partial class AgentContext
{
    /// <summary>How often the sampler looks whether a read is due (a game's end is followed 10 seconds later).</summary>
    private const long WarmCheckMs = 10_000;

    private readonly long _warmAgentStarted = Environment.TickCount64;
    // Environment.TickCount64 moments, 0 = not since the agent started. Game end from the tracker, wake from Windows' power
    // event, window closed from the sampler loop, asked to open from OpenApp.
    private long _warmLast, _warmWindowClosed, _warmGameEnded, _warmWoke, _warmAskedAt;
    private volatile bool _warming;
    private bool _warmNoFilesSaid, _warmOffSaid;
    private long _cpuIdle, _cpuTotal;

    /// <summary>Sampler thread, every 10 seconds: reads the window's files ahead when a read is due and the PC is quiet.</summary>
    private void MaybeWarmAppFiles()
    {
        double? cpu = CpuSinceLastCheck();
        if (_warming) return;
        if (AppWarmPlan.Off)
        {
            if (!_warmOffSaid) Log.Write("agent", "This test copy reads none of the window's files ahead (warm-off in its data folder)");
            _warmOffSaid = true;
            return;
        }
        long now = Environment.TickCount64;
        var moments = new AppWarmPlan.Moments(_warmAgentStarted, OrNull(_warmLast), OrNull(_warmWindowClosed),
            OrNull(Interlocked.Read(ref _warmGameEnded)), OrNull(Interlocked.Read(ref _warmWoke)), OrNull(Interlocked.Read(ref _warmAskedAt)));
        var state = new AppWarmPlan.State(now, _pipe.ClientCount > 0, _tracker.Activity.Category == AppCategory.Game, SystemState.BatterySaver(), cpu,
            AppRunning: false, MemoryFreePercent: SystemState.AvailableMemoryPct());
        var decision = AppWarmPlan.Decide(moments, state);
        if (!decision.Run) return;
        // Only now the one look that costs a little: the window's program may be starting before it connects.
        var exe = RigsightPaths.Sibling(RigsightPaths.AppExe);
        if (AppProgramRunning(exe)) return;

        _warmLast = now;
        var folder = AppContext.BaseDirectory;
        var (files, missing) = AppWarmFiles.In(folder);
        if (files.Count == 0)
        {
            if (!_warmNoFilesSaid) Log.Write("agent", $"None of the window's files are in {folder}: nothing to read ahead");
            _warmNoFilesSaid = true;
            return;
        }
        _warming = true;
        var why = decision.Why;
        long waited = now - decision.DueAt;
        var reader = new Thread(() =>
        {
            try { Log.Write("agent", AppWarmPlan.Line(why, AppFilesWarmLoader.Load(files, missing, () => WindowStarting(exe)), waited)); }
            catch (Exception ex) { Log.Error("agent", ex); }
            finally { _warming = false; }
        }) { IsBackground = true, Name = "Window files ahead", Priority = ThreadPriority.Lowest };
        reader.Start();
    }

    // The reader's look between parts: the window connected, was asked for in the last 30 seconds, or its program runs.
    private bool WindowStarting(string exe)
    {
        long asked = Interlocked.Read(ref _warmAskedAt);
        return _pipe.ClientCount > 0 || asked != 0 && Environment.TickCount64 - asked < AppWarmPlan.AskedHoldMs || AppProgramRunning(exe);
    }

    /// <summary>A Rigsight.exe from this folder is running (another install's window doesn't count).</summary>
    private static bool AppProgramRunning(string exe)
    {
        var procs = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(RigsightPaths.AppExe));
        try
        {
            foreach (var p in procs)
                if (string.Equals(Win32.ProcessPath(p.Id), exe, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        finally
        {
            foreach (var p in procs) p.Dispose();
        }
    }

    private static long? OrNull(long tick) => tick == 0 ? null : tick;

    /// <summary>The whole PC's CPU use since the last call (percent); null the first time or if Windows won't say.</summary>
    private double? CpuSinceLastCheck()
    {
        if (!GetSystemTimes(out long idle, out long kernel, out long user)) return null;
        long total = kernel + user; // kernel time includes idle time
        long dIdle = idle - _cpuIdle, dTotal = total - _cpuTotal;
        bool first = _cpuTotal == 0;
        _cpuIdle = idle;
        _cpuTotal = total;
        if (first || dTotal <= 0) return null;
        return Math.Clamp(100.0 * (dTotal - dIdle) / dTotal, 0, 100);
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out long idle, out long kernel, out long user);
}
