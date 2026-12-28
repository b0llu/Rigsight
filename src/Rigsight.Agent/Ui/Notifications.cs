using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Text.RegularExpressions;
using Rigsight.Agent.Native;
using Rigsight.Agent.Widgets;
using Rigsight.Core;
using Rigsight.Core.Settings;

namespace Rigsight.Agent.Ui;

internal enum NoticeKind
{
    Alert, Recap, Session, Crash, Overlay, Update, Rewind, Internet, InternetBack,
    // The notifications round (2026-11-07): problems in red, worth knowing in amber, recaps in blue.
    FanStopped, DriveFailing, Fans, Drive, Usual, Slowed, Change, Space, Memory, Startup, Weekly,
    // A widget's timer that has run out (widgets part two, 2026-11-11).
    Timer,
    // RivaTuner off, so no FPS is recorded (2026-11-14).
    Fps,
    // A wireless device's battery running low (2026-11-20).
    DeviceBattery,
    // What the tray's "Something just went wrong" found in the 2 minutes before (issue #15, 2026-11-22). RigSight's own
    // group, in the default violet: the person asked for it, so no limit or quiet holds it back.
    LookBack,
    // RigSight's background agent crashed and is back (1.24): RigSight's own, so never held back, in amber.
    Agent,
    // "Preview a card" under the empty bell (1.24): never kept.
    Preview,
    // A close-up started, or its report ready (issue #20): RigSight's own, asked for, so never held back.
    CloseUp,
}

/// <summary>Something worth telling the user. <see cref="Urgent"/> notices are shown even during fullscreen games.</summary>
/// <summary>
/// One notification for an app that keeps crashing, not one each time: the first crash is always said; another of the
/// same app within <see cref="Quiet"/> of the one last said is not (a game that dies at every start would otherwise
/// fill the screen). A crash that isn't said doesn't lengthen the quiet (the user's ruling: two minutes, no restart),
/// so an app that goes down again later the same evening is said again. Every crash is still stored and on the
/// Crashes page.
/// </summary>
internal sealed class CrashNoticeGate
{
    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(2);

    /// <summary>Per app, the crash last said.</summary>
    private readonly Dictionary<string, DateTime> _said = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    /// <summary>Whether a crash of <paramref name="exe"/> at <paramref name="at"/> is to be said.</summary>
    public bool Allow(string exe, DateTime at)
    {
        lock (_gate)
        {
            // Within the quiet of the one last said, the same crash seen again included (two sessions of one app
            // ending around it both find it in Windows' log).
            if (_said.TryGetValue(exe, out var said) && at >= said && at - said < Quiet) return false;
            _said[exe] = at;
            return true;
        }
    }
}

/// <summary>What the notification for an app that crashed or froze says.</summary>
internal static class CrashNotices
{
    /// <summary>How long after the first look the crash is looked at again, when the first found too little to say.</summary>
    public static readonly TimeSpan SecondLook = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The example Settings shows: a made-up crash put through the real rules and the real wording, so the preview is
    /// always what a notification of that crash would say ("Windows named the NVIDIA driver in the crash record. You were 48 minutes into the game.", under
    /// the title "Dota 2 crashed").
    /// </summary>
    public static string Sample
    {
        get
        {
            var crash = new Rigsight.Core.Stability.CrashEvent { Kind = Rigsight.Core.Stability.CrashKind.AppCrash, AppExe = "dota2.exe", Module = "nvwgf2umx.dll", Code = "c0000005" };
            var input = new Rigsight.Core.Stability.CrashInput(crash, Rigsight.Core.Stability.CrashExplainer.Explain(crash, "Dota 2"), new Rigsight.Core.Settings.AlertSettings()) { AppName = "Dota 2", IsGame = true };
            return Body(Rigsight.Core.Stability.CrashFindings.Judge(input), game: true, activeSec: 48 * 60);
        }
    }

    /// <summary>
    /// Under the title, which says what happened ("Dota 2 crashed"): its cause as its own case says it, with how sure
    /// that is ("Likely as it was starting"), then how long it had been in use. Without a finding (the crash couldn't
    /// be stored), or with nothing on record to say why, no cause: a notification never states one nothing was read for.
    /// </summary>
    public static string Body(Rigsight.Core.Stability.CrashFinding? finding, bool game, double activeSec) =>
        Rigsight.Core.NoticeWords.AppDown(finding, game, activeSec);
}

internal sealed record Notice(NoticeKind Kind, string Title, string Body, string? IconPath = null,
    string? Page = null, string? Arg = null, bool Urgent = false)
{
    /// <summary>What it's about, so it isn't said twice (see Core's NoticeChecks); null for the ones that can't repeat.</summary>
    public string? Key { get; init; }
    /// <summary>Kept with the key (a drive's bad sector count).</summary>
    public string? Value { get; init; }
    /// <summary>Other keys this one says too (a game's summary that took in "hotter than usual").</summary>
    public IReadOnlyList<string> AlsoSays { get; init; } = [];

    /// <summary>The one figure the card draws against its usual (1.23.0), from Core with the words; null for most.</summary>
    public Core.Notices.NoticeFigure? Figure { get; init; }

    /// <summary>How full the battery or drive it's about is, 0 to 1, for its picture; null: not said.</summary>
    public double? Fill { get; init; }
    /// <summary>A device's battery at 5% or less: red, where one at 15% is amber.</summary>
    public bool AlmostEmpty { get; init; }
    /// <summary>Its picture where the kind alone doesn't say it (a PC that shut off, a driver that was reset).</summary>
    public CardIcon? Picture { get; init; }

    /// <summary>Its own figures, kept for the bell's folded row (1.24).</summary>
    public Core.Notices.NoticeFacts? Facts { get; init; }

    /// <summary>Only ever in the bell's list, never a card (1.24: a heat alert inside this PC's usual for the game).</summary>
    public bool ListOnly { get; init; }

    /// <summary>When it may interrupt (see <see cref="NoticeLevels.Of"/>).</summary>
    public Core.Notices.NoticeLevel Level => NoticeLevels.Of(Kind);
}

/// <summary>Each kind's group: problems at once, worth knowing after a game, recaps, and RigSight's own.</summary>
internal static class NoticeLevels
{
    public static Core.Notices.NoticeLevel Of(NoticeKind kind) => kind switch
    {
        NoticeKind.Alert or NoticeKind.Crash or NoticeKind.Internet or NoticeKind.InternetBack or NoticeKind.FanStopped or NoticeKind.DriveFailing or NoticeKind.DeviceBattery => Core.Notices.NoticeLevel.Problem,
        NoticeKind.Fans or NoticeKind.Drive or NoticeKind.Usual or NoticeKind.Slowed or NoticeKind.Change or NoticeKind.Space or NoticeKind.Fps => Core.Notices.NoticeLevel.Worth,
        NoticeKind.Recap or NoticeKind.Session or NoticeKind.Rewind or NoticeKind.Memory or NoticeKind.Startup or NoticeKind.Weekly => Core.Notices.NoticeLevel.Recap,
        _ => Core.Notices.NoticeLevel.App,
    };

    /// <summary>A check's candidate as a notice: its kind from what it's about and its group.</summary>
    public static NoticeKind KindOf(Core.Notices.NoticeCandidate c) => (c.Kind, c.Level) switch
    {
        ("fan", Core.Notices.NoticeLevel.Problem) => NoticeKind.FanStopped,
        ("fan", _) => NoticeKind.Fans,
        ("drive", Core.Notices.NoticeLevel.Problem) => NoticeKind.DriveFailing,
        ("drive", _) => NoticeKind.Drive,
        ("hotter" or "problems" or "wear", _) => NoticeKind.Usual,
        ("slowed", _) => NoticeKind.Slowed,
        ("change", _) => NoticeKind.Change,
        ("storage", _) => NoticeKind.Space,
        ("memory", _) => NoticeKind.Memory,
        ("startup", _) => NoticeKind.Startup,
        ("device", _) => NoticeKind.DeviceBattery,
        _ => NoticeKind.Weekly,
    };
}

