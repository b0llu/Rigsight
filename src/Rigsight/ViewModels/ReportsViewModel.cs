using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Converters;
using Rigsight.Core;
using Rigsight.Core.Reports;
using Rigsight.Models;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>One "hot moment" row on the Reports page.</summary>
public sealed record PeakRow(string Label, string Value, string When, string? App, Brush Brush);

public sealed partial class ReportsViewModel(ReportService reports) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDay), nameof(IsMultiDay), nameof(IsYear), nameof(BarsTitle), nameof(BarsTitleShown), nameof(TempsTitle), nameof(InsightsTitle))]
    private ReportRange _range = ReportRange.Day;

    [ObservableProperty] private DateTime _anchor = DateTime.Today;

    /// <summary>A custom range's start and end (whole hours), when <see cref="Range"/> is Custom.</summary>
    [ObservableProperty] private DateTime _customFrom;
    [ObservableProperty] private DateTime _customTo;

    /// <summary>The first day with any history (the period picker starts there).</summary>
    [ObservableProperty] private DateTime? _firstDay;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(ReportAsk), nameof(ReportAskText), nameof(Subtitle), nameof(TimelineEnd), nameof(Insights), nameof(Peaks), nameof(TopSessions), nameof(HasData), nameof(ShowEmpty), nameof(ShowData),
        nameof(MaxActive), nameof(BackgroundOnlyCount), nameof(BackgroundToggleText), nameof(CoverageNote), nameof(InsightsTitle))]
    private Report? _report;

    [ObservableProperty] private bool _isLoading;

    [ObservableProperty] private bool _showBackgroundApps;

    // The report is read again on every visit and every minute, and most of it comes back the same: lists that say
    // the same stay the ones the page has, so their rows aren't built again (see Kept).
    partial void OnReportChanged(Report? value)
    {
        SyncApps();
        // The minute's new figures: the same kind stays picked, with its new time (another period picks none, see LoadAsync).
        if (PickedKind is { } picked) PickedKind = SplitOf(value).FirstOrDefault(p => p.Name == picked.Name);
        foreach (var name in new[]
                 {
                     nameof(ActiveLine), nameof(GamesText), nameof(GamesLine), nameof(InternetText), nameof(InternetLine), nameof(HasEnergy), nameof(EnergyText), nameof(EnergyParts),
                     nameof(TimeSplit), nameof(HasTimeSplit), nameof(TimeSplitNote), nameof(TimeRows), nameof(ShownInsights), nameof(NoInsightsText), nameof(HasMoreInsights), nameof(MoreInsightsText), nameof(UsualRows), nameof(HasUsual), nameof(UsualNow), nameof(ProblemsLine), nameof(ProblemsTone),
                     nameof(ProblemsText), nameof(ProblemsTitle), nameof(UsualHoursName), nameof(HasPeriodTemps), nameof(BarsTitle), nameof(BarsTitleShown), nameof(TempsTitle), nameof(TempsData), nameof(TempsLegend),
                 })
            OnPropertyChanged(name);
    }

    // ── The five figures on top, each against something ──

    /// <summary>Under the time in use: how it compares ("4h 38m more than your usual day of 8h 47m"), or how long the PC was on.</summary>
    public string ActiveLine => Report is not { } r ? ""
        // In another language the sentence's own opening can't be cut off by its English words: its one statement is used.
        : r.Insights.FirstOrDefault(i => i.Key == "screen-compare") is { } compare ? (Lang.Translating && compare.Short is { } s ? s : Bare(compare.Text).Replace(" screen time", ""))
        : PcOnFor(Units.Duration(r.OnSec));

    private static string PcOnFor(string time) => Lang.T($"PC on for {time}");

    /// <summary>A line of the list as a few words under a figure: without its "That's" and its full stop.</summary>
    internal static string Bare(string line)
    {
        string text = line.StartsWith("That's ", StringComparison.Ordinal) ? line[7..] : line;
        text = text.TrimEnd('.');
        return text.Length == 0 ? text : char.ToUpper(text[0], System.Globalization.CultureInfo.CurrentCulture) + text[1..];
    }

    public string GamesText => Report is { GamingSec: >= 60 } r ? Units.Duration(r.GamingSec) : "—";
    public string GamesLine => Report is not { GamingSec: >= 60 } r ? NoGames(When)
        : r.Apps.Count(a => a.Category == Core.Settings.AppCategory.Game && a.ActiveSec >= 60) is var n && n == 1 ? Lang.T("1 game") : Lang.T($"{n} games");

    private static string NoGames(string when) => Lang.T($"No games {when}");

    public string InternetText => Report?.Net is { Down: > 0 } net ? Units.Data(net.Down) : "—";
    public string InternetLine
    {
        get
        {
            // Not read at all is "Not recorded"; read, and nothing came down, is what didn't happen.
            if (Report?.Net is not { } read) return Core.Wording.NotRecorded;
            if (read is not { Down: > 0 } net) return Lang.T("No internet use");
            // Windows stopped passing it on for part of the period: the total leaves that out (1.24).
            if (net.StalledSeconds >= Core.GapWords.LeastSeconds) return Lang.T($"{Units.Duration(net.StalledSeconds)} not recorded");
            if (net.PreviousDown is not > 0)
            {
                string up = Units.Data(net.Up);
                return Lang.T($"{up} uploaded");
            }
            double change = (net.Down - net.PreviousDown.Value) / (double)net.PreviousDown.Value * 100;
            return AgainstBefore(Range, change, Report!.To - Report.From);
        }
    }

    /// <summary>
    /// The period's download against the one before it, each sentence whole: "12% more than the 7 days before". A custom
    /// range names the one before by its length ("the 14 days before"), as long as its own <paramref name="span"/>.
    /// </summary>
    private static string AgainstBefore(ReportRange range, double change, TimeSpan span)
    {
        double by = Math.Abs(change);
        int days = span.TotalHours >= 24 ? (int)Math.Round(span.TotalDays) : 0, hours = Math.Max(1, (int)Math.Round(span.TotalHours));
        if (by < 3)
            return range switch
            {
                ReportRange.Day => Lang.T("About the same as the day before"),
                ReportRange.Week => Lang.T("About the same as the 7 days before"),
                ReportRange.Month => Lang.T("About the same as the 30 days before"),
                ReportRange.Year => Lang.T("About the same as the 12 months before"),
                _ => days >= 2 ? Lang.T($"About the same as the {days} days before")
                    : days == 1 ? Lang.T("About the same as the day before")
                    : hours == 1 ? Lang.T("About the same as the hour before") : Lang.T($"About the same as the {hours} hours before"),
            };
        if (change > 0)
            return range switch
            {
                ReportRange.Day => Lang.T($"{by:0}% more than the day before"),
                ReportRange.Week => Lang.T($"{by:0}% more than the 7 days before"),
                ReportRange.Month => Lang.T($"{by:0}% more than the 30 days before"),
                ReportRange.Year => Lang.T($"{by:0}% more than the 12 months before"),
                _ => days >= 2 ? Lang.T($"{by:0}% more than the {days} days before")
                    : days == 1 ? Lang.T($"{by:0}% more than the day before")
                    : hours == 1 ? Lang.T($"{by:0}% more than the hour before") : Lang.T($"{by:0}% more than the {hours} hours before"),
            };
        return range switch
        {
            ReportRange.Day => Lang.T($"{by:0}% less than the day before"),
            ReportRange.Week => Lang.T($"{by:0}% less than the 7 days before"),
            ReportRange.Month => Lang.T($"{by:0}% less than the 30 days before"),
            ReportRange.Year => Lang.T($"{by:0}% less than the 12 months before"),
            _ => days >= 2 ? Lang.T($"{by:0}% less than the {days} days before")
                : days == 1 ? Lang.T($"{by:0}% less than the day before")
                : hours == 1 ? Lang.T($"{by:0}% less than the hour before") : Lang.T($"{by:0}% less than the {hours} hours before"),
        };
    }

    /// <summary>What the CPU and the graphics card drew ("1.9 kWh", "410 Wh"); left out where no power is read.</summary>
    public bool HasEnergy => Report?.EnergyWh is > 0;
    public string EnergyText => Report?.EnergyWh is > 0 and var wh ? EnergyOf(wh) : "—";
    /// <summary>Whose power it is: a part never read in the period isn't named (a card that gives no power reading, 2026-11-02).</summary>
    public string EnergyParts => (Report?.CpuEnergyWh, Report?.GpuEnergyWh) switch
    {
        (not null, null) => Lang.T("CPU only"),
        (null, not null) => Lang.T("GPU only"),
        _ => Lang.T("CPU and GPU"),
    };
    internal static string EnergyOf(double wattHours) => wattHours >= 1000 ? $"{wattHours / 1000:0.0} kWh" : $"{wattHours:0} Wh";

    // The PC's own problems (blue screens, graphics driver resets, sudden shut-offs in use), as Home and the "Against your
    // usual" card count them; likely power cuts and app crashes are said under the number, apart.
    private List<CrashRow> PcProblems => [.. Crashes.Where(c => PcUsual.CountsAsPcProblem(c.Event, c.Finding))];
    private int PowerCount => Crashes.Count(c => PcUsual.LooksLikePower(c.Event, c.Finding));
    private int PowerLikelyCount => Crashes.Count(c => PcUsual.ShutOffOf(c.Event, c.Finding) == ShutOff.PowerLikely);

    /// <summary>Nothing went wrong but shut-offs that were possibly the power: the tile counts those, under their own name, in grey.</summary>
    private bool OnlyPower => PcProblems.Count == 0 && PowerCount > 0;
    public string ProblemsTitle => !OnlyPower ? Lang.T("PC PROBLEMS") : PowerCount == 1 ? Lang.T("SUDDEN SHUT-OFF") : Lang.T("SUDDEN SHUT-OFFS");
    public string ProblemsText => OnlyPower ? PowerCount.ToString(System.Globalization.CultureInfo.CurrentCulture)
        : PcProblems.Count == 0 ? Lang.T("None") : PcProblems.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>
    /// The number's colour, by the same rule as everywhere in R4: amber only when more than usual (or, where there is no
    /// usual to go by, when there were any), green with none, plain when there were some as usual.
    /// </summary>
    public string ProblemsTone => PcProblems.Count == 0 ? (Crashes.Count == 0 ? "Good" : "Plain")
        : (Report?.Usual?.Problems is { } pr && PcUsual.CardRows(Report).Count > 0 ? pr.Tone == EffectTone.Worse : true) ? "Warm" : "Plain";

    public string ProblemsLine
    {
        get
        {
            var pc = PcProblems;
            int apps = Crashes.Count(c => !PcUsual.IsPcProblem(c.Event));
            // Against the usual where the period has its card (a week, a month); else what they were.
            // ("As usual" only for some: none is said as none, and app crashes after it aren't "usual").
            string? first = pc.Count > 0 && PcUsual.CardRows(Report).FirstOrDefault(r => r.Key == "problems") is { } row ? row.Means
                : pc.Count > 0 ? string.Join(", ", pc.GroupBy(c => c.Event.Kind).Select(g => Core.Wording.Count(g.Key, g.Count())))
                : OnlyPower ? (PowerCount == 1, PowerLikelyCount == PowerCount) switch
                {
                    (true, true) => Lang.T("Likely a power cut"),
                    (true, false) => Lang.T("Possibly a power cut"),
                    (false, true) => Lang.T("Likely power cuts"),
                    _ => Lang.T("Possibly power cuts"),
                } : null;
            var parts = new[] { first, apps > 0 ? Core.Wording.Count(Core.Stability.CrashKind.AppCrash, apps) : null, PowerCount > 0 && !OnlyPower ? Core.Wording.PowerCutsApart(PowerLikelyCount, PowerCount) : null }
                .Where(t => t is not null).ToList();
            return parts.Count == 0 ? Lang.T("No PC problems") : string.Join(" · ", parts);
        }
    }

    // ── Where the time went ──

    private List<TimePart> _timeSplit = [];

    /// <summary>The period's time in use by kind of app, biggest first; kinds under a fiftieth of it go into "Everything else".</summary>
    public List<TimePart> TimeSplit => _timeSplit = Kept.Or(_timeSplit, SplitOf(Report));
    public bool HasTimeSplit => TimeSplit.Count >= 2;

    /// <summary>
    /// The kind picked in Where the time went (null: none): the days' graph under it shows only that kind, with its time
    /// over each bar. Click it again for all of them.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeRows), nameof(PickedKinds), nameof(BarsTitleShown))]
    private TimePart? _pickedKind;
    public List<TimeRow> TimeRows => [.. TimeSplit.Select(p => new TimeRow(p, PickedKind is not null && PickedKind != p, PickedKind == p))];
    public IReadOnlyList<Core.Settings.AppCategory>? PickedKinds => PickedKind?.Kinds;
    public string BarsTitleShown => PickedKind is { } k ? $"{BarsTitle} · {k.Name}" : BarsTitle;

    [RelayCommand]
    private void PickKind(TimeRow row) => PickedKind = PickedKind == row.Part ? null : row.Part;
    public string TimeSplitNote => Report is { } r ? InUseAway(Units.Duration(r.ActiveSec), Units.Duration(r.AwaySec)) : "";

    private static string InUseAway(string inUse, string away) => Lang.T($"{inUse} in use · {away} away");

    internal static List<TimePart> SplitOf(Report? report)
    {
        if (report is null) return [];
        var used = report.Apps.Where(a => a.ActiveSec > 0).ToList();
        var kinds = used.GroupBy(a => a.Category).Select(g => (Kind: g.Key, Sec: g.Sum(a => a.ActiveSec))).OrderByDescending(k => k.Sec).ToList();
        double total = kinds.Sum(k => k.Sec);
        if (total < 60) return [];
        // The time in use with no app in front (the desktop, the lock screen) is in Everything else, so the rows add up to the time in use.
        double noApp = Math.Max(0, report.ActiveSec - total);
        total += noApp;
        var parts = new List<(string Name, double Sec, string Brush, List<Core.Settings.AppCategory> Kinds)>();
        var rest = new List<Core.Settings.AppCategory>();
        double restSec = noApp;
        foreach (var (kind, sec) in kinds)
        {
            // System apps, anything unsorted and slivers too small to see are one grey part at the end.
            if (kind is Core.Settings.AppCategory.Other or Core.Settings.AppCategory.System || sec < total / 50) { restSec += sec; rest.Add(kind); }
            else parts.Add((Core.Apps.AppCatalog.Label(kind), sec, ThemeManager.CategoryHex(kind), [kind]));
        }
        // On the bars that time is with Windows' own apps (see ReportBuilder): picked, this part lights it there too.
        if (noApp >= 1 && !rest.Contains(Core.Settings.AppCategory.System)) rest.Add(Core.Settings.AppCategory.System);
        if (restSec >= 60) parts.Add((Lang.T("Everything else"), restSec, ThemeManager.CategoryHex(Core.Settings.AppCategory.System), rest));
        double largest = parts.Count > 0 ? parts.Max(p => p.Sec) : 1;
        return [.. parts.Select(p =>
        {
            // Named from a minute of use; the rest are "N more".
            var apps = used.Where(a => p.Kinds.Contains(a.Category) && a.ActiveSec >= 60).OrderByDescending(a => a.ActiveSec).ToList();
            var named = apps.Take(2).Select(a => $"{a.Name} {Units.Duration(a.ActiveSec)}").ToList();
            if (apps.Count > 2) named.Add(Lang.T($"{apps.Count - 2} more"));
            return new TimePart(p.Name, p.Sec, p.Brush) { Kinds = p.Kinds, Share = p.Sec / total, OfLargest = p.Sec / largest, Apps = string.Join(" · ", named) };
        })];
    }

    // ── Against your usual ──

    /// <summary>
    /// The period against what is normal for this PC: a week, a month, or a custom range of a week or more (a day is
    /// Home's PC health to say). The temperatures, the fans, the PC's problems and the power cuts, each now and usually;
    /// only what moved is coloured.
    /// </summary>
    private List<UsualRow> _usualRows = [];
    public List<UsualRow> UsualRows => _usualRows = Kept.Or(_usualRows, UsualOf(Report));
    public bool HasUsual => UsualRows.Count > 0;

    /// <summary>The column of this period's figures: "LAST 7 DAYS", "THOSE 30 DAYS", "THESE DAYS".</summary>
    public string UsualNow => Range switch
    {
        ReportRange.Week => IncludesNow ? Lang.T("LAST 7 DAYS") : Lang.T("THOSE 7 DAYS"),
        ReportRange.Month => IncludesNow ? Lang.T("LAST 30 DAYS") : Lang.T("THOSE 30 DAYS"),
        _ => Lang.T("THESE DAYS"),
    };

    internal static List<UsualRow> UsualOf(Report? r) =>
        [.. PcUsual.CardRows(r).Where(row => row.Key is not ("problems" or "power") || row.Tone == EffectTone.Worse)];

    /// <summary>
    /// Opened from a line of Home about the usual: the days it speaks of (a week, a month, or the 7 days Home's usual is
    /// read over), with their card in view.
    /// </summary>
    public void ShowUsual(ReportRange range, DateTime from, DateTime to)
    {
        WantUsual = true;
        if (range == ReportRange.Custom)
        {
            // The days first, then the range: one load.
            CustomFrom = from;
            CustomTo = to;
            Range = ReportRange.Custom;
        }
        else ShowPeriod(range, from);
        if (!IsLoading) OnPropertyChanged(nameof(UsualRows));
    }

    /// <summary>The page should bring the "Against your usual" card into view once it's there (the view does, then clears it).</summary>
    public bool WantUsual { get; set; }

    // ── What stood out ──

    // Only what nothing else on the page says (audit, 2026-11-06: 6 of 11 lines repeated something already on screen):
    // the time in use and against before (the Active tile), the time in games (In games, Longest sessions), the app with
    // the most time (Where the time went), the download (Internet), the crashes (their own card) and the most memory
    // (the Apps table's Memory peak).
    internal static readonly HashSet<string> SaidElsewhere = ["screen", "screen-compare", "gaming", "top-app", "net-recap", "crash", "app-crashes", "memory"];
    private List<Insight> _shownInsights = [];
    public List<Insight> ShownInsights => _shownInsights = Kept.Or(_shownInsights, [.. ShutOffLine, .. Insights.Where(i => !SaidOnThePage(i))]);

    /// <summary>The PC shutting off by itself comes first, and opens on Crashes: its card is far down the page (2026-12-28).</summary>
    private IEnumerable<Insight> ShutOffLine
    {
        get
        {
            var offs = Crashes.Where(c => c.Event.Kind == Core.Stability.CrashKind.UnexpectedShutdown && PcUsual.IsPcProblem(c.Event)).OrderByDescending(c => c.Time).ToList();
            if (offs.Count == 0 || Report is not { } r) return [];
            string? game = offs.All(c => c.FrontIsGame && c.FrontApp == offs[0].FrontApp) ? offs[0].FrontApp : null;
            string text = Core.Wording.ShutOffs([.. offs.Select(c => c.Time)], game, offs.All(c => PcUsual.LooksLikePower(c.Event, c.Finding)), DateTime.Today, ReportBuilder.IsDayLike(r.Range, r.From, r.To));
            return [new Insight("\uE7E8", text, InsightTone.Neutral, "power-cuts") { Opens = InsightOpens.Crashes }];
        }
    }

    /// <summary>Opens the Crashes page on this report's period (the shut-offs' line); set by the window.</summary>
    public Action<DateTime, DateTime>? OpenCrashes { get; set; }

    [RelayCommand]
    private void OpenInsight(Insight line)
    {
        if (line.Opens == InsightOpens.Crashes && Report is { } r) OpenCrashes?.Invoke(r.From, r.To);
    }

    /// <summary>
    /// In place of an empty list; null when there's something in it. Another card may have the period's crash or its heat:
    /// then nothing else stood out.
    /// </summary>
    public string? NoInsightsText => Report is not { } r || ShownInsights.Count > 0 ? null
        : (Insights.Any(HomeCards.NeedsLook), IncludesNow, r.Range == ReportRange.Day) switch
        {
            (true, true, _) => Lang.T("Nothing else so far."),
            (true, false, _) => Lang.T("Nothing else stood out."),
            (false, true, true) => Lang.T("Nothing yet today."),
            (false, true, false) => Lang.T("Nothing out of the ordinary so far."),
            _ => Lang.T("Nothing stood out."),
        };

    /// <summary>How many of them the card has room for, strongest first (see <see cref="Controls.FitRows"/>); the rest are in the hover of "+2 more".</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasMoreInsights), nameof(MoreInsightsText))] private int _insightsFit = int.MaxValue;
    public bool HasMoreInsights => ShownInsights.Count > InsightsFit;
    public string MoreInsightsText => Lang.T($"+{ShownInsights.Count - InsightsFit} more");

    /// <summary>What "+2 more" holds: the rest, each with its icon.</summary>
    public Func<Controls.RichTip> MoreInsightsTip => () =>
    {
        static Brush? Ink(Insight i) => new ResourceBrushConverter().Convert(InsightBrushConverter.KeyOf(i), typeof(Brush), null, System.Globalization.CultureInfo.CurrentCulture) as Brush;
        return new Controls.RichTip(InsightsTitle)
        {
            Notes = [new Controls.RichNote(Lang.T("Also"), [.. ShownInsights.Skip(InsightsFit).Select(i =>
                new Controls.RichItem(new Controls.RichIcon(Glyph: i.Icon, Ink: Ink(i), Back: Controls.ChartPaint.Track), i.Text, Wrap: true))])],
        };
    };

    // ── The hours nothing was recorded in ──

    /// <summary>Why, by each stretch of hours with nothing recorded, for the graphs' hovers (a day's report); read after the figures show.</summary>
    [ObservableProperty] private IReadOnlyList<Controls.GapWhy> _gaps = [];

    // The reasons found so far, by stretch: Windows' log is read once for each.
    private readonly Dictionary<(DateTime, DateTime), WhyEmpty.Kind> _gapKinds = [];

    /// <summary>The stretches of whole hours with nothing recorded, with when the recording stopped and started again (null: past the report's edge).</summary>
    internal static List<(DateTime From, DateTime To, DateTime? Stopped, DateTime? Began)> GapsOf(Report r, DateTime now)
    {
        var gaps = new List<(DateTime, DateTime, DateTime?, DateTime?)>();
        var days = r.Days;
        if (days.Count < 2 || days[1].Day != days[0].Day.AddHours(1)) return gaps;
        for (int i = 0; i < days.Count;)
        {
            if (Controls.DailyBars.StateOf(days[i], now) != Controls.DailyBars.HourState.NotRecorded) { i++; continue; }
            int j = i;
            while (j + 1 < days.Count && Controls.DailyBars.StateOf(days[j + 1], now) == Controls.DailyBars.HourState.NotRecorded) j++;
            DateTime from = days[i].Day, to = days[j].Day.AddHours(1);
            gaps.Add((from, to, r.Timeline.Where(s => s.End <= from.AddMinutes(1)).Select(s => (DateTime?)s.End).Max(), r.Timeline.Where(s => s.Start >= to.AddMinutes(-1)).Select(s => (DateTime?)s.Start).Min()));
            i = j + 1;
        }
        return gaps;
    }

    /// <summary>"The PC was off from 2:41 AM to 9:25 AM.", as far as the report knows its ends; null before history.</summary>
    internal static string? GapText(WhyEmpty.Kind kind, DateTime? stopped, DateTime? began)
    {
        string? span = (stopped, began) switch
        {
            ({ } a, { } b) => Lang.T($"from {TimeText.At(a, "h:mm tt")} to {TimeText.At(b, "h:mm tt")}"),
            ({ } a, null) => Lang.C("clock", $"from {TimeText.At(a, "h:mm tt")}"),
            (null, { } b) => Lang.C("clock", $"until {TimeText.At(b, "h:mm tt")}"),
            _ => null,
        };
        return kind switch
        {
            WhyEmpty.Kind.Off => span is null ? Lang.T("The PC was off.") : Lang.T($"The PC was off {span}."),
            WhyEmpty.Kind.Asleep => span is null ? Lang.T("The PC was asleep.") : Lang.T($"The PC was asleep {span}."),
            WhyEmpty.Kind.NotRunning => Lang.T("The PC was on, but RigSight's background agent wasn't running."),
            WhyEmpty.Kind.Unknown => Lang.T("The PC was off, or RigSight's background agent wasn't running."),
            WhyEmpty.Kind.BeforeHistory => Lang.T("This PC's history hadn't started yet."),
            _ => null,
        };
    }

    private async Task LoadGapsAsync(Report report, int id)
    {
        var gaps = GapsOf(report, DateTime.Now);
        var unread = gaps.Where(g => !_gapKinds.ContainsKey((g.From, g.To))).ToList();
        if (unread.Count > 0)
        {
            var kinds = await reports.QueryAsync((db, _) => unread.Select(g => WhyEmpty.Of(db, g.From, g.To, DateTime.Now).Kind).ToList());
            if (kinds is not null) for (int i = 0; i < unread.Count; i++) _gapKinds[(unread[i].From, unread[i].To)] = kinds[i];
        }
        if (id != _loadId) return;
        Gaps = Kept.Or([.. Gaps], [.. gaps.Select(g => new Controls.GapWhy(g.From, g.To,
            _gapKinds.TryGetValue((g.From, g.To), out var kind) ? GapText(kind, g.Stopped, g.Began) : null))]);
    }

    /// <summary>
    /// Said by another card or tile, or, for a day's span, under its date (Subtitle): left out of the list. The span
    /// stays when the night before ran late, since that's news.
    /// </summary>
    internal bool SaidOnThePage(Insight i) => SaidElsewhere.Contains(i.Key)
        || (i.Key == "span" && Report is { LateUntil: null } r && Core.Reports.InsightEngine.DayStartLine(r) is not null);

    // ── What changed on the PC in the period ──

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges), nameof(HasChangeCard))]
    private IReadOnlyList<HomeLine> _changes = [];
    public bool HasChanges => Changes.Count > 0;

    /// <summary>How many changes the card lists (the Timeline has them all).</summary>
    public const int ChangesShown = 8;

    /// <summary>
    /// The period's changes, newest first; one that made something better or worse is always among them, with what it
    /// did under it as a link to its before and after.
    /// </summary>
    private IReadOnlyList<HomeLine> ChangeLines(IEnumerable<Core.Stability.SystemChange> changes, IReadOnlyDictionary<DateTime, ChangeResult> results)
    {
        var all = changes.ToList();
        ChangeResult? ResultOf(Core.Stability.SystemChange c) => results.TryGetValue(c.Time.Date, out var r) && r.Main == c ? r : null;
        var shown = all.Where(c => ResultOf(c) is not null).Concat(all.Where(c => ResultOf(c) is null && !IsAppChange(c)).OrderByDescending(c => c.Time))
            .Take(ChangesShown).OrderByDescending(c => c.Time).ToList();
        AppChanges = all.Count(c => IsAppChange(c) && ResultOf(c) is null);
        var lines = ChangeLines(shown);
        return [.. lines.Select((line, i) => ResultOf(shown[i]) is { Short.Length: > 0 } r
            ? line with { Result = char.ToUpperInvariant(r.Short[0]) + r.Short[1..], ResultBrush = r.Tone == EffectTone.Worse ? "WarmBrush" : "GoodBrush", ChangeDay = r.Day }
            : line)];
    }

    /// <summary>
    /// An app or game installed, removed or updated: many a week, and seldom what changed how the PC runs (audit,
    /// 2026-11-06: they filled the card). Counted in one line under it; the Timeline lists them.
    /// </summary>
    internal static bool IsAppChange(Core.Stability.SystemChange c) =>
        c.Kind is Core.Stability.ChangeKind.AppInstalled or Core.Stability.ChangeKind.AppRemoved or Core.Stability.ChangeKind.AppUpdated;

    /// <summary>The period's app and game changes left out of the card (none made a difference).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AppChangesText), nameof(HasAppChanges), nameof(HasChangeCard))]
    private int _appChanges;
    public bool HasAppChanges => AppChanges > 0;
    public bool HasChangeCard => HasChanges || HasAppChanges;
    public string AppChangesText => AppChanges == 1 ? Lang.T("1 app or game updated, installed or removed, on Timeline")
        : Lang.T($"{AppChanges} apps and games updated, installed or removed, on Timeline");

    /// <summary>Opens a change's before and after on the Timeline (set by the window).</summary>
    public Action<DateTime>? OpenChange { get; set; }

    /// <summary>
    /// Opens another page (set by the window): the page's own, not the window's looked up from the page, which a page kept
    /// while another is on screen can't find (a binding error each time; the gate, 2026-11-11).
    /// </summary>
    public Action<string>? GoTo { get; set; }

    [RelayCommand]
    private void Go(string page) => GoTo?.Invoke(page);

    /// <summary>The Power page on this report's period (the Energy tile, 1.18.0); set by the window.</summary>
    public Action<ReportRange, DateTime, DateTime, DateTime>? OpenPower { get; set; }

    [RelayCommand]
    private void ShowPower() => OpenPower?.Invoke(Range, Range == ReportRange.Custom ? CustomTo.Date : Anchor, CustomFrom, CustomTo);

    [RelayCommand]
    private void OpenLine(HomeLine line)
    {
        if (line.ChangeDay is { } day) OpenChange?.Invoke(day);
    }

    private IReadOnlyList<HomeLine> ChangeLines(IEnumerable<Core.Stability.SystemChange> changes) =>
        HomeViewModel.ChangeLines(changes, ChangesShown, c =>
            c.Kind == Core.Stability.ChangeKind.Storage ? IsDay ? Lang.T("All day") : c.Time.ToString("ddd d MMM")
            : IsDay ? c.Time.ToString(TimeText.Fit("h:mm tt")) : c.Time.ToString(TimeText.Fit("ddd d MMM, h:mm tt")));

    partial void OnShowBackgroundAppsChanged(bool value) => SyncApps();

    private void SyncApps() => Kept.Sync(Apps, Report is null ? []
        : [.. Report.Apps.Where(a => UsedActively(a) || (ShowBackgroundApps && a.OpenSec >= 30))], Kept.Values);

    private List<Insight> _insights = [];
    public List<Insight> Insights => _insights = Kept.Or(_insights, Report?.Insights ?? []);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CrashesShown), nameof(HasMoreCrashes), nameof(MoreCrashesText), nameof(ProblemsText), nameof(ProblemsTitle), nameof(ProblemsLine), nameof(ProblemsTone),
        nameof(ShownInsights), nameof(NoInsightsText), nameof(HasMoreInsights), nameof(MoreInsightsText))]
    private List<CrashRow> _crashes = [];

    // A month can list dozens of crashes. The list sits mid-page (more sections follow), so it starts short and grows
    // on request rather than as the page scrolls. (Apps scroll inside a box of their own instead.)
    private const int CrashesPage = 5;
    private int _crashLimit = CrashesPage;

    private List<CrashRow> _crashesShown = [];
    public List<CrashRow> CrashesShown => _crashesShown = Kept.Or(_crashesShown, [.. Crashes.Take(_crashLimit)],
        (a, b) => a.Event == b.Event && a.TimeText == b.TimeText && a.CpuBefore == b.CpuBefore && a.GpuBefore == b.GpuBefore && a.FrontApp == b.FrontApp);
    public bool HasMoreCrashes => Crashes.Count > _crashLimit;
    public string MoreCrashesText
    {
        get
        {
            int hidden = Crashes.Count - _crashLimit, next = Math.Min(20, hidden);
            return Lang.T($"Show {next} more ({hidden} not shown)");
        }
    }

    /// <summary>Opens a crash as its own case on the Crashes page (set by the window).</summary>
    public Action<DateTime>? OpenCrash { get; set; }

    /// <summary>Opens a game on the Games page, by its program (set by the window).</summary>
    public Action<string>? OpenGame { get; set; }

    [RelayCommand]
    private void OpenGameRow(string? exe)
    {
        if (exe is not null) OpenGame?.Invoke(exe);
    }

    [RelayCommand]
    private void OpenCase(CrashRow row) => OpenCrash?.Invoke(row.Time);

    [RelayCommand]
    private void ShowMoreCrashes()
    {
        _crashLimit += 20;
        OnPropertyChanged(nameof(CrashesShown));
        OnPropertyChanged(nameof(HasMoreCrashes));
        OnPropertyChanged(nameof(MoreCrashesText));
    }

    /// <summary>A day, or a custom range of up to two days: bars per hour, not per day.</summary>
    public bool IsDay => Range == ReportRange.Day || (Range == ReportRange.Custom && CustomTo - CustomFrom <= ReportBuilder.DayLikeLimit);
    public bool IsMultiDay => !IsDay;
    /// <summary>A year: bars per month (built from the daily totals; see ReportBuilder.BuildLong).</summary>
    public bool IsYear => ReportBuilder.IsLong(Range, CustomFrom, CustomTo);
    public string BarsTitle => ShownYear ? Lang.T("Active time per month") : ShownDay ? Lang.T("Active time per hour") : Lang.T("Active time per day");

    // What the graphs show is the report on screen, which stays the period being left until the next one is read.
    private bool ShownDay => Report is { } r ? ReportBuilder.IsDayLike(r.Range, r.From, r.To) : IsDay;
    private bool ShownYear => Report is { } r ? ReportBuilder.IsLong(r.Range, r.From, r.To) : IsYear;

    /// <summary>The Temperatures card's title, by what its points are.</summary>
    public string TempsTitle => ShownYear ? Lang.T("Temperatures per month") : ShownDay ? Lang.T("Temperatures") : Lang.T("Temperatures per day");

    /// <summary>Any temperature recorded in the period: the card shows (none, and it says nothing).</summary>
    public bool HasPeriodTemps => Report?.Days.Any(d => d.CpuTempAvg is not null || d.GpuTempAvg is not null || d.CpuTempMax is not null) ?? false;

    // ── The Temperatures card: the line every page draws them with (one chart language, 2026-12-01) ──

    private static double Unix(DateTime t) => Core.Data.TimeUtil.ToUnix(t);

    private static bool Hourly(IReadOnlyList<DayBucket> days) => days.Count >= 2 && days[1].Day == days[0].Day.AddHours(1);

    /// <summary>The CPU's and the GPU's line: a day's minutes, or a point a day or a month, on the same columns as the bars above.</summary>
    public Controls.ReadingData? TempsData => Report is { Days.Count: > 1 } r ? TempsOf(r) : null;

    internal Controls.ReadingData TempsOf(Report r)
    {
        var days = r.Days;
        bool hourly = Hourly(days), monthly = days[1].Day == days[0].Day.AddMonths(1);
        var now = DateTime.Now;
        DateTime End(int i) => i + 1 < days.Count ? days[i + 1].Day : hourly ? days[i].Day.AddHours(1) : monthly ? days[i].Day.AddMonths(1) : days[i].Day.AddDays(1);
        double From(int i) => hourly ? Unix(days[i].Day) : i;
        double To(int i) => hourly ? Unix(End(i)) : i + 1;

        var (cpu, gpu) = (new List<Controls.ReadingPoint>(), new List<Controls.ReadingPoint>());
        bool minutes = hourly && r.Temps.Count > 0;
        if (minutes)
            foreach (var t in r.Temps)
            {
                if (t.Cpu is double c) cpu.Add(new(Unix(t.Time) + 30, Units.Temp(c)));
                if (t.Gpu is double g) gpu.Add(new(Unix(t.Time) + 30, Units.Temp(g)));
            }
        else
            for (int i = 0; i < days.Count; i++)
            {
                double at = (From(i) + To(i)) / 2;
                bool going = End(i) > now && !hourly;
                if (days[i].CpuTempAvg is double c) cpu.Add(new(at, Units.Temp(c), Hollow: going));
                if (days[i].GpuTempAvg is double g) gpu.Add(new(at, Units.Temp(g), Hollow: going));
            }
        var starts = days.Select(d => d.Day).ToList();
        return new Controls.ReadingData
        {
            Lines = [new("CpuBrush", cpu), new("GpuBrush", gpu)],
            From = From(0), To = To(days.Count - 1), Gap = minutes ? 150 : hourly ? 5400 : 1.01, Dots = !hourly,
            Scale = Controls.ReadingScale.Temperatures(cpu.Concat(gpu).Select(p => p.Value)),
            Ticks = hourly ? Controls.ReadingChart.HourTicks(starts[0], End(days.Count - 1), h => Unix(h) + 1800) : monthly ? Controls.ReadingChart.MonthTicks(starts) : Controls.ReadingChart.DayTicks(starts),
            // A day's minutes are pointed at one by one, as on CPU & GPU (the user, 2026-12-08: by the hour it jumped from
            // hour to hour); days and months keep their slots, which open them.
            Slots = minutes ? [] : [.. days.Select((d, i) => new Controls.ReadingSlot(From(i), To(i), () => TempTip(d, hourly, monthly), !hourly && d.Day <= now && Any(d) ? () => OpenBar(d.Day) : null))],
            PointTip = minutes ? MinuteTips(r) : null,
            GapTip = minutes ? at => new Controls.RichTip(MinuteTitle(at)) { Sub = NoReadingWhy(Core.Data.TimeUtil.FromUnix((long)at)) } : null,
            Key = (r.Range, r.From, r.To, days.Count),
        };
    }

    private static string MinuteTitle(double at)
    {
        var t = Core.Data.TimeUtil.FromUnix((long)at);
        return $"{t.ToString("ddd d MMM", System.Globalization.CultureInfo.CurrentCulture)}, {TimeText.At(t, "h:mm tt")}";
    }

    /// <summary>Why a minute or an hour has no reading: still to come, skipped by a clock change, the PC off or asleep.</summary>
    private string NoReadingWhy(DateTime at) =>
        at > DateTime.Now ? Lang.T("Still to come") : Core.Data.TimeUtil.IsSkipped(at) ? Wording.NoReading
            : Controls.DailyBars.WhyOf(Gaps, at.Date.AddHours(at.Hour)) ?? Wording.NotRecorded;

    /// <summary>
    /// A minute's hover on a day: the app in front then, and each part's average that minute with its lowest to highest
    /// (the rows the hour's hover had). The point is the minute's middle (see <see cref="TempsOf"/>).
    /// </summary>
    private Func<double, Controls.RichTip> MinuteTips(Report r)
    {
        var byTime = new Dictionary<double, TempPoint>();
        foreach (var t in r.Temps) byTime[Unix(t.Time) + 30] = t;
        var paths = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in r.Apps) paths.TryAdd(a.Name, a.Path);
        var games = r.Apps.Where(a => a.Category == Core.Settings.AppCategory.Game).Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        static System.Windows.Media.Brush Ink(string key) => Converters.ResourceBrushConverter.Of(key) ?? System.Windows.Media.Brushes.Gray;
        return at =>
        {
            if (!byTime.TryGetValue(at, out var t)) return new Controls.RichTip(MinuteTitle(at));
            var rows = new List<Controls.RichRow>();
            void Row(string name, string ink, double? avg, double? high, double? low)
            {
                if (avg is not double a) return;
                string? under = high is not double h ? null : low is double l ? Lang.T($"{Units.TempShort(l)} to {Units.TempShort(h)}") : Lang.T($"highest {Units.TempShort(h)}");
                rows.Add(new Controls.RichRow(Ink(ink), name, Lang.T($"{Units.TempShort(a)} average"), under));
            }
            Row("CPU", "CpuBrush", t.Cpu, t.CpuHigh, t.CpuLow);
            Row("GPU", "GpuBrush", t.Gpu, t.GpuHigh, t.GpuLow);
            // What was in front that minute, from the day's timeline (a stretch away from the PC names nothing).
            var seg = r.Timeline.FirstOrDefault(s => s.Start <= t.Time && t.Time < s.End);
            string? name = seg is { Away: false, App: { Length: > 0 } app } ? app : null;
            return new Controls.RichTip(MinuteTitle(at))
            {
                App = name is null ? Controls.RichApp.None() : Controls.RichApp.Of(name, paths.GetValueOrDefault(name), Controls.RichApp.Now(games.Contains(name))),
                Rows = rows,
            };
        };
    }

    private static bool Any(DayBucket d) => d.CpuTempAvg is not null || d.GpuTempAvg is not null || d.OnSec > 0;

    /// <summary>A click on a day's bar or point opens that day; on a month's, that month.</summary>
    [RelayCommand]
    private void OpenBar(DateTime day)
    {
        if (Report is not { Days: { Count: > 1 } days } || Hourly(days) || day > DateTime.Now) return;
        bool monthly = days[1].Day == days[0].Day.AddMonths(1);
        ShowPeriod(monthly ? ReportRange.Month : ReportRange.Day, monthly ? (day.AddMonths(1).AddDays(-1) is var last && last < DateTime.Today ? last : DateTime.Today) : day);
    }

    /// <summary>The figures of the period, in the legend.</summary>
    public IReadOnlyList<Controls.LegendItem> TempsLegend => Report is { } r ? TempsLegendOf(r) : [];

    private static List<Controls.LegendItem> TempsLegendOf(Report r)
    {
        var list = new List<Controls.LegendItem>();
        void Add(string name, string ink, Func<DayBucket, double?> avg, Func<DayBucket, double?> high, Func<TempPoint, double?> minute)
        {
            // The average of its minutes; with only daily totals kept, of its days by how long the PC was on.
            var of = r.Temps.Select(minute).OfType<double>().ToList();
            var bars = r.Days.Where(d => avg(d) is not null).ToList();
            if (bars.Count == 0) return;
            double on = bars.Sum(d => Math.Max(1, d.OnSec)), mean = of.Count > 0 ? of.Average() : bars.Sum(d => avg(d)!.Value * Math.Max(1, d.OnSec)) / on;
            string average = Units.TempShort(mean);
            list.Add(new(name, Controls.ReadingStat.Words(average, Controls.ReadingStat.Average), ink));
        }
        Add("CPU", "CpuBrush", d => d.CpuTempAvg, d => d.CpuTempMax, t => t.Cpu);
        Add("GPU", "GpuBrush", d => d.GpuTempAvg, d => d.GpuTempMax, t => t.Gpu);
        return list;
    }

    /// <summary>An hour's, a day's or a month's hover: what was in front, and each part's average, highest and lowest.</summary>
    private Controls.RichTip TempTip(DayBucket d, bool hourly, bool monthly)
    {
        string title = hourly ? Lang.T($"{TimeText.At(d.Day, "h tt")} to {TimeText.At(d.Day.AddHours(1), "h tt")}")
            : monthly ? TimeText.At(d.Day, "MMMM yyyy") : d.Day == DateTime.Today ? Lang.T("Today") : d.Day.ToString("dddd d MMMM", System.Globalization.CultureInfo.CurrentCulture);
        if (d.CpuTempAvg is null && d.GpuTempAvg is null)
            return new Controls.RichTip(title)
            {
                Sub = d.Day > DateTime.Now ? Lang.T("Still to come") : hourly && Core.Data.TimeUtil.IsSkipped(d.Day) ? Wording.NoReading
                    : (hourly ? Controls.DailyBars.WhyOf(Gaps, d.Day) : null) ?? Wording.NotRecorded,
            };
        static System.Windows.Media.Brush Ink(string key) => Converters.ResourceBrushConverter.Of(key) ?? System.Windows.Media.Brushes.Gray;
        var rows = new List<Controls.RichRow>();
        void Row(string name, string ink, double? avg, double? high, double? low)
        {
            if (avg is not double a) return;
            string? under = high is not double h ? null : low is double l ? Lang.T($"{Units.TempShort(l)} to {Units.TempShort(h)}") : Lang.T($"highest {Units.TempShort(h)}");
            rows.Add(new Controls.RichRow(Ink(ink), name, Lang.T($"{Units.TempShort(a)} average"), under));
        }
        Row("CPU", "CpuBrush", d.CpuTempAvg, d.CpuTempMax, d.CpuTempMin);
        Row("GPU", "GpuBrush", d.GpuTempAvg, d.GpuTempMax, d.GpuTempMin);
        return new Controls.RichTip(title)
        {
            Rows = rows,
            Notes = d.Front.Count == 0 ? [] : [new Controls.RichNote(Lang.T("IN FRONT"), [.. d.Front.Select(a => new Controls.RichItem(
                Services.IconCache.Get(a.Path) is { } image ? new Controls.RichIcon(Image: image) : new Controls.RichIcon(Letter: a.Name.Length > 0 ? a.Name[..1].ToUpperInvariant() : "?"), a.Name, Units.Duration(a.Sec)))])],
            Foot = hourly ? null : monthly ? Lang.T("Click to open this month") : Lang.T("Click to open this day"),
        };
    }

    /// <summary>What the day graph's dashed line is: "Usual Thursday".</summary>
    public string? UsualHoursName => Report?.UsualDay is { } day ? Lang.T($"Usual {Core.Reports.PeriodWords.DayName(day)}") : null;

    /// <summary>A custom range's timeline ends with it; a day's is the whole day (null).</summary>
    public DateTime? TimelineEnd => Report is { Range: ReportRange.Custom } r ? r.To : null;

    /// <summary>The period shown includes now, so it can still change.</summary>
    public bool IncludesNow => Report is { } r && r.From <= DateTime.Now && DateTime.Now < r.To;

    /// <summary>A period in words ("Today", "Last week", "August 2026"): see <see cref="Controls.PeriodPicker.Text"/>.</summary>
    public static string PeriodText(ReportRange range, DateTime anchor) => Controls.PeriodPicker.Text(range, anchor);

    public string InsightsTitle => Report is { } r && r.From <= DateTime.Now && DateTime.Now < r.To ? Lang.T("What stands out so far") : Lang.T("What stood out");
    public bool HasData => Report is { HasData: true };

    /// <summary>The first period has been read: until then the page says it's loading, not that nothing was recorded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(ShowLoading), nameof(EmptyTitle))]
    private bool _ready;

    public bool ShowEmpty => Ready && !HasData && !Switching;

    /// <summary>The figures shown are under the dark cover with the big ring: another period is being read past a moment.</summary>
    public bool Covered => Switching && HasData;

    /// <summary>The period shown as it reads after a statement: "today", "last week", "in August 2026" (see <see cref="Controls.PeriodPicker.Words"/>).</summary>
    private string When => Controls.PeriodPicker.Words(Range, Anchor);

    /// <summary>What the page says when the period has nothing.</summary>
    public string EmptyTitle => _emptyWhy ?? Lang.T($"Not recorded {When}");

    /// <summary>Why the period shown has nothing (the PC was off, asleep…: see <see cref="WhyEmpty"/>), once it has been worked out.</summary>
    private string? _emptyWhy;

    /// <summary>
    /// Another period was picked and is taking a moment to read (a week or a month, the first time): the page shows
    /// that it's loading instead of the period it is leaving.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(ShowLoading), nameof(Covered))]
    private bool _switching;

    // While another period is read the figures stay (issue #11: the page emptied and everything popped in at once).
    public bool ShowData => HasData;
    public bool ShowLoading => !Ready || (Switching && !HasData);

    /// <summary>
    /// How long a newly picked period may take before the page says it's loading: a read quicker than that changes the
    /// figures in place with no loader at all (one under a third of a second reads as instant).
    /// </summary>
    internal static TimeSpan SwitchDelay { get; set; } = TimeSpan.FromMilliseconds(300);

    /// <summary>Once the loader shows, it stays at least this long: a ring that flashes for a frame reads as a flicker.</summary>
    internal static TimeSpan LeastShown { get; set; } = TimeSpan.FromMilliseconds(400);

    private DateTime _coveredAt;
    partial void OnSwitchingChanged(bool value)
    {
        if (value) _coveredAt = DateTime.UtcNow;
    }

    // The period the page shows now (not the one being read).
    private (ReportRange Range, DateTime Anchor, DateTime From, DateTime To)? _shown;

    /// <summary>
    /// The figures being shown are another period's (picked): they count and slide to their new values. False when the
    /// same period was read again (coming back to the page, the minute's refresh): they just show. The view sets
    /// <see cref="Controls.Motion"/> from it, before the report changes.
    /// </summary>
    [ObservableProperty] private bool _figuresMove = true;

    /// <summary>The same period with the minute's new figures, on screen: the graph's bars glide to them.</summary>
    [ObservableProperty] private bool _liveRefresh;

    private async Task SwitchingAfterAsync(int id)
    {
        await Task.Delay(SwitchDelay);
        if (id == _loadId && IsLoading) Switching = true;
    }

    // The heading changes with the figures, together (it stays the period shown until the next one is read).
    public string Title => Report?.Title ?? "";
    /// <summary>The period's AI button: how it went, from the Reports page's records.</summary>
    public Services.AiQuestion? ReportAsk => Report is null ? null
        : new(Lang.T($"How did my PC do over this period ({Report.Title}), and is anything worth a look?"), Core.Ai.AiPages.Reports);
    /// <summary>The button's words: the question by the period's own name ("What stood out today?").</summary>
    public string ReportAskText => Report is null ? "" : Report.StoodOut;

    // A period is named by its last day since 1.4.0 (the 7 days ending on it): its first day named the 7 days before
    // ("24 Oct – 30 Oct 2026" under "30 Oct – 5 Nov", 2026-11-06).
    // A day says when its use began, there under its date (InsightEngine.DayStartLine).
    // A custom range says what it was widened to (T16): whole hours, or over three months whole days.
    public string Subtitle => Report is null ? "" : Report.Range == ReportRange.Custom
        ? Counted(Controls.PeriodPicker.Duration(Report.To - Report.From), Report)
        : Controls.PeriodPicker.Span(Report.Range, Report.To.AddTicks(-1).Date) + (Core.Reports.InsightEngine.DayStartLine(Report) is { } started ? "  ·  " + started : "");

    private static string Counted(string length, Report r) =>
        ReportBuilder.IsLong(r.Range, r.From, r.To) ? Lang.T($"{length}, counted in whole days")
        : r.From.TimeOfDay != TimeSpan.Zero || r.To.TimeOfDay != TimeSpan.Zero ? Lang.T($"{length}, counted in whole hours") : length;

    /// <summary>Explains short weeks/months while Rigsight is new.</summary>
    public string? CoverageNote
    {
        get
        {
            if (Report is null || Range is ReportRange.Day or ReportRange.Custom || FirstDay is not { } since) return null;
            // The days of the period shown that history covers (not the days since history began: looking at last
            // month, those said "this month has 17 days" of a September with 11).
            bool inProgress = Report.To > DateTime.Today;
            var end = inProgress ? DateTime.Today.AddDays(1) : Report.To;
            if (since <= Report.From || since >= end) return null;
            int days = (int)(end - since).TotalDays;
            return Coverage(Range, inProgress, since, days);
        }
    }

    /// <summary>"History starts on 3 October, so these 7 days have 4 days of data.", each sentence whole.</summary>
    private static string Coverage(ReportRange range, bool inProgress, DateTime since, int days) => (range, days == 1) switch
    {
        (ReportRange.Week, true) => Lang.T($"History starts on {since:d MMMM}, so these 7 days have {days} day of data."),
        (ReportRange.Week, false) => Lang.T($"History starts on {since:d MMMM}, so these 7 days have {days} days of data."),
        (ReportRange.Year, true) => Lang.T($"History starts on {since:d MMMM}, so these 12 months have {days} day of data."),
        (ReportRange.Year, false) => Lang.T($"History starts on {since:d MMMM}, so these 12 months have {days} days of data."),
        (_, true) => Lang.T($"History starts on {since:d MMMM}, so these 30 days have {days} day of data."),
        _ => Lang.T($"History starts on {since:d MMMM}, so these 30 days have {days} days of data."),
    };

    private static bool UsedActively(AppStat a) => a.ActiveSec >= 30;

    /// <summary>Apps you actually used; background-only apps are added when the toggle is on.</summary>
    public System.Collections.ObjectModel.ObservableCollection<AppStat> Apps { get; } = [];

    public int BackgroundOnlyCount => Report?.Apps.Count(a => !UsedActively(a) && a.OpenSec >= 30) ?? 0;

    public string BackgroundToggleText
    {
        get
        {
            int count = BackgroundOnlyCount;
            return Lang.T($"Show unused apps ({count})");
        }
    }

    public double MaxActive => Math.Max(1, Report?.Apps.FirstOrDefault()?.ActiveSec ?? 1);

    // Windows' own parts and Rigsight itself aren't what anyone means by a session.
    private List<SessionInfo> _topSessions = [];
    public List<SessionInfo> TopSessions => _topSessions = Kept.Or(_topSessions,
        Report?.Sessions.Where(s => s.Category != Core.Settings.AppCategory.System).OrderByDescending(s => s.ActiveSec).Take(SessionsShown).ToList() ?? [], Kept.Values);

    /// <summary>How many of the longest sessions the card lists (the rest of each app's time is in Apps you used, each game's plays on Games).</summary>
    public const int SessionsShown = 5;

    private List<PeakRow> _peaks = [];

    /// <summary>The period's highs: temperatures, the graphics card's power, memory and CPU power (voltages are All sensors', the fastest download Network's).</summary>
    public List<PeakRow> Peaks => _peaks = Kept.Or(_peaks, BuildPeaks());

    private List<PeakRow> BuildPeaks()
    {
        var r = Report;
        if (r is null) return [];
        var rows = new List<PeakRow>();
        bool oneDay = IsDay && r.From.Date == r.To.AddTicks(-1).Date;
        string At(DateTime t) => oneDay ? t.ToString(TimeText.Fit("h:mm tt")) : IsDay ? t.ToString(TimeText.Fit("ddd h:mm tt")) : IsYear ? t.ToString(TimeText.Fit("d MMM, h:mm tt")) : t.ToString(TimeText.Fit("ddd d MMM, h:mm tt"));
        string When(Peak p) => At(p.Time);
        var tempBrush = new TempToBrushConverter();
        Brush TempBrush(double c) => (Brush)tempBrush.Convert(c, typeof(Brush), null, System.Globalization.CultureInfo.CurrentCulture);
        var plain = Controls.ChartPaint.TextBrush;

        if (r.CpuTempPeak is { } a) rows.Add(new(Lang.T("CPU temperature"), Units.TempShort(a.Value), When(a), a.App, TempBrush(a.Value)));
        if (r.GpuTempPeak is { } b) rows.Add(new(Lang.T("GPU temperature"), Units.TempShort(b.Value), When(b), b.App, TempBrush(b.Value)));
        if (r.GpuHotPeak is { } c) rows.Add(new(Lang.T("GPU hot spot"), Units.TempShort(c.Value), When(c), c.App, TempBrush(c.Value - 10)));
        if (r.GpuPowerPeak is { } g) rows.Add(new(Lang.T("GPU power (1-minute average)"), $"{g.Value:0} W", When(g), g.App, plain));
        if (r.RamPeak is { } m) rows.Add(new(Lang.T("Memory in use"), $"{m.Value:0.0} GB", When(m), m.App, plain));
        if (r.CpuPowerPeak is { } f) rows.Add(new(Lang.T("CPU power (1-minute average)"), $"{f.Value:0} W", When(f), f.App, plain));
        return rows;
    }

    partial void OnRangeChanged(ReportRange value) => _ = LoadAsync();
    partial void OnAnchorChanged(DateTime value) => _ = LoadAsync();
    /// <summary>Midnight passed with the window open (see <see cref="Controls.PeriodPicker.AfterMidnight"/>).</summary>
    public void NewDay(DateTime was)
    {
        var anchor = Controls.PeriodPicker.AfterMidnight(Range, Anchor, was, DateTime.Today);
        if (anchor != Anchor) { Anchor = anchor; return; }
        // The same report, in the new day's words ("Yesterday" is a date now).
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ReportAsk));
        OnPropertyChanged(nameof(ReportAskText));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(InsightsTitle));
        OnPropertyChanged(nameof(NoInsightsText));
        OnPropertyChanged(nameof(CoverageNote));
    }

    partial void OnCustomFromChanged(DateTime value) => CustomChanged();
    partial void OnCustomToChanged(DateTime value) => CustomChanged();

    // Both ends usually change together: one load for the pair.
    private bool _customPending;

    private void CustomChanged()
    {
        OnPropertyChanged(nameof(IsDay));
        OnPropertyChanged(nameof(IsMultiDay));
        OnPropertyChanged(nameof(IsYear));
        OnPropertyChanged(nameof(BarsTitle));
        OnPropertyChanged(nameof(BarsTitleShown));
        if (Range != ReportRange.Custom || _customPending) return;
        _customPending = true;
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(() =>
        {
            _customPending = false;
            _ = LoadAsync();
        });
    }

    private int _loadId;

    /// <param name="live">The page is on screen and the minute brought new figures (the window's own refresh): today's hour
    /// grows and the figures glide to them. Coming back to the page moves nothing (the user, 2026-11-06).</param>
    public async Task LoadAsync(bool live = false)
    {
        // Range and date can change together (e.g. "open yesterday"): only the latest load's results are shown.
        int id = ++_loadId;
        IsLoading = true;
        var range = Range;
        var anchor = Anchor;
        var (customFrom, customTo) = (CustomFrom, CustomTo);
        var period = (range, anchor, range == ReportRange.Custom ? customFrom : default, range == ReportRange.Custom ? customTo : default);
        if (Ready && _shown != period) _ = SwitchingAfterAsync(id);
        var first = await reports.FirstDayAsync();
        var report = range != ReportRange.Custom ? await reports.BuildAsync(range, anchor)
            : customTo > customFrom ? await reports.BuildCustomAsync(customFrom, customTo) : null;
        var crashes = report is null ? [] : await reports.CrashesAsync(report.From, report.To) ?? [];
        var changed = report is null ? [] : await reports.QueryAsync((db, _) =>
        {
            long from = Core.Data.TimeUtil.ToUnix(report.From), to = Core.Data.TimeUtil.ToUnix(report.To);
            var list = db.GetChanges(from, to);
            list.AddRange(Core.Stability.StorageChanges.From(db.GetDriveDays(from - 86400)).Where(c => c.Time >= report.From && c.Time < report.To));
            return list;
        }) ?? [];
        // Nothing recorded: why, said plainly (it said "the PC was off, or the background agent wasn't running" for both).
        string? why = null;
        if (report is not { HasData: true })
        {
            var (f, t) = report is { } r0 ? (r0.From, r0.To) : Controls.PeriodPicker.Bounds(range, anchor, customFrom, customTo);
            why = await reports.EmptyWhyAsync(f, t, Controls.PeriodPicker.Words(range, anchor));
        }
        if (id != _loadId) return;
        // The loader showed: it stays its least, then the new figures come in.
        if (Switching && DateTime.UtcNow - _coveredAt is var shown && shown < LeastShown)
        {
            await Task.Delay(LeastShown - shown);
            if (id != _loadId) return;
        }
        _emptyWhy = why;
        OnPropertyChanged(nameof(EmptyTitle));
        // A different period starts with short lists again; the minute refresh of the same one keeps them open.
        if (report?.From != Report?.From || report?.To != Report?.To) _crashLimit = CrashesPage;
        FirstDay = first;
        // Only another period moves (2026-11-06, the user: coming back to the page "should not animate").
        FiguresMove = _shown != period || live;
        LiveRefresh = live && _shown == period;
        // Another period: no kind picked (its kinds and days are another's).
        if (_shown != period) PickedKind = null;
        Report = report;
        Crashes = crashes;
        Changes = Kept.Or(Changes, ChangeLines(changed, changed.Any(ChangeEffects.IsMajor) ? await reports.ChangeResultsAsync() : new Dictionary<DateTime, ChangeResult>()));
        if (report is not null) _ = LoadGapsAsync(report, id);
        _shown = period;
        IsLoading = false;
        Switching = false;
        Ready = true;
    }

    public void ShowDay(DateTime day)
    {
        Range = ReportRange.Day;
        Anchor = day.Date;
    }

    /// <summary>The report over <paramref name="first"/> to <paramref name="last"/> (both whole days), as a custom range.</summary>
    public void ShowDays(DateTime first, DateTime last)
    {
        // The days first, then the range: one load.
        CustomFrom = first.Date;
        CustomTo = last.Date.AddDays(1);
        Range = ReportRange.Custom;
    }

    /// <summary>The report for the period of <paramref name="anchor"/>: a week, a month, a year.</summary>
    public void ShowPeriod(ReportRange range, DateTime anchor)
    {
        Range = range;
        Anchor = anchor.Date;
    }
}
