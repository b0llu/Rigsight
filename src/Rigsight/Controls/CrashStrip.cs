using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Core;
using Rigsight.Core.Stability;
using Rigsight.Models;

namespace Rigsight.Controls;

/// <summary>One problem on the crash chart: the row of the list it's in, itself, and how bad it is.</summary>
public sealed record CrashMark(CrashGroup Group, CrashRow Row, CrashSeverity Severity);

/// <summary>One day on the crash chart: problems by severity, and what changed on the PC that day.</summary>
public sealed class CrashDay
{
    public DateTime Day { get; init; }
    public int[] Counts { get; } = new int[4]; // indexed by CrashSeverity
    public List<string> Problems { get; } = [];
    /// <summary>The day's problems, oldest first.</summary>
    public List<CrashMark> Marks { get; } = [];
    public List<SystemChange> Changes { get; } = [];
    public int Total => Counts.Sum();

    /// <summary>A driver or Windows update came this day: the blue mark under it.</summary>
    public bool HasUpdate => Changes.Any(c => c.Kind is ChangeKind.Driver or ChangeKind.WindowsUpdate or ChangeKind.Windows);
    public bool HasAny => Total > 0 || HasUpdate;
}

/// <summary>How much time one column of the crash chart is.</summary>
public enum CrashSpan { Day, Week, Month }

/// <summary>One column of the crash chart: the days it stands for (one, a week's, a month's), and all that happened on them.</summary>
public sealed class CrashColumn(CrashSpan span, IReadOnlyList<CrashDay> days)
{
    public CrashSpan Span { get; } = span;
    public IReadOnlyList<CrashDay> Days { get; } = days;
    public DateTime From => Days[0].Day;
    public DateTime Last => Days[^1].Day;
    /// <summary>Its problems, oldest first.</summary>
    public IReadOnlyList<CrashMark> Marks { get; } = days.Count == 1 ? days[0].Marks : [.. days.SelectMany(d => d.Marks)];
    public IReadOnlyList<SystemChange> Changes { get; } = days.Count == 1 ? days[0].Changes : [.. days.SelectMany(d => d.Changes)];
    public int Total => Marks.Count;
    /// <summary>The latest day of it a driver or Windows update came on: its blue mark opens that day.</summary>
    public DateTime? UpdateDay { get; } = days.LastOrDefault(d => d.HasUpdate)?.Day;
    public bool HasUpdate => UpdateDay is not null;
    public bool HasAny => Total > 0 || HasUpdate;
}

/// <summary>A row of the chart by problem: one that came up, or all the rarer ones together.</summary>
public sealed record CrashLine(string Name, int Total, IReadOnlySet<string> Titles);

/// <summary>What was clicked on the crash chart: its column, and the problems of it that were under the pointer.</summary>
public sealed record CrashPick(CrashColumn Column, IReadOnlyList<CrashMark> Marks);

/// <summary>
/// When the problems happened (approved mock-up 2026-11-30): a column a day, a week past two months or a month past two
/// years. While there are few, each problem is a block of its own (blue screens red, serious orange, app crashes amber, a
/// cause outside the PC grey, the worst at the bottom). Where there are too many to count it's one bar with its number, and
/// a column far above the usual ones is cut near its top, so one bad day never flattens the rest. Or a row for each problem,
/// to see what keeps coming back and what stopped. A blue mark under the columns a driver or Windows update was installed in.
/// Tied to the list under it: the problems pointed at light their rows, and a row under the pointer keeps its own bright. A
/// click opens the day's latest problem, the week or the month, and a blue mark its day on Timeline.
/// </summary>
public sealed class CrashStrip : FrameworkElement
{
    private const double Edge = 8, Axis = 46, PlotHeight = 140, ShortPlotHeight = 124, NumberRoom = 22, NumberFrom = 30;
    private const double BlockFrom = 11, TallestUnit = 20, RowHeight = 26, NameMost = 260, TotalWidth = 46;
    private const int RowsMost = 6;
    /// <summary>The longest range with a column a day, and with one a week.</summary>
    internal const int DaysMost = 62, WeeksMost = 760;

