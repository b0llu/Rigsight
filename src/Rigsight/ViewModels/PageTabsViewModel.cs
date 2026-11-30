using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Rigsight.ViewModels;

/// <summary>A tab of a page that holds more than one old page: its name, a small note beside it (the part's name on CPU and GPU) and what it is, on hover.</summary>
public sealed partial class PageTab(string key, Action<string> open) : ObservableObject
{
    public string Key { get; } = key;

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _note = "";
    [ObservableProperty] private string? _tip;

    /// <summary>The tab shown. Bound two-way to its button: picking it opens its page (a press, the keyboard or a screen reader).</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set { if (value && !_isSelected) open(Key); }
    }
    private bool _isSelected;

    /// <summary>The page changed: this is, or isn't, the tab on screen.</summary>
    internal void Show(bool selected)
    {
        if (_isSelected == selected) return;
        _isSelected = selected;
        OnPropertyChanged(nameof(IsSelected));
    }
}

/// <summary>What a tab says: its name, the note beside it, its hover, and its own page's title for when it's the only one.</summary>
public sealed record PageTabWords(string Title, string Note, string? Tip, string OwnTitle);

/// <summary>
/// The header of a page made of tabs: its title and the tabs to show. One for each such page, shared by the headers of its
/// tabs' views, so going from one tab to another moves nothing.
/// </summary>
public sealed partial class PageTabsViewModel(MergedPage page, Action<string> open) : ObservableObject
{
    public MergedPage Page { get; } = page;

    /// <summary>The page's name, or its only tab's own.</summary>
    [ObservableProperty] private string _title = "";

    /// <summary>More than one tab: the row of them shows. One alone is just that page.</summary>
    [ObservableProperty] private bool _showTabs;

    public ObservableCollection<PageTab> Items { get; } = [];

    /// <summary>A tab was opened by the keyboard: the header of the page it opened takes the keyboard to that tab (PageHeader).</summary>
    public bool TakeFocus { get; set; }

    /// <summary>The tabs as they are now; only what changed is touched, so a page switch costs nothing.</summary>
    internal void Sync(IReadOnlyList<string> tabs, string? selected, string mergedTitle, Func<string, PageTabWords> words)
    {
        if (!Items.Select(t => t.Key).SequenceEqual(tabs))
        {
            foreach (var gone in Items.Where(t => !tabs.Contains(t.Key)).ToList()) Items.Remove(gone);
            for (int i = 0; i < tabs.Count; i++)
                if (i >= Items.Count || Items[i].Key != tabs[i]) Items.Insert(i, new PageTab(tabs[i], open));
        }
        string own = mergedTitle;
        foreach (var t in Items)
        {
            var w = words(t.Key);
            (t.Title, t.Note, t.Tip) = (w.Title, w.Note, w.Tip);
            t.Show(t.Key == selected);
            own = w.OwnTitle;
        }
        ShowTabs = Items.Count > 1;
        Title = Items.Count == 1 ? own : mergedTitle;
    }
}
