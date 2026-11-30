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
    private sealed record OverlayRow(string Label, Color LabelColor, List<Cell> Cells, bool Sensor = false);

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

    private static List<OverlayRow> OverlayRows(OverlaySettings o, WidgetData d)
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
        if (game.Count > 0) rows.Add(new("FPS", Fps, game));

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
        var rows = OverlayRows(o, data ?? new WidgetData());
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
            $"<FNT=Segoe UI Semibold,{fontHeight},600,{RtssZoom}>" +              // our font instead of RivaTuner's default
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

    internal static string RtssTextPlaced(OverlaySettings o, WidgetData? data, Size? screen = null)
    {
        var rows = OverlayRows(o, data ?? new WidgetData());
        if (rows.Count == 0) return "";
        int textAlpha = Math.Max(1, (int)Math.Round(255 * o.ContentOpacity));
        string Hex(Color c) => textAlpha >= 255 ? $"{c.R:X2}{c.G:X2}{c.B:X2}" : $"{textAlpha:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        // RivaTuner draws its own text: no charging bolt there (RigSight draws it, see BoltMark).
        static string Clean(string text) => text.Replace("<", "").Replace(">", "").Replace(BoltMark.ToString(), "");
        bool line = o.Layout == OverlayLayout.Line;

        // The window's own measures and size (see RenderOverlay), at size M.
        using var probe = new Bitmap(1, 1);
        using var mg = Graphics.FromImage(probe);
        float LabelWidth(OverlayRow r) => r.Label.Length == 0 ? 0 : Math.Max(OverlayLabelWidth, Measure(mg, r.Label, OverlayLabelPx, FontStyle.Bold) + 8);
        float CellWidth(Cell c) =>
            Math.Max(Measure(mg, c.Template, c.Px, FontStyle.Bold, semibold: true), Measure(mg, c.Value, c.Px, FontStyle.Bold, semibold: true))
            + (c.Unit.Length > 0 ? 2 + Measure(mg, UnitText(c), OverlayUnitPx, FontStyle.Regular) : 0);
        var (cellGap, groupGap) = OverlayGaps(o.Gap, o.GapPx);
        float RowWidth(OverlayRow r) => LabelWidth(r) + r.Cells.Sum(CellWidth) + cellGap * (r.Cells.Count - 1);
        float labelColumn = rows.Max(LabelWidth);
        float Indent(OverlayRow r) => r.Label.Length == 0 ? 0 : labelColumn;
        var lines = OverlayLines(rows, line);
        float w = line ? OverlayPad * 2 + lines.Max(l => l.Sum(RowWidth) + groupGap * (l.Count - 1))
                       : OverlayPad * 2 + rows.Max(r => Indent(r) + RowWidth(r) - LabelWidth(r));
        float h = OverlayPad * 2 + OverlayRowHeight * (line ? lines.Count : rows.Count);

        // Where the window would be on the game's screen, in its pixels; RivaTuner's positions are from the screen's
        // corner, in zoomed pixels.
        var size = screen ?? new Size(1920, 1080);
        double s = o.Scale;
        var (left, top) = OverlayPlacement.Place(OverlayPlacement.AnchorOf(o), o.OffsetX, o.OffsetY, size.Width, size.Height, w * s, h * s, RtssGapPx,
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
        var text = new System.Text.StringBuilder($"<FNT=Segoe UI Semibold,{fontHeight},600,{RtssZoom}><L0>");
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
            foreach (var row in l)
            {
                float cx = x;
                if (row.Label.Length > 0) text.Append(At(cx, y + LabelTop)).Append($"<S=-73><C={Hex(row.LabelColor)}>{Clean(row.Label)}<C><S>");
                cx += line ? LabelWidth(row) : Indent(row);
                foreach (var cell in row.Cells)
                {
                    string unit = cell.Unit.Length == 0 ? "" : (char.IsLetterOrDigit(cell.Unit[0]) || cell.Unit[0] == '/' ? " " : "") + Clean(cell.Unit);
                    text.Append(At(cx, y + ValueTop)).Append($"<C={Hex(cell.Color)}>{(cell.Px < OverlayValuePx ? $"<S=-85>{Clean(cell.Value)}<S>" : Clean(cell.Value))}<C>");
                    if (unit.Length > 0) text.Append($"<S=-72><C={Hex(OverlayPalette.Muted)}>{unit}<C><S>");
                    cx += CellWidth(cell) + cellGap;
                }
                x = cx - cellGap + groupGap;
            }
            y += OverlayRowHeight;
        }
        // The bottom-right mark last, then a backspace: RivaTuner adds a line after the text unless it ends on one.
        return text.Append(At(w - MarkWidth, h - MarkHeight)).Append(Mark).Append('\b').ToString();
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
    public static string RtssNoticeText(string caption, Color accent, string title, string body, bool top, double scale)
    {
        // RivaTuner draws its own text: no charging bolt there (RigSight draws it, see BoltMark).
        static string Clean(string text) => text.Replace("<", "").Replace(">", "").Replace(BoltMark.ToString(), "");
        static string Hex(Color c) => $"{c.R:X2}{c.G:X2}{c.B:X2}";
        int fontHeight = -(int)Math.Round(8 * scale);
        var (left, topMargin, right, bottom) = RtssMargins(top ? 2 : 8, RtssGapPx, RtssGapPx, scale);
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
        var rows = OverlayRows(o, data);
        if (rows.Count == 0) return SizeF.Empty;
        using var probe = new Bitmap(1, 1);
        using var mg = Graphics.FromImage(probe);
        float LabelWidth(OverlayRow r) => r.Label.Length == 0 ? 0 : Math.Max(OverlayLabelWidth, Measure(mg, r.Label, OverlayLabelPx, FontStyle.Bold) + 8);
        float CellWidth(Cell c) =>
            Math.Max(Measure(mg, c.Template, c.Px, FontStyle.Bold, semibold: true), Measure(mg, c.Value, c.Px, FontStyle.Bold, semibold: true))
            + (c.Unit.Length > 0 ? 2 + Measure(mg, UnitText(c), OverlayUnitPx, FontStyle.Regular) : 0);
        var (cellGap, groupGap) = OverlayGaps(o.Gap, o.GapPx);
        float RowWidth(OverlayRow r) => LabelWidth(r) + r.Cells.Sum(CellWidth) + cellGap * (r.Cells.Count - 1);
        float labelColumn = rows.Max(LabelWidth);
        bool line = o.Layout == OverlayLayout.Line;
        var lines = OverlayLines(rows, line);
        return new SizeF(OverlayPad * 2 + (line ? lines.Max(l => l.Sum(RowWidth) + groupGap * (l.Count - 1))
                : rows.Max(r => (r.Label.Length == 0 ? 0 : labelColumn) + RowWidth(r) - LabelWidth(r))),
            OverlayPad * 2 + OverlayRowHeight * lines.Count);
    }
#endif

    /// <summary>Draws the overlay readout. Returns a tiny transparent bitmap when nothing is chosen.</summary>
    public static Bitmap RenderOverlay(OverlaySettings o, WidgetData? data, float scale)
    {
        var d = data ?? new WidgetData();
        var rows = OverlayRows(o, d);
        bool line = o.Layout == OverlayLayout.Line;

        using var probe = new Bitmap(1, 1);
        using var mg = Graphics.FromImage(probe);
        float LabelWidth(OverlayRow r) => r.Label.Length == 0 ? 0
            : Math.Max(OverlayLabelWidth, Measure(mg, r.Label, OverlayLabelPx, FontStyle.Bold) + 8);
        float CellWidth(Cell c) =>
            Math.Max(Measure(mg, c.Template, c.Px, FontStyle.Bold, semibold: true), Measure(mg, c.Value, c.Px, FontStyle.Bold, semibold: true))
            + (c.Unit.Length > 0 ? 2 + Measure(mg, UnitText(c), OverlayUnitPx, FontStyle.Regular) : 0);
        var (cellGap, groupGap) = OverlayGaps(o.Gap, o.GapPx);
        float RowWidth(OverlayRow r) => LabelWidth(r) + r.Cells.Sum(CellWidth) + cellGap * (r.Cells.Count - 1);

        // In rows, labels share one column so the numbers line up. The unlabelled last row starts at the edge.
        float labelColumn = rows.Count > 0 ? rows.Max(LabelWidth) : 0;
        float Indent(OverlayRow r) => r.Label.Length == 0 ? 0 : labelColumn;
        var lines = OverlayLines(rows, line);
        float w, h;
        if (rows.Count == 0) { w = 1; h = 1; }
        else if (line)
        {
            w = OverlayPad * 2 + lines.Max(l => l.Sum(RowWidth) + groupGap * (l.Count - 1));
            h = OverlayPad * 2 + OverlayRowHeight * lines.Count;
        }
        else
        {
            w = OverlayPad * 2 + rows.Max(r => Indent(r) + RowWidth(r) - LabelWidth(r));
            h = OverlayPad * 2 + OverlayRowHeight * rows.Count;
        }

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
        float labelAscent = Ascent(OverlayLabelPx, FontStyle.Bold, false);
        float unitAscent = Ascent(OverlayUnitPx, FontStyle.Regular, false);
        float y = OverlayPad;
        foreach (var l in lines)
        {
            float x = OverlayPad;
            float baseline = y + OverlayRowHeight / 2 + OverlayValuePx * 0.7f / 2;
            foreach (var row in l)
            {
                float cx = x;
                if (row.Label.Length > 0) Text(g, row.Label, OverlayLabelPx, FontStyle.Bold, row.LabelColor, cx, baseline - labelAscent);
                cx += line ? LabelWidth(row) : Indent(row);
                foreach (var cell in row.Cells)
                {
                    Text(g, cell.Value, cell.Px, FontStyle.Bold, cell.Color, cx, baseline - Ascent(cell.Px, FontStyle.Bold, true), semibold: true);
                    float vw = Measure(g, cell.Value, cell.Px, FontStyle.Bold, semibold: true);
                    if (cell.Unit.Length > 0)
                        Text(g, UnitText(cell), OverlayUnitPx, FontStyle.Regular, OverlayPalette.Muted, cx + vw + 2, baseline - unitAscent);
                    cx += CellWidth(cell) + cellGap;
                }
                x = cx - cellGap + groupGap;
            }
            y += OverlayRowHeight;
        }
        using (var final = Graphics.FromImage(bmp))
        using (var panel = RoundRect(new RectangleF(0.5f, 0.5f, w - 1, h - 1), 10))
            Compose(final, content, panel, scale, Color.FromArgb(OverlayPanelAlpha, 8, 10, 14), Color.FromArgb(30, 255, 255, 255),
                o.BackgroundOpacity, o.ContentOpacity);
        return bmp;
    }
}
