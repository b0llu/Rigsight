using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;
using Rigsight.Core.Stability;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>A kind of change to show, with how many there are ("Drivers (4)").</summary>
public sealed record TimelineFilter(string Key, string Name, int Count)
{
    public string Label => $"{Name} ({Count:N0})";

    /// <summary>The kind's colour, as a square before its name; null for a list that isn't one kind.</summary>
    public string? Brush => TimelineKinds.BrushOf(Key);
}

/// <summary>A kind of line ticked or not under the page's Fold list: two or more of it on a day fold into one line.</summary>
public sealed partial class FoldChoice(string key, string name, bool on, Action changed) : ObservableObject
{
    public string Key => key;
    public string Name => Lang.T(name);

    [ObservableProperty] private bool _isOn = on;

    partial void OnIsOnChanged(bool value) => changed();
}

/// <summary>One line under a day: a change, a problem, or the kinds ticked under Fold folded into one line. Under a
/// month: one kind of change that month (its drivers, its app updates) folded into one.</summary>
public sealed partial class TimelineEntry : ObservableObject
{
    public string TimeText { get; init; } = "";

    /// <summary>Said on hover when the time isn't the exact moment ("Between 7:10 PM and 7:20 PM").</summary>
    public string? TimeTip { get; init; }
    public string Icon { get; init; } = "";
    public string Title { get; init; } = "";
    /// <summary>A game's update: the game it's about (see <see cref="Core.Games.GameEntry.Key"/>), which the line opens.</summary>
    public string? GameKey { get; init; }
    public string? Detail { get; init; }

    /// <summary>A muted line under the title (a stretch of sound dropouts' possible cause, a marked problem's device file).</summary>
    public string? Note { get; init; }
    public bool HasNote => Note is { Length: > 0 };

    /// <summary>A driver keeping the CPU busy much longer than usual (issue #15 follow-up): the whole line opens what happened.</summary>
    public Core.Drivers.DelayStretch? Delay { get; init; }
    public bool IsDelay => Delay is not null;

    /// <summary>Drivers, Windows and hardware stand out: they're what a PC-wide problem usually comes from.</summary>
    public bool IsKey { get; init; }

    /// <summary>A change that can move the whole PC (see <see cref="TimelineKinds.IsBig"/>): on a soft panel, its icon in a coloured square.</summary>
    public bool IsBig { get; init; }

    /// <summary>Under a big change with no versions ("New in this PC").</summary>
    public string? BigNote { get; init; }
    public bool HasBigNote => BigNote is { Length: > 0 };
    public bool HasVersions => VersionTo.Length > 0;

    /// <summary>A quiet line (about RigSight's background agent): its text in the muted grey.</summary>
    public bool IsQuiet { get; init; }

    /// <summary>The palette brush for the line's title: text for a change, hot for a problem.</summary>
    public string Brush { get; init; } = "TextBrush";
    public string IconBrush { get; init; } = "MutedBrush";

    /// <summary>A problem's day, to open on the Crashes page.</summary>
    public DateTime? CrashDay { get; init; }

    /// <summary>The first day of the problems a line folds together ("12–15 Oct"): the Crashes page opens on all of them.</summary>
    public DateTime? CrashFrom { get; init; }

    /// <summary>The problem's own time, where the line is one problem: it opens as its own case.</summary>
    public DateTime? CrashTime { get; init; }
    public string OpenText => CrashTime is null ? Lang.T("See on Crashes") : Lang.T("Open");
    public bool IsProblem => CrashDay is not null;

    /// <summary>One of the PC's own problems (a blue screen, a sudden shut-off, a graphics driver reset): on a red-tinted panel with a red rail.</summary>
    public bool IsPcProblem { get; init; }

    /// <summary>What this change made better or worse (see <see cref="Core.Reports.ChangeEffects"/>); null for nearly every change.</summary>
    public Core.Reports.ChangeResult? Result { get; set; }
    public bool HasResult => Result is not null;
    public string ResultBrush => Result?.Tone == Core.Reports.EffectTone.Worse ? "WarmBrush" : "GoodBrush";
    public string ResultIcon => Result is null ? "" : Models.ChangeCase.ResultIcon(Result);
    public string ResultSure => Result?.Sure.ToString() ?? "";
    public List<ResultPair> ResultPairs => Result is null ? [] : [.. Result.Pairs.Select(ResultPair.Of)];
    /// <summary>A change that made something worse: its AI button asks whether the change is why ("Is it the driver?").</summary>
    public bool HasResultAsk => Result?.Tone == Core.Reports.EffectTone.Worse;
    public string ResultAskText => Result?.Changes is [{ IsGraphicsDriver: true }] ? Lang.T("Is it the driver?") : Lang.T("Did this cause it?");
    public AiQuestion? ResultAsk => Result is { Tone: Core.Reports.EffectTone.Worse } r
        ? new(Lang.T($"{r.Said}. Did {Core.Reports.ChangeEffects.InLine(r.Changes, r.Day)} cause this?"), Core.Ai.AiPages.Timeline) : null;

    // ── The before and after card (approved mock-up B, 2026-11-24): the figures in a soft panel, how sure under them ──

    /// <summary>
    /// The card's figures: only what moved. One reading: each side as a figure of its own under its window ("11 DAYS
    /// BEFORE" / "57°" / "4h 29m of play"). Several: each reading with its before and after ("LONGEST, USUALLY" / "1.1 → 2.9 ms").
    /// </summary>
    public List<CardFigure> CardFigures
    {
        get
        {
            if (Result is not { } r) return [];
            var moved = r.Pairs.Where(p => p.Tone != Core.Reports.EffectTone.Same).ToList();
            if (moved.Count == 0) moved = [.. r.Pairs.Take(1)];
            string Brush(Core.Reports.ChangeFigure f) => f.Tone switch { Core.Reports.EffectTone.Worse => "WarmBrush", Core.Reports.EffectTone.Better => "GoodBrush", _ => "TextBrush" };
            if (moved.Count > 1)
                return [.. moved.Select(f => new CardFigure(f.Label.ToUpper(System.Globalization.CultureInfo.CurrentCulture), f.Before, f.After, Brush(f), null))];
            var one = moved[0];
            // Each side's own amount: the play compared for a temperature, the hours of use for a count of problems.
            var before = r.Days.Where(d => d.Day < r.Day).ToList();
            var after = r.Days.Where(d => d.Day > r.Day).ToList();
            string? Sub(List<Core.Reports.ChangeDay> days) =>
                one.Problems ? Lang.T($"{days.Sum(d => d.Hours):0}h of use")
                : r.TempLabel is not null && days.Sum(d => d.Minutes) is int m and > 0 ? Lang.T($"{Core.Units.Duration(m * 60.0)} of play") : null;
            string was = r.DaysBefore == 1 ? Lang.T("1 DAY BEFORE") : Lang.T($"{r.DaysBefore} DAYS BEFORE");
            string now = r.Open ? Lang.T($"{r.DaysAfter} DAYS SINCE") : Lang.T($"{r.DaysAfter} DAYS AFTER");
            return [new(was, null, one.Before, "MutedBrush", Sub(before)), new(now, null, one.After, Brush(one), Sub(after))];
        }
    }

    /// <summary>How sure, its first sentence bold: "Possibly, not likely." and the reason after it.</summary>
    public string SureHead => Result?.SureLine is { Length: > 0 } s && s.IndexOf(". ", StringComparison.Ordinal) is int i and > 0 ? s[..(i + 1)] : Result?.SureLine ?? "";
    public string SureRest => Result?.SureLine is { Length: > 0 } s && s.IndexOf(". ", StringComparison.Ordinal) is int i and > 0 ? s[(i + 1)..] : "";

    /// <summary>The lines folded into this one, newest first: each at its own time when opened.</summary>
    public List<TimelineEntry> Children { get; init; } = [];
    public bool HasChildren => Children.Count > 0;

    /// <summary>A folded line's own line opens something (a crash, a driver mark, a game): lit on hover, with an arrow.</summary>
    public bool CanOpen => IsDelay || IsSlow || IsProblem || GameKey is not null || DriverKey is not null;

    /// <summary>What a screen reader says for a folded line: its title and its grey part.</summary>
    public string SpokenName => HasVersions ? SpokenDriver : Detail is { Length: > 0 } d ? $"{Title}, {d}" : Title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleText))]
    private bool _isExpanded;

    /// <summary>What opening and closing the folded lines is called (a month's line holds changes, not versions).</summary>
    public string ShowText { get; init; } = Lang.T("Show versions");
    public string HideText { get; init; } = Lang.T("Hide versions");
    public string ToggleText => IsExpanded ? HideText : ShowText;

    /// <summary>Which of a row's folded lines this is (a month has one per kind of change), to keep it open when rebuilt.</summary>
    public string Key { get; init; } = "";
}

/// <summary>
/// One figure in the before and after card's panel: a small caps label over the value (with the value before it and an
/// arrow, when <see cref="Was"/> is set), and a quieter line under it.
/// </summary>
public sealed record CardFigure(string Label, string? Was, string Now, string NowBrush, string? Sub)
{
    public bool HasWas => Was is not null;
    public bool HasSub => Sub is { Length: > 0 };
}

/// <summary>A reading before a change and since, for its card: "GPU in Crimson Desert  71° → 77°".</summary>
public sealed record ResultPair(string Label, string Before, string After, string AfterBrush)
{
    public static ResultPair Of(Core.Reports.ChangeFigure f) => new(f.Label, f.Before, f.After,
        f.Tone switch { Core.Reports.EffectTone.Worse => "WarmBrush", Core.Reports.EffectTone.Better => "GoodBrush", _ => "TextBrush" });
}

/// <summary>A day on the timeline with everything that happened on it, newest first.</summary>
public sealed partial class TimelineDay : ObservableObject
{
    public DateTime Day { get; init; }
    public string Title { get; init; } = "";
    public string SubTitle { get; init; } = "";

    /// <summary>"SEPTEMBER 2026" above the first day shown of each month (by month: "2026" above each year's first month).</summary>
    public string? Month { get; init; }
    public List<TimelineEntry> Entries { get; init; } = [];

    /// <summary>The dot on the line, in the colour of what matters most that day (see <see cref="TimelineKinds.NodeOf"/>), larger for a problem or a big change.</summary>
    public string NodeBrush { get; init; } = "CpuBrush";
    public bool NodeBig { get; init; }

    /// <summary>Its day in the calendar is under the pointer.</summary>
    [ObservableProperty] private bool _isLit;

    /// <summary>Not a day: a whole month in one row (grouped by month), a line for each kind of change in it.</summary>
    public bool IsSummary { get; init; }
}

