using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Rigsight.Core;
using Rigsight.Core.Rewind;

namespace Rigsight.Rewind;

// ── The downloads ────────────────────────────────────────────────────────

internal sealed class DownloadsView(DownloadsScene s, RewindStage stage) : SceneView(s, stage)
{
    private const double End = 500;
    private readonly IReadOnlyList<RewindItem> _apps = [.. s.Apps.Where(a => a.Value > 0).Take(3)];
    public override double Length => 3200;
    public override bool Moves => true;
    private double XOf(int i) => 910 + (i - (_apps.Count - 1) / 2.0) * 220;

    public override void Draw(Ink k)
    {
        k.Fill(Ink.Linear(new Point(0, 0), new Point(0, 720), (0, Ink.C("#0D1A3A")), (1, Ink.C("#05070F"))));
        double total = Math.Max(1, _apps.Sum(a => a.Value)), x = 910 - 150, top = k.View.Top - 10, go = Ink.InOut((k.T - 200) / 1500);
        for (int i = 0; i < _apps.Count; i++)
        {
            double w = Math.Max(7, _apps[i].Value / total * 300), x1 = x + w / 2, x2 = XOf(i);
            x += w;
            var c = Ink.Mix(Ink.C("#7C86B8"), Art.Of(_apps[i]).Color, Stage.ArtIn);
            var stream = Ink.Shape(g =>
            {
                g.BeginFigure(new Point(x1 - w / 2, top), true, true);
                g.LineTo(new Point(x1 - w / 2, 70), false, false);
                g.BezierTo(new Point(x1 - w / 2, 250), new Point(x2 - w / 2, 230), new Point(x2 - w / 2, 400), false, false);
                g.PolyLineTo([new Point(x2 - w / 2, End), new Point(x2 + w / 2, End), new Point(x2 + w / 2, 400)], false, false);
                g.BezierTo(new Point(x2 + w / 2, 230), new Point(x1 + w / 2, 250), new Point(x1 + w / 2, 70), false, false);
                g.LineTo(new Point(x1 + w / 2, top), false, false);
            });
            long seed = 7 + i * 31;
            double Next() { seed = seed * 16807 % 2147483647; return seed / 2147483647.0; }
            double fall = End - top, clock = RewindStage.Still ? 0 : k.T;
            k.Clip(new RectangleGeometry(new Rect(k.View.Left, top, k.View.Width, fall * Math.Max(0.0001, go))), () => k.Clip(stream, () =>
            {
                k.Box(Ink.Fade(c, 0.3), x2 - 700, top, 1400, fall);
                k.Dc.DrawRectangle(Ink.Linear(new Point(0, 0), new Point(0, End), (0, Ink.Fade(c, 0)), (1, Ink.Fade(c, 0.78))), null, new Rect(x2 - 700, top, 1400, fall));
                for (int n = 0; n < w * 1.1 + 6; n++)
                {
                    double off = (Next() - 0.5) * 0.86 * w, speed = 0.16 + Next() * 0.2, y = (Next() * (fall + 60) + clock * speed) % (fall + 60) + top - 30, a = 0.25 + Next() * 0.55, tall = 12 + Next() * 14;
                    double u = Ink.Clamp((y - 70) / 330), at = Ink.Between(x1, x2, u * u * (3 - 2 * u)) + off;
                    k.Round(Color.FromArgb((byte)(a * 255), 255, 255, 255), at - 1.5, y, 3, tall, 1.5);
                }
            }));
        }
        Title(k);
        k.In(300, () => k.Big(s.Big, s.Unit, 64, 214));
        k.In(600, () => k.Text(s.Sub, 64, 260, Face.Text, 21, Ink.Soft, room: 560));
        if (s.Most is { } most) k.In(1900, () => k.Text(most, 64, 688, Face.Text, 16, Ink.Quiet, room: 1150));
        for (int i = 0; i < _apps.Count; i++)
        {
            var a = _apps[i];
            double at = XOf(i);
            k.In(1500 + i * 180, () =>
            {
                CoverOrIcon(k, new RewindRun { Name = a.Name, Exe = a.Exe, Path = a.Path }, new Rect(at - 36, 512, 72, 72), true);
                k.Text(a.Name, at, 612, Face.Text, 19, side: Side.Center, room: 200);
                k.Text(Units.Data((long)a.Value), at, 642, Face.Figure, 28, side: Side.Center, room: 200);
            });
        }
    }
}

