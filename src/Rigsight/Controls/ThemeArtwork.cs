using System.Windows;
using System.Windows.Media;
using Rigsight.Core.Settings;
using Rigsight.Services;

namespace Rigsight.Controls;

/// <summary>What an illustrated theme draws (1.32.0): the corner, the bottom strip and the small friend, each made once and frozen.</summary>
/// <param name="Behind">Every colour the two pieces behind the page are drawn in, each as it looks on the page (what a text could pass over).</param>
public sealed record ThemeArtwork(Drawing Corner, Drawing Bottom, double BottomHeight, Drawing Sticker, IReadOnlyList<Color> Behind)
{
    public const double CornerSize = 460, StickerSize = 120;
    /// <summary>The strip's width: past the widest screens people have.</summary>
    private const double Wide = 5200;

    private static readonly Dictionary<string, ThemeArtwork> Made = [];

    /// <summary>The art of a theme by its key; null for a theme without any.</summary>
    public static ThemeArtwork? Of(string key)
    {
        if (ThemeCatalog.Find(key) is not { Group: ThemeCatalog.Group.Illustrated } theme) return null;
        lock (Made)
        {
            if (Made.TryGetValue(key, out var made)) return made;
            var palette = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Rigsight;component/Themes/{theme.File}.xaml") };
            Color[] Of(string[] names) => [.. names.Select(n => (Color)palette[n + "Color"])];
            return Made[key] = new Painter((Color)palette["BgColor"], Of(OnPage), Of(PartIcons)).Paint(key);
        }
    }

    /// <summary>
    /// The colours a text is drawn in straight on the page, with no card under it, so the art can be behind it: the three
    /// greys, and the four of a temperature (Home's readings, Timeline's events). Each reads at 4.5:1 over every piece of art.
    /// </summary>
    public static readonly string[] OnPage = ["Text", "Muted", "Faint", "Cool", "Good", "Warm", "Hot"];

    /// <summary>The part icons on Home, each on a square of its own colour at <see cref="IconTint"/>, read at 3:1 over the art.</summary>
    public static readonly string[] PartIcons = ["Cpu", "Gpu", "Purple"];

    public const double IconTint = 0.16;

    /// <summary>Draws one theme's art. Every colour behind the page goes through <see cref="On"/>, which mixes it into the page's.</summary>
    private sealed class Painter(Color bg, Color[] text, Color[] icons)
    {
        private readonly List<Color> _behind = [];
        private readonly Random _random = new(7);

        public ThemeArtwork Paint(string key)
        {
            DrawingGroup corner = new(), bottom = new(), sticker = new();
            double height;
            using (var c = corner.Open())
            using (var b = bottom.Open())
            using (var s = sticker.Open())
                height = key switch
                {
                    "blossom" => Blossom(c, b, s),
                    "neonnight" => NeonNight(c, b, s),
                    "manga" => Manga(c, b, s),
                    "lofidusk" => LofiDusk(c, b, s),
                    "mecha" => Mecha(c, b, s),
                    "starlight" => Starlight(c, b, s),
                    _ => PixelArcade(c, b, s),
                };
            corner.Freeze();
            bottom.Freeze();
            sticker.Freeze();
            return new(corner, bottom, height, sticker, _behind);
        }

        // ── The themes ──

