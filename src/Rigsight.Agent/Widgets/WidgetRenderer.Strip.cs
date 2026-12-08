using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using Rigsight.Core;
using Rigsight.Core.Settings;

#if RIGSIGHT_APP
// Linked into the app for the Taskbar page's preview, in a namespace of its own there (the tests see both assemblies).
namespace Rigsight.TaskbarDrawing;
#else
namespace Rigsight.Agent.Widgets;
#endif

/// <summary>
/// One reading on the taskbar strip, as drawn: "56°" in its colour, the word under it ("VRAM"), and the widest text its
/// place is kept for ("88°"), so it doesn't move the strip each time a digit comes or goes. Its look (see
/// <see cref="TrayLook"/>) with what it needs: a graph of its last minutes, or how full it is (0 to 1); its tile's colour
/// (null: no tile). <see cref="More"/>: the "+N" place for readings waiting for room.
/// </summary>
/// <remarks>Since 1.3: <see cref="Second"/>, the upload speed beside a download (Down and up), with its graph
/// (<see cref="Graph2"/>, the mirrored graph's lower half); <see cref="Cores"/>, each core's load 0 to 1 (Each core).
/// Since 1.27 the ring with its number (<see cref="TrayLook.RingNumber"/>): <see cref="Paired"/> when it leads a pair on one
/// tile, its partner's number then in <see cref="Second"/> (in <see cref="SecondColor"/>) beside the ring over the pair's word;
/// for both speeds <see cref="Fill2"/>, how far the upload's inner arc goes; <see cref="Arc"/>, the ring's colour. Both speeds
/// show both in every look (1.27): <see cref="Second"/> without <see cref="Paired"/> is drawn as Down and up, beside its
/// mirrored graph (<see cref="Graph2"/>, in the look's style). <see cref="Steps"/>: blocks a step each (a battery that
/// reports only a level), <see cref="Fill"/> then the part of them lit.</remarks>
internal readonly record struct StripValue(string Text, Color Color, string Label = "", string Reserve = "", StripGraph? Graph = null, Color? LabelColor = null,
    TrayLook Look = TrayLook.Number, float Fill = 0, Color? Tile = null, bool More = false, string Second = "", string SecondReserve = "",
    StripGraph? Graph2 = null, float[]? Cores = null, bool Behind = false, string? Icon = null, bool IconBeside = false,
    bool Paired = false, Color? SecondColor = null, float Fill2 = 0, Color? Arc = null, int Steps = 0)
{
    /// <summary>Both speeds in one reading: the download and the upload, each after its arrow, in every look.</summary>
    public bool Speeds => !Paired && !More && Second.Length > 0;
}

/// <summary>
/// A reading's graph of the last minutes, filled in behind its number and word (as taskbar-monitor draws them): its points, each across (time, 0 = the
/// oldest kept, 1 = now) and up (0 = the graph's bottom, 1 = its top; NaN where there was no reading), in its colour.
/// </summary>
internal sealed record StripGraph(IReadOnlyList<PointF> Points, Color Color);

/// <summary>A part on the taskbar strip: its readings side by side, each with its word under it in the part's colour.</summary>
internal sealed record StripCell(string Name, Color NameColor, IReadOnlyList<StripValue> Values);

/// <summary>A reading in two rows: its word ("CPU", or "C") in its colour, its number in its colour, and the widest it's been ("88°").</summary>
internal readonly record struct TwoRowLine(string Label, Color LabelColor, string Text, Color Color, string Reserve = "", string? Icon = null);

/// <summary>A column in two rows: one reading or two, stacked, on its tile (null: none).</summary>
internal sealed record TwoRowColumn(IReadOnlyList<TwoRowLine> Lines, Color? Tile);

/// <summary>
/// How the strip is laid out: on tiles or not, how much room (see <see cref="TrayWidth"/>), and on a light taskbar (the
/// ink of tracks and unlit blocks).
/// </summary>
internal readonly record struct StripLook(bool Tiles, TrayWidth Width, bool Light, TrayGap Room = TrayGap.Normal)
{

    /// <summary>
    /// Room inside a tile on each side, between readings sharing a spot, and between spots (at 96 dpi): the last as the
    /// width has it, or as the person set the room between readings (very close, closer, further apart).
    /// </summary>
    public (float Pad, float Inner, float Gap) Spacing
    {
        get
        {
            var (pad, inner, gap) = Tiles
                ? Width switch { TrayWidth.Compact => (3f, 2f, 6f), TrayWidth.Roomy => (6f, 4f, 10f), _ => (5f, 3f, 8f) }
                : Width == TrayWidth.Compact ? (0f, 5f, 12f) : (0f, 7f, 16f);
            gap = Room switch
            {
                TrayGap.None => Tiles ? 2 : 6,
                TrayGap.Small => Tiles ? 4 : 10,
                TrayGap.Large => gap * 1.75f,
                _ => gap,
            };
            return (pad, Math.Min(inner, gap), gap);
        }
    }
}

/// <summary>The taskbar strip (see TaskbarStrip): readings drawn like the taskbar's clock, on nothing or on tiles.</summary>
internal static partial class WidgetRenderer
{
    /// <summary>Below this height (at 96 dpi) a word doesn't fit under the numbers: the part's name goes before them, on one line.</summary>
    internal const float StripTwoLineHeight = 36;

    /// <summary>The blank a strip or two rows leaves at each end (at 96 dpi), counted in the room between runs so every tile is as far from the next.</summary>
    internal const float StripEdge = 4;

    /// <summary>A graph's least width on the strip (at 96 dpi): room for two minutes' shape behind its number.</summary>
    internal const float StripGraphWidth = 38;

    /// <summary>The widest a graph gets (at 96 dpi), on the widest taskbars.</summary>
    internal const float StripGraphMaxWidth = 76;

    /// <summary>
    /// A graph's width (at 96 dpi) on a taskbar <paramref name="barWidth"/> pixels wide at <paramref name="scale"/>:
    /// the least on a 1920 taskbar and narrower, wider in step with a wider one (a 2560 gets about 51, an ultrawide
    /// 3440 about 68), so a wide screen's room shows more of the two minutes.
    /// </summary>
    internal static float StripGraphWidthFor(int barWidth, float scale)
    {
        float logical = barWidth / Math.Max(scale, 0.5f);
        return Math.Clamp(StripGraphWidth * logical / 1920f, StripGraphWidth, StripGraphMaxWidth);
    }

    /// <summary>
    /// The graph's width (at 96 dpi) for a <see cref="TrayWidth"/>: Standard as <see cref="StripGraphWidthFor"/>; Compact
    /// none of its own (a graph as wide as its words); Roomy half as wide again, at most 96.
    /// </summary>
    internal static float StripGraphWidthFor(int barWidth, float scale, TrayWidth width) => width switch
    {
        TrayWidth.Compact => 0,
        TrayWidth.Roomy => Math.Min(StripGraphWidthFor(barWidth, scale) * 1.5f, 96),
        _ => StripGraphWidthFor(barWidth, scale),
    };

    /// <summary>How far from the top edge the numbers sit (at 96 dpi) on a strip with a graph.</summary>
    internal const float StripGraphTextTop = 1;

    /// <summary>A ring's size (at 96 dpi), beside its number.</summary>
    private const float StripRing = 26;

    /// <summary>How strong a graph's fill is (of 255): plainly there, the white number still clear over it.</summary>
    internal const int GraphFillAlpha = 90;

    /// <summary>
    /// A line of text's place snapped to whole pixels: its start, and its baseline (the top moved so the baseline lands
    /// on a pixel). Text between pixels is smeared over two rows of them, softer than Windows' own beside it (1.3).
    /// </summary>
    private static (float X, float Y) Snap(Font font, float x, float top) => (MathF.Round(x), MathF.Round(top + Ascent(font)) - Ascent(font));

    /// <summary>From a line's top to its baseline, as DrawString places it with the typographic format.</summary>
    private static float Ascent(Font font) =>
        font.Size * font.FontFamily.GetCellAscent(font.Style) / font.FontFamily.GetEmHeight(font.Style);

    /// <summary>How tall the digits stand (Segoe UI's are seven tenths of the font's size): what is centred, not the line.</summary>
    private static float DigitHeight(Font font) => font.Size * 0.7f;

    /// <summary>A reading's look as drawn: one given a graph but no look of its own draws it filled (as before looks).</summary>
    private static TrayLook LookOf(StripValue v) => v.Look == TrayLook.Number && v.Graph is not null ? TrayLook.Area : v.Look;

