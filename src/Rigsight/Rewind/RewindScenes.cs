using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Rigsight.Core;
using Rigsight.Core.Rewind;

namespace Rigsight.Rewind;

/// <summary>One scene drawn from its own clock. Times are in ms, lengths in the stage's 1280 by 720.</summary>
internal abstract class SceneView(RewindScene scene, RewindStage stage)
{
    public static readonly Color Black = Ink.C("#04050B"), Cyan = Ink.C("#22D3EE"), Cpu = Ink.C("#60A5FA"), Violet = Ink.C("#A78BFA");

    public RewindScene Scene => scene;
    protected RewindStage Stage => stage;
    protected RewindShow Show => stage.Show;
    protected RewindFacts Facts => stage.Show.Facts;
    protected RewindArt Art => stage.Art;
    protected int Start => stage.Show.Start;
    protected int Count => stage.Show.DayCount - stage.Show.Start;
    /// <summary>When everything has come in.</summary>
    public abstract double Length { get; }
    /// <summary>Something in it keeps moving once it's all there.</summary>
    public virtual bool Moves => false;
    public abstract void Draw(Ink k);
    /// <summary>What's drawn over the days.</summary>
    public virtual void Front(Ink k) { }
    public virtual Strip Days(double t) => new() { Alpha = 0 };
    public virtual Hint? Over(Point m, out int over) { over = -1; return null; }
    /// <summary>The pictures have arrived: anything made from them is made again.</summary>
    public virtual void Forget() { }

    public static SceneView Of(RewindScene s, RewindStage stage) => s switch
    {
        OpeningScene o => new OpeningView(o, stage),
        DaysScene d => new DaysView(d, stage),
        CityScene c => new CityView(c, stage),
        AppsScene a => new AppsView(a, stage),
        MonthsScene m => new MonthsView(m, stage),
        PcScene p => new PcView(p, stage),
        DownloadsScene d => new DownloadsView(d, stage),
        ChangesScene c => new ChangesView(c, stage),
        GamesScene g => new WallView(g, stage),
        PairScene p => new PairView(p, stage),
        DayScene d => new DayView(d, stage),
        MainGameScene m => new MainView(m, stage),
        RaceScene r => new RaceView(r, stage),
        EndScene e => new EndView(e, stage),
        _ => throw new InvalidOperationException(s.GetType().Name),
    };

    protected static string Hour(int h) => DateTime.Today.AddHours(h % 24).ToString(TimeText.Fit("h tt"), CultureInfo.CurrentCulture);
    protected static double Rise(double t, double start, double length = 600) => Ink.Out((t - start) / length);
    protected static string Counted(string figure, double p) => int.TryParse(figure, NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out int n) ? Math.Round(n * p).ToString("N0", CultureInfo.CurrentCulture) : figure;

    /// <summary>The scene's title, a line of it set smaller where it would reach the close button.</summary>
    protected void Title(Ink k, double y = 112, double start = 0) => k.In(start, () => k.Text(scene.Title, 64, y, Face.Title, 42, room: 1060));

    /// <summary>The months under a line of days, or some of a month's days, from <paramref name="free"/> on.</summary>
    protected void Dates(Ink k, double y, Func<int, double> x, double free = 0)
    {
        bool month = Facts.Kind == RewindKind.Month;
        for (int d = Start; d < Show.DayCount; d++)
        {
            var day = Facts.From.AddDays(d);
            if ((month ? day.Day is not (1 or 7 or 14 or 21 or 28) : day.Day != 1) || x(d) < free) continue;
            string name = month ? day.Day.ToString(CultureInfo.CurrentCulture) : day.ToString(Facts.Kind == RewindKind.Year && Start == 0 ? "MMM" : "MMMM", CultureInfo.CurrentCulture);
            k.With(k.At(500), () => k.Text(name, x(d), y, Face.Text, 15, Ink.C("#98A1C8"), month ? Side.Center : Side.Left));
        }
    }

    /// <summary>The game's wide art behind a scene, darkened where the words are; its colour where it has none.</summary>
    protected void Behind(Ink k, RewindRun run, double zoom, double alpha = 1, bool deep = false, double light = 0)
    {
        if (alpha <= 0.002) return;
        var look = Art.Of(run);
        k.With(alpha, () =>
        {
            if (look.Wide is { } wide) k.Picture(wide, k.View, fx: 0.6, fy: 0.3, zoom: zoom);
            else k.Glow(1000, 220, 800, 0.8, Ink.Fade(look.Color, 0.5));
        });
        if (alpha >= 0.999) Shade(k, deep, 1 - light);
    }

