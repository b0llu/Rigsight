using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;
using Rigsight.Core.Apps;
using Rigsight.Core.Data;
using Rigsight.Core.Reports;
using Rigsight.Core.Settings;
using Rigsight.Models;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>
/// An app in the list, with the value used for its bar under the current sort, and what the figure is under it ("peak",
/// "in front"). The same app at the same place keeps its row when the minute brings new figures, so they glide (1.24.0).
/// </summary>
public sealed partial class AppListRow(AppStat stat, double bar, string metric, string note = "") : ObservableObject
{
    [ObservableProperty] private AppStat _stat = stat;
    [ObservableProperty] private double _bar = bar;
    [ObservableProperty] private string _metric = metric;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasNote))] private string _note = note;
    public bool HasNote => Note.Length > 0;

    /// <summary>The same app's new figures.</summary>
    internal void Take(AppListRow fresh)
    {
        Stat = fresh.Stat;
        Bar = fresh.Bar;
        Metric = fresh.Metric;
        Note = fresh.Note;
    }
}

/// <summary>A row of Recent sessions; lit while the pointer is on an hour of the graph it ran in.</summary>
public sealed partial class SessionLine(SessionInfo info) : ObservableObject
{
    public SessionInfo Info { get; } = info;
    [ObservableProperty] private bool _isLit;
}

/// <summary>A choice in the category list above the apps: every app (<see cref="Category"/> null) or one category.</summary>
public sealed record CategoryFilter(AppCategory? Category, string Label)
{
    public override string ToString() => Label; // its name for screen readers (and UI automation)
}

public sealed partial class AppsViewModel(ReportService reports, SettingsModel settings) : ObservableObject
{
    private List<AppStat> _all = [];
    private Report? _report;

    /// <summary>Each app's internet use over the period shown, as the Network page reads it for the same period.</summary>
    private AppInternet _net = AppInternet.None;

    /// <summary>
    /// Apps in the list only for their internet use (a command-line tool, a VPN: no window, so no time): listed under
    /// "Most internet use" alone, so the list holds every app the Network page does.
    /// </summary>
    private readonly HashSet<long> _netOnly = [];
    private string? _pendingSelection;

    public ObservableCollection<AppListRow> Apps { get; } = [];
    public IReadOnlyList<AppCategory> Categories { get; } = Enum.GetValues<AppCategory>();

    private static readonly CategoryFilter AllApps = new(null, Lang.T("All categories"));

    /// <summary>"All categories", then each category that has an app in the period (Other last).</summary>
    public ObservableCollection<CategoryFilter> Filters { get; } = [AllApps];

    [ObservableProperty] private CategoryFilter? _filter = AllApps;

    private bool _rebuildingFilters;

    partial void OnFilterChanged(CategoryFilter? value)
    {
        if (_rebuildingFilters) return;
        if (value is null) { Filter = AllApps; return; }
        ApplyView();
    }

    private AppCategory CategoryOf(AppStat a) => settings.Current.AppCategories.GetValueOrDefault(a.Exe, a.Category);

    /// <summary>
    /// The period shown (see <see cref="Controls.PeriodPicker"/>): today unless picked otherwise, like Home. A week by
    /// default put last week's highs beside Home's today's ones, and they looked like they disagreed.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDay), nameof(RangeNote), nameof(IncludesToday))]
    private ReportRange _unit = ReportRange.Day;

    /// <summary>Any day in the period shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeNote), nameof(IncludesToday))]
    private DateTime _anchor = DateTime.Today;

    /// <summary>The first day with history: the picker steps no further back.</summary>
    [ObservableProperty]
    private DateTime? _firstDay;

