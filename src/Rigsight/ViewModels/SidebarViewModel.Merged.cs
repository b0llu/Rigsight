using CommunityToolkit.Mvvm.ComponentModel;
using Rigsight.Core;

namespace Rigsight.ViewModels;

/// <summary>
/// A page found from what's typed (Ctrl+K): a page of its own, or a tab with the page it's on before it ("On screen ›
/// Overlay"), so people learn where it lives now.
/// </summary>
/// <param name="Page">The page the tab is on; null for a page of its own.</param>
public sealed record PageResult(string Key, string? Page, string Title, string Icon, string Description, bool IsNewPage)
{
    public bool HasPage => Page is not null;

    /// <summary>What a screen reader says.</summary>
    public string Name => Page is null ? Title : $"{Page}, {Title}";
}

// The pages made of tabs (1.24, see MergedPages): their tabs, which one each was left on, and the card that says where
// pages went. What a person set for an old page (shown, name, place) is read from its own key, never moved to a new one.
public sealed partial class SidebarViewModel
{
    /// <summary>The pages made of tabs, each with its title and the tabs to show.</summary>
    public IReadOnlyList<PageTabsViewModel> Merged { get; }

    /// <summary>The header of the page a tab belongs to; null for a page of its own.</summary>
    public PageTabsViewModel? TabsOf(string page) => MergedPages.Of(page) is { } m ? Merged.First(t => t.Page == m) : null;

    // The tab each page was left on since the window opened, kept in the settings as it closes (see KeepTabs): writing it on
    // every tab switch would have every page read the settings again.
    private readonly Dictionary<string, string> _last = [];

    // Hidden tabs opened from a link: theirs for as long as their page stays open.
    private readonly HashSet<string> _visited = [];

    private string _cpuNote = "", _gpuNote = "", _secondGpuNote = "";

    /// <summary>The second GPU's name and whether it's built into the CPU, for its tab; null on a PC with one.</summary>
    public string? SecondGpu { get; private set; }

    /// <summary>The second GPU's line under the title: its name, and that it's built into the CPU where it is.</summary>
    [ObservableProperty] private string _secondGpuLine = "";

    /// <summary>A tab's hover where it isn't fixed (the overlay's names its shortcut): set by the shell.</summary>
    internal Func<string, string?>? TipOf { get; set; }

    /// <summary>The PC's CPU and GPUs are known: their short names go on their tabs, and a second GPU gets its own.</summary>
    internal void SetParts(string cpu, string gpu, string? second, bool secondBuiltIn)
    {
        (_cpuNote, _gpuNote, _secondGpuNote) = (Core.Parts.PartShort.Of(cpu), Core.Parts.PartShort.Of(gpu), Core.Parts.PartShort.Of(second));
        SecondGpu = second;
        SecondGpuLine = second is null ? "" : secondBuiltIn ? Lang.T($"{second} · built into the CPU") : second;
        SyncTabs();
    }

    /// <summary>A tab's hover changed (the overlay's shortcut).</summary>
    internal void TipsChanged() => SyncTabs();

    /// <summary>The page to show for an address: a page made of tabs opens on the tab it was left on; anything else is itself.</summary>
    public string Resolve(string page)
    {
        if (MergedPages.Of(page) is not { } m || m.Key != page) return page;
        // Pressed again while it's open: the tab it's on.
        if (_selected is { } open && m.Owns(open)) return open;
        return MergedPage.Land(_last.GetValueOrDefault(page) ?? S.Tabs.GetValueOrDefault(page), m.Tabs(IsHidden, EmptySet, SecondGpu is not null));
    }

    private static readonly HashSet<string> EmptySet = [];

    /// <summary>The window is closing: which tab each page was left on is kept for the next time.</summary>
    internal void KeepTabs()
    {
        if (_last.All(t => S.Tabs.GetValueOrDefault(t.Key) == t.Value)) return;
        _settings.Update(s => { foreach (var (page, tab) in _last) s.Sidebar.Tabs[page] = tab; });
    }

    /// <summary>A page opened: a tab is remembered for its page, and a hidden one opened from a link stays while its page is open.</summary>
    private void OpenedTab(string page, bool byStart)
    {
        var m = MergedPages.Of(page);
        if (m is null || (_selected is { } was && !m.Owns(was))) _visited.Clear();
        if (m is null) return;
        _last[m.Key] = page;
        if (IsHidden(MergedPage.PartOf(page)) || page == MergedPages.SecondGpu) _visited.Add(page);
        if (!byStart) EndTabsCard();
    }

