using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using Rigsight.Core;
using Rigsight.Core.Protocol;
using Rigsight.Core.Settings;

#if RIGSIGHT_APP
// Linked into the app for the Overlay page's preview (as StripComposer is for the Taskbar's).
namespace Rigsight.TaskbarDrawing;
#else
namespace Rigsight.Agent.Widgets;
#endif

internal static partial class WidgetRenderer
{
    /// <summary>
    /// One number on the overlay. <paramref name="Template"/> is the widest text the value usually
    /// takes, so the overlay doesn't jitter as numbers change (62° → 100°).
    /// </summary>
    private sealed record Cell(string Value, string Unit, Color Color, string Template, float Px = OverlayValuePx);

    /// <param name="Sensor">One of the user's own sensors (a single value; wraps onto its own lines in the Line layout).</param>
    /// <param name="Graph">
    /// The frame time graph (issue #21): after the row's numbers in the Line layout (the FPS group), or a row of its own,
    /// with no name and no numbers, under FPS in Rows.
    /// </param>
    private sealed record OverlayRow(string Label, Color LabelColor, List<Cell> Cells, bool Sensor = false, bool Graph = false);

    /// <summary>The frame time graph at size M, in pixels (approved mock-up GYpLwj5KFbUz8PiorWviyQ).</summary>
    internal const float FrameGraphWidth = 110, FrameGraphHeight = 24;

    /// <summary>
    /// A line with the graph on it is this tall (the others 23): the graph, the 3 pixels its over-50 ms tick takes above it,
    /// and one under it, so nothing reaches into the next line.
    /// </summary>
    internal const float FrameGraphRowHeight = 28;

    /// <summary>A line's height: taller when the graph is on it (the graph's own row in Rows, the whole line in Line).</summary>
    private static float LineHeight(List<OverlayRow> line) => line.Any(r => r.Graph) ? FrameGraphRowHeight : OverlayRowHeight;

    /// <summary>The graph's top in a line of <paramref name="height"/> starting at <paramref name="y"/>: one pixel above its bottom.</summary>
    private static float GraphTop(float y, float height) => y + height - FrameGraphHeight - 1;

    /// <summary>The graph's top, in ms: fixed, so one hitch never flattens every normal frame; a slower frame is drawn to the top.</summary>
    internal const float FrameGraphTopMs = 50;

    /// <summary>
    /// The overlay's font (issue #21): <paramref name="Family"/> for names, units and (with Bold off) numbers;
    /// <paramref name="Semibold"/>, its semibold face when it has one, for numbers with Bold on (else its bold).
    /// </summary>
    internal readonly record struct OverlayFace(string Family, string? Semibold);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> InstalledFonts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a font family is on this PC (asked once per name).</summary>
    private static bool FontInstalled(string name) => InstalledFonts.GetOrAdd(name, static n =>
    {
        try
        {
            using var family = new FontFamily(n);
            return true;
        }
        catch (ArgumentException) { return false; }
    });

    /// <summary>The overlay's font family: the one picked when it's offered and on this PC, else Segoe UI.</summary>
    internal static string OverlayFamily(string? font) =>
        font is not null && OverlaySettings.Fonts.Contains(font, StringComparer.OrdinalIgnoreCase) && FontInstalled(font)
            ? OverlaySettings.Fonts.First(f => string.Equals(f, font, StringComparison.OrdinalIgnoreCase)) : OverlaySettings.DefaultFont;

    /// <summary>A family's own semibold face (Segoe UI Semibold, Bahnschrift SemiBold, Cascadia Mono SemiBold), or null (Consolas, Arial).</summary>
    private static string? SemiboldOf(string family) =>
        family == OverlaySettings.DefaultFont ? "Segoe UI Semibold" : FontInstalled(family + " SemiBold") ? family + " SemiBold" : null;

    /// <summary>The font to draw the overlay with; null for Segoe UI with Bold on, drawn exactly as before 1.27.</summary>
    internal static OverlayFace? OverlayFaceFor(OverlaySettings o)
    {
        string family = OverlayFamily(o.Font);
        return family == OverlaySettings.DefaultFont && o.Bold ? null : new OverlayFace(family, SemiboldOf(family));
    }

    /// <summary>
    /// RivaTuner's &lt;FNT&gt; tag for the overlay's font: any font on the PC in its default Raster 3D mode. Segoe UI with Bold
    /// on is "Segoe UI Semibold" at weight 600, as always; another font's semibold face at 600, its bold at 700, or its
    /// regular at 400 with Bold off. The same font the window measures every position with.
    /// </summary>
    internal static string RtssFont(OverlaySettings o, int height)
    {
        string family = OverlayFamily(o.Font);
        var (face, weight) = !o.Bold ? (family, 400) : SemiboldOf(family) is { } semi ? (semi, 600) : (family, 700);
        return $"<FNT={face},{height},{weight},{RtssZoom}>";
    }

    /// <summary>
    /// Everything the overlay's drawings measure (the window's own sizes at size M), in the overlay's font while it's used:
    /// one place for our window, its size on the Overlay page and RivaTuner's positions.
    /// </summary>
    private sealed class OverlayFrame : IDisposable
    {
        private readonly Bitmap _probe = new(1, 1);
        private readonly Graphics _g;
        private readonly OverlayFace? _wasFont;
        public readonly List<OverlayRow> Rows;
        public readonly List<List<OverlayRow>> Lines;
        public readonly bool Line;
        public readonly float CellGap, GroupGap, LabelColumn, W, H;
        /// <summary>Numbers semibold (Bold on, as before) or regular; names bold or regular.</summary>
        public readonly FontStyle ValueStyle, LabelStyle;
        public readonly bool Semibold;

