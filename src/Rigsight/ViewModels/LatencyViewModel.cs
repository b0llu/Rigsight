using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Drivers;
using Rigsight.Core.Export;
using Rigsight.Core.Protocol;
using Rigsight.Core.Reports;
using Rigsight.Models;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>The Latency page's facts for a period, the Timeline's driver marks in it, and the app in front at its longest.</summary>
/// <param name="Games">Since 1.22.0: the games in front in the chart's hours, their names and paths (for the hover's icon).</param>
public sealed record LatencyPage(LatencyReport Report, List<DelayStretch> Marks, string? LongestApp,
    IReadOnlyDictionary<long, (string Name, string? Path)>? Games = null)
{
    /// <summary>Since 1.24: the plays in which a driver stood out at stutters, newest first (none for Outside games).</summary>
    public IReadOnlyList<LatencyPlay> Plays { get; init; } = [];

    /// <summary>When the PC started, Unix seconds (none on a PC whose starts aren't recorded).</summary>
    public IReadOnlyList<long> Starts { get; init; } = [];
}

/// <summary>A play in which a driver stood out at stutters (see <see cref="PlayCauses"/>): its game, when it began, and what to say.</summary>
public sealed record LatencyPlay(string Exe, string Name, string? Path, DateTime Start, string Sentence, string Share);

/// <summary>A play's line of What stood out (1.24): its game's icon, "Dota 2, Thu 26 Nov, 9:31 PM", the sentence, "6 of 41 stutters". Opens the play on Games.</summary>
public sealed record LatencyPlayRow(LatencyPlay Play, string Title)
{
    public bool HasIcon => Play.Path is not null;
    public string Letter => Play.Name.Length > 0 ? Play.Name[..1].ToUpperInvariant() : "?";
}

/// <summary>What an opened driver shows of the period (see <see cref="ReportService.LatencyDriverAsync"/>).</summary>
public sealed record LatencyDriverData(List<DriverTally> Hours, (long Minute, int Us, string Driver)? Longest, DriverSplit? Split,
    List<Core.Stability.SystemChange> Changes, int? UsualUs, long? FirstSplitHour);

/// <summary>A line of the summary beside the longest delay: an icon, the statement, amber when it needs a look, grey when it's only context.</summary>
/// <param name="IconBack">Its square's colour (1.22.0: the green check's soft green); the usual grey square when null.</param>
public sealed record LatencyLine(string Icon, string Text, bool Warm = false, bool Quiet = false, string IconBrush = "MutedBrush", string IconBack = "Surface2Brush");

/// <summary>A driver in the list: who, its file, its longest, its calls over 1 ms, its time in all, its usual longest.</summary>
/// <param name="IconBrush">Since 1.22.0 its icon's colour and its square's (<paramref name="IconBack"/>), by its kind (see <see cref="LatencyViewModel.KindTint"/>),
/// and its longest as a share of the period's longest (<paramref name="Share"/>, its bar).</param>
public sealed record LatencyDriverRow(string Driver, string Icon, string Who, string File, string Longest, string Over, bool HasOver, string Busy, string Usual, string Tip,
    string IconBrush = "MutedBrush", string IconBack = "Surface2Brush", double Share = 0);

/// <summary>
/// A row of Drivers right now (1.23.0, issue #18 item 11): one per driver, kept while the driver keeps making calls and
/// changed in place every 2 seconds, so the list is never built again as it moves.
/// </summary>
public sealed partial class LiveDriverRow(string driver) : ObservableObject
{
    /// <summary>Its file, the row's key; it opens as an Every driver row does.</summary>
    public string Driver { get; } = driver;
    [ObservableProperty] private string _icon = "";
    [ObservableProperty] private string _iconBrush = "MutedBrush";
    [ObservableProperty] private string _iconBack = "Surface2Brush";
    [ObservableProperty] private string _who = "";
    [ObservableProperty] private string _file = "";
    [ObservableProperty] private string _busy = "";
    [ObservableProperty] private string _longest = "";
    /// <summary>Its longest call was 1 ms or longer: its dot amber, else blue.</summary>
    [ObservableProperty] private bool _isLong;
    [ObservableProperty] private string _calls = "";
    /// <summary>Its time busy as a share of the busiest driver's: its bar.</summary>
    [ObservableProperty] private double _share;
    /// <summary>Its bar's hover: its time busy, its share of every driver's, against the busiest, and its DPCs and interrupts.</summary>
    [ObservableProperty] private RichTip? _tip;
    /// <summary>Under the pointer, or kept lit by a click (1.24): its row and the 2-second bars it was behind light up, with Open on the row.</summary>
    [ObservableProperty] private bool _isLit;

    // What it's sorted by.
    internal long BusyUs;
    internal int LongestUs;
    internal double Rate;
}

/// <summary>
/// A line of What stood out: the driver behind a moment's longest delay (opens it here), with how many others were in the
/// same minutes (its hover names them), or an update's before and after (opens it on Timeline).
/// </summary>
public sealed record LatencyMarkRow(string Icon, string Title, string Detail, string When, DelayStretch? Mark, DateTime? ResultDay,
    string IconBrush = "TextBrush", string IconBack = "Surface2Brush")
{
    /// <summary>" and 2 others", in grey after the driver.</summary>
    public string Others { get; init; } = "";
    public RichTip? Tip { get; init; }
}

/// <summary>What stood out, in two lists: later in the session, and within 10 minutes of a start.</summary>
public sealed record LatencyMomentGroup(string Title, IReadOnlyList<LatencyMarkRow> Rows);

/// <summary>A row of what's installed around a driver (or seen inside it): its name, its file and maker, its kind's glyph, whether it's Windows' own.</summary>
public sealed record AroundRow(string Name, string Sub, string Glyph, bool Windows, bool Off = false)
{
    public string Ink => Windows ? "FaintBrush" : "CpuBrush";
}

/// <summary>One list of what's installed around a driver: other makers' drivers each on a row, Windows' own as one grey line.</summary>
public sealed record AroundGroupView(string Title, IReadOnlyList<AroundRow> Rows, string WindowsLine, string WindowsTip)
{
    public bool HasWindowsLine => WindowsLine.Length > 0;

    public static AroundGroupView Of(Core.Drivers.AroundGroup g)
    {
        var others = g.Items.Where(i => !i.Windows).Select(i => new AroundRow(i.Name,
            i.Off ? Lang.T($"{i.File}, {i.Maker ?? Lang.T("maker not known")}, off now") : $"{i.File}, {i.Maker ?? Lang.T("maker not known")}",
            LatencyWords.Icon(i.File, null), false, i.Off)).ToList();
        var own = g.Items.Where(i => i.Windows).ToList();
        // Only Windows' own: they are the list, a row each (there is nothing else to tell apart).
        if (others.Count == 0) return new(g.Title, [.. own.Select(i => new AroundRow(i.Name, i.File, LatencyWords.Icon(i.File, null), true, i.Off))], "", "");
        string line = own.Count == 0 ? "" : own.Count == 1 ? Lang.T("And 1 of Windows' own") : Lang.T($"And {own.Count} of Windows' own");
        return new(g.Title, others, line, string.Join(Environment.NewLine, own.Select(i => $"{i.Name} ({i.File})")));
    }
}

/// <summary>
/// The Latency page (issue #15, approved mock-up 2026-11-24): everything about latency in one place. Right now, the
/// longest a driver kept a CPU core busy each second and the app wake-up check (with its switch); the period's longest
/// delay with whose and when; each hour's longest; every driver, any of which opens; and what stood out (the Timeline's
/// driver marks and updates that changed driver delays). Facts only, no verdict, no other tool named.
/// </summary>
public sealed partial class LatencyViewModel : ObservableObject
{
    private readonly ReportService _reports;
    private readonly SettingsModel _settings;

    /// <summary>Opens a play on Games (its game's program, when it began).</summary>
    public Action<string, DateTime>? OpenPlay { get; init; }
    /// <summary>Opens a day's update before and after on the Timeline.</summary>
    public Action<DateTime>? OpenChange { get; init; }
    /// <summary>Goes to another page (Back to Timeline).</summary>
    public Action<string>? GoTo { get; init; }

