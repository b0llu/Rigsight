using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rigsight.Core.Games;
using Rigsight.Core.Rewind;
using Rigsight.Services;

namespace Rigsight.Rewind;

/// <summary>
/// The pictures a rewind's scenes use, read away from the window's thread: each game's cover and wide art, each app's
/// icon, and a colour of its own taken from that picture.
/// </summary>
internal sealed class RewindArt
{
    public sealed record Look(ImageSource? Cover, ImageSource? Wide, ImageSource? Icon, Color Color);

    private static readonly Color Gray = Ink.C("#C3CEE6"), Neutral = Ink.C("#7C86B8");
    private static readonly Look None = new(null, null, null, Neutral);
    private readonly Dictionary<(string Name, string? Path), Look> _looks = [];

    public Look Of(RewindRun run) => Of(run.Name, run.Path);
    public Look Of(RewindItem item) => Of(item.Name, item.Path);
    private Look Of(string name, string? path) => _looks.GetValueOrDefault((name, path)) ?? None;
    public Color ColorOf(RewindRun? run) => run is null ? Neutral : Of(run).Color;

    /// <summary>Reads everything a show needs. Safe away from the window's thread: every picture is frozen.</summary>
    public static RewindArt Read(RewindShow show)
    {
        var art = new RewindArt();
        var used = new List<Color>();
        int wides = 0;
        void Add(string name, string? path, bool game)
        {
            if (art._looks.ContainsKey((name, path))) return;
            ImageSource? cover = null, wide = null, icon = null;
            if (game)
            {
                var a = RewindPainter.ArtOf(path);
                cover = GamePictures.Picture(a.Cover, 300);
                // The ones with a scene or a lane; the rest only stand on the wall.
                if (wides++ < 9 || name == show.Facts.LongestGame?.Name || name == show.Facts.Hottest()?.App) wide = GamePictures.Picture(a.Banner, 1600);
            }
            if (cover is null) icon = GamePictures.Icon(path);
            art._looks[(name, path)] = new Look(cover, wide, icon, Own([.. new[] { wide, cover, icon }.OfType<BitmapSource>()], name, used));
        }
        foreach (var g in show.Games.Take(Math.Max(RewindShow.WallHolds, 8))) Add(g.Name, g.Path, true);
        used.Clear(); // the apps are never drawn among the games
        foreach (var a in show.Apps) Add(a.Name, a.Path, false);
        foreach (var a in show.Facts.TopInternet) Add(a.Name, a.Path, false);
        foreach (var m in show.Facts.Months) if (m.Top is { } top) Add(top.Name, top.Path, show.Games.Any(g => g.Name == top.Name));
        return art;
    }

    /// <summary>A picture's strongest colour, bright enough on black, and apart from the ones already taken.</summary>
    private static Color Own(List<BitmapSource> pictures, string name, List<Color> used)
    {
        // A picture with a second colour nobody has taken yet goes by that one: three blue games in a row said nothing.
        var strong = pictures.Count == 0 ? [(((name.Aggregate(7, (a, c) => a * 31 + c) % 360) + 360) % 360, 0.55, 0.6)] : Strongest(pictures);
        bool Free(double hue) => used.All(u => { var (uh, us, _) = Hsl(u); double d = Math.Abs(uh - hue); return us < 0.4 || Math.Min(d, 360 - d) >= 24; });
        var (h, s, l) = strong.FirstOrDefault(c => c.S >= 0.16 && Free(c.H), strong[0]);
        bool gray = s < 0.16;
        if (gray) (h, s, l) = (222, 0.35, 0.83);
        else
        {
            (s, l) = (Math.Clamp(s, 0.5, 0.86), Math.Clamp(l, 0.55, 0.68));
            // Blue and violet are dark at the same lightness a yellow is bright at.
            while (l < 0.84 && FromHsl(h, s, l) is var seen && 0.2126 * seen.R + 0.7152 * seen.G + 0.0722 * seen.B < 128) l += 0.02;
        }
        foreach (double shift in new[] { 0, 0.14, -0.16, 0.24 })
        {
            double light = gray ? l - Math.Abs(shift) * 1.6 : l + shift;
            bool taken = used.Any(u => { var (uh, us, ul) = Hsl(u); double d = Math.Abs(uh - h); return Math.Min(d, 360 - d) < 18 && Math.Abs(ul - light) < 0.1; });
            if (taken && shift != 0.24) continue;
            l = light;
            break;
        }
        var c = gray && used.Count == 0 ? Gray : FromHsl(h, s, Math.Clamp(l, 0.35, 0.86));
        used.Add(c);
        return c;
    }

    /// <summary>The pictures' colours, the one with the most of it first, as long as there's a fair amount of it.</summary>
    private static List<(double H, double S, double L)> Strongest(List<BitmapSource> pictures)
    {
        const int side = 40;
        var bins = new (double Weight, double R, double G, double B)[18];
        double all = 0;
        foreach (var picture in pictures)
        {
            var small = new TransformedBitmap(new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0), new ScaleTransform((double)side / picture.PixelWidth, (double)side / picture.PixelHeight));
            int w = small.PixelWidth, hgt = small.PixelHeight;
            var px = new byte[w * hgt * 4];
            small.CopyPixels(px, w * 4, 0);
            for (int i = 0; i < px.Length; i += 4)
            {
                if (px[i + 3] < 128) continue;
                all++;
                var (h, s, l) = Hsl(Color.FromRgb(px[i + 2], px[i + 1], px[i]));
                double weight = s * (1 - Math.Abs(2 * l - 1));
                if (weight < 0.18 || l < 0.15) continue;
                // What stands out counts for more than a dull tint over the whole picture.
                weight *= weight;
                ref var bin = ref bins[(int)((h + 10) / 20) % 18];
                bin = (bin.Weight + weight, bin.R + px[i + 2] * weight, bin.G + px[i + 1] * weight, bin.B + px[i] * weight);
            }
        }
        double most = bins.Max(b => b.Weight);
        if (all == 0 || most < all * 0.01) return [(0, 0, 0.8)];
        return [.. bins.Where(b => b.Weight > most * 0.3).OrderByDescending(b => b.Weight).Select(b => Hsl(Color.FromRgb((byte)(b.R / b.Weight), (byte)(b.G / b.Weight), (byte)(b.B / b.Weight))))];
    }

    private static (double H, double S, double L) Hsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min, l = (max + min) / 2;
        if (d < 1e-6) return (0, 0, l);
        double h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h * 60, d / (1 - Math.Abs(2 * l - 1)), l);
    }

    public static Color FromHsl(double h, double s, double l)
    {
        double a = s * Math.Min(l, 1 - l);
        byte F(double n) { double k = (n + h / 30) % 12; return (byte)Math.Round(255 * (l - a * Math.Max(-1, Math.Min(k - 3, Math.Min(9 - k, 1))))); }
        return Color.FromRgb(F(0), F(8), F(4));
    }
}
