using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;
using Rigsight.Core.Settings;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>A page in the sidebar: a built-in one, or one of the user's dashboards.</summary>
/// <param name="icon">An icon-font character, or "fan" for the drawn fan (see <see cref="Converters.NavIconConverter"/>).</param>
/// <param name="home">The group it's in until the user moves it.</param>
/// <param name="dashboard">The dashboard this is the sidebar's entry for; null for a built-in page.</param>
public sealed partial class NavEntry(string key, string title, string icon, string home, SidebarViewModel owner, CustomPageViewModel? dashboard = null) : ObservableObject
{
    public string Key { get; } = key;
    public string Icon { get; } = icon;

    internal string Home { get; } = home;
    internal CustomPageViewModel? Dashboard { get; } = dashboard;

    /// <summary>Its own name: what it's called until renamed, and again once the typed name is cleared.</summary>
    public string BuiltInTitle { get; } = title;

    /// <summary>What the sidebar calls it: the user's name for it, or its own.</summary>
    public string Title => Name.Trim() is { Length: > 0 } name ? name : BuiltInTitle;

    /// <summary>
    /// The name box on All pages: the user's name as typed, empty for its own. A dashboard has one name only,
    /// its own: the box shows it, and typing here renames the dashboard itself.
    /// </summary>
    public string Name
    {
        get => Dashboard?.Name ?? owner.NameOf(Key);
        set => owner.Rename(this, value);
    }

    /// <summary>Home always stays in the sidebar.</summary>
    public bool CanHide => Key != "home";

    /// <summary>An update's new feature is here and it hasn't been opened since: a dot, and what's new as its hover.</summary>
    public bool IsNew => Key == owner.NewPage && !IsNewPage;
    public string? NewText => IsNew ? owner.NewText : null;

    /// <summary>A page an update added that this person hasn't opened yet: a NEW tag, here and in All pages (mock-up 2026-11-24).</summary>
    public bool IsNewPage => owner.IsNewPage(Key);

    internal void NewChanged() { OnPropertyChanged(nameof(IsNew)); OnPropertyChanged(nameof(NewText)); OnPropertyChanged(nameof(IsNewPage)); }

    /// <summary>
    /// A page left out of the sidebar, listed in its group's "N more" (while that list is open, or while it's the page on
    /// screen). It never slots in among the shown pages, so nothing jumps when it's opened (the user, 2026-11-24).
    /// </summary>
    [ObservableProperty] private bool _inMore;

    /// <summary>What the page is for, in one line (All pages, a new page's Home card); the second GPU's is its name.</summary>
    public string Description => Key == SidebarViewModel.SecondGpuKey ? owner.SecondGpu ?? "" : SidebarViewModel.DescriptionOf(Key);

    /// <summary>Its name is being typed on All pages (the pencil); otherwise the name shows as text.</summary>
    [ObservableProperty] private bool _isRenaming;
    [RelayCommand] private void ToggleRename() => IsRenaming = !IsRenaming;

    /// <summary>Bound two-way to the sidebar button: picking it opens the page.</summary>
    [ObservableProperty] private bool _isSelected;
    partial void OnIsSelectedChanged(bool value)
    {
        if (value) owner.Open(this);
    }

    /// <summary>It was just switched on, moved or renamed on All pages: its row beside the rail lights for a moment.</summary>
    [ObservableProperty] private bool _isLit;

    /// <summary>In its area's pages: not hidden.</summary>
    [ObservableProperty] private bool _isVisible = true;

    /// <summary>Its switch on All pages.</summary>
    public bool IsShown
    {
        get => !owner.IsHidden(Key);
        set => owner.SetShown(this, value);
    }

    /// <summary>Something to say (a notification not read yet that opens it): an amber dot, and this its hover; null for nothing.</summary>
    [ObservableProperty] private string? _sayText;

    internal void ShownChanged() => OnPropertyChanged(nameof(IsShown));
    internal void DescriptionChanged() => OnPropertyChanged(nameof(Description));

    internal void NameChanged()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Title));
    }
}

/// <summary>
/// One area of the sidebar (approved mock-up 2026-11-30): its button on the rail, and its pages beside it. Home is an area
/// with one page, always first; Dashboards also offers a new one.
/// </summary>
/// <param name="name">The area's own name ("Hardware"); null for Home, which is called what its page is.</param>
public sealed partial class SidebarGroup(string key, string? name, SidebarViewModel owner) : ObservableObject
{
    public string Key { get; } = key;

    /// <summary>An area with a name of its own, which can be typed over; Home's is its page's.</summary>
    public bool HasHeading { get; } = name is not null;

    public ObservableCollection<NavEntry> Pages { get; } = [];

    /// <summary>The area's own name: what it says until renamed, and again once the typed name is cleared.</summary>
    public string BuiltInName { get; } = name ?? "";

    /// <summary>The same in capitals, as headings are written.</summary>
    public string BuiltInHeading => BuiltInName.ToUpperInvariant();

    /// <summary>The name box on All pages: the user's name as typed, empty for its own.</summary>
    public string Name
    {
        get => owner.HeadingNameOf(Key);
        set => owner.RenameHeading(this, value);
    }

    /// <summary>What it's called: the user's name for it, or its own.</summary>
    public string Title => !HasHeading ? Pages.FirstOrDefault()?.Title ?? "" : Name.Trim() is { Length: > 0 } typed ? typed : BuiltInName;

    /// <summary>Its name as a heading (All pages, the editor).</summary>
    public string Heading => Title.ToUpper();

    /// <summary>Its name is being typed on All pages (the pencil).</summary>
    public bool IsRenaming
    {
        get => _renaming;
        set { if (_renaming == value) return; _renaming = value; OnPropertyChanged(); }
    }
    private bool _renaming;
    [RelayCommand] private void ToggleRename() => IsRenaming = !IsRenaming;

