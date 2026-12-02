using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Reports;
using Rigsight.Models;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>The stretch "Biggest memory users" shows: its chart and its list follow it, nothing else on the page does.</summary>
public enum MemoryPeriod { Today, Week, Month, Custom }

// The whole PC's memory beyond now (1.24, T11): its usual on the bar, and the period of the history under it.
public sealed partial class MemoryViewModel : Views.IDayRange
{
    // ── The whole PC's usual, on the bar ──

    private MemoryUsualInUse? _usual;

    /// <summary>The usual share of the memory in use, for the dots over the bar; null too soon.</summary>
    [ObservableProperty] private double? _usualLow;
    [ObservableProperty] private double? _usualHigh;
    /// <summary>Its middle (the median day), for the line across the chart.</summary>
    [ObservableProperty] private double? _usualMiddle;

    /// <summary>"52 to 61%", or that it is too soon to say; empty until it has been read.</summary>
    [ObservableProperty] private string _usualText = "";
    [ObservableProperty] private bool _usualKnown;
    [ObservableProperty] private string? _usualTip;

    internal static string UsualRange(double low, double high)
    {
        string lo = $"{low:0}", hi = $"{high:0}";
        return lo == hi ? $"{hi}%" : Lang.T($"{lo} to {hi}%");
    }

