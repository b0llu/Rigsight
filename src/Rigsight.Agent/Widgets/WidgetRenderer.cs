using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using Rigsight.Core;
using Rigsight.Core.Protocol;
using Rigsight.Core.Settings;

#if RIGSIGHT_APP
// Linked into the app, which draws widgets with the same code for its Widgets page (see Rigsight.csproj).
namespace Rigsight.TaskbarDrawing;
#else
namespace Rigsight.Agent.Widgets;
#endif

/// <summary>Everything a widget can show, captured once per update.</summary>
internal sealed class WidgetData
{
    public double? CpuTemp, CpuLoad, CpuPower, CpuClock, GpuTemp, GpuLoad, GpuPower, GpuHotSpot, GpuClock, RamLoad, RamUsedGb, RamTotalGb;
    public double? VramUsedMb, VramTotalMb;
    /// <summary>The game in front's frame rate, from RivaTuner (null when it isn't drawing in it).</summary>
    public FrameStats? Frame;
    /// <summary>The game in front's latest frame times in ms, oldest first (the overlay's frame time graph); null when not read.</summary>
    public float[]? FrameTimes;
    /// <summary>RivaTuner is running (the FPS widget says what's missing when there's no frame rate).</summary>
    public bool RtssRunning;
    public float[] CpuHistory = [];
    public float[] GpuHistory = [];
    /// <summary>Five minutes of the other readings a widget's tiles or graph show (see WidgetCatalog.GraphMetrics).</summary>
    public Dictionary<OverlayMetric, float[]> Histories = [];
    /// <summary>The sensors on widgets, by identifier: label, kind and current value.</summary>
    public Dictionary<string, OverlaySensorReading> Readings = [];
    public ActivityInfo Activity = new();
    /// <summary>The overlay's chosen sensors, in order: label, kind and current value.</summary>
    public List<OverlaySensorReading> Sensors = [];
    public TodayInfo Today = new();
    /// <summary>What's playing on the PC (the Media tile), from the agent; null: nothing, or not known here.</summary>
    public MediaNow? Media;
    /// <summary>How many seconds the histories above cover, oldest to newest (a graph's hover says how long ago a moment was).</summary>
    public double HistorySeconds = 300;
    /// <summary>
    /// The names given to the readings that are one sensor (CPU, GPU load…), by renaming that sensor: in All sensors, or as
    /// the reading's name in a widget's editor (see WidgetCatalog.KeyOf). A reading not named here has its usual name.
    /// </summary>
    public Dictionary<OverlayMetric, string> Names = [];
    /// <summary>What the PC's live tiles show (fans, drives, cores, top apps, the internet now); null: none is on a widget.</summary>
    public PcNow? Pc;
    /// <summary>What the tiles from RigSight's records show, read about once a minute; null: none is on a widget, or not read yet.</summary>
    public Rigsight.Core.Reports.PcFacts? Facts;

    /// <summary>A temperature sensor's top for its gauge (1.27, see HeatLimits), by id: its part's reported limit or usual one.</summary>
    public Dictionary<string, double> HeatTops = [];

    /// <summary>The same for the CPU's and GPU's temperatures (and today's peaks), from the sensors they're read from.</summary>
    public Dictionary<OverlayMetric, double> MetricHeatTops = [];

    public WidgetData Copy() => (WidgetData)MemberwiseClone();
}

/// <remarks>Since 1.22.0 a wireless device's <paramref name="Charge"/>: a bolt after its number on a widget.</remarks>
internal sealed record OverlaySensorReading(string Label, SensorKind Kind, double? Value, ChargeState Charge = ChargeState.Unknown);

/// <summary>Draws widget bitmaps with GDI+ (per-pixel alpha, no UI framework needed).</summary>
internal static partial class WidgetRenderer
{
    private sealed record Palette(Color Bg, Color Border, Color Text, Color Muted, Color Faint, Color Track, bool Light)
    {
        /// <summary>The theme's own part colours and accent ("Like RigSight"); null: the widgets' usual ones.</summary>
        public Color? CpuColor { get; init; }
        public Color? GpuColor { get; init; }
        public Color? AccentColor { get; init; }
    }

    private static readonly Color Cpu = Color.FromArgb(91, 140, 255);
    private static readonly Color Gpu = Color.FromArgb(34, 211, 238);
    private static readonly Color Ram = Color.FromArgb(177, 140, 255);
    private static readonly Color Fps = Color.FromArgb(244, 114, 182);

    // Black and white, like the app's own dark and light themes.
    private static readonly Palette DarkPalette = new(Color.FromArgb(10, 10, 10), Color.FromArgb(38, 38, 38), Color.White,
        Color.FromArgb(163, 163, 163), Color.FromArgb(107, 107, 107), Color.FromArgb(38, 38, 38), false);
    private static readonly Palette LightPalette = new(Color.White, Color.FromArgb(222, 222, 222), Color.Black,
        Color.FromArgb(85, 85, 85), Color.FromArgb(140, 140, 140), Color.FromArgb(230, 230, 230), true);
    // As the app's Grey theme: its card, border, grey text and faint text.
    private static readonly Palette GreyPalette = new(Color.FromArgb(38, 38, 38), Color.FromArgb(59, 59, 59), Color.White,
        Color.FromArgb(173, 173, 173), Color.FromArgb(138, 138, 138), Color.FromArgb(59, 59, 59), false);

    private static Palette For(WidgetTheme theme) => theme switch
    {
        WidgetTheme.Light => LightPalette,
        WidgetTheme.Grey => GreyPalette,
        WidgetTheme.System => WindowsUsesLight() ? LightPalette : DarkPalette,
        WidgetTheme.App => AppPalette(),
        _ => DarkPalette,
    };

    /// <summary>A widget's palette: its theme's, on its own background colour when it has one.</summary>
    private static Palette PaletteOf(WidgetConfig cfg)
    {
        var theme = For(cfg.Theme);
        if (TrayColors.Parse(cfg.BackgroundColor) is not { } c) return theme;
        var bg = Color.FromArgb(c.R, c.G, c.B);
        var (text, muted, faint, track, border, light) = ColorsOn(bg);
        // The theme's own part colours and accent were made for its own background: kept only on one as light or dark.
        bool same = light == theme.Light;
        return new Palette(bg, border, text, muted, faint, track, light)
        {
            CpuColor = same ? theme.CpuColor : null, GpuColor = same ? theme.GpuColor : null, AccentColor = same ? theme.AccentColor : null,
        };
    }

    /// <summary>
    /// The text and lines on a widget's own background colour: black text on a light one and white on a dark one, whichever
    /// stands out more from it (WCAG contrast); the muted text at least 4.5:1 against it (small text), the faint at least
    /// 3:1, each as close to the themes' own shares of the text colour as that allows; the tracks and the edge a shade off it.
    /// </summary>
    internal static (Color Text, Color Muted, Color Faint, Color Track, Color Border, bool Light) ColorsOn(Color bg)
    {
        double back = Luminance(bg);
        bool light = Contrast(back, 0) > Contrast(back, 1);
        var text = light ? Color.Black : Color.White;
        Color Toward(float share, double need)
        {
            for (float t = share; t < 1; t += 0.02f)
            {
                var c = Mix(bg, text, t);
                if (Contrast(Luminance(c), back) >= need) return c;
            }
            return text;
        }
        return (text, Toward(0.64f, 4.5), Toward(0.42f, 3), Mix(bg, text, 0.11f), Mix(bg, text, 0.14f), light);
    }

