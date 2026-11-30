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

/// <summary>
/// When the problems happened (1.24.0, approved mock-up): a bar each, stacked on their day with a gap between (blue screens
/// red, serious orange, app crashes amber, a cause outside the PC grey), with a blue mark under the days a driver or
/// Windows update was installed. Tied to the list under it: hovering a day says what happened and lights its rows, and a
/// row under the pointer keeps its own bars bright. A click opens the day's latest problem, and a blue mark that day on Changes.
/// </summary>
public sealed class CrashStrip : FrameworkElement
{
    private const double Left = 8, Right = 8, Top = 4, MarkHeight = 16, AxisHeight = 20, Bar = 16, Gap = 5;

    public static readonly DependencyProperty DaysProperty = DependencyProperty.Register(
        nameof(Days), typeof(IReadOnlyList<CrashDay>), typeof(CrashStrip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender,
            (d, _) => ((CrashStrip)d).PointAt(-1)));

    public IReadOnlyList<CrashDay>? Days { get => (IReadOnlyList<CrashDay>?)GetValue(DaysProperty); set => SetValue(DaysProperty, value); }

    /// <summary>Run with the day (a DateTime) when a day with a problem is clicked.</summary>
    public static readonly DependencyProperty DayCommandProperty = DependencyProperty.Register(
        nameof(DayCommand), typeof(ICommand), typeof(CrashStrip));

    public ICommand? DayCommand { get => (ICommand?)GetValue(DayCommandProperty); set => SetValue(DayCommandProperty, value); }

    /// <summary>Run with the day when a blue mark (or a day with only changes) is clicked.</summary>
    public static readonly DependencyProperty ChangesCommandProperty = DependencyProperty.Register(
        nameof(ChangesCommand), typeof(ICommand), typeof(CrashStrip));

    public ICommand? ChangesCommand { get => (ICommand?)GetValue(ChangesCommandProperty); set => SetValue(ChangesCommandProperty, value); }

