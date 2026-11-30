using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Core;
using Rigsight.Core.Apps;
using Rigsight.Core.Reports;
using Rigsight.Core.Settings;

namespace Rigsight.Controls;

/// <summary>A stretch of hours nothing was recorded in, and why ("The PC was off from 2:41 AM to 9:25 AM."; null not known).</summary>
public sealed record GapWhy(DateTime From, DateTime To, string? Text);

/// <summary>
/// Active hours per day, stacked by app category. Each bar says its total over it where there's room, and a dashed line
/// marks the average day (the days the PC was used), so a long or short day reads without hovering (issue #9,
/// 2026-11-05; mock-up BWEhGhSQvDsiPkBQ8Tn6M6 option A). Hover a bar for that day's details.
/// </summary>
public sealed class DailyBars : FrameworkElement
{
    private const double Left = 40, Right = 8, AxisHeight = 24;
    /// <summary>Room over the plot: for the totals over the bars.</summary>
    private const double Top = 22;
    /// <summary>The narrowest slot a bar's total is written over (a month's 31 bars are too narrow; their hover says it).</summary>
    public const double TotalsFrom = 44;
    public const double TotalsFromHourly = 28;

    /// <summary>The least space between two bars' totals.</summary>
    private const double TotalGap = 8;

    /// <summary>A total in whole hours when the full one doesn't fit ("12h"); under an hour, in minutes.</summary>
    internal static string WholeHours(double sec) => sec >= 3600 ? $"{Math.Round(sec / 3600):0}h" : Units.Duration(sec);

