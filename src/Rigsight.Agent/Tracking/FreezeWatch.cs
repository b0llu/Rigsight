using System.Diagnostics;
using System.Runtime.InteropServices;
using Rigsight.Agent.Native;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Slow;

namespace Rigsight.Agent.Tracking;

/// <summary>The app in front froze: which, when (Unix ms) and for how long.</summary>
internal readonly record struct FrozeNow(string Exe, int Pid, long AtMs, int Ms);

/// <summary>How a window took a question it only has to pass on.</summary>
internal enum WindowAnswer { Answered, NoAnswer, Gone, Unknown }

/// <summary>
/// Whether the app in front answers (R8, approved mock-up 2026-12-14): its window is sent an empty message (WM_NULL, which
/// does nothing) 4 times a second, once a second on battery. One that doesn't come back within a quarter of a second starts
/// a freeze, and it's asked again until it answers. Measured on the user's PC: 240 questions, answered in 0.09 ms in the
/// middle, 31 ms of CPU time in a minute. Needs no admin rights: an empty message gets through to an elevated app too.
///
/// On a thread of its own, since asking a frozen window waits. Not counted: an app still starting, one being debugged, one
/// that went away before it answered (Crashes has those), a PC nobody was using, and time the PC slept through.
/// </summary>
internal sealed class FreezeWatch : IDisposable
{
    internal const int EveryMs = 250, EveryOnBatteryMs = 1000, AnswerMs = 250;

    /// <summary>An app's window often answers nobody while it opens.</summary>
    internal const int StartingMs = 15_000;

    /// <summary>Nobody touched the PC for this long (Windows' own measure of an idle PC): nothing was felt.</summary>
    internal const int AwayMs = 4 * 60_000;

    /// <summary>Not followed past this: a window that never answers again is closed by someone, or stays on record as a crash.</summary>
    internal const int LongestMs = 10 * 60_000;

    private const int KeepMs = 5 * 60_000;

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _stop = new(false);
    private readonly Lock _gate = new();
    private readonly List<FrozeNow> _ended = [];
    private readonly List<FrozeNow> _recent = [];
    private FrozeNow? _now;
    private bool _failed;

    private readonly int _startingMs;
    private readonly Func<uint> _idleMs;

    /// <param name="startingMs">Shorter in tests.</param>
    /// <param name="idleMs">How long nobody has touched the PC; a test says it itself.</param>
    internal FreezeWatch(int startingMs = StartingMs, Func<uint>? idleMs = null)
    {
        _startingMs = startingMs;
        _idleMs = idleMs ?? Win32.IdleMilliseconds;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Freeze watch", Priority = ThreadPriority.Highest };
    }

    public static FreezeWatch Start()
    {
        var watch = new FreezeWatch();
        watch._thread.Start();
        Log.Write("slow", $"Watching whether the app in front answers ({1000 / EveryMs} times a second, once a second on battery)");
        return watch;
    }

    /// <summary>The freezes that ended since the last time (any thread).</summary>
    public List<FrozeNow> Take()
    {
        lock (_gate)
        {
            if (_ended.Count == 0) return [];
            var list = _ended.ToList();
            _ended.Clear();
            return list;
        }
    }

    /// <summary>The freezes since <paramref name="fromMs"/>, the one going on now among them with how long it has been (any thread).</summary>
    public List<FrozeNow> Since(long fromMs)
    {
        lock (_gate)
        {
            var list = _recent.Where(f => f.AtMs + f.Ms >= fromMs).ToList();
            if (_now is { } now && TimeUtil.NowUnixMs() - now.AtMs is var ms && ms >= SlowRules.FreezeMs) list.Add(now with { Ms = (int)Math.Min(ms, int.MaxValue) });
            return list;
        }
    }

    private void Loop()
    {
        while (!_stop.IsSet)
        {
            try
            {
                var window = Win32.GetForegroundWindow();
                if (window != IntPtr.Zero && Ask(window) == WindowAnswer.NoAnswer) Follow(window);
            }
            catch (Exception ex)
            {
                // Said once: it would be said 4 times a second.
                if (!_failed) Log.Error("slow", ex);
                _failed = true;
            }
            _stop.Wait(OnBattery() ? EveryOnBatteryMs : EveryMs);
        }
    }

    private bool _onBattery;
    private long _batteryAt = long.MinValue / 2;