    protected static void Shade(Ink k, bool deep, double strength)
    {
        var v = k.View;
        Color B(byte a) => Color.FromArgb((byte)(a * strength), 4, 5, 11);
        k.Fill(deep ? Ink.Linear(v.TopLeft, v.TopRight, (0, B(0xF2)), (0.5, B(0xD6)), (1, B(0xB4))) : Ink.Linear(v.TopLeft, v.TopRight, (0, B(0xF2)), (0.34, B(0xD0)), (0.66, B(0x40)), (1, B(0x10))));
        k.Fill(Ink.Linear(v.BottomLeft, v.TopLeft, (0, B(0xFF)), (0.02, B(0xFF)), (deep ? 0.4 : 0.26, B(0))));
    }

    /// <summary>A game's cover, or a tile with its name when no launcher keeps one.</summary>
    protected void Cover(Ink k, RewindRun run, Rect box, double radius = 7)
    {
        if (Art.Of(run).Cover is { } cover) { k.Picture(cover, box, radius); return; }
        var c = Art.ColorOf(run);
        k.Round(Ink.Radial(new Point(box.X + box.Width / 2, box.Bottom + box.Height * 0.2), box.Width * 1.3, box.Height * 1.2, (0, Ink.Mix(c, Colors.Black, 0.25)), (0.75, Ink.Mix(c, Ink.C("#0B0E1C"), 0.78)), (1, Ink.Mix(c, Ink.C("#0B0E1C"), 0.8))),
            Ink.Line(Ink.Fade(c, 0.4), 1), box.X, box.Y, box.Width, box.Height, radius);
        if (Art.Of(run).Icon is { } icon && box.Width < 90) { double s = box.Width * 0.62; k.Icon(icon, box.X + (box.Width - s) / 2, box.Y + (box.Height - s) / 2, s); return; }
        if (box.Width < 90) return;
        double size = Math.Max(13, box.Width * 0.145);
        var name = Ink.Set(run.Name, Face.Bold, size, Ink.Mix(c, Ink.White, 0.75), box.Width - 16, 4);
        name.TextAlignment = TextAlignment.Center;
        k.Dc.DrawText(name, new Point(box.X + 8, box.Y + (box.Height - name.Height) / 2));
    }

    protected void CoverOrIcon(Ink k, RewindRun run, Rect box, bool app)
    {
        if (!app) { Cover(k, run, box, 6); return; }
        if (Art.Of(run).Icon is { } icon) { double s = Math.Min(box.Width, box.Height); k.Icon(icon, box.X + (box.Width - s) / 2, box.Y + (box.Height - s) / 2, s); }
        else k.Round(Art.ColorOf(run), box.X, box.Y + (box.Height - box.Width) / 2, box.Width, box.Width, 12);
    }
}

// ── The opening ──────────────────────────────────────────────────────────

internal sealed class OpeningView(OpeningScene s, RewindStage stage) : SceneView(s, stage)
{
    private Geometry? _word;
    public override double Length => 2600;

    public override void Draw(Ink k)
    {
        if (_word is null)
        {
            var text = Ink.Set(s.Word, Face.Black, 440, Ink.White);
            double size = Math.Min(440, 440 * 1180 / text.WidthIncludingTrailingWhitespace);
            text = Ink.Set(s.Word, Face.Black, size, Ink.White);
            _word = text.BuildGeometry(new Point((Ink.W - text.WidthIncludingTrailingWhitespace) / 2, 408 - (440 - size) * 0.25 - text.Baseline));
            _word.Freeze();
        }
        var pen = new Pen(Ink.Linear(new Point(0, 90), new Point(0, 430), (0, Ink.C("#8F9BD8")), (1, Ink.C("#232A4C"))), 2);
        k.With(k.At(0, 1400) * 0.9, () => k.Dc.DrawGeometry(null, pen, _word));
        k.In(1500, () => k.Text(s.Title, 640, 564, Face.Title, 50, side: Side.Center, room: 1150));
        k.In(1700, () => k.Text(s.Sub, 640, 602, Face.Text, 21, Ink.Soft, Side.Center));
    }

    public override Strip Days(double t) => new()
    {
        Y = 470, H = 190, Alpha = 1, Lead = DaysView.LeadOf(Show), Tint = Rise(t, 1200, 1300),
        Grow = i => Rise(t, 200 + i * 1300.0 / Count, 700),
    };
}

// ── The days ─────────────────────────────────────────────────────────────

internal sealed class DaysView(DaysScene s, RewindStage stage) : SceneView(s, stage)
{
    /// <summary>Room for "Before recording began" under the dots, whatever the number of days.</summary>
    public static double LeadOf(RewindShow show) => show.Start == 0 ? 0 : Math.Max(4, Math.Round((show.DayCount - show.Start) * 0.16));

    public override double Length => 2800;