    /// <summary>It has no page (every one was moved out, or there is no dashboard yet): the editor shows a box to drop one in.</summary>
    public bool ShowDropBox => Pages.Count == 0;

    // ── On the rail ──

    /// <summary>The area's icon.</summary>
    public string Glyph => Key switch
    {
        SidebarViewModel.MainSection => "\uE80F", SidebarViewModel.ActivitySection => "\uE9F9", SidebarViewModel.ProblemsSection => "\uE7BA",
        SidebarViewModel.HardwareSection => "\uE950", SidebarViewModel.Dashboards => SidebarViewModel.DashboardIcon, _ => "\uE7F4",
    };

    /// <summary>Its pages that aren't hidden.</summary>
    public IReadOnlyList<NavEntry> ShownPages => [.. Pages.Where(p => !owner.IsHidden(p.Key))];

    /// <summary>It has a page to show, or the page on screen is one of its own. DASHBOARDS, with nothing in it yet, keeps its place for "New dashboard", except with only the basics shown.</summary>
    [ObservableProperty] private bool _inRail;

    /// <summary>Its button is lit: its pages are the ones beside the rail or, folded, the page on screen is one of them.</summary>
    [ObservableProperty] private bool _isOn;

    /// <summary>Its pages are out over the page.</summary>
    [ObservableProperty] private bool _isHot;

    /// <summary>Its pages are the ones the column beside the rail holds.</summary>
    [ObservableProperty] private bool _isPages;

    /// <summary>The page on screen is one of its own.</summary>
    [ObservableProperty] private bool _isHere;

    /// <summary>One of its pages is new, or has something new in it.</summary>
    [ObservableProperty] private bool _hasNew;

    /// <summary>One of its pages has something to say (see <see cref="SidebarViewModel.Say"/>).</summary>
    [ObservableProperty] private bool _hasSay;

    /// <summary>A page dragged over it lands here.</summary>
    [ObservableProperty] private bool _isDropTarget;

    /// <summary>"New dashboard" at the end of its pages.</summary>
    public bool OffersNewDashboard => Key == SidebarViewModel.Dashboards && owner.ShowNewDashboard;

    internal void SyncRail(SidebarGroup? on, SidebarGroup? here, bool says)
    {
        IsHere = here == this;
        IsOn = on == this;
        HasNew = Pages.Any(p => (p.IsNewPage || p.IsNew) && !owner.IsHidden(p.Key));
        HasSay = says;
        InRail = !HasHeading || IsHere || OffersNewDashboard || Pages.Any(p => !owner.IsHidden(p.Key));
    }

    // ── "N more": the area's pages that aren't shown, at its end (approved mock-up 2026-11-24) ──

    /// <summary>The area's pages left out of the sidebar, in its order; each shows only while <see cref="NavEntry.InMore"/>.</summary>
    public ObservableCollection<NavEntry> MorePages { get; } = [];

    /// <summary>The "N more" list is open (for as long as the app runs).</summary>
    public bool MoreOpen
    {
        get => _moreOpen;
        set { if (_moreOpen == value) return; _moreOpen = value; OnPropertyChanged(nameof(MoreText)); owner.MoreToggled(); }
    }
    private bool _moreOpen;

    [RelayCommand] private void ToggleMore() => MoreOpen = !MoreOpen;

    /// <summary>The "N more" row: there are pages left out.</summary>
    public bool ShowMoreRow => MorePages.Count > 0;

    /// <summary>"3 more", or "Fewer" while the list is open.</summary>
    public string MoreText => MoreOpen ? Lang.T("Fewer") : MorePages.Count == 1 ? Lang.T("1 more") : Lang.T($"{MorePages.Count} more");

    /// <summary>
    /// The pages left out, in order. This runs on every page switch, so the row, its words and the heading are told only
    /// when the list really changed: telling them every time cost about 2 ms a switch (the 1.20.0 gate's made-up year,
    /// against 1.19.0: 2 and 4 switches over 100 ms instead of none). Folding and opening tell them themselves.
    /// </summary>
    internal void SyncMore(IEnumerable<NavEntry> hidden)
    {
        var wanted = hidden.ToList();
        if (wanted.Count == MorePages.Count && wanted.SequenceEqual(MorePages)) return;
        foreach (var gone in MorePages.Except(wanted).ToList()) MorePages.Remove(gone);
        for (int i = 0; i < wanted.Count; i++)
        {
            int at = MorePages.IndexOf(wanted[i]);
            if (at < 0) MorePages.Insert(i, wanted[i]);
            else if (at != i) MorePages.Move(at, i);
        }
        OnPropertyChanged(nameof(ShowMoreRow));
        OnPropertyChanged(nameof(MoreText));
    }

    internal void Changed()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Heading));
        OnPropertyChanged(nameof(ShownPages));
        OnPropertyChanged(nameof(ShowDropBox));
        OnPropertyChanged(nameof(OffersNewDashboard));
        OnPropertyChanged(nameof(ShowMoreRow));
        OnPropertyChanged(nameof(MoreText));
    }
}

/// <summary>
/// The sidebar (approved mock-up 2026-11-30, issue #18): a rail of areas, always the same width and in the same order, and
/// beside it the pages of one of them. Folded, the rail stays as it is and an area's pages come over the page instead. A
/// page can be dragged to any place in any area; the editor (Settings) does that too, and renames and hides pages.
/// </summary>
public sealed partial class SidebarViewModel : ObservableObject
{
    /// <summary>
    /// The areas' keys. "main" is Home's; before 2026-11-30 it was one group holding Home, Activity's and Problems' pages, and
    /// saved layouts still say it of a page moved there (see <see cref="GroupKeyOf"/>).
    /// </summary>
    public const string MainSection = "main", ActivitySection = "activity", ProblemsSection = "problems", Dashboards = "dashboards", HardwareSection = "hardware", OnScreenSection = "onscreen";

    /// <summary>The second GPU's page, on a PC that has one.</summary>
    public const string SecondGpuKey = "gpu2";