        public OverlayFrame(OverlaySettings o, WidgetData d, bool graphs = true)
        {
            _wasFont = OverlayFont;
            OverlayFont = OverlayFaceFor(o);
            _g = Graphics.FromImage(_probe);
            try
            {
                Semibold = o.Bold;
                ValueStyle = LabelStyle = o.Bold ? FontStyle.Bold : FontStyle.Regular;
                Rows = OverlayRows(o, d, graphs);
                Line = o.Layout == OverlayLayout.Line;
                (CellGap, GroupGap) = OverlayGaps(o.Gap, o.GapPx);
                LabelColumn = Rows.Count > 0 ? Rows.Max(LabelWidth) : 0;
                Lines = OverlayLines(Rows, Line);
                if (Rows.Count == 0) return;
                W = OverlayPad * 2 + (Line ? Lines.Max(l => l.Sum(RowWidth) + GroupGap * (l.Count - 1)) : Rows.Max(r => Indent(r) + RowWidth(r) - LabelWidth(r)));
                H = OverlayPad * 2 + Lines.Sum(LineHeight);
            }
            catch
            {
                Dispose(); // the font back as it was for whatever this thread draws next
                throw;
            }
        }

        public float LabelWidth(OverlayRow r) => r.Label.Length == 0 ? 0 : Math.Max(OverlayLabelWidth, Measure(_g, r.Label, OverlayLabelPx, LabelStyle) + 8);

        public float CellWidth(Cell c) =>
            Math.Max(Measure(_g, c.Template, c.Px, ValueStyle, Semibold), Measure(_g, c.Value, c.Px, ValueStyle, Semibold))
            + (c.Unit.Length > 0 ? 2 + Measure(_g, UnitText(c), OverlayUnitPx, FontStyle.Regular) : 0);

        /// <summary>A row's width: its name, numbers and the room between them, and the graph after them (with that room before it).</summary>
        public float RowWidth(OverlayRow r) => LabelWidth(r) + r.Cells.Sum(CellWidth) + CellGap * Math.Max(0, r.Cells.Count - 1)
            + (r.Graph ? (r.Cells.Count > 0 ? CellGap : 0) + FrameGraphWidth : 0);

        /// <summary>In Rows, where a row's numbers start: the names' column; the unlabelled last row at the edge (the graph's row under FPS's numbers).</summary>
        public float Indent(OverlayRow r) => r.Label.Length == 0 && !r.Graph ? 0 : LabelColumn;

        public void Dispose()
        {
            _g.Dispose();
            _probe.Dispose();
            OverlayFont = _wasFont;
        }
    }

    /// <summary>In the Line layout, the user's sensors go on lines of their own, this many to a line, so it fits the screen.</summary>
    private const int SensorsPerLine = 4;

    /// <summary>Rows grouped into lines: one row per line, or (Line layout) the readings on one line and sensors on the next.</summary>
    private static List<List<OverlayRow>> OverlayLines(List<OverlayRow> rows, bool line)
    {
        if (!line) return [.. rows.Select(r => new List<OverlayRow> { r })];
        var lines = new List<List<OverlayRow>>();
        var main = rows.Where(r => !r.Sensor).ToList();
        if (main.Count > 0) lines.Add(main);
        lines.AddRange(rows.Where(r => r.Sensor).Chunk(SensorsPerLine).Select(c => c.ToList()));
        return lines;
    }

    private const float OverlayValuePx = 15, OverlayUnitPx = 11, OverlayLabelPx = 11;
    private const float OverlayPad = 8, OverlayRowHeight = 23, OverlayCellGap = 12, OverlayGroupGap = 20, OverlayLabelWidth = 34;

    /// <summary>
    /// The room between a row's readings and between the groups on one line, by its Space between (Normal: as before):
    /// in our own window, in pixels at size M.
    /// </summary>
    internal static (float Cell, float Group) OverlayGaps(TrayGap gap, int? px = null) => px is int p
        ? (Math.Clamp(p, 0, OverlaySettings.MaxGapPx), Math.Clamp(p, 0, OverlaySettings.MaxGapPx))
        : gap switch
    {
        TrayGap.None => (3, 4),
        TrayGap.Small => (8, 13),
        TrayGap.Large => (18, 30),
        _ => (OverlayCellGap, OverlayGroupGap),
    };

    /// <summary>The same room in RivaTuner's text, in spaces (Normal: two between readings, four between groups, as before).</summary>
    internal static (string Cell, string Group) RtssGaps(TrayGap gap, int? px = null) => px is int p
        // A space is about 5 pixels at size M; at least one, so a value never runs into the next label.
        ? (new string(' ', Math.Clamp((int)Math.Round(p / 5.0), 1, 8)), new string(' ', Math.Clamp((int)Math.Round(p / 5.0), 1, 8)))
        : gap switch
    {
        TrayGap.None => (" ", " "),
        TrayGap.Small => (" ", "  "),
        TrayGap.Large => ("   ", "      "),
        _ => ("  ", "    "),
    };

    /// <summary>Distance from the top of a line of text to its baseline, as GDI+ draws it.</summary>
    private static float Ascent(float px, FontStyle style, bool semibold)
    {
        var font = MakeFont(px, style, semibold);
        var f = font.FontFamily;
        return px * f.GetCellAscent(font.Style) / f.GetEmHeight(font.Style);
    }

    // Its own fixed look, whatever the widgets' theme: it has to read over any game.
    private static readonly Palette OverlayPalette = new(Color.FromArgb(215, 0, 0, 0), Color.FromArgb(40, 255, 255, 255), Color.White,
        Color.FromArgb(170, 176, 190), Color.FromArgb(110, 116, 130), Color.FromArgb(45, 255, 255, 255), false);

    /// <summary>The panel's own see-through-ness at 100% opacity (the same in our window and in RivaTuner).</summary>
    private const int OverlayPanelAlpha = 190;