    public override void Draw(Ink k)
    {
        Title(k);
        k.In(350, () => k.Big(Math.Round(s.Hours * k.At(350, 1300)).ToString("N0", CultureInfo.CurrentCulture), Lang.T("hours in use"), 64, 214));
        k.In(700, () => k.Text(s.On, 64, 260, Face.Text, 21, Ink.Soft));
        k.In(1900, () => k.Text(s.Note, 64, 688, Face.Text, 16, Ink.Quiet, room: 1150));

        double lead = LeadOf(Show), slot = 1152 / (Count + lead);
        double X(int d) => 64 + (d - Start + lead + 0.5) * slot;
        if (lead > 0) k.With(k.At(700), () => k.Text(Lang.T("Before recording began"), 64, 630, Face.Text, 14, Ink.C("#7B84AB"), room: lead * slot - 6));
        Dates(k, 630, X, lead > 0 ? X(Start) + 4 : 0);
    }

    public override void Front(Ink k)
    {
        if (s.Best is not { } best) return;
        double lead = LeadOf(Show), x = 64 + (best - Start + lead + 0.5) * 1152 / (Count + lead), top = 600 - Facts.DayHours[best] / Stage.MostHours * 0.88 * 300, q = k.At(1600);
        bool right = x > 900;
        k.With(q, () =>
        {
            k.Dc.DrawLine(Ink.Line(Ink.White, 1.5), new Point(x, top - 10), new Point(x, top - 10 - 34 * q));
            k.Text(s.BestDay, x, top - 82, Face.Semi, 19, side: right ? Side.Right : Side.Left);
            k.Text(s.BestHours, x, top - 56, Face.Figure, 24, side: right ? Side.Right : Side.Left);
        });
    }

    public override Strip Days(double t) => new()
    {
        Y = 600, H = 300, Alpha = 1, Lead = LeadOf(Show),
        Mark = s.Best is { } b && t > 1500 ? d => d == b ? 1 : 0 : null, Faint = Ink.Between(1, 0.62, Rise(t, 1500)),
    };
}

// ── The city of hours ────────────────────────────────────────────────────

internal sealed class CityView(CityScene s, RewindStage stage) : SceneView(s, stage)
{
    private const double Slot = 48, Base = 622;
    private static readonly Color Lit = Ink.C("#FFDF96"), Play = Ink.C("#FF6FB1"), Dark = Ink.C("#39406F");
    private bool[][]? _windows;
    private bool[][] Windows => _windows ??= Build(Facts, s.Unit, Show.ByGame);
    private bool Games => Show.ByGame;
    public override double Length => 4200;

    private static int HourOf(int i) => (i + 6) % 24;

    /// <summary>Each hour's windows, the played ones spread among them (the same way every time).</summary>
    public static bool[][] Build(RewindFacts f, double unit, bool games) => [.. Enumerable.Range(0, 24).Select(i =>
    {
        int h = HourOf(i), all = (int)Math.Round(f.UseHours[h] / unit), play = games ? Math.Min(all, (int)Math.Round(f.PlayHours[h] / unit)) : 0;
        if (all == 0 && f.UseHours[h] > 0.2) all = 1;
        var list = Enumerable.Range(0, all).Select(k => k < play).ToArray();
        long seed = 91 + h * 7;
        for (int k = all - 1; k > 0; k--) { seed = seed * 16807 % 2147483647; int j = (int)(seed / 2147483647.0 * (k + 1)); (list[k], list[j]) = (list[j], list[k]); }
        return list;
    })];

    public static void Sky(Ink k, Rect v)
    {
        k.Dc.DrawRectangle(Ink.Linear(new Point(0, 0), new Point(Ink.W, 0), (0, Ink.C("#3A2350")), (0.2, Ink.C("#2D4A86")), (0.42, Ink.C("#2A5B9C")), (0.58, Ink.C("#3A2A68")), (0.78, Ink.C("#151547")), (1, Ink.C("#080A20"))), null, v);
        k.Glow(390, 640, 520, 0.8, Ink.C("#5CB4EE"));
        k.Glow(70, 640, 380, 0.95, Ink.C("#FF8F86"));
        k.Glow(690, 650, 380, 0.8, Ink.C("#FF9A4F"));
        k.Glow(840, 650, 330, 0.85, Ink.C("#C24D92"));
        k.Dc.DrawRectangle(Ink.Linear(new Point(0, 0), new Point(0, 420), (0, Ink.C("#CC050718")), (1, Ink.C("#00050718"))), null, v);
    }

