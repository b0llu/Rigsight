using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rigsight.Core;
using Rigsight.Core.Rewind;

namespace Rigsight.Rewind;

/// <summary>
/// The picture a rewind ends on and shares: the period's letters filled with its games' art (or the times of day on a
/// PC without games), two figures and the days. It names no crashes, no exact times and no PC.
/// </summary>
internal sealed class RewindPosterArt(RewindPoster poster, RewindShow show, RewindArt art, RewindStage stage)
{
    public Color Light => poster.City ? Ink.C("#8A4478") : Ink.Mix(Ink.C("#1D2A4D"), Of(poster.Months.Count > 0 ? poster.Months[0].Top : poster.Letters[0].Art)?.Color ?? Ink.C("#4A628F"), 0.6);

    private RewindArt.Look? Of(RewindItem? item) => item is null ? null : art.Of(item);

    private readonly Dictionary<(string, double, double), Geometry> _letters = [];

    /// <summary>A letter or a word stretched to its place, standing at the place's top left.</summary>
    private Geometry Letter(string text, double w, double h)
    {
        if (_letters.TryGetValue((text, w, h), out var g)) return g;
        g = Ink.Set(text, Face.Black, 600, Ink.White).BuildGeometry(new Point(0, 0));
        var b = g.Bounds;
        g = g.Clone();
        g.Transform = new MatrixTransform(w / b.Width, 0, 0, h / b.Height, -b.X * w / b.Width, -b.Y * h / b.Height);
        g.Freeze();
        return _letters[(text, w, h)] = g;
    }

    /// <summary>Drawn for its size: letters over the words, or beside them in a wide one.</summary>
    public void Draw(Ink k, double w, double h)
    {
        bool wide = w > h;
        double m = 70;
        k.Box(Ink.C("#05060C"), 0, 0, w, h);
        k.Dc.DrawRectangle(Ink.Radial(new Point(w * 0.25, h * 0.2), w * 1.0, w * 1.0, (0, Ink.Mix(Ink.C("#05060C"), Light, 0.42)), (1, Ink.C("#0005060C"))), null, new Rect(0, 0, w, h));
        k.Text("RigSight Rewind", m, 92, Face.Semi, 32, Ink.C("#E8EBFF"));
        // The letters say a year on their own; a month or more is named.
        if (show.Facts.Kind != RewindKind.Year) k.Text(poster.Name, w - m, 92, Face.Text, 30, Ink.C("#C9CFEA"), Side.Right, w * 0.55);

        double words = wide ? 0 : 358, top = 142, across = wide ? w * 0.56 - m : w - 2 * m, tall = h - top - (wide ? 70 : words + 80);
        var area = new Rect(m, top, across, tall);
        if (poster.Months.Count > 0) Months(k, area); else Letters(k, area);

        double x = wide ? w * 0.56 + 60 : m, right = w - m, room = right - x, y = wide ? 300 : h - 358;
        double q = k.At(1250, 700);
        k.With(q, () =>
        {
            k.Text(poster.Head, x, y, Face.Bold, 56, room: room);
            for (int i = 0; i < poster.Rows.Count; i++)
            {
                double row = y + 70 + i * 58;
                var v = k.Text(poster.Rows[i].Value, right, row, Face.Figure, 46, side: Side.Right);
                k.Text(poster.Rows[i].Name, x, row, Face.Semi, 42, Ink.C("#E4E8FB"), room: room - v.Width - 30);
            }
            double foot = y + 184;
            if (poster.Foot is { } apart) k.Text(apart, right, foot, Face.Semi, 34, side: Side.Right);
            if (poster.Since is { } since) k.Text(since, x, foot, Face.Text, 27, Ink.C("#9FA8CC"), room: room - (poster.Foot is null ? 0 : 260));
            k.Text("rigsight.app", right, wide ? h - 62 : h - 20, Face.Text, 24, Ink.C("#8F98C0"), Side.Right);
        });
        int n = show.DayCount - show.Start;
        stage.DrawDays(k, new Strip
        {
            X = x, Y = h - (wide ? 110 : 58), W = room, H = wide ? 130 : 84, Alpha = q, Paint = poster.City ? Dusk : null,
            Grow = i => Ink.Out((k.T - 1250 - i * 600.0 / n) / 500),
        });
    }

    private Color Dusk(int d)
    {
        double p = show.Facts.DayHours[d] / stage.MostHours;
        return Ink.C(p > 0.88 ? "#FFCF8A" : p > 0.72 ? "#E88A72" : p > 0.54 ? "#A05A92" : "#5B4A9C");
    }