// ── What changed ─────────────────────────────────────────────────────────

internal sealed class ChangesView : SceneView
{
    private static readonly Color[] Kinds = [Ink.C("#22D3EE"), Ink.C("#7C9BFF"), Ink.C("#C39BFF")], Wrongs = [Ink.C("#F472B6"), Ink.C("#FFB3D7")];
    private const double Middle = 430;
    private readonly ChangesScene _s;
    private readonly IReadOnlyList<int>[] _up, _down;
    private readonly int _mostUp, _mostDown;

    public ChangesView(ChangesScene s, RewindStage stage) : base(s, stage)
    {
        _s = s;
        _up = Facts.Story is { } story ? [story.Installed, story.Updated, story.Removed] : [[], [], []];
        _down = [Facts.CrashesByDay, Facts.ShutOffsByDay];
        int Most(IReadOnlyList<int>[] sets) => Enumerable.Range(Start, Count).Max(d => sets.Sum(x => At(x, d)));
        (_mostUp, _mostDown) = (Most(_up), Most(_down));
    }

    private static int At(IReadOnlyList<int> days, int d) => d < days.Count ? days[d] : 0;
    public override double Length => 3600;
    private double Slot => 1152.0 / Count;
    private double X(int d) => 64 + (d - Start + 0.5) * Slot;

    /// <summary>How far apart the dots stand, so the busiest day still fits its side of the line.</summary>
    private double Step(int most, double room) => Math.Min(Math.Min(7.5, Slot * 0.36) * 2 + 3, room / Math.Max(1, most));

    public override Strip Days(double t) => new() { Y = Middle, H = 3, Alpha = 1, Tint = 0 };

    public override void Draw(Ink k)
    {
        Title(k);
        Dates(k, _s.Wrong.Count > 0 ? 580 : 462, X);
        if (_s.Changed.Count > 0) k.In(300, () => Counts(k, _s.Changed, Kinds, 64, 196, 350));
        if (_s.Wrong.Count > 0) k.In(1900, () => Counts(k, _s.Wrong, Wrongs, 64, 632, 1900));
        if (_s.Calm is { } calm) k.In(1900, () => k.Text(calm, 64, 520, Face.Text, 21, Ink.Soft, room: 1150));
        if (_s.Note is { } note) k.In(2600, () => k.Text(note, 64, 688, Face.Text, 16, Ink.Quiet, room: 1150));
    }

    private static void Counts(Ink k, IReadOnlyList<RewindCount> counts, Color[] colors, double x, double y, double start)
    {
        for (int i = 0; i < counts.Count; i++)
        {
            if (counts[i].Count == 0) continue; // nothing to say
            var box = k.Text(Math.Round(counts[i].Count * k.At(start, 1300)).ToString("N0", CultureInfo.CurrentCulture), x, y, Face.Figure, 54, colors[i]);
            x = k.Text(counts[i].Words, box.Right + 9, y, Face.Text, 21, Ink.Soft).Right + 44;
        }
    }