/// <summary>
/// Decides when and how notices appear: Rigsight cards or Windows notifications, held back while
/// a fullscreen app is in front (so nothing pops up mid-game). UI thread only; the cards themselves
/// are on a thread of their own (see <see cref="CardStack"/>).
/// </summary>
internal sealed class NotificationCenter(Func<RigsightSettings> settings, TrayController tray, Action<string?, string?> openApp,
    Func<Notice, InGame> showInGame)
{
    private readonly Queue<Notice> _held = new();
    private readonly CardStack _cards = new();
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private bool _fullscreen;

    /// <summary>The cards on screen (any thread): the memory clean-up waits while there are any.</summary>
    public CardStack Cards => _cards;

    public void Show(Notice notice, bool bypassQuiet = false)
    {
        var s = settings().Alerts;
        if (!bypassQuiet && _fullscreen)
        {
            if (!notice.Urgent && s.QuietDuringFullscreen)
            {
                _held.Enqueue(notice);
                return;
            }
            // A game in exclusive fullscreen hides every window, cards and Windows notifications alike: the notice
            // goes into the game through RivaTuner, or, where RivaTuner isn't drawing, waits until the game is left
            // instead of vanishing unseen. Borderless and windowed games get the card as usual.
            switch (showInGame(notice))
            {
                case InGame.Shown:
                    return;
                case InGame.Unreachable:
                    _held.Enqueue(notice);
                    return;
            }
        }
        Display(notice);
    }

    /// <summary>Called on every update; releases held notices once the fullscreen app is gone.</summary>
    public void SetFullscreen(bool fullscreen)
    {
        if (_fullscreen == fullscreen) return;
        _fullscreen = fullscreen;
        if (!fullscreen)
            while (_held.TryDequeue(out var n)) Display(n);
    }

    private void Display(Notice n)
    {
        var s = settings().Alerts;
        if (s.Style == NotificationStyle.Windows)
        {
            tray.ShowNotification(n.Title, n.Body, n.Kind is NoticeKind.Alert, () => openApp(n.Page, n.Arg));
            return;
        }
        // Clicked on the cards' thread; the app is opened from this one.
        void Click()
        {
            if (_ui is { } ui) ui.Post(_ => openApp(n.Page, n.Arg), null);
            else openApp(n.Page, n.Arg);
        }
        // Its settings icon: the app's own Notifications settings (the user, 2026-12-14).
        void Settings()
        {
            if (_ui is { } ui) ui.Post(_ => openApp("settings", "notifications"), null);
            else openApp("settings", "notifications");
        }
        _cards.Show(n, s.CardSeconds, Click, Settings);
    }

    public void CloseAll()
    {
        _held.Clear();
        _cards.Dispose();
    }
}

/// <summary>
/// The cards on screen, stacked in the bottom-right corner, on a thread of their own (2026-11-29): on the agent's window
/// thread a card stopped for as long as anything else there took (the taskbar's readings, widgets, the tray menu). The
/// thread starts with the first card. Each step of a slide or fade is one of Windows' own screen updates (DwmFlush), not a
/// 16 ms timer's, which Windows fires late and unevenly.
/// </summary>
/// <param name="place">Where the cards go and whether they're cut at its right edge; null: the main screen's working area (a test's is off every screen).</param>
internal sealed class CardStack(Func<(Rectangle Area, bool Cut)>? place = null) : IDisposable
{
    /// <summary>At most this many cards on screen; the oldest makes room.</summary>
    public const int MaxCards = 3;

    private readonly Lock _lock = new();
    private Thread? _thread;
    private Control? _pump;
    private bool _disposed;
    private int _up;

    // Cards' thread only: the cards in the stack, oldest first (one that's fading out has left it), and every card there is.
    private readonly List<ToastForm> _open = [];
    private readonly List<ToastForm> _all = [];
    private System.Windows.Forms.Timer? _waiting;
    private bool _framing;
    private double _lastFrame;

    /// <summary>How many cards are on screen or about to be (any thread).</summary>
    public int Up => Volatile.Read(ref _up);

    /// <summary>The last card has gone (cards' thread).</summary>
    public event Action? Emptied;

    /// <summary>Shows a card (any thread).</summary>
    /// <param name="onSettings">What its settings icon does.</param>
    public void Show(Notice n, int seconds, Action onClick, Action? onSettings = null)
    {
        Interlocked.Increment(ref _up);
        if (Post(() => Add(n, seconds, onClick, onSettings))) return;
        Interlocked.Decrement(ref _up);
    }

    private bool Post(Action work)
    {
        lock (_lock)
        {
            if (_disposed) return false;
            if (_thread is null)
            {
                using var ready = new ManualResetEventSlim();
                // Highest within the agent's below-normal priority: an ordinary app's, so a card moves evenly beside a busy one.
                _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "Notification cards", Priority = ThreadPriority.Highest };
                _thread.SetApartmentState(ApartmentState.STA);
                _thread.Start();
                ready.Wait(5000);
            }
            try { _pump!.BeginInvoke(work); return true; }
            catch (Exception ex) { Log.Write("notice", $"Expected to reach the cards' thread; failed: {ex.Message}"); return false; }
        }
    }

    private void Run(ManualResetEventSlim ready)
    {
        // Each thread has its own: without one, an error in a card's window would show Windows Forms' error box.
        Application.ThreadException += (_, e) => Log.Error("notice", e.Exception);
        _pump = new Control();
        _ = _pump.Handle;
        _waiting = new System.Windows.Forms.Timer { Interval = 100 };
        _waiting.Tick += (_, _) => Frame();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        ready.Set();
        Application.Run();
    }

    /// <summary>The resolution changed or a screen came or went: the cards up go where they belong now (they were left off screen).</summary>
    private void OnDisplayChanged(object? sender, EventArgs e) => Post(Relayout);

    private void Add(Notice n, int seconds, Action onClick, Action? onSettings)
    {
        ToastForm? toast = null;
        try
        {
            // Keep at most three cards; the oldest makes room (it leaves the list as it starts to fade).
            while (_open.Count >= MaxCards) _open[0].Dismiss();

            toast = new ToastForm(n, seconds, onClick, onSettings, wake: Wake,
                onLeaving: () => _open.Remove(toast!),
                onClosed: () =>
                {
                    _all.Remove(toast!);
                    // Once it has faded, the cards above it glide down into its place.
                    Relayout();
                    if (Interlocked.Decrement(ref _up) == 0) Emptied?.Invoke();
                });
            toast.Prepare(ScaleOf((place ?? MainScreen)().Area));
            _open.Add(toast);
            _all.Add(toast);
            Log.Write("notice", $"Card {n.Kind}{(n.Figure is null ? "" : " with its figure")}: {(toast.Moves ? "slides in" : "appears at once, Windows' animations are off")}, {_open.Count} on screen");
            Relayout();
        }
        catch (Exception ex)
        {
            Log.Error("notice", ex);
            // Already in the stack: closed as any other, which counts it out.
            if (toast is not null && _all.Contains(toast))
            {
                toast.Finish();
                return;
            }
            toast?.Dispose();
            if (Interlocked.Decrement(ref _up) == 0) Emptied?.Invoke();
        }
    }

    /// <summary>
    /// Stacks the cards from the bottom-right corner up, newest at the bottom: a new one slides in from the edge, the
    /// others glide to their new places (both at once with Windows' animations off).
    /// </summary>
    private void Relayout()
    {
        if (_open.Count == 0) return;
        var (area, cut) = (place ?? MainScreen)();
        float dpi = ScaleOf(area);
        foreach (var t in _open) t.Rescale(dpi);
        int margin = (int)Math.Round(16 * dpi), gap = (int)Math.Round(10 * dpi);
        int y = area.Bottom - margin;
        for (int i = _open.Count - 1; i >= 0; i--)
        {
            var t = _open[i];
            y -= t.CardSize.Height;
            t.Place(area.Right - margin - t.CardSize.Width, y, area.Right, cut);
            y -= gap;
        }
        Wake();
    }

    /// <summary>
    /// The main screen's working area. Cut at its edge only where there's something past it to be drawn over (another
    /// screen, a taskbar on that side): a window changing size at every step of the slide is more for Windows to do than one
    /// that only moves.
    /// </summary>
    private static (Rectangle Area, bool Cut) MainScreen()
    {
        var screen = Screen.PrimaryScreen!;
        var area = screen.WorkingArea;
        return (area, area.Right < screen.Bounds.Right
            || Screen.AllScreens.Any(s => s.Bounds.Left >= screen.Bounds.Right && s.Bounds.Top < area.Bottom && s.Bounds.Bottom > area.Top));
    }

    /// <summary>The scale of the screen the cards go on (1.25 for 125%).</summary>
    private static float ScaleOf(Rectangle area)
    {
        if (Win32.GetDpiForMonitor(Win32.MonitorFromPoint(new Win32.POINT(area.Right - 1, area.Bottom - 1), Win32.MONITOR_DEFAULTTONEAREST), 0, out uint dpi, out _) == 0 && dpi > 0) return dpi / 96f;
        return 1;
    }

    /// <summary>Frames drawn, and the longest time between two that followed one another, since it was made (any thread).</summary>
    internal (int Frames, double LongestMs) Pace { get; private set; }

    /// <summary>Something began to move: frames follow one another until nothing does.</summary>
    private void Wake()
    {
        if (_framing) return;
        _framing = true;
        _lastFrame = 0;
        _waiting!.Stop();
        _pump!.BeginInvoke(Frame);
    }

    private void Frame()
    {
        double now = CardClock.Now;
        // A card that stops for a moment while it moves (the user, 2026-11-28: "it got stuck for a second" while leaving):
        // said with how long, so the log shows what was going on then.
        if (_framing && _lastFrame > 0 && now - _lastFrame > 100)
            Log.Write("notice", $"Card frame late: {now - _lastFrame:0} ms after the one before; managed memory {GC.GetTotalMemory(false) / 1048576} MB, {GC.CollectionCount(2)} full collections so far, last pause {GC.GetGCMemoryInfo().PauseDurations[0].TotalMilliseconds:0} ms");
        if (_framing && _lastFrame > 0) Pace = (Pace.Frames + 1, Math.Max(Pace.LongestMs, now - _lastFrame));
        _lastFrame = now;
        bool busy = false, hover = false;
        foreach (var t in _all.ToList())
        {
            // A card that fails is closed and the rest go on.
            try { busy |= t.Step(now); }
            catch (Exception ex)
            {
                Log.Error("notice", ex);
                try { t.Finish(); } catch (Exception again) { Log.Error("notice", again); }
            }
            hover |= t.Hovered;
        }
        _framing = busy;
        if (busy)
        {
            // Windows' next screen update. Not composing (screen off, remote): it returns at once, and a short wait does.
            double before = CardClock.Now;
            if (Win32.DwmFlush() != 0 || CardClock.Now - before < 0.5) Thread.Sleep(5);
            _pump!.BeginInvoke(Frame);
            return;
        }
        if (_all.Count == 0) { _waiting!.Stop(); return; }
        // Slowly while they only wait (quicker while hovered, to see the pointer leave).
        int every = hover ? 33 : 100;
        if (_waiting!.Interval != every) _waiting.Interval = every;
        if (!_waiting.Enabled) _waiting.Start();
    }

    public void Dispose()
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        Thread? thread;
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            thread = _thread;
            if (thread is null) return;
            try { _pump!.BeginInvoke(() => { foreach (var t in _all.ToList()) t.Finish(); Application.ExitThread(); }); }
            catch (Exception ex) { Log.Write("notice", $"Closing the cards failed: {ex.Message}"); return; }
        }
        thread.Join(1000);
    }
}

