using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Reports;
using Rigsight.Core.Export;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>The Power page's facts for a period, with the names and paths of the apps it mentions.</summary>
public sealed record PowerPage(PowerReport Report, IReadOnlyDictionary<long, string> Names, IReadOnlyDictionary<long, string?> Paths)
{
    /// <summary>A day's minutes, where the period is hours; none otherwise.</summary>
    public IReadOnlyList<SystemMinute> Minutes { get; init; } = [];
}

/// <summary>A label and its value in "How the CPU and GPU ran".</summary>
public sealed record PowerFact(string Label, string Value);

/// <summary>An app in "What was in front": its time in front and the CPU and GPU energy in that time, with a bar against the first.</summary>
public sealed record PowerAppRow(string Name, string? Path, string Time, string Energy, double Share, string Tip);

/// <summary>A currency in the price box: "₹ INR" closed (<see cref="Short"/>), "₹ INR, Indian Rupee" in its list (<see cref="Text"/>).</summary>
public sealed record CurrencyChoice(string Code, string Text, string Short);

/// <summary>
/// The Power page (1.18.0, approved mock-up 2026-11-23, issue #12 asks 2 and 3 and the reporter's follow-up 2): where the
/// CPU's and GPU's power went over a period and how that changed. The headline is the CPU + GPU energy against the period
/// before with what changed in play time, then the chart, how the CPU and GPU ran, and the apps in front, with an optional
/// electricity price for an estimated cost. Never "PC energy": the rest of the PC isn't measured, and never an app's own
/// watts: the energy beside an app is the PC's in the time it was in front.
/// </summary>
public sealed partial class PowerViewModel : ObservableObject
{
    private readonly ReportService _reports;
    private readonly SettingsModel _settings;

    public LiveData Live { get; }

    public PowerViewModel(ReportService reports, LiveData live, SettingsModel settings)
    {
        _reports = reports;
        _settings = settings;
        Live = live;
        settings.Changed += () => { OnPropertyChanged(nameof(HasPrice)); RefreshCost(); };
    }

    // ── The period (rolling, as the other pages': the last 7 days, the last 30 days, the last 12 months) ──

    /// <summary>Opens on the last 7 days: a day's energy alone says little (the approved mock-up).</summary>
    [ObservableProperty] private ReportRange _unit = ReportRange.Week;
    [ObservableProperty] private DateTime _anchor = DateTime.Today;
    [ObservableProperty] private DateTime? _firstDay;
    [ObservableProperty] private DateTime _customFrom;
    [ObservableProperty] private DateTime _customTo;

    private (DateTime From, DateTime To) Period => PeriodPicker.Bounds(Unit, Anchor, CustomFrom, CustomTo);
    /// <summary>Drawn by the hour as lines: a day, or a custom range of 2 days or less.</summary>
    public bool IsDay => PowerReport.StepOf(PeriodOf(Unit), Period.From, Period.To) == PowerStep.Hour;
    public bool IncludesToday => Period.To > DateTime.Today;
    public string RangeNote => PeriodPicker.Span(Unit, Anchor, CustomFrom, CustomTo);

    private static PowerPeriod PeriodOf(ReportRange unit) => unit switch
    {
        ReportRange.Day => PowerPeriod.Day, ReportRange.Month => PowerPeriod.Month, ReportRange.Year => PowerPeriod.Year,
        ReportRange.Custom => PowerPeriod.Custom, _ => PowerPeriod.Week,
    };

    partial void OnUnitChanged(ReportRange value) { OnPropertyChanged(nameof(IsDay)); OnPropertyChanged(nameof(RangeNote)); if (!_quiet && (value != ReportRange.Custom || CustomTo > CustomFrom)) _ = RefreshAsync(); }
    partial void OnAnchorChanged(DateTime value) { OnPropertyChanged(nameof(RangeNote)); if (!_quiet) _ = RefreshAsync(); }
    partial void OnCustomFromChanged(DateTime value) => CustomChanged();
    partial void OnCustomToChanged(DateTime value) => CustomChanged();

    // A custom range (2026-11-24: every page that looks back has one): read once both ends are set.
    private void CustomChanged()
    {
        OnPropertyChanged(nameof(IsDay));
        OnPropertyChanged(nameof(RangeNote));
        if (!_quiet && Unit == ReportRange.Custom && CustomTo > CustomFrom) _ = RefreshAsync();
    }

    /// <summary>Shows a period picked elsewhere (Reports' Energy tile), a custom range as it was.</summary>
    public void ShowPeriod(ReportRange unit, DateTime anchor, DateTime customFrom = default, DateTime customTo = default)
    {
        if (unit == ReportRange.Custom)
        {
            if (customTo <= customFrom) { (Unit, Anchor) = (ReportRange.Week, anchor); return; }
            _quiet = true;
            (CustomFrom, CustomTo) = (customFrom, customTo);
            _quiet = false;
        }
        (Unit, Anchor) = (unit, anchor);
        if (unit == ReportRange.Custom) _ = RefreshAsync();
    }

    public void NewDay(DateTime was)
    {
        var anchor = PeriodPicker.AfterMidnight(Unit, Anchor, was, DateTime.Today);
        if (anchor != Anchor) { Anchor = anchor; return; }
        OnPropertyChanged(nameof(RangeNote));
        _ = RefreshAsync();
    }

    [ObservableProperty] private bool _isLoading;
    /// <summary>Read at least once: until then only the loader shows.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowLoading), nameof(ShowEmpty), nameof(ShowPage))] private bool _loaded;

    private PowerPage? _page;
    private int _load;

