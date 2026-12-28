using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;
using Rigsight.Core.Protocol;
using Rigsight.Core.Reports;
using Rigsight.Core.Settings;
using Rigsight.Models;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>Root view model: navigation, the agent connection, and the page view models.</summary>
public sealed partial class ShellViewModel : ObservableObject
{
    private readonly AgentClient _client;

    // ── The history file's card (see HistoryRepair) ──────────────────────

    // Pages whose reading hit the damaged part of the history: each says so at its top until the file is repaired.
    private readonly HashSet<string> _unreadablePages = [];
    private bool _historyWasDamaged;

    /// <summary>The page on screen couldn't read part of its history (see <see cref="NoteUnreadable"/>).</summary>
    public bool PageUnreadable => _unreadablePages.Contains(CurrentPage) && Settings.Current.HistoryFile is { Damaged: true } or { Outcome: "waiting" };

    /// <summary>
    /// A reading on the page on screen failed because the history file is damaged (HistoryRepair.DamageSeen, any thread).
    /// The page loads right as it's opened, so the page on screen is the one that read it.
    /// </summary>
    private void NoteUnreadable() => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        if (_unreadablePages.Add(CurrentPage)) OnPropertyChanged(nameof(PageUnreadable));
    });

    /// <summary>The sidebar card about the history file, or null when there's nothing to say.</summary>
    public HistoryCard? HistoryCard => HistoryCard.Of(Settings.Current.HistoryFile);

    [RelayCommand]
    private void RepairHistory() => _client.SendCommand("repair-history");

    [RelayCommand]
    private void DismissHistoryCard() => _client.SendCommand("history-dismiss");

    [RelayCommand]
    private static void OpenHistoryFolder()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(RigsightPaths.DataDir) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Write("history", $"The data folder couldn't be opened ({ex.Message})"); }
    }
    private readonly DispatcherTimer _refresh;
    private DispatcherTimer? _startTimeout;
    private bool _elevationRequested;

    public ShellViewModel(AgentClient client)
    {
        _client = client;
        Settings = new SettingsModel(client);
        Reports = new ReportService(Settings);
        Live = new LiveData(Settings) { Dashboards = () => CustomPages };
        Live.ProcessDetailChanged += apps => _client.SendCommand("procs-detail", apps);
        Live.ChartRangeChanged += () => _ = LoadTemperatureHistoryAsync();
        Live.ChartDetailWanted += () => _ = LoadZoomHistoryAsync();
        Home = new HomeViewModel(Reports, Live) { OpenChange = OpenChange, Open = OpenPage, GoTo = page => CurrentPage = page };
        ReportsPage = new ReportsViewModel(Reports) { OpenCrash = OpenCrash,
            OpenCrashes = (from, to) => { Crashes!.ShowDays(from, to.AddTicks(-1), true); CurrentPage = "crashes"; },
            OpenChange = OpenChange, OpenGame = OpenGame, GoTo = page => CurrentPage = page,
            OpenPower = (range, anchor, customFrom, customTo) => { Power.ShowPeriod(range, anchor, customFrom, customTo); CurrentPage = "power"; } };
        Apps = new AppsViewModel(Reports, Settings) { OpenGame = exe => OpenGame(exe) };
        Crashes = new CrashesViewModel(Reports, Settings) { OpenChange = OpenChange, GoBackTo = page => CurrentPage = page, OpenGame = OpenGame };
        Timeline = new TimelineViewModel(Reports, openCrashes: day =>
        {
            Crashes.ShowDay(day);
            CurrentPage = "crashes";
        }, scan: ScanNowAsync, openCrash: OpenCrash, openProblems: (first, last) =>
        {
            Crashes.ShowPcProblems(first, last);
            CurrentPage = "crashes";
        }, settings: Settings);
        Timeline.OpenGameAt = key => OpenGame(key);
        // Crashes and Changes show one period, and each opens the other's days.
        Timeline.Period = Crashes;
        Crashes.OpenChangesAt = OpenTimelineAt;
        Memory = new MemoryViewModel(Reports, Live);
        Processes = new ProcessesViewModel(Reports, Live, (cmd, arg) => _client.SendCommand(cmd, arg));
        Storage = new StorageViewModel(Reports, Live) { TellAgent = arg => client.SendCommand("storage-page", arg) };
        Fans = new FansViewModel(Reports, Live, Settings);
        Power = new PowerViewModel(Reports, Live, Settings);
        Latency = new LatencyViewModel(Reports, Live, Settings) { OpenChange = OpenChange, GoTo = page => CurrentPage = page, RestartWithAdmin = StartAgentCommand, CanRestartAdmin = () => !StandardAccount,
            OpenPlay = (exe, start) => { _ = Games.OpenPlayAsync(exe, start, ("latency", PageName("latency"))); CurrentPage = "games"; } };
        Fans.GoTo = page => CurrentPage = page;
        Fans.OpenSettings = () => { SettingsPage.Tab = "sensors"; CurrentPage = "settings"; };
        Fans.RestartWithAdmin = StartAgentCommand;
        WatchAgentForPages();
        // A Timeline driver line opens on the Latency page (issue #15): the mark's story, then the driver; Back returns to Timeline.
        Timeline.OpenDelayHere = mark => { _ = Latency.ShowMarkAsync(mark, fromTimeline: true); CurrentPage = "latency"; };
        Startup = new StartupViewModel(Reports) { OpenTimelineAt = OpenTimelineAt, RestartWithAdmin = StartAgentCommand };
        CloseUps = new CloseUpsViewModel(Settings, (cmd, arg) => _client.SendCommand(cmd, arg)) { RestartWithAdmin = StartAgentCommand, CanRestartAdmin = () => !StandardAccount };
        // One part each (1.23.0); the GPU page's driver line opens that driver inside Timeline.
        Gpu = new PartViewModel(Core.Parts.Part.Gpu, Reports, Live, Settings) { OpenDriver = OpenDriverInTimeline };
        Cpu = new PartViewModel(Core.Parts.Part.Cpu, Reports, Live, Settings);
        Gpu2 = new PartViewModel(Core.Parts.Part.Gpu, Reports, Live, Settings) { GpuIndex = 1, OpenMainGpu = () => CurrentPage = "gpu" };
        Network = new NetworkViewModel(Reports, Live, Settings);
        // An app row on the Network page opens that app on the Apps page, for the same period (its internet use is there).
        Network.OpenAppRequested += (exe, unit, anchor) =>
        {
            Apps.ShowFor(exe, unit, anchor);
            CurrentPage = "apps";
        };
        Widgets = new WidgetsViewModel(Settings, client, Live);
        Overlay = new OverlayViewModel(Settings, client, Live, Reports);
        Taskbar = new TaskbarViewModel(Settings, Live);
        Games = new GamesViewModel(Reports, Settings, Live, Overlay) { GoBackTo = page => CurrentPage = page, RestartWithAdmin = StartAgentCommand };
        Games.OpenLatency = (from, to) => OpenLatency(from: from, to: to, filter: Core.Drivers.LatencyFilter.InGames);
        Latency.OpenCloseUps = () => CurrentPage = "closeups";
        Games.OpenCloseUp = start => { CurrentPage = "closeups"; CloseUps.Show(start.ToString(System.Globalization.CultureInfo.InvariantCulture)); };
        Games.OpenCrash = OpenCrash;
        WhatsNew = new WhatsNewViewModel(Settings, Core.Updates.ReleaseFeed.Current, go: OpenFeature, factFor: FeatureFactAsync);
        SettingsPage = new SettingsViewModel(Settings, client, Reports) { SeeAllUpdatesCommand = WhatsNew.SeeAllCommand };
        Notices = new NoticesViewModel(Reports, Settings) { OpenSettings = () => { SettingsPage.Tab = "notifications"; CurrentPage = "settings"; } };
        Notices.Open = Navigate;
        _ = Notices.LoadAsync();
        Rewind = new global::Rigsight.Rewind.RewindViewModel(Reports, Settings);
        SettingsPage.Rewind = Rewind;
        Support = new SupportViewModel(Settings, Reports);
        // (A rewind watched to its end no longer asks for support: never on a day a big card showed, 2026-10-30.)
        Language = new LanguageViewModel(Settings);
        SettingsPage.Language = Language;
        Ask = new AskViewModel(Settings, Core.Ai.AiConversations.File)
        {
            OpenSettings = () => { SettingsPage.Tab = "ai"; CurrentPage = "settings"; }, OpenPage = page => CurrentPage = page,
            OpenShortcutSetting = () => { SettingsPage.Tab = "ai"; CurrentPage = "settings"; },
            // Today's lines, and yesterday's while the recap shows a day: what the new chat's starters are drawn from.
            Lines = () => Home.Today is null && Home.Recap is null ? null
                : new Core.Ai.StarterLines(Home.Today?.Insights ?? [], Home.Recap is { Range: Core.Reports.ReportRange.Day } recap ? recap.Insights : []),
        };
        Home.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(HomeViewModel.Today) or nameof(HomeViewModel.Recap)) Ask.LinesChanged(); };
        Crashes.Ask = Ask;
        // An answer's buttons: a page at the right spot, the agent started, the problem report copied, a closed app on the Timeline.
        Ask.OpenPageAt = OpenPageFromAnswer;
        // A drive scan's file named in an answer by its label: shown from the scan on this PC, its chip opening Storage.
        Controls.Md.FileOf = Services.DriveScans.FileAt;
        Controls.Md.OpenDrive = letter => OpenPageFromAnswer("storage", letter);
        Ask.StartAgent = () => StartAgentCommand.Execute(null);
        Ask.CopyReport = () => SettingsPage.CopyProblemReportCommand.Execute(null);
        Ask.SendAgent = (cmd, arg) => _client.SendCommand(cmd, arg);
        Ask.AgentRunning = () => IsConnected;
        // What to try's buttons (1.21.0): the same pages and agent, the saved "Tried it" days, and the memory test only
        // through an agent that runs as admin.
        TryActions.Settings = Settings;
        TryActions.OpenPage = OpenPageFromAnswer;
        TryActions.SendAgent = (cmd, arg) => _client.SendCommand(cmd, arg);
        TryActions.AgentIsAdmin = () => IsConnected && AgentIsAdmin;
        TryActions.StandardAccount = () => StandardAccount;
        // A widget, the overlay or the taskbar from an answer (board 7): the sensors by name, and whether RivaTuner runs.
        Ask.SetupSensors = () => AskViewModel.SensorsOf(Live);
        Ask.TrayReadings = () => AskViewModel.TrayOf(Live);
        Ask.RivaTuner = () => Overlay.RtssState;
        SettingsPage.Ai = new AiSettingsViewModel(Settings, Ask);
        // RigSight AI's plans: Settings › AI shows yours, the Plans screen covers the window, the Ask window offers one at a limit.
        Plans = new PlansViewModel(Ask);
        SettingsPage.Ai.Plans = Plans;
        Ask.Plans = Plans;
        // The look-ups that read what is on screen now: every reading, and the drives' health.
        Ask.ConfigureTools = tools => { tools.SensorsNow = AiLiveReadings.Sensors(Live); tools.DrivesNow = AiLiveReadings.Drives(Live); tools.DriveScan = DriveScans.Text; tools.DriveCleanup = DriveScans.CleanupText; tools.RivaTuner = () => Overlay.RtssState; tools.SensorName = id => Live.Resolve(id)?.DisplayName; tools.Recording = () => IsConnected; };
        Ask.PerQuestion = () => SettingsPage.Ai?.ModelPerQuestion;
        // The newest pack after an update, if it didn't come with it: tried once more where updates may reach GitHub.
        _ = Language.CheckAtStartAsync(mayCheck: Settings.Current.AutoUpdate && !RigsightPaths.IsTestInstance);
        Update = new UpdateViewModel(client, agentCanInstall: () => IsConnected && AgentIsAdmin,
            // On a PC that keeps Rigsight up to date for everyone, the PC's updater does it for an admin too: their own
            // install would close the other people's Rigsight and couldn't start it again.
            autoUpdate: () => Settings.Current.AutoUpdate && !MachineSetup.KeepUpdated,
            pcUpdates: () => MachineSetup.KeepUpdated, needsAdmin: () => StandardAccount && !MachineSetup.KeepUpdated,
            // "Update automatically" off: RigSight doesn't contact GitHub by itself (a PC kept up to date for everyone,
            // set by an admin, still looks: that's the PC's own updater's choice).
            checksOn: () => Settings.Current.AutoUpdate || MachineSetup.KeepUpdated);
        SettingsPage.Update = Update;
        // The installer ends this window without warning: an answer under way is let go of first, so RigSight AI gives it back.
        Update.Leaving = Ask.LetGo;
        foreach (var config in Settings.Current.CustomPages) CustomPages.Add(CreateCustomPage(config));
        Sidebar = new SidebarViewModel(Settings, page => CurrentPage = page, CustomPages);
        // A second GPU has a page of its own.
        Live.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LiveData.SystemSummary)) PartsFound(); };
        PartsFound();
        Notices.SaysChanged += () => Sidebar.SetSays(Notices.Says(DateTime.Now));
        AllPages = new AllPagesViewModel(Sidebar, Live, page => CurrentPage = page);
        // Ctrl+K finds pages too: what's typed in the Ask box lists the pages it names, above asking (approved mock-up 2026-11-24).
        Ask.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AskViewModel.BarDraft)) { OnPropertyChanged(nameof(BarPages)); OnPropertyChanged(nameof(HasBarPages)); } };
        Home.Sidebar = Sidebar;
        Presets = new PresetPickerViewModel(Live, preset => NewPage(preset));
        Export = new ExportViewModel(Reports, Settings, Live);
        PageExport = new PageExportViewModel(Reports, Settings, Live);
        // Your usual, from Home's PC health card. Without admin rights a few rows offer the sidebar card's restart (not on a
        // standard account, which can't give it).
        Usual = new UsualViewModel(Reports, () => AgentIsAdmin, () => !StandardAccount, page => CurrentPage = page, OpenGame, StartAgentCommand);
        Home.ShowUsual = () => _ = Usual.OpenAsync();
        Home.PrefetchUsual = Usual.Prefetch;
        SettingsPage.OpenExport = Export.Open;
        SettingsPage.Sidebar = Sidebar;
        SettingsPage.GetCustomPages = () => CustomPages.Select(p => new PageOption(p.NavKey, p.Name));
        // With its sensors counted by kind: a CPU listed with loads only is one read without its driver.
        SettingsPage.GetHardware = () => [.. Live.Hardware.Select(h => (h.Type,
            $"{h.Name} ({string.Join(", ", h.Sensors.GroupBy(s => s.Kind).Select(g => $"{g.Count()} {g.Key.ToString().ToLowerInvariant()}"))})"))];
        SettingsPage.GetReadings = () =>
        [
            $"CPU ({Live.CpuName}): temperature {Reading(Live.CpuTemp)}, load {Reading(Live.CpuLoad)}, power {Reading(Live.CpuPower)}, clock {Reading(Live.CpuClock)}",
            $"GPU ({Live.GpuName}): temperature {Reading(Live.GpuTemp)}, load {Reading(Live.GpuLoad)}, power {Reading(Live.GpuPower)}",
            $"Memory: in use {Reading(Live.RamLoad)}",
        ];

        // Open on the page the user picked (if it still exists).
        var start = Settings.Current.StartPage;
        if (BuiltInPages.Any(p => p.Key == start) || FindCustomPage(start) is not null) _currentPage = start;
        foreach (var page in CustomPages) page.IsSelected = page.NavKey == _currentPage;
        Sidebar.Select(_currentPage);

        Settings.Changed += () =>
        {
            ThemeManager.Apply(Settings.Current.Theme, Settings.Current.Accent, Settings.Current.KeepStatusColors,
                Settings.Current.DarkTheme, Settings.Current.LightTheme, Settings.Current.ThemeArt);
            Live.ApplySettings();
            Widgets.Refresh();
            Overlay.Refresh();
            SettingsPage.Refresh();
            Sidebar.Refresh();
            UpdateSettingsAttention();
            OnPropertyChanged(nameof(HistoryCard));
            // Repaired (or found fine): every page reads its history whole again. Only on that change: a page that hit
            // the damage before the agent's check confirmed it keeps its note.
            bool damaged = Settings.Current.HistoryFile is { Damaged: true } or { Outcome: "waiting" };
            if (_historyWasDamaged && !damaged) _unreadablePages.Clear();
            _historyWasDamaged = damaged;
            OnPropertyChanged(nameof(PageUnreadable));
        };
        Rigsight.Core.Data.HistoryRepair.DamageSeen += _ => NoteUnreadable();
        client.MessageReceived += OnMessage;
        client.ConnectionChanged += OnConnectionChanged;

        // Keep history-based pages fresh while open (the agent writes once a minute).
        _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _refresh.Tick += (_, _) =>
        {
            _ = RefreshTickAsync();
            Rewind.CheckWhileOpen();
            if (!RigsightPaths.IsTestInstance) _ = Update.CheckIfDueAsync(); // a new day while the window stayed open
        };
        // The end-to-end check asks a test copy for this refresh itself, so that it falls where it is measured.
        if (RigsightPaths.IsTestInstance && Environment.GetEnvironmentVariable("RIGSIGHT_REFRESH_ON_SIGNAL") == "1") RefreshOnSignal();
        else _refresh.Start();
        _ = FirstPageAsync();

        // An update already found or downloaded shows at once; GitHub is asked once the window has settled (at most once a day).
        _ = Update.ShowKnownAsync();
        var updateCheck = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        updateCheck.Tick += (_, _) =>
        {
            updateCheck.Stop();
            _ = Update.CheckIfDueAsync();
        };
        if (!RigsightPaths.IsTestInstance) updateCheck.Start(); // a test copy never looks for updates by itself

        // If the agent isn't connected a moment after startup, start it: at once when there's no agent at all, after
        // giving one that is running the time to answer.
        bool none = !RigsightPaths.IsTestInstance && !AgentLauncher.IsRunning();
        var launchCheck = new DispatcherTimer { Interval = TimeSpan.FromSeconds(none ? 0.3 : 2.5) };
        launchCheck.Tick += (_, _) =>
        {
            launchCheck.Stop();
            if (IsConnected) return;
            if (!RigsightPaths.IsTestInstance) StartAgent(); // the tests start their own agent
            else AgentPending = false;
        };
        launchCheck.Start();
        Tips = new FirstVisitTipsViewModel(Settings, () => PageCovered || Ask.IsOpen, () => Sidebar.PagesFloat);
        Welcome = new WelcomeViewModel(Sidebar, Settings, example => { if (example is not null) Ask.BarDraft = example; Ask.RequestBar(); }, Tips.WelcomeEnds);
        WatchAskBar();
        FollowAgent();
    }

    /// <summary>A new install's welcome, once (approved mock-up, 2026-10-30).</summary>
    public WelcomeViewModel Welcome { get; }

    /// <summary>A new install's tip the first time each page opens.</summary>
    public FirstVisitTipsViewModel Tips { get; }

    /// <summary>
    /// Whether a big card showed this start: the welcome, What's new (open or waiting in the title bar), or a rewind full
    /// screen. One big thing per start (2026-10-30): the others wait their turn, and the support card doesn't ask that day.
    /// </summary>
    public bool BigThisStart { get; private set; }

    /// <summary>A big card showed: the rest of this start stays quiet, and the support card doesn't ask today.</summary>
    public void MarkBig(string what)
    {
        BigThisStart = true;
        string today = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (Settings.Current.LastBigDay != today) Settings.Update(s => s.LastBigDay = today);
        Log.Write("start", $"{what} is this start's big card: the others wait");
    }

    /// <summary>
    /// Something came over the page or went: a tip goes while it's covered and shows once it's clear, and the admin
    /// prompt that waited for a card to close is asked for now.
    /// </summary>
    private void CoversChanged()
    {
        if (PageCovered) { Tips.Covered(); return; }
        Tips.Visit(CurrentPage);
        if (_elevationWaiting && IsConnected)
        {
            _elevationWaiting = false;
            Log.Write("agent", "No card over the window now: asking for admin rights");
            _client.SendCommand("restart-elevated");
        }
    }

    /// <summary>The admin prompt, held back while a card was over the window when the agent said hello.</summary>
    private bool _elevationWaiting;

    /// <summary>
    /// The title bar's ask box and its chats button: shown where Ask lives in the top bar and nothing covers the page
    /// (the person's audit, 2026-10-27: not over the update screen or Plans, nor while a box is open over the page, where
    /// it opened its panel on top of the box). Ask's own chat isn't a cover: there the box names the chat.
    /// </summary>
    public bool ShowAskBar => Ask.InTopBar && !PageCovered;

    /// <summary>A screen over the whole window (updating, Plans, Rewind) or a box over the page (What's new, Support, Export, ...).</summary>
    public bool PageCovered => Update.ShowOverlay || Plans.IsOpen || Plans.CancelOpen || Plans.SwitchOpen || Plans.BillingOpen || Rewind.IsOpen
        || WhatsNew.IsOpen || Support.IsOpen || Export.IsOpen || PageExport.IsOpen || Usual.IsOpen || Presets.IsOpen || Widgets.AddListOpen
        || SettingsPage.Ai.Editor.IsOpen || Processes.Question.IsOpen || Sidebar.AskPages;

    private void WatchAskBar()
    {
        void Watch(System.ComponentModel.INotifyPropertyChanged source, params string[] names) =>
            source.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is null || names.Contains(e.PropertyName)) { OnPropertyChanged(nameof(ShowAskBar)); OnPropertyChanged(nameof(PageCovered)); CoversChanged(); }
            };
        Watch(Ask, nameof(AskViewModel.InTopBar));
        Ask.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(AskViewModel.IsOpen)) return;
            if (Ask.IsOpen) Tips.Covered();
            else { Tips.Release(); Tips.Visit(CurrentPage); }
        };
        Watch(Update, nameof(UpdateViewModel.ShowOverlay));
        Watch(Plans, nameof(PlansViewModel.IsOpen), nameof(PlansViewModel.CancelOpen), nameof(PlansViewModel.SwitchOpen), nameof(PlansViewModel.BillingOpen));
        Watch(Rewind, nameof(Rewind.IsOpen));
        Watch(WhatsNew, nameof(WhatsNewViewModel.IsOpen));
        Watch(Support, nameof(SupportViewModel.IsOpen));
        Watch(Export, "IsOpen");
        Watch(PageExport, "IsOpen");
        Watch(Usual, nameof(UsualViewModel.IsOpen));
        Watch(Presets, "IsOpen");
        Watch(Widgets, nameof(WidgetsViewModel.AddListOpen));
        Watch(SettingsPage.Ai.Editor, "IsOpen");
        Watch(Processes.Question, "IsOpen");
        Watch(Sidebar, nameof(SidebarViewModel.AskPages));
    }

    /// <summary>A What's new feature's "Open" button: its page.</summary>
    private void OpenFeature(string page)
    {
        // "ask": the top bar's box, on its first-question step for someone new (1.0.0).
        if (page == "ask") { Ask.RequestBar(); return; }
        // "settings:rewind": a Settings tab of its own.
        if (page.StartsWith("settings:", StringComparison.Ordinal)) { SettingsPage.Tab = page["settings:".Length..]; page = "settings"; }
        CurrentPage = page;
    }

    /// <summary>What a new feature's page already holds for this PC, for its What's new ("31 changes already found…").</summary>
    private async Task<string?> FeatureFactAsync(string page)
    {
        if (page == "ask")
        {
            var start = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            int crashes = (await Reports.CrashesAsync(start, DateTime.Now))?.Count ?? 0;
            return crashes switch
            {
                0 => null,
                1 => Lang.T("Ask about the crash on this PC this month."),
                _ => Lang.T($"Ask about the {crashes} crashes on this PC this month."),
            };
        }
        if (page != "timeline" || await Reports.TimelineAsync() is not { Changes.Count: > 0 } data) return null;
        var first = data.Changes.Min(c => c.Time);
        int count = data.Changes.Count;
        return count == 1
            ? Lang.T($"1 change already found on this PC, back to {first:MMMM yyyy}.")
            : Lang.T($"{count:N0} changes already found on this PC, back to {first:MMMM yyyy}.");
    }

    public SettingsModel Settings { get; }
    public ReportService Reports { get; }
    public LiveData Live { get; }
    public HomeViewModel Home { get; }
    public ReportsViewModel ReportsPage { get; }
    public AppsViewModel Apps { get; }
    public GamesViewModel Games { get; }
    public CrashesViewModel Crashes { get; }
    public TimelineViewModel Timeline { get; }
    /// <summary>
    /// Opens what a day's big changes made better or worse, on the Timeline (from Home, Reports, Crashes): the same page
    /// wherever it was clicked.
    /// </summary>
    private async void OpenChange(DateTime day)
    {
        // The change is read and opened first, then the page shown: shown first, the Timeline's list flashed up for a
        // moment before the change opened over it (as a crash opened from another page did).
        await Timeline.LoadAsync(onlyIfChanged: true);
        bool opened = Timeline.OpenChange(day);
        CurrentPage = "timeline";
        if (!opened) Timeline.JumpTo(day);
    }
    public MemoryViewModel Memory { get; }
    public ProcessesViewModel Processes { get; }
    public StorageViewModel Storage { get; }
    public FansViewModel Fans { get; }
    public PowerViewModel Power { get; }
    public LatencyViewModel Latency { get; }
    public StartupViewModel Startup { get; }
    public CloseUpsViewModel CloseUps { get; }
    public PartViewModel Gpu { get; }
    public PartViewModel Cpu { get; }

    /// <summary>The second GPU's page, on a PC with one.</summary>
    public PartViewModel Gpu2 { get; }

    private void PartsFound() => Sidebar.SetSecondGpu(Live.Gpus.ElementAtOrDefault(1)?.Name);


    /// <summary>Opens one driver inside Timeline (the GPU page's "Every version"): the one-driver view of 1.22.0.</summary>
    private async void OpenDriverInTimeline(string key)
    {
        await Timeline.LoadAsync(onlyIfChanged: true);
        if (!Timeline.OpenDriver(key)) Core.Log.Write("gpu", $"Expected the graphics driver {key} in the driver history, found none");
        CurrentPage = "timeline";
    }

    /// <summary>Opens the Timeline at a day (the Start-up page's change lines and "N more on Timeline").</summary>
    private async void OpenTimelineAt(DateTime day)
    {
        await Timeline.LoadAsync(onlyIfChanged: true);
        CurrentPage = "timeline";
        Timeline.JumpTo(day);
    }

    /// <summary>
    /// Tells the agent whether the Latency page is on screen (issue #15): while it is, the app wake-up check runs 64 times a
    /// second and each tick carries the live view. Minimised counts as closed.
    /// </summary>
    public void LatencyShown(bool windowShown)
    {
        bool open = windowShown && CurrentPage == "latency";
        if (open == _latencyOpen) return;
        _latencyOpen = open;
        _client.SendCommand("latency-page", open ? "open" : "closed");
        // Drivers right now starts again from its spinner next time, never from what it showed before (1.23.0).
        if (!open) Latency.LiveClosed();
        else Latency.LiveOpened();
    }

    private bool _latencyOpen, _windowShown = true;

    /// <summary>The GPU and CPU pages follow the live readings only while on screen (minimised counts as closed).</summary>
    private void PartsShown(bool windowShown)
    {
        // Set while the shell is being made, before the pages are.
        Storage?.SetLive(windowShown && CurrentPage == "storage");
        Gpu?.SetLive(windowShown && CurrentPage == "gpu");
        Cpu?.SetLive(windowShown && CurrentPage == "cpu");
        Gpu2?.SetLive(windowShown && CurrentPage == SidebarViewModel.SecondGpuKey);
    }

    /// <summary>The window was minimised or brought back.</summary>
    public void WindowShown(bool shown)
    {
        _windowShown = shown;
        LatencyShown(shown);
        PartsShown(shown);
    }

    /// <summary>Opens a driver on the Latency page (the taskbar's Driver delay, a game play's stutter line).</summary>
    public void OpenLatency(string driver = "", DateTime? from = null, DateTime? to = null, Core.Drivers.LatencyFilter? filter = null)
    {
        CurrentPage = "latency";
        _ = Latency.ShowDriverAsync(driver, from, to, filter);
    }
    public NetworkViewModel Network { get; }
    public WidgetsViewModel Widgets { get; }
    public OverlayViewModel Overlay { get; }
    public TaskbarViewModel Taskbar { get; }
    public WhatsNewViewModel WhatsNew { get; }
    /// <summary>The bell in the title bar and its list of the last 30 days' notifications.</summary>
    public NoticesViewModel Notices { get; }
    public SupportViewModel Support { get; }

    /// <summary>Rewind: the full screen when one is ready, watching, Share, and Settings → Rewind's list.</summary>
    public global::Rigsight.Rewind.RewindViewModel Rewind { get; }
    public SettingsViewModel SettingsPage { get; }
    public LanguageViewModel Language { get; }
    /// <summary>The Ask window over every page, and its button in the top bar or the sidebar.</summary>
    public AskViewModel Ask { get; }

    /// <summary>The pages what's typed in the Ask box names (at most four): a press opens one; Enter still asks.</summary>
    public IReadOnlyList<NavEntry> BarPages => Sidebar.Find(Ask.BarDraft);
    public bool HasBarPages => BarPages.Count > 0;

    public PlansViewModel Plans { get; }
    public UpdateViewModel Update { get; }
    public SidebarViewModel Sidebar { get; }

    /// <summary>All pages, fixed above Settings in the sidebar (approved mock-up 2026-11-24).</summary>
    public AllPagesViewModel AllPages { get; }

    /// <summary>"New dashboard": pick a preset or a blank page.</summary>
    public PresetPickerViewModel Presets { get; }
    /// <summary>The Export box over the window, opened from Settings.</summary>
    public ExportViewModel Export { get; }

    /// <summary>A page's own Export box, opened from its Export button (see <see cref="PageExports"/>).</summary>
    public PageExportViewModel PageExport { get; }
    public UsualViewModel Usual { get; }

    /// <summary>The page's Export button: its own box, set to what the page shows.</summary>
    [RelayCommand]
    private void ExportPage()
    {
        if (PageExports.For(this, CurrentPage) is { } spec) PageExport.Open(spec);
    }

    /// <summary>Pages the user built ("Dashboards" in the sidebar).</summary>
    public ObservableCollection<CustomPageViewModel> CustomPages { get; } = [];

    /// <summary>Raised with a page's navigation key after it was deleted, so its view can be dropped.</summary>
    public event Action<string>? CustomPageDeleted;

    public CustomPageViewModel? FindCustomPage(string key) => CustomPages.FirstOrDefault(p => p.NavKey == key);

    private CustomPageViewModel CreateCustomPage(CustomPageConfig config) =>
        new(config, Settings, Live, Home, Crashes, open: p => CurrentPage = p.NavKey, delete: DeleteCustomPage, net: NetToday);

    /// <summary>The internet right now and today, shared by every dashboard's internet tiles.</summary>
    public NetTodayViewModel NetToday => _netToday ??= new NetTodayViewModel(Reports, Live);
    private NetTodayViewModel? _netToday;

    /// <summary>A new dashboard from a preset (named after it; a blank one is "Dashboard"), or with the starter tiles when none is given.</summary>
    [RelayCommand]
    private void NewPage(Models.DashboardPreset? preset)
    {
        var names = CustomPages.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string first = preset is null || preset == Models.DashboardPresets.Blank ? Lang.T("Dashboard") : preset.Name;
        string name = first;
        for (int i = 2; names.Contains(name); i++) name = $"{first} {i}";

        var page = CreateCustomPage(new CustomPageConfig { Name = name, Grid = CustomPageConfig.CurrentGrid });
        CustomPages.Add(page);
        if (preset is null) page.AddStarterTiles();
        else page.AddTiles(Models.DashboardPresets.TilesFor(preset, Presets.Available));
        page.IsEditing = preset is null || preset == Models.DashboardPresets.Blank; // a preset is ready as it is
        CurrentPage = page.NavKey;
    }

    /// <summary>Asks before a dashboard is deleted (the tests answer for the user).</summary>
    internal Func<CustomPageViewModel, bool> ConfirmDelete { get; set; } = page =>
        MessageBox.Show(Lang.T($"Delete the dashboard \"{page.Name}\"? Its tiles are removed; your history isn't affected."),
            Lang.T("Delete dashboard"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void DeleteCustomPage(CustomPageViewModel page)
    {
        if (!ConfirmDelete(page)) return;

        Settings.Update(s =>
        {
            s.CustomPages.RemoveAll(p => p.Id == page.Id);
            if (s.StartPage == page.NavKey) s.StartPage = "home";
        });
        CustomPages.Remove(page);
        page.Dispose();
        if (CurrentPage == page.NavKey) CurrentPage = "home";
        CustomPageDeleted?.Invoke(page.NavKey);
    }

    private string _currentPage = "home";

    /// <summary>
    /// The page on screen, by its key. One of 1.24's pages that held others (see <see cref="OldPages"/>) opens one of those.
    /// </summary>
    public string CurrentPage
    {
        get => _currentPage;
        set
        {
            value = Sidebar?.Resolve(value) ?? value;
            if (SetProperty(ref _currentPage, value)) OnCurrentPageChanged(value);
        }
    }

    /// <summary>Pages that can be chosen as the start page (besides dashboards).</summary>
    public static readonly IReadOnlyList<PageOption> BuiltInPages =
    [
        new("home", Lang.T("Home")), new("reports", Lang.T("Reports")), new("apps", Lang.T("Apps")), new("processes", Lang.T("Processes")), new("crashes", Lang.T("Crashes")), new("timeline", Lang.T("Timeline")),
        new("temperatures", Lang.T("Temperatures")), new("power", Lang.T("Power")), new("fans", Lang.T("Fans")), new("memory", Lang.T("Memory")), new("storage", Lang.T("Storage")), new("network", Lang.T("Network")), new("sensors", Lang.T("All sensors")),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAgentWarning), nameof(ShowAgentStarting), nameof(AgentHint), nameof(AgentButtonText), nameof(AgentOutOfDate), nameof(ShowStandardNote))]
    private bool _isConnected;

    /// <summary>
    /// The agent is on its way: the window has just opened, the agent is being started, or it went a moment ago and may
    /// be straight back (it starts again by itself after a graphics driver changes). Nothing to warn about yet: the
    /// sidebar used to say "not running" with a Start button the moment the window opened, then "Starting…" with the
    /// button still there.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAgentWarning), nameof(ShowAgentStarting))]
    private bool _agentPending = true;

    /// <summary>No agent after all (it didn't start, or went and stayed away): the boxes waiting for its readings stop saying so.</summary>
    partial void OnAgentPendingChanged(bool value)
    {
        if (!value && !IsConnected) Live.StopWaiting();
    }

    /// <summary>How long a connected agent is given to send its first readings before the boxes stop saying they're loading.</summary>
    private static readonly TimeSpan FirstReadings = TimeSpan.FromSeconds(10);
    private DispatcherTimer? _waitTimer;

    /// <summary>How long an agent that went is given to come back before the sidebar says it isn't running.</summary>
    private static readonly TimeSpan AgentGrace = TimeSpan.FromSeconds(5);
    private DispatcherTimer? _graceTimer;

    /// <summary>The agent that went a moment ago hasn't come back (and nothing is starting it): say so.</summary>
    internal void EndAgentGrace()
    {
        _graceTimer?.Stop();
        if (!IsConnected && string.IsNullOrEmpty(AgentStatus)) AgentPending = false;
    }

    /// <summary>
    /// The running agent's version when it isn't this window's (null: the same, or not known). An update that couldn't
    /// replace a running agent leaves the old one answering a newer window: what the newer one added arrives empty, and
    /// pages looked blank with nothing to say why.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAgentWarning), nameof(AgentHint), nameof(AgentButtonText), nameof(AgentOutOfDate), nameof(ShowStandardNote))]
    private string? _otherAgentVersion;

    public bool AgentOutOfDate => IsConnected && OtherAgentVersion is not null;

    private static readonly string AppVersion = typeof(ShellViewModel).Assembly.GetName().Version?.ToString(3) ?? "";

    /// <summary>The agent's version if it differs from the app's. A test copy pairs with whatever agent the test gives it.</summary>
    internal static string? OtherVersion(string? agent, string app, bool testCopy) =>
        testCopy || string.IsNullOrWhiteSpace(agent) || agent == app ? null : agent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAgentWarning), nameof(AgentHint), nameof(AgentButtonText))]
    private bool _agentIsAdmin = true;

    /// <summary>Progress of the last start attempt; empty when there is nothing to report.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AgentHint), nameof(ShowAgentStarting))]
    private string _agentStatus = "";

    /// <summary>The agent runs under a standard account: no admin rights and nobody to ask for them, so no warning either.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAgentWarning), nameof(ShowStandardNote))]
    private bool _standardAccount;

    // Opened, or shown in a window that has since been closed: the note has been seen and never comes back.
    private bool _standardNoteShown;

    /// <summary>
    /// On a standard account, once: a plain note that some readings are off, leading to Settings' "Admin rights" tab.
    /// </summary>
    public bool ShowStandardNote
    {
        get
        {
            bool show = IsConnected && StandardAccount && !AgentOutOfDate && !Settings.Current.StandardNoteSeen;
            _standardNoteShown |= show;
            return show;
        }
    }

    /// <summary>The note's button: Settings, on the tab that says what is off; the note has done its job.</summary>
    [RelayCommand]
    private void OpenAdminRights()
    {
        StandardNoteSeen();
        SettingsPage.Tab = "admin";
        CurrentPage = "settings";
    }

    /// <summary>The window is closing: a note that was on show in it has been seen.</summary>
    public void WindowClosing()
    {
        if (_standardNoteShown) StandardNoteSeen();
        Sidebar.KeepPlaces();
    }

    private void StandardNoteSeen()
    {
        if (Settings.Current.StandardNoteSeen) return;
        Settings.Update(s => s.StandardNoteSeen = true);
        OnPropertyChanged(nameof(ShowStandardNote));
    }

    public bool ShowAgentWarning => IsConnected ? (!AgentIsAdmin && !StandardAccount) || AgentOutOfDate : !AgentPending;

    partial void OnIsConnectedChanged(bool value) => Live.AgentWithoutAdmin = value && !AgentIsAdmin && !StandardAccount;
    partial void OnAgentIsAdminChanged(bool value) => Live.AgentWithoutAdmin = IsConnected && !value && !StandardAccount;

    /// <summary>The agent is being started: a quiet line saying so, with no button to press meanwhile.</summary>
    public bool ShowAgentStarting => !IsConnected && AgentPending && !string.IsNullOrEmpty(AgentStatus);

    public string AgentHint =>
        !string.IsNullOrEmpty(AgentStatus) ? AgentStatus
        : AgentOutOfDate ? Lang.T($"It's version {OtherAgentVersion} and this window is {AppVersion}. Restart it so they match.")
        : IsConnected ? Lang.T("CPU temperatures, fans and voltages need admin rights.")
        : AgentCrashing is { } crashed ? AgentWords.CardText(crashed, DateTime.Now)
        : Lang.T("Tracking and some sensors need it.");

    public string AgentButtonText => !IsConnected ? Lang.T("Start agent") : AgentOutOfDate ? Lang.T("Restart agent") : Lang.T("Restart with admin");

    /// <summary>Raised when the agent asks the app to come to the front.</summary>
    public event Action? ActivateRequested;

    private void OnCurrentPageChanged(string value)
    {
        Notices.IsOpen = false;
        Widgets.AddListOpen = false;
        Tips?.Visit(value);
        OnPropertyChanged(nameof(PageUnreadable));
        Games.IsShown = value == "games";
        if (value != "settings") SettingsPage.Ai?.ClosePickers();
        else if (SettingsPage.IsAi) SettingsPage.Ai?.Shown();
        foreach (var page in CustomPages) page.IsSelected = page.NavKey == value;
        Sidebar.Select(value);
        AllPages.IsShown = value == SidebarViewModel.AllPagesKey;
        LatencyShown(_windowShown);
        PartsShown(_windowShown);
        _ = RefreshCurrentPageAsync();
    }

    /// <summary>
    /// A dot on Settings in the sidebar while something there still needs the user. Opening Settings doesn't clear it:
    /// dealing with the notice does (see <see cref="SettingsViewModel.SensorsNeedAttention"/>).
    /// </summary>
    [ObservableProperty] private bool _settingsNeedAttention;

    private void UpdateSettingsAttention() => SettingsNeedAttention = SettingsPage.SensorsNeedAttention;

    /// <summary>For the copied logs: a reading's figure, "none" for a sensor that gives nothing, "no sensor" where there isn't one.</summary>
    internal static string Reading(Models.SensorItem? sensor) => sensor is null ? "no sensor" : sensor.Value is null ? "none" : sensor.FormattedValue;

    /// <summary>The page the window opens on, read for the first time; how long opening took goes into the log.</summary>
    private async Task FirstPageAsync()
    {
        string page = CurrentPage;
        await RefreshCurrentPageAsync();
        // Drawn with what it read: everything queued above idle, layout and rendering included, has run by then.
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        OpeningTime.PageFilled(page);
    }

    /// <summary>When a page was last read on a visit, for <see cref="ReadRecently"/>.</summary>
    private readonly Dictionary<string, DateTime> _visitRead = [];

    /// <summary>
    /// True when the page was read on a visit less than a minute ago and still holds it: it's left as it is. Otherwise
    /// notes now as its time, for the next visit.
    /// </summary>
    internal bool ReadRecently(string page, bool loaded)
    {
        var now = DateTime.UtcNow;
        if (loaded && _visitRead.TryGetValue(page, out var at) && now - at < TimeSpan.FromMinutes(1) && now >= at) return true;
        _visitRead[page] = now;
        return false;
    }

    public async Task RefreshCurrentPageAsync()
    {
        switch (CurrentPage)
        {
            case "home": await Home.RefreshAsync(); break;
            case "reports": await ReportsPage.LoadAsync(); break;
            case "apps": await Apps.LoadAsync(); break;
            case "games": await Games.LoadAsync(); break;
            // Coming back: rebuilt only if the crashes changed (rebuilding its cards froze the window for a quarter second).
            case "crashes": await Crashes.LoadAsync(onlyIfChanged: Crashes.Loaded); break;
            case "timeline": await Timeline.LoadAsync(); break;
            case "memory": await Memory.RefreshAsync(); break;
            case "storage": await Storage.ShownAsync(); break;
            case "temperatures": await LoadTemperatureHistoryAsync(); break;
            case "fans": await Fans.RefreshAsync(); break;
            case "power": await Power.RefreshAsync(); break;
            // Opened again within a minute: what they show is as fresh as their own refresh keeps it while open (Latency and
            // Start-up every fifth minute, Close-ups at each save), so they stay as they are. Re-reading and rebuilding
            // them on every visit made going back and forth between Problems' pages freeze for a moment each time (1.29.1).
            case "latency":
                Latency.NoAdmin = IsConnected && !AgentIsAdmin;
                if (!ReadRecently("latency", Latency.Loaded)) await Latency.RefreshAsync();
                break;
            case "startup":
                Startup.NoAdmin = IsConnected && !AgentIsAdmin;
                if (!ReadRecently("startup", Startup.Loaded)) await Startup.RefreshAsync();
                break;
            case "closeups": if (!ReadRecently("closeups", CloseUps.Loaded)) await CloseUps.LoadAsync(); break;
            case "gpu": await Gpu.RefreshAsync(); break;
            case "cpu": await Cpu.RefreshAsync(); break;
            case SidebarViewModel.AllPagesKey: AllPages.RefreshFigures(); break;
            case "network": await Network.RefreshAsync(); break;
            case "widgets": Widgets.RequestPreviews(); break;
            case "overlay":
                Overlay.LoadSensors();
                Overlay.RequestPreview();
                Overlay.RequestStatus();
                break;
            case "settings":
                SettingsPage.Refresh();
                await SettingsPage.LoadKnownAppsAsync();
                break;
            default:
                if (FindCustomPage(CurrentPage) is { } custom)
                {
                    await custom.RefreshAsync();
                    await LoadTemperatureHistoryAsync(); // for a temperature chart tile's longer windows
                }
                break;
        }
    }

    /// <summary>A test copy only: the minute's refresh whenever its signal is set, in place of the clock.</summary>
    private void RefreshOnSignal()
    {
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Rigsight.App.Refresh" + RigsightPaths.InstanceSuffix);
        new Thread(() =>
        {
            while (signal.WaitOne()) dispatcher.InvokeAsync(() => _ = RefreshTickAsync());
        })
        { IsBackground = true, Name = "RefreshOnSignal" }.Start();
    }

    private bool _ticking;
    private int _tickCount;

    /// <summary>
    /// The once-a-minute refresh of the page on screen. Only data that can still change is re-read (periods that
    /// include now), nothing while the window is minimized or hidden, and in ways that keep what you're looking
    /// at in place (scroll position, selection, expanded cards). Settings, widget and overlay pages don't show
    /// history, so they aren't refreshed.
    /// </summary>
    private async Task RefreshTickAsync()
    {
        if (_ticking || Application.Current?.MainWindow is not { IsVisible: true, WindowState: not WindowState.Minimized }) return;
        _ticking = true;
        _tickCount++;
        try
        {
            CheckNewDay();
            switch (CurrentPage)
            {
                case "home": await Home.RefreshAsync(); break;
                case "reports": if (ReportsPage.IncludesNow) await ReportsPage.LoadAsync(live: true); break;
                case "apps": if (Apps.IncludesToday) await Apps.LoadAsync(live: true); break;
                // A play ending or a game installed shows within two minutes; a game starting or closing within seconds by itself.
                case "games": if (_tickCount % 2 == 0) await Games.LoadAsync(); break;
                case "crashes": if (Crashes.IncludesToday) await Crashes.LoadAsync(onlyIfChanged: true); break;
                case "timeline": await Timeline.LoadAsync(onlyIfChanged: true); break;
                case "memory": await Memory.RefreshAsync(); break;
                // Free space changes slowly: every five minutes is plenty.
                case "storage": if (_tickCount % 5 == 0) await Storage.RefreshAsync(); break;
                // A day moves each minute; a week or a month is read again every five (all of its minutes, every time).
                case "fans": if (Fans.IsDay || _tickCount % 5 == 0) await Fans.RefreshAsync(); break;
                // A period that includes today grows by the minute; read again every 5th one (the totals move slowly).
                case "power": if (Power.IncludesToday && _tickCount % 5 == 0) await Power.RefreshAsync(); break;
                // The live part comes with each tick; the period's figures move slowly: read again every 5th minute.
                case "latency": if (Latency.IncludesToday && Latency.IsListShown && _tickCount % 5 == 0) await Latency.RefreshAsync(); break;
                // Starts come a few a day, and Windows' record of one minutes after it: every 5th minute is plenty.
                case "startup": if (Startup.IncludesToday && _tickCount % 5 == 0) await Startup.RefreshAsync(); break;
                // The live part comes each second; the period's bars move slowly: read again every 5th minute.
                case "gpu": if (Gpu.IncludesToday && _tickCount % 5 == 0) await Gpu.RefreshAsync(); break;
                case "cpu": if (Cpu.IncludesToday && _tickCount % 5 == 0) await Cpu.RefreshAsync(); break;
                case SidebarViewModel.AllPagesKey: AllPages.RefreshFigures(); break;
                case "network": await Network.RefreshAsync(); break;
                case "temperatures": if (ChartDueNow) await LoadTemperatureHistoryAsync(); break;
                default:
                    if (FindCustomPage(CurrentPage) is { } custom)
                    {
                        await custom.RefreshAsync();
                        if (ChartDueNow) await LoadTemperatureHistoryAsync();
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            Core.Log.Error("refresh", ex);
        }
        finally
        {
            _ticking = false;
        }
    }

    /// <summary>The window is back from the taskbar: what it shows is as old as when it was put away, so it's read now.</summary>
    public Task RefreshOnRestoreAsync() => RefreshTickAsync();

    private DateTime _today = DateTime.Today;

    /// <summary>
    /// Midnight passed with the window open: every page with a date picker took "today" when it was made. A page on
    /// today (or this week, month, year) moves to the new day; one on an earlier period stays there, in the new day's
    /// words. Pages not on screen too, so going to one doesn't find it a day behind.
    /// </summary>
    internal void CheckNewDay()
    {
        var was = _today;
        if (DateTime.Today == was) return;
        _today = DateTime.Today;
        ReportsPage.NewDay(was);
        Apps.NewDay(was);
        Crashes.NewDay(was);
        Fans.NewDay(was);
        Power.NewDay(was);
        Latency.NewDay(was);
        Startup.NewDay(was);
        Gpu.NewDay(was);
        Cpu.NewDay(was);
        Gpu2.NewDay(was);
        Network.NewDay(was);
        Live.NewDay(was);
        Controls.PeriodPicker.OnDayChanged();
    }

    /// <summary>An earlier day, 7 days, month or custom range on the temperature chart never changes; anything else includes now.</summary>
    private bool ChartShowsNow => !(Live.IsChartPaged && Live.ChartPeriod.To <= DateTime.Now);

    /// <summary>
    /// Whether this minute's tick reads the chart's history again. Minutes: every minute. A week or a month of hours
    /// only gains a little in its last hour, and reading it adds up to 45,000 minutes: every five minutes. A year of
    /// days adds up every minute of the year (0.14 s for a year of evenings, 0.9 s for a PC that never sleeps, measured):
    /// every half hour. Changing the range or the period always reads at once.
    /// </summary>
    private bool ChartDueNow => ChartShowsNow && (!Live.IsChartLong || _tickCount % (Live.ChartStepSeconds == 86400 ? 30 : 5) == 0);

    private int _historyLoad;

    /// <summary>
    /// Minute history for the temperature chart: the last 24 hours (1-hour to 24-hour windows, and today),
    /// or the whole of an earlier day picked in day mode; for a week or a month, its hours instead.
    /// </summary>
    private async Task LoadTemperatureHistoryAsync()
    {
        int id = ++_historyLoad;
        Live.ChartHistoryStart ??= await Reports.FirstMinuteDayAsync();
        long now = Core.Data.TimeUtil.NowUnix();
        var day = Live.ChartDay;
        var (from, to) = Live.IsChartDay && day < DateTime.Today
            ? (Core.Data.TimeUtil.ToUnix(day), Core.Data.TimeUtil.ToUnix(day.AddDays(1)))
            : (now - 24 * 3600, now + 60);
        int window = Live.ChartWindowSeconds;
        var (periodFrom, periodTo) = Live.ChartPeriod;
        var (customFrom, customTo) = (Live.ChartCustomFrom, Live.ChartCustomTo);
        long periodEnd = Math.Min(Core.Data.TimeUtil.ToUnix(periodTo), now + 60);
        var minutes = Live.IsChartLong
            ? await Reports.TempHoursAsync(Core.Data.TimeUtil.ToUnix(periodFrom), periodEnd, byDay: Live.ChartStepSeconds == 86400)
            : Live.IsChartFixed ? await Reports.MinutesAsync(Core.Data.TimeUtil.ToUnix(periodFrom), periodEnd)
            : await Reports.MinutesAsync(from, to);
        // The apps by id, for the graph's hover to name what was in front (a few hundred rows, read with the minutes).
        if (minutes is { Count: > 0 })
            Live.AppsById = await Reports.QueryAsync((db, settings) =>
            {
                var apps = db.LoadApps().ToDictionary(a => a.Id);
                return (IReadOnlyDictionary<long, (string Name, string? Path, bool IsGame)>)apps.ToDictionary(kv => kv.Key, kv => (
                    Core.Reports.ReportBuilder.NameOf(apps, settings, kv.Key), kv.Value.Path,
                    Core.Reports.ReportBuilder.CategoryOf(apps, settings, kv.Key) == Core.Settings.AppCategory.Game));
            }) ?? Live.AppsById;
        // Not if the range was changed again while this was read (the next load is on its way).
        if (id == _historyLoad && minutes is not null && window == Live.ChartWindowSeconds && day == Live.ChartDay
            && customFrom == Live.ChartCustomFrom && customTo == Live.ChartCustomTo) Live.LoadMinuteHistory(minutes, Live.ChartStepSeconds);
        // A past period with nothing: why, said on the graph (the PC was off, asleep…), as the other pages say it.
        string? emptyWhy = null;
        if (minutes is { Count: 0 } && (Live.IsChartFixed || day < DateTime.Today))
        {
            var (ef, et) = Live.IsChartFixed ? (periodFrom, periodTo) : (day, day.AddDays(1));
            string when = window == Core.Reports.ChartRange.Custom ? Controls.PeriodPicker.Words(Core.Reports.ReportRange.Custom, day)
                : Live.IsChartFixed ? Core.Reports.ChartRange.Words(window, day, DateTime.Today) : Controls.PeriodPicker.Words(Core.Reports.ReportRange.Day, day);
            emptyWhy = await Reports.EmptyWhyAsync(ef, et, when);
        }
        if (id == _historyLoad) Live.ChartEmptyText = emptyWhy;
        // Its gaps to the minute, and why each is one, from Windows' own log; then a long range's points, which say them too.
        if (id == _historyLoad)
        {
            var (gapsFrom, gapsTo) = Live.IsChartFixed ? (Core.Data.TimeUtil.ToUnix(periodFrom), periodEnd) : (from, to);
            var power = await Task.Run(() => Core.Stability.CrashLogReader.ReadPower(Core.Data.TimeUtil.FromUnix(gapsFrom).AddDays(-2)));
            var gaps = Core.Stability.PowerLog.Gaps(await Reports.RecordGapsAsync(gapsFrom, gapsTo) ?? [], power);
            if (id == _historyLoad) Live.LoadGaps(gaps);
            int days = Live.ChartPointDays;
            if (id == _historyLoad && days > 0 && await Reports.HeatPointsAsync(periodFrom, Core.Data.TimeUtil.FromUnix(periodEnd), days, gaps, Live.AppsById ?? new Dictionary<long, (string, string?, bool)>()) is { } points
                && id == _historyLoad) Live.LoadPoints(points, days, periodFrom, periodTo);
            // A week or two of hours: what was in front is in the minutes.
            else if (id == _historyLoad && days == 0 && Live.IsChartLong && await Reports.MinutesAsync(gapsFrom, gapsTo) is { } ofWeek && id == _historyLoad) Live.LoadWeekMinutes(ofWeek);
        }
        // A zoom up to now gains its newest points too.
        if (id == _historyLoad && Live.ChartDetail is { } detail && detail.To > DateTime.Now.AddMinutes(-2)) await LoadZoomHistoryAsync();
        // The usual at rest and with a game in front, for the history's hover and a chip hot while doing little (1.24).
        if (id == _historyLoad && CurrentPage == "temperatures" && await Reports.HeatUsualAsync(Live.CpuName, Live.GpuName) is { } usual) Live.LoadHeatUsual(usual);
        if (id == _historyLoad && CurrentPage == "temperatures" && await Reports.CoolingWearAsync() is { } cooling) Live.LoadCooling(cooling.Cpu, cooling.Gpu);
        if (id == _historyLoad && CurrentPage == "temperatures" && await Reports.HeatWeekAsync(DateTime.Today) is { } week) Live.HeatWeek = Models.Kept.Or(Live.HeatWeek, week);
    }

    private int _zoomLoad;

    /// <summary>
    /// A zoom into the temperature graph short enough for finer points than its range's (2 days or less of the last 7
    /// days or 30 from minutes, a stretch of 12 months from hours): read for that stretch alone.
    /// </summary>
    private async Task LoadZoomHistoryAsync()
    {
        int id = ++_zoomLoad;
        if (Live.ChartDetail is not { } detail) return;
        long from = Core.Data.TimeUtil.ToUnix(detail.From), to = Math.Min(Core.Data.TimeUtil.ToUnix(detail.To), Core.Data.TimeUtil.NowUnix() + 60);
        var minutes = detail.Step == 60 ? await Reports.MinutesAsync(from, to) : await Reports.TempHoursAsync(from, to, byDay: detail.Step == 86400);
        if (id == _zoomLoad && minutes is not null && Live.ChartDetail == detail) Live.LoadZoomHistory(minutes, detail);
    }

    private static RecapPeriod? RecapPeriodOf(string? arg) => arg switch
    {
        "last-week" => RecapPeriod.LastWeek,
        "last-month" => RecapPeriod.LastMonth,
        "last-year" => RecapPeriod.LastYear,
        _ => null,
    };

    /// <summary>
    /// Opens the crash that happened at <paramref name="time"/> as its own case on the Crashes page. The case is read
    /// first and the page shown after (shown first, the list or the last case flashed for a second while it was read),
    /// and its back button goes back to the page it was opened from, by that page's name.
    /// </summary>
    private async void OpenCrash(DateTime time)
    {
        string from = CurrentPage;
        await Crashes.ShowCrashAsync(time, from is "crashes" or "" ? null : (from, PageName(from)));
        CurrentPage = "crashes";
    }

    /// <summary>
    /// Opens where a line of Home leads (see InsightLinks), on the days the line speaks of: what moved against the usual
    /// opens the report of those days at its "Against your usual" card, problems open Crashes on those days; the rest
    /// open their page.
    /// </summary>
    private void OpenPage(HomeOpen open)
    {
        switch (open.Opens)
        {
            case Core.Reports.InsightOpens.Usual:
                ReportsPage.ShowUsual(open.Range, open.From, open.To);
                CurrentPage = "reports";
                break;
            case Core.Reports.InsightOpens.Crashes:
                Crashes.ShowDays(open.From, open.To.AddTicks(-1), open.PcOnly);
                CurrentPage = "crashes";
                break;
            case Core.Reports.InsightOpens.Temperatures: CurrentPage = "temperatures"; break;
            case Core.Reports.InsightOpens.Fans: CurrentPage = "fans"; break;
            case Core.Reports.InsightOpens.Network: CurrentPage = "network"; break;
            case Core.Reports.InsightOpens.Storage: CurrentPage = "storage"; break;
            case Core.Reports.InsightOpens.Game when open.Game is { } game: OpenGame(game); break;
            case Core.Reports.InsightOpens.Startup: Startup.ShowDay(open.From); CurrentPage = "startup"; break;
            case Core.Reports.InsightOpens.Slow: _ = Timeline.ShowSlowMomentsAsync(); CurrentPage = "timeline"; break;
        }
    }

    /// <summary>A page's name as the window shows it ("Changes", a dashboard's own name).</summary>
    private string PageName(string key) =>
        Sidebar.PageName(key)
        ?? CustomPages.FirstOrDefault(p => p.NavKey == key)?.Name
        ?? (key.Length > 0 ? char.ToUpperInvariant(key[0]) + key[1..] : Lang.T("Back"));

    /// <summary>A game named on another page, opened on the Games page with "Back to" that page.</summary>
    public void OpenGame(string key)
    {
        var from = CurrentPage;
        _ = Games.OpenKeyAsync(key, (from, PageName(from)));
        CurrentPage = "games";
    }

    /// <summary>The window is active and not minimised (set by MainWindow), for the Ask shortcut's second press.</summary>
    public Func<bool>? WindowInFront { get; set; }

    public void Navigate(string? page, string? arg)
    {
        // The Ask shortcut (the agent's): the window in front, and the title bar's ask box open to type in (2026-10-27);
        // Ask opened instead when its button is in the sidebar.
        if (page == "ask")
        {
            // Off: nothing, not even the window brought forward (a press just before Off was set reached here after it).
            if (!Ask.IsEnabled) return;
            // Pressed with RigSight already in front: a second press closes what the first opened (the user, 2026-10-28).
            bool inFront = WindowInFront?.Invoke() == true;
            ActivateRequested?.Invoke();
            // Over the update screen, Plans or a box over the page: only the window in front, nothing opened on top of it.
            if (Ask.InTopBar && PageCovered) return;
            if (Ask.InTopBar) Ask.RequestBar(toggle: inFront);
            else Ask.IsOpen = !(inFront && Ask.IsOpen);
            return;
        }
        // "RivaTuner isn't running" from the bell's list: started, as its card's click does, and the Games page shown.
        if (page == "rivatuner")
        {
            if (Overlay.CanStartRtss) Overlay.StartRtssCommand.Execute(null);
            page = "games";
        }
        if (!string.IsNullOrEmpty(page))
        {
            // A crash's notification: that crash, opened (its time, in ticks).
            if (page == "crashes" && long.TryParse(arg, out long ticks) && ticks > 0 && ticks < DateTime.MaxValue.Ticks)
            {
                OpenCrash(new DateTime(ticks));
                ActivateRequested?.Invoke();
                return;
            }
            // The recap of a whole period: last week, month or year.
            if (page == "reports" && RecapPeriodOf(arg) is { } period)
            {
                var (range, anchor) = HomeViewModel.Bounds(period, DateTime.Today);
                CurrentPage = "reports";
                ReportsPage.ShowPeriod(range, anchor);
                ActivateRequested?.Invoke();
                return;
            }
            // A notification's settings icon: that tab of Settings.
            if (page == "settings" && arg is not null && SettingsViewModel.Tabs.Contains(arg))
            {
                SettingsPage.Tab = arg;
                CurrentPage = "settings";
                ActivateRequested?.Invoke();
                return;
            }
            // A close-up's notification: that close-up opened (its start), or the page.
            if (page == "closeups")
            {
                CurrentPage = "closeups";
                CloseUps.Show(arg);
                ActivateRequested?.Invoke();
                return;
            }
            // A recap: that day's report ("yesterday", or its date when it's from longer ago).
            if (page == "reports" && (arg == "yesterday" ? DateTime.Today.AddDays(-1)
                : DateTime.TryParseExact(arg, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d : (DateTime?)null) is { } day)
            {
                CurrentPage = "reports";
                ReportsPage.ShowDay(day);
                ActivateRequested?.Invoke();
                return;
            }
            // The internet dropped or came back: the Network page on that day.
            if (page == "network" && DateTime.TryParseExact(arg, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dropDay))
            {
                CurrentPage = "network";
                Network.ShowDay(dropDay);
                ActivateRequested?.Invoke();
                return;
            }
            // The background agent crashed and is back: Changes on that day.
            if (page == "timeline" && DateTime.TryParseExact(arg, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var changeDay))
            {
                OpenTimelineAt(changeDay);
                ActivateRequested?.Invoke();
                return;
            }
            // A rewind's notification: watched straight away.
            if (page == "rewind")
            {
                Rewind.Watch(arg);
                ActivateRequested?.Invoke();
                return;
            }
            if (page == "update")
            {
                // The "new version" notification: the sidebar asks to restart (or shows the download) straight away.
                _ = Update.ShowKnownAsync(asked: true);
                ActivateRequested?.Invoke();
                return;
            }
            // A notification about a drive (its letter) or an app (its program): the page, on it (as an answer's button does).
            if (page is "storage" or "processes" && arg is not null)
            {
                OpenPageFromAnswer(page, arg);
                ActivateRequested?.Invoke();
                return;
            }
            if (page == "apps" && arg is not null) Apps.ShowToday(arg);
            // The after-game notification: that game's page (by its program).
            if (page == "games" && arg is not null) _ = Games.OpenKeyAsync(arg);
            if (page == "widgets" && arg is not null) Widgets.Edit(arg); // "Edit widget…" on a widget on the desktop
            CurrentPage = page;
        }
        ActivateRequested?.Invoke();
    }

    [RelayCommand]
    private void Go(string page) => CurrentPage = page;

    /// <summary>"About Rigsight" in the sidebar's menu: Settings, on its About tab.</summary>
    [RelayCommand]
    private void About()
    {
        SettingsPage.Tab = "about";
        CurrentPage = "settings";
    }

    /// <summary>A button under an answer: the page, and on it the drive (Storage scans it), the game, or the order (Processes).</summary>
    private void OpenPageFromAnswer(string page, string? focus)
    {
        CurrentPage = page;
        switch (page)
        {
            case "storage" when focus is { Length: 1 }:
                _ = Storage.ScanCommand.ExecuteAsync(focus + @":\");
                break;
            case "storage" when focus?.StartsWith(Core.Notices.NoticeChecks.DriveArg, StringComparison.Ordinal) == true:
                Storage.OpenKey(focus[Core.Notices.NoticeChecks.DriveArg.Length..]);
                break;
            case "games" when focus is { Length: > 0 }:
                _ = Games.OpenKeyAsync(focus);
                break;
            case "processes":
                Processes.SortByTotalCommand.Execute(focus == "cpu" ? ProcessesViewModel.ByCpu : ProcessesViewModel.ByMemory);
                break;
            // A source of an answer: the days it read (leftover #3, 2026-10-23), on the pages that can show a stretch of days.
            case "temperatures" when Core.Ai.AiSources.ParseDays(focus) is var (from, to):
                // Whole hours, up to the end of the hour now at the latest (the graph can't show the future).
                var end = Core.Reports.ReportBuilder.HourEnd(DateTime.Now);
                Live.SetChartCustom(from.Date, to.Date.AddDays(1) < end ? to.Date.AddDays(1) : end);
                break;
            case "reports" when Core.Ai.AiSources.ParseDays(focus) is var (from, to):
                if (from.Date == to.Date) ReportsPage.ShowDay(from);
                else ReportsPage.ShowDays(from, to);
                break;
            case "crashes" when Core.Ai.AiSources.ParseDays(focus) is var (from, to):
                Crashes.ShowDays(from, to, pcOnly: false);
                break;
            // The widget an answer's card made: open in the editor.
            case "widgets" when focus is { Length: > 0 }:
                Widgets.Refresh();
                Widgets.Edit(focus);
                break;
        }
    }

    [RelayCommand]
    private void StartAgent()
    {
        // Another version than this window: it's asked to quit, and this install's own is started once it has gone.
        if (AgentOutOfDate)
        {
            AgentStatus = Lang.T("Restarting the agent…");
            _startAfterQuit = true;
            _client.SendCommand("quit");
            return;
        }
        // Running but without admin rights: ask it to restart elevated (Windows shows one UAC prompt).
        if (IsConnected && !AgentIsAdmin)
        {
            AgentStatus = Lang.T("Restarting the agent with admin rights…");
            _client.SendCommand("restart-elevated");
            // A declined admin prompt leaves the agent running as it was, so the connection never changes and the line
            // above would stay for good (the user check, 2026-11-28). Still connected and still without admin a while
            // later means the prompt was declined.
            _startTimeout?.Stop();
            _startTimeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _startTimeout.Tick += (_, _) =>
            {
                _startTimeout.Stop();
                if (IsConnected && !AgentIsAdmin) AgentStatus = Lang.T("Still without admin rights. Try again, and accept the admin prompt.");
            };
            _startTimeout.Start();
            return;
        }
        AgentPending = true;
        AgentStatus = Lang.T("Starting the background agent…");
        if (!AgentLauncher.Start())
        {
            AgentStatus = Lang.T("Couldn't start the agent. Try again, and accept the admin prompt.");
            AgentPending = false;
            return;
        }

        // If it still hasn't connected after a while (UAC declined, blocked by antivirus…), say so.
        _startTimeout?.Stop();
        _startTimeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _startTimeout.Tick += (_, _) =>
        {
            _startTimeout.Stop();
            if (IsConnected) return;
            AgentStatus = NotStartedText(AgentLauncher.IsRunning());
            AgentPending = false;
        };
        _startTimeout.Start();
    }

    /// <summary>
    /// Why the agent isn't there after a start: running but silent (stuck, usually on hardware; clicking again won't help,
    /// a restart will), or not running at all (the admin prompt was declined, or something stopped it from starting).
    /// </summary>
    internal static string NotStartedText(bool processRunning) => processRunning
        ? Lang.T("The agent is running but not answering. Restart your PC, then open RigSight again.")
        : Lang.T("The agent didn't start. Try again and accept the admin prompt. If it still won't, restart your PC.");

    private bool _startAfterQuit;

    private void OnConnectionChanged(bool connected)
    {
        bool wasConnected = IsConnected;
        IsConnected = connected;
        AgentStatus = "";
        _graceTimer?.Stop();
        if (connected)
        {
            AgentPending = false;
            // An agent that is still finding the hardware (the PC has just started) sends readings a few seconds later.
            _waitTimer?.Stop();
            _waitTimer = new DispatcherTimer { Interval = FirstReadings };
            _waitTimer.Tick += (_, _) =>
            {
                _waitTimer.Stop();
                Live.StopWaiting();
            };
            _waitTimer.Start();
        }
        else if (wasConnected && !_startAfterQuit)
        {
            AgentPending = true;
            _graceTimer = new DispatcherTimer { Interval = AgentGrace };
            _graceTimer.Tick += (_, _) => EndAgentGrace();
            _graceTimer.Start();
        }
        // The agent may have just created the database (first run): load the page now rather than in a minute.
        if (connected && !wasConnected) _ = RefreshCurrentPageAsync();
        if (!connected)
        {
            OtherAgentVersion = null;
            _procsRead++; // a list of apps still waiting for its icons is the gone agent's
            if (wasConnected) Live.AgentGone();
            if (wasConnected) Storage.NowGone();
            // Unknown until the agent says hello again; the sidebar already explains it isn't running.
            AgentIsAdmin = true;
            SettingsPage.AgentIsAdmin = true;
            // It was asked to quit so this install's own could take its place (see StartAgent).
            if (_startAfterQuit)
            {
                _startAfterQuit = false;
                StartAgent();
            }
        }
    }

    private void ApplyOverlayState(AgentMessage msg)
    {
        if (msg.OverlayVisible is bool visible) Overlay.IsVisible = visible;
        if (msg.OverlayHotkeyTaken is bool taken) Overlay.HotkeyTaken = taken;
        if (msg.AskHotkeyTaken is bool askTaken && SettingsPage.Ai is { } ai) ai.ShortcutTaken = askTaken;
        if (msg.RtssState is { } rtss)
        {
            Overlay.RtssState = rtss;
            WidgetPictures.RtssRunning = rtss == "running";
        }
        if (msg.RtssOwnStats is bool ownStats) Overlay.RtssOwnStats = ownStats;
        if (msg.RtssManaged is bool managed) Overlay.RtssManaged = managed;
        if (msg.RtssOffGames is { } off) Overlay.RtssOffGames = off;
        if (msg.RtssOsdOff is bool osdOff) Overlay.RtssOsdOff = osdOff;
        if (msg.RtssActive is bool active) Overlay.RtssActive = active;
    }

    private void OnMessage(AgentMessage msg)
    {
        switch (msg.T)
        {
            case "hello":
                StandardAccount = msg.StandardAccount;
                AgentIsAdmin = msg.IsAdmin;
                WidgetPictures.AgentIsAdmin = msg.IsAdmin;
                OtherAgentVersion = OtherVersion(msg.Version, AppVersion, RigsightPaths.IsTestInstance);
                // Without admin the agent can't read CPU temps, fans or voltages: offer the UAC prompt once per launch.
                // Not on a standard account, where the prompt asks for a password the person doesn't have.
                if (!msg.IsAdmin && !msg.StandardAccount && !_elevationRequested && !RigsightPaths.IsTestInstance)
                {
                    _elevationRequested = true;
                    // Not while a card is opening (the welcome, What's new, a rewind): Windows' prompt waits until it closes.
                    if (PageCovered) { _elevationWaiting = true; Log.Write("agent", "Agent without admin rights: the prompt waits until no card is over the window"); }
                    else _client.SendCommand("restart-elevated");
                }
                SettingsPage.AgentIsAdmin = msg.IsAdmin;
                SettingsPage.StandardAccount = msg.StandardAccount;
                CloseUps.TakeState(msg.CloseUp, msg.IsAdmin);
                Live.StandardAccount = msg.StandardAccount;
                Update.AccountChanged();
                SettingsPage.AgentVersion = msg.Version;
                // The first hello comes before the hardware scan; the one with the hardware says what was left out.
                if (msg.Hardware is not null)
                {
                    SettingsPage.SensorStatus = msg.SensorStatus;
                    SettingsPage.IsRetryingSensors = false;
                    UpdateSettingsAttention();
                }
                if (msg.StartupEnabled is bool startup) SettingsPage.StartupEnabled = startup;
                if (msg.Settings is not null) Settings.ApplyFromAgent(msg.Settings, msg.SettingsRev);
                // A change made while the agent was away goes out now, after the hello: sent as soon as the pipe
                // connected, the hello's older copy would undo it (and flip the page back) until the agent echoed it.
                // Not to an agent of another version (see SettingsModel.Held).
                Settings.HoldFor(OtherAgentVersion);
                Settings.OnConnected();
                Live.LoadHello(msg);
                if (Live.ExpandedApps is { } expanded) _client.SendCommand("procs-detail", expanded); // a restarted agent
                if (_latencyOpen) _client.SendCommand("latency-page", "open"); // a restarted agent: the Latency page is still open
                Storage.LiveAgain(); // a restarted agent: the Storage page is still open
                ApplyOverlayState(msg);
                if (msg.Page is not null || msg.Arg is not null) Navigate(msg.Page, msg.Arg);
                break;
            case "tick":
                Live.ApplyTick(msg);
                break;
            case "procs":
                if (msg.Procs is not null) _ = ApplyProcsAsync(msg.Procs, msg.Disk);
                break;
            case "settings":
                if (msg.Settings is not null) Settings.ApplyFromAgent(msg.Settings, msg.SettingsRev);
                break;
            case "status":
                if (msg.StartupEnabled is bool enabled)
                {
                    SettingsPage.StartupEnabled = enabled;
                    SettingsPage.Refresh();
                }
                // The driver was looked at again, or is being installed: Settings says what is so now, and Fans and All
                // sensors with it (they kept the old word until the next hello).
                if (msg.SensorStatus is not null)
                {
                    SettingsPage.SensorStatus = msg.SensorStatus;
                    Live.TakeSensorStatus(msg.SensorStatus);
                    UpdateSettingsAttention();
                }
                break;
            case "previews":
                Widgets.OnPreviewsReady();
                Overlay.OnPreviewsReady();
                break;
            case "closeup":
                CloseUps.TakeState(msg.CloseUp, AgentIsAdmin);
                break;
            case "overlay":
            case "ask-hotkey":
                ApplyOverlayState(msg);
                break;
            case "navigate":
                Navigate(msg.Page, msg.Arg);
                break;
            case "notice":
                // A notification was sent or kept: the bell counts it, and an open list shows it.
                _ = Notices.LoadAsync();
                break;
            case "update":
                Update.OnAgentMessage(msg);
                break;
            case "scanned":
                _scanned?.TrySetResult();
                break;
            case "history-cleared":
                // The rewinds made, the games' frame times and what the drive scans found go with the history: deleted here,
                // with the person's own rights.
                int rewinds = Core.Rewind.RewindStore.RemoveAll(), frames = Core.Games.FrameStore.RemoveAll(), scans = Services.DriveScans.RemoveAll(), closeUps = Core.CloseUps.CloseUpStore.RemoveAll();
                try { if (System.IO.File.Exists(CleanupSizes.File)) System.IO.File.Delete(CleanupSizes.File); }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { Log.Write("history", $"Couldn't remove the folder sizes kept: {ex.Message}"); }
                Log.Write("history", $"History cleared: {rewinds} rewinds, {frames} frame time files, {scans} drive scans and {closeUps} close-ups removed");
                _ = CloseUps.LoadAsync();
                Rewind.Reload();
                SettingsPage.OnHistoryCleared();
                Home.OnHistoryCleared();
                break;
            case "drives":
                if (msg.Drives is not null) Live.UpdateDriveHealth(msg.Drives);
                break;
        }
    }

    private int _procsRead;

    /// <summary>
    /// The running apps, once the icons of any not seen before have been read (off the window's thread: the first list
    /// of a session names dozens). A list overtaken by a newer one meanwhile is dropped.
    /// </summary>
    private async Task ApplyProcsAsync(List<Core.Protocol.ProcInfo> procs, double? disk)
    {
        int id = ++_procsRead;
        if (procs.Any(p => !Services.IconCache.Has(p.Path))) await Task.Run(() => Services.IconCache.Warm(procs.Select(p => p.Path)));
        if (id == _procsRead) Live.ApplyProcs(procs, disk);
    }

    private TaskCompletionSource? _scanned;

    /// <summary>
    /// Has the agent look for new changes and problems now and waits until it has. Without an agent, or with one that
    /// doesn't answer (an older one, or a long first read of Windows' logs), it's given up on after a while.
    /// </summary>
    private async Task ScanNowAsync()
    {
        if (!IsConnected) return;
        var scanned = _scanned = new TaskCompletionSource();
        _client.SendCommand("scan-now");
        await Task.WhenAny(scanned.Task, Task.Delay(TimeSpan.FromSeconds(20)));
    }
}

public sealed record PageOption(string Key, string Name);
