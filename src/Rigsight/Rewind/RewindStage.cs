using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rigsight.Core;
using Rigsight.Core.Rewind;
using Rigsight.Services;

namespace Rigsight.Rewind;

/// <summary>What shows over the place the mouse is on: where its foot is, and its lines (the first one bold).</summary>
internal sealed record Hint(double X, double Y, IReadOnlyList<string> Lines);

/// <summary>
/// The row of days, which goes from scene to scene: where it stands, which days it holds, and how each is painted.
/// </summary>
internal sealed record Strip
{
    public double X { get; init; } = 64;
    public double Y { get; init; } = 700;
    public double W { get; init; } = 1152;
    public double H { get; init; } = 26;
    public double Alpha { get; init; } = 0.75;
    /// <summary>Dots before the first day, for the time before recording began.</summary>
    public double Lead { get; init; }
    /// <summary>0: all in one gray. 1: each in its game's or app's colour.</summary>
    public double Tint { get; init; } = 1;
    public Func<int, double>? Grow { get; init; }
    /// <summary>How marked a day is, from 0 to 1; the others go faint.</summary>
    public Func<int, double>? Mark { get; init; }
    public double Faint { get; init; } = 0.28;
    /// <summary>The day the scene has come to: the ones after it are faint.</summary>
    public double? Past { get; init; }
    public Func<int, Color>? Paint { get; init; }
}

/// <summary>
/// A rewind being watched: one scene at a time, each drawn from its own clock, so any moment of it can also be drawn as
/// a picture. It fills the window; nothing is drawn while a finished scene stands still.
/// </summary>
internal sealed class RewindStage : FrameworkElement
{
    private const double Leave = 320, Travel = 700;

    private RewindShow? _show;
    private SceneView[] _views = [];
    private RewindArt _art = new();
    private int _index = -1, _last = -1;
    private readonly Stopwatch _clock = new();
    private double _from, _artAt = -1;
    private Point? _mouse;
    private Hint? _hint;
    private bool _running;

    public RewindShow Show => _show!;
    public RewindArt Art => _art;
    /// <summary>The day's top game or app, by the day's number.</summary>
    public RewindRun?[] DayTop { get; private set; } = [];
    public double MostHours { get; private set; } = 1;
    /// <summary>How far the pictures' colours have come in.</summary>
    public double ArtIn { get; private set; } = 1;
    /// <summary>The day (or hour, from 1000) under the mouse.</summary>
    public int Over { get; private set; } = -1;
    public static bool Still => !Motion.Enabled;

    /// <summary>The scene's time, in ms: for the buttons, which come in with the words.</summary>
    public double Now => _frozen ?? _from + _clock.Elapsed.TotalMilliseconds;
    private double? _frozen;
    public bool Done => _index >= 0 && Now >= _views[_index].Length;
    public IReadOnlyList<Drawn> Words { get; private set; } = [];
    public event Action? Frame;

    public RewindStage()
    {
        ClipToBounds = true;
        IsVisibleChanged += (_, _) => Run(IsVisible && _index >= 0);
        Unloaded += (_, _) => Run(false);
    }

    /// <summary>Takes a rewind to play; its pictures are read meanwhile, and their colours come in once they're there.</summary>
    public async void Open(RewindShow show, int index)
    {
        Set(show, new RewindArt());
        ArtIn = 0;
        _artAt = -1;
        _index = _last = -1;
        Go(index);
        try
        {
            var art = await Task.Run(() => RewindArt.Read(show));
            if (_show != show) return;
            _art = art;
            _artAt = _life.Elapsed.TotalMilliseconds;
            foreach (var v in _views) v.Forget();
            Run(true);
        }
        catch (Exception ex) { Log.Error("rewind", ex); } // without its pictures it still plays
    }

    private readonly Stopwatch _life = Stopwatch.StartNew();

