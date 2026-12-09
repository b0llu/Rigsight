using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;

namespace Rigsight.ViewModels;

/// <summary>A page with something to say: a notification not read yet that opens it.</summary>
/// <param name="Text">What it says, in a few words (the notification's title).</param>
/// <param name="Open">Opens the notification, as a press on it in the bell's list would.</param>
public sealed record PageSay(string Page, string Text, DateTime Time, Action Open);

/// <summary>The line at the foot of the pages: which area (folded, which page), and what it has to say.</summary>
public sealed record SayLine(string Area, string Text, PageSay Of);

// The areas (approved mock-up 2026-11-30): which one's pages are beside the rail, which page each opens, the pages over the
// page while folded, and the line that names a page of another area with something to say.
public sealed partial class SidebarViewModel
{
    /// <summary>The area whose pages are beside the rail; it stays as it was on a page that's in none (All pages, Settings).</summary>
    private SidebarGroup _area;

    /// <summary>Folded, the area whose pages are over the page; null for none.</summary>
    private SidebarGroup? _floating;

    /// <summary>The last one that was: its pages stay in the drawer while it slides away.</summary>
    private SidebarGroup? _floated;

    /// <summary>
    /// The page each area was left on since the window opened, kept in the settings as it closes (see KeepPlaces): writing it
    /// on every page switch would have every page read the settings again.
    /// </summary>
    private readonly Dictionary<string, string> _last = [];

    private SidebarGroup? Here => EntryOf(_selected) is { } entry ? GroupOf(entry) : null;

    /// <summary>The area whose pages show: beside the rail, or over the page while folded.</summary>
    public SidebarGroup Area => Folded ? _floating ?? _floated ?? Here ?? _area : _area;

    /// <summary>The pages are there to see: beside the rail, or over the page.</summary>
    public bool PagesShown => !Folded || _floating is not null;

    /// <summary>They're over the page.</summary>
    public bool PagesFloat => Folded && _floating is not null;

    /// <summary>They came out because the pointer rested on an area: they go again once it leaves. Pressed for, they stay until a page is picked, Esc or a press on the page.</summary>
    public bool PagesPeek { get; private set; }

    /// <summary>An area's pages out over the page, or away (null).</summary>
    private void Out(SidebarGroup? group, bool peek)
    {
        _floating = group;
        if (group is not null) { _floated = group; GoneAtOnce = false; }
        PagesPeek = group is not null && peek;
        Update();
    }

    /// <summary>Folded, the pointer rests on an area: its pages come out (approved mock-up 2026-12-01). Not Home's, a page on its own; another area's names take the place of the ones out.</summary>
    public void Peek(SidebarGroup group)
    {
        if (!Folded || !group.HasHeading || _floating == group) return;
        Out(group, peek: _floating is null || PagesPeek);
    }

    /// <summary>The press on an area was the mouse's: folded, its pages are already out under the pointer, so it opens the page last open there. Set by the window.</summary>
    internal Func<bool>? ByMouse { get; set; }

    /// <summary>
    /// An area's button: the page last open there. Folded, the keyboard or a touch brings its pages over the page instead, and
    /// a second press takes them away; an area with one page just opens it.
    /// </summary>
    [RelayCommand]
    private void PressArea(SidebarGroup? group)
    {
        if (group is null) return;
        bool mouse = ByMouse?.Invoke() == true;
        var land = Land(group);
        bool one = land is not null && group.ShownPages.Count <= 1 && !group.OffersNewDashboard;
        if (Folded && (land is null || (!one && !mouse)))
        {
            // Dashboards with none yet has only "New dashboard" to show, however it's pressed.
            Out(_floating == group && !mouse ? null : group, peek: mouse);
            return;
        }
        ClosePages(picked: land is not null && land.Key != _selected);
        // Dashboards with none yet, or the area of the page on screen: its pages, beside the rail.
        if (land is null || land.Key == _selected)
        {
            _area = group;
            Update();
        }
        else _go(land.Key);
    }

    /// <summary>An area's pages brought for a tip that points at them: they stay until <see cref="LetGo"/>.</summary>
    internal bool Bring(SidebarGroup group)
    {
        if (!Folded) return false;
        Out(group, peek: false);
        return true;
    }

    /// <summary>They're the pointer's now: they go once it leaves.</summary>
    internal void LetGo() => PagesPeek = _floating is not null;