    /// <summary>Asked of Windows every 10 seconds.</summary>
    private bool OnBattery()
    {
        if (Environment.TickCount64 - _batteryAt < 10_000) return _onBattery;
        _batteryAt = Environment.TickCount64;
        return _onBattery = Sensors.SystemState.OnBattery();
    }

    /// <summary>A window that didn't answer, asked until it does.</summary>
    internal void Follow(IntPtr window)
    {
        long at = TimeUtil.NowUnixMs() - AnswerMs;
        long started = Stopwatch.GetTimestamp();
        ulong awake = Awake();
        uint idle = _idleMs();
        Win32.GetWindowThreadProcessId(window, out int pid);
        string? exe = pid > 4 && pid != Environment.ProcessId && Win32.ProcessPath(pid) is { } path ? Path.GetFileName(path) : null;
        string? left = exe is null ? "no app behind the window" : idle >= AwayMs ? "nobody was using the PC" : LeftOut(pid);
        if (left is null) lock (_gate) _now = new FrozeNow(exe!, pid, at, 0);
        try
        {
            var answer = WindowAnswer.NoAnswer;
            double ms = AnswerMs;
            while (answer == WindowAnswer.NoAnswer && ms < LongestMs && !_stop.IsSet)
            {
                // A short rest between: the question itself waits a quarter of a second for its answer.
                _stop.Wait(50);
                answer = Ask(window);
                ms = AnswerMs + Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            }
            if (ms < SlowRules.FreezeMs || left is not null && ms < SlowRules.GameFreezeMs) return;
            // The PC slept in between: the window was as still as everything else.
            double asleep = ms - AnswerMs - (Awake() - awake) / 10_000.0;
            string? why = left ?? (answer != WindowAnswer.Answered ? answer == WindowAnswer.Gone ? "it closed before it answered" : $"it still hadn't answered ({answer})"
                : asleep > 1000 ? "the PC slept in between" : null);
            Log.Write("slow", $"{exe ?? "A window"} didn't answer for {ms / 1000:0.0} s from {DateTimeOffset.FromUnixTimeMilliseconds(at).LocalDateTime:HH:mm:ss}"
                + (why is null ? "" : $"; not kept, {why}"));
            if (why is not null) return;
            var froze = new FrozeNow(exe!, pid, at, (int)ms);
            lock (_gate)
            {
                _ended.Add(froze);
                _recent.Add(froze);
                _recent.RemoveAll(f => f.AtMs + f.Ms < at - KeepMs);
            }
        }
        finally { lock (_gate) _now = null; }
    }

    /// <summary>Why this app's freeze isn't one anyone would call slow, or null.</summary>
    private string? LeftOut(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (DateTime.Now - process.StartTime < TimeSpan.FromMilliseconds(_startingMs)) return "it was still starting";
            if (CheckRemoteDebuggerPresent(process.SafeHandle, out bool debugged) && debugged) return "a debugger had it stopped";
        }
        catch
        {
            // An app whose process can't be opened (an elevated one, without admin rights): its freeze still counts.
        }
        return null;
    }

    /// <summary>Sends the window an empty message and waits <see cref="AnswerMs"/> for it to come back.</summary>
    internal static WindowAnswer Ask(IntPtr window)
    {
        if (SendMessageTimeout(window, 0, IntPtr.Zero, IntPtr.Zero, ErrorOnExit, AnswerMs, out _) != IntPtr.Zero) return WindowAnswer.Answered;
        int error = Marshal.GetLastPInvokeError();
        if (!IsWindow(window)) return WindowAnswer.Gone;
        return error is TimedOut or 0 ? WindowAnswer.NoAnswer : WindowAnswer.Unknown;
    }

    /// <summary>Time the PC has been awake, in 100 ns: it stands still while it sleeps.</summary>
    private static ulong Awake() => QueryUnbiasedInterruptTime(out ulong t) ? t : 0;

    public void Dispose()
    {
        _stop.Set();
        // At most one question's wait.
        if (_thread.IsAlive) _thread.Join(1000);
    }

    private const uint ErrorOnExit = 0x20;
    private const int TimedOut = 1460;

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr w, IntPtr l, uint flags, uint timeoutMs, out IntPtr result);

    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("kernel32.dll")] private static extern bool QueryUnbiasedInterruptTime(out ulong time);
    [DllImport("kernel32.dll")] private static extern bool CheckRemoteDebuggerPresent(Microsoft.Win32.SafeHandles.SafeProcessHandle process, out bool present);
}