        private double Blossom(DrawingContext c, DrawingContext b, DrawingContext s)
        {
            var branch = Line(On("#8A5A6A", 0.42), 5);
            foreach (var d in new[] { "M460,4 C390,18 330,48 270,68 S150,108 90,138", "M330,48 C310,78 300,108 260,138", "M230,84 C220,58 200,38 180,28", "M390,22 C380,48 390,78 410,98" })
                c.DrawGeometry(null, branch, G(d));
            Brush petal = On("#F48FB1", 0.50), heart = On("#C93A70", 0.55);
            foreach (var (x, y, r) in new (double, double, double)[] { (180, 68, 9), (245, 106, 8), (292, 58, 10), (360, 130, 8), (122, 126, 7), (330, 86, 7), (410, 98, 9), (210, 28, 7) })
            {
                for (int k = 0; k < 5; k++)
                {
                    double a = k * 72 * Math.PI / 180;
                    Tilted(c, petal, new Point(x + Math.Cos(a) * r, y + Math.Sin(a) * r), r * 0.95, r * 0.75, k * 72);
                }
                c.DrawEllipse(heart, null, new Point(x, y), r * 0.42, r * 0.42);
            }
            // A few petals on their way down, nowhere near the page's title.
            foreach (var (x, y, turn) in new (double, double, double)[] { (438, 210, 30), (386, 262, 70), (446, 330, 10), (418, 420, 50) })
            {
                c.PushTransform(new RotateTransform(turn, x, y));
                c.DrawGeometry(On("#F48FB1", 0.42), null, G($"M{x},{y} c6,-8 14,-6 14,2 c-2,8 -10,8 -14,-2 Z"));
                c.Pop();
            }
            b.DrawGeometry(On("#F3A9C2", 0.30), null, Waves(110, 62, 26, 640));
            b.DrawGeometry(On("#EE93B2", 0.34), null, Waves(110, 88, 14, 470));

            s.DrawGeometry(Solid("#FFFFFF"), Line(Solid("#D98AA6"), 3), G("M60,32 c26,0 42,18 42,42 c0,22 -18,32 -42,32 s-42,-10 -42,-32 c0,-24 16,-42 42,-42 Z"));
            Tilted(s, Solid("#F7A1BE"), new Point(54, 28), 10, 6.5, -30);
            Tilted(s, Solid("#F07FA6"), new Point(68, 27), 10, 6.5, 30);
            Face(s, Solid("#3B2230"), 46, 74, 70, 5);
            Cheeks(s, Solid("#F7A1BE"), 37, 83, 81);
            return 110;
        }

        private double NeonNight(DrawingContext c, DrawingContext b, DrawingContext s)
        {
            c.DrawEllipse(null, Line(On("#FF4FB0", 0.10), 9), new Point(330, 150), 78, 78);
            c.DrawEllipse(null, Line(On("#FF4FB0", 0.30), 2), new Point(330, 150), 78, 78);
            Stars(c, 18, 440, 230, On("#C9C2FF", 0.40));
            const double h = 210;
            Brush back = On("#5A3FA0", 0.20), front = On("#000000", 0.45), line = On("#FF4FB0", 0.32);
            for (double x = 0; x < Wide;)
            {
                double w = 44 + R(70), top = 70 + R(110);
                b.DrawRectangle(back, null, new Rect(x, h - top, w, top));
                x += w + R(6);
            }
            b.DrawRectangle(line, null, new Rect(0, h - 74, Wide, 2));
            Brush[] lit = [On("#2FE6C8", 0.34), On("#FF4FB0", 0.36), On("#FFD36B", 0.36), On("#7AA8FF", 0.34)];
            for (double x = -10; x < Wide;)
            {
                double w = 54 + R(90), top = 34 + R(100);
                b.DrawRectangle(front, null, new Rect(x, h - top, w, top));
                for (double wy = h - top + 12; wy < h - 8; wy += 15)
                    for (double wx = x + 9; wx < x + w - 12; wx += 12)
                        if (_random.NextDouble() < 0.16) b.DrawRectangle(lit[_random.Next(lit.Length)], null, new Rect(Math.Round(wx), Math.Round(wy), 4, 6));
                x += w + 3 + R(12);
            }
            var pink = Line(Solid("#FF4FB0"), 3.2);
            s.DrawGeometry(Solid("#2A2250"), pink, G("M28,52 L30,18 L52,38 Z M92,52 L90,18 L68,38 Z"));
            s.DrawGeometry(Solid("#2A2250"), pink, G("M60,34 c26,0 40,18 40,40 c0,22 -16,32 -40,32 s-40,-10 -40,-32 c0,-22 14,-40 40,-40 Z"));
            s.DrawRoundedRectangle(Solid("#2FE6C8"), null, new Rect(32, 59, 56, 19), 9.5, 9.5);
            s.DrawGeometry(null, Line(Solid("#0B0A1A"), 3), G("M44,72 l5,-6 l5,6 M66,72 l5,-6 l5,6"));
            s.DrawGeometry(null, Line(Solid("#FF9AD5"), 2.6), G("M54,90 q6,4 12,0"));
            return h;
        }