    public override void Front(Ink k)
    {
        void Side(IReadOnlyList<int>[] sets, Color[] colors, int sign, double step)
        {
            double r = Math.Max(1, Math.Min(Math.Min(7.5, Slot * 0.36), step * 0.46));
            for (int d = Start; d < Show.DayCount; d++)
            {
                double when = 300 + (double)(d - Start) / Count * 2000;
                int n = 0;
                for (int j = 0; j < sets.Length; j++)
                    for (int i = 0; i < At(sets[j], d); i++, n++)
                    {
                        double p = k.At(when + Math.Min(n, 20) * 30, 320);
                        if (p > 0) k.Dot(Ink.Fade(colors[j], Math.Min(1, p * 1.5)), X(d), Middle + (sign < 0 ? -6 - r : 6 + r) + sign * (n * step + (1 - p) * 26), r);
                    }
            }
        }
        Side(_up, Kinds, -1, Step(_mostUp, 150));
        Side(_down, Wrongs, 1, Step(_mostDown, 118));
        if (_s.Driver is not { } driver) return;
        double q = k.At(2200), x = X(_s.DriverAt);
        bool right = x > 940;
        k.With(q, () =>
        {
            k.Dc.DrawLine(Ink.Line(Ink.White, 1.5), new Point(x, 424), new Point(x, 424 - 192 * q));
            var side = right ? Rewind.Side.Right : Rewind.Side.Left;
            k.Text(driver, x + (right ? -10 : 10), 244, Face.Semi, 17, side: side);
            k.Text(_s.DriverDay!, x + (right ? -10 : 10), 266, Face.Text, 16, Ink.C("#C3C9E6"), side);
        });
    }

    public override Hint? Over(Point m, out int over)
    {
        over = -1;
        int d = Start + (int)Math.Floor((m.X - 64) / Slot);
        if (d < Start || d >= Show.DayCount || m.Y is < 260 or > 570) return null;
        over = d;
        var lines = new List<string> { Stage.DayName(d) };
        void Add(int n, string one, string many) { if (n > 0) lines.Add(n == 1 ? one : many); }
        var (a, b, c, crash, off) = (At(_up[0], d), At(_up[1], d), At(_up[2], d), At(_down[0], d), At(_down[1], d));
        Add(a, Lang.T("1 installed"), Lang.T($"{a} installed"));
        Add(b, Lang.T("1 updated"), Lang.T($"{b} updated"));
        Add(c, Lang.T("1 removed"), Lang.T($"{c} removed"));
        Add(crash, Lang.T("1 app crash"), Lang.T($"{crash} app crashes"));
        Add(off, Lang.T("1 blue screen or sudden shut-off"), Lang.T($"{off} blue screens and sudden shut-offs"));
        if (lines.Count == 1) lines.Add(Lang.T("Nothing changed"));
        return new Hint(X(d), m.Y < Middle ? Middle - 24 - (a + b + c) * Step(_mostUp, 150) : Middle - 12, lines);
    }
}

// ── The games ────────────────────────────────────────────────────────────

internal sealed class WallView : SceneView
{
    private const double Gap = 12, Roll = 4900;
    private readonly GamesScene _s;
    private readonly double[] _when;
    private readonly Rect[] _cells;
    private double _big;
    private int _grown = -1;

    public WallView(GamesScene s, RewindStage stage) : base(s, stage)
    {
        _s = s;
        int n = s.Games.Count;
        // As large as they fit: one row, two or three.
        var (rows, cols, h) = Enumerable.Range(1, 3).Select(r => (r, c: (n + r - 1) / r)).Select(x => (x.r, x.c, h: Math.Min(Math.Min((496 - Gap * (x.r - 1)) / x.r, 330), (1152 - Gap * (x.c - 1)) / x.c * 1.5))).MaxBy(x => x.h);
        double w = h / 1.5, gap = cols > 1 ? Math.Min(28, (1152 - w * cols) / (cols - 1)) : 0;
        _cells = [.. Enumerable.Range(0, n).Select(i => new Rect(64 + i % cols * (w + gap), 158 + i / cols * (h + Gap), w, h))];
        _when = new double[n];
        double was = 0;
        for (int i = 0; i < n; i++) was = _when[i] = Math.Max(was + 80, 300 + Math.Max(0, s.Games[i].First - Start) / (double)Count * Roll);
    }

    public override double Length => 6400;

    public override Strip Days(double t) => new() { Past = Ink.Clamp((t - 300) / Roll) * (Count - 0.5) };

    public override void Draw(Ink k)
    {
        Title(k, 96);
        k.In(5300, () => k.Text(_s.Sub, 64, 136, Face.Text, 21, Ink.Soft, room: 1150));
        int over = Stage.Over >= 2000 ? Stage.Over - 2000 : -1;
        if (over != _grown) (_grown, _big) = (over, 0);
        _big = Math.Min(1, _big + 0.2);
        for (int i = 0; i < _cells.Length; i++) if (i != over) Cell(k, i, 1);
        if (over >= 0) Cell(k, over, 1 + 0.14 * _big);
    }

