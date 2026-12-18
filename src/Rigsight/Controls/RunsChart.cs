using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Rigsight.Core;
using Rigsight.Core.Games;

namespace Rigsight.Controls;

/// <summary>
/// A point of "How it runs" over a range: one play, or a week of plays over a long range. Its frame rate, 1% low and
/// stutters an hour (plays with frame data), and whether it opens (a play with frame data, or a week). A play's own RAM
/// (MB, its average and highest over the hours it touched) for the hover.
/// </summary>
/// <remarks>
/// <see cref="SoundCuts"/>: how many times the sound cut out in it (see SoundDropouts.OfApp), said in its hover when any.
/// <see cref="Stutters"/>: how many there were (its marker's count), null without frames. <see cref="Rich"/>: its hover, made
/// when first shown (1.24.0). <see cref="GpuMax"/>, <see cref="Ended"/> and <see cref="EndedWarm"/> are for it.
/// </remarks>
public sealed record RunsPoint(DateTime At, DateTime End, double ActiveSec, double Fps, double? Low, double? StuttersAnHour, int Plays, bool IsWeek,
    bool CanOpen, bool PowerCut, double? Gpu, double? Watts, double? MemAvg = null, double? MemMax = null, HoverNote? Cause = null, int SoundCuts = 0,
    int? Stutters = null, Func<RichTip>? Rich = null, double? GpuMax = null, string? Ended = null, bool EndedWarm = false, double? LongAnHour = null);

/// <summary>
/// A driver or the game updated. A graphics driver: a flag on a dashed line with its name. The game's own update: a short
/// tick on the top edge, its name in the hover (2026-12-17, approved canvas: Dota 2 updated 21 times in 30 days).
/// </summary>
public sealed record RunsMark(DateTime Time, string Label, string Title, bool Game = false);

/// <summary>A minute of one play, from its frames: the true average, 1% low and its stutters, and a line about its stutters' possible cause (driver activity) when there is one.</summary>
/// <remarks><see cref="Rich"/>: since 1.23.0 the minute's rich hover (what the game and the PC were doing, see StutterStretches), made when first shown; null: the plain box.</remarks>
public sealed record RunsMinute(DateTime At, double? Fps, double? Low, int Stutters, HoverNote? Note = null, int SoundCuts = 0, Func<RichTip>? Rich = null);

/// <summary>
/// A stretch of the play where its stutters bunched up (1.23.0, "Where it stuttered"): a faint wash of its colour (a
/// palette colour's key, "PinkColor") over its minutes, stronger with a bar along its top when it's the one picked.
/// </summary>
public sealed record RunsStretch(DateTime From, DateTime To, string ColorKey, bool Picked);

/// <summary>
/// The Games page's "How it runs" as one chart (approved mock-ups "How it runs, as one chart", 2026-10-27, and "A game's page,
/// for 1.24", 2026-11-29): the plays over the range picked, or one play a minute at a time, in frames a second on the same
/// scale. Over a range, one mark a play (a week past two months): a filled dot for its average and a hollow one for its 1% low
/// with a thin line between, nothing joining separate plays, and its stutters as a count under it. The days start at the first
/// play, the empty ones before it said once as "No plays"; plays on the same day stand apart so each can be picked. Over weeks,
/// three or more without a play are said too. Inside a play: solid line the average, dashed the 1% low, the band between them
/// most frames, an amber tick a stutter. Switching to a play zooms into its dot, and back out again (at once with Windows'
/// animations off). Updates are flags with their name beside them only where it fits.
/// </summary>
public sealed class RunsChart : FrameworkElement
{
    private const double Left = 44, Right = 14, Top = 34, Bottom = 24;
    /// <summary>The lane under a play's minutes: a bar a minute of its stutters (2026-12-17, approved canvas; was a tick each).</summary>
    private const double Rail = 36;
    /// <summary>The lane under the plays: each one's stutters of 50 ms or longer, an hour.</summary>
    private const double LongLane = 30;

    /// <summary>
    /// The "Sound" fact in a play's or a minute's hover (approved mock-up board 7, 2026-11-22): how many times the sound cut
    /// out in it, in the warm brush; null when it didn't.
    /// </summary>
    internal static ChartPaint.HoverFact? SoundFact(int cuts, bool minute, Brush warm) => cuts switch
    {
        <= 0 => null,
        1 => new(Lang.T("Sound"), minute ? Lang.T("Cut out once in this minute") : Lang.T("Cut out once"), warm),
        _ => new(Lang.T("Sound"), minute ? Lang.T($"Cut out {cuts} times in this minute") : Lang.T($"Cut out {cuts} times"), warm),
    };