/// <summary>
/// A day in the calendar (or a blank before the 1st). What's on it can change while the month stays (another filter),
/// and another month moves it to another day: the cell is kept and told, so the calendar's buttons aren't built again.
/// </summary>
public sealed partial class CalendarCell(DateTime? day) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text))]
    [NotifyPropertyChangedFor(nameof(Label))]
    private DateTime? _day = day;

    public string Text => Day?.Day.ToString() ?? "";
    /// <summary>For screen readers: the whole date.</summary>
    public string Label => Day?.ToString("D") ?? "";

    [ObservableProperty] private bool _hasAny;

    [ObservableProperty] private bool _onlyProblems;

    /// <summary>Its dots' palette brushes, up to three (see <see cref="TimelineKinds.DotsOf"/>).</summary>
    [ObservableProperty] private IReadOnlyList<string> _dots = [];

    /// <summary>The day at the top of the list: outlined.</summary>
    [ObservableProperty] private bool _inView;

    /// <summary>Its day in the list is under the pointer.</summary>
    [ObservableProperty] private bool _isHovered;

    [ObservableProperty] private bool _isToday;
    [ObservableProperty] private string? _tip;

}

/// <summary>A month in the calendar's year view, with how much happened in it.</summary>
public sealed record CalendarMonthCell(DateTime Month, int Count, bool IsCurrent)
{
    public string Text => Month.ToString("MMM");
    public string Label => TimeText.At(Month, "MMMM yyyy");
    public bool HasAny => Count > 0;
    public string CountText => Count > 0 ? Count.ToString("N0") : "";
}

/// <summary>
/// A line of "This PC now" (approved mock-up timeline-colours v3): its icon in a square of its rows' colour, what it is, its
/// value at the right, and a quiet line under it saying when it last changed and from what, where RigSight saw that; with
/// a link to what that change made better or worse, where it did.
/// </summary>
/// <param name="Sub">The quiet line (null: none). Parts made with <see cref="Tone"/> stand out in their own colour.</param>
public sealed record NowFact(string Label, string Value, string? Sub)
{
    /// <summary>The group's heading it sits under ("WINDOWS AND DRIVERS").</summary>
    public string Group { get; init; } = "";
    public string Icon { get; init; } = "";
    /// <summary>The colour of the rows it stands for (Windows blue, drivers violet, hardware cyan, apps green, settings grey).</summary>
    public string Brush { get; init; } = TimelineKinds.Other;

    public DateTime? ResultDay { get; init; }
    public string? ResultText { get; init; }
    public string ResultBrush { get; init; } = "MutedBrush";

    /// <summary>What the line opens inside Timeline: "drivers" (every driver) or "driver:" and a device (null: nothing).</summary>
    public string? Opens { get; init; }
    public bool CanOpen => Opens is not null;
    /// <summary>An arrow after the value of a line that opens something.</summary>
    public bool HasArrow => CanOpen;

    public bool HasSub => Sub is { Length: > 0 };

    /// <summary>The quiet line as words, without its colours.</summary>
    public string? SubText => Sub is null ? null : string.Concat(Parts.Select(p => p.Text));

    /// <summary>The quiet line in parts: plain ones in its own grey, the ones that stand out in theirs.</summary>
    public IReadOnlyList<NowPart> Parts => Sub is null ? [] : NowPart.Of(Sub);

    private const char Mark = '\u0001', Split = '\u0002';

    /// <summary>A part of a quiet line that stands out: the text's own colour, or a palette brush's ("4" installed, green).</summary>
    public static string Tone(string text, string brush = "TextBrush") => $"{Mark}{brush}{Split}{text}{Mark}";

    /// <summary>
    /// A whole translated sentence with its counts standing out, each the first time it's there as a number of its own
    /// after the one before ("4 installed and 5 removed in the last 30 days"): a count of one has its own sentence in a
    /// language pack ("1 instalada"), so the count can't be a hole to colour.
    /// </summary>
    public static string ToneCounts(string text, params (string Number, string Brush)[] counts)
    {
        var sb = new System.Text.StringBuilder();
        int from = 0;
        foreach (var (number, brush) in counts)
        {
            int at = from;
            while ((at = text.IndexOf(number, at, StringComparison.Ordinal)) >= 0
                && (at > 0 && char.IsDigit(text[at - 1]) || at + number.Length < text.Length && char.IsDigit(text[at + number.Length]))) at++;
            if (at < 0) continue;
            sb.Append(text, from, at - from).Append(Tone(number, brush));
            from = at + number.Length;
        }
        return sb.Append(text, from, text.Length - from).ToString();
    }

    internal static IReadOnlyList<NowPart> Parse(string sub)
    {
        var parts = new List<NowPart>();
        var pieces = sub.Split(Mark);
        for (int i = 0; i < pieces.Length; i++)
        {
            if (pieces[i].Length == 0) continue;
            if (i % 2 == 1 && pieces[i].IndexOf(Split) is int at and > 0) parts.Add(new(pieces[i][(at + 1)..], pieces[i][..at]));
            else parts.Add(new(pieces[i], null));
        }
        return parts;
    }
}

/// <summary>A piece of a This PC now line's quiet line, in its own palette brush (null: the line's grey).</summary>
public sealed record NowPart(string Text, string? Brush)
{
    public static IReadOnlyList<NowPart> Of(string sub) => NowFact.Parse(sub);
}

/// <summary>A group of This PC now under its small heading.</summary>
public sealed record NowGroup(string Name, IReadOnlyList<NowFact> Facts);