    /// <summary>
    /// Pages added after people could save their own sidebar order: one goes right after the page before it here (Games
    /// under Apps) rather than at the end of its group.
    /// </summary>
    private static readonly HashSet<string> AddedLater = ["games", "power", "latency", "startup", "gpu", "cpu", "closeups"];

    /// <summary>
    /// "The basics" (2026-10-25): the pages someone who mostly wants to know their PC is fine looks at. Every other page is
    /// hidden, and still opens from links (Home's lines, the AI's sources).
    /// </summary>
    public static readonly IReadOnlySet<string> BasicPages = new HashSet<string> { "home", "reports", "games", "crashes", "temperatures", "storage" };

    /// <summary>
    /// Every built-in page, in its usual area and order (its title in English, shown translated). A new page is one more
    /// line here.
    /// </summary>
    private static readonly (string Key, string Title, string Icon, string Group)[] BuiltIn =
    [
        ("home", Lang.Key("Home"), "", MainSection),
        ("reports", Lang.Key("Reports"), "", ActivitySection),
        ("apps", Lang.Key("Apps"), "", ActivitySection),
        ("games", Lang.Key("Games"), "", ActivitySection),
        ("processes", Lang.Key("Processes"), "", ActivitySection),
        ("crashes", Lang.Key("Crashes"), "", ProblemsSection),
        ("timeline", Lang.Key("Timeline"), "", ProblemsSection),
        // How long each start took (1.22.0): a power button.
        ("startup", Lang.Key("Start-up"), "", ProblemsSection),
        // Driver delays and the app wake-up check (issue #15): a stopwatch.
        ("latency", Lang.Key("Latency"), "", ProblemsSection),
        // A few minutes recorded in fine detail (issue #20): a record button.
        ("closeups", Lang.Key("Close-ups"), "", ProblemsSection),
        ("temperatures", Lang.Key("Temperatures"), "", HardwareSection),
        // One part each (1.23.0): live tiles, each core (CPU), each day with a game in front kept apart. A card, a chip.
        ("cpu", Lang.Key("CPU"), "", HardwareSection),
        ("gpu", Lang.Key("GPU"), "", HardwareSection),
        ("power", Lang.Key("Power"), "", HardwareSection),
        ("fans", Lang.Key("Fans"), "fan", HardwareSection),
        ("memory", Lang.Key("Memory"), "", HardwareSection),
        ("storage", Lang.Key("Storage"), "", HardwareSection),
        ("network", Lang.Key("Network"), "network", HardwareSection),
        ("sensors", Lang.Key("All sensors"), "", HardwareSection),
        ("widgets", Lang.Key("Widgets"), "", OnScreenSection),
        ("overlay", Lang.Key("Overlay"), "", OnScreenSection),
        ("taskbar", Lang.Key("Taskbar"), "", OnScreenSection),
    ];

    /// <summary>What a dashboard is called while its name is empty (as it is saved then: see CustomPageViewModel.Save).</summary>
    private static string DashboardTitle => Lang.T("Dashboard");
    internal const string DashboardIcon = "\uF0E2";

    /// <summary>A built-in page's name ("Crashes"), in the person's language; its key for one that isn't built in.</summary>
    public static string TitleOf(string key) => BuiltIn.FirstOrDefault(p => p.Key == key).Title is { } title ? Lang.T(title) : key == SecondGpuKey ? Lang.T("GPU 2") : key;

    /// <summary>A built-in page's sidebar icon (a character, or "fan"/"network" for the drawn ones), or null for one not in the sidebar.</summary>
    public static string? IconOf(string key) => BuiltIn.FirstOrDefault(p => p.Key == (key == SecondGpuKey ? "gpu" : OldPages.FirstPartOf(key))).Icon;

    /// <summary>
    /// Every built-in page with its name in the person's language ("games", "Juegos"): the pages that held two or three of
    /// them in 1.24 by the names they had, and Timeline also by the one it had in 1.24, which past What's new lines use.
    /// </summary>
    public static IEnumerable<(string Key, string Name)> BuiltInNames() =>
        OldPages.All.Select(m => (m.Key, Lang.T(m.Title))).Concat(BuiltIn.Select(p => (p.Key, Lang.T(p.Title)))).Append(("timeline", Lang.T("Changes")));

    /// <summary>
    /// The version each page came in, for the pages added after the first versions (the rest were always there). Someone
    /// who updates from before a page came meets it as new; a page added later is one more line here.
    /// </summary>
    private static readonly Dictionary<string, Version> AddedIn = new()
    {
        ["games"] = new(0, 29, 0),
        ["power"] = new(1, 18, 0),
        ["latency"] = new(1, 19, 0),
        ["startup"] = new(1, 22, 0),
        ["gpu"] = new(1, 23, 0),
        ["cpu"] = new(1, 23, 0),
        ["closeups"] = new(1, 29, 0),
    };

    /// <summary>
    /// What a page is for, in one line short enough for an All pages tile at any window width (approved mock-up
    /// 2026-11-24: every tile one line, so the tiles in a row are the same height).
    /// </summary>
    public static string DescriptionOf(string key) => key switch
    {
        "home" => Lang.T("How your PC is doing today"),
        "reports" => Lang.T("Your days and weeks"),
        "apps" => Lang.T("Time spent in each app"),
        "games" => Lang.T("Every game you played"),
        "processes" => Lang.T("What's running right now"),
        "crashes" => Lang.T("Crashes, blue screens and shut-offs"),
        "timeline" => Lang.T("What changed on this PC"),
        "latency" => Lang.T("How long drivers held the CPU"),
        "closeups" => Lang.T("A few minutes in fine detail"),
        "startup" => Lang.T("How long each start took"),
        "temperatures" => Lang.T("Heat of each part"),
        "gpu" => Lang.T("The GPU now and over time"),
        "cpu" => Lang.T("The CPU and each of its cores"),
        "power" => Lang.T("What the parts draw"),
        "fans" => Lang.T("How fast each fan spins"),
        "memory" => Lang.T("What fills your memory"),
        "storage" => Lang.T("Drives, space and wear"),
        "network" => Lang.T("Internet used by each app"),
        "sensors" => Lang.T("Every reading this PC gives"),
        "widgets" => Lang.T("Readings on your desktop"),
        "overlay" => Lang.T("Readings over your games"),
        "taskbar" => Lang.T("Readings in the taskbar"),
        _ => Lang.T("Your own page"),
    };

