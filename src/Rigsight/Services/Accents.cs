using System.Windows;
using System.Windows.Media;
using Rigsight.Core;

namespace Rigsight.Services;

/// <summary>
/// The app's accent (selected page bar, buttons, switches, picked dates): black and white by default, a colour the
/// user picks in Settings, or Windows' own accent. Each colour has a lighter shade for the dark themes and a deeper
/// one for Light, so it reads on both. The colours themselves are Core's (AccentColors), which the agent uses too.
/// </summary>
public static class Accents
{
    public const string Mono = AccentColors.Mono, Windows = AccentColors.Windows;

    /// <param name="Key">What settings.json stores.</param>
    public sealed record Accent(string Key, string Name, Color OnDark, Color OnLight);

    public static readonly IReadOnlyList<Accent> All =
    [
        new(Mono, Lang.Key("The theme's own"), Colors.White, Colors.Black),
        .. AccentColors.Named.Select(a => new Accent(a.Key, a.Name, Hex(a.OnDark), Hex(a.OnLight))),
    ];

    public static string Normalize(string? key) => AccentColors.Normalize(key);

    /// <summary>The colour for this accent on a light or dark page, or null for the palette's own black/white.</summary>
    public static Color? ColorFor(string? key, bool light) => AccentColors.Of(key, light) is { } c ? Color.FromRgb(c.R, c.G, c.B) : null;

    /// <summary>
    /// Windows' accent in the shade Windows itself uses for this mode (lighter on dark, deeper on light), from its
    /// accent palette; null if it can't be read.
    /// </summary>
    public static Color? WindowsAccent(bool light) => AccentColors.WindowsAccent(light) is { } c ? Color.FromRgb(c.R, c.G, c.B) : null;

    /// <summary>Black text on a bright accent, white on a deep one.</summary>
    public static Color OnAccent(Color c) => AccentColors.DarkTextOn(c.R, c.G, c.B) ? Colors.Black : Colors.White;

    /// <summary>Puts the accent into a freshly loaded palette (before it's merged in), keeping each brush's opacity.</summary>
    public static void ApplyTo(ResourceDictionary palette, Color accent)
    {
        var on = OnAccent(accent);
        palette["AccentColor"] = accent;
        palette["OnAccentColor"] = on;
        foreach (var key in new[] { "SystemAccentColor", "SystemAccentColorPrimary", "SystemAccentColorSecondary", "SystemAccentColorLight1",
                     "SystemAccentColorLight2", "SystemAccentColorLight3", "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3" })
            palette[key] = accent;
        foreach (var key in new[] { "AccentBrush", "AccentSoftBrush", "RamBrush", "RamSoftBrush", "AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush",
                     "AccentFillColorTertiaryBrush", "AccentFillColorSelectedTextBackgroundBrush", "AccentTextFillColorPrimaryBrush",
                     "AccentTextFillColorSecondaryBrush" })
            palette[key] = Brush(accent, (palette[key] as SolidColorBrush)?.Opacity ?? 1);
        foreach (var key in new[] { "OnAccentBrush", "TextOnAccentFillColorPrimaryBrush", "TextOnAccentFillColorSecondaryBrush",
                     "TextOnAccentFillColorSelectedTextBrush" })
            palette[key] = Brush(on, 1);
    }

