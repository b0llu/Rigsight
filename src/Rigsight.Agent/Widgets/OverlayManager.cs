using System.Diagnostics;
using Rigsight.Agent.Native;
using Rigsight.Core;
using Rigsight.Core.Settings;

namespace Rigsight.Agent.Widgets;

/// <summary>
/// Shows and hides the overlay with its keyboard shortcut, and keeps it up to date. The overlay is
/// our own always-on-top window, or the same readings drawn inside exclusive-fullscreen games by
/// RivaTuner (see <see cref="Refresh"/>). UI thread only.
/// </summary>
internal sealed class OverlayManager : IDisposable
{
    private readonly GlobalHotkey _hotkey = new();
    private readonly ToolStripMenuItem _trayItem = new(Lang.T("Show overlay"));
    private readonly bool _isAdmin;
    private OverlayForm? _form;
    private OverlaySettings _settings = new();
    private WidgetData? _data;
    private string? _registered;
    private bool _rtssWritten, _rtssStartTried, _installing;
    // Showing when it was switched off: back as soon as it's switched on again.
    private bool _backWhenOn;
    // Where the readings are drawn while shown, logged when it changes (own window, RivaTuner, or waiting for a game).
    private string? _route;
    private string? _installResult;
    private readonly HashSet<string> _warnedApps = new(StringComparer.OrdinalIgnoreCase);
    private readonly InGameNotice _notice = new();
    // RivaTuner started or closed however it happened (its button, its own shortcut, Afterburner, the tray): looked at
    // every few seconds, and often for a while after a start was asked, so the app's "Start RivaTuner" turns into
    // "running" as soon as it is (it used to wait for something else to change, which could take a long while).
    private readonly System.Windows.Forms.Timer _rtssWatch = new() { Interval = WatchMs };
    private const int WatchMs = 3000, WatchFastMs = 300;
    private static readonly TimeSpan WatchFastFor = TimeSpan.FromSeconds(30);
    private bool _rtssWasRunning;
    // RivaTuner's own frame rate kept off while the overlay is on, and put back when it's off (see RtssControl).
    private readonly RtssControl _rtssControl;
    private bool? _controlOn;

    /// <summary>When RivaTuner was last seen to stop (or the agent started without it); null while it runs.</summary>
    public DateTime? RtssOffSince { get; private set; }
    private long _watchFastUntil;

    public OverlayManager(bool isAdmin)
    {
        _isAdmin = isAdmin;
        // Text left in RivaTuner by a previous run that didn't exit cleanly would stay frozen in every game.
        Rtss.Clear();
        _hotkey.Pressed += () => Toggle("the shortcut");
        _trayItem.Click += (_, _) => Toggle("the tray menu");
        // Its name in the language in use each time the tray menu opens (the language can change while it runs).
        _trayItem.OwnerChanged += (_, _) => { if (_trayItem.Owner is ToolStripDropDown owner) owner.Opening += (_, _) => _trayItem.Text = Lang.T("Show overlay"); };
        _rtssWasRunning = Rtss.IsRunning();
        RtssOffSince = _rtssWasRunning ? null : DateTime.Now;
        // With admin rights only (its folder is in Program Files); a test copy only when its data folder has an "rtss-manage"
        // file, so the tests' own agents never change the RivaTuner of the PC they run on.
        _rtssControl = new RtssControl(isAdmin && (!RigsightPaths.IsTestInstance || File.Exists(Path.Combine(RigsightPaths.DataDir, "rtss-manage"))));
        if (!_rtssControl.Manages) Log.Write("overlay", isAdmin ? "RivaTuner's settings are left alone by this test copy" : "Without admin rights RigSight can't change RivaTuner's settings: the Overlay page says when its own frame rate shows");
        _rtssWatch.Tick += (_, _) => WatchRtss();
        _rtssWatch.Start();
    }

