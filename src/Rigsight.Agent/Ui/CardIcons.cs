using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace Rigsight.Agent.Ui;

/// <summary>What a notification card without an app's icon shows: RigSight's own icons (1.24).</summary>
internal enum CardIcon
{
    /// <summary>RigSight's logo: its own update, its agent, the preview card.</summary>
    Logo,
    Thermometer, Window, PcOff, PcError, Chip, ChipSlowed, Warning, Fan, Battery, Drive, DriveWarning, RouterOff, RouterOk,
    Memory, Power, Calendar, Controller, Gauge, Rewind, Timer, Arrows, Flag,
}

/// <summary>
/// RigSight's own icons for the cards (1.24, mock-up UxfaZbsBHHZWGfC8imKkz3, A): white on a solid tile of the same shape as
/// an app's icon, drawn on a 24-unit grid. A battery and a drive show their real level.
/// </summary>
internal static class CardIcons
{
    /// <summary>The line's width, and how solid the fill inside the main shape is, on the 24-unit grid.</summary>
    private const float Line = 1.7f;
    private const int Soft = 61;

    /// <summary>One stroke of an icon: an SVG path. Soft: filled lightly too. Solid: filled, with no line.</summary>
    private sealed record Part(string D, bool Soft = false, bool Solid = false, float Width = Line);

    private const string Pins = "M9 2.6v2.9M15 2.6v2.9M9 18.5v2.9M15 18.5v2.9M2.6 9h2.9M2.6 15h2.9M18.5 9h2.9M18.5 15h2.9";
    private const string Slab = "M5.4 5.2h13.2l2.9 8.4v3.6a2.1 2.1 0 0 1-2.1 2.1H4.6a2.1 2.1 0 0 1-2.1-2.1v-3.6z";
    private const string Blade = "M12 11.2c-1.6-1.2-2.2-5 .4-6.4 2.4-1.2 4.4 1 3.4 3-.7 1.4-2.2 2.4-3.8 3.4z";

