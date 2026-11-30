using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Apps;
using Rigsight.Core.Stability;
using Rigsight.Models;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>One of the four totals above the list: the figure now, the app using the most of it, and its last minute.</summary>
public sealed partial class TotalTile(string key, string label, string brush, SensorKind kind) : ObservableObject
{
    /// <summary>The column it sorts the list by when clicked.</summary>
    public string Key { get; } = key;
    public string Label { get; } = label;
    /// <summary>Its button's name for screen readers: "Sort by MEMORY".</summary>
    public string SortName => Lang.T($"Sort by {Label}");
    /// <summary>The palette brush of its dot and its line: the only colour on the page.</summary>
    public string Brush { get; } = brush;
    /// <summary>What the line measures, for the reading under the pointer.</summary>
    public SensorKind Kind { get; } = kind;

    [ObservableProperty] private string _value = ProcRow.Nothing;
    /// <summary>Said small beside the figure ("of 32 GB").</summary>
    [ObservableProperty] private string _note = "";
    [ObservableProperty] private string _most = "";
    [ObservableProperty] private HistoryBuffer? _history;
    [ObservableProperty] private long _version;
    /// <summary>The list is sorted by it.</summary>
    [ObservableProperty] private bool _isActive;
}

/// <summary>A column heading of the list: a button that sorts by it.</summary>
public sealed partial class SortHeading(string key, string label) : ObservableObject
{
    public string Key { get; } = key;
    public string Label { get; } = label;
    /// <summary>Its button's name for screen readers: "Sort by APP".</summary>
    public string SortName => Lang.T($"Sort by {Label}");
    /// <summary>↓ or ↑ on the column sorted by, a faint ↕ on the others.</summary>
    [ObservableProperty] private string _arrow = "↕";
    [ObservableProperty] private bool _isActive;
}

public enum ProcMenuKind { Item, Separator, Header, Note }

/// <summary>A line of a row's menu, as the page builds it (the view turns these into a ContextMenu).</summary>
/// <remarks><paramref name="Ai"/>: an AI line, shown with the AI's sparkle (only while the AI is on). <paramref name="Items"/>:
/// the lines of its own menu, which opens beside it. <paramref name="Checked"/>: a line that is ticked or not (one of a choice).</remarks>
public sealed record ProcMenuEntry(ProcMenuKind Kind, string Text = "", string? Hint = null, string Glyph = "", bool Enabled = true, bool Danger = false, Func<Task>? Run = null, bool Ai = false,
    IReadOnlyList<ProcMenuEntry>? Items = null, bool? Checked = null);

/// <summary>Something to end: an app (every process of it), or one of its processes.</summary>
public sealed record EndTarget(ProcRow App, ProcChild? Process = null)
{
    public string Name => Process is null || Process.Label == App.Name ? App.Name : Process.Label;
    /// <summary>As the Timeline names it: a process says which app it was of.</summary>
    public string LongName => Process is null || Process.Label == App.Name ? App.Name : $"{App.Name} · {Process.Label}";
    public double MemMB => Process?.MemMB ?? App.MemMB;
    public EndRisk Risk => EndRisks.Classify(App.Exe, App.Path, wholeApp: Process is null, marked: Process?.Critical ?? App.Critical);
    /// <summary>A question comes first.</summary>
    public bool Asks => Risk is not (EndRisk.None or EndRisk.ByProcessOnly) || EndsApp;
    /// <summary>The process that runs the rest of an ordinary app: the whole app closes with it (1.24, asked first).</summary>
    public bool EndsApp => Process is { IsMain: true } && App.Count > 1 && Risk == EndRisk.None;
    /// <summary>What went, once it has: with an app's main process, the app and all it was using.</summary>
    public string GoneName => EndsApp ? App.Name : Name;
    public double GoneMB => EndsApp ? App.MemMB : MemMB;
}

/// <summary>
/// The Processes page: everything running right now with its memory, CPU, internet and disk use, four totals above
/// it, what is on record about an app under its row, and ending apps and processes.
/// </summary>
public sealed partial class ProcessesViewModel : ObservableObject
{
    public const string ByName = "Name", ByMemory = "Memory", ByCpu = "Cpu", ByInternet = "Internet", ByDisk = "Disk", ByLoad = "Load", ByGpu = "Gpu";