    /// <summary>Says when RivaTuner has started or closed since the last look (UI thread, on the watch's timer).</summary>
    private void WatchRtss()
    {
        bool fast = Environment.TickCount64 < _watchFastUntil;
        int interval = fast ? WatchFastMs : WatchMs;
        if (_rtssWatch.Interval != interval) _rtssWatch.Interval = interval;
        // A game's RivaTuner profile turning it off was found or went (the Overlay page lists them).
        if (_rtssControl.TakeChanged()) StateChanged?.Invoke();
        bool running = Rtss.IsRunning();
        if (running == _rtssWasRunning) return;
        _rtssWasRunning = running;
        RtssOffSince = running ? null : DateTime.Now;
        Log.Write("overlay", running ? "RivaTuner is running" : "RivaTuner was closed");
        // Its settings may have changed while it was closed (its own frame rate, for the Overlay page), and with the overlay
        // on, its own frame rate is turned off as it starts.
        if (running && SynchronizationContext.Current is { } ui) CheckRtssOwnStats(ui);
        if (running) _rtssControl.Check(_settings.Enabled, "RivaTuner started");
        StateChanged?.Invoke();
    }

    /// <summary>A start was just asked for: look often for a while, so it's seen within a moment of opening.</summary>
    private void WatchClosely()
    {
        _watchFastUntil = Environment.TickCount64 + (long)WatchFastFor.TotalMilliseconds;
        _rtssWatch.Interval = WatchFastMs;
    }

    public bool Visible { get; private set; }

    /// <summary>Another program already owns the shortcut, so pressing it won't reach us.</summary>
    public bool HotkeyTaken { get; private set; }

    /// <summary>Raised when the overlay appears or disappears, the shortcut can't be used, or RivaTuner's state changes.</summary>
    public event Action? StateChanged;

    /// <summary>
    /// Raised (with the app's name) when the overlay was turned on over a game in exclusive fullscreen
    /// that neither our window nor RivaTuner can reach.
    /// </summary>
    public event Action<string>? CantReachGame;

    /// <summary>The tray menu entry ("Show overlay   Alt+Shift+O").</summary>
    public ToolStripMenuItem TrayItem => _trayItem;

    /// <summary>running · stopped · missing · installing · install-failed</summary>
    public string RtssState =>
        _installing ? "installing"
        : Rtss.IsRunning() ? "running"
        : Rtss.FindExe() is not null ? "stopped"
        : _installResult ?? "missing";

    public void Apply(OverlaySettings settings)
    {
        _settings = settings;
        // On: RivaTuner's own frame rate goes off. Off (or the agent starting with it off): what was changed goes back.
        if (_controlOn != settings.Enabled)
        {
            string why = _controlOn is null ? $"the agent started with the overlay {(settings.Enabled ? "on" : "off")}" : $"the overlay was turned {(settings.Enabled ? "on" : "off")}";
            _controlOn = settings.Enabled;
            _rtssControl.Check(settings.Enabled, why);
        }
        string? wanted = settings.Enabled ? settings.Hotkey : null;
        if (wanted != _registered)
        {
            _registered = wanted;
            Hotkey? key = Hotkey.TryParse(wanted, out var parsed) ? parsed : null;
            bool taken = !_hotkey.Register(key);
            if (taken) Log.Write("overlay", $"Shortcut {wanted} is already used by another program");
            if (taken != HotkeyTaken)
            {
                HotkeyTaken = taken;
                StateChanged?.Invoke();
            }
        }
        _trayItem.ShortcutKeyDisplayString = settings.Enabled ? settings.Hotkey : null;
        // Switched off (its page, the tray menu): gone now, and nothing shows it until it's on again.
        _trayItem.Enabled = settings.Enabled;
        if (!settings.Enabled && Visible)
        {
            _backWhenOn = true;
            SetVisible(false, "switched off");
        }
        else if (settings.Enabled && _backWhenOn)
        {
            _backWhenOn = false;
            SetVisible(true, "switched back on");
        }

        if (Visible) Refresh();
    }

    public void Toggle(string from) => SetVisible(!Visible, from);

    public void SetVisible(bool visible, string from)
    {
        if (visible == Visible) return;
        Visible = visible;
        if (!visible && from != "switched off") _backWhenOn = false;
        Log.Write("overlay", $"{(visible ? "Shown" : "Hidden")} ({from})");
        _route = null;
        _trayItem.Checked = visible;
        if (visible)
        {
            // Shown at least once: from now on RivaTuner's own frame rate is kept off while the overlay is on (once, kept).
            _rtssControl.MarkShown(_settings.Enabled);
            Refresh();
            WarnIfUnreachable();
        }
        else
        {
            _form?.Hide();
            ClearRtss();
        }
        StateChanged?.Invoke();
    }