    /// <summary>The city itself; with <paramref name="t"/> past its end, all of it, its windows all lit.</summary>
    public static void City(Ink k, double t, bool[][] windows, int over)
    {
        for (int i = 0; i < 24; i++)
        {
            double p = Rise(t, 300 + i * 118, 650);
            if (p <= 0) continue;
            var win = windows[i];
            double x = 64 + i * Slot, h = (win.Length > 0 ? Math.Ceiling(win.Length / 4.0) * 13 + 10 : 3) * p;
            k.Box(Ink.C(over == 1000 + i ? "#1D2350" : "#0C0F2A"), x + 3, Base - h, Slot - 6, h);
            // Two shapes for the lit ones and one for the dark, so a busy year is a handful of drawings, not a thousand.
            void Part(Func<int, double, bool> which, Color c)
            {
                bool any = false;
                var g = Ink.Shape(sc =>
                {
                    for (int n = 0; n < win.Length; n++)
                    {
                        int row = n >> 2;
                        double top = Base - 12 - row * 13;
                        if (top < Base - h || !which(n, Ink.Clamp((t - 700 - i * 118 - row * 22) / 260))) continue;
                        any = true;
                        double left = x + 7 + n % 4 * 9;
                        sc.BeginFigure(new Point(left, top), true, true);
                        sc.PolyLineTo([new Point(left + 6, top), new Point(left + 6, top + 8), new Point(left, top + 8)], false, false);
                    }
                });
                if (any) k.Dc.DrawGeometry(Ink.Brush(c), null, g);
            }
            Part((_, lit) => lit <= 0, Ink.Fade(Dark, 0.12));
            Part((n, lit) => lit is > 0 and < 1 && !win[n], Ink.Fade(Lit, 0.55));
            Part((n, lit) => lit is > 0 and < 1 && win[n], Ink.Fade(Play, 0.55));
            Part((n, lit) => lit >= 1 && !win[n], Lit);
            Part((n, lit) => lit >= 1 && win[n], Play);
        }
    }

    public override void Draw(Ink k)
    {
        double t = k.T, go = Ink.Clamp((t - 300) / 3000);
        Sky(k, k.View);
        long seed = 5;
        double Next() { seed = seed * 16807 % 2147483647; return seed / 2147483647.0; }
        for (int i = 0; i < 90; i++)
        {
            double x = 740 + Next() * 540, y = 60 + Next() * 330, r = 0.5 + Next() * 1.1, tw = Next();
            k.Dot(Ink.Fade(Ink.White, Ink.Clamp((go - 0.5) * 3) * Ink.Clamp((x - 740) / 260) * (0.35 + 0.3 * Math.Sin(Math.Min(t, Length) / 900 + tw * 9))), x, y, r);
        }
        double sun = go / 0.52;
        if (sun is > 0 and < 1)
        {
            double x = 40 + sun * 640, y = 590 - Math.Sin(sun * Math.PI) * 330;
            k.Dc.DrawEllipse(Ink.Radial(new Point(x, y), 168, 168, (0, Ink.C("#CCFFD08A")), (0.14, Ink.C("#66FFD08A")), (1, Ink.C("#00FFD08A"))), null, new Point(x, y), 168, 168);
            k.Dot(Ink.C("#FFF6DF"), x, y, 24);
        }
        double m = k.At(2100, 1300);
        k.With(m, () =>
        {
            double x = 1120, y = 270 - 90 * m;
            k.Glow(x, y, 64, 1, Ink.C("#66CFDCFF"));
            var moon = Geometry.Combine(new EllipseGeometry(new Point(x, y), 22, 22), new EllipseGeometry(new Point(x + 9, y - 6), 19, 19), GeometryCombineMode.Exclude, null);
            k.Dc.DrawGeometry(Ink.Brush(Ink.C("#EEF2FF")), null, moon);
        });
        City(k, t, Windows, Stage.Over);
        k.Box(Ink.C("#070918"), k.View.Left, Base, k.View.Width, k.View.Bottom - Base);
        foreach (int i in new[] { 0, 6, 12, 18 }) k.With(k.At(300 + i * 118), () => k.Text(Hour(HourOf(i)), 64 + i * Slot + 24, Base + 24, Face.Text, 15, Ink.C("#AAB2D8"), Side.Center));
        int top = (s.Busiest + 18) % 24;
        double q = k.At(3500), roof = Base - Math.Ceiling(Windows[top].Length / 4.0) * 13 - 10;
        k.With(q, () => k.Text(Hour(s.Busiest), 64 + top * Slot + 24, roof + 2 - 12 * q, Face.Semi, 19, side: Side.Center));
        Title(k);
        k.In(3300, () => k.Text(s.Sub, 64, 152, Face.Text, 21, Ink.Soft, room: 1100));
        k.In(3600, () =>
        {
            var box = k.Text(s.Note, 64, 688, Face.Text, 16, Ink.Quiet);
            if (!Games) return;
            k.Round(Play, box.Right + 18, 676, 9, 12, 1);
            box = k.Text(Lang.T("In games"), box.Right + 35, 688, Face.Text, 16, Ink.Quiet);
            k.Round(Lit, box.Right + 18, 676, 9, 12, 1);
            k.Text(Lang.T("Everything else"), box.Right + 35, 688, Face.Text, 16, Ink.Quiet);
        });
    }

    public override Hint? Over(Point m, out int over)
    {
        int i = (int)Math.Floor((m.X - 64) / Slot);
        over = -1;
        if (i is < 0 or > 23 || m.Y is < 300 or > 650) return null;
        int h = HourOf(i);
        over = 1000 + i;
        var lines = new List<string> { Hour(h), Lang.T($"{Units.Duration(Facts.UseHours[h] * 3600)} in use") };
        if (Games) lines.Add(Lang.T($"{Units.Duration(Facts.PlayHours[h] * 3600)} in games"));
        return new Hint(64 + i * Slot + 24, Base - Math.Ceiling(Windows[i].Length / 4.0) * 13 - 24, lines);
    }
}