    /// <param name="graphs">Whether the frame time graph may be drawn (not in RivaTuner's older shared memory, which has no objects).</param>
    private static List<OverlayRow> OverlayRows(OverlaySettings o, WidgetData d, bool graphs = true)
    {
        var p = OverlayPalette;
        bool Has(OverlayMetric m) => o.Metrics.Contains(m);
        var rows = new List<OverlayRow>();

        // Only while a game is drawing frames (RivaTuner measures them), so the desktop shows no empty FPS row.
        var game = new List<Cell>();
        if (d.Frame is { } f)
        {
            if (Has(OverlayMetric.Fps)) game.Add(new($"{f.Fps:0}", "", p.Text, "888"));
            if (Has(OverlayMetric.FrameTime)) game.Add(new($"{f.FrameTimeMs:0.0}", "ms", p.Text, "88.8"));
            if (Has(OverlayMetric.OnePercentLow) && f.OnePercentLow is double low) game.Add(new($"{low:0}", Lang.T("1% low"), p.Text, "888"));
        }
        // The frame time graph (its own switch, off as before): only with Frame time, and only while a game draws frames.
        bool graph = graphs && o.FrameTimeGraph && Has(OverlayMetric.FrameTime) && d.Frame is not null;
        bool line = o.Layout == OverlayLayout.Line;
        if (game.Count > 0) rows.Add(new("FPS", Fps, game, Graph: graph && line));
        if (graph && !line) rows.Add(new("", Fps, [], Graph: true));

        var cpu = new List<Cell>();
        if (Has(OverlayMetric.CpuTemp)) cpu.Add(TempCell(d.CpuTemp));
        if (Has(OverlayMetric.CpuLoad)) cpu.Add(LoadCell(d.CpuLoad));
        if (Has(OverlayMetric.CpuClock)) cpu.Add(ClockCell(d.CpuClock));
        if (Has(OverlayMetric.CpuPower)) cpu.Add(PowerCell(d.CpuPower));
        if (cpu.Count > 0) rows.Add(new("CPU", Cpu, cpu));

        var gpu = new List<Cell>();
        if (Has(OverlayMetric.GpuTemp)) gpu.Add(TempCell(d.GpuTemp));
        if (Has(OverlayMetric.GpuHotSpot) && d.GpuHotSpot is not null) gpu.Add(TempCell(d.GpuHotSpot, Lang.T("hot")));
        if (Has(OverlayMetric.GpuLoad)) gpu.Add(LoadCell(d.GpuLoad));
        if (Has(OverlayMetric.GpuClock)) gpu.Add(ClockCell(d.GpuClock));
        if (Has(OverlayMetric.GpuPower)) gpu.Add(PowerCell(d.GpuPower));
        if (Has(OverlayMetric.GpuMemory) && d.VramUsedMb is double vu)
            gpu.Add(MemoryCell(vu / 1024, d.VramTotalMb / 1024, "VRAM"));
        if (gpu.Count > 0) rows.Add(new("GPU", Gpu, gpu));

        if (Has(OverlayMetric.Ram) && d.RamUsedGb is double ru)
            rows.Add(new("RAM", Ram, [MemoryCell(ru, d.RamTotalGb, "")]));

        // The user's own sensors: one row each, labelled with its name.
        foreach (var s in d.Sensors)
            rows.Add(new(s.Label, p.Muted, [s.Kind == SensorKind.Battery ? BatteryCell(s) : SensorCell(s.Kind, s.Value)], Sensor: true));

        // The last row has no label: the app in front, how long you've been on it, and the time.
        var other = new List<Cell>();
        var a = d.Activity;
        if (Has(OverlayMetric.Session) && !a.Paused && a.Name is not null)
        {
            string app = a.Name.Length > 24 ? a.Name[..23] + "…" : a.Name;
            other.Add(new(app, "", p.Muted, "", 12.5f));
            other.Add(new(a.SessionActiveSec > 0 ? Units.Duration(a.SessionActiveSec) : "0m", "", p.Text, "8h 88m"));
        }
        if (Has(OverlayMetric.Clock))
            other.Add(new(DateTime.Now.ToString("t", CultureInfo.CurrentCulture), "", p.Muted, "88:88"));
        if (other.Count > 0) rows.Add(new("", p.Muted, other));

        // Grayscale: labels grey, readings white (temperatures too); what's already grey stays grey.
        if (o.Grayscale)
            rows = [.. rows.Select(r => r with
            {
                LabelColor = p.Muted,
                Cells = [.. r.Cells.Select(c => c.Color == p.Muted ? c : c with { Color = p.Text })],
            })];

        return rows;

        // A wireless device's battery (1.22.0): coloured by its level, with a bolt after the number while it charges or
        // is full on power (see DeviceCharge.TileBolt); a level-only device's word as it is.
        Cell BatteryCell(OverlaySensorReading s)
        {
            if (s.Value is not double v) return new("—", "", p.Muted, "100");
            string bolt = DeviceCharge.TileBolt(s.Charge) ? BoltMark.ToString() : "";
            var color = Gray ? p.Text : TrayColor(SensorKind.Battery, v, p.Light);
            return Units.BatteryWord(v) is { } word ? new(word + bolt, "", color, "Medium" + bolt) : new($"{v:0}{bolt}", "%", color, "100" + bolt);
        }

        // Value and unit apart, sized to the usual widest value so the overlay doesn't jitter.
        Cell SensorCell(SensorKind kind, double? v)
        {
            if (kind == SensorKind.Temperature) return TempCell(v);
            var (text, unit, template) = kind switch
            {
                SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity => (v?.ToString("0"), "%", "100"),
                SensorKind.Clock when v >= 1000 => ((v / 1000)?.ToString("0.00"), "GHz", "8.88"),
                SensorKind.Clock => (v?.ToString("0"), "MHz", "8888"),
                SensorKind.Power => (v?.ToString("0.0"), "W", "888.8"),
                SensorKind.Voltage => (v?.ToString("0.000"), "V", "8.888"),
                SensorKind.Current => (v?.ToString("0.00"), "A", "88.88"),
                SensorKind.Fan => (v?.ToString("0"), "RPM", "8888"),
                SensorKind.Flow => (v?.ToString("0.0"), "L/h", "888.8"),
                SensorKind.Data when v >= 1000 => ((v / 1000)?.ToString("0.0"), "TB", "888.8"),
                SensorKind.Data => (v?.ToString("0.0"), "GB", "888.8"),
                SensorKind.SmallData => (v?.ToString("0"), "MB", "88888"),
                SensorKind.Frequency => (v?.ToString("0"), "Hz", "8888"),
                SensorKind.Noise => (v?.ToString("0"), "dBA", "888"),
                _ => SplitUnit(Units.Format(kind, v)),
            };
            // No reading: just a dash, without a unit.
            return text is null ? new("—", "", p.Muted, template) : new(text, unit, p.Text, template);
        }

        static (string? Text, string Unit, string Template) SplitUnit(string formatted)
        {
            int space = formatted.LastIndexOf(' ');
            return space > 0 ? (formatted[..space], formatted[(space + 1)..], new string('8', space)) : (formatted, "", new string('8', formatted.Length));
        }

        Cell TempCell(double? c, string unit = "") =>
            new(c is double v ? $"{Units.Temp(v):0}°" : "—", unit, TempColor(c, p), "188°");
        Cell LoadCell(double? v) => new(v is double l ? $"{l:0}" : "—", "%", p.Text, "100");
        Cell ClockCell(double? mhz) => new(mhz is double v ? $"{v / 1000:0.00}" : "—", "GHz", p.Text, "8.88");
        Cell PowerCell(double? w) => new(w is double v ? $"{v:0}" : "—", "W", p.Text, "888");
        Cell MemoryCell(double usedGb, double? totalGb, string label)
        {
            string unit = totalGb is double t && t > 0 ? $"/ {t:0} GB" : "GB";
            if (label.Length > 0) unit += " " + label;
            return new($"{usedGb:0.0}", unit, p.Text, "88.8");
        }
    }