    public void Update(WidgetData data)
    {
        _data = data;
        if (Visible) Refresh();
        else ClearRtss(); // a clear that found RivaTuner busy is tried again (nothing to do once it went through)
    }

    /// <summary>
    /// One overlay at a time: RivaTuner inside a game in front (see <see cref="InGameRtssReaches"/>),
    /// our own window everywhere else (desktop, apps, or the game once it's minimised).
    /// Checked on every update, so switching follows Alt+Tab within a second.
    /// </summary>
    private void Refresh()
    {
        if (_data is not null)
            _data.Frame = _settings.Metrics.Any(m => m is OverlayMetric.Fps or OverlayMetric.FrameTime or OverlayMetric.OnePercentLow)
                ? Rtss.ReadFrameStats(ForegroundPid()) : null;

        // Only over games (its page's option): nothing over the desktop or other apps, back as soon as a game is in front.
        if (_settings.OnlyOverGames && !GameInFront())
        {
            ClearRtss();
            if (_form is { Visible: true }) _form.Hide();
            NoteRoute("waiting for a game in front (only over games)");
            return;
        }

        if (InGameRtssReaches())
        {
            int pid = ForegroundPid();
            // Each label and number where our own window draws it (the user, 2026-11-09: it looked different in fullscreen).
            // A busy RivaTuner writes nothing this time, but what was written before is still there to clear later.
            // At the size our window has there (issue #21: at 125% or 150% display scaling it came out smaller in the game
            // and, grown from its middle, slid off the edge it was placed against).
            var screen = ForegroundScreen();
            var game = Rtss.Resolution(pid) ?? screen.Size;
            double pixelScale = GamePixelScale(screen, game);
            // The frame time graph (issue #21) is RivaTuner's own object, drawn from each of the game's frames: written beside
            // the text when the text points at it, and cleared when it doesn't (switched off, or Frame time not shown).
            bool embed = _settings.FrameTimeGraph && Rtss.CanEmbed();
            string text = WidgetRenderer.RtssTextPlaced(_settings, _data, game, pixelScale, embed);
            var (graphW, graphH) = WidgetRenderer.RtssGraphSize(_settings, pixelScale);
            byte[]? graph = embed && text.Contains("<OBJ=", StringComparison.Ordinal) ? Rtss.FrameTimeGraph(graphW, graphH) : null;
            _rtssWritten = Rtss.Show(text, Rtss.Owner, graph) || _rtssWritten;
            if (_form is { Visible: true }) _form.Hide();
            NoteRoute($"drawn by RivaTuner inside {_data?.Activity.Name ?? "the app in front"}");
            return;
        }

        ClearRtss();
        // Our own window draws the graph itself, from the last few seconds of the game's frames (read, never moved on).
        if (_data is not null)
            _data.FrameTimes = _settings.FrameTimeGraph && _data.Frame is not null && _settings.Metrics.Contains(OverlayMetric.FrameTime)
                ? Rtss.ReadRecentFrameTimes(ForegroundPid(), max: WidgetRenderer.FrameTimesKept) : null;
        _form ??= new OverlayForm();
        if (!_form.Visible) _form.Show();
        _form.Redraw(_settings, _data);
        NoteRoute($"drawn in its own window at {_form.Left},{_form.Top}, {_form.Width}x{_form.Height}");
    }

    private void NoteRoute(string route)
    {
        // Only where it goes, not where exactly: moving with the readings' width isn't news.
        string where = route.Split(" at ")[0];
        if (where == _route) return;
        _route = where;
        Log.Write("overlay", $"Overlay {route}");
    }

    private void ClearRtss()
    {
        if (!_rtssWritten) return;
        // Still written while RivaTuner was busy: the next update tries again, or the last text would stay in every game.
        if (Rtss.Clear()) _rtssWritten = false;
    }

    /// <summary>
    /// The overlay belongs inside the app in front, drawn by RivaTuner: always in exclusive fullscreen (no window
    /// can appear there), and in any game RivaTuner is in, windowed, borderless or "fullscreen" (anything that fills
    /// the screen, or an app in the Games category). A window on top of a game makes Windows compose every frame:
    /// later on screen, and G-Sync/FreeSync stop. Everything else (desktop, apps) gets our own window.
    /// </summary>
    private bool InGameRtssReaches()
    {
        if (IsExclusiveFullscreen()) return true;
        if (!Rtss.IsHooked(ForegroundPid())) return false;
        return _data?.Activity.Category == AppCategory.Game || Tracking.ActivityMonitor.IsFullscreen(Win32.GetForegroundWindow());
    }