// ── The apps ─────────────────────────────────────────────────────────────

internal sealed class AppsView(AppsScene s, RewindStage stage) : SceneView(s, stage)
{
    // One app: one window. Two or three: the small ones taller, in one column or two.
    private readonly Rect[] _places = s.Apps.Count switch
    {
        1 => [new(64, 168, 1152, 372)],
        2 => [new(64, 168, 560, 372), new(652, 168, 564, 372)],
        3 => [new(64, 168, 560, 372), new(652, 168, 564, 176), new(652, 364, 564, 176)],
        4 => [new(64, 168, 560, 372), new(652, 168, 564, 176), new(652, 364, 274, 176), new(942, 364, 274, 176)],
        _ => [new(64, 168, 560, 372), new(652, 168, 274, 176), new(942, 168, 274, 176), new(652, 364, 274, 176), new(942, 364, 274, 176)],
    };
    public override double Length => 1700 + 420 * s.Apps.Count;

    public override void Draw(Ink k)
    {
        k.Fill(Ink.Linear(new Point(880, 0), new Point(400, 720), (0, Ink.C("#0A1230")), (1, Ink.C("#0C1C44"))));
        k.Glow(307, 850, 640, 0.8, Ink.C("#8C2F6FD6"));
        k.Glow(1126, 806, 600, 0.8, Ink.C("#8C8B4BD0"));
        Title(k);
        int n = s.Apps.Count;
        for (int i = 0; i < n; i++)
        {
            double p = k.At(500 + i * 420, 560), icon = 640 + (i - (n - 1) / 2.0) * 64;
            var at = _places[i];
            double z = 0.12 + 0.88 * p, cx = at.X + at.Width / 2, cy = at.Y + at.Height / 2;
            var place = new Matrix(z, 0, 0, z, cx - cx * z + (icon - cx) * (1 - p), cy - cy * z + (634 - cy) * (1 - p));
            k.With(Ink.Clamp(p * 2), p >= 1 ? Matrix.Identity : place, () => Window(k, s.Apps[i], at, i == 0));
        }
        k.In(0, () =>
        {
            double w = n * 64 + 24, x = 640 - w / 2;
            k.Round(Ink.Brush(Ink.C("#C90B1027")), Ink.Line(Ink.C("#1FFFFFFF"), 1), x, 600, w, 66, 16);
            for (int i = 0; i < n; i++)
            {
                double q = Ink.Clamp((k.T - 380 - i * 420) / 300), hop = q is > 0 and < 1 ? -9 * Math.Sin(q * Math.PI) : 0;
                CoverOrIcon(k, s.Apps[i], new Rect(640 + (i - (n - 1) / 2.0) * 64 - 18, 614 + hop, 36, 36), true);
                k.With(k.At(500 + i * 420, 300), () => k.Round(Art.ColorOf(s.Apps[i]), 640 + (i - (n - 1) / 2.0) * 64 - 8, 656, 16, 3, 1.5));
            }
        });
    }

    private void Window(Ink k, RewindRun app, Rect at, bool main)
    {
        var c = Ink.Mix(Ink.C("#7C86B8"), Art.ColorOf(app), Stage.ArtIn);
        k.Shadow(at, 12, 40, 18, 0.5);
        k.Round(Ink.Linear(at.TopLeft, at.BottomLeft, (0, Ink.Mix(Ink.C("#11162B"), c, 0.15)), (1, Ink.C("#0E1224"))), Ink.Line(Ink.C("#1AFFFFFF"), 1), at.X, at.Y, at.Width, at.Height, 12);
        CoverOrIcon(k, app, new Rect(at.X + 20, at.Y + 11, 24, 24), true);
        k.Text(app.Name, at.X + 54, at.Y + 29, Face.Semi, 17, room: at.Width - 54 - 76);
        for (int i = 0; i < 3; i++) k.Dot(Ink.C("#59FFFFFF"), at.Right - 20 - 9 - i * 18, at.Y + 23, 4);
        double y = at.Y + (main ? 136 : 84);
        k.Text(Units.Duration(app.Sec), at.X + 20, y, Face.Figure, main ? 92 : 38);
        if (main) k.Text(s.Sub, at.X + 20, y + 34, Face.Text, 18, Ink.Soft, room: at.Width - 40);
        // Its days, tallest where it was used the most.
        double tall = main ? 118 : 48, foot = at.Bottom - 18, slot = (at.Width - 40) / Count, most = app.Hours.Values.DefaultIfEmpty(0).Max();
        if (most <= 0) return;
        for (int i = 0; i < Count; i++)
        {
            double v = app.Hours.GetValueOrDefault(Start + i), h = Math.Max(2, v / most * tall), w = Math.Max(0.9, slot * 0.64);
            k.Round(v > 0.01 ? c : Ink.Fade(c, 0.22), at.X + 20 + i * slot + (slot - w) / 2, foot - h, w, h, Math.Min(w / 2, 2.5));
        }
    }