    /// <summary>
    /// The same readout in RivaTuner's hypertext, styled like our own window: Segoe UI, a rounded
    /// translucent panel, coloured values with smaller grey units, pinned to the chosen corner.
    /// Tag meanings follow RTSS's SDK (RTSSSharedMemorySample and the OverlayEditor plugin source):
    /// &lt;P0/2/6/8&gt;&lt;Ln&gt; sticky corner layer, &lt;M&gt; margins, &lt;C=AARRGGBB&gt;&lt;B=0,0,Rr&gt;\b rounded
    /// background, &lt;A=±n&gt; alignment in symbols (negative = right), &lt;S=-n&gt; n% subscript size.
    /// </summary>
    /// <param name="screen">The game's render size (RivaTuner's pixels), for a position away from the corners; null: 1920 × 1080.</param>
    public static string RtssText(OverlaySettings o, WidgetData? data, Size? screen = null)
    {
        var rows = OverlayRows(o, data ?? new WidgetData(), graphs: false);
        if (rows.Count == 0) return "";
        // The readings at the content opacity and the panel at the background opacity, as in our own window.
        // RivaTuner reads a colour with alpha 00 as one without alpha, i.e. solid: the least it gets is 01 (invisible).
        int textAlpha = Math.Max(1, (int)Math.Round(255 * o.ContentOpacity));
        string Hex(Color c) => textAlpha >= 255 ? $"{c.R:X2}{c.G:X2}{c.B:X2}" : $"{textAlpha:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        // RivaTuner draws its own text: no charging bolt there (RigSight draws it, see BoltMark).
        static string Clean(string text) => text.Replace("<", "").Replace(">", "").Replace(BoltMark.ToString(), "");

        // Labels share a left-aligned column so the numbers line up, as in the window. Its width (in symbols)
        // fits the longest label: 4 for "CPU"/"GPU", more for sensor names.
        // Measured in full-size symbols while labels are drawn at 80%: about 0.75 symbol per letter, plus a gap.
        int labelColumn = Math.Max(4, (int)Math.Ceiling(rows.Max(r => Clean(r.Label).Length) * 0.75) + 1);

        string Row(OverlayRow row)
        {
            var parts = new List<string>();
            // The label and its first value keep the room they had whatever Space between says (in the window the
            // label's width is fixed too): only the room between readings and between groups changes.
            string label = row.Label.Length == 0 ? ""
                : (o.Layout == OverlayLayout.Line
                    ? $"<S=-73><C={Hex(row.LabelColor)}>{Clean(row.Label)}<C><S> "
                    : $"<A={labelColumn}><S=-73><C={Hex(row.LabelColor)}>{Clean(row.Label)}<C><S><A>");
            for (int i = 0; i < row.Cells.Count; i++)
            {
                var cell = row.Cells[i];
                string value = Clean(cell.Value);
                // As in the window, each value starts at the left of a slot as wide as its usual width, with its unit
                // right after it, so the columns line up and don't jump around (62° → 100°). RTSS sizes the panel
                // from these widths, so a value wider than its slot ("5:38 PM") must widen the slot, or it runs past
                // the panel (and off-screen in right-hand corners). The unlabelled last row starts at the left edge,
                // as in the window. A sensor row has one value: it starts at the column, as in the window.
                bool align = cell.Template.Length > 0 && !(row.Label.Length == 0 && i == 0) && !row.Sensor;
                string unit = cell.Unit.Length == 0 ? ""
                    : (char.IsLetterOrDigit(cell.Unit[0]) || cell.Unit[0] == '/' ? " " : "") + Clean(cell.Unit);
                string unitText = unit.Length > 0 ? $"<S=-72><C={Hex(OverlayPalette.Muted)}>{unit}<C><S>" : "";
                // Units are drawn at 72%: about 0.6 of a full-size symbol per letter (measured in DesktopOverlayHost).
                int slot = Math.Max(cell.Template.Length, value.Length) + (int)Math.Ceiling(unit.Length * 0.6);
                parts.Add(align
                    ? $"<A={slot}><C={Hex(cell.Color)}>{value}<C>{unitText}<A>"
                    : $"<C={Hex(cell.Color)}>{(cell.Px < OverlayValuePx ? $"<S=-85>{value}<S>" : value)}<C>{unitText}");
            }
            string values = string.Join(RtssGaps(o.Gap, o.GapPx).Cell, parts);
            return RtssLeftSpacer + (label.Length == 0 ? values : parts.Count == 0 ? label : label + RtssGaps(TrayGap.Normal).Cell + values);
        }

        int fontHeight = -(int)Math.Round(8 * o.Scale);
        int alpha = (int)Math.Round(OverlayPanelAlpha * o.BackgroundOpacity);
        var lines = OverlayLines(rows, o.Layout == OverlayLayout.Line);
        string body = RtssTopSpacer + string.Join("\n", lines.Select(l => string.Join(RtssGaps(o.Gap, o.GapPx).Group, l.Select(Row))));
        var (anchor, dx, dy) = RtssPlace(o, screen ?? new Size(1920, 1080));
        var (left, top, rightM, bottomM) = RtssMargins(anchor, dx, dy, o.Scale);
        string header =
            RtssFont(o, fontHeight) +                                              // our font instead of RivaTuner's default
            $"<P{anchor}><L0><M={left},{top},{rightM},{bottomM}>" +                // its place and padding (see RtssPlace)
            // Rounded translucent panel behind the text; none at all at 0% (alpha 00 would draw it solid, see above).
            (alpha > 0 ? $"<C={alpha:X2}080A0E><B=0,0,R8>\b<C>" : "");
        return header + body;
    }