    /// <summary>A game in front: one in exclusive fullscreen, or an app in the Games category that isn't paused.</summary>
    private bool GameInFront() => IsExclusiveFullscreen() || _data?.Activity is { Category: AppCategory.Game, Paused: false };

    /// <summary>A Direct3D game is running in exclusive fullscreen in front (not borderless, not minimised).</summary>
    internal static bool IsExclusiveFullscreen() =>
        Win32.SHQueryUserNotificationState(out int state) == 0 && state == Win32.QUNS_RUNNING_D3D_FULL_SCREEN;

    /// <summary>
    /// How many of the game's pixels one of RigSight's window pixels at 100% is: the screen's display scaling (our window
    /// draws at it, see <see cref="OverlayForm.Redraw"/>), times, when the game fills its screen, its resolution against the
    /// screen's (a game at 1280 × 720 in exclusive fullscreen, or borderless and stretched, fills a 1920 × 1080 screen), so
    /// the overlay in the game is as big as the window. A game in a window smaller than the screen is drawn 1:1: no stretch.
    /// </summary>
    internal static double GamePixelScale(System.Drawing.Rectangle screen, System.Drawing.Size game)
    {
        IntPtr window = Win32.GetForegroundWindow();
        IntPtr monitor = Win32.MonitorFromWindow(window, 2 /* MONITOR_DEFAULTTONEAREST */);
        double dpi = Win32.GetDpiForMonitor(monitor, 0, out uint dpiX, out _) == 0 && dpiX > 0 ? dpiX / 96.0 : 1;
        bool fills = IsExclusiveFullscreen() || (ClientOnScreen(window) is { } client && Covers(client, screen));
        return GamePixelScale(dpi, screen.Size, game, fills);
    }

    /// <param name="fillsScreen">The game covers its whole screen (exclusive fullscreen, or a window whose drawing area does).</param>
    internal static double GamePixelScale(double displayScale, System.Drawing.Size screen, System.Drawing.Size game, bool fillsScreen)
    {
        double stretch = fillsScreen && screen.Width > 0 && game.Width > 0 ? (double)game.Width / screen.Width : 1;
        return Math.Clamp(displayScale * stretch, 0.25, 8);
    }

    /// <summary>
    /// A window's drawing area (its client area, no title bar or borders) on the screen, in physical pixels (the agent is
    /// per-monitor DPI aware, so Windows maps a DPI-unaware game's corners for it); null when it can't be asked.
    /// </summary>
    internal static System.Drawing.Rectangle? ClientOnScreen(IntPtr window)
    {
        if (window == IntPtr.Zero || !Win32.GetClientRect(window, out var r)) return null;
        var topLeft = new Win32.POINT(r.Left, r.Top);
        var bottomRight = new Win32.POINT(r.Right, r.Bottom);
        if (!Win32.ClientToScreen(window, ref topLeft) || !Win32.ClientToScreen(window, ref bottomRight)) return null;
        return System.Drawing.Rectangle.FromLTRB(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
    }

    /// <summary>A drawing area covers the screen, give or take <paramref name="slack"/> pixels on each side (rounding, a hairline border).</summary>
    internal static bool Covers(System.Drawing.Rectangle client, System.Drawing.Rectangle screen, int slack = 4) =>
        client.Left <= screen.Left + slack && client.Top <= screen.Top + slack
        && client.Right >= screen.Right - slack && client.Bottom >= screen.Bottom - slack;

    /// <summary>The screen (in pixels) of whatever is in front.</summary>
    internal static System.Drawing.Rectangle ForegroundScreen() => ScreenOf(Win32.GetForegroundWindow());

    internal static System.Drawing.Rectangle ScreenOf(IntPtr window)
    {
        IntPtr monitor = Win32.MonitorFromWindow(window, 2 /* MONITOR_DEFAULTTONEAREST */);
        var info = new Win32.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Win32.MONITORINFO>() };
        return Win32.GetMonitorInfo(monitor, ref info)
            ? System.Drawing.Rectangle.FromLTRB(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom)
            : Screen.PrimaryScreen!.Bounds;
    }

    private static int ForegroundPid()
    {
        Win32.GetWindowThreadProcessId(Win32.GetForegroundWindow(), out int pid);
        return pid;
    }