    public LatencyViewModel(ReportService reports, LiveData live, SettingsModel settings)
    {
        _reports = reports;
        _settings = settings;
        live.LatencyChanged += ApplyLive;
        settings.Changed += () => { OnPropertyChanged(nameof(WakeOn)); OnPropertyChanged(nameof(WakeOff)); };
    }

    // ── The period (as the other look-back pages: a day, the last 7 days, 30 days, 12 months, or a custom range) ──

    [ObservableProperty] private ReportRange _unit = ReportRange.Week;
    [ObservableProperty] private DateTime _anchor = DateTime.Today;
    [ObservableProperty] private DateTime? _firstDay;
    [ObservableProperty] private DateTime _customFrom;
    [ObservableProperty] private DateTime _customTo;

    private (DateTime From, DateTime To) Period => PeriodPicker.Bounds(Unit, Anchor, CustomFrom, CustomTo);
    public bool IncludesToday => Period.To > DateTime.Today;
    public string RangeNote => PeriodPicker.Span(Unit, Anchor, CustomFrom, CustomTo);

    partial void OnUnitChanged(ReportRange value) { OnPropertyChanged(nameof(RangeNote)); if (value != ReportRange.Custom || CustomTo > CustomFrom) _ = RefreshAsync(); }
    partial void OnAnchorChanged(DateTime value) { OnPropertyChanged(nameof(RangeNote)); _ = RefreshAsync(); }
    partial void OnCustomFromChanged(DateTime value) => CustomChanged();
    partial void OnCustomToChanged(DateTime value) => CustomChanged();

    private void CustomChanged()
    {
        OnPropertyChanged(nameof(RangeNote));
        if (Unit == ReportRange.Custom && CustomTo > CustomFrom) _ = RefreshAsync();
    }

    public void NewDay(DateTime was)
    {
        var anchor = PeriodPicker.AfterMidnight(Unit, Anchor, was, DateTime.Today);
        if (anchor != Anchor) { Anchor = anchor; return; }
        OnPropertyChanged(nameof(RangeNote));
        _ = RefreshAsync();
    }