    /// <summary>
    /// The same readout in RivaTuner's hypertext with every label and number put where our own window draws it
    /// (&lt;P=x,y&gt;, in RivaTuner's zoomed pixels: the window's pixels at size M, times the size, over the zoom), instead of
    /// spaces and slots counted in RivaTuner's symbols (the user, 2026-11-09: the overlay looked different in fullscreen).
    /// The text itself is still RivaTuner's (it can't show our picture: shared memory only embeds graphs).
    /// </summary>
    /// <summary>A "." of RivaTuner's text at size M, in the window's pixels: the panel's corner marks end there.</summary>
    private const float MarkWidth = 19, MarkHeight = 21, PanelLift = 3;

    /// <param name="pixelScale">
    /// The game's pixels per window pixel at 100% (display scaling × the game's resolution against the screen's, see
    /// OverlayManager.GamePixelScale), so the overlay is as big in the game as our window and lands where it was placed.
    /// </param>
    /// <param name="embedGraph">
    /// RivaTuner's shared memory can hold the frame time graph (2.12 and later, see <see cref="Rtss.CanEmbed"/>): the text
    /// points at it (&lt;OBJ=00000000&gt;) and the agent writes it beside the text (<see cref="Rtss.FrameTimeGraph"/>).
    /// </param>
    internal static string RtssTextPlaced(OverlaySettings o, WidgetData? data, Size? screen = null, double pixelScale = 1, bool embedGraph = true)
    {
        // The window's own measures and size (see RenderOverlay), at size M, in the overlay's font.
        using var f = new OverlayFrame(o, data ?? new WidgetData(), graphs: embedGraph);
        var rows = f.Rows;
        if (rows.Count == 0) return "";
        int textAlpha = Math.Max(1, (int)Math.Round(255 * o.ContentOpacity));
        string Hex(Color c) => textAlpha >= 255 ? $"{c.R:X2}{c.G:X2}{c.B:X2}" : $"{textAlpha:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        // RivaTuner draws its own text: no charging bolt there (RigSight draws it, see BoltMark).
        static string Clean(string text) => text.Replace("<", "").Replace(">", "").Replace(BoltMark.ToString(), "");
        bool line = f.Line;
        float LabelWidth(OverlayRow r) => f.LabelWidth(r);
        float CellWidth(Cell c) => f.CellWidth(c);
        float Indent(OverlayRow r) => f.Indent(r);
        float cellGap = f.CellGap, groupGap = f.GroupGap;
        var lines = f.Lines;
        float w = f.W, h = f.H;

        // Where the window would be on the game's screen, in its pixels; RivaTuner's positions are from the screen's
        // corner, in zoomed pixels.
        var size = screen ?? new Size(1920, 1080);
        double s = o.Scale * pixelScale;
        int anchor = OverlayPlacement.AnchorOf(o);
        var (left, top) = OverlayPlacement.Place(anchor, o.OffsetX, o.OffsetY, size.Width, size.Height, w * s, h * s, RtssGapPx * pixelScale,
            keepOnScreen: o.SnapPosition);
        // In a game none of it may run past the right or bottom edge (RivaTuner cuts it there, and its text comes out a
        // few pixels wider than the window's), so it moves in (the user, 2026-11-09: placed near the right edge, in game it
        // went a bit outside). Hanging off the left or top edge, the readings stay where the window shows them: only
        // the window's empty border is off the screen, and RivaTuner draws nothing past those edges anyway.
        left = Math.Max(Math.Min(left, size.Width - w * s), -OverlayPad * s);
        top = Math.Max(Math.Min(top, size.Height - h * s), -OverlayPad * s);
        string At(double x, double y) =>
            $"<P={Math.Max(0, (int)Math.Round((left + x * s) / RtssZoom))},{Math.Max(0, (int)Math.Round((top + y * s) / RtssZoom))}>";

        int fontHeight = -(int)Math.Round(8 * s);
        int alpha = (int)Math.Round(OverlayPanelAlpha * o.BackgroundOpacity);
        // The panel is RivaTuner's own, as big as what's on its layer: an invisible mark at the window's top-left and one
        // ending at its bottom-right make that the window's size (a size given to the bar itself is ignored).
        const string Mark = "<C=01000000>.<C>";
        var text = new System.Text.StringBuilder(RtssFont(o, fontHeight)).Append("<L0>");
        // RivaTuner keeps room under each line of text, so its panel ends a few pixels lower than the window's; it starts
        // half that higher, so the readings sit in its middle as in the window (measured in DesktopOverlayHost).
        text.Append(At(0, -PanelLift)).Append(Mark);
        if (alpha > 0) text.Append(At(0, -PanelLift)).Append($"<C={alpha:X2}080A0E><B=0,0,R8>\b<C>");
        // Each row's names and numbers on one line as in the window: the numbers' tops a little above the names', as
        // RivaTuner puts a piece's top at its position, and the names are smaller (measured in DesktopOverlayHost).
        const float LabelTop = 3, ValueTop = -1;
        float y = OverlayPad;
        foreach (var l in lines)
        {
            float x = OverlayPad;
            // A taller line (the graph's) keeps its words in its middle.
            float lh = LineHeight(l), ty = y + (lh - OverlayRowHeight) / 2;
            foreach (var row in l)
            {
                float cx = x;
                if (row.Label.Length > 0) text.Append(At(cx, ty + LabelTop)).Append($"<S=-73><C={Hex(row.LabelColor)}>{Clean(row.Label)}<C><S>");
                cx += line ? LabelWidth(row) : Indent(row);
                foreach (var cell in row.Cells)
                {
                    string unit = cell.Unit.Length == 0 ? "" : (char.IsLetterOrDigit(cell.Unit[0]) || cell.Unit[0] == '/' ? " " : "") + Clean(cell.Unit);
                    text.Append(At(cx, ty + ValueTop)).Append($"<C={Hex(cell.Color)}>{(cell.Px < OverlayValuePx ? $"<S=-85>{Clean(cell.Value)}<S>" : Clean(cell.Value))}<C>");
                    if (unit.Length > 0) text.Append($"<S=-72><C={Hex(OverlayPalette.Muted)}>{unit}<C><S>");
                    cx += CellWidth(cell) + cellGap;
                }
                if (row.Graph)
                {
                    // The frame time graph: RivaTuner's own object, drawn from the game's every frame (see Rtss.FrameTimeGraph),
                    // in the colour before it, where the window draws its graph.
                    text.Append(At(cx, GraphTop(y, lh))).Append($"<C={Hex(FrameGraphColor(o))}><OBJ=00000000><C>");
                    cx += FrameGraphWidth + cellGap;
                }
                x = cx - cellGap + groupGap;
            }
            y += lh;
        }
        // The bottom-right mark: it sizes the panel.
        text.Append(At(w - MarkWidth, h - MarkHeight)).Append(Mark);
        // RivaTuner draws whatever comes after our text (its own frame rate when "Show own statistics" is on, another app's
        // readings) where our text ends: on a layer of its own, just under the panel (above it when the overlay sits at the
        // bottom), never on the last reading (issue #21: its "100" sat under "16 GB"). Then a backspace: RivaTuner adds a
        // line after the text unless it ends on one.
        bool bottom = OverlayPlacement.Row(anchor) == 2;
        text.Append("<L1>").Append(At(0, bottom ? -PanelLift - 2 * MarkHeight : h + PanelLift)).Append(Mark).Append('\b');
        return text.ToString();
    }