    public static readonly DependencyProperty DaysProperty = DependencyProperty.Register(
        nameof(Days), typeof(IReadOnlyList<DayBucket>), typeof(DailyBars), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender,
            (d, e) => ((DailyBars)d).DaysChanged(e.OldValue as IReadOnlyList<DayBucket>)));

    public IReadOnlyList<DayBucket>? Days { get => (IReadOnlyList<DayBucket>?)GetValue(DaysProperty); set => SetValue(DaysProperty, value); }

    public static readonly DependencyProperty OnlyProperty = DependencyProperty.Register(
        nameof(Only), typeof(IReadOnlyList<AppCategory>), typeof(DailyBars), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, KeyInputChanged));
    /// <summary>The kinds picked in Where the time went (null: all): the rest step back, and each bar's total is theirs.</summary>
    public IReadOnlyList<AppCategory>? Only { get => (IReadOnlyList<AppCategory>?)GetValue(OnlyProperty); set => SetValue(OnlyProperty, value); }

    public static readonly DependencyProperty UsualProperty = DependencyProperty.Register(
        nameof(Usual), typeof(IReadOnlyList<double>), typeof(DailyBars), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, KeyInputChanged));
    /// <summary>
    /// Per hour: the usual active seconds in each hour on that weekday (a dashed line across the hours, as the average
    /// day's line on a week), named by <see cref="UsualName"/>. Null for none.
    /// </summary>
    public IReadOnlyList<double>? Usual { get => (IReadOnlyList<double>?)GetValue(UsualProperty); set => SetValue(UsualProperty, value); }

    public static readonly DependencyProperty UsualNameProperty = DependencyProperty.Register(
        nameof(UsualName), typeof(string), typeof(DailyBars), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, KeyInputChanged));
    /// <summary>What the usual hours are ("Usual Thursday").</summary>
    public string? UsualName { get => (string?)GetValue(UsualNameProperty); set => SetValue(UsualNameProperty, value); }

    private static readonly DependencyPropertyKey KeyPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Key), typeof(string), typeof(DailyBars), new PropertyMetadata(null));
    public static readonly DependencyProperty KeyProperty = KeyPropertyKey.DependencyProperty;

    /// <summary>
    /// What the dashed line is, for the card's heading to say beside its title ("Average day 12h 40m", "Usual Thursday");
    /// null with no line. It was a label on the line, which found no free spot when every day was near the average
    /// and sat on a bar and its total (2026-11-06; the user picked the heading, where nothing is ever under it).
    /// </summary>
    public string? Key => (string?)GetValue(KeyProperty);

    private static void KeyInputChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((DailyBars)d).UpdateKey();
        ((DailyBars)d).UpdateStates();
    }

    private void UpdateKey() => SetValue(KeyPropertyKey, KeyFor(Days, Only, Usual, UsualName, DateTime.Now));

    /// <summary>The dashed line's name (see <see cref="Key"/>): the same conditions <see cref="OnRender"/> draws the line on.</summary>
    internal static string? KeyFor(IReadOnlyList<DayBucket>? days, IReadOnlyList<AppCategory>? only, IReadOnlyList<double>? usual, string? usualName, DateTime now)
    {
        if (only is not null || days is not { Count: > 0 }) return null;
        if (IsHourly(days)) return usual is { Count: > 0 } && usualName is { Length: > 0 } ? usualName : null;
        return !IsMonthly(days) && AverageDay(days, now) is double avg ? Lang.T($"Average day {Units.Duration(avg)}") : null;
    }

    private static bool IsHourly(IReadOnlyList<DayBucket> days) => days.Count >= 2 && days[1].Day == days[0].Day.AddHours(1);
    private static bool IsMonthly(IReadOnlyList<DayBucket> days) => days.Count >= 2 && days[1].Day == days[0].Day.AddMonths(1);

    public static readonly DependencyProperty UsualDayProperty = DependencyProperty.Register(
        nameof(UsualDay), typeof(DayOfWeek?), typeof(DailyBars), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>The weekday <see cref="Usual"/> is the usual of: the hover names it ("than your usual Friday").</summary>
    public DayOfWeek? UsualDay { get => (DayOfWeek?)GetValue(UsualDayProperty); set => SetValue(UsualDayProperty, value); }

    public static readonly DependencyProperty ShowTempsProperty = DependencyProperty.Register(
        nameof(ShowTemps), typeof(bool), typeof(DailyBars), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>The hover says each bar's CPU and GPU peaks (off where a temperature graph of its own is right under it).</summary>
    public bool ShowTemps { get => (bool)GetValue(ShowTempsProperty); set => SetValue(ShowTempsProperty, value); }

    // ── Hours with nothing in them (1.24.0) ──

    internal enum HourState { Used, Idle, NotRecorded, ToCome }

    /// <summary>An hour's bar: used, on with nothing in use, not recorded, or still going on or to come.</summary>
    /// <remarks>An hour the clock skipped has no box: "not recorded" would blame the agent for an hour there never was.</remarks>
    internal static HourState StateOf(DayBucket d, DateTime now, TimeZoneInfo? zone = null) => d.ActiveSec >= 60 ? HourState.Used : d.OnSec >= 60 ? HourState.Idle
        : d.Day.AddHours(1) <= now && !Core.Data.TimeUtil.IsSkipped(d.Day, zone) ? HourState.NotRecorded : HourState.ToCome;

    public static readonly DependencyProperty ShowIdleProperty = DependencyProperty.Register(
        nameof(ShowIdle), typeof(bool), typeof(DailyBars), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, KeyInputChanged));
    /// <summary>The whole PC's hours (Reports): one on with nothing in use has a thin line on the axis, one not recorded a dashed box.</summary>
    public bool ShowIdle { get => (bool)GetValue(ShowIdleProperty); set => SetValue(ShowIdleProperty, value); }

    public static readonly DependencyProperty GapsProperty = DependencyProperty.Register(
        nameof(Gaps), typeof(IReadOnlyList<GapWhy>), typeof(DailyBars), new FrameworkPropertyMetadata(null));
    /// <summary>Why the hours with nothing recorded have none, for their hovers.</summary>
    public IReadOnlyList<GapWhy>? Gaps { get => (IReadOnlyList<GapWhy>?)GetValue(GapsProperty); set => SetValue(GapsProperty, value); }

    internal static string? WhyOf(IReadOnlyList<GapWhy>? gaps, DateTime hour) => gaps?.FirstOrDefault(g => g.From <= hour && hour < g.To)?.Text;

    public static readonly DependencyProperty LitProperty = DependencyProperty.Register(
        nameof(Lit), typeof(IReadOnlySet<int>), typeof(DailyBars), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>The columns of something pointed at beside the graph (a session on Apps): lit, the other bars stepped back. Null for none.</summary>
    public IReadOnlySet<int>? Lit { get => (IReadOnlySet<int>?)GetValue(LitProperty); set => SetValue(LitProperty, value); }

    public static readonly DependencyProperty RichProperty = DependencyProperty.Register(
        nameof(Rich), typeof(Func<int, RichTip?>), typeof(DailyBars), new FrameworkPropertyMetadata(null));
    /// <summary>A bar's rich hover, in place of the graph's own (Apps: the app's sessions in that hour).</summary>
    public Func<int, RichTip?>? Rich { get => (Func<int, RichTip?>?)GetValue(RichProperty); set => SetValue(RichProperty, value); }

    /// <summary>How far a rich hover may rise over the card's heading and reach under the axis.</summary>
    private const double RiseAbove = 140, ReachBelow = 40;

    public static readonly DependencyProperty LiveProperty = DependencyProperty.Register(
        nameof(Live), typeof(bool), typeof(DailyBars), new FrameworkPropertyMetadata(false));
    /// <summary>On screen when the minute's new figures come: the same bars glide to them, instead of just showing them.</summary>
    public bool Live { get => (bool)GetValue(LiveProperty); set => SetValue(LiveProperty, value); }

    private static readonly DependencyPropertyKey HasIdleKey = DependencyProperty.RegisterReadOnly(nameof(HasIdle), typeof(bool), typeof(DailyBars), new PropertyMetadata(false));
    public static readonly DependencyProperty HasIdleProperty = HasIdleKey.DependencyProperty;
    /// <summary>Any hour on with nothing in use is drawn: the heading's key names the line.</summary>
    public bool HasIdle => (bool)GetValue(HasIdleProperty);

    private static readonly DependencyPropertyKey HasGapsKey = DependencyProperty.RegisterReadOnly(nameof(HasGaps), typeof(bool), typeof(DailyBars), new PropertyMetadata(false));
    public static readonly DependencyProperty HasGapsProperty = HasGapsKey.DependencyProperty;
    /// <summary>Any hour not recorded is drawn: the heading's key names the box.</summary>
    public bool HasGaps => (bool)GetValue(HasGapsProperty);

    private void UpdateStates()
    {
        var states = ShowIdle && Days is { Count: > 0 } days && IsHourly(days) ? days.Select(d => StateOf(d, DateTime.Now)).ToHashSet() : [];
        SetValue(HasIdleKey, states.Contains(HourState.Idle));
        SetValue(HasGapsKey, states.Contains(HourState.NotRecorded));
    }

    /// <summary>The dashed box of an hour not recorded, on the axis (the same in both graphs).</summary>
    internal static void DrawNotRecorded(DrawingContext dc, double cx, double width, double bottom)
    {
        var pen = new Pen(ChartPaint.Faint, 1) { DashStyle = new DashStyle([3, 3], 0) };
        pen.Freeze();
        dc.DrawRoundedRectangle(null, pen, new Rect(Math.Round(cx - width / 2) + 0.5, Math.Round(bottom - 24) + 0.5, Math.Round(width), 23), 2, 2);
    }

    /// <summary>The small tag a lit column has in the graph that isn't under the pointer: its own figure for the same hour.</summary>
    internal static void DrawTag(DrawingContext dc, Visual v, string text, double cx, double y, double width)
    {
        var ft = ChartPaint.Format(v, text, 11.5, ChartPaint.TextBrush);
        double w = ft.Width + 16, h = 20, x = Math.Round(Math.Clamp(cx - w / 2, Left, Math.Max(Left, width - w - 1))) + 0.5;
        dc.DrawRoundedRectangle(ChartPaint.TooltipBg, ChartPaint.TooltipBorder, new Rect(x, Math.Round(y) + 0.5, w, h), 6, 6);
        dc.DrawText(ft, new Point(x + 8, Math.Round(y) + 0.5 + (h - ft.Height) / 2));
    }

    // ── From one period to the next (issue #11) ──

    /// <summary>What was drawn before the bars changed, each bar's seconds by kind, and the scale they were on.</summary>
    private List<Dictionary<AppCategory, double>>? _was;

    /// <summary>The bars before the change, drawn while they fade out (a swap's first half).</summary>
    private IReadOnlyList<DayBucket>? _old;
    private double _wasMaxHours;
    private double _maxHoursDrawn;
    private readonly ChartTween _tween;

    public DailyBars() => _tween = new ChartTween(this);

    /// <summary>
    /// New bars: as many as before, at the same spacing (another week, another day), each grows or shrinks from where
    /// it was; otherwise (a day's hours to a week's days) the old ones fade out and the new ones in, as the mock-up does.
    /// At once the first time, and with Windows' animations off.
    /// </summary>
    private void DaysChanged(IReadOnlyList<DayBucket>? old)
    {
        var now = Days;
        bool same = old is { Count: > 0 } && now is { Count: > 0 } && old.Count == now.Count && Spacing(old) == Spacing(now) && !ReferenceEquals(old, now);
        _was = same ? [.. old!.Select(d => new Dictionary<AppCategory, double>(d.ActiveByCategory))] : null;
        _old = old;
        _wasMaxHours = _maxHoursDrawn;
        // The same bars read again just show; with the page on screen when the minute brings more, they glide.
        bool grew = Live && same && IsVisible && Enumerable.Range(0, now!.Count).Any(i => now[i].ActiveSec != old![i].ActiveSec);
        _tween.Start(ChartTween.SameDays(old, now) && !grew ? ChartTween.Kind.None
            : same ? ChartTween.Kind.Move : old is { Count: > 0 } && now is { Count: > 0 } ? ChartTween.Kind.Swap : ChartTween.Kind.None);
        UpdateKey();
        UpdateStates();
    }

    /// <summary>Hours, days or months apart (0 with one bar).</summary>
    private static TimeSpan Spacing(IReadOnlyList<DayBucket> days) => days.Count >= 2 ? days[1].Day - days[0].Day : TimeSpan.Zero;

    /// <summary>Bar <paramref name="i"/>'s seconds by kind as drawn now: on their way from the old ones while they move.</summary>
    private IEnumerable<KeyValuePair<AppCategory, double>> Shown(DayBucket d, int i)
    {
        if (_was is not { } was || i >= was.Count || _tween.Moving is not double e) return d.ActiveByCategory;
        var old = was[i];
        return old.Keys.Union(d.ActiveByCategory.Keys).Select(c =>
            new KeyValuePair<AppCategory, double>(c, old.GetValueOrDefault(c) + (d.ActiveByCategory.GetValueOrDefault(c) - old.GetValueOrDefault(c)) * e));
    }

    private int _hover = -1;
    private static readonly Dictionary<AppCategory, Brush> Fills = [];

    public static readonly DependencyProperty LinkedProperty = DependencyProperty.Register(
        nameof(Linked), typeof(int), typeof(DailyBars), new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// The column the pointer is on in the graph under this one, on the same columns (Reports' Temperatures card, its
    /// <see cref="PeriodTemps.Hovered"/>): lit here too, without a box. -1 for none.
    /// </summary>
    public int Linked { get => (int)GetValue(LinkedProperty); set => SetValue(LinkedProperty, value); }

    private static readonly DependencyPropertyKey HoveredPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Hovered), typeof(int), typeof(DailyBars), new PropertyMetadata(-1));
    public static readonly DependencyProperty HoveredProperty = HoveredPropertyKey.DependencyProperty;

    /// <summary>The column under the pointer here, for the graph under it to light (-1 for none).</summary>
    public int Hovered => (int)GetValue(HoveredProperty);

    /// <summary>The column under the pointer changed, for what else on the page lights with it.</summary>
    public event Action? HoveredChanged;

    private void SetHover(int next)
    {
        if (next == _hover) return;
        _hover = next;
        SetValue(HoveredPropertyKey, next);
        HoveredChanged?.Invoke();
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var days = Days;
        if (days is null || days.Count == 0) return;
        double slot = (ActualWidth - Left - Right) / days.Count;
        int i = (int)Math.Floor((e.GetPosition(this).X - Left) / slot);
        SetHover(i >= 0 && i < days.Count ? i : -1);
    }

    protected override void OnMouseLeave(MouseEventArgs e) => SetHover(-1);

    // The fills are the current theme's: a picked accent turns the categories into its shades.
    private static int _fillsTheme = -1;

    private static Brush Fill(AppCategory c)
    {
        if (_fillsTheme != Services.ThemeManager.Version)
        {
            Fills.Clear();
            _fillsTheme = Services.ThemeManager.Version;
        }
        if (!Fills.TryGetValue(c, out var b))
            Fills[c] = b = ChartPaint.Brush((Color)ColorConverter.ConvertFromString(Services.ThemeManager.CategoryHex(c)));
        return b;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        var days = _tween.ShowsOld && _old is { Count: > 0 } old ? old : Days;
        if (days is null || days.Count == 0 || w < Left + Right + 40 || h < 60) return;

        var plot = new Rect(Left, Top, w - Left - Right, h - Top - AxisHeight);
        // Bars per hour (one day), per day, or per month (a year), told apart by their spacing.
        bool hourly = IsHourly(days);
        double maxSec = days.Max(d => d.ActiveSec);
        // Per hour, always the whole hour: 0 to 60 minutes, so a full hour reaches the top and a quiet one looks it
        // (issue #9: scaled to the busiest hour, ten minutes looked like a full one). Up to an hour otherwise: minutes.
        // Else hours, about four gridlines at a round step (1–6 hours for days, tens to hundreds for a year's months).
        bool minutes = hourly || maxSec <= 3600;
        double unitSec = minutes ? 60 : 3600;
        double maxUnits = hourly ? 60 : Math.Max(1, Math.Ceiling(maxSec / unitSec));
        double step = hourly ? 15 : minutes
            ? new double[] { 5, 10, 15, 20, 30 }.FirstOrDefault(x => maxUnits / x <= 4, 30)
            : new double[] { 1, 2, 4, 6, 10, 20, 25, 50, 100, 200, 250, 500 }.FirstOrDefault(x => maxUnits / x <= 5, 1000);
        maxUnits = Math.Max(step, Math.Ceiling(maxUnits / step) * step);
        double maxHours = maxUnits * unitSec / 3600;
        _maxHoursDrawn = maxHours;
        // The bars move on the scale they move from: it changes with them.
        if (_tween.Moving is double moving && _wasMaxHours > 0) maxHours = _wasMaxHours + (maxHours - _wasMaxHours) * moving;

        var gridPen = new Pen(ChartPaint.Grid, 1) { DashStyle = new DashStyle([3, 4], 0) };
        for (double u = 0; u <= maxUnits; u += step)
        {
            double y = Math.Round(plot.Bottom - plot.Height * u / maxUnits) + 0.5;
            dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            ChartPaint.Text(dc, this, minutes ? $"{u:0}m" : $"{u:0}h", new Point(plot.Left - 8, y), 11, ChartPaint.Label, ChartPaint.Align.Right);
        }
        // The bars and what's said over them fade in a swap (the scale and its lines don't, as in the mock-up).
        dc.PushOpacity(_tween.Opacity);

        double slot = plot.Width / days.Count;
        double barW = Math.Max(3, Math.Min(42, slot * 0.62));
        // An hour's total is short ("38m"): it fits over a narrower bar than a day's ("12h 45m").
        bool totals = slot >= (hourly ? TotalsFromHourly : TotalsFrom);
        // A year's report has one bar per month.
        bool monthly = IsMonthly(days);
        var now = DateTime.Now;
        var current = monthly ? new DateTime(now.Year, now.Month, 1) : hourly ? now.Date.AddHours(now.Hour) : now.Date;
        int labelEvery = hourly ? 3 : days.Count <= (monthly ? 12 : 7) ? 1 : days.Count <= 16 ? 2 : 3;

        // Each total as its bar's room allows (2026-11-06: a month's "11h 37m", "11h 42m" ran into each other at the
        // user's width): in full where every one fits over its bar with a gap, else in whole hours ("12h"), else none
        // (the hover says it). One way for all the bars, so they read alike.
        Func<double, string>? totalText = null;
        if (totals)
        {
            double room = slot - TotalGap;
            double Widest(Func<double, string> text) => days.Where(d => d.ActiveSec >= 60).Select(d => ChartPaint.Width(this, text(d.ActiveSec), 11, ChartPaint.Muted)).DefaultIfEmpty(0).Max();
            if (Widest(Units.Duration) <= room) totalText = Units.Duration;
            else if (Widest(WholeHours) <= room) totalText = WholeHours;
        }

        // The column under the pointer, here or in the graph under this one.
        int lit = _hover >= 0 ? _hover : Linked;
        for (int i = 0; i < days.Count; i++)
        {
            var d = days[i];
            double cx = plot.Left + slot * (i + 0.5);
            if (i == lit || Lit?.Contains(i) == true)
                dc.DrawRoundedRectangle(ChartPaint.Track, null, new Rect(cx - slot / 2 + 2, plot.Top, Math.Max(0, slot - 4), plot.Height), 6, 6);

            // One plain bar, each kind's piece joined square to the next and only the top rounded (StackedBar).
            double y = plot.Bottom;
            var only = Only;
            var pieces = new List<(Brush, double)>();
            // A kind picked: its pieces first (at the bottom, where they compare day to day), the rest faded over them.
            var shown = Shown(d, i).ToList();
            foreach (var (cat, sec) in shown.OrderBy(kv => only is null || only.Contains(kv.Key) ? 0 : 1).ThenByDescending(kv => kv.Value))
            {
                double bh = sec / 3600 / maxHours * plot.Height;
                if (bh < 0.5) continue;
                Brush fill = Fill(cat);
                if (only is not null && !only.Contains(cat))
                {
                    fill = fill.Clone();
                    fill.Opacity = 0.22;
                    fill.Freeze();
                }
                pieces.Add((fill, bh));
                y -= bh;
            }
            bool back = Lit is { Count: > 0 } set && !set.Contains(i);
            if (back) dc.PushOpacity(0.2);
            StackedBar.Draw(dc, cx - barW / 2, barW, plot.Bottom, pieces);
            if (back) dc.Pop();
            // An hour with nothing in it: on with nothing in use, or not recorded at all.
            if (ShowIdle && hourly && only is null && StateOf(d, now) is var state)
            {
                if (state == HourState.Idle) dc.DrawRoundedRectangle(ChartPaint.Faint, null, new Rect(cx - barW / 2, plot.Bottom - 3, barW, 3), 1, 1);
                else if (state == HourState.NotRecorded) DrawNotRecorded(dc, cx, barW, plot.Bottom);
            }
            // Its total over it (the picked kind's alone, when one is).
            double shownSec = only is null ? (_tween.Moving is null ? d.ActiveSec : shown.Sum(kv => kv.Value)) : shown.Where(kv => only.Contains(kv.Key)).Sum(kv => kv.Value);
            if (totalText is not null && shownSec >= (hourly ? 600 : 60))
            {
                string total = totalText(shownSec);
                ChartPaint.Text(dc, this, total, new Point(cx, y - 9), 11, i == lit || only is not null ? ChartPaint.TextBrush : ChartPaint.Muted, ChartPaint.Align.Center);
            }

            // Hours every three from midnight; more than a year of months at each quarter (January as its year);
            // otherwise count from the right, so today (the last bar) always has a label.
            bool labelled = hourly ? i % labelEvery == 0
                : monthly && days.Count > 12 ? d.Day.Month % 3 == 1
                : (days.Count - 1 - i) % labelEvery == 0;
            if (labelled)
            {
                string label = hourly ? d.Day.ToString(TimeText.Fit("h tt"))
                    : monthly ? (days.Count > 12 && d.Day.Month == 1 ? d.Day.ToString("yyyy") : d.Day.ToString("MMM"))
                    : d.Day == DateTime.Today ? Lang.T("Today") : days.Count <= 7 ? d.Day.ToString("ddd d") : d.Day.Day.ToString();
                var brush = d.Day == current ? ChartPaint.TextBrush : ChartPaint.Label;
                ChartPaint.Text(dc, this, label, new Point(cx, h - AxisHeight / 2), 11, brush, ChartPaint.Align.Center);
            }
        }

        // The average day, as a dashed line (not for a year's months: they aren't days). Its name and figure are in the
        // card's heading (see Key), where nothing is ever under them.
        if (Only is null && !hourly && !monthly && AverageDay(days, now) is double avg && avg / 3600 <= maxHours)
        {
            double y = Math.Round(plot.Bottom - plot.Height * avg / 3600 / maxHours) + 0.5;
            var avgPen = new Pen(ChartPaint.Muted, 1.2) { DashStyle = new DashStyle([5, 4], 0) };
            avgPen.Freeze();
            dc.DrawLine(avgPen, new Point(plot.Left, y), new Point(plot.Right, y));
        }

        // Per hour: the usual for that weekday, hour by hour, as a dashed line stepping across the hours.
        if (Only is null && hourly && Usual is { Count: > 0 } usual)
        {
            var usualPen = new Pen(ChartPaint.Muted, 1.2) { DashStyle = new DashStyle([5, 4], 0) };
            usualPen.Freeze();
            var line = new StreamGeometry();
            using (var g = line.Open())
            {
                for (int i = 0; i < days.Count; i++)
                {
                    double sec = Math.Min(3600, usual[days[i].Day.Hour % usual.Count]);
                    double y = Math.Round(plot.Bottom - plot.Height * sec / 3600 / maxHours) + 0.5;
                    var a = new Point(plot.Left + slot * i, y);
                    if (i == 0) g.BeginFigure(a, false, false); else g.LineTo(a, true, false);
                    g.LineTo(new Point(plot.Left + slot * (i + 1), y), true, false);
                }
            }
            line.Freeze();
            dc.DrawGeometry(null, usualPen, line);
            // Named in the card's heading (see Key).
        }
        dc.Pop();

        // Lit from the graph under this one: what this column was, in a small tag.
        if (_hover < 0 && Linked >= 0 && Linked < days.Count)
        {
            var l = days[Linked];
            string said = l.ActiveSec >= 60 ? Lang.T($"{Units.Duration(l.ActiveSec)} active") : hourly && StateOf(l, now) == HourState.NotRecorded ? Core.Wording.NotRecorded
                : l.Day > now ? Lang.T("Still to come") : Lang.T("No activity");
            DrawTag(dc, this, said, plot.Left + slot * (Linked + 0.5), 0, w);
        }
        if (_hover >= 0 && _hover < days.Count && Rich?.Invoke(_hover) is { } rich)
            RichHover.Draw(dc, this, rich, new Rect(plot.Left + slot * _hover + 2, plot.Top, Math.Max(0, slot - 4), plot.Height), new Rect(0, -RiseAbove, w, h + RiseAbove + ReachBelow));
        else if (_hover >= 0 && _hover < days.Count)
            DrawHover(dc, days, _hover, plot, slot, barW, hourly, monthly, now);
    }

    /// <summary>
    /// The bar's box (2026-11-06, mock-up ReK33EVbdKbsoarY7jwYXQ): the time and its total; how it compares with a usual
    /// that's named ("16m more than your usual Friday (33m)"); a thin bar of the split; each kind with a dot, its time
    /// and its share in columns (System, Other and anything under a minute as Everything else, as in Where the time
    /// went); then the apps longest in front with their icons. Its bottom at the graph's when it's taller than the graph
    /// (it rises over the card's heading rather than run under the card below).
    /// </summary>
    private void DrawHover(DrawingContext dc, IReadOnlyList<DayBucket> days, int i, Rect plot, double slot, double barW, bool hourly, bool monthly, DateTime now)
    {
        var d = days[i];
        DateTime end = hourly ? d.Day.AddHours(1) : monthly ? d.Day.AddMonths(1) : d.Day.AddDays(1);
        string title = hourly ? $"{TimeText.At(d.Day, "h tt")} – {TimeText.At(end, "h tt")}" : TimeText.At(d.Day, monthly ? "MMMM yyyy" : "dddd, d MMM");
        string? total = d.ActiveSec >= 60 ? Units.Duration(d.ActiveSec) : null;
        var state = hourly && ShowIdle ? StateOf(d, now) : HourState.Used;
        string? note = d.ActiveSec >= 60 ? Against(days, d, hourly, monthly, now, end) : d.Day > now ? Lang.T("Still to come")
            : state == HourState.NotRecorded ? Core.Wording.NotRecorded : state == HourState.Idle ? Lang.T($"On, with nothing in use, {Units.Duration(d.OnSec)}") : Lang.T("No activity");
        // Why nothing was recorded, under it.
        string? why = state == HourState.NotRecorded ? WhyOf(Gaps, d.Day) : null;
        var kinds = Kinds(d);
        var front = d.Front.Where(f => f.Sec >= 60).Take(3).ToList();
        var temps = new List<(string Text, Brush Brush)>();
        if (ShowTemps && d.CpuTempMax is double c) temps.Add((Lang.T($"CPU peak {Units.TempShort(c)}"), ChartPaint.Brush(ChartPaint.Cpu)));
        if (ShowTemps && d.GpuTempMax is double g) temps.Add((Lang.T($"GPU peak {Units.TempShort(g)}"), ChartPaint.Brush(ChartPaint.Gpu)));

        const double pad = 12, rowH = 20, appH = 22, icon = 16, timeW = 58, shareW = 40;
        var head = ChartPaint.Format(this, title, 13, ChartPaint.TextBrush, bold: true);
        var sum = total is null ? null : ChartPaint.Format(this, total, 15, ChartPaint.TextBrush, bold: true);
        var noteFt = note is null ? null : ChartPaint.Format(this, note, 12, ChartPaint.Muted);
        var whyFt = why is null ? null : ChartPaint.Format(this, why, 12, ChartPaint.Muted);
        string heading = Lang.T("LONGEST IN FRONT");
        double inner = Math.Max(260, Math.Max(head.Width + 16 + (sum?.Width ?? 0), Math.Max(noteFt?.Width ?? 0, whyFt?.Width ?? 0)));
        foreach (var (name, _, _) in kinds) inner = Math.Max(inner, 14 + ChartPaint.Width(this, name, 12, ChartPaint.TextBrush) + 8 + timeW + shareW);
        foreach (var f in front) inner = Math.Max(inner, icon + 8 + ChartPaint.Width(this, f.Name, 12, ChartPaint.TextBrush) + 8 + timeW);
        inner = Math.Min(inner, 360);
        double hBox = pad * 2 + Math.Max(head.Height, sum?.Height ?? 0) + (noteFt is null ? 0 : noteFt.Height + 3) + (whyFt is null ? 0 : whyFt.Height + 3)
            + (kinds.Count == 0 ? 0 : 16 + kinds.Count * rowH) + (front.Count == 0 ? 0 : 10 + rowH + front.Count * appH) + (temps.Count == 0 ? 0 : 6 + temps.Count * rowH);
        double wBox = inner + pad * 2;
        double cx = plot.Left + slot * (i + 0.5);
        double x = cx + barW / 2 + 10 + wBox > ActualWidth ? cx - barW / 2 - 10 - wBox : cx + barW / 2 + 10;
        var box = new Rect(Math.Round(Math.Max(0, x)) + 0.5, Math.Round(Math.Min(plot.Top, ActualHeight - hBox)) + 0.5, wBox, hBox);
        dc.DrawRoundedRectangle(ChartPaint.TooltipBg, ChartPaint.TooltipBorder, box, 8, 8);

        double lx = box.Left + pad, right = box.Right - pad, y = box.Top + pad;
        double lineH = Math.Max(head.Height, sum?.Height ?? 0);
        dc.DrawText(head, new Point(lx, y + (lineH - head.Height) / 2));
        if (sum is not null) dc.DrawText(sum, new Point(right - sum.Width, y + (lineH - sum.Height) / 2));
        y += lineH;
        if (noteFt is not null)
        {
            dc.DrawText(noteFt, new Point(lx, y + 3));
            y += noteFt.Height + 3;
        }
        if (whyFt is not null)
        {
            dc.DrawText(whyFt, new Point(lx, y + 3));
            y += whyFt.Height + 3;
        }
        if (kinds.Count > 0)
        {
            // The split: one thin bar in the graph's colours, a hairline between the kinds.
            y += 8;
            double all = kinds.Sum(k => k.Sec), bx = lx;
            dc.PushClip(new RectangleGeometry(new Rect(lx, y, inner, 6), 3, 3));
            foreach (var (_, sec, brush) in kinds)
            {
                double bw = inner * sec / all;
                dc.DrawRectangle(brush, null, new Rect(bx, y, Math.Max(0, bw - 2), 6));
                bx += bw;
            }
            dc.Pop();
            y += 8;
            foreach (var (name, sec, brush) in kinds)
            {
                double my = y + rowH / 2;
                dc.DrawEllipse(brush, null, new Point(lx + 4, my), 4, 4);
                ChartPaint.Text(dc, this, name, new Point(lx + 14, my), 12, ChartPaint.TextBrush);
                ChartPaint.Text(dc, this, Units.Duration(sec), new Point(right - shareW, my), 12, ChartPaint.TextBrush, ChartPaint.Align.Right, bold: true);
                ChartPaint.Text(dc, this, $"{Math.Round(sec / all * 100):0}%", new Point(right, my), 12, ChartPaint.Muted, ChartPaint.Align.Right);
                y += rowH;
            }
        }
        if (front.Count > 0)
        {
            y += 10;
            ChartPaint.Text(dc, this, heading, new Point(lx, y + rowH / 2), 11, ChartPaint.Muted, bold: true);
            y += rowH;
            foreach (var f in front)
            {
                double my = y + appH / 2;
                if (Services.IconCache.Get(f.Path) is { } img) dc.DrawImage(img, new Rect(lx, my - icon / 2, icon, icon));
                else
                {
                    dc.DrawRoundedRectangle(ChartPaint.Track, null, new Rect(lx, my - icon / 2, icon, icon), 4, 4);
                    ChartPaint.Text(dc, this, f.Name.Length > 0 ? f.Name[..1].ToUpperInvariant() : "?", new Point(lx + icon / 2, my), 10, ChartPaint.Muted, ChartPaint.Align.Center, bold: true);
                }
                var name = ChartPaint.Format(this, f.Name, 12, ChartPaint.TextBrush);
                name.MaxTextWidth = Math.Max(10, inner - icon - 8 - timeW);
                name.MaxLineCount = 1;
                name.Trimming = TextTrimming.CharacterEllipsis;
                dc.DrawText(name, new Point(lx + icon + 8, my - name.Height / 2));
                ChartPaint.Text(dc, this, Units.Duration(f.Sec), new Point(right, my), 12, ChartPaint.Muted, ChartPaint.Align.Right);
                y += appH;
            }
        }
        if (temps.Count > 0)
        {
            y += 6;
            foreach (var (text, brush) in temps)
            {
                ChartPaint.Text(dc, this, text, new Point(lx, y + rowH / 2), 12, brush);
                y += rowH;
            }
        }
    }

    /// <summary>
    /// The bar's kinds, biggest first, as Where the time went has them: System, Other and anything under a minute (or
    /// under a fiftieth of the bar) together as Everything else, at the end.
    /// </summary>
    internal static List<(string Name, double Sec, Brush Brush)> Kinds(DayBucket d)
    {
        double all = d.ActiveByCategory.Values.Sum();
        var shown = new List<(string, double, Brush)>();
        double rest = 0;
        foreach (var (cat, sec) in d.ActiveByCategory.OrderByDescending(kv => kv.Value))
        {
            if (cat is AppCategory.Other or AppCategory.System || sec < 60 || sec < all / 50) rest += sec;
            else shown.Add((AppCatalog.Label(cat), sec, Fill(cat)));
        }
        if (rest >= 60) shown.Add((Lang.T("Everything else"), rest, Fill(AppCategory.System)));
        return shown;
    }

    /// <summary>
    /// How the bar compares, with what it's set against named: an hour with the usual for that weekday ("16m more than
    /// your usual Friday (33m)"), a day with the average day. Only once it's over (an hour or a day still going on
    /// would always be "less"); none for a year's months.
    /// </summary>
    private string? Against(IReadOnlyList<DayBucket> days, DayBucket d, bool hourly, bool monthly, DateTime now, DateTime end)
    {
        if (end > now || monthly) return null;
        if (hourly)
        {
            if (Usual is not { Count: > 0 } usual || UsualDay is not { } weekday) return null;
            double was = Math.Min(3600, usual[d.Day.Hour % usual.Count]);
            if (was < 60) return null;
            string day = Core.Reports.PeriodWords.DayName(weekday), by = Units.Duration(Math.Abs(d.ActiveSec - was)), usualText = Units.Duration(was);
            return Math.Abs(d.ActiveSec - was) < 3 * 60 ? Lang.T($"About the same as your usual {day} ({usualText})")
                : d.ActiveSec > was ? Lang.T($"{by} more than your usual {day} ({usualText})") : Lang.T($"{by} less than your usual {day} ({usualText})");
        }
        if (AverageDay(days, now) is not double avg) return null;
        string diff = Units.Duration(Math.Abs(d.ActiveSec - avg)), avgText = Units.Duration(avg);
        return Math.Abs(d.ActiveSec - avg) < 15 * 60 ? Lang.T($"About the same as the average day ({avgText})")
            : d.ActiveSec > avg ? Lang.T($"{diff} more than the average day ({avgText})") : Lang.T($"{diff} less than the average day ({avgText})");
    }

    /// <summary>
    /// The average active time of the days the PC was used, today left out while it's going on (half a day would pull it
    /// down). Null with fewer than two such days: one day is its own average.
    /// </summary>
    internal static double? AverageDay(IReadOnlyList<DayBucket> days, DateTime now)
    {
        var used = days.Where(d => d.ActiveSec >= 60 && d.Day < now.Date).Select(d => d.ActiveSec).ToList();
        return used.Count >= 2 ? used.Average() : null;
    }
}