    // As last read: the history keeps its scale while the agent is stopped. Opened without it, Windows' own figure.
    private double TotalGB
    {
        get
        {
            double now = (Live.RamUsed?.Value ?? 0) + (Live.RamAvailable?.Value ?? 0);
            if (now > 0) _totalGB = now;
            return _totalGB > 0 ? _totalGB : GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024 * 1024);
        }
    }

    private double _totalGB;

    private double Percent(double gb) => TotalGB > 0 ? Math.Min(100, gb / TotalGB * 100) : 0;

    internal void ApplyUsual(MemoryUsualInUse? usual)
    {
        _usual = usual;
        if (usual is null || TotalGB <= 0)
        {
            (UsualLow, UsualHigh, UsualMiddle, UsualKnown, UsualText, UsualTip) = (null, null, null, false, "", null);
            return;
        }
        UsualKnown = usual.Known;
        if (usual.Known)
        {
            (UsualLow, UsualHigh, UsualMiddle) = (Percent(usual.LowGB), Percent(usual.HighGB), Percent(usual.MiddleGB));
            ShowUse();
            UsualText = UsualRange(UsualLow.Value, UsualHigh.Value);
            UsualTip = Lang.T($"The middle half of the {usual.Days} days on record in the {AppPast.UsualDays} before today.");
            return;
        }
        (UsualLow, UsualHigh, UsualMiddle) = (null, null, null);
        UsualText = Lang.T("Too soon to say");
        UsualTip = usual.Days == 0 ? Lang.T($"It needs {AppPast.MinUsualDays} days of records.")
            : Lang.T($"It needs {AppPast.MinUsualDays} days of records, and has {usual.Days} so far.");
    }

    /// <summary>The gauge's range today in words, its unit once: "67 to 68% today".</summary>
    [ObservableProperty] private string _gaugeRange = "";

    private void OnLiveChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LiveData.Tick)) ShowGaugeRange();
    }

    /// <summary>"10.8 GB of 15.9 GB usable": the memory Windows can use, a little under what is installed (which the heading says).</summary>
    [ObservableProperty] private string _usableText = "";

    /// <summary>"14.0 GB in use", beside how full that is.</summary>
    [ObservableProperty] private string _inUseText = "";

    // ── All of the memory on one bar ──

    /// <summary>How many apps the bar names; the others are one part.</summary>
    public const int NamedParts = 4;

    /// <summary>The bar's parts from the left, always the same ones: the biggest apps now, every other app, compressed, free.</summary>
    public IReadOnlyList<MemoryPart> Parts { get; } =
    [
        new(1), new(0.78), new(0.62), new(0.5), new(0.36),
        new(0.2, note: Lang.T("Memory apps aren't using right now, squeezed by Windows so more fits in your RAM. Task Manager calls it Memory Compression.")),
        new(1, isFree: true),
    ];

    // An app keeps its place until another has clearly held more for a moment (as the list's rows do).
    private readonly HeldOrder<ProcRow> _biggest = new(p => p.MemMB, 0.05, 50);

    internal void ShowParts()
    {
        if (Live.RamUsed?.Value is not double used || Live.RamAvailable?.Value is not double free)
        {
            foreach (var p in Parts) p.Set(p.Name, 0, 0);
            return;
        }
        double total = used + free, compressed = Math.Min(Live.Compressed.Value ?? 0, used), left = used - compressed;
        var apps = _biggest.Next(Live.Procs).Take(NamedParts).ToList();
        for (int i = 0; i < NamedParts; i++)
        {
            var app = i < apps.Count ? apps[i] : null;
            double gb = app is null ? 0 : Math.Min(left, app.MemMB / 1024);
            left -= gb;
            Parts[i].Set(app?.Name ?? "", gb, total, app is { HasUsual: true } ? app.UsualText : null, app?.MemMB / 1024);
        }
        Parts[NamedParts].Set(Lang.T("Every other app"), left, total);
        Parts[NamedParts + 1].Set(Lang.T("Compressed"), compressed, total);
        Parts[NamedParts + 2].Set(Lang.T("Free"), free, total);
    }

    /// <summary>"Usually 36 to 49%" over the bar, or that it's too soon to say.</summary>
    public string UsualLine => UsualText.Length == 0 ? "" : UsualKnown ? Lang.T($"Usually {UsualText}") : Lang.T("Too soon to say how full it usually is");

    partial void OnUsualTextChanged(string value) => OnPropertyChanged(nameof(UsualLine));
    partial void OnUsualKnownChanged(bool value) => OnPropertyChanged(nameof(UsualLine));

    private void ShowGaugeRange()
    {
        InUseText = Live.RamUsed?.Value is double inUse ? Lang.T($"{Units.DataGb(inUse)} in use") : "";
        ShowParts();
        GaugeRange = Live.RamLoad is { Min: double lo, Max: double hi } ? Lang.T($"{UsualRange(lo, hi)} today") : "";
        UsableText = Live.RamUsed?.Value is null ? "" : Lang.T($"{Live.RamText} usable");
    }

    // ── "Biggest memory users": the period, the chart, the list ──

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToday), nameof(ShowCollecting), nameof(EmptyText))]
    private MemoryPeriod _period = MemoryPeriod.Today;

    public bool IsToday => Period == MemoryPeriod.Today;

    /// <summary>The period picked is being read: the card keeps what it shows, with a spinner by its name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowReading))]
    private bool _isReading;
    public bool ShowReading => Ready && IsReading;

    /// <summary>The chart; null until read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUse))]
    private ReadingData? _chart;
    [ObservableProperty] private IReadOnlyList<LegendItem> _legend = [];
    public bool HasUse => Chart is not null;

    /// <summary>What a point of the line is: its average or its highest, for as long as the app runs.</summary>
    [ObservableProperty] private string _stat = ReadingStat.Average;
    partial void OnStatChanged(string value) => ShowUse();

    /// <summary>A day is drawn from its minutes, each one figure: there's nothing to choose.</summary>
    [ObservableProperty] private bool _hasStats;

    private MemoryUse? _use;

    /// <summary>What the list says with nothing in it.</summary>
    public string EmptyText => IsToday ? Lang.T("Nothing measured yet today. The list fills in within a few minutes.") : Lang.T("Nothing measured in these days.");

    public DateTime? FirstDay { get; private set; }
    public DateTime CustomFrom { get; private set; } = DateTime.Today.AddDays(-6);
    public DateTime CustomTo { get; private set; } = DateTime.Today;

    /// <summary>Days picked in the calendar.</summary>
    public void PickCustom(DateTime a, DateTime b)
    {
        (CustomFrom, CustomTo) = a <= b ? (a.Date, b.Date) : (b.Date, a.Date);
        if (Period == MemoryPeriod.Custom) _ = ReadPeriodAsync();
        else Period = MemoryPeriod.Custom;
    }

    /// <summary>The calendar closed without days picked: the buttons show the period as it is again.</summary>
    public void KeepPeriod() => OnPropertyChanged(nameof(Period));

    partial void OnPeriodChanged(MemoryPeriod value) => _ = ReadPeriodAsync();

    /// <summary>The first and the last day shown, both in it.</summary>
    private (DateTime From, DateTime To) Days => Period switch
    {
        MemoryPeriod.Week => (DateTime.Today.AddDays(-6), DateTime.Today),
        MemoryPeriod.Month => (DateTime.Today.AddDays(-29), DateTime.Today),
        MemoryPeriod.Custom => (CustomFrom, CustomTo),
        _ => (DateTime.Today, DateTime.Today),
    };

    private int _reads;
    private DateTime? _periodReadAt;

    /// <summary>
    /// Whether the minute's refresh reads the period again: today each minute, days up to now every five (two years are a
    /// million minutes and app hours), days that are over not at all, and any of them once a new day has begun.
    /// </summary>
    internal static bool PeriodDue(MemoryPeriod period, DateTime to, DateTime? readAt, DateTime now) =>
        period == MemoryPeriod.Today || readAt is not { } at || at.Date != now.Date || to.Date >= now.Date && (now - at).Duration() >= TimeSpan.FromMinutes(5);

    internal async Task ReadPeriodAsync()
    {
        int read = ++_reads;
        IsReading = true;
        var (from, to) = Days;
        var list = reports.BuildRangeAsync(from, to.AddDays(1));
        var use = reports.MemoryUseAsync(from, to);
        FirstDay ??= await reports.FirstDayAsync();
        var apps = await list;
        var points = await use;
        // Another period was picked meanwhile: that one's answer is the one shown.
        if (read != _reads) return;
        IsReading = false;
        var top = TodayTop;
        TodayTop = Kept.Or(TodayTop, apps?.Apps.Where(a => a.MemMax is not null).OrderByDescending(a => a.MemMax).Take(MostToday).ToList() ?? [], Kept.Values);
        // The same apps as before, or none of either: the fullest moment still comes and goes with today.
        if (ReferenceEquals(top, TodayTop)) TodayRows = RowsOf(TodayTop, IsToday ? Fullest : null);
        if (points is null) { _periodReadAt = null; return; } // not read: tried again at the next minute
        _periodReadAt = DateTime.Now;
        ApplyUse(points, DateTime.Now);
    }

    internal void ApplyUse(MemoryUse use, DateTime now)
    {
        _use = use;
        ShowUse(now);
    }

    private void ShowUse(DateTime? at = null)
    {
        if (_use is not { } use) return;
        // No Average and Highest switch since 2026-12-02: the line is the average, a day's highest is in its hover.
        HasStats = false;
        (Chart, Legend) = (ChartOf(use, at ?? DateTime.Now), LegendOf(use));
    }

    /// <summary>A day's minutes, or a point a day or a month; the scale is the whole of the memory.</summary>
    internal ReadingData ChartOf(MemoryUse use, DateTime now)
    {
        bool today = use.From == now.Date && use.To == now.Date, hours = use.Step == AppRangeStep.Hours;
        int n = use.Points.Count;
        double Unix(DateTime t) => Core.Data.TimeUtil.ToUnix(t);
        double From(int i) => hours ? Unix(use.Points[i].Start) : i;
        double To(int i) => hours ? Unix(use.Points[i].Start.AddHours(1)) : i + 1;
        var line = new List<ReadingPoint>();
        if (hours && use.Minutes.Count > 0) line.AddRange(use.Minutes.Select(m => new ReadingPoint(m.Ts + 30, m.GB)));
        else
            for (int i = 0; i < n; i++)
            {
                var p = use.Points[i];
                DateTime end = use.Step switch { AppRangeStep.Hours => p.Start.AddHours(1), AppRangeStep.Days => p.Start.AddDays(1), _ => p.Start.AddMonths(1) };
                if (p.Recorded && p.Start <= now) line.Add(new((From(i) + To(i)) / 2, HasStats && Stat == ReadingStat.Highest ? p.HighGB : p.AvgGB, Hollow: !hours && (end > now || p.Minutes < LiveData.FullMinutes)));
            }
        // The whole of the memory, in four steps (or more than it, where the PC had more then).
        double top = Math.Max(4, Math.Ceiling(Math.Max(TotalGB, line.Count > 0 ? line.Max(p => p.Value) : 0) / 4 - 0.01) * 4);
        var starts = use.Points.Select(p => p.Start).ToList();
        return new ReadingData
        {
            Lines = [new ChartReading("PurpleBrush", line)],
            From = n > 0 ? From(0) : 0, To = n > 0 ? To(n - 1) : 1, Gap = !hours ? 1.01 : use.Minutes.Count > 0 ? 150 : 5400, Dots = !hours,
            Scale = new ReadingScale(0, top, top / 4, v => v == 0 ? "0" : $"{v:0.#} GB"),
            Usual = _usual is { Known: true } u ? u.MiddleGB : null,
            Ticks = n == 0 ? [] : hours ? ReadingChart.HourTicks(starts[0], starts[^1].AddHours(1), Unix) : use.Step == AppRangeStep.Days ? ReadingChart.DayTicks(starts) : ReadingChart.MonthTicks(starts),
            Slots = [.. use.Points.Select((p, i) => new ReadingSlot(From(i), To(i), () => TipAt(p, use.Step, today, now), use.Step == AppRangeStep.Days && p.Recorded ? () => PickCustom(p.Start, p.Start) : null))],
            Key = (Period, use.From, use.To),
        };
    }

    /// <summary>The figures of the stretch, in the legend, and the usual.</summary>
    private List<LegendItem> LegendOf(MemoryUse use)
    {
        static string Gb(double v) => $"{v:0.0} GB";
        var read = use.Points.Where(p => p.Recorded).ToList();
        string figure = "—";
        if (read.Count > 0)
        {
            string average = Gb(read.Sum(p => p.AvgGB * p.Minutes) / read.Sum(p => p.Minutes)), highest = Gb(read.Max(p => p.HighGB));
            figure = HasStats && Stat == ReadingStat.Highest ? ReadingStat.Words(highest, ReadingStat.Highest) : ReadingStat.Words(average, ReadingStat.Average);
        }
        var list = new List<LegendItem> { new(Lang.T("In use"), figure, "PurpleBrush") };
        if (_usual is { Known: true } u) list.Add(LegendItem.Usual(Lang.T("Your usual"), Gb(u.MiddleGB)));
        return list;
    }

    private RichTip TipAt(MemoryPoint p, AppRangeStep step, bool today, DateTime now)
    {
        // An hour the clock skipped has nothing in it, as one still to come.
        if (p.Start > now || step == AppRangeStep.Hours && Core.Data.TimeUtil.IsSkipped(p.Start)) return new RichTip(TitleOf(p, step, today, now)) { Sub = Lang.T("Still to come") };
        return !p.Recorded ? new RichTip(TitleOf(p, step, today, now)) { Big = Wording.NotRecorded } : TipOf(p, step, today, now);
    }

    /// <summary>"9 PM to 10 PM" and "9 PM to now" today, "Thu 12 Nov", "Thu 12 Nov, 2 PM", "November 2025", and Today.</summary>
    private static string TitleOf(MemoryPoint p, AppRangeStep step, bool today, DateTime now)
    {
        var culture = CultureInfo.CurrentCulture;
        if (!today) return step == AppRangeStep.Days && p.Start == now.Date ? Lang.T("Today") : ProcHistory.PointName(p.Start, step);
        string fmt = TimeText.Fit("h tt"), from = p.Start.ToString(fmt, culture);
        return p.Start.Hour == now.Hour ? Lang.T($"{from} to now") : Lang.T($"{from} to {p.Start.AddHours(1).ToString(fmt, culture)}");
    }

    private RichTip TipOf(MemoryPoint p, AppRangeStep step, bool today, DateTime now)
    {
        var purple = Converters.ResourceBrushConverter.Of("PurpleBrush") ?? System.Windows.Media.Brushes.MediumPurple;
        string Of(double gb) => $"{Percent(gb):0}%, {gb:0.0} GB";
        return new RichTip(TitleOf(p, step, today, now))
        {
            Big = $"{Percent(p.HighGB):0}%", BigWord = Lang.T($"highest, {p.HighGB:0.0} GB"),
            Rows = [new(purple, Lang.T("Average"), Of(p.AvgGB))],
            Facts =
            [
                new(Lang.T("Your usual"), UsualKnown ? UsualText : Lang.T("Too soon to say")),
                new(Lang.T("Recorded"), Units.Duration(p.Minutes * 60)),
            ],
            Notes = p.Top.Count == 0 ? [] : [new RichNote(Lang.T("Biggest users"),
                [.. p.Top.Select(a => new RichItem(new RichIcon(IconCache.Get(a.Path) ?? IconCache.Program), a.Name, Lang.T($"peak {Units.Megabytes(a.PeakMb)}")))])],
            Foot = step == AppRangeStep.Days ? Lang.T("Click to open this day") : null,
        };
    }
}
