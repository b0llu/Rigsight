using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;

namespace Rigsight.ViewModels;

/// <summary>
/// One page on All pages: its icon and name, a NEW tag while an update's page waits to be opened, one line beside it (its
/// figure right now where it has one, else what it's for) and the switch that shows it in the sidebar. While arranging it
/// has a grip and a pencil too.
/// </summary>
public sealed partial class AllPageTile(NavEntry entry, SidebarViewModel sidebar, Action<string> open) : ObservableObject
{
    public NavEntry Entry { get; } = entry;
    public string Key => Entry.Key;
    public string Icon => Entry.Icon;
    public string Name => Entry.Title;
    public bool IsNewPage => Entry.IsNewPage;

    /// <summary>Home is always in the sidebar, and first: its row has no switch and no grip.</summary>
    public bool CanHide => Entry.CanHide;

    /// <summary>The line beside the name: a live figure ("CPU 50°, GPU 47°") or what the page is for.</summary>
    [ObservableProperty] private string _line = entry.Description;

    /// <summary>The line is a figure right now (brighter than a description).</summary>
    [ObservableProperty] private bool _isLive;

    /// <summary>The switch: shown in the sidebar, in its area. Off takes a new page out of the sidebar at once.</summary>
    public bool IsShown
    {
        get => !sidebar.IsHidden(Key);
        set { if (value == IsShown) return; sidebar.SetShown(Entry, value); OnPropertyChanged(); }
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(IsShown));
        OnPropertyChanged(nameof(IsNewPage));
        OnPropertyChanged(nameof(Name));
    }

    /// <summary>A press on the row opens the page; not while arranging.</summary>
    [RelayCommand]
    private void Open()
    {
        if (!sidebar.IsEditing) open(Key);
    }
}

/// <summary>An area on All pages: its icon and name, and its pages in the sidebar's order (Home heads the first).</summary>
public sealed partial class PageSection(SidebarGroup group, SidebarViewModel sidebar) : ObservableObject
{
    public SidebarGroup Group { get; } = group;
    public SidebarViewModel Sidebar { get; } = sidebar;
    public ObservableCollection<AllPageTile> Tiles { get; } = [];

    /// <summary>It has no page: a place to drop one.</summary>
    [ObservableProperty] private bool _isEmpty;

    /// <summary>A page dragged over it lands at its end.</summary>
    [ObservableProperty] private bool _isDropTarget;

    /// <summary>The rows as they are now; only what is out of place is touched, so a name being typed keeps its box.</summary>
    internal void Sync(IReadOnlyList<AllPageTile> wanted)
    {
        foreach (var gone in Tiles.Except(wanted).ToList()) Tiles.Remove(gone);
        for (int i = 0; i < wanted.Count; i++)
        {
            int at = Tiles.IndexOf(wanted[i]);
            if (at < 0) Tiles.Insert(i, wanted[i]);
            else if (at != i) Tiles.Move(at, i);
        }
        IsEmpty = Tiles.Count == 0;
    }
}

/// <summary>
/// All pages (approved mock-ups 2026-11-24 and 2026-11-30): every page, a list for each area in the sidebar's own order, with
/// a find box, and where the sidebar is arranged (Arrange: grips, pencils and Reset). It's fixed above Settings in the
/// sidebar, so the sidebar never has to hold every page.
/// </summary>
public sealed partial class AllPagesViewModel : ObservableObject
{
    private readonly SidebarViewModel _sidebar;
    private readonly LiveData _live;
    private readonly Action<string> _open;
    private readonly Dictionary<string, AllPageTile> _tiles = [];
    private readonly List<PageSection> _sections;

