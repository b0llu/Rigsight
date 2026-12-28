using Rigsight.Agent.Network;
using Rigsight.Agent.Sensors;
using Rigsight.Agent.Storage;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Games;
using Rigsight.Core.Protocol;
using Rigsight.Core.Reports;
using Rigsight.Core.Settings;
using Rigsight.Core.Stability;

namespace Rigsight.Agent.Tracking;

/// <summary>A fan as read with the sensors: its sensor, its name and hardware (for the fans list), and its speed.</summary>
internal readonly record struct FanReading(string Id, string Name, string Hardware, double? Rpm);

/// <summary>
/// Turns raw samples into history: per-minute system summaries, per-hour per-app usage, and
/// sessions. Everything runs on the agent's sampler thread, and data is written once a minute.
/// </summary>
internal sealed partial class Tracker(RigsightDb db, AppResolver apps, Func<DateTimeOffset>? clock = null)
{
    // The time now. Tests pass their own clock, to replay hours of use (and midnights) in moments.
    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.Now);

    /// <summary>
    /// Coming back to an app within this time continues the same session, so alt-tabbing to Discord
    /// mid-match doesn't split one game into many sessions. The other app gets its own session either way.
    /// </summary>
    private const int SessionBreakSeconds = 10 * 60;

    /// <summary>
    /// The frame rate and 1% low of the process in front, or null when nothing measures it. RivaTuner's, while it runs
    /// (the overlay and FPS widgets read the same); a test sets its own.
    /// </summary>
    internal Func<int, (double Fps, double? Low)?> ReadFrames { get; set; } = pid =>
        Widgets.Rtss.ReadFrameStats(pid) is { } f && f.Fps > 0 ? (f.Fps, f.OnePercentLow) : null;

    /// <summary>Whether RivaTuner measures the process's frames (so no frames from it means none drawn); a test sets its own.</summary>
    internal Func<int, bool> FramesMeasured { get; set; } = Widgets.Rtss.IsHooked;

    /// <summary>
    /// Every frame the game in front drew since the last ask (µs each, into the list), and whether some went by unread
    /// (2026-10-25: true lows and stutters, see <see cref="FrameSpread"/>). RivaTuner's; a test sets its own.
    /// </summary>
    internal Func<int, List<uint>, (bool Ok, bool Missed)> ReadNewFrames { get; set; } = (pid, into) => (Widgets.Rtss.ReadNewFrames(pid, into, out var missed), missed);

    /// <summary>Where every frame is kept for 14 days (see <see cref="FrameStore"/>); a test's own folder.</summary>
    internal string? FramesFolder { get; set; }

    private readonly List<uint> _frameBuf = [];
    private readonly StutterFinder _stutters = new();
    private int _stutterPid;

    /// <summary>A game's frames over the minute: their spread and the stutters (at most 300 kept a minute).</summary>
    private sealed class FrameAcc
    {
        public readonly FrameSpread Spread = new();
        public readonly List<Stutter> Stutters = [];
        /// <summary>Seconds that gave frames, and whether Windows dropped some of the trace's events in them (RigSight's own source).</summary>
        public int Seconds;
        public bool Lost;
    }

    private sealed class MinuteAcc
    {
        public double Seconds, Active, Idle;
        public readonly Dictionary<long, double> Foreground = [];
        public int N;

        public double CpuTempSum, GpuTempSum, CpuLoadSum, GpuLoadSum, CpuPowerSum, GpuPowerSum, RamSum, CpuClockSum, GpuClockSum;
        public int CpuTempN, GpuTempN, CpuLoadN, GpuLoadN, CpuPowerN, GpuPowerN, RamN, CpuClockN, GpuClockN;
        /// <summary>Each fan's speed over the minute, by sensor (see <see cref="FanReading"/>).</summary>
        public readonly Dictionary<string, FanAcc> Fans = [];
        public double? CpuTempMax, GpuTempMax, GpuHotMax, GpuMemMax, CpuVoltMax, GpuVoltMax;
        public double? CpuTempMin, GpuTempMin, GpuHotMin, GpuMemMin;
        public double GpuHotSum, GpuMemSum;
        public int GpuHotN, GpuMemN;
        /// <summary>The app working the CPU / GPU hardest in the minute before this minute's hottest reading (null: none clearly).</summary>
        public AppInfo? CpuApp, GpuApp;
        /// <summary>The minute's highest CPU load so far: who to put the minute down to where there is no temperature.</summary>
        public double? CpuLoadMax;
        /// <summary>What every process read and wrote, sample by sample (bytes a second), and the highest of them.</summary>
        public double DiskSum;
        public double? DiskMax, CommitMax, VramTotal;
        public double VramSum;
        public int VramN;
        public int? Battery;
        public bool? OnBattery;
        public double BatteryDrawSum;
        public int BatteryDrawN;
        /// <summary>The game in front's frame rate and 1% low, a reading a second while RivaTuner measured it.</summary>
        public double FpsSum, FpsLowSum;
        public int FpsN, FpsLowN;
        /// <summary>Each game's every frame over the minute, by app (usually one: the game in front).</summary>
        public readonly Dictionary<long, FrameAcc> Frames = [];
        /// <summary>The same from RigSight's own reading of the game's presents (see Tracker.OwnFrames.cs).</summary>
        public readonly Dictionary<long, FrameAcc> OwnFrames = [];
        /// <summary>How many process samples the minute has had, and what each app with something to show added up to over them.</summary>
        public int Samples;
        public readonly Dictionary<string, AppAcc> Apps = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>
        /// Every running app's CPU and GPU time over the minute, by exe (null: one that isn't kept, as a part of Windows
        /// without a file or an app left out), and every process's CPU time together, in 100 ns ticks.
        /// </summary>
        public readonly Dictionary<string, TimeAcc?> Times = new(StringComparer.OrdinalIgnoreCase);
        public long CpuTimeAll;
    }

    /// <summary>One app's times over a minute's process samples (see <see cref="RecordTimes"/>).</summary>
    internal sealed class TimeAcc
    {
        /// <summary>CPU time, GPU time and the CPU time while in front and in use, in 100 ns ticks.</summary>
        public long Cpu, Gpu, FgCpu;
        /// <summary>Seconds in front and in use, seconds running, and its memory (MB) times the seconds it held it.</summary>
        public double FgSec, RunSec, MemMbSec;
        public int Pid;
    }

    /// <summary>One app over a minute's process samples: sums, to be averaged (see <see cref="TopApps"/>).</summary>
    internal sealed class AppAcc
    {
        public double Cpu, Gpu, Mem, Disk;
        public int MemN, Pid;
        /// <summary>The most of the card's own memory the app held at any sample, in MB (null: none, or not known).</summary>
        public double? VramMax;
    }

    private sealed class FanAcc
    {
        public required string Name, Hardware;
        public double Sum, Max;
        public int N;
    }

    private sealed class Session
    {
        public required AppInfo App { get; init; }
        public long Start { get; init; }
        public long LastActive { get; set; }
        public double ActiveSec { get; set; }
        public double? CpuMax { get; set; }
        public double? GpuMax { get; set; }
        /// <summary>Its row in the history, once saved (see <see cref="Tracker.SaveSession"/>).</summary>
        public long? Row { get; set; }
    }

    private sealed class TodayState
    {
        public DateTime Day { get; init; }
        public double OnSec, ActiveSec, IdleSec;
        public readonly Dictionary<long, double> AppSec = [];
        public double? CpuPeak, GpuPeak;
        public long? CpuPeakTime, GpuPeakTime;
        /// <summary>The app working the CPU / GPU hardest just before each peak (null when none clearly was); named
        /// and categorised when asked, so a rename or a new category shows at once.</summary>
        public AppInfo? CpuPeakApp, GpuPeakApp;
        /// <summary>The CPU's busiest minute today (average load, percent), when, and the app doing the work.</summary>
        public double? CpuBusy;
        public long? CpuBusyTime;
        public AppInfo? CpuBusyApp;
    }

    private RigsightSettings _settings = new();
    private MinuteAcc _minute = new();
    private long _minuteTs;
    private readonly Dictionary<(long Hour, long App), AppHour> _deltas = [];
    private readonly Dictionary<long, Session> _sessions = [];
    private readonly Dictionary<long, double> _fullscreenHeavySec = [];
    private TodayState _today = new() { Day = (clock?.Invoke() ?? DateTimeOffset.Now).LocalDateTime.Date };
    private DateTime _lastPrune = DateTime.MinValue;

    private AppInfo? _foreground;

    private bool _present;

    /// <summary>
    /// VR software that runs while a game plays in a headset (SteamVR, Meta's, Virtual Desktop's). The game is played
    /// with the controllers then, which Windows doesn't count as use, and the desktop window can be anything
    /// (2026-10-29: a Titanfall 2 VR session, windowed and with no keyboard or mouse, wasn't recorded).
    /// </summary>
    private static readonly HashSet<string> VrRuntimes = new(StringComparer.OrdinalIgnoreCase)
    {
        "vrserver.exe", "vrcompositor.exe", "OVRServer_x64.exe", "VirtualDesktop.Streamer.exe",
    };

    /// <summary>VR software's own windows: in front on the desktop while the game plays in the headset.</summary>
    private static readonly HashSet<string> VrWindows = new(StringComparer.OrdinalIgnoreCase)
    {
        "vrmonitor.exe", "vrwebhelper.exe", "vrcompositor.exe", "vrserver.exe", "vrdashboard.exe", "OculusClient.exe",
        "VirtualDesktop.Streamer.exe",
    };

    /// <summary>A game this busy on the GPU while VR runs is the one in the headset.</summary>
    private const double VrGameGpu = 10;

    /// <summary>The VR runtime running (null: none), and the game playing in the headset, from the last process sample.</summary>
    private string? _vr;
    private (AppInfo App, int Pid)? _vrGame;

    // What the log last said of the game in front (see LogGame): which game, and whether its time was counted.
    private AppInfo? _loggedGame;
    private bool _loggedCounted;

    /// <summary>The last few minutes, reading by reading, in memory only: what a crash's close-up is cut from (see CloseUpRing).</summary>
    public CloseUpRing Ring { get; } = new();
    // What the ring's next reading carries from the slower reads: the fans (every 10 s), the apps and the drives (every 5 s).
    private List<CloseUpFan>? _ringFans;
    private List<CloseUpApp>? _ringApps;
    private double? _ringDisk;
    // The app in front's own disk use at the last sample (1.23.0: a game's own reads around its stutters).
    private double? _ringFrontDisk;

    // Internet use, by app (see NetTracker): which app each process is, and the bookkeeping.
    private readonly NetApps _netApps = new(apps);
    private readonly NetTracker _net = new(db);

    /// <summary>The internet over the last second: the whole connection's speed and each app's.</summary>
    public NetLive NetNow => _net.Live;

    // What each app reads and writes on each drive (see DiskTracker); processes are named the way the network's are.
    private readonly DiskTracker _disk = new(db);

    /// <summary>The drives as they are now, by their number in Windows → key; true when that changed.</summary>
    public bool SetDiskMap(IReadOnlyDictionary<int, string> numberToKey) => _disk.SetDiskMap(numberToKey);

    /// <summary>The drive numbers with a key.</summary>
    public IEnumerable<int> DiskNumbers => _disk.Disks;

    /// <summary>For the log: bytes on the drives counted and not counted since the last call (see <see cref="DiskTracker.TakeSummary"/>).</summary>
    public (long Counted, long NoProcess, long NoApp, long NoDrive) TakeDiskSummary() => _disk.TakeSummary();
    private double? _lastGpuLoad;

    /// <summary>What each app asked of the CPU and the GPU, sample by sample, over the last <see cref="LoadWindowSeconds"/>.</summary>
    private readonly Queue<LoadSample> _load = new();
    private readonly Dictionary<string, int> _loadPids = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A peak is put down to the app that did the most work in this long before it: heat builds over time.</summary>
    private const int LoadWindowSeconds = 60;

    /// <summary>
    /// One process sample: each app's share of the CPU and of the main GPU (0–100, by exe), everything's CPU added up,
    /// and the GPU's load as its sensor read it then (to tell when the GPU's work can't be put down to the apps seen).
    /// </summary>
    private sealed record LoadSample(long Ts, Dictionary<string, double> Cpu, double CpuAll, Dictionary<string, double> Gpu, double? GpuLoad);

    public ActivityInfo Activity { get; private set; } = new();

    /// <summary>Raised (on the sampler thread) when a session has ended.</summary>
    public event Action<SessionRow, AppInfo>? SessionEnded;

    public void SetSettings(RigsightSettings settings) => _settings = settings;

    public void Initialize() => LoadToday();

    private long NowUnix() => _clock().ToUnixTimeSeconds();
    private DateTime LocalToday => _clock().LocalDateTime.Date;

    /// <summary>Start of the current local hour (as <see cref="TimeUtil.LocalHourStartUnix"/>, on this tracker's clock).</summary>
    private long HourStartUnix()
    {
        var now = _clock();
        var local = now.LocalDateTime;
        return now.ToUnixTimeSeconds() - (local.Minute * 60 + local.Second);
    }

    private bool Paused => _settings.Tracking.IsPaused(NowUnix());

    private bool Excluded(string exe) =>
        _settings.Tracking.ExcludedApps.Any(e => e.Equals(exe, StringComparison.OrdinalIgnoreCase));

    /// <summary>The app's row in the history, or null for one that isn't kept (tracking paused, or the app left out of it).</summary>
    public long? AppIdOf(string exe, int pid) => _cleared || Paused || Excluded(exe) ? null : apps.Get(exe, pid).Id;

    /// <summary>What the person calls the app.</summary>
    public string NameOf(string exe, int pid) => AppResolver.DisplayName(apps.Get(exe, pid), _settings);

    private AppHour Delta(long appId)
    {
        long hour = HourStartUnix();
        if (!_deltas.TryGetValue((hour, appId), out var h))
        {
            h = new AppHour { Ts = hour, AppId = appId };
            _deltas[(hour, appId)] = h;
        }
        return h;
    }

    // ── Samples ───────────────────────────────────────────────────────────

    public void OnActivity(ActivitySample s, double dt)
    {
        long now = NowUnix();
        RollMinute();

        if (Paused)
        {
            FrontGame = default;
            FrontGameApp = null;
            _foreground = null;
            Activity = new ActivityInfo { Paused = true };
            return;
        }

        AppInfo? app = null;
        int pid = s.Pid;
        if (s.Exe is not null && !s.Locked && !Excluded(s.Exe))
            app = apps.Get(s.Exe, s.Pid);
        // In VR the game is in the headset whatever is in front on the desktop: the time is the game's when that is
        // the VR software's own window or the desktop. Any other app in front is someone using it.
        bool vrFront = !s.Locked && _vrGame is { } vg && (s.Exe is null || VrWindows.Contains(s.Exe)) && app != vg.App;
        if (vrFront)
            (app, pid) = _vrGame!.Value;

        bool fullscreenActive = s.Fullscreen && _settings.Tracking.FullscreenCountsAsActive;
        bool inputActive = s.IdleMs < _settings.Tracking.IdleMinutes * 60_000;
        // The game in the headset is being played, keyboard and mouse or not: while it draws frames, when RivaTuner
        // measures it (a headset taken off and left can leave the game running, but most stop drawing then).
        bool vrPlay = !s.Locked && app is not null && _vrGame?.App == app && (!FramesMeasured(pid) || ReadFrames(pid) is not null);
        bool present = !s.Locked && (inputActive || fullscreenActive || vrPlay);
        LogGame(app, s, present, vrFront, inputActive, fullscreenActive, vrPlay);
        FrontGame = app is not null && present && IsGame(app) ? (pid, app.Exe) : default;
        FrontGameApp = FrontGame.Pid != 0 ? app : null;

        _minute.Seconds += dt;
        _today.OnSec += dt;
        if (present)
        {
            _minute.Active += dt;
            _today.ActiveSec += dt;
        }
        else
        {
            _minute.Idle += dt;
            _today.IdleSec += dt;
        }

        if (app is not null)
        {
            var h = Delta(app.Id);
            if (present)
            {
                h.FgSec += dt;
                _minute.Foreground[app.Id] = _minute.Foreground.GetValueOrDefault(app.Id) + dt;
                _today.AppSec[app.Id] = _today.AppSec.GetValueOrDefault(app.Id) + dt;

                if (!_sessions.TryGetValue(app.Id, out var session))
                {
                    session = new Session { App = app, Start = now - (long)dt };
                    _sessions[app.Id] = session;
                    if (IsGame(app)) Log.Write("games", $"Session started: {app.Exe}");
                }
                session.ActiveSec += dt;
                session.LastActive = now;

                LearnGame(app, s.Fullscreen && !vrFront, dt);
                bool rtss = false;
                if (IsGame(app) && ReadFrames(pid) is var (fps, low))
                {
                    _minute.FpsSum += fps;
                    _minute.FpsN++;
                    if (low is double l) { _minute.FpsLowSum += l; _minute.FpsLowN++; }
                    TakeFrames(app, pid);
                    rtss = true;
                }
                if (IsGame(app)) TakeOwnFrames(app, pid, rtss);
            }
            else
            {
                h.IdleSec += dt;
            }
        }

        _foreground = app;
        _present = present;
        Activity = BuildActivity(app, present, s.Fullscreen && !vrFront);
    }

    private bool IsGame(AppInfo app) => AppResolver.Category(app, _settings) == AppCategory.Game;

    /// <summary>Whether a running exe is a game, as the Games library and its category say (sampler thread).</summary>
    internal bool IsGameExe(string exe, int pid) => IsGame(apps.Get(exe, pid));

    /// <summary>
    /// The log's word on the game in front, said once and again only on change: which game, whether its time counts and
    /// why, and what took its place. A session that wasn't recorded is explained by these lines.
    /// </summary>
    private void LogGame(AppInfo? app, ActivitySample s, bool present, bool vrFront, bool inputActive, bool fullscreenActive, bool vrPlay)
    {
        if (app is not null && IsGame(app))
        {
            if (app == _loggedGame && present == _loggedCounted) return;
            string why = present
                ? inputActive ? "keyboard or mouse in use"
                : vrPlay ? $"playing in VR ({_vr})"
                : "it fills the screen"
                : _vrGame?.App == app ? "in the headset but drawing no frames"
                : $"no keyboard or mouse for {_settings.Tracking.IdleMinutes} min and its window doesn't fill the screen";
            string where = vrFront ? $" (in the headset; {s.Exe ?? "the desktop"} is in front on the screen)" : "";
            Log.Write("games", app == _loggedGame
                ? $"{app.Exe}: {(present ? "counted again" : "time not counted")}, {why}"
                : $"{app.Exe} in front{where}: {(present ? "counted" : "time not counted")}, {why}");
            _loggedGame = app;
            _loggedCounted = present;
        }
        else if (_loggedGame is not null)
        {
            string instead = s.Locked ? "the PC is locked" : app is not null ? $"{app.Exe} is" : s.Exe is not null ? $"{s.Exe} is" : "the desktop is";
            Log.Write("games", $"{_loggedGame.Exe} no longer in front: {instead}");
            _loggedGame = null;
        }
    }

    /// <summary>
    /// The game in front's frames since the last second: into the minute's spread, through the stutter finder, and kept
    /// for 14 days. Frames after a gap (the game was behind another window, RivaTuner's ring came round) aren't joined to
    /// the ones before: that batch only starts the count again.
    /// </summary>
    private void TakeFrames(AppInfo app, int pid)
    {
        var (ok, missed) = ReadNewFrames(pid, _frameBuf);
        if (!ok) return;
        if (pid != _stutterPid || missed)
        {
            _stutterPid = pid;
            _stutters.Reset();
            if (missed) return;
        }
        if (_frameBuf.Count == 0) return;
        long endMs = _clock().ToUnixTimeMilliseconds();
        if (!_minute.Frames.TryGetValue(app.Id, out var acc)) _minute.Frames[app.Id] = acc = new FrameAcc();
        _frameExes[app.Id] = app.Exe;
        foreach (var us in _frameBuf) acc.Spread.Add(us);
        _stutters.Feed(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_frameBuf), endMs, acc.Stutters, 300);
        FrameStore.Append(app.Id, endMs, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_frameBuf), FramesFolder);
    }

    /// <summary>Fullscreen + heavy GPU use of its own for a couple of minutes means it's almost certainly a game.</summary>
    private void LearnGame(AppInfo app, bool fullscreen, double dt)
    {
        if (app.AutoCategory != AppCategory.Other || !fullscreen || _lastGpuLoad is not >= 40 || !IsItsWork(app)) return;
        double sec = _fullscreenHeavySec.GetValueOrDefault(app.Id) + dt;
        _fullscreenHeavySec[app.Id] = sec;
        if (sec >= 120)
        {
            apps.MarkAsGame(app);
            Log.Write("tracker", $"Detected {app.Exe} as a game.");
        }
    }

    /// <summary>
    /// Whether the GPU's load can be this app's: an overlay fills the screen too, over the game doing the work (Exiled
    /// Exchange 2 over Path of Exile 2, 2026-12-28). Not its work when another app does more of it, or when a known game
    /// runs and this app does next to none. An app Windows can't read (anti-cheat hides it) still counts with no game
    /// running; a launcher's share is the hidden game's own (see <see cref="GameWork"/>).
    /// </summary>
    private bool IsItsWork(AppInfo app)
    {
        double own = _gpuByExe.GetValueOrDefault(app.Exe);
        foreach (var (exe, share) in _gpuByExe)
            if (share >= OthersWork && share > own && apps.Known(exe) is var other && (other is null || AppResolver.Category(other, _settings) != AppCategory.Launcher)) return false;
        return own >= OwnWork || !_gameRuns;
    }

    /// <summary>Another app this busy on the GPU (%) is the one working it; under the second, an app isn't working it at all.</summary>
    private const double OthersWork = 20, OwnWork = 5;

    /// <summary>Each app's share of the GPU at the last process sample, by exe, and whether a known game was running.</summary>
    private Dictionary<string, double> _gpuByExe = new(StringComparer.OrdinalIgnoreCase);
    private bool _gameRuns;

    private ActivityInfo BuildActivity(AppInfo? app, bool present, bool fullscreen)
    {
        if (app is null) return new ActivityInfo { Present = present, Fullscreen = fullscreen };
        _sessions.TryGetValue(app.Id, out var session);
        return new ActivityInfo
        {
            Exe = app.Exe,
            Name = AppResolver.DisplayName(app, _settings),
            Path = app.Path,
            Category = AppResolver.Category(app, _settings),
            Present = present,
            Fullscreen = fullscreen,
            SessionStart = session?.Start ?? 0,
            SessionActiveSec = session?.ActiveSec ?? 0,
            SessionCpuMax = session?.CpuMax,
            SessionGpuMax = session?.GpuMax,
            VramMb = _vramByExe?.TryGetValue(app.Exe, out var vram) == true ? Math.Round(vram) : null,
        };
    }

    /// <summary>Each app's own GPU memory at the last process sample (MB), by exe; null before the first.</summary>
    private Dictionary<string, double>? _vramByExe;

    public void OnSensors(KeyValues k)
    {
        _lastGpuLoad = k.GpuLoad;
        if (Paused) return;
        AddToRing(k);

        var m = _minute;
        m.N++;
        Acc(k.CpuTemp, ref m.CpuTempSum, ref m.CpuTempN);
        Acc(k.GpuTemp, ref m.GpuTempSum, ref m.GpuTempN);
        Acc(k.CpuLoad, ref m.CpuLoadSum, ref m.CpuLoadN);
        Acc(k.GpuLoad, ref m.GpuLoadSum, ref m.GpuLoadN);
        Acc(k.CpuPower, ref m.CpuPowerSum, ref m.CpuPowerN);
        Acc(k.GpuPower, ref m.GpuPowerSum, ref m.GpuPowerN);
        Acc(k.RamUsed, ref m.RamSum, ref m.RamN);
        Acc(k.CpuClock, ref m.CpuClockSum, ref m.CpuClockN);
        Acc(k.GpuClock, ref m.GpuClockSum, ref m.GpuClockN);
        Acc(k.GpuHotSpot, ref m.GpuHotSum, ref m.GpuHotN);
        Acc(k.GpuMemJunction, ref m.GpuMemSum, ref m.GpuMemN);
        // The minute's hottest reading so far: note who was working that part hardest just before it.
        if (k.CpuTemp is double cpuNow && (m.CpuTempMax is null || cpuNow > m.CpuTempMax)) m.CpuApp = Busiest(Load.Cpu);
        // No CPU temperature (a standard account): the minute goes to who was working the CPU at its busiest reading.
        if (Account.Kind == AccountKind.Standard && k.CpuTemp is null && k.CpuLoad is double loadNow && (m.CpuLoadMax is null || loadNow > m.CpuLoadMax)) m.CpuApp = Busiest(Load.Cpu);
        m.CpuLoadMax = Max(m.CpuLoadMax, k.CpuLoad);
        if (k.GpuTemp is double gpuNow && (m.GpuTempMax is null || gpuNow > m.GpuTempMax)) m.GpuApp = Busiest(Load.Gpu);
        m.CpuTempMax = Max(m.CpuTempMax, k.CpuTemp);
        m.GpuTempMax = Max(m.GpuTempMax, k.GpuTemp);
        m.CpuTempMin = Min(m.CpuTempMin, k.CpuTemp);
        m.GpuTempMin = Min(m.GpuTempMin, k.GpuTemp);
        m.GpuHotMax = Max(m.GpuHotMax, k.GpuHotSpot);
        m.GpuMemMax = Max(m.GpuMemMax, k.GpuMemJunction);
        m.GpuHotMin = Min(m.GpuHotMin, k.GpuHotSpot);
        m.GpuMemMin = Min(m.GpuMemMin, k.GpuMemJunction);
        m.CpuVoltMax = Max(m.CpuVoltMax, k.CpuVoltage);
        m.GpuVoltMax = Max(m.GpuVoltMax, k.GpuVoltage);
        m.CommitMax = Max(m.CommitMax, k.CommitPct);
        Acc(k.GpuVramUsed, ref m.VramSum, ref m.VramN);
        if (k.GpuVramTotal is double vramTotal) m.VramTotal = vramTotal;
        if (k.Battery is int charge) m.Battery = charge;
        if (k.OnBattery is bool onBattery) m.OnBattery = (m.OnBattery ?? false) || onBattery;
        Acc(k.BatteryDraw, ref m.BatteryDrawSum, ref m.BatteryDrawN);

        // Today's peaks: every reading, whether or not anyone is at the PC, as the minutes keep them, so Home says what
        // the reports and the Temperatures page say for today. Put down to the app that was doing the work (the one the
        // minute's row keeps), not the window in front, which often isn't what made the heat.
        if (k.CpuTemp is double c && (_today.CpuPeak is null || c > _today.CpuPeak))
        {
            _today.CpuPeak = c;
            _today.CpuPeakTime = NowUnix();
            _today.CpuPeakApp = m.CpuApp;
        }
        if (k.GpuTemp is double g && (_today.GpuPeak is null || g > _today.GpuPeak))
        {
            _today.GpuPeak = g;
            _today.GpuPeakTime = NowUnix();
            _today.GpuPeakApp = m.GpuApp;
        }

        // Attribute readings to whatever is in front while the user is actually using it.
        var app = _foreground;
        if (app is null || !_present) return;

        var h = Delta(app.Id);
        if (k.CpuTemp is double ct) { h.CpuTempSum += ct; h.CpuTempN++; h.CpuTempMax = Max(h.CpuTempMax, ct); }
        if (k.GpuTemp is double gt) { h.GpuTempSum += gt; h.GpuTempN++; h.GpuTempMax = Max(h.GpuTempMax, gt); }
        if (k.GpuLoad is double gl) { h.GpuLoadSum += gl; h.GpuLoadN++; }
        h.GpuHotMax = Max(h.GpuHotMax, k.GpuHotSpot);
        h.CpuPowerMax = Max(h.CpuPowerMax, k.CpuPower);
        h.GpuPowerMax = Max(h.GpuPowerMax, k.GpuPower);
        h.CpuVoltMax = Max(h.CpuVoltMax, k.CpuVoltage);
        h.GpuVoltMax = Max(h.GpuVoltMax, k.GpuVoltage);

        if (_sessions.TryGetValue(app.Id, out var session))
        {
            session.CpuMax = Max(session.CpuMax, k.CpuTemp);
            session.GpuMax = Max(session.GpuMax, k.GpuTemp);
        }

    }

    private string? NameOf(AppInfo? app) => app is null ? null : AppResolver.DisplayName(app, _settings);

    /// <summary>This reading, with the last fans, apps, drives and network carried to it, into the ring.</summary>
    private void AddToRing(KeyValues k)
    {
        static double? R(double? v, int digits = 1) => v is double x && double.IsFinite(x) ? Math.Round(x, digits) : null;
        var net = _net.Live;
        bool netNow = net.Time >= NowUnix() - 5;
        Ring.Add(new CloseUpPoint
        {
            T = _clock().ToUnixTimeMilliseconds(),
            CpuTemp = R(k.CpuTemp), GpuTemp = R(k.GpuTemp), GpuHot = R(k.GpuHotSpot),
            CpuLoad = R(k.CpuLoad, 0), GpuLoad = R(k.GpuLoad, 0), CpuPower = R(k.CpuPower, 0), GpuPower = R(k.GpuPower, 0),
            Ram = R(k.RamUsed, 2), Commit = R(k.CommitPct, 0), Vram = R(k.GpuVramUsed, 0), VramTotal = R(k.GpuVramTotal, 0),
            Disk = R(_ringDisk, 0), Down = netNow ? Math.Round(net.Down) : null, Up = netNow ? Math.Round(net.Up) : null,
            Battery = k.Battery, OnBattery = k.OnBattery,
            Front = _foreground?.Id, Here = _present, FrontDisk = R(_ringFrontDisk, 0),
            Fans = _ringFans, Apps = _ringApps,
        });
    }

    /// <summary>
    /// How many apps each reading in the ring carries for the CPU, the GPU and memory, and the least each must be doing:
    /// the leasts the hour's totals and the minute's apps note an app at, so the ring never adds an app to the history
    /// that wouldn't be there anyway.
    /// </summary>
    internal const int RingCpu = 3, RingGpu = 2, RingMem = 3;
    internal const double RingLeastCpu = LeastCpu, RingLeastGpu = LeastGpu, RingLeastMemMb = LeastMemMb;

    /// <summary>The apps doing the most in this sample, for the ring's next readings.</summary>
    private void RingApps(ProcessSnapshot snapshot)
    {
        _ringDisk = snapshot.Disk;
        _ringFrontDisk = _foreground is { } front && snapshot.Apps.TryGetValue(front.Exe, out var fu) ? fu.Disk : null;
        var all = snapshot.Apps.Values.Where(u => Nameable(u.Exe))
            .Select(u => (Usage: u, Gpu: snapshot.Gpu.GetValueOrDefault(u.Exe))).ToList();
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in all.Where(a => a.Usage.Cpu >= RingLeastCpu).OrderByDescending(a => a.Usage.Cpu).Take(RingCpu)) keep.Add(a.Usage.Exe);
        foreach (var a in all.Where(a => a.Gpu >= RingLeastGpu).OrderByDescending(a => a.Gpu).Take(RingGpu)) keep.Add(a.Usage.Exe);
        foreach (var a in all.Where(a => a.Usage.MemMB >= RingLeastMemMb).OrderByDescending(a => a.Usage.MemMB).Take(RingMem)) keep.Add(a.Usage.Exe);
        _ringApps = [.. all.Where(a => keep.Contains(a.Usage.Exe)).OrderByDescending(a => a.Usage.Cpu)
            .Select(a => new CloseUpApp(apps.Get(a.Usage.Exe, a.Usage.FirstPid).Id, Math.Round(a.Usage.Cpu, 1), Math.Round(a.Gpu, 1), Math.Round(a.Usage.MemMB)))];
    }

    private enum Load { Cpu, Gpu }

    /// <summary>The least an app must average over the minute (% of the CPU / GPU) to be named for a peak…</summary>
    internal const double MinCpuShare = 5, MinGpuShare = 10;

    /// <summary>…and the least part of all the work there was that it must have done.</summary>
    internal const double MinShareOfAll = 0.3;

    /// <summary>
    /// The app that did clearly the most of the CPU's (or GPU's) work over the last minute, or null when none did: the
    /// load was light, shared out between apps, or (for the GPU) mostly done by something whose use can't be read, a
    /// game with anti-cheat, say. Naming nobody beats naming the wrong app.
    /// </summary>
    private AppInfo? Busiest(Load kind)
    {
        if (_load.Count == 0) return null;
        var total = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var sample in _load)
            foreach (var (exe, share) in kind == Load.Cpu ? sample.Cpu : sample.Gpu)
                total[exe] = total.GetValueOrDefault(exe) + share;
        if (total.Count == 0) return null;

        var ranked = total.OrderByDescending(kv => kv.Value).Take(2).ToList();
        string exeTop = ranked[0].Key;
        double top = ranked[0].Value / _load.Count, second = ranked.Count > 1 ? ranked[1].Value / _load.Count : 0;
        // All the work there was: every process's CPU, or the GPU's own load as its sensor read it (now too, which
        // is all there is just after starting).
        double all = kind == Load.Cpu
            ? _load.Average(s => s.CpuAll)
            : _load.Select(s => s.GpuLoad).Append(_lastGpuLoad).OfType<double>().DefaultIfEmpty(0).Average();
        bool clear = top >= (kind == Load.Cpu ? MinCpuShare : MinGpuShare) && top >= second * 1.5 && top >= all * MinShareOfAll;
        if (!clear || !Nameable(exeTop)) return null;
        var found = apps.Get(exeTop, _loadPids.GetValueOrDefault(exeTop));
        // A launcher on top of the GPU while a game is in front: the game's work, hidden by its anti-cheat.
        return kind == Load.Gpu ? GameWork.GpuApp(found, _foreground, CategoryOf) : found;
    }

    /// <summary>Whether VR software runs, and the game in the headset: the running game working the GPU hardest.</summary>
    private void FindVrGame(ProcessSnapshot snapshot)
    {
        string? vr = snapshot.Apps.Keys.FirstOrDefault(VrRuntimes.Contains);
        (AppInfo App, int Pid)? game = null;
        if (vr is not null)
        {
            var known = apps.All.ToDictionary(a => a.Exe, StringComparer.OrdinalIgnoreCase);
            var best = snapshot.Gpu
                .Where(g => g.Value >= VrGameGpu && !Excluded(g.Key) && snapshot.Apps.ContainsKey(g.Key)
                            && known.TryGetValue(g.Key, out var a) && IsGame(a) && !VrWindows.Contains(g.Key) && !VrRuntimes.Contains(g.Key))
                .OrderByDescending(g => g.Value)
                .Select(g => g.Key)
                .FirstOrDefault();
            if (best is not null) game = (known[best], snapshot.Apps[best].FirstPid);
            // A loading screen or a menu works the GPU less: the game stays the one in the headset while it runs.
            else if (_vrGame is { } current && snapshot.Apps.TryGetValue(current.App.Exe, out var still)) game = (current.App, still.FirstPid);
        }

        if (vr != _vr)
            Log.Write("games", vr is not null
                ? $"VR running ({vr}): a game playing in the headset counts as played without keyboard or mouse"
                : $"VR stopped ({_vr})");
        if (vr is not null && game?.App != _vrGame?.App)
            Log.Write("games", game is { } g2
                ? $"In the headset: {g2.App.Exe} ({snapshot.Gpu.GetValueOrDefault(g2.App.Exe):0}% of the GPU)"
                : snapshot.Gpu.Count == 0 ? "No game in the headset found: each app's GPU use can't be read"
                : $"No game in the headset now (no game running uses {VrGameGpu:0}% of the GPU or more)");
        _vr = vr;
        _vrGame = game;
    }

    // Not Windows' own parts without a file ("System", "Memory Compression"), apps left out of tracking, or Rigsight.
    private bool Nameable(string exe) =>
        exe.Contains('.') && !Excluded(exe) && !exe.Equals(RigsightPaths.AgentExe, StringComparison.OrdinalIgnoreCase);

    public void OnProcesses(ProcessSnapshot snapshot, Dictionary<string, WindowState> windows, double dt)
    {
        // An app that is no longer running has finished its session right now (don't wait for the gap).
        foreach (var session in _sessions.Values.ToList())
            if (!snapshot.Apps.ContainsKey(session.App.Exe)) CloseSession(session, "it closed");

        FindVrGame(snapshot);
        _netApps.Prune(snapshot.PidToExe);
        // The app in front's own GPU memory for the GPU page (1.23.0): this sample's map, kept until the next (no copy).
        _vramByExe = snapshot.GpuMemMb;
        _gpuByExe = snapshot.Gpu;
        _gameRuns = snapshot.Apps.Keys.Any(exe => apps.Known(exe) is { } a && IsGame(a));
        if (Paused) return;
        RecordLoad(snapshot);
        RecordMinute(snapshot);
        RecordTimes(snapshot, dt);
        RingApps(snapshot);

        // Open-but-not-in-front time.
        foreach (var (exe, state) in windows)
        {
            if (Excluded(exe) || (_foreground is not null && _foreground.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase))) continue;
            var app = apps.Get(exe, snapshot.Apps.TryGetValue(exe, out var u) ? u.FirstPid : 0);
            var h = Delta(app.Id);
            if (state.AnyVisible) h.BgSec += dt;
            else if (state.AnyMinimized) h.MinSec += dt;
        }

        // Resource use of apps that matter (windowed, memory-heavy or busy).
        foreach (var usage in snapshot.Apps.Values)
        {
            if (!usage.Exe.Contains('.') || Excluded(usage.Exe) || usage.Exe.Equals(RigsightPaths.AgentExe, StringComparison.OrdinalIgnoreCase)) continue;
            bool interesting = windows.ContainsKey(usage.Exe) || usage.MemMB >= 150 || usage.Cpu >= 2;
            if (!interesting) continue;

            var app = apps.Get(usage.Exe, usage.FirstPid);
            var h = Delta(app.Id);
            h.CpuSum += usage.Cpu;
            h.CpuN++;
            h.CpuMax = Max(h.CpuMax, usage.Cpu);
            h.MemSum += usage.MemMB;
            h.MemN++;
            h.MemMax = Max(h.MemMax, usage.MemMB);
        }
    }

    /// <summary>The least an app must be doing in a sample (% of the CPU or GPU, MB of memory, bytes a second) to be kept for the minute at all.</summary>
    private const double KeepCpu = 0.5, KeepGpu = 1, KeepMemMb = 150, KeepDisk = 100_000, KeepVramMb = 100;

    /// <summary>
    /// Adds this sample to the minute: what the drives were doing, and each app with something to show. The samples
    /// are taken anyway (for the hour's totals and for <see cref="Busiest"/>): this keeps what they said per minute.
    /// </summary>
    private void RecordMinute(ProcessSnapshot snapshot)
    {
        var m = _minute;
        m.Samples++;
        m.DiskSum += snapshot.Disk;
        m.DiskMax = Max(m.DiskMax, snapshot.Disk);
        foreach (var usage in snapshot.Apps.Values)
        {
            double gpu = snapshot.Gpu.GetValueOrDefault(usage.Exe);
            double? vram = snapshot.GpuMemMb.TryGetValue(usage.Exe, out var held) ? held : null;
            if (usage.Cpu < KeepCpu && gpu < KeepGpu && usage.MemMB < KeepMemMb && usage.Disk < KeepDisk && vram is not >= KeepVramMb) continue;
            // Not Windows' own parts without a file, apps the user left out of tracking, or Rigsight.
            if (!Nameable(usage.Exe)) continue;
            if (!m.Apps.TryGetValue(usage.Exe, out var acc)) m.Apps[usage.Exe] = acc = new AppAcc();
            acc.Cpu += usage.Cpu;
            acc.Gpu += gpu;
            acc.Mem += usage.MemMB;
            acc.MemN++;
            acc.Disk += usage.Disk;
            acc.Pid = usage.FirstPid;
            acc.VramMax = Max(acc.VramMax, vram);
        }
    }

    /// <summary>
    /// Adds this sample's CPU and GPU time to the minute, for every app running (the per-app CPU time of the Processes
    /// page and the Apps page): one dictionary entry per app, from figures the sample has already worked out.
    /// </summary>
    private void RecordTimes(ProcessSnapshot snapshot, double dt)
    {
        var m = _minute;
        m.CpuTimeAll += snapshot.CpuTime;
        string? front = _present ? _foreground?.Exe : null;
        foreach (var usage in snapshot.Apps.Values)
        {
            if (!m.Times.TryGetValue(usage.Exe, out var t))
                m.Times[usage.Exe] = t = Nameable(usage.Exe) ? new TimeAcc() : null;
            if (t is null) continue;
            t.Cpu += usage.CpuTime;
            t.Gpu += snapshot.GpuTime.GetValueOrDefault(usage.Exe);
            t.RunSec += dt;
            t.MemMbSec += usage.MemMB * dt;
            t.Pid = usage.FirstPid;
            if (front is not null && front.Equals(usage.Exe, StringComparison.OrdinalIgnoreCase))
            {
                t.FgCpu += usage.CpuTime;
                t.FgSec += dt;
            }
        }
    }

    /// <summary>
    /// The least CPU or GPU time (ms) in a minute for an app with no record yet to get one here: the apps list keeps the
    /// apps worth naming, not every small helper that wakes now and then.
    /// </summary>
    internal const long NewAppTimeMs = 1000;

    /// <summary>Writes the minute's times (see <see cref="RecordTimes"/>) into the hour <paramref name="hour"/> and its day, in milliseconds.</summary>
    private void WriteTimes(MinuteAcc m, long hour)
    {
        static long Ms(long ticks) => (ticks + 5_000) / 10_000;
        if (m.CpuTimeAll > 0) db.AddAppCpuUse(new AppCpuUse(hour, AppCpuUse.AllApps, Ms(m.CpuTimeAll)));
        foreach (var (exe, t) in m.Times)
        {
            if (t is null) continue;
            var use = new AppCpuUse(hour, 0, Ms(t.Cpu), Ms(t.Gpu), Ms(t.FgCpu), (long)Math.Round(t.FgSec), (long)Math.Round(t.RunSec),
                (long)Math.Round(t.MemMbSec));
            if (use is { CpuMs: 0, GpuMs: 0, RunSec: 0 }) continue;
            var app = apps.Known(exe) ?? (use.CpuMs >= NewAppTimeMs || use.GpuMs >= NewAppTimeMs ? apps.Get(exe, t.Pid) : null);
            if (app is not null) db.AddAppCpuUse(use with { App = app.Id });
        }
    }

    /// <summary>
    /// The video memory the minute's app in front held itself (its most at any sample, MB): a game's own share of the
    /// card, where the minute's VramUsed is every app's together. Null when it held none or Windows couldn't say.
    /// </summary>
    private double? FrontVram(MinuteAcc m)
    {
        if (m.Foreground.Count == 0) return null;
        long front = m.Foreground.MaxBy(kv => kv.Value).Key;
        foreach (var (exe, acc) in m.Apps)
            if (acc.VramMax is double v && apps.Get(exe, acc.Pid).Id == front) return v;
        return null;
    }

    /// <summary>How many apps a minute keeps for each thing, and the least each must average to be one of them.</summary>
    internal const int TopCpu = 3, TopGpu = 2, TopMem = 3, TopDisk = 2;
    // The CPU's least is the one an app is noted at for the hour's totals (see OnProcesses): keeping a minute's apps
    // adds nobody to the list of apps for CPU work that wouldn't be there anyway.
    internal const double LeastCpu = 2, LeastGpu = 5, LeastMemMb = 300, LeastDisk = 1_048_576;

    /// <summary>
    /// The apps a minute keeps: the three hardest on the CPU, the two hardest on the GPU, the three with the most
    /// memory and the two reading and writing the most, each only if it was doing something worth naming. Their CPU,
    /// GPU and drive figures are averages over all the minute's samples (an app that ran for half of it counts for
    /// half); memory over the samples it was there for. By exe, with the process to find its name by.
    /// </summary>
    internal static List<(string Exe, int Pid, double Cpu, double Gpu, double MemMb, double Disk)> TopApps(IReadOnlyDictionary<string, AppAcc> apps, int samples)
    {
        if (samples <= 0 || apps.Count == 0) return [];
        var all = apps.Select(a => (Exe: a.Key, a.Value.Pid, Cpu: a.Value.Cpu / samples, Gpu: a.Value.Gpu / samples,
            MemMb: a.Value.MemN > 0 ? a.Value.Mem / a.Value.MemN : 0, Disk: a.Value.Disk / samples)).ToList();
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in all.Where(a => a.Cpu >= LeastCpu).OrderByDescending(a => a.Cpu).Take(TopCpu)) keep.Add(a.Exe);
        foreach (var a in all.Where(a => a.Gpu >= LeastGpu).OrderByDescending(a => a.Gpu).Take(TopGpu)) keep.Add(a.Exe);
        foreach (var a in all.Where(a => a.MemMb >= LeastMemMb).OrderByDescending(a => a.MemMb).Take(TopMem)) keep.Add(a.Exe);
        foreach (var a in all.Where(a => a.Disk >= LeastDisk).OrderByDescending(a => a.Disk).Take(TopDisk)) keep.Add(a.Exe);
        return [.. all.Where(a => keep.Contains(a.Exe)).OrderByDescending(a => a.Cpu)];
    }

    /// <summary>Keeps each app's CPU and GPU share from this sample, for <see cref="Busiest"/>.</summary>
    private void RecordLoad(ProcessSnapshot snapshot)
    {
        long now = NowUnix();
        while (_load.Count > 0 && _load.Peek().Ts <= now - LoadWindowSeconds) _load.Dequeue();

        // Only apps doing real work are kept (a handful per sample): the rest can't be the one named anyway.
        var cpu = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        double cpuAll = 0;
        foreach (var usage in snapshot.Apps.Values)
        {
            cpuAll += usage.Cpu;
            if (usage.Cpu < 1) continue;
            cpu[usage.Exe] = usage.Cpu;
            _loadPids[usage.Exe] = usage.FirstPid;
        }
        var gpu = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (exe, share) in snapshot.Gpu)
        {
            if (share < 1) continue;
            gpu[exe] = share;
            if (snapshot.Apps.TryGetValue(exe, out var usage)) _loadPids[exe] = usage.FirstPid;
        }
        _load.Enqueue(new LoadSample(now, cpu, Math.Min(100, cpuAll), gpu, _lastGpuLoad));
        if (_loadPids.Count > 500) _loadPids.Clear();
    }

    /// <summary>Every fan's speed, read with the sensors: kept per minute (averaged and the highest).</summary>
    public void OnFans(IReadOnlyList<FanReading> fans)
    {
        if (Paused) return;
        var m = _minute;
        _ringFans = [.. fans.Where(f => f.Rpm is double r && double.IsFinite(r) && r >= 0).Select(f => new CloseUpFan(f.Name, (int)Math.Round(f.Rpm!.Value)))];
        foreach (var f in fans)
        {
            if (f.Rpm is not double rpm || !double.IsFinite(rpm) || rpm < 0) continue;
            if (!m.Fans.TryGetValue(f.Id, out var acc)) m.Fans[f.Id] = acc = new FanAcc { Name = f.Name, Hardware = f.Hardware };
            acc.Sum += rpm;
            acc.N++;
            acc.Max = Math.Max(acc.Max, rpm);
        }
    }

    /// <summary>
    /// What each process sent and received over the last second (<paramref name="seconds"/>), from the network trace;
    /// <paramref name="running"/> names the processes (the last process sample's).
    /// </summary>
    public void OnNetwork(Dictionary<int, NetCounts> byPid, IReadOnlyDictionary<int, string> running, double seconds)
    {
        if (Paused) return;
        var counts = new List<(AppInfo? App, NetCounts Counts)>(byPid.Count);
        foreach (var (pid, c) in byPid)
        {
            if (c.IsEmpty) continue;
            var app = _netApps.Of(pid, running, Excluded);
            // Apps left out of tracking still use the internet: their bytes count in the totals, under no name.
            if (app is not null && Excluded(app.Exe)) app = null;
            counts.Add((app, c));
        }
        bool gameInFront = _foreground is not null && _present && AppResolver.Category(_foreground, _settings) == AppCategory.Game;
        _net.OnSecond(NowUnix(), counts, seconds, _foreground, _present, gameInFront, a => AppResolver.DisplayName(a, _settings));
    }

    /// <summary>
    /// Without each app's use (no admin rights): what the whole PC moved through its network cards, kept in the totals
    /// under no app's name, the way an untracked app's bytes are.
    /// </summary>
    public void OnNetworkTotal(long down, long up, double seconds)
    {
        if (Paused) return;
        _net.OnSecond(NowUnix(), [(null, new NetCounts { Down = down, Up = up })], seconds, _foreground, _present, gameInFront: false,
            a => AppResolver.DisplayName(a, _settings), wholePc: true);
    }

    /// <summary>
    /// What each process read and wrote on each drive over the last second, from the disk trace; <paramref name="running"/>
    /// names the processes (the last process sample's). The system process is Windows' own app ("System"), whose disk
    /// use is what the file cache did for the apps; apps left out of tracking get no record.
    /// </summary>
    /// <returns>The processes that aren't games, whose reads needn't be told apart (see <see cref="ReadAreas"/>); null while tracking is paused.</returns>
    public IReadOnlyCollection<int>? OnDisk(Dictionary<DiskIoKey, DiskCounts> byPidAndDisk, IReadOnlyDictionary<int, string> running)
    {
        if (Paused) return null;
        var counts = new List<(int, AppInfo?, bool, int, DiskCounts)>(byPidAndDisk.Count);
        var notGames = new HashSet<int>();
        foreach (var (key, c) in byPidAndDisk)
        {
            if (c.IsEmpty) continue;
            AppInfo? app = null;
            if (!DiskTracker.NoProcess(key.Pid))
            {
                app = _netApps.Of(key.Pid, running, Excluded);
                if (app is not null && Excluded(app.Exe)) app = null;
            }
            bool game = app is not null && IsGame(app);
            // A process nobody could name yet may be a game that just started: it's asked about again next second.
            if (!game && (app is not null || running.ContainsKey(key.Pid))) notGames.Add(key.Pid);
            counts.Add((key.Pid, app, game, key.Disk, c));
        }
        _disk.OnSecond(counts);
        return notGames;
    }

    /// <summary>For the log: the games' reads told apart since the last call (see <see cref="DiskTracker.TakeGameReads"/>).</summary>
    public (long First, long Again, long Untold) TakeGameReads() => _disk.TakeGameReads();

    /// <summary>
    /// The apps that moved the most on each drive in these counts (the Storage page's hover, only while it's open): named
    /// as everywhere else, the ones left out of tracking not at all. Bytes, most first, at most <paramref name="most"/> a drive.
    /// </summary>
    public Dictionary<int, List<(string Exe, string Name, string? Path, long Bytes)>> DiskAppsNow(Dictionary<DiskIoKey, DiskCounts> byPidAndDisk, IReadOnlyDictionary<int, string> running, int most)
    {
        var sums = new Dictionary<(int Disk, long App), (AppInfo App, long Bytes)>();
        if (Paused) return [];
        foreach (var (key, c) in byPidAndDisk)
        {
            if (c.IsEmpty || DiskTracker.NoProcess(key.Pid)) continue;
            if (_netApps.Of(key.Pid, running, Excluded) is not { } app || Excluded(app.Exe)) continue;
            sums[(key.Disk, app.Id)] = (app, (sums.TryGetValue((key.Disk, app.Id), out var sum) ? sum.Bytes : 0) + c.Total);
        }
        return sums.GroupBy(s => s.Key.Disk).ToDictionary(g => g.Key, g => g.Select(s => s.Value).OrderByDescending(s => s.Bytes).Take(most)
            .Select(s => (s.App.Exe, AppResolver.DisplayName(s.App, _settings), s.App.Path, s.Bytes)).ToList());
    }

    /// <summary>A time the internet dropped (see ConnectionWatch).</summary>
    public void OnDrop(NetDrop drop)
    {
        if (Paused) return;
        try { db.InsertNetDrop(drop); }
        catch (Exception ex) { Log.Error("network", ex); }
    }

    // ── Persistence ───────────────────────────────────────────────────────

    private void RollMinute()
    {
        long minute = NowUnix() / 60 * 60;
        if (_minuteTs == 0) _minuteTs = minute;
        if (minute == _minuteTs) return;
        Flush(closeAllSessions: false);
        _minute = new MinuteAcc();
        _net.NewMinute();
        _minuteTs = minute;
    }

    /// <summary>The frames of the minute's app in front, with ten seconds of them at least (else null).</summary>
    private static FrameSpread? FrontFrames(MinuteAcc m) =>
        m.Foreground.Count > 0 && m.Frames.TryGetValue(m.Foreground.MaxBy(kv => kv.Value).Key, out var acc) && acc.Spread.TotalUs >= 10_000_000 ? acc.Spread : null;

    /// <summary>Writes the finished minute and hour deltas, closes stale sessions, and rolls the day.</summary>
    /// <summary>
    /// The driver trace's recent long bursts (driver activity, issue #15), while it runs: set by the agent, read once a
    /// minute when the minute's stutters are written. Each stutter keeps the driver whose long bursts fell inside its frame.
    /// </summary>
    public Func<double, IReadOnlyList<Rigsight.Core.Drivers.DriverBurst>>? DriverBursts { get; set; }

    /// <summary>
    /// The driver with the longest call inside a frame (Unix ms, its start and end), however short (1.24.0, issue #18): kept
    /// for a stutter no long burst fell in, so every stutter says which driver was in its frame and that it was far too short.
    /// </summary>
    public Func<double, double, (string Driver, int Us)?>? DriverLongest { get; set; }

    private IReadOnlyList<Stutter> WithDrivers(List<Stutter> stutters)
    {
        if (DriverBursts is not { } read || stutters.Count == 0) return stutters;
        var bursts = read(stutters.Min(s => s.AtMs - s.Ms)).Where(b => b.Us >= Rigsight.Core.Drivers.DriverRules.LongUs).ToList();
        return stutters.Select(s => (Rigsight.Core.Drivers.BurstOverlap.Inside(bursts, s.AtMs - s.Ms, s.AtMs) ?? DriverLongest?.Invoke(s.AtMs - s.Ms, s.AtMs)) is { } d
            ? s with { Drv = d.Driver, DrvUs = d.Us } : s).ToList();
    }

    public void Flush(bool closeAllSessions)
    {
        // History was just cleared and the agent starts again: what it held from before (the apps it knew, by rows now
        // gone) isn't written back.
        if (_cleared) return;
        long now = NowUnix();
        bool saved = false;
        int pruned = 0;
        try
        {
            using var tx = db.BeginTransaction();
            var m = _minute;
            if (m.Seconds >= 1)
            {
                // Today's busiest minute for the CPU, as the minutes keep it (the report says the same for today).
                if (Avg(m.CpuLoadSum, m.CpuLoadN) is double busy && (_today.CpuBusy is null || busy > _today.CpuBusy))
                {
                    _today.CpuBusy = busy;
                    _today.CpuBusyTime = _minuteTs;
                    _today.CpuBusyApp = m.CpuApp;
                }
                db.WriteMinute(new SystemMinute
                {
                    Ts = _minuteTs,
                    CpuTemp = Avg(m.CpuTempSum, m.CpuTempN),
                    CpuTempMax = m.CpuTempMax,
                    CpuTempMin = m.CpuTempMin,
                    GpuTemp = Avg(m.GpuTempSum, m.GpuTempN),
                    GpuTempMax = m.GpuTempMax,
                    GpuTempMin = m.GpuTempMin,
                    GpuHotMax = m.GpuHotMax,
                    GpuMemMax = m.GpuMemMax,
                    GpuHotAvg = Avg(m.GpuHotSum, m.GpuHotN),
                    GpuMemAvg = Avg(m.GpuMemSum, m.GpuMemN),
                    GpuHotMin = m.GpuHotMin,
                    GpuMemMin = m.GpuMemMin,
                    CpuLoad = Avg(m.CpuLoadSum, m.CpuLoadN),
                    GpuLoad = Avg(m.GpuLoadSum, m.GpuLoadN),
                    CpuPower = Avg(m.CpuPowerSum, m.CpuPowerN),
                    GpuPower = Avg(m.GpuPowerSum, m.GpuPowerN),
                    CpuVoltMax = m.CpuVoltMax,
                    GpuVoltMax = m.GpuVoltMax,
                    RamUsed = Avg(m.RamSum, m.RamN),
                    FgApp = m.Foreground.Count > 0 ? m.Foreground.MaxBy(kv => kv.Value).Key : null,
                    CpuApp = m.CpuApp?.Id,
                    GpuApp = m.GpuApp?.Id,
                    CpuClock = Avg(m.CpuClockSum, m.CpuClockN),
                    GpuClock = Avg(m.GpuClockSum, m.GpuClockN),
                    ActiveSec = (int)Math.Min(60, Math.Round(m.Active)),
                    IdleSec = (int)Math.Min(60, Math.Round(m.Idle)),
                    DiskRate = m.Samples > 0 ? m.DiskSum / m.Samples : null,
                    DiskRateMax = m.DiskMax,
                    CommitPct = m.CommitMax,
                    Battery = m.Battery,
                    OnBattery = m.OnBattery,
                    BatteryDraw = Avg(m.BatteryDrawSum, m.BatteryDrawN),
                    VramUsed = Avg(m.VramSum, m.VramN),
                    VramTotal = m.VramTotal,
                    FgVram = FrontVram(m),
                    // Ten seconds of frames at least, so a game glimpsed while switching away doesn't give the minute a rate.
                    // From every frame where they were read (the true 1% low), else RivaTuner's own readings averaged.
                    // Without RivaTuner, RigSight's own reading of the game's frames, on the same ten seconds.
                    Fps = m.FpsN >= 10 ? FrontFrames(m)?.Fps ?? m.FpsSum / m.FpsN : OwnFrontFrames(m)?.Fps,
                    FpsLow = m.FpsN >= 10 ? FrontFrames(m)?.Low1 ?? (m.FpsLowN > 0 ? m.FpsLowSum / m.FpsLowN : null) : OwnFrontFrames(m)?.Low1,
                });
                WriteFrameMinutes(m);
                db.WriteAppMinutes(_minuteTs, [.. TopApps(m.Apps, m.Samples)
                    .Select(a => new AppMinute(_minuteTs, apps.Get(a.Exe, a.Pid).Id, a.Cpu, a.Gpu, a.MemMb, a.Disk))]);
                db.WriteFanMinutes(_minuteTs, [.. m.Fans.Where(f => f.Value.N > 0)
                    .Select(f => (db.FanId(f.Key, f.Value.Name, f.Value.Hardware), (int)Math.Round(f.Value.Sum / f.Value.N), (int)Math.Round(f.Value.Max)))]);
            }

            foreach (var h in _deltas.Values)
                if (!h.IsEmpty) db.AddAppHour(h);

            // The minute's hour, counted back from the minute itself (at an hour's first minute the clock is already past it).
            _net.Write(_minuteTs, _minuteTs - TimeUtil.FromUnix(_minuteTs).Minute * 60, closing: closeAllSessions);
            _disk.Write(_minuteTs - TimeUtil.FromUnix(_minuteTs).Minute * 60);
            WriteTimes(m, _minuteTs - TimeUtil.FromUnix(_minuteTs).Minute * 60);

            foreach (var session in _sessions.Values.ToList())
            {
                if (closeAllSessions) CloseSession(session, "RigSight closing or Windows signing out");
                else if (now - session.LastActive > SessionBreakSeconds)
                    CloseSession(session, $"not in front and played for {SessionBreakSeconds / 60} min");
                // Still going: saved as far as it has got, so a PC that loses power or freezes mid-game keeps the
                // session up to this minute (it used to exist only here until it ended).
                else if (session.ActiveSec > 0) SaveSession(session);
            }

            if (LocalToday != _lastPrune)
            {
                _lastPrune = LocalToday;
                FrameStore.Prune(LocalToday, FramesFolder);
                db.ThinDriveMinutes(now);
                if (_settings.Tracking.KeepHistoryDays > 0)
                    pruned = db.Prune(TimeUtil.ToUnix(PruneDay(LocalToday, db.LastMinuteBefore(_minuteTs)).AddDays(-_settings.Tracking.KeepHistoryDays)));
            }
            tx.Commit();
            saved = true;
        }
        catch (Exception ex)
        {
            Log.Error("tracker", ex);
            HistoryRepair.Report(ex); // the file itself damaged: checked, and repaired if it really is
        }

        // The minute itself carries on until it ends (see RollMinute): saved early (Windows signing out), it's written
        // again in full, not with only its last part. App times are added up, so those start again from zero; when the
        // save didn't go through (a full disk, a busy database) nothing of them was written, and they wait for the next.
        if (saved)
        {
            _deltas.Clear();
            // Times are added up too: a minute saved early goes on from zero.
            _minute.Times.Clear();
            _minute.CpuTimeAll = 0;
        }
        if (saved && pruned >= RigsightDb.ShrinkAfterMinutes) ShrinkAfterPrune(pruned);

        if (LocalToday != _today.Day)
            _today = new TodayState { Day = LocalToday };
    }

    /// <summary>A month or more of history just went (a shorter history picked): the file gives that space back.</summary>
    private void ShrinkAfterPrune(int minutes)
    {
        long start = Environment.TickCount64;
        try
        {
            db.Shrink();
            Log.Write("tracker", $"{minutes} minutes of old history deleted: the file shrunk in {Environment.TickCount64 - start} ms");
        }
        catch (Exception ex)
        {
            Log.Write("tracker", $"{minutes} minutes of old history deleted, but the file couldn't be shrunk: {ex.Message}");
        }
    }

    /// <summary>
    /// The day old history is counted back from: today, but no later than the day after the last minute recorded before
    /// this one. Deleting can't be undone and the clock can be wrong: a PC whose date jumps a year ahead (a flat clock
    /// battery, a date set by hand) would otherwise lose a year of history within a minute, and stay without it once
    /// the date was put right. A PC that was simply off for weeks only keeps the old days one day longer.
    /// </summary>
    internal static DateTime PruneDay(DateTime today, long? lastMinuteBefore)
    {
        if (lastMinuteBefore is not long last) return today;
        var dayAfter = TimeUtil.FromUnix(last).Date.AddDays(1);
        return dayAfter < today ? dayAfter : today;
    }

    /// <summary>Ends a session: saves it (however short) and tells listeners (for the summary notification).</summary>
    private void CloseSession(Session session, string why)
    {
        _sessions.Remove(session.App.Id);
        if (IsGame(session.App))
            Log.Write("games", $"Session ended: {session.App.Exe}, {why}, {session.ActiveSec / 60:0} min counted");
        LogPlayFrames(session.App);
        if (session.ActiveSec <= 0) return;
        SessionEnded?.Invoke(SaveSession(session), session.App);
    }

    /// <summary>Writes a session as it stands: its row the first time, the same row from then on.</summary>
    private SessionRow SaveSession(Session session)
    {
        var row = new SessionRow
        {
            AppId = session.App.Id,
            Start = session.Start,
            End = session.LastActive,
            ActiveSec = session.ActiveSec,
            CpuTempMax = session.CpuMax,
            GpuTempMax = session.GpuMax,
            IsGame = AppResolver.Category(session.App, _settings) == AppCategory.Game,
        };
        if (_cleared) return row;
        try { session.Row = db.SaveSession(row, session.Row); }
        catch (Exception ex) { Log.Error("tracker", ex); HistoryRepair.Report(ex); }
        return row;
    }

    private void LoadToday()
    {
        try
        {
            var appRows = db.LoadApps().ToDictionary(a => a.Id);
            var r = ReportBuilder.BuildRaw(db, ReportRange.Day, LocalToday, LocalToday.AddDays(1), appRows, _settings);
            // The peaks as OnSensors keeps them: the day's hottest minute and the app doing the work then, the same
            // peak the reports show for today.
            var (cpu, gpu) = (r.CpuTempPeak, r.GpuTempPeak);
            _today = new TodayState
            {
                Day = LocalToday,
                OnSec = r.OnSec,
                ActiveSec = r.ActiveSec,
                IdleSec = r.AwaySec,
                CpuPeak = cpu?.Value,
                CpuPeakTime = cpu is null ? null : TimeUtil.ToUnix(cpu.Time),
                CpuPeakApp = ByName(cpu?.App),
                GpuPeak = gpu?.Value,
                GpuPeakTime = gpu is null ? null : TimeUtil.ToUnix(gpu.Time),
                GpuPeakApp = ByName(gpu?.App),
                CpuBusy = r.CpuLoadPeak?.Value,
                CpuBusyTime = r.CpuLoadPeak is null ? null : TimeUtil.ToUnix(r.CpuLoadPeak.Time),
                CpuBusyApp = ByName(r.CpuLoadPeak?.App),
            };
            foreach (var a in r.Apps.Where(a => a.ActiveSec > 0))
                _today.AppSec[a.Id] = a.ActiveSec;
        }
        catch (Exception ex)
        {
            Log.Error("tracker", ex);
        }
    }

    public TodayInfo Today()
    {
        var info = new TodayInfo
        {
            OnSec = _today.OnSec,
            ActiveSec = _today.ActiveSec,
            IdleSec = _today.IdleSec,
            CpuPeak = _today.CpuPeak,
            CpuPeakTime = _today.CpuPeakTime,
            CpuPeakApp = NameOf(_today.CpuPeakApp),
            CpuPeakCategory = CategoryOf(_today.CpuPeakApp),
            GpuPeak = _today.GpuPeak,
            GpuPeakTime = _today.GpuPeakTime,
            GpuPeakApp = NameOf(_today.GpuPeakApp),
            GpuPeakCategory = CategoryOf(_today.GpuPeakApp),
            CpuBusy = _today.CpuBusy,
            CpuBusyTime = _today.CpuBusyTime,
            CpuBusyApp = NameOf(_today.CpuBusyApp),
            CpuBusyCategory = CategoryOf(_today.CpuBusyApp),
        };
        if (_today.AppSec.Count > 0)
        {
            var (id, sec) = _today.AppSec.MaxBy(kv => kv.Value);
            info.TopApp = NameById(id);
            info.TopAppSec = sec;
        }
        return info;
    }

    private AppCategory? CategoryOf(AppInfo? app) => app is null ? null : AppResolver.Category(app, _settings);

    /// <summary>The app a report names (by its shown name), to continue today's peaks after a restart.</summary>
    private AppInfo? ByName(string? name) =>
        name is null ? null : apps.All.FirstOrDefault(a => AppResolver.DisplayName(a, _settings) == name);

    private string? NameById(long id)
    {
        var app = apps.All.FirstOrDefault(a => a.Id == id);
        return app is null ? null : AppResolver.DisplayName(app, _settings);
    }

    /// <summary>History was cleared: from then on nothing is written, until the agent has started again (see ClearHistory).</summary>
    private bool _cleared;

    /// <summary>
    /// Every recorded day goes, the apps list too. The agent starts again straight after (its caller does that): much it
    /// holds in memory points at app rows that are gone, so from here on nothing more is written by this one.
    /// </summary>
    public void ClearHistory()
    {
        _cleared = true;
        db.ClearHistory();
        _minute = new MinuteAcc();
        _deltas.Clear();
        _sessions.Clear();
        _net.Clear();
        _disk.Clear();
        Ring.Clear();
        _today = new TodayState { Day = LocalToday };
    }

    private static void Acc(double? v, ref double sum, ref int n)
    {
        if (v is double d) { sum += d; n++; }
    }

    private static double? Avg(double sum, int n) => n > 0 ? sum / n : null;
    private static double? Max(double? a, double? b) => a is null ? b : b is null ? a : Math.Max(a.Value, b.Value);
    private static double? Min(double? a, double? b) => a is null ? b : b is null ? a : Math.Min(a.Value, b.Value);
}