    /// <summary>A colour's relative luminance (WCAG).</summary>
    internal static double Luminance(Color c)
    {
        static double Lin(int v) => v / 255.0 <= 0.03928 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    internal static double Contrast(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

    // Widgets redraw every second or so: read Windows' app mode at most every few seconds.
    private static bool _windowsLight;
    private static long _windowsLightChecked;

    internal static bool WindowsUsesLight()
    {
        long now = Environment.TickCount64;
        if (now - _windowsLightChecked < 3000) return _windowsLight;
        _windowsLightChecked = now;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            _windowsLight = key?.GetValue("AppsUseLightTheme") is int v && v != 0;
        }
        catch { _windowsLight = false; }
        return _windowsLight;
    }

    private static Color TempColor(double? c, Palette p)
    {
        if (c is not double t) return p.Faint;
        if (Gray) return p.Text;
        if (p.Light)
            return t < 45 ? Color.FromArgb(3, 105, 161) : t < 70 ? Color.FromArgb(4, 120, 87) : t < 85 ? Color.FromArgb(180, 83, 9) : Color.FromArgb(185, 28, 28);
        return t < 45 ? Color.FromArgb(56, 189, 248) : t < 70 ? Color.FromArgb(52, 211, 153) : t < 85 ? Color.FromArgb(251, 191, 36) : Color.FromArgb(248, 113, 113);
    }

    internal static readonly RecentIcons IconCache = new();

    /// <summary>Base size of a widget in device-independent pixels: its layout's, fitted to its readings.</summary>
    private static SizeF BaseSize(WidgetConfig cfg, List<Reading> readings, Graphics measure) => cfg.Tiles is { } tiles
        ? new SizeF(WidgetTiles.BoxPixels(tiles).W, WidgetTiles.BoxPixels(tiles).H)
        : WidgetCatalog.LayoutOf(cfg) switch
    {
        WidgetLayout.Bar => new(BarWidth(readings, measure), 34),
        WidgetLayout.Tiles => TilesSize(readings.Count, captioned: cfg.Style == WidgetStyle.Custom),
        // Without a caption (the built-in one, since 2026-11-10) the gauges are as far from the top as from the bottom.
        WidgetLayout.Gauges => new(20 + Math.Max(1, readings.Count) * 114, cfg.Style == WidgetStyle.Custom ? 150 : 130),
        WidgetLayout.Graph => new(Math.Max(300, 34 + LegendWidth(readings, measure) + 14), 138),
        WidgetLayout.NowPlaying => new(310, 88),
        _ => new(256, 140),
    };

    public static Bitmap Render(WidgetConfig cfg, WidgetData? data, float scale, bool hover, out RectangleF closeRect)
    {
        Gray = cfg.Grayscale;
        FontName = cfg.Tiles is null ? null : cfg.Font;
        Hits = [];
        ScrollAreas = [];
        Shown = [];
        HoverAreas = [];
        Tip = null;
        _widgetId = cfg.Id;
        try
        {
            return RenderStyle(cfg, data, scale, hover, out closeRect);
        }
        finally
        {
            Gray = false; // the overlay draws on this thread too, with its own grayscale
            FontName = null;
        }
    }

    /// <summary>
    /// Everything a widget would draw, as text, for the kinds that are nothing but their text and colours (one line of
    /// readings, Now playing, Today): the same key means the same picture, so the widget isn't drawn and put on screen
    /// again (about 2.5 ms each time, every reading, for a Today that changes once a minute). Null for the kinds that
    /// draw more than their text (a gauge, a mini chart, a graph's lines): those are drawn every time.
    /// </summary>
    public static string? ChangeKey(WidgetConfig cfg, WidgetData? data)
    {
        var d = data ?? new WidgetData();
        var p = PaletteOf(cfg);
        Gray = cfg.Grayscale;
        try
        {
            if (cfg.Tiles is not null) return BoxKey(cfg, d, p);
            switch (WidgetCatalog.LayoutOf(cfg))
            {
                case WidgetLayout.Bar:
                    return $"{p.Light}|" + string.Join('|', WidgetCatalog.ShownItems(cfg).Select(i => Read(i, d, p)).Select(r => $"{r.Label}={r.Text}#{r.ValueColor.ToArgb():X}"));
                case WidgetLayout.NowPlaying:
                    var a = d.Activity;
                    return $"{Lang.Code}|{p.Light}|{a.Paused}|{a.Name}|{a.Path}|{a.Category}|{a.Present}|{Units.Duration(a.SessionActiveSec)}"
                        + $"|{Units.TempShort(a.SessionCpuMax)}#{TempColor(a.SessionCpuMax, p).ToArgb():X}|{Units.TempShort(a.SessionGpuMax)}#{TempColor(a.SessionGpuMax, p).ToArgb():X}";
                case WidgetLayout.Today:
                    var t = d.Today;
                    return $"{Lang.Code}|{p.Light}|{Units.Duration(t.ActiveSec)}|{Units.Duration(t.OnSec)}|{Units.Duration(t.IdleSec)}|{t.TopApp}|{Units.Duration(t.TopAppSec)}"
                        + $"|{Units.TempShort(t.CpuPeak)}#{TempColor(t.CpuPeak, p).ToArgb():X}|{Units.TempShort(t.GpuPeak)}#{TempColor(t.GpuPeak, p).ToArgb():X}";
                default:
                    return null;
            }
        }
        finally
        {
            Gray = false;
        }
    }

    // Grayscale: labels, dots and captions grey, readings white (temperatures too); see WidgetConfig.Grayscale.
    [ThreadStatic] private static bool Gray;

    /// <summary>A label's colour (CPU blue, GPU green…), or grey in grayscale.</summary>
    private static Color Accent(Color color, Palette p) => Gray ? p.Muted : color;

    private static Bitmap RenderStyle(WidgetConfig cfg, WidgetData? data, float scale, bool hover, out RectangleF closeRect)
    {
        var pal = PaletteOf(cfg);
        TextShadow = ShadowFor(cfg.BackgroundOpacity, pal.Light);
        _drawScale = scale;
        var d = data ?? new WidgetData();
        var layout = WidgetCatalog.LayoutOf(cfg);
        var readings = WidgetCatalog.ShownItems(cfg).Select(i => Read(i, d, pal)).ToList();
        SizeF size;
        using (var tmp = new Bitmap(1, 1))
        using (var mg = Graphics.FromImage(tmp))
            size = BaseSize(cfg, readings, mg);

        var bmp = new Bitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), PixelFormat.Format32bppArgb);
        // The readings go on their own layer, so they can have their own opacity (see Compose).
        using var content = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format32bppArgb);

        float w = size.Width, h = size.Height;
        bool pill = cfg.Tiles is null ? layout == WidgetLayout.Bar : RadiusOf(cfg, h) >= h / 2 - 0.5f;
        var panel = cfg.Tiles is not null ? BoxPanel(cfg, w, h) : RoundRect(new RectangleF(0.5f, 0.5f, w - 1, h - 1), pill ? (h - 1) / 2 : 14);
        // The user's own carry their name. Built-in ones say nothing up there: no "RIGSIGHT" on Compact and Gauges (the user,
        // 2026-11-09); their room stays, so a widget keeps its size and its spot.
        string caption = cfg.Style == WidgetStyle.Custom ? WidgetCatalog.Title(cfg).ToUpperInvariant() : "";

        void DrawContent(Graphics g)
        {
            if (cfg.Tiles is not null)
            {
                DrawBox(g, cfg, d, pal);
                return;
            }
            _tileIndex = 0; // the whole widget is its one tile, for a hover on its graph
            switch (layout)
            {
                case WidgetLayout.Bar: DrawBar(g, readings, pal, w, h); break;
                case WidgetLayout.Tiles: DrawTiles(g, readings, d, pal, w, caption); break;
                case WidgetLayout.Gauges: DrawGauges(g, readings, d, pal, caption); break;
                case WidgetLayout.Graph: DrawGraph(g, readings, d, pal, w, h); break;
                case WidgetLayout.NowPlaying: DrawNowPlaying(g, d, pal, w, h); break;
                default: DrawToday(g, d, pal); break;
            }
        }

        using (var g = Graphics.FromImage(content))
        {
            Prepare(g, scale, TextRenderingHint.AntiAliasGridFit);
            // Over little or no panel, firmer letter edges (no ClearType there, see below): thin greyscale edges read soft.
            if (cfg.BackgroundOpacity < SharpFrom) g.TextContrast = 0;
            g.Clear(Color.Transparent);
            DrawContent(g);
        }

        // Readings at full opacity (the usual) are drawn again with ClearType on a solid copy of the panel, and the panel's
        // own opacity is put back around them: text as sharp as Windows' own. (ClearType can't be drawn on clear pixels,
        // which is why see-through widgets used greyscale text and looked soft.) Only on a panel solid enough to be what's
        // behind the letters: on a very see-through one the panel's colour stayed on their edges as an outline (dark
        // around light text over a bright wallpaper), and the greyscale drawing is the cleaner one there.
        bool sharpText = cfg.ContentOpacity >= 0.99 && cfg.BackgroundOpacity >= SharpFrom;
        if (sharpText)
        {
            using var sharp = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(sharp))
            {
                g.Clear(Color.FromArgb(255, pal.Bg));
                Prepare(g, scale, TextRenderingHint.ClearTypeGridFit);
                DrawContent(g);
            }
            using var shape = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(shape))
            {
                Prepare(g, scale, TextRenderingHint.AntiAliasGridFit);
                g.Clear(Color.Transparent);
                using var fill = new SolidBrush(Color.White);
                g.FillPath(fill, panel);
            }
            Sharpen(bmp, sharp, content, shape, Math.Max(1, (int)Math.Round(pal.Bg.A * cfg.BackgroundOpacity)), Gray);
            using var border = Graphics.FromImage(bmp);
            int borderAlpha = (int)Math.Round(pal.Border.A * cfg.BackgroundOpacity);
            if (borderAlpha > 0)
            {
                Prepare(border, scale, TextRenderingHint.AntiAliasGridFit);
                using var pen = new Pen(Color.FromArgb(borderAlpha, pal.Border), 1);
                border.DrawPath(pen, panel);
            }
        }

        using (var final = Graphics.FromImage(bmp))
        {
            if (!sharpText && cfg.BackgroundOpacity < SharpFrom && EdgeGamma < 1) FirmEdges(content, EdgeGamma);
            if (!sharpText) Compose(final, content, panel, scale, pal.Bg, pal.Border, cfg.BackgroundOpacity, cfg.ContentOpacity);
            // The close button stays fully visible, whatever the opacity: it's how you get rid of the widget.
            var close = pill ? new RectangleF(w - 24, (h - 18) / 2, 18, 18) : new RectangleF(w - 26, 6, 20, 20);
            if (hover)
            {
                final.SmoothingMode = SmoothingMode.AntiAlias;
                final.ScaleTransform(scale, scale);
                DrawClose(final, close, pal);
            }
            closeRect = new RectangleF(close.X * scale, close.Y * scale, close.Width * scale, close.Height * scale);
        }
        panel.Dispose();
        return bmp;
    }

    // ── Readings ─────────────────────────────────────────────────────────

    /// <summary>
    /// One reading as a widget draws it: its label and colour, its value as text and the value's colour
    /// (temperatures by how hot), the number itself (for gauges and graphs), and what it is.
    /// </summary>
    /// <remarks>Since 1.27 a temperature's <paramref name="HeatTop"/>: what its ring or gauge fills against (see HeatLimits; null: 100°).</remarks>
    private readonly record struct Reading(string Label, Color Accent, string Text, Color ValueColor, double? Value, SensorKind Kind, OverlayMetric? Metric,
        ChargeState Charge = ChargeState.Unknown, double? HeatTop = null)
    {
        /// <summary>How full its ring or gauge is: a temperature against its part's heat limit, the rest out of 100 (see TrayParts.Fill).</summary>
        public float Fill => TrayParts.Fill(Kind, Value, HeatTop);
    }

    private static readonly Color SensorAccent = Color.FromArgb(56, 189, 248);

    private static Reading Read(WidgetItem item, WidgetData d, Palette p)
    {
        if (WidgetCatalog.Metric(item.Id) is { } m)
        {
            var (accent, kind, value) = m switch
            {
                OverlayMetric.CpuTemp => (Cpu, SensorKind.Temperature, d.CpuTemp),
                OverlayMetric.CpuLoad => (Cpu, SensorKind.Load, d.CpuLoad),
                OverlayMetric.CpuClock => (Cpu, SensorKind.Clock, d.CpuClock),
                OverlayMetric.CpuPower => (Cpu, SensorKind.Power, d.CpuPower),
                OverlayMetric.GpuTemp => (Gpu, SensorKind.Temperature, d.GpuTemp),
                OverlayMetric.GpuHotSpot => (Gpu, SensorKind.Temperature, d.GpuHotSpot),
                OverlayMetric.GpuLoad => (Gpu, SensorKind.Load, d.GpuLoad),
                OverlayMetric.GpuClock => (Gpu, SensorKind.Clock, d.GpuClock),
                OverlayMetric.GpuPower => (Gpu, SensorKind.Power, d.GpuPower),
                OverlayMetric.GpuMemory => (Gpu, SensorKind.SmallData, d.VramUsedMb),
                OverlayMetric.Ram => (Ram, SensorKind.Load, d.RamLoad),
                OverlayMetric.Fps => (Fps, SensorKind.Frequency, d.Frame?.Fps),
                OverlayMetric.FrameTime => (Fps, SensorKind.Factor, d.Frame?.FrameTimeMs),
                OverlayMetric.OnePercentLow => (Fps, SensorKind.Frequency, d.Frame?.OnePercentLow),
                OverlayMetric.CpuPeakToday => (Cpu, SensorKind.Temperature, d.Today.CpuPeak),
                OverlayMetric.GpuPeakToday => (Gpu, SensorKind.Temperature, d.Today.GpuPeak),
                OverlayMetric.ScreenTime => (SensorAccent, SensorKind.Factor, d.Today.ActiveSec > 0 ? d.Today.ActiveSec : null),
                OverlayMetric.PcOn => (SensorAccent, SensorKind.Factor, d.Today.OnSec > 0 ? d.Today.OnSec : null),
                OverlayMetric.Session => (Fps, SensorKind.Factor, d.Activity is { Name: not null, Paused: false } ? d.Activity.SessionActiveSec : null),
                _ => (SensorAccent, SensorKind.Factor, (double?)null), // the time of day, the date, an app's name
            };
            string text = m switch
            {
                OverlayMetric.Fps or OverlayMetric.OnePercentLow => value is double f ? $"{f:0}" : "—",
                OverlayMetric.FrameTime => value is double t ? $"{t:0.0} ms" : "—",
                OverlayMetric.GpuMemory => value is double mb ? Units.Megabytes(mb) : "—",
                OverlayMetric.Clock => DateTime.Now.ToString("t", System.Globalization.CultureInfo.CurrentCulture),
                OverlayMetric.Date => DateTime.Now.ToString("ddd d MMM", System.Globalization.CultureInfo.CurrentCulture),
                OverlayMetric.ScreenTime or OverlayMetric.PcOn or OverlayMetric.Session => value is double sec ? Units.Duration(sec) : "—",
                OverlayMetric.TopApp => Short(d.Today.TopApp),
                OverlayMetric.InFront => Short(d.Activity is { Paused: false } ? d.Activity.Name : null),
                _ => Units.Short(kind, value),
            };
            bool words = m is OverlayMetric.Clock or OverlayMetric.Date or OverlayMetric.TopApp or OverlayMetric.InFront;
            Color color = kind == SensorKind.Temperature ? TempColor(value, p) : value is null && !(words && text != "—") ? p.Faint : p.Text;
            // The CPU's and GPU's temperatures against their part's limit, as the taskbar has it (see HeatLimits): the one the
            // sensor they're read from gives, else the part's usual one.
            double? heatTop = kind != SensorKind.Temperature ? null : d.MetricHeatTops.TryGetValue(m, out double metricTop) ? metricTop : m switch
            {
                OverlayMetric.CpuTemp or OverlayMetric.CpuPeakToday => HeatLimits.Top(null, "Cpu", "CPU Package"),
                OverlayMetric.GpuTemp or OverlayMetric.GpuPeakToday => HeatLimits.Top(null, "GpuNvidia", "GPU Core"),
                OverlayMetric.GpuHotSpot => HeatLimits.Top(null, "GpuNvidia", "GPU Hot Spot"),
                _ => null,
            };
            return new Reading(item.Label ?? d.Names.GetValueOrDefault(m) ?? WidgetCatalog.ShortLabel(m), accent, text, color, value, kind, m, HeatTop: heatTop);
        }
        var sensor = WidgetCatalog.Sensor(item.Id) is { } id ? d.Readings.GetValueOrDefault(id) : null;
        var sensorKind = sensor?.Kind ?? SensorKind.Factor;
        // A wireless device's battery (1.22.0): coloured by its level as everywhere, with a bolt while it charges or is full on power.
        bool battery = sensorKind == SensorKind.Battery && sensor?.Value is not null;
        string bolt = battery && DeviceCharge.TileBolt(sensor!.Charge) ? BoltMark.ToString() : "";
        return new Reading(item.Label ?? sensor?.Label ?? Lang.T("Sensor"), SensorAccent, Units.Short(sensorKind, sensor?.Value) + bolt,
            sensorKind == SensorKind.Temperature ? TempColor(sensor?.Value, p) : battery && !Gray ? TrayColor(SensorKind.Battery, sensor!.Value, p.Light) : sensor?.Value is null ? p.Faint : p.Text,
            sensor?.Value, sensorKind, null, battery ? sensor!.Charge : ChargeState.Unknown,
            HeatTop: WidgetCatalog.Sensor(item.Id) is { } sid && d.HeatTops.TryGetValue(sid, out double top) ? top : null);
    }

    /// <summary>An app's name on a widget: at most 16 letters, so one long name doesn't stretch the whole widget.</summary>
    private static string Short(string? name) => string.IsNullOrWhiteSpace(name) ? "—" : name.Length <= 16 ? name : name[..15].TrimEnd() + "…";

    /// <summary>The last five minutes of a reading, where the agent keeps them (key temperatures and loads).</summary>
    private static float[] History(Reading r, WidgetData d) => r.Metric switch
    {
        OverlayMetric.CpuTemp => d.CpuHistory,
        OverlayMetric.GpuTemp => d.GpuHistory,
        { } m => d.Histories.GetValueOrDefault(m, []),
        _ => [],
    };

    // ── Layouts ──────────────────────────────────────────────────────────

    /// <summary>
    /// The slim bar: its row of readings with the same room on the left and the right (the close cross is a badge outside
    /// the widget now, so no room is kept for it on the right).
    /// </summary>
    private static float BarWidth(List<Reading> readings, Graphics g) =>
        Math.Max(ReadingRow(g, readings, p: null, dot: _ => Color.Empty).Box.Width + BarPad * 2, 120);

    private const float BarPad = 14;

    /// <summary>The row in the middle of the bar, both ways (see <see cref="ReadingRow"/>).</summary>
    private static void DrawBar(Graphics g, List<Reading> readings, Palette p, float w, float h) =>
        ReadingRow(g, readings, p, r => Accent(r.Accent, p)).Draw(g, new RectangleF(0, 0, w, h), TileAlign.Center);

    private const float TileHeight = 90, TileGap = 14;

    /// <summary>A grid of tiles, two across (one alone is a single tile); a caption on top when there are several.</summary>
    private static SizeF TilesSize(int count, bool captioned = true)
    {
        int columns = count <= 1 ? 1 : 2, rows = Math.Max(1, (count + columns - 1) / columns);
        return new SizeF(columns == 1 ? 184 : 276, (count > 1 && captioned ? 30 : 10) + rows * TileHeight + (count > 1 ? 2 : 0));
    }

    private static void DrawTiles(Graphics g, List<Reading> readings, WidgetData d, Palette p, float w, string caption)
    {
        int columns = readings.Count <= 1 ? 1 : 2;
        float top = readings.Count > 1 && caption.Length > 0 ? 30 : 10;
        if (readings.Count > 1 && caption.Length > 0) Caption(g, caption, 14, 10, p.Faint);
        float colW = (w - TileGap * (columns + 1)) / columns;
        using var div = new Pen(p.Track, 1);
        for (int i = 0; i < readings.Count; i++)
        {
            var r = readings[i];
            float x = TileGap + (i % columns) * (colW + TileGap), y = top + (i / columns) * TileHeight;
            if (i % columns == 1) g.DrawLine(div, x - TileGap / 2, y + 2, x - TileGap / 2, y + TileHeight - 12);
            Text(g, r.Label, 10.5f, FontStyle.Bold, Accent(r.Accent, p), x, y);
            Text(g, r.Text, 26, FontStyle.Bold, r.ValueColor, x - 1, y + 12, semibold: true, maxWidth: colW);
            if (Detail(r, d) is { } detail) Text(g, detail, 11, FontStyle.Regular, p.Muted, x, y + 46, maxWidth: colW);
            var history = History(r, d);
            if (history.Length > 1)
            {
                var spark = new RectangleF(x, y + 65, colW, 15);
                Sparkline(g, history, spark, Gray ? p.Text : r.Accent);
                HoverOnGraph(g, history, spark, r, Gray ? p.Text : r.Accent, d, p, part: i);
            }
        }
    }

    /// <summary>The small line under a tile's value: what goes with it (a CPU's load and power, a game's frame time).</summary>
    private static string? Detail(Reading r, WidgetData d) => r.Metric switch
    {
        OverlayMetric.CpuTemp => $"{Units.Short(SensorKind.Load, d.CpuLoad)}  ·  {Units.Short(SensorKind.Power, d.CpuPower)}",
        OverlayMetric.GpuTemp => $"{Units.Short(SensorKind.Load, d.GpuLoad)}  ·  {Units.Short(SensorKind.Power, d.GpuPower)}",
        OverlayMetric.Ram when d.RamUsedGb is double used && d.RamTotalGb is double total => Lang.T($"{used:0.0} of {total:0} GB"),
        OverlayMetric.Fps when d.Frame is FrameStats f => f.OnePercentLow is double low ? Lang.T($"{f.FrameTimeMs:0.0} ms  ·  1% low {low:0}") : $"{f.FrameTimeMs:0.0} ms",
        OverlayMetric.Fps or OverlayMetric.FrameTime or OverlayMetric.OnePercentLow when d.Frame is null =>
            d.RtssRunning ? Lang.T("Waiting for a game") : Lang.T("Needs RivaTuner"),
        null when r.Kind == SensorKind.Battery && r.Charge == ChargeState.Charging => Lang.T("Charging"),
        null when r.Kind == SensorKind.Battery && r.Charge == ChargeState.Full => Lang.C("battery", "Full"),
        _ => null,
    };

    private static void DrawGauges(Graphics g, List<Reading> readings, WidgetData d, Palette p, string caption)
    {
        if (caption.Length > 0) Caption(g, caption, 14, 10, p.Faint);
        float cy = caption.Length > 0 ? 78 : 58;
        for (int i = 0; i < readings.Count; i++)
        {
            var r = readings[i];
            float cx = 10 + 57 + i * 114;
            const float radius = 40, t = 8;
            var rect = new RectangleF(cx - radius, cy - radius, radius * 2, radius * 2);
            using (var track = new Pen(p.Track, t) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(track, rect, 135, 270);
            float frac = r.Fill;
            var color = r.Kind == SensorKind.Temperature ? r.ValueColor : Gray ? p.Text : r.Accent;
            if (frac > 0.005f)
            {
                using var pen = new Pen(color, t) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(pen, rect, 135, 270 * frac);
            }
            TextCentered(g, r.Text, 22, FontStyle.Bold, r.ValueColor, cx, cy - 15, semibold: true);
            TextCentered(g, r.Label, 10, FontStyle.Bold, Accent(r.Accent, p), cx, cy + 12);
            string? below = r.Metric switch
            {
                OverlayMetric.CpuTemp => Lang.T($"load {Units.Short(SensorKind.Load, d.CpuLoad)}"),
                OverlayMetric.GpuTemp => Lang.T($"load {Units.Short(SensorKind.Load, d.GpuLoad)}"),
                _ => null,
            };
            if (below is not null) TextCentered(g, below, 10.5f, FontStyle.Regular, p.Muted, cx, cy + radius + 6);
        }
    }

    private static readonly Color HotSpotLine = Color.FromArgb(177, 140, 255);

    /// <summary>A graph line's colour: its reading's, told apart where two share one (a load next to its temperature).</summary>
    private static Color LineColor(Reading r, Palette p, int index)
    {
        if (Gray) return index switch { 0 => p.Text, 1 => p.Muted, _ => p.Faint };
        return r.Metric switch
        {
            OverlayMetric.GpuHotSpot => HotSpotLine,
            OverlayMetric.CpuLoad => Color.FromArgb(147, 197, 253),
            OverlayMetric.GpuLoad => Color.FromArgb(165, 243, 252),
            _ => r.Accent,
        };
    }

    private static float LegendWidth(List<Reading> readings, Graphics g) =>
        readings.Sum(r => Measure(g, $"{r.Label} {r.Text}", 11, FontStyle.Bold) + 12);

    private static void DrawGraph(Graphics g, List<Reading> readings, WidgetData d, Palette p, float w, float h)
    {
        Caption(g, Lang.T("LAST 5 MINUTES"), 14, 10, p.Faint);
        float gx = w - 14;
        for (int i = readings.Count - 1; i >= 0; i--)
        {
            string text = $"{readings[i].Label} {readings[i].Text}";
            gx -= Measure(g, text, 11, FontStyle.Bold);
            Text(g, text, 11, FontStyle.Bold, LineColor(readings[i], p, i), gx, 8);
            gx -= 12;
        }

        // Temperatures in the chosen unit; anything else (loads) as it is. The axis says ° only when all are temperatures.
        bool temps = readings.All(r => r.Kind == SensorKind.Temperature);
        float Value(Reading r, float v) => r.Kind == SensorKind.Temperature ? (float)Units.Temp(v) : v;
        var chart = new RectangleF(14, 32, w - 28, h - 44);
        var all = readings.SelectMany(r => History(r, d).Where(float.IsFinite).Select(v => Value(r, v))).ToList();
        float lo = all.Count > 0 ? MathF.Floor((all.Min() - 2) / 5) * 5 : 30;
        float hi = all.Count > 0 ? MathF.Ceiling((all.Max() + 2) / 5) * 5 : 80;
        if (hi - lo < 10) hi = lo + 10;

        using var grid = new Pen(p.Track, 1) { DashStyle = DashStyle.Dash };
        for (int i = 0; i <= 2; i++)
        {
            float y = chart.Bottom - chart.Height * i / 2;
            g.DrawLine(grid, chart.Left, y, chart.Right, y);
            Text(g, $"{lo + (hi - lo) * i / 2:0}{(temps ? "°" : "")}", 9, FontStyle.Regular, p.Faint, chart.Left + 1, y - 13);
        }
        for (int i = 0; i < readings.Count; i++) Line(readings[i], LineColor(readings[i], p, i));

        // Hover: the moment nearest the pointer, a guide down the chart and a dot on each line, each reading then.
        var series = readings.Select(r => History(r, d)).ToList();
        int n = series.Count == 0 ? 0 : series.Max(s => s.Length);
        if (n > 1 && HoverIn(g, chart, n, points: true) is int at)
        {
            float x = chart.Left + chart.Width * at / (n - 1);
            HoverGuide(g, x, chart.Top, chart.Bottom, p);
            var lines = new List<TipLine>();
            for (int i = 0; i < readings.Count; i++)
            {
                var values = series[i];
                if (values.Length < 2) continue;
                int k = Nearest(values, (int)Math.Round((double)at * (values.Length - 1) / (n - 1)));
                if (k < 0) continue;
                var color = LineColor(readings[i], p, i);
                HoverDot(g, chart.Left + chart.Width * k / (values.Length - 1), chart.Bottom - (Value(readings[i], values[k]) - lo) / (hi - lo) * chart.Height, color, p);
                lines.Add(new TipLine($"{readings[i].Label} {Units.Short(readings[i].Kind, values[k])}", color));
            }
            if (lines.Count > 0) SetTip(g, p, x, AgoText(AgoOf(at, n, d.HistorySeconds)), [.. lines]);
        }

        void Line(Reading r, Color color)
        {
            var values = History(r, d);
            if (values.Length < 2) return;
            using var pen = new Pen(color, 1.8f) { LineJoin = LineJoin.Round };
            PointF? prev = null;
            for (int i = 0; i < values.Length; i++)
            {
                if (!float.IsFinite(values[i])) { prev = null; continue; }
                var pt = new PointF(chart.Left + chart.Width * i / (values.Length - 1),
                    chart.Bottom - (Value(r, values[i]) - lo) / (hi - lo) * chart.Height);
                if (prev is PointF pp) g.DrawLine(pen, pp, pt);
                prev = pt;
            }
        }
    }

    /// <summary>How much the half-covered pixels at the edges of letters drawn over nothing are firmed up (1: not at all); 0.75 picked side by side on a dark and a light wallpaper (the user, 2026-11-11: "it can be a bit more sharp").</summary>
    internal static float EdgeGamma = 0.75f;

    /// <summary>The text shadow's strength over nothing, against its first one: lighter, so it reads less like a smudge, still enough on a light wallpaper.</summary>
    internal static float ShadowScale = 0.6f;

    /// <summary>
    /// Firms up the partly covered pixels at the edges of what's drawn on clear pixels: Windows blends a layered
    /// window's edges straight onto what's behind, which thins and softens light letters on a dark wallpaper.
    /// </summary>
    internal static void FirmEdges(Bitmap bmp, float gamma)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            var lut = new byte[256];
            for (int i = 0; i < 256; i++) lut[i] = (byte)Math.Round(255 * Math.Pow(i / 255.0, gamma));
            var row = new byte[data.Stride];
            for (int y = 0; y < bmp.Height; y++)
            {
                IntPtr line = data.Scan0 + y * data.Stride;
                System.Runtime.InteropServices.Marshal.Copy(line, row, 0, data.Stride);
                for (int x = 3; x < bmp.Width * 4; x += 4) row[x] = lut[row[x]];
                System.Runtime.InteropServices.Marshal.Copy(row, 0, line, data.Stride);
            }
        }
        finally { bmp.UnlockBits(data); }
    }

    /// <summary>The background opacity from which text is drawn with ClearType (see RenderStyle).</summary>
    internal const double SharpFrom = 0.6;

    private static void Prepare(Graphics g, float scale, TextRenderingHint text)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = text;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.ScaleTransform(scale, scale);
    }

    /// <summary>
    /// The sharp widget: each pixel takes its colour from <paramref name="sharp"/> (ClearType text on the solid panel) and
    /// its opacity from the panel's shape at the background opacity, raised to full where the readings cover it (their
    /// greyscale layer, <paramref name="content"/>, says how much). Outside the panel it stays clear. On a grayscale widget
    /// ClearType's coloured edges are turned to their own brightness: hinted like ClearType, and grey.
    /// </summary>
    private static unsafe void Sharpen(Bitmap target, Bitmap sharp, Bitmap content, Bitmap shape, int bgAlpha, bool gray)
    {
        var rect = new Rectangle(0, 0, target.Width, target.Height);
        var t = target.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var s = sharp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var c = content.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var p = shape.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < rect.Height; y++)
            {
                uint* tr = (uint*)((byte*)t.Scan0 + y * t.Stride), sr = (uint*)((byte*)s.Scan0 + y * s.Stride);
                uint* cr = (uint*)((byte*)c.Scan0 + y * c.Stride), pr = (uint*)((byte*)p.Scan0 + y * p.Stride);
                for (int x = 0; x < rect.Width; x++)
                {
                    int inPanel = (int)(pr[x] >> 24), cover = (int)(cr[x] >> 24);
                    int alpha = inPanel * (bgAlpha + (255 - bgAlpha) * cover / 255) / 255;
                    uint rgb = sr[x] & 0x00FFFFFF;
                    if (gray)
                    {
                        // ClearType's sub-pixel colour on a grayscale widget: each pixel's own brightness, in grey.
                        uint l = ((rgb >> 16 & 0xFF) * 299 + (rgb >> 8 & 0xFF) * 587 + (rgb & 0xFF) * 114) / 1000;
                        rgb = l << 16 | l << 8 | l;
                    }
                    tr[x] = alpha == 0 ? 0 : ((uint)alpha << 24) | rgb;
                }
            }
        }
        finally
        {
            target.UnlockBits(t);
            sharp.UnlockBits(s);
            content.UnlockBits(c);
            shape.UnlockBits(p);
        }
    }

    /// <summary>
    /// Paints the panel at the background opacity, then the readings layer at the content opacity. The panel never
    /// goes fully transparent (1 of 255 at 0%): a layered window lets clicks through where it's clear, and a widget
    /// with no background should still be draggable anywhere on it, not only by its text.
    /// </summary>
    private static void Compose(Graphics g, Bitmap content, GraphicsPath panel, float scale, Color bg, Color border,
        double backgroundOpacity, double contentOpacity)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var state = g.Save();
        g.ScaleTransform(scale, scale);
        int bgAlpha = Math.Max(1, (int)Math.Round(bg.A * backgroundOpacity));
        using (var fill = new SolidBrush(Color.FromArgb(bgAlpha, bg)))
            g.FillPath(fill, panel);
        int borderAlpha = (int)Math.Round(border.A * backgroundOpacity);
        if (borderAlpha > 0)
            using (var pen = new Pen(Color.FromArgb(borderAlpha, border), 1))
                g.DrawPath(pen, panel);
        g.Restore(state);

        using var attrs = new ImageAttributes();
        attrs.SetColorMatrix(new ColorMatrix { Matrix33 = (float)contentOpacity });
        g.DrawImage(content, new Rectangle(0, 0, content.Width, content.Height), 0, 0, content.Width, content.Height, GraphicsUnit.Pixel, attrs);
    }

    /// <summary>
    /// With little or no panel behind them, the readings sit straight on a wallpaper or a game, so they get a soft
    /// shadow in the opposite colour (dark behind light text, light behind the light theme's dark text). It grows as
    /// the background fades below 40%; with a solid enough panel there's none.
    /// </summary>
    private static Color ShadowFor(double backgroundOpacity, bool lightTheme)
    {
        if (backgroundOpacity >= 0.4) return Color.Empty;
        int alpha = (int)Math.Round(170 * ShadowScale * (1 - backgroundOpacity / 0.4));
        return lightTheme ? Color.FromArgb(alpha, 255, 255, 255) : Color.FromArgb(alpha, 0, 0, 0);
    }

    [ThreadStatic] private static Color TextShadow;

    // ── Now playing and Today ─────────────────────────────────────────────

    private static void DrawNowPlaying(Graphics g, WidgetData d, Palette p, float w, float h)
    {
        var a = d.Activity;
        if (a.Paused || a.Name is null)
        {
            Caption(g, a.Paused ? Lang.T("TRACKING PAUSED") : Lang.T("NOTHING IN FOCUS"), 16, 20, p.Faint);
            Text(g, a.Paused ? Lang.T("Resume from the tray menu") : Lang.T("Open an app or game to see it here"), 12, FontStyle.Regular, p.Muted, 16, 38, maxWidth: Fit(w - 32));
            return;
        }

        var icon = IconFor(a.Path);
        var iconRect = new RectangleF(16, (h - 42) / 2, 42, 42);
        if (icon is not null) g.DrawImage(icon, iconRect);
        else
        {
            using var b = new SolidBrush(p.Track);
            using var path = RoundRect(iconRect, 10);
            g.FillPath(b, path);
        }

        bool game = a.Category == AppCategory.Game;
        string caption = !a.Present ? Lang.T("AWAY") : game ? Lang.T("NOW PLAYING") : Lang.T("IN USE");
        Caption(g, caption, 70, 16, game && a.Present ? Accent(Gpu, p) : p.Faint);

        float nameWidth = w - 70 - 96;
        Text(g, a.Name, 15, FontStyle.Bold, p.Text, 70, 29, semibold: true, maxWidth: nameWidth);
        string time = a.SessionActiveSec > 0 ? Lang.T($"for {Units.Duration(a.SessionActiveSec)}") : Lang.T("just started");
        Text(g, time, 11.5f, FontStyle.Regular, p.Muted, 70, 52, maxWidth: Fit(nameWidth));

        float rx = w - 88;
        Text(g, Lang.T("SESSION PEAK"), 9, FontStyle.Bold, p.Faint, rx, 16, maxWidth: Fit(w - rx - 6));
        Pair(g, "CPU", Units.TempShort(a.SessionCpuMax), TempColor(a.SessionCpuMax, p), rx, 32, p);
        Pair(g, "GPU", Units.TempShort(a.SessionGpuMax), TempColor(a.SessionGpuMax, p), rx, 51, p);
    }

    private static void DrawToday(Graphics g, WidgetData d, Palette p)
    {
        var t = d.Today;
        Caption(g, Lang.T("TODAY"), 14, 10, p.Faint);
        Text(g, Units.Duration(t.ActiveSec), 26, FontStyle.Bold, p.Text, 13, 24, semibold: true);
        float after = 13 + Measure(g, Units.Duration(t.ActiveSec), 26, FontStyle.Bold, semibold: true) + 6;
        Text(g, Lang.T("active"), 11.5f, FontStyle.Regular, p.Muted, after, 38);
        Text(g, Lang.T($"On for {Units.Duration(t.OnSec)}  ·  away {Units.Duration(t.IdleSec)}"), 11, FontStyle.Regular, p.Muted, 14, 60, maxWidth: Fit(228));

        Caption(g, Lang.T("MOST USED"), 14, 84, p.Faint);
        string top = t.TopApp is null ? "—" : $"{t.TopApp}  ·  {Units.Duration(t.TopAppSec)}";
        Text(g, top, 12.5f, FontStyle.Bold, p.Text, 14, 97, semibold: true, maxWidth: 228);

        Pair(g, Lang.T("CPU peak"), Units.TempShort(t.CpuPeak), TempColor(t.CpuPeak, p), 14, 117, p);
        Pair(g, Lang.T("GPU peak"), Units.TempShort(t.GpuPeak), TempColor(t.GpuPeak, p), 134, 117, p);
    }

    /// <summary>
    /// The room a line of words has on a widget of fixed size, cut with "…" past it, for words in another language
    /// (often longer). English fits as designed and is drawn exactly as before (0: no limit).
    /// </summary>
    private static float Fit(float width) => Lang.Translating ? width : 0;

    // ── Primitives ────────────────────────────────────────────────────────

    // Fonts are cached: widgets and the overlay redraw every second and measure the same few sizes over and
    // over. Only a handful of combinations are ever used. UI thread only; never disposed.
    private static readonly Dictionary<(string? Family, float Px, FontStyle Style, bool Semibold), Font> Fonts = [];

    /// <summary>A box's own font (see <see cref="WidgetConfig.Font"/>); null: Segoe UI.</summary>
    [ThreadStatic] private static string? FontName;

    /// <summary>The overlay's own font while it's drawn or measured (see OverlayFaceFor); null: Segoe UI, or a box's <see cref="FontName"/>.</summary>
    [ThreadStatic] private static OverlayFace? OverlayFont;

    private static Font MakeFont(float px, FontStyle style, bool semibold)
    {
        string? family = FontName;
        if (OverlayFont is { } face)
        {
            // Numbers in the font's own semibold face when it has one (Bahnschrift SemiBold), else in its bold (Consolas).
            if (semibold) (family, style) = face.Semibold is { } semi ? (semi, style & ~FontStyle.Bold) : (face.Family, style | FontStyle.Bold);
            else family = face.Family;
            semibold = false;
        }
        if (!Fonts.TryGetValue((family, px, style, semibold), out var font))
        {
            try
            {
                font = family is not null ? new Font(family, px, semibold ? style | FontStyle.Bold : style, GraphicsUnit.Pixel)
                     : semibold ? new Font("Segoe UI Semibold", px, style & ~FontStyle.Bold, GraphicsUnit.Pixel)
                     : new Font("Segoe UI", px, style, GraphicsUnit.Pixel);
            }
            catch (ArgumentException)
            {
                // A font that isn't on this PC (any more): Windows' own instead.
                font = new Font("Segoe UI", px, style, GraphicsUnit.Pixel);
            }
            Fonts[(family, px, style, semibold)] = font;
        }
        return font;
    }

    private static readonly Dictionary<(float Size, FontStyle Style, GraphicsUnit Unit), Font?> EmojiFonts = [];

    /// <summary>
    /// The font to draw a text in: its own, or Segoe UI Emoji when the text has an emoji. Windows draws emoji only from
    /// Segoe UI Emoji and GDI+ never goes looking for it, so a 🎮 typed in a note came out as an empty box (the audit,
    /// 2026-11-11). Segoe UI Emoji's letters are Segoe UI's, with the same widths and line height, so the words don't
    /// move; the emoji come out in the text's colour (GDI+ draws no colour fonts). A text without one is left as it was.
    /// </summary>
    internal static Font ForText(Font font, string text)
    {
        if (!HasEmoji(text) || font.Name == "Segoe UI Emoji") return font;
        var key = (font.Size, font.Style, font.Unit);
        if (!EmojiFonts.TryGetValue(key, out var emoji))
        {
            try
            {
                emoji = new Font("Segoe UI Emoji", font.Size, font.Style, font.Unit);
                // A PC without it gets another font by that name from GDI+: the text's own is better then.
                if (emoji.Name != "Segoe UI Emoji") { emoji.Dispose(); emoji = null; }
            }
            catch (ArgumentException) { emoji = null; }
            EmojiFonts[key] = emoji;
        }
        return emoji ?? font;
    }

    /// <summary>Whether a text has an emoji (or a part of one: the joiner, the picture form's selector, a keycap).</summary>
    internal static bool HasEmoji(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            int c = rune.Value;
            if (c is >= 0x1F000 and <= 0x1FAFF or 0xFE0F or 0x200D or 0x20E3 or >= 0x2600 and <= 0x27BF
                or >= 0x2B00 and <= 0x2BFF or >= 0x2300 and <= 0x23FF or >= 0xE0020 and <= 0xE007F)
                return true;
        }
        return false;
    }

    private static void Text(Graphics g, string text, float px, FontStyle style, Color color, float x, float y,
        bool semibold = false, float maxWidth = 0)
    {
        if (SplitBolt(text) is (var digits, true))
        {
            // A charging device's number, then its bolt (see BoltMark) on the digits' baseline, in the number's colour.
            Text(g, digits, px, style, color, x, y, semibold, maxWidth);
            var face = MakeFont(px, style, semibold).FontFamily;
            float baseline = y + px * face.GetCellAscent(style) / face.GetEmHeight(style);
            DrawBolt(g, x + Measure(g, digits, px, style, semibold), baseline, px, color);
            return;
        }
        var font = ForText(MakeFont(px, style, semibold), text);
        using var fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
        fmt.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
        if (maxWidth > 0) fmt.Trimming = StringTrimming.EllipsisCharacter;
        void Draw(Brush b, float dx, float dy)
        {
            if (maxWidth > 0) g.DrawString(text, font, b, new RectangleF(x + dx, y + dy, maxWidth, px * 1.6f), fmt);
            else g.DrawString(text, font, b, x + dx, y + dy, fmt);
        }
        if (TextShadow.A > 0)
        {
            // Scaled with the text, so it reads the same at every size (see ShadowFor), and on whole screen pixels: a
            // fraction of a pixel smeared the text (the soft look of small sizes).
            float device = g.Transform.Elements[0];
            float o = Math.Max(1, MathF.Round(px / 16f * device)) / device;
            using var shadow = new SolidBrush(TextShadow);
            Draw(shadow, o, o);
            // Once, a whole pixel down and right: a second, softer copy 1.6 pixels down smeared under every letter, so
            // text with no backdrop looked blurry next to the same widget with one (the user, 2026-11-11).
        }
        using var brush = new SolidBrush(color);
        Draw(brush, 0, 0);
    }

    private static void TextCentered(Graphics g, string text, float px, FontStyle style, Color color, float cx, float y, bool semibold = false) =>
        Text(g, text, px, style, color, cx - Measure(g, text, px, style, semibold) / 2, y, semibold);

    private static float Measure(Graphics g, string text, float px, FontStyle style, bool semibold = false)
    {
        if (SplitBolt(text) is (var digits, true)) return Measure(g, digits, px, style, semibold) + BoltWidth(px);
        var font = ForText(MakeFont(px, style, semibold), text);
        return g.MeasureString(text, font, int.MaxValue, StringFormat.GenericTypographic).Width;
    }

    private static void Caption(Graphics g, string text, float x, float y, Color color) =>
        Text(g, text, 9, FontStyle.Bold, color, x, y);

    private static void Pair(Graphics g, string label, string value, Color valueColor, float x, float y, Palette p)
    {
        Text(g, label, 11, FontStyle.Regular, p.Muted, x, y);
        Text(g, value, 12, FontStyle.Bold, valueColor, x + Measure(g, label, 11, FontStyle.Regular) + 6, y - 0.5f, semibold: true);
    }

    private static void Sparkline(Graphics g, float[] values, RectangleF rect, Color color)
    {
        var finite = values.Where(float.IsFinite).ToList();
        if (finite.Count < 2) return;
        float lo = finite.Min(), hi = finite.Max();
        if (hi - lo < 1) { lo -= 0.5f; hi += 0.5f; }

        var pts = new List<PointF>();
        for (int i = 0; i < values.Length; i++)
        {
            if (!float.IsFinite(values[i])) continue;
            pts.Add(new PointF(rect.Left + rect.Width * i / (values.Length - 1), rect.Bottom - (values[i] - lo) / (hi - lo) * rect.Height));
        }
        if (pts.Count < 2) return;

        using (var fillPath = new GraphicsPath())
        {
            fillPath.AddLines([new PointF(pts[0].X, rect.Bottom), .. pts, new PointF(pts[^1].X, rect.Bottom)]);
            using var fill = new LinearGradientBrush(new RectangleF(rect.X, rect.Y - 1, rect.Width, rect.Height + 2),
                Color.FromArgb(70, color), Color.FromArgb(0, color), LinearGradientMode.Vertical);
            g.FillPath(fill, fillPath);
        }
        using var pen = new Pen(color, 1.5f) { LineJoin = LineJoin.Round };
        g.DrawLines(pen, pts.ToArray());
    }

    private static void DrawClose(Graphics g, RectangleF r, Palette p)
    {
        using (var bg = new SolidBrush(p.Track)) g.FillEllipse(bg, r);
        using var pen = new Pen(p.Text, 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float inset = r.Width * 0.33f;
        g.DrawLine(pen, r.Left + inset, r.Top + inset, r.Right - inset, r.Bottom - inset);
        g.DrawLine(pen, r.Right - inset, r.Top + inset, r.Left + inset, r.Bottom - inset);
    }

    private static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        if (d < 0.5f)
        {
            path.AddRectangle(r); // square corners
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Bitmap? IconFor(string? path) => path is null ? null : IconCache.Get(path, p =>
    {
        try
        {
            using var icon = Icon.ExtractIcon(p, 0, 64) ?? Icon.ExtractAssociatedIcon(p);
            return icon?.ToBitmap();
        }
        catch
        {
            return null; // no icon available
        }
    });
}