    private void SyncTabs()
    {
        foreach (var tabs in Merged)
            tabs.Sync(tabs.Page.Tabs(IsHidden, tabs.Page.Owns(_selected ?? "") ? _visited : EmptySet, SecondGpu is not null), _selected, Lang.T(tabs.Page.Title), WordsOf);
    }

    private PageTabWords WordsOf(string tab) => new(
        tab == MergedPages.SecondGpu ? TitleOf(tab) : PartTitle(tab),
        tab switch { "cpu" => _cpuNote, "gpu" => _gpuNote, MergedPages.SecondGpu => _secondGpuNote, _ => "" },
        TipOf?.Invoke(tab), TitleOf(tab));

    /// <summary>An old page's name on its tab: the one the person gave it, or its own.</summary>
    private string PartTitle(string part) => NameOf(part).Trim() is { Length: > 0 } name ? name : TitleOf(part);

    /// <summary>A page's name as the window shows it: a tab's on its page ("Changes"), a page's own in the sidebar, a dashboard's.</summary>
    public string? PageName(string key) => MergedPages.Of(key) is { } m && m.Key != key ? PartTitle(MergedPage.PartOf(key)) : EntryOf(key)?.Title;

    // ── What's saved, by the old pages' keys ──

    /// <summary>The keys a page's choices are saved under: its own, or its old pages'.</summary>
    private static IReadOnlyList<string> KeysOf(NavEntry entry) => entry.Merged?.Parts ?? [entry.Key];

    /// <summary>The saved place a page takes: its own, or one of its old pages'.</summary>
    private string PlaceKeyOf(NavEntry entry) => entry.Merged?.PlaceOf(IsHidden, S.Order) ?? entry.Key;

    /// <summary>The group a page is in until moved. On screen stays under ON SCREEN for someone who gave that heading a name of their own.</summary>
    private string HomeOf(NavEntry entry) => entry.Key == MergedPages.OnScreen && S.HeadingNames.ContainsKey(OnScreenSection) ? OnScreenSection : entry.Home;

    private void Choose(IReadOnlyList<string> keys)
    {
        var fresh = keys.Where(k => !S.Chosen.Contains(k)).ToList();
        if (fresh.Count > 0) _settings.Update(s => s.Sidebar.Chosen.AddRange(fresh));
    }

    internal bool IsPartShown(string part) => !S.Hidden.Contains(part);

    /// <summary>A small check on an All pages tile: one tab of a page shown or hidden. With none left shown the page leaves the sidebar.</summary>
    public void SetPartShown(NavEntry entry, string part, bool shown)
    {
        if (entry.Merged?.Parts.Contains(part) != true || IsPartShown(part) == shown) return;
        if (entry.Owns(_backToAllPages)) _backToAllPages = null;
        Choose([part]);
        Hide(entry, [part], !shown);
        Core.Log.Write("sidebar", $"{part} {(shown ? "shown" : "hidden")} on {entry.Key}");
    }

    /// <summary>The tabs hidden on pages that are in the sidebar.</summary>
    private int HiddenTabs => _entries.Where(e => e.Merged is not null && !IsHidden(e.Key)).Sum(e => e.Merged!.Parts.Count(IsHidden));

    /// <summary>ON SCREEN comes and goes with the pages in it. The list is told of it only when that changed, so an open editor isn't built again for nothing.</summary>
    private void ShowGroups()
    {
        bool on = OnScreenGroup.Pages.Count > 0;
        if (on == _shownGroups.Contains(OnScreenGroup)) return;
        _shownGroups = [.. _groups.Where(g => g != OnScreenGroup || on)];
        OnPropertyChanged(nameof(Groups));
    }

    // ── The Home card: which pages are now tabs, once ──

    private bool TabsCard => S.TabsCard == true;

    /// <summary>The first time this version reads the sidebar: someone who updated gets the card about tabs, a new install never does.</summary>
    /// <param name="metBefore">A version before this one had read the sidebar (1.20.0 to 1.23).</param>
    private void MeetTabs(bool metBefore)
    {
        if (S.TabsCard is not null) return;
        bool updated = !S.AskPages && (metBefore || (Version.TryParse(_settings.Current.WhatsNewSeen, out var from) && from < new Version(1, 24, 0)));
        _settings.Update(s => s.Sidebar.TabsCard = updated);
        Core.Log.Write("sidebar", updated ? "Updated to pages with tabs: the Home card says which" : "Pages with tabs on a new install: no card");
    }