    private void Set(RewindShow show, RewindArt art)
    {
        (_show, _art) = (show, art);
        MostHours = Math.Max(4, show.Facts.DayHours.DefaultIfEmpty(1).Max());
        var runs = show.ByGame ? show.Games : show.Apps;
        DayTop = [.. Enumerable.Range(0, show.DayCount).Select(d => runs.MaxBy(r => r.Hours.GetValueOrDefault(d)) is { } top && top.Hours.GetValueOrDefault(d) > 0.2 ? top : null)];
        _views = [.. show.Scenes.Select(s => SceneView.Of(s, this))];
    }

    /// <summary>Lets go of everything: a closed rewind holds no pictures.</summary>
    public void Close()
    {
        Run(false);
        Counted();
        if (_rates.Count > 0) Log.Write("rewind", $"Watched {_show?.Facts.Id}: {string.Join(", ", _rates)}");
        _rates.Clear();
        (_show, _views, _index, _last, _art, Words, _hint) = (null, [], -1, -1, new RewindArt(), [], null);
        InvalidateVisual();
    }

    public void Go(int index)
    {
        if (_show is null || index < 0 || index >= _views.Length) return;
        Counted();
        _last = _index;
        _index = index;
        (Over, _hint, _frozen) = (-1, null, null);
        _from = Still ? _views[index].Length : 0;
        _clock.Restart();
        if (Still) _last = -1;
        // What the scene says, for a screen reader, from its finished picture.
        AutomationProperties.SetName(this, string.Join(". ", WordsAt(index, _views[index].Length).Select(w => w.Text)));
        Run(IsVisible);
        InvalidateVisual();
    }

    /// <summary>The race's result would be missed by going on in the middle of it: the first press shows that, the next goes on.</summary>
    public bool FinishFirst()
    {
        if (_index < 0 || Done || _views[_index].Scene is not RaceScene) return false;
        _from = _views[_index].Length;
        _clock.Restart();
        return true;
    }

    // How each scene ran, for the log: a stutter on someone's PC shows here and nowhere else.
    private readonly List<string> _rates = [];
    private readonly Stopwatch _since = new();
    private int _frames;
    private double _longest, _lastFrame;

    private void Counted()
    {
        if (_index >= 0 && _index < _views.Length && _frames > 30 && _rates.Count < 40)
            _rates.Add($"{_views[_index].Scene.GetType().Name.Replace("Scene", "")} {_frames / _lastFrame * 1000:0} frames a second, longest wait {_longest:0} ms");
        (_frames, _longest, _lastFrame) = (0, 0, 0);
        _since.Restart();
    }

    private void Run(bool on)
    {
        if (on == _running) return;
        _running = on;
        if (on) CompositionTarget.Rendering += Tick; else CompositionTarget.Rendering -= Tick;
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (_index < 0) { Run(false); return; }
        double at = _since.Elapsed.TotalMilliseconds;
        // A finished scene that still moves (the fans, the downloads) can be left open for long: 60 times a second is enough.
        if (Done && _frames > 0 && at - _lastFrame < 15) return;
        if (_frames++ > 0) _longest = Math.Max(_longest, at - _lastFrame);
        _lastFrame = at;
        InvalidateVisual();
        Frame?.Invoke();
        bool artIn = _artAt < 0 || _life.Elapsed.TotalMilliseconds - _artAt > 900;
        if (Done && Now > Travel && artIn && (Still || !_views[_index].Moves)) Run(false);
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new ScenePeer(this);

    /// <summary>What a screen reader reads: the scene's words, as one text.</summary>
    private sealed class ScenePeer(RewindStage stage) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(stage)
    {
        protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.Text;
        protected override string GetClassNameCore() => nameof(RewindStage);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var (scale, ox, oy) = Fit(RenderSize);
        var p = e.GetPosition(this);
        _mouse = new Point((p.X - ox) / scale, (p.Y - oy) / scale);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e) { _mouse = null; InvalidateVisual(); }

    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    private static (double Scale, double X, double Y) Fit(Size s)
    {
        double scale = Math.Max(0.01, Math.Min(s.Width / Ink.W, s.Height / Ink.H));
        return (scale, (s.Width - Ink.W * scale) / 2, (s.Height - Ink.H * scale) / 2);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Ink.Brush(Ink.C("#04050B")), null, new Rect(RenderSize));
        if (_index < 0 || _show is null || RenderSize.Width < 10) return;
        ArtIn = _artAt < 0 ? 0 : Still ? 1 : Ink.Clamp((_life.Elapsed.TotalMilliseconds - _artAt) / 800);
        double t = Now;
        bool done = Done;
        Over = -1;
        _hint = done && _mouse is { } m ? HintAt(m) : null;
        try { Words = Paint(dc, RenderSize, _index, t, VisualTreeHelper.GetDpi(this).PixelsPerDip, _last, _hint); }
        catch (Exception ex) { Log.Error("rewind", ex); Run(false); }
    }