    /// <summary>All, In games or Outside games.</summary>
    [ObservableProperty] private LatencyFilter _filter = LatencyFilter.All;
    partial void OnFilterChanged(LatencyFilter value) => _ = RefreshAsync();

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowLoading), nameof(ShowPage), nameof(ShowNoAdmin), nameof(ShowDrivers), nameof(ShowNothing))] private bool _loaded;

    /// <summary>The agent runs without admin rights: Windows gives it no driver timings (set by the shell).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowNoAdmin), nameof(ShowDrivers), nameof(ShowNothing), nameof(WakeOffText), nameof(LiveNeedsAdmin), nameof(ShowLiveRestart))] private bool _noAdmin;

    public bool ShowLoading => !Loaded;
    public bool ShowPage => Loaded;
    /// <summary>No admin rights and nothing recorded in the period: one message in place of the driver parts.</summary>
    public bool ShowNoAdmin => Loaded && NoAdmin && !HasDrivers;
    public bool ShowDrivers => Loaded && HasDrivers;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowNoAdmin), nameof(ShowDrivers), nameof(ShowNothing))] private bool _hasDrivers;
    /// <summary>Admin rights, but nothing recorded in the period (before the trace started, or the PC off).</summary>
    public bool ShowNothing => Loaded && !NoAdmin && !HasDrivers;

    /// <summary>The sidebar's "Restart with admin", offered on the no-admin card (set by the shell).</summary>
    public System.Windows.Input.ICommand? RestartWithAdmin { get; init; }

    /// <summary>Whether this account can give admin rights (a standard account can't, so no button there).</summary>
    public Func<bool>? CanRestartAdmin { get; init; }

    public bool ShowRestartAdmin => RestartWithAdmin is not null && (CanRestartAdmin?.Invoke() ?? true);

    private LatencyPage? _page;
    private int _load;

    public async Task RefreshAsync()
    {
        int id = ++_load;
        IsLoading = true;
        try
        {
            FirstDay ??= await _reports.FirstMinuteDayAsync();
            var (from, to) = Period;
            if (to <= from) return;
            var page = await _reports.LatencyAsync(from, to, Filter);
            if (id != _load || page is null) return;
            // Why its empty stretches are empty, from Windows' own log, as Temperatures says it (a long period just says "Not recorded").
            _power = (to - from).TotalDays <= LatencyReport.HourlyDays ? await Task.Run(() => Core.Stability.CrashLogReader.ReadPower(from.AddDays(-2))) : null;
            if (id != _load) return;
            OnPropertyChanged(nameof(GapReason));
            _page = page;
            Fill(page);
            Loaded = true;
            // The driver open keeps up with the period, unless another one is being opened right now (a Timeline line).
            if (_opening == 0 && Opened is { } open && !open.IsMark) await OpenDriverAsync(open.Driver, keepFrom: open.FromTimeline);
        }
        finally
        {
            if (id == _load) IsLoading = false;
        }
    }

    private IReadOnlyList<Core.Stability.PowerEvent>? _power;

    /// <summary>Why a stretch of the charts has nothing recorded (its ends in Unix milliseconds): the PC was off, asleep, shut off suddenly.</summary>
    public Func<long, long, Core.Stability.GapReason> GapReason => (from, to) => Core.Stability.PowerLog.Reason(
        DateTimeOffset.FromUnixTimeMilliseconds(from).LocalDateTime, DateTimeOffset.FromUnixTimeMilliseconds(to).LocalDateTime, _power, TimeSpan.FromMinutes(61));

    // ── Right now (live, only while the page is open) ──

    // ── The background agent (1.24) ──

    /// <summary>RigSight's background agent isn't running (and isn't on its way): the whole live part is one plain message.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowLive))] private bool _agentMissing;
    public bool ShowLive => !AgentMissing;
    private bool _connected, _pageOpen;

    /// <summary>Told by the shell as the agent comes and goes.</summary>
    public void SetAgent(bool connected, bool pending, bool noAdmin)
    {
        bool came = connected && !_connected;
        _connected = connected;
        NoAdmin = noAdmin;
        AgentMissing = !connected && !pending;
        if (!connected) LiveGone();
        else if (came && _pageOpen) StartWaiting();
    }

    // Nothing live any more: the figures and strips go, so old ones are never taken for now.
    private void LiveGone()
    {
        LiveRowsGo();
        _shown = default;
        LiveDrivers = true;
        LiveDriverBars = LiveWakeBars = [];
        LiveDriverNumber = LiveWakeNumber = "–";
        LiveDriverWho = LiveDriverNote = LiveWakeNote = "";
        LiveRowsLate = false;
        _wait?.Stop();
    }

    // The driver list is given this long after the page opens (or the agent comes back) before its spinner gives way to a line.
    internal static TimeSpan ListWithin = TimeSpan.FromSeconds(10);
    private System.Windows.Threading.DispatcherTimer? _wait;

    private void StartWaiting()
    {
        _wait?.Stop();
        LiveRowsLate = false;
        if (!LiveRowsWaiting) return;
        _wait = new System.Windows.Threading.DispatcherTimer { Interval = ListWithin };
        _wait.Tick += (_, _) =>
        {
            _wait?.Stop();
            if (!LiveRowsWaiting) return;
            LiveRowsLate = true;
            Log.Write("latency", $"Expected the list of drivers from the agent within {ListWithin.TotalSeconds:0} seconds of opening the page, got none");
        };
        _wait.Start();
    }

    /// <summary>The page came on screen: its driver list is on its way.</summary>
    public void LiveOpened()
    {
        _pageOpen = true;
        if (_connected) StartWaiting();
    }

    // ── The live figures ──

    /// <summary>No driver timings because the agent has no admin rights (the shield card, with Restart with admin where the account can).</summary>
    public bool LiveNeedsAdmin => NoAdmin || (!LiveDrivers && !_liveAdmin);
    public bool ShowLiveRestart => LiveNeedsAdmin && ShowRestartAdmin;
    private bool _liveAdmin = true;

    [ObservableProperty] private bool _liveDrivers = true;
    [ObservableProperty] private string _liveMissingTitle = "";
    [ObservableProperty] private string _liveMissingText = "";
    [ObservableProperty] private string _liveDriverNumber = "–";
    [ObservableProperty] private string _liveDriverWho = "";
    [ObservableProperty] private string _liveDriverNote = "";
    [ObservableProperty] private IReadOnlyList<LiveBar> _liveDriverBars = [];
    [ObservableProperty] private string _liveWakeNumber = "–";
    [ObservableProperty] private string _liveWakeNote = "";
    [ObservableProperty] private IReadOnlyList<LiveBar> _liveWakeBars = [];
    [ObservableProperty] private string _wakeHow = LatencyWords.HowItRuns(8);
    [ObservableProperty] private bool _hasLive;

    public string WakeOffText => NoAdmin ? LatencyWords.OffNoAdmin : LatencyWords.Off;

    /// <summary>The app wake-up check runs (its setting; the switch on the page).</summary>
    public bool WakeOn
    {
        get => _settings.Current.Latency.WakeCheck;
        set
        {
            if (value == WakeOn) return;
            _settings.Update(s => s.Latency.WakeCheck = value);
            Log.Write("latency", value ? "App wake-up check turned on" : "App wake-up check turned off");
            OnPropertyChanged();
            OnPropertyChanged(nameof(WakeOff));
            if (!value) { LiveWakeBars = []; LiveWakeNumber = "–"; LiveWakeNote = ""; }
            // The summary's wake-up line follows the switch (the approved mock-up: off, no wake-up line).
            if (_page is { } page) Fill(page);
        }
    }

    public bool WakeOff => !WakeOn;

    [RelayCommand] private void TurnWakeOn() => WakeOn = true;

    /// <summary>Each second's figures: drivers in bars (each pair of seconds one bar, as the taskbar reads it), the wake-up check as a line.</summary>
    private void ApplyLive(LatencyLive live)
    {
        HasLive = true;
        LiveDrivers = live.Drivers;
        _liveAdmin = live.Admin;
        OnPropertyChanged(nameof(LiveNeedsAdmin));
        OnPropertyChanged(nameof(ShowLiveRestart));
        // No driver timings: refused (no admin rights), or the trace is down for now and tried again later.
        (LiveMissingTitle, LiveMissingText) = live.Admin
            ? (Lang.T("Driver timings aren't coming in right now."), Lang.T("Windows stopped giving them to RigSight for now. It tries again every half hour, and what was recorded before still shows below."))
            : (Lang.T("Needs admin rights"), Lang.T("Windows only gives driver timings to apps with admin rights."));
        int n = live.Seconds.Length;
        var parts = _page?.Report.Drivers.ToDictionary(d => d.Driver, d => d.Part, StringComparer.OrdinalIgnoreCase) ?? [];
        if (live.DriversNow is { } now) ApplyDriversNow(now, live.DriversNowSeconds, parts);
        // Two seconds at a time, paired by the clock (an even second and the one after): a bar never merges with the next
        // as a new second comes in, and the newest bar, its label and the big figure are the same 2 seconds. The strips are
        // drawn again only when a new pair is whole, not every second.
        var pairs = LivePairs(live.Seconds);
        if (pairs.Count == 0) return;
        var key = (live.Seconds[pairs[^1]], live.Drivers, live.WakeOn && WakeOn, parts.Count);
        if (key == _shown) return;
        bool first = _shown.Second == 0;
        _shown = key;

        if (live.Drivers)
        {
            var bars = new List<LiveBar>();
            var pick = pairs.Select(i => live.DriverUs[i] >= live.DriverUs[i + 1] ? i : i + 1).ToList();
            int longest = pick.Max(i => live.DriverUs[i]), longCount = pick.Count(i => live.DriverUs[i] >= DriverRules.LongUs);
            foreach (int j in pick)
            {
                int us = live.DriverUs[j];
                string at = TimeText.At(TimeUtil.FromUnix(live.Seconds[j]), "h:mm:ss tt");
                string file = live.Driver[j];
                bars.Add(new LiveBar(us, us >= DriverRules.LongUs,
                    us == 0 ? $"{at}\n{Lang.T("No driver call")}" : $"{at}\n{LatencyWords.Ms(us)}, {LatencyWords.Who(file, parts.GetValueOrDefault(file))}",
                    () => LiveDriverTip(at, us, file, parts.GetValueOrDefault(file), longest, longCount), us == 0 ? null : file));
            }
            LiveDriverBars = bars;
            int k = pick[^1];
            LiveDriverNumber = live.DriverUs[k] == 0 ? "–" : LatencyWords.Number(live.DriverUs[k]);
            LiveDriverWho = live.DriverUs[k] == 0 ? "" : LiveWho(live.Driver[k], parts);
            int top = pick.MaxBy(i => live.DriverUs[i]);
            LiveDriverNote = live.DriverUs[top] == 0 ? ""
                : Lang.T($"Longest in the last 2 minutes {LatencyWords.Ms(live.DriverUs[top])}, {LatencyWords.Mid(LatencyWords.Who(live.Driver[top], parts.GetValueOrDefault(live.Driver[top])))}.");
        }

        if (live.WakeOn)
        {
            WakeHow = LatencyWords.HowItRuns(live.WakeRate);
            var line = new List<LiveBar>();
            int rate = live.WakeRate, highest = pairs.Max(i => Math.Max(live.WakeUs[i], live.WakeUs[i + 1]));
            foreach (int i in pairs)
            {
                int us = Math.Max(live.WakeUs[i], live.WakeUs[i + 1]);
                int usual = live.WakeUs[i] > 0 && live.WakeUs[i + 1] > 0 ? (live.WakeMedianUs[i] + live.WakeMedianUs[i + 1]) / 2 : Math.Max(live.WakeMedianUs[i], live.WakeMedianUs[i + 1]);
                string at = TimeText.At(TimeUtil.FromUnix(live.Seconds[i]), "h:mm:ss tt");
                line.Add(new LiveBar(us, us >= DriverRules.LongUs, us == 0 ? $"{at}\n{Lang.T("No check")}" : $"{at}\n{Lang.T($"Longest {LatencyWords.Ms(us)}, usually {LatencyWords.Ms(usual)}")}",
                    () => LiveWakeTip(at, us, usual, highest, rate)));
            }
            LiveWakeBars = line;
            LiveWakeNumber = line[^1].Us > 0 ? LatencyWords.Number(line[^1].Us) : "–";
            LiveWakeNote = highest > 0 ? Lang.T($"Highest in the last 2 minutes {LatencyWords.Ms(highest)}") : live.WakeRate == 0 ? Lang.T("Paused while Battery Saver is on.") : "";
        }
    }

    private (long Second, bool Drivers, bool Wake, int Parts) _shown;

    /// <summary>The bars a live strip has: the last 2 minutes, less a pair still half made at either end.</summary>
    internal const int LiveBarsShown = 59;

    /// <summary>The first second's place of each whole pair (an even second and the one after), oldest first, as many as the strip shows.</summary>
    internal static List<int> LivePairs(IReadOnlyList<long> seconds)
    {
        var pairs = new List<int>();
        for (int i = 0; i + 1 < seconds.Count; i++)
            if (seconds[i] % 2 == 0 && seconds[i + 1] == seconds[i] + 1) pairs.Add(i);
        return pairs.Count > LiveBarsShown ? pairs[^LiveBarsShown..] : pairs;
    }

    // ── Drivers right now (1.23.0, issue #18 item 11, approved mock-up "New"): every driver of the last 10 seconds ──

    public enum LiveSort { Busy, Longest, Calls }

    [ObservableProperty] private LiveSort _liveDriverSort = LiveSort.Busy;
    partial void OnLiveDriverSortChanged(LiveSort value) => SortLiveRows(now: true);

    /// <summary>The rows, kept and changed in place; only their order moves.</summary>
    public System.Collections.ObjectModel.ObservableCollection<LiveDriverRow> LiveDriverRows { get; } = [];

    /// <summary>No list from the agent yet since the page opened: the spinner, then (10 seconds on) a line, never a spinner for ever.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LiveRowsEmpty), nameof(LiveRowsShown), nameof(LiveRowsSpin), nameof(LiveRowsNone))] private bool _liveRowsWaiting = true;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LiveRowsSpin), nameof(LiveRowsNone))] private bool _liveRowsLate;
    public bool LiveRowsSpin => LiveRowsWaiting && !LiveRowsLate;
    public bool LiveRowsNone => LiveRowsWaiting && LiveRowsLate;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LiveRowsEmpty), nameof(LiveRowsShown))] private bool _hasLiveRows;
    public bool LiveRowsEmpty => !LiveRowsWaiting && !HasLiveRows;
    public bool LiveRowsShown => !LiveRowsWaiting && HasLiveRows;

    private readonly Dictionary<string, LiveDriverRow> _liveRowsByDriver = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The page went off screen: the rows go, so it opens again on the spinner rather than on old figures.</summary>
    public void LiveClosed()
    {
        _pageOpen = false;
        _wait?.Stop();
        LiveRowsLate = false;
        LiveRowsGo();
    }

    private void LiveRowsGo()
    {
        LiveDriverRows.Clear();
        _liveRowsByDriver.Clear();
        HasLiveRows = false;
        LiveRowsWaiting = true;
        (_hoveredDriver, _pinnedDriver, _sortedAt) = (null, null, 0);
        LitDriver = null;
    }

    // ── A driver lit across its row and the strip (1.24) ──

    /// <summary>The driver whose bars are lit and the rest dimmed: the row under the pointer, else the one kept by a click.</summary>
    [ObservableProperty] private string? _litDriver;
    private string? _hoveredDriver, _pinnedDriver;

    /// <summary>The pointer came over a row of Drivers right now, or left it (null).</summary>
    public void HoverLiveDriver(LiveDriverRow? row)
    {
        _hoveredDriver = row?.Driver;
        LightDriver();
    }

    /// <summary>A click on a row keeps its driver lit, with Open on it; another click lets it go (the owner's default, 1.24).</summary>
    [RelayCommand]
    private void PinLiveDriver(LiveDriverRow row)
    {
        _pinnedDriver = string.Equals(_pinnedDriver, row.Driver, StringComparison.OrdinalIgnoreCase) ? null : row.Driver;
        LightDriver();
    }

    private void LightDriver()
    {
        string? lit = _hoveredDriver ?? _pinnedDriver;
        foreach (var row in LiveDriverRows) row.IsLit = string.Equals(row.Driver, lit, StringComparison.OrdinalIgnoreCase);
        LitDriver = lit;
    }

    private void ApplyDriversNow(List<LatencyDriverNow> now, int seconds, IReadOnlyDictionary<string, DriverPart?> parts)
    {
        LiveRowsWaiting = LiveRowsLate = false;
        _wait?.Stop();
        long all = Math.Max(1, now.Sum(d => d.BusyUs));
        long top = Math.Max(1, now.Count == 0 ? 1 : now.Max(d => d.BusyUs));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in now)
        {
            if (!seen.Add(d.Driver)) continue;
            if (!_liveRowsByDriver.TryGetValue(d.Driver, out var row))
            {
                row = new LiveDriverRow(d.Driver);
                _liveRowsByDriver[d.Driver] = row;
                LiveDriverRows.Add(row);
            }
            var part = parts.GetValueOrDefault(d.Driver);
            (row.IconBrush, row.IconBack) = KindTint(d.Driver, part);
            row.Icon = LatencyWords.Icon(d.Driver, part);
            row.Who = LatencyWords.Who(d.Driver, part);
            row.File = LatencyWords.File(d.Driver, part);
            (row.BusyUs, row.LongestUs, row.Rate) = (d.BusyUs, d.LongestUs, LatencyWords.Rate(d.Calls, seconds));
            row.Busy = LatencyWords.Ms(d.BusyUs);
            row.Longest = LatencyWords.Ms(d.LongestUs);
            row.IsLong = LatencyWords.IsLong(d.LongestUs);
            row.Calls = LatencyWords.PerSecond(row.Rate);
            row.Share = Math.Clamp((double)d.BusyUs / top, 0.02, 1);
            row.Tip = LiveRowTip(row, d, all, top, seconds);
        }
        // Drivers that made no call in the window leave the list.
        for (int i = LiveDriverRows.Count - 1; i >= 0; i--)
            if (!seen.Contains(LiveDriverRows[i].Driver))
            {
                _liveRowsByDriver.Remove(LiveDriverRows[i].Driver);
                LiveDriverRows.RemoveAt(i);
            }
        SortLiveRows();
        HasLiveRows = LiveDriverRows.Count > 0;
        if (_pinnedDriver is { } pinned && !seen.Contains(pinned)) _pinnedDriver = null;
        if (_hoveredDriver is { } hovered && !seen.Contains(hovered)) _hoveredDriver = null;
        LightDriver();
    }

    /// <summary>A row's bar, hovered (1.24): the driver's time busy, its share of every driver's, and against the busiest, which is what the bar is drawn against.</summary>
    private static RichTip LiveRowTip(LiveDriverRow row, LatencyDriverNow d, long all, long top, int seconds) => new(row.Who)
    {
        Sub = seconds == 1 ? Lang.T($"{row.File} · the last second") : Lang.T($"{row.File} · the last {seconds} seconds"),
        Big = row.Busy,
        BigWord = Lang.T("time busy"),
        Facts =
        [
            new(Lang.T("Share of all drivers"), 100.0 * d.BusyUs / all < 1 ? Lang.T("under 1%") : $"{Math.Round(100.0 * d.BusyUs / all):0}%"),
            new(Lang.T("Against the busiest"), d.BusyUs >= top ? Lang.T("The busiest") : 100.0 * d.BusyUs / top < 1 ? Lang.T("under 1%") : $"{Math.Round(100.0 * d.BusyUs / top):0}%"),
            new(Lang.T("DPCs and interrupts"), LatencyWords.Split(d.DpcUs, d.IsrUs), Wide: true),
        ],
        Foot = Lang.T("The bar is its time busy against the busiest driver"),
    };

    // The order by the heading picked, by moving rows (never rebuilding them); the name breaks ties so equal rows don't swap.
    // At most every 10 seconds as the figures move (the rows don't jump about), at once when another heading is picked.
    private void SortLiveRows(bool now = false)
    {
        if (!now && _sortedAt != 0 && Environment.TickCount64 - _sortedAt < SortEveryMs) return;
        _sortedAt = Environment.TickCount64;
        var order = (LiveDriverSort switch
        {
            LiveSort.Longest => LiveDriverRows.OrderByDescending(r => r.LongestUs).ThenByDescending(r => r.BusyUs),
            LiveSort.Calls => LiveDriverRows.OrderByDescending(r => r.Rate).ThenByDescending(r => r.BusyUs),
            _ => LiveDriverRows.OrderByDescending(r => r.BusyUs),
        }).ThenBy(r => r.Driver, StringComparer.OrdinalIgnoreCase).ToList();
        for (int i = 0; i < order.Count; i++)
        {
            int at = LiveDriverRows.IndexOf(order[i]);
            if (at != i) LiveDriverRows.Move(at, i);
        }
    }

    private long _sortedAt;
    internal const int SortEveryMs = 10_000;

    [RelayCommand]
    private Task OpenLiveDriver(LiveDriverRow row) => OpenDriverAsync(row.Driver, keepFrom: false);

    private static string LiveWho(string driver, IReadOnlyDictionary<string, DriverPart?> parts) =>
        driver.Length == 0 ? LatencyWords.Who("", null) : $"{LatencyWords.Who(driver, parts.GetValueOrDefault(driver))} · {driver}";

    // ── The period's summary ──

    [ObservableProperty] private string _longestNumber = "";
    [ObservableProperty] private string _longestWho = "";
    [ObservableProperty] private string _longestFile = "";
    /// <summary>The heading's square: the longest's kind, in its colour.</summary>
    [ObservableProperty] private string _longestIcon = "\uE950";
    [ObservableProperty] private string _longestTint = "CpuBrush";
    [ObservableProperty] private string _longestWhen = "";

    // Beside it, the driver that went over 1 ms the most.
    [ObservableProperty] private string _mostNumber = "";
    [ObservableProperty] private string _mostWord = "";
    [ObservableProperty] private string _mostWho = "";
    [ObservableProperty] private string _mostFile = "";
    [ObservableProperty] private string _mostIcon = "\uE950";
    [ObservableProperty] private string _mostTint = "CpuBrush";
    [ObservableProperty] private string _mostShare = "";
    [ObservableProperty] private IReadOnlyList<LatencyLine> _lines = [];

    // ── The chart ──

    public enum ChartMetric { Driver, Wake, Over }

    [ObservableProperty] private ChartMetric _metric = ChartMetric.Driver;
    partial void OnMetricChanged(ChartMetric value) { if (_page is { } p) FillChart(p.Report); }
    [ObservableProperty] private IReadOnlyList<LatencyChartSlot> _slots = [];
    [ObservableProperty] private string _chartTitle = "";
    [ObservableProperty] private bool _chartIsMs = true;
    [ObservableProperty] private bool _chartShowsGuidance = true;
    /// <summary>The bars' colour: the wake-up check's violet for its own chart (as its live line), else the text colour.</summary>
    [ObservableProperty] private string _chartBrush = "TextBrush";
    [ObservableProperty] private string _chartNote = "";

    // ── The drivers ──

    public enum DriverSort { Over, Longest, Busy }

    [ObservableProperty] private DriverSort _sort = DriverSort.Over;
    partial void OnSortChanged(DriverSort value) { if (_page is { } p) FillDrivers(p.Report); }
    [ObservableProperty] private IReadOnlyList<LatencyDriverRow> _driverRows = [];
    [ObservableProperty] private string _driversNote = "";

    // ── What stood out ──

    /// <summary>Updates that changed driver delays.</summary>
    [ObservableProperty] private IReadOnlyList<LatencyMarkRow> _updates = [];
    /// <summary>The moments drivers kept the CPU busy much longer than usual, those near a start apart; a list with none isn't there.</summary>
    [ObservableProperty] private IReadOnlyList<LatencyMomentGroup> _moments = [];
    [ObservableProperty] private string _marksEmptyTitle = "";
    [ObservableProperty] private string _marksEmptyText = "";
    public bool HasMoments => Moments.Count > 0;
    partial void OnMomentsChanged(IReadOnlyList<LatencyMomentGroup> value) { OnPropertyChanged(nameof(HasMoments)); OnPropertyChanged(nameof(NothingStoodOut)); }
    partial void OnUpdatesChanged(IReadOnlyList<LatencyMarkRow> value) => OnPropertyChanged(nameof(NothingStoodOut));
    /// <summary>The plays in which a driver stood out at stutters (1.24): all of In games' list, after the marks on All.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasPlays), nameof(NothingStoodOut))] private IReadOnlyList<LatencyPlayRow> _plays = [];
    public bool HasPlays => Plays.Count > 0;
    public bool NothingStoodOut => !HasMoments && Updates.Count == 0 && !HasPlays;

    [RelayCommand]
    private void OpenPlayRow(LatencyPlayRow row) => OpenPlay?.Invoke(row.Play.Exe, row.Play.Start);

    private Dictionary<DateTime, ChangeResult> _results = [];

    private void Fill(LatencyPage page)
    {
        var r = page.Report;
        HasDrivers = r.HasDrivers;

        // The longest delay of the period, whose, when, and what was in front.
        if (r.Longest is { } l)
        {
            var part = r.Drivers.FirstOrDefault(d => d.Driver.Equals(l.Driver, StringComparison.OrdinalIgnoreCase))?.Part;
            LongestNumber = LatencyWords.Number(l.Us);
            LongestIcon = LatencyWords.Icon(l.Driver, part);
            LongestTint = KindTint(l.Driver, part).Ink;
            LongestWho = LatencyWords.Who(l.Driver, part);
            LongestFile = LatencyWords.File(l.Driver, part);
            var at = TimeUtil.FromUnix(l.Minute);
            string when = Lang.T($"{at:dddd d MMMM}, {TimeText.Time(at)}");
            LongestWhen = l.Minute == 0 ? "" : LatencyWords.AfterStart(DriverDelays.MinutesAfterStart(l.Minute, page.Starts)) is { } start ? $"{when}, {start}"
                : page.LongestApp is { } app ? Lang.T($"{at:dddd d MMMM}, {TimeText.Time(at)}, with {app} in front") : when;
        }

        var most = r.Drivers.MaxBy(d => d.Long);
        bool over = most is { Long: > 0 };
        MostNumber = over ? most!.Long.ToString("N0", CultureInfo.CurrentCulture) : Lang.T("None");
        MostWord = !over ? "" : most!.Long == 1 ? Lang.T("time") : Lang.T("times");
        MostWho = over ? LatencyWords.Who(most!.Driver, most.Part) : "";
        MostFile = over ? LatencyWords.File(most!.Driver, most.Part) : "";
        MostIcon = over ? LatencyWords.Icon(most!.Driver, most.Part) : "\uE950";
        MostTint = over ? KindTint(most!.Driver, most.Part).Ink : "CpuBrush";
        MostShare = over ? LatencyWords.ShareLine(most!.Long, r.Long) : LatencyWords.OverLine(0, null);

        var lines = new List<LatencyLine>();
        if (r.TooSoon) lines.Add(new("", LatencyWords.TooSoon(r.HistoryDays)));
        if (r.Wake is { } w && WakeOn) lines.Add(new("", LatencyWords.WakeLine(w), IconBrush: "PurpleBrush", IconBack: "PurpleSoftBrush"));
        if (LatencyWords.LostLine(r.LostMinutes) is { } lost) lines.Add(new("", lost, Warm: true, IconBrush: "WarmBrush", IconBack: "WarmSoftBrush"));
        // Nothing dropped: the one coloured sentence icon, a green check (the approved mock-up, 1.22.0).
        else if (r.FirstDriverHour is long first) lines.Add(new("", first > TimeUtil.ToUnix(r.From) ? LatencyWords.Recording(TimeUtil.FromUnix(first)) : LatencyWords.NothingDropped, Quiet: true,
            IconBrush: "GoodBrush", IconBack: "GoodSoftBrush"));
        Lines = lines;

        FillChart(r);
        FillDrivers(r);
        _ = FillMarksAsync(page);
    }

    /// <summary>When the chart's figures were first recorded (the wake-up check began later than the drivers): before it, "not recorded yet".</summary>
    [ObservableProperty] private DateTime? _chartRecordedFrom;
    /// <summary>When driver activity was first recorded, for an opened driver's chart.</summary>
    [ObservableProperty] private DateTime? _driverRecordedFrom;

    private void FillChart(LatencyReport r)
    {
        long? first = Metric == ChartMetric.Wake ? r.FirstWakeHour : r.FirstDriverHour;
        ChartRecordedFrom = first is long f ? TimeUtil.FromUnix(f) : null;
        DriverRecordedFrom = r.FirstDriverHour is long d ? TimeUtil.FromUnix(d) : null;
        bool hourly = (r.To - r.From).TotalDays <= LatencyReport.HourlyDays;
        ChartIsMs = Metric != ChartMetric.Over;
        ChartShowsGuidance = Metric == ChartMetric.Driver;
        // One colour each, brighter from 1 ms: driver delays blue with the 1 ms line alone amber (nearly every hour of a
        // normal PC reaches it, and a week of amber bars read as a week of trouble), the wake-up check's violet.
        ChartBrush = Metric == ChartMetric.Wake ? "PurpleBrush" : "CpuBrush";
        ChartTitle = (Metric, hourly) switch
        {
            (ChartMetric.Driver, true) => Lang.T("Longest driver delay each hour"),
            (ChartMetric.Driver, false) => Lang.T("Longest driver delay each day"),
            (ChartMetric.Wake, true) => Lang.T("Longest app wake-up delay each hour"),
            (ChartMetric.Wake, false) => Lang.T("Longest app wake-up delay each day"),
            (_, true) => Lang.T("Times over 1 ms each hour"),
            _ => Lang.T("Times over 1 ms each day"),
        };
        ChartNote = Metric == ChartMetric.Wake && r.Wake is null ? Lang.T("No wake-up checks were recorded in these days.") : "";
        var parts = r.Drivers.ToDictionary(d => d.Driver, d => d.Part, StringComparer.OrdinalIgnoreCase);
        var slots = new List<LatencyChartSlot>();
        int every = Math.Max(1, (int)Math.Ceiling(r.Slots.Count / 8.0));
        for (int i = 0; i < r.Slots.Count; i++)
        {
            var s = r.Slots[i];
            string axis = !hourly ? (i % every == 0 ? s.Start.ToString("d MMM", CultureInfo.CurrentCulture) : "")
                : r.Slots.Count <= 24 ? (i % 3 == 0 ? TimeText.At(s.Start, "h tt") : "")
                : s.Start.Hour == 0 || i == 0 ? s.Start.ToString("ddd d", CultureInfo.CurrentCulture) : "";
            string title = hourly ? Lang.T($"{s.Start:ddd d MMM}, {TimeText.Time(s.Start)} to {TimeText.Time(s.End)}") : s.Start.ToString("dddd d MMMM", CultureInfo.CurrentCulture);
            double? value = Metric switch { ChartMetric.Driver => s.LongestUs, ChartMetric.Wake => s.WakeUs, _ => s.LongestUs is null ? null : s.Long };
            var tip = new List<string>();
            if (value is null) tip.Add(Wording.NotRecorded);
            else if (Metric == ChartMetric.Driver)
            {
                tip.Add(Lang.T($"Longest {LatencyWords.Ms(s.LongestUs!.Value)}, {LatencyWords.Mid(LatencyWords.Who(s.Driver, parts.GetValueOrDefault(s.Driver)))}"));
                tip.Add(s.Long == 0 ? Lang.T("No call over 1 ms") : s.Long == 1 ? Lang.T("Over 1 ms once") : Lang.T($"Over 1 ms {s.Long:N0} times"));
            }
            else if (Metric == ChartMetric.Wake)
            {
                tip.Add(Lang.T($"Longest {LatencyWords.Ms(s.WakeUs!.Value)}"));
                if (s.WakeMedianUs is int m) tip.Add(Lang.T($"Usually {LatencyWords.Ms(m)}"));
            }
            else tip.Add(s.Long == 0 ? Lang.T("No call over 1 ms") : s.Long == 1 ? Lang.T("Over 1 ms once") : Lang.T($"Over 1 ms {s.Long:N0} times"));
            // Dropped readings are the driver trace's: the wake-up check's figures are whole then.
            bool lost = s.Lost && Metric != ChartMetric.Wake;
            if (lost) tip.Add(Lang.T("Windows dropped some readings in this time, so a longer delay could be missing."));
            var metric = Metric switch { ChartMetric.Wake => LatencyMetric.Wake, ChartMetric.Over => LatencyMetric.Over, _ => LatencyMetric.Driver };
            var games = _page?.Games;
            Func<RichTip>? rich = value is null ? null : () => HourTip(s, hourly, metric, parts, games);
            slots.Add(new LatencyChartSlot(axis, title, value, lost, value is double v && Metric != ChartMetric.Over && v >= DriverRules.LongUs, tip, s.Start, s.End, rich));
        }
        Slots = slots;
        ChartCount = Metric != ChartMetric.Driver ? "" : LatencyWords.LongCount(slots.Count(s => s.Long), slots.Count(s => s.Value is not null), hourly);
    }

    /// <summary>Over the driver delay's chart: how many of its hours or days reached 1 ms.</summary>
    [ObservableProperty] private string _chartCount = "";

    /// <summary>
    /// An hour's hover (1.22.0, the approved mock-up): the hour, the game in front with its own icon, the chart's figure
    /// big, who it was (the driver's kind icon, its name and file on one row), its other figures, and the other drivers
    /// busy then with their longest. No click line: a click on an hour opens nothing.
    /// </summary>
    private static RichTip HourTip(LatencySlot s, bool hourly, LatencyMetric metric, IReadOnlyDictionary<string, DriverPart?> parts,
        IReadOnlyDictionary<long, (string Name, string? Path)>? games)
    {
        var f = LatencyHover.Of(s, hourly, metric, d => parts.GetValueOrDefault(d))!;
        var app = f.Game is long g && games?.GetValueOrDefault(g) is { Name.Length: > 0 } game
            ? RichApp.Of(game.Name, game.Path, RichApp.For(true, s.GameMinutes * 60.0)) : RichApp.None(Lang.T("No game played"));
        var facts = new List<RichFact>();
        if (f.By is { } by) facts.Add(new RichFact(Lang.T("By"), by.Who, Wide: true, Icon: KindIcon(by), Detail: by.Driver.Length > 0 ? by.Driver : null));
        facts.AddRange(f.Facts.Select(x => new RichFact(x.Label, x.Value)));
        var others = f.Others.Select(o => new RichItem(KindIcon(o), o.Who, o.Ms)).ToList();
        return new RichTip(f.Title)
        {
            App = app,
            Big = f.Big,
            BigWord = f.BigWord,
            Facts = facts,
            Notes = others.Count > 0 ? [new RichNote(f.OthersLabel, others)] : [],
            Mark = f.Lost ? Lang.T("Windows dropped some readings in this time, so a longer delay could be missing.") : null,
        };
    }

    /// <summary>
    /// A bar of Right now's driver strip (1.23.0, the hover rule: as useful as Reports' and Games' hovers): its 2 seconds,
    /// the longest call big, who made it (the driver's kind icon, its name and file), and how it sits in the 2 minutes shown
    /// (the longest there, and how many bars reached 1 ms). Figures in the text colour; the bar itself carries the amber.
    /// </summary>
    private static RichTip LiveDriverTip(string at, int us, string file, DriverPart? part, int longest, int longCount)
    {
        if (us == 0) return new RichTip(at) { Big = Lang.T("No driver call"), Sub = Lang.T("In these 2 seconds") };
        string who = LatencyWords.Who(file, part);
        var by = new LatencyHoverDriver(file, who, part, LatencyWords.Ms(us));
        var facts = new List<RichFact>
        {
            new(Lang.T("By"), who, Wide: true, Icon: KindIcon(by), Detail: file.Length > 0 ? file : null),
            new(Lang.T("Longest in these 2 minutes"), LatencyWords.Ms(longest)),
            new(Lang.T("1 ms or longer in these 2 minutes"), longCount == 0 ? Lang.T("None") : longCount == 1 ? Lang.T("Once") : Lang.T($"{longCount} times")),
        };
        return new RichTip(at)
        {
            Sub = Lang.T("In these 2 seconds"),
            Big = LatencyWords.Ms(us),
            BigWord = Lang.T("longest driver call"),
            Facts = facts,
        };
    }

    /// <summary>
    /// A second of Right now's app wake-up line (1.23.0): the longest wait big, against that second's usual and the
    /// highest in the 2 minutes shown, and how often RigSight checks right now.
    /// </summary>
    private static RichTip LiveWakeTip(string at, int us, int usual, int highest, int rate)
    {
        if (us == 0) return new RichTip(at) { Big = Lang.T("No check"), Sub = rate == 0 ? Lang.T("Paused while Battery Saver is on.") : null };
        return new RichTip(at)
        {
            Big = LatencyWords.Ms(us),
            BigWord = Lang.T("longest wake-up"),
            Facts =
            [
                new(Lang.T("Usually"), LatencyWords.Ms(usual)),
                new(Lang.T("Highest in these 2 minutes"), LatencyWords.Ms(highest)),
                new(Lang.T("Checks"), Lang.T($"{rate} a second"), Wide: true),
            ],
        };
    }

    /// <summary>A driver's icon in its kind's tint, for a hover.</summary>
    private static RichIcon KindIcon(LatencyHoverDriver d)
    {
        var (ink, back) = KindTint(d.Driver, d.Part);
        return new RichIcon(Glyph: LatencyWords.Icon(d.Driver, d.Part), Ink: Converters.ResourceBrushConverter.Of(ink), Back: Converters.ResourceBrushConverter.Of(back));
    }

    /// <summary>
    /// A driver's kind as a colour (1.22.0, the approved mock-up): graphics the GPU's cyan, network indigo, sound pink,
    /// storage the CPU's blue, each on its soft wash; the rest grey. The icon's colour and its square's, as palette keys.
    /// </summary>
    internal static (string Ink, string Back) KindTint(string file, DriverPart? part) =>
        part?.Kind == PartKind.Gpu ? ("GpuBrush", "GpuSoftBrush")
        : part?.Kind is PartKind.Ethernet or PartKind.WiFi ? ("IndigoBrush", "IndigoSoftBrush")
        : file.Length == 0 ? ("MutedBrush", "Surface2Brush")
        : DriverWords.AreaOf(file, part) switch
        {
            DriverArea.Graphics => ("GpuBrush", "GpuSoftBrush"),
            DriverArea.Network => ("IndigoBrush", "IndigoSoftBrush"),
            DriverArea.Sound => ("PinkBrush", "PinkSoftBrush"),
            DriverArea.Storage => ("CpuBrush", "CpuSoftBrush"),
            _ => ("MutedBrush", "Surface2Brush"),
        };

    private void FillDrivers(LatencyReport r)
    {
        IEnumerable<LatencyDriver> list = Sort switch
        {
            DriverSort.Longest => r.Drivers.OrderByDescending(d => d.LongestUs),
            DriverSort.Busy => r.Drivers.OrderByDescending(d => d.TotalUs),
            _ => r.Drivers.OrderByDescending(d => d.Long).ThenByDescending(d => d.LongestUs),
        };
        // The bars are of what the list is sorted by.
        double Sorted(LatencyDriver d) => Sort switch { DriverSort.Longest => d.LongestUs, DriverSort.Busy => d.TotalUs, _ => d.Long };
        double top = Math.Max(1, r.Drivers.Select(Sorted).DefaultIfEmpty(0).Max());
        DriverRows = [.. list.Select(d =>
        {
            var (ink, back) = KindTint(d.Driver, d.Part);
            string who = LatencyWords.Who(d.Driver, d.Part);
            string usual = d.UsualUs is int u ? LatencyWords.Ms(u) : Lang.T("Too soon to say");
            string busy = d.TotalUs < 1_000_000 ? Lang.T("under 1s") : Units.Duration(d.TotalUs / 1_000_000.0);
            string over = d.Long == 0 ? Lang.T("None") : d.Long.ToString("N0", CultureInfo.CurrentCulture);
            return new LatencyDriverRow(d.Driver, LatencyWords.Icon(d.Driver, d.Part), who, LatencyWords.File(d.Driver, d.Part), LatencyWords.Ms(d.LongestUs), over, d.Long > 0, busy, usual,
                Lang.T($"{d.Calls:N0} calls in these days, {busy} on the CPU in all."), ink, back, Sorted(d) == 0 ? 0 : Math.Clamp(Sorted(d) / top, 0.01, 1));
        })];
        DriversNote = r.Drivers.Count == 1 ? Lang.T("1 driver kept a CPU core busy in these days. Click it for its details.")
            : Lang.T($"{r.Drivers.Count} drivers kept a CPU core busy in these days. Click one for its details.");
    }

    private async Task FillMarksAsync(LatencyPage page)
    {
        var r = page.Report;
        // In games: only the plays (the marks are of the time outside games, the user check G09).
        bool inGames = r.Filter == LatencyFilter.InGames;
        Plays = [.. page.Plays.Select(p => new LatencyPlayRow(p, Lang.T($"{p.Name}, {p.Start:ddd d MMM}, {TimeText.Time(p.Start)}")))];
        var updates = new List<LatencyMarkRow>();
        try
        {
            _results = await _reports.ChangeResultsAsync();
            foreach (var res in _results.Values.Where(x => !inGames && x.DriverDelays && x.Day >= r.From.Date && x.Day < r.To).OrderByDescending(x => x.Day))
                updates.Add(new LatencyMarkRow("", res.Said, res.Context, TimeText.At(res.Day, "ddd d"), null, res.Day));
        }
        catch (Exception ex) { Log.Error("latency", ex); }
        if (page != _page) return;
        Updates = updates;
        var moments = inGames ? [] : DriverDelays.Moments(page.Marks, page.Starts).OrderByDescending(m => m.From).ToList();
        Moments = [.. new[] { false, true }.Select(near => (near, Rows: moments.Where(m => m.NearStart == near).Select(MomentRow).ToList())).Where(g => g.Rows.Count > 0)
            .Select(g => new LatencyMomentGroup($"{(g.near ? Lang.T("WITHIN 10 MINUTES OF A START") : Lang.T("LATER IN THE SESSION"))} · {g.Rows.Count}", g.Rows))];
        if (Moments.Count == 0 && updates.Count == 0)
        {
            MarksEmptyTitle = r.TooSoon ? Lang.T("Nothing to compare with yet") : Lang.T("Nothing stood out");
            MarksEmptyText = inGames ? r.TooSoon
                    ? Lang.T($"A play is listed here when a driver was using the CPU much longer than its own usual at its stutters. That needs {DriverRules.UsualDays} days of history.")
                    : Lang.T("No driver stood out at the stutters of a play in these days.")
                : r.TooSoon
                ? Lang.T($"A driver is marked here when it keeps a CPU core busy much longer than its own usual. That needs {DriverRules.UsualDays} days of history.")
                : Lang.T("No driver kept a CPU core busy much longer than its own usual outside games, and no update changed driver delays.");
        }
    }

    /// <summary>
    /// A moment as one line: the driver with its longest delay and how many others were in the same minutes, its figure
    /// against its usual, and how soon after a start it was. The hover has every driver in it.
    /// </summary>
    private static LatencyMarkRow MomentRow(DelayMoment m)
    {
        var top = m.Longest;
        var (ink, back) = KindTint(top.Driver, top.Part);
        int others = m.Drivers.Count - 1;
        string figure = Lang.T($"{LatencyWords.Ms(top.LongestUs)}, usually {LatencyWords.Ms(top.UsualUs)}");
        string? start = !m.NearStart ? null : m.AfterStart switch
        {
            0 => Lang.T("as the PC started"),
            1 => Lang.T("1 minute after the start"),
            int n => Lang.T($"{n} minutes after the start"),
            _ => null,
        };
        string when = TimeText.At(TimeUtil.FromUnix(m.From), "ddd d, h:mm tt");
        return new LatencyMarkRow(LatencyWords.Icon(top.Driver, top.Part), top.Who, start is null ? figure : $"{figure} · {start}", when, top, null, ink, back)
        {
            Others = others == 0 ? "" : " " + (others == 1 ? Lang.T("and 1 other") : Lang.T($"and {others} others")),
            Tip = new RichTip(when)
            {
                Big = others == 0 ? LatencyWords.Ms(top.LongestUs) : Lang.T($"{m.Drivers.Count} drivers"),
                BigWord = others == 0 ? "" : Lang.T("in the same minutes"),
                Rows = others == 0 ? [] : [.. m.Drivers.Take(6).Select(d => new RichRow(Converters.ResourceBrushConverter.Of(KindTint(d.Driver, d.Part).Ink), d.Who, LatencyWords.Ms(d.LongestUs),
                    Lang.T($"usually {LatencyWords.Ms(d.UsualUs)}")))],
                Facts = others > 0 ? [] : [new(Lang.T("By"), top.Who, Wide: true, Icon: KindIcon(new(top.Driver, top.Who, top.Part, "")), Detail: top.Driver), new(Lang.T("Usually"), LatencyWords.Ms(top.UsualUs))],
                Aside = m.Drivers.Count > 6 ? Lang.T($"And {m.Drivers.Count - 6} more") : null,
            },
        };
    }

    // ── An opened driver (from the list, a Timeline line, the taskbar or a play) ──

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsOpen), nameof(IsListShown))] private LatencyDriverView? _opened;

    // ── Around an opened Windows driver (issue #20): what's installed around it, and what close-ups saw inside it ──

    /// <summary>What's installed around the opened driver, a list each; empty for a driver that isn't one of Windows' shared ones.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasAround))] private IReadOnlyList<AroundGroupView> _around = [];
    public bool HasAround => Around.Count > 0;
    /// <summary>The opened driver is one of Windows' shared ones: the close-ups part shows (its lines, or the way to record one).</summary>
    [ObservableProperty] private bool _isShared;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSeenInside))] private IReadOnlyList<AroundRow> _seenInside = [];
    public bool HasSeenInside => SeenInside.Count > 0;
    [ObservableProperty] private string _seenInsideNote = "";
    /// <summary>Opens the Close-ups page (set by the shell).</summary>
    public Action? OpenCloseUps { get; set; }

    [RelayCommand]
    private void RecordCloseUp() => OpenCloseUps?.Invoke();

    partial void OnOpenedChanged(LatencyDriverView? value)
    {
        Around = [];
        SeenInside = [];
        SeenInsideNote = "";
        IsShared = value is not null && DriverParts.IsShared(value.Driver);
        if (value is null || !IsShared) return;
        string file = value.Driver;
        _ = Task.Run(() =>
        {
            var groups = Core.Drivers.AroundDriver.For(file);
            var seen = Core.CloseUps.SeenInside.Of(file, Core.CloseUps.CloseUpStore.All());
            return (groups, seen);
        }).ContinueWith(t =>
        {
            if (t.IsFaulted || Opened?.Driver != file) return;
            var (groups, seen) = t.Result;
            Around = [.. groups.Select(AroundGroupView.Of)];
            if (seen is null)
            {
                SeenInsideNote = Lang.T("No close-up has recorded this driver's delays yet. One shows whose code runs inside them.");
                return;
            }
            SeenInside = [.. seen.Inside.Take(6).Select(i => new AroundRow(
                Lang.T($"{i.File} was running in {i.Delays} of {seen.Delays} delays"), i.Maker ?? "", LatencyWords.Icon(i.File, null), false))];
            var lastAt = DateTimeOffset.FromUnixTimeMilliseconds(seen.LastMs).LocalDateTime;
            string last = $"{Core.Reports.HomeCards.DayWord(lastAt.Date, DateTime.Today)} {TimeText.Time(lastAt)}";
            SeenInsideNote = seen.Inside.Count == 0
                ? (seen.CloseUps == 1 ? Lang.T($"Only Windows' own code was seen in its {seen.Delays} delays, in 1 close-up, {last}.")
                    : Lang.T($"Only Windows' own code was seen in its {seen.Delays} delays, in {seen.CloseUps} close-ups, the last one {last}."))
                : seen.CloseUps == 1 ? Lang.T($"From 1 close-up, {last}. Seen running isn't proof it caused them.")
                : Lang.T($"From {seen.CloseUps} close-ups since {DateTimeOffset.FromUnixTimeMilliseconds(seen.FirstMs).LocalDateTime:d MMMM}, the last one {last}. Seen running isn't proof it caused them.");
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }
    public bool IsOpen => Opened is not null;
    public bool IsListShown => Opened is null;
    /// <summary>Raised when a driver opens, to scroll its view to the top.</summary>
    public event Action? DriverOpened;
    private int _openAsk;
    // Opens on their way (a row, a Timeline line, the taskbar): a refresh doesn't re-open the old one over them.
    private int _opening;

    [RelayCommand]
    private Task OpenDriver(LatencyDriverRow row) => OpenDriverAsync(row.Driver, keepFrom: false);

    [RelayCommand]
    private async Task OpenMark(LatencyMarkRow row)
    {
        if (row.Mark is { } mark) await ShowMarkAsync(mark, fromTimeline: false);
        else if (row.ResultDay is DateTime day) OpenChange?.Invoke(day);
    }

    private async Task OpenDriverAsync(string driver, bool keepFrom)
    {
        int ask = ++_openAsk;
        var (from, to) = Period;
        _opening++;
        LatencyDriverData? data;
        try { data = await _reports.LatencyDriverAsync(driver, from, to); }
        finally { _opening--; }
        if (ask != _openAsk || data is null) return;
        var row = _page?.Report.Drivers.FirstOrDefault(d => d.Driver.Equals(driver, StringComparison.OrdinalIgnoreCase));
        Opened = new LatencyDriverView(driver, row?.Part, row, data, from, to, null, keepFrom && Opened?.FromTimeline == true);
        DriverOpened?.Invoke();
    }

    /// <summary>A Timeline driver line opened here (issue #15 follow-up): the mark's own story, then the driver over that day. Back goes to Timeline.</summary>
    public async Task ShowMarkAsync(DelayStretch mark, bool fromTimeline)
    {
        int ask = ++_openAsk;
        var day = TimeUtil.FromUnix(mark.LongestAt).Date;
        _opening++;
        DelayCase? found;
        LatencyDriverData? data;
        try
        {
            found = await _reports.DelayCaseAsync(mark);
            data = await _reports.LatencyDriverAsync(mark.Driver, day, day.AddDays(1));
        }
        finally { _opening--; }
        if (ask != _openAsk || found is null || data is null) return;
        Opened = new LatencyDriverView(mark.Driver, mark.Part, null, data, day, day.AddDays(1), new DelayView(found), fromTimeline);
        DriverOpened?.Invoke();
    }

    /// <summary>A driver opened from elsewhere (the taskbar's Driver delay, a game play), over the page's period, or a play's hours.</summary>
    public async Task ShowDriverAsync(string driver, DateTime? from = null, DateTime? to = null, LatencyFilter? filter = null)
    {
        if (from is DateTime f && to is DateTime t && t > f)
        {
            (CustomFrom, CustomTo) = (f, t);
            Unit = ReportRange.Custom;
        }
        if (filter is { } fl) Filter = fl;
        await RefreshAsync();
        if (driver.Length > 0) await OpenDriverAsync(driver, keepFrom: false);
    }

    [RelayCommand]
    private void CloseDriver()
    {
        _openAsk++;
        bool back = Opened?.FromTimeline == true;
        Opened = null;
        if (back) GoTo?.Invoke("timeline");
    }

    // ── Export ──

    /// <summary>The page's figures as facts (the Export box's summary).</summary>
    internal List<FactRow> SummaryFacts() => FactsOf(_page);

    /// <summary>The summary for a period other than the one on screen (the Export box), read without a page.</summary>
    internal static async Task<List<FactRow>> SummaryAsync(ReportService reports, ReportRange unit, DateTime anchor, LatencyFilter filter)
    {
        var (from, to) = PeriodPicker.Bounds(unit, anchor, default, default);
        return FactsOf(to > from ? await reports.LatencyAsync(from, to, filter) : null);
    }

    private static List<FactRow> FactsOf(LatencyPage? page)
    {
        if (page?.Report is not { HasDrivers: true } r) return [new(Lang.T("Longest driver delay"), Wording.NotRecorded, "")];
        var facts = new List<FactRow>();
        if (r.Longest is { } l)
        {
            var part = r.Drivers.FirstOrDefault(d => d.Driver.Equals(l.Driver, StringComparison.OrdinalIgnoreCase))?.Part;
            string when = l.Minute == 0 ? "" : TimeText.At(TimeUtil.FromUnix(l.Minute), "ddd d MMM, h:mm tt");
            facts.Add(new(Lang.T("Longest driver delay"), LatencyWords.Ms(l.Us), when.Length == 0 ? LatencyWords.Who(l.Driver, part) : $"{LatencyWords.Who(l.Driver, part)}, {when}"));
        }
        facts.Add(new(Lang.T("Over 1 ms"), r.Long.ToString("N0", CultureInfo.CurrentCulture), ""));
        if (r.Wake is { } w) facts.Add(new(Lang.T("App wake-up delay"), LatencyWords.Ms(w.HighestUs), Lang.T($"Usually {LatencyWords.Ms(w.MedianUs)}")));
        foreach (var d in r.Drivers.Take(20))
            facts.Add(new(LatencyWords.Who(d.Driver, d.Part), LatencyWords.Ms(d.LongestUs), d.Long == 0 ? LatencyWords.File(d.Driver, d.Part)
                : d.Long == 1 ? Lang.T($"{LatencyWords.File(d.Driver, d.Part)}, over 1 ms once") : Lang.T($"{LatencyWords.File(d.Driver, d.Part)}, over 1 ms {d.Long:N0} times")));
        return facts;
    }
}
