using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Rigsight.Core.Settings;

namespace Rigsight.Services;

/// <summary>
/// A look's small picture on the Taskbar page's editor (1.27, the user: the Look list was "a box in a box in a box"): about
/// 32 by 24, drawn straight on the editor's surface with no tile behind it, from the reading's own figures (how full it
/// is, its graph's last two minutes, its number), in its own colour. One picture per look, the same size for every
/// reading, so side by side every reading's list reads alike. A look the reading can't have is drawn faint.
/// </summary>
public static class LookGlyphs
{
    public const double Width = 32, Height = 24;

    /// <summary>
    /// What a picture is drawn from: the reading's colour (its name's), the quiet track and the text's colour; how full it
    /// is (0 to 1; <see cref="Steps"/>: blocks a step each with this many lit, a battery that reports only a level); its
    /// graph's points (0 to 1, oldest first; NaN for none) and both speeds' upload's (<see cref="Graph2"/>, with its own
    /// fill <see cref="Fill2"/>); its number as an icon shows it ("56", "2.7") and both speeds' upload's; a CPU's cores' loads (0 to 1).
    /// </summary>
    public sealed record Data(Color Color, Color Track, Color Ink, double Fill, IReadOnlyList<double> Graph, string Text,
        int? Steps = null, IReadOnlyList<double>? Graph2 = null, double Fill2 = 0, string Text2 = "", IReadOnlyList<double>? Cores = null);