    public override Hint? Over(Point m, out int over)
    {
        over = -1;
        for (int i = 0; i < s.Apps.Count; i++)
        {
            var at = _places[i];
            int d = (int)Math.Floor((m.X - at.X - 20) / (at.Width - 40) * Count);
            if (!at.Contains(m) || m.Y < at.Bottom - (i == 0 ? 150 : 76) || d < 0 || d >= Count || s.Apps[i].Hours.Count == 0) continue;
            double v = s.Apps[i].Hours.GetValueOrDefault(Start + d);
            return new Hint(at.X + 20 + (d + 0.5) * (at.Width - 40) / Count, at.Bottom - (i == 0 ? 142 : 72), [Stage.DayName(Start + d), v > 0.01 ? Lang.T($"{Units.Duration(v * 3600)} in use") : Lang.T("Not used")]);
        }
        return null;
    }
}

// ── Month by month ───────────────────────────────────────────────────────

internal sealed class MonthsView(MonthsScene s, RewindStage stage) : SceneView(s, stage)
{
    public override double Length => 1400 + 300 * s.Months.Count;
    private double Gap => s.Months.Count > 7 ? 10 : 32;
    private double Wide => Math.Min(300, (1152 - Gap * (s.Months.Count - 1)) / s.Months.Count);

    public override void Draw(Ink k)
    {
        Title(k);
        k.In(180, () => k.Text(s.Sub, 64, 152, Face.Text, 21, Ink.Soft, room: 1100));
        double most = Math.Max(1, s.Months.Max(m => m.Hours)), w = Wide;
        bool narrow = w < 200;
        for (int i = 0; i < s.Months.Count; i++)
        {
            var m = s.Months[i];
            double x = 64 + i * (w + Gap), h = 90 + m.Hours / most * 340, start = 300 + i * Math.Min(300, 2400.0 / s.Months.Count), p = k.At(start, 800);
            var c = m.Top is { } top ? Art.Of(top).Color : Ink.C("#7C86B8");
            if (m.Hours > 0 && p > 0) k.Clip(new RectangleGeometry(new Rect(x, 614 - h * p, w, h * p), 14, 14), () =>
            {
                k.Box(Ink.C("#0B0E1C"), x, 614 - h, w, h);
                k.Round(Ink.Linear(new Point(0, 614 - h), new Point(0, 614), (0, Ink.Mix(Ink.C("#0B0E1C"), c, 0.72)), (1, Ink.Mix(Ink.C("#0B0E1C"), c, 0.16))), null, x, 614 - h, w, h, 14);
                k.With(k.At(start + 500), () =>
                {
                    double y = 614 - h + 20;
                    if (m.Top is { } t)
                    {
                        var run = new RewindRun { Name = t.Name, Exe = t.Exe, Path = t.Path };
                        if (narrow) CoverOrIcon(k, run, new Rect(x + (w - 44) / 2, y, 44, 44), true);
                        else
                        {
                            CoverOrIcon(k, run, new Rect(x + 20, y, 50, 50), true);
                            k.Text(t.Name, x + 84, y + 20, Face.Semi, 18, room: w - 84 - 16);
                            k.Text(Units.Duration(t.Value), x + 84, y + 46, Face.Figure, 24, room: w - 84 - 16);
                        }
                    }
                    double foot = 598, tall = Math.Max(10, h - (narrow ? 90 : 100)), slot = (w - (narrow ? 16 : 40)) / (m.To - m.From), bar = Math.Max(1, slot * 0.6);
                    for (int d = m.From; d < m.To; d++)
                    {
                        double v = Facts.DayHours[d], bh = Math.Max(2, v / Stage.MostHours * tall * 0.8);
                        k.Round(Ink.Fade(Ink.White, v > 0 ? 0.34 : 0.15), x + (narrow ? 8 : 20) + (d - m.From) * slot + (slot - bar) / 2, foot - bh, bar, bh, Math.Min(2, bar / 2));
                    }
                });
            });
            k.In(start, () =>
            {
                k.Text(m.Month.ToString(narrow ? "MMM" : "MMMM", CultureInfo.CurrentCulture), narrow ? x + w / 2 : x, 646, Face.Bold, narrow ? 17 : 20, side: narrow ? Side.Center : Side.Left);
                k.Text(m.Hours > 0 ? narrow ? $"{Math.Round(m.Hours):N0}h" : Lang.T($"{Math.Round(m.Hours):N0} hours in use") : Lang.T("No use recorded"), narrow ? x + w / 2 : x, 670, Face.Text, narrow ? 15 : 17, Ink.C("#C3C9E6"), narrow ? Side.Center : Side.Left, w);
            });
        }
    }