    private static Part[] Parts(CardIcon icon, double? level) => icon switch
    {
        CardIcon.Thermometer =>
        [
            new("M14.6 13.4V5.1a2.6 2.6 0 0 0-5.2 0v8.3a4.6 4.6 0 1 0 5.2 0z", Soft: true), new(Circle(12, 17.1f, 1.9f), Solid: true), new("M12 16V8.4"),
        ],
        CardIcon.Window => [new(Rect(2.6f, 4, 18.8f, 16, 2.4f), Soft: true), new("M2.8 8.6h18.4M9.8 12.2l4.4 4.4M14.2 12.2l-4.4 4.4")],
        CardIcon.PcOff => [new(Rect(2.5f, 3.5f, 19, 13, 2.4f), Soft: true), new("M12 17v3.5M8 20.8h8"), new("M12 6.2v3.3M9.7 7.6a3.4 3.4 0 1 0 4.6 0")],
        CardIcon.PcError => [new(Rect(2.5f, 3.5f, 19, 13, 2.4f), Soft: true), new("M12 17v3.5M8 20.8h8M8.6 8.2v.1M15.4 8.2v.1M8.6 13c1.8-1.9 5-1.9 6.8 0")],
        CardIcon.Chip => [new(Rect(5.5f, 5.5f, 13, 13, 2.2f), Soft: true), new(Pins), new("M14.9 11.2a3.1 3.1 0 1 0 .1 1.6M15.1 8.9v2.4h-2.4")],
        CardIcon.ChipSlowed => [new(Rect(5.5f, 5.5f, 13, 13, 2.2f), Soft: true), new(Pins), new("M12 8.8v6.2M9.5 12.6 12 15.1l2.5-2.5")],
        CardIcon.Warning => [new("M10.3 4.2 2.9 17a2 2 0 0 0 1.7 3h14.8a2 2 0 0 0 1.7-3L13.7 4.2a2 2 0 0 0-3.4 0z", Soft: true), new("M12 9.2v4.2M12 16.5v.1")],
        CardIcon.Fan =>
        [
            new(Circle(12, 12, 9.4f), Soft: true), new(Blade, Solid: true), new(Blade + "~120", Solid: true), new(Blade + "~240", Solid: true),
            new(Circle(12, 12, 1.7f), Solid: true),
        ],
        CardIcon.Battery =>
        [
            new(Rect(2.2f, 6.4f, 17.4f, 11.2f, 2.8f)), new("M22 10.6v2.8"),
            // Its real level; a device that only says "low" gets no made-up one.
            level is double b ? new(Rect(4.5f, 8.7f, (float)Math.Max(1.6, 12.8 * Math.Clamp(b, 0, 1)), 6.6f, .9f), Solid: true) : new("M10.9 9.4v3M10.9 14.6v.1"),
        ],
        CardIcon.Drive =>
        [
            new(Slab, Soft: true), new("M2.7 13.6h18.6"),
            level is double d ? new(FormattableString.Invariant($"M6 16.5h{Math.Max(.1, 12 * Math.Clamp(d, 0, 1)):0.##}"), Width: 1.9f) : new("M17.6 16.5v.1"),
        ],
        CardIcon.DriveWarning => [new(Slab, Soft: true), new("M2.7 13.6h18.6M17.6 16.5v.1M12 7.2v2M12 11.2v.1")],
        CardIcon.RouterOff => [new(Rect(2.6f, 14.2f, 18.8f, 6.6f, 2.2f), Soft: true), new("M6.6 17.5v.1M10 17.5v.1M16.4 17.5h1.4M6 14v-3.4M18 14v-3.4M9.4 3.4l5.2 5.2M14.6 3.4 9.4 8.6")],
        CardIcon.RouterOk => [new(Rect(2.6f, 14.2f, 18.8f, 6.6f, 2.2f), Soft: true), new("M6.6 17.5v.1M10 17.5v.1M16.4 17.5h1.4M6 14v-3.4M18 14v-3.4M8.8 6.2l2.4 2.4 4.2-4.6")],
        CardIcon.Memory => [new("M2.6 6.8h18.8v4a1.4 1.4 0 0 0 0 2.8v3.6H2.6v-3.6a1.4 1.4 0 0 0 0-2.8z", Soft: true), new("M7.4 9.6v3.6M12 9.6v3.6M16.6 9.6v3.6M6.4 17.4v2.4M10.1 17.4v2.4M13.9 17.4v2.4M17.6 17.4v2.4")],
        CardIcon.Power => [new("M12 3v8.6"), new("M7.1 6.3a8.2 8.2 0 1 0 9.8 0")],
        CardIcon.Calendar => [new(Rect(3, 4.5f, 18, 16.5f, 2.6f), Soft: true), new("M8 2.6v3.6M16 2.6v3.6M8 17v-3M12 17v-6M16 17v-4.4")],
        CardIcon.Controller => [new("M7.6 6.4h8.8a4.6 4.6 0 0 1 4.5 3.7l1 5.2a2.7 2.7 0 0 1-4.8 2.1l-1.7-2.2H8.6l-1.7 2.2a2.7 2.7 0 0 1-4.8-2.1l1-5.2a4.6 4.6 0 0 1 4.5-3.7z", Soft: true), new("M8.4 9.2v3.6M6.6 11h3.6M15.4 12.4v.1M17.4 9.8v.1")],
        CardIcon.Gauge => [new("M4.2 18.4a9.2 9.2 0 1 1 15.6 0z", Soft: true), new("M12 14.2 8 9.6")],
        CardIcon.Rewind => [new("M11.4 5.6 3.4 12l8 6.4z", Soft: true), new("M20.4 5.6 12.4 12l8 6.4z", Soft: true)],
        CardIcon.Timer => [new(Circle(12, 13.4f, 7.9f), Soft: true), new("M12 9.2v4.4M9.6 2.6h4.8")],
        CardIcon.Arrows => [new("M4 8.4h15.4M15.6 4.6l3.8 3.8-3.8 3.8M20 15.6H4.6M8.4 11.8l-3.8 3.8 3.8 3.8")],
        CardIcon.Flag => [new("M5.4 21.2V3.4"), new("M5.4 4.2h12.2l-2.6 4.4 2.6 4.4H5.4z", Soft: true)],
        _ => [],
    };