    private void EndTabsCard()
    {
        if (TabsCard) _settings.Update(s => s.Sidebar.TabsCard = false);
    }

    // ── Finding pages (Ctrl+K, and All pages' find box) ──

    /// <summary>Other words a page is looked for by, and the name it had.</summary>
    private static IEnumerable<string> WordsFor(string key) => key switch
    {
        "crashes" => Lang.T("shut off, shutdown, blue screen, BSOD, freeze").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
        "timeline" => [Lang.T("Timeline")],
        _ => [],
    };

    private static bool Has(string text, string find) => text.Contains(find, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>How well what's typed names a page: 0 its name's start, 1 in its name, 2 another word for it, 3 what it's for; null not at all.</summary>
    private static int? Rank(string find, string key, string title, string builtIn, string description)
    {
        if (title.StartsWith(find, StringComparison.CurrentCultureIgnoreCase) || builtIn.StartsWith(find, StringComparison.CurrentCultureIgnoreCase)) return 0;
        if (Has(title, find) || Has(builtIn, find)) return 1;
        if (WordsFor(key).Any(w => Has(w, find))) return 2;
        return Has(description, find) ? 3 : null;
    }

    /// <summary>A part of a page matches what's typed in All pages' find box: it's the one lit on its tile.</summary>
    internal bool PartMatches(string part, string find) => find.Length > 0 && Rank(find, part, PartTitle(part), TitleOf(part), DescriptionOf(part)) is not null;

    /// <summary>A page matches what's typed in All pages' find box: by its name, what it's for, or one of its tabs.</summary>
    internal bool Matches(NavEntry entry, string find) =>
        Rank(find, entry.Key, entry.Title, entry.BuiltInTitle, entry.Description) is not null
        || (entry.Merged is { } m && (Has(Lang.T(m.Title), find) || m.Parts.Any(p => PartMatches(p, find))));

    /// <summary>
    /// The pages a few typed words name, for Ctrl+K: names first, then other words for a page, then what it's for; at most
    /// four, none for a long question (that's for the AI). An old page that's a tab now is found by its own name and shown
    /// with the page it's on; the page by its own name only where no tab's name says it.
    /// </summary>
    public IReadOnlyList<PageResult> Find(string? text)
    {
        text = text?.Trim() ?? "";
        if (text.Length < 2 || text.Length > 30 || text.Contains('\n')) return [];
        var found = new List<(int Rank, PageResult Result)>();
        foreach (var e in _entries)
        {
            if (e.Merged is not { } m)
            {
                if (Rank(text, e.Key, e.Title, e.BuiltInTitle, e.Description) is int rank)
                    found.Add((rank, new(e.Key, null, e.Title, e.Icon, e.Description, e.IsNewPage)));
                continue;
            }
            bool named = false;
            IEnumerable<string> tabs = m.Key == MergedPages.CpuGpu && SecondGpu is not null ? [.. m.Parts, MergedPages.SecondGpu] : m.Parts;
            foreach (var tab in tabs)
            {
                bool second = tab == MergedPages.SecondGpu;
                string title = second ? TitleOf(tab) : PartTitle(tab), about = second ? SecondGpu! : DescriptionOf(tab);
                if (Rank(text, tab, title, TitleOf(tab), about) is not int rank) continue;
                named |= rank < 3;
                // The page before it where the page would show its tabs; alone it's just that page.
                bool onPage = m.Tabs(IsHidden, new HashSet<string> { tab }, SecondGpu is not null).Count > 1;
                found.Add((rank, new(tab, onPage ? MergedName(e) : null, title, IconOf(MergedPage.PartOf(tab))!, about, false)));
            }
            if (!named && (Has(MergedName(e), text) || Has(Lang.T(m.Title), text)))
                found.Add((MergedName(e).StartsWith(text, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1, new(e.Key, null, MergedName(e), m.Icon, e.Description, false)));
        }
        return [.. found.OrderBy(f => f.Rank).Select(f => f.Result).Take(4)];
    }

    /// <summary>The whole page's name, whatever of it is shown: the person's own for it, or its own (All pages' tile, Ctrl+K).</summary>
    internal string MergedName(NavEntry entry) => NameOf(entry.Key).Trim() is { Length: > 0 } name ? name : Lang.T(entry.Merged!.Title);
}