    private void Letters(Ink k, Rect area)
    {
        int n = poster.Letters.Count, cols = n > 4 ? (n + 1) / 2 : n == 4 && show.Facts.Kind != RewindKind.Month ? 2 : n, rows = (n + cols - 1) / cols;
        const double gap = 26;
        double w = (area.Width - gap * (cols - 1)) / cols, h = (area.Height - gap * (rows - 1)) / rows;
        bool one = poster.Letters.All(l => l.Art == poster.Letters[0].Art);
        for (int i = 0; i < n; i++)
        {
            double p = Ink.InOut((k.T - 250 - i * Math.Min(260, 1000.0 / n)) / 700), x = area.X + i % cols * (w + gap), y = area.Y + i / cols * (h + gap);
            var letter = Letter(poster.Letters[i].Letter, w, h);
            int at = i;
            void Fill()
            {
                // The same picture runs through all the letters; a picture of its own fills its letter.
                if (poster.City) { k.Clip(letter, () => TimeOfDay(k, at, n, w, h, letter)); return; }
                var to = one ? new Rect(area.X - x, area.Y - y, area.Width, area.Height) : new Rect(0, 0, w, h);
                k.Clip(letter, () => Inside(k, poster.Letters[at].Art, to));
            }
            k.With(p >= 1 ? 1 : 0.14, new Matrix(1, 0, 0, 1, x, y), Fill);
            if (p is > 0 and < 1) k.With(1, new Matrix(1, 0, 0, 1, x, y), () => k.Clip(new RectangleGeometry(new Rect(0, h * (1 - p), w, h * p)), Fill));
        }
    }

    /// <summary>A row for each month in use: the month, what it was spent on the most and for how long, and its picture.</summary>
    private void Months(Ink k, Rect area)
    {
        int n = poster.Months.Count;
        double gap = n > 4 ? 16 : 22, h = Math.Min(420, (area.Height - gap * (n - 1)) / n), w = area.Width, y0 = area.Y + (area.Height - n * h - gap * (n - 1)) / 2;
        for (int i = 0; i < n; i++)
        {
            var (month, top) = poster.Months[i];
            double p = Ink.InOut((k.T - 250 - i * 180) / 700);
            if (p <= 0) continue;
            k.With(1, new Matrix(1, 0, 0, 1, area.X, y0 + i * (h + gap)), () => k.Clip(new RectangleGeometry(new Rect(0, 0, w * p, h), 20, 20), () =>
            {
                var look = Of(top);
                var dark = Ink.Mix(look?.Color ?? Ink.C("#4A628F"), Ink.C("#07090F"), 0.78);
                k.Box(dark, 0, 0, w, h);
                double from = w * 0.36;
                if ((look?.Wide ?? look?.Cover) is { } picture)
                {
                    var to = new Rect(from, 0, w - from, h);
                    k.Picture(picture, to, fx: look!.Wide is null ? 0.5 : 0.62, fy: 0.3);
                    k.Dc.DrawRectangle(Ink.Linear(new Point(from, 0), new Point(from + w * 0.34, 0), (0, dark), (1, Ink.Fade(dark, 0))), null, new Rect(from - 1, 0, w * 0.34 + 2, h));
                }
                else if (look is not null)
                {
                    k.Dc.DrawRectangle(Ink.Linear(new Point(from, 0), new Point(w, 0), (0, Ink.Fade(look.Color, 0)), (1, Ink.Fade(look.Color, 0.75))), null, new Rect(from, 0, w - from, h));
                    double icon = Math.Min(150, h * 0.56);
                    if (look.Icon is { } own) k.Picture(own, new Rect(w - icon - h * 0.24, (h - icon) / 2, icon, icon));
                }
                double word = Math.Min(140, h * 0.4), name = Math.Min(46, h * 0.2), x = 34, y = (h - word * 0.72 - name * 2.3) / 2 + word * 0.72;
                k.Text(month, x, y, Face.Black, word);
                if (top is null) return;
                k.Text(top.Name, x, y + name * 1.25, Face.Semi, name, room: w * 0.6);
                k.Text(Units.Duration(top.Value), x, y + name * 2.35, Face.Figure, name * 1.02, Ink.C("#DDE2F7"));
            }));
        }
    }

    private sealed record Hours(string High, string Mid, string Low, string Far, string Near, string Light, string? Windows);

    private static readonly Hours Morning = new("#3B2F74", "#F08A86", "#FFD9A0", "#B8607F", "#3A1F4E", "#FFF1CF", "#FFD98A"), Noon = new("#1E5FB4", "#58B3EC", "#CDEFFF", "#4E8FC4", "#17396B", "#FFFFFF", null),
        Evening = new("#4B2A80", "#E4587C", "#FFB25E", "#8E3568", "#2A1440", "#FFE3A0", "#FFD98A"), Night = new("#070B2B", "#1B2160", "#4B3A8C", "#22245F", "#0A0B26", "#F1F3FF", "#FFD98A");