    /// <summary>The most cores Each core draws (more would be too narrow to tell apart).</summary>
    private const int MaxCores = 16;

    /// <summary>
    /// The strip at <paramref name="height"/> pixels (the taskbar's) and <paramref name="scale"/> (its DPI / 96): each
    /// reading over its word, like the clock's time over its date, the part's name under its first ("CPU") and a
    /// short one under the rest ("Load"), all bold in the part's colour (the colour groups them: a quieter word only
    /// looked faded at taskbar size); on a short taskbar, "CPU 48° 7%" on one line. Each reading on a tile of its own
    /// when <paramref name="look"/> has tiles, and its look drawn under its number (never over it).
    /// <paramref name="cells"/>' right edges come back (for tooltips). Transparent but for the text and tiles, with an
    /// all-but-invisible background so clicks between the letters still land on it.
    /// </summary>
    public static Bitmap RenderStrip(IReadOnlyList<StripCell> cells, int height, float scale, out float[] edges, float graphWide = StripGraphWidth, StripLook look = default) =>
        RenderStrip(cells, height, scale, out edges, out _, graphWide, look);

    /// <summary>As above, with each reading's right edge within its part too (<paramref name="valueEdges"/>), for clicks.</summary>
    public static Bitmap RenderStrip(IReadOnlyList<StripCell> cells, int height, float scale, out float[] edges, out float[][] valueEdges, float graphWide = StripGraphWidth,
        StripLook look = default)
    {
        using var layout = new StripLayout(cells, height, scale, graphWide, look);
        edges = layout.Edges;
        valueEdges = layout.ValueEdges;
        var bmp = new Bitmap(layout.Width, Math.Max(1, height), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        using (var catcher = new SolidBrush(Color.FromArgb(1, 0, 0, 0))) g.FillRectangle(catcher, 0, 0, layout.Width, height);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        // Its smoothing at the strongest contrast (0; the default is 4): the strokes read sharper beside Windows' own text (1.3).
        g.TextContrast = 0;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        layout.Draw(g);
        return bmp;
    }

    /// <summary>The strip's width in pixels, as <see cref="RenderStrip"/> would draw it (to fit it before drawing).</summary>
    public static int MeasureStrip(IReadOnlyList<StripCell> cells, int height, float scale, float graphWide, StripLook look)
    {
        using var layout = new StripLayout(cells, height, scale, graphWide, look);
        return layout.Width;
    }

    /// <summary>
    /// Where everything on the strip goes, worked out once for measuring and for drawing. Since 1.3 nothing is drawn on
    /// top of the text: each reading is its text (its number over its word, or on one line its word then its number),
    /// with its look beside it (a ring, a pie, cores or a level meter on its left; a graph on its right) or under it
    /// (blocks), and its tile is as wide as what it holds. Text is left-aligned in a place kept as wide as the widest it
    /// has been, so a digit more or less moves nothing.
    /// </summary>
    /// <summary>
    /// The words' font (2026-11-20, the user: the text "looks broken"): Windows 11's own taskbar font, Segoe UI Variable Text
    /// Semibold, at <paramref name="variable"/> px, drawn for small sizes; at 100% Segoe UI Bold's 9.5 px ran letters together
    /// ("G3"). Where it isn't installed (Windows 10), Segoe UI Bold at <paramref name="old"/> px, as before.
    /// </summary>
    private static Font NameFont(float old, float variable, float scale) =>
        HasVariableText ? new Font(VariableText!, variable * scale, FontStyle.Regular, GraphicsUnit.Pixel)
        : new Font("Segoe UI", old * scale, FontStyle.Bold, GraphicsUnit.Pixel);

    private static readonly FontFamily? VariableText = FontFamily.Families.FirstOrDefault(f => f.Name == "Segoe UI Variable Text Semibold");
    private static bool HasVariableText => VariableText is not null;

    private sealed class StripLayout : IDisposable
    {
        private readonly IReadOnlyList<StripCell> _cells;
        private readonly int _height;
        private readonly float _scale, _pad, _gap, _inner, _tilePad, _graphWidth;
        private readonly StripLook _look;
        private readonly bool _twoLines;
        private readonly FontFamily _valueFamily = new("Segoe UI Semibold"), _nameFamily = new("Segoe UI");
        private readonly Font _valueFont, _nameFont, _bigFont;

        /// <summary>
        /// The number inside a ring or a gauge (1.27): 11 px on two lines, 9.5 on one; three digits ("100") a size smaller; and
        /// a gauge's name. Made only when a reading has one of those looks (most strips have none).
        /// </summary>
        private Font? _innerFont, _innerSmallFont, _gaugeNameFont;
        private Font InnerFont => _innerFont ??= new Font(_valueFamily, (_twoLines ? 11f : 9.5f) * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
        private Font InnerSmallFont => _innerSmallFont ??= new Font(_valueFamily, (_twoLines ? 10f : 8.5f) * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
        private Font GaugeNameFont => _gaugeNameFont ??= NameFont(8.5f, 9.5f, _scale);
        private readonly StringFormat _format = StringFormat.GenericTypographic;
        private readonly Bitmap _measuring = new(1, 1);
        private readonly Graphics _mg;
        private readonly Room[][] _rooms;
        private readonly float[] _widths;

        /// <summary>
        /// A reading's room: its look on the left, its text, its look on the right (0: none), the gap beside a look, and
        /// room of its own inside its tile on each side past the tile's padding (the ring with its number, a gauge, a column).
        /// </summary>
        private readonly record struct Room(float Left, float Text, float Right, float Gap, float Edge = 0)
        {
            public float Width => 2 * Edge + Left + (Left > 0 ? Gap : 0) + Text + (Right > 0 ? Gap : 0) + Right;
        }

        public int Width { get; }
        public float[] Edges { get; }

        /// <summary>Each reading's right edge within its part (the last: the part's own edge, see <see cref="Edges"/>).</summary>
        public float[][] ValueEdges { get; }

        public StripLayout(IReadOnlyList<StripCell> cells, int height, float scale, float graphWide, StripLook look)
        {
            _cells = cells;
            _height = height;
            _scale = scale;
            _look = look;
            _valueFont = new Font(_valueFamily, 12f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            _nameFont = NameFont(9.5f, 10.5f, scale);
            // Big number: a third bigger on a usual taskbar; on a short one as big as still leaves room above and below.
            _bigFont = new Font(_valueFamily, Math.Min(16f * scale, Math.Max(12f * scale, (height - 10 * scale) * 0.75f)), FontStyle.Regular, GraphicsUnit.Pixel);
            _mg = Graphics.FromImage(_measuring);
            _twoLines = height >= StripTwoLineHeight * scale;
            var (tilePad, inner, gap) = look.Spacing;
            _pad = StripEdge * scale;
            _gap = gap * scale;
            _inner = inner * scale;
            _tilePad = tilePad * scale;
            // A graph keeps a width of its own beside the text (Compact: a narrow one, never none).
            _graphWidth = Math.Max(graphWide, 24) * scale;
            _rooms = [.. cells.Select(c => c.Values.Select(RoomOf).ToArray())];
            // A ring leading a pair is one reading to a click (its card shows both): no edges within it.
            _widths = [.. cells.Select((c, k) => _rooms[k].Sum(r => r.Width) + 2 * _tilePad * c.Values.Count + _inner * Math.Max(0, c.Values.Count - 1))];
            // Exactly its pad past its last tile, which sits on whole pixels: rounding the whole up left a stray pixel at its
            // end, so the room to the next run was a pixel more than between its own tiles (the user: "slight different spacing").
            Width = Math.Max(1, (int)MathF.Round(_pad + _widths.Sum() + _gap * Math.Max(0, cells.Count - 1)) + (int)MathF.Round(_pad));
            Edges = new float[cells.Count];
            ValueEdges = new float[cells.Count][];
            float x = _pad;
            for (int k = 0; k < cells.Count; k++)
            {
                // Each reading's right edge too (halfway to the next of its part): a click opens the card of the one under it.
                // A ring leading a pair (1.27) holds two readings in one: none, so a click opens both.
                ValueEdges[k] = cells[k].Values.Any(v => v.Paired) ? [] : new float[cells[k].Values.Count];
                float vx = x;
                for (int i = 0; i < cells[k].Values.Count && ValueEdges[k].Length > 0; i++)
                {
                    vx += _rooms[k][i].Width + 2 * _tilePad;
                    ValueEdges[k][i] = i == cells[k].Values.Count - 1 ? float.MaxValue : vx + _inner / 2;
                    vx += _inner;
                }
                x += _widths[k];
                Edges[k] = k == cells.Count - 1 ? Width : x + _gap / 2; // halfway to the next; the last, to the end
                x += _gap;
            }
        }

        private float TextWidth(string text, Font font)
        {
            // A charging device's number carries its bolt (see BoltMark): the digits' width and the bolt's.
            var (digits, bolt) = SplitBolt(text);
            float width = digits.Length == 0 ? 0 : DirectWriteText.Width(digits, font) ?? _mg.MeasureString(digits, font, PointF.Empty, _format).Width;
            return bolt ? width + BoltWidth(font.Size) : width;
        }

        /// <summary>A text's place: as wide as it is now or as the widest it's been (<paramref name="reserve"/>).</summary>
        private float Slot(string text, string reserve, Font font) => Math.Max(TextWidth(text, font), TextWidth(reserve, font));

        /// <summary>The room between a look and the text, and between a word and its number on one line.</summary>
        private float LookGap => (_twoLines ? 6 : 5) * _scale;

        private float RingSize => Math.Min(StripRing * _scale, _height - 14 * _scale);

        /// <summary>A level meter's width, beside the text.</summary>
        private float MeterWidth => 5 * _scale;

        /// <summary>An arrow before a speed (Down and up), and the gap after it.</summary>
        private float ArrowWidth => 7 * _scale;

        /// <summary>Each core's thin bar and the gaps between them (narrower bars when there are many).</summary>
        private (float Bar, float Gap) CoreBar(StripValue v) => (v.Cores?.Length ?? 8) > 8 ? (2 * _scale, 1 * _scale) : (3 * _scale, 1.5f * _scale);

        private float CoresWidth(StripValue v)
        {
            int n = Math.Clamp(v.Cores?.Length ?? 8, 1, MaxCores);
            var (bar, gap) = CoreBar(v);
            return n * bar + (n - 1) * gap;
        }

        /// <summary>The look as drawn: Number and spark is a line graph beside the number now.</summary>
        private static TrayLook Shown(StripValue v) => v.More ? TrayLook.Number : LookOf(v) == TrayLook.Spark ? TrayLook.Line : LookOf(v);

        /// <summary>A reading's text: two lines, its number over its word; one line, its word then its number.</summary>
        private float TextOf(StripValue v)
        {
            var look = Shown(v);
            if (look == TrayLook.Big)
            {
                // A big number sits centred on its tile: the room round its ink an even number of pixels, so it splits
                // evenly left and right (11 spare pixels made 5 and 6; the user: "is this properly at center?").
                float room = Slot(v.Text, v.Reserve, _bigFont);
                if (DirectWriteText.InkPixels(v.Text, _bigFont) is int ink)
                {
                    int tile = (int)MathF.Round(room + 2 * _tilePad);
                    if ((tile - ink) % 2 != 0) room += 1;
                }
                return room;
            }
            float number = Slot(v.Text, v.Reserve, _valueFont);
            if (look == TrayLook.DownUp || v.Speeds)
            {
                float second = Slot(v.Second, v.SecondReserve, _valueFont), arrow = ArrowWidth + 4 * _scale;
                return _twoLines ? arrow + Math.Max(number, second) : arrow + number + LookGap + arrow + second;
            }
            // Its part's icon in place of its word (2026-11-20): under the number, or beside it (on one line, always beside).
            if (v.Icon is { } icon)
            {
                float iconWidth = PartIconWidth(icon, IconHeight);
                float withIcon = !IconBeside(v, look) ? Math.Max(number, iconWidth) : iconWidth + LookGap + number;
                return look == TrayLook.Blocks ? Math.Max(withIcon, 48 * _scale) : withIcon;
            }
            float word = TextWidth(v.Label, _nameFont);
            float text = _twoLines ? Math.Max(number, word) : (word > 0 ? word + LookGap : 0) + number;
            // Ten blocks need room to be told apart: under a short number ("7%") the place is a little wider.
            return look == TrayLook.Blocks ? Math.Max(text, 48 * _scale) : text;
        }

        /// <summary>A part's icon's height: 13 px at 100%, the size it's drawn for (11 on a short taskbar's one line).</summary>
        private float IconHeight => PartIconHeight(_height >= 44 * _scale ? 13 : 11, _scale);

        /// <summary>Its icon beside its number: picked so with the number on its own, or on one line, where there's no room under.</summary>
        private bool IconBeside(StripValue v, TrayLook look) => !_twoLines || (v.IconBeside && look == TrayLook.Number);

        private Room RoomOf(StripValue v)
        {
            var look = Shown(v);
            if (look == TrayLook.RingNumber)
            {
                // The ring leads; beside it both speeds, or its partner's number over the pair's word, or its name alone.
                float text = v.Paired ? PairText(v)
                    : v.Second.Length > 0 ? TextOf(v with { Look = TrayLook.DownUp })
                    : TextWidth(v.Label, _nameFont);
                return new Room(RingNumberSize, text, 0, text > 0 ? RingNumberGap : 0, _look.Tiles && _twoLines ? 3 * _scale : 0);
            }
            if (look == TrayLook.Gauge)
            {
                // The gauge alone on its tile, its name under it (on two lines) as wide as it needs.
                float name = _twoLines ? TextWidth(v.Label, GaugeNameFont) : 0;
                return new Room(Math.Max(Gauge.Size, name), 0, 0, 0, _look.Tiles ? _scale : 0);
            }
            if (look == TrayLook.Column) return new Room(ColumnWidth, TextOf(v), 0, LookGap, _look.Tiles ? 2 * _scale : 0);
            float left = look switch
            {
                TrayLook.Ring or TrayLook.Half or TrayLook.Pie => RingSize,
                TrayLook.Cores => CoresWidth(v),
                TrayLook.Level => MeterWidth,
                _ => 0,
            };
            bool graphed = look is TrayLook.Area or TrayLook.Line or TrayLook.Bars or TrayLook.Mirror;
            // Behind its name (1.2's way, the reading's own choice): no room beside, the tile as wide as the graph or the text.
            if (graphed && v.Behind) return new Room(left, Math.Max(TextOf(v), _graphWidth), 0, LookGap);
            float right = graphed ? _graphWidth : 0;
            return new Room(left, TextOf(v), right, LookGap);
        }

        /// <summary>The ring with its number (1.27): 26 px on two lines (as the ring), 22 on one, never past the bar.</summary>
        private float RingNumberSize => _twoLines ? Math.Min(26 * _scale, _height - 14 * _scale) : Math.Min(22 * _scale, _height - 10 * _scale);

        /// <summary>From the ring with its number to its words: 7 px on two lines, 5 on one.</summary>
        private float RingNumberGap => (_twoLines ? 7 : 5) * _scale;

        /// <summary>
        /// A gauge's size (1.27) and where it sits, fitted to the room inside its tile (2 px clear of its edges) or, without a
        /// tile, clear of one bar's outline (7 px from the top and bottom): 32 px on a usual taskbar with its name under it,
        /// 24 on one line, smaller where that doesn't fit (a 40 px taskbar, one bar). <see cref="GaugeFit.Down"/>: from the
        /// tile's middle to the gauge's; <see cref="GaugeFit.Name"/>: from the gauge's middle to its name's baseline. What's
        /// centred is what's seen: the arc's top to the name (two lines), or to the arc's open ends (one line).
        /// </summary>
        private readonly record struct GaugeFit(float Size, float Stroke, float Down, float Name);

        private GaugeFit Gauge
        {
            get
            {
                float room = _look.Tiles ? _height - 2 * TileMargin - 4 * _scale : _height - 14 * _scale;
                float stroke = (_twoLines ? 2.8f : 2.4f) * _scale;
                if (_twoLines)
                {
                    // The name's baseline a little under the arc's circle (in its open bottom), a pixel kept under it.
                    float drop = 1.5f * _scale, d = Math.Max(12 * _scale, Math.Min(32 * _scale, room - drop - _scale));
                    float seen = d + drop + _scale;
                    return new GaugeFit(d, stroke, d / 2 - seen / 2, d / 2 + drop);
                }
                // One line: the arc's open ends are 0.41 of the way down from its middle (228°, the gap at the bottom).
                const float ends = 0.407f;
                float size = Math.Max(10 * _scale, Math.Min(24 * _scale, (room - stroke / 2) / (0.5f + ends / 2)));
                float shown = size / 2 * (1 + ends) + stroke / 2;
                return new GaugeFit(size, stroke, size / 2 - shown / 2, 0);
            }
        }

        /// <summary>A column's width (1.27): a thin upright bar beside the number.</summary>
        private float ColumnWidth => 4 * _scale;

        /// <summary>The words beside a ring leading a pair: its partner's number over the pair's word, or on one line the word then the number.</summary>
        private float PairText(StripValue v)
        {
            float number = Slot(v.Second, v.SecondReserve, _valueFont), word = TextWidth(v.Label, _nameFont);
            return _twoLines ? Math.Max(number, word) : (word > 0 ? word + LookGap : 0) + number;
        }

        /// <summary>Blocks under the text: 6 px tall at 100% (4 on a 40 px taskbar), a little apart from it.</summary>
        private float BlocksHeight => (_height >= 44 * _scale ? 5 : 4) * _scale;
        private float BlocksGap => 3 * _scale;

        /// <summary>
        /// The tile's margin from the top and bottom of its height: 4 px; 2 when the reading is shorter than a usual
        /// taskbar on two lines (Medium, and Large's bigger text), so its tile has the room its two lines need.
        /// </summary>
        private float TileMargin => !_look.Tiles ? 0 : _twoLines && _height < 44 * _scale ? 2 * _scale : 4 * _scale;

        /// <summary>The least room kept above and below the text inside its tile (the text never touches its edges).</summary>
        private float TextPad => 4 * _scale;

        public void Draw(Graphics g)
        {
            float tileTop = TileMargin, tileHeight = _height - 2 * tileTop, middle = tileTop + tileHeight / 2;
            var ink = _look.Light ? Color.Black : Color.White;
            float valueHeight = _valueFont.GetHeight(g);
            float x = _pad;
            for (int k = 0; k < _cells.Count; k++)
            {
                var cell = _cells[k];
                float vx = x;
                for (int i = 0; i < cell.Values.Count; i++)
                {
                    var value = cell.Values[i];
                    var room = _rooms[k][i];
                    // Tiles on whole pixels: crisp edges, and what's centred in one is centred to the eye (1.3).
                    float tileX = MathF.Round(vx), tileW = MathF.Round(vx + room.Width + 2 * _tilePad) - tileX;
                    float left = tileX + _tilePad + room.Edge;
                    using var tile = RoundedRect(new RectangleF(tileX, tileTop, tileW, tileHeight), 4 * _scale);
                    var state = g.Save();
                    if (_look.Tiles && value.Tile is { } tileColor)
                    {
                        using var tileBrush = new SolidBrush(tileColor);
                        // Its edges on pixel boundaries (no half-lit column either side), so it's as wide as it says.
                        var offset = g.PixelOffsetMode;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.FillPath(tileBrush, tile);
                        g.PixelOffsetMode = offset;
                        g.SetClip(tile);
                    }
                    var look = Shown(value);
                    var word = value.LabelColor ?? cell.NameColor;
                    var color = value.Graph?.Color ?? word;
                    float textX = left + (room.Left > 0 ? room.Left + room.Gap : 0);
                    // The look's own box: the bar's height less a little at the top and bottom.
                    float lookTop = tileTop + 4 * _scale, lookBottom = tileTop + tileHeight - 4 * _scale;

                    // 1.27's ring with its number and gauge: drawn whole by themselves.
                    if (look == TrayLook.RingNumber)
                    {
                        DrawRingNumber(g, value, room, left, textX, middle, value.Arc ?? word, word, ink);
                        g.Restore(state);
                        vx += tileW + _inner;
                        continue;
                    }
                    if (look == TrayLook.Gauge)
                    {
                        DrawGauge(g, value, left, room.Left, middle, color, word, ink);
                        g.Restore(state);
                        vx += tileW + _inner;
                        continue;
                    }

                    // Its look on the left.
                    if (look is TrayLook.Ring or TrayLook.Half or TrayLook.Pie)
                        DrawFillUp(g, look, new PointF(left + RingSize / 2, middle), RingSize, value.Fill, color, ink);
                    else if (look == TrayLook.Cores)
                    {
                        float h = Math.Min(_twoLines ? 26 * _scale : 16 * _scale, lookBottom - lookTop);
                        DrawCores(g, value, new RectangleF(left, middle - h / 2, CoresWidth(value), h), color, ink);
                    }
                    else if (look == TrayLook.Level)
                        DrawMeter(g, new RectangleF(left, lookTop, MeterWidth, lookBottom - lookTop), value.Fill, color, ink);
                    else if (look == TrayLook.Column)
                    {
                        // A thin upright bar, 28 px on two lines (20 on one), in the middle of the bar's height.
                        float h = Math.Min((_twoLines ? 28 : 20) * _scale, tileHeight - 4 * _scale);
                        DrawMeter(g, new RectangleF(left, MathF.Round(middle - h / 2), ColumnWidth, MathF.Round(h)), value.Fill, color, ink);
                    }

                    // Its text, left-aligned, in the middle of the bar (with blocks under it, the two together).
                    bool blocks = look == TrayLook.Blocks;
                    float under = blocks ? BlocksGap + BlocksHeight : 0;
                    if (look == TrayLook.Big)
                    {
                        float big = DigitHeight(_bigFont);
                        // Alone on its tile, so in the middle of the room it keeps ("88°"), not at its left: a narrower
                        // number left the spare room all on its right (2 px off, the user: "is this properly at center?").
                        float bigX = DirectWriteText.Ink(value.Text, _bigFont) is { } seen
                            ? textX + (room.Text - (seen.Right - seen.Left)) / 2 - seen.Left // what's seen, centred
                            : textX + Math.Max(0, (room.Text - TextWidth(value.Text, _bigFont)) / 2);
                        // In the middle of its tile by the pixels it really inks (DirectWrite says where); as above when it can't.
                        if (!DirectWriteText.Draw(g, value.Text, _bigFont, value.Color, bigX, (int)MathF.Round(middle + big / 2), centre: (tileX, tileW)))
                            Text(g, value.Text, _bigFont, value.Color, bigX, middle + big / 2 - Ascent(_bigFont));
                    }
                    else if (look == TrayLook.DownUp || value.Speeds)
                    {
                        // Both speeds (1.27: every look shows both), their graph behind them when picked so, the words outlined.
                        bool behind = BehindGraph(g, value, look, color, tileX, tileW, lookTop, lookBottom);
                        DrawDownUp(g, value, textX, middle, word, behind);
                    }
                    else if (value.Icon is { } icon && IconBeside(value, look))
                    {
                        // Its icon and number on one line, in the middle of the bar.
                        float digits = DigitHeight(_valueFont), ih = IconHeight;
                        float baseline = MathF.Round(middle - under / 2 + digits / 2);
                        BehindGraph(g, value, look, color, tileX, tileW, lookTop, lookBottom);
                        DrawPartIcon(g, icon, textX, baseline - digits / 2 - ih / 2, ih, word);
                        Text(g, value.Text, _valueFont, value.Color, textX + PartIconWidth(icon, ih) + LookGap, baseline - Ascent(_valueFont));
                        if (blocks) DrawBlocks(g, new RectangleF(textX, baseline + BlocksGap, room.Text, BlocksHeight), value.Fill, color, ink, value.Steps);
                    }
                    else if (_twoLines && value.Icon is { } under1)
                    {
                        // Its number, its part's icon under it in place of the word (centred under the number's start).
                        float digits = DigitHeight(_valueFont), ih = IconHeight, between = 3 * _scale;
                        float pair = digits + between + ih;
                        float digitTop = middle - (pair + under) / 2;
                        float valueTop = digitTop - (Ascent(_valueFont) - DigitHeight(_valueFont));
                        BehindGraph(g, value, look, color, tileX, tileW, digitTop + digits + 2 * _scale, lookBottom);
                        Text(g, value.Text, _valueFont, value.Color, textX, valueTop);
                        DrawPartIcon(g, under1, textX, digitTop + digits + between, ih, word);
                        if (blocks) DrawBlocks(g, new RectangleF(textX, digitTop + pair + BlocksGap, room.Text, BlocksHeight), value.Fill, color, ink, value.Steps);
                    }
                    else if (_twoLines)
                    {
                        // Digit tops to the word's baseline is what's centred (the font's empty line above isn't). When that
                        // and the blocks are taller than the tile less its padding (Medium, Large), the room between the
                        // lines gives first, down to half, then the blocks' gap: the text keeps its padding.
                        float lineGap = valueHeight - Ascent(_valueFont), blocksGap = blocks ? BlocksGap : 0;
                        float pair = DigitHeight(_valueFont) + lineGap + Ascent(_nameFont);
                        float over = pair + under - (tileHeight - 2 * TextPad);
                        if (over > 0)
                        {
                            float fromLines = Math.Min(over, lineGap / 2);
                            lineGap -= fromLines;
                            pair -= fromLines;
                            float fromBlocks = Math.Min(over - fromLines, Math.Max(0, blocksGap - 1.5f * _scale));
                            blocksGap -= fromBlocks;
                            under -= fromBlocks;
                        }
                        float digitTop = middle - (pair + under) / 2;
                        float valueTop = digitTop - (Ascent(_valueFont) - DigitHeight(_valueFont));
                        // Behind: the graph fills the tile under the number, behind the word, which keeps an outline.
                        bool behind = BehindGraph(g, value, look, color, tileX, tileW, digitTop + DigitHeight(_valueFont) + 2 * _scale, lookBottom);
                        Text(g, value.Text, _valueFont, value.Color, textX, valueTop);
                        if (value.Label.Length > 0) Text(g, value.Label, _nameFont, word, textX, valueTop + Ascent(_valueFont) + lineGap, behind);
                        if (blocks) DrawBlocks(g, new RectangleF(textX, digitTop + pair + blocksGap, room.Text, BlocksHeight), value.Fill, color, ink, value.Steps);
                    }
                    else
                    {
                        float digits = DigitHeight(_valueFont);
                        float baseline = middle - (digits + under) / 2 + digits;
                        float numberX = textX;
                        // Behind on one line: no room under the number, so the graph is behind the whole tile, the text outlined.
                        bool behind = BehindGraph(g, value, look, color, tileX, tileW, lookTop, lookBottom);
                        if (value.Label.Length > 0)
                        {
                            Text(g, value.Label, _nameFont, word, textX, baseline - Ascent(_nameFont), behind);
                            numberX = textX + TextWidth(value.Label, _nameFont) + LookGap;
                        }
                        Text(g, value.Text, _valueFont, value.Color, numberX, baseline - Ascent(_valueFont), behind);
                        if (blocks) DrawBlocks(g, new RectangleF(textX, baseline + BlocksGap, room.Text, BlocksHeight), value.Fill, color, ink, value.Steps);
                    }

                    // Its look on the right: a graph of the last two minutes, in a box of its own.
                    if (room.Right > 0)
                    {
                        var box = new RectangleF(textX + room.Text + room.Gap, lookTop, room.Right, lookBottom - lookTop);
                        if (look == TrayLook.Mirror || value.Graph2 is not null) DrawMirror(g, value, box, color, look);
                        else if (value.Graph is { } graph)
                        {
                            if (look == TrayLook.Bars) DrawBars(g, graph.Points, color, box, _scale);
                            else DrawGraph(g, graph.Points, color, box, _scale, fill: look == TrayLook.Area, baseLine: true);
                        }
                    }
                    g.Restore(state);
                    vx += tileW + _inner;
                }
                x += _widths[k] + _gap;
            }
        }

        /// <summary>
        /// A reading's graph behind its text (its own choice, 1.2's way) in the tile from <paramref name="top"/> down: true
        /// when it drew one, so the words over it get an outline in the taskbar's colour and stay readable.
        /// </summary>
        private bool BehindGraph(Graphics g, StripValue v, TrayLook look, Color color, float tileX, float tileW, float top, float bottom)
        {
            if (!v.Behind || v.More || bottom - top < 3 * _scale) return false;
            var box = new RectangleF(tileX + _tilePad / 2, top, tileW - _tilePad, bottom - top);
            if (look == TrayLook.Mirror || v.Graph2 is not null) DrawMirror(g, v, box, color, look);
            else if (v.Graph is { } graph)
            {
                if (look == TrayLook.Bars) DrawBars(g, graph.Points, color, box, _scale);
                else if (look is TrayLook.Area or TrayLook.Line) DrawGraph(g, graph.Points, color, box, _scale, fill: look == TrayLook.Area, baseLine: true);
                else return false;
            }
            else return false;
            return true;
        }

        /// <summary>The outline round words over a graph: the colour behind them (a tile's, else the taskbar's), so they stand out from the graph's.</summary>
        private Color Halo => _look.Tiles
            ? (_look.Light ? Color.FromArgb(230, 222, 222, 222) : Color.FromArgb(230, 46, 46, 46))
            : (_look.Light ? Color.FromArgb(230, 238, 238, 238) : Color.FromArgb(230, 28, 28, 28));

        private void Text(Graphics g, string text, Font font, Color color, float x, float y, bool outlined = false)
        {
            if (text.Length == 0) return;
            if (SplitBolt(text) is (var digits, true))
            {
                // The number, then its bolt in the number's colour on the same baseline.
                Text(g, digits, font, color, x, y, outlined);
                DrawBolt(g, x + TextWidth(digits, font), y + Ascent(font), font.Size, color);
                return;
            }
            // DirectWrite, as Windows' own taskbar text (see DirectWriteText); as before when it can't.
            if (DirectWriteText.Draw(g, text, font, color, x, (int)MathF.Round(y + Ascent(font)), outlined ? Halo : null)) return;
            using var brush = new SolidBrush(color);
            var (sx, sy) = Snap(font, x, y);
            g.DrawString(text, ForText(font, text), brush, sx, sy, _format);
        }

        /// <summary>
        /// The ring with its number (1.27, issue #4): a ring from the top, clockwise, on the quiet grey track, in
        /// <paramref name="arc"/>; inside it the number without its % sign. Beside it its partner's number over the pair's word
        /// (on one line the word then the number), or its name alone; for both speeds two arcs (download outside, upload inside,
        /// fainter) and the two speeds beside it as Down and up draws them, nothing inside.
        /// </summary>
        private void DrawRingNumber(Graphics g, StripValue v, Room room, float left, float textX, float middle, Color arc, Color word, Color ink)
        {
            float d = room.Left, stroke = (_twoLines ? 3 : 2.5f) * _scale, r = d / 2 - stroke / 2;
            var centre = new PointF(left + d / 2, middle);
            var ring = new RectangleF(centre.X - r, centre.Y - r, 2 * r, 2 * r);
            using (var track = new Pen(Color.FromArgb(36, ink), stroke)) g.DrawEllipse(track, ring);
            if (v.Fill > 0.005f)
            {
                using var pen = new Pen(arc, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(pen, ring, -90, 360 * Math.Min(1, v.Fill));
            }
            bool speeds = !v.Paired && v.Second.Length > 0;
            if (speeds)
            {
                // The upload inside the download: thinner, fainter, its own track.
                float stroke2 = stroke - 0.5f * _scale, r2 = r - stroke - 1.2f * _scale;
                var inner = new RectangleF(centre.X - r2, centre.Y - r2, 2 * r2, 2 * r2);
                using (var track = new Pen(Color.FromArgb(36, ink), stroke2)) g.DrawEllipse(track, inner);
                if (v.Fill2 > 0.005f)
                {
                    using var pen = new Pen(Color.FromArgb(153, arc), stroke2) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    g.DrawArc(pen, inner, -90, 360 * Math.Min(1, v.Fill2));
                }
                if (room.Text > 0) DrawDownUp(g, v, textX, middle, word);
                return;
            }
            DrawInside(g, InnerText(v.Text), v.Color, left, d, middle, d - 2 * stroke - 3 * _scale);
            if (room.Text <= 0) return;
            if (v.Paired) Words(g, v.Second, v.SecondColor ?? v.Color, v.Label, word, textX, middle);
            else Words(g, "", v.Color, v.Label, word, textX, middle);
        }

        /// <summary>
        /// A gauge (1.27): an open arc of 228°, its gap at the bottom, filled from the lower left round to the lower right; the
        /// number inside it, its name under it in the gap (none on one line).
        /// </summary>
        private void DrawGauge(Graphics g, StripValue v, float left, float width, float middle, Color arc, Color word, Color ink)
        {
            var fit = Gauge;
            float d = fit.Size, stroke = fit.Stroke, r = d / 2 - stroke / 2;
            float cx = left + width / 2, cy = middle + fit.Down;
            var box = new RectangleF(cx - r, cy - r, 2 * r, 2 * r);
            const float start = 156, sweep = 228;
            using (var track = new Pen(Color.FromArgb(36, ink), stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(track, box, start, sweep);
            if (v.Fill > 0.005f)
            {
                using var pen = new Pen(arc, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(pen, box, start, sweep * Math.Min(1, v.Fill));
            }
            DrawInside(g, InnerText(v.Text), v.Color, cx - d / 2, d, cy, d - 2 * stroke - 3 * _scale);
            if (!_twoLines || v.Label.Length == 0) return;
            int baseline = (int)MathF.Floor(cy + fit.Name);
            float nameW = TextWidth(v.Label, GaugeNameFont);
            if (!DirectWriteText.Draw(g, v.Label, GaugeNameFont, word, cx - nameW / 2, baseline, centre: (left, width)))
                Text(g, v.Label, GaugeNameFont, word, cx - nameW / 2, baseline - Ascent(GaugeNameFont));
        }

        /// <summary>A number inside a ring or gauge: its % sign and a charging bolt dropped ("12%" → "12"; "52°" keeps its °).</summary>
        private static string InnerText(string text) => SplitBolt(text).Item1.Replace("%", "").Trim();

        /// <summary>
        /// <paramref name="text"/> centred in the span from <paramref name="left"/>, <paramref name="span"/> wide, its digits on
        /// <paramref name="middle"/>: three digits a size smaller, and narrower (as icons draw a third digit) only if it still
        /// doesn't fit <paramref name="room"/>.
        /// </summary>
        private void DrawInside(Graphics g, string text, Color color, float left, float span, float middle, float room)
        {
            if (text.Length == 0) return;
            var font = text.Count(char.IsDigit) >= 3 ? InnerSmallFont : InnerFont;
            int baseline = (int)MathF.Round(middle + DigitHeight(font) / 2);
            float width = TextWidth(text, font);
            if (width <= room)
            {
                if (!DirectWriteText.Draw(g, text, font, color, left + (span - width) / 2, baseline, centre: (left, span)))
                    Text(g, text, font, color, left + (span - width) / 2, baseline - Ascent(font));
                return;
            }
            // Narrower: the outline drawn squeezed across, down to 70% (then it may run to the ring's inside edge).
            float squeeze = Math.Max(0.7f, room / width);
            using var path = new GraphicsPath();
            path.AddString(text, font.FontFamily, (int)font.Style, font.Size, PointF.Empty, _format);
            using var m = new Matrix();
            m.Scale(squeeze, 1, MatrixOrder.Append);
            m.Translate(left + (span - width * squeeze) / 2, baseline - Ascent(font), MatrixOrder.Append);
            path.Transform(m);
            using var brush = new SolidBrush(color);
            g.FillPath(brush, path);
        }

        /// <summary>
        /// A number and its word beside a look: on two lines the number over the word, the pair in the middle of the bar (a word
        /// alone in the middle too); on one line the word then the number on one baseline.
        /// </summary>
        private void Words(Graphics g, string number, Color numberColor, string word, Color wordColor, float x, float middle)
        {
            if (!_twoLines)
            {
                float baseline = middle + DigitHeight(_valueFont) / 2;
                float numberX = x;
                if (word.Length > 0)
                {
                    Text(g, word, _nameFont, wordColor, x, baseline - Ascent(_nameFont));
                    numberX = x + TextWidth(word, _nameFont) + LookGap;
                }
                Text(g, number, _valueFont, numberColor, numberX, baseline - Ascent(_valueFont));
                return;
            }
            if (number.Length == 0)
            {
                Text(g, word, _nameFont, wordColor, x, middle + DigitHeight(_nameFont) / 2 - Ascent(_nameFont));
                return;
            }
            float lineGap = _valueFont.GetHeight(g) - Ascent(_valueFont);
            float pair = DigitHeight(_valueFont) + lineGap + Ascent(_nameFont);
            float digitTop = middle - pair / 2;
            float valueTop = digitTop - (Ascent(_valueFont) - DigitHeight(_valueFont));
            Text(g, number, _valueFont, numberColor, x, valueTop);
            if (word.Length > 0) Text(g, word, _nameFont, wordColor, x, valueTop + Ascent(_valueFont) + lineGap);
        }

        /// <summary>
        /// Both speeds: two lines, download over upload; one line, "▼ 12 MB/s ▲ 0.3 MB/s". Each speed after a solid arrow
        /// in the word's colour (the font's arrows are a hairline at taskbar size).
        /// </summary>
        private void DrawDownUp(Graphics g, StripValue v, float x, float middle, Color word, bool outlined = false)
        {
            float digits = DigitHeight(_valueFont), arrow = ArrowWidth + 4 * _scale;
            if (_twoLines)
            {
                float between = 6 * _scale;
                float first = middle - (2 * digits + between) / 2 + digits, second = first + digits + between;
                DrawArrow(g, x, first, down: true, word);
                DrawArrow(g, x, second, down: false, word);
                Text(g, v.Text, _valueFont, v.Color, x + arrow, first - Ascent(_valueFont), outlined);
                Text(g, v.Second, _valueFont, v.Color, x + arrow, second - Ascent(_valueFont), outlined);
                return;
            }
            float baseline = middle + digits / 2;
            DrawArrow(g, x, baseline, down: true, word);
            Text(g, v.Text, _valueFont, v.Color, x + arrow, baseline - Ascent(_valueFont), outlined);
            float upX = x + arrow + Slot(v.Text, v.Reserve, _valueFont) + LookGap;
            DrawArrow(g, upX, baseline, down: false, word);
            Text(g, v.Second, _valueFont, v.Color, upX + arrow, baseline - Ascent(_valueFont), outlined);
        }

        /// <summary>A solid arrow on a speed's digits (<paramref name="baseline"/>): down for download, up for upload.</summary>
        private void DrawArrow(Graphics g, float x, float baseline, bool down, Color color)
        {
            float digits = DigitHeight(_valueFont), w = 6 * _scale, h = Math.Min(digits, 6 * _scale);
            float mid = baseline - digits / 2, top = mid - h / 2, bottom = mid + h / 2;
            PointF[] points = down ? [new(x, top), new(x + w, top), new(x + w / 2, bottom)] : [new(x, bottom), new(x + w, bottom), new(x + w / 2, top)];
            using var brush = new SolidBrush(color);
            g.FillPolygon(brush, points);
        }

        /// <summary>
        /// The mirrored graph in its box: download above the middle, upload under it, each on its own scale; filled, or as
        /// a line or bars when that's the look picked (1.27).
        /// </summary>
        private void DrawMirror(Graphics g, StripValue v, RectangleF box, Color color, TrayLook look = TrayLook.Mirror)
        {
            float mid = box.Top + box.Height / 2;
            var upper = new RectangleF(box.Left, box.Top, box.Width, mid - box.Top);
            void Half(IReadOnlyList<PointF> points, Color c)
            {
                if (look == TrayLook.Bars) DrawBars(g, points, c, upper, _scale);
                else DrawGraph(g, points, c, upper, _scale, fill: look != TrayLook.Line, baseLine: false);
            }
            if (v.Graph is { } down) Half(down.Points, color);
            if (v.Graph2 is { } up)
            {
                var state = g.Save();
                g.TranslateTransform(0, 2 * mid);
                g.ScaleTransform(1, -1);
                Half(up.Points, Color.FromArgb(200, color));
                g.Restore(state);
            }
            using var line = new Pen(Color.FromArgb(90, color), Math.Max(1, _scale));
            g.DrawLine(line, box.Left, mid, box.Right, mid);
        }

        /// <summary>A level meter: an upright bar beside the text, filled from the bottom to how full the reading is.</summary>
        private void DrawMeter(Graphics g, RectangleF box, float fill, Color color, Color ink)
        {
            float r = Math.Min(2 * _scale, box.Width / 2);
            using (var track = RoundedRect(box, r))
            using (var off = new SolidBrush(Color.FromArgb(41, ink))) g.FillPath(off, track);
            float h = box.Height * Math.Clamp(fill, 0, 1);
            if (h < 0.5f) return;
            using var on = new SolidBrush(color);
            using var lit = RoundedRect(new RectangleF(box.Left, box.Bottom - h, box.Width, h), r);
            g.FillPath(on, lit);
        }

        /// <summary>A ring around <paramref name="middle"/>, its arc filled to <paramref name="fill"/> from the top.</summary>
        private void DrawRing(Graphics g, PointF middle, float d, float fill, Color color, Color ink)
        {
            // 3.5 px at the full 26, thinner with a smaller ring (a short taskbar's), never under 2.5.
            float stroke = Math.Max(2.5f * _scale, d * 3.5f / StripRing), r = d / 2 - stroke / 2;
            var ring = new RectangleF(middle.X - r, middle.Y - r, 2 * r, 2 * r);
            using (var track = new Pen(Color.FromArgb(36, ink), stroke)) g.DrawEllipse(track, ring);
            if (fill > 0.005f)
            {
                using var arc = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(arc, ring, -90, 360 * fill);
            }
        }

        /// <summary>
        /// A fill-up look round <paramref name="middle"/>, <paramref name="d"/> across, filled to <paramref name="fill"/>: a ring
        /// from the top; a half ring (a gauge) from the left round to the right; a pie from the top.
        /// </summary>
        private void DrawFillUp(Graphics g, TrayLook look, PointF middle, float d, float fill, Color color, Color ink)
        {
            if (look == TrayLook.Ring) { DrawRing(g, middle, d, fill, color, ink); return; }
            if (look == TrayLook.Pie)
            {
                float pr = d / 2 - _scale;
                var pie = new RectangleF(middle.X - pr, middle.Y - pr, 2 * pr, 2 * pr);
                using (var track = new SolidBrush(Color.FromArgb(36, ink))) g.FillEllipse(track, pie);
                if (fill > 0.005f)
                {
                    using var slice = new SolidBrush(color);
                    if (fill >= 0.995f) g.FillEllipse(slice, pie);
                    else g.FillPie(slice, pie.X, pie.Y, pie.Width, pie.Height, -90, 360 * fill);
                }
                return;
            }
            // Half ring: the upper half, its middle a little under the reading's, so the arch sits in the middle of the bar.
            float stroke = Math.Max(2.5f * _scale, d * 3.5f / StripRing), r = d / 2 - stroke / 2;
            var arch = new RectangleF(middle.X - r, middle.Y - r + d / 4, 2 * r, 2 * r);
            using (var track = new Pen(Color.FromArgb(36, ink), stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(track, arch, 180, 180);
            if (fill > 0.005f)
            {
                using var arc = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(arc, arch, 180, 180 * fill);
            }
        }

        /// <summary>Each core's load as a thin bar across <paramref name="box"/>, filled from the bottom (the busiest stand out).</summary>
        private void DrawCores(Graphics g, StripValue v, RectangleF box, Color color, Color ink)
        {
            var cores = v.Cores is { Length: > 0 } c ? c.Take(MaxCores).ToArray() : [v.Fill];
            var (w, gap) = CoreBar(v);
            using var on = new SolidBrush(color);
            using var off = new SolidBrush(Color.FromArgb(36, ink));
            for (int i = 0; i < cores.Length; i++)
            {
                float x = box.Left + i * (w + gap), h = Math.Max(_scale, Math.Clamp(cores[i], 0, 1) * box.Height);
                g.FillRectangle(off, x, box.Top, w, box.Height);
                g.FillRectangle(on, x, box.Bottom - h, w, h);
            }
        }

        /// <summary>Ten blocks across <paramref name="box"/>, lit up to <paramref name="fill"/>.</summary>
        private void DrawBlocks(Graphics g, RectangleF box, float fill, Color color, Color ink, int steps = 0)
        {
            // Ten blocks; a battery that reports only a level a block a step (1.27).
            int n = steps > 0 ? steps : 10;
            float gap = (steps > 0 ? 2 : 1.5f) * _scale, w = (box.Width - (n - 1) * gap) / n;
            int lit = (int)Math.Round(fill * n);
            using var on = new SolidBrush(color);
            using var off = new SolidBrush(Color.FromArgb(41, ink));
            for (int b = 0; b < n; b++)
            {
                using var block = RoundedRect(new RectangleF(box.Left + b * (w + gap), box.Top, w, box.Height), Math.Min(1.5f * _scale, w / 2));
                g.FillPath(b < lit ? on : off, block);
            }
        }

        public void Dispose()
        {
            _innerFont?.Dispose();
            _innerSmallFont?.Dispose();
            _gaugeNameFont?.Dispose();
            _bigFont.Dispose();
            _valueFont.Dispose();
            _nameFont.Dispose();
            _valueFamily.Dispose();
            _nameFamily.Dispose();
            _mg.Dispose();
            _measuring.Dispose();
        }
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { path.AddRectangle(r); return path; }
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>
    /// A reading's graph in <paramref name="box"/>, behind its number: the room under its line filled (for a filled graph),
    /// light enough for the number to read over it, the line on top, a faint base line so an empty or flat graph still
    /// shows where it is. A gap in the readings is a gap in the graph.
    /// </summary>
    private static void DrawGraph(Graphics g, IReadOnlyList<PointF> points, Color color, RectangleF box, float scale, bool fill, bool baseLine)
    {
        if (baseLine)
            using (var basePen = new Pen(Color.FromArgb(70, color), Math.Max(1, scale)))
                g.DrawLine(basePen, box.Left, box.Bottom, box.Right, box.Bottom);
        var run = new List<PointF>();
        using var pen = new Pen(Color.FromArgb(fill ? 200 : 255, color), (fill ? 1.2f : 1.4f) * scale) { LineJoin = LineJoin.Round };
        using var area = new SolidBrush(Color.FromArgb(GraphFillAlpha, color));
        void Flush()
        {
            if (run.Count >= 2)
            {
                if (fill) g.FillPolygon(area, [.. run, new(run[^1].X, box.Bottom), new(run[0].X, box.Bottom)]);
                g.DrawLines(pen, [.. run]);
            }
            else if (run.Count == 1)
            {
                using var dot = new SolidBrush(color);
                g.FillEllipse(dot, run[0].X - scale, run[0].Y - scale, 2 * scale, 2 * scale);
            }
            run.Clear();
        }
        // On a tile the line keeps a pixel from its top edge, so a peak isn't cut by the tile's corner.
        float head = fill ? 0 : scale;
        foreach (var p in points)
        {
            if (!float.IsFinite(p.Y)) { Flush(); continue; }
            run.Add(new PointF(box.Left + Math.Clamp(p.X, 0, 1) * box.Width, box.Bottom - Math.Clamp(p.Y, 0, 1) * (box.Height - head)));
        }
        Flush();
    }

    /// <summary>
    /// The last minutes as thin bars across <paramref name="box"/>: two pixels wide, a pixel apart (at 96 dpi), each the
    /// highest reading of its few seconds; none where there was no reading.
    /// </summary>
    private static void DrawBars(Graphics g, IReadOnlyList<PointF> points, Color color, RectangleF box, float scale)
    {
        float width = 2 * scale, gap = scale, margin = 2 * scale;
        int count = Math.Max(1, (int)((box.Width - 2 * margin + gap) / (width + gap)));
        var highest = new float[count];
        Array.Fill(highest, float.NaN);
        foreach (var p in points)
        {
            if (!float.IsFinite(p.Y)) continue;
            int i = Math.Clamp((int)(Math.Clamp(p.X, 0, 1) * count), 0, count - 1);
            highest[i] = float.IsNaN(highest[i]) ? p.Y : Math.Max(highest[i], p.Y);
        }
        using var brush = new SolidBrush(Color.FromArgb(179, color));
        for (int i = 0; i < count; i++)
        {
            if (float.IsNaN(highest[i])) continue;
            float h = Math.Max(scale, Math.Clamp(highest[i], 0, 1) * box.Height);
            g.FillRectangle(brush, box.Left + margin + i * (width + gap), box.Bottom - h, width, h);
        }
    }

    /// <summary>
    /// The readings in two rows (Pulsar's text mode): <paramref name="columns"/> side by side, each one or two readings
    /// stacked, the word on the left in its colour and the number on the right (its place kept as wide as it has been),
    /// on a tile per column when <paramref name="look"/> has tiles. No wider than the strip's numbers alone. Each column's right
    /// edge comes back (for tooltips).
    /// </summary>
    public static Bitmap RenderTwoRows(IReadOnlyList<TwoRowColumn> columns, int height, float scale, out float[] edges, StripLook look)
    {
        using var layout = new TwoRowLayout(columns, height, scale, look);
        edges = layout.Edges;
        var bmp = new Bitmap(layout.Width, Math.Max(1, height), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        using (var catcher = new SolidBrush(Color.FromArgb(1, 0, 0, 0))) g.FillRectangle(catcher, 0, 0, layout.Width, height);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        // Its smoothing at the strongest contrast (0; the default is 4): the strokes read sharper beside Windows' own text (1.3).
        g.TextContrast = 0;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        layout.Draw(g);
        return bmp;
    }

    /// <summary>The two rows' width in pixels, as <see cref="RenderTwoRows"/> would draw them.</summary>
    public static int MeasureTwoRows(IReadOnlyList<TwoRowColumn> columns, int height, float scale, StripLook look)
    {
        using var layout = new TwoRowLayout(columns, height, scale, look);
        return layout.Width;
    }

    private sealed class TwoRowLayout : IDisposable
    {
        private readonly IReadOnlyList<TwoRowColumn> _columns;
        private readonly int _height;
        private readonly float _scale, _pad, _gap, _tilePad, _mid;
        private readonly bool _tiles, _roomy;
        private readonly FontFamily _valueFamily = new("Segoe UI Semibold"), _nameFamily = new("Segoe UI");
        private readonly Font _valueFont, _nameFont;
        private readonly StringFormat _format = StringFormat.GenericTypographic;
        private readonly Bitmap _measuring = new(1, 1);
        private readonly Graphics _mg;
        private readonly (float Words, float Numbers, float Width)[] _sizes;

        public int Width { get; }
        public float[] Edges { get; }

        public TwoRowLayout(IReadOnlyList<TwoRowColumn> columns, int height, float scale, StripLook look)
        {
            _columns = columns;
            _height = height;
            _scale = scale;
            _tiles = look.Tiles;
            // Two lines of 11.5 px numbers fit a 40 px tile; the words a little smaller, as on the strip. A short taskbar's
            // 24 px tile (Windows' smaller buttons) takes 9.5 and 8, with room above, between and below (issue #5's mock-up).
            _roomy = height >= StripTwoLineHeight * scale;
            _valueFont = new Font(_valueFamily, (_roomy ? 11.5f : 9.5f) * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            _nameFont = NameFont(_roomy ? 9.5f : 8f, _roomy ? 10.5f : 9f, scale);
            _mg = Graphics.FromImage(_measuring);
            _pad = StripEdge * scale;
            _tilePad = look.Tiles ? look.Spacing.Pad * scale : 0;
            // Boxes as far apart as the strip's parts and every other tile (1.3: they were closer, 4 px).
            _gap = look.Spacing.Gap * scale;
            _mid = 5 * scale;
            _sizes = [.. columns.Select(c =>
            {
                float words = c.Lines.Max(l => l.Icon is { } icon ? PartIconWidth(icon, IconHeight) : TextWidth(l.Label, _nameFont));
                float numbers = c.Lines.Max(l => Math.Max(TextWidth(l.Text, _valueFont), TextWidth(l.Reserve, _valueFont)));
                return (words, numbers, words + (words > 0 && numbers > 0 ? _mid : 0) + numbers + 2 * _tilePad);
            })];
            Width = Math.Max(1, (int)MathF.Round(_pad + _sizes.Sum(s => s.Width) + _gap * Math.Max(0, columns.Count - 1)) + (int)MathF.Round(_pad));
            Edges = new float[columns.Count];
            float x = _pad;
            for (int k = 0; k < columns.Count; k++)
            {
                x += _sizes[k].Width;
                Edges[k] = k == columns.Count - 1 ? Width : x + _gap / 2;
                x += _gap;
            }
        }

        private float TextWidth(string text, Font font)
        {
            // A charging device's number carries its bolt (see BoltMark): the digits' width and the bolt's.
            var (digits, bolt) = SplitBolt(text);
            float width = digits.Length == 0 ? 0 : DirectWriteText.Width(digits, font) ?? _mg.MeasureString(digits, font, PointF.Empty, _format).Width;
            return bolt ? width + BoltWidth(font.Size) : width;
        }

        /// <summary>A part's icon in place of a line's word: 13 px at 100%, the size it's drawn for (10 on a short taskbar).</summary>
        private float IconHeight => PartIconHeight(_roomy ? 13 : 10, _scale);

        public void Draw(Graphics g)
        {
            float tileTop = _tiles ? 4 * _scale : 0, tileHeight = _height - 2 * tileTop;
            // The lines' digits centred in the tile, each word on its number's baseline: a pair's two together, and since 1.3
            // a box of one reading (a spot of its own, picked so) in the middle, not on the top line where a pair's first is.
            float digits = DigitHeight(_valueFont), between = (_roomy ? 7 : 3.5f) * _scale;
            float x = _pad;
            for (int k = 0; k < _columns.Count; k++)
            {
                var column = _columns[k];
                float width = _sizes[k].Width;
                int lines = Math.Max(1, column.Lines.Count(l => l.Label.Length > 0 || l.Text.Length > 0));
                float firstBaseline = tileTop + tileHeight / 2 - (lines * digits + (lines - 1) * between) / 2 + digits;
                if (_tiles && column.Tile is { } tile)
                {
                    using var brush = new SolidBrush(tile);
                    // On whole pixels, its edges on pixel boundaries (no half-lit column either side), as the strip's tiles.
                    float left = MathF.Round(x), right = MathF.Round(x + width);
                    using var shape = RoundedRect(new RectangleF(left, tileTop, right - left, tileHeight), 4 * _scale);
                    var offset = g.PixelOffsetMode;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.FillPath(brush, shape);
                    g.PixelOffsetMode = offset;
                }
                for (int i = 0; i < column.Lines.Count; i++)
                {
                    var l = column.Lines[i];
                    float baseline = firstBaseline + i * (digits + between);
                    // DirectWrite, as Windows' own taskbar text (see DirectWriteText); as before when it can't.
                    int line = (int)MathF.Round(baseline);
                    float numberX = x + width - _tilePad - TextWidth(l.Text, _valueFont);
                    if (l.Icon is { } icon)
                        DrawPartIcon(g, icon, x + _tilePad, line - digits / 2 - IconHeight / 2, IconHeight, l.LabelColor);
                    else if (!DirectWriteText.Draw(g, l.Label, _nameFont, l.LabelColor, x + _tilePad, line))
                    {
                        var (nx, ny) = Snap(_nameFont, x + _tilePad, baseline - Ascent(_nameFont));
                        using var nameBrush = new SolidBrush(l.LabelColor);
                        g.DrawString(l.Label, _nameFont, nameBrush, nx, ny, _format);
                    }
                    var (number, bolt) = SplitBolt(l.Text);
                    if (!DirectWriteText.Draw(g, number, _valueFont, l.Color, numberX, line))
                    {
                        using var brush = new SolidBrush(l.Color);
                        var (vx, vy) = Snap(_valueFont, numberX, baseline - Ascent(_valueFont));
                        g.DrawString(number, _valueFont, brush, vx, vy, _format);
                    }
                    if (bolt) DrawBolt(g, numberX + TextWidth(number, _valueFont), line, _valueFont.Size, l.Color);
                }
                x += width + _gap;
            }
        }

        public void Dispose()
        {
            _valueFont.Dispose();
            _nameFont.Dispose();
            _valueFamily.Dispose();
            _nameFamily.Dispose();
            _mg.Dispose();
            _measuring.Dispose();
        }
    }

    /// <summary>
    /// The icon styles drawn by RigSight itself (on the taskbar's left, where Windows puts no tray icons): each icon as
    /// the notification area would show it (<see cref="RenderTrayIcon"/>, <paramref name="iconSize"/> pixels), side by
    /// side <paramref name="slot"/> apart, in the middle of the bar's height. Each icon's right edge comes back (for tooltips).
    /// </summary>
    public static Bitmap RenderIconRow(IReadOnlyList<(IReadOnlyList<(string Text, Color Color)> Lines, Color? Tile, IconLook? Look)> icons, int height, int iconSize, int slot, out float[] edges)
    {
        int width = Math.Max(1, icons.Count * slot);
        var bmp = new Bitmap(width, Math.Max(1, height), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        using (var catcher = new SolidBrush(Color.FromArgb(1, 0, 0, 0))) g.FillRectangle(catcher, 0, 0, width, height);
        edges = new float[icons.Count];
        for (int i = 0; i < icons.Count; i++)
        {
            using var icon = RenderTrayIcon(icons[i].Lines, iconSize, tile: icons[i].Tile, look: icons[i].Look);
            g.DrawImage(icon, i * slot + (slot - iconSize) / 2, (height - iconSize) / 2, iconSize, iconSize);
            edges[i] = (i + 1) * slot;
        }
        return bmp;
    }
}
