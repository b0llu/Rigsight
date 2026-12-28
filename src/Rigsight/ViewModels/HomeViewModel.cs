using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Converters;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Reports;
using Rigsight.Core.Settings;
using Rigsight.Core.Stability;
using Rigsight.Models;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>A line of one of Home's small cards: an icon in its colour (a theme brush's name), what it says, and a few words under it.</summary>
public sealed record HomeLine(string Icon, string Brush, string Text, string? Detail = null)
{
    /// <summary>What this change made better or worse, as a link to it; only on a change that did.</summary>
    public string? Result { get; init; }
    public string ResultBrush { get; init; } = "MutedBrush";
    /// <summary>The day of the change whose before and after the line (or its <see cref="Result"/>) opens.</summary>
    public DateTime? ChangeDay { get; init; }

    /// <summary>When, at the line's right ("Yesterday"): Home's lines are one statement, with nothing under them.</summary>
    public string? When { get; init; }
    /// <summary>The text's colour when it needs a look (amber) or is good news; null: the plain text colour.</summary>
    public string? TextBrush { get; init; }
    /// <summary>The page the line opens (see <see cref="InsightLinks"/>); a line about a change opens that change.</summary>
    public InsightOpens Opens { get; init; }
    /// <summary>The insight the line says (null: a change, a drive).</summary>
    public string? Key { get; init; }
    /// <summary>The game the line is about, which it opens (see <see cref="Insight.Game"/>).</summary>
    public string? Game { get; init; }
    public bool CanOpen => Opens != InsightOpens.None || ChangeDay is not null;
    /// <summary>A line in amber gets an AI button: what it means and what to do (a change's, from the Timeline's records).</summary>
    public bool IsWarm => TextBrush == "WarmBrush";
    public AiQuestion? Ask => IsWarm ? new(Lang.T($"{Text.TrimEnd('.')}. What does this mean, and what should I do?"), ChangeDay is null ? Core.Ai.AiPages.Home : Core.Ai.AiPages.Timeline) : null;
}

/// <summary>
/// A row of the recap card's list: an app with its time, or a line about the period. The card shows as many as fit
/// its height, the lowest <see cref="Rank"/>s first; the <see cref="Essential"/> ones are the least it shows.
/// </summary>
/// <summary>
/// Where a line of Home leads: its page, on the days it speaks of (<see cref="From"/> to <see cref="To"/>, as a week, a
/// month, a day or a custom range), with only the PC's own problems when that's what it counted.
/// </summary>
public sealed record HomeOpen(InsightOpens Opens, ReportRange Range, DateTime From, DateTime To, bool PcOnly, string? Game = null);

public sealed record RecapRow(AppStat? App, Insight? Line, int Rank, bool Essential, bool StartsLines = false)
{
    public bool IsApp => App is not null;
}

/// <summary>The period the recap card on Home shows: yesterday, or the last whole week, month or year.</summary>
public enum RecapPeriod { Yesterday, LastWeek, LastMonth, LastYear }