/// <summary>Milliseconds that move on evenly: Environment.TickCount64 steps 16 ms at a time, so a slide timed with it moves in jerks.</summary>
internal static class CardClock
{
    public static double Now => System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
}

/// <summary>
/// The cards' motion (1.23.0, mock-up section 9): in from the screen's right edge and to a new place in the stack in 250 ms,
/// easing out as CSS's cubic-bezier(0, 0, 0, 1) does; out with a 150 ms fade. Windows' animations off: none of it.
/// </summary>
internal static class ToastMotion
{
    public const double SlideMs = 250, FadeOutMs = 150;

    /// <summary>
    /// cubic-bezier(0, 0, 0, 1) at <paramref name="t"/> (0 to 1): with both handles on the left, its x is s³ and its y
    /// 3s² − 2s³, so s is the cube root of t. Quick at first, settling gently.
    /// </summary>
    public static double Ease(double t)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        double s = Math.Cbrt(t);
        return s * s * (3 - 2 * s);
    }
}

/// <summary>
/// A notification card: a per-pixel-alpha window that slides in, never takes focus, and pauses while hovered. Its picture
/// is drawn once (again only when the hover changes) and kept in a memory DC, so a slide or a glide only moves it.
/// </summary>
internal sealed class ToastForm : Form
{
    private const int WM_DPICHANGED = 0x2E0, WM_NCHITTEST = 0x84, WM_MOUSEMOVE = 0x200, WM_LBUTTONUP = 0x202, WM_RBUTTONUP = 0x205;
    private const int HTCLIENT = 1, HTTRANSPARENT = -1;

    private readonly Notice _notice;
    private readonly Action _onClick;
    private readonly Action? _onSettings;
    private readonly Action _wake;
    private readonly Action _onLeaving;
    private readonly Action _onClosed;
    private readonly LayeredSurface _surface = new();
    private readonly double _lifetimeMs;
    // When each began, in CardClock's time; NaN: at its first frame, so a slow start doesn't skip the beginning of a slide.
    private double _shownAt, _hoverStartedAt, _pausedMs, _enterAt = double.NaN, _leaveAt = double.NaN, _moveAt = double.NaN;
    private bool _hover, _closing, _closed, _placed, _moving;
    private double _alpha, _leaveFrom;
    // In the picture: the card (the rest is its shadow) and its two buttons, in pixels; and the one under the pointer.
    private Rectangle _card;
    private RectangleF _closeRect, _settingsRect;
    private CardButton _hot;
    // The card's top-left on screen: where it is, and where a slide or glide started and ends.
    private PointF _at, _from, _to;
    // The working area's right edge: nothing is drawn past it, so the card comes out from behind it.
    private int _edge = int.MaxValue;
    private bool _cut = true;

    /// <summary>Whether it moves: Windows' animation setting, read when it's made.</summary>
    public bool Moves { get; } = Win32.ClientAreaAnimation;

    /// <summary>The card's size in pixels, without its shadow.</summary>
    public Size CardSize => _card.Size;

    /// <summary>Whether the pointer is on it.</summary>
    public bool Hovered => _hover;

    /// <param name="wake">Called when it begins to move or fade, for the frames to start.</param>
    public ToastForm(Notice notice, int seconds, Action onClick, Action? onSettings, Action wake, Action onLeaving, Action onClosed)
    {
        _notice = notice;
        _onClick = onClick;
        _onSettings = onSettings;
        _wake = wake;
        _onLeaving = onLeaving;
        _onClosed = onClosed;
        _lifetimeMs = Math.Clamp(seconds, 3, 60) * 1000.0;
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-10000, -10000);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Win32.WS_EX_LAYERED | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    /// <summary>Draws the card, so its size is known before it's placed. Not shown yet.</summary>
    /// <param name="scale">
    /// The scale of the screen it goes on. Not its window's own: that's off every screen until then, with the scale of
    /// whichever is nearest, the wrong one on a PC with two (issue #18).
    /// </param>
    public void Prepare(float scale)
    {
        _ = Handle;
        _scale = scale;
        Render();
    }

    /// <summary>The screen it's on has another scale now: drawn again for it.</summary>
    public void Rescale(float scale)
    {
        if (_closed || scale == _scale) return;
        _scale = scale;
        Render();
        if (_placed) Present();
    }

    private float _scale = 1;