    private static DependencyProperty Of<T>(string name, T value, FrameworkPropertyMetadataOptions options, PropertyChangedCallback? changed = null) =>
        DependencyProperty.Register(name, typeof(T), typeof(CrashStrip), new FrameworkPropertyMetadata(value, options, changed));

    private const FrameworkPropertyMetadataOptions Both = FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender;

    public static readonly DependencyProperty DaysProperty = Of<IReadOnlyList<CrashDay>?>(nameof(Days), null, Both, (d, _) => ((CrashStrip)d).Told());

    public IReadOnlyList<CrashDay>? Days { get => (IReadOnlyList<CrashDay>?)GetValue(DaysProperty); set => SetValue(DaysProperty, value); }

    /// <summary>The first day with anything on record: weeks and months before it are left out (empty ones would read as a calm time).</summary>
    public static readonly DependencyProperty SinceProperty = Of<DateTime?>(nameof(Since), null, Both, (d, _) => ((CrashStrip)d).Told());

    public DateTime? Since { get => (DateTime?)GetValue(SinceProperty); set => SetValue(SinceProperty, value); }

    /// <summary>A row for each problem in place of the columns.</summary>
    public static readonly DependencyProperty ByProblemProperty = Of(nameof(ByProblem), false, Both, (d, _) => ((CrashStrip)d).PointAt(-1));

    public bool ByProblem { get => (bool)GetValue(ByProblemProperty); set => SetValue(ByProblemProperty, value); }

    /// <summary>Run with what was clicked (a <see cref="CrashPick"/>).</summary>
    public static readonly DependencyProperty OpenCommandProperty = DependencyProperty.Register(
        nameof(OpenCommand), typeof(ICommand), typeof(CrashStrip));

    public ICommand? OpenCommand { get => (ICommand?)GetValue(OpenCommandProperty); set => SetValue(OpenCommandProperty, value); }

    /// <summary>Run with the day (a DateTime) of a blue mark, or of a column with only changes, when it's clicked.</summary>
    public static readonly DependencyProperty ChangesCommandProperty = DependencyProperty.Register(
        nameof(ChangesCommand), typeof(ICommand), typeof(CrashStrip));

    public ICommand? ChangesCommand { get => (ICommand?)GetValue(ChangesCommandProperty); set => SetValue(ChangesCommandProperty, value); }