    private void Cell(Ink k, int i, double size)
    {
        double p = k.At(_when[i], 520);
        if (p <= 0) return;
        var c = _cells[i];
        double z = (1 + (1 - p) * 0.28) * size, cx = c.X + c.Width / 2, cy = c.Y + c.Height / 2;
        k.With(Ink.Clamp(p * 1.6), z == 1 ? Matrix.Identity : new Matrix(z, 0, 0, z, cx - cx * z, cy - cy * z + (1 - p) * 34), () => { k.Shadow(c, 7, 12, 6, 0.35); Cover(k, _s.Games[i], c); });
    }

    public override Hint? Over(Point m, out int over)
    {
        over = -1;
        int i = Array.FindIndex(_cells, c => c.Contains(m));
        if (i < 0) return null;
        over = 2000 + i;
        var g = _s.Games[i];
        var lines = new List<string> { g.Name, Units.Duration(g.Sec) };
        if (g.Hours.Count > 0) lines.Add(Lang.T($"First played {Facts.From.AddDays(g.First).ToString("d MMMM", CultureInfo.CurrentCulture)}"));
        return new Hint(_cells[i].X + _cells[i].Width / 2, _cells[i].Y - 14, lines);
    }
}

// ── A day, or two ────────────────────────────────────────────────────────

internal sealed class PairView(PairScene s, RewindStage stage) : SceneView(s, stage)
{
    public override double Length => 2600;
    public override Strip Days(double t) => new() { Mark = d => s.Days.Any(x => x.Index == d) ? Rise(t, 400) : 0 };

    public override void Draw(Ink k)
    {
        // A month has just shown the whole of it, behind its main game: closer here.
        Behind(k, s.Game, (Facts.Kind == RewindKind.Month ? 1.4 : 1.08) - 0.06 * k.At(0, 2400));
        Title(k);
        var c = Art.ColorOf(s.Game);
        for (int i = 0; i < s.Days.Count; i++)
        {
            var d = s.Days[i];
            double y = 178 + i * 236, at = 500 + i * 500;
            k.In(at, () => k.Text(d.Day, 64, y + 21, Face.Semi, 20));
            k.In(at + 120, () => k.Text(d.Big, 64, y + 102, Face.Figure, 84));
            k.In(at + 240, () => k.Text(d.Line, 64, y + 136, Face.Text, 21, Ink.Soft, room: 620));
            k.In(at + 360, () =>
            {
                Part(k, d, 64, y + 156, 520, 16, c);
                for (int h = 0; h < 5; h++) k.Text(Hour(h * 6), 64 + h * 130, y + 190, Face.Text, 13, Ink.C("#9AA2C4"), h == 0 ? Side.Left : h == 4 ? Side.Right : Side.Center);
            });
        }
    }

    private static void Part(Ink k, KeyDay d, double x, double y, double w, double h, Color c)
    {
        k.Clip(new RectangleGeometry(new Rect(x, y, w, h), 5, 5), () =>
        {
            k.Box(Ink.C("#1CFFFFFF"), x, y, w, h);
            foreach (var span in d.Spans.Spans)
                k.Round(Ink.Fade(c, span.Main ? 1 : 0.3), x + span.From / 1440.0 * w, y, Math.Max(2, (Math.Min(1440, span.To) - span.From) / 1440.0 * w), h, 3);
            if (d.Dot is not { } dot) return;
            k.Box(Black, x + dot / 1440 * w - 4, y, 8, h);
            k.Box(Violet, x + dot / 1440 * w - 2, y, 4, h);
        });
    }
}

