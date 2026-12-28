using Rigsight.Controls;
using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;
using Rigsight.Core.Apps;
using Rigsight.Core.Data;
using Rigsight.Core.Export;
using Rigsight.Core.Reports;
using Rigsight.Models;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>How a fan is doing right now, in a word or two, and whether that needs a look.</summary>
public enum FanState { NoReading, Spinning, Resting, Stopped, StoppedHot }

/// <summary>One of the six facts on a fan's details: a heading, a value, and a line under it.</summary>
public sealed record FanFact(string Label, string Value, string Note);

/// <summary>An app on a fan's "what makes it spin": the fan's average speed while that app worked the chip it follows.</summary>
public sealed record FanAppRow(string Name, string RpmText, double Share, bool Dim);

/// <summary>
/// What the Fans page shows for a row beyond its live reading, from today's minutes (and the month's days): three facts,
/// its speed at each temperature against its usual curve, the apps that make it spin, and its last 30 days.
/// </summary>
public sealed record FanDetail(
    string FollowsValue, string FollowsNote, string StillValue, string StillNote, string ThirdLabel, string ThirdValue, string ThirdNote,
    string CurveTitle, IReadOnlyList<Controls.FanDot> Dots, IReadOnlyList<Controls.FanTempBin> Bins, IReadOnlyList<System.Windows.Point> Line, string LineLabel, double? SilentBelow,
    string AppsTitle, IReadOnlyList<FanAppRow> Apps, string AppsNote, bool IsSteady, IReadOnlyList<Controls.FanDayBar> Days)
{
    public bool HasApps => Apps.Count > 0;

    /// <summary>The six facts shown (two rows of three): the three above first, then three more for the kind of fan.</summary>
    public IReadOnlyList<FanFact> Facts { get; init; } = [];

    /// <summary>The first fact's heading: "Follows", or for a graphics card that stands still, "Starts spinning".</summary>
    public string FollowsLabel { get; init; } = Lang.T("Follows");

    /// <summary>The second fact's heading ("Stood still", or "Average" for a year, which is kept by the day).</summary>
    public string StillLabel { get; init; } = Lang.T("Stood still");

    /// <summary>The speed chart's bars are months (a year).</summary>
    public bool Monthly { get; init; }

    /// <summary>A year: the fan's speed at one temperature, month by month (a slower fan shows as falling bars).</summary>
    public IReadOnlyList<Controls.FanDayBar> Trend { get; init; } = [];
    public string TrendTitle { get; init; } = "";
    public string TrendLabel { get; init; } = "";
    public bool HasTrend => Trend.Any(b => b.Average is not null);

    /// <summary>Its average and fastest over the period, and when it was fastest (for the tiles).</summary>
    public double? AverageRpm { get; init; }
    public double? FastestRpm { get; init; }
    public string FastestWhen { get; init; } = "";

    /// <summary>Said above the facts when the fan's speed setting changed during the period (they are of the setting since).</summary>
    public string SettingNote { get; init; } = "";
    public bool HasSettingNote => SettingNote.Length > 0;

    // ── 1.24 (approved mock-up) ──

    /// <summary>The "Follows" band across the card, over the four facts.</summary>
    public FanBand? Band { get; init; }

    /// <summary>The four facts under the band, the same four for every fan.</summary>
    public IReadOnlyList<FanFact> Four { get; init; } = [];

    /// <summary>Beside its range today: its usual speed ("usually 1,765 RPM, the 30 days before"); empty with none.</summary>
    public string UsualLine { get; init; } = "";

    /// <summary>The two charts' height: 200, or 170 on a day a card's fans never turned.</summary>
    public double ChartHeight { get; init; } = 200;

    /// <summary>On the day's chart when the fans stood still most of it: "Stood still until 6:52 PM, the GPU under 50°".</summary>
    public string StillLine { get; init; } = "";
    public bool HasStillLine => StillLine.Length > 0;

    /// <summary>On the curve's chart before the chip has warmed: "The curve fills in once the GPU warms past 50°."</summary>
    public string CurveWaits { get; init; } = "";

    /// <summary>Where it ran faster than its usual curve at the same heat, marked on the curve and said under it.</summary>
    public Core.Reports.FasterStretch? Faster { get; init; }
    public string FasterLine { get; init; } = "";
    public bool HasFaster => FasterLine.Length > 0;

    /// <summary>The curve's legend, and its hover's grey line ("GPU temperature, today").</summary>
    public string DotsLabel { get; init; } = "";
    public string CurveSub { get; init; } = "";
    public bool HasUsual => Line.Count >= 2 && !IsSteady;
}

/// <summary>
/// One row on the Fans page: a fan (renamable, as on All sensors), or a graphics card's fans together (two or three
/// that turn as one, so one row with each fan's speed in its details), and what today's minutes show about it.
/// </summary>
public sealed partial class FanCard : ObservableObject
{
    /// <summary>A chip counts as working hard from here, so a fan that should cool it and stands still needs a look.</summary>
    internal const double HotFrom = 70;

    /// <summary>A fan turns from here (see <see cref="FanList.MinSpinRpm"/>).</summary>
    internal const double MinSpinRpm = FanList.MinSpinRpm;

    // None green, amber, orange or red: those say how a reading is doing, not which fan a line is.
    private static readonly string[] Colors = ["GpuColor", "PurpleColor", "PinkColor", "SkyColor"];

    public FanCard(IReadOnlyList<SensorItem> sensors)
    {
        Sensors = sensors;
        Sensor = sensors[0];
        IsGpu = FanList.IsGpu(Sensor.HardwareType);
        Place = IsGpu ? "GPU" : Sensor.HardwareType == "Cooler" ? Sensor.HardwareName : Lang.T("Motherboard");
        Series = [.. sensors.Select((x, i) => new ChartSeries(x.DisplayName, x, IsGpu ? Colors[i % Colors.Length] : i == 0 ? "CpuColor" : Colors[i % Colors.Length]))];
    }

    /// <summary>The fans in this row (several for a graphics card), and the first of them.</summary>
    public IReadOnlyList<SensorItem> Sensors { get; }
    public SensorItem Sensor { get; }

    /// <summary>A graphics card's own fans (they follow the GPU; standing still while the card is cool is by design).</summary>
    public bool IsGpu { get; }

    public bool IsGroup => Sensors.Count > 1;

    /// <summary>What the list groups this row under: the graphics card, a cooler (an AIO: pump and radiator fans, by its
    /// name), or the motherboard's headers.</summary>
    public string Place { get; internal set; }

    /// <summary>The row's name: a fan's own (or the name the user gave it), or "GPU fans" for a card's.</summary>
    public string Title => FanList.Title(Sensors.Count, Sensor.DisplayName);

    /// <summary>Under the name in the list: a warning first, then how many fans a card's row stands for, or the state.</summary>
    public string Note => HasAlert ? Lang.T("Needs a look")
        : IsGroup ? Lang.T($"{Sensors.Count} fans · {StateText.ToLowerInvariant()}")
        : Facts?.Follows == FanFollows.Steady && State == FanState.Spinning ? Lang.T("Steady speed") : StateText;

    /// <summary>The speed now: a card's fans averaged (they turn together), one fan's as it reads.</summary>
    public double? Value => FanList.Speed(Sensors.Select(x => x.Value));

    public string ValueText => Rpm(Value);

    /// <summary>This row's lines on the chart (one per fan): live readings, today's minutes before them.</summary>
    public IReadOnlyList<ChartSeries> Series { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FollowsText), nameof(StoppedText), nameof(FastestText), nameof(HasFastest), nameof(Note))]
    private FanFacts? _facts;

    /// <summary>The page's detail for this row (see <see cref="FanDetail"/>).</summary>
    [ObservableProperty] private FanDetail? _detail;

    /// <summary>Minutes recorded for this row today (the PC on).</summary>
    public int MinutesOn { get; internal set; }

    /// <summary>Under the fastest speed: what was going on ("While playing Rematch"), or when.</summary>
    [ObservableProperty] private string _fastestLine = "";

    /// <summary>Today's warning about this fan (stopped, or slower than usual), as the day's insights put it; empty if none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAlert), nameof(Note), nameof(NeedsLook), nameof(AlertAsk))]
    private string _alert = "";

    [ObservableProperty] private bool _alertIsHot;

    /// <summary>What to try under the warning (1.21.0); null without one.</summary>
    [ObservableProperty] private TryBlockView? _try;

    public bool HasAlert => Alert.Length > 0;
    /// <summary>The warning's AI button: why, and what to do, from the Fans page's records.</summary>
    public Services.AiQuestion? AlertAsk => HasAlert ? new(Lang.T($"{Title}. {Alert} Why, and what should I do?"), Core.Ai.AiPages.Fans) : null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(NeedsLook), nameof(Note))]
    private FanState _state = FanState.NoReading;

    public string StateText => State switch
    {
        FanState.Spinning => Lang.T("Spinning"),
        FanState.Resting => Lang.T("Resting while cool"),
        FanState.Stopped => Lang.T("Stopped"),
        FanState.StoppedHot => Lang.T("Stopped while hot"),
        _ => Lang.T("No reading"),
    };

    /// <summary>Standing still while the chip it cools is hot, or today's insights warn about it: worth checking the fan.</summary>
    public bool NeedsLook => State == FanState.StoppedHot || HasAlert;

    public string FollowsText => Facts?.Follows switch
    {
        FanFollows.Gpu => Lang.T("Speeds up with your GPU"),
        FanFollows.Cpu => Lang.T("Speeds up with your CPU"),
        FanFollows.Steady => Lang.T("Runs at a steady speed"),
        FanFollows.Varies => Lang.T("Changes speed, not clearly with your CPU or GPU"),
        _ => "",
    };

    public string StoppedText => Facts is { StoppedMinutes: > 0 } f
        ? IsGpu ? Lang.T($"Rested for {Units.Duration(f.StoppedMinutes * 60)} today") : Lang.T($"Stood still for {Units.Duration(f.StoppedMinutes * 60)} today")
        : "";

    public bool HasFastest => Facts?.Fastest is not null;
    public string FastestText => Facts?.Fastest is { } p ? Rpm(p.Rpm) : "—";

    /// <summary>The state now, from the row's speed and the temperature of the chip it follows; the speed shown moves too.</summary>
    internal void UpdateState(double? cpuTemp, double? gpuTemp)
    {
        double? part = IsGpu || Facts?.Follows == FanFollows.Gpu ? gpuTemp : Facts?.Follows == FanFollows.Cpu ? cpuTemp : null;
        State = Value switch
        {
            null => FanState.NoReading,
            > 0 => FanState.Spinning,
            _ when part >= HotFrom => FanState.StoppedHot,
            _ when IsGpu => FanState.Resting,
            _ => FanState.Stopped,
        };
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(ValueText));
    }

    /// <summary>After a rename on the page or on All sensors.</summary>
    internal void Renamed()
    {
        OnPropertyChanged(nameof(Title));
        foreach (var (series, sensor) in Series.Zip(Sensors)) series.Label = sensor.DisplayName;
    }

    /// <summary>
    /// A card's rows put together from each fan's facts: what the first follows (a card's fans turn as one), how long
    /// the card rested (while all its fans stood still: the least of theirs), and the fastest any of them spun.
    /// </summary>
    internal static FanFacts Merge(IReadOnlyList<FanFacts> each) => each.Count == 1 ? each[0] : new FanFacts(
        each[0].Follows, each.Max(f => f.SpinningMinutes), each.Min(f => f.StoppedMinutes),
        each.Select(f => f.Fastest).Where(p => p is not null).MaxBy(p => p!.Rpm));
}