    /// <summary>A look's picture (frozen), faint when it can't be picked.</summary>
    public static DrawingImage Draw(TrayLook look, bool bothSpeeds, Data d, bool enabled = true, double pixelsPerDip = 1)
    {
        var group = new DrawingGroup();
        using (var g = group.Open())
        {
            // Its whole box, so every picture is the same size whatever it draws.
            g.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, Width, Height));
            if (!enabled) g.PushOpacity(0.45);
            Paint(g, look, bothSpeeds, d, pixelsPerDip);
            if (!enabled) g.Pop();
        }
        group.ClipGeometry = new RectangleGeometry(new Rect(0, 0, Width, Height));
        group.Freeze();
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    private static void Paint(DrawingContext g, TrayLook look, bool both, Data d, double dip)
    {
        var color = Solid(d.Color);
        var track = Solid(d.Track);
        var ink = Solid(d.Ink);
        double fill = Math.Clamp(d.Fill, 0, 1);
        const double mid = Height / 2;
        switch (look)
        {
            case TrayLook.DownUp:
                // Two arrows, each with its speed.
                Arrow(g, 1, 7, down: true, color);
                Arrow(g, 1, 18, down: false, color);
                Text(g, d.Text, 9, ink, 9, 7, dip);
                Text(g, d.Text2, 9, ink, 9, 18, dip);
                return;
            case TrayLook.Big:
                Text(g, d.Text, 16, ink, Width / 2, mid, dip, centre: true, bold: true);
                return;
            case TrayLook.Area or TrayLook.Line or TrayLook.Bars or TrayLook.Mirror or TrayLook.Spark:
                if (both)
                {
                    // Download above the middle, upload under it, mirrored.
                    var upper = new Rect(1, 2, Width - 2, mid - 2.5);
                    Graph(g, look == TrayLook.Mirror ? TrayLook.Area : look, d.Graph, upper, color, flip: false);
                    Graph(g, look == TrayLook.Mirror ? TrayLook.Area : look, d.Graph2 ?? [], new Rect(1, mid + 0.5, Width - 2, mid - 2.5), Solid(Color.FromArgb(200, d.Color.R, d.Color.G, d.Color.B)), flip: true);
                    g.DrawLine(new Pen(Solid(Color.FromArgb(90, d.Color.R, d.Color.G, d.Color.B)), 1), new Point(1, mid), new Point(Width - 1, mid));
                    return;
                }
                Graph(g, look, d.Graph, new Rect(1, 3, Width - 2, Height - 6), color, flip: false);
                return;
            case TrayLook.Level:
            {
                // An upright meter beside its number.
                var box = new Rect(2, 3, 5, Height - 6);
                g.DrawRoundedRectangle(track, null, box, 1.5, 1.5);
                double h = box.Height * fill;
                if (h > 0.4) g.DrawRoundedRectangle(color, null, new Rect(box.Left, box.Bottom - h, box.Width, h), 1.5, 1.5);
                Text(g, d.Text, 10, ink, 11, mid, dip);
                return;
            }
            case TrayLook.Column:
            {
                var box = new Rect(3, 2, 4, Height - 4);
                g.DrawRoundedRectangle(track, null, box, 1.5, 1.5);
                double h = box.Height * fill;
                if (h > 0.4) g.DrawRoundedRectangle(color, null, new Rect(box.Left, box.Bottom - h, box.Width, h), 1.5, 1.5);
                Text(g, d.Text, 10, ink, 11, mid, dip);
                return;
            }
            case TrayLook.Blocks:
            {
                // The number over its blocks: ten, or a block a step.
                Text(g, d.Text, 10, ink, 1, 8, dip);
                // As the taskbar draws them: ten, or a block a step.
                int n = d.Steps is not null ? Core.TrayParts.LevelSteps : 10;
                int lit = d.Steps ?? (int)Math.Round(fill * n);
                double gap = d.Steps is not null ? 2 : 0.8, w = (Width - 2 - (n - 1) * gap) / n;
                for (int i = 0; i < n; i++)
                    g.DrawRoundedRectangle(i < lit ? color : track, null, new Rect(1 + i * (w + gap), 16, w, 4), 1, 1);
                return;
            }
            case TrayLook.Cores:
            {
                // A thin bar for each core (its first eight), as loaded as it is; without them, each as full as the reading.
                var cores = d.Cores is { Count: > 0 } known ? known.Take(8).ToList() : [.. Enumerable.Repeat(fill, 8)];
                double bar = Math.Min(2.4, (Width - 4) / cores.Count - 1.2), step = (Width - 4) / cores.Count;
                for (int i = 0; i < cores.Count; i++)
                {
                    var box = new Rect(2 + i * step, 3, bar, Height - 6);
                    g.DrawRectangle(track, null, box);
                    double h = box.Height * Math.Clamp(cores[i], 0, 1);
                    if (h > 0.4) g.DrawRectangle(color, null, new Rect(box.Left, box.Bottom - h, box.Width, h));
                }
                return;
            }
            case TrayLook.Ring or TrayLook.RingNumber:
            {
                var centre = new Point(Width / 2, mid);
                double r = 10;
                Ring(g, centre, r, 2.6, fill, track, color);
                if (both)
                {
                    Ring(g, centre, r - 4, 2.1, Math.Clamp(d.Fill2, 0, 1), track, Solid(Color.FromArgb(153, d.Color.R, d.Color.G, d.Color.B)));
                    return;
                }
                if (look == TrayLook.RingNumber) Text(g, d.Text, d.Text.Count(char.IsDigit) >= 3 ? 7.5 : 8.5, ink, centre.X, mid, dip, centre: true);
                return;
            }
            case TrayLook.Half:
            {
                double r = 11, stroke = 2.8;
                var centre = new Point(Width / 2, mid + 6);
                Arc(g, centre, r, 180, 180, new Pen(track, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
                if (fill > 0.005) Arc(g, centre, r, 180, 180 * fill, new Pen(color, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
                return;
            }
            case TrayLook.Pie:
            {
                var centre = new Point(Width / 2, mid);
                double r = 10;
                g.DrawEllipse(track, null, centre, r, r);
                if (fill >= 0.995) g.DrawEllipse(color, null, centre, r, r);
                else if (fill > 0.005) g.DrawGeometry(color, null, Slice(centre, r, fill));
                return;
            }
            case TrayLook.Gauge:
            {
                double r = 10.5, stroke = 2.6;
                var centre = new Point(Width / 2, mid + 1);
                Arc(g, centre, r, 156, 228, new Pen(track, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
                if (fill > 0.005) Arc(g, centre, r, 156, 228 * fill, new Pen(color, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
                Text(g, d.Text, d.Text.Count(char.IsDigit) >= 3 ? 7.5 : 8.5, ink, centre.X, centre.Y, dip, centre: true);
                return;
            }
            default:
                // Number only (and an icon's number).
                Text(g, d.Text, 11, ink, Width / 2, mid, dip, centre: true);
                return;
        }
    }

    private static SolidColorBrush Solid(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>Text with its digits' middle on <paramref name="middle"/>, from <paramref name="x"/> (or centred on it).</summary>
    private static void Text(DrawingContext g, string text, double size, Brush brush, double x, double middle, double dip, bool centre = false, bool bold = false)
    {
        if (string.IsNullOrEmpty(text)) return;
        var face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal);
        var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, brush, dip);
        // Too wide for the picture: narrower, as a number squeezed into an icon.
        double room = Width - (centre ? 2 : x + 1);
        double sx = ft.Width > room ? Math.Max(0.6, room / ft.Width) : 1;
        double left = centre ? x - ft.Width * sx / 2 : x;
        // The digits' middle: a little under half the line's height (its ascent is mostly over the digits).
        double top = middle - ft.Baseline + size * 0.36;
        if (sx < 1)
        {
            g.PushTransform(new MatrixTransform(sx, 0, 0, 1, left - left * sx, 0));
            g.DrawText(ft, new Point(left, top));
            g.Pop();
        }
        else g.DrawText(ft, new Point(left, top));
    }

    private static void Arrow(DrawingContext g, double x, double middle, bool down, Brush brush)
    {
        double w = 6, h = 5, top = middle - h / 2, bottom = middle + h / 2;
        var geo = new StreamGeometry();
        using (var c = geo.Open())
        {
            if (down) { c.BeginFigure(new Point(x, top), true, true); c.LineTo(new Point(x + w, top), true, false); c.LineTo(new Point(x + w / 2, bottom), true, false); }
            else { c.BeginFigure(new Point(x, bottom), true, true); c.LineTo(new Point(x + w, bottom), true, false); c.LineTo(new Point(x + w / 2, top), true, false); }
        }
        geo.Freeze();
        g.DrawGeometry(brush, null, geo);
    }

    /// <summary>A graph's points across <paramref name="box"/> (filled, a line or bars); upside down for the mirrored lower half.</summary>
    private static void Graph(DrawingContext g, TrayLook look, IReadOnlyList<double> points, Rect box, Brush brush, bool flip)
    {
        var known = points.Select((v, i) => (v, i)).Where(p => double.IsFinite(p.v)).ToList();
        if (points.Count == 0 || known.Count == 0) return;
        double X(int i) => box.Left + (points.Count == 1 ? box.Width : box.Width * i / (points.Count - 1));
        double Y(double v) => flip ? box.Top + box.Height * Math.Clamp(v, 0, 1) : box.Bottom - box.Height * Math.Clamp(v, 0, 1);
        double floor = flip ? box.Top : box.Bottom;
        if (look == TrayLook.Bars)
        {
            // About twelve bars, each the highest of its stretch.
            int bars = Math.Min(12, points.Count);
            double w = box.Width / bars;
            for (int b = 0; b < bars; b++)
            {
                int from = b * points.Count / bars, to = Math.Max(from + 1, (b + 1) * points.Count / bars);
                var part = points.Skip(from).Take(to - from).Where(double.IsFinite).ToList();
                if (part.Count == 0) continue;
                double v = part.Max(), h = box.Height * Math.Clamp(v, 0, 1);
                if (h < 0.5) continue;
                g.DrawRectangle(brush, null, new Rect(box.Left + b * w + 0.3, flip ? box.Top : box.Bottom - h, Math.Max(0.6, w - 1), h));
            }
            return;
        }
        var line = new StreamGeometry();
        using (var c = line.Open())
        {
            c.BeginFigure(new Point(X(known[0].i), Y(known[0].v)), false, false);
            foreach (var (v, i) in known.Skip(1)) c.LineTo(new Point(X(i), Y(v)), true, true);
        }
        line.Freeze();
        if (look == TrayLook.Area)
        {
            var area = new StreamGeometry();
            using (var c = area.Open())
            {
                c.BeginFigure(new Point(X(known[0].i), floor), true, true);
                foreach (var (v, i) in known) c.LineTo(new Point(X(i), Y(v)), true, true);
                c.LineTo(new Point(X(known[^1].i), floor), true, true);
            }
            area.Freeze();
            var faint = brush.CloneCurrentValue();
            faint.Opacity = 0.35;
            faint.Freeze();
            g.DrawGeometry(faint, null, area);
        }
        g.DrawGeometry(null, new Pen(brush, 1.3) { LineJoin = PenLineJoin.Round }, line);
    }

    private static void Ring(DrawingContext g, Point centre, double r, double stroke, double fill, Brush track, Brush brush)
    {
        g.DrawEllipse(null, new Pen(track, stroke), centre, r, r);
        if (fill <= 0.005) return;
        if (fill >= 0.995) { g.DrawEllipse(null, new Pen(brush, stroke), centre, r, r); return; }
        Arc(g, centre, r, -90, 360 * fill, new Pen(brush, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    }

    /// <summary>An arc from <paramref name="start"/> degrees (0 at three o'clock, clockwise), <paramref name="sweep"/> long.</summary>
    private static void Arc(DrawingContext g, Point centre, double r, double start, double sweep, Pen pen)
    {
        if (sweep <= 0.01) return;
        Point At(double deg) => new(centre.X + r * Math.Cos(deg * Math.PI / 180), centre.Y + r * Math.Sin(deg * Math.PI / 180));
        var geo = new StreamGeometry();
        using (var c = geo.Open())
        {
            c.BeginFigure(At(start), false, false);
            c.ArcTo(At(start + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, true);
        }
        geo.Freeze();
        g.DrawGeometry(null, pen, geo);
    }

    private static Geometry Slice(Point centre, double r, double fill)
    {
        double sweep = 360 * fill;
        Point At(double deg) => new(centre.X + r * Math.Cos(deg * Math.PI / 180), centre.Y + r * Math.Sin(deg * Math.PI / 180));
        var geo = new StreamGeometry();
        using (var c = geo.Open())
        {
            c.BeginFigure(centre, true, true);
            c.LineTo(At(-90), true, false);
            c.ArcTo(At(-90 + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false);
        }
        geo.Freeze();
        return geo;
    }
}