    /// <summary>The icons drawn so far, read from their paths once (not those showing a level, which is each one's own).</summary>
    private static readonly Dictionary<CardIcon, (Part Part, GraphicsPath Path)[]> Kept = [];

    /// <summary>
    /// How far what's drawn lies from the middle of its 24 units: taken off, so every icon sits in the middle of its tile
    /// (the memory stick was a pixel and a half low). A battery's or drive's level doesn't move it.
    /// </summary>
    private static readonly Dictionary<CardIcon, PointF> Off = [];

    private static PointF OffMiddle(CardIcon icon)
    {
        if (Off.TryGetValue(icon, out var known)) return known;
        var all = RectangleF.Empty;
        foreach (var part in Parts(icon, null))
        {
            using var path = Path(part.D);
            path.Flatten(null, 0.05f);
            var box = path.GetBounds();
            if (!part.Solid) box.Inflate(part.Width / 2, part.Width / 2);
            all = all.IsEmpty ? box : RectangleF.Union(all, box);
        }
        return Off[icon] = new PointF(all.X + all.Width / 2 - 12, all.Y + all.Height / 2 - 12);
    }

    /// <summary>Draws <paramref name="icon"/> in white into <paramref name="r"/>.</summary>
    /// <param name="level">How full a battery or a drive is, 0 to 1; null: not known.</param>
    public static void Draw(Graphics g, CardIcon icon, RectangleF r, double? level = null)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TranslateTransform(r.X, r.Y);
        g.ScaleTransform(r.Width / 24, r.Height / 24);
        using var solid = new SolidBrush(Color.White);
        using var soft = new SolidBrush(Color.FromArgb(Soft, 255, 255, 255));
        using var pen = new Pen(Color.White, Line) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        // A path isn't safe for two threads at once, and the kept ones are shared.
        lock (Kept)
        {
            var off = OffMiddle(icon);
            g.TranslateTransform(-off.X, -off.Y);
            bool keep = level is null || icon is not (CardIcon.Battery or CardIcon.Drive);
            if (!keep || !Kept.TryGetValue(icon, out var drawn))
            {
                drawn = [.. Parts(icon, level).Select(p => (p, Path(p.D)))];
                if (keep) Kept[icon] = drawn;
            }
            foreach (var (part, path) in drawn)
            {
                if (part.Solid || part.Soft) g.FillPath(part.Solid ? solid : soft, path);
                if (!part.Solid)
                {
                    pen.Width = part.Width;
                    g.DrawPath(pen, path);
                }
                if (!keep) path.Dispose();
            }
        }
        g.Restore(state);
    }

    private static string Circle(float cx, float cy, float r) =>
        FormattableString.Invariant($"M{cx - r} {cy}a{r} {r} 0 1 1 {2 * r} 0a{r} {r} 0 1 1 {-2 * r} 0z");

    private static string Rect(float x, float y, float w, float h, float r)
    {
        r = Math.Min(r, Math.Min(w, h) / 2);
        return FormattableString.Invariant($"M{x + r} {y}h{w - 2 * r}a{r} {r} 0 0 1 {r} {r}v{h - 2 * r}a{r} {r} 0 0 1 {-r} {r}h{-(w - 2 * r)}a{r} {r} 0 0 1 {-r} {-r}v{-(h - 2 * r)}a{r} {r} 0 0 1 {r} {-r}z");
    }

    /// <summary>An SVG path (M, L, H, V, C, A and Z, in either case) as GDI+ draws it; "~120" at the end turns it about the middle.</summary>
    internal static GraphicsPath Path(string d)
    {
        int turn = d.IndexOf('~');
        var path = new GraphicsPath(FillMode.Winding);
        Read(path, turn < 0 ? d : d[..turn]);
        if (turn >= 0)
        {
            using var m = new Matrix();
            m.RotateAt(float.Parse(d.AsSpan(turn + 1), CultureInfo.InvariantCulture), new PointF(12, 12));
            path.Transform(m);
        }
        return path;
    }

    private static void Read(GraphicsPath path, string d)
    {
        int i = 0;
        char cmd = ' ';
        PointF at = default, start = default;
        while (true)
        {
            while (i < d.Length && (d[i] is ' ' or ',')) i++;
            if (i >= d.Length) return;
            if (char.IsLetter(d[i])) cmd = d[i++];
            bool rel = char.IsLower(cmd);
            PointF Pt() { float x = Num(), y = Num(); return rel ? new(at.X + x, at.Y + y) : new(x, y); }
            PointF to;
            switch (char.ToUpperInvariant(cmd))
            {
                case 'M':
                    at = start = Pt();
                    path.StartFigure();
                    cmd = rel ? 'l' : 'L'; // more points after a move are lines
                    continue;
                case 'L': to = Pt(); path.AddLine(at, to); break;
                case 'H': { float x = Num(); to = new(rel ? at.X + x : x, at.Y); path.AddLine(at, to); break; }
                case 'V': { float y = Num(); to = new(at.X, rel ? at.Y + y : y); path.AddLine(at, to); break; }
                case 'C': { var a = Pt(); var b = Pt(); to = Pt(); path.AddBezier(at, a, b, to); break; }
                case 'A':
                {
                    float rx = Num(), ry = Num(); Num();
                    bool large = Num() != 0, sweep = Num() != 0;
                    to = Pt();
                    Arc(path, at, to, rx, ry, large, sweep);
                    break;
                }
                case 'Z': path.CloseFigure(); at = start; continue;
                default: throw new FormatException($"'{cmd}' in an icon's path");
            }
            at = to;
        }

        float Num()
        {
            while (d[i] is ' ' or ',') i++;
            int from = i;
            if (d[i] is '-' or '+') i++;
            bool dot = false;
            while (i < d.Length && (char.IsDigit(d[i]) || (d[i] == '.' && !dot))) { dot |= d[i] == '.'; i++; }
            return float.Parse(d.AsSpan(from, i - from), NumberStyles.Float, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>An SVG arc (unturned) by its ends, as the part of an ellipse GDI+ wants.</summary>
    private static void Arc(GraphicsPath path, PointF from, PointF to, double rx, double ry, bool large, bool sweep)
    {
        double hx = (from.X - to.X) / 2, hy = (from.Y - to.Y) / 2;
        double fit = hx * hx / (rx * rx) + hy * hy / (ry * ry);
        if (fit > 1) { rx *= Math.Sqrt(fit); ry *= Math.Sqrt(fit); }
        double under = rx * rx * hy * hy + ry * ry * hx * hx;
        double k = under == 0 ? 0 : Math.Sqrt(Math.Max(0, (rx * rx * ry * ry - under) / under)) * (large == sweep ? -1 : 1);
        double cx = k * rx * hy / ry + (from.X + to.X) / 2, cy = -k * ry * hx / rx + (from.Y + to.Y) / 2;
        double a = Math.Atan2((from.Y - cy) / ry, (from.X - cx) / rx), b = Math.Atan2((to.Y - cy) / ry, (to.X - cx) / rx);
        double turn = b - a;
        if (sweep && turn <= 0) turn += 2 * Math.PI;
        if (!sweep && turn >= 0) turn -= 2 * Math.PI;
        path.AddArc((float)(cx - rx), (float)(cy - ry), (float)(2 * rx), (float)(2 * ry), (float)(a * 180 / Math.PI), (float)(turn * 180 / Math.PI));
    }
}