/// <summary>
/// The Fans page: a list of every fan that spins, grouped by where it is (graphics card, cooler, motherboard), and the
/// picked one's details: its speed now, what it follows, how long it stood still today, its fastest moment and what
/// was running then, and today's speeds on a chart. Headers that have never spun are left out and counted.
/// </summary>
public sealed partial class FansViewModel : ObservableObject
{
    /// <summary>How far back a header must have spun at least once to be shown.</summary>
    internal const int SpunWithinDays = FanList.SpunWithinDays;

    /// <summary>The days a fan's usual curve (the line on its temperature chart) is drawn from, before today.</summary>
    internal const int UsualDays = 30;

    /// <summary>An app makes the "what makes it spin" list from this many minutes working the fan's chip today.</summary>
    internal const int AppMinutes = 10;

    // ── The period the page shows (Day, Week or Month; today unless picked otherwise, like Home) ──

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDay), nameof(IsYear), nameof(RangeNote), nameof(PeriodCaption), nameof(Days), nameof(DayOfChart), nameof(CurveEmptyText))]
    private ReportRange _unit = ReportRange.Day;

    /// <summary>Any day in the period.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeNote), nameof(PeriodCaption), nameof(Days), nameof(DayOfChart), nameof(CurveEmptyText))]
    private DateTime _anchor = DateTime.Today;

    /// <summary>The first day with fan speeds recorded (the picker goes no further back).</summary>
    [ObservableProperty]
    private DateTime? _firstDay;

    /// <summary>The picker's custom range (2026-11-24: every page that looks back has one).</summary>
    [ObservableProperty] private DateTime _customFrom;
    [ObservableProperty] private DateTime _customTo;

    /// <summary>A custom range this long or shorter reads as a day does (minute by minute, its hours on the strip).</summary>
    public static readonly TimeSpan CustomDayMax = ReportBuilder.DayLikeLimit;

    /// <summary>A custom range longer than this many days reads as a year does (each day's totals): its minutes would be too many.</summary>
    public const int CustomMinutesMaxDays = 45;

    private (DateTime From, DateTime To) Period => Controls.PeriodPicker.Bounds(Unit, Anchor, CustomFrom, CustomTo);
    private bool IsCustom => Unit == ReportRange.Custom && CustomTo > CustomFrom;
    public bool IsDay => Unit == ReportRange.Day || IsCustom && CustomTo - CustomFrom <= CustomDayMax;

    /// <summary>A year: read from each day's totals and curves (a year of minutes would be too many), so a trend. A long custom range too.</summary>
    public bool IsYear => Unit == ReportRange.Year || IsCustom && (CustomTo - CustomFrom).TotalDays > CustomMinutesMaxDays;
    public bool IncludesToday => Period.To > DateTime.Today;

    /// <summary>The speed-at-each-temperature chart with no minutes: still filling in today, or not recorded for a period that's over.</summary>
    public string CurveEmptyText => !IncludesToday ? Wording.NotRecorded : IsDay ? Lang.T("Nothing measured yet today") : Lang.T("Nothing measured yet");
    public string RangeNote => Controls.PeriodPicker.Span(Unit, Anchor, CustomFrom, CustomTo);

    /// <summary>The period as a caption ("TODAY", "THIS WEEK", "MON, 29 SEP").</summary>
    public string PeriodCaption => Controls.PeriodPicker.Text(Unit, Anchor, CustomFrom, CustomTo).ToUpperInvariant();

    /// <summary>The day the speed chart shows (a Day period).</summary>
    public DateTime DayOfChart => Period.From;

    /// <summary>The days in the period, for the week's and month's speed chart.</summary>
    public int Days => (int)Math.Round((Period.To - Period.From).TotalDays);

    partial void OnUnitChanged(ReportRange value) { if (!_quiet && (value != ReportRange.Custom || IsCustom)) _ = RefreshAsync(); }
    partial void OnCustomFromChanged(DateTime value) => CustomChanged();
    partial void OnCustomToChanged(DateTime value) => CustomChanged();

    // A custom range: read once both ends are set; what depends on its length is told again.
    private void CustomChanged()
    {
        foreach (var name in new[] { nameof(IsDay), nameof(IsYear), nameof(RangeNote), nameof(PeriodCaption), nameof(Days), nameof(DayOfChart), nameof(CurveEmptyText) })
            OnPropertyChanged(name);
        if (!_quiet && IsCustom) _ = RefreshAsync();
    }
    partial void OnAnchorChanged(DateTime value) { if (!_quiet) _ = RefreshAsync(); }

    /// <summary>Midnight passed with the window open (see <see cref="Controls.PeriodPicker.AfterMidnight"/>).</summary>
    public void NewDay(DateTime was)
    {
        _loadedPast = null;
        var anchor = Controls.PeriodPicker.AfterMidnight(Unit, Anchor, was, DateTime.Today);
        if (anchor != Anchor) { Anchor = anchor; return; }
        OnPropertyChanged(nameof(RangeNote));
        OnPropertyChanged(nameof(PeriodCaption));
        _ = RefreshAsync();
    }

    // A past period doesn't change: read once, not again each minute.
    private (ReportRange Unit, DateTime From)? _loadedPast;

    private readonly ReportService _reports;
    private readonly SettingsModel _settings;
    private int _load;

    /// <param name="listen">Off for a page that's never shown (see <see cref="SummaryAsync"/>): it doesn't follow the live readings.</param>
    public FansViewModel(ReportService reports, LiveData live, SettingsModel settings, bool listen = true)
    {
        _reports = reports;
        _settings = settings;
        Live = live;
        _listen = listen;
        if (!listen) return;
        live.PropertyChanged += OnLiveChanged;
        // New hardware (the agent reconnected): the rows again, once the page has been opened.
        live.SensorsRebuilt += () => { if (Loaded) _ = RefreshAsync(); };
    }

    /// <summary>
    /// The page's summary for a period, worked out the way the page works it out (a page of its own, never shown): what
    /// the Export box saves for a period other than the one on screen.
    /// </summary>
    internal static async Task<List<FactRow>> SummaryAsync(ReportService reports, LiveData live, SettingsModel settings, ReportRange unit, DateTime anchor)
    {
        var page = new FansViewModel(reports, live, settings, listen: false);
        // Its period set without a read for each step (setting Unit and Anchor one by one reads twice, once for a period nobody wants).
        page._quiet = true;
        (page.Unit, page.Anchor) = (unit, anchor);
        page._quiet = false;
        await page.RefreshAsync();
        return page.SummaryFacts();
    }

    private readonly bool _listen;

    // Set while a page that's never shown is given its period (see SummaryAsync).
    private bool _quiet;

    /// <summary>The summary as the page shows it now: quiet time (a year: average speed), hardest, fastest, and the period's card.</summary>
    internal List<FactRow> SummaryFacts()
    {
        var facts = new List<FactRow>
        {
            new(IsYear ? Lang.T("Average speed") : Lang.T("GPU fans stopped"), QuietText, QuietNote),
            new(Lang.T("Made them work hardest"), HardestApp, HardestNote),
            new(Lang.T("Fastest"), FastestText, FastestNote),
        };
        return facts;
    }

    public LiveData Live { get; }

    /// <summary>Goes to another page, and the sidebar's "Restart with admin" or "Start agent" (set by the shell).</summary>
    public Action<string>? GoTo { get; set; }
    public System.Windows.Input.ICommand? RestartWithAdmin { get; set; }

    /// <summary>RigSight's background agent isn't running (and isn't on its way), told by the shell.</summary>
    [ObservableProperty] private bool _agentMissing;

    /// <summary>The rows, in the list's order (graphics cards, coolers, then the motherboard's headers).</summary>
    public ObservableCollection<FanCard> Fans { get; } = [];

    /// <summary>The row whose details and chart show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChartSeries), nameof(HasSelection), nameof(DaysChart), nameof(DaysLegend))]
    private FanCard? _selected;

    public IReadOnlyList<ChartSeries> ChartSeries => Selected?.Series ?? [];

    /// <summary>What a point of the days' line is ("Avg" or "High"), for as long as the app runs.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DaysChart), nameof(DaysLegend))]
    private string _daysStat = ReadingStat.Average;

    /// <summary>The fan's speed each day, or each month of a year.</summary>
    /// <remarks>The average since 2026-12-02 (no Average and Highest switch: a day's fastest is in its hover).</remarks>
    public ReadingData? DaysChart => Selected?.Detail is { Days.Count: > 0 } d ? DaysOf(Selected, d, ReadingStat.Average) : null;
    public IReadOnlyList<LegendItem> DaysLegend => Selected?.Detail is { Days.Count: > 0 } d ? DaysLegendOf(Selected, d, ReadingStat.Average) : [];

    private static string InkOf(FanCard card) => card.IsGpu ? "GpuBrush" : "CpuBrush";

    internal static ReadingData DaysOf(FanCard card, FanDetail detail, string stat)
    {
        var days = detail.Days;
        bool high = stat == ReadingStat.Highest;
        var now = DateTime.Now;
        DateTime End(FanDayBar d) => detail.Monthly ? d.Day.AddMonths(1) : d.Day.AddDays(1);
        var points = new List<ReadingPoint>();
        for (int i = 0; i < days.Count; i++)
            if ((high ? days[i].Fastest : days[i].Average) is double v) points.Add(new(i + 0.5, v, Hollow: End(days[i]) > now, Old: days[i].Earlier));
        var starts = days.Select(d => d.Day).ToList();
        return new ReadingData
        {
            Lines = [new ChartReading(InkOf(card), points)],
            From = 0, To = days.Count, Gap = 1.01, Dots = true,
            Scale = ReadingScale.FromZero(points.Select(p => p.Value), v => v == 0 ? "0" : FanCard.Rpm(v)),
            Ticks = detail.Monthly ? ReadingChart.MonthTicks(starts) : ReadingChart.DayTicks(starts),
            Slots = [.. days.Select((d, i) => new ReadingSlot(i, i + 1, () => DayTip(days, i, detail.Monthly)))],
            Empty = Wording.NotRecorded,
            Key = (card.Title, days[0].Day, days.Count),
        };
    }

    private static List<LegendItem> DaysLegendOf(FanCard card, FanDetail detail, string stat)
    {
        var list = new List<LegendItem>();
        // Of its setting now: never averaged across a change of it.
        var now = detail.Days.Where(d => !d.Earlier).ToList();
        var (averages, fastest) = (now.Select(d => d.Average).OfType<double>().ToList(), now.Select(d => d.Fastest).OfType<double>().ToList());
        string figure = stat == ReadingStat.Highest ? fastest.Count > 0 ? ReadingStat.Words(FanCard.Rpm(fastest.Max()), ReadingStat.Highest) : "—"
            : averages.Count == 0 ? "—" : ReadingStat.Words(FanCard.Rpm(averages.Average()), ReadingStat.Average);
        list.Add(new(card.Title, figure, InkOf(card)));
        if (detail.Days.Any(d => d.Earlier && d.Average is not null)) list.Add(new(Lang.T("Before its setting changed"), Ink: "MutedBrush", Opacity: 0.6));
        return list;
    }

    /// <summary>A day's hover: its average big, its fastest, the days before it, and whether it's of an earlier setting.</summary>
    private static RichTip DayTip(IReadOnlyList<FanDayBar> days, int i, bool monthly)
    {
        var d = days[i];
        var facts = new List<RichFact>();
        if (d.Average is not null && d.Fastest is double top) facts.Add(new(Lang.T("Fastest"), FanCard.Rpm(top)));
        var before = days.Take(i).Select(x => x.Average).OfType<double>().ToList();
        if (d.Average is not null && before.Count > 0) facts.Add(new(monthly ? Lang.T("The months before") : Lang.T("The days before"), FanCard.Rpm(before.Average())));
        return new RichTip(!monthly && d.Day == DateTime.Today ? Lang.T("Today") : TimeText.At(d.Day, monthly ? "MMMM yyyy" : "ddd d MMM"))
        {
            Big = d.Average is double avg ? FanCard.Rpm(avg) : d.Fastest is double f ? FanCard.Rpm(f) : Wording.NotRecorded,
            BigWord = d.Average is not null ? Lang.T("average") : d.Fastest is not null ? Lang.T("fastest") : "",
            Facts = facts,
            Mark = d.Earlier ? Lang.T("Before its setting changed") : null,
        };
    }

    // The period's minutes and apps, for the day chart's hover.
    private Dictionary<long, SystemMinute> _chartMinutes = [];
    private Dictionary<long, AppRow> _chartApps = [];

    /// <summary>What was in front over a stretch of the day chart (its ends in Unix milliseconds).</summary>
    public Func<long, long, Controls.HeatWho?> ChartWho => (from, to) =>
    {
        var stretch = StretchOf(from, to).ToList();
        var front = HeatWhoReader.FrontOf(stretch, id => _chartApps.TryGetValue(id, out var a)
            ? (NameOf(a, _settings.Current), a.Path, CategoryOf(a, _settings.Current) == Core.Settings.AppCategory.Game) : null);
        return stretch.Count == 0 ? null : new Controls.HeatWho(front, Timed: to - from >= 30 * 60_000);
    };

    /// <summary>
    /// Under the picked fan's speed in that hover (2026-12-08, approved mock-up): the heat of the chip it follows (the GPU's
    /// for a GPU's fans and a fan that follows it, else the CPU's), its usual speed at that heat from its usual curve, and
    /// that chip's load then. A figure with no reading behind it is left out.
    /// </summary>
    public Func<long, IReadOnlyList<(string Name, string Value)>> ChartAlso => at =>
    {
        var card = Selected;
        bool gpu = card?.IsGpu == true || card?.Facts?.Follows == FanFollows.Gpu;
        if (!_chartMinutes.TryGetValue(at / 60_000 * 60, out var m)) return [];
        var list = new List<(string, string)>();
        double? heat = gpu ? m.GpuTemp : m.CpuTemp;
        if (heat is double h) list.Add((gpu ? "GPU" : "CPU", Units.TempShort(h)));
        if (heat is double t && card?.Detail is { IsSteady: false, Line.Count: >= 2 } d && FanFaster.At([.. d.Line.Select(p => (p.X, p.Y))], t) is double usual)
            list.Add((Lang.T($"Usual at {Units.TempShort(t)}"), FanCard.Rpm(usual)));
        if ((gpu ? m.GpuLoad : m.CpuLoad) is double load) list.Add((gpu ? Lang.T("GPU LOAD") : Lang.T("CPU LOAD"), $"{Math.Round(load):0}%"));
        return list;
    };

    private IEnumerable<SystemMinute> StretchOf(long fromMs, long toMs)
    {
        for (long ts = fromMs / 60_000 * 60; ts * 1000 < toMs; ts += 60)
            if (_chartMinutes.TryGetValue(ts, out var m)) yield return m;
    }
    public bool HasSelection => Selected is not null;

    /// <summary>No fan is read now: the first tile says so instead of "All OK".</summary>
    [ObservableProperty] private bool _statusUnread;

    /// <summary>Headers on the board that have never spun (nothing plugged in), left out.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyHeadersText))]
    private int _emptyHeaders;

    /// <summary>Under the list: "4 empty fan headers on the motherboard" (the tile above says it short).</summary>
    public string EmptyHeadersText => EmptyHeaders switch
    {
        0 => "",
        1 => Lang.T("1 empty fan header on the motherboard"),
        var n => Lang.T($"{n} empty fan headers on the motherboard"),
    };

    private string EmptyHeadersShort => EmptyHeaders == 1 ? Lang.T("1 empty fan header") : Lang.T($"{EmptyHeaders} empty fan headers");

    // ── No admin rights, no sensors, no agent (1.24) ──

    /// <summary>The motherboard's fans aren't read for want of admin rights: said in their place in the list, with Restart with admin.</summary>
    public bool BoardNeedsAdmin => HasFans && (Live.AgentWithoutAdmin || Live.StandardAccount) && Fans.All(f => f.IsGpu);
    public bool CanRestart => BoardNeedsAdmin && Live.AgentWithoutAdmin;

    private string? BoardLeftTo => LeftTo("Motherboard");
    private string? HubsLeftTo => LeftTo("Fan hubs");
    private string? LeftTo(string part) => Live.SensorStatus?.Paused.FirstOrDefault(p => p.Part == part)?.Because is { Count: > 0 } by ? Wording.JoinAnd([.. by]) : null;
    private bool BoardSkipped => Live.SensorStatus is { SafeMode: true } or { StoppedForMemory: true };
    private bool NoDriver => Live.SensorStatus?.Driver is { Length: > 0 };
    private bool HasBoardFans => Fans.Any(f => !f.IsGpu && f.Sensor.HardwareType != "Cooler");

    /// <summary>
    /// Fans this PC has that aren't read, and why, said in their place in the list: the motherboard's (no admin rights,
    /// left to a program that controls them, skipped after a problem, no driver) or a fan hub's. Without it a PC with nine
    /// fans showed two and not a word about the rest (a user's PC, 2026-11-29).
    /// </summary>
    public string BoardNote => !HasFans || HasBoardFans ? ""
        : BoardNeedsAdmin ? Lang.T("Motherboard fans need admin rights")
        : BoardLeftTo is { } app ? Lang.T($"Motherboard fans are left to {app}")
        : BoardSkipped ? Lang.T("Motherboard fans are skipped after a problem")
        : NoDriver ? Lang.T("Motherboard fans need the sensor driver") : "";
    public string HubNote => HasFans && HubsLeftTo is { } app ? Lang.T($"Fan hubs are left to {app}") : "";
    public bool HasBoardNote => BoardNote.Length > 0;
    public bool HasHubNote => HubNote.Length > 0;
    public bool HasNotes => HasBoardNote || HasHubNote;
    /// <summary>Why they aren't read is decided in Settings, Sensors.</summary>
    public bool BoardInSettings => HasBoardNote && !BoardNeedsAdmin;

    [RelayCommand] private void OpenSensorSettings() => OpenSettings?.Invoke();
    /// <summary>Opens Settings on its Sensors tab (set by the shell).</summary>
    public Action? OpenSettings { get; set; }

    /// <summary>Why there's no fan to show: the agent not running, no admin rights, or no fan sensor to read though there are.</summary>
    public string NoFansTitle => AgentMissing ? Lang.T("RigSight's background agent isn't running")
        : Live.StandardAccount || Live.AgentWithoutAdmin ? Lang.T("Fan speeds need admin rights")
        : BoardLeftTo is { } app ? Lang.T($"Fans are left to {app}")
        : BoardSkipped ? Lang.T("Fans are skipped after a problem")
        : NoDriver ? Lang.T("Fan speeds need the sensor driver")
        : HubsLeftTo is { } hubs ? Lang.T($"Fans are left to {hubs}")
        : _laptop ? Lang.T("This laptop doesn't report its fan speeds") : Lang.T("This PC doesn't report its fan speeds");
    public string NoFansText => AgentMissing ? Lang.T("Fan speeds show once it starts again.")
        : Live.StandardAccount ? Lang.T("Most PCs share them only with an app that has admin rights, which this account can't give.")
        : Live.AgentWithoutAdmin ? Lang.T("Most motherboards share them only with an app that has admin rights.")
        : BoardLeftTo is not null ? Lang.T("It controls the motherboard's fans, so RigSight doesn't read them while it runs. You can change that in the sensor settings.")
        : BoardSkipped ? Lang.T("Reading the motherboard went wrong last time. You can try again in the sensor settings.")
        : NoDriver ? Lang.T("Most motherboards share them only through it. The sensor settings say what's wrong.")
        : HubsLeftTo is not null ? Lang.T("It controls your fan hub, so RigSight doesn't read the fans on it while it runs. You can change that in the sensor settings.")
        : Lang.T("RigSight has admin rights and found no fan sensor to read.");
    public bool NoFansStart => AgentMissing;
    public bool NoFansRestart => !AgentMissing && Live.AgentWithoutAdmin;
    public bool NoFansSettings => !AgentMissing && !Live.AgentWithoutAdmin && !Live.StandardAccount && (BoardLeftTo is not null || BoardSkipped || NoDriver || HubsLeftTo is not null);
    public bool NoFansTemps => !AgentMissing && !Live.AgentWithoutAdmin && !Live.StandardAccount && !NoFansSettings;
    private bool _laptop, _laptopAsked;

    partial void OnAgentMissingChanged(bool value) => NoFansChanged();

    private void NoFansChanged()
    {
        foreach (var name in new[] { nameof(NoFansTitle), nameof(NoFansText), nameof(NoFansStart), nameof(NoFansRestart), nameof(NoFansTemps), nameof(BoardNeedsAdmin), nameof(CanRestart),
                     nameof(BoardNote), nameof(HasBoardNote), nameof(BoardInSettings), nameof(HubNote), nameof(HasHubNote), nameof(HasNotes), nameof(NoFansSettings) })
            OnPropertyChanged(name);
    }

    // Laptop or desktop, from the PC itself: asked once, only when there's no fan to show.
    private async Task AskLaptopAsync()
    {
        if (_laptopAsked) return;
        _laptopAsked = true;
        _laptop = await Task.Run(() => Core.Ai.DeviceType.Line().StartsWith("Device type: Laptop", StringComparison.Ordinal));
        NoFansChanged();
    }

    [RelayCommand]
    private void OpenTemperatures() => GoTo?.Invoke("temperatures");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoFans), nameof(ShowLoading))]
    private bool _loaded;
    public bool HasFans => Fans.Count > 0;

    /// <summary>"No fan speeds reported": only once the agent's readings are in and the period is read (a loader until then).</summary>
    public bool ShowNoFans => Loaded && !HasFans && !Live.ReadingsPending;
    public bool ShowLoading => !HasFans && !ShowNoFans;

    // The row of answers at the top.

    /// <summary>"All OK", or how many fans need a look; and how many fans (and free headers) there are.</summary>
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private bool _statusOk = true;
    [ObservableProperty] private string _statusNote = "";

    /// <summary>How long a graphics card's fans stood still (a year: their average speed, as days are kept).</summary>
    [ObservableProperty] private string _quietLabel = Lang.T("GPU FANS STOPPED");
    /// <summary>Its icon: sound off, or (a year's average speed) the gauge the fastest has.</summary>
    [ObservableProperty] private string _quietGlyph = "\uE74F";
    [ObservableProperty] private string _quietText = "—";
    [ObservableProperty] private string _quietNote = "";

    /// <summary>The app that made a fan on a curve spin hardest, and how fast (always shown: "Nothing yet" on a quiet day).</summary>
    [ObservableProperty] private string _hardestApp = "—";
    [ObservableProperty] private string _hardestNote = "";

    /// <summary>The fastest any fan spun, and what was going on.</summary>
    [ObservableProperty] private string _fastestText = "—";
    [ObservableProperty] private string _fastestNote = "";

    // The "Over the months" tile under the list: the picked fan over the period picked (2026-12-08, approved mock-up).

    /// <summary>The picked fan's line: its speed at the same heat over the period against its first weeks (see <see cref="Core.Reports.Wear.FanOver"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWear))]
    private IReadOnlyList<WearTileRow> _wearRows = [];
    public bool HasWear => WearRows.Count > 0;

    /// <summary>"Against late September": the first weeks the line compares with.</summary>
    [ObservableProperty] private string _wearAgainst = "";

    /// <summary>Every fan's curves and days, read once a day (a finished day doesn't change).</summary>
    private (DateTime Day, Core.Reports.FanWearData Data)? _fanWear;

    // Today's curves and days, from the minutes the page read (today isn't added up until it's over), and the fans' ids.
    private List<FanCurveDay> _todayCurves = [];
    private List<FanDay> _todayDays = [];
    private IReadOnlyDictionary<string, long> _wearIds = new Dictionary<string, long>();

    private async Task LoadWearAsync(int id, FanHistory history, IReadOnlyDictionary<string, long> bySensor)
    {
        if (_fanWear?.Day != DateTime.Today && await _reports.FanWearAsync() is { } data) _fanWear = (DateTime.Today, data);
        if (id != _load) return;
        long today = TimeUtil.ToUnix(DateTime.Today);
        var fans = history.Fans.GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First());
        var curves = await Task.Run(() => Core.Reports.FanCurves.DayRows(today, fans, history.Minutes.Where(m => m.Ts >= today), [.. history.System.Where(m => m.Ts >= today)]));
        if (id != _load) return;
        (_todayCurves, _todayDays, _wearIds) = (curves, [.. history.Days.Where(d => d.Day >= today)], bySensor);
        ShowWear();
    }

    /// <summary>The tile's line for the picked fan and the period (again on a new pick, with nothing read).</summary>
    private void ShowWear()
    {
        if (Selected is not { } card || _fanWear is not { } wear)
        {
            (WearRows, WearAgainst) = ([], "");
            return;
        }
        var (from, to) = Period;
        long today = TimeUtil.ToUnix(DateTime.Today);
        // A card's fans together: the one with the most weeks speaks for them (they turn as one).
        Core.Reports.FanPeriod? best = null;
        foreach (var x in card.Sensors)
        {
            if (!_wearIds.TryGetValue(x.Id, out var f)) continue;
            List<FanCurveDay> days = [.. (wear.Data.Curves.GetValueOrDefault(f) ?? []).Where(c => c.Day < today), .. _todayCurves.Where(c => c.Fan == f)];
            var p = Core.Reports.Wear.FanOver(f, card.Title, wear.Data.Origin, days, from, to, IsYear);
            if (best is null || p.Wear.History.Count > best.Wear.History.Count) best = p;
        }
        // At a set speed it's compared with itself at that speed (1.24): its heat says nothing about it.
        bool atSet = false;
        if (!card.IsGroup && !card.IsGpu && best is null or { Wear.State: Core.Reports.WearState.TooSoon } && _wearIds.TryGetValue(card.Sensor.Id, out var setId))
        {
            List<FanDay> days = [.. (wear.Data.Days.GetValueOrDefault(setId) ?? []).Where(d => d.Day < today), .. _todayDays.Where(d => d.Fan == setId)];
            if (Core.Reports.SetSpeedWear.Over(setId, card.Title, wear.Data.Origin, days, from, to) is { } set) (best, atSet) = (set, true);
        }
        if (best is null)
        {
            (WearRows, WearAgainst) = ([], "");
            return;
        }
        var brush = card.Series.Count > 0 ? card.Series[0].Brush : (System.Windows.Media.Brush)System.Windows.Application.Current.FindResource("MutedBrush");
        WearRows = [WearTiles.FanPeriod(new WearTiles.FanWear(card.Title, card.IsGroup, best.Wear, brush, atSet), best, WearWhen, IncludesToday, from, to)];
        WearAgainst = best.Wear.State is Core.Reports.WearState.Moved or Core.Reports.WearState.Steady ? WearTiles.Against(best.Wear.ThenDate) : "";
    }

    /// <summary>The period as it reads in the tile's sentences: "today", "in the last 30 days", a custom range by its days.</summary>
    private string WearWhen
    {
        get
        {
            if (!IsCustom) return Controls.PeriodPicker.Words(Unit, Anchor);
            DateTime first = CustomFrom.Date, last = CustomTo.AddTicks(-1).Date;
            return first == last ? Lang.T($"on {first:ddd d MMM}") : Lang.T($"from {first:d MMM} to {last:d MMM}");
        }
    }

    private void OnLiveChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LiveData.AgentWithoutAdmin) or nameof(LiveData.StandardAccount) or nameof(LiveData.SensorStatus))
        {
            NoFansChanged();
            if (Loaded) Summarise();
        }
        if (e.PropertyName == nameof(LiveData.ReadingsPending))
        {
            OnPropertyChanged(nameof(ShowNoFans));
            OnPropertyChanged(nameof(ShowLoading));
        }
        if (e.PropertyName != nameof(LiveData.Tick)) return;
        foreach (var f in Fans) f.UpdateState(Live.CpuTemp?.Value, Live.GpuTemp?.Value);
        if (Loaded && StatusUnread != (IncludesToday && Fans.Count > 0 && Fans.All(f => f.State == FanState.NoReading))) Summarise();
        Selected?.MoveLive(Live.CpuTemp?.Value, Live.GpuTemp?.Value); // its band and last minute, the picked fan only
    }

    partial void OnSelectedChanged(FanCard? value)
    {
        value?.Picked();
        value?.MoveLive(Live.CpuTemp?.Value, Live.GpuTemp?.Value);
        ShowWear();
    }

    public async Task RefreshAsync()
    {
        var (from, to) = Period;
        // A past period is read once; the minute refresh only moves the live readings then.
        if (!IncludesToday && _loadedPast == (Unit, from) && Fans.Count > 0)
        {
            _load++; // a read still on its way is for a period since left: it mustn't land on this one
            IsLoading = false;
            return;
        }
        int id = ++_load;
        IsLoading = true;
        try
        {
            await ReadAsync(id, from, to);
        }
        finally
        {
            if (id == _load) IsLoading = false;
        }
    }

    /// <summary>The period is being read (the picker says so when it takes a moment).</summary>
    [ObservableProperty] private bool _isLoading;

    private async Task ReadAsync(int id, DateTime from, DateTime to)
    {
        var today = DateTime.Today;
        // A year: its days and daily curves, and today's minutes (what each fan follows, its state); otherwise the period's
        // minutes, its days, and the month before it for the usual curve.
        var history = IsYear
            ? await _reports.FanHistoryAsync(today.AddDays(-SpunWithinDays), today, today.AddDays(1), from, to, from, to)
            : await _reports.FanHistoryAsync(today.AddDays(-SpunWithinDays), from, to);
        if (id != _load || history is null) return;
        // The period's fan warnings, as Home and Reports show them: on the row they're about.
        var warnings = (IsCustom ? await _reports.BuildCustomAsync(from, to) : await _reports.BuildAsync(Unit, Anchor))?.Insights
            .Where(i => i.Key is "fan-stopped" or "fan-slower" or "fan-older").ToList() ?? [];
        // The first day there is, not the first of the days just read (those go back 90 at most, and the picker stopped there).
        var first = await _reports.FirstFanDayAsync();
        if (id != _load) return;
        FirstDay = first ?? today;

        var s = _settings.Current;
        // Sorted out off the window's thread: a week or a month is every minute of every fan.
        var (bySensor, spun, minutes, byFan, apps) = await Task.Run(() =>
        {
            // The first of any two rows for one sensor: a duplicate must not leave the page loading for good.
            var bySensor = history.Fans.GroupBy(f => f.Sensor).ToDictionary(g => g.Key, g => g.First().Id);
            var spun = history.Days.Where(d => d.RpmMax >= FanCard.MinSpinRpm).Select(d => d.Fan).ToHashSet();
            var minutes = history.System.ToDictionary(m => m.Ts);
            var byFan = history.Minutes.GroupBy(m => m.Fan).ToDictionary(g => g.Key, g => g.ToList());
            var apps = history.Apps.ToDictionary(a => a.Id);
            // A launcher named for the GPU's work while a game was in front: the game's (see GameWork).
            GameWork.Settle(history.System, app => app is long i && apps.TryGetValue(i, out var row) ? CategoryOf(row, s) : Core.Settings.AppCategory.Other);
            return (bySensor, spun, minutes, byFan, apps);
        });
        if (id != _load) return;
        List<FanMinute> MinutesOf(SensorItem x) => bySensor.TryGetValue(x.Id, out var f) && byFan.TryGetValue(f, out var list) ? list : [];

        // A graphics card's fans always show, as one row per card (they stand still for days on a light load); a board
        // or cooler header only once it has spun, now, today or in the recorded days. The widgets' Fans tile lists the
        // same rows (FanList).
        var sensors = Live.AllSensors.Where(x => x.Kind == SensorKind.Fan).ToList();
        bool HasSpun(SensorItem x) => x.Value >= FanCard.MinSpinRpm || x.Max >= FanCard.MinSpinRpm || bySensor.TryGetValue(x.Id, out var f) && spun.Contains(f);
        var rows = FanList.Rows(sensors, x => x.HardwareType, x => x.HardwareName, HasSpun, hasCard: Live.Gpus.Any(g => !g.Integrated));
        int empty = sensors.Count(x => !FanList.IsGpu(x.HardwareType) && !HasSpun(x));

        var shown = new List<FanCard>();
        foreach (var fans in rows)
        {
            var card = Fans.FirstOrDefault(c => c.Sensors.SequenceEqual(fans)) ?? NewCard(fans, _listen);
            var ids = fans.Select(x => bySensor.TryGetValue(x.Id, out var f) ? f : -1).Where(f => f >= 0).ToHashSet();
            var fanDays = history.Days.Where(d => ids.Contains(d.Fan)).ToList();
            // A fan given another speed or curve during the period: what it did since (the two together are an average it
            // never ran at). A card's fans stand still or not with a degree of heat at idle: not looked at.
            DateTime? changed = !card.IsGpu && !IsYear && FanSetting.ChangedOn(fanDays) is long day ? TimeUtil.FromUnix(day).Date : null;
            long since = changed > from ? TimeUtil.ToUnix(changed.Value) : 0;
            List<FanMinute> Current(SensorItem x) => since > 0 ? [.. MinutesOf(x).Where(m => m.Ts >= since)] : MinutesOf(x);
            bool isGpu = card.IsGpu;
            var each = await Task.Run(() => fans.Select(x => FanAnalysis.Of(isGpu, Current(x), minutes)).ToList());
            if (id != _load) return;
            card.Facts = FanCard.Merge(each);
            card.FastestLine = card.Facts.Fastest is { } p
                ? PeakWords.Line(p.Rpm, p.App is long a && apps.TryGetValue(a, out var app) ? NameOf(app, s) : null, p.Ts,
                    p.App is long b && apps.TryGetValue(b, out var row) ? CategoryOf(row, s) : null) ?? ""
                : "";
            foreach (var (series, sensor) in card.Series.Zip(fans))
                series.LoadPoints(MinutesOf(sensor).Select(m => (m.Ts, (double?)m.RpmAvg)));
            // A fan line says which fan it's about: the card's, or a board fan by the name its chip gives it.
            var warning = warnings.FirstOrDefault(w => w.FanName is { } name && (card.IsGpu
                ? w.FanGpu
                : !w.FanGpu && fans.Any(x => x.Name == name)));
            card.Alert = warning?.Text ?? "";
            card.AlertIsHot = warning?.Tone == Core.Reports.InsightTone.Hot;
            card.Try = warning is null ? null : new TryBlockView(Core.Advice.WhatToTry.Fan(card.Title, warning.Key, $"{card.Title}. {warning.Text}"));
            card.MinutesOn = fans.Max(x => Current(x).Count);
            var curveDays = history.CurveDays.Where(c => ids.Contains(c.Fan) && (changed is null || TimeUtil.FromUnix(c.Day).Date >= changed)).ToList();
            // Worked out off the window's thread (a day of minutes for each fan: a tenth of a second for a PC with five).
            var current = fans.Select(Current).ToList();
            double? known = IsDay && card.IsGpu ? await SilentAsync(card, fans, from) : null;
            if (id != _load) return;
            var words = (Day: IsDay, Now: IncludesToday);
            var detail = IsYear ? YearOf(card, curveDays, fanDays, apps, s, from, to)
                : await Task.Run(() => DetailOf(card, current, minutes, curveDays, fanDays, apps, s, from, to, changed, known, words.Day, words.Now));
            if (id != _load) return;
            card.Detail = detail;
            if (card == Selected)
            {
                OnPropertyChanged(nameof(DaysChart));
                OnPropertyChanged(nameof(DaysLegend));
            }
            card.UpdateState(Live.CpuTemp?.Value, Live.GpuTemp?.Value);
            shown.Add(card);
        }

        // Integrated graphics' reading (no card in the PC), and two graphics cards: each under its own name.
        var cards = shown.Where(c => c.IsGpu).ToList();
        bool regroup = false;
        foreach (var c in cards)
        {
            string place = FanList.OnIntegrated(c.Sensor.HardwareType, c.Sensor.HardwareName) ? Lang.T("Integrated graphics") : cards.Count > 1 ? c.Sensor.HardwareName : "GPU";
            regroup |= c.Place != place;
            c.Place = place;
        }

        // A board with two fan chips (each with its own "Fan #1"…): the second chip's fans under a heading of their own.
        // (The list's groups are made as rows are added: a row whose heading changes is added again.)
        // The board's own fans: neither a card's nor a cooler's (the heading is in the person's language, so not compared).
        static bool OnBoard(FanCard c) => !c.IsGpu && c.Sensor.HardwareType != "Cooler";
        var chips = shown.Where(OnBoard).Select(c => c.Sensor.HardwareName).Distinct().ToList();
        foreach (var c in shown.Where(OnBoard))
        {
            string place = chips.IndexOf(c.Sensor.HardwareName) is > 0 and var i ? Lang.T($"Motherboard (chip {i + 1})") : Lang.T("Motherboard");
            regroup |= c.Place != place;
            c.Place = place;
        }

        var picked = Selected; // the list clears its pick while its rows are put back
        if (regroup || !shown.SequenceEqual(Fans))
        {
            Fans.Clear();
            foreach (var c in shown) Fans.Add(c);
            OnPropertyChanged(nameof(HasFans));
            OnPropertyChanged(nameof(ShowNoFans));
            OnPropertyChanged(nameof(ShowLoading));
        }
        EmptyHeaders = empty;
        NoFansChanged();
        if (!HasFans) _ = AskLaptopAsync();
        Summarise();
        Selected = picked is not null && Fans.Contains(picked) ? picked : Fans.FirstOrDefault();
        OnPropertyChanged(nameof(ChartSeries));
        _chartMinutes = minutes;
        _chartApps = apps;
        OnPropertyChanged(nameof(ChartWho));
        OnPropertyChanged(nameof(ChartAlso));
        await LoadWearAsync(id, history, bySensor);
        if (id != _load) return;
        _loadedPast = IncludesToday || Unit == ReportRange.Custom ? null : (Unit, from);
        Loaded = true;
    }

    // Where a card's fans start, from the 7 days before the day shown: on a day they never turned nothing of it says so.
    private readonly Dictionary<(FanCard Card, DateTime Day), double?> _silentBefore = [];

    private async Task<double?> SilentAsync(FanCard card, IReadOnlyList<SensorItem> fans, DateTime day)
    {
        if (_silentBefore.TryGetValue((card, day), out var found)) return found;
        var week = await _reports.FanHistoryAsync(day.AddDays(-7), day.AddDays(-7), day);
        double? silent = week is null ? null : await Task.Run(() =>
        {
            var sensors = fans.Select(f => f.Id).ToHashSet();
            var ids = week.Fans.Where(f => sensors.Contains(f.Sensor)).Select(f => f.Id).ToHashSet();
            var temps = week.System.Where(m => m.GpuTemp is not null).GroupBy(m => m.Ts).ToDictionary(g => g.Key, g => g.First().GpuTemp!.Value);
            return SilentOf(week.Minutes.Where(m => ids.Contains(m.Fan) && temps.ContainsKey(m.Ts)).GroupBy(m => m.Ts).Select(g => new System.Windows.Point(temps[g.Key], g.Average(m => (double)m.RpmAvg))).ToList());
        });
        _silentBefore[(card, day)] = silent;
        return silent;
    }

    /// <summary>
    /// Where a fan stands still: up to the warmest degree at which it was seen still in most minutes (not beyond: with no
    /// minutes between that and where it turns, where it starts isn't known), when it turned above that. Null when not known.
    /// </summary>
    internal static double? SilentOf(IReadOnlyList<System.Windows.Point> points)
    {
        if (!points.Any(p => p.Y < FanCard.MinSpinRpm)) return null;
        var bins = points.GroupBy(p => (int)Math.Floor(p.X)).Where(g => g.Count() >= 3)
            .Select(g => (T: g.Key, Turning: g.Count(p => p.Y >= FanCard.MinSpinRpm) / (double)g.Count())).OrderBy(b => b.T).ToList();
        int lastStill = bins.FindLastIndex(b => b.Turning < 0.5);
        return lastStill >= 0 && lastStill < bins.Count - 1 ? bins[lastStill].T + 1 : null;
    }

    /// <summary>The row of answers at the top, from the rows as they now stand.</summary>
    private void Summarise()
    {
        int needs = Fans.Count(f => f.NeedsLook), total = Fans.Sum(f => f.Sensors.Count);
        // The agent stopped, or none of them read: nothing says they're OK now.
        StatusUnread = IncludesToday && Fans.Count > 0 && Fans.All(f => f.State == FanState.NoReading);
        StatusOk = needs == 0;
        StatusText = needs == 0 && StatusUnread ? Lang.T("No reading") : needs == 0 ? (HasBoardNote && Fans.Count > 0 && Fans.All(f => f.IsGpu)) ? (total == 1 ? Lang.T("GPU fan OK") : Lang.T("GPU fans OK")) : Lang.T("All OK") : needs == 1 ? Lang.T("1 needs a look") : Lang.T($"{needs} need a look");
        StatusNote = HasBoardNote && Fans.All(f => f.IsGpu) ? total == 1 ? Lang.T("1 GPU fan · motherboard fans not read") : Lang.T($"{total} GPU fans · motherboard fans not read")
            : (total == 1 ? Lang.T("1 fan") : Lang.T($"{total} fans")) + (EmptyHeaders > 0 ? $" · {EmptyHeadersShort}" : "");

        var card = Fans.FirstOrDefault(f => f.IsGpu);
        QuietGlyph = IsYear ? "\uEC4A" : "\uE74F";
        if (IsYear)
        {
            // Kept by the day: how fast the card's fans ran on average instead of how long they stood still.
            QuietLabel = Lang.T("AVERAGE SPEED");
            QuietText = card?.Detail?.AverageRpm is double avg ? FanCard.Rpm(avg) : "—";
            QuietNote = card is null ? "" : Lang.T("GPU fans, across every day of the 12 months");
        }
        else
        {
            QuietLabel = Lang.T("GPU FANS STOPPED");
            QuietText = card?.Facts is { StoppedMinutes: > 0 } q ? Units.Duration(q.StoppedMinutes * 60) : card is null ? "—" : Lang.T("Never");
            QuietNote = card is null ? Lang.T("No GPU fans reported") : card.Facts is { StoppedMinutes: > 0 } ? Lang.T("While the GPU was cool") : Lang.T("They turned the whole time");
        }

        // The app that made a fan on a curve work hardest: the card's first, else any that follows a chip.
        var curve = Fans.Where(f => f.IsGpu || f.Facts?.Follows is FanFollows.Gpu or FanFollows.Cpu).OrderByDescending(f => f.IsGpu).FirstOrDefault();
        var top = curve?.Detail?.Apps.FirstOrDefault(a => !a.Dim);
        HardestApp = top?.Name ?? Lang.T("Nothing yet");
        HardestNote = top is not null ? Lang.T($"{(curve!.IsGroup ? Lang.T("GPU fans") : curve.Title)} at {top.RpmText} on average")
            : IsDay && IncludesToday ? Lang.T("No game or app has warmed them up for long today") : Lang.T("Nothing warmed them up for long");

        var fastest = Fans.Where(f => f.Detail?.FastestRpm is not null).MaxBy(f => f.Detail!.FastestRpm);
        FastestText = fastest is null ? "—" : FanCard.Rpm(fastest.Detail!.FastestRpm);
        FastestNote = fastest is null ? "" : fastest.Detail!.FastestWhen.Length > 0 ? $"{fastest.Title} · {fastest.Detail.FastestWhen}" : fastest.Title;
    }

    /// <summary>A row's detail (see <see cref="FanDetail"/>) from its fans' minutes today and their days before.</summary>
    /// <param name="changed">The first day of the speed setting the fan is on (see <see cref="FanSetting"/>), when it
    /// changed: the minutes and daily curves given are from then on, and the days before it are another setting's.</param>
    internal static FanDetail DetailOf(FanCard card, IReadOnlyList<List<FanMinute>> fans, IReadOnlyDictionary<long, SystemMinute> minutes,
        List<FanCurveDay> curveDays, List<FanDay> days, IReadOnlyDictionary<long, AppRow> apps, Core.Settings.RigsightSettings s, DateTime from, DateTime to,
        DateTime? changed = null, double? silentBefore = null, bool day = true, bool now = true)
    {
        var facts = card.Facts;
        var follows = facts?.Follows ?? FanFollows.Unknown;
        bool steady = follows == FanFollows.Steady, onGpu = card.IsGpu || follows == FanFollows.Gpu;

        // The row's speed each minute of the period (a card's fans averaged), with the temperature of the chip it follows.
        var speed = fans.SelectMany(f => f).GroupBy(f => f.Ts).ToDictionary(g => g.Key, g => g.Average(f => (double)f.RpmAvg));
        var points = new List<System.Windows.Point>();
        foreach (var (ts, rpm) in speed)
            if (minutes.TryGetValue(ts, out var m) && (onGpu ? m.GpuTemp : m.CpuTemp) is double t)
                points.Add(new System.Windows.Point(t, rpm));
        // Gathered into dots (half a degree, 25 rpm) and an average speed per degree (while turning) for the hover.
        var dots = points.GroupBy(p => (T: Math.Round(p.X * 2) / 2, R: Math.Round(p.Y / 25) * 25))
            .Select(g => new Controls.FanDot(g.Key.T, g.Key.R, g.Count())).ToList();
        var tempBins = points.GroupBy(p => (int)Math.Floor(p.X)).Select(g =>
        {
            var turningHere = g.Where(p => p.Y >= FanCard.MinSpinRpm).Select(p => p.Y).Order().ToList();
            return new Controls.FanTempBin(g.Key, turningHere.Count > 0 ? turningHere.Average() : 0, g.Count(), 1 - turningHere.Count / (double)g.Count());
        }).OrderBy(b => b.Temp).ToList();

        // Where it stands still: up to the warmest degree at which it was seen still in most minutes (not beyond: with no
        // minutes between that and where it turns, where it starts isn't known), when it turned above that.
        double? silent = SilentOf(points);

        // Its usual curve: the month before today under steady load (any app), or a set speed's level across the chart.
        var turning = speed.Values.Where(v => v >= FanCard.MinSpinRpm).ToList();
        var line = new List<System.Windows.Point>();
        string lineLabel = "";
        if (steady && turning.Count > 0 && points.Count > 0)
        {
            double level = turning.Average();
            line = [new(points.Min(p => p.X), level), new(points.Max(p => p.X), level)];
            lineLabel = Lang.T("same speed at every temperature");
        }
        else if (!steady)
        {
            line = [.. curveDays.GroupBy(c => c.Temp)
                .Select(g => (T: g.Key + FanCurves.BinDegrees / 2.0, N: g.Sum(c => c.N), Rpm: g.Sum(c => c.RpmSum) / g.Sum(c => c.N)))
                .Where(b => b.N >= 5).OrderBy(b => b.T).Select(b => new System.Windows.Point(b.T, b.Rpm))];
            if (line.Count < 2) line = [];
            else lineLabel = Lang.T("usual curve");
        }

        // What makes it spin: its average speed while each app worked the chip it follows (enough minutes to count).
        var byApp = new Dictionary<long, (double Sum, int N)>();
        foreach (var (ts, rpm) in speed)
            if (minutes.TryGetValue(ts, out var m) && (onGpu ? m.GpuApp : m.CpuApp) is long app && apps.ContainsKey(app))
            {
                var (sum, n) = byApp.GetValueOrDefault(app);
                byApp[app] = (sum + rpm, n + 1);
            }
        var candidates = byApp.Where(x => x.Value.N >= AppMinutes)
            .Select(x => (Name: NameOf(apps[x.Key], s), Rpm: x.Value.Sum / x.Value.N, x.Value.N)).ToList();
        // A fan at a set speed turns the same whatever runs: no list for it.
        var ordered = steady ? [] : candidates.OrderByDescending(a => a.Rpm).Take(5).ToList();
        double topRpm = ordered.Select(a => a.Rpm).DefaultIfEmpty(1).Max();
        var rows = ordered.Select(a => new FanAppRow(a.Name, a.Rpm < FanCard.MinSpinRpm ? Lang.T("Still") : FanCard.Rpm(a.Rpm), topRpm > 0 ? 100 * a.Rpm / topRpm : 0,
            !steady && a.Rpm < topRpm * 0.25)).ToList();

        // Each day of the period (a week's, a month's speed chart): its average and fastest (a card's fans together).
        var bars = Enumerable.Range(0, (int)Math.Round((to - from).TotalDays)).Select(i => from.AddDays(i)).Select(d =>
        {
            var ofDay = days.Where(x => TimeUtil.FromUnix(x.Day).Date == d).ToList();
            int n = ofDay.Sum(x => x.RpmN);
            return new Controls.FanDayBar(d, n > 0 ? ofDay.Sum(x => x.RpmSum) / n : null, ofDay.Count > 0 ? ofDay.Max(x => x.RpmMax) : null, d < changed);
        }).ToList();

        string still = facts is { StoppedMinutes: > 0 } f ? Units.Duration(f.StoppedMinutes * 60) : Lang.T("Never");
        string stillNote = facts is { StoppedMinutes: > 0 } && card.MinutesOn > 0 ? Lang.T($"of {Units.Duration(card.MinutesOn * 60)} on") : Lang.T("Turning all the time the PC was on");
        var (followsValue, followsNote) = follows switch
        {
            // A card's own fans: that they follow its heat goes without saying; where they start is what's worth knowing.
            FanFollows.Gpu when card.IsGpu && silent is double sb => (Lang.T($"Around {Units.TempShort(sb)}"), Lang.T("Silent below that, faster as it warms")),
            FanFollows.Gpu => (Lang.T("Your GPU's heat"), Lang.T("Faster as it warms")),
            FanFollows.Cpu => (Lang.T("Your CPU's heat"), Lang.T("Faster as it warms")),
            FanFollows.Steady => (Lang.T("A set speed"), Lang.T($"About {Units.Format(SensorKind.Fan, turning.DefaultIfEmpty().Average())}, whatever the heat")),
            FanFollows.Varies => (Lang.T("Its own curve"), Lang.T("Not clearly with your CPU or GPU")),
            _ => (Lang.T("Not known yet"), Lang.T("Needs an hour of turning")),
        };
        var (thirdLabel, thirdValue, thirdNote) = steady && turning.Count > 0
            ? (Lang.T("Steadiness"), Lang.T($"Within {Math.Round(100 * (turning.Max() - turning.Min()) / turning.Average()):0}%"), Lang.T("From its slowest to its fastest"))
            : (Lang.T("Fastest"), card.FastestText, card.FastestLine);

        // Three more facts. Every fan: its average while turning. A fan on a curve: its average speed while its chip works
        // hard, and (a card's zero-rpm fans) how often they started up; a set speed: its range, and its usual speed the 30
        // days before (a slower fan shows there first).
        string Rpm(double? v) => FanCard.Rpm(v);
        var more = new List<FanFact>
        {
            new(Lang.T("Average while spinning"), turning.Count > 0 ? Rpm(turning.Average()) : "—",
                turning.Count > 0 ? Lang.T($"Over {Units.Duration(turning.Count * 60)} of turning") : Lang.T("Stood still")),
        };
        // Usual: under the setting it's on. Days of an earlier one aren't its usual any more.
        bool newSetting = changed > from.AddDays(-UsualDays);
        var usual = days.Where(d => TimeUtil.FromUnix(d.Day).Date >= from.AddDays(-UsualDays) && TimeUtil.FromUnix(d.Day).Date < from
            && !(TimeUtil.FromUnix(d.Day).Date < changed)).ToList();
        int usualN = usual.Sum(d => d.RpmN);
        var usualFact = new FanFact(Lang.T("Usual"), usualN > 0 ? Rpm(usual.Sum(d => d.RpmSum) / usualN) : "—",
            newSetting ? usualN > 0 ? Lang.T($"Since its setting changed on {changed:d MMM}") : Lang.T($"Nothing since its setting changed on {changed:d MMM}")
            : usualN > 0 ? Lang.T($"The {UsualDays} days before") : Lang.T("Not recorded before this"));
        if (steady)
        {
            more.Add(new(Lang.T("Range"), turning.Count > 0 ? Lang.T($"{turning.Min():N0} to {turning.Max():N0}") : "—", Lang.T("Slowest to fastest while spinning, in rpm")));
            more.Add(usualFact);
        }
        else
        {
            var hard = speed.Where(x => minutes.TryGetValue(x.Key, out var m)
                    && (onGpu ? m.GpuLoad >= LoadBands.GpuHeavyLoad : m.CpuLoad >= LoadBands.CpuHeavyLoad) && x.Value >= FanCard.MinSpinRpm)
                .Select(x => x.Value).ToList();
            // The mean of those minutes, called what it is: a middle figure of a period is an average.
            more.Add(new(Lang.T("Under heavy load"), hard.Count >= 5 ? Rpm(hard.Average()) : "—",
                hard.Count >= 5 ? onGpu ? Lang.T("Average while games pushed the GPU") : Lang.T("Average while work pushed the CPU")
                : onGpu ? Lang.T("The GPU didn't work hard for long") : Lang.T("The CPU didn't work hard for long")));
            // Starts only for a card whose fans stood still in the period (one that never stops has none to count), counted
            // as the fans' levels count them (see FanLevels.Starts).
            if (card.IsGpu && speed.Values.Any(v => v < FanCard.MinSpinRpm))
            {
                int starts = FanLevels.Starts(speed.Select(x => (x.Key, x.Value))).Count;
                int daysOn = speed.Keys.Select(t => TimeUtil.FromUnix(t).Date).Distinct().Count();
                more.Add(new(Lang.T("Started up"), starts == 1 ? Lang.T("1 time") : Lang.T($"{starts} times"),
                    daysOn > 1 && Math.Round(starts / (double)daysOn) >= 1 ? Lang.T($"About {Math.Round(starts / (double)daysOn):0} a day, each past its silent point") : Lang.T("Each time the GPU warmed past its silent point")));
            }
            else more.Add(usualFact);
        }

        // ── 1.24: the band, the same four facts for every fan, and what the charts say of themselves ──
        double? starts0 = silent ?? silentBefore;
        double range = turning.Count > 0 ? Math.Round(100 * (turning.Max() - turning.Min()) / turning.Average()) : 0;
        var band = follows switch
        {
            FanFollows.Gpu => new FanBand(FanBandKind.Gpu, Lang.T("Your GPU's heat"), starts0 is double at0 ? Lang.T($"Silent below about {Units.TempShort(at0)}, faster as it warms.") : Lang.T("Faster as it warms."), 30, 80, starts0),
            FanFollows.Cpu => new FanBand(FanBandKind.Cpu, Lang.T("Your CPU's heat"), starts0 is double at1 ? Lang.T($"Silent below about {Units.TempShort(at1)}, faster as it warms.") : Lang.T("Faster as it warms."), 30, 80, starts0),
            FanFollows.Steady when turning.Count > 0 => new FanBand(FanBandKind.Set, Lang.T("A set speed"),
                range < 1 ? Lang.T($"About {FanCard.Rpm(turning.Average())} whatever the heat.") : Lang.T($"About {FanCard.Rpm(turning.Average())} whatever the heat, within {range:0}%."), turning.Min(), turning.Max()),
            FanFollows.Varies => new FanBand(FanBandKind.None, Lang.T("Its own curve"), Lang.T("Not clearly with your CPU or GPU."), 0, 1),
            FanFollows.Steady => new FanBand(FanBandKind.None, Lang.T("A set speed"), Lang.T("Whatever the heat."), 0, 1),
            _ => new FanBand(FanBandKind.None, Lang.T("Not known yet"), Lang.T("Needs an hour of turning."), 0, 1),
        };
        string notTurned = day && now ? Lang.T("Stood still today") : Lang.T("Stood still");
        var worked = speed.Where(x => minutes.TryGetValue(x.Key, out var m)
                && (onGpu ? m.GpuLoad >= LoadBands.GpuHeavyLoad : m.CpuLoad >= LoadBands.CpuHeavyLoad) && x.Value >= FanCard.MinSpinRpm).Select(x => x.Value).ToList();
        var four = new List<FanFact>
        {
            new(Lang.T("Stood still"), still, stillNote),
            new(Lang.T("Fastest"), facts?.Fastest is { } top0 ? FanCard.Rpm(top0.Rpm) : "—", facts?.Fastest is null ? notTurned : card.FastestLine),
            new(Lang.T("Average while spinning"), turning.Count > 0 ? FanCard.Rpm(turning.Average()) : "—", turning.Count > 0 ? Lang.T($"Over {Units.Duration(turning.Count * 60)} of turning") : notTurned),
            new(Lang.T("Under heavy load"), worked.Count >= 5 ? FanCard.Rpm(worked.Average()) : "—",
                worked.Count < 5 ? onGpu ? Lang.T("The GPU didn't work hard for long") : Lang.T("The CPU didn't work hard for long")
                : steady && Math.Abs(worked.Average() - turning.Average()) <= turning.Average() * 0.02 ? Lang.T("The same as at rest")
                : onGpu ? Lang.T("While the GPU worked hard") : Lang.T("While the CPU worked hard")),
        };
        // Its usual speed beside its range (a set speed and a fan that never stops had it as a fact).
        string usualLine = usualN == 0 || card.IsGpu && speed.Values.Any(v => v < FanCard.MinSpinRpm) ? ""
            : newSetting ? Lang.T($"usually {FanCard.Rpm(usual.Sum(d => d.RpmSum) / usualN)} since its setting changed on {changed:d MMM}")
            : Lang.T($"usually {FanCard.Rpm(usual.Sum(d => d.RpmSum) / usualN)}, the {UsualDays} days before");
        // A day stood still for most of it: the stretch is named on its chart.
        string stillLine = "";
        if (day && card.IsGpu && speed.Count > 0)
        {
            var inOrder = speed.OrderBy(x => x.Key).ToList();
            int first = inOrder.FindIndex(x => x.Value >= FanCard.MinSpinRpm);
            string chip = starts0 is double under ? Lang.T($", the GPU under {Units.TempShort(under)}") : "";
            if (first < 0) stillLine = (now ? Lang.T("Stood still all day so far") : Lang.T("Stood still all day")) + chip;
            else if (first > inOrder.Count * 0.7 && TimeUtil.FromUnix(inOrder[first].Key) is var started)
                stillLine = Lang.T($"Stood still until {TimeText.Time(started)}") + chip;
        }
        // Faster than its usual curve at the same heat: steady heavy minutes only, as the usual curve is made of.
        Core.Reports.FasterStretch? faster = null;
        if (!steady && line.Count >= 2)
        {
            var (gpuHard, cpuHard) = FanCurves.Steady(minutes.Values.OrderBy(m => m.Ts));
            faster = FanFaster.Find(speed.Where(x => (onGpu ? gpuHard : cpuHard).Contains(x.Key) && minutes.TryGetValue(x.Key, out var m) && (onGpu ? m.GpuTemp : m.CpuTemp) is not null)
                .Select(x => ((onGpu ? minutes[x.Key].GpuTemp : minutes[x.Key].CpuTemp)!.Value, x.Value)), [.. line.Select(p => (p.X, p.Y))]);
        }
        string chipName = onGpu ? "GPU" : "CPU";

        // Headings in the page's caption style (capitals).
        string firstLabel = card.IsGpu && follows == FanFollows.Gpu && silent is not null ? Lang.T("Starts spinning") : Lang.T("Follows");
        return new FanDetail(followsValue, followsNote, still, stillNote, thirdLabel, thirdValue, thirdNote,
            onGpu ? Lang.T("Speed at each GPU temperature") : Lang.T("Speed at each CPU temperature"), dots, tempBins, line, lineLabel, silent,
            card.IsGroup ? Lang.T("WHAT MAKES THEM SPIN") : Lang.T("WHAT MAKES IT SPIN"), rows, "", steady, bars)
        {
            Facts = [new(firstLabel, followsValue, followsNote), new(Lang.T("Stood still"), still, stillNote), new(thirdLabel, thirdValue, thirdNote), .. more],
            FollowsLabel = firstLabel,
            AverageRpm = turning.Count > 0 ? speed.Values.Average() : null,
            FastestRpm = facts?.Fastest?.Rpm,
            FastestWhen = card.FastestLine,
            Band = band,
            Four = four,
            UsualLine = usualLine,
            ChartHeight = day && card.IsGpu && turning.Count == 0 ? 170 : 200,
            StillLine = stillLine,
            CurveWaits = card.IsGpu && turning.Count == 0 && points.Count > 0 && starts0 is double past ? Lang.T($"The curve fills in once the GPU warms past {Units.TempShort(past)}.") : "",
            Faster = faster,
            FasterLine = faster is { } ft ? Lang.T($"Faster than usual at {Units.TempShort(ft.From)} to {Units.TempShort(ft.To)}, {FanCard.Rpm(ft.Rpm)} against {ft.Usual:N0}.") : "",
            DotsLabel = day ? now ? Lang.T("Today") : Lang.T("This day") : Lang.T("These days"),
            CurveSub = day && now ? Lang.T($"{chipName} temperature, today") : Lang.T($"{chipName} temperature"),
            SettingNote = changed > from ? Lang.T($"Its speed setting changed on {changed:ddd d MMM}. These are its speeds since then.") : "",
        };
    }

    /// <summary>
    /// A year's detail, from each day's totals (fan_day) and curves (fan_curve_day), never a year of minutes: its average
    /// and fastest, its speed each month, its speed at each temperature in games, the apps that made it spin, and (a fan on
    /// a curve) its speed at one temperature month by month, where a slower fan shows as the bars falling.
    /// </summary>
    internal static FanDetail YearOf(FanCard card, List<FanCurveDay> curveDays, List<FanDay> days, IReadOnlyDictionary<long, AppRow> apps,
        Core.Settings.RigsightSettings s, DateTime from, DateTime to)
    {
        var follows = card.Facts?.Follows ?? FanFollows.Unknown;
        bool steady = follows == FanFollows.Steady, onGpu = card.IsGpu || follows == FanFollows.Gpu;

        int n = days.Sum(d => d.RpmN);
        double? average = n > 0 ? days.Sum(d => d.RpmSum) / n : null;
        var top = days.Count > 0 ? days.MaxBy(d => d.RpmMax) : null;

        // The curve under load: each day's steps, gathered (half-degree dots are too fine for daily averages: a degree).
        var bins = curveDays.GroupBy(c => c.Temp).Select(g => (Temp: g.Key, N: g.Sum(c => c.N), Rpm: g.Sum(c => c.RpmSum) / g.Sum(c => c.N))).ToList();
        var dots = curveDays.GroupBy(c => (T: c.Temp + FanCurves.BinDegrees / 2.0, R: Math.Round(c.RpmSum / c.N / 25) * 25))
            .Select(g => new Controls.FanDot(g.Key.T, g.Key.R, g.Sum(c => c.N))).ToList();
        var tempBins = bins.OrderBy(b => b.Temp).Select(b => new Controls.FanTempBin(b.Temp, b.Rpm, b.N, null)).ToList();

        // What made it spin: the apps working its chip, by its speed with them (an hour of it at least).
        var candidates = curveDays.GroupBy(c => c.App).Where(g => g.Sum(c => c.N) >= 60 && apps.ContainsKey(g.Key))
            .Select(g => (Name: NameOf(apps[g.Key], s), Rpm: g.Sum(c => c.RpmSum) / g.Sum(c => c.N))).ToList();
        var ordered = steady ? [] : candidates.OrderByDescending(a => a.Rpm).Take(5).ToList();
        double topRpm = ordered.Select(a => a.Rpm).DefaultIfEmpty(1).Max();
        var rows = ordered.Select(a => new FanAppRow(a.Name, a.Rpm < FanCard.MinSpinRpm ? Lang.T("Still") : FanCard.Rpm(a.Rpm), topRpm > 0 ? 100 * a.Rpm / topRpm : 0, a.Rpm < topRpm * 0.25)).ToList();

        // Each month: its average and fastest.
        var months = Enumerable.Range(0, 12).Select(i => from.AddMonths(i)).Where(m => m < to).ToList();
        var bars = months.Select(m =>
        {
            var ofMonth = days.Where(d => TimeUtil.FromUnix(d.Day).Date >= m && TimeUtil.FromUnix(d.Day).Date < m.AddMonths(1)).ToList();
            int k = ofMonth.Sum(d => d.RpmN);
            return new Controls.FanDayBar(m, k > 0 ? ofMonth.Sum(d => d.RpmSum) / k : null, ofMonth.Count > 0 ? ofMonth.Max(d => d.RpmMax) : null);
        }).ToList();

        // The trend: its speed at the temperature it spent most time at (and a step either side), month by month.
        var trend = new List<Controls.FanDayBar>();
        string trendTitle = "", trendLabel = "";
        if (!steady && bins.Count > 0)
        {
            int at = bins.MaxBy(b => b.N).Temp;
            var near = curveDays.Where(c => Math.Abs(c.Temp - at) <= FanCurves.BinDegrees).ToList();
            trend = [.. months.Select(m =>
            {
                var ofMonth = near.Where(c => TimeUtil.FromUnix(c.Day).Date >= m && TimeUtil.FromUnix(c.Day).Date < m.AddMonths(1)).ToList();
                int k = ofMonth.Sum(c => c.N);
                return new Controls.FanDayBar(m, k >= 30 ? ofMonth.Sum(c => c.RpmSum) / k : null, null);
            })];
            string temp = Units.TempShort(at + FanCurves.BinDegrees / 2.0);
            trendTitle = Lang.T($"SPEED AT {temp} EACH MONTH");
            trendLabel = Lang.T($"At {temp}");
        }

        var (followsValue, followsNote) = follows switch
        {
            FanFollows.Gpu => (Lang.T("Your GPU's heat"), Lang.T("Faster as it warms")),
            FanFollows.Cpu => (Lang.T("Your CPU's heat"), Lang.T("Faster as it warms")),
            FanFollows.Steady => (Lang.T("A set speed"), average is double a ? Lang.T($"About {Units.Format(SensorKind.Fan, a)}, whatever the heat") : Lang.T("Whatever the heat")),
            FanFollows.Varies => (Lang.T("Its own curve"), Lang.T("Not clearly with your CPU or GPU")),
            _ => (Lang.T("Not known yet"), Lang.T("Needs an hour of turning")),
        };
        string fastestWhen = top is null ? "" : Lang.T($"On {TimeUtil.FromUnix(top.Day):ddd d MMM}");

        // Three more for a year: its average speed in games (the temperature it spent most time at), the days it has, and
        // how its speed at the same heat (a set speed: its speed) changed from the first month with data to the last.
        string Rpm(double? v) => FanCard.Rpm(v);
        var busiest = bins.Count > 0 ? bins.MaxBy(b => b.N) : default;
        var change = (steady ? bars : trend).Where(b => b.Average is not null).ToList();
        string changeValue = "—", changeNote = Lang.T("Needs two months of it");
        if (change.Count >= 2)
        {
            double pct = 100 * (change[^1].Average!.Value / change[0].Average!.Value - 1);
            changeValue = Math.Abs(pct) < 1 ? Lang.T("No change") : $"{(pct > 0 ? "+" : "−")}{Math.Abs(pct):0}%";
            changeNote = steady ? Lang.T($"Its speed, {change[0].Day:MMM} to {change[^1].Day:MMM}") : Lang.T($"At the same heat, {change[0].Day:MMM} to {change[^1].Day:MMM}");
        }
        var facts = new List<FanFact>
        {
            new(Lang.T("Follows"), followsValue, followsNote),
            new(Lang.T("Average"), average is double av2 ? Rpm(av2) : "—", Lang.T("Across every day of the 12 months")),
            new(Lang.T("Fastest"), top is null ? "—" : Rpm(top.RpmMax), fastestWhen),
            new(Lang.T("Under heavy load"), busiest.N > 0 ? Rpm(busiest.Rpm) : "—",
                busiest.N > 0 ? Lang.T($"Average at {Units.TempShort(busiest.Temp + FanCurves.BinDegrees / 2.0)}, where it spent most time") : Lang.T("No steady load")),
            new(Lang.T("Days recorded"), $"{days.Select(d => d.Day).Distinct().Count()}", Lang.T("Days with this fan's speeds")),
            new(Lang.T("Change over the 12 months"), changeValue, changeNote),
        };
        return new FanDetail(followsValue, followsNote, average is double av ? Units.Format(SensorKind.Fan, av) : "—", Lang.T("Across every day of the 12 months"),
            Lang.T("Fastest"), top is null ? "—" : Units.Format(SensorKind.Fan, top.RpmMax), fastestWhen,
            onGpu ? Lang.T("Speed at each GPU temperature in games") : Lang.T("Speed at each CPU temperature in games"), dots, tempBins, [], "", null,
            card.IsGroup ? Lang.T("WHAT MADE THEM SPIN") : Lang.T("WHAT MADE IT SPIN"), rows, "", steady, bars)
        {
            StillLabel = Lang.T("Average"),
            Band = new FanBand(follows switch { FanFollows.Gpu => FanBandKind.Gpu, FanFollows.Cpu => FanBandKind.Cpu, _ => FanBandKind.None }, followsValue, followsNote + ".", 30, 80),
            // The band says what it follows, so five are left: the days recorded are said under its average.
            Four = [facts[1] with { Note = Lang.T($"Over {facts[4].Value} days recorded") }, facts[2], facts[3], facts[5]],
            DotsLabel = Lang.T("These 12 months"),
            CurveSub = onGpu ? Lang.T("GPU temperature") : Lang.T("CPU temperature"),
            Facts = facts,
            Monthly = true,
            Trend = trend,
            TrendTitle = trendTitle,
            TrendLabel = trendLabel,
            AverageRpm = average,
            FastestRpm = top?.RpmMax,
            FastestWhen = fastestWhen,
        };
    }



    /// <param name="listen">Off for a page that's never shown: a card that followed its fans' names would live as long as they do.</param>
    private static FanCard NewCard(IReadOnlyList<SensorItem> fans, bool listen)
    {
        var card = new FanCard(fans);
        if (!listen) return card;
        foreach (var x in fans)
            x.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SensorItem.DisplayName)) card.Renamed(); };
        return card;
    }

    private static string NameOf(AppRow app, Core.Settings.RigsightSettings s) =>
        s.AppNames.TryGetValue(app.Exe, out var alias) ? alias : app.Name;

    private static Core.Settings.AppCategory CategoryOf(AppRow app, Core.Settings.RigsightSettings s) =>
        s.AppCategories.TryGetValue(app.Exe, out var c) ? c : app.Category;
}