    /// <summary>A new page's Home card, under its name: what the page shows, as a sentence (its own subtitle where it has one).</summary>
    public static string PitchOf(string key) => key switch
    {
        "latency" => Lang.T("How long drivers kept a CPU core busy, and how long apps waited to run."),
        "startup" => Lang.T("How long this PC takes to start, and what was different when a start took longer."),
        "closeups" => Lang.T("Record a few minutes of a game in fine detail, and see where the time of each slow frame went."),
        "gpu" => Lang.T("How hard the GPU works and how hot it runs, with games kept apart from everything else."),
        "cpu" => Lang.T("Each core right now, and how hard the CPU works with games kept apart from everything else."),
        _ => DescriptionOf(key) + ".",
    };

    private readonly SettingsModel _settings;
    private readonly Action<string> _go;
    private readonly List<NavEntry> _entries;
    private string? _selected;
    private bool _selecting;

    /// <param name="dashboards">The user's dashboards, each a page of the DASHBOARDS group until moved; followed as they come and go.</param>
    public SidebarViewModel(SettingsModel settings, Action<string> go, ObservableCollection<CustomPageViewModel>? dashboards = null)
    {
        _settings = settings;
        _go = go;
        HomeGroup = new(MainSection, null, this);
        ActivityGroup = new(ActivitySection, Lang.T("Activity"), this);
        ProblemsGroup = new(ProblemsSection, Lang.T("Problems"), this);
        HardwareGroup = new(HardwareSection, Lang.T("Hardware"), this);
        OnScreenGroup = new(OnScreenSection, Lang.T("On screen"), this);
        DashboardsGroup = new(Dashboards, Lang.T("Dashboards"), this);
        Groups = [HomeGroup, ActivityGroup, ProblemsGroup, HardwareGroup, OnScreenGroup, DashboardsGroup];
        _area = HomeGroup;
        _entries = [.. BuiltIn.Select(p => new NavEntry(p.Key, Lang.T(p.Title), p.Icon, p.Group, this))];
        foreach (var page in dashboards ?? []) Add(page);
        if (dashboards is not null) dashboards.CollectionChanged += OnDashboardsChanged;
        _settings.Changed += NewDotChanged;
        MeetPages();
        Arrange();
        Update();
    }

    // ── New pages and All pages (approved mock-up 2026-11-24) ──

    /// <summary>
    /// The first time this version reads the sidebar: every page the person's last version had is one they've met. A new
    /// install has met every page (each is new to them alike).
    /// </summary>
    private void MeetPages()
    {
        if (S.Known is not null) return;
        string? last = _settings.Current.WhatsNewSeen;
        bool updated = !S.AskPages && Version.TryParse(last, out var from);
        var known = BuiltIn.Where(p => !updated || !AddedIn.TryGetValue(p.Key, out var came) || came <= Version.Parse(last!)).Select(p => p.Key).ToList();
        _settings.Update(s => { s.Sidebar.Known = known; });
        Core.Log.Write("sidebar", updated
            ? $"Pages met, updated from {last}: {known.Count} of {BuiltIn.Length}; new: {string.Join(", ", BuiltIn.Select(p => p.Key).Except(known))}"
            : $"Pages met on a new install: all {known.Count}");
    }

    /// <summary>A built-in page this person hasn't opened since an update brought it.</summary>
    internal bool IsNewPage(string key) => S.Known is { } known && !known.Contains(key) && BuiltIn.Any(p => p.Key == key);

    /// <summary>A page opened on a basics sidebar for the first time goes back to All pages once another page opens (no jump while it's open).</summary>
    private string? _backToAllPages;

    /// <summary>New pages shown in the sidebar, for "1 new" on the All pages row.</summary>
    public int NewCount => _entries.Count(e => e.IsNewPage && !IsHidden(e.Key));

    /// <summary>The All pages row: "1 new" while a new page waits to be opened, else nothing (a count of pages that hold tabs told nobody anything, 2026-11-28).</summary>
    public string? AllPagesNote => NewCount switch { 0 => null, 1 => Lang.T("1 new"), var n => Lang.T($"{n} new") };
    public bool AllPagesHasNew => NewCount > 0;

    /// <summary>All pages is the page on screen: its row is marked like a page.</summary>
    public bool AllPagesSelected
    {
        get => _selected == AllPagesKey;
        set { if (value && _selected != AllPagesKey) _go(AllPagesKey); }
    }

    public const string AllPagesKey = "allpages";

    /// <summary>Every page, in sidebar order: the All pages page lists these.</summary>
    public IEnumerable<NavEntry> Entries => _entries;

    /// <summary>
    /// The switch on an All pages tile, and "Show in sidebar": the person's own choice, which a basics sidebar keeps after
    /// a first visit and which takes a new page out of the sidebar at once (the user, 2026-11-24).
    /// </summary>
    public void SetShown(NavEntry entry, bool shown)
    {
        if (!entry.CanHide) return;
        if (entry.Key == _backToAllPages) _backToAllPages = null;
        if (!S.Chosen.Contains(entry.Key)) _settings.Update(s => s.Sidebar.Chosen.Add(entry.Key));
        if (entry.Key == SecondGpuKey && shown && !S.Hidden.Contains(entry.Key)) Refresh(); // hidden only for the GPU's sake until now
        SetHidden(entry, !shown);
        Follow(entry);
    }

