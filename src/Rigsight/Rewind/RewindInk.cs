using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Rigsight.Rewind;

internal enum Face { Text, Semi, Bold, Title, Figure, Black }

internal enum Side { Left, Center, Right }

/// <summary>A piece of text as it was drawn, for a test to check nothing is cut off or on top of something else.</summary>
internal sealed record Drawn(string Text, Rect Box);

/// <summary>
/// What a scene draws with: everything is placed on a stage of 1280 by 720, scaled to the window, and
/// <see cref="View"/> is how far the window reaches past it (a background fills that).
/// </summary>
internal sealed class Ink(DrawingContext dc, Rect view, double t, double dpi)
{
    public const double W = 1280, H = 720;
    public DrawingContext Dc => dc;
    public Rect View => view;
    public double T => t;
    public List<Drawn> Words { get; } = [];
    private readonly Stack<(Matrix Place, double Alpha)> _state = new([(Matrix.Identity, 1)]);

    // ── Time ─────────────────────────────────────────────────────────────

    public static double Clamp(double v, double a = 0, double b = 1) => Math.Min(b, Math.Max(a, v));
    public static double Out(double p) => 1 - Math.Pow(1 - Clamp(p), 3);
    public static double InOut(double p) { p = Clamp(p); return p < 0.5 ? 4 * p * p * p : 1 - Math.Pow(2 - 2 * p, 3) / 2; }
    public static double Between(double a, double b, double p) => a + (b - a) * p;
    /// <summary>How far something that starts at <paramref name="start"/> has come in, from 0 to 1.</summary>
    public double At(double start, double length = 600) => Out((t - start) / length);

    // ── Colour ───────────────────────────────────────────────────────────

    private static readonly Dictionary<uint, SolidColorBrush> Brushes = [];
    public static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    public static Color Fade(Color c, double a) => Color.FromArgb((byte)Math.Round(Clamp(a) * c.A), c.R, c.G, c.B);
    public static Color Mix(Color a, Color b, double p)
    {
        p = Clamp(p);
        byte M(byte x, byte y) => (byte)Math.Round(Between(x, y, p));
        return Color.FromArgb(M(a.A, b.A), M(a.R, b.R), M(a.G, b.G), M(a.B, b.B));
    }

    public static SolidColorBrush Brush(Color c)
    {
        uint key = (uint)(c.A << 24 | c.R << 16 | c.G << 8 | c.B);
        if (Brushes.TryGetValue(key, out var b)) return b;
        if (Brushes.Count > 3000) Brushes.Clear();
        b = new SolidColorBrush(c);
        b.Freeze();
        return Brushes[key] = b;
    }

    public static Pen Line(Color c, double width, params double[] dashes)
    {
        var p = new Pen(Brush(c), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (dashes.Length > 0) { p.DashStyle = new DashStyle(dashes, 0); p.DashCap = PenLineCap.Flat; }
        p.Freeze();
        return p;
    }

    /// <summary>A gradient over the stage, from one point to another.</summary>
    public static LinearGradientBrush Linear(Point a, Point b, params (double At, Color C)[] stops)
    {
        var g = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = a, EndPoint = b };
        foreach (var (at, c) in stops) g.GradientStops.Add(new GradientStop(c, at));
        g.Freeze();
        return g;
    }