    /// <summary>Exclusive fullscreen and RivaTuner isn't in the game: nothing can show. Say so (once per app and run).</summary>
    private void WarnIfUnreachable()
    {
        if (!IsExclusiveFullscreen()) return;
        if (Rtss.IsHooked(ForegroundPid())) return;
        string app = _data?.Activity.Name ?? Lang.T("This game");
        if (_warnedApps.Add(app)) CantReachGame?.Invoke(app);
    }

    /// <summary>
    /// Fullscreen games only show the overlay through RivaTuner, and it only reaches games started after
    /// it, so keep it running (it sits quietly in the tray). Tried once per agent run unless asked again
    /// (<see cref="StartRtss"/>); needs admin, as RTSS itself does.
    /// </summary>
    public void EnsureRtssRunning()
    {
        if (!_isAdmin || _rtssStartTried) return;
        var exe = Rtss.FindExe();
        if (exe is null || Rtss.IsRunning()) return;
        _rtssStartTried = true;
        Launch(exe, "started it");
        StateChanged?.Invoke();
    }

    /// <summary>Runs RTSS.exe: from Program Files with our rights, from anywhere else with the user's (see below).</summary>
    private static void Launch(string exe, string why)
    {
        try
        {
            if (RtssSetup.InTrustedFolder(exe))
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose();
                Log.Write("overlay", $"Ran RivaTuner ({why})");
            }
            else
            {
                // Outside Program Files: by the desktop's Explorer, with the user's rights (Windows asks if RivaTuner wants
                // admin); through explorer.exe when it can't be asked.
                if (!Native.DesktopShell.Open(exe, null, out var whyNot))
                {
                    Log.Write("overlay", $"The desktop's Explorer couldn't be asked to run RivaTuner ({whyNot}): through explorer.exe instead");
                    Process.Start(RigsightPaths.Explorer, $"\"{exe}\"")?.Dispose();
                }
                Log.Write("overlay", $"Ran RivaTuner from {exe} with the user's rights, not in Program Files ({why})");
            }
        }
        catch (Exception ex)
        {
            Log.Error("overlay", ex);
        }
    }

    /// <summary>The first change RigSight made in RivaTuner for this person, ever (a worker thread): a quiet note goes in the list.</summary>
    public event Action? RtssFirstChange
    {
        add => _rtssControl.FirstChange += value;
        remove => _rtssControl.FirstChange -= value;
    }

    /// <summary>RigSight looks after RivaTuner's settings while the overlay is on (admin rights); without, the page keeps its note.</summary>
    public bool RtssManaged => _rtssControl.Manages;

    /// <summary>Profiles whose own settings turn RivaTuner off (exe names; the agent keeps the games); empty when none or not known.</summary>
    public IReadOnlyList<string> RtssOffGames => _rtssControl.OffGames;

    /// <summary>RivaTuner's Global profile turns its on-screen display off: the Overlay page says so (RigSight leaves it).</summary>
    public bool RtssOsdOff => _rtssControl.GlobalOsdOff;

    /// <summary>RigSight looks after RivaTuner now: admin rights, and the overlay shown at least once since 1.27.</summary>
    public bool RtssActive => _rtssControl.Manages && _rtssControl.Shown;

    /// <summary>
    /// RivaTuner draws its own frame rate too ("Show own statistics"), by default or in a game of its own: without admin
    /// rights the Overlay page says so (issue #21); with them, RigSight turns it off itself while the overlay is on. As its profiles said when last looked (<see cref="CheckRtssOwnStats"/>); null until they've been
    /// read once, so an agent that just started never tells the page "off" before it knows.
    /// </summary>
    public bool? RtssOwnStats { get; private set; }

    /// <summary>
    /// Looks at RivaTuner's profiles again (when the Overlay page opens, and as RivaTuner starts), off the UI thread: its
    /// files are only read. Says so through <see cref="StateChanged"/> when the answer changed.
    /// </summary>
    public void CheckRtssOwnStats(SynchronizationContext ui)
    {
        Task.Run(() =>
        {
            bool? on = null;
            try
            {
                // Not installed: off, for sure. A profile that couldn't be read (null): what was known stays.
                on = Rtss.FindExe() is { } exe && Path.GetDirectoryName(exe) is { } dir ? RtssProfiles.OwnStatsOn(dir) : false;
            }
            catch (Exception ex) { Log.Error("overlay", ex); }
            if (on is null) return;
            ui.Post(_ =>
            {
                if (on == RtssOwnStats) return;
                RtssOwnStats = on;
                Log.Write("overlay", on == true ? "RivaTuner shows its own frame rate too (Show own statistics)" : "RivaTuner doesn't show its own frame rate");
                StateChanged?.Invoke();
            }, null);
        });
    }

    /// <summary>
    /// The Overlay page's "Open RivaTuner" (its note that RivaTuner shows its own frame rate, without admin rights): RivaTuner's
    /// window, so "Show own statistics" can be turned off there. RivaTuner is started again, which brings its window up when
    /// it runs already (it lets one copy run), or starts it.
    /// </summary>
    public void OpenRtss()
    {
        if (Rtss.FindExe() is not { } exe) return;
        WatchClosely();
        Launch(exe, "opened its window");
    }

    /// <summary>The Overlay page's "Start RivaTuner" button.</summary>
    public void StartRtss()
    {
        WatchClosely();
        _rtssStartTried = false;
        EnsureRtssRunning();
        StateChanged?.Invoke();
    }

    /// <summary>Installs RivaTuner with winget (the agent already has admin rights), then starts it.</summary>
    public void InstallRtss(SynchronizationContext ui)
    {
        if (_installing || RtssSetup.IsInstalled()) return;
        _installing = true;
        _installResult = null;
        StateChanged?.Invoke();
        Task.Run(() =>
        {
            bool ok = false;
            try
            {
                // As long as it makes progress (see RtssSetup.Install); a question from its installer comes to the front.
                ok = RtssSetup.Install() is RtssInstallResult.Installed or RtssInstallResult.AlreadyInstalled;
            }
            catch (Exception ex)
            {
                Log.Error("overlay", ex);
            }
            ui.Post(_ =>
            {
                _installing = false;
                _installResult = ok ? null : "install-failed";
                _rtssStartTried = false;
                WatchClosely();
                EnsureRtssRunning();
                StateChanged?.Invoke();
            }, null);
        });
    }

    /// <summary>
    /// A notice while a game may be in front: inside a game RivaTuner is in, it's drawn by RivaTuner (no
    /// window on top of the game); in exclusive fullscreen without RivaTuner it can't be seen; anywhere else the usual card shows.
    /// </summary>
    public InGame ShowInGame(Ui.Notice notice, int seconds)
    {
        if (!InGameRtssReaches()) return InGame.NotNeeded;
        // At the overlay's size in the game (issue #21: at 125% or 150% display scaling it came out smaller).
        int pid = ForegroundPid();
        var screen = ForegroundScreen();
        double pixelScale = GamePixelScale(screen, Rtss.Resolution(pid) ?? screen.Size);
        if (Rtss.IsHooked(pid) && _notice.Show(notice, _settings, Visible, seconds, pixelScale)) return InGame.Shown;
        // A borderless game can still show the usual card; exclusive fullscreen can't show anything.
        return IsExclusiveFullscreen() ? InGame.Unreachable : InGame.NotNeeded;
    }

    /// <summary>
    /// Saves a picture of the overlay for the app's Overlay page: the current readings, the given sensors, and a
    /// sample frame rate (a real one only exists while a game is running).
    /// </summary>
    public void RenderPreview(string dir, List<OverlaySensorReading> sensors)
    {
        var data = _data?.Copy() ?? new WidgetData();
        data.Sensors = sensors;
        data.Frame ??= new FrameStats(144, 6.9, 118);
        data.FrameTimes = WidgetRenderer.SampleFrameTimes(data.Frame.Value.FrameTimeMs);
        using var bmp = WidgetRenderer.RenderOverlay(_settings, data, 2f);
        PreviewFile.Save(bmp, Path.Combine(dir, "Overlay.png"));
    }

    public void Dispose()
    {
        _rtssWatch.Dispose();
        // Changes stay as they are while the overlay is on: an agent that stops (sign-out, shut-down, update) isn't the
        // overlay turned off. They go back when it is, or when the agent next starts with it off, or on uninstall.
        _rtssControl.Dispose();
        ClearRtss();
        _notice.Dispose();
        Rtss.Release();
        _hotkey.Dispose();
        _form?.Close();
        _form?.Dispose();
    }
}