    public override Hint? Over(Point m, out int over)
    {
        over = -1;
        int i = (int)Math.Floor((m.X - 64) / (Wide + Gap));
        if (i < 0 || i >= s.Months.Count || m.Y is < 190 or > 680 || s.Months[i] is not { Hours: > 0 } month) return null;
        double h = 90 + month.Hours / Math.Max(1, s.Months.Max(x => x.Hours)) * 340;
        var lines = new List<string> { month.Month.ToString("MMMM", CultureInfo.CurrentCulture), Lang.T($"{Units.Duration(month.Hours * 3600)} in use") };
        if (month.Top is { } top) lines.Add(Lang.T($"Most used {top.Name}, {Units.Duration(top.Value)}"));
        return new Hint(64 + i * (Wide + Gap) + Wide / 2, 606 - h, lines);
    }
}

// ── Inside the PC ────────────────────────────────────────────────────────

internal sealed class PcView(PcScene s, RewindStage stage) : SceneView(s, stage)
{
    public override double Length => 2600;
    public override bool Moves => true;
    private double Total => Math.Max(1, (s.CpuWh ?? 0) + (s.GpuWh ?? 0));
    private static string Kwh(double wh) => $"{RewindCards.Kwh(wh)} kWh";

    public override void Draw(Ink k)
    {
        double t = k.T, cpu = s.CpuWh is null && s.GpuWh is not null ? 0 : k.At(1300, 800), gpu = s.GpuWh is null && s.CpuWh is not null ? 0 : k.At(1500, 800), turn = RewindStage.Still ? 0.3 : t / 420;
        k.Fill(Ink.Brush(Ink.C("#04070F")));
        k.Glow(900, 470, 620, 1, Color.FromArgb((byte)(255 * (0.5 * gpu + 0.05)), 16, 120, 150));
        k.With(k.At(0, 700), () =>
        {
            k.Round(Ink.Linear(new Point(680, 90), new Point(1180, 620), (0, Ink.C("#10162B")), (1, Ink.C("#080B18"))), Ink.Line(Ink.C("#313A60"), 2), 690, 84, 500, 548, 18);
            var thin = Ink.Line(Ink.C("#1F2747"), 1.5);
            k.Round(Ink.Brush(Ink.C("#0D1326")), thin, 736, 124, 380, 404, 8);
            var trace = Ink.Line(Ink.C("#1A2140"), 1.5);
            for (int i = 0; i < 7; i++)
            {
                k.Dc.DrawLine(trace, new Point(752, 340 + i * 9), new Point(900 + i * 18, 340 + i * 9));
                k.Dc.DrawLine(trace, new Point(900 + i * 18, 340 + i * 9), new Point(930 + i * 18, 370 + i * 9));
            }
            for (int i = 0; i < 4; i++)
            {
                k.Round(Ink.C("#171E3A"), 1000 + i * 22, 162, 13, 150, 3);
                k.Box(Ink.Mix(Ink.C("#232B50"), Cpu, cpu * 0.55), 1000 + i * 22, 162, 13, 7);
            }
            k.Round(Ink.Brush(Ink.C("#0B0F20")), thin, 706, 548, 468, 68, 8);
            k.Round(Ink.C("#131A34"), 800, 156, 164, 164, 14);
            Fan(k, 882, 238, 66, turn, Cpu, cpu);
            k.Round(Ink.Brush(Ink.C("#151C38")), Ink.Line(Ink.Mix(Ink.C("#2C3560"), Cyan, gpu * 0.7), 2), 752, 400, 392, 104, 12);
            for (int i = 0; i < 3; i++) Fan(k, 822 + i * 126, 452, 42, -turn * 1.15 + i, Cyan, gpu);
            for (int i = 3; i > 0; i--) k.Round(Ink.Fade(Cyan, 0.09 * gpu), 764 - i * 5, 506 - i * 5, 368 + i * 10, 5 + i * 10, 2.5 + i * 5);
            k.Box(Ink.Mix(Ink.C("#1D2547"), Cyan, gpu), 764, 506, 368, 5);
        });
        if (s.CpuWh is not null || s.GpuWh is not null)
        {
            double tr = Ink.InOut((t - 300) / 900), gw = (s.GpuWh ?? 0) / Total * 66, cw = (s.CpuWh ?? 0) / Total * 66, left = Math.Min(0, k.View.Left);
            var wall = Ink.C("#6FB6DC");
            Ribbon(k, left, 420, 330, 420, 66, Ink.C("#3F6EA8"), wall, Ink.Clamp(tr * 2));
            if (cw > 0) Ribbon(k, 329, 420 - 33 + cw / 2, 800, 238, Math.Max(3, cw), wall, Cpu, Ink.Clamp(tr * 2 - 1));
            if (gw > 0) Ribbon(k, 329, 420 + 33 - gw / 2, 756, 452, Math.Max(3, gw), wall, Cyan, Ink.Clamp(tr * 2 - 1));
            k.With(k.At(1500), () =>
            {
                if (s.GpuWh is { } g) { k.Text(Lang.T("GPU"), 486, 490 + 20, Face.Semi, 17, Cyan); k.Text(Kwh(g), 486, 530 + 20, Face.Figure, 34); }
                if (s.CpuWh is { } c) { k.Text(Lang.T("CPU"), 486, 210 + 18, Face.Semi, 17, Cpu); k.Text(Kwh(c), 486, 250 + 18, Face.Figure, 34); }
            });
        }
        Title(k);
        k.In(300, () => k.Big(Counted(s.Big, k.At(350, 1300)), s.Unit, 64, 214));
        k.In(500, () => k.Text(s.Label, 64, 254, Face.Text, 21, Ink.Soft, room: 400));
        k.In(1900, () =>
        {
            // Beside the cables where there are any, in the same place without them.
            double y = 530;
            foreach (var line in s.Lines) y = k.Lines(line, 64, y, 19, 390, most: 4) + 10;
        });
    }