    private Hint? HintAt(Point m)
    {
        if (_views[_index].Over(m, out int over) is { } h) { Over = over; return h; }
        var s = _views[_index].Days(99999);
        int n = Show.DayCount - Show.Start;
        double slot = s.W / (n + s.Lead);
        if (s.Alpha < 0.5 || m.Y < s.Y - Math.Max(s.H, 30) - 10 || m.Y > s.Y + 14) return null;
        int k = (int)Math.Floor((m.X - s.X) / slot - s.Lead);
        if (k < 0 || k >= n) return null;
        int d = Show.Start + k;
        Over = d;
        double hours = Show.Facts.DayHours[d];
        var lines = new List<string> { DayName(d), hours > 0 ? Lang.T($"{Units.Duration(hours * 3600)} in use") : Lang.T("No use recorded") };
        if (DayTop[d] is { } top) lines.Add(Show.ByGame ? Lang.T($"Most played {top.Name}") : Lang.T($"Most used {top.Name}"));
        return new Hint(s.X + (s.Lead + k + 0.5) * slot, s.Y - Math.Max(24, hours / MostHours * 0.88 * s.H) - 8, lines);
    }

    public string DayName(int d) => Show.Facts.From.AddDays(d).ToString("dddd d MMMM", System.Globalization.CultureInfo.CurrentCulture);

    // ── Drawing ──────────────────────────────────────────────────────────