    /// <summary>
    /// Where RivaTuner puts the overlay: on the same one of its nine anchors as our window (see <see cref="OverlayPlacement"/>)
    /// and, per axis, how far from it in the game's pixels: in from a near edge, in from a far edge (negative: hanging
    /// off it), or away from the middle. RivaTuner lays the text out from there, so the overlay grows away from its
    /// anchor as in our window, and nothing depends on its size (measured in RTSS 7.3.5). RivaTuner won't draw past
    /// the left or top edge: a spot hanging off those sits against the edge.
    /// </summary>
    internal static (int Anchor, int Dx, int Dy) RtssPlace(OverlaySettings o, Size screen)
    {
        int anchor = OverlayPlacement.AnchorOf(o);
        return (anchor, Axis(OverlayPlacement.Column(anchor), o.OffsetX, screen.Width), Axis(OverlayPlacement.Row(anchor), o.OffsetY, screen.Height));

        static int Axis(int third, double offset, int length)
        {
            double shift = offset * length;
            return third switch
            {
                0 => (int)Math.Max(0, Math.Round(RtssGapPx + shift)),
                1 => (int)Math.Round(shift),
                _ => (int)Math.Round(RtssGapPx - shift),
            };
        }
    }

#if !RIGSIGHT_APP
    /// <summary>
    /// A notice in RivaTuner's hypertext, made to look like the notification card: the card's dark rounded panel, the
    /// kind in small coloured capitals, the title in white and the text in grey (wrapped here, since RivaTuner doesn't
    /// wrap). Pinned bottom right, or top right when <paramref name="top"/>, with the overlay's gap and padding, on a
    /// layer of its own (L6) so it's placed independently of the overlay (L0). Sized with the overlay.
    /// </summary>
    /// <param name="pixelScale">
    /// The game's pixels per window pixel at 100%, as the overlay's (see RtssTextPlaced): at 125% or 150% display scaling the
    /// card is as big as the overlay beside it, and as far from the edges.
    /// </param>
    public static string RtssNoticeText(string caption, Color accent, string title, string body, bool top, double scale, double pixelScale = 1)
    {
        // RivaTuner draws its own text: no charging bolt there (RigSight draws it, see BoltMark).
        static string Clean(string text) => text.Replace("<", "").Replace(">", "").Replace(BoltMark.ToString(), "");
        static string Hex(Color c) => $"{c.R:X2}{c.G:X2}{c.B:X2}";
        int fontHeight = -(int)Math.Round(8 * scale * pixelScale);
        int gap = (int)Math.Round(RtssGapPx * pixelScale);
        var (left, topMargin, right, bottom) = RtssMargins(top ? 2 : 8, gap, gap, scale * pixelScale);
        var bg = Ui.ToastRenderer.Bg;
        string pad = RtssLeftSpacer + " ";
        var text = new System.Text.StringBuilder()
            .Append($"<FNT=Segoe UI Semibold,{fontHeight},600,{RtssZoom}><P{(top ? 2 : 8)}><L6><M={left},{topMargin},{right},{bottom}>")
            .Append($"<C={bg.A:X2}{Hex(bg)}><B=0,0,R8>\b<C>")
            .Append(RtssTopSpacer)
            .Append($"{pad}<S=-62><C={Hex(accent)}>{Clean(caption)}<C><S>");
        // The title wraps like the body (its letters are bigger, so its lines are shorter): a long game name never pushes
        // the time out of "You played ... for 2 hours and 14 minutes".
        foreach (var line in Wrap(Clean(title), NoticeTitleLength))
            text.Append($"\n{pad}<C={Hex(Ui.ToastRenderer.Text)}>{line}<C>");
        foreach (var line in Wrap(Clean(body), NoticeLineLength))
            text.Append($"\n{pad}<S=-80><C={Hex(Ui.ToastRenderer.Muted)}>{line}<C><S>");
        return text.ToString();
    }