    /// <summary>
    /// Windows' own (Fluent) dropdowns and right-click menus in the theme's colours: left alone they are a neutral
    /// grey with a grey mark, which on Ember, Forest or Midnight (or under a picked accent) read as boxes from another
    /// app. The box and an open list are the tile shade, the row under the pointer the hover shade, the mark beside
    /// the picked row the accent. For every palette, after any accent was put in.
    /// </summary>
    public static void Popups(ResourceDictionary palette)
    {
        Color tile = (Color)palette["Surface2Color"], hover = (Color)palette["HoverColor"], stroke = (Color)palette["StrokeColor"];
        var accent = (Color)palette["AccentColor"];
        foreach (var key in new[] { "ComboBoxBackground", "ComboBoxDropDownBackground", "ContextMenuBackground", "FlyoutBackground" })
            palette[key] = Brush(tile, 1);
        foreach (var key in new[] { "ComboBoxBackgroundPointerOver", "ComboBoxBackgroundPressed", "ComboBoxItemBackgroundSelected", "SubtleFillColorSecondaryBrush" })
            palette[key] = Brush(hover, 1);
        palette["SubtleFillColorTertiaryBrush"] = Brush(Mix(hover, tile, 0.5), 1);
        foreach (var key in new[] { "ComboBoxDropDownBorderBrush", "ContextMenuBorderBrush", "FlyoutBorderBrush" })
            palette[key] = Brush(stroke, 1);
        palette["ComboBoxItemPillFillBrush"] = Brush(accent, 1);
    }

    /// <summary>
    /// A picked accent takes over the whole palette: on top of <see cref="ApplyTo"/>, every colour that says which
    /// part or kind something is (CPU, GPU, memory, data, the internet) becomes a shade of the accent, lighter and
    /// deeper ones so lines on one chart still differ, and the picked segment is the accent itself. Green, amber and
    /// red stay in the palette: they are what warnings are drawn in (readings have colours of their own, see
    /// <see cref="ReadingShades"/>).
    /// </summary>
    /// <param name="goodToo">Green ("all is well": a fan card's All OK, a healthy drive) becomes the accent as well.
    /// Amber, orange and red never do: a warning has to stand out from everything else.</param>
    public static void TakeOver(ResourceDictionary palette, Color accent, bool goodToo)
    {
        ApplyTo(palette, accent);
        if (goodToo) Set(palette, "Good", accent);
        var text = (Color)palette["TextColor"];
        var bg = (Color)palette["BgColor"];
        Color lighter = Mix(accent, text, 0.58), deeper = Mix(accent, bg, 0.55), palest = Mix(accent, text, 0.28);
        Set(palette, "Cpu", accent);
        Set(palette, "Gpu", lighter);
        Set(palette, "Purple", deeper);
        Set(palette, "Pink", palest);
        Set(palette, "Sky", accent);
        palette["SegmentOnBrush"] = Brush(accent, 1);
        palette["SegmentOnTextBrush"] = Brush(OnAccent(accent), 1);
        palette["ListBarBrush"] = Brush(accent, 1);
    }

    /// <summary>
    /// The Games page's colours, all from one: the frame rate's own blue, or the picked accent. The Play button and the
    /// FPS lines are drawn in it; the update markers on the chart and the change boxes between plays are deep shades of
    /// it with pale text, so they turn with the accent too (they were written in blue and stayed blue).
    /// </summary>
    public static void Fps(ResourceDictionary palette, Color fps)
    {
        var text = (Color)palette["TextColor"];
        var bg = (Color)palette["BgColor"];
        void Put(string name, Color c)
        {
            palette[name + "Color"] = c;
            palette[name + "Brush"] = Brush(c, 1);
        }
        Put("Fps", fps);
        palette["FpsSoftBrush"] = Brush(fps, 0.10);
        palette["OnFpsBrush"] = Brush(OnAccent(fps), 1);
        Put("FpsMark", Mix(fps, bg, 0.18));
        Put("FpsMarkStroke", Mix(fps, bg, 0.33));
        Put("FpsMarkText", Mix(fps, text, 0.60));
        Put("FpsNote", Mix(fps, bg, 0.09));
        Put("FpsNoteStroke", Mix(fps, bg, 0.20));
        Put("FpsNoteTile", Mix(fps, bg, 0.22));
        Put("FpsNoteIcon", Mix(fps, text, 0.80));
        Put("FpsNoteText", Mix(fps, text, 0.40));
    }