    // The Home card: a new page.

    private NavEntry? CardPage => _entries.FirstOrDefault(e => e.IsNewPage && !IsHidden(e.Key) && !S.CardsLater.Contains(e.Key));

    public bool HasCard => CardPage is not null;
    public string CardIcon => CardPage?.Icon ?? "\uE80A";
    public string CardTitle => CardPage is { } p ? Lang.T($"{p.Title} is a new page") : "";
    public string CardText => CardPage is { } p ? PitchOf(p.Key) : "";
    public string CardOpenText => CardPage is { } p ? Lang.T($"Open {p.Title}") : "";

    [RelayCommand]
    private void CardOpen() => _go(CardPage?.Key ?? AllPagesKey);

    /// <summary>Later on a new page's card: the card goes, the NEW tag stays until the page is opened.</summary>
    [RelayCommand]
    private void CardLater()
    {
        if (CardPage is { } p) _settings.Update(s => { if (!s.Sidebar.CardsLater.Contains(p.Key)) s.Sidebar.CardsLater.Add(p.Key); });
        CardChanged();
    }

    /// <summary>
    /// The card and the All pages row are told only when what they show changed: this runs on every page switch, and
    /// Home's card would otherwise read its words again each time.
    /// </summary>
    private void CardChanged()
    {
        string now = $"{CardPage?.Key}|{CardPage?.Title}|{NewCount}|{_entries.Count}";
        if (now == _cardShown) return;
        _cardShown = now;
        Notify(nameof(HasCard), nameof(CardIcon), nameof(CardTitle), nameof(CardText), nameof(CardOpenText),
            nameof(NewCount), nameof(AllPagesNote), nameof(AllPagesHasNew));
    }
    private string? _cardShown;

    /// <summary>A group's "N more" opened or closed.</summary>
    internal void MoreToggled() => Update();

    // ── Moving pages in the sidebar itself, with Undo (a plain drag, nothing on screen for it: the user, 2026-11-24) ──

    private sealed record Layout(List<string> Order, Dictionary<string, string> Groups, List<string> Hidden, List<string> Chosen);
    private Layout? _undo;
    private System.Windows.Threading.DispatcherTimer? _undoTimer;

    /// <summary>"Moved Temperatures": shown under the pages for a few seconds after a drag, with Undo beside it.</summary>
    [ObservableProperty] private string _undoText = "";

    /// <summary>A page dropped in the sidebar: before <paramref name="before"/>, or at the end of <paramref name="group"/>. A page that wasn't shown is shown.</summary>
    public void Drop(NavEntry entry, SidebarGroup group, NavEntry? before)
    {
        if (!CanMove(entry, group)) return;
        var undo = new Layout([.. S.Order], new(S.Groups), [.. S.Hidden], [.. S.Chosen]);
        bool shown = false;
        if (IsHidden(entry.Key)) { SetShown(entry, true); shown = true; }
        int index = before is not null && group.Pages.Contains(before) ? group.Pages.IndexOf(before) : group.Pages.Count;
        if (!MoveTo(entry, group, index) && !shown) return;
        _undo = undo;
        UndoText = Lang.T($"Moved {entry.Title}");
        _undoTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        _undoTimer.Tick -= UndoExpired;
        _undoTimer.Tick += UndoExpired;
        _undoTimer.Stop();
        _undoTimer.Start();
        Core.Log.Write("sidebar", $"Dragged {entry.Key} to {group.Key}{(before is null ? " (end)" : $" before {before.Key}")}");
    }

    private void UndoExpired(object? sender, EventArgs e) { _undoTimer?.Stop(); UndoText = ""; _undo = null; }

    [RelayCommand]
    private void Undo()
    {
        if (_undo is not { } was) return;
        _settings.Update(s => { s.Sidebar.Order = was.Order; s.Sidebar.Groups = was.Groups; s.Sidebar.Hidden = was.Hidden; s.Sidebar.Chosen = was.Chosen; });
        UndoExpired(null, EventArgs.Empty);
        foreach (var e in _entries) e.ShownChanged();
        Arrange();
        GroupsChanged();
        Update();
        Core.Log.Write("sidebar", "Undid the last drag");
    }

    // ── Dashboards ──

    private void Add(CustomPageViewModel page)
    {
        _entries.Add(new NavEntry(page.NavKey, DashboardTitle, DashboardIcon, Dashboards, this, page) { IsSelected = page.NavKey == _selected });
        page.PropertyChanged += OnDashboardChanged;
    }