    /// <summary>Characters per line of a notice's text in RivaTuner (about the card's width).</summary>
    private const int NoticeLineLength = 44;

    /// <summary>Characters per line of a notice's title in RivaTuner: drawn at full size, against the body's 80%.</summary>
    private const int NoticeTitleLength = 35;

    /// <summary>Splits text into lines of at most <paramref name="max"/> characters, at spaces.</summary>
    private static IEnumerable<string> Wrap(string text, int max)
    {
        var line = new System.Text.StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > max)
            {
                yield return line.ToString();
                line.Clear();
            }
            if (line.Length > 0) line.Append(' ');
            line.Append(word);
        }
        if (line.Length > 0) yield return line.ToString();
    }

#endif

    /// <summary>RTSS draws at this zoom ratio (set by our &lt;FNT&gt; tag): one margin unit is this many screen pixels.</summary>
    private const int RtssZoom = 2;

    /// <summary>Gap between the panel and the screen edges, as for our own window (screen pixels).</summary>
    internal static int RtssGapPx = 16;

    /// <summary>Space between the text and the panel's right edge (screen pixels at size M).</summary>
    internal static int RtssPadPx = 10;

    /// <summary>Space between the text and the panel's bottom edge (screen pixels at size M).</summary>
    internal static int RtssPadBottomPx = 11;

    /// <summary>Starts each line: the panel's left padding (margins can't add it; see RtssMargins).</summary>
    internal static string RtssLeftSpacer = "  ";

    /// <summary>Starts the text: the panel's top padding, as a thin empty line (38% of a line).</summary>
    internal static string RtssTopSpacer = "<S=-38> <S>\n";

    /// <summary>
    /// &lt;M=left,top,right,bottom&gt; for a corner. Measured in RTSS 7.3.7 (sticky corner layers, content-sized):
    /// with W the text width and k the zoom, the layer is W − k(L+R) wide and pinned to its corner; the text
    /// starts at kL from the layer's left and the panel spans from there to W − kR. So left/top margins move
    /// the text and panel together, and right/bottom ones only grow or shrink the panel. Solving for "panel
    /// d from the pinned edges, text at its start, <see cref="RtssPadPx"/> spare at its end":
    /// near edge L = d/k (or −d/k when pinned to the far edge), far edge R = −(d+pad)/k (or (d−pad)/k).
    /// d is <see cref="RtssGapPx"/> in a corner, more for a spot further in (see <see cref="RtssPlace"/>).
    /// Left and top padding come from spacers instead (<see cref="RtssLeftSpacer"/>, <see cref="RtssTopSpacer"/>).
    /// The spacing was tuned to match our own window, and checked across corners, layouts and readings.
    /// </summary>
    /// <remarks>
    /// Centred anchors follow the same rule as a near edge with d the shift from the middle: the layer grows by the
    /// padding and stays centred, so the panel's middle lands d from the screen's (measured: any text width, either way).
    /// </remarks>
    private static (int Left, int Top, int Right, int Bottom) RtssMargins(int anchor, int dx, int dy, double scale)
    {
        int padX = (int)Math.Round(RtssPadPx * scale), padY = (int)Math.Round(RtssPadBottomPx * scale);
        var (left, right) = Axis(OverlayPlacement.Column(anchor) == 2, dx, padX);
        var (top, bottom) = Axis(OverlayPlacement.Row(anchor) == 2, dy, padY);
        return (left, top, right, bottom);

        static (int Near, int Far) Axis(bool pinnedFar, int d, int pad) =>
            pinnedFar ? (-(d / RtssZoom), (d - pad) / RtssZoom) : (d / RtssZoom, -(d + pad) / RtssZoom);
    }

    /// <summary>A unit that starts with a number ("1% low") needs a space after the value; others sit close ("6.9ms" reads as "6.9 ms").</summary>
    private static string UnitText(Cell c) => char.IsDigit(c.Unit[0]) ? " " + c.Unit : c.Unit;


#if RIGSIGHT_APP
    /// <summary>The overlay's size at size M as <see cref="RenderOverlay"/> draws it, in pixels; empty when it would show nothing.</summary>
    public static SizeF OverlaySize(OverlaySettings o, WidgetData data)
    {
        using var f = new OverlayFrame(o, data);
        return f.Rows.Count == 0 ? SizeF.Empty : new SizeF(f.W, f.H);
    }