public sealed partial class HomeViewModel(ReportService reports, LiveData live) : ObservableObject
{
    public LiveData Live { get; } = live;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TodayTopApps), nameof(TodayTopMax), nameof(TodayInsights), nameof(DashboardInsights), nameof(HasTodayData), nameof(ShowLearning),
        nameof(TodayInternet), nameof(TodayInternetLine), nameof(ShowStandOut), nameof(LowerCards), nameof(DateText))]
    private Report? _today;

    /// <summary>What was downloaded today, and by what mostly ("Mostly Google Chrome"); a dash before anything is.</summary>
    public string TodayInternet => Today?.Net is { Down: > 0 } net ? Units.Data(net.Down) : "—";
    public string TodayInternetLine => Today is null ? ""
        // Windows stopped sending it: the total is until then, not today's (1.24).
        : Live.InternetSince is { } until ? Lang.T($"Until {AgentWords.Clock(until, DateTime.Now)}, not recorded since")
        : Today.Net is { Down: > 0 } net
        ? net.StalledSeconds >= Core.GapWords.LeastSeconds ? Lang.T($"{Units.Duration(net.StalledSeconds)} not recorded") : net.Apps.MaxBy(a => a.Use.Down) is { } top && top.Use.Down >= net.Down * 0.4 ? Lang.T($"Mostly {top.Name}") : Lang.T("Downloaded")
        : Lang.T("Nothing downloaded yet");

    /// <summary>"Learning your day" only once history has loaded and really has no apps yet.</summary>
    public bool ShowLearning => Loaded && TodayTopApps.Count == 0;

    /// <summary>The recap card's report: the period picked (yesterday until another is).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecapTopApps), nameof(RecapHasData), nameof(RecapInsights), nameof(RecapEmptyTitle), nameof(RecapEmptyText),
        nameof(RecapRows), nameof(RecapTopMax), nameof(RecapInternet), nameof(ShowRecapEmpty), nameof(ShowRecapCpuBusiest))]
    private Report? _recap;

    /// <summary>
    /// The recap's period has no CPU temperature on a standard account: its line says how busy the CPU got instead (a
    /// period that has one, read while admin rights were on for a while, says its peak as usual).
    /// </summary>
    public bool ShowRecapCpuBusiest => Live.StandardAccount && Recap is { CpuTempPeak: null, CpuLoadPeak: not null };

    /// <summary>Yesterday's report (the recap card's first period; the dashboard's Yesterday tile shows it whatever the card shows).</summary>
    public Report? Yesterday => _recaps.GetValueOrDefault(RecapPeriod.Yesterday);
    public bool YesterdayHasData => Yesterday is { HasData: true };
    public List<AppStat> YesterdayTopApps => TopApps(Yesterday);

    private void YesterdayChanged()
    {
        OnPropertyChanged(nameof(Yesterday));
        OnPropertyChanged(nameof(YesterdayHasData));
        OnPropertyChanged(nameof(YesterdayTopApps));
    }

    private static List<AppStat> TopApps(Report? r, int count = 3) => HomeCards.TopApps(r, count);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLearning), nameof(ShowRecapEmpty), nameof(ShowStandOut), nameof(LowerCards), nameof(ShowNoChanges))]
    private bool _loaded;

    // What a card says when it has nothing, only once the history has been read: until then it shows that it's loading.
    public bool ShowRecapEmpty => Loaded && !RecapLoading && !RecapHasData;
    public bool ShowNoChanges => Loaded && !HasChanges;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecapTitle), nameof(RecapArg), nameof(RecapNote), nameof(RecapAsk), nameof(RecapAskText), nameof(IsYesterday), nameof(IsLastWeek), nameof(IsLastMonth), nameof(IsLastYear),
        nameof(RecapDays))]
    private RecapPeriod _period;

    /// <summary>The periods there's history for, in order (a period only once it's whole and something was recorded in it).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastWeek), nameof(HasLastMonth), nameof(HasLastYear), nameof(HasPeriods))]
    private List<RecapPeriod> _periods = [RecapPeriod.Yesterday];

    public bool HasPeriods => Periods.Count > 1;
    public bool HasLastWeek => Periods.Contains(RecapPeriod.LastWeek);
    public bool HasLastMonth => Periods.Contains(RecapPeriod.LastMonth);
    public bool HasLastYear => Periods.Contains(RecapPeriod.LastYear);

    // The segmented control's buttons.
    public bool IsYesterday { get => Period == RecapPeriod.Yesterday; set { if (value) Period = RecapPeriod.Yesterday; } }
    public bool IsLastWeek { get => Period == RecapPeriod.LastWeek; set { if (value) Period = RecapPeriod.LastWeek; } }
    public bool IsLastMonth { get => Period == RecapPeriod.LastMonth; set { if (value) Period = RecapPeriod.LastMonth; } }
    public bool IsLastYear { get => Period == RecapPeriod.LastYear; set { if (value) Period = RecapPeriod.LastYear; } }

    /// <summary>
    /// The day the card's "Day" shows: yesterday, or, when the PC wasn't used yesterday, the last day it was (null:
    /// yesterday). A PC left off over a weekend opens on Friday's recap, not on an empty card.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecapTitle), nameof(RecapArg), nameof(RecapNote), nameof(RecapAsk), nameof(RecapAskText), nameof(RecapDays))]
    private DateTime? _lastUsedDay;

    /// <summary>The last day used stands in for yesterday (the "Day" recap, and that day isn't yesterday).</summary>
    private DateTime? StandIn => Period == RecapPeriod.Yesterday && LastUsedDay is { } day && day < DateTime.Today.AddDays(-1) ? day : null;

    public string RecapTitle => Period switch
    {
        RecapPeriod.LastWeek => Lang.T("Last 7 days"),
        RecapPeriod.LastMonth => Lang.T("Last 30 days"),
        RecapPeriod.LastYear => Lang.T("Last 12 months"),
        // A day of the last week by its name; an older one by its date.
        _ when StandIn is { } day => (DateTime.Today - day).TotalDays <= 6 ? day.ToString("dddd") : day.ToString("d MMMM"),
        _ => Lang.T("Yesterday"),
    };

    /// <summary>The recap's AI button: how the period went, from the Reports page's records.</summary>
    public AiQuestion RecapAsk => new(Period switch
    {
        RecapPeriod.LastWeek => Lang.T("How did my PC do in the last 7 days, and is anything worth a look?"),
        RecapPeriod.LastMonth => Lang.T("How did my PC do in the last 30 days, and is anything worth a look?"),
        RecapPeriod.LastYear => Lang.T("How did my PC do in the last 12 months, and is anything worth a look?"),
        _ when StandIn is { } day => Lang.T($"How did my PC do on {day:dddd d MMMM}, and is anything worth a look?"),
        _ => Lang.T("How did my PC do yesterday, and is anything worth a look?"),
    }, Core.Ai.AiPages.Reports);

    /// <summary>The button's words: the question it asks, following the tab (audit item 5, 2026-10-29).</summary>
    public string RecapAskText => Period switch
    {
        RecapPeriod.LastWeek => Lang.T("What stood out in the last 7 days?"),
        RecapPeriod.LastMonth => Lang.T("What stood out in the last 30 days?"),
        RecapPeriod.LastYear => Lang.T("What stood out in the last 12 months?"),
        _ when StandIn is { } day => (DateTime.Today - day).TotalDays <= 6 ? Lang.T($"What stood out on {day:dddd}?") : Lang.T($"What stood out on {day.ToString(TimeText.Fit("ddd d MMM"))}?"),
        _ => Lang.T("What stood out yesterday?"),
    };

    /// <summary>The first day of the history, for <see cref="RecapDays"/>.</summary>
    private DateTime? _firstDay;

    /// <summary>
    /// Under the title of the last 7 or 30 days or 12 months: the days they cover ("29 Oct – 4 Nov", "Nov 2025 – Oct 2026"),
    /// and from when they were recorded when the history starts inside them ("6 Oct – 4 Nov · recorded since 28 Oct").
    /// Without it a month that held only four days of history read as less than the week after it, and looked wrong
    /// (issue #7, 2026-11-05).
    /// </summary>
    public string? RecapDays => Period == RecapPeriod.Yesterday ? DayOf(StandIn ?? DateTime.Today.AddDays(-1), DateTime.Today) : DaysOf(Period, DateTime.Today, _firstDay);

    /// <summary>
    /// The Day recap's date under its title, saying what the title doesn't: "Wednesday, 4 November" under "Yesterday",
    /// the date under a day of the last week named by its day ("Monday"), the day's name under an older one titled by its date.
    /// </summary>
    internal static string DayOf(DateTime day, DateTime today) =>
        day == today.AddDays(-1) ? day.ToString("dddd, d MMMM") : (today - day).TotalDays <= 6 ? day.ToString("d MMMM") : day.ToString("dddd");

    internal static string DaysOf(RecapPeriod period, DateTime today, DateTime? firstDay)
    {
        var (range, anchor) = Bounds(period, today);
        var (from, to) = ReportBuilder.Bounds(range, anchor);
        var last = to.AddDays(-1);
        // They end yesterday (or last month), so the picker's own words for them are their dates.
        string days = PeriodWords.Label(range, from, today);
        return firstDay is { } first && first.Date > from && first.Date <= last ? Lang.T($"{days} · recorded since {first:d MMM}") : days;
    }

    /// <summary>Under the title when another day stands in for yesterday: why ("Not used for 2 days.").</summary>
    public string? RecapNote => StandIn is not { } day ? null
        : (int)(DateTime.Today - day).TotalDays - 1 is var idle && idle <= 1 ? Lang.T("Your PC wasn't used yesterday.") : Lang.T($"Your PC wasn't used for {idle} days.");

    /// <summary>What "Open full recap" asks the Reports page for (see ShellViewModel.Navigate).</summary>
    public string RecapArg => Period switch
    {
        RecapPeriod.LastWeek => "last-week",
        RecapPeriod.LastMonth => "last-month",
        RecapPeriod.LastYear => "last-year",
        _ when StandIn is { } day => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        _ => "yesterday",
    };

    // Each period's sentence whole; a day standing in for yesterday by its name.
    // These periods are over (they end yesterday, see Bounds), so nothing says "yet": an empty one stays empty.
    public string RecapEmptyTitle => Period switch
    {
        RecapPeriod.LastWeek => Lang.T("Not recorded in the last 7 days."),
        RecapPeriod.LastMonth => Lang.T("Not recorded in the last 30 days."),
        RecapPeriod.LastYear => Lang.T("Not recorded in the last 12 months."),
        _ when StandIn is not null => DayEmptyTitle(RecapTitle),
        _ => Lang.T("Not recorded yesterday."),
    };

    private static string DayEmptyTitle(string day) => Lang.T($"Not recorded on {day}.");

    public string RecapEmptyText => Period switch
    {
        RecapPeriod.LastWeek => Lang.T("A week's active time, most-used apps and highlights show here once a full week is on record."),
        RecapPeriod.LastMonth => Lang.T("A month's active time, most-used apps and highlights show here once a full month is on record."),
        RecapPeriod.LastYear => Lang.T("A year's active time, most-used apps and highlights show here once a full year is on record."),
        // A new install: the first day it recorded is today.
        _ when _firstDay is null || _firstDay == DateTime.Today => Lang.T("Your first recap shows here tomorrow."),
        _ => Lang.T("A day's active time, most-used apps and highlights show here once a full day is on record."),
    };

    // The hours just after noon and in the early evening carry their own context: a language whose day splits
    // differently (Spanish keeps "buenos días" until lunch and "buenas tardes" until about nine) says them its own way.
    public string Greeting => DateTime.Now.Hour switch
    {
        < 5 => Lang.T("Up late"),
        < 12 => Lang.T("Good morning"),
        < 14 => Lang.C("midday", "Good afternoon"),
        < 17 => Lang.T("Good afternoon"),
        < 21 => Lang.C("early evening", "Good evening"),
        _ => Lang.T("Good evening"),
    };

    /// <summary>"Monday, 28 December · Day started at 8:13 AM"; the date alone until today has a start.</summary>
    public string DateText => DateTime.Now.ToString("dddd, d MMMM") + (Today is { } t && InsightEngine.DayStartLine(t) is { } started ? " · " + started : "");

    public bool HasTodayData => Today is { HasData: true };
    public List<AppStat> TodayTopApps => HomeCards.TopToday(Today);
    public double TodayTopMax => Math.Max(1, TodayTopApps.FirstOrDefault()?.ActiveSec ?? 1);
    // Home already shows the time totals and the most-used apps, so those lines are left out here (HomeCards).
    private static readonly HashSet<string> ShownElsewhere = ["screen", "top-app"];

    // Today's internet in a line is for looking back (the recap), not news while the day goes on. What PC health says
    // (a game hotter than usual, the PC's problems, a fan) isn't said here again: one fact, one line on Home. Each line is
    // read as its one statement (Insight.Line), opening a page only where it has more.
    private static readonly HashSet<string> InHealth = ["usual-heat", "usual-problems", "usual-power", "fan-stopped", "fan-slower", "fan-older"];
    public List<Insight> TodayInsights => Core.Startup.StartupReport.WithStartLine(HomeCards.HomeStandOut(Today, InHealth), StartLine);

    /// <summary>Today's first full start, when it was clearly longer than its usual (1.22.0): said in "What stands out today".</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TodayInsights), nameof(ShowStandOut), nameof(LowerCards))] private Insight? _startLine;

    /// <summary>The card is there only while it has something the rest of Home doesn't say.</summary>
    public bool ShowStandOut => Loaded && TodayInsights.Count > 0;
    /// <summary>The cards along Home's foot, side by side.</summary>
    public int LowerCards => ShowStandOut ? 3 : 2;

    /// <summary>A dashboard's highlights: today's lines with what PC health says on Home (a dashboard has no PC health).</summary>
    public List<Insight> DashboardInsights => HomeCards.StandOut(Today);

    public bool RecapHasData => Recap is { HasData: true };
    /// <summary>The most apps and lines the recap card lists (it shows as many of them as fit its height).</summary>
    public const int RecapMost = 8;

    public List<AppStat> RecapTopApps => TopApps(Recap, RecapMost);
    public double RecapTopMax => Math.Max(1, RecapTopApps.FirstOrDefault()?.ActiveSec ?? 1);
    /// <summary>What the period downloaded, on the card's line of figures (null: nothing recorded).</summary>
    public string? RecapInternet => Recap?.Net is { Down: > 0 } net ? Units.Data(net.Down) : null;

    /// <summary>The recap's lines, most telling first, the period's internet in a line always among the first three.</summary>
    public List<Insight> RecapInsights
    {
        get
        {
            if (Recap is null) return [];
            var net = Recap.Insights.FirstOrDefault(i => i.Key == "net-recap");
            var lines = Recap.Insights.Where(i => !ShownElsewhere.Contains(i.Key) && i.Key != "net-recap").Take(net is null ? RecapMost : RecapMost - 1).ToList();
            if (net is not null) lines.Insert(Math.Min(2, lines.Count), net);
            return lines;
        }
    }

    /// <summary>
    /// The card's list: the apps, then the lines. Three apps and two lines are the least it shows; with room to spare
    /// (the card is as tall as the one beside it) a line and an app more come in by turns.
    /// </summary>
    public List<RecapRow> RecapRows => RowsOf(RecapTopApps, RecapInsights);

    internal static List<RecapRow> RowsOf(IReadOnlyList<AppStat> apps, IReadOnlyList<Insight> lines)
    {
        const int LeastApps = 3, LeastLines = 2;
        int AppRank(int i) => i < LeastApps ? i : LeastApps + LeastLines + (i - LeastApps) * 2 + 1;
        int LineRank(int i) => i < LeastLines ? LeastApps + i : LeastApps + LeastLines + (i - LeastLines) * 2;
        return [.. apps.Select((a, i) => new RecapRow(a, null, AppRank(i), i < LeastApps)),
                .. lines.Select((l, i) => new RecapRow(null, l, LineRank(i), i < LeastLines, StartsLines: i == 0))];
    }

    private readonly Dictionary<RecapPeriod, Report?> _recaps = [];
    private DateTime _recapsFor;

    /// <summary>History was cleared: the recaps read before it say days that are gone, so they're read again.</summary>
    public void OnHistoryCleared()
    {
        _recapsFor = default;
        _recaps.Clear();
        _ = LoadRecapAsync();
    }
    private int _recapLoad;

    /// <summary>
    /// The period's bounds: whole days, ending before today, as the Day recap is yesterday. The last 7 and 30 days end
    /// yesterday; the last 12 months end with last month (12 whole months, a bar each).
    /// </summary>
    public static (ReportRange Range, DateTime Anchor) Bounds(RecapPeriod period, DateTime today) => period switch
    {
        RecapPeriod.LastWeek => (ReportRange.Week, today.AddDays(-1)),
        RecapPeriod.LastMonth => (ReportRange.Month, today.AddDays(-1)),
        RecapPeriod.LastYear => (ReportRange.Year, new DateTime(today.Year, today.Month, 1).AddDays(-1)),
        _ => (ReportRange.Day, today.AddDays(-1)),
    };

    /// <summary>
    /// The periods to offer, from when history starts: each once it's whole, and once history reaches back past the
    /// shorter one before it (all of it in the last 7 days, the last 30 days would show the same and no more).
    /// </summary>
    public static List<RecapPeriod> PeriodsFor(DateTime? firstDay, DateTime today)
    {
        var list = new List<RecapPeriod> { RecapPeriod.Yesterday };
        if (firstDay is not { } first) return list;
        var shorterFrom = today.AddDays(-1);
        foreach (var period in new[] { RecapPeriod.LastWeek, RecapPeriod.LastMonth, RecapPeriod.LastYear })
        {
            var (range, anchor) = Bounds(period, today);
            var (from, to) = ReportBuilder.Bounds(range, anchor);
            if (first < shorterFrom && to <= today) list.Add(period);
            shorterFrom = from;
        }
        return list;
    }

    partial void OnPeriodChanged(RecapPeriod value) => _ = LoadRecapAsync();

    public async Task RefreshAsync()
    {
        OnPropertyChanged(nameof(Greeting));
        OnPropertyChanged(nameof(DateText));
        Today = await reports.BuildAsync(ReportRange.Day, DateTime.Today);
        TilesFromHistory();
        StartLine = await reports.QueryAsync((db, _) => Core.Startup.StartupReport.HomeInsight(db, DateTime.Now));
        await LoadCardsAsync();
        if (_recapsFor != DateTime.Today)
        {
            _recapsFor = DateTime.Today;
            _recaps.Clear();
            LastUsedDay = null;
            _dayRecap = LoadDayRecapAsync();
        }
        // Another refresh may be the one reading the recap (the window asks again once the agent answers): this one
        // is done when that is. It used to say "loaded" on its own, and Home said there was no history for yesterday
        // until the recap came in.
        if (_dayRecap is { } reading) await reading;
        Loaded = true;
    }

    private Task? _dayRecap;

    private async Task LoadDayRecapAsync()
    {
        _firstDay = await reports.FirstDayAsync();
        Periods = PeriodsFor(_firstDay, DateTime.Today);
        OnPropertyChanged(nameof(RecapDays));
        OnPropertyChanged(nameof(RecapEmptyText));
        if (!Periods.Contains(Period)) Period = RecapPeriod.Yesterday;
        await LoadRecapAsync();
        YesterdayChanged();
    }

    // ── The two small cards beside "What stands out today" ──

    /// <summary>The latest changes on the Timeline, newest first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges), nameof(ShowNoChanges))]
    private IReadOnlyList<HomeLine> _changes = [];
    public bool HasChanges => Changes.Count > 0;

    /// <summary>A line each for crashes, drives and fans: fine, or what needs a look.</summary>
    [ObservableProperty] private IReadOnlyList<HomeLine> _health = [];

    // ── "I know about this" (1.21.0): a PC health line hidden from What to try, behind "1 hidden" with Show again ──

    private IReadOnlyList<HomeLine> _allHealth = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHidden), nameof(HiddenText))]
    private IReadOnlyList<HomeLine> _hiddenHealth = [];
    public bool HasHidden => HiddenHealth.Count > 0;
    public string HiddenText => HiddenHealth.Count == 1 ? Lang.T("1 hidden") : Lang.T($"{HiddenHealth.Count} hidden");

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HiddenChevron))] private bool _hiddenOpen;
    public string HiddenChevron => HiddenOpen ? "" : "";

    [RelayCommand] private void ToggleHidden() => HiddenOpen = !HiddenOpen;

    [RelayCommand]
    private void ShowAgain(HomeLine? line)
    {
        if (line?.Key is { Length: > 0 } key) TryActions.ShowAgain(key);
    }

    /// <summary>
    /// The amber lines someone said they know about leave PC health, until one reads worse than when it was hidden (any
    /// of its figures higher): then it comes back by itself. Home notes how each read the first time it hides it.
    /// </summary>
    private void SplitHidden()
    {
        var shown = new List<HomeLine>();
        var hidden = new List<HomeLine>();
        foreach (var line in _allHealth)
        {
            if (line.IsWarm && line.Key is { Length: > 0 } key && TryActions.HiddenAs(key) is { } was)
            {
                if (was.Length == 0) TryActions.NoteHidden(key, line.Text);
                else if (TryActions.Worse(was, line.Text)) { TryActions.ShowAgain(key, quiet: true); shown.Add(line); continue; }
                hidden.Add(line);
            }
            else shown.Add(line);
        }
        Health = Kept.Or(Health, shown);
        HiddenHealth = Kept.Or(HiddenHealth, hidden);
        if (hidden.Count == 0) HiddenOpen = false;
    }

    /// <summary>How many lines each small card holds.</summary>
    public const int CardLines = 4;

    private bool _tryHooked;

    /// <summary>
    /// Counts the card loads started. Home opening and each change in the agent's state start one, often several at
    /// once; only the newest one's lines are kept, and an older one is done when the newest is.
    /// </summary>
    private int _cardsRun;
    private Task _cardsLoad = Task.CompletedTask;

    private Task LoadCardsAsync() => _cardsLoad = LoadCardsAsync(++_cardsRun);

    private async Task LoadCardsAsync(int run)
    {
        if (!_tryHooked)
        {
            _tryHooked = true;
            TryActions.Changed += SplitHidden;
            TryActions.News += () => _ = LoadCardsAsync();
        }
        var now = DateTime.Now;
        var read = await reports.QueryAsync((db, s) => HomeCards.Read(db, s, now));
        var results = await reports.ChangeResultsAsync();
        if (run != _cardsRun) { await _cardsLoad; return; } // a newer load started meanwhile: its lines are the ones shown
        var isNews = TryActions.Settings is { } settings ? HomeNews.Of(settings.Current.Try, now) : null;
        var changeLines = HomeChangeLines(read?.Changes ?? [], now.Date, results, isNews);
        // One fact, one line: a change that made things worse, on top of "What changed lately", isn't said again here.
        var worse = WorseLine(results, now.Date, isNews);
        if (worse is not null && changeLines.Any(l => l.ChangeDay == worse.ChangeDay)) worse = null;
        Changes = Kept.Or(Changes, changeLines);
        // Built here and handed over whole: adding the slow line to _allHealth after the wait below added it again for
        // each load that overlapped ("The Witcher 3 froze 3 times" three times in PC health).
        var health = HealthLines(Today, read?.Problems ?? [], read?.Mains ?? 0, Live.Drives, HomeCards.Fullest(), worse, read?.MainsLikely, read?.Wear, Gaps(read));
        var slow = await reports.QueryAsync((db, s) => Core.Slow.SlowHome.Read(db, s, now));
        if (run != _cardsRun) { await _cardsLoad; return; }
        if (slow is not null)
            health = HomeCards.HealthOrder([.. health, new HomeLine(slow.Icon, InsightBrushConverter.KeyOf(slow), slow.Line) { TextBrush = "WarmBrush", Opens = slow.Opens, Key = slow.Key }],
                null, true, l => l.TextBrush == "WarmBrush");
        _allHealth = health;
        SplitHidden();
        foreach (var day in changeLines.Concat(health).Select(l => l.ChangeDay).OfType<DateTime>().Distinct())
            if (results.TryGetValue(day, out var shown)) TryActions.ShowResult(shown);
    }

    /// <summary>How long after a change what it did can still be on Home (<see cref="HomeCards.PinDays"/>).</summary>
    internal const int PinDays = HomeCards.PinDays;

    /// <summary>
    /// PC health's line for a change that made things worse, when it's likely the change and still news: the only
    /// result Home calls out on its own.
    /// </summary>
    internal static HomeLine? WorseLine(IReadOnlyDictionary<DateTime, Core.Reports.ChangeResult> results, DateTime today, Func<ChangeResult, bool>? isNews = null) =>
        HomeCards.Worse(results, today, isNews) is { } r
            ? new HomeLine("\uE7BA", "WarmBrush", r.Said) { ChangeDay = r.Day, TextBrush = "WarmBrush" }
            : null;

    /// <summary>
    /// "What changed lately" as Home reads it (worked out in <see cref="HomeCards.Changes"/>): each change in a few words
    /// with when at the right; the latest big change that made something better or worse stays on top while it's news, as
    /// what it did, opening its before and after.
    /// </summary>
    internal static List<HomeLine> HomeChangeLines(IEnumerable<SystemChange> changes, DateTime today, IReadOnlyDictionary<DateTime, Core.Reports.ChangeResult> results, Func<ChangeResult, bool>? isNews = null) =>
        [.. HomeCards.Changes(changes, today, results, CardLines, isNews).Select(l => ChangeLines([l.Change], 1, _ => "")[0] with
        {
            Text = l.Text, Detail = null, When = l.When, ChangeDay = l.ChangeDay,
            TextBrush = l.Tone is null ? null : l.Tone == Core.Reports.EffectTone.Worse ? "WarmBrush" : "GoodBrush",
        })];

    /// <summary>A change in a few words: an app update without its version ("Google Chrome updated").</summary>
    internal static string Brief(string title) => HomeCards.Brief(title);

    /// <summary>Opens a change's before and after on the Timeline.</summary>
    public Action<DateTime>? OpenChange { get; set; }

    /// <summary>Opens the page a line leads to (set by the window).</summary>
    public Action<HomeOpen>? Open { get; set; }

    /// <summary>
    /// Opens another page (set by the window): the page's own, not the window's looked up from the page, which a page kept
    /// while another is on screen can't find (a binding error each time; the gate, 2026-11-11).
    /// </summary>
    public Action<string>? GoTo { get; set; }

    [RelayCommand]
    private void Go(string page) => GoTo?.Invoke(page);

    /// <summary>The sidebar (set by the window), for the card about a new page or All pages at the top of Home.</summary>
    public SidebarViewModel? Sidebar
    {
        get => _sidebar;
        set => SetProperty(ref _sidebar, value);
    }
    private SidebarViewModel? _sidebar;

    /// <summary>Opens Your usual (set by the window): every usual this PC has, and what each one not there yet needs.</summary>
    public Action? ShowUsual { get; set; }

    [RelayCommand]
    private void OpenUsual() => ShowUsual?.Invoke();

    /// <summary>Reads Your usual ahead, as the pointer or keyboard reaches its link (set by the window).</summary>
    public Action? PrefetchUsual { get; set; }

    // PC health speaks of the last 7 days (today's usual); today's lines of today; the recap's of its period.
    [RelayCommand]
    private void OpenLine(HomeLine line)
    {
        if (line.Key == Core.Slow.SlowHome.Key) TryActions.OpenSlow();
        if (line.ChangeDay is { } day) OpenChange?.Invoke(day);
        else if (line.Opens == InsightOpens.YourUsual) ShowUsual?.Invoke();
        else if (line.Opens == InsightOpens.Sensors) OpenSensors?.Invoke();
        else if (line.Opens != InsightOpens.None) Open?.Invoke(OpenOf(line.Opens, line.Key, Today) with { Game = line.Game });
    }

    [RelayCommand]
    private void OpenInsight(Insight line)
    {
        if (line.Opens != InsightOpens.None) Open?.Invoke(OpenOf(line.Opens, line.Key, Today) with { Game = line.Game });
    }

    [RelayCommand]
    private void OpenRecapInsight(Insight line)
    {
        if (line.Opens != InsightOpens.None) Open?.Invoke(OpenOf(line.Opens, line.Key, Recap) with { Game = line.Game });
    }

    /// <summary>
    /// Where a line of <paramref name="r"/> leads: a crash or an app's crashes on its own period; what a day says against
    /// the usual, or of the PC's problems, on the 7 days to its end (as PcUsual reads a day); a week's or month's on it.
    /// </summary>
    internal static HomeOpen OpenOf(InsightOpens opens, string? key, Report? r)
    {
        var (range, from, to) = r is null ? (ReportRange.Day, DateTime.Today, DateTime.Today.AddDays(1)) : (r.Range, r.From, r.To);
        if (key is not ("crash" or "app-crashes" or Core.Startup.StartupReport.HomeKey) && ReportBuilder.IsDayLike(range, from, to))
        {
            var end = to.TimeOfDay == TimeSpan.Zero ? to : to.Date.AddDays(1);
            (range, from, to) = (ReportRange.Custom, end.AddDays(-7), end);
        }
        return new HomeOpen(opens, range, from, to, key is "pc-problems" or "usual-problems" or "usual-power" or "power-cuts");
    }

    /// <summary>The latest <paramref name="count"/> changes, newest first, each with its icon, its colour and what <paramref name="detail"/> says under it.</summary>
    internal static List<HomeLine> ChangeLines(IEnumerable<SystemChange> changes, int count, Func<SystemChange, string> detail, Func<SystemChange, string>? text = null) =>
        [.. changes.OrderByDescending(c => c.Time).Take(count).Select(c =>
        {
            var (icon, brush) = c.Kind switch
            {
                ChangeKind.Driver => ("\uE950", "GpuBrush"),
                ChangeKind.WindowsUpdate or ChangeKind.Windows => ("\uE777", "GpuBrush"),
                ChangeKind.AppInstalled => ("\uE896", "CpuBrush"),
                ChangeKind.AppRemoved => ("\uE74D", "CpuBrush"),
                ChangeKind.AppUpdated => ("\uE72C", "CpuBrush"),
                ChangeKind.GameUpdated => ("\uE7FC", "CpuBrush"),
                ChangeKind.Hardware or ChangeKind.Firmware => ("\uE964", "PurpleBrush"),
                ChangeKind.Storage => ("\uEDA2", "PurpleBrush"),
                _ => ("\uE713", "MutedBrush"),
            };
            return new HomeLine(icon, brush, text?.Invoke(c) ?? c.Shown, detail(c));
        })];

    /// <summary>"Today", "Yesterday", the day's name within a week, else its date.</summary>
    internal static string DayWord(DateTime day, DateTime today) => HomeCards.DayWord(day, today);

    internal static string FullText(string root, long usedBytes, long totalBytes) => HomeCards.FullText(root, usedBytes, totalBytes);

    /// <summary>
    /// PC health, a statement a line: the PC's own parts against its usual, worded once in Core (UsualLines.Health, the
    /// same words as the insight list), then the drives. Where a line opens comes from InsightLinks alone. A change that
    /// made things worse is said here unless PC health already says what it did (a game hotter than usual): then the
    /// change itself is in "What changed lately", and saying it twice here would be the same fact again.
    /// </summary>
    /// <param name="mainsLikely">Of <paramref name="mains"/>, the likely power cuts (the rest were possibly the power); null: all of them.</param>
    internal static List<HomeLine> HealthLines(Report? today, IReadOnlyCollection<CrashKind> problems, int mains, IEnumerable<DriveSummary> drives, string? fullest, HomeLine? worseChange, int? mainsLikely = null, Insight? wear = null, HealthGaps? gaps = null)
    {
        // The lines and their order are worked out in Core (HomeCards), where the widgets' PC health tile reads them too.
        var parts = HomeCards.Health(today, problems, mains, [.. drives.Select(d => new DriveCheck(d.Name, d.HasHealth, d.HealthReason is not null))], fullest, mainsLikely, wear, gaps);
        var lines = parts.Select(i => new HomeLine(i.Icon, InsightBrushConverter.KeyOf(i), i.Line)
            { TextBrush = HomeCards.NeedsLook(i) ? "WarmBrush" : HomeCards.IsGrey(i) ? "MutedBrush" : null, Opens = i.Opens, Key = i.Key, Game = i.Game }).ToList();
        return HomeCards.HealthOrder(lines, worseChange, HomeCards.HeatSaid(parts), l => l.TextBrush == "WarmBrush");
    }

    /// <summary>The picked period's report, built once a day and kept; only the latest pick's result is shown.</summary>
    private async Task LoadRecapAsync()
    {
        var period = Period;
        int id = ++_recapLoad;
        if (!_recaps.TryGetValue(period, out var report))
        {
            // The card's title is the new period's already: its figures are still the last one's until this is read.
            RecapLoading = true;
            var (range, anchor) = Bounds(period, DateTime.Today);
            report = await reports.BuildAsync(range, anchor);
            // Nothing yesterday: the last day the PC was used, if there is one.
            if (period == RecapPeriod.Yesterday && report is not { HasData: true })
            {
                LastUsedDay = await reports.LastUsedDayAsync(DateTime.Today);
                if (LastUsedDay is { } day && await reports.BuildAsync(ReportRange.Day, day) is { HasData: true } last) report = last;
                else LastUsedDay = null;
            }
            _recaps[period] = report;
            if (period == RecapPeriod.Yesterday) YesterdayChanged();
        }
        if (id != _recapLoad) return;
        Recap = report;
        RecapLoading = false;
    }

    /// <summary>
    /// A period was just picked and its report isn't read yet: the card hides the last period's figures (they keep
    /// their room, so nothing moves) and shows a loader over them.
    /// </summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowRecapEmpty))] private bool _recapLoading;
}