internal sealed class DayView(DayScene s, RewindStage stage) : SceneView(s, stage)
{
    private static readonly (double, Color)[] Light =
    [
        (0, Ink.C("#0B0D2C")), (0.19, Ink.C("#15174A")), (0.24, Ink.C("#5B3A78")), (0.28, Ink.C("#F08F7C")), (0.38, Ink.C("#7CC3EE")), (0.52, Ink.C("#4F9FE0")),
        (0.64, Ink.C("#7FB0E0")), (0.73, Ink.C("#FF9D57")), (0.78, Ink.C("#B04A86")), (0.85, Ink.C("#2B2266")), (1, Ink.C("#0C0E2E")),
    ];
    public override double Length => 3000;
    public override Strip Days(double t) => new() { Mark = d => d == s.Day.Index ? Rise(t, 400) : 0 };

    public override void Draw(Ink k)
    {
        var c = s.Game is { } g ? Ink.Mix(Ink.C("#161E36"), Ink.Mix(Art.ColorOf(g), Colors.Black, 0.55), 0.55) : Ink.C("#3A1D45");
        k.With(k.At(0, 1200), () => k.Fill(Ink.Linear(k.View.TopLeft, k.View.BottomRight, (0, Black), (0.5, Ink.Mix(Black, c, 0.5)), (1, c))));
        Title(k);
        k.In(300, () => k.Text(s.Day.Day, 64, 197, Face.Semi, 20));
        k.In(420, () => k.Text(s.Day.Big, 64, 284, Face.Figure, 92));
        k.In(560, () => k.Text(s.Day.Line, 64, 326, Face.Text, 21, Ink.Soft, room: 1100));
        var bar = new Rect(64, 404, 1152, 170);
        k.In(500, () =>
        {
            k.Round(Ink.C("#12FFFFFF"), bar.X, bar.Y, bar.Width, bar.Height, 12);
            double to = Ink.InOut((k.T - 700) / 1900) * 1152;
            foreach (var span in s.Day.Spans.Spans)
            {
                double x = span.From / 1440.0 * 1152, w = Math.Max(3, (Math.Min(1440, span.To) - span.From) / 1440.0 * 1152);
                if (to <= x) continue;
                var part = new Rect(bar.X + x, bar.Y, Math.Min(w, to - x), bar.Height);
                k.With(span.Main ? 1 : 0.32, () => k.Clip(new RectangleGeometry(part, 7, 7), () =>
                {
                    if (s.Game is null) k.Dc.DrawRectangle(Ink.Linear(bar.TopLeft, bar.TopRight, Light), null, bar);
                    else if (Art.Of(s.Game).Wide is { } wide) k.Picture(wide, new Rect(bar.X + x, bar.Y, w, bar.Height), fx: 0.5, fy: 0.3);
                    else k.Dc.DrawRectangle(Ink.Linear(bar.TopLeft, bar.BottomLeft, (0, Art.ColorOf(s.Game)), (1, Ink.Mix(Art.ColorOf(s.Game), Colors.Black, 0.5))), null, bar);
                }));
            }
        });
        k.In(700, () => { for (int i = 0; i < 9; i++) k.Text(Hour(i * 3), 64 + i * 144, 602, Face.Text, 15, Ink.C("#AAB2D8"), i == 0 ? Side.Left : i == 8 ? Side.Right : Side.Center); });
    }
}

internal sealed class MainView(MainGameScene s, RewindStage stage) : SceneView(s, stage)
{
    public override double Length => 2200;
    public override Strip Days(double t) => new() { Mark = d => s.Game.Hours.GetValueOrDefault(d) > 0.2 ? Rise(t, 500) : 0 };

    public override void Draw(Ink k)
    {
        Behind(k, s.Game, 1.1 - 0.07 * k.At(0, 2200));
        k.In(200, () => k.Text(s.Title, 64, 240, Face.Text, 21, Ink.Soft));
        k.In(320, () => k.Text(s.Name, 64, 298, Face.Title, 58, room: 760));
        k.In(520, () => k.Text(s.Big, 64, 396, Face.Figure, 84));
        k.In(700, () => k.Lines(s.Line, 64, 420, 21, 520));
        // No wide art of it: its cover, large, where the art would have been.
        if (Art.Of(s.Game) is { Wide: null }) k.In(260, () => { var box = new Rect(850, 140, 300, 450); if (Art.Of(s.Game).Cover is null && Art.Of(s.Game).Icon is { } icon) k.Icon(icon, 890, 250, 220); else { k.Shadow(box, 14, 40, 16, 0.5); Cover(k, s.Game, box, 14); } });
    }
}