    private static void Ribbon(Ink k, double x1, double y1, double x2, double y2, double w, Color a, Color b, double reveal)
    {
        if (reveal <= 0) return;
        Geometry Cable(double wide) => Ink.Shape(c =>
        {
            double mid = (x1 + x2) / 2;
            c.BeginFigure(new Point(x1, y1 - wide / 2), true, true);
            c.BezierTo(new Point(mid, y1 - wide / 2), new Point(mid, y2 - wide / 2), new Point(x2, y2 - wide / 2), false, false);
            c.LineTo(new Point(x2, y2 + wide / 2), false, false);
            c.BezierTo(new Point(mid, y2 + wide / 2), new Point(mid, y1 + wide / 2), new Point(x1, y1 + wide / 2), false, false);
        });
        k.Clip(new RectangleGeometry(new Rect(x1 - 2, -2000, (x2 - x1 + 4) * reveal, 5000)), () =>
        {
            for (int i = 4; i > 0; i--) k.Dc.DrawGeometry(Ink.Brush(Ink.Fade(b, 0.06)), null, Cable(w + i * 11));
            var cable = Cable(w);
            k.Dc.DrawGeometry(Ink.Linear(new Point(x1, 0), new Point(x2, 0), (0, a), (1, b)), null, cable);
            if (RewindStage.Still) return;
            double s = k.T / 2600 % 1 * (x2 - x1 + 500) + x1 - 250;
            k.Clip(cable, () => k.Dc.DrawRectangle(Ink.Linear(new Point(s - 120, 0), new Point(s + 120, 0), (0, Ink.C("#00FFFFFF")), (0.5, Ink.C("#42FFFFFF")), (1, Ink.C("#00FFFFFF"))), null, new Rect(s - 120, -200, 240, 1100)));
        });
    }

    private static readonly Geometry Blades = Ink.Shape(c =>
    {
        for (int i = 0; i < 9; i++)
        {
            double a = Math.PI * 2 / 9 * i, cos = Math.Cos(a), sin = Math.Sin(a);
            Point P(double x, double y) => new(x * cos - y * sin, x * sin + y * cos);
            c.BeginFigure(P(0.2, 0), true, true);
            c.QuadraticBezierTo(P(0.62, -0.34), P(0.92, -0.1), false, false);
            c.QuadraticBezierTo(P(0.6, 0.12), P(0.2, 0.1), false, false);
        }
    });

    private static void Fan(Ink k, double x, double y, double r, double turn, Color c, double lit)
    {
        for (int i = 3; i > 0; i--) k.Dc.DrawEllipse(null, Ink.Line(Ink.Fade(c, 0.07 * lit), 3 + i * 6), new Point(x, y), r, r);
        k.Dc.DrawEllipse(null, Ink.Line(Ink.Mix(Ink.C("#2A3150"), c, lit), 3), new Point(x, y), r, r);
        var place = Matrix.Identity;
        place.Scale(r, r);
        place.Rotate(turn * 180 / Math.PI);
        place.Translate(x, y);
        k.Dc.PushTransform(new MatrixTransform(place));
        k.Dc.DrawGeometry(Ink.Brush(Ink.Mix(Ink.C("#1B2140"), c, lit * 0.34)), null, Blades);
        k.Dc.Pop();
        k.Dot(Ink.C("#0D1122"), x, y, r * 0.24);
    }

    public override Hint? Over(Point m, out int over)
    {
        over = -1;
        if (s.CpuWh is { } c && new Rect(800, 156, 164, 164).Contains(m)) return new Hint(882, 156, [Lang.T("CPU"), $"{Kwh(c)}, {Math.Round(c / Total * 100)}%"]);
        if (s.GpuWh is { } g && new Rect(752, 400, 392, 104).Contains(m)) return new Hint(948, 400, [Lang.T("GPU"), $"{Kwh(g)}, {Math.Round(g / Total * 100)}%"]);
        return null;
    }
}