    /// <summary>The pages over the page go away (one was picked, the pointer left, Esc, or a press on the page).</summary>
    /// <param name="picked">A page was picked: they go at once (see <see cref="GoneAtOnce"/>).</param>
    public void ClosePages(bool picked = false)
    {
        if (_floating is null) return;
        GoneAtOnce = picked;
        Out(null, peek: false);
    }

    /// <summary>
    /// The pages over the page went because a page was picked: the window takes them away at once, with no slide. The page
    /// that opens is built and fills in on the same thread as the slide, and a slow one (Timeline's first visit) froze the
    /// box half faded (user, 2026-12-09). Read and cleared by the window.
    /// </summary>
    internal bool GoneAtOnce { get; set; }

    /// <summary>The page an area opens: the one it was left on while that's there to see, else its first.</summary>
    private NavEntry? Land(SidebarGroup group)
    {
        string? last = _last.GetValueOrDefault(group.Key) ?? S.Tabs.GetValueOrDefault(group.Key);
        return group.Pages.FirstOrDefault(p => p.Key == last && !IsHidden(p.Key)) ?? group.Pages.FirstOrDefault(p => !IsHidden(p.Key)) ?? group.Pages.FirstOrDefault(p => p.IsSelected);
    }

    /// <summary>The page to show for an address: one of 1.24's pages that held others opens the one it was left on; anything else is itself.</summary>
    public string Resolve(string page)
    {
        if (OldPages.All.FirstOrDefault(p => p.Key == page) is not { } old) return page;
        if (_selected is { } open && old.Parts.Contains(open)) return open;
        string? last = S.Tabs.GetValueOrDefault(page);
        return old.Parts.FirstOrDefault(p => p == last && !IsHidden(p)) ?? old.Parts.FirstOrDefault(p => !IsHidden(p)) ?? old.Parts[0];
    }

    /// <summary>A page opened: its area's pages are the ones beside the rail, it's where that area is next opened, and what it had to say has been seen.</summary>
    private void Arrived(string page)
    {
        if (_floating is not null) GoneAtOnce = true;
        _floating = null;
        PagesPeek = false;
        _says = [.. _says.Where(s => s.Page != page)];
        _seen[page] = DateTime.Now;
        if (Here is not { } here) return;
        _area = here;
        _last[here.Key] = page;
    }