    /// <summary>A custom range's start and end (whole hours), when <see cref="Unit"/> is Custom.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDay), nameof(RangeNote), nameof(IncludesToday), nameof(ChartTitle))]
    private DateTime _customFrom;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDay), nameof(RangeNote), nameof(IncludesToday), nameof(ChartTitle))]
    private DateTime _customTo;

    private (DateTime From, DateTime To) Period => Controls.PeriodPicker.Bounds(Unit, Anchor, CustomFrom, CustomTo);

    public bool IsDay => ReportBuilder.IsDayLike(Unit, Period.From, Period.To);

    /// <summary>The period shown includes today, so it can still change.</summary>
    public bool IncludesToday => Period.To > DateTime.Today;

    /// <summary>Which dates the list covers ("23 Oct – 29 Oct 2026"; for a custom range, how long it is).</summary>
    public string RangeNote => Controls.PeriodPicker.Span(Unit, Anchor, CustomFrom, CustomTo);
    [ObservableProperty] private string _sort = "Active";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private double _maxValue = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(ShowEmpty), nameof(EmptyText), nameof(SelectedAlias), nameof(SelectedCategory), nameof(SelectedExcluded), nameof(Summary), nameof(SelectedIsGame), nameof(RenameTip))]
    [NotifyPropertyChangedFor(nameof(InternetMain), nameof(InternetWord), nameof(InternetDown), nameof(InternetUp), nameof(InternetBackground))]
    private AppStat? _selected;

    /// <summary>The selected app's internet use over the period, or null when it moved nothing (or none was recorded).</summary>
    private NetAppUse? SelectedNet => Selected is { } a ? _net.Use.GetValueOrDefault(a.Id) : null;

    /// <summary>The Internet group's main figure: "3.5 GB" (then "used"), "None", or "Not recorded" when the period has no internet use on record.</summary>
    public string InternetMain => SelectedNet is { } u ? Core.Units.Data(u.Total) : _net.Recorded ? Lang.T("None") : Lang.T("Not recorded");

    /// <summary>The muted word after the main figure: "used" after an amount, nothing after "None".</summary>
    public string InternetWord => SelectedNet is null ? "" : Lang.T("used");

    /// <summary>The name box's tooltip: what clicking does, then where the app's program is.</summary>
    public string? RenameTip => Selected is null ? null
        : Selected.Path is { } path ? Lang.T($"Click to rename this app everywhere.\n{path}") : Lang.T("Click to rename this app everywhere.");

    // The rows say nothing rather than a misleading 0 B when there is no amount to split.
    public string InternetDown => SelectedNet is { } u ? Core.Units.Data(u.Down) : "—";
    public string InternetUp => SelectedNet is { } u ? Core.Units.Data(u.Up) : "—";

    /// <summary>The share of it moved while another app was in front or nobody was there, worked out as the Network page does.</summary>
    public string InternetBackground => SelectedNet is { Total: > 0 } u ? $"{Math.Round(100.0 * u.Background / u.Total):0}%" : "—";

    [ObservableProperty] private AppListRow? _selectedRow;

    partial void OnSelectedRowChanged(AppListRow? value)
    {
        // Another app than the one shown, not by the page itself: picked (the same app found again in a rebuilt list isn't a pick).
        if (_autoPicking) PickedByUser = false;
        else if (value is not null && !string.Equals(value.Stat.Exe, Selected?.Exe, StringComparison.OrdinalIgnoreCase)) PickedByUser = true;
        if (value is not null) Selected = value.Stat;
    }

    // Set while the page picks the top app by itself (nobody picked one).
    private bool _autoPicking;

    /// <summary>The app shown was picked (a click, or a link from another page), not the top one the page shows first:
    /// the Export box then starts on that app alone.</summary>
    internal bool PickedByUser { get; private set; }

    /// <summary>The selected app's active time across the period: per hour, per day or per month (see ChartTitle).</summary>
    [ObservableProperty] private List<DayBucket>? _selectedChart;

    public string ChartTitle => IsDay ? Lang.T("Active time per hour")
        : ReportBuilder.IsLong(Unit, Period.From, Period.To) ? Lang.T("Active time per month") : Lang.T("Active time per day");

    /// <summary>"Games · 1h 59m in the last 7 days": what the app is, and how much it was used in the period.</summary>
    public string Summary
    {
        get
        {
            if (Selected is null) return "";
            string category = Converters.CategoryLabelConverter.Label(SelectedCategory);
            string time = Core.Units.Duration(Selected.ActiveSec);
            // Told apart by the period, not its words (they're in the person's language).
            if (Unit == ReportRange.Custom)
            {
                string range = Controls.PeriodPicker.Text(Unit, Anchor, CustomFrom, CustomTo);
                return Lang.T($"{category} · {time} in {range}");
            }
            // "today", "on Fri, 9 Oct", "in the last 7 days", "in the 7 days to 29 Oct", as the page says it elsewhere.
            string when = Controls.PeriodPicker.Words(Unit, Anchor);
            return Lang.T($"{category} · {time} {when}");
        }
    }

    /// <summary>Shows the app's .exe in File Explorer (from the "⋯" menu).</summary>
    [RelayCommand]
    private void OpenFileLocation()
    {
        if (Selected?.Path is not { } path || !File.Exists(path)) return;
        try { Process.Start("explorer.exe", $"/select,\"{path}\"")?.Dispose(); }
        catch (Exception ex) { Core.Log.Error("apps", ex); }
    }

    public bool HasSelection => Selected is not null;

    /// <summary>The first period has been read: until then the page says it's loading, not that nothing was recorded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    private bool _ready;

    public bool ShowEmpty => Ready && !HasSelection;

    /// <summary>What the page says when the period has nothing ("No apps used today yet…").</summary>
    public string EmptyText
    {
        get
        {
            string period = Controls.PeriodPicker.Words(Unit, Anchor);
            // A period that's over gets no "yet" or "come back": nothing more will be added to it.
            bool over = Unit != ReportRange.Custom && ReportBuilder.Bounds(Unit, Anchor).To <= DateTime.Now;
            return over ? Lang.T($"No apps used {period}.") : Lang.T($"No apps used {period} yet. Use your PC for a bit and come back.");
        }
    }

    /// <summary>
    /// The sound cutting out in the selected app over the period (approved mock-up board 6, 2026-11-22): a line under its
    /// boxes only when it was clearly more than on its usual days (see <see cref="Core.Sound.AppSound"/>); null otherwise.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSound), nameof(HasSoundCause))]
    private Core.Sound.AppSoundLine? _sound;

    public bool HasSound => Sound is not null;
    public bool HasSoundCause => Sound?.Cause is { Length: > 0 };

    /// <summary>
    /// The period in the line's words: "today", "yesterday", "on Fri, 20 Nov" for a day, as the card's own summary says
    /// it; "in this period" for a week, a month, a year or a custom range.
    /// </summary>
    internal string SoundPeriod => Unit == ReportRange.Day ? Controls.PeriodPicker.Words(Unit, Anchor) : Lang.T("in this period");

    private async Task LoadSoundAsync(AppStat app)
    {
        DateTime from = _from, to = _to;
        string name = SelectedAlias, period = SoundPeriod;
        var line = await reports.QueryAsync((db, _) => Core.Sound.AppSound.Of(db, app.Id, name, from, to, period));
        if (Selected == app) Sound = line;
    }

    /// <summary>The selected app's latest sessions in the range (read on their own: a range can hold thousands).</summary>
    [ObservableProperty] private List<SessionInfo> _selectedSessions = [];

    /// <summary>The sessions as the page lists them, newest first, in a box that scrolls.</summary>
    [ObservableProperty] private List<SessionLine> _sessionLines = [];
    partial void OnSelectedSessionsChanged(List<SessionInfo> value) => SessionLines = [.. value.Select(s => new SessionLine(s))];

    /// <summary>How many sessions are read: every one of a day, the latest of a longer period.</summary>
    internal const int DaySessions = 400, LatestSessions = 60;

    // ── Hours and sessions, each lighting the other (1.24.0) ──

    /// <summary>The graph's columns the session pointed at ran in; null with none.</summary>
    [ObservableProperty] private IReadOnlySet<int>? _litColumns;

    /// <summary>A column of the graph: from its start to the next one's.</summary>
    internal static (DateTime From, DateTime To)? ColumnOf(IReadOnlyList<DayBucket>? days, int i) =>
        days is not { Count: > 1 } || i < 0 || i >= days.Count ? null : (days[i].Day, i + 1 < days.Count ? days[i + 1].Day : days[i].Day + (days[1].Day - days[0].Day));

    private static bool Ran(SessionInfo s, (DateTime From, DateTime To) column) => s.Start < column.To && s.End > column.From;

    /// <summary>The pointer is on a column of the graph (-1: none): the sessions that ran in it light up.</summary>
    public void LightSessions(int column)
    {
        var span = ColumnOf(SelectedChart, column);
        foreach (var line in SessionLines) line.IsLit = span is { } c && Ran(line.Info, c);
    }

    /// <summary>The pointer is on a session (null: none): its columns of the graph light up, the rest step back.</summary>
    public void LightColumns(SessionLine? line)
    {
        foreach (var l in SessionLines) l.IsLit = ReferenceEquals(l, line);
        if (line is null || SelectedChart is not { } days) { LitColumns = null; return; }
        LitColumns = Enumerable.Range(0, days.Count).Where(i => ColumnOf(days, i) is { } c && Ran(line.Info, c)).ToHashSet();
    }

    /// <summary>A column's hover: how long the app was in front, how warm it got, and the sessions in it.</summary>
    public Func<int, Controls.RichTip?> ColumnTip => i =>
    {
        if (Selected is not { } app || SelectedChart is not { } days || ColumnOf(days, i) is not { } column) return null;
        var d = days[i];
        bool hourly = IsDay, monthly = (column.To - column.From).TotalDays > 20;
        var inIt = SelectedSessions.Where(s => Ran(s, column)).OrderBy(s => s.Start).ToList();
        var facts = new List<Controls.RichFact>();
        if ((d.CpuTempMax ?? inIt.Max(s => s.CpuTempMax)) is double c) facts.Add(new(Lang.T("CPU peak"), Core.Units.TempShort(c)));
        if ((d.GpuTempMax ?? inIt.Max(s => s.GpuTempMax)) is double g) facts.Add(new(Lang.T("GPU peak"), Core.Units.TempShort(g)));
        var notes = new List<Controls.RichNote>();
        if (hourly && inIt.Count > 0)
        {
            var icon = IconCache.Get(app.Path) is { } img ? new Controls.RichIcon(Image: img) : new Controls.RichIcon(Letter: app.Name.Length > 0 ? app.Name[..1].ToUpperInvariant() : "?");
            // Its part of the hour where it ran past it.
            double Part(SessionInfo s) => s.Start >= column.From && s.End <= column.To ? s.ActiveSec
                : Math.Min(s.ActiveSec, ((s.End < column.To ? s.End : column.To) - (s.Start > column.From ? s.Start : column.From)).TotalSeconds);
            var items = inIt.Take(5).Select(s => new Controls.RichItem(icon, $"{TimeText.At(s.Start, "h:mm tt")} – {TimeText.At(s.End, "h:mm tt")}", Core.Units.Duration(Part(s)))).ToList();
            if (inIt.Count > 5) items.Add(new Controls.RichItem(null, Lang.T($"and {inIt.Count - 5} more")));
            notes.Add(new Controls.RichNote(Lang.T("Sessions in this hour"), items));
        }
        var used = days.Where(x => x.ActiveSec >= 60).ToList();
        string? foot = used.Count < 2 ? null : hourly ? Lang.T($"Its average hour with use {Core.Units.Duration(used.Average(x => x.ActiveSec))}")
            : monthly ? null : Lang.T($"Its average day with use {Core.Units.Duration(used.Average(x => x.ActiveSec))}");
        return new Controls.RichTip(hourly ? Lang.T($"{TimeText.At(column.From, "h tt")} to {TimeText.At(column.To, "h tt")}") : column.From.ToString(monthly ? "MMMM yyyy" : "dddd d MMMM"))
        {
            Sub = hourly ? $"{app.Name} · {column.From:dddd d MMMM}" : app.Name,
            Big = d.ActiveSec >= 60 ? Core.Units.Duration(d.ActiveSec) : "0m",
            BigWord = d.Day > DateTime.Now ? Lang.T("still to come") : Lang.T("in front"),
            Facts = facts,
            Notes = notes,
            Aside = foot,
        };
    };

    /// <summary>The minute's new figures with the page on screen: the graph's bars glide to them.</summary>
    [ObservableProperty] private bool _liveRefresh;

    private DateTime _from, _to;

    private async Task LoadSessionsAsync(AppStat app)
    {
        var list = await reports.RecentSessionsAsync(app, _from, _to, IsDay ? DaySessions : LatestSessions) ?? [];
        // The same sessions read again keep their rows (and the box its place).
        if (Selected == app) SelectedSessions = Kept.Or(SelectedSessions, list, Kept.Values);
    }

    public string SelectedAlias
    {
        get => Selected is null ? "" : settings.Current.AppNames.GetValueOrDefault(Selected.Exe, Selected.Name);
        set
        {
            if (Selected is null) return;
            var exe = Selected.Exe;
            var trimmed = value?.Trim();
            settings.Update(s =>
            {
                if (string.IsNullOrEmpty(trimmed)) s.AppNames.Remove(exe);
                else s.AppNames[exe] = trimmed;
            });
            _ = LoadAsync(); // the list's own row takes the new name now (a past period isn't re-read by the minute refresh)
        }
    }

    /// <summary>A game: its plays, frames and problems are one click away on the Games page.</summary>
    public bool SelectedIsGame => Selected is not null && SelectedCategory == AppCategory.Game;

    /// <summary>Opens a game on the Games page, by its program (set by the window).</summary>
    public Action<string>? OpenGame { get; set; }

    [RelayCommand]
    private void OpenGameHistory()
    {
        if (Selected is { } app) OpenGame?.Invoke(app.Exe);
    }

    public AppCategory SelectedCategory
    {
        get => Selected is null ? AppCategory.Other : settings.Current.AppCategories.GetValueOrDefault(Selected.Exe, Selected.Category);
        set
        {
            if (Selected is null) return;
            var exe = Selected.Exe;
            settings.Update(s => s.AppCategories[exe] = value);
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(SelectedIsGame));
            ApplyView(); // the app may leave the category shown, or bring a new one to the list
        }
    }

    public bool SelectedExcluded
    {
        get => Selected is not null && settings.Current.Tracking.ExcludedApps.Contains(Selected.Exe, StringComparer.OrdinalIgnoreCase);
        set
        {
            if (Selected is null) return;
            var exe = Selected.Exe;
            settings.Update(s =>
            {
                s.Tracking.ExcludedApps.RemoveAll(e => e.Equals(exe, StringComparison.OrdinalIgnoreCase));
                if (value) s.Tracking.ExcludedApps.Add(exe);
            });
            OnPropertyChanged();
        }
    }

    partial void OnUnitChanged(ReportRange value)
    {
        OnPropertyChanged(nameof(ChartTitle));
        _ = LoadAsync();
    }
    partial void OnAnchorChanged(DateTime value)
    {
        if (Unit != ReportRange.Custom) _ = LoadAsync();
    }

    /// <summary>Midnight passed with the window open (see <see cref="Controls.PeriodPicker.AfterMidnight"/>).</summary>
    public void NewDay(DateTime was)
    {
        var anchor = Controls.PeriodPicker.AfterMidnight(Unit, Anchor, was, DateTime.Today);
        if (anchor != Anchor) { Anchor = anchor; return; }
        OnPropertyChanged(nameof(RangeNote));
        OnPropertyChanged(nameof(IncludesToday));
        OnPropertyChanged(nameof(Summary));
    }

    partial void OnCustomFromChanged(DateTime value) => CustomChanged();
    partial void OnCustomToChanged(DateTime value) => CustomChanged();

    // Both ends usually change together: one load for the pair.
    private bool _customPending;

    private void CustomChanged()
    {
        if (Unit != ReportRange.Custom || _customPending) return;
        _customPending = true;
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(() =>
        {
            _customPending = false;
            _ = LoadAsync();
        });
    }
    partial void OnSortChanged(string value) => ApplyView();
    partial void OnSearchChanged(string value) => ApplyView();

    partial void OnSelectedChanged(AppStat? oldValue, AppStat? newValue)
    {
        // The same app re-read by the minute refresh keeps its chart until the new one is ready (no flicker).
        if (oldValue?.Id != newValue?.Id) { SelectedChart = null; SelectedSessions = []; LitColumns = null; Sound = null; }
        if (newValue is not null) { _ = LoadChartAsync(newValue); _ = LoadSessionsAsync(newValue); _ = LoadSoundAsync(newValue); }
    }

    private async Task LoadChartAsync(AppStat app)
    {
        var chart = await reports.AppChartAsync(app.Id, SelectedCategory, Unit, _from, _to);
        if (Selected == app) SelectedChart = chart;
    }

    /// <summary>
    /// From a session summary notification: the app, on today (the session just ended), whatever range the
    /// page was left on.
    /// </summary>
    public void ShowToday(string exe)
    {
        _pendingSelection = exe;
        Anchor = DateTime.Today;
        Unit = ReportRange.Day;
        SelectExe(exe);
    }

    /// <summary>An app picked on another page (the Network page's list), for that page's period.</summary>
    public void ShowFor(string exe, ReportRange unit, DateTime anchor)
    {
        _pendingSelection = exe;
        Anchor = anchor;
        Unit = unit;
        SelectExe(exe);
    }

    public void SelectExe(string exe)
    {
        _pendingSelection = exe;
        var match = Apps.FirstOrDefault(a => a.Stat.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            SelectedRow = match;
            _pendingSelection = null;
        }
    }

    private int _loadId;

    /// <summary>The period is being read (the picker says so when it takes a moment).</summary>
    [ObservableProperty] private bool _isLoading;

    /// <param name="live">The window's own minute refresh, with the page on screen.</param>
    public async Task LoadAsync(bool live = false)
    {
        int id = ++_loadId;
        IsLoading = true;
        var (from, to) = Period;
        var first = await reports.FirstDayAsync();
        var netTask = reports.QueryAsync((db, s) => AppInternet.Of(db, from, to, db.LoadApps().ToDictionary(a => a.Id), s));
        var report = await reports.BuildRangeAsync(from, to);
        var net = await netTask ?? AppInternet.None;
        if (id != _loadId) return; // a newer range or day was picked meanwhile
        IsLoading = false;
        LiveRefresh = live && (_from, _to) == (from, to);
        FirstDay = first;
        _report = report;
        (_from, _to) = (from, to);
        _all = _report?.Apps.Where(a => a.OpenSec >= 30 || a.MemMax >= 150).ToList() ?? [];
        _net = net;
        _netOnly.Clear();
        var listed = _all.Select(a => a.Id).ToHashSet();
        var own = _report?.Apps.ToDictionary(a => a.Id) ?? [];
        foreach (var a in net.Apps.Where(a => !listed.Contains(a.Id)))
        {
            // An app with a little time of its own keeps its own entry, so its time and temperatures come with it.
            _all.Add(own.GetValueOrDefault(a.Id) ?? a);
            _netOnly.Add(a.Id);
        }
        var keep = _pendingSelection ?? Selected?.Exe;
        ApplyView();
        if (keep is not null) SelectExe(keep);
        // The app picked before isn't in this period: the top one instead (or none), never the old period's figures.
        if (Selected is not null && !Apps.Any(r => r.Stat.Id == Selected.Id))
        {
            _pendingSelection = null;
            SelectedRow = null;
            Selected = null;
        }
        if (Selected is null && Apps.Count > 0)
        {
            _autoPicking = true;
            SelectedRow = Apps[0];
            _autoPicking = false;
        }
        Ready = true;
        OnPropertyChanged(nameof(Summary));
        foreach (var name in (string[])[nameof(InternetMain), nameof(InternetWord), nameof(InternetDown), nameof(InternetUp), nameof(InternetBackground)])
            OnPropertyChanged(name);
        if (Selected is not null) await Task.WhenAll(LoadSessionsAsync(Selected), LoadChartAsync(Selected), LoadSoundAsync(Selected));
    }

    private double Key(AppStat a) => Sort switch
    {
        "GpuTemp" => a.GpuTempMax ?? -1,
        "CpuTemp" => a.CpuTempMax ?? -1,
        "Memory" => a.MemMax ?? -1,
        "Background" => a.BackgroundSec + a.MinimizedSec,
        "Cpu" => a.CpuAvg ?? -1,
        // Download plus upload; an app that moved nothing goes last.
        "Internet" => _net.Use.TryGetValue(a.Id, out var u) ? u.Total : -1,
        _ => a.ActiveSec,
    };

    private void ApplyView()
    {
        UpdateFilters();
        var category = Filter?.Category;
        var q = Search?.Trim() ?? "";
        var list = _all
            .Where(a => category is null || CategoryOf(a) == category)
            .Where(a => q.Length == 0 || a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || a.Exe.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Where(Listed)
            .OrderByDescending(Key)
            .ToList();
        var selected = Selected;
        double max = Math.Max(1e-6, list.Count > 0 ? Key(list[0]) : 1);
        // Update rows in place rather than clearing the list, so a refresh doesn't scroll it back to the top.
        // What the figure is, under it, where the order alone doesn't say it.
        string note = Sort switch { "GpuTemp" or "CpuTemp" => Lang.T("peak"), "Cpu" => Lang.T("in front"), _ => "" };
        var rows = list.Select(a => new AppListRow(a, Math.Max(0, Key(a)) / max * 100, Metric(a), note)).ToList();
        for (int i = 0; i < rows.Count; i++)
        {
            if (i < Apps.Count && Apps[i].Stat.Id == rows[i].Stat.Id) Apps[i].Take(rows[i]);
            else if (i < Apps.Count) Apps[i] = rows[i];
            else Apps.Add(rows[i]);
        }
        while (Apps.Count > rows.Count) Apps.RemoveAt(Apps.Count - 1);
        MaxValue = max;
        if (selected is not null && Apps.FirstOrDefault(r => r.Stat.Id == selected.Id) is { } row)
        {
            SelectedRow = row;
            // The row kept, its app read again: the page shows the new reading.
            if (!ReferenceEquals(Selected, row.Stat)) Selected = row.Stat;
        }
    }

    /// <summary>Whether the app belongs in the list under the current sort.</summary>
    private bool Listed(AppStat a) => Sort switch
    {
        // Every app that moved anything, then the ones open a while that moved nothing ("None"), so an app being
        // looked for is still there.
        "Internet" => _net.Use.ContainsKey(a.Id) || (a.OpenSec >= 30 && !_netOnly.Contains(a.Id)),
        _ when _netOnly.Contains(a.Id) => false,
        "GpuTemp" or "CpuTemp" => a.ActiveSec >= 60,
        "Memory" or "Cpu" => true,
        // Time-based sorts: hide background services you never actually had open.
        _ => a.OpenSec >= 30,
    };

    /// <summary>The categories in the period, in a fixed order; a category that's gone falls back to All categories.</summary>
    private void UpdateFilters()
    {
        var present = _all.Where(Listed).Select(CategoryOf).ToHashSet();
        var wanted = Enum.GetValues<AppCategory>()
            .Where(present.Contains)
            .OrderBy(c => c == AppCategory.Other) // Other last
            .ToList();
        var current = Filters.Skip(1).Select(f => f.Category!.Value).ToList();
        if (!current.SequenceEqual(wanted))
        {
            var keep = Filter?.Category;
            _rebuildingFilters = true;
            while (Filters.Count > 1) Filters.RemoveAt(1);
            foreach (var c in wanted) Filters.Add(new CategoryFilter(c, AppCatalog.Label(c)));
            // Re-pick the same category (the list was rebuilt), or all of them when it has no apps any more.
            Filter = Filters.FirstOrDefault(f => f.Category == keep) ?? AllApps;
            _rebuildingFilters = false;
        }
    }

    private string Metric(AppStat a) => Sort switch
    {
        "GpuTemp" => Core.Units.TempShort(a.GpuTempMax),
        "CpuTemp" => Core.Units.TempShort(a.CpuTempMax),
        "Memory" => a.MemMax is double m ? Core.Units.Megabytes(m) : "—",
        "Background" => Core.Units.Duration(a.BackgroundSec + a.MinimizedSec),
        "Cpu" => a.CpuAvg is double c ? $"{c:0.0}%" : "—",
        "Internet" => _net.Use.TryGetValue(a.Id, out var u) ? Core.Units.Data(u.Total) : _net.Recorded ? Lang.T("None") : Lang.T("Not recorded"),
        _ => Core.Units.Duration(a.ActiveSec),
    };
}