        private double Manga(DrawingContext c, DrawingContext b, DrawingContext s)
        {
            // Speed lines from past the corner, only near it: each starts at its own distance and thins to a point.
            var ink = On("#111111", 0.15);
            for (double a = 96; a < 178; a += 3.2)
            {
                double from = 150 + R(60), to = 300 + R(130), half = 0.35 + R(0.45);
                Point P(double d, double deg) => new(470 + Math.Cos(deg * Math.PI / 180) * d, -10 + Math.Sin(deg * Math.PI / 180) * d);
                var g = new StreamGeometry();
                using (var x = g.Open())
                {
                    x.BeginFigure(P(to, a), true, true);
                    x.LineTo(P(from, a - half), false, false);
                    x.LineTo(P(from, a + half), false, false);
                }
                g.Freeze();
                c.DrawGeometry(ink, null, g);
            }
            // Screentone: rows of dots that grow toward the bottom edge.
            const double h = 132, step = 11;
            var dot = On("#111111", 0.17);
            int rows = (int)(h / step);
            for (int i = 0; i < rows; i++)
            {
                double r = 0.5 + 3.1 * i / rows;
                b.DrawRectangle(Tile(new GeometryDrawing(dot, null, new EllipseGeometry(new Point(step / 2, step / 2), r, r)), new Rect(i % 2 * step / 2, i * step, step, step), new Rect(0, 0, step, step)),
                    null, new Rect(0, i * step, Wide, step));
            }
            var black = Line(Solid("#201E1D"), 4);
            s.DrawGeometry(null, black, G("M30,30 L22,14 M44,22 L41,6 M18,44 L4,38"));
            s.DrawGeometry(Solid("#FFFFFF"), black, G("M60,36 c24,0 38,16 38,38 c0,20 -16,30 -38,30 s-38,-10 -38,-30 c0,-22 14,-38 38,-38 Z"));
            foreach (double x in new[] { 47.0, 73 })
            {
                s.DrawEllipse(Solid("#201E1D"), null, new Point(x, 70), 7, 9.5);
                s.DrawEllipse(Solid("#FFFFFF"), null, new Point(x + 2.5, 66), 2.8, 2.8);
            }
            s.DrawGeometry(null, Line(Solid("#201E1D"), 3), G("M54,88 q6,5 12,0"));
            s.DrawGeometry(null, Line(Solid("#C8202E"), 6), G("M106,20 L101,40 M98.5,51 L98.4,51.5"));
            return h;
        }