    public static readonly DependencyProperty PointsProperty = Register<IReadOnlyList<RunsPoint>?>(nameof(Points), null);
    public static readonly DependencyProperty MarksProperty = Register<IReadOnlyList<RunsMark>?>(nameof(Marks), null);
    public static readonly DependencyProperty FromProperty = Register(nameof(From), DateTime.MinValue);
    public static readonly DependencyProperty ToProperty = Register(nameof(To), DateTime.MinValue);
    public static readonly DependencyProperty MinutesProperty = Register<IReadOnlyList<RunsMinute>?>(nameof(Minutes), null);
    public static readonly DependencyProperty StuttersProperty = Register<IReadOnlyList<Stutter>?>(nameof(Stutters), null);
    public static readonly DependencyProperty PlayStartProperty = Register<DateTime?>(nameof(PlayStart), null);
    public static readonly DependencyProperty StretchesProperty = Register<IReadOnlyList<RunsStretch>?>(nameof(Stretches), null);
    public static readonly DependencyProperty ShowPlayProperty = DependencyProperty.Register(nameof(ShowPlay), typeof(bool), typeof(RunsChart),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((RunsChart)d).ZoomTo((bool)e.NewValue)));

    /// <summary>0 the plays, 1 the play; between, the zoom from one to the other.</summary>
    private static readonly DependencyProperty ZoomProperty = Register(nameof(Zoom), 0.0);

    private static DependencyProperty Register<T>(string name, T fallback) =>
        DependencyProperty.Register(name, typeof(T), typeof(RunsChart), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<RunsPoint>? Points { get => (IReadOnlyList<RunsPoint>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public IReadOnlyList<RunsMark>? Marks { get => (IReadOnlyList<RunsMark>?)GetValue(MarksProperty); set => SetValue(MarksProperty, value); }
    /// <summary>The range the plays are drawn over.</summary>
    public DateTime From { get => (DateTime)GetValue(FromProperty); set => SetValue(FromProperty, value); }
    public DateTime To { get => (DateTime)GetValue(ToProperty); set => SetValue(ToProperty, value); }
    /// <summary>The play shown: its minutes and stutters, and when it started (its dot is where the zoom starts).</summary>
    public IReadOnlyList<RunsMinute>? Minutes { get => (IReadOnlyList<RunsMinute>?)GetValue(MinutesProperty); set => SetValue(MinutesProperty, value); }
    public IReadOnlyList<Stutter>? Stutters { get => (IReadOnlyList<Stutter>?)GetValue(StuttersProperty); set => SetValue(StuttersProperty, value); }
    public DateTime? PlayStart { get => (DateTime?)GetValue(PlayStartProperty); set => SetValue(PlayStartProperty, value); }
    public bool ShowPlay { get => (bool)GetValue(ShowPlayProperty); set => SetValue(ShowPlayProperty, value); }
    /// <summary>The play's stretches, lit over its minutes (see <see cref="RunsStretch"/>).</summary>
    public IReadOnlyList<RunsStretch>? Stretches { get => (IReadOnlyList<RunsStretch>?)GetValue(StretchesProperty); set => SetValue(StretchesProperty, value); }
    private double Zoom => (double)GetValue(ZoomProperty);

    /// <summary>A play, or a week, was clicked.</summary>
    public event Action<RunsPoint>? Opened;

    private int _hover = -1, _hoverMinute = -1, _hoverMark = -1;
    private readonly List<double> _xs = [];
    private readonly List<double> _minuteXs = [];
    private readonly List<(Rect Hit, RunsMark Mark)> _flags = [];

    public RunsChart()
    {

        KeptPicture.Keep(this);
        // Not clipped by the element: the chart clips its own drawing, and a minute's rich hover may rise above it (over
        // the card's heading, as Power's does).
        ClipToBounds = false;
        // Drawn already shown (a page opened on a play): no zoom to watch.
        Loaded += (_, _) => SetValue(ZoomProperty, ShowPlay ? 1.0 : 0.0);
    }

    protected override Size MeasureOverride(Size available) => new(double.IsInfinity(available.Width) ? 600 : available.Width, 250);

    private void ZoomTo(bool play)
    {
        _hover = _hoverMinute = _hoverMark = -1;
        if (!IsLoaded || !SystemParameters.ClientAreaAnimation)
        {
            BeginAnimation(ZoomProperty, null);
            SetValue(ZoomProperty, play ? 1.0 : 0.0);
            return;
        }
        BeginAnimation(ZoomProperty, new DoubleAnimation(play ? 1 : 0, Services.Motion.Standard) { EasingFunction = Services.Motion.Ease });
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        double z = Zoom;
        int hover = -1, minute = -1, mark = -1;
        if (z <= 0.001)
        {
            mark = _flags.FindIndex(f => f.Hit.Contains(p));
            if (mark < 0) hover = Nearest(_xs, p.X);
        }
        else if (z >= 0.999) minute = Nearest(_minuteXs, p.X);
        Cursor = hover >= 0 && Points is { } pts && hover < pts.Count && pts[hover].CanOpen ? Cursors.Hand : null;
        if (hover != _hover || minute != _hoverMinute || mark != _hoverMark) { (_hover, _hoverMinute, _hoverMark) = (hover, minute, mark); InvalidateVisual(); }
    }

    private static int Nearest(List<double> xs, double x)
    {
        int best = -1;
        for (int i = 0; i < xs.Count; i++) if (best < 0 || Math.Abs(xs[i] - x) < Math.Abs(xs[best] - x)) best = i;
        return best;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        // Drawn again only if something was lit: a page scrolling past the chart left it every time, and each redraw
        // made its kept picture again (2026-12-18).
        if (_hover < 0 && _hoverMinute < 0 && _hoverMark < 0) return;
        _hover = _hoverMinute = _hoverMark = -1;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (Zoom <= 0.001 && _hover >= 0 && Points is { } pts && _hover < pts.Count && pts[_hover].CanOpen) Opened?.Invoke(pts[_hover]);
    }

    /// <summary>The least room between two dates under the chart.</summary>
    private const double DateGap = 6;

    /// <summary>
    /// The dates under the plays on a chart <paramref name="width"/> wide, oldest first (each drawn at <see cref="DateX"/>,
    /// <paramref name="measure"/> saying how wide its text is): past two months the months (every one, or every 2nd, 3rd,
    /// 6th or 12th as they fit), else the days at noon counted back from the last (every one with its weekday, or every
    /// 2nd, 5th, 7th, 10th, 14th or 30th). The first month has its year, and so does each one where the year turns: with
    /// every 2nd month or more January is often skipped, and "Dec" left of "Oct" with no year read as out of order
    /// (2026-11-11). A date that would touch the one before it is left out; the first, pushed in off the chart's edge onto
    /// the next, goes instead, and the next becomes the first (with the year). Day and month names in the language in use.
    /// </summary>
    internal static List<(DateTime At, string Text)> DateTicks(DateTime from, DateTime to, double width, Func<string, double> measure)
    {
        double room = width - Left - Right;
        double span = (Math.Max(to.Ticks, from.Ticks + TimeSpan.TicksPerHour) - from.Ticks) / (double)TimeSpan.TicksPerDay;
        bool months = span > 62;
        var dates = new List<DateTime>();
        string fmt;
        if (months)
        {
            int step = new[] { 1, 2, 3, 6 }.FirstOrDefault(s => room / (span / 30.4 / s) >= 56, 12);
            for (var d = new DateTime(from.Year, from.Month, 1).AddMonths(1); d < to; d = d.AddMonths(step)) dates.Add(d);
            fmt = "MMM";
        }
        else
        {
            int step = new[] { 1, 2, 5, 7, 10, 14 }.FirstOrDefault(s => room / (span / s) >= (s == 1 ? 96 : 64), 30);
            fmt = step == 1 ? "ddd d MMM" : "d MMM";
            for (var d = to.Date; d >= from.Date; d = d.AddDays(-step))
                if (d.AddHours(12) >= from && d.AddHours(12) <= to) dates.Insert(0, d.AddHours(12));
        }

        var kept = new List<(DateTime At, string Text, double X, double W)>();
        foreach (var at in dates)
        {
            var label = Place(at, kept.Count > 0 ? kept[^1].At : null);
            if (kept.Count > 0 && label.X - label.W / 2 < kept[^1].X + kept[^1].W / 2 + DateGap)
            {
                if (kept.Count > 1 || Math.Abs(kept[0].X - DateX(kept[0].At, from, to, width, clamp: false)) < 0.5) continue;
                kept.Clear();
                label = Place(at, null);
            }
            kept.Add(label);
        }
        return [.. kept.Select(k => (k.At, k.Text))];

        (DateTime At, string Text, double X, double W) Place(DateTime at, DateTime? before)
        {
            string text = at.ToString(months && (before is not { } b || b.Year != at.Year) ? "MMM yyyy" : fmt);
            return (at, text, DateX(at, from, to, width), measure(text));
        }
    }

    /// <summary>Where a date's label is centred on a chart <paramref name="width"/> wide: at its time, kept clear of the edges.</summary>
    internal static double DateX(DateTime at, DateTime from, DateTime to, double width, bool clamp = true)
    {
        double f = from.Ticks, t = Math.Max(to.Ticks, from.Ticks + TimeSpan.TicksPerHour);
        double x = Left + (at.Ticks - f) / (t - f) * (width - Left - Right);
        return clamp ? Math.Clamp(x, Left + 28, width - Right - 28) : x;
    }

    // ── Where the plays stand ──

    /// <summary>The "No plays" box before the first play, and the space after it.</summary>
    private const double LeadWidth = 116, LeadGap = 10;

    /// <summary>The least space between two marks, so each can be picked.</summary>
    internal const double MarkGap = 13;

    /// <summary>Weeks in a row without a play that are said as "No plays" over a long range.</summary>
    internal const int GapWeeks = 3;

    /// <summary>
    /// The days of a range with plays (never weeks): whole days from the first play's (<see cref="Lead"/>: the empty ones before
    /// it are one "No plays" box), each <see cref="DayWidth"/> wide from <see cref="X0"/>.
    /// </summary>
    internal readonly record struct DayAxis(DateTime Start, int Days, bool Lead, double X0, double DayWidth)
    {
        public double X(DateTime t) => X0 + (t - Start).TotalDays * DayWidth;

        public static DayAxis Of(IReadOnlyList<RunsPoint> pts, DateTime from, DateTime to, double width)
        {
            var start = from.Date;
            var end = to.TimeOfDay == TimeSpan.Zero && to > from ? to : to.Date.AddDays(1);
            var first = pts.Count > 0 ? pts.Min(p => p.At).Date : start;
            // A play that began before the range and ran into it stands on the range's first day.
            bool lead = first > start;
            var a = lead ? first : start;
            int days = Math.Max(1, (int)Math.Round((end - a).TotalDays));
            double x0 = Left + (lead ? LeadWidth + LeadGap : 0);
            return new DayAxis(a, days, lead, x0, Math.Max(1, (width - Right - x0) / days));
        }
    }

    /// <summary>
    /// Where each play's mark stands (oldest first): its day's middle, the plays of one day beside each other, and none closer
    /// than <see cref="MarkGap"/> to the one before where the plays leave room (else as far apart as they can be).
    /// </summary>
    internal static List<double> MarkXs(IReadOnlyList<DateTime> at, DayAxis axis, double right)
    {
        var xs = new List<double>(at.Count);
        for (int i = 0; i < at.Count;)
        {
            int day = Math.Max(0, (int)Math.Floor((at[i].Date - axis.Start).TotalDays)), j = i;
            while (j < at.Count && Math.Max(0, (int)Math.Floor((at[j].Date - axis.Start).TotalDays)) == day) j++;
            int n = j - i;
            double off = Math.Max(MarkGap, Math.Min(18, axis.DayWidth / (n + 0.4)));
            for (int k = 0; k < n; k++) xs.Add(axis.X0 + (day + 0.5) * axis.DayWidth + (k - (n - 1) / 2.0) * off);
            i = j;
        }
        double gap = Math.Min(MarkGap, (right - axis.X0) / Math.Max(1, at.Count));
        double lo = axis.X0 + gap / 2, hi = right - gap / 2;
        for (int i = 0; i < xs.Count; i++) xs[i] = Math.Max(xs[i], i == 0 ? lo : xs[i - 1] + gap);
        for (int i = xs.Count - 1; i >= 0; i--) xs[i] = Math.Min(xs[i], i == xs.Count - 1 ? hi : xs[i + 1] - gap);
        return xs;
    }

    /// <summary>
    /// The stretches of a long range without a play for <see cref="GapWeeks"/> weeks or more, between the weeks that had one
    /// (and before the first, after the last).
    /// </summary>
    internal static List<(DateTime From, DateTime To)> WeekGaps(IReadOnlyList<RunsPoint> weeks, DateTime from, DateTime to)
    {
        var gaps = new List<(DateTime, DateTime)>();
        var at = from;
        foreach (var w in weeks.OrderBy(w => w.End))
        {
            var start = w.End.AddDays(-7);
            if ((start - at).TotalDays >= GapWeeks * 7) gaps.Add((at, start));
            if (w.End > at) at = w.End;
        }
        if ((to - at).TotalDays >= GapWeeks * 7) gaps.Add((at, to));
        return gaps;
    }

    /// <summary>Whether the chart says "No plays" anywhere over these points: the key names it only then.</summary>
    internal static bool SaysNoPlays(IReadOnlyList<RunsPoint> pts, DateTime from, DateTime to) =>
        pts.Count > 0 && (pts.Any(p => p.IsWeek) ? WeekGaps(pts, from, to).Count > 0 : pts.Min(p => p.At).Date > from.Date);

    /// <summary>
    /// The lane (0 or 1) of each stutter count under the plays, so no two run into each other: the first lane with room after
    /// the one before in it, -1 where neither has (a small mark there instead; the hover says the count).
    /// </summary>
    internal static List<int> Lanes(IReadOnlyList<(double X, double Width)> counts)
    {
        var ends = new[] { double.MinValue, double.MinValue };
        var lanes = new List<int>(counts.Count);
        foreach (var (x, w) in counts)
        {
            int lane = x - w / 2 >= ends[0] + 2 ? 0 : x - w / 2 >= ends[1] + 2 ? 1 : -1;
            if (lane >= 0) ends[lane] = x + w / 2;
            lanes.Add(lane);
        }
        return lanes;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        _rich = null;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        try { Draw(dc, w, h); }
        finally { dc.Pop(); }
        // The rich hover, outside the clip: beside its mark or minute, up over the figures and the heading when it says a lot.
        if (_rich is { } rich) RichHover.Draw(dc, this, rich.Tip, rich.Bar, new Rect(0, -RiseAbove, w, h + RiseAbove + ReachBelow));
    }

    /// <summary>How far a rich hover may rise above the chart (over the figures and the heading of its card) and reach below it (over the key).</summary>
    private const double RiseAbove = 140, ReachBelow = 44;

    // The rich hover to draw over everything this time (set while drawing), and the one made for the minute under the
    // pointer, kept while it stays there.
    private (RichTip Tip, Rect Bar)? _rich;
    private (IReadOnlyList<RunsMinute>? Minutes, int Index, RichTip? Tip) _tip;
    private (RunsPoint? Point, RichTip? Tip) _pointTip;

    // Where nothing was played (as Power's days not recorded).
    private static Brush? _hatch;
    private static int _hatchTheme = -1;

    private static Brush Hatch()
    {
        if (_hatch is not null && _hatchTheme == Services.ThemeManager.Version) return _hatch;
        _hatchTheme = Services.ThemeManager.Version;
        var group = new DrawingGroup();
        using (var g = group.Open())
        {
            g.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 6, 6));
            g.DrawRectangle(ChartPaint.Brush(ChartPaint.Res("FaintColor", 0x6B), 0.22), null, new Rect(0, 0, 2.5, 6));
        }
        var brush = new DrawingBrush(group) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 6, 6), ViewportUnits = BrushMappingMode.Absolute, Transform = new RotateTransform(45) };
        brush.Freeze();
        return _hatch = brush;
    }

    private void Draw(DrawingContext dc, double w, double h)
    {
        _xs.Clear();
        _minuteXs.Clear();
        _flags.Clear();
        if (w < Left + Right + 100) return;
        var pts = Points ?? [];
        var mins = (Minutes ?? []).Where(m => m.Fps is not null).ToList();

        // One scale for both views, so a play's line sits where its dot was.
        var values = pts.SelectMany(p => new[] { p.Fps, p.Low ?? p.Fps }).Concat(mins.SelectMany(m => new[] { m.Fps!.Value, m.Low ?? m.Fps!.Value })).ToList();
        if (values.Count == 0) values = [60, 120];
        double hi = Math.Ceiling(values.Max() * 1.08 / 10) * 10;
        double lo = Math.Max(0, Math.Floor(values.Min() * 0.85 / 10) * 10);
        if (hi - lo < 20) hi = lo + 20;
        // The plays' stutter counts stand in a lane of their own under the plot (two where they'd run into each other).
        bool weekly = pts.Any(p => p.IsWeek);
        var axis = DayAxis.Of(pts, From, To, w);
        double from = From.Ticks, to = Math.Max(To.Ticks, From.Ticks + TimeSpan.TicksPerHour);
        // Weeks too start at the first one played, where nothing was played for a while before it.
        var weekFrom = weekly && pts.Min(p => p.End).AddDays(-7) is var firstWeek && (firstWeek - From).TotalDays >= GapWeeks * 7 ? firstWeek : From;
        bool weekLead = weekly && weekFrom > From;
        double weekX0 = Left + (weekLead ? LeadWidth + LeadGap : 0);
        if (weekLead) (from, to) = (weekFrom.Ticks, Math.Max(to, weekFrom.Ticks + TimeSpan.TicksPerHour));
        double X(DateTime t) => weekly ? weekX0 + (t.Ticks - from) / (to - from) * (w - weekX0 - Right) : axis.X(t);
        _xs.AddRange(weekly ? pts.Select(p => Math.Min(X(p.At), w - Right - 4)) : MarkXs([.. pts.Select(p => p.At)], axis, w - Right));
        // Each play's stutters of 50 ms or longer an hour, as a bar in a lane under the plot (its whole count is in its hover).
        var counted = Enumerable.Range(0, pts.Count).Where(i => pts[i].LongAnHour is not null).ToList();
        double longTop = Math.Max(10, counted.Select(i => pts[i].LongAnHour!.Value).DefaultIfEmpty(0).Max());
        double laneRoom = counted.Count == 0 ? 4 : LongLane;
        // Zooming between the two, the plot's bottom goes with them, so a play's line lands where its dot was.
        double railBase = h - Bottom, plotBottom = railBase - (laneRoom + (Rail - laneRoom) * Zoom);
        double Y(double v) => Top + (hi - v) * (plotBottom - Top) / (hi - lo);

        var grid = new Pen(ChartPaint.Grid, 1) { DashStyle = new DashStyle([3, 4], 0) };
        for (int k = 0; k <= 4; k++)
        {
            double v = Math.Round(lo + (hi - lo) * k / 4), y = Math.Round(Y(v)) + 0.5;
            dc.DrawLine(grid, new Point(Left, y), new Point(w - Right, y));
            ChartPaint.Text(dc, this, $"{v:0}", new Point(Left - 8, y), 11, ChartPaint.Label, ChartPaint.Align.Right);
        }
        ChartPaint.Text(dc, this, "fps", new Point(Left - 8, Top - 14), 11, ChartPaint.Label, ChartPaint.Align.Right);
        if (Zoom >= 0.5) dc.DrawLine(grid, new Point(Left, Math.Round(railBase) + 0.5), new Point(w - Right, Math.Round(railBase) + 0.5));

        var accent = ChartPaint.Fps;
        var hole = ChartPaint.Brush(ChartPaint.Res("SurfaceColor", 0x11));
        var warm = ChartPaint.Warm;

        // Where the zoom grows from: the play's own dot (or the right edge when it's outside the range).
        int origin = PlayStart is { } start ? pts.ToList().FindIndex(p => !p.IsWeek && p.At == start) : -1;
        if (origin < 0 && PlayStart is { } s2) origin = pts.ToList().FindIndex(p => p.IsWeek && s2 >= p.End.AddDays(-7) && s2 < p.End);
        var o = origin >= 0 ? new Point(_xs[origin], Y(pts[origin].Fps)) : new Point(w - Right, (Top + plotBottom) / 2);
        double z = Zoom, big = Math.Max(8, (w - Left) / 8);

        if (z < 0.999)
        {
            dc.PushTransform(new ScaleTransform(1 + z * (big - 1), 1, o.X, o.Y));
            dc.PushOpacity(1 - z);
            DrawPlays();
            dc.Pop();
            dc.Pop();
        }
        if (z > 0.001 && mins.Count >= 2)
        {
            double sc = 1 / big + (1 - 1 / big) * z;
            dc.PushTransform(new ScaleTransform(sc, 1, o.X, o.Y));
            dc.PushOpacity(z);
            DrawPlay();
            dc.Pop();
            dc.Pop();
        }

        var bounds = new Rect(0, 0, w, h);
        if (z <= 0.001 && _hoverMark >= 0 && _hoverMark < _flags.Count)
        {
            var (hit, m) = _flags[_hoverMark];
            ChartPaint.InfoBox(dc, this, [(m.Title, ChartPaint.TextBrush, true), (m.Time.ToString(TimeText.Fit("ddd d MMM, h:mm tt")), ChartPaint.Muted, false)],
                new Point(hit.Right, hit.Bottom), bounds);
        }
        else if (z <= 0.001 && _hover >= 0 && _hover < pts.Count) HoverPoint(pts[_hover], _xs[_hover]);
        else if (z >= 0.999 && _hoverMinute >= 0 && _hoverMinute < mins.Count) HoverMinute(mins[_hoverMinute], _minuteXs[_hoverMinute]);

        void DrawPlays()
        {
            if (pts.Count == 0)
            {
                ChartPaint.Text(dc, this, Lang.T("No plays with a frame rate in this range"), new Point((Left + w - Right) / 2, (Top + plotBottom) / 2), 12.5, ChartPaint.Muted, ChartPaint.Align.Center);
                DateLabels();
                return;
            }
            // Every other day faintly shaded, and where nothing was played said, not left blank.
            if (!weekly && axis.DayWidth >= 8)
            {
                var shade = ChartPaint.Brush(ChartPaint.Res("TextColor", 0xFF), 0.016);
                for (int k = 1; k < axis.Days; k += 2) dc.DrawRectangle(shade, null, new Rect(axis.X0 + k * axis.DayWidth, Top, axis.DayWidth, plotBottom - Top));
            }
            if (weekly)
            {
                foreach (var (a, b) in WeekGaps(pts, weekFrom, To)) NoPlays(Math.Max(weekX0, X(a)), Math.Min(w - Right, X(b)), null);
                if (weekLead) NoPlays(Left, Left + LeadWidth, LeadDays(weekFrom.AddDays(-1)));
            }
            else if (axis.Lead)
            {
                var last = axis.Start.AddDays(-1);
                NoPlays(Left, Left + LeadWidth, LeadDays(last));
            }

            // Updates: a flag on its dashed line; its name beside it only where it fits before the next one.
            var marks = MarksShown();
            double free = double.MinValue;
            for (int k = 0; k < marks.Count; k++)
                Flag(X(marks[k].Time), marks[k], k + 1 < marks.Count ? X(marks[k + 1].Time) - 10 : w - Right, ref free);

            // The mark pointed at: its column lit, down to its count.
            if (_hover >= 0 && _hover < pts.Count && _hoverMark < 0 && Zoom <= 0.001) RichHover.Lit(dc, ColumnOf(_hover));

            // One mark a play or week: its average over its 1% low, a thin line between.
            var line = new Pen(ChartPaint.Brush(accent.Color, 0.5), 2);
            line.Freeze();
            var ring = new Pen(accent, 2);
            for (int i = 0; i < pts.Count; i++)
            {
                var c = new Point(_xs[i], Y(pts[i].Fps));
                double r = weekly ? 4 : 5;
                if (pts[i].Low is double low)
                {
                    var l = new Point(_xs[i], Y(low));
                    dc.DrawLine(line, c, l);
                    dc.DrawEllipse(hole, ring, l, r - 1, r - 1);
                }
                dc.DrawEllipse(accent, null, c, r, r);
            }
            if (counted.Count > 0)
            {
                double laneBottom = railBase - 4, room = LongLane - 10;
                ChartPaint.Text(dc, this, Lang.T("50 ms+"), new Point(Left - 8, laneBottom - 4), 10, ChartPaint.Label, ChartPaint.Align.Right);
                foreach (int i in counted) LongBar(i, laneBottom, room);
            }
            DateLabels();
        }

        // A play's stutters of 50 ms or longer an hour: an amber bar on the lane's floor, a faint stub for none.
        void LongBar(int i, double floor, double room)
        {
            double rate = pts[i].LongAnHour ?? 0, bw = weekly ? 5 : 6;
            double bh = rate < 0.5 ? 2 : Math.Max(3, Math.Min(1, rate / longTop) * room);
            dc.DrawRoundedRectangle(rate < 0.5 ? ChartPaint.Track : warm, null, new Rect(_xs[i] - bw / 2, floor - bh, bw, bh), 1.5, 1.5);
        }

        // The days before the first play: both ends, or over a long range (where the years would differ) only the last.
        string LeadDays(DateTime last) => last.Date == From.Date ? $"{last:d MMM}" : (last - From).TotalDays > 200 ? Lang.T($"Until {last:d MMM}") : Lang.T($"{From:d MMM} to {last:d MMM}");

        // Where nothing was played: hatched, said in the middle where it fits.
        void NoPlays(double x1, double x2, string? when)
        {
            if (x2 - x1 < 4) return;
            var box = new Rect(x1, Top, x2 - x1, plotBottom - Top);
            dc.DrawRoundedRectangle(Hatch(), null, box, 6, 6);
            string said = Lang.T("No plays");
            double tw = Math.Max(ChartPaint.Width(this, said, 12, ChartPaint.Muted, true), when is null ? 0 : ChartPaint.Width(this, when, 11, ChartPaint.Label)) + 16;
            if (tw > box.Width - 4) return;
            double cx = (x1 + x2) / 2, cy = (box.Top + box.Bottom) / 2, th = when is null ? 22 : 42;
            dc.DrawRoundedRectangle(hole, null, new Rect(cx - tw / 2, cy - th / 2, tw, th), 6, 6);
            ChartPaint.Text(dc, this, said, new Point(cx, when is null ? cy : cy - 8), 12, ChartPaint.Muted, ChartPaint.Align.Center, bold: true);
            if (when is not null) ChartPaint.Text(dc, this, when, new Point(cx, cy + 10), 11, ChartPaint.Label, ChartPaint.Align.Center);
        }

        // The column a play or week takes the pointer in: up to 34 px, less beside a neighbour.
        Rect ColumnOf(int i)
        {
            double left = i > 0 ? Math.Min(17, (_xs[i] - _xs[i - 1]) / 2) : 17, right = i < _xs.Count - 1 ? Math.Min(17, (_xs[i + 1] - _xs[i]) / 2) : 17;
            return new Rect(_xs[i] - left, Top - 4, left + right, railBase - Top + 4);
        }

        void DateLabels()
        {
            if (weekly || pts.Count == 0)
            {
                double shift = weekX0 - Left;
                foreach (var (at, text) in DateTicks(weekFrom, To, w - shift, t => ChartPaint.Width(this, t, 11, ChartPaint.Label)))
                    ChartPaint.Text(dc, this, text, new Point(shift + DateX(at, weekFrom, To, w - shift), h - 6), 11, ChartPaint.Label, ChartPaint.Align.Center);
                return;
            }
            // Days counted back from the last: every one, or every 2nd, 5th or 7th.
            double dw = axis.DayWidth;
            int step = dw >= 46 ? 1 : dw >= 24 ? 2 : dw >= 12 ? 5 : 7;
            for (int k = (axis.Days - 1) % step; k < axis.Days; k += step)
            {
                var day = axis.Start.AddDays(k);
                double x = axis.X0 + (k + 0.5) * dw;
                if (x < Left + 14) continue;
                ChartPaint.Text(dc, this, day.ToString(dw >= 78 ? "ddd d MMM" : "d MMM"), new Point(Math.Min(x, w - Right - 16), h - 6), 11, ChartPaint.Label, ChartPaint.Align.Center);
            }
        }

        List<RunsMark> MarksShown() => [.. (Marks ?? []).Where(m => m.Time >= (weekly ? weekFrom : axis.Start) && m.Time <= To).OrderBy(m => m.Time)];

        // An update: a flag on its dashed line at x; its name beside it only where it fits before the next one (next).
        void Flag(double at, RunsMark mark, double next, ref double free)
        {
            double x = Math.Round(at) + 0.5;
            if (mark.Game)
            {
                dc.DrawLine(new Pen(ChartPaint.Label, 1.5), new Point(x, Top - 14), new Point(x, Top - 7));
                _flags.Add((new Rect(x - 5, Top - 18, 10, 14), mark));
                return;
            }
            dc.DrawLine(new Pen(ChartPaint.Brush(accent.Color, 0.45), 1) { DashStyle = new DashStyle([3, 3], 0) }, new Point(x, Top - 8), new Point(x, plotBottom));
            var diamond = new StreamGeometry();
            using (var g = diamond.Open())
            {
                g.BeginFigure(new Point(x, Top - 18), true, true);
                g.LineTo(new Point(x + 4.5, Top - 13.5), true, false);
                g.LineTo(new Point(x, Top - 9), true, false);
                g.LineTo(new Point(x - 4.5, Top - 13.5), true, false);
            }
            diamond.Freeze();
            dc.DrawGeometry(ChartPaint.FpsMarkText, null, diamond);
            var hit = new Rect(x - 8, Top - 22, 16, 18);
            var ft = ChartPaint.Format(this, mark.Label, 10.5, ChartPaint.FpsMarkText);
            if (x + 8 > free && x + 8 + ft.Width < next)
            {
                dc.DrawText(ft, new Point(x + 8, Top - 13.5 - ft.Height / 2));
                hit = new Rect(x - 8, Top - 22, 16 + ft.Width + 4, 18);
                free = x + 8 + ft.Width + 6;
            }
            _flags.Add((hit, mark));
        }

        void DrawPlay()
        {
            DateTime a = mins[0].At, b = mins[^1].At.AddMinutes(1);
            double span = Math.Max(1, (b - a).Ticks);
            double Xm(DateTime t) => Left + (t - a).Ticks / span * (w - Left - Right);
            foreach (var m in mins) _minuteXs.Add(Xm(m.At.AddSeconds(30)));
            // The stretches where the stutters bunched up, under everything: the one picked stronger, with a bar on top.
            foreach (var st in Stretches ?? [])
            {
                double x1 = Math.Max(Left, Xm(st.From)), x2 = Math.Min(w - Right, Xm(st.To));
                if (x2 - x1 < 3) { double c = (x1 + x2) / 2; (x1, x2) = (c - 1.5, c + 1.5); }
                var color = ChartPaint.Res(st.ColorKey, 0x80);
                dc.DrawRoundedRectangle(ChartPaint.Brush(color, st.Picked ? 0.13 : 0.045), null, new Rect(x1, Top, x2 - x1, railBase - Top), 3, 3);
                if (st.Picked) dc.DrawRoundedRectangle(ChartPaint.Brush(color), null, new Rect(x1, Top, x2 - x1, 3), 1.5, 1.5);
            }
            var top =mins.Select((m, i) => new Point(_minuteXs[i], Y(m.Fps!.Value))).ToList();
            // Broken where the play has no frames for over two minutes (the game behind other windows, say).
            foreach (var run in Runs(mins.Count, i => mins[i].At, TimeSpan.FromMinutes(2.5)))
            {
                var withLow = run.Where(i => mins[i].Low is not null).ToList();
                if (withLow.Count >= 2)
                {
                    Band(withLow.Select(i => top[i]).ToList(), withLow.Select(i => new Point(_minuteXs[i], Y(mins[i].Low!.Value))).ToList());
                    Line(withLow.Select(i => new Point(_minuteXs[i], Y(mins[i].Low!.Value))).ToList(), new Pen(ChartPaint.Muted, 1.3) { DashStyle = new DashStyle([3, 2.5], 0) });
                }
                Line(run.Select(i => top[i]).ToList(), new Pen(accent, 1.7));
            }
            // Its stutters a minute as a bar each, the ones of 50 ms or longer the darker part at its foot: a tick each ran
            // into one solid stripe at a thousand an hour (2026-12-17, approved canvas).
            var longs = (Stutters ?? []).Where(s => s.Ms >= StutterFinder.LongMs)
                .GroupBy(s => DateTimeOffset.FromUnixTimeMilliseconds(s.AtMs).ToUnixTimeSeconds() / 60).ToDictionary(g => g.Key, g => g.Count());
            int most = Math.Max(1, mins.Max(m => m.Stutters));
            double step = mins.Count > 1 ? Math.Abs(_minuteXs[1] - _minuteXs[0]) : 8, bar = Math.Clamp(step * 0.62, 1.5, 9), floor = railBase - 2, room = Rail - 8;
            var soft = ChartPaint.Brush(warm.Color, 0.35);
            for (int i = 0; i < mins.Count; i++)
            {
                int n = mins[i].Stutters;
                if (n <= 0) continue;
                double bh = Math.Max(2, (double)n / most * room);
                dc.DrawRectangle(soft, null, new Rect(_minuteXs[i] - bar / 2, floor - bh, bar, bh));
                if (longs.TryGetValue(new DateTimeOffset(mins[i].At).ToUnixTimeSeconds() / 60, out int l) && l > 0)
                    dc.DrawRectangle(warm, null, new Rect(_minuteXs[i] - bar / 2, floor - Math.Max(2, (double)Math.Min(l, n) / most * room), bar, Math.Max(2, (double)Math.Min(l, n) / most * room)));
            }
            int labels = Math.Clamp((int)((w - Left - Right) / 120) + 1, 2, 12);
            for (int k = 0; k < labels; k++)
            {
                var at = a + TimeSpan.FromTicks((long)(span * k / (labels - 1)));
                var align = k == 0 ? ChartPaint.Align.Left : k == labels - 1 ? ChartPaint.Align.Right : ChartPaint.Align.Center;
                ChartPaint.Text(dc, this, TimeText.At(at, "h:mm tt"), new Point(Left + (w - Left - Right) * k / (labels - 1), h - 6), 11, ChartPaint.Label, align);
            }
        }

        void HoverPoint(RunsPoint p, double x0)
        {
            if (p.Rich is null) return;
            if (!(ReferenceEquals(_pointTip.Point, p) && _pointTip.Tip is { } tip))
            {
                tip = p.Rich();
                _pointTip = (p, tip);
            }
            _rich = (tip, ColumnOf(_hover));
        }

        void HoverMinute(RunsMinute m, double x0)
        {
            double x = Math.Round(x0) + 0.5;
            dc.DrawLine(new Pen(ChartPaint.Cursor, 1), new Point(x, Top), new Point(x, railBase));
            // Since 1.23.0: what the game and the PC were doing, as a rich hover beside the minute (drawn last, unclipped).
            if (m.Rich is { } make)
            {
                dc.DrawEllipse(accent, new Pen(hole, 1.5), new Point(x0, Y(m.Fps!.Value)), 3.5, 3.5);
                double half = _minuteXs.Count > 1 ? Math.Max(2, Math.Abs(_minuteXs[1] - _minuteXs[0]) / 2) : 4;
                if (!(ReferenceEquals(_tip.Minutes, Minutes) && _tip.Index == _hoverMinute && _tip.Tip is { } made))
                {
                    made = make();
                    _tip = (Minutes, _hoverMinute, made);
                }
                _rich = (made, new Rect(x0 - half, Top, half * 2, railBase - Top));
                return;
            }
            var facts = new List<ChartPaint.HoverFact>();
            if (m.Low is double low) facts.Add(new(Lang.T("1% low"), Lang.T($"{low:0} fps")));
            facts.Add(m.Stutters switch
            {
                0 => new(Lang.T("Stutters"), Lang.T("None in this minute")),
                1 => new(Lang.T("Stutters"), Lang.T("1 in this minute"), warm),
                _ => new(Lang.T("Stutters"), Lang.T($"{m.Stutters} in this minute"), warm),
            });
            if (SoundFact(m.SoundCuts, minute: true, warm) is { } sound) facts.Add(sound);
            dc.DrawEllipse(accent, new Pen(hole, 1.5), new Point(x0, Y(m.Fps!.Value)), 3.5, 3.5);
            ChartPaint.GroupedBox(dc, this, TimeText.At(m.At, "h:mm tt"), null, Lang.T($"{m.Fps:0} fps"), Lang.T("average"), accent, facts, null, null,
                new Point(x, Y(m.Fps!.Value) - 10), bounds, above: true, note: m.Note);
        }

        // The points split where more than gap lies between one and the next.
        static List<List<int>> Runs(int count, Func<int, DateTime> at, TimeSpan gap)
        {
            var runs = new List<List<int>>();
            for (int i = 0; i < count; i++)
            {
                if (i == 0 || at(i) - at(i - 1) > gap) runs.Add([]);
                runs[^1].Add(i);
            }
            return runs;
        }

        void Band(List<Point> top, List<Point> bottom)
        {
            var band = new StreamGeometry();
            using (var g = band.Open())
            {
                g.BeginFigure(top[0], true, true);
                foreach (var p in top.Skip(1)) g.LineTo(p, true, false);
                foreach (var p in Enumerable.Reverse(bottom)) g.LineTo(p, true, false);
            }
            band.Freeze();
            dc.DrawGeometry(ChartPaint.Brush(accent.Color, 0.10), null, band);
        }

        void Line(List<Point> points, Pen pen)
        {
            if (points.Count < 2) return;
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(points[0], false, false);
                foreach (var p in points.Skip(1)) g.LineTo(p, true, true);
            }
            geo.Freeze();
            dc.DrawGeometry(null, pen, geo);
        }
    }
}
