using System.Diagnostics;
using Rigsight.Agent.Frames;
using Rigsight.Agent.Sensors;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.CloseUps;
using Rigsight.Core.Protocol;

namespace Rigsight.Agent.CloseUps;

/// <summary>
/// One close-up from Record to its saved report (issue #20): the two traces on, the game's presents and NVIDIA's clock
/// reasons fed in, stopped by the person, after <see cref="MaxSeconds"/>, or when the game closes; then worked out on a
/// background thread, saved, and said in a notification. Only one at a time. Sampler thread, except the traces' own.
/// </summary>
internal sealed class CloseUpRecorder
{
    public const int MaxSeconds = 5 * 60;

    private static string KernelName => "Rigsight Close-up" + RigsightPaths.InstanceSuffix;
    private static string EventsName => "Rigsight Close-up events" + RigsightPaths.InstanceSuffix;

    private readonly Action<CloseUpState> _changed;
    private readonly Action<CloseUpReport> _saved;
    private readonly Func<long, long, List<(long AtMs, long? Frames, string? Device)>> _sounds;
    private CloseUpCollector? _collector;
    private CloseUpKernelTrace? _kernel;
    private CloseUpEventsTrace? _events;
    private Stopwatch? _clock;
    private TimeSpan _cpuAtStart;
    private double _memPeakMb;
    private ulong _lastReasons = ulong.MaxValue;
    private string? _problem;
    private bool _working;
    private long _lastSaved;

    public CloseUpRecorder(Action<CloseUpState> changed, Action<CloseUpReport> saved, Func<long, long, List<(long, long?, string?)>> sounds)
    {
        _changed = changed;
        _saved = saved;
        _sounds = sounds;
        _lastSaved = CloseUpStore.All().FirstOrDefault()?.StartMs ?? 0;
    }

    public bool Recording => _collector is not null;
    public string? ShortcutTaken { get; set; }
    public string? MarkTaken { get; set; }
    public bool Admin { get; set; }

    public CloseUpState State
    {
        get
        {
            var c = _collector;
            return new CloseUpState
            {
                Recording = c is not null, Working = _working, Game = c?.Capture.GamePid != 0 ? c?.Capture.GameName : null,
                StartedMs = c is null ? 0 : (long)c.Capture.UnixMs(c.Capture.StartQpc), Seconds = (int)(_clock?.Elapsed.TotalSeconds ?? 0),
                MaxSeconds = MaxSeconds, SlowFrames = c?.SlowFrames ?? 0, LongDelays = c?.LongCalls ?? 0, Marks = c?.Marks ?? 0, LastMarkMs = c is null ? 0 : _lastMarkMs,
                LastSaved = _lastSaved, Problem = _problem, Admin = Admin, ShortcutTaken = ShortcutTaken, MarkTaken = MarkTaken,
            };
        }
    }

    /// <summary>Starts one, for <paramref name="game"/> when a game is in front (0: the whole PC).</summary>
    public void Start(int game, string? gameExe, string? gameName, long gameApp, double fpsBefore)
    {
        if (_collector is not null || _working) { _problem = "running"; _changed(State); _problem = null; return; }
        if (!Admin) { _problem = "admin"; _changed(State); return; }
        _problem = null;
        var stopped = CloseUpKernelTrace.StopOthers(KernelName).Concat(CloseUpEventsTrace.StopOthers(EventsName)).ToList();
        if (stopped.Count > 0) Log.Write("closeups", $"Stopped {stopped.Count} close-up trace(s) left by test copies ({string.Join(", ", stopped)})");

        long qpc = Stopwatch.GetTimestamp();
        var capture = new CloseUpCapture
        {
            Frequency = Stopwatch.Frequency, StartQpc = qpc, AnchorQpc = qpc, AnchorUnixMs = TimeUtil.NowUnixMs(),
            GamePid = game, GameName = gameName, GameApp = gameApp, FpsBefore = fpsBefore, GamePath = game != 0 ? Native.Win32.ProcessPath(game) : null,
        };
        if (game != 0) capture.ProcessName[game] = gameExe ?? ExeOf(game) ?? "";
        var collector = new CloseUpCollector(capture);
        _kernel = CloseUpKernelTrace.Start(KernelName, collector);
        if (_kernel is null)
        {
            _problem = "failed";
            Log.Write("closeups", "The close-up didn't start: its kernel trace didn't");
            _changed(State);
            return;
        }
        if (!_kernel.Switches) capture.Missing.Add(CloseUpMissing.Switches);
        if (!_kernel.Samples) capture.Missing.Add(CloseUpMissing.Samples);
        _events = CloseUpEventsTrace.Start(EventsName, collector, game);
        if (_events is null) foreach (var m in new[] { CloseUpMissing.Compiles, CloseUpMissing.Flips, CloseUpMissing.Memory, CloseUpMissing.Input }) capture.Missing.Add(m);
        else foreach (var m in _events.Missing) capture.Missing.Add(m);
        if (game != 0) PresentTrace.CloseUpTap = collector.Present;

        _collector = collector;
        _clock = Stopwatch.StartNew();
        using (var me = Process.GetCurrentProcess()) _cpuAtStart = me.TotalProcessorTime;
        _memPeakMb = 0;
        _lastReasons = ulong.MaxValue;
        Log.Write("closeups", $"Close-up started: {(game != 0 ? $"{gameName} (process {game})" : "the whole PC")}");
        _changed(State);
    }