    /// <summary>A dashboard was made or deleted: its entry comes or goes, and a deleted one leaves nothing behind in the saved layout.</summary>
    private void OnDashboardsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        var pages = ((IEnumerable<CustomPageViewModel>)sender!).ToList();
        foreach (var gone in _entries.Where(x => x.Dashboard is { } d && !pages.Contains(d)).ToList())
        {
            gone.Dashboard!.PropertyChanged -= OnDashboardChanged;
            _entries.Remove(gone);
            Forget(gone.Key);
        }
        _selecting = true; // a new entry is ticked if its page is the one on screen: that opens nothing
        foreach (var page in pages.Where(p => _entries.All(x => x.Dashboard != p))) Add(page);
        _selecting = false;
        Arrange();
        Update();
    }

    /// <summary>Renamed on its own page: the sidebar and the editor's name box follow.</summary>
    private void OnDashboardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CustomPageViewModel.Name)) _entries.FirstOrDefault(x => x.Dashboard == sender)?.NameChanged();
    }

    private void Forget(string key)
    {
        if (!S.Order.Contains(key) && !S.Hidden.Contains(key) && !S.Groups.ContainsKey(key)) return;
        _settings.Update(s =>
        {
            s.Sidebar.Order.Remove(key);
            s.Sidebar.Hidden.Remove(key);
            s.Sidebar.Groups.Remove(key);
        });
    }

    /// <summary>A page's entry, wherever it is; null for a page that has none, like Settings.</summary>
    public NavEntry? EntryOf(string? key) => _entries.FirstOrDefault(e => e.Key == key);

    /// <summary>The areas from the top of the rail down. Home is always the first, with nothing else in it.</summary>
    public IReadOnlyList<SidebarGroup> Groups { get; }
    public SidebarGroup HomeGroup { get; }
    public SidebarGroup ActivityGroup { get; }
    public SidebarGroup ProblemsGroup { get; }
    public SidebarGroup HardwareGroup { get; }
    public SidebarGroup OnScreenGroup { get; }
    public SidebarGroup DashboardsGroup { get; }

    private SidebarSettings S => _settings.Current.Sidebar;

    /// <summary>Raised when what the sidebar shows may have changed.</summary>
    public event Action? Changed;

    // ── Pages shown, and icons only ──

    /// <summary>Only the basics were picked (the editor may have changed which since).</summary>
    public bool IsBasic => S.Pages == "basic";

    /// <summary>"basic", "full", or "" while never picked: the "Pages in the sidebar" choice in Settings.</summary>
    public string PagesMode
    {
        get => S.Pages ?? "";
        set => PickPages(value);
    }

    /// <summary>A new install asks which pages to show, once (the card over the window).</summary>
    public bool AskPages => S.AskPages;

    /// <summary>The card's two pictures: the same pages as tiles, the basics lighting 6 of them, everything all (approved mock-up).</summary>

    /// <summary>
    /// Shows only the basics, or every page: the pages left out are hidden as the editor would hide them (dashboards
    /// stay), and the question a new install gets is answered.
    /// </summary>
    [RelayCommand]
    private void PickPages(string? mode)
    {
        if (mode is not ("basic" or "full")) return;
        var hide = mode == "basic" ? _entries.Where(e => e.CanHide && e.Dashboard is null).Select(e => e.Key).Where(k => !BasicPages.Contains(k)).ToList() : [];
        _settings.Update(s =>
        {
            s.Sidebar.Pages = mode;
            s.Sidebar.AskPages = false;
            s.Sidebar.Hidden.RemoveAll(k => _entries.Any(e => e.Dashboard is null && e.Key == k));
            s.Sidebar.Hidden.AddRange(hide);
        });
        foreach (var e in _entries) e.ShownChanged();
        Notify(nameof(PagesMode), nameof(IsBasic), nameof(AskPages), nameof(ShowNewDashboard));
        GroupsChanged();
        Update();
    }

    /// <summary>"New dashboard" under DASHBOARDS: not with only the basics shown and no dashboard yet.</summary>
    public bool ShowNewDashboard => !IsBasic || DashboardsGroup.Pages.Any(p => !IsHidden(p.Key));

    /// <summary>Folded: only the rail; an area's pages come over the page while the pointer is on it. How it starts.</summary>
    public bool IconsOnly
    {
        get => !S.PagesBeside;
        set
        {
            if (IconsOnly == value) return;
            // Opened while an area's pages are over the page: those are the ones kept beside it.
            if (!value && _floating is { } kept) _area = kept;
            _floating = null;
            _settings.Update(s => s.Sidebar.PagesBeside = !value);
            Notify(nameof(IconsOnly), nameof(Folded), nameof(IconsTip));
            Update();
        }
    }

    /// <summary>The window is too narrow for the pages beside the rail (a small screen, or a large zoom): they come over the page, whatever was picked.</summary>
    public bool Narrow
    {
        get => _narrow;
        set
        {
            if (_narrow == value) return;
            _narrow = value;
            _floating = null;
            Notify(nameof(Folded), nameof(IconsTip));
            Update();
        }
    }
    private bool _narrow;

    /// <summary>Only the rail: folded by the person, or for want of room.</summary>
    public bool Folded => IconsOnly || Narrow;

    /// <summary>The fold button, or Ctrl+B. In a narrow window there's nothing to fold: the pages come over the page, and go.</summary>
    [RelayCommand]
    private void ToggleIcons()
    {
        if (!Narrow)
        {
            IconsOnly = !IconsOnly;
            return;
        }
        // Home is a page on its own: the area before it.
        Out(_floating is not null ? null : Here is { HasHeading: true } here ? here : _floated ?? (_area.HasHeading ? _area : ActivityGroup), peek: false);
    }

    private void Notify(params string[] names) { foreach (var n in names) OnPropertyChanged(n); }

    /// <summary>The fold button's hover: what pressing it does (Ctrl+B does the same).</summary>
    public string IconsTip => Folded ? Lang.T("Show the pages (Ctrl+B)") : Lang.T("Hide the pages (Ctrl+B)");

    /// <summary>All pages is arranging the sidebar: its pages have grips and pencils.</summary>
    [ObservableProperty] private bool _isEditing;

    partial void OnIsEditingChanged(bool value)
    {
        if (value) return;
        foreach (var e in _entries) e.IsRenaming = false;
        foreach (var g in Groups) g.IsRenaming = false;
    }

    /// <summary>Arrange: on All pages, opened for it from Settings.</summary>
    [RelayCommand]
    private void Edit()
    {
        if (_selected != AllPagesKey) _go(AllPagesKey);
        IsEditing = true;
    }

    /// <summary>"14 of 17 pages shown", beside Sidebar in Settings and at the foot of All pages while arranging.</summary>
    public string ShownSummary => Lang.T($"{_entries.Count(e => !IsHidden(e.Key))} of {_entries.Count} pages shown");

    /// <summary>
    /// "Reset to the usual sidebar": every page shown, in its usual area and order, with its own name; every area with its
    /// own name. Dashboards keep their names (those are theirs) and come back too.
    /// </summary>
    [RelayCommand]
    private void ResetSidebar()
    {
        _settings.Update(s =>
        {
            s.Sidebar.Order.Clear(); s.Sidebar.Hidden.Clear(); s.Sidebar.Groups.Clear(); s.Sidebar.Names.Clear();
            s.Sidebar.HeadingNames.Clear(); s.Sidebar.HiddenHeadings.Clear();
        });
        foreach (var e in _entries) { e.IsRenaming = false; e.ShownChanged(); e.NameChanged(); }
        foreach (var g in Groups) g.IsRenaming = false;
        Arrange();
        GroupsChanged();
        Update();
    }

    [RelayCommand]
    private void CloseEditor() => IsEditing = false;

    internal void Open(NavEntry entry)
    {
        if (!_selecting) _go(entry.Key);
    }

    /// <summary>The page shown changed: tick its entry.</summary>
    internal string? NewPage => _settings.Current.NewFeaturePage;
    internal string? NewText => _settings.Current.NewFeatureText;

    /// <summary>The settings changed: the new-feature dot follows (set when What's new closes, gone once its page opens).</summary>
    private void NewDotChanged()
    {
        foreach (var e in _entries) e.NewChanged();
        CardChanged();
    }

    /// <summary>The page on screen changed.</summary>
    public void Select(string page)
    {
        // The page with the dot opened: what's new there has been seen.
        if (NewPage == page) _settings.Update(s => { s.NewFeaturePage = null; s.NewFeatureText = null; });
        // Leaving a page a basics sidebar met for the first time: it goes back to All pages (and its area's "N more").
        if (_backToAllPages is { } back && back != page)
        {
            _backToAllPages = null;
            if (EntryOf(back) is { } leaving && IsBasic && !S.Chosen.Contains(back)) SetHidden(leaving, true);
        }
        // A new page opened: met. Shown pages keep it (everything sidebars); a basics one lets it go once it's left.
        if (IsNewPage(page))
        {
            _settings.Update(s => { if (s.Sidebar.Known is { } k && !k.Contains(page)) k.Add(page); s.Sidebar.CardsLater.Remove(page); });
            if (IsBasic && !S.Chosen.Contains(page) && !IsHidden(page)) _backToAllPages = page;
            if (EntryOf(page) is { } met) met.NewChanged();
            Core.Log.Write("sidebar", $"New page {page} opened for the first time{(_backToAllPages == page ? "; back to All pages once left (basics)" : "")}");
        }
        if (page != AllPagesKey) IsEditing = false;
        _selected = page;
        _selecting = true;
        foreach (var e in _entries) e.IsSelected = e.Key == page;
        _selecting = false;
        Arrived(page);
        OnPropertyChanged(nameof(AllPagesSelected));
        Update();
    }

    /// <summary>
    /// Left out of the sidebar. The second GPU's goes with the GPU's until it's switched by itself (it was a tab beside it in 1.24).
    /// </summary>
    internal bool IsHidden(string key) => S.Hidden.Contains(key) || (key == SecondGpuKey && S.Hidden.Contains("gpu") && !S.Chosen.Contains(key));

    internal void SetHidden(NavEntry entry, bool hidden)
    {
        if (!entry.CanHide || IsHidden(entry.Key) == hidden) return;
        _settings.Update(s =>
        {
            s.Sidebar.Hidden.Remove(entry.Key);
            if (hidden) s.Sidebar.Hidden.Add(entry.Key);
        });
        entry.ShownChanged();
        GroupsChanged();
        Update();
    }

    // ── Names ──

    internal string NameOf(string key) => S.Names.GetValueOrDefault(key, "");

    /// <summary>A page's name as typed; cleared, the page goes back to its own. A dashboard is renamed itself.</summary>
    internal void Rename(NavEntry entry, string? name)
    {
        name ??= "";
        if (entry.Dashboard is { } dashboard)
        {
            dashboard.Name = name; // its entry hears of it like a rename on the dashboard's own page
            Follow(entry, light: false);
            return;
        }
        if (NameOf(entry.Key) == name) return;
        _settings.Update(s => SetName(s.Sidebar.Names, entry.Key, name));
        entry.NameChanged();
        Follow(entry, light: false); // typed letter by letter: nothing blinks
        if (GroupOf(entry) is { HasHeading: false } own) own.Changed(); // Home's area is called what Home is
    }

    internal string HeadingNameOf(string section) => S.HeadingNames.GetValueOrDefault(section, "");

    internal void RenameHeading(SidebarGroup group, string? name)
    {
        name ??= "";
        if (!group.HasHeading || HeadingNameOf(group.Key) == name) return;
        _settings.Update(s => SetName(s.Sidebar.HeadingNames, group.Key, name));
        group.Changed();
    }

    /// <summary>Kept as typed, so a space in the middle of typing isn't taken away; trimmed where it's shown.</summary>
    private static void SetName(Dictionary<string, string> names, string key, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) names.Remove(key);
        else names[key] = name;
    }

    private void GroupsChanged()
    {
        foreach (var group in Groups) group.Changed();
        OnPropertyChanged(nameof(ShowNewDashboard));
    }

    // ── Moving pages ──

    private SidebarGroup? GroupOf(NavEntry entry) => Groups.FirstOrDefault(g => g.Pages.Contains(entry));

    /// <summary>A page can go there: Home stays where it is, alone.</summary>
    public bool CanMove(NavEntry entry, SidebarGroup to) => entry.CanHide && to != HomeGroup;

    /// <summary>The group a page is in now (for a drop in the sidebar).</summary>
    public SidebarGroup? GroupOfEntry(NavEntry entry) => GroupOf(entry);

    /// <summary>
    /// Puts a page at a place in any group: <paramref name="index"/> counts that group's pages as they are now, the
    /// moved one included. False when it's already there.
    /// </summary>
    public bool MoveTo(NavEntry entry, SidebarGroup to, int index)
    {
        if (GroupOf(entry) is not { } from || !CanMove(entry, to)) return false;
        int at = from.Pages.IndexOf(entry);
        if (from == to && index > at) index--; // its own place closes up first
        index = Math.Clamp(index, 0, to.Pages.Count - (from == to ? 1 : 0));
        if (from == to && index == at) return false;

        var pages = Groups.ToDictionary(g => g, g => g.Pages.ToList());
        pages[from].Remove(entry);
        pages[to].Insert(index, entry);
        var order = Groups.SelectMany(g => pages[g]).Select(e => e.Key).ToList();
        // A page moved into the old top group before 2026-11-30 is kept in the area it's in now: which one that is was read
        // from the order, which is about to change.
        var old = _entries.Where(e => e != entry && e.CanHide && S.Groups.GetValueOrDefault(e.Key) == MainSection).Select(e => (e.Key, e.Home, To: GroupOf(e)!.Key)).ToList();
        _settings.Update(s =>
        {
            s.Sidebar.Order = order;
            foreach (var (key, home, group) in old.Append((entry.Key, entry.Home, to.Key)))
            {
                s.Sidebar.Groups.Remove(key);
                if (group != home) s.Sidebar.Groups[key] = group;
            }
        });
        Arrange();
        Update();
        Follow(entry);
        return true;
    }

    /// <summary>
    /// One place up or down (the arrow keys on a page's grip). At the edge of its group it crosses into the next one:
    /// its end going up, its start going down.
    /// </summary>
    public bool MoveBy(NavEntry entry, int by)
    {
        if (by == 0 || GroupOf(entry) is not { } from) return false;
        int at = from.Pages.IndexOf(entry);
        if (by < 0 ? at > 0 : at < from.Pages.Count - 1) return MoveTo(entry, from, by < 0 ? at - 1 : at + 2);
        int next = Groups.ToList().IndexOf(from) + Math.Sign(by);
        if (next < 0 || next >= Groups.Count || !CanMove(entry, Groups[next])) return false;
        return MoveTo(entry, Groups[next], by < 0 ? Groups[next].Pages.Count : 0);
    }

    /// <summary>Settings changed elsewhere (another window, the agent): read it again.</summary>
    public void Refresh()
    {
        Notify(nameof(PagesMode), nameof(IsBasic), nameof(AskPages), nameof(IconsOnly), nameof(Folded), nameof(IconsTip));
        if (!Folded) _floating = null;
        Arrange();
        foreach (var e in _entries)
        {
            e.ShownChanged();
            e.NameChanged();
        }
        GroupsChanged();
        Update();
    }

    /// <summary>
    /// The area a page is in: where the user put it, or its own. One moved into the old top group (Home's, Activity's and
    /// Problems' pages together) is in the area of the page it was put after.
    /// </summary>
    private string GroupKeyOf(NavEntry entry)
    {
        if (!entry.CanHide) return MainSection;
        if (!S.Groups.TryGetValue(entry.Key, out var moved))
            return entry.Key == SecondGpuKey && EntryOf("gpu") is { } gpu ? GroupKeyOf(gpu) : entry.Home;
        if (moved != MainSection) return Groups.Any(g => g.Key == moved) ? moved : entry.Home;
        if (entry.Home is ActivitySection or ProblemsSection) return entry.Home;
        for (int i = S.Order.IndexOf(entry.Key) - 1; i >= 0; i--)
            if (EntryOf(S.Order[i]) is { Home: ActivitySection or ProblemsSection } before && !S.Groups.ContainsKey(before.Key)) return before.Home;
        return ActivitySection;
    }

    /// <summary>
    /// Puts every page in its group, in the saved order; a page the saved order doesn't know (a new one, like Games in
    /// 0.29.0) goes right after the built-in page before it (Games under Apps), else at the end of its own group. Only
    /// what is out of place is touched, so reading the same settings again changes nothing.
    /// </summary>
    private void Arrange()
    {
        var order = S.Order;
        double Rank(NavEntry e)
        {
            string key = e.Key;
            if (order.IndexOf(key) is var i and >= 0) return i;
            if (key == SecondGpuKey && EntryOf("gpu") is { } gpu) return Rank(gpu) is var r && r < int.MaxValue ? r + 0.0005 : r; // right after the GPU
            int b = Array.FindIndex(BuiltIn, x => x.Key == key);
            // Under the nearest built-in page before it that the saved order knows, so two pages added since (Start-up and
            // Latency for settings from before both) keep their built-in order between them.
            if (AddedLater.Contains(key))
                for (int k = b - 1; k >= 0; k--)
                {
                    if (order.IndexOf(BuiltIn[k].Key) is var before and >= 0) return before + 0.5 + b / 1000.0;
                    if (!AddedLater.Contains(BuiltIn[k].Key)) break; // only past pages that came later too
                }
            return int.MaxValue;
        }
        var wanted = Groups.ToDictionary(g => g, g => _entries.Where(e => GroupKeyOf(e) == g.Key).OrderBy(Rank).ToList());
        foreach (var (group, pages) in wanted)
            foreach (var gone in group.Pages.Except(pages).ToList()) group.Pages.Remove(gone);
        foreach (var (group, pages) in wanted)
        {
            for (int i = 0; i < pages.Count; i++)
            {
                int at = group.Pages.IndexOf(pages[i]);
                if (at < 0) group.Pages.Insert(i, pages[i]);
                else if (at != i) group.Pages.Move(at, i);
            }
        }
        foreach (var group in Groups) group.Changed();
    }

    private void Update()
    {
        foreach (var group in Groups)
        {
            // A page that isn't shown: only in the area's "N more", never among the shown ones (approved mock-up 2026-11-24).
            foreach (var e in group.Pages)
            {
                bool hidden = IsHidden(e.Key);
                e.IsVisible = !hidden;
                e.InMore = hidden && (e.IsSelected || group.MoreOpen);
            }
            group.SyncMore(group.Pages.Where(e => IsHidden(e.Key)));
        }
        SyncAreas();
        OnPropertyChanged(nameof(ShownSummary));
        CardChanged();
        Changed?.Invoke();
    }
}