    /// <summary>
    /// Puts the card's top-left at (<paramref name="x"/>, <paramref name="y"/>) on screen. The first time it slides in from
    /// <paramref name="edge"/> (the working area's right edge, where it's cut when <paramref name="cut"/>); after that it
    /// glides to its new place.
    /// </summary>
    public void Place(int x, int y, int edge, bool cut)
    {
        if (_closed) return;
        _edge = edge;
        _cut = cut;
        var target = new PointF(x, y);
        if (!_placed)
        {
            _placed = true;
            _shownAt = CardClock.Now;
            _to = target;
            if (Moves)
            {
                // Its left edge on the screen's edge: hidden, then out from behind it.
                _from = _at = new PointF(edge, y);
                _moving = true;
                _alpha = 0;
            }
            else
            {
                _at = target;
                _alpha = 1;
            }
            Show();
            Present();
            return;
        }
        if (target == _to) return;
        _to = target;
        if (Moves)
        {
            _from = _at;
            _moveAt = double.NaN;
            _moving = true;
        }
        else
        {
            _at = target;
            Present();
        }
    }

    /// <summary>Starts it fading out (at once with Windows' animations off); it leaves the stack now and closes after.</summary>
    public void Dismiss()
    {
        if (_closing || _closed) return;
        _closing = true;
        _onLeaving();
        if (!_placed)
        {
            Finish();
            return;
        }
        _leaveAt = double.NaN;
        _leaveFrom = _alpha;
        // Finished on the next frame rather than here: a click is still being handled in this window's own WndProc.
        _wake();
    }

    /// <summary>One frame: where it is and how solid at <paramref name="now"/>. True while it's moving or fading.</summary>
    public bool Step(double now)
    {
        if (_closed) return false;
        bool changed = false, busy = false;
        if (_moving)
        {
            if (double.IsNaN(_moveAt)) _moveAt = now;
            double t = (now - _moveAt) / ToastMotion.SlideMs;
            if (t >= 1)
            {
                _at = _to;
                _moving = false;
            }
            else
            {
                double e = ToastMotion.Ease(t);
                _at = new PointF((float)(_from.X + (_to.X - _from.X) * e), (float)(_from.Y + (_to.Y - _from.Y) * e));
                busy = true;
            }
            changed = true;
        }
        if (_closing)
        {
            if (double.IsNaN(_leaveAt)) _leaveAt = now;
            double t = Moves ? (now - _leaveAt) / ToastMotion.FadeOutMs : 1;
            if (t >= 1)
            {
                Finish();
                return false;
            }
            _alpha = _leaveFrom * (1 - t);
            changed = busy = true;
        }
        else
        {
            if (_alpha < 1)
            {
                if (double.IsNaN(_enterAt)) _enterAt = now;
                _alpha = ToastMotion.Ease((now - _enterAt) / ToastMotion.SlideMs);
                changed = true;
                busy |= _alpha < 1;
            }
            if (_hover && !ScreenCard.Contains(Cursor.Position))
            {
                _pausedMs += now - _hoverStartedAt;
                _hover = false;
                Point(CardButton.None);
                Render();
                changed = true;
            }
            double visible = now - _shownAt - _pausedMs - (_hover ? now - _hoverStartedAt : 0);
            if (visible >= _lifetimeMs)
            {
                Dismiss();
                return true;
            }
        }
        if (changed) Present();
        return busy;
    }

    /// <summary>The card on screen, where it is now (its shadow left out).</summary>
    private Rectangle ScreenCard => new((int)Math.Round(_at.X), (int)Math.Round(_at.Y), _card.Width, _card.Height);

    /// <summary>Closes it now.</summary>
    public void Finish()
    {
        if (_closed) return;
        _closed = true;
        // One closed for a failure hasn't left the stack yet: left in it, the next cards wait for ever for it to make room.
        if (!_closing)
        {
            _closing = true;
            _onLeaving();
        }
        _surface.Dispose();
        try { Close(); }
        catch (Exception ex) { Log.Error("notice", ex); } // gone from the stack all the same
        _onClosed();
    }

    private void Render()
    {
        if (!IsHandleCreated || _closed) return;
        using var bmp = ToastRenderer.Render(_notice, _scale, _hover, DarkMenuRenderer.Light, DarkMenuRenderer.Grey, _hot, out _closeRect, out _settingsRect, out _card);
        _surface.Set(bmp);
    }

    /// <summary>Which of the card's buttons is at a point of the picture.</summary>
    private CardButton ButtonAt(Point p) => _closeRect.Contains(p) ? CardButton.Close : _settingsRect.Contains(p) ? CardButton.Settings : CardButton.None;

    /// <summary>The pointer is on a button, or off them: the hand, and the button lit when it's next drawn.</summary>
    private void Point(CardButton button)
    {
        _hot = button;
        Cursor = button == CardButton.None ? Cursors.Default : Cursors.Hand;
    }