    /// <summary>Sampler thread, once a second: NVIDIA's reasons, the cost, the limit, the game still there.</summary>
    public void Tick()
    {
        if (_collector is not { } c || _clock is null) return;
        if (NvidiaReasons.Read() is { } reasons && reasons != _lastReasons)
        {
            _lastReasons = reasons;
            c.Point(new CuPoint(Stopwatch.GetTimestamp(), CuPointKind.GpuLimit, 0, (long)Rigsight.Core.Parts.GpuLimits.Of(reasons)));
        }
        using (var me = Process.GetCurrentProcess()) _memPeakMb = Math.Max(_memPeakMb, me.PrivateMemorySize64 / 1048576.0);
        if (_clock.Elapsed.TotalSeconds >= MaxSeconds) Stop(CloseUpEnd.TimeUp);
        else if (c.Capture.GamePid != 0 && !Alive(c.Capture.GamePid)) Stop(CloseUpEnd.GameClosed);
        else if (_kernel is { Ended: true }) Stop(CloseUpEnd.Failed);
        else _changed(State);
    }

    private long _lastMarkMs;

    public void Mark()
    {
        if (_collector is not { } c) return;
        _lastMarkMs = TimeUtil.NowUnixMs();
        c.Point(new CuPoint(Stopwatch.GetTimestamp(), CuPointKind.Mark, 0, 0));
        _changed(State);
    }

    /// <summary>Stops it; the report is worked out and saved on a background thread.</summary>
    public void Stop(CloseUpEnd end = CloseUpEnd.Stopped)
    {
        if (_collector is not { } c) return;
        PresentTrace.CloseUpTap = null;
        long lost = (_kernel?.Lost ?? 0) + (_events?.Lost ?? 0);
        long events = (_kernel?.Events ?? 0) + (_events?.Events ?? 0);
        _kernel?.Dispose();
        _events?.Dispose();
        _kernel = null;
        _events = null;
        var capture = c.Capture;
        capture.EndQpc = Stopwatch.GetTimestamp();
        capture.End = end;
        capture.Lost += lost;
        capture.Events = events;
        double sec = Math.Max(1, _clock?.Elapsed.TotalSeconds ?? 1);
        using (var me = Process.GetCurrentProcess())
            capture.CostCpuPct = (me.TotalProcessorTime - _cpuAtStart).TotalSeconds / sec / Environment.ProcessorCount * 100;
        capture.CostMemoryMb = _memPeakMb;
        if (capture.GamePid != 0 && capture.Presents.Count == 0) capture.Missing.Add(CloseUpMissing.Frames);
        long fromMs = (long)capture.UnixMs(capture.StartQpc), toMs = (long)capture.UnixMs(capture.EndQpc);
        try
        {
            foreach (var (at, frames, device) in _sounds(fromMs, toMs))
                c.Point(new CuPoint(capture.AnchorQpc + (long)((at - capture.AnchorUnixMs) * capture.Frequency / 1000), CuPointKind.SoundLost, 0,
                    frames is long f and > 0 ? Math.Max(1, f / 48) : 10, device));
        }
        catch (Exception ex) { Log.Write("closeups", $"The sound dropouts couldn't be read: {ex.Message}"); }
        _collector = null;
        _clock = null;
        _working = true;
        Log.Write("closeups", $"Close-up stopped ({end}) after {sec:0}s: {events} events, {lost} lost, {capture.CostCpuPct:0.00}% CPU, {capture.CostMemoryMb:0} MB at most; working it out");
        _changed(State);
        Task.Run(() =>
        {
            CloseUpReport report;
            try
            {
                var finished = c.Finish();
                var sw = Stopwatch.StartNew();
                report = CloseUpAnalysis.Make(finished);
                Log.Write("closeups", $"Worked out in {sw.ElapsedMilliseconds} ms: {report.Outcome}, {report.Slow.Count} slow frames, {report.Moments.Count} moments, "
                    + $"{report.Drivers.Count} of Windows' drivers with delays, {finished.Switches.Count} switches, {finished.Samples.Count} samples, {finished.Calls.Count} calls kept");
            }
            catch (Exception ex)
            {
                Log.Error("closeups", ex);
                report = new CloseUpReport { StartMs = fromMs, EndMs = toMs, Game = capture.GamePid != 0 ? capture.GameName : null, End = CloseUpEnd.Failed, Outcome = CloseUpOutcome.Failed };
            }
            try { CloseUpStore.Save(report); }
            catch (Exception ex) { Log.Error("closeups", ex); }
            _lastSaved = report.StartMs;
            _working = false;
            _saved(report);
            _changed(State);
        });
    }

    private static bool Alive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    private static string? ExeOf(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName + ".exe";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }
}