    public AllPagesViewModel(SidebarViewModel sidebar, LiveData live, Action<string> open)
    {
        _sidebar = sidebar;
        _live = live;
        _open = open;
        _sections = [.. sidebar.Groups.Where(g => g.HasHeading).Select(g => new PageSection(g, sidebar))];
        _sidebar.Changed += SidebarChanged;
        _sidebar.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SidebarViewModel.IsEditing)) { Filter = ""; Rebuild(); } };
        Rebuild();
    }

    /// <summary>The sidebar it lists and arranges.</summary>
    public SidebarViewModel Sidebar => _sidebar;

    /// <summary>
    /// The sidebar changes on every page switch: the page is built again only while it's on screen (and once it's shown
    /// again after), so switching pages costs nothing here. Gone pages lose their tiles at once all the same.
    /// </summary>
    private void SidebarChanged()
    {
        _dirty = true;
        if (_isShown) Rebuild();
        else DropGone();
    }

    private bool _dirty, _isShown;

    /// <summary>All pages is the page on screen (set by the window).</summary>
    public bool IsShown
    {
        get => _isShown;
        set { _isShown = value; if (value && _dirty) Rebuild(); }
    }

    /// <summary>A page that's gone (a deleted dashboard) leaves no tile behind: the tile would keep the dashboard in memory.</summary>
    private void DropGone()
    {
        if (_tiles.Count == 0) return;
        var live = _sidebar.Entries.ToHashSet();
        foreach (var gone in _tiles.Where(t => !live.Contains(t.Value.Entry)).Select(t => t.Key).ToList())
        {
            foreach (var section in _sections) section.Tiles.Remove(_tiles[gone]);
            _tiles.Remove(gone);
        }
    }

    /// <summary>The areas that show, in the sidebar's order: left and right together.</summary>
    public IReadOnlyList<PageSection> Sections => [.. _sections.Where(s => Left.Contains(s) || Right.Contains(s))];

    /// <summary>The two columns of areas.</summary>
    public ObservableCollection<PageSection> Left { get; } = [];
    public ObservableCollection<PageSection> Right { get; } = [];

    /// <summary>The find box: a page's name or what it's for.</summary>
    [ObservableProperty] private string _filter = "";
    partial void OnFilterChanged(string value) => Rebuild();

    /// <summary>Nothing matches what's typed.</summary>
    public bool NothingFound => Left.Count + Right.Count == 0;

    private AllPageTile TileOf(NavEntry entry)
    {
        if (!_tiles.TryGetValue(entry.Key, out var tile) || tile.Entry != entry) _tiles[entry.Key] = tile = new AllPageTile(entry, _sidebar, _open);
        return tile;
    }

    /// <summary>The lists again: after a switch, a move, a new page opened, or the find box.</summary>
    public void Rebuild()
    {
        string find = Filter.Trim();
        bool Matches(NavEntry e) => find.Length == 0 || _sidebar.Matches(e, find);

        _dirty = false;
        DropGone();

        // Home, the one page of its area, heads the first area's list rather than one of its own.
        var home = _sidebar.HomeGroup.Pages.Where(Matches).Select(TileOf).ToList();
        var shown = new List<PageSection>();
        foreach (var section in _sections)
        {
            var tiles = section.Group.Pages.Where(Matches).Select(TileOf).ToList();
            if (home.Count > 0) { tiles.InsertRange(0, home); home = []; }
            section.Sync(tiles);
            if (tiles.Count > 0 || (_sidebar.IsEditing && find.Length == 0)) shown.Add(section);
        }
        foreach (var tile in _tiles.Values) tile.Refresh();

        // Each goes under the shorter column. While arranging a column keeps the areas it has: none jumps across as pages move.
        var left = new List<PageSection>();
        var right = new List<PageSection>();
        int leftRows = 0, rightRows = 0;
        bool keep = _sidebar.IsEditing && find.Length == 0 && shown.All(s => Left.Contains(s) || Right.Contains(s));
        foreach (var section in shown)
        {
            bool toLeft = keep ? Left.Contains(section) : leftRows <= rightRows;
            (toLeft ? left : right).Add(section);
            if (toLeft) leftRows += section.Tiles.Count + 2; else rightRows += section.Tiles.Count + 2;
        }
        bool had = !NothingFound;
        Sync(Left, left);
        Sync(Right, right);
        if (had == NothingFound) OnPropertyChanged(nameof(NothingFound));
        RefreshFigures();
    }

    private static void Sync(ObservableCollection<PageSection> column, List<PageSection> wanted)
    {
        if (column.SequenceEqual(wanted)) return;
        column.Clear();
        foreach (var s in wanted) column.Add(s);
    }

    /// <summary>The live lines, each tick while the page is open: the pages whose figure says more than their description.</summary>
    public void RefreshFigures()
    {
        foreach (var tile in _tiles.Values)
        {
            string? figure = FigureOf(tile.Key);
            tile.IsLive = figure is not null;
            tile.Line = figure ?? tile.Entry.Description;
        }
    }

    private string? FigureOf(string key)
    {
        switch (key)
        {
            case "temperatures": return Pair(_live.CpuTemp, _live.GpuTemp);
            case "power": return Pair(_live.CpuPower, _live.GpuPower);
            case "fans":
            {
                var spinning = _live.Fans.Where(f => f.Value is > 0).ToList();
                if (spinning.Count == 0) return null;
                string fastest = spinning.Max(f => f.Value!.Value).ToString("N0", CultureInfo.CurrentCulture);
                return spinning.Count == 1 ? Lang.T($"1 spinning, at {fastest} rpm") : Lang.T($"{spinning.Count} spinning, up to {fastest} rpm");
            }
            case "memory": return string.IsNullOrEmpty(_live.RamText) ? null : Lang.T($"{_live.RamText} in use");
            case "storage": return _live.Drives.Count switch { 0 => null, 1 => Lang.T("1 drive"), var n => Lang.T($"{n} drives") };
            default: return null;
        }
    }

    /// <summary>
    /// "CPU 50°, GPU 47°": both parts when both read, else the one that does. A zero isn't a reading here (a CPU read
    /// without admin rights gives 0 W): that part is left out rather than shown as nothing drawn.
    /// </summary>
    private static string? Pair(Models.SensorItem? cpu, Models.SensorItem? gpu)
    {
        bool hasCpu = cpu?.Value is > 0, hasGpu = gpu?.Value is > 0;
        if (hasCpu && hasGpu) return Lang.T($"CPU {cpu!.ShortValue}, GPU {gpu!.ShortValue}");
        if (hasCpu) return Lang.T($"CPU {cpu!.ShortValue}");
        if (hasGpu) return Lang.T($"GPU {gpu!.ShortValue}");
        return null;
    }
}