    private readonly ReportService _reports;
    private readonly Action<string, string?> _send;
    private readonly HistoryBuffer _netHistory = new(LiveData.NetHistorySeconds * 2), _diskHistory = new(64);
    private string[] _words = [];
    private bool _shown;

    /// <param name="send">Sends the agent a command (a line for the Timeline once something was ended).</param>
    public ProcessesViewModel(ReportService reports, LiveData live, Action<string, string?> send)
    {
        _reports = reports;
        _send = send;
        Live = live;
        Tiles =
        [
            new(ByMemory, Lang.T("MEMORY"), "RamBrush", SensorKind.Data), new(ByCpu, "CPU", "CpuBrush", SensorKind.Load),
            new(ByInternet, Lang.T("INTERNET"), "SkyBrush", SensorKind.Throughput), new(ByDisk, Lang.T("FILES"), "AccentBrush", SensorKind.Throughput),
        ];
        Tiles[2].History = _netHistory;
        Tiles[3].History = _diskHistory;
        _order = OrderFor();
        ApplySort();
        live.ProcsApplied += OnProcsApplied;
        Question.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(EndQuestionViewModel.IsOpen)) UpdateHold(); };
        Ask = Question.AskAsync;
        _messageTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        _messageTimer.Tick += (_, _) =>
        {
            _messageTimer.Stop();
            Message = null;
        };
    }

    public LiveData Live { get; }

    // ── The list: a list of its own over the same rows as the Memory page's, with its own search and its own order ──

    /// <summary>The running apps as the page lists them: searched, filtered, and in an order that only moves when one app really passes another.</summary>
    public ObservableCollection<ProcRow> Apps { get; } = [];

    /// <summary>The list is about to change (its rows slide to their new places).</summary>
    public event Action? Moving;

    private HeldOrder<ProcRow> _order;

    /// <summary>Puts the list on screen as the order, the search and the switch have it.</summary>
    private void ShowApps() => ListSync.To(Apps, [.. _order.Order.Where(Listed)], () => Moving?.Invoke());

    /// <summary>A refresh of the figures the list goes by: a row moves only once it has really passed the one above it.</summary>
    private void StepOrder()
    {
        if (Live.HoldProcs) return;
        if (SortKey == ByName) _order.Set(InStrictOrder());
        else _order.Next(Live.Procs);
        ShowApps();
    }

    /// <summary>The figure a column sorts by, and how far a row has to lead the one above it (a tenth more, and this much) to pass it.</summary>
    private static double Figure(string key, ProcRow p) => key switch
    {
        ByCpu => p.Cpu, ByGpu => p.GpuRank, ByInternet => p.Net, ByDisk => p.Disk, ByLoad => p.LoadRank, _ => p.MemMB,
    };

    private HeldOrder<ProcRow> OrderFor()
    {
        string key = SortKey;
        var (margin, least) = key switch { ByCpu or ByGpu => (0.1, 0.3), ByInternet or ByDisk => (0.1, 10 * 1024.0), ByLoad => (0.0, 0.5), _ => (0.1, 20.0) };
        return new HeldOrder<ProcRow>(p => Figure(key, p), margin, least) { Ascending = !Descending };
    }

    /// <summary>Every app by the column's own figure; apps level on it (most use no internet) go by their memory.</summary>
    private IEnumerable<ProcRow> InStrictOrder()
    {
        string key = SortKey;
        if (key == ByName) return Descending ? Live.Procs.OrderByDescending(p => p.Name, StringComparer.CurrentCultureIgnoreCase) : Live.Procs.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase);
        var sorted = Descending ? Live.Procs.OrderByDescending(p => Figure(key, p)) : Live.Procs.OrderBy(p => Figure(key, p));
        return sorted.ThenByDescending(p => p.MemMB);
    }

    // ── Shown or not: nothing is worked out for a page that isn't on screen ──

    /// <summary>The page came on screen or left it: the totals are kept up only while it shows.</summary>
    public void SetShown(bool shown)
    {
        if (_shown == shown) return;
        _shown = shown;
        if (shown) Live.PropertyChanged += OnLiveChanged;
        else Live.PropertyChanged -= OnLiveChanged;
        if (!shown) return;
        Refresh();
        _order.Set(InStrictOrder());
        ShowApps();
        _ = LoadTodayAsync();
        // An app opened on the Memory page is open here too: its box is read now.
        foreach (var row in Live.Procs)
            if (row.IsExpanded) _ = LoadHistoryAsync(row);
    }

    private void OnLiveChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LiveData.Tick)) return;
        Refresh();
        // The internet's speeds come with every reading; everything else with the list of apps.
        if (SortKey == ByInternet) StepOrder();
    }

    private readonly List<(Action Reset, int Left)> _ending = [];

    private void OnProcsApplied()
    {
        if (Live.Disk is { } disk) _diskHistory.Add(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), disk);
        // A row that was ended stays dimmed until the agent's list no longer has it; one still there two lists on wasn't ended after all.
        for (int i = _ending.Count - 1; i >= 0; i--)
        {
            var (reset, left) = _ending[i];
            if (left > 1) _ending[i] = (reset, left - 1);
            else
            {
                _ending.RemoveAt(i);
                reset();
            }
        }
        if (_shown) Refresh();
        // In step while the page is away too, so coming back moves little (and an app that's gone isn't listed).
        if (!_shown || SortKey != ByInternet || _order.Order.Count != Live.Procs.Count) StepOrder();
        if (!_shown) return;
        // An app that came since today was read gets its word from it; once a minute today is read again.
        if (DateTime.Now - _todayReadAt >= TodayAge)
        {
            _ = LoadTodayAsync();
            // An app left open has its box read again too: its charts' last hour is now.
            foreach (var row in Live.Procs)
                if (row.IsExpanded) _ = LoadHistoryAsync(row);
        }
        else if (_today is not null) ApplyToday(onlyNew: true);
    }

    // ── Each app's load today ──

    /// <summary>How long what was read about every app's day is good for: the agent writes it once a minute.</summary>
    private static readonly TimeSpan TodayAge = TimeSpan.FromMinutes(1);

    private Dictionary<string, Core.Reports.AppDayUse>? _today;
    private DateTime _todayReadAt = DateTime.MinValue;
    private Task? _readingToday;

    /// <summary>Reads every app's use today and gives each row its word (LOAD TODAY); the read under way when one is.</summary>
    internal Task LoadTodayAsync() => _readingToday is { IsCompleted: false } running ? running : _readingToday = ReadTodayAsync();

    private async Task ReadTodayAsync()
    {
        _todayReadAt = DateTime.Now;
        if (await _reports.AppsTodayAsync() is { } today) _today = today;
        ApplyToday(onlyNew: false);
    }

    private readonly HashSet<ProcRow> _judged = [];

    private void ApplyToday(bool onlyNew)
    {
        if (_today is null || Live.HoldProcs) return;
        double ramMb = ((Live.RamUsed?.Value ?? 0) + (Live.RamAvailable?.Value ?? 0)) * 1024;
        if (!onlyNew) _judged.Clear();
        foreach (var row in Live.Procs)
        {
            if (!_judged.Add(row)) continue;
            row.SetLoad(_today.TryGetValue(row.Exe, out var use) ? use : null, Environment.ProcessorCount, ramMb, Live.RamTotalText);
        }
        if (_judged.Count > Live.Procs.Count * 2) _judged.IntersectWith(Live.Procs);
    }

    // ── The four totals, and each app's internet ──

    public IReadOnlyList<TotalTile> Tiles { get; }

    /// <summary>The figures of the totals, the app using the most of each, and each row's internet speed.</summary>
    internal void Refresh()
    {
        var net = Live.Net;
        if (net is not null)
            foreach (var n in Live.NetHistory)
                if (n.Time * 1000 > _netHistory.LastTime) _netHistory.Add(n.Time * 1000, n.Down + n.Up);

        // Under an open menu or question the rows hold still: their internet too (the list may be sorted by it).
        if (!Live.HoldProcs)
        {
            Dictionary<string, double>? speeds = null;
            if (net is { Apps.Count: > 0 })
            {
                speeds = new(StringComparer.OrdinalIgnoreCase);
                foreach (var app in net.Apps) speeds[app.Exe] = speeds.GetValueOrDefault(app.Exe) + app.Down + app.Up;
            }
            foreach (var row in Live.Procs) row.Net = speeds?.GetValueOrDefault(row.Exe) ?? 0;
            NoneMatch = Filtering && Apps.Count == 0;
            CountShown();
        }

        var (memory, cpu, internet, disk) = (Tiles[0], Tiles[1], Tiles[2], Tiles[3]);
        memory.History = Live.RamUsed?.History;
        memory.Value = Live.RamUsed?.Value is { } used ? $"{used:0.0} GB" : ProcRow.Nothing;
        memory.Note = Live.RamUsed?.Value is null || Live.RamTotalText.Length == 0 ? "" : Lang.T($"of {Live.RamTotalText}");
        memory.Most = Most(Live.Procs.MaxBy(p => p.MemMB), p => p.MemMB >= 1);
        cpu.History = Live.CpuLoad?.History;
        cpu.Value = Live.CpuLoad?.Value is { } load ? $"{load:0}%" : ProcRow.Nothing;
        cpu.Most = Most(Live.Procs.MaxBy(p => p.Cpu), p => p.Cpu >= 0.05);
        internet.Value = net is null ? ProcRow.Nothing : Units.Speed(net.Down + net.Up);
        internet.Most = net?.Apps.MaxBy(a => a.Down + a.Up) is { } fastest && fastest.Down + fastest.Up >= 1024 ? Lang.T($"Mostly {fastest.Name}") : NothingUsing;
        disk.Value = Live.Disk is { } bytes ? Units.Speed(bytes) : ProcRow.Nothing;
        disk.Most = Most(Live.Procs.MaxBy(p => p.Disk), p => p.Disk >= 1024);
        // Nothing is read: no app is named under a dash.
        if (Live.Stopped) foreach (var tile in Tiles) tile.Most = "";
        foreach (var tile in Tiles) tile.Version++;
    }

    private static string NothingUsing => Lang.T("Nothing using it");

    private static string Most(ProcRow? row, Func<ProcRow, bool> uses) => row is not null && uses(row) ? Lang.T($"Mostly {row.Name}") : NothingUsing;

    // ── Search, and only the apps with windows: this page's own, apart from the Memory page's ──

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _onlyWindowed;

    /// <summary>Something is searched for (or only windows are asked for) and no app running matches.</summary>
    [ObservableProperty] private bool _noneMatch;

    private bool Filtering => OnlyWindowed || _words.Length > 0;

    private bool Listed(ProcRow p) => (!OnlyWindowed || p.HasWindow)
        && (_words.Length == 0 || TextMatch.Has(_words, [p.Name, p.Exe, .. p.Children.Select(c => c.Label)]));

    partial void OnSearchChanged(string value)
    {
        _words = TextMatch.Words(value);
        Refilter();
    }

    partial void OnOnlyWindowedChanged(bool value) => Refilter();

    private void Refilter()
    {
        ShowApps();
        NoneMatch = Filtering && Apps.Count == 0;
        CountShown();
    }

    /// <summary>With only the apps with a window open asked for, how many of the apps running the list shows ("8 of 64 apps running").</summary>
    [ObservableProperty] private string _shownOfRunning = "";

    private void CountShown() => ShownOfRunning = OnlyWindowed ? Lang.T($"{Apps.Count} of {Live.Procs.Count} apps running") : "";

    // ── Sorting: every heading is a button, and so is every total ──

    public SortHeading NameHeading { get; } = new(ByName, Lang.T("APP"));
    public SortHeading MemoryHeading { get; } = new(ByMemory, Lang.T("MEMORY"));
    public SortHeading CpuHeading { get; } = new(ByCpu, "CPU");
    public SortHeading InternetHeading { get; } = new(ByInternet, Lang.T("INTERNET"));
    public SortHeading DiskHeading { get; } = new(ByDisk, Lang.T("FILES"));
    public SortHeading GpuHeading { get; } = new(ByGpu, "GPU");
    public SortHeading LoadHeading { get; } = new(ByLoad, Lang.T("LOAD TODAY"));

    /// <summary>The column the list is sorted by: its figures are the ones in white.</summary>
    [ObservableProperty] private string _sortKey = ByMemory;

    /// <summary>The other way round: smallest first (names: Z to A).</summary>
    [ObservableProperty] private bool _sortFlipped;

    /// <summary>A heading was pressed: sorts by it, or the other way round when it already does.</summary>
    [RelayCommand]
    private void SortBy(string key)
    {
        if (key == SortKey) SortFlipped = !SortFlipped;
        else (SortKey, SortFlipped) = (key, false);
        ApplySort();
    }

    /// <summary>A total was clicked: its column, biggest first.</summary>
    [RelayCommand]
    private void SortByTotal(string key)
    {
        (SortKey, SortFlipped) = (key, false);
        ApplySort();
    }

    // Names run A to Z, figures biggest first, unless flipped.
    private bool Descending => (SortKey != ByName) != SortFlipped;

    private void ApplySort()
    {
        _order = OrderFor();
        _order.Set(InStrictOrder());
        ShowApps();
        foreach (var heading in new[] { NameHeading, MemoryHeading, CpuHeading, GpuHeading, InternetHeading, DiskHeading, LoadHeading })
        {
            heading.IsActive = heading.Key == SortKey;
            heading.Arrow = !heading.IsActive ? "↕" : SortFlipped ? "↑" : "↓";
        }
        foreach (var tile in Tiles) tile.IsActive = tile.Key == SortKey;
    }

    // ── What two of the headings count, in their hovers ──

    /// <summary>GPU: which GPU it is, that another in the PC isn't counted, and that Windows may give no figures.</summary>
    public RichTip GpuTip
    {
        get
        {
            var main = Live.Gpus.FirstOrDefault();
            var tip = new RichTip(main?.Name ?? "GPU");
            if (Live.Procs.Count > 0 && Live.Procs.All(p => p.Gpu is null))
                return tip with { Aside = Lang.T("Windows gives no GPU figures for each app on this PC.") };
            string said = Lang.T("How busy each app keeps this GPU.");
            if (Live.Gpus.Count < 2) return tip with { Aside = said };
            var other = Live.Gpus.Skip(1).First();
            return tip with
            {
                Sub = Live.Gpus.Count == 2 ? Lang.T("One of two GPUs in this PC") : Lang.T($"One of {Live.Gpus.Count} GPUs in this PC"),
                Aside = said + " " + (Live.Gpus.Count > 2 ? Lang.T("Work on the others isn't counted.")
                    : other.Integrated ? Lang.T($"Work on the {other.Name} built into the CPU isn't counted.") : Lang.T($"Work on the {other.Name} isn't counted.")),
            };
        }
    }

    /// <summary>FILES: every file read and written, so it won't match the Storage page.</summary>
    public RichTip FilesTip => new(Lang.T("FILES"))
    {
        Aside = Lang.T("Every file each app reads and writes, cached ones included. Storage counts only what reaches the drives, so the two won't match."),
    };

    /// <summary>Several apps are picked (Ctrl or Shift and a click): then an opened one shows that it is, too.</summary>
    [ObservableProperty] private bool _severalPicked;

    // ── An app opened: its processes, and what is on record about it ──

    /// <summary>A row was clicked: its processes and its box open under it, or close.</summary>
    [RelayCommand]
    private void Toggle(ProcRow row)
    {
        if (Live.HoldProcs) return;
        Live.SetExpanded(row, !row.IsExpanded);
        if (row.IsExpanded) _ = LoadHistoryAsync(row);
    }

    /// <summary>How long what was read about an app is good for before it is read again on opening.</summary>
    private static readonly TimeSpan HistoryAge = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Reads what is on record about an app, the first time its box shows (and again when it is opened a while later).
    /// Until then the box says what the running app tells by itself, with a loader for the rest.
    /// </summary>
    internal async Task LoadHistoryAsync(ProcRow row)
    {
        var history = row.History ??= new ProcHistory();
        if (!history.IsLoading && DateTime.Now - history.ReadAt < HistoryAge) return;
        // Read before: what it showed stays until the new is in (without it the charts went and came back, and what's under them jumped).
        if (history.ReadAt == default) history.Fill(row, DateTime.Now);
        // Custom: the days picked are read for this app, back as far as the history goes (1.22.0).
        history.ReadRange ??= (from, to) => _reports.AppRangeAsync(row.Exe, from, to);
        var first = history.FirstDay is null ? _reports.FirstDayAsync() : null;
        var energy = _reports.PowerWhileBusyAsync(row.Exe);
        var past = await _reports.AppPastAsync(row.Exe);
        history.Energy = await energy;
        if (first is not null) history.FirstDay = await first;
        // Nothing read (no history yet, or it couldn't be opened): the box keeps to what the app itself says.
        history.Fill(row, past, DateTime.Now);
    }

    // ── A row's menu ──

    /// <summary>Puts text on the clipboard (tests replace this).</summary>
    internal Action<string> SetClipboard { get; set; } = text => System.Windows.Clipboard.SetText(text);

    /// <summary>Shows a program's file in File Explorer (tests replace this).</summary>
    internal Action<string> OpenLocation { get; set; } = path =>
    {
        try { Process.Start("explorer.exe", $"/select,\"{path}\"")?.Dispose(); }
        catch (Exception ex) { Log.Error("processes", ex); }
    };

    /// <summary>The menu of an app's row; of several rows when more than one is picked.</summary>
    public IReadOnlyList<ProcMenuEntry> MenuFor(IReadOnlyList<ProcRow> rows)
    {
        if (rows.Count == 0) return [];
        if (rows.Count == 1) return MenuFor(new EndTarget(rows[0]));

        var targets = rows.Select(r => new EndTarget(r)).ToList();
        int many = rows.Count;
        var menu = new List<ProcMenuEntry>
        {
            new(ProcMenuKind.Header, Lang.T($"{many} apps picked")),
            new(ProcMenuKind.Item, Lang.T("Copy names"), Glyph: "", Run: () => Done(Copy(string.Join(Environment.NewLine, rows.Select(r => r.Name)), Lang.T("Names copied")))),
            new(ProcMenuKind.Separator),
        };
        var blocked = targets.FirstOrDefault(t => t.Risk == EndRisk.ByProcessOnly);
        menu.Add(new(ProcMenuKind.Item, Lang.T($"End {many} apps") + (targets.Any(t => t.Asks) ? "…" : ""), Units.Megabytes(rows.Sum(r => r.MemMB)), "",
            Enabled: blocked is null, Danger: true, Run: () => EndAsync(targets)));
        if (blocked is not null) menu.Add(new(ProcMenuKind.Note, Lang.T($"{blocked.Name} can't be ended as one. {EndRisks.Sentence(EndRisk.ByProcessOnly)}")));
        return menu;
    }

    /// <summary>The menu of one of an app's processes.</summary>
    public IReadOnlyList<ProcMenuEntry> MenuFor(ProcRow app, ProcChild process) => MenuFor(new EndTarget(app, process));

    private List<ProcMenuEntry> MenuFor(EndTarget target)
    {
        var app = target.App;
        bool hasPath = app.Path is { Length: > 0 };
        var menu = new List<ProcMenuEntry>
        {
            new(ProcMenuKind.Item, Lang.T("Open file location"), Glyph: "", Enabled: hasPath, Run: () => Done(() => OpenLocation(app.Path!))),
            new(ProcMenuKind.Item, Lang.T("Copy path"), Glyph: "", Enabled: hasPath, Run: () => Done(Copy(app.Path!, Lang.T("Path copied")))),
            new(ProcMenuKind.Separator),
        };
        // Its kind, picked as on Apps (one choice per app, which every page goes by). Not for one of its processes.
        if (target.Process is null && app.Category is { } kind)
            menu.Insert(2, new(ProcMenuKind.Item, Lang.T("Category"), Glyph: "", Items:
                [.. Enum.GetValues<Core.Settings.AppCategory>().Select(c => new ProcMenuEntry(ProcMenuKind.Item, AppCatalog.Label(c), Checked: c == kind,
                    Run: () => Done(() => Live.SetCategory(app, c))))]));
        // What it is, asked of the AI: first, while the AI is on and Processes is shared (mock-up, 2026-10-26).
        var ask = new AiQuestion(Lang.T($"What is {app.Name}, and is it normal for it to use {app.MemText} of memory?"), Core.Ai.AiPages.Processes);
        if (target.Process is null && AiGate.Shows(ask))
            menu.InsertRange(0, [new(ProcMenuKind.Item, Lang.T("Ask what this is"), Ai: true, Run: () => Done(() => AiGate.Ask.Execute(ask))), new(ProcMenuKind.Separator)]);
        string dots = target.Asks ? "…" : "";
        if (target.Process is { } process)
        {
            menu.Add(new(ProcMenuKind.Item, Lang.T("End this process") + dots, $"PID {process.Pid}", "", Danger: true, Run: () => EndAsync([target])));
            return menu;
        }
        if (target.Risk == EndRisk.Explorer) menu.Add(new(ProcMenuKind.Item, Lang.T("Restart"), Glyph: "", Run: () => RestartAsync(target)));
        bool whole = target.Risk != EndRisk.ByProcessOnly;
        menu.Add(new(ProcMenuKind.Item, Lang.T("End task") + dots, app.Count > 1 ? app.CountText : null, "", Enabled: whole, Danger: true, Run: () => EndAsync([target])));
        if (!whole) menu.Add(new(ProcMenuKind.Note, EndRisks.Sentence(EndRisk.ByProcessOnly)!));
        return menu;
    }

    private static Task Done(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    private Action Copy(string text, string said) => () =>
    {
        try
        {
            SetClipboard(text);
            Say(said);
        }
        catch (Exception)
        {
            // The clipboard is held by another program for a moment.
            Say(Lang.T("Couldn't copy. Try again."), warns: true);
        }
    };

    // ── The list holds still under a menu, a question, or something being ended ──

    private int _menus, _busy;

    /// <summary>A row's menu opened or closed (the view says).</summary>
    public void SetMenuOpen(bool open)
    {
        _menus = Math.Max(0, _menus + (open ? 1 : -1));
        UpdateHold();
    }

    private void UpdateHold() => Live.HoldProcs = _menus > 0 || _busy > 0 || Question.IsOpen;

    // ── Ending ──

    /// <summary>The question before a part of Windows is ended, as a box over the window.</summary>
    public EndQuestionViewModel Question { get; } = new();

    /// <summary>Asks before ending (the tests answer for the user).</summary>
    internal Func<EndQuestion, Task<EndAnswer>> Ask { get; set; }

    /// <summary>What ends processes (the tests give one that ends nothing).</summary>
    internal TaskEnder Ender { get; set; } = new();

    /// <summary>The question for these targets; null when none of them is a part of Windows or runs a whole app (ordinary apps end at once).</summary>
    internal static EndQuestion? QuestionFor(IReadOnlyList<EndTarget> targets)
    {
        var parts = targets.Where(t => t.Asks).ToList();
        if (parts.Count == 0) return null;
        bool critical = parts.Any(t => t.Risk == EndRisk.Critical);
        if (targets.Count == 1)
        {
            var one = targets[0];
            if (one.EndsApp)
                return new EndQuestion
                {
                    Title = Lang.T($"End {one.App.Name}'s main process?"), Body = Lang.T("The whole app closes with it, and anything unsaved in it is lost."),
                };
            return new EndQuestion
            {
                Title = Lang.T($"End {one.Name}?"), Body = EndRisks.Sentence(one.Risk), NeedsTick = critical,
                CanRestart = one.Risk == EndRisk.Explorer && one.Process is null,
            };
        }
        return new EndQuestion
        {
            Title = Lang.T($"End {targets.Count} apps?"), NeedsTick = critical,
            Intro = parts.Count == 1 ? Lang.T("One of them is part of Windows.") : Lang.T("Some of them are part of Windows."),
            Lines = [.. parts.Select(t => new EndQuestionLine(t.Name, EndRisks.Sentence(t.Risk)!))],
        };
    }

    /// <summary>Ends apps or processes: after a question where one is a part of Windows, at once otherwise.</summary>
    internal async Task EndAsync(IReadOnlyList<EndTarget> targets)
    {
        if (targets.Count == 0 || targets.Any(t => t.Risk == EndRisk.ByProcessOnly)) return;
        if (QuestionFor(targets) is { } question)
        {
            // Held from here on, not only once the box shows: the menu that asked is closing.
            _busy++;
            UpdateHold();
            EndAnswer answer;
            try { answer = await Ask(question); }
            finally
            {
                _busy--;
                UpdateHold();
            }
            if (answer == EndAnswer.Cancel) return;
            if (answer == EndAnswer.Restart)
            {
                await RestartAsync(targets[0]);
                return;
            }
        }

        var outcomes = await RunAsync(targets, () => Ender.End([.. targets.Select(t => (t.App.Exe, t.Process?.Pid))], [.. targets.Select(t => t.Process?.Created ?? 0)]));
        var ended = new List<EndTarget>();
        for (int i = 0; i < targets.Count; i++)
        {
            if (outcomes[i] != EndOutcome.Ended) continue;
            ended.Add(targets[i]);
            _send(TaskEnded.Command, TaskEnded.Format(targets[i].LongName, targets[i].App.Exe, targets[i].MemMB));
        }
        Say(Outcome(targets, outcomes, ended));
    }

    /// <summary>Ends Windows Explorer and starts it again.</summary>
    internal async Task RestartAsync(EndTarget target)
    {
        var outcome = (await RunAsync([target], () => [Ender.Restart(target.App.Exe)], stays: true))[0];
        if (outcome == EndOutcome.Ended) Say(Lang.T($"Restarted {target.Name}"));
        else Say(Refusal(restart: true, target.Name, outcome), warns: true);
    }

    /// <summary>
    /// Does the ending off the window's thread, the rows dimmed and the list held still meanwhile. A row that was
    /// ended stays dimmed until the agent's next list drops it; one that wasn't comes back as it was.
    /// </summary>
    /// <param name="stays">What was ended is back at once (a restart): its row doesn't wait for the agent's list.</param>
    private async Task<IReadOnlyList<EndOutcome>> RunAsync(IReadOnlyList<EndTarget> targets, Func<IReadOnlyList<EndOutcome>> work, bool stays = false)
    {
        foreach (var t in targets) SetEnding(t, true);
        _busy++;
        UpdateHold();
        IReadOnlyList<EndOutcome> outcomes;
        try
        {
            outcomes = await Task.Run(work);
        }
        catch (Exception ex)
        {
            Log.Error("processes", ex);
            outcomes = [.. targets.Select(_ => EndOutcome.Refused)];
        }
        for (int i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            if (stays || outcomes[i] is EndOutcome.Refused or EndOutcome.Cancelled) SetEnding(target, false);
            else _ending.Add((() => SetEnding(target, false), 2));
        }
        _busy--;
        // The list kept aside meanwhile is from before: the agent is asked for one from now.
        UpdateHold();
        Live.RequestProcs();
        return outcomes;
    }

    private static void SetEnding(EndTarget target, bool ending)
    {
        if (target.Process is { } process) process.IsEnding = ending;
        else target.App.IsEnding = ending;
    }

    private (string Text, bool Warns) Outcome(IReadOnlyList<EndTarget> targets, IReadOnlyList<EndOutcome> outcomes, List<EndTarget> ended)
    {
        // What it was using, not what the PC got back: some of it may be shared with other apps (1.24).
        string was = Units.Megabytes(ended.Sum(t => t.GoneMB));
        int failedAt = Enumerable.Range(0, targets.Count).FirstOrDefault(i => outcomes[i] is EndOutcome.Refused or EndOutcome.Cancelled, -1);
        if (targets.Count == 1)
        {
            string name = targets[0].Name;
            return outcomes[0] switch
            {
                EndOutcome.Ended => (Lang.T($"Ended {targets[0].GoneName}, which was using {was}"), false),
                EndOutcome.Gone => (Lang.T($"{name} had already closed."), false),
                _ => (Refusal(restart: false, name, outcomes[0]), true),
            };
        }
        if (failedAt >= 0)
        {
            string refusal = Refusal(restart: false, targets[failedAt].Name, outcomes[failedAt]);
            return (ended.Count > 0 ? Lang.T($"Ended {ended.Count} of {targets.Count} apps. {refusal}") : refusal, true);
        }
        return ended.Count == 0 ? (Lang.T("They had already closed."), false)
            : ended.Count == 1 ? (Lang.T($"Ended {ended[0].GoneName}, which was using {was}"), false)
            : (Lang.T($"Ended {ended.Count} apps, which were using {was}"), false);
    }

    private static string Refusal(bool restart, string name, EndOutcome outcome) => (restart, outcome == EndOutcome.Cancelled) switch
    {
        (true, true) => Lang.T($"Couldn't restart {name}. Permission wasn't given."),
        (true, false) => Lang.T($"Couldn't restart {name}. Windows refused."),
        (false, true) => Lang.T($"Couldn't end {name}. Permission wasn't given."),
        _ => Lang.T($"Couldn't end {name}. Windows refused."),
    };

    // ── What happened, said at the bottom of the page for a moment ──

    private readonly DispatcherTimer _messageTimer;

    [ObservableProperty] private string? _message;
    [ObservableProperty] private bool _messageWarns;

    private void Say((string Text, bool Warns) said) => Say(said.Text, said.Warns);

    private void Say(string text, bool warns = false)
    {
        MessageWarns = warns;
        Message = text;
        _messageTimer.Stop();
        _messageTimer.Start();
    }

    /// <summary>The message has been up long enough (the tests don't wait for the clock).</summary>
    internal void ClearMessage()
    {
        _messageTimer.Stop();
        Message = null;
    }
}