    private List<Drawn> Paint(DrawingContext dc, Size size, int index, double t, double dpi, int last = -1, Hint? hint = null)
    {
        var (scale, ox, oy) = Fit(size);
        var view = new Rect(-ox / scale, -oy / scale, size.Width / scale, size.Height / scale);
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, ox, oy));
        var scene = _views[index];
        var ink = new Ink(dc, view, t, dpi * scale);
        // The one before goes as this one comes; the days stay on the screen and travel to their new place.
        bool leaving = last >= 0 && last < _views.Length && t < Leave && !Still;
        if (leaving)
        {
            var old = new Ink(dc, view, 99999, dpi * scale);
            old.With(1 - Ink.Clamp(t / Leave), () => _views[last].Draw(old));
        }
        ink.With(leaving ? Ink.Clamp(t / Leave) : 1, () => scene.Draw(ink));
        var days = scene.Days(t);
        if (last >= 0 && last < _views.Length && t < Travel && !Still)
        {
            var was = _views[last].Days(99999);
            double p = Ink.InOut(t / Travel);
            days = days with
            {
                X = Ink.Between(was.X, days.X, p), Y = Ink.Between(was.Y, days.Y, p), W = Ink.Between(was.W, days.W, p), H = Ink.Between(was.H, days.H, p),
                Alpha = Ink.Between(was.Alpha, days.Alpha, p), Lead = Ink.Between(was.Lead, days.Lead, p),
            };
        }
        DrawDays(ink, days);
        scene.Front(ink);
        if (hint is not null) DrawHint(ink, hint);
        dc.Pop();
        return ink.Words;
    }

    public void DrawDays(Ink k, Strip s)
    {
        if (s.Alpha <= 0.01) return;
        int from = Show.Start, n = Show.DayCount - from;
        double slot = s.W / (n + s.Lead), bw = Math.Max(1.2, slot * 0.64);
        var rest = Ink.C("#6D769F");
        for (int i = 0; i < Math.Floor(s.Lead); i++) k.Dot(Ink.Fade(Ink.C("#5D6484"), s.Alpha), s.X + (i + 0.5) * slot, s.Y - 2, Math.Min(1.5, slot * 0.3));
        for (int i = 0; i < n; i++)
        {
            int d = from + i;
            double grow = s.Grow?.Invoke(i) ?? 1;
            if (grow <= 0) continue;
            double near = Over < 0 || Over >= 1000 || s.H < 40 ? 0 : Math.Max(0, 1 - Math.Abs(Over - d) / 4.0);
            var c = s.Paint?.Invoke(d) ?? Ink.Mix(rest, _art.ColorOf(DayTop[d]), s.Tint * ArtIn);
            double h = Math.Max(2, Show.Facts.DayHours[d] / MostHours * 0.88 * s.H) * grow * (1 + near * 0.05), x = s.X + (s.Lead + i) * slot + (slot - bw) / 2;
            double a = s.Alpha * (s.Mark is { } mark ? Ink.Between(s.Faint, 1, mark(d)) : 1) * (s.Past is { } past && d - from > past ? 0.3 : 1);
            k.Round(Ink.Fade(Ink.Mix(c, Ink.White, near * 0.45), a), x, s.Y - h, bw, h, Math.Min(bw / 2, 3));
        }
        if (s.Past is { } at && at < n - 0.5) k.Box(Ink.Fade(Ink.White, s.Alpha), s.X + (s.Lead + at + 0.5) * slot - 1, s.Y - s.H - 8, 2, s.H + 12);
    }

    private static void DrawHint(Ink k, Hint h)
    {
        var texts = h.Lines.Select((l, i) => Ink.Set(l, i == 0 ? Face.Semi : Face.Text, 15, i == 0 ? Ink.White : Ink.C("#DDE1F2"))).ToList();
        double w = texts.Max(x => x.WidthIncludingTrailingWhitespace) + 24, high = texts.Count * 21 + 16;
        double x = Ink.Clamp(h.X - w / 2, 12, Ink.W - w - 12), y = Math.Max(k.View.Top + 8, h.Y - high);
        k.Shadow(new Rect(x, y, w, high), 8, 14, 4, 0.35);
        k.Round(Ink.Brush(Ink.C("#F514172A")), Ink.Line(Ink.C("#363D63"), 1), x, y, w, high, 8);
        for (int i = 0; i < texts.Count; i++) k.Dc.DrawText(texts[i], new Point(x + 12, y + 8 + i * 21));
    }

    // ── Any moment as a picture ──────────────────────────────────────────

    /// <summary>A scene at a moment of it, with its pictures read: for the tests, and for looking at one without the window.</summary>
    public static RewindStage Ready(RewindShow show)
    {
        var s = new RewindStage { ArtIn = 1 };
        s.Set(show, RewindArt.Read(show));
        return s;
    }

    public int Count => _views.Length;
    public double LengthOf(int index) => _views[index].Length;

    public List<Drawn> WordsAt(int index, double t)
    {
        var v = new DrawingVisual();
        using var dc = v.RenderOpen();
        return Paint(dc, new Size(Ink.W, Ink.H), index, t, 1);
    }

    public BitmapSource Shot(int index, double t, int width = 1280, int height = 720, Point? mouse = null)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(Ink.Brush(Ink.C("#04050B")), null, new Rect(0, 0, width, height));
            (_index, Over) = (index, -1);
            var hint = mouse is { } m ? HintAt(m) : null;
            Paint(dc, new Size(width, height), index, t, 1, hint: hint);
        }
        var b = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        b.Freeze();
        return b;
    }
}