// ── The race ─────────────────────────────────────────────────────────────

internal sealed class RaceView : SceneView
{
    private const double Intro = 1000, Hold = 700, End = Intro + RewindRace.Run + Hold, Full = 850, Near = 0.12;
    private readonly RaceScene _s;
    private readonly RewindRace _race;

    public RaceView(RaceScene s, RewindStage stage) : base(s, stage)
    {
        _s = s;
        _race = new RewindRace(s.Runners, Start, Show.DayCount);
    }

    public override double Length => End + 1500;
    public override Strip Days(double t) => new() { Past = t > Intro + RewindRace.Run + 200 ? Count : _race.DayAt(t - Intro) };
    private string DayText(double d) => Facts.From.AddDays(Start + Math.Min(Count - 1, (int)Math.Floor(d))).ToString("d MMMM", CultureInfo.CurrentCulture);

    public override void Draw(Ink k)
    {
        double t = k.T, run = t - Intro, d = _race.DayAt(run), e = Ink.InOut((t - End) / 800), go = k.At(Intro - 350, 500);
        // Places are an average over the last third of a second, so a lane glides past another.
        int n = _s.Runners.Count;
        var place = new double[n];
        var led = new double[n];
        for (int i = 0; i < 9; i++)
        {
            var ranks = _race.Ranks(_race.DayAt(Math.Max(1, run - i * 42)));
            for (int r = 0; r < n; r++) { place[r] += ranks[r] / 9.0; if (ranks[r] == 0) led[r] += 1 / 9.0; }
        }
        for (int r = 0; r < n; r++)
        {
            if (led[r] <= 0) continue;
            var look = Art.Of(_s.Runners[r]);
            k.With(led[r] * k.At(0, 900), () =>
            {
                if (!_s.Apps && look.Wide is { } wide) k.Picture(wide, k.View, fx: 0.6, fy: 0.3, zoom: 1.06 - 0.04 * e);
                else k.Glow(1000, 220, 800, 0.8, Ink.Fade(look.Color, 0.55));
            });
        }
        Shade(k, true, 1 - 0.25 * e);

        for (int r = n - 1; r >= 0; r--) Lane(k, r, place[r], d, run, go, e);

        k.With(k.At(0, 400) * (1 - k.At(Intro - 300, 350)), () => k.Text(_s.Title, 64, 112, Face.Title, 42, room: 1060));
        k.With(go * (1 - e), () =>
        {
            k.Text(DayText(d), 64, 112, Face.Title, 42);
            var (since, who) = _race.LeadAt(d);
            bool joined = _race.Late >= 0 && d > _race.LateDay && d < _race.LateDay + Math.Max(2, Count * 0.05);
            string name = _s.Runners[joined ? _race.Late : who].Name;
            k.Text(joined ? _s.Apps ? Lang.T($"{name}, first used on {DayText(_race.LateDay)}") : Lang.T($"{name}, first played on {DayText(_race.LateDay)}")
                : d < Count * 0.04 || since == 0 ? Lang.T($"{name} leads") : Lang.T($"{name} has led since {DayText(since)}"), 64, 148, Face.Text, 21, Ink.Soft, room: 1060);
        });
        if (e <= 0) return;
        k.With(e, new Matrix(1, 0, 0, 1, 0, (1 - e) * 18), () =>
        {
            k.Text(_s.Won, 64, 146, Face.Title, 68, room: 1130);
            k.Text(_s.Why, 64, 196, Face.Text, 21, Ink.Soft, room: 1130);
        });
        double q = k.At(End + 700);
        k.With(q, () =>
        {
            double x = 64;
            foreach (var g in _s.Runners.Skip(2).Take(3))
            {
                CoverOrIcon(k, g, new Rect(x, 560, 48, 72), _s.Apps);
                var name = k.Text(g.Name, x + 62, 592, Face.Text, 17, room: 280);
                k.Text(Units.Duration(g.Sec), x + 62, 617, Face.Figure, 21);
                x += Math.Max(name.Width, 90) + 62 + 56;
            }
            if (_s.Gap is not { } gap) return;
            double x1 = 64 + Full * _s.Runners[1].Sec / _s.Runners[0].Sec, x2 = 64 + Full;
            var dash = Ink.Line(Ink.White, 1, 3, 4);
            k.Dc.DrawLine(dash, new Point(x1, 296), new Point(x1, 426));
            k.Dc.DrawLine(dash, new Point(x2, 296), new Point(x2, 316));
            k.Dc.DrawLine(Ink.Line(Ink.White, 1), new Point(x1, 302), new Point(x2, 302));
            k.Text(gap, (x1 + x2) / 2, 291, Face.Figure, 20, side: Side.Center);
        });
    }