    /// <summary>The day under the pointer (null: none): the list lights its rows.</summary>
    public static readonly DependencyProperty HoverDayProperty = DependencyProperty.Register(
        nameof(HoverDay), typeof(DateTime?), typeof(CrashStrip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public DateTime? HoverDay { get => (DateTime?)GetValue(HoverDayProperty); set => SetValue(HoverDayProperty, value); }

    /// <summary>The list's row under the pointer (null: none): its day is lit and its bars stay bright.</summary>
    public static readonly DependencyProperty LitProperty = DependencyProperty.Register(
        nameof(Lit), typeof(CrashGroup), typeof(CrashStrip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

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

    private int _hover = -1;

    private double SlotWidth(int days) => (ActualWidth - Left - Right) / Math.Max(1, days);
    private double PlotBottom => ActualHeight - AxisHeight - MarkHeight;

    /// <summary>The day at a place: the nearest one with anything on it, within its own column or a few pixels (a year's days are 3 px wide).</summary>
    private int At(Point p)
    {
        if (Days is not { Count: > 0 } days || p.Y > ActualHeight - AxisHeight + 2) return -1;
        double slot = SlotWidth(days.Count), reach = Math.Max(slot / 2, 6);
        int mid = (int)Math.Floor((p.X - Left) / slot), span = (int)Math.Ceiling(reach / slot) + 1;
        int best = -1;
        double bestGap = double.MaxValue;
        for (int i = Math.Max(0, mid - span); i <= Math.Min(days.Count - 1, mid + span); i++)
        {
            double gap = Math.Abs(p.X - (Left + slot * (i + 0.5)));
            if (days[i].HasAny && gap <= reach && gap < bestGap) (best, bestGap) = (i, gap);
        }
        return best;
    }

    /// <summary>Points at a day (-1: none), as the mouse does.</summary>
    internal void PointAt(int i)
    {
        if (i == _hover) return;
        _hover = i;
        SetCurrentValue(HoverDayProperty, i >= 0 && Days is { } days && i < days.Count ? days[i].Day : (DateTime?)null);
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int i = At(e.GetPosition(this));
        Cursor = i >= 0 && (DayCommand ?? ChangesCommand) is not null ? Cursors.Hand : null;
        PointAt(i);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        Cursor = null;
        PointAt(-1);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        int i = At(p);
        if (i < 0 || Days is not { } days) return;
        var day = days[i];
        // Under the line it's the blue mark's; above it the problems', or the mark's on a day without one.
        bool mark = day.HasUpdate && (day.Total == 0 || p.Y > PlotBottom + 1);
        (mark ? ChangesCommand : DayCommand)?.Execute(day.Day);
        e.Handled = true;
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        var days = Days;
        if (days is null || days.Count == 0 || w < 80 || h < 50) return;

        var plot = new Rect(Left, Top, w - Left - Right, PlotBottom - Top);
        double slot = SlotWidth(days.Count);
        double barW = Math.Max(3, Math.Min(12, slot * 0.7));
        // Each bar 16 px with 5 between; a day with more than fit makes them all thinner, so a bar is the same on every day.
        int max = Math.Max(1, days.Max(d => d.Total));
        double scale = Math.Min(1, plot.Height / (max * (Bar + Gap)));
        double bar = Math.Max(2, Bar * scale), gap = scale < 1 ? Math.Max(1, Gap * scale) : Gap;

        Rect Column(int i)
        {
            double cw = Math.Max(slot, 8);
            return new Rect(plot.Left + slot * (i + 0.5) - cw / 2, plot.Top - 2, cw, plot.Height + MarkHeight);
        }
        if (_hover >= 0 && _hover < days.Count) RichHover.Lit(dc, Column(_hover));
        else if (Lit is { } row)
            foreach (int i in row.Rows.Select(r => (int)(r.Time.Date - days[0].Day).TotalDays).Where(i => i >= 0 && i < days.Count).Distinct())
                RichHover.Lit(dc, Column(i));

        // Baseline.
        dc.DrawRectangle(ChartPaint.Grid, null, new Rect(plot.Left, plot.Bottom, plot.Width, 1));

        for (int i = 0; i < days.Count; i++)
        {
            var d = days[i];
            if (!d.HasAny) continue;
            double cx = plot.Left + slot * (i + 0.5);
            // Worst at the bottom, so the colour you notice first is the one that matters.
            double y = plot.Bottom - 2;
            foreach (var m in d.Marks.OrderByDescending(m => m.Severity))
            {
                bool faded = Lit is { } lit && !ReferenceEquals(m.Group, lit);
                if (faded) dc.PushOpacity(0.3);
                dc.DrawRoundedRectangle(BrushOf(m.Severity), null, new Rect(cx - barW / 2, y - bar, barW, bar), Math.Min(2.5, bar / 2), Math.Min(2.5, bar / 2));
                if (faded) dc.Pop();
                y -= bar + gap;
            }

            if (d.HasUpdate)
            {
                // A small diamond: a driver or Windows update was installed that day.
                double my = plot.Bottom + MarkHeight / 2 + 1, r = 4.5;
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
        }

        // Date labels: every day for short ranges, Mondays for about a month, the 1st of each month up to a year,
        // and each new year beyond that (the first label carries its year too); "Today" always.
        var todayText = ChartPaint.Format(this, Lang.T("Today"), 11, ChartPaint.TextBrush);
        double todayX = Math.Clamp(plot.Left + slot * (days.Count - 0.5) - todayText.Width / 2, 0, w - todayText.Width);
        if (days[^1].Day == DateTime.Today) dc.DrawText(todayText, new Point(todayX, h - AxisHeight + 3));
        else todayX = double.MaxValue;
        double lastRight = double.MinValue;
        for (int i = 0; i < days.Count - 1; i++)
        {
            var day = days[i].Day;
            bool years = days.Count > 400;
            // A new year soon after the start would collide with the first label: label that year instead.
            if (i == 0 && years && days.Take(150).Any(d => d.Day.DayOfYear == 1)) continue;
            if (!(i == 0 || days.Count <= 14 || (days.Count <= 45 ? day.DayOfWeek == DayOfWeek.Monday
                : years ? day.DayOfYear == 1 : day.Day == 1))) continue;
            string text = days.Count <= 14 ? day.ToString("ddd d")
                : years ? (i == 0 ? day.ToString("MMM yyyy") : day.ToString("yyyy"))
                : day.ToString("d MMM");
            var ft = ChartPaint.Format(this, text, 11, ChartPaint.Label);
            double x = Math.Clamp(plot.Left + slot * (i + 0.5) - ft.Width / 2, 0, w - ft.Width);
            if (x < lastRight + 8 || x + ft.Width > todayX - 8) continue;
            dc.DrawText(ft, new Point(x, h - AxisHeight + 3));
            lastRight = x + ft.Width;
        }

        // The chart is short, so the box may rise above it (over the cards above).
        if (_hover >= 0 && _hover < days.Count)
            RichHover.Draw(dc, this, Tip(_hover), Column(_hover), new Rect(0, -RiseAbove, w, h + RiseAbove));
    }

    /// <summary>How far a day's hover may rise above the chart.</summary>
    private const double RiseAbove = 320;

    // The hover of the day under the pointer, made once while it stays there.
    private (IReadOnlyList<CrashDay>? Days, int Index, RichTip? Tip) _tip;

    private RichTip Tip(int i)
    {
        if (ReferenceEquals(_tip.Days, Days) && _tip.Index == i && _tip.Tip is { } made) return made;
        var tip = TipOf(Days!, i, DayCommand is not null);
        _tip = (Days, i, tip);
        return tip;
    }

    private const int TipRows = 6, TipChanges = 3;

    /// <summary>
    /// What a day says on hover: its problems with their times, and what changed that day, or where nothing did, the
    /// drivers, Windows updates and hardware of the 7 days before.
    /// </summary>
    internal static RichTip TipOf(IReadOnlyList<CrashDay> days, int i, bool opens)
    {
        var d = days[i];
        int ago = (int)(DateTime.Today - d.Day).TotalDays, all = days.Sum(x => x.Total);
        string date = d.Day.ToString(d.Day.Year == DateTime.Today.Year ? "ddd d MMM" : "ddd d MMM yyyy");
        string title = ago == 0 ? Lang.T($"Today, {date}") : ago == 1 ? Lang.T($"Yesterday, {date}") : date;
        RichItem Line(SystemChange c, string right)
        {
            var ink = ViewModels.TimelineKinds.Ink(c.Kind);
            return new(new RichIcon(Glyph: ViewModels.TimelineKinds.IconOf(c.Kind), Ink: ink, Back: ChartPaint.Brush(ink.Color, 0.14)), c.Shown, right);
        }
        var notes = new List<RichNote>();
        if (d.Changes.Count > 0)
            notes.Add(new(Lang.T("Changed this day"), [.. d.Changes.OrderByDescending(c => c.Time).Take(TipChanges).Select(c => Line(c, TimeText.Time(c.Time)))]));
        else if (d.Total > 0)
        {
            var before = days.Skip(Math.Max(0, i - 7)).Take(Math.Min(7, i)).SelectMany(x => x.Changes).OrderByDescending(c => c.Time).Take(TipChanges).ToList();
            if (before.Count > 0)
                notes.Add(new(Lang.T("Changed in the 7 days before"), [.. before.Select(c => Line(c, c.Time.ToString("ddd d MMM")))]));
        }
        int more = d.Marks.Count - TipRows;
        string click = d.Total == 1 ? Lang.T("Click to open it") : Lang.T("Click to open the latest one");
        return new RichTip(title)
        {
            Sub = d.Total == 0 ? Wording.NoProblems : d.Total == 1 ? Lang.T($"1 problem, of {all} in this period") : Lang.T($"{d.Total} problems, of {all} in this period"),
            Rows = [.. d.Marks.OrderByDescending(m => m.Row.Time).Take(TipRows).Select(m => new RichRow(BrushOf(m.Severity), m.Row.Title, TimeText.Time(m.Row.Time), m.Row.Line))],
            Aside = more > 0 ? Lang.T($"and {more} more") : null,
            Notes = notes,
            Foot = !opens ? null : d.Total == 0 ? Lang.T("Click to see this day on Changes")
                : d.HasUpdate ? Lang.T($"{click}. The blue mark opens Changes.") : click,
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