    /// <summary>
    /// The empty part of a bar: the hover's shade on a card, see-through, so it still shows on a row lit under the pointer
    /// (where the hover's own shade was the row's).
    /// </summary>
    public static void Track(ResourceDictionary palette)
    {
        const double Cover = 0.2;
        var card = (Color)palette["SurfaceColor"];
        var shade = (Color)palette["HoverColor"];
        static byte Full(byte under, byte wanted) => (byte)Math.Clamp(Math.Round(under + (wanted - under) / Cover), 0, 255);
        palette["TrackBrush"] = Brush(Color.FromRgb(Full(card.R, shade.R), Full(card.G, shade.G), Full(card.B, shade.B)), Cover);
    }

    /// <summary>
    /// The tints of a driver's kind on Latency (1.22.0, the approved mock-up): network indigo, made from the palette's own
    /// CPU blue and violet halfway (so it turns with them), and soft washes for the icon squares of sound (pink) and network.
    /// Graphics and storage use the GPU's and the CPU's own colours and soft brushes.
    /// </summary>
    public static void Kinds(ResourceDictionary palette)
    {
        var indigo = Mix((Color)palette["CpuColor"], (Color)palette["PurpleColor"], 0.5);
        palette["IndigoColor"] = indigo;
        palette["IndigoBrush"] = Brush(indigo, 1);
        palette["IndigoSoftBrush"] = Brush(indigo, 0.16);
        palette["PinkSoftBrush"] = Brush((Color)palette["PinkColor"], 0.16);
        // Slow moments (lime) and a drive's answer times (fuchsia), R8's mock-up: bright on the dark themes, deep on the light ones.
        var bg = (Color)palette["BgColor"];
        bool light = bg.R + bg.G + bg.B > 382;
        Put("Lime", light ? Color.FromRgb(0x4D, 0x7C, 0x0F) : Color.FromRgb(0xBE, 0xF2, 0x64));
        Put("Drive", light ? Color.FromRgb(0xA2, 0x1C, 0xAF) : Color.FromRgb(0xF0, 0xAB, 0xFC));
        void Put(string name, Color c)
        {
            palette[name + "Color"] = c;
            palette[name + "Brush"] = Brush(c, 1);
            palette[name + "SoftBrush"] = Brush(c, 0.16);
        }
    }

    /// <summary>
    /// The four colours a reading is drawn in by how it is doing (low, fine, warm, hot) once they follow the accent:
    /// shades of it, in place of blue, green, amber and red. Warnings never use these: they keep their own colours.
    /// </summary>
    public static (Color Cool, Color Good, Color Warm, Color Hot) ReadingShades(Color accent, Color text, Color bg) =>
        (Mix(accent, bg, 0.55), accent, Mix(accent, text, 0.58), Mix(accent, text, 0.28));

    /// <summary>One named colour of a palette with its brush and, where it has one, its soft brush.</summary>
    private static void Set(ResourceDictionary palette, string name, Color color)
    {
        palette[name + "Color"] = color;
        palette[name + "Brush"] = Brush(color, 1);
        if (palette[name + "SoftBrush"] is SolidColorBrush soft) palette[name + "SoftBrush"] = Brush(color, soft.Opacity);
    }

    /// <summary>A colour between two: <paramref name="share"/> of the first, the rest of the second.</summary>
    public static Color Mix(Color a, Color b, double share) => Color.FromRgb(
        (byte)Math.Round(a.R * share + b.R * (1 - share)), (byte)Math.Round(a.G * share + b.G * (1 - share)),
        (byte)Math.Round(a.B * share + b.B * (1 - share)));

    /// <summary>The WCAG contrast ratio between two colours (1 to 21).</summary>
    public static double Contrast(Color a, Color b)
    {
        static double Channel(byte v) => v / 255.0 is var s && s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        static double L(Color c) => 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        double la = L(a), lb = L(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static SolidColorBrush Brush(Color c, double opacity)
    {
        var b = new SolidColorBrush(c) { Opacity = opacity };
        b.Freeze();
        return b;
    }

    private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);
}