    public async Task RefreshAsync()
    {
        int id = ++_load;
        IsLoading = true;
        try
        {
            FirstDay ??= await _reports.FirstMinuteDayAsync();
            var period = PeriodOf(Unit);
            var (from, to) = Period;
            if (to <= from) return;
            var page = await _reports.PowerAsync(period, from, to);
            if (id != _load) return;
            _page = page;
            Fill();
            Loaded = true;
        }
        finally
        {
            if (id == _load) IsLoading = false;
        }
    }

    // ── What the page shows ──

    public bool ShowLoading => !Loaded;
    /// <summary>Nothing recorded in the period, or no part reporting its power: one plain line in place of the page.</summary>
    public bool ShowEmpty => Loaded && EmptyText.Length > 0;
    public bool ShowPage => Loaded && EmptyText.Length == 0;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(ShowPage))] private string _emptyText = "";
    [ObservableProperty] private string _emptyNote = "";

    [ObservableProperty] private string _headCaption = "";
    [ObservableProperty] private string _headNumber = "";
    [ObservableProperty] private string _perDay = "";
    [ObservableProperty] private string _cpuText = "";
    [ObservableProperty] private string _gpuText = "";
    [ObservableProperty] private bool _hasBothParts;
    [ObservableProperty] private string _notWhole = "";
    [ObservableProperty] private string _changeText = "";
    /// <summary>The time in games against the period before, a fact of its own (1.24): "5h 57m more time in games than the 7 days before."</summary>
    [ObservableProperty] private string _gamesChangeText = "";
    [ObservableProperty] private string _gameLine = "";
    [ObservableProperty] private bool _gameLineWarm;
    [ObservableProperty] private string _batteryLine = "";
    [ObservableProperty] private double _gamesShare;
    [ObservableProperty] private string _gamesText = "";
    [ObservableProperty] private string _otherText = "";
    [ObservableProperty] private bool _hasGames;

    [ObservableProperty] private IReadOnlyList<PowerSlot> _slots = [];
    [ObservableProperty] private string _chartTitle = "";
    [ObservableProperty] private bool _chartHasCpu;
    [ObservableProperty] private bool _chartHasGpu;

    [ObservableProperty] private IReadOnlyList<PowerFact> _cpuFacts = [];
    [ObservableProperty] private IReadOnlyList<PowerFact> _gpuFacts = [];
    [ObservableProperty] private string _cpuMissing = "";
    [ObservableProperty] private string _gpuMissing = "";

    [ObservableProperty] private IReadOnlyList<PowerAppRow> _apps = [];
    [ObservableProperty] private string _appsNote = "";
    public bool HasApps => Apps.Count > 0;
    partial void OnAppsChanged(IReadOnlyList<PowerAppRow> value) => OnPropertyChanged(nameof(HasApps));

    private string Missing(bool cpu) => cpu
        ? Live.StandardAccount ? Lang.T("CPU power needs admin rights on this PC.") : Lang.T("Your CPU doesn't report its power.")
        : Lang.T("Your GPU doesn't report its power.");

    private void Fill()
    {
        var page = _page;
        if (page is null) { EmptyText = Wording.NotRecorded; EmptyNote = ""; return; }
        var r = page.Report;
        string Name(long id) => page.Names.TryGetValue(id, out var n) ? n : "";
        if (r.Buckets.Count == 0)
        {
            EmptyText = IncludesToday ? Lang.T("Nothing measured yet") : Wording.NotRecorded;
            EmptyNote = "";
            return;
        }
        if (!r.HasAny)
        {
            EmptyText = Lang.T("Your CPU and GPU don't report their power on this PC.");
            EmptyNote = Lang.T("Their load, clocks and temperatures are still on Temperatures, and each app's CPU time on Processes.");
            return;
        }
        EmptyText = "";

        // The headline: the energy of the parts that report it, named as what it is.
        HeadCaption = r.HasCpu && r.HasGpu ? Lang.T("CPU + GPU ENERGY") : r.HasCpu ? Lang.T("CPU ENERGY") : Lang.T("GPU ENERGY");
        HeadNumber = PowerReport.KwhNumber(r.Wh);
        PerDay = r.Days > 1 ? Lang.T($"About {PowerReport.Kwh(r.Wh / r.Days)} a day") : "";
        HasBothParts = r.HasCpu && r.HasGpu;
        CpuText = r.CpuWh is double c ? Lang.T($"CPU {PowerReport.Kwh(c)}") : "";
        GpuText = r.GpuWh is double g ? Lang.T($"GPU {PowerReport.Kwh(g)}") : "";
        NotWhole = !r.HasGpu ? Lang.T("Your GPU doesn't report its power, so only the CPU is counted.")
            : !r.HasCpu ? (Live.StandardAccount ? Lang.T("CPU power needs admin rights on this PC, so only the GPU is counted.") : Lang.T("Your CPU doesn't report its power, so only the GPU is counted."))
            : Lang.T("The rest of the PC and the power supply aren't measured.");
        // Two plain facts, neither read as the cause of the other (1.24); a day keeps its usual weekday and what was played.
        (ChangeText, GamesChangeText) = r.Period == PowerPeriod.Day ? (r.Change, r.Reason) : (r.EnergyChange, r.GamesChange);
        GameLine = r.GameLine ?? "";
        GameLineWarm = r.GameLineWarm;
        BatteryLine = r.Parts.BatteryMinutes > 0 ? Lang.T($"On battery for {Units.Duration(r.Parts.BatteryMinutes * 60.0)} of it.") : "";
        HasGames = r.Parts.GameMinutes > 0 && r.Wh > 0;
        GamesShare = r.GamesPercent / 100.0;
        GamesText = Lang.T($"Games {r.GamesPercent}%");
        OtherText = Lang.T($"Everything else {100 - r.GamesPercent}%");
        RefreshCost();

        // The chart.
        ChartHasCpu = r.HasCpu;
        ChartHasGpu = r.HasGpu;
        ChartTitle = r.Step switch { PowerStep.Hour => r.Period == PowerPeriod.Day ? Lang.T("Power through the day") : Lang.T("Power each hour"), PowerStep.Month => Lang.T("Energy each month"), _ => Lang.T("Energy each day") };
        Slots = SlotsOf(r, Name);
        ShowLines();

        // How each part ran.
        CpuMissing = r.HasCpu ? "" : Missing(cpu: true);
        GpuMissing = r.HasGpu ? "" : Missing(cpu: false);
        var p = r.Parts;
        CpuFacts = r.HasCpu ?
        [
            new(Lang.T("Average"), PowerReport.Watts(p.Cpu.Average)),
            new(Lang.T("In games"), PowerReport.Watts(p.Cpu.InGames)),
            new(Lang.T("At low activity"), PowerReport.Watts(p.Cpu.AtRest)),
            new(Lang.T("Highest minute"), PowerReport.Watts(p.Cpu.Highest)),
            new(Lang.T("Average clock"), PowerReport.Clock(p.Cpu.Clock)),
            new(Lang.T("Time at heavy load"), PowerReport.Heavy(p.Cpu.HeavyMinutes)),
        ] : [];
        GpuFacts = r.HasGpu ?
        [
            new(Lang.T("Average"), PowerReport.Watts(p.Gpu.Average)),
            new(Lang.T("In games"), PowerReport.Watts(p.Gpu.InGames)),
            new(Lang.T("At low activity"), PowerReport.Watts(p.Gpu.AtRest)),
            new(Lang.T("Highest minute"), PowerReport.Watts(p.Gpu.Highest)),
            new(Lang.T("Clock in games"), PowerReport.Clock(p.Gpu.Clock)),
            new(Lang.T("Time at heavy load"), PowerReport.Heavy(p.Gpu.HeavyMinutes)),
        ] : [];

        // The apps in front, the most energy first.
        double top = r.Apps.Count > 0 ? Math.Max(1, r.Apps[0].Wh) : 1;
        Apps = [.. r.Apps.Where(a => a.Wh >= 5 && Name(a.App).Length > 0).Take(30).Select(a =>
        {
            string time = Units.Duration(a.Minutes * 60.0);
            string energy = PowerReport.Kwh(a.Wh);
            return new PowerAppRow(Name(a.App), page.Paths.GetValueOrDefault(a.App), a.IsGame ? Lang.T($"{time} played") : Lang.T($"{time} in front"), energy,
                Math.Clamp(a.Wh / top, 0.02, 1),
                Lang.T($"The CPU and GPU used {energy} in the {time} {Name(a.App)} was in front. Anything else running at the same time counts too."));
        })];
        FillBattery(r.Battery, page);
        AppsNote = r.HasCpu && r.HasGpu ? Lang.T("The CPU + GPU energy in the time each app was in front, not what the app itself drew.")
            : r.HasCpu ? Lang.T("The CPU energy in the time each app was in front, not what the app itself drew.")
            : Lang.T("The GPU energy in the time each app was in front, not what the app itself drew.");
    }

    /// <summary>A day's watts: its minutes, the CPU's and the GPU's line (bars of kWh are days and months).</summary>
    [ObservableProperty] private ReadingData? _lines;
    [ObservableProperty] private IReadOnlyList<LegendItem> _legend = [];

    private void ShowLines()
    {
        if (_page is not { } page) return;
        var r = page.Report;
        bool hours = r.Step == PowerStep.Hour;
        var legend = new List<LegendItem>();
        void Add(bool has, string name, string ink, double? average, double? highest, double? wh)
        {
            if (!has) return;
            string figure = !hours ? wh is double w ? PowerReport.Kwh(w) : "" : average is not double a ? "" : ReadingStat.Words(PowerReport.Watts(a), ReadingStat.Average);
            legend.Add(new(name, figure, ink));
        }
        Add(r.HasCpu, "CPU", "CpuBrush", r.Parts.Cpu.Average, r.Parts.Cpu.Highest, r.CpuWh);
        Add(r.HasGpu, "GPU", "GpuBrush", r.Parts.Gpu.Average, r.Parts.Gpu.Highest, r.GpuWh);
        Legend = legend;
        if (!hours) { Lines = null; return; }

        double Unix(DateTime t) => TimeUtil.ToUnix(t);
        List<ReadingPoint> Points(Func<SystemMinute, double?> pick) => [.. page.Minutes.Where(m => pick(m) is not null).Select(m => new ReadingPoint(m.Ts + 30, pick(m)!.Value))];
        var lines = new List<ChartReading>();
        if (r.HasCpu) lines.Add(new("CpuBrush", Points(m => m.CpuPower)));
        if (r.HasGpu) lines.Add(new("GpuBrush", Points(m => m.GpuPower)));
        Lines = new ReadingData
        {
            Lines = lines, From = Unix(r.From), To = Unix(r.To), Gap = 150,
            Scale = ReadingScale.FromZero(lines.SelectMany(l => l.Points).Select(p => p.Value), v => v == 0 ? "0" : $"{v:0} W"),
            Ticks = ReadingChart.HourTicks(r.From, r.To, Unix),
            // By the point with the guide line (2026-12-02: an hour lit with its two averages was a weak hover).
            PointTip = at => MinuteTip(page, (long)at - 30),
            Key = (r.From, r.To),
        };
    }

    /// <summary>
    /// A minute's hover on a day's watts: what was in front, the CPU and GPU together and each one's share, the energy of
    /// that clock hour up to the minute, how busy the CPU was, and the minute against the day's average.
    /// </summary>
    private static RichTip MinuteTip(PowerPage page, long ts)
    {
        var minutes = page.Minutes;
        var m = minutes.FirstOrDefault(x => x.Ts == ts);
        var when = TimeUtil.FromUnix(ts);
        string time = TimeText.At(when, "h:mm tt");
        string title = when.Date == DateTime.Today ? Lang.T($"Today, {time}") : Lang.T($"{when.ToString("ddd d MMM", CultureInfo.CurrentCulture)}, {time}");
        if (m is null) return new RichTip(title) { Big = Wording.NotRecorded };
        string app = m.FgApp is long id && page.Names.TryGetValue(id, out var n) ? n : "";
        RichIcon? icon = app.Length == 0 ? null : IconCache.Get(page.Paths.GetValueOrDefault(m.FgApp!.Value)) is { } img ? new RichIcon(Image: img) : new RichIcon(Letter: app[..1].ToUpperInvariant());
        static double Both(SystemMinute x) => (x.CpuPower ?? 0) + (x.GpuPower ?? 0);
        double total = Both(m);
        Brush cpu = ChartPaint.CpuBrush, gpu = ChartPaint.Brush(ChartPaint.Gpu);
        var rows = new List<RichRow>();
        var split = new List<(Brush, double)>();
        string Share(double w) => total > 0 ? Lang.T($"{Math.Round(w / total * 100):0}% of it") : "";
        bool two = m.CpuPower is not null && m.GpuPower is not null;
        if (m.GpuPower is double g) { rows.Add(new RichRow(gpu, "GPU", PowerReport.Watts(g), two ? Share(g) : null)); split.Add((gpu, g)); }
        if (m.CpuPower is double c) { rows.Add(new RichRow(cpu, "CPU", PowerReport.Watts(c), two ? Share(c) : null)); split.Add((cpu, c)); }
        // The clock hour's energy up to this minute (each minute's watts for a minute).
        long hour = ts - ((ts % 3600) + 3600) % 3600;
        double wh = minutes.Where(x => x.Ts >= hour && x.Ts <= ts).Sum(x => Both(x) / 60);
        var facts = new List<RichFact> { new(Lang.T("This hour so far"), PowerReport.Kwh(wh)) };
        if (m.CpuLoad is double load) facts.Add(new RichFact(Lang.T("CPU load"), $"{Math.Round(load):0}%"));
        var recorded = minutes.Where(x => x.CpuPower is not null || x.GpuPower is not null).ToList();
        double average = recorded.Count > 0 ? recorded.Average(Both) : 0, diff = total - average;
        string against = recorded.Count == 0 ? "" : Math.Abs(diff) < 5 ? Lang.T($"About the day's average of {PowerReport.Watts(average)}")
            : diff > 0 ? Lang.T($"{PowerReport.Watts(diff)} more than the day's average of {PowerReport.Watts(average)}")
            : Lang.T($"{PowerReport.Watts(-diff)} less than the day's average of {PowerReport.Watts(average)}");
        return new RichTip(title)
        {
            Sub = app.Length > 0 ? Lang.T($"{app} in front") : Lang.T("Nothing in front"),
            SubIcon = icon,
            Big = PowerReport.Watts(total),
            BigWord = two ? Lang.T("CPU and GPU together") : m.CpuPower is not null ? "CPU" : "GPU",
            Split = split.Count > 1 ? split : [],
            Rows = rows,
            Facts = facts,
            Aside = against.Length > 0 ? against : null,
        };
    }

    /// <summary>Every slot of the period (hours of a day, days, months), the ones not recorded empty, with its hover lines.</summary>
    private List<PowerSlot> SlotsOf(PowerReport r, Func<long, string> name)
    {
        var slots = new List<PowerSlot>();
        var byStart = r.Buckets.ToDictionary(b => TimeUtil.FromUnix(b.Start));
        var price = Price();
        var paths = _page?.Paths ?? new Dictionary<long, string?>();
        var games = r.Apps.Where(a => a.IsGame).Select(a => a.App).ToHashSet();
        if (r.Step == PowerStep.Day) IconCache.Warm(r.Buckets.SelectMany(b => b.Apps ?? []).Select(a => paths.GetValueOrDefault(a.App)).Distinct());
        IEnumerable<DateTime> starts = r.Step switch
        {
            PowerStep.Hour => Enumerable.Range(0, (int)Math.Ceiling((r.To - r.From).TotalHours)).Select(h => r.From.AddHours(h)),
            PowerStep.Month => Months(r.From, r.To),
            _ => Enumerable.Range(0, (int)Math.Ceiling((r.To - r.From.Date).TotalDays)).Select(d => r.From.Date.AddDays(d)),
        };

        // A year's months, or a long custom range's (from the month it starts in).
        static IEnumerable<DateTime> Months(DateTime from, DateTime to)
        {
            for (var m = new DateTime(from.Year, from.Month, 1); m < to; m = m.AddMonths(1)) yield return m;
        }
        var list = starts.ToList();
        for (int i = 0; i < list.Count; i++)
        {
            var at = list[i];
            byStart.TryGetValue(at, out var b);
            // About eight labels however long it is (a custom range can be any length).
            int every = Math.Max(1, (int)Math.Ceiling(list.Count / 8.0));
            string axis = (r.Step, r.Period) switch
            {
                (PowerStep.Hour, PowerPeriod.Day) => i % 3 == 0 ? TimeText.At(at, "h tt") : "",
                (PowerStep.Hour, _) => i % every == 0 ? (at.Hour == 0 || i == 0 ? at.ToString("ddd", CultureInfo.CurrentCulture) + " " : "") + TimeText.At(at, "h tt") : "",
                (PowerStep.Day, PowerPeriod.Week) => at.ToString("ddd d", CultureInfo.CurrentCulture),
                (PowerStep.Day, PowerPeriod.Month) => i % 5 == 0 ? at.ToString("d MMM", CultureInfo.CurrentCulture) : "",
                (PowerStep.Day, _) => i % every == 0 ? at.ToString("d MMM", CultureInfo.CurrentCulture) : "",
                _ => list.Count <= 12 || i % every == 0 ? at.ToString("MMM", CultureInfo.CurrentCulture) : "",
            };
            string title = r.Step switch
            {
                PowerStep.Hour => r.Period == PowerPeriod.Day ? TimeText.At(at, "h tt") : TimeText.At(at, "ddd d MMM, h tt"),
                PowerStep.Month => TimeText.At(at, "MMMM yyyy"),
                _ => at.ToString("ddd d MMM", CultureInfo.CurrentCulture),
            };
            var lines = new List<string>();
            double? cpu = null, gpu = null;
            if (b is null || b.Minutes == 0) lines.Add(Wording.NotRecorded);
            else if (r.Step == PowerStep.Hour)
            {
                // An hour: its average watts (the energy over the minutes recorded, as watts).
                cpu = b.CpuWh is double c ? c * 60 / b.Minutes : null;
                gpu = b.GpuWh is double g ? g * 60 / b.Minutes : null;
                if (cpu is double cw) lines.Add(Lang.T($"CPU average {PowerReport.Watts(cw)}"));
                if (gpu is double gw) lines.Add(Lang.T($"GPU average {PowerReport.Watts(gw)}"));
                lines.Add(b.TopApp is long app && name(app).Length > 0 ? Lang.T($"{name(app)} in front") : Lang.T("Nothing in front"));
            }
            else
            {
                cpu = b.CpuWh is double c ? c / 1000 : null;
                gpu = b.GpuWh is double g ? g / 1000 : null;
                if (b.CpuWh is double cw) lines.Add(Lang.T($"CPU {PowerReport.Kwh(cw)}"));
                if (b.GpuWh is double gw) lines.Add(Lang.T($"GPU {PowerReport.Kwh(gw)}"));
                if (b.CpuWh is not null && b.GpuWh is not null) lines.Add(Lang.T($"{PowerReport.Kwh(b.Wh)} together"));
                if (price is var (perKwh, code)) lines.Add(Lang.T($"About {Money.Format(b.Wh / 1000 * perKwh, code)}"));
                if (b.TopApp is long app && name(app).Length > 0) lines.Add(Lang.T($"Most of it with {name(app)} in front"));
            }
            // A day's own hover (1.22.0): its parts, its usual weekday, its cost and the apps in front with their icons. An
            // hour's and a month's since 1.24, and a stretch not recorded says so in the same box.
            Func<RichTip>? rich = at > DateTime.Now ? () => new RichTip(title) { Sub = Lang.T("Still to come") }
                : b is not { Minutes: > 0 } some ? () => new RichTip(title) { Big = Wording.NotRecorded }
                : r.Step == PowerStep.Day ? () => DayTip(r, some, at, name, paths, games, Price())
                : () => StretchTip(r, some, title, name, paths, Price());
            slots.Add(new PowerSlot(axis, title, cpu, gpu, lines, rich));
        }
        return slots;
    }

    /// <summary>
    /// A day's hover (the approved mock-up's Energy each day): the day and its time in games, its energy big, the CPU and
    /// the GPU in their colours with their share of the day, against the usual for its weekday, its estimated cost, and
    /// the apps in front with their own icons. No click line: a click on a day opens nothing.
    /// </summary>
    private static RichTip DayTip(PowerReport r, PowerBucket b, DateTime day, Func<long, string> name, IReadOnlyDictionary<long, string?> paths,
        IReadOnlySet<long> games, (double PerKwh, string Code)? price)
    {
        var f = PowerDayHover.Of(b, day, r.DayUsualWh.TryGetValue(day.Date, out double usual) ? usual : null, DateTime.Now, games, price);
        Brush cpu = ChartPaint.CpuBrush, gpu = ChartPaint.Brush(ChartPaint.Gpu);
        var split = new List<(Brush, double)>();
        var rows = new List<RichRow>();
        if (f.Cpu is { } c) { split.Add((cpu, c.Wh)); rows.Add(new RichRow(cpu, "CPU", PowerReport.Kwh(c.Wh), Lang.T($"{c.Percent}% of the day"))); }
        if (f.Gpu is { } g) { split.Add((gpu, g.Wh)); rows.Add(new RichRow(gpu, "GPU", PowerReport.Kwh(g.Wh), Lang.T($"{g.Percent}% of the day"))); }
        var facts = new List<RichFact>();
        if (f.AgainstLabel is { } label && f.Against is { } against) facts.Add(new RichFact(label, against));
        if (f.Cost is { } cost) facts.Add(new RichFact(Lang.T("Estimated cost"), cost));
        var apps = f.Apps.Where(a => name(a.App).Length > 0).Select(a =>
        {
            string n = name(a.App);
            var icon = IconCache.Get(paths.GetValueOrDefault(a.App)) is { } img ? new RichIcon(Image: img) : new RichIcon(Letter: n[..1].ToUpperInvariant());
            return new RichItem(icon, n, PowerReport.Kwh(a.Wh));
        }).ToList();
        return new RichTip(f.Title)
        {
            Sub = f.Sub,
            Big = f.Big,
            BigWord = f.BigWord,
            Split = split.Count > 1 ? split : [],
            Rows = rows,
            Facts = facts,
            // The day's own energy in each app's time in front, not what the app drew: said in the heading, as the Apps list's note says it.
            Notes = apps.Count > 0 ? [new RichNote(Lang.T("While each was in front"), apps)] : [],
            Foot = r.AverageDayWh is double average ? Lang.T($"{PowerReport.Kwh(average)} a day on average {InPeriod(r)}") : null,
        };
    }

    /// <summary>"in the last 7 days" for a period up to now; a past or a custom one is only "in this period".</summary>
    private static string InPeriod(PowerReport r) => r.To <= DateTime.Today ? Lang.T("in this period") : r.Period switch
    {
        PowerPeriod.Week => Lang.T("in the last 7 days"),
        PowerPeriod.Month => Lang.T("in the last 30 days"),
        PowerPeriod.Year => Lang.T("in the last 12 months"),
        _ => Lang.T("in this period"),
    };

    /// <summary>An hour's hover (the average watts of each part) or a month's (their energy, the cost), with the app in front for most of it.</summary>
    private static RichTip StretchTip(PowerReport r, PowerBucket b, string title, Func<long, string> name, IReadOnlyDictionary<long, string?> paths, (double PerKwh, string Code)? price)
    {
        bool hour = r.Step == PowerStep.Hour;
        Brush cpu = ChartPaint.CpuBrush, gpu = ChartPaint.Brush(ChartPaint.Gpu);
        var rows = new List<RichRow>();
        var split = new List<(Brush, double)>();
        string Of(double wh) => hour ? PowerReport.Watts(wh * 60 / b.Minutes) : PowerReport.Kwh(wh);
        if (b.CpuWh is double c) { rows.Add(new RichRow(cpu, "CPU", Of(c), hour ? Lang.T("average") : null)); split.Add((cpu, c)); }
        if (b.GpuWh is double g) { rows.Add(new RichRow(gpu, "GPU", Of(g), hour ? Lang.T("average") : null)); split.Add((gpu, g)); }
        string top = b.TopApp is long id ? name(id) : "";
        RichIcon? icon = top.Length == 0 ? null : IconCache.Get(paths.GetValueOrDefault(b.TopApp!.Value)) is { } img ? new RichIcon(Image: img) : new RichIcon(Letter: top[..1].ToUpperInvariant());
        return new RichTip(title)
        {
            Sub = top.Length == 0 ? Lang.T("Nothing in front") : hour ? Lang.T($"{top} in front") : Lang.T($"Most of it with {top} in front"),
            SubIcon = icon,
            Big = hour ? "" : PowerReport.Kwh(b.Wh),
            BigWord = hour ? "" : b.CpuWh is not null && b.GpuWh is not null ? Lang.T("CPU and GPU") : b.CpuWh is not null ? "CPU" : "GPU",
            Split = !hour && split.Count > 1 ? split : [],
            Rows = rows,
            Facts = !hour && price is var (perKwh, code) ? [new RichFact(Lang.T("Estimated cost"), Money.Format(b.Wh / 1000 * perKwh, code))] : [],
        };
    }

    // ── On battery (1.24, laptops) ──

    /// <summary>The period has time on the battery: a PC without one, or never off its charger, has no card.</summary>
    [ObservableProperty] private bool _hasBattery;
    [ObservableProperty] private string _batteryTime = "";
    [ObservableProperty] private string _batteryTimes = "";
    [ObservableProperty] private string _batteryAverage = "";
    [ObservableProperty] private string _batteryAverageNote = "";
    [ObservableProperty] private string _batteryHighest = "";
    [ObservableProperty] private string _batteryHighestNote = "";
    [ObservableProperty] private string _batteryLowest = "";
    [ObservableProperty] private string _batteryLowestNote = "";
    [ObservableProperty] private string _batteryCaption = "";
    [ObservableProperty] private bool _batteryHasDraw;
    [ObservableProperty] private bool _batteryNoDraw;
    [ObservableProperty] private bool _batterySeveral;
    [ObservableProperty] private IReadOnlyList<BatteryStretch> _batteryStretches = [];
    /// <summary>A minute's hover on the battery's chart.</summary>
    public Func<BatteryStretch, BatteryMinute, RichTip>? BatteryTip { get; private set; }

    private void FillBattery(BatteryUse use, PowerPage page)
    {
        HasBattery = use.Any;
        if (!use.Any) { BatteryStretches = []; return; }
        string Name(long? id) => id is long i && page.Names.TryGetValue(i, out var n) ? n : "";
        static string Day(long ts) => TimeUtil.FromUnix(ts).ToString("ddd d MMM", CultureInfo.CurrentCulture);
        static string Time(long ts) => TimeText.At(TimeUtil.FromUnix(ts), "h:mm tt");
        BatteryTime = Units.Duration(use.Minutes * 60.0);
        BatteryTimes = use.Stretches.Count == 1 ? Lang.T("Once") : Lang.T($"{use.Stretches.Count} times");
        BatteryHasDraw = use.HasDraw;
        BatteryNoDraw = !use.HasDraw;
        BatteryAverage = use.AverageDraw is double avg ? PowerReport.Watts(avg) : "—";
        BatteryAverageNote = use.HasDraw ? Lang.T("While on battery") : Wording.NotRecorded;
        if (use.Highest is { } high)
        {
            BatteryHighest = PowerReport.Watts(high.Draw);
            BatteryHighestNote = Name(high.App) is { Length: > 0 } front ? Lang.T($"{Day(high.Ts)}, {front} in front") : Lang.T($"{Day(high.Ts)}, {Time(high.Ts)}");
        }
        else (BatteryHighest, BatteryHighestNote) = ("—", Wording.NotRecorded);
        if (use.Lowest is { } low) (BatteryLowest, BatteryLowestNote) = ($"{low.Level}%", Lang.T($"{Day(low.Ts)}, {Time(low.Ts)}"));
        var drawn = use.Drawn;
        BatterySeveral = drawn.Zip(drawn.Skip(1)).Any(p => p.First.ChargedBefore(p.Second)); // the bolt's key, where one is drawn
        BatteryCaption = drawn.Count < use.Stretches.Count ? Lang.T($"The latest {drawn.Count} of {use.Stretches.Count} times on battery, side by side") : Lang.T("Only the time on battery, side by side");
        BatteryTip = (s, m) =>
        {
            string app = Name(m.App);
            RichIcon? icon = app.Length == 0 ? null : IconCache.Get(page.Paths.GetValueOrDefault(m.App!.Value)) is { } img ? new RichIcon(Image: img) : new RichIcon(Letter: app[..1].ToUpperInvariant());
            var facts = new List<RichFact>();
            if (m.Draw is double w) facts.Add(new RichFact(Lang.T("Draw"), PowerReport.Watts(w)));
            facts.Add(new RichFact(Lang.T("This stretch"), Lang.T($"{s.Start}% to {s.End}% in {Units.Duration(s.Length * 60.0)}")));
            return new RichTip(Lang.T($"{Day(m.Ts)}, {Time(m.Ts)}"))
            {
                Sub = app.Length > 0 ? Lang.T($"{app} in front") : Lang.T("Nothing in front"),
                SubIcon = icon,
                Big = $"{m.Level}%",
                BigWord = Lang.T("battery level"),
                Facts = facts,
                Foot = Lang.T($"On battery from {TimeText.At(s.From, "h:mm tt")} to {TimeText.At(s.To, "h:mm tt")}"),
            };
        };
        OnPropertyChanged(nameof(BatteryTip));
        BatteryStretches = drawn;
    }

    // ── The electricity price (one price a kWh, for every hour and every day shown) ──

    private (double PerKwh, string Code)? Price() =>
        _settings.Current.Power is { PricePerKwh: double p and > 0 } s ? (p, s.Currency ?? Money.HomeCurrency()) : null;

    public bool HasPrice => Price() is not null;

    [ObservableProperty] private string _costText = "";
    [ObservableProperty] private string _priceText = "";

    private void RefreshCost()
    {
        OnPropertyChanged(nameof(HasPrice));
        if (Price() is not var (perKwh, code) || _page is null) { CostText = ""; PriceText = ""; return; }
        CostText = Lang.T($"Estimated cost {Money.Format(_page.Report.Wh / 1000 * perKwh, code)}");
        PriceText = Lang.T($"{Money.Price(perKwh, code)} per kWh");
        if (_page.Report.Buckets.Count > 0)
        {
            Slots = SlotsOf(_page.Report, id => _page.Names.TryGetValue(id, out var n) ? n : "");
            ShowLines();
        }
    }

    /// <summary>The price's box is open, floating under its line (from "Add your electricity price" or Change).</summary>
    [ObservableProperty] private bool _priceOpen;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanSavePrice), nameof(PriceNote))] private string _priceInput = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PriceNote))] private CurrencyChoice? _currency;

    private IReadOnlyList<CurrencyChoice>? _currencies;

    /// <summary>Every currency, the home location's first (India: the rupee), then by code.</summary>
    public IReadOnlyList<CurrencyChoice> Currencies => _currencies ??= MakeCurrencies();

    private static List<CurrencyChoice> MakeCurrencies()
    {
        string home = Money.HomeCurrency();
        return [.. Money.Currencies().OrderBy(c => c.Code == home ? 0 : 1).ThenBy(c => c.Code, StringComparer.Ordinal)
            .Select(c => new CurrencyChoice(c.Code, $"{Money.Short(c.Code)}, {c.Name}", Money.Short(c.Code)))];
    }

    /// <summary>A price that reads as a positive number in the number format in use (or with a point).</summary>
    public bool CanSavePrice => ParsePrice(PriceInput) is not null;

    /// <summary>How what's typed was read and what the period comes to, before Save (1.24); or what to type.</summary>
    public string PriceNote
    {
        get
        {
            string such = 0.25.ToString("0.00", CultureInfo.CurrentCulture);
            if (PriceInput.Trim().Length == 0) return Lang.T($"The price of one kWh, such as {such}.");
            if (ParsePrice(PriceInput) is not double price) return Lang.T($"Not a price RigSight can read. Type only the number, such as {such}.");
            string code = Currency?.Code ?? Money.HomeCurrency(), money = Money.Price(price, code);
            string read = IsUnclear(PriceInput) ? Lang.T($"Read as {money} per kWh, going by your Windows number format.") : Lang.T($"Read as {money} per kWh.");
            if (_page?.Report is not { HasAny: true } r) return read;
            string total = Money.Format(r.Wh / 1000 * price, code);
            string comes = r.To <= DateTime.Today ? Lang.T($"This period comes to about {total}.") : r.Period switch
            {
                PowerPeriod.Day => Lang.T($"Today comes to about {total} so far."),
                PowerPeriod.Week => Lang.T($"The last 7 days come to about {total}."),
                PowerPeriod.Month => Lang.T($"The last 30 days come to about {total}."),
                PowerPeriod.Year => Lang.T($"The last 12 months come to about {total}."),
                _ => Lang.T($"This period comes to about {total}."),
            };
            return read + " " + comes;
        }
    }

    /// <summary>One mark with exactly three digits after it ("1.444"): either a thousands mark or a decimal one, read as Windows' number format has it.</summary>
    internal static bool IsUnclear(string text)
    {
        text = text.Trim();
        int mark = text.IndexOfAny(['.', ',']);
        return mark > 0 && text.LastIndexOfAny(['.', ',']) == mark && text.Length - mark - 1 == 3;
    }

    internal static double? ParsePrice(string text) => ParsePrice(text, CultureInfo.CurrentCulture);

    /// <summary>
    /// A price per kWh, typed with either decimal mark: "0.25" and "0,25" are both a quarter, whatever the number format.
    /// Parsing with the format's own rules read the other mark as a thousands mark ("0.25" became 25 on German settings),
    /// so a mark only counts as thousands where it really groups them: the format's own group mark, followed by groups of
    /// three digits, with no other mark after them ("1.500" on German settings, "1,500" on English).
    /// </summary>
    internal static double? ParsePrice(string text, CultureInfo culture)
    {
        text = text.Trim().Replace(" ", "").Replace(" ", "").Replace(" ", "");
        if (text.Length == 0 || text.Count(c => c is '.' or ',') == 0)
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double whole) && whole > 0 && whole < 100_000 ? whole : null;
        string group = culture.NumberFormat.NumberGroupSeparator;
        int lastMark = text.LastIndexOfAny(['.', ',']);
        string intPart = text[..lastMark];
        bool grouped = group.Length == 1 && text[lastMark] == group[0] && text.Length - lastMark - 1 == 3
            && intPart.Split(group[0]).All(g => g.Length is >= 1 and <= 3 && g.All(char.IsDigit)) && !intPart.StartsWith('0')
            && !intPart.Contains(group[0] == '.' ? ',' : '.');
        string plain = grouped
            ? text.Replace(group, "")
            : intPart.Replace(".", "").Replace(",", "") + "." + text[(lastMark + 1)..];
        return double.TryParse(plain, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0 && v < 100_000 ? v : null;
    }

    [RelayCommand]
    private void OpenPrice()
    {
        var s = _settings.Current.Power;
        PriceInput = s.PricePerKwh is double p ? p.ToString("0.####", CultureInfo.CurrentCulture) : "";
        string code = s.Currency ?? Money.HomeCurrency();
        Currency = Currencies.FirstOrDefault(c => c.Code == code) ?? Currencies.FirstOrDefault();
        PriceOpen = true;
    }

    [RelayCommand] private void CancelPrice() => PriceOpen = false;

    [RelayCommand]
    private void SavePrice()
    {
        if (ParsePrice(PriceInput) is not double price) return;
        string code = Currency?.Code ?? Money.HomeCurrency();
        _settings.Update(s => { s.Power.PricePerKwh = price; s.Power.Currency = code; });
        Log.Write("power", $"Electricity price set to {price} {code} a kWh");
        PriceOpen = false;
        RefreshCost();
    }

    /// <summary>Remove price: only a setting, so it asks nothing; the page goes back to "Add your electricity price".</summary>
    [RelayCommand]
    private void RemovePrice()
    {
        _settings.Update(s => { s.Power.PricePerKwh = null; s.Power.Currency = null; });
        Log.Write("power", "Electricity price removed");
        PriceOpen = false;
        RefreshCost();
    }

    // ── Export ──

    /// <summary>The summary for a period other than the one on screen, worked out by a page of its own that's never shown.</summary>
    internal static async Task<List<FactRow>> SummaryAsync(ReportService reports, LiveData live, SettingsModel settings, ReportRange unit, DateTime anchor)
    {
        var page = new PowerViewModel(reports, live, settings) { _quiet = true };
        (page.Unit, page.Anchor) = (unit, anchor);
        page._quiet = false;
        await page.RefreshAsync();
        return page.SummaryFacts();
    }

    // Set while a page that's never shown is given its period (see SummaryAsync): one read, not one per step.
    private bool _quiet;

    /// <summary>The page's figures as facts (the Export box's summary).</summary>
    internal List<FactRow> SummaryFacts()
    {
        if (_page?.Report is not { HasAny: true } r) return [new(Lang.T("Energy"), Wording.NotRecorded, "")];
        var facts = new List<FactRow> { new(HeadCaption, PowerReport.Kwh(r.Wh), ChangeText) };
        if (r.CpuWh is double c) facts.Add(new(Lang.T("CPU"), PowerReport.Kwh(c), ""));
        if (r.GpuWh is double g) facts.Add(new(Lang.T("GPU"), PowerReport.Kwh(g), ""));
        if (HasGames) facts.Add(new(Lang.T("Games"), $"{r.GamesPercent}%", ""));
        if (CostText.Length > 0) facts.Add(new(Lang.T("Estimated cost"), CostText, PriceText));
        foreach (var a in Apps.Take(10)) facts.Add(new(a.Name, a.Energy, a.Time));
        return facts;
    }
}