    public static RadialGradientBrush Radial(Point at, double rx, double ry, params (double At, Color C)[] stops)
    {
        var g = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, Center = at, GradientOrigin = at, RadiusX = rx, RadiusY = ry };
        foreach (var (o, c) in stops) g.GradientStops.Add(new GradientStop(c, o));
        g.Freeze();
        return g;
    }

    /// <summary>A soft light: full at its middle, gone at its edge.</summary>
    public void Glow(double x, double y, double r, double tall, Color c)
    {
        if (c.A == 0) return;
        dc.DrawRectangle(Radial(new Point(x, y), r, r * tall, (0, c), (0.45, Fade(c, 0.5)), (1, Fade(c, 0))), null, new Rect(x - r, y - r * tall, r * 2, r * tall * 2));
    }

    // ── Shapes ───────────────────────────────────────────────────────────

    public void Fill(Brush b) => dc.DrawRectangle(b, null, view);
    public void Box(Color c, double x, double y, double w, double h) { if (w > 0 && h > 0) dc.DrawRectangle(Brush(c), null, new Rect(x, y, w, h)); }
    public void Round(Brush? b, Pen? p, double x, double y, double w, double h, double r) { if (w > 0 && h > 0) dc.DrawRoundedRectangle(b, p, new Rect(x, y, w, h), Math.Min(r, w / 2), Math.Min(r, h / 2)); }
    public void Round(Color c, double x, double y, double w, double h, double r) => Round(Brush(c), null, x, y, w, h, r);
    public void Dot(Color c, double x, double y, double r) => dc.DrawEllipse(Brush(c), null, new Point(x, y), r, r);

    /// <summary>A soft shadow under a box, as a few boxes each a little wider and fainter.</summary>
    public void Shadow(Rect r, double radius, double blur, double depth, double strength)
    {
        const int steps = 7;
        for (int i = steps; i > 0; i--)
        {
            double grow = blur * i / steps;
            dc.DrawRoundedRectangle(Brush(Color.FromArgb((byte)(255 * strength / steps), 0, 0, 0)), null,
                new Rect(r.X - grow, r.Y - grow + depth, r.Width + 2 * grow, r.Height + 2 * grow), radius + grow, radius + grow);
        }
    }

    public static Geometry Shape(Action<StreamGeometryContext> draw)
    {
        var g = new StreamGeometry();
        using (var c = g.Open()) draw(c);
        g.Freeze();
        return g;
    }

    /// <summary>A picture filling a box, cut at its edges, its middle at <paramref name="fx"/>, <paramref name="fy"/> of the picture.</summary>
    public void Picture(ImageSource image, Rect to, double radius = 0, double fx = 0.5, double fy = 0.5, double zoom = 1)
    {
        double s = Math.Max(to.Width / image.Width, to.Height / image.Height) * zoom, w = image.Width * s, h = image.Height * s;
        var whole = new Rect(to.X - (w - to.Width) * fx, to.Y - (h - to.Height) * fy, w, h);
        dc.PushClip(radius > 0 ? new RectangleGeometry(to, radius, radius) : new RectangleGeometry(to));
        dc.DrawImage(image, whole);
        dc.Pop();
    }

    public void Icon(ImageSource image, double x, double y, double size) => dc.DrawImage(image, new Rect(x, y, size, size));

    // ── Layers ───────────────────────────────────────────────────────────

    public void With(double alpha, Action draw) => With(alpha, Matrix.Identity, draw);

    public void With(double alpha, Matrix place, Action draw)
    {
        if (alpha <= 0.002) return;
        bool see = alpha < 0.999, move = !place.IsIdentity;
        var (m, a) = _state.Peek();
        _state.Push((place * m, a * Math.Min(1, alpha)));
        if (see) dc.PushOpacity(alpha);
        if (move) dc.PushTransform(new MatrixTransform(place));
        draw();
        if (move) dc.Pop();
        if (see) dc.Pop();
        _state.Pop();
    }

    public void Clip(Geometry g, Action draw)
    {
        dc.PushClip(g);
        draw();
        dc.Pop();
    }

    /// <summary>Words coming in: they rise a little as they appear.</summary>
    public void In(double start, Action draw)
    {
        double p = At(start);
        With(p, new Matrix(1, 0, 0, 1, 0, (1 - p) * 14), draw);
    }

    // ── Text ─────────────────────────────────────────────────────────────

    private static readonly Dictionary<(string, Face, double, uint, double, int, double), FormattedText> Texts = [];
    private static readonly FontFamily Small = new("Segoe UI Variable Text, Segoe UI"), Large = new("Segoe UI Variable Display, Segoe UI"), Figures = new("Bahnschrift, Segoe UI"), Heavy = new("Segoe UI Black, Segoe UI");
    private static readonly Dictionary<Face, Typeface> Faces = new()
    {
        [Face.Text] = new(Small, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        [Face.Semi] = new(Small, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
        [Face.Bold] = new(Small, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
        [Face.Title] = new(Large, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
        [Face.Figure] = new(Figures, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
        [Face.Black] = new(Heavy, FontStyles.Normal, FontWeights.Black, FontStretches.Normal),
    };

    public static FormattedText Set(string s, Face face, double size, Color c, double width = 0, int lines = 1, double dpi = 1)
    {
        uint color = (uint)(c.A << 24 | c.R << 16 | c.G << 8 | c.B);
        var key = (s, face, size, color, width, lines, dpi);
        if (Texts.TryGetValue(key, out var text)) return text;
        if (Texts.Count > 800) Texts.Clear();
        text = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Faces[face], size, Brush(c), dpi) { Trimming = TextTrimming.CharacterEllipsis };
        if (width > 0) { text.MaxTextWidth = width; text.MaxLineCount = lines; if (lines > 1) text.LineHeight = size * 1.35; }
        return Texts[key] = text;
    }

    public static readonly Color White = Colors.White, Soft = C("#D3D8EE"), Quiet = C("#A5ADCF");

    /// <summary>One line of text standing on <paramref name="y"/>. With a <paramref name="room"/>, a longer one is set smaller, then shortened.</summary>
    public Rect Text(string s, double x, double y, Face face, double size, Color? color = null, Side side = Side.Left, double room = 0)
    {
        if (s.Length == 0) return Rect.Empty;
        var c = color ?? White;
        var text = Set(s, face, size, c, dpi: dpi);
        if (room > 0 && text.WidthIncludingTrailingWhitespace > room)
        {
            double smaller = Math.Max(size * (size > 30 ? 0.6 : 0.8), Math.Floor(size * room / text.WidthIncludingTrailingWhitespace * 2) / 2);
            text = Set(s, face, smaller, c, dpi: dpi);
            if (text.WidthIncludingTrailingWhitespace > room) text = Set(s, face, smaller, c, room, dpi: dpi);
        }
        double w = text.WidthIncludingTrailingWhitespace, left = side switch { Side.Center => x - w / 2, Side.Right => x - w, _ => x };
        dc.DrawText(text, new Point(left, y - text.Baseline));
        return Note(s, new Rect(left, y - text.Baseline + text.Height * 0.16, w, text.Height * 0.7));
    }

    /// <summary>Text from its top, on as many lines as it needs; returns where it ends.</summary>
    public double Lines(string s, double x, double top, double size, double width, Color? color = null, Face face = Face.Text, int most = 3, Side side = Side.Left)
    {
        if (s.Length == 0) return top;
        var text = Set(s, face, size, color ?? Soft, width, most, dpi);
        text.TextAlignment = side == Side.Center ? TextAlignment.Center : TextAlignment.Left;
        dc.DrawText(text, new Point(x, top));
        double left = side == Side.Center ? x + (width - text.Width) / 2 : x;
        Note(s, new Rect(left, top + 2, text.Width, text.Height - 4));
        return top + text.Height;
    }

    /// <summary>A big figure with its unit beside it, both on one line.</summary>
    public Rect Big(string figure, string unit, double x, double y, double size = 92, double unitSize = 30, Color? color = null)
    {
        var box = Text(figure, x, y, Face.Figure, size, color);
        if (unit.Length == 0) return box;
        return Rect.Union(box, Text(unit, box.Right + unitSize * 0.3, y, Face.Figure, unitSize, color));
    }

    private Rect Note(string s, Rect box)
    {
        var (m, a) = _state.Peek();
        if (a > 0.5) Words.Add(new Drawn(s, Rect.Transform(box, m)));
        return box;
    }
}