    /// <summary>The problems under the pointer (null: none): the list lights their rows.</summary>
    public static readonly DependencyProperty HoverMarksProperty = DependencyProperty.Register(
        nameof(HoverMarks), typeof(IReadOnlyList<CrashMark>), typeof(CrashStrip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public IReadOnlyList<CrashMark>? HoverMarks { get => (IReadOnlyList<CrashMark>?)GetValue(HoverMarksProperty); set => SetValue(HoverMarksProperty, value); }

    /// <summary>The list's row under the pointer (null: none): its columns are lit and its problems stay bright.</summary>
    public static readonly DependencyProperty LitProperty = Of<CrashGroup?>(nameof(Lit), null, FrameworkPropertyMetadataOptions.AffectsRender);

    public CrashGroup? Lit { get => (CrashGroup?)GetValue(LitProperty); set => SetValue(LitProperty, value); }

    public static SolidColorBrush CriticalBrush => ChartPaint.Hot;
    public static SolidColorBrush SeriousBrush => ChartPaint.Orange;
    public static SolidColorBrush MinorBrush => ChartPaint.Warm;
    public static SolidColorBrush InfoBrush => ChartPaint.Faint;
    private static Brush ChangeBrush => ChartPaint.CpuBrush;

    private static Brush BrushOf(CrashSeverity s) => s switch
    {
        CrashSeverity.Critical => CriticalBrush,
        CrashSeverity.Serious => SeriousBrush,
        CrashSeverity.Minor => MinorBrush,
        _ => InfoBrush,
    };

    private readonly ChartLayer _bars, _over;
    private readonly RichPopup _tip;
    private List<CrashColumn> _columns = [];
    private List<CrashLine> _lines = [];
    // The column pointed at (-1: none), and by problem its row (-1: the column's blue mark).
    private int _hover = -1, _hoverLine = -1;

    public CrashStrip()
    {
        _bars = new ChartLayer(Draw);
        KeptPicture.Keep(_bars);
        _over = new ChartLayer(DrawOver);
        AddVisualChild(_over);
        AddVisualChild(_bars);
        _tip = new RichPopup(this);
        IsVisibleChanged += (_, _) => { if (!IsVisible) PointAt(-1); };
    }

    internal IReadOnlyList<CrashColumn> Columns => _columns;
    internal IReadOnlyList<CrashLine> Lines => _lines;

    private void Told()
    {
        PointAt(-1);
        _columns = Days is { Count: > 0 } days ? ColumnsOf(days, Since) : [];
        _lines = LinesOf(_columns);
    }

    // ── What is drawn ──

    internal static CrashSpan SpanOf(int days) => days <= DaysMost ? CrashSpan.Day : days <= WeeksMost ? CrashSpan.Week : CrashSpan.Month;

    /// <summary>The days as columns. Weeks and months start at the first with anything on record, never fewer than seven of them.</summary>
    internal static List<CrashColumn> ColumnsOf(IReadOnlyList<CrashDay> days, DateTime? since)
    {
        var span = SpanOf(days.Count);
        if (span == CrashSpan.Day) return [.. days.Select(d => new CrashColumn(span, [d]))];
        DateTime Start(DateTime d) => span == CrashSpan.Week ? Core.Reports.Wear.WeekOf(d) : new DateTime(d.Year, d.Month, 1);
        var all = days.GroupBy(d => Start(d.Day)).Select(g => new CrashColumn(span, [.. g])).ToList();
        var first = since?.Date ?? days.FirstOrDefault(d => d.HasAny)?.Day ?? days[0].Day;
        int skip = Math.Clamp(all.FindIndex(c => c.Last >= first || c.Total > 0), 0, Math.Max(0, all.Count - 7));
        return all.GetRange(skip, all.Count - skip);
    }

    /// <summary>The problems by name, the most frequent first (the six at the top, then the rest as one).</summary>
    internal static List<CrashLine> LinesOf(IReadOnlyList<CrashColumn> columns)
    {
        var all = columns.SelectMany(c => c.Marks).GroupBy(m => m.Row.Title)
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(m => m.Row.Time)).ToList();
        var lines = all.Take(RowsMost).Select(g => new CrashLine(g.Key, g.Count(), new HashSet<string> { g.Key })).ToList();
        var rest = all.Skip(RowsMost).ToList();
        if (rest.Count > 0)
            lines.Add(new CrashLine(rest.Count == 1 ? Lang.T("1 other") : Lang.T($"{rest.Count} others"), rest.Sum(g => g.Count()), rest.Select(g => g.Key).ToHashSet()));
        return lines;
    }

    /// <summary>
    /// How tall a problem is, and how many a column may show: the scale fits the usual columns (nine in ten are at or under
    /// it), and one more than half as tall again is cut.
    /// </summary>
    internal static (double Unit, double Cap) ScaleOf(IEnumerable<int> counts, double room)
    {
        var some = counts.Where(n => n > 0).Order().ToList();
        double max = some.Count > 0 ? some[^1] : 0, usual = Math.Max(4, some.Count > 0 ? some[(int)((some.Count - 1) * 0.9)] : 4);
        double cap = Math.Max(4, max <= usual * 1.5 ? max : usual * 1.5);
        return (Math.Min(TallestUnit, room / cap * (max > cap ? 0.9 : 1)), cap);
    }

    // ── Where things are ──

    private CrashSpan Span => _columns.Count > 0 ? _columns[0].Span : CrashSpan.Day;
    // The names' room: as much as the longest takes, to a quarter of the chart.
    private double PlotLeft => !ByProblem ? Edge
        : Math.Min(Math.Min(NameMost, ActualWidth * 0.26), _lines.Count == 0 ? 0 : _lines.Max(l => ChartPaint.Width(this, l.Name, 12.5, ChartPaint.TextBrush)) + 20);
    private double PlotRight => ActualWidth - (ByProblem ? TotalWidth : Edge);
    private double Cell => (PlotRight - PlotLeft) / Math.Max(1, _columns.Count);
    private double PlotBottom => ByProblem ? _lines.Count * RowHeight : ActualHeight - Axis;
    private double Centre(int i) => PlotLeft + Cell * (i + 0.5);
    private bool HasRoom => _columns.Count > 0 && ActualWidth >= 80 && ActualHeight >= 60;

    protected override Size MeasureOverride(Size available)
    {
        double height = _columns.Count == 0 ? 0 : ByProblem ? Math.Max(90, _lines.Count * RowHeight + 44)
            : Axis + (Span == CrashSpan.Day && _columns.Count <= 14 ? ShortPlotHeight : PlotHeight);
        height = Math.Min(height, available.Height);
        var size = new Size(double.IsInfinity(available.Width) ? 0 : available.Width, height);
        _bars.Measure(size);
        _over.Measure(size);
        return new Size(0, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        _bars.Arrange(new Rect(final));
        _over.Arrange(new Rect(final));
        return final;
    }

    protected override int VisualChildrenCount => 2;
    protected override Visual GetVisualChild(int index) => index == 0 ? _over : _bars;

    /// <summary>The column at a place: the nearest one with something, within its own width or a few pixels.</summary>
    private int ColumnAt(double x, Func<CrashColumn, bool> has)
    {
        double cell = Cell, reach = Math.Max(cell / 2, 6);
        if (cell <= 0) return -1;
        int mid = (int)Math.Floor((x - PlotLeft) / cell), span = (int)Math.Ceiling(reach / cell) + 1, best = -1;
        double bestGap = double.MaxValue;
        for (int i = Math.Max(0, mid - span); i <= Math.Min(_columns.Count - 1, mid + span); i++)
        {
            double gap = Math.Abs(x - Centre(i));
            if (gap <= reach && gap < bestGap && has(_columns[i])) (best, bestGap) = (i, gap);
        }
        return best;
    }

    private (int Column, int Line) At(Point p)
    {
        if (!HasRoom || p.Y > ActualHeight - 18) return (-1, -1);
        if (!ByProblem) return (ColumnAt(p.X, c => c.HasAny), -1);
        int line = (int)Math.Floor(p.Y / RowHeight);
        if (line < 0 || line >= _lines.Count) return (ColumnAt(p.X, c => c.HasUpdate), -1);
        int column = ColumnAt(p.X, c => MarksOf(c, _lines[line]).Any());
        return column < 0 ? (-1, -1) : (column, line);
    }

    private static IEnumerable<CrashMark> MarksOf(CrashColumn c, CrashLine line) => c.Marks.Where(m => line.Titles.Contains(m.Row.Title));

    // ── The pointer ──

    /// <summary>Points at a column (-1: none), as the mouse does; by problem at its mark on a row.</summary>
    internal void PointAt(int column, int line = -1)
    {
        if (column < 0 || column >= _columns.Count || line >= _lines.Count) (column, line) = (-1, -1);
        if (column == _hover && line == _hoverLine) return;
        (_hover, _hoverLine) = (column, line);
        _over.InvalidateVisual();
        if (column < 0)
        {
            SetCurrentValue(HoverMarksProperty, null);
            _tip.Hide();
            return;
        }
        var c = _columns[column];
        // A blue mark under the rows is only its column's changes.
        SetCurrentValue(HoverMarksProperty, line >= 0 ? MarksOf(c, _lines[line]).ToList() : ByProblem ? null : c.Marks);
        _tip.Show(line >= 0 ? LineTipOf(_columns, column, _lines[line], OpenCommand is not null) : TipOf(_columns, column, OpenCommand is not null),
            new Rect(Centre(column) - Cell / 2, line >= 0 ? line * RowHeight : 0, Cell, RowHeight));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var (column, line) = At(e.GetPosition(this));
        Cursor = column >= 0 && (OpenCommand ?? ChangesCommand) is not null ? Cursors.Hand : null;
        PointAt(column, line);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        Cursor = null;
        PointAt(-1);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        var (column, line) = At(p);
        if (column < 0) return;
        e.Handled = true;
        var c = _columns[column];
        List<CrashMark> marks = line >= 0 ? [.. MarksOf(c, _lines[line])] : [.. c.Marks];
        PointAt(-1); // what it opens may have nothing under the pointer
        // Under the line it's the blue mark's; above it the problems', or the mark's on a column without one.
        if (c.UpdateDay is { } day && (c.Total == 0 || p.Y > PlotBottom + 1)) ChangesCommand?.Execute(day);
        else if (marks.Count > 0) OpenCommand?.Execute(new CrashPick(c, marks));
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    // ── Drawing ──

    protected override void OnRender(DrawingContext dc)
    {
        _bars.InvalidateVisual();
        _over.InvalidateVisual();
    }

    /// <summary>What's pointed at (or the list's row's columns), lit behind the bars.</summary>
    private void DrawOver(DrawingContext dc)
    {
        if (!HasRoom) return;
        double cell = Math.Max(Cell - 2, 6);
        void Column(int i) => RichHover.Lit(dc, new Rect(Centre(i) - cell / 2, 0, cell, PlotBottom + 22));
        if (_hover >= 0 && _hover < _columns.Count)
        {
            if (_hoverLine < 0) Column(_hover);
            else RichHover.Lit(dc, new Rect(Centre(_hover) - Math.Max(cell, 22) / 2, _hoverLine * RowHeight + 1, Math.Max(cell, 22), RowHeight - 2));
        }
        else if (Lit is { } row && !ByProblem)
            for (int i = 0; i < _columns.Count; i++)
                if (_columns[i].Marks.Any(m => ReferenceEquals(m.Group, row))) Column(i);
    }

    private void Draw(DrawingContext dc)
    {
        if (!HasRoom) return;
        if (ByProblem) DrawLines(dc);
        else DrawColumns(dc);
        DrawFoot(dc);
    }

    private bool IsFaded(CrashMark m) => Lit is { } lit && !ReferenceEquals(m.Group, lit);

    private void DrawColumns(DrawingContext dc)
    {
        double bottom = PlotBottom, room = bottom - NumberRoom, cell = Cell;
        double width = Math.Max(5, Math.Min(Span != CrashSpan.Day ? 26 : _columns.Count <= 14 ? 30 : 18, cell * 0.5));
        var (unit, cap) = ScaleOf(_columns.Select(c => c.Total), room);
        if (unit >= BlockFrom) unit = Math.Min(unit, Math.Max(BlockFrom, width * 1.3 + 4)); // a narrow column's blocks aren't tall slivers
        dc.DrawRectangle(ChartPaint.Grid, null, new Rect(PlotLeft, bottom, PlotRight - PlotLeft, 1));
        for (int i = 0; i < _columns.Count; i++)
        {
            var marks = _columns[i].Marks;
            int n = marks.Count;
            if (n == 0) continue;
            double x = Centre(i) - width / 2, y = bottom - 2;
            bool cut = n > cap, blocks = !cut && unit >= BlockFrom;
            // Worst at the bottom, so the colour you notice first is the one that matters.
            var kinds = marks.GroupBy(m => m.Severity).OrderByDescending(g => g.Key).ToList();
            if (blocks)
            {
                foreach (var m in kinds.SelectMany(k => k))
                {
                    Block(BrushOf(m.Severity), new Rect(x, y - unit + 4, width, unit - 4), IsFaded(m));
                    y -= unit;
                }
                continue;
            }
            // Each kind keeps a slice you can see, however few it is among the others.
            double total = Math.Max(cut ? room : n * unit, kinds.Count * 4);
            var heights = kinds.Select(k => Math.Max(4, k.Count() / (double)n * total)).ToList();
            double sum = heights.Sum();
            for (int k = 0; k < kinds.Count; k++)
            {
                double h = heights[k] * total / sum, gap = k < kinds.Count - 1 ? 1.5 : 0;
                int of = kinds[k].Count(), bright = Lit is null ? of : kinds[k].Count(m => !IsFaded(m));
                var brush = BrushOf(kinds[k].Key);
                var part = new Rect(x, y - h + gap, width, Math.Max(2, h - gap));
                Block(brush, part, faded: bright < of);
                if (bright > 0 && bright < of)
                {
                    double lit = Math.Max(2, part.Height * bright / of);
                    Block(brush, new Rect(part.X, part.Bottom - lit, part.Width, lit), faded: false);
                }
                y -= h;
            }
            if (cut)
            {
                var pen = new Pen(ChartPaint.Brush(ChartPaint.Res("SurfaceColor", 0x0A)), 2.5);
                pen.Freeze();
                foreach (double at in (double[])[9, 15]) dc.DrawLine(pen, new Point(x - 2, y + at + 3), new Point(x + width + 2, y + at - 3));
            }
            if (cut || cell >= NumberFrom)
                ChartPaint.Text(dc, this, n.ToString("N0"), new Point(Centre(i), y - 10), 10.5, cut ? ChartPaint.TextBrush : ChartPaint.Muted, ChartPaint.Align.Center, bold: cut);
        }

        void Block(Brush brush, Rect at, bool faded)
        {
            if (faded) dc.PushOpacity(0.3);
            double r = Math.Min(2.5, at.Height / 2);
            dc.DrawRoundedRectangle(brush, null, at, r, r);
            if (faded) dc.Pop();
        }
    }

    private void DrawLines(DrawingContext dc)
    {
        double cell = Cell, left = PlotLeft, right = PlotRight;
        var ink = ChartPaint.Brush(ChartPaint.Res("SurfaceColor", 0x0A));
        var counts = _lines.Select(l => _columns.Select(c => MarksOf(c, l).ToList()).ToList()).ToList();
        int most = Math.Max(4, counts.Count == 0 ? 0 : counts.Max(l => l.Max(m => m.Count)));
        for (int j = 0; j < _lines.Count; j++)
        {
            var line = _lines[j];
            double y = j * RowHeight + RowHeight / 2;
            var name = ChartPaint.Format(this, line.Name, 12.5, ChartPaint.TextBrush);
            name.MaxTextWidth = Math.Max(1, left - 12);
            name.MaxLineCount = 1;
            name.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(name, new Point(0, y - name.Height / 2));
            ChartPaint.Text(dc, this, line.Total.ToString("N0"), new Point(ActualWidth, y), 12.5, ChartPaint.Muted, ChartPaint.Align.Right);
            dc.DrawRectangle(ChartPaint.Track, null, new Rect(left, Math.Round(y + RowHeight / 2) - 0.5, right - left, 1));
            for (int i = 0; i < _columns.Count; i++)
            {
                var marks = counts[j][i];
                if (marks.Count == 0) continue;
                double size = Math.Max(3, Math.Min(cell * 0.9, 6 + 14 * Math.Sqrt(marks.Count / (double)most))), r = Math.Min(3, size / 4);
                bool faded = marks.All(IsFaded);
                if (faded) dc.PushOpacity(0.3);
                dc.DrawRoundedRectangle(BrushOf(marks.Max(m => m.Severity)), null, new Rect(Centre(i) - size / 2, y - size / 2, size, size), r, r);
                if (marks.Count > 1 && size >= 13) ChartPaint.Text(dc, this, marks.Count.ToString(), new Point(Centre(i), y), 10, ink, ChartPaint.Align.Center, bold: true);
                if (faded) dc.Pop();
            }
        }
    }

    /// <summary>The blue marks under the line, and the dates.</summary>
    private void DrawFoot(DrawingContext dc)
    {
        double cell = Cell, my = PlotBottom + 11, lastRight = double.MinValue;
        const double r = 4.5;
        int every = (int)Math.Ceiling(54 / Math.Max(0.1, cell));
        for (int i = 0; i < _columns.Count; i++)
        {
            double cx = Centre(i);
            if (_columns[i].HasUpdate)
            {
                var diamond = new StreamGeometry();
                using (var g = diamond.Open())
                {
                    g.BeginFigure(new Point(cx, my - r), true, true);
                    g.LineTo(new Point(cx + r, my), false, false);
                    g.LineTo(new Point(cx, my + r), false, false);
                    g.LineTo(new Point(cx - r, my), false, false);
                }
                diamond.Freeze();
                dc.DrawGeometry(ChangeBrush, null, diamond);
            }
            if (Label(i, cell, every) is not { } label) continue;
            double w = ChartPaint.Width(this, label, 11, ChartPaint.Label), x = Math.Clamp(cx - w / 2, 0, Math.Max(0, ActualWidth - w));
            if (x < lastRight + 6) continue;
            ChartPaint.Text(dc, this, label, new Point(x, ActualHeight - 8), 11, ChartPaint.Label);
            lastRight = x + w;
        }
    }

    /// <summary>A day's number (its month at the first and where one begins), every few days' date where they're narrow; a week's first day, or only its month.</summary>
    private string? Label(int i, double cell, int every)
    {
        var d = _columns[i].From;
        return Span switch
        {
            CrashSpan.Day when _columns.Count <= 14 => d.ToString("ddd d"),
            CrashSpan.Day when cell >= 46 => i == 0 || d.Day == 1 ? d.ToString("d MMM") : d.Day.ToString(),
            CrashSpan.Day => i % every == 0 ? d.ToString("d MMM") : null,
            CrashSpan.Week when cell >= 56 => d.ToString("d MMM"),
            CrashSpan.Week => d.Day <= 7 ? d.ToString(d.Month == 1 ? "yyyy" : "MMM") : null,
            _ => d.Month == 1 ? d.ToString("yyyy") : cell >= 34 ? d.ToString("MMM") : null,
        };
    }

    // ── The hover ──

    private const int TipRows = 6, TipChanges = 3;

    private static string Date(DateTime d) => d.ToString(d.Year == DateTime.Today.Year ? "ddd d MMM" : "ddd d MMM yyyy");

    private static string TitleOf(CrashColumn c)
    {
        if (c.Days.Count == 1)
        {
            int ago = (int)(DateTime.Today - c.From).TotalDays;
            string date = Date(c.From);
            return ago == 0 ? Lang.T($"Today, {date}") : ago == 1 ? Lang.T($"Yesterday, {date}") : date;
        }
        if (c.Span == CrashSpan.Month) return c.From.ToString("MMMM yyyy");
        string first = c.From.ToString("d MMM"), last = c.Last.ToString(c.Last.Year == DateTime.Today.Year ? "d MMM" : "d MMM yyyy");
        return Lang.T($"{first} to {last}");
    }

    private static string OpensWhat(CrashColumn c, int marks) => c.Days.Count == 1
        ? marks == 1 ? Lang.T("Click to open it") : Lang.T("Click to open the latest one")
        : c.Span == CrashSpan.Month ? Lang.T("Click to open this month") : Lang.T("Click to open this week");

    /// <summary>A day's few problems: each with its time. More, or of several days: each kind once, with how often.</summary>
    private static List<RichRow> RowsOf(CrashColumn c, IReadOnlyList<CrashMark> marks)
    {
        if (c.Days.Count == 1 && marks.Count <= TipRows)
            return [.. marks.OrderByDescending(m => m.Row.Time).Select(m => new RichRow(BrushOf(m.Severity), m.Row.Title, TimeText.Time(m.Row.Time), m.Row.Line))];
        var kinds = marks.GroupBy(m => m.Row.Title).OrderByDescending(g => g.Max(m => m.Severity)).ThenByDescending(g => g.Count()).ToList();
        return Cut(kinds.Select(g => new RichRow(BrushOf(g.Max(m => m.Severity)), g.Key,
            g.Count() > 1 ? Lang.T($"{g.Count()} times") : c.Days.Count == 1 ? TimeText.Time(g.First().Row.Time) : g.First().Row.Time.ToString("ddd d MMM"))), kinds.Skip(TipRows).Sum(g => g.Count()));
    }

    private static List<RichRow> Cut(IEnumerable<RichRow> rows, int more)
    {
        List<RichRow> some = [.. rows.Take(TipRows)];
        if (more > 0) some.Add(new(Brushes.Transparent, Lang.T($"and {more} more"), ""));
        return some;
    }

    private static RichItem Line(SystemChange c, string right)
    {
        var ink = ViewModels.TimelineKinds.Ink(c.Kind);
        return new(new RichIcon(Glyph: ViewModels.TimelineKinds.IconOf(c.Kind), Ink: ink, Back: ChartPaint.Brush(ink.Color, 0.14)), c.Shown, right);
    }

    /// <summary>What changed in a column, or where nothing did, the drivers, Windows updates and hardware of the 7 days before its problems.</summary>
    private static List<RichNote> NotesOf(IReadOnlyList<CrashColumn> columns, int i)
    {
        var c = columns[i];
        bool day = c.Days.Count == 1;
        var (label, changes) = c.Changes.Count > 0
            ? (day ? Lang.T("Changed this day") : c.Span == CrashSpan.Month ? Lang.T("Changed this month") : Lang.T("Changed this week"), c.Changes)
            : c.Total > 0 && c.Span != CrashSpan.Month
                ? (Lang.T("Changed in the 7 days before"), columns.Take(i).SelectMany(x => x.Days).TakeLast(7).SelectMany(d => d.Changes).ToList())
                : ("", []);
        if (changes.Count == 0) return [];
        List<RichItem> items = [.. changes.OrderByDescending(x => x.Time).Take(TipChanges)
            .Select(x => Line(x, day && c.Changes.Count > 0 ? TimeText.Time(x.Time) : x.Time.ToString("ddd d MMM")))];
        if (changes.Count > TipChanges) items.Add(new(null, Lang.T($"and {changes.Count - TipChanges} more")));
        return [new(label, items)];
    }

    /// <summary>What a column says on hover: its problems, and what changed then or before.</summary>
    internal static RichTip TipOf(IReadOnlyList<CrashColumn> columns, int i, bool opens)
    {
        var c = columns[i];
        int all = columns.Sum(x => x.Total);
        string click = OpensWhat(c, c.Total);
        return new RichTip(TitleOf(c))
        {
            Sub = c.Total == 0 ? Wording.NoProblems : c.Total == 1 ? Lang.T($"1 problem, of {all} in this period") : Lang.T($"{c.Total} problems, of {all} in this period"),
            Rows = RowsOf(c, c.Marks),
            Notes = NotesOf(columns, i),
            Foot = !opens ? null : c.Total == 0 ? c.Days.Count == 1 ? Lang.T("Click to see this day on Timeline") : Lang.T("Click to see the latest on Timeline")
                : c.HasUpdate ? Lang.T($"{click}. The blue mark opens Timeline.") : click,
        };
    }

    /// <summary>What a mark of a row says on hover: when, how many of the row's, each time, and what changed then or before.</summary>
    internal static RichTip LineTipOf(IReadOnlyList<CrashColumn> columns, int i, CrashLine line, bool opens)
    {
        var c = columns[i];
        List<CrashMark> marks = [.. MarksOf(c, line)];
        bool day = c.Days.Count == 1;
        return new RichTip(line.Name)
        {
            Sub = Lang.T($"{TitleOf(c)}, {marks.Count} of {line.Total} in this period"),
            Rows = line.Titles.Count > 1 ? RowsOf(c, marks)
                : Cut(marks.OrderByDescending(m => m.Row.Time).Select(m => new RichRow(BrushOf(m.Severity), day ? TimeText.Time(m.Row.Time) : m.Row.Time.ToString("ddd d MMM"),
                    day ? "" : TimeText.Time(m.Row.Time), m.Row.Line)), marks.Count - TipRows),
            Notes = NotesOf(columns, i),
            Foot = opens ? OpensWhat(c, marks.Count) : null,
        };
    }

    /// <summary>
    /// One entry per day from <paramref name="from"/> until <paramref name="to"/> (exclusive) or today, whichever is first,
    /// from the problems and changes. A custom range ending partway through a day (8 AM) includes that day.
    /// </summary>
    public static List<CrashDay> BuildDays(DateTime from, DateTime to, IEnumerable<CrashGroup> groups, IEnumerable<SystemChange> changes)
    {
        var lastOfRange = to.AddTicks(-1).Date;
        var last = lastOfRange < DateTime.Today ? lastOfRange : DateTime.Today;
        var list = new List<CrashDay>();
        for (var d = from.Date; d <= last; d = d.AddDays(1)) list.Add(new CrashDay { Day = d });
        CrashDay? DayOf(DateTime t) => t.Date < from.Date || t.Date > last ? null : list[(int)(t.Date - from.Date).TotalDays];

        var rows = groups.SelectMany(g => g.Rows.Select(r => new CrashMark(g, r, g.IsIncident ? CrashSeverity.Serious : CrashGroup.SeverityOf(r))));
        foreach (var m in rows.OrderBy(x => x.Row.Time))
            if (DayOf(m.Row.Time) is { } day)
            {
                day.Counts[(int)m.Severity]++;
                day.Problems.Add($"{TimeText.At(m.Row.Time, "h:mm tt")}  {m.Row.Title}");
                day.Marks.Add(m);
            }
        foreach (var c in changes)
            if (DayOf(c.Time) is { } day) day.Changes.Add(c);
        return list;
    }
}