    /// <summary>
    /// A letter's part of the day, from 5 AM on: its sky, and its hours as buildings, as tall as they were used. One light
    /// stands where the letter shows all of it. (A whole city of lit windows made the letters hard to read, 2027-01-02.)
    /// </summary>
    private void TimeOfDay(Ink k, int i, int n, double w, double h, Geometry letter)
    {
        int each = Math.Max(1, 24 / n), first = 5 + i * 24 / n;
        double middle = (first + each / 2.0) % 24;
        var sky = middle is >= 4 and < 10 ? Morning : middle is >= 10 and < 16.5 ? Noon : middle is >= 16.5 and < 21 ? Evening : Night;
        k.Dc.DrawRectangle(Ink.Linear(new Point(0, 0), new Point(0, h), (0, Ink.C(sky.High)), (0.55, Ink.C(sky.Mid)), (1, Ink.C(sky.Low))), null, new Rect(0, 0, w, h));
        long seed = 11 + i * 17;
        double Next() { seed = seed * 16807 % 2147483647; return seed / 2147483647.0; }
        if (sky == Night) for (int s = 0; s < 46; s++) k.Dot(Ink.Fade(Ink.White, 0.3 + Next() * 0.5), Next() * w, Next() * h * 0.6, 1 + Next() * 1.6);

        double r = Math.Min(w, h) * 0.13;
        var (x, y) = _lights.TryGetValue((i, w, h), out var at) ? at : _lights[(i, w, h)] = LightIn(letter, w, h, r);
        k.Glow(x, y, r * 3.4, 1, Ink.Fade(Ink.C(sky.Light), 0.5));
        k.Dot(Ink.C(sky.Light), x, y, r);

        for (double b = -10; b < w;)
        {
            double wide = w / 9 * (0.7 + Next() * 0.7), high = h * (0.2 + Next() * 0.2);
            k.Box(Ink.C(sky.Far), b, h - high, wide + 1, high);
            b += wide;
        }
        double most = Math.Max(1, show.Facts.UseHours.Max()), slot = w / each;
        for (int b = 0; b < each; b++)
        {
            double high = h * (0.05 + 0.27 * show.Facts.UseHours[(first + b) % 24] / most), pane = Math.Min(10, slot / 7), step = pane * 2.6;
            k.Box(Ink.C(sky.Near), b * slot, h - high, slot + 1, high);
            if (sky.Windows is null) continue;
            int cols = Math.Max(1, (int)((slot - pane * 2) / step));
            for (double top = h - high + pane * 1.8; top < h - pane; top += step * 1.15)
                for (int c = 0; c < cols; c++)
                    if (Next() < 0.34) k.Box(Ink.Fade(Ink.C(sky.Windows), 0.92), b * slot + (slot - cols * step + step - pane) / 2 + c * step, top, pane, pane * 1.3);
        }
    }

    private readonly Dictionary<(int, double, double), (double X, double Y)> _lights = [];

    /// <summary>The place in the upper part of a letter where the sun or moon is the most inside it, clear of the buildings.</summary>
    private static (double X, double Y) LightIn(Geometry letter, double w, double h, double r)
    {
        var best = (Score: -1.0, X: w / 2, Y: h * 0.3);
        for (double y = 0.14; y <= 0.6; y += 0.04)
            for (double x = 0.12; x <= 0.9; x += 0.04)
            {
                double inside = Enumerable.Range(0, 12).Count(a => letter.FillContains(new Point(x * w + r * Math.Cos(a * Math.PI / 6), y * h + r * Math.Sin(a * Math.PI / 6))));
                double score = inside - Math.Abs(y - 0.38) * 2 - Math.Abs(x - 0.55);
                if (score > best.Score) best = (score, x * w, y * h);
            }
        return (best.X, best.Y);
    }

    private void Inside(Ink k, RewindItem? item, Rect to)
    {
        var look = Of(item);
        var c = look?.Color ?? Ink.C("#4A628F");
        k.Dc.DrawRectangle(Ink.Linear(to.TopLeft, to.BottomRight, (0, c), (1, Ink.Mix(c, Ink.C("#0B0E1C"), 0.55))), null, to);
        if ((look?.Wide ?? look?.Cover) is { } picture) k.Picture(picture, to, fx: look!.Wide is null ? 0.5 : 0.62, fy: 0.3, zoom: 1.15);
    }

    private static (RewindShow Show, RewindStage Stage)? _ready;

    /// <summary>The picture at a shape's full size. The last rewind's pictures are kept until <see cref="LetGo"/>: a new shape needs the same ones.</summary>
    public static BitmapSource Picture(RewindShow show, string shape)
    {
        if (_ready?.Show != show) _ready = (show, RewindStage.Ready(show));
        return Picture(_ready.Value.Stage, shape);
    }

    public static void LetGo() => _ready = null;

    public static BitmapSource Picture(RewindStage ready, string shape)
    {
        var (w, h) = RewindPainter.Sizes[shape];
        var art = new RewindPosterArt(((EndScene)ready.Show.Scenes[^1]).Poster, ready.Show, ready.Art, ready);
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) art.Draw(new Ink(dc, new Rect(0, 0, w, h), 99999, 1), w, h);
        var b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        b.Freeze();
        return b;
    }
}