    /// <summary>Puts the picture where the card is now, cut at the screen's edge, as solid as it is now.</summary>
    private void Present()
    {
        if (!IsHandleCreated || _closed) return;
        int left = (int)Math.Round(_at.X) - _card.X, top = (int)Math.Round(_at.Y) - _card.Y;
        int width = _cut ? Math.Min(_surface.Size.Width, _edge - left) : _surface.Size.Width;
        byte alpha = (byte)Math.Round(Math.Clamp(_alpha, 0, 1) * 255);
        _surface.Present(Handle, new Point(left, top), width, width > 0 ? alpha : (byte)0);
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            // It's drawn for the screen it goes on (Prepare): the size Windows suggests here would only be in the way.
            case WM_DPICHANGED:
                return;
            case WM_NCHITTEST:
            {
                // The shadow isn't the card: the pointer there goes to the card below it, if any.
                long lp = m.LParam.ToInt64();
                var p = new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
                m.Result = ScreenCard.Contains(p) ? HTCLIENT : HTTRANSPARENT;
                return;
            }
            case WM_MOUSEMOVE:
            {
                if (_closing) break;
                var button = ButtonAt(PointToClient(Cursor.Position));
                bool came = !_hover;
                if (!came && button == _hot) break;
                if (came)
                {
                    _hover = true;
                    _hoverStartedAt = CardClock.Now;
                }
                Point(button);
                Render();
                Present();
                if (came) _wake();
                break;
            }
            case WM_LBUTTONUP:
            {
                var at = PointToClient(Cursor.Position);
                if (!_card.Contains(at)) return;
                switch (ButtonAt(at))
                {
                    case CardButton.None: _onClick(); break;
                    case CardButton.Settings: _onSettings?.Invoke(); break;
                }
                Dismiss();
                return;
            }
            case WM_RBUTTONUP:
                if (_card.Contains(PointToClient(Cursor.Position))) Dismiss();
                return;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _surface.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>A card's buttons, at its top right while the pointer is on it.</summary>
internal enum CardButton { None, Close, Settings }

/// <summary>
/// Draws a notification card (1.24, mock-up UxfaZbsBHHZWGfC8imKkz3, A): one picture, the app's or game's own icon or, where
/// there is none, one of RigSight's in the same shape (see <see cref="CardIcons"/>); the title and the sentence beside it;
/// a settings icon and the × on hover, each lit when the pointer is on it; and for a notice that carries one, its figure against its usual. No line with RigSight's name and no
/// badge on the icon (the user, 2026-11-30: people know whose card it is, and the same glyph showed twice). A solid
/// dark card with a thin edge and a soft shadow, in the app's Theme (dark, grey or light).
/// </summary>
internal static class ToastRenderer
{
    /// <summary>The card, in pixels at 100%: its width, its corners, its padding and the icon.</summary>
    internal const float CardWidth = 392, Radius = 12, PadX = 16, PadY = 14, IconSize = 40, IconRadius = 9;

    /// <summary>The room round the card for its shadow, at 100%.</summary>
    internal const float Inset = 12;

    // The notice drawn inside a game by RivaTuner (WidgetRenderer.RtssNoticeText) keeps the old card's colours, always dark.
    internal static readonly Color Bg = Color.FromArgb(250, 22, 22, 22);
    internal static readonly Color Text = Color.FromArgb(255, 255, 255);
    internal static readonly Color Muted = Color.FromArgb(163, 163, 163);

    /// <summary>A theme's colours for the card.</summary>
    private sealed record Look(Color Bg, Color Edge, Color Text, Color Body, Color Faint, Color Close, Color CloseHover,
        Color FigureBg, Color Track, Color Band, Color DotRing, int Shadow, bool Light);

    // Solid, in the colours of the card before 1.23.0 (user's ruling 2026-11-29: what was behind showing through felt odd):
    // dark #161616 with an edge of #2E2E2E, text white, the sentence #BDBDBD.
    private static readonly Look DarkLook = new(Color.FromArgb(22, 22, 22), Color.FromArgb(46, 46, 46),
        Color.FromArgb(255, 255, 255), Color.FromArgb(189, 189, 189), Color.FromArgb(140, 140, 140), Color.FromArgb(163, 163, 163), Color.FromArgb(24, 255, 255, 255),
        Color.FromArgb(13, 255, 255, 255), Color.FromArgb(90, 90, 90),
        Color.FromArgb(77, 237, 237, 237), Color.FromArgb(42, 42, 42), 120, false);
    // As the app's Grey theme: a lighter card, the same build.
    private static readonly Look GreyLook = new(Color.FromArgb(48, 48, 48), Color.FromArgb(72, 72, 72),
        Color.FromArgb(255, 255, 255), Color.FromArgb(200, 200, 200), Color.FromArgb(150, 150, 150), Color.FromArgb(173, 173, 173), Color.FromArgb(28, 255, 255, 255),
        Color.FromArgb(15, 255, 255, 255), Color.FromArgb(110, 110, 110),
        Color.FromArgb(77, 237, 237, 237), Color.FromArgb(58, 58, 58), 120, false);
    // Light, as the app's Light theme: near-white with a thin dark edge.
    private static readonly Look LightLook = new(Color.FromArgb(255, 255, 255), Color.FromArgb(211, 211, 211),
        Color.FromArgb(0, 0, 0), Color.FromArgb(85, 85, 85), Color.FromArgb(110, 110, 110), Color.FromArgb(85, 85, 85), Color.FromArgb(16, 0, 0, 0),
        Color.FromArgb(10, 0, 0, 0), Color.FromArgb(185, 185, 185),
        Color.FromArgb(56, 0, 0, 0), Color.FromArgb(242, 242, 242), 50, true);

    private static readonly Dictionary<int, Bitmap?> Logos = [];
    internal static readonly Widgets.RecentIcons Icons = new();

    /// <summary>Each kind's colour as the old card drew it (its bar and label), still used inside a game by RivaTuner.</summary>
    public static Color Accent(NoticeKind kind, bool light = false, bool almostEmpty = false) => (kind, light) switch
    {
        (NoticeKind.DeviceBattery, false) when !almostEmpty => Color.FromArgb(251, 191, 36),
        (NoticeKind.DeviceBattery, true) when !almostEmpty => Color.FromArgb(180, 83, 9),
        (NoticeKind.Alert or NoticeKind.FanStopped or NoticeKind.DriveFailing or NoticeKind.DeviceBattery, false) => Color.FromArgb(248, 113, 113),
        (NoticeKind.Recap or NoticeKind.Rewind or NoticeKind.Memory or NoticeKind.Startup or NoticeKind.Weekly, false) => Color.FromArgb(91, 140, 255),
        (NoticeKind.Fans or NoticeKind.Drive or NoticeKind.Usual or NoticeKind.Slowed or NoticeKind.Change or NoticeKind.Space or NoticeKind.Fps, false) => Color.FromArgb(251, 191, 36),
        (NoticeKind.Session, false) => Color.FromArgb(61, 220, 151),
        (NoticeKind.Crash or NoticeKind.Internet or NoticeKind.Agent, false) => Color.FromArgb(251, 191, 36),
        (NoticeKind.InternetBack, false) => Color.FromArgb(61, 220, 151),
        (_, false) => Color.FromArgb(177, 140, 255),
        (NoticeKind.Alert or NoticeKind.FanStopped or NoticeKind.DriveFailing or NoticeKind.DeviceBattery, true) => Color.FromArgb(185, 28, 28),
        (NoticeKind.Recap or NoticeKind.Rewind or NoticeKind.Memory or NoticeKind.Startup or NoticeKind.Weekly, true) => Color.FromArgb(37, 99, 235),
        (NoticeKind.Fans or NoticeKind.Drive or NoticeKind.Usual or NoticeKind.Slowed or NoticeKind.Change or NoticeKind.Space or NoticeKind.Fps, true) => Color.FromArgb(180, 83, 9),
        (NoticeKind.Session, true) => Color.FromArgb(4, 120, 87),
        (NoticeKind.Crash or NoticeKind.Internet or NoticeKind.Agent, true) => Color.FromArgb(180, 83, 9),
        (NoticeKind.InternetBack, true) => Color.FromArgb(4, 120, 87),
        (_, true) => Color.FromArgb(124, 58, 237),
    };

    /// <summary>Each kind's label as the old card drew it, still used inside a game by RivaTuner.</summary>
    public static string KindLabel(NoticeKind kind) => kind switch
    {
        NoticeKind.Alert => Lang.T("TEMPERATURE ALERT"),
        NoticeKind.Recap => Lang.T("DAILY RECAP"),
        NoticeKind.Session => Lang.T("SESSION SUMMARY"),
        NoticeKind.Crash => Lang.T("WHAT HAPPENED"),
        NoticeKind.Overlay => Lang.T("OVERLAY"),
        NoticeKind.Rewind => Lang.T("REWIND"),
        NoticeKind.Internet => Lang.T("INTERNET DROP"),
        NoticeKind.InternetBack => Lang.T("INTERNET BACK"),
        NoticeKind.FanStopped or NoticeKind.Fans => Lang.T("FANS"),
        NoticeKind.DriveFailing or NoticeKind.Drive => Lang.T("DRIVE HEALTH"),
        NoticeKind.Usual => Lang.T("AGAINST YOUR USUAL"),
        NoticeKind.Slowed => Lang.T("TEMPERATURES"),
        NoticeKind.Change => Lang.T("WHAT CHANGED"),
        NoticeKind.Space => Lang.T("STORAGE"),
        NoticeKind.Memory => Lang.T("MEMORY"),
        NoticeKind.Startup => Lang.T("STARTS WITH WINDOWS"),
        NoticeKind.Weekly => Lang.T("WEEKLY RECAP"),
        NoticeKind.Timer => Lang.T("TIMER"),
        NoticeKind.Fps => Lang.T("GAMES"),
        NoticeKind.DeviceBattery => Lang.T("BATTERY"),
        NoticeKind.LookBack => Lang.T("THE LAST 2 MINUTES"),
        NoticeKind.CloseUp => Lang.T("CLOSE-UP"),
        NoticeKind.Agent => Lang.T("BACKGROUND AGENT"),
        NoticeKind.Preview => Lang.T("NOTIFICATIONS"),
        _ => Lang.T("UPDATE"),
    };

    /// <summary>
    /// The colour of RigSight's own icon: red for a problem, amber for what needs a look, green for the internet back, blue
    /// for recaps and notes, violet for RigSight's own. White on it reads in every theme.
    /// </summary>
    public static Color TileColor(NoticeKind kind, bool almostEmpty = false) => kind switch
    {
        NoticeKind.DeviceBattery => almostEmpty ? Color.FromArgb(200, 64, 63) : Color.FromArgb(183, 115, 13),
        NoticeKind.Alert or NoticeKind.Crash or NoticeKind.Internet or NoticeKind.FanStopped or NoticeKind.DriveFailing => Color.FromArgb(200, 64, 63),
        NoticeKind.Fans or NoticeKind.Drive or NoticeKind.Usual or NoticeKind.Slowed or NoticeKind.Change or NoticeKind.Space or NoticeKind.Fps => Color.FromArgb(183, 115, 13),
        NoticeKind.InternetBack => Color.FromArgb(20, 134, 95),
        NoticeKind.Recap or NoticeKind.Session or NoticeKind.Rewind or NoticeKind.Memory or NoticeKind.Startup or NoticeKind.Weekly => Color.FromArgb(53, 104, 216),
        _ => Color.FromArgb(122, 82, 214),
    };

    /// <summary>The amber of the figure's stretch above the usual: it needs a look.</summary>
    private static Color Over(bool light) => light ? Color.FromArgb(180, 83, 9) : Color.FromArgb(251, 191, 36);

    /// <summary>RigSight's own icon for a notice without an app's: what it's about.</summary>
    public static CardIcon IconOf(Notice n) => n.Picture ?? n.Kind switch
    {
        NoticeKind.Alert => CardIcon.Thermometer,
        NoticeKind.Slowed => CardIcon.ChipSlowed,
        // "More PC problems than usual" is a crash count, not heat.
        NoticeKind.Usual => n.Page == "crashes" ? CardIcon.Warning : CardIcon.Thermometer,
        NoticeKind.Crash => CardIcon.Window,
        NoticeKind.Internet => CardIcon.RouterOff,
        NoticeKind.InternetBack => CardIcon.RouterOk,
        NoticeKind.DeviceBattery => CardIcon.Battery,
        NoticeKind.FanStopped or NoticeKind.Fans => CardIcon.Fan,
        NoticeKind.DriveFailing or NoticeKind.Drive => CardIcon.DriveWarning,
        NoticeKind.Space => CardIcon.Drive,
        NoticeKind.Change => CardIcon.Arrows,
        NoticeKind.LookBack => CardIcon.Flag,
        NoticeKind.CloseUp => CardIcon.Gauge,
        NoticeKind.Memory => CardIcon.Memory,
        NoticeKind.Startup => CardIcon.Power,
        NoticeKind.Recap or NoticeKind.Weekly => CardIcon.Calendar,
        NoticeKind.Session => CardIcon.Controller,
        NoticeKind.Fps => CardIcon.Gauge,
        NoticeKind.Rewind => CardIcon.Rewind,
        NoticeKind.Timer => CardIcon.Timer,
        _ => CardIcon.Logo,
    };

    public static Bitmap Render(Notice n, float scale, bool hover, out RectangleF closeRect) =>
        Render(n, scale, hover, DarkMenuRenderer.Light, DarkMenuRenderer.Grey, out closeRect, out _);

    internal static Bitmap Render(Notice n, float scale, bool hover, bool light, out RectangleF closeRect, bool grey = false) =>
        Render(n, scale, hover, light, grey, out closeRect, out _);

    internal static Bitmap Render(Notice n, float scale, bool hover, bool light, bool grey, out RectangleF closeRect, out Rectangle card) =>
        Render(n, scale, hover, light, grey, CardButton.None, out closeRect, out _, out card);

    /// <param name="hot">The button the pointer is on: a round shade behind it and its icon in the text's own colour.</param>
    /// <param name="closeRect">The × in the picture's pixels (drawn on hover only).</param>
    /// <param name="settingsRect">The settings icon, left of it.</param>
    /// <param name="card">The card in the picture's pixels; the rest is its shadow.</param>
    internal static Bitmap Render(Notice n, float scale, bool hover, bool light, bool grey, CardButton hot, out RectangleF closeRect, out RectangleF settingsRect, out Rectangle card)
    {
        var look = light ? LightLook : grey ? GreyLook : DarkLook;
        using var titleFont = TextFont("Segoe UI Semibold", 16, scale);
        using var bodyFont = TextFont("Segoe UI", 14, scale);
        // The title ends before the two buttons, whether they show or not, so nothing moves or is covered on hover.
        float textX = PadX + IconSize + 13, textW = CardWidth - textX - PadX, titleW = CardWidth - textX - 36 - ButtonStep;

        // The title wraps onto a second line rather than cut off its end: "You played Phantom Blade Zero for 2 hours…" must
        // still say how long. Past two lines it ends in "…" at a word. A number stays on the line of its unit ("2 hours").
        string title, body = NoticeWords.KeepUnits(n.Body);
        float titleLine, titleH, bodyH;
        using (var tmp = new Bitmap(1, 1))
        using (var mg = Graphics.FromImage(tmp))
        {
            mg.TextRenderingHint = TextHint;
            bool plain = CardText.Plain(n.Title);
            using var wide = new Font("Segoe UI Semibold", MathF.Round(16 * scale), FontStyle.Regular, GraphicsUnit.Pixel);
            title = TwoLines(n.Title, t => plain && Widgets.DirectWriteText.Width(t, wide) is { } w ? w / scale
                : mg.MeasureString(t, titleFont, 10000, StringFormat.GenericTypographic).Width, titleW - 1);
            titleLine = titleFont.GetHeight(mg);
            float measured = mg.MeasureString(title, titleFont, (int)titleW, StringFormat.GenericTypographic).Height;
            titleH = Math.Min(measured, titleLine * 2.2f) > titleLine * 1.5f ? titleLine * 2 : titleLine;
            bodyH = n.Body.Length == 0 ? 0 : mg.MeasureString(body, bodyFont, (int)textW, StringFormat.GenericTypographic).Height;
        }
        using var titleText = CardText.Lay(title, "Segoe UI Semibold", 16, scale, titleW * scale, 2);
        using var bodyText = n.Body.Length == 0 ? null : CardText.Lay(body, "Segoe UI", 14, scale, textW * scale);
        if (titleText is not null) titleH = titleText.Height / scale;
        if (bodyText is not null) bodyH = bodyText.Height / scale;
        // A title alone, with nothing under it, sits beside the middle of its picture.
        float titleY = bodyH == 0 && titleH < IconSize && n.Figure is null ? PadY + (IconSize - titleH) / 2 : PadY - 1;
        float bodyY = titleY + titleH + 3;
        float textBottom = bodyY + bodyH;
        float figureY = textBottom + 10, figureH = 42;
        if (n.Figure is not null) textBottom = figureY + figureH;
        float height = MathF.Ceiling((Math.Max(PadY + IconSize, textBottom) + PadY) * scale) / scale;

        int w = (int)Math.Ceiling((CardWidth + Inset * 2) * scale), h = (int)Math.Ceiling((height + Inset * 2) * scale);
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextHint;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        // No half-pixel offset: with it every glyph and the 1 px edge were drawn across two pixels, and the card looked
        // blurry (the user, 2026-11-28). Text lines also start on whole pixels (see Px).
        g.Clear(Color.Transparent);
        g.ScaleTransform(scale, scale);
        g.TranslateTransform(Px(Inset, scale), Px(Inset, scale));

        // Shapes the other way round: with the half-pixel offset a side on a whole pixel is drawn on it, without it across two
        // (the card's edge and its icon looked soft, issue #18). Every shape starts and ends on whole pixels.
        g.PixelOffsetMode = PixelOffsetMode.Half;
        float cardW = Px(CardWidth, scale);
        var cardRect = new RectangleF(0, 0, cardW, height);
        using (var path = RoundRect(cardRect, Radius))
        {
            Shadow(g, cardRect, path, look);
            using var bg = new SolidBrush(look.Bg);
            g.FillPath(bg, path);
            float line = MathF.Max(1, MathF.Floor(scale)) / scale;
            using var edge = new Pen(look.Edge, line);
            using var inner = RoundRect(new RectangleF(line / 2, line / 2, cardW - line, height - line), Radius - line / 2);
            g.DrawPath(edge, inner);
        }

        var close = new RectangleF(CardWidth - 8 - 24, 8, 24, 24);
        var settings = close with { X = close.X - ButtonStep };
        if (hover)
        {
            if (hot != CardButton.None)
            {
                using var hb = new SolidBrush(look.CloseHover);
                g.FillEllipse(hb, hot == CardButton.Close ? close : settings);
            }
            Gear(g, settings, hot == CardButton.Settings ? look.Text : look.Close);
            using var xp = new Pen(hot == CardButton.Close ? look.Text : look.Close, 1.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float c = 4.2f, cx = close.X + 12, cy = close.Y + 12;
            g.DrawLine(xp, cx - c, cy - c, cx + c, cy + c);
            g.DrawLine(xp, cx + c, cy - c, cx - c, cy + c);
        }

        Picture(g, n, new RectangleF(Px(PadX, scale), Px(PadY, scale), Px(IconSize, scale), Px(IconSize, scale)), scale);
        g.PixelOffsetMode = PixelOffsetMode.None;

        // The title and the sentence under it.
        using var trim = (StringFormat)StringFormat.GenericTypographic.Clone();
        trim.Trimming = StringTrimming.EllipsisWord;
        trim.FormatFlags |= StringFormatFlags.LineLimit;
        int At(float v) => (int)MathF.Round(Px(Inset, scale) * scale + v * scale);
        if (titleText?.Draw(g, look.Text, At(textX), At(titleY)) != true)
        {
            using var tb = new SolidBrush(look.Text);
            g.DrawString(title, titleFont, tb, new RectangleF(Px(textX, scale), Px(titleY, scale), titleW, titleH + 2), trim);
        }
        if (bodyH > 0 && bodyText?.Draw(g, look.Body, At(textX), At(bodyY)) != true)
        {
            using var bb = new SolidBrush(look.Body);
            g.DrawString(body, bodyFont, bb, new RectangleF(Px(textX, scale), Px(bodyY, scale), textW, bodyH + 4), StringFormat.GenericTypographic);
        }

        if (n.Figure is { } f) Figure(g, f, new RectangleF(Px(textX, scale), Px(figureY, scale), Px(textW, scale), Px(figureH, scale)), look, scale);

        RectangleF InPicture(RectangleF r) => new((r.X + Inset) * scale, (r.Y + Inset) * scale, r.Width * scale, r.Height * scale);
        (closeRect, settingsRect) = (InPicture(close), InPicture(settings));
        card = new Rectangle((int)Math.Round(Inset * scale), (int)Math.Round(Inset * scale), (int)Math.Round(CardWidth * scale), (int)Math.Round(height * scale));
        return bmp;
    }

    /// <summary>From one button to the next.</summary>
    private const float ButtonStep = 26;

    /// <summary>Windows' own settings icon (Windows 10 has it in its older icon font), its ink in the middle of the button.</summary>
    private static void Gear(Graphics g, RectangleF at, Color color)
    {
        using var path = new GraphicsPath();
        foreach (string name in (string[])["Segoe Fluent Icons", "Segoe MDL2 Assets"])
        {
            using var font = new Font(name, 14, FontStyle.Regular, GraphicsUnit.Pixel);
            if (!font.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            path.AddString("\uE713", font.FontFamily, 0, 14, PointF.Empty, StringFormat.GenericTypographic);
            break;
        }
        if (path.PointCount == 0) return;
        var ink = path.GetBounds();
        using var move = new Matrix();
        move.Translate(at.X + (at.Width - ink.Width) / 2 - ink.X, at.Y + (at.Height - ink.Height) / 2 - ink.Y);
        path.Transform(move);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    /// <summary>
    /// A title too wide for one line, broken so that its last line isn't one word on its own ("… reports a / failure") and a
    /// number stays with its unit ("the last 7 / days"); as it is when one line holds it, or two can't.
    /// </summary>
    internal static string TwoLines(string title, Func<string, float> width, float room)
    {
        if (width(title) <= room) return title;
        string? best = null;
        foreach (Match gap in Regex.Matches(title, " "))
        {
            string first = title[..gap.Index], rest = title[(gap.Index + 1)..];
            if (first.Length == 0 || rest.Length == 0) continue;
            if (width(first) > room) break;
            if (width(rest) > room) continue;
            bool unit = char.IsDigit(first[^1]) && char.IsLetter(rest[0]);
            // The fullest first line that leaves a fair last one; until there is one, whatever fits.
            if (best is null || (!unit && (rest.Contains(' ') || width(rest) >= room * 0.35f))) best = $"{first}\n{rest}";
        }
        return best ?? title;
    }

    /// <summary>A position in the card's units that lands on a whole screen pixel at <paramref name="scale"/>: text drawn
    /// from a fractional pixel is smoothed across two rows and reads soft.</summary>
    private static float Px(float v, float scale) => MathF.Round(v * scale) / scale;

    /// <summary>A font of a whole number of screen pixels at <paramref name="scale"/>, given in the card's units: 13.5 px letters have no sharp stems.</summary>
    private static Font TextFont(string family, float size, float scale) =>
        new(family, MathF.Round(size * scale) / scale, FontStyle.Regular, GraphicsUnit.Pixel);

    /// <summary>
    /// Text <see cref="CardText"/> can't set (Chinese, Arabic…): ClearType where it's on (it can be: the card under the text is solid), else
    /// smoothed in grey. Grey too on a screen standing upright, where ClearType's colours run the wrong way and blur the letters.
    /// </summary>
    private static TextRenderingHint TextHint =>
        SystemInformation.IsFontSmoothingEnabled && SystemInformation.FontSmoothingType == 2 && !(Screen.PrimaryScreen is { } s && s.Bounds.Height > s.Bounds.Width)
            ? TextRenderingHint.ClearTypeGridFit : TextRenderingHint.AntiAliasGridFit;

    /// <summary>A soft shadow round the card, a little lower than it, fading out over the inset (none under the card itself).</summary>
    private static void Shadow(Graphics g, RectangleF card, GraphicsPath cardPath, Look look)
    {
        var clip = g.Clip;
        g.SetClip(cardPath, CombineMode.Exclude);
        // Filled one inside the other, each adding what's darker there: outlines drawn side by side left faint rings.
        int last = 0;
        for (int d = (int)Inset; d >= 1; d--)
        {
            double fall = (Inset + 1 - d) / (Inset + 1);
            int a = (int)Math.Round(look.Shadow * fall * fall * fall);
            if (a <= last) continue;
            using var fill = new SolidBrush(Color.FromArgb(Math.Min(255, (int)Math.Round(255.0 * (a - last) / (255 - last))), 0, 0, 0));
            last = a;
            var r = RectangleF.Inflate(card, d, d);
            r.Offset(0, Math.Min(3, d * 0.5f));
            using var p = RoundRect(r, Radius + d);
            g.FillPath(fill, p);
        }
        g.Clip = clip;
        clip.Dispose();
    }

    /// <summary>The app's own icon, rounded; without one, RigSight's own for what the notice is about, or its logo.</summary>
    private static void Picture(Graphics g, Notice n, RectangleF r, float scale)
    {
        using var shape = RoundRect(r, IconRadius);
        if (IconFor(n.IconPath) is { } icon)
        {
            // Scaled once, with the best filter, to the exact pixels it covers: a texture brush stretching a 64 px (or 32 px)
            // image to 44 px left the game's icon soft (the user, 2026-11-28).
            int px = Math.Max(1, (int)Math.Round(r.Width * scale));
            using var sized = new Bitmap(px, px, PixelFormat.Format32bppArgb);
            using (var sg = Graphics.FromImage(sized))
            {
                sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                sg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                sg.SmoothingMode = SmoothingMode.HighQuality;
                sg.DrawImage(icon, new Rectangle(0, 0, px, px));
            }
            // Its corners rounded on the picture itself, then put down pixel for pixel (a texture brush under the card's own
            // scale lay between pixels at 125% and 175%).
            using var round = new Bitmap(px, px, PixelFormat.Format32bppArgb);
            using (var rg = Graphics.FromImage(round))
            using (var corner = RoundRect(new RectangleF(0, 0, px, px), IconRadius * scale))
            using (var tb = new TextureBrush(sized, WrapMode.Clamp))
            {
                rg.SmoothingMode = SmoothingMode.AntiAlias;
                rg.PixelOffsetMode = PixelOffsetMode.Half;
                rg.FillPath(tb, corner);
            }
            Unscaled(g, round, r);
            return;
        }
        var own = IconOf(n);
        if (own == CardIcon.Logo)
        {
            int px = (int)Math.Round(r.Width * scale);
            if (Logo(px) is { } logo)
            {
                if (logo.Width == px && logo.Height == px) Unscaled(g, logo, r);
                else g.DrawImage(logo, r);
            }
            return;
        }
        using (var tile = new SolidBrush(TileColor(n.Kind, n.AlmostEmpty))) g.FillPath(tile, shape);
        CardIcons.Draw(g, own, RectangleF.Inflate(r, -5.5f, -5.5f), n.Fill);
    }

    /// <summary>A picture at its own size, its corner on the whole pixel <paramref name="r"/> starts at.</summary>
    private static void Unscaled(Graphics g, Bitmap picture, RectangleF r)
    {
        var state = g.Save();
        PointF[] at = [r.Location];
        g.TransformPoints(CoordinateSpace.Device, CoordinateSpace.World, at);
        g.ResetTransform();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(picture, new Rectangle((int)MathF.Round(at[0].X), (int)MathF.Round(at[0].Y), picture.Width, picture.Height));
        g.Restore(state);
    }

    /// <summary>
    /// The figure line: the reading in big, a scale with the usual as a grey band labelled under it and an amber stretch from
    /// its top to an amber dot at the reading, and how far above it that is on the right.
    /// </summary>
    private static void Figure(Graphics g, Core.Notices.NoticeFigure f, RectangleF r, Look look, float scale)
    {
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using (var panel = RoundRect(r, 8))
        using (var pb = new SolidBrush(look.FigureBg))
            g.FillPath(pb, panel);
        g.PixelOffsetMode = PixelOffsetMode.None;
        using var bigFont = TextFont("Segoe UI Semibold", 15, scale);
        using var sideFont = TextFont("Segoe UI", 12, scale);
        using var labelFont = TextFont("Segoe UI", 11, scale);
        string big = f.ValueText, side = f.AboveText, label = f.UsualText;
        var fmt = StringFormat.GenericTypographic;
        using var bigText = CardText.Lay(big, "Segoe UI Semibold", 15, scale, float.MaxValue);
        using var sideText = CardText.Lay(side, "Segoe UI", 12, scale, float.MaxValue);
        using var labelText = CardText.Lay(label, "Segoe UI", 11, scale, float.MaxValue);
        float Wide(CardText? laid, string text, Font font) => laid is null ? g.MeasureString(text, font, 400, fmt).Width : laid.Width / scale;
        // One line with its top-left at (x, y) in the card's units, on whole pixels.
        void Line(CardText? laid, string text, Font font, Color color, float x, float y)
        {
            float inset = Px(Inset, scale) * scale;
            if (laid?.Draw(g, color, (int)MathF.Round(inset + x * scale), (int)MathF.Round(inset + y * scale)) == true) return;
            using var brush = new SolidBrush(color);
            g.DrawString(text, font, brush, Px(x, scale), Px(y, scale), fmt);
        }
        float bigW = Wide(bigText, big, bigFont), sideW = Wide(sideText, side, sideFont);
        float mid = r.Y + r.Height / 2;
        Line(bigText, big, bigFont, look.Text, r.X + 10, mid - (bigText is null ? bigFont.GetHeight(g) : bigText.Height / scale) / 2);
        Line(sideText, side, sideFont, look.Close, r.Right - 10 - sideW, mid - (sideText is null ? sideFont.GetHeight(g) : sideText.Height / scale) / 2);

        float sx = r.X + 10 + bigW + 10, sw = r.Right - 10 - sideW - 10 - sx, top = r.Y + 7;
        if (sw < 40) return;
        float X(double c) => sx + (float)(f.At(c) * sw);
        g.PixelOffsetMode = PixelOffsetMode.Half;
        float lineY = Px(top + 8, scale), lineH = MathF.Max(1, MathF.Round(2 * scale)) / scale;
        using (var track = new SolidBrush(look.Track)) g.FillRectangle(track, sx, lineY, sw, lineH);
        float lo = X(f.Low), hi = X(f.High);
        if (hi - lo < 10) (lo, hi) = ((lo + hi) / 2 - 5, (lo + hi) / 2 + 5);
        using (var band = new SolidBrush(look.Band))
        using (var bandPath = RoundRect(new RectangleF(lo, top + 4, hi - lo, 10), 5))
            g.FillPath(band, bandPath);
        float v = X(f.Value), from = X(f.High);
        var amber = Over(look.Light);
        using (var ov = new SolidBrush(amber)) g.FillRectangle(ov, from, lineY, Math.Max(0, v - from), lineH);
        using (var ringB = new SolidBrush(look.DotRing)) g.FillEllipse(ringB, v - 7, top + 2, 14, 14);
        using (var dot = new SolidBrush(amber)) g.FillEllipse(dot, v - 5, top + 4, 10, 10);
        g.PixelOffsetMode = PixelOffsetMode.None;
        float labelW = Wide(labelText, label, labelFont);
        float lx = Math.Clamp((X(f.Low) + X(f.High)) / 2 - labelW / 2, sx, Math.Max(sx, sx + sw - labelW));
        Line(labelText, label, labelFont, look.Faint, lx, top + 16);
    }

    /// <summary>RigSight's logo at <paramref name="size"/> pixels (a test copy's violet "T"), kept once drawn.</summary>
    private static Bitmap? Logo(int size)
    {
        size = Math.Max(8, size);
        lock (Logos)
        {
            if (Logos.TryGetValue(size, out var cached)) return cached;
            Bitmap? logo = null;
            try
            {
                if (RigsightPaths.IsTestInstance) logo = TestLogo.Draw(size);
                else
                {
                    using var icon = new Icon(Path.Combine(AppContext.BaseDirectory, "Rigsight.ico"), size, size);
                    logo = icon.ToBitmap();
                }
            }
            catch { }
            Logos[size] = logo;
            return logo;
        }
    }

    /// <summary>The app's own icon from its file, kept for the next card (null: none found).</summary>
    private static Bitmap? IconFor(string? path)
    {
        if (path is null) return null;
        return Icons.Get(path, p =>
        {
            try
            {
                // The biggest image the file has (Windows picks the nearest it holds), so it's only ever scaled down.
                using var icon = Icon.ExtractIcon(p, 0, 256);
                return icon?.ToBitmap();
            }
            catch { return null; }
        });
    }

    private static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

/// <summary>
/// A card's picture kept in a memory DC, so it can be moved and faded without drawing it again: each step of a slide is one
/// UpdateLayeredWindow call. Cut on its right at a given width (the screen's edge, during the slide in).
/// </summary>
internal sealed class LayeredSurface : IDisposable
{
    private IntPtr _memDc, _bitmap, _old;

    public Size Size { get; private set; }

    /// <summary>Takes <paramref name="picture"/> (copied; the caller keeps and disposes it).</summary>
    public void Set(Bitmap picture)
    {
        Release();
        IntPtr screenDc = Win32.GetDC(IntPtr.Zero);
        try
        {
            _memDc = Win32.CreateCompatibleDC(screenDc);
            _bitmap = picture.GetHbitmap(Color.FromArgb(0));
            _old = Win32.SelectObject(_memDc, _bitmap);
            Size = picture.Size;
        }
        finally
        {
            Win32.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    /// <summary>Shows the picture's left <paramref name="width"/> pixels at <paramref name="at"/>, as solid as <paramref name="opacity"/>.</summary>
    public void Present(IntPtr hwnd, Point at, int width, byte opacity)
    {
        if (_memDc == IntPtr.Zero || Size.Height <= 0) return;
        var size = new Win32.SIZE(Math.Clamp(width, 1, Size.Width), Size.Height);
        var source = new Win32.POINT(0, 0);
        var topLeft = new Win32.POINT(at.X, at.Y);
        var blend = new Win32.BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = opacity, AlphaFormat = 1 };
        Win32.UpdateLayeredWindow(hwnd, IntPtr.Zero, ref topLeft, ref size, _memDc, ref source, 0, ref blend, Win32.ULW_ALPHA);
    }

    private void Release()
    {
        if (_memDc != IntPtr.Zero)
        {
            Win32.SelectObject(_memDc, _old);
            Win32.DeleteDC(_memDc);
        }
        if (_bitmap != IntPtr.Zero) Win32.DeleteObject(_bitmap);
        _memDc = _bitmap = _old = IntPtr.Zero;
        Size = Size.Empty;
    }

    public void Dispose() => Release();
}