    /// <summary>A page switched, moved or renamed on All pages: its area's pages are the ones beside the rail, and its row lights for a moment.</summary>
    private void Follow(NavEntry entry, bool light = true)
    {
        if (_selected != AllPagesKey || GroupOf(entry) is not { } group) return;
        if (_area != group)
        {
            _area = group;
            Update();
        }
        if (!light || Folded || IsHidden(entry.Key) || !Services.Motion.Enabled) return;
        entry.IsLit = false;
        entry.IsLit = true;
        _unlight ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.3) };
        _unlight.Tick -= Unlight;
        _unlight.Tick += Unlight;
        _unlight.Stop();
        _unlight.Start();
    }

    private System.Windows.Threading.DispatcherTimer? _unlight;
    private void Unlight(object? sender, EventArgs e)
    {
        _unlight?.Stop();
        foreach (var entry in _entries) entry.IsLit = false;
    }

    /// <summary>The window is closing: which page each area was left on is kept for the next time.</summary>
    internal void KeepPlaces()
    {
        if (_last.All(t => S.Tabs.GetValueOrDefault(t.Key) == t.Value)) return;
        _settings.Update(s => { foreach (var (area, page) in _last) s.Sidebar.Tabs[area] = page; });
    }

    /// <summary>The rail and the pages beside it, as they are now. Runs on every page switch: each is told only what changed.</summary>
    private void SyncAreas()
    {
        var says = _says.Where(s => EntryOf(s.Page) is { } e && !IsHidden(e.Key)).ToList();
        foreach (var e in _entries) e.SayText = says.Count == 0 ? null : says.FirstOrDefault(s => s.Page == e.Key)?.Text;
        var speaking = says.Select(s => GroupOf(EntryOf(s.Page)!)!).ToHashSet();
        SidebarGroup? here = Here, on = Folded ? here : _area;
        var area = Area;
        foreach (var group in Groups)
        {
            group.SyncRail(on, here, speaking.Contains(group));
            group.IsPages = group == area;
            group.IsHot = Folded && group == _floating;
        }
        // Only for another area: the pages beside it already show theirs. In the box over the page it's that area's own.
        var say = says.FirstOrDefault(s => GroupOf(EntryOf(s.Page)!) == area == Folded);
        Say = say is null ? null : new SayLine(Folded ? EntryOf(say.Page)!.Title : GroupOf(EntryOf(say.Page)!)!.Title, say.Text, say);
        string now = $"{area.Key}|{Folded}|{_floating?.Key}";
        if (now == _areaShown) return;
        _areaShown = now;
        Notify(nameof(Area), nameof(PagesShown), nameof(PagesFloat));
    }
    private string? _areaShown;

    // ── Something to say ──

    private IReadOnlyList<PageSay> _says = [];
    private readonly Dictionary<string, DateTime> _seen = [];

    /// <summary>At the foot of the pages: a page with something to say, of another area, or folded of the area in the box; null for none (nothing shows then).</summary>
    [ObservableProperty] private SayLine? _say;

    /// <summary>The notifications that name a page, newest first (the shell tells it as they come and are read). One whose page was open since is left out.</summary>
    internal void SetSays(IEnumerable<PageSay> says)
    {
        _says = [.. says.Where(s => s.Page != _selected && !(_seen.TryGetValue(s.Page, out var at) && at >= s.Time))];
        SyncAreas();
    }

    [RelayCommand]
    private void OpenSay() => Say?.Of.Open();

    // ── The second GPU ──

    /// <summary>The second GPU's name, on a PC with one; null otherwise.</summary>
    public string? SecondGpu { get; private set; }

    /// <summary>The PC's GPUs are known: a second one has a page of its own, after the GPU's.</summary>
    internal void SetSecondGpu(string? name)
    {
        if (name is null) return; // one seen stays: its page may be open
        SecondGpu = name;
        if (EntryOf(SecondGpuKey) is { } already)
        {
            already.DescriptionChanged();
            return;
        }
        var entry = new NavEntry(SecondGpuKey, TitleOf(SecondGpuKey), IconOf("gpu")!, HardwareSection, this);
        _selecting = true; // ticked if it's the page on screen: that opens nothing
        entry.IsSelected = _selected == SecondGpuKey;
        _selecting = false;
        _entries.Insert(_entries.FindIndex(e => e.Key == "gpu") + 1, entry);
        Arrange();
        if (entry.IsSelected) Arrived(SecondGpuKey);
        Update();
    }

    // ── Finding pages (Ctrl+K, and All pages' find box) ──

    /// <summary>A page's name as the window shows it ("Timeline"): the person's own for it, or its own; a dashboard's.</summary>
    public string? PageName(string key) => EntryOf(key)?.Title;

    /// <summary>Other words a page is looked for by: the names it had, the page it was a tab of, the area it's in.</summary>
    private IEnumerable<string> WordsFor(NavEntry entry)
    {
        if (entry.Key == "crashes")
            foreach (var word in Lang.T("shut off, shutdown, blue screen, BSOD, freeze").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) yield return word;
        if (entry.Key == "timeline") yield return Lang.T("Changes"); // its name in 1.24
        foreach (var old in OldPages.All)
            if (old.Parts.Contains(entry.Key)) yield return Lang.T(old.Title);
        if (GroupOf(entry) is { HasHeading: true } area) yield return area.Title;
    }

    private static bool Has(string text, string find) => text.Contains(find, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>How well what's typed names a page: 0 its name's start, 1 in its name, 2 another word for it, 3 what it's for; null not at all.</summary>
    private int? Rank(string find, NavEntry entry)
    {
        if (entry.Title.StartsWith(find, StringComparison.CurrentCultureIgnoreCase) || entry.BuiltInTitle.StartsWith(find, StringComparison.CurrentCultureIgnoreCase)) return 0;
        if (Has(entry.Title, find) || Has(entry.BuiltInTitle, find)) return 1;
        if (WordsFor(entry).Any(w => Has(w, find))) return 2;
        return Has(entry.Description, find) ? 3 : null;
    }

    /// <summary>A page matches what's typed in All pages' find box: by its name, another word for it, or what it's for.</summary>
    internal bool Matches(NavEntry entry, string find) => Rank(find, entry) is not null;

    /// <summary>
    /// The pages a few typed words name, for Ctrl+K: names first, then other words for a page, then what it's for; at most
    /// four, none for a long question (that's for the AI).
    /// </summary>
    public IReadOnlyList<NavEntry> Find(string? text)
    {
        text = text?.Trim() ?? "";
        if (text.Length < 2 || text.Length > 30 || text.Contains('\n')) return [];
        return [.. _entries.Select(e => (Entry: e, Rank: Rank(text, e))).Where(f => f.Rank is not null).OrderBy(f => f.Rank).Select(f => f.Entry).Take(4)];
    }
}