    private void Lane(Ink k, int r, double place, double d, double run, double go, double e)
    {
        var g = _s.Runners[r];
        bool late = r == _race.Late && d > _race.LateDay;
        double v = _race.HoursAt(r, d), w = v / _race.Top * Full, y = Ink.Between(184 + Math.Min(place, late ? 4.15 : 9) * 92, 322 + r * 104, r < 2 ? e : 0);
        double alpha = go * (late ? Ink.Clamp((d - _race.LateDay) * 2) : Ink.Clamp((3.7 - place) * 2.2) * Ink.Clamp(v * 3)) * (r < 2 ? 1 : 1 - e);
        k.With(alpha, new Matrix(1, 0, 0, 1, 64, y), () =>
        {
            var c = Art.ColorOf(g);
            k.Round(Ink.Linear(new Point(0, 0), new Point(w + 20, 0), (0, Ink.Fade(c, Near)), (1, c)), null, 0, 18, w + 20, 46, 6);
            if (_s.Apps) CoverOrIcon(k, g, new Rect(w, 12, 58, 58), true);
            else { k.Shadow(new Rect(w, 0, 55, 82), 6, 10, 4, 0.4); Cover(k, g, new Rect(w, 0, 55, 82), 6); }
            bool tail = late && place > 3.9;
            // Names passing each other would be unreadable: each goes faint while it changes places.
            k.With(1 - (tail ? 0 : Ink.Clamp(Math.Abs(place - Math.Round(place)) * 2.4, 0, 0.9)) * (1 - e), () =>
            {
                string hours = Lang.T($"{Math.Floor(v + 0.001):0}h");
                k.Text(g.Name, w + 70, 33, Face.Semi, 19, room: Math.Max(120, 1140 - w - 70));
                k.Text(run >= RewindRace.Run ? Units.Duration(g.Sec) : late && place > 3.5 ? Lang.T($"{hours}, place {Math.Round(place) + 1:0}") : hours, w + 70, 60, Face.Figure, 24);
            });
        });
    }
}

// ── The ending, and the picture to share ─────────────────────────────────

internal sealed class EndView(EndScene s, RewindStage stage) : SceneView(s, stage)
{
    private RewindPosterArt? _poster;
    public override double Length => 2700;
    public override void Forget() => _poster = null;

    public override void Draw(Ink k)
    {
        _poster ??= new RewindPosterArt(s.Poster, Show, Art, Stage);
        k.Glow(918, 367, 900, 1, Ink.Fade(_poster.Light, 0.5 * k.At(300, 1600)));
        var box = new Rect(666, 52, 504, 630);
        k.Shadow(box, 14, 60, 24, 0.7);
        k.Clip(new RectangleGeometry(box, 14, 14), () => k.With(1, new Matrix(504.0 / 1080, 0, 0, 504.0 / 1080, box.X, box.Y), () => _poster.Draw(k, 1080, 1350)));
        k.Round(null, Ink.Line(Ink.C("#1FFFFFFF"), 1), box.X, box.Y, box.Width, box.Height, 14);
        k.In(1500, () => k.Lines(s.Title, 110, 226, 56, 500, Ink.White, Face.Title));
    }
}