/// <summary>
/// The Timeline page: what changed on the PC day by day (drivers, Windows, apps, startup programs, hardware, settings,
/// drive space) with the problems that happened in between, a calendar to jump around in, and the PC as it is now.
/// </summary>
/// <param name="scan">Has the agent look for new changes and problems now; done when it has (or it can't be reached).</param>
/// <param name="openProblems">Opens the Crashes page on a span of days with the PC's own problems only (see CrashesViewModel.ShowPcProblems).</param>
/// <param name="settings">Keeps the Group choice and the Fold list (none in tests: the defaults, kept for the visit).</param>
public sealed partial class TimelineViewModel(ReportService reports, Action<DateTime> openCrashes, Func<Task>? scan = null, Action<DateTime>? openCrash = null,
    Action<DateTime, DateTime>? openProblems = null, SettingsModel? settings = null) : ObservableObject
{
    /// <summary>
    /// Days built at first: the newest (about a screenful, so opening the page or changing the filter is quick); older
    /// ones are added one at a time as the list is scrolled (see ShowMore).
    /// </summary>
    internal const int PageSize = 6;

    /// <summary>
    /// The kinds of line that can fold into one on a day, as the Fold list names them. Anything else (drivers, Windows,
    /// installs, startup, hardware...) never folds: it's what people look through when something breaks.
    /// </summary>
    internal static readonly (string Key, string Name)[] FoldKinds =
    [
        ("sound", Lang.Key("Sound cut-outs")), ("slow", Lang.Key("Slow moments")), ("apps", Lang.Key("App updates")), ("games", Lang.Key("Game updates")),
        ("problems", Lang.Key("Repeated problems")), ("delays", Lang.Key("Driver delays")), ("marks", Lang.Key("Problems you marked")),
        ("agent", Lang.Key("Background agent")),
    ];

    /// <summary>
    /// The Fold list: each kind ticked or not, as saved; sound cut-outs alone until someone changes it (the user,
    /// 2026-11-26: "by default, only the sound should be folded"), and slow moments on a day with many (see SlowFold). A change rebuilds the days and is kept for good.
    /// </summary>
    public List<FoldChoice> FoldChoices => _foldChoices ??= [.. FoldKinds.Select(k => new FoldChoice(k.Key, k.Name,
        settings?.Current.Timeline.Folds is { } saved ? saved.Contains(k.Key) : k.Key is "sound" or "slow", OnFoldsChanged))];
    private List<FoldChoice>? _foldChoices;

    /// <summary>Beside "Fold" when not every kind is ticked: "1 of 6".</summary>
    public string FoldText
    {
        get
        {
            int on = FoldChoices.Count(c => c.IsOn), all = FoldChoices.Count;
            return on == all ? "" : Lang.T($"{on} of {all}");
        }
    }

    public bool HasFoldText => FoldText.Length > 0;

    private bool IsFolded(string kind) => FoldChoices.FirstOrDefault(c => c.Key == kind)?.IsOn == true;

    private void OnFoldsChanged()
    {
        OnPropertyChanged(nameof(FoldText));
        OnPropertyChanged(nameof(HasFoldText));
        settings?.Update(s => s.Timeline.Folds = [.. FoldChoices.Where(c => c.IsOn).Select(c => c.Key)]);
        Rebuild(keepPlace: true);
    }

    private List<SystemChange> _changes = [];
    /// <summary>What was last loaded, for This PC now (its apps line follows the period).</summary>
    private TimelineData? _data;
    private List<TimelineProblem> _problems = [];
    private List<TimelineMark> _marks = [];
    private Dictionary<DateTime, Core.Reports.ChangeResult> _results = [];
    private string _signature = "";

    // Under the current filter: every row with something on it (newest first), and what's on each. A row is a day, or
    // grouped by month a month (its 1st); the calendar always goes by the days (_onDay).
    private List<DateTime> _dayOrder = [];
    private Dictionary<DateTime, (List<SystemChange> Changes, List<TimelineProblem> Problems, List<TimelineMark> Marks)> _byDay = [];
    private Dictionary<DateTime, (List<SystemChange> Changes, List<TimelineProblem> Problems, List<TimelineMark> Marks)> _onDay = [];
    private bool _byMonth;
    private readonly HashSet<(DateTime Row, string Line)> _expanded = [];

    /// <summary>A problem marked from the tray's "Something just went wrong": a flag, pink.</summary>
    private const string MarkIcon = "\uE7C1";

    /// <summary>A stretch of sound dropouts: a speaker, amber.</summary>
    private const string SoundIcon = "\uE995";

    /// <summary>A driver keeping the CPU busy much longer than usual: a processor, orange.</summary>
    private const string DelayIcon = "\uE9D9";

    private const string ProblemIcon = "";

    public ObservableCollection<TimelineDay> Days { get; } = [];

    [ObservableProperty] private List<TimelineFilter> _filters = [];
    [ObservableProperty] private TimelineFilter? _filter;

    /// <summary>
    /// How the list is grouped: "Day" (a row a day, the kinds ticked under Fold one line each; the default), "Month" (a
    /// row a month, each kind of change in it one line) or "Each" (a row a day, every change on its own line). Kept from
    /// visit to visit (it went back to "Day" every time before 1.21.0).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GroupUpdates))]
    private string _grouping = settings?.Current.Timeline.Grouping is "Month" or "Each" ? settings.Current.Timeline.Grouping : "Day";

    /// <summary>Changes are folded (by day or by month), not one line each.</summary>
    public bool GroupUpdates
    {
        get => Grouping != "Each";
        set => Grouping = value ? "Day" : "Each";
    }

    /// <summary>
    /// Beside the dates while searching: how many match ("3 changes match"). The page's header has no count of its own (the
    /// approved mock-up v3: "Everything (146)" already says it).
    /// </summary>
    [ObservableProperty] private string _matchText = "";
    [ObservableProperty] private string _emptyText = "";
    [ObservableProperty] private bool _isEmpty;
    /// <summary>No slow moments: a way to look at a time RigSight found nothing at.</summary>
    [ObservableProperty] private bool _hasLookUpLink;

    /// <summary>This PC now, line by line (see <see cref="NowGroups"/> for how it's drawn).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NowGroups))]
    private List<NowFact> _now = [];

    /// <summary>This PC now in its three groups, each under its heading, in the order the lines come.</summary>
    public List<NowGroup> NowGroups => [.. Now.GroupBy(f => f.Group).Select(g => new NowGroup(g.Key, [.. g]))];

    /// <summary>Loaded once: later visits only rebuild if something changed. Until then the list says it's loading.</summary>
    [ObservableProperty] private bool _loaded;

    /// <summary>Raised to scroll the list to a day (already built), or to the top (null).</summary>
    public event Action<TimelineDay?>? JumpRequested;

    private bool _applying;

    partial void OnFilterChanged(TimelineFilter? value)
    {
        if (!_applying) Rebuild(keepPlace: false);
    }

    partial void OnGroupingChanged(string value)
    {
        settings?.Update(s => s.Timeline.Grouping = value);
        Rebuild(keepPlace: false);
    }

    /// <summary>
    /// What's typed in the search box: only the changes (and problems) that say it are listed, over all of the history
    /// and within the kind picked. An app's name, a version old or new, a word of the line.
    /// </summary>
    [ObservableProperty] private string _search = "";

    partial void OnSearchChanged(string value) => Rebuild(keepPlace: false);

    /// <param name="onlyIfChanged">The minute refresh: leave the page alone unless something new was recorded.</param>
    public async Task LoadAsync(bool onlyIfChanged = false)
    {
        if (Period is not null) await Period.SetFreshPeriodAsync();
        if (await reports.TimelineAsync() is { } data) Apply(data, onlyIfChanged);
    }

    /// <summary>The refresh button was pressed and the PC is being looked over.</summary>
    [ObservableProperty] private bool _isRefreshing;

    /// <summary>
    /// Looks for changes now: the PC is otherwise checked every ten minutes, so something just installed isn't here yet.
    /// </summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsRefreshing = true;
        try
        {
            // Seen turning for a moment even when the check is over at once and finds nothing: something did happen.
            var seen = Task.Delay(600);
            if (scan is not null) await scan();
            await LoadAsync();
            await seen;
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    internal void Apply(TimelineData data, bool onlyIfChanged = false)
    {
        string signature = $"{data.Changes.Count}|{data.Changes.Sum(c => c.Id)}|{data.Changes.Count(c => c.Kind == ChangeKind.Storage)}|{data.Problems.Count}|{data.Marks.Count}|{data.Marks.Sum(m => m.Count)}|{data.Marks.LastOrDefault()?.Time.Ticks}|{DateTime.Today:yyyyMMdd}|{string.Join('|', data.Results.OrderBy(e => e.Key).Select(e => e.Value.Headline + e.Value.Why))}"
            + $"|{data.Drivers?.Devices.Count}|{data.Drivers?.Steps.Count}|{data.Drivers?.Devices.Count(d => d.Gone)}";
        bool same = signature == _signature;
        _signature = signature;
        _data = data;
        Now = Models.Kept.Or(Now, BuildNow(data));
        if (same && (onlyIfChanged || Loaded)) return;

        _changes = WithDrivers(data);
        _problems = data.Problems;
        _marks = data.Marks;
        _results = data.Results;
        Loaded = true;
        if (Opened is { } open) Opened = _results.TryGetValue(open.Day, out var still) ? CaseOf(still) : null;
        RefreshDriverViews();
        Rebuild(keepPlace: Days.Count > 0);
    }

    // ── The list ────────────────────────────────────────────────────────

    /// <summary>The filter that lists only the changes that made something better or worse.</summary>
    internal const string ResultsKey = "results";

    /// <summary>
    /// The filters that list only the problems marked from the tray, or only the drivers RigSight found keeping the CPU busy
    /// much longer than usual (the user, 2026-11-24: no way to see just the purple lines).
    /// </summary>
    internal const string MarkedKey = "marked", DelaysKey = "delays";

    private static bool IsMarked(TimelineMark m) => m is { Sound: false, Delay: null, Agent: null, Slow: null };

    private static readonly (string Key, string Name, ChangeKind[] Kinds)[] Kinds =
    [
        ("drivers", Lang.Key("Drivers"), [ChangeKind.Driver]),
        ("windows", "Windows", [ChangeKind.WindowsUpdate, ChangeKind.Windows]),
        ("apps", Lang.Key("Apps"), [ChangeKind.AppInstalled, ChangeKind.AppRemoved, ChangeKind.AppUpdated]),
        ("games", Lang.Key("Game updates"), [ChangeKind.GameUpdated]),
        ("startup", Lang.Key("Startup programs"), [ChangeKind.Startup]),
        ("hardware", Lang.Key("Hardware"), [ChangeKind.Hardware, ChangeKind.Firmware, ChangeKind.CpuCap]),
        ("settings", Lang.Key("Settings"), [ChangeKind.Setting]),
        ("fans", Lang.Key("Fan speeds"), [ChangeKind.Fans]),
        ("storage", Lang.Key("Drive space"), [ChangeKind.Storage]),
        ("ended", Lang.Key("Ended from Processes"), [ChangeKind.TaskEnded]),
    ];

    /// <summary>The kinds of change a filter lists; null for one that isn't by kind ("all", "results").</summary>
    internal static IReadOnlyList<ChangeKind>? KindsOf(string key) => Kinds.FirstOrDefault(k => k.Key == key).Kinds;

    /// <summary>Works everything out again for the data, the filter and the grouping.</summary>
    private void Rebuild(bool keepPlace)
    {
        // The period picked on either tab (none without one, as in a test): the list and the counts are its own, the
        // calendar shows every day there is, and a search looks through the whole history.
        var words = Core.TextMatch.Words(Search);
        _bounds = Period?.ShownPeriod;
        bool whole = _bounds is null || words.Length > 0;
        bool In(DateTime t) => whole || t >= _bounds!.Value.From && t < _bounds.Value.To;
        var inChanges = whole ? _changes : [.. _changes.Where(c => In(c.Time))];
        var inProblems = whole ? _problems : [.. _problems.Where(p => In(p.Time))];
        var inMarks = whole ? _marks : [.. _marks.Where(m => In(m.Time))];
        int inResults = _results.Values.Count(r => r.Changes.Any(c => In(c.Time)));

        // The kinds there are, with their counts; the one picked stays picked.
        string key = Filter?.Key ?? "all";
        // It counts changes, like the kinds under it; with none, the problems and marks listed ("Everything (0)" over two rows).
        int listed = inChanges.Count > 0 ? inChanges.Count : inProblems.Count + inMarks.Count;
        var filters = new List<TimelineFilter> { new("all", Lang.T("Everything"), listed) };
        // Only when a change made something better or worse: an empty "Before and after" would be a block for its own sake.
        if (inResults > 0 || key == ResultsKey) filters.Add(new(ResultsKey, Lang.T("Before and after"), inResults));
        // Only when there are some, like "Before and after".
        int marked = inMarks.Count(IsMarked), delays = inMarks.Count(m => m.Delay is not null);
        if (marked > 0 || key == MarkedKey) filters.Add(new(MarkedKey, Lang.T("Problems you marked"), marked));
        if (delays > 0 || key == DelaysKey) filters.Add(new(DelaysKey, Lang.T("Driver delays"), delays));
        if (_data?.SlowSince is not null || key == SlowKey) filters.Add(new(SlowKey, Lang.T("Slow moments"), inMarks.Count(m => m.Slow is not null)));
        filters.AddRange(Kinds.Select(k => new TimelineFilter(k.Key, Lang.T(k.Name), inChanges.Count(c => k.Kinds.Contains(c.Kind)))).Where(f => f.Count > 0 || f.Key == key));
        // The same kinds and counts (only the filter or the grouping changed): the dropdown keeps its list.
        if (!filters.SequenceEqual(Filters) || Filter is null)
        {
            _applying = true;
            Filters = filters;
            Filter = filters.FirstOrDefault(f => f.Key == key) ?? filters[0];
            _applying = false;
        }

        bool all = Filter.Key == "all";
        var kinds = Kinds.FirstOrDefault(k => k.Key == Filter.Key).Kinds;
        bool marksOnly = Filter.Key is MarkedKey or DelaysKey or SlowKey;
        List<SystemChange> Of(List<SystemChange> from) => all ? from
            : marksOnly ? []
            : Filter.Key == ResultsKey ? [.. from.Where(c => _results.TryGetValue(c.Time.Date, out var r) && r.Changes.Contains(c))]
            : [.. from.Where(c => kinds.Contains(c.Kind))];
        List<TimelineMark> MarksOf(List<TimelineMark> from) => all ? from
            : Filter.Key == MarkedKey ? [.. from.Where(IsMarked)]
            : Filter.Key == DelaysKey ? [.. from.Where(m => m.Delay is not null)]
            : Filter.Key == SlowKey ? [.. from.Where(m => m.Slow is not null)] : [];
        var changes = Of(inChanges);
        // Problems, and the ones marked from the tray, are context for everything together; a list of one kind is just that
        // kind. A mark is never a change: it has no filter of its own, as problems have none.
        var problems = all ? inProblems : [];
        var marks = MarksOf(inMarks);
        if (words.Length > 0)
        {
            // Found by the words as saved or as shown (searching in Spanish finds "actualizado").
            changes = [.. changes.Where(c => Core.TextMatch.Has(words, c.Title, c.Was, c.Now, c.UpdateTitle) || Core.TextMatch.Has(words, c.Shown) || Core.TextMatch.Has(words, ShownOf(c)))];
            problems = [.. problems.Where(p => Core.TextMatch.Has(words, p.Title))];
            marks = [.. marks.Where(m => Core.TextMatch.Has(words, m.Text, m.Note))];
        }

        _onDay = ByDay(changes, problems, marks);
        // The calendar's days: every one there is of the kind picked, the period's or not (a click on one widens it).
        _calendarDays = _bounds is null || words.Length > 0 ? _onDay : ByDay(Of(_changes), all ? _problems : [], MarksOf(_marks));
        // By month: a row a month with everything that happened in it; otherwise a row a day.
        _byMonth = Grouping == "Month";
        _byDay = !_byMonth ? _onDay : _onDay.GroupBy(d => new DateTime(d.Key.Year, d.Key.Month, 1)).ToDictionary(g => g.Key,
            g => (Changes: g.SelectMany(d => d.Value.Changes).ToList(), Problems: g.SelectMany(d => d.Value.Problems).ToList(), Marks: g.SelectMany(d => d.Value.Marks).ToList()));
        _dayOrder = [.. _byDay.Keys.OrderByDescending(d => d)];

        int shown = keepPlace ? Math.Max(Days.Count, PageSize) : PageSize;
        Days.Clear();
        AddDays(shown);

        IsEmpty = _dayOrder.Count == 0;
        bool noSlow = IsEmpty && words.Length == 0 && Filter.Key == SlowKey;
        EmptyNote = noSlow ? CheckedNote() : "";
        HasLookUpLink = noSlow;
        EmptyText = words.Length > 0 ? Lang.T("Nothing matches")
            : noSlow ? Period is { } when ? Lang.T($"No slow moments {when.ShownWords}") : Lang.T("No slow moments")
            : Period is { } period ? (all ? Lang.T($"No changes {period.ShownWords}") : Lang.T($"Nothing of this kind changed {period.ShownWords}"))
            : all ? Lang.T("No changes yet") : Lang.T("Nothing of this kind has changed");
        int count = changes.Count;

        if (!keepPlace)
        {
            // A period further back: the calendar on the newest month in it.
            var at = _bounds is not null && Days.Count > 0 ? Days[0].Day : DateTime.Today;
            CalendarMonth = new DateTime(at.Year, at.Month, 1);
            IsYearView = false;
            _topDay = Days.Count > 0 && !_byMonth ? Days[0].Day : null;
            JumpRequested?.Invoke(null);
        }
        OnPropertyChanged(nameof(Since));
        MatchText = words.Length == 0 || count == 0 ? "" : count == 1 ? Lang.T("1 change matches") : Lang.T($"{count:N0} changes match");
        // The apps line follows the period picked.
        if (_data is { } data) Now = Models.Kept.Or(Now, BuildNow(data));
        BuildCalendar();

        static Dictionary<DateTime, (List<SystemChange> Changes, List<TimelineProblem> Problems, List<TimelineMark> Marks)> ByDay(
            List<SystemChange> changes, List<TimelineProblem> problems, List<TimelineMark> marks)
        {
            var days = new Dictionary<DateTime, (List<SystemChange> Changes, List<TimelineProblem> Problems, List<TimelineMark> Marks)>();
            (List<SystemChange> Changes, List<TimelineProblem> Problems, List<TimelineMark> Marks) DayOf(DateTime day) =>
                days.TryGetValue(day, out var d) ? d : days[day] = ([], [], []);
            foreach (var c in changes) DayOf(c.Time.Date).Changes.Add(c);
            foreach (var p in problems) DayOf(p.Time.Date).Problems.Add(p);
            foreach (var m in marks) DayOf(m.Time.Date).Marks.Add(m);
            return days;
        }
    }

    public bool HasMore => Days.Count < _dayOrder.Count;

    /// <summary>
    /// Called by the list's infinite scroll near the bottom: one older day. The list asks again after each until it's a
    /// screen ahead, so the window lays out a day at a time and draws and scrolls in between. Six at once paused scrolling
    /// for 30-130 ms at a time (measured 2026-11-08, a fresh visit on the real history).
    /// </summary>
    [RelayCommand]
    private void ShowMore() => AddDays(1);

    /// <summary>Back to the newest days, when more were built by scrolling (leaving the page).</summary>
    /// <param name="keep">The days to keep when a page of them isn't enough to fill the window: what it would only ask for again.</param>
    public void ShowFirstPage(int keep = PageSize)
    {
        while (Days.Count > Math.Max(PageSize, keep)) Days.RemoveAt(Days.Count - 1);
        OnPropertyChanged(nameof(HasMore));
    }

    private void AddDays(int count)
    {
        for (int i = 0; i < count && Days.Count < _dayOrder.Count; i++)
        {
            var day = _dayOrder[Days.Count];
            // A heading above the first row of each month (by month: of each year).
            bool heading = Days.Count == 0 || Days[^1].Day.Year != day.Year || (!_byMonth && Days[^1].Day.Month != day.Month);
            Days.Add(_byMonth ? BuildMonth(day, heading) : BuildDay(day, heading));
        }
        OnPropertyChanged(nameof(HasMore));
    }

    private TimelineDay BuildDay(DateTime day, bool newMonth)
    {
        var (changes, problems, marks) = _byDay[day];
        var entries = new List<(DateTime At, TimelineEntry Entry)>();

        // By day, two or more of a kind ticked under Fold are one line, opened to show each at its own time (the user,
        // 2026-11-26). Never while searching: each match is its own line. A line with something under it (a stretch's
        // possible cause, a change's before and after) never folds.
        bool folding = Grouping == "Day" && Search.Trim().Length == 0;
        bool Folds(string kind, int n) => folding && n >= 2 && IsFolded(kind);

        // The marks: sound cut-outs, driver delays and problems marked from the tray, each its own line at its own time
        // unless its kind folds.
        var sound = marks.Where(m => m.Sound && !(m.Note is { Length: > 0 })).ToList();
        var delays = marks.Where(m => m.Delay is not null).ToList();
        var marked = marks.Where(IsMarked).ToList();
        var agent = marks.Where(m => m.Agent is not null).ToList();
        bool foldAgent = Folds("agent", agent.Count);
        var slow = marks.Where(m => m.Slow is not null).ToList();
        bool foldSlow = slow.Count >= SlowFold && Folds("slow", slow.Count);
        bool foldSound = Folds("sound", sound.Count), foldDelays = Folds("delays", delays.Count), foldMarked = Folds("marks", marked.Count);
        foreach (var m in marks)
        {
            if (foldSound && sound.Contains(m) || foldDelays && m.Delay is not null || foldMarked && IsMarked(m) || foldAgent && m.Agent is not null || foldSlow && m.Slow is not null) continue;
            entries.Add((m.Time, MarkEntry(m, TimeText.Time(m.Time))));
        }
        if (foldSound)
        {
            string span = Core.Sound.SoundDropouts.Span(sound.Min(m => m.Time), sound.Max(m => m.End > m.Time ? m.End : m.Time));
            entries.Add(Folded(day, "sound", SoundIcon, "WarmBrush", Core.Sound.SoundDropouts.Title(sound.Sum(m => m.Count), null),
                Core.Sound.SoundDropouts.DayDetail(span, [.. sound.Select(m => (m.App, m.Count))]),
                [.. sound.Select(m => (m.Time, new TimelineEntry
                {
                    TimeText = TimeText.Time(m.Time), IconBrush = "WarmBrush", Title = Core.Sound.SoundDropouts.Short(m.Count, m.App),
                    Detail = Core.Data.TimeUtil.LocalMinuteStart(m.End) > Core.Data.TimeUtil.LocalMinuteStart(m.Time) ? Lang.T($"to {TimeText.Time(m.End)}") : null,
                }))]));
        }
        if (foldDelays)
            entries.Add(Folded(day, "delays", DelayIcon, TimelineKinds.Delay, Lang.T($"Drivers kept the CPU busy much longer than usual {delays.Count} times"),
                Span(delays.Select(m => m.Time)),
                [.. delays.Select(m => (m.Time, new TimelineEntry { TimeText = TimeText.Time(m.Time), IconBrush = TimelineKinds.Delay, Title = m.Delay!.Who, Detail = m.Detail, Delay = m.Delay }))]));
        if (foldMarked)
            entries.Add(Folded(day, "marks", MarkIcon, TimelineKinds.Marked, Lang.T($"{marked.Count} problems marked"), Span(marked.Select(m => m.Time)),
                [.. marked.Select(m => (m.Time, new TimelineEntry { TimeText = TimeText.Time(m.Time), IconBrush = TimelineKinds.Marked, Title = m.Text, Detail = m.Detail }))]));

        if (foldSlow)
            entries.Add(Folded(day, "slow", SlowIcon, TimelineKinds.Slow, Core.Slow.SlowWords.Times(slow.Count), Span(slow.Select(m => m.Time)),
                [.. slow.Select(m => (m.Time, SlowEntry(m, TimeText.Time(m.Time))))]));

        if (foldAgent)
            entries.Add(Folded(day, "agent", AgentIcon(agent.Any(m => m.Agent == AgentLineKind.Crash) ? AgentLineKind.Crash : agent[0].Agent), "FaintBrush", AgentTitle(agent), Span(agent.Select(m => m.Time)),
                [.. agent.Select(m => (m.Time, new TimelineEntry { TimeText = TimeText.Time(m.Time), IconBrush = "FaintBrush", Title = m.Text, Detail = m.Detail }))], "MutedBrush"));

        // The same kind of problem several times in a day: one line when Repeated problems is ticked, each opening as its
        // own case; otherwise each one its own line.
        foreach (var group in problems.GroupBy(p => (p.Kind, p.Outside)))
        {
            var list = group.OrderBy(p => p.Time).ToList();
            var first = list[0];
            // Red, a likely power cut grey: its icon and title; the PC's own on a red-tinted panel too.
            string brush = first.Outside ? TimelineKinds.Other : TimelineKinds.Problem;
            string text = first.Outside ? "TextBrush" : brush;
            bool panel = TimelineKinds.IsPcProblem(first);
            TimelineEntry One(TimelineProblem p) => new()
            {
                TimeText = TimeText.Time(p.Time), Icon = ProblemIcon, Brush = text, IconBrush = brush, IsKey = !p.Outside, CrashDay = day, CrashTime = p.Time, Title = p.Title,
                IsPcProblem = panel,
            };
            if (Folds("problems", list.Count))
                entries.Add(Folded(day, $"problems:{group.Key.Kind}:{group.Key.Outside}", ProblemIcon, brush,
                    first.Outside ? Core.Wording.PowerCuts(list.Count) : Core.Wording.Capital(CrashesViewModel.KindCount(group.Key.Kind, list.Count)),
                    Span(list.Select(p => p.Time)), [.. list.Select(p => (p.Time, One(p)))], text, isKey: !first.Outside, pcProblem: panel));
            else
                foreach (var p in list) entries.Add((p.Time, One(p)));
        }

        // What a day's big changes made better or worse goes under the one that names it (a graphics driver before a Windows update).
        var result = _results.GetValueOrDefault(day);
        var under = result?.Changes.FirstOrDefault(changes.Contains);
        // One that went back wasn't updated: its own line, never one of "3 apps updated".
        var apps = changes.Where(c => c.Kind == ChangeKind.AppUpdated && c != under && !WentBack(c)).ToList();
        var games = changes.Where(c => c.Kind == ChangeKind.GameUpdated && c != under).ToList();
        bool foldApps = Folds("apps", apps.Count), foldGames = Folds("games", games.Count);
        foreach (var c in changes)
        {
            if (foldApps && apps.Contains(c) || foldGames && games.Contains(c)) continue;
            var entry = EntryOf(c);
            if (c == under) entry.Result = result;
            entries.Add((c.Time, entry));
        }
        if (foldApps)
            entries.Add(Folded(day, "apps", IconOf(ChangeKind.AppUpdated), TimelineKinds.BrushOf(ChangeKind.AppUpdated), Lang.T($"{apps.Count} apps updated"),
                string.Join(", ", apps.OrderByDescending(c => c.Time).Select(NameOf)), [.. apps.Select(c => (c.Time, EntryOf(c)))]));
        if (foldGames)
            entries.Add(Folded(day, "games", IconOf(ChangeKind.GameUpdated), TimelineKinds.BrushOf(ChangeKind.GameUpdated), Lang.T($"{games.Count} game updates"),
                string.Join(", ", games.GroupBy(NameOf).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key)),
                [.. games.Select(c => (c.Time, EntryOf(c)))]));

        int ago = (int)(DateTime.Today - day).TotalDays;
        var node = TimelineKinds.NodeOf(changes, problems, marks);
        return new TimelineDay
        {
            Day = day,
            Title = ago switch { 0 => Lang.T("Today"), 1 => Lang.T("Yesterday"), _ => day.ToString("dddd d") },
            SubTitle = ago <= 1 ? day.ToString("dddd, d MMMM") : "",
            Month = newMonth ? TimeText.At(day, "MMMM yyyy").ToUpper(CultureInfo.CurrentCulture) : null,
            NodeBrush = node.Brush, NodeBig = node.Big,
            // Newest first; a drive's space is the whole day's (dated at its midnight) and comes last.
            Entries = [.. entries.OrderByDescending(e => e.At).Select(e => e.Entry)],
        };

        // When the lines of a fold were: "1:22 PM to 8:42 PM".
        static string Span(IEnumerable<DateTime> times) => Core.Sound.SoundDropouts.Span(times.Min(), times.Max());
    }

    /// <summary>
    /// Lines of one kind on a day as one line: at the time of the newest (the list reads newest first), its own lines under
    /// it newest first, each with its own time and the thread's colour (<see cref="TimelineEntry.IconBrush"/>). Kept open
    /// across rebuilds by its key.
    /// </summary>
    private (DateTime At, TimelineEntry Entry) Folded(DateTime day, string key, string icon, string iconBrush, string title, string? detail,
        List<(DateTime At, TimelineEntry Line)> lines, string brush = "TextBrush", bool isKey = false, bool pcProblem = false)
    {
        var newest = lines.MaxBy(l => l.At);
        return (newest.At, new TimelineEntry
        {
            Key = key, TimeText = newest.Line.TimeText, TimeTip = newest.Line.TimeTip, Icon = icon, IconBrush = iconBrush, Brush = brush, IsKey = isKey, IsPcProblem = pcProblem,
            Title = title, Detail = detail, Children = [.. lines.OrderByDescending(l => l.At).Select(l => l.Line)],
            ShowText = Lang.T("Show all"), HideText = Lang.T("Hide"), IsExpanded = _expanded.Contains((day, key)),
        });
    }

    // "7-Zip (x64) updated to 26.01" is "7-Zip (x64)" in the folded line.
    private static string NameOf(SystemChange c) => c.Title.Split(" updated")[0];

    /// <summary>An app back on a lower version (an app update whose title says it went back, see Inventory.Diff).</summary>
    private static bool WentBack(SystemChange c) => c.Kind == ChangeKind.AppUpdated && c.Title.Contains(" went back to ", StringComparison.Ordinal);

    /// <summary>A month's lines, in this order under its problems: what a PC-wide problem usually comes from first.</summary>
    /// <remarks>
    /// Many: how many of them (always two or more), a whole text with the count as its hole. Every kind of change has a
    /// line here (a test checks): game updates were missing, so a month left out every game update a day showed (the
    /// user, 2026-11-05).
    /// </remarks>
    internal static readonly (string Key, ChangeKind[] Kinds, string Many)[] MonthLines =
    [
        ("drivers", [ChangeKind.Driver], Lang.Key("{0} driver updates")),
        ("windows", [ChangeKind.WindowsUpdate, ChangeKind.Windows], Lang.Key("{0} Windows updates")),
        ("hardware", [ChangeKind.Hardware, ChangeKind.Firmware, ChangeKind.CpuCap], Lang.Key("{0} hardware changes")),
        ("installed", [ChangeKind.AppInstalled], Lang.Key("{0} apps installed")),
        ("removed", [ChangeKind.AppRemoved], Lang.Key("{0} apps removed")),
        ("updated", [ChangeKind.AppUpdated], Lang.Key("{0} app updates")),
        ("games", [ChangeKind.GameUpdated], Lang.Key("{0} game updates")),
        ("startup", [ChangeKind.Startup], Lang.Key("{0} startup changes")),
        ("settings", [ChangeKind.Setting], Lang.Key("{0} settings changed")),
        ("fans", [ChangeKind.Fans], Lang.Key("{0} fan speed changes")),
        ("storage", [ChangeKind.Storage], Lang.Key("{0} drive space changes")),
        ("ended", [ChangeKind.TaskEnded], Lang.Key("{0} apps ended from Processes")),
    ];

    /// <summary>
    /// A month in one row: each kind of problem and each kind of change in it one line, with how many, which, and the
    /// days they span; every one with its date on request. One of a kind is just that change, with its date.
    /// </summary>
    private TimelineDay BuildMonth(DateTime month, bool newYear)
    {
        var (changes, problems, marks) = _byDay[month];
        var entries = new List<TimelineEntry>();
        foreach (var group in problems.GroupBy(p => (p.Kind, p.Outside)))
        {
            var last = group.MaxBy(p => p.Time)!;
            int n = group.Count();
            string brush = last.Outside ? TimelineKinds.Other : TimelineKinds.Problem;
            entries.Add(new TimelineEntry
            {
                TimeText = Span(group.Select(p => p.Time)), Icon = ProblemIcon, Brush = last.Outside ? "TextBrush" : brush, IconBrush = brush, IsKey = !last.Outside, CrashDay = last.Time.Date,
                IsPcProblem = TimelineKinds.IsPcProblem(last),
                CrashFrom = group.Min(p => p.Time).Date,
                CrashTime = n == 1 ? last.Time : null,
                Title = n == 1 ? last.Title : last.Outside ? Core.Wording.PowerCuts(n) : Core.Wording.Capital(CrashesViewModel.KindCount(group.Key.Kind, n)),
            });
        }
        // The problems marked from the tray: one is its own line; more fold into one, each with its date on request. The
        // stretches of sound dropouts the same, apart: "Sound cut out 23 times", each stretch with its date and time.
        var marked = marks.Where(IsMarked).ToList();
        if (marked.Count == 1) entries.Add(MarkEntry(marked[0], Span([marked[0].Time])));
        else if (marked.Count > 1)
        {
            var newest = marked.OrderByDescending(m => m.Time).ToList();
            entries.Add(new TimelineEntry
            {
                Key = "marks", TimeText = Span(newest.Select(m => m.Time)), Icon = MarkIcon, IconBrush = TimelineKinds.Marked, Title = Lang.T($"{marked.Count} problems marked"),
                Children = [.. newest.Select(m => new TimelineEntry { Title = m.Text, Detail = TimeText.At(m.Time, "d MMM, h:mm tt") })],
                ShowText = Lang.T("Show all"), HideText = Lang.T("Hide"), IsExpanded = _expanded.Contains((month, "marks")),
            });
        }
        var delays = marks.Where(m => m.Delay is not null).ToList();
        if (delays.Count == 1) entries.Add(MarkEntry(delays[0], Span([delays[0].Time])));
        else if (delays.Count > 1)
        {
            var newest = delays.OrderByDescending(m => m.Time).ToList();
            entries.Add(new TimelineEntry
            {
                Key = "delays", TimeText = Span(newest.Select(m => m.Time)), Icon = DelayIcon, IconBrush = TimelineKinds.Delay,
                Title = Lang.T($"Drivers kept the CPU busy much longer than usual {delays.Count} times"),
                Children = [.. newest.Select(m => new TimelineEntry { Title = m.Text, Detail = TimeText.At(m.Time, "d MMM, h:mm tt") })],
                ShowText = Lang.T("Show all"), HideText = Lang.T("Hide"), IsExpanded = _expanded.Contains((month, "delays")),
            });
        }
        var slow = marks.Where(m => m.Slow is not null).OrderByDescending(m => m.Time).ToList();
        if (slow.Count == 1) entries.Add(MarkEntry(slow[0], Span([slow[0].Time])));
        else if (slow.Count > 1)
            entries.Add(new TimelineEntry
            {
                Key = "slow", TimeText = Span(slow.Select(m => m.Time)), Icon = SlowIcon, IconBrush = TimelineKinds.Slow, Title = Core.Slow.SlowWords.Times(slow.Count),
                Children = [.. slow.Select(m => new TimelineEntry { Title = m.Text, Detail = TimeText.At(m.Time, "d MMM, h:mm tt"), Slow = m.Slow })],
                ShowText = Lang.T("Show all"), HideText = Lang.T("Hide"), IsExpanded = _expanded.Contains((month, "slow")),
            });
        var agent = marks.Where(m => m.Agent is not null).OrderByDescending(m => m.Time).ToList();
        if (agent.Count == 1) entries.Add(MarkEntry(agent[0], Span([agent[0].Time])));
        else if (agent.Count > 1)
            entries.Add(new TimelineEntry
            {
                Key = "agent", TimeText = Span(agent.Select(m => m.Time)), Icon = AgentIcon(agent.Any(m => m.Agent == AgentLineKind.Crash) ? AgentLineKind.Crash : agent[0].Agent), IconBrush = "FaintBrush", Brush = "MutedBrush", Title = AgentTitle(agent),
                Children = [.. agent.Select(m => new TimelineEntry { Title = m.Text, Detail = TimeText.At(m.Time, "d MMM, h:mm tt") })],
                ShowText = Lang.T("Show all"), HideText = Lang.T("Hide"), IsExpanded = _expanded.Contains((month, "agent")),
            });
        // A stretch with a possible cause keeps its own line, as by day (approved mock-up, 2026-11-25).
        foreach (var noted in marks.Where(m => m.Sound && m.Note is { Length: > 0 }).OrderByDescending(m => m.Time))
            entries.Add(MarkEntry(noted, Span([noted.Time])));
        var sound = marks.Where(m => m.Sound && !(m.Note is { Length: > 0 })).ToList();
        if (sound.Count == 1) entries.Add(MarkEntry(sound[0], Span([sound[0].Time])));
        else if (sound.Count > 1)
        {
            var newest = sound.OrderByDescending(m => m.Time).ToList();
            entries.Add(new TimelineEntry
            {
                Key = "sound", TimeText = Span(newest.Select(m => m.Time)), Icon = SoundIcon, IconBrush = "WarmBrush",
                Title = Core.Sound.SoundDropouts.Title(sound.Sum(m => m.Count), null),
                Children = [.. newest.Select(m => new TimelineEntry { Title = m.Text, Detail = TimeText.At(m.Time, "d MMM, h:mm tt") })],
                ShowText = Lang.T("Show all"), HideText = Lang.T("Hide"), IsExpanded = _expanded.Contains((month, "sound")),
            });
        }
        // A change that made something better or worse keeps its own line with the result under it, as its day shows it
        // (folded into "3 driver updates" its result had nowhere to go, and a month said nothing of it).
        var withResult = new Dictionary<SystemChange, Core.Reports.ChangeResult>();
        foreach (var day in changes.Select(c => c.Time.Date).Distinct())
            if (_results.GetValueOrDefault(day) is { } r && r.Changes.FirstOrDefault(changes.Contains) is { } named) withResult[named] = r;
        foreach (var (key, kinds, many) in MonthLines)
        {
            foreach (var c in withResult.Keys.Where(c => kinds.Contains(c.Kind)).OrderByDescending(c => c.Time))
            {
                var own = EntryOf(c, Span([c.Time]));
                own.Result = withResult[c];
                entries.Add(own);
            }
            foreach (var c in changes.Where(c => kinds.Contains(c.Kind) && !withResult.ContainsKey(c) && WentBack(c)).OrderByDescending(c => c.Time))
                entries.Add(EntryOf(c, Span([c.Time])));
            var of = changes.Where(c => kinds.Contains(c.Kind) && !withResult.ContainsKey(c) && !WentBack(c)).OrderByDescending(c => c.Time).ToList();
            if (of.Count == 0) continue;
            if (of.Count == 1)
            {
                entries.Add(EntryOf(of[0], Span([of[0].Time])));
                continue;
            }
            // App and game updates by name, the most updated first; the rest as they're worded, newest first.
            bool updates = key is "updated" or "games";
            var names = updates
                ? of.GroupBy(NameOf).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key).ToList()
                : [.. of.Select(ShownOf)];
            int shown = updates ? 8 : 3;
            string list = string.Join(", ", names.Take(shown));
            int more = names.Count - shown;
            entries.Add(new TimelineEntry
            {
                Key = key, TimeText = Span(of.Select(c => c.Time)), Icon = IconOf(of[0].Kind), IconBrush = TimelineKinds.BrushOf(of), Title = Lang.F(many, of.Count), IsKey = of[0].IsSystemLevel,
                Detail = more > 0 ? Lang.T($"{list} and {more} more") : list,
                Children = [.. of.Select(c => MonthDriverChild(c) ?? new TimelineEntry { Title = c.Shown, Detail = c.Was is null ? $"{c.Time:d MMM}" : Lang.T($"{c.Time:d MMM} · was {c.Was}"), GameKey = GameKeyOf(c) })],
                ShowText = Lang.T("Show all"), HideText = Lang.T("Hide"), IsExpanded = _expanded.Contains((month, key)),
            });
        }
        var node = TimelineKinds.NodeOf(changes, problems, marks);
        return new TimelineDay
        {
            Day = month, IsSummary = true, Title = month.ToString("MMMM"), Month = newYear ? month.ToString("yyyy") : null,
            NodeBrush = node.Brush, NodeBig = node.Big, Entries = entries,
        };

        // The days they fell on: "9 Sep", or "3–20 Sep".
        static string Span(IEnumerable<DateTime> times)
        {
            DateTime first = times.Min().Date, last = times.Max().Date;
            return first == last ? $"{first:d MMM}" : $"{first:%d}–{last:d MMM}";
        }
    }

    /// <param name="when">Said in place of its time of day (under a month: its date).</param>
    private TimelineEntry EntryOf(SystemChange c, string? when = null)
    {
        if (DriverEntryOf(c, when ?? TimeOf(c), TipOf(c)) is { } driver) return driver;
        // The versions stand beside the title, the part that changed the brightest (an app just installed has only its own).
        var versions = TimelineKinds.Versions(c);
        bool installed = c.Kind == ChangeKind.AppInstalled;
        bool big = TimelineKinds.IsBig(c);
        return new()
        {
            TimeText = when ?? TimeOf(c),
            TimeTip = TipOf(c),
            Icon = IconOf(c.Kind),
            IconBrush = TimelineKinds.BrushOf(c),
            Title = versions?.Title ?? c.Shown,
            VersionFrom = versions?.From ?? "", VersionTo = versions?.To ?? (installed ? c.Now ?? "" : ""),
            Detail = versions is not null || installed ? null : c.Detail,
            Note = c.UpdateTitle,
            GameKey = GameKeyOf(c),
            IsKey = c.IsSystemLevel,
            IsBig = big,
            BigNote = big && versions is null && c.Kind == ChangeKind.Hardware && c.Title.Contains(" added: ", StringComparison.Ordinal) ? Lang.T("New in this PC") : null,
        };
    }

    /// <summary>
    /// A problem marked from the tray: its flag in pink, and what the look back found, as it was saved. A stretch of
    /// sound dropouts: an amber speaker, its time beside the title and its possible cause under it. A driver keeping the
    /// CPU busy: an orange processor.
    /// </summary>
    private static TimelineEntry MarkEntry(TimelineMark m, string when) => m.Agent is { } agent
        ? new() { TimeText = when, Icon = AgentIcon(agent), IconBrush = TimelineKinds.Agent, Brush = "MutedBrush", Title = m.Text, Detail = m.Detail, IsQuiet = true }
        : m.Sound
        ? new() { TimeText = when, Icon = SoundIcon, IconBrush = TimelineKinds.Sound, Title = m.Text, Detail = m.Detail, Note = m.Note }
        : m.Delay is not null
            ? new() { TimeText = when, Icon = DelayIcon, IconBrush = TimelineKinds.Delay, Title = m.Text, Detail = m.Detail, Delay = m.Delay }
            : m.Slow is not null ? SlowEntry(m, when)
            : new() { TimeText = when, Icon = MarkIcon, IconBrush = TimelineKinds.Marked, Title = m.Text, Note = m.Detail };

    /// <summary>A line about RigSight's background agent: crashed, quit, updated, started again, recording again.</summary>
    private static string AgentIcon(AgentLineKind? kind) => kind switch
    {
        AgentLineKind.Crash => ProblemIcon,
        AgentLineKind.Stopped => "\uE7E8",
        AgentLineKind.Update => "\uE895",
        AgentLineKind.Restart => "\uE72C",
        _ => "\uE768",
    };

    /// <summary>Several of them as one: how many times it crashed, where it did, else how many lines there are.</summary>
    private static string AgentTitle(List<TimelineMark> agent)
    {
        int crashes = agent.Count(m => m.Agent == AgentLineKind.Crash);
        return crashes > 1 ? Lang.T($"RigSight's background agent crashed {crashes} times")
            : crashes == 1 ? Lang.T("RigSight's background agent crashed") : Lang.T($"RigSight's background agent stopped or started {agent.Count} times");
    }

    /// <summary>The game a game update opens on the Games page (null for any other change).</summary>
    private static string? GameKeyOf(SystemChange c) =>
        c.Kind == ChangeKind.GameUpdated && c.Subject is { } subject && subject.StartsWith(Inventory.Game + ":", StringComparison.Ordinal)
            ? subject[(Inventory.Game.Length + 1)..] : null;

    /// <summary>
    /// When it happened, as exactly as it's known: a drive's space is compared day to day ("All day"); a change found
    /// by a check of the PC happened in the minutes before that check, and shows the check's time with the window on hover
    /// (no "~" in front, the user 2026-11-13); the rest is to the minute.
    /// </summary>
    private static string TimeOf(SystemChange c) =>
        c.Kind == ChangeKind.Storage ? Lang.T("All day") : TimeText.Time(c.Time);

    private static string? TipOf(SystemChange c)
    {
        if (c.Kind == ChangeKind.Storage) return Lang.T("The space in use at the end of this day against the day before");
        if (!c.IsApproximate) return null;
        string from = Moment(c.Likely, c.Time);
        return Lang.T($"Between {from} and {c.Time:h:mm tt}");
    }

    /// <summary>A time of the same day, or with its day when the check before was on an earlier one (the PC was off overnight).</summary>
    private static string Moment(DateTime t, DateTime sameDayAs) => t.Date == sameDayAs.Date ? t.ToString(TimeText.Fit("h:mm tt")) : t.ToString(TimeText.Fit("ddd d MMM, h:mm tt"));

    internal static string IconOf(ChangeKind kind) => kind switch
    {
        ChangeKind.Driver => "",
        ChangeKind.WindowsUpdate or ChangeKind.Windows => "",
        ChangeKind.AppInstalled => "",
        ChangeKind.AppRemoved => "",
        ChangeKind.AppUpdated => "",
        ChangeKind.Startup => "",
        ChangeKind.CpuCap => "",
        ChangeKind.Hardware or ChangeKind.Firmware => "",
        ChangeKind.Setting => "",
        ChangeKind.GameUpdated => "",
        ChangeKind.TaskEnded => "",
        ChangeKind.Fans => "",
        _ => "",
    };

    [RelayCommand]
    private void ToggleVersions(TimelineEntry entry)
    {
        entry.IsExpanded = !entry.IsExpanded;
        if (Days.FirstOrDefault(d => d.Entries.Contains(entry)) is not { } day) return;
        if (entry.IsExpanded) _expanded.Add((day.Day, entry.Key)); else _expanded.Remove((day.Day, entry.Key));
    }

    /// <summary>Opens a game on the Games page (set by the window).</summary>
    public Action<string>? OpenGameAt { get; set; }

    [RelayCommand]
    private void OpenGame(TimelineEntry entry)
    {
        if (entry.GameKey is { } key) OpenGameAt?.Invoke(key);
    }

    /// <summary>A line inside a folded one: opens what it would open on its own (a driver mark, a crash, a game).</summary>
    [RelayCommand]
    private void OpenChild(TimelineEntry entry)
    {
        if (entry.IsDelay) OpenDelay(entry);
        else if (entry.IsSlow) _ = OpenSlow(entry);
        else if (entry.IsProblem) OpenCrashes(entry);
        else if (entry.GameKey is not null) OpenGame(entry);
        else if (entry.DriverKey is not null) OpenDriverEntry(entry);
    }

    [RelayCommand]
    private void OpenCrashes(TimelineEntry entry)
    {
        if (entry.CrashTime is { } time && openCrash is not null) openCrash(time);
        else if (entry.CrashDay is { } day && openProblems is not null) openProblems(entry.CrashFrom ?? day, day);
        else if (entry.CrashDay is { } day1) openCrashes(day1);
    }

    // ── The calendar ────────────────────────────────────────────────────

    /// <summary>The month the calendar shows (its 1st), or any month of the year it shows.</summary>
    [ObservableProperty] private DateTime _calendarMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    /// <summary>Zoomed out: the twelve months of a year instead of a month's days.</summary>
    [ObservableProperty] private bool _isYearView;

    [ObservableProperty] private string _calendarTitle = "";
    [ObservableProperty] private List<string> _weekdays = [];
    /// <summary>The month's days (after a blank for each weekday before its 1st): the same cells from month to month.</summary>
    public ObservableCollection<CalendarCell> CalendarCells { get; } = [];
    [ObservableProperty] private List<CalendarMonthCell> _calendarMonths = [];
    [ObservableProperty] private bool _canGoBack;
    [ObservableProperty] private bool _canGoForward;

    private DateTime FirstMonth => _calendarDays.Count > 0 && _calendarDays.Keys.Min() is var first ? new DateTime(first.Year, first.Month, 1) : ThisMonth;
    private static DateTime ThisMonth => new(DateTime.Today.Year, DateTime.Today.Month, 1);

    private void BuildCalendar()
    {
        var m = CalendarMonth;
        if (IsYearView)
        {
            CalendarTitle = m.Year.ToString();
            CalendarMonths = [.. Enumerable.Range(1, 12).Select(i =>
            {
                var month = new DateTime(m.Year, i, 1);
                int n = _calendarDays.Where(d => d.Key.Year == m.Year && d.Key.Month == i).Sum(d => d.Value.Changes.Count + d.Value.Problems.Count + d.Value.Marks.Count);
                return new CalendarMonthCell(month, n, month == m);
            })];
            CanGoBack = m.Year > FirstMonth.Year;
            CanGoForward = m.Year < DateTime.Today.Year;
            return;
        }

        var format = CultureInfo.CurrentCulture.DateTimeFormat;
        int firstDay = (int)format.FirstDayOfWeek;
        if (Weekdays.Count == 0) Weekdays = [.. Enumerable.Range(0, 7).Select(i => format.ShortestDayNames[(firstDay + i) % 7][..1].ToUpper(CultureInfo.CurrentCulture))];
        // The month already shown keeps its cells (they're told what changed). Another month moves the same cells to its
        // days, adding or dropping only at the end, so the buttons stay and only what they say changes: new ones for
        // every month paused the window 33-51 ms each time the list was scrolled into another month (2026-11-08).
        var cells = CalendarCells;
        if (cells.FirstOrDefault(c => c.Day is not null)?.Day != m)
        {
            var days = new List<DateTime?>();
            for (int i = ((int)m.DayOfWeek - firstDay + 7) % 7; i > 0; i--) days.Add(null);
            for (var d = m; d.Month == m.Month; d = d.AddDays(1)) days.Add(d);
            while (cells.Count > days.Count) cells.RemoveAt(cells.Count - 1);
            for (int i = 0; i < days.Count; i++)
            {
                if (i < cells.Count) cells[i].Day = days[i];
                else cells.Add(new CalendarCell(days[i]));
            }
        }
        foreach (var cell in cells)
        {
            if (cell.Day is not { } d) continue;
            _calendarDays.TryGetValue(d, out var day);
            cell.IsToday = d == DateTime.Today;
            cell.HasAny = day.Changes is not null;
            cell.OnlyProblems = day.Changes is { Count: 0 } && day.Problems.Count > 0;
            cell.Dots = day.Changes is null ? [] : Models.Kept.Or(cell.Dots, TimelineKinds.DotsOf(day.Changes, day.Problems, day.Marks));
            cell.InView = d == _topDay && day.Changes is not null;
            if (day.Changes is null)
            {
                cell.Tip = null;
                continue;
            }
            // Hovering a day says what's on it.
            var lines = day.Problems.GroupBy(p => p.Kind).Select(g => g.Count() == 1 ? g.First().Title : CrashesViewModel.KindCount(g.Key, g.Count()))
                .Concat(Marked(day.Marks.Where(IsMarked).ToList()))
                .Concat(day.Marks.Where(m => m.Agent is not null).ToList() is { Count: > 0 } agent ? [agent.Count == 1 ? agent[0].Text : AgentTitle(agent)] : [])
                .Concat(Delays(day.Marks.Where(m => m.Delay is not null).ToList()))
                .Concat(Slow(day.Marks.Where(m => m.Slow is not null).ToList()))
                .Concat(Sound(day.Marks.Where(m => m.Sound).ToList()))
                .Concat(day.Changes.OrderByDescending(c => c.IsSystemLevel).Take(5).Select(ShownOf)).ToList();
            if (day.Changes.Count > 5) lines.Add(Lang.T($"and {day.Changes.Count - 5} more"));
            cell.Tip = string.Join("\n", lines);
        }

        // Problems marked, and stretches of sound dropouts: one says its line, more say how many.
        static string[] Marked(List<TimelineMark> marks) =>
            marks.Count switch { 0 => [], 1 => [marks[0].Text], var n => [Lang.T($"{n} problems marked")] };
        static string[] Sound(List<TimelineMark> marks) =>
            marks.Count switch { 0 => [], 1 => [marks[0].Text], _ => [Core.Sound.SoundDropouts.Title(marks.Sum(m => m.Count), null)] };
        static string[] Slow(List<TimelineMark> marks) =>
            marks.Count switch { 0 => [], 1 => [marks[0].Text], var n => [Core.Slow.SlowWords.Times(n)] };
        static string[] Delays(List<TimelineMark> marks) =>
            marks.Count switch { 0 => [], 1 => [marks[0].Text], var n => [Lang.T($"Drivers kept the CPU busy much longer than usual {n} times")] };
        CalendarTitle = TimeText.At(m, "MMMM yyyy");
        CanGoBack = m > FirstMonth;
        CanGoForward = m < ThisMonth;
    }

    [RelayCommand]
    private void GoBack() => Step(-1);

    [RelayCommand]
    private void GoForward() => Step(1);

    private void Step(int by)
    {
        if (by < 0 ? !CanGoBack : !CanGoForward) return;
        CalendarMonth = IsYearView ? CalendarMonth.AddYears(by) : CalendarMonth.AddMonths(by);
        BuildCalendar();
    }

    /// <summary>A click on the month's name: the whole year, to pick another month.</summary>
    [RelayCommand]
    private void ZoomOut()
    {
        IsYearView = true;
        BuildCalendar();
    }

    [RelayCommand]
    private void PickMonth(CalendarMonthCell cell)
    {
        CalendarMonth = cell.Month;
        IsYearView = false;
        BuildCalendar();
        JumpTo(cell.Month.AddMonths(1).AddTicks(-1));
    }

    [RelayCommand]
    private void PickDay(CalendarCell cell)
    {
        if (cell is { Day: { } day, HasAny: true }) JumpTo(day);
    }

    /// <summary>Scrolls the list to a day (or the nearest one before it with anything on it; by month, to its month),
    /// building down to it first.</summary>
    public void JumpTo(DateTime day)
    {
        // A day outside the period picked widens it (a link from another page, a day clicked in the calendar).
        if (Period is { } period && _calendarDays.Keys.Where(d => d <= day.Date).DefaultIfEmpty(day.Date).Max() is var target && (_bounds is not { } b || target < b.From.Date || target >= b.To))
        {
            period.WidenTo(target);
            if (_bounds != period.ShownPeriod) Rebuild(keepPlace: false);
        }
        int index = _dayOrder.FindIndex(d => d <= day);
        if (index < 0) return;
        if (index >= Days.Count) AddDays(index - Days.Count + PageSize);
        JumpRequested?.Invoke(Days[index]);
    }

    /// <summary>The list was scrolled: the calendar follows the month being read.</summary>
    public void OnTopDay(DateTime day)
    {
        if (!_byMonth && _topDay != day)
        {
            _topDay = day;
            foreach (var cell in CalendarCells) cell.InView = cell.Day == day && cell.HasAny;
        }
        var month = new DateTime(day.Year, day.Month, 1);
        if (IsYearView || month == CalendarMonth) return;
        CalendarMonth = month;
        BuildCalendar();
    }

    // ── An opened change ────────────────────────────────────────────────

    /// <summary>The change opened from its result: the page shows it in place of the list until Back.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChangeOpen), nameof(IsListShown))]
    [NotifyPropertyChangedFor(nameof(IsDriverShown), nameof(IsEveryDriverShown), nameof(IsSlowShown))]
    private Models.ChangeCase? _opened;

    public bool IsChangeOpen => Opened is not null;

    /// <summary>The list, the calendar and This PC now: hidden while a change, a driver, every driver or a slow moment is open.</summary>
    public bool IsListShown => Opened is null && !IsDriverViewOpen && !IsSlowShown;

    // ── A driver mark (issue #15 follow-up): opens on the Latency page ──

    /// <summary>Opens a driver mark on the Latency page (set by the shell); Back there returns here, at the same place.</summary>
    public Action<Core.Drivers.DelayStretch>? OpenDelayHere { get; set; }

    /// <summary>Set as a mark opens elsewhere: leaving keeps the list where it was, so Back finds it there.</summary>
    public bool KeepPlace { get; set; }

    /// <summary>Where the list was when a mark opened elsewhere (its scroll offset), put back on return.</summary>
    public double? KeptOffset { get; set; }

    [RelayCommand]
    private void OpenDelay(TimelineEntry entry)
    {
        if (entry.Delay is not { } stretch || OpenDelayHere is not { } go) return;
        KeepPlace = true;
        go(stretch);
    }

    /// <summary>Raised when a change opens, to scroll its page to the top.</summary>
    public event Action? ChangeOpened;

    [RelayCommand]
    private void OpenResult(TimelineEntry entry)
    {
        if (entry.Result is { } r) OpenChange(r.Day);
    }

    [RelayCommand]
    private void OpenNowResult(NowFact fact)
    {
        if (fact.ResultDay is { } day) OpenChange(day);
    }

    /// <summary>Opens the result of a day's big changes (from this page, Home, Reports or Crashes); false when there is none.</summary>
    public bool OpenChange(DateTime day)
    {
        Services.TryActions.OpenResult(result);
        if (!_results.TryGetValue(day.Date, out var result)) return false;
        Opened = CaseOf(result);
        ChangeOpened?.Invoke();
        return true;
    }

    [RelayCommand]
    private void CloseChange() => Opened = null;

    /// <summary>An earlier driver's result opens in place.</summary>
    [RelayCommand]
    private void OpenDriver(Models.DriverLine line)
    {
        if (line.CanOpen && !line.IsThis) OpenChange(line.Day);
    }

    /// <summary>A problem counted on either side opens as its own crash.</summary>
    [RelayCommand]
    private void OpenProblem(Models.ChangeProblemLine line)
    {
        if (openCrash is not null) openCrash(line.Time);
        else openCrashes(line.Time.Date);
    }

    [ObservableProperty] private bool _copied;

    [RelayCommand]
    private async Task CopyChange()
    {
        if (Opened is not { } open) return;
        try
        {
            System.Windows.Clipboard.SetText(open.Report());
            Copied = true;
            await Task.Delay(2000);
            Copied = false;
        }
        catch
        {
            // The clipboard can be briefly locked by another app; the user can simply click again.
        }
    }

    private Models.ChangeCase CaseOf(Core.Reports.ChangeResult result) => new(result, result.Main.IsGraphicsDriver ? Drivers(result) : []);

    /// <summary>Every graphics driver this PC had, newest first, each with what it did where it made a difference.</summary>
    private List<Models.DriverLine> Drivers(Core.Reports.ChangeResult opened)
    {
        var drivers = _changes.Where(c => c.IsGraphicsDriver).OrderByDescending(c => c.Time).ToList();
        var lines = new List<Models.DriverLine>();
        for (int i = 0; i < drivers.Count; i++)
        {
            var c = drivers[i];
            // A driver read from Windows' log has no version; the one after it says what it replaced.
            string? version = c.Now is { Length: > 0 } now ? now : i > 0 && drivers[i - 1].Was is { Length: > 0 } was ? was : null;
            if (version is null) continue;
            string dates = i == 0 ? Lang.T($"{c.Time:d MMM yyyy} to now") : Lang.T($"{c.Time:d MMM yyyy} to {drivers[i - 1].Time:d MMM yyyy}");
            var r = _results.GetValueOrDefault(c.Time.Date);
            bool has = r is not null && r.Changes.Contains(c);
            lines.Add(new(version, dates, has ? Core.Wording.Capital(r!.Short) : null, has && r!.Tone == Core.Reports.EffectTone.Worse ? "WarmBrush" : "GoodBrush",
                c.Time.Date, opened.Changes.Contains(c), has));
        }
        return lines;
    }

    // ── This PC now ─────────────────────────────────────────────────────

    /// <summary>
    /// This PC now (approved mock-up timeline-colours v3): Windows and its drivers, the hardware, then the apps and
    /// settings, each line with when it last changed and from what where RigSight saw that, and nothing where it didn't.
    /// </summary>
    private List<NowFact> BuildNow(TimelineData data)
    {
        var facts = new List<NowFact>();
        var items = data.Inventory.ToLookup(i => i.Kind);
        string system = Lang.T("WINDOWS AND DRIVERS"), hardware = Lang.T("HARDWARE"), apps = Lang.T("APPS AND SETTINGS");
        SystemChange? Last(Func<SystemChange, bool> match) => data.Changes.Where(match).MaxBy(c => c.Time);
        // What that last change made better or worse, where it did: a link under the line.
        NowFact With(NowFact fact, SystemChange? c) => c is not null && data.Results.TryGetValue(c.Time.Date, out var r) && r.Changes.Contains(c)
            ? fact with { ResultDay = r.Day, ResultText = Core.Wording.Capital(r.Short), ResultBrush = r.Tone == Core.Reports.EffectTone.Worse ? "WarmBrush" : "GoodBrush" }
            : fact;
        static string? Updated(SystemChange? c) => c is null ? null
            : c.Was is { Length: > 0 } was ? Lang.T($"Updated from {NowFact.Tone(was)} on {DayOf(c.Time)}") : Lang.T($"Updated on {DayOf(c.Time)}");

        if (items[Inventory.Windows].FirstOrDefault() is { } windows)
        {
            var c = Last(c => c.Kind == ChangeKind.Windows);
            facts.Add(With(new NowFact(windows.Name, windows.Value, Updated(c)) { Group = system, Icon = IconOf(ChangeKind.Windows), Brush = TimelineKinds.Updated }, c));
        }
        if (items[Inventory.GpuDriver].FirstOrDefault() is { } driver)
        {
            var c = Last(c => c.IsGraphicsDriver);
            string? sub = c is not null
                ? c.Was is { Length: > 0 } was ? Lang.T($"In use since {DayOf(c.Time)}, {NowFact.Tone(was)} before") : Lang.T($"In use since {DayOf(c.Time)}")
                // No change seen, but the daily look at the drivers saw this one arrive.
                : data.Drivers is { HasRecord: true } h && h.GraphicsCard?.Current is { How: not DriverStart.Unknown } now ? Lang.T($"In use since {DayOf(now.Since)}") : null;
            string maker = driver.Name.EndsWith(GraphicsDriver, StringComparison.Ordinal) ? driver.Name[..^GraphicsDriver.Length] : "";
            string label = maker.Length > 0 ? Lang.T($"{maker} graphics driver") : Lang.T("Graphics driver");
            facts.Add(With(new NowFact(label, driver.Value, sub) { Group = system, Icon = IconOf(ChangeKind.Driver), Brush = TimelineKinds.Driver, Opens = GraphicsOpens(data) }, c));
        }
        if (DriversFact(data) is { } drivers) facts.Add(drivers with { Group = system });
        if (items[Inventory.Bios].FirstOrDefault() is { } bios)
        {
            var c = Last(c => c.Kind == ChangeKind.Firmware);
            facts.Add(With(new NowFact("BIOS", bios.Value, Updated(c) ?? Lang.T("No change since RigSight started recording"))
            { Group = system, Icon = IconOf(ChangeKind.Firmware), Brush = TimelineKinds.Hardware }, c));
        }

        if (items[Inventory.Cpu].FirstOrDefault() is { } cpu)
            facts.Add(new(cpu.Value, "", "CPU") { Group = hardware, Icon = IconOf(ChangeKind.Hardware), Brush = TimelineKinds.Hardware });
        foreach (var gpu in items[Inventory.Gpu])
            facts.Add(new(gpu.Name, "", "GPU") { Group = hardware, Icon = IconOf(ChangeKind.Hardware), Brush = TimelineKinds.Hardware });
        if (items[Inventory.Ram].FirstOrDefault() is { } ram)
            facts.Add(new(Lang.T("Memory"), ram.Value, null) { Group = hardware, Icon = MemoryIcon, Brush = TimelineKinds.Hardware });
        if (items[Inventory.Disk].ToList() is { Count: > 0 } disks)
            facts.Add(new(Lang.T("Drives"), disks.Count.ToString("N0"), string.Join(", ", disks.Select(d => d.Name))) { Group = hardware, Icon = DrivesIcon, Brush = TimelineKinds.Hardware });

        if (items[Inventory.App].Any())
            facts.Add(new(Lang.T("Apps installed"), items[Inventory.App].Count().ToString("N0"), AppsIn(data.Changes)) { Group = apps, Icon = AppsIcon, Brush = TimelineKinds.Installed });
        if (items[Inventory.Startup].Any())
        {
            var c = Last(c => c.Kind == ChangeKind.Startup && TimelineKinds.BrushOf(c) == TimelineKinds.Installed);
            string? name = c?.Title is not { } title ? null
                : title.EndsWith(StartsWithWindows, StringComparison.Ordinal) ? title[..^StartsWithWindows.Length] : title[..^TurnedOnAtStartup.Length];
            facts.Add(new(Lang.T("Start with Windows"), items[Inventory.Startup].Count(i => i.Value == Inventory.On).ToString("N0"), c is null ? null : Lang.T($"{name} added on {DayOf(c.Time)}"))
            { Group = apps, Icon = IconOf(ChangeKind.Startup), Brush = TimelineKinds.Installed });
        }
        if (items[Inventory.Setting].FirstOrDefault(i => i.Key == Inventory.PowerPlan) is { } plan)
        {
            var c = Last(c => c.Subject == $"{Inventory.Setting}:{Inventory.PowerPlan}");
            string sub = c is null ? Lang.T("Not changed while RigSight was recording")
                : c.Was is { Length: > 0 } was ? Lang.T($"Changed from {NowFact.Tone(Lang.T(was))} on {DayOf(c.Time)}") : Lang.T($"Changed on {DayOf(c.Time)}");
            facts.Add(With(new NowFact(Lang.T("Power plan"), plan.Value, sub) { Group = apps, Icon = IconOf(ChangeKind.Setting), Brush = TimelineKinds.Other }, c));
        }
        return facts;
    }

    private const string GraphicsDriver = " graphics driver", StartsWithWindows = " now starts with Windows", TurnedOnAtStartup = " turned on at startup";

    /// <summary>
    /// The apps installed and removed in the period picked, the counts in their rows' green and red ("4 installed and 5
    /// removed in the last 30 days"); null with none, or with no period (a test).
    /// </summary>
    private string? AppsIn(List<SystemChange> changes)
    {
        if (Period is not { } period) return null;
        var (from, to) = period.ShownPeriod;
        int added = changes.Count(c => c.Kind == ChangeKind.AppInstalled && c.Time >= from && c.Time < to);
        int removed = changes.Count(c => c.Kind == ChangeKind.AppRemoved && c.Time >= from && c.Time < to);
        string words = period.ShownWords;
        string? text = (added, removed) switch
        {
            (0, 0) => null,
            (1, 0) => Lang.T($"1 installed {words}"),
            (_, 0) => Lang.T($"{added:N0} installed {words}"),
            (0, 1) => Lang.T($"1 removed {words}"),
            (0, _) => Lang.T($"{removed:N0} removed {words}"),
            (1, 1) => Lang.T($"1 installed and 1 removed {words}"),
            (1, _) => Lang.T($"1 installed and {removed:N0} removed {words}"),
            (_, 1) => Lang.T($"{added:N0} installed and 1 removed {words}"),
            _ => Lang.T($"{added:N0} installed and {removed:N0} removed {words}"),
        };
        if (text is null) return null;
        var counts = new List<(string, string)>();
        if (added > 0) counts.Add((added.ToString("N0"), TimelineKinds.Installed));
        if (removed > 0) counts.Add((removed.ToString("N0"), TimelineKinds.Removed));
        return NowFact.ToneCounts(text, [.. counts]);
    }

    /// <summary>A day as This PC now says it: "2 Dec", with the year when it's another one.</summary>
    private static string DayOf(DateTime t) => t.ToString(t.Year == DateTime.Today.Year ? "d MMM" : "d MMM yyyy");

    /// <summary>This PC now's memory, drives and apps (the mock-up's own icons).</summary>
    private const string MemoryIcon = "", DrivesIcon = "", AppsIcon = "";
}