        private double LofiDusk(DrawingContext c, DrawingContext b, DrawingContext s)
        {
            Stars(c, 26, 450, 200, On("#FFE9F2", 0.42));
            const double h = 240;
            Color low = Blend("#E68C98", 0.20), middle = Blend("#C46B8C", 0.12);
            _behind.Add(low);
            b.DrawRectangle(Fade((bg, 0), (middle, 0.55), (low, 1)), null, new Rect(0, 0, Wide, h));
            // The last of the sun, cut by a few bars, behind the far hills.
            b.PushClip(new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, Wide, 122)), new RectangleGeometry(new Rect(0, 128, Wide, 12)), new RectangleGeometry(new Rect(0, 148, Wide, 9)) }, FillRule = FillRule.Nonzero });
            b.DrawEllipse(On("#F4B184", 0.36), null, new Point(640, 150), 92, 92);
            b.Pop();
            b.DrawGeometry(On("#3A2350", 0.75), null, Waves(h, 150, 26, 900));
            Brush roof = On("#05030A", 0.55), lamp = On("#FFC98A", 0.46);
            var line = new StreamGeometry();
            var lamps = new List<Rect>();
            using (var g = line.Open())
            {
                g.BeginFigure(new Point(0, h), true, true);
                for (double x = 0; x < Wide;)
                {
                    double w = 62 + R(84), top = 34 + R(40);
                    g.LineTo(new Point(x, h - top), false, false);
                    if (_random.NextDouble() < 0.6) g.LineTo(new Point(x + w / 2, h - top - 22), false, false);
                    g.LineTo(new Point(x + w, h - top), false, false);
                    if (_random.NextDouble() < 0.45) lamps.Add(new Rect(Math.Round(x + 14 + R(w - 36)), Math.Round(h - top + 12 + R(12)), 7, 9));
                    x += w;
                }
                g.LineTo(new Point(Wide, h), false, false);
            }
            line.Freeze();
            b.DrawGeometry(roof, null, line);
            foreach (var r in lamps) b.DrawRectangle(lamp, null, r);
            // One pole with its wires and a cat, every screen's width or so.
            for (double x = 430; x < Wide; x += 1500)
            {
                b.DrawRectangle(roof, null, new Rect(x, 62, 5, h - 62));
                b.DrawRectangle(roof, null, new Rect(x - 17, 74, 39, 4));
                b.DrawGeometry(null, Line(roof, 1.4), G($"M{x - 15},75 q-150,52 -330,30 M{x + 20},75 q170,48 400,22"));
                b.DrawGeometry(roof, null, G($"M{x + 118},{h - 64} c-12,0 -16,-8 -14,-16 c-8,-2 -10,-8 -9,-14 l1,-9 l6,5 l5,0 l6,-5 l1,10 c8,4 14,10 14,20 c6,0 8,-6 6,-13 l3,-1 c4,11 0,19 -9,20 Z"));
            }
            s.DrawGeometry(Solid("#FFD9C6"), Line(Solid("#4A2E6B"), 3), G("M60,36 c25,0 40,17 40,39 c0,21 -16,31 -40,31 s-40,-10 -40,-31 c0,-22 15,-39 40,-39 Z"));
            s.DrawGeometry(null, Line(Solid("#8E6BC2"), 7), G("M22,70 C22,30 98,30 98,70"));
            foreach (double x in new[] { 12.0, 92 }) s.DrawRoundedRectangle(Solid("#C79BFF"), Line(Solid("#4A2E6B"), 3), new Rect(x, 62, 16, 24), 7, 7);
            s.DrawGeometry(null, Line(Solid("#4A2E6B"), 3.2), G("M42,74 q5,4 10,0 M68,74 q5,4 10,0 M56,88 q4,2 8,0"));
            Cheeks(s, Solid("#F7A08A"), 40, 80, 84);
            return h;
        }

        private double Mecha(DrawingContext c, DrawingContext b, DrawingContext s)
        {
            // Armour plates and a little blueprint, in the corner only.
            Brush plate = On("#5D8CA9", 0.07);
            Pen edge = Line(On("#5D8CA9", 0.22), 1.5);
            c.DrawGeometry(plate, edge, G("M70,-4 L464,-4 L464,176 L210,176 Z"));
            c.DrawGeometry(plate, edge, G("M250,-4 L464,-4 L464,96 L330,96 Z"));
            foreach (var (x, y) in new (double, double)[] { (232, 160), (444, 160), (348, 80), (444, 80), (100, 12) }) c.DrawEllipse(On("#5D8CA9", 0.34), null, new Point(x, y), 3, 3);
            var blue = Line(On("#5FD0E8", 0.17), 1.4);
            var dashed = new Pen(blue.Brush, 1.4) { DashStyle = new DashStyle([5, 6], 0) };
            dashed.Freeze();
            c.DrawEllipse(null, dashed, new Point(388, 290), 62, 62);
            c.DrawEllipse(null, blue, new Point(388, 290), 78, 78);
            c.DrawGeometry(null, blue, G("M388,198 v24 M388,358 v24 M296,290 h24 M456,290 h24"));
            const double h = 120;
            b.DrawGeometry(plate, edge, Plates(h));
            // Hazard stripes along the very edge, faint: this orange is the art's, never a reading's.
            b.DrawRectangle(Tile(new GeometryDrawing(On("#FF8C1A", 0.30), null, G("M0,10 L10,0 L20,0 L10,10 Z")), new Rect(0, h - 8, 16, 8), new Rect(0, 0, 20, 10)), null, new Rect(0, h - 8, Wide, 8));

            s.DrawGeometry(null, Line(Solid("#A3B6D4"), 4), G("M60,14 v20"));
            s.DrawEllipse(Solid("#FF8C1A"), null, new Point(60, 11), 6, 6);
            s.DrawGeometry(Solid("#2E4A75"), null, G("M8,58 h10 v20 h-10 Z M102,58 h10 v20 h-10 Z"));
            s.DrawGeometry(Solid("#24405F"), Line(Solid("#FF8C1A"), 4), G("M30,32 h60 l12,12 v44 l-12,12 H30 L18,88 V44 Z"));
            s.DrawRoundedRectangle(Solid("#06101E"), null, new Rect(28, 49, 64, 24), 4, 4);
            foreach (double x in new[] { 37.0, 65 }) s.DrawRoundedRectangle(Solid("#5FD0E8"), null, new Rect(x, 56, 18, 10), 2, 2);
            foreach (double x in new[] { 40.0, 52, 64, 76 }) s.DrawRectangle(Solid("#FF8C1A"), null, new Rect(x, 82, 6, 8));
            return h;
        }

        private double Starlight(DrawingContext c, DrawingContext b, DrawingContext s)
        {
            var beam = Fade((On("#FFD6F0", 0.075).Color, 0), (bg, 1));
            c.DrawGeometry(beam, null, G("M250,-4 L300,-4 L140,470 L-40,470 Z"));
            c.DrawGeometry(beam, null, G("M372,-4 L410,-4 L440,470 L290,470 Z"));
            foreach (var (x, y, r, color, share) in new (double, double, double, string, double)[]
                { (300, 60, 15, "#FFFFFF", 0.46), (410, 120, 11, "#FFE6A8", 0.46), (230, 118, 7, "#FFB3E0", 0.42), (438, 38, 7, "#C7A8FF", 0.50), (352, 196, 8, "#C7A8FF", 0.44), (436, 262, 13, "#FFB3E0", 0.36), (392, 340, 6, "#FFFFFF", 0.36) })
                c.DrawGeometry(On(color, share), null, Spark(x, y, r));
            Stars(c, 20, 450, 300, On("#FFE6F6", 0.38));
            const double h = 190;
            Color glow = Blend("#FF8AD0", 0.17);
            _behind.Add(glow);
            b.DrawRectangle(Fade((bg, 0), (glow, 1)), null, new Rect(0, 0, Wide, h));
            Brush[] dust = [On("#FFE6A8", 0.40), On("#FFFFFF", 0.36), On("#C7A8FF", 0.42)];
            for (double x = 60; x < Wide; x += 90 + R(150)) b.DrawGeometry(dust[_random.Next(3)], null, Spark(x, 40 + R(130), 4 + R(6)));

            s.DrawGeometry(Fade((Hex("#FFE6A8"), 0), (Hex("#FFB3E0"), 1)), Line(Solid("#E65FB0"), 4), G("M60,10 l14,30 l32,4 l-24,22 l7,32 l-29,-16 l-29,16 l7,-32 l-24,-22 l32,-4 Z"));
            Face(s, Solid("#3A1D63"), 50, 70, 58, 4.5);
            Cheeks(s, Solid("#FF8FCB"), 42, 78, 68);
            return h;
        }

        private double PixelArcade(DrawingContext c, DrawingContext b, DrawingContext s)
        {
            const double px = 8;
            // A moon and two clouds of square blocks.
            Blocks(c, On("#E9E2C0", 0.34), 336, 40, px, "..####..", ".######.", "########", "########", "########", "########", ".######.", "..####..");
            Blocks(c, On("#B9AE86", 0.34), 336, 40, px, "........", "..#.....", "......#.", "...##...", "...##...", "......#.", "..#.....", "........");
            Brush cloud = On("#8FA3D0", 0.17);
            Blocks(c, cloud, 170, 88, px, "....####......", "..########.##.", "##############");
            Blocks(c, cloud, 372, 168, px, "...###....", ".########.", "##########");
            foreach (var (x, y) in new (double, double)[] { (120, 40), (232, 32), (296, 152), (440, 96), (448, 264), (264, 208) }) c.DrawRectangle(On("#DCE4FF", 0.42), null, new Rect(x, y, 4, 4));
            const double h = 176;
            Brush far = On("#6C7FB5", 0.15), near = On("#05070D", 0.55), lit = On("#FFD36B", 0.36), lit2 = On("#7FE0C8", 0.30);
            double Snap(double v) => Math.Round(v / px) * px;
            for (double x = 0; x < Wide;)
            {
                double w = Snap(48 + R(80)), top = Snap(64 + R(88));
                b.DrawRectangle(far, null, new Rect(x, h - top, w, top));
                if (w >= 64) b.DrawRectangle(far, null, new Rect(x + px * 2, h - top - px * 2, w - px * 4, px * 2));
                x += w + Snap(R(20));
            }
            for (double x = 0; x < Wide;)
            {
                double w = Snap(56 + R(96)), top = Snap(32 + R(64));
                b.DrawRectangle(near, null, new Rect(x, h - top, w, top));
                for (double wy = h - top + px; wy < h - px; wy += px * 2)
                    for (double wx = x + px; wx < x + w - px; wx += px * 2)
                        if (_random.NextDouble() < 0.18) b.DrawRectangle(_random.NextDouble() < 0.7 ? lit : lit2, null, new Rect(wx, wy, px, px));
                x += w + Snap(8 + R(24));
            }
            // A cat's face of square blocks, ten across.
            const double q = 12;
            Blocks(s, Solid("#B7A0FF"), 0, 6, q, "##......##", "###....###", "##########", "##########", "##########", "##########", "##########", ".########.", "..######..");
            Blocks(s, Solid("#FF9AC9"), 0, 6, q, "..........", ".#......#.", "..........", "..........", "..........", "#...##...#");
            Blocks(s, Solid("#19243A"), 0, 6, q, "..........", "..........", "..........", "..#....#..", "..#....#..", "..........", "...#..#...", "....##....");
            return h;
        }

        // ── Shapes ──

        private double R(double upTo) => _random.NextDouble() * upTo;

        private static Geometry G(FormattableString path) => G(FormattableString.Invariant(path));

        private static Geometry G(string path)
        {
            var g = Geometry.Parse(path);
            g.Freeze();
            return g;
        }

        private static Pen Line(Brush brush, double width)
        {
            var p = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            p.Freeze();
            return p;
        }

        private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        private static SolidColorBrush Solid(string hex)
        {
            var b = new SolidColorBrush(Hex(hex));
            b.Freeze();
            return b;
        }

        private static Brush Fade(params (Color Color, double At)[] stops)
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            foreach (var (color, at) in stops) b.GradientStops.Add(new GradientStop(color, at));
            b.Freeze();
            return b;
        }

        private static Brush Tile(Drawing one, Rect viewport, Rect viewbox)
        {
            var b = new DrawingBrush(one) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, ViewboxUnits = BrushMappingMode.Absolute, Viewport = viewport, Viewbox = viewbox };
            b.Freeze();
            return b;
        }

        /// <summary>The page's colour with <paramref name="share"/> of another in it, or as much as leaves every text and icon on the page readable over it.</summary>
        private Color Blend(string hex, double share)
        {
            var c = Accents.Mix(Hex(hex), bg, share);
            while (share > 0 && !Reads(c)) c = Accents.Mix(Hex(hex), bg, share -= 0.01);
            return c;
        }

        private bool Reads(Color behind) =>
            text.All(t => Accents.Contrast(t, behind) >= 4.5) && icons.All(i => Accents.Contrast(i, Accents.Mix(i, behind, IconTint)) >= 3);

        /// <summary>A solid brush for a piece behind the page, kept among the colours a text could pass over.</summary>
        private SolidColorBrush On(string hex, double share)
        {
            var c = Blend(hex, share);
            if (!_behind.Contains(c)) _behind.Add(c);
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private void Stars(DrawingContext dc, int n, double width, double height, Brush brush)
        {
            for (int i = 0; i < n; i++)
            {
                double r = 0.7 + R(0.9);
                dc.DrawEllipse(brush, null, new Point(CornerSize - R(width), R(height)), r, r);
            }
        }

        private static Geometry Spark(double x, double y, double r)
        {
            double n = r * 0.14;
            return G((FormattableString)$"M{x},{y - r} Q{x + n},{y - n} {x + r},{y} Q{x + n},{y + n} {x},{y + r} Q{x - n},{y + n} {x - r},{y} Q{x - n},{y - n} {x},{y - r} Z");
        }

        private static Geometry Waves(double height, double top, double swing, double length)
        {
            var g = new StreamGeometry();
            using (var x = g.Open())
            {
                x.BeginFigure(new Point(0, height), true, true);
                x.LineTo(new Point(0, top), false, false);
                double at = 0;
                for (; at < Wide; at += length)
                    x.BezierTo(new Point(at + length * 0.25, top - swing), new Point(at + length * 0.75, top + swing), new Point(at + length, top), false, true);
                x.LineTo(new Point(at, height), false, false);
            }
            g.Freeze();
            return g;
        }

        private static Geometry Plates(double height)
        {
            var g = new StreamGeometry();
            using (var x = g.Open())
                for (double at = -60; at < Wide; at += 760)
                {
                    x.BeginFigure(new Point(at, height), true, true);
                    x.PolyLineTo([new Point(at + 90, 34), new Point(at + 420, 34), new Point(at + 470, 66), new Point(at + 700, 66), new Point(at + 740, height)], true, true);
                }
            g.Freeze();
            return g;
        }

        /// <summary>Square blocks from a picture in text, each run of them one rectangle, so no hairline shows between two.</summary>
        private static void Blocks(DrawingContext dc, Brush brush, double x, double y, double size, params string[] rows)
        {
            for (int r = 0; r < rows.Length; r++)
                for (int i = 0; i < rows[r].Length; i++)
                {
                    if (rows[r][i] != '#') continue;
                    int from = i;
                    while (i + 1 < rows[r].Length && rows[r][i + 1] == '#') i++;
                    dc.DrawRectangle(brush, null, new Rect(x + from * size, y + r * size, (i - from + 1) * size, size));
                }
        }

        private static void Tilted(DrawingContext dc, Brush brush, Point at, double rx, double ry, double turn)
        {
            dc.PushTransform(new RotateTransform(turn, at.X, at.Y));
            dc.DrawEllipse(brush, null, at, rx, ry);
            dc.Pop();
        }

        private static void Face(DrawingContext dc, Brush ink, double left, double right, double eyes, double size)
        {
            foreach (double x in new[] { left, right })
            {
                dc.DrawEllipse(ink, null, new Point(x, eyes), size, size);
                dc.DrawEllipse(Brushes.White, null, new Point(x + size * 0.32, eyes - size * 0.32), size * 0.32, size * 0.32);
            }
            double middle = (left + right) / 2;
            dc.DrawGeometry(null, Line(ink, 2.8), G((FormattableString)$"M{middle - 6},{eyes + 9} q6,6 12,0"));
        }

        private static void Cheeks(DrawingContext dc, Brush brush, double left, double right, double y)
        {
            foreach (double x in new[] { left, right }) dc.DrawEllipse(brush, null, new Point(x, y), 6, 3.6);
        }
    }
}