#endif

    /// <summary>The graph's line: the FPS colour (white in Grayscale, as the readings are).</summary>
    private static Color FrameGraphColor(OverlaySettings o) => o.Grayscale ? OverlayPalette.Text : Fps;

    /// <summary>
    /// The frame time graph's size in RivaTuner's zoomed pixels (as its &lt;P=&gt; positions): the window's 110 × 24 at size
    /// M, times the size and the game's pixels per window pixel (see RtssTextPlaced), over the zoom.
    /// </summary>
    internal static (int Width, int Height) RtssGraphSize(OverlaySettings o, double pixelScale = 1)
    {
        double s = o.Scale * pixelScale;
        return (Math.Max(8, (int)Math.Round(FrameGraphWidth * s / RtssZoom)), Math.Max(4, (int)Math.Round(FrameGraphHeight * s / RtssZoom)));
    }

    /// <summary>
    /// Sample frame times for a picture of the overlay (its page's preview), oldest first: 5 seconds at
    /// <paramref name="frameTimeMs"/>, with the small wobble of a steady game. Never shown as a game's own.
    /// </summary>
    internal static float[] SampleFrameTimes(double frameTimeMs)
    {
        double ms = Math.Clamp(frameTimeMs, 1, FrameGraphTopMs);
        int n = Math.Clamp((int)Math.Round(5000 / ms), 30, FrameTimesKept);
        var times = new float[n];
        for (int i = 0; i < n; i++)
            times[i] = (float)(ms * (1 + 0.05 * Math.Sin(i / 7.0) + 0.03 * ((i * 37 % 11) / 10.0 - 0.5)));
        return times;
    }

    /// <summary>The most frame times the overlay's graph is given (about 5 seconds at 120 fps).</summary>
    internal const int FrameTimesKept = 600;

    /// <summary>
    /// Where the graph's line goes: one point per column of <paramref name="columns"/> (the slowest frame in it, so a hitch
    /// is never averaged away), each as its share of the graph's height (0 at the bottom, 1 at 50 ms), and whether that
    /// column had a frame slower than the top (drawn at the top, with a tick over it).
    /// </summary>
    internal static (float Level, bool Over)[] FrameGraphPoints(IReadOnlyList<float> times, int columns)
    {
        if (times.Count == 0 || columns < 1) return [];
        int n = Math.Min(columns, times.Count);
        var points = new (float, bool)[n];
        for (int c = 0; c < n; c++)
        {
            int from = c * times.Count / n, to = Math.Max(from + 1, (c + 1) * times.Count / n);
            float worst = 0;
            for (int i = from; i < to; i++) worst = Math.Max(worst, times[i]);
            points[c] = (Math.Clamp(worst / FrameGraphTopMs, 0, 1), worst > FrameGraphTopMs);
        }
        return points;
    }

    /// <summary>
    /// The frame time graph in our own window: a faint track (none with no panel, at 0% background: it would be a grey box
    /// over the game), the line in <paramref name="color"/>, a tick over a frame slower than 50 ms.
    /// </summary>
    private static void DrawFrameGraph(Graphics g, float[]? times, float x, float y, Color color, float scale, bool track = true)
    {
        if (track)
        {
            using var path = RoundRect(new RectangleF(x, y, FrameGraphWidth, FrameGraphHeight), 2);
            using var fill = new SolidBrush(Color.FromArgb(15, 255, 255, 255));
            g.FillPath(fill, path);
        }
        var points = FrameGraphPoints(times ?? [], Math.Max(2, (int)(FrameGraphWidth * scale)));
        if (points.Length < 2) return;
        var line = new PointF[points.Length];
        for (int i = 0; i < points.Length; i++)
            line[i] = new PointF(x + FrameGraphWidth * i / (points.Length - 1), y + FrameGraphHeight * (1 - points[i].Level));
        using var pen = new Pen(color, 1.2f) { LineJoin = LineJoin.Round };
        g.DrawLines(pen, line);
        using var tick = new SolidBrush(color);
        for (int i = 0; i < points.Length; i++)
            if (points[i].Over) g.FillRectangle(tick, line[i].X - 1, y - 3, 2, 2);
    }

    /// <summary>Draws the overlay readout. Returns a tiny transparent bitmap when nothing is chosen.</summary>
    public static Bitmap RenderOverlay(OverlaySettings o, WidgetData? data, float scale)
    {
        var d = data ?? new WidgetData();
        using var f = new OverlayFrame(o, d);
        var rows = f.Rows;
        bool line = f.Line;
        float cellGap = f.CellGap, groupGap = f.GroupGap;
        var lines = f.Lines;
        float w = rows.Count == 0 ? 1 : f.W, h = rows.Count == 0 ? 1 : f.H;

        var bmp = new Bitmap(Math.Max(1, (int)Math.Ceiling(w * scale)), Math.Max(1, (int)Math.Ceiling(h * scale)), PixelFormat.Format32bppArgb);
        if (rows.Count == 0) return bmp;
        TextShadow = ShadowFor(o.BackgroundOpacity, lightTheme: false);
        // The readings on their own layer, for their own opacity (see Compose).
        using var content = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(content);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);
        g.ScaleTransform(scale, scale);


        // Every piece of text in a row sits on one baseline, placed so the numbers' capitals are
        // centred in the row (Segoe UI's capitals are 0.7 em tall).
        float labelAscent = Ascent(OverlayLabelPx, f.LabelStyle, false);
        float unitAscent = Ascent(OverlayUnitPx, FontStyle.Regular, false);
        float y = OverlayPad;
        foreach (var l in lines)
        {
            float x = OverlayPad;
            // A taller line (the graph's) keeps its words in its middle.
            float lh = LineHeight(l);
            float baseline = y + lh / 2 + OverlayValuePx * 0.7f / 2;
            foreach (var row in l)
            {
                float cx = x;
                if (row.Label.Length > 0) Text(g, row.Label, OverlayLabelPx, f.LabelStyle, row.LabelColor, cx, baseline - labelAscent);
                cx += line ? f.LabelWidth(row) : f.Indent(row);
                foreach (var cell in row.Cells)
                {
                    Text(g, cell.Value, cell.Px, f.ValueStyle, cell.Color, cx, baseline - Ascent(cell.Px, f.ValueStyle, f.Semibold), semibold: f.Semibold);
                    float vw = Measure(g, cell.Value, cell.Px, f.ValueStyle, semibold: f.Semibold);
                    if (cell.Unit.Length > 0)
                        Text(g, UnitText(cell), OverlayUnitPx, FontStyle.Regular, OverlayPalette.Muted, cx + vw + 2, baseline - unitAscent);
                    cx += f.CellWidth(cell) + cellGap;
                }
                if (row.Graph)
                {
                    DrawFrameGraph(g, d.FrameTimes, cx, GraphTop(y, lh), FrameGraphColor(o), scale, track: o.BackgroundOpacity > 0);
                    cx += FrameGraphWidth + cellGap;
                }
                x = cx - cellGap + groupGap;
            }
            y += lh;
        }
        using (var final = Graphics.FromImage(bmp))
        using (var panel = RoundRect(new RectangleF(0.5f, 0.5f, w - 1, h - 1), 10))
            Compose(final, content, panel, scale, Color.FromArgb(OverlayPanelAlpha, 8, 10, 14), Color.FromArgb(30, 255, 255, 255),
                o.BackgroundOpacity, o.ContentOpacity);
        return bmp;
    }
}
