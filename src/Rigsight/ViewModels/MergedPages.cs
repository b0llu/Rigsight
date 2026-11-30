using Rigsight.Core;

namespace Rigsight.ViewModels;

/// <summary>
/// A page that holds two or three pages of before 1.24 as its tabs (approved mock-up 2026-11-28). The old pages keep their
/// keys: every link, notification, setting and export goes on naming "widgets" or "timeline", and the window shows that tab.
/// </summary>
/// <param name="key">The page's own key: its row in the sidebar. Opened by it, the page shows the tab it was left on.</param>
/// <param name="title">Its name in English, shown translated.</param>
/// <param name="group">The sidebar group it's in until moved.</param>
/// <param name="parts">The old pages, as its tabs from left to right. Whether each is shown, its name and its place in the sidebar stay saved under its own key.</param>
public sealed class MergedPage(string key, string title, string icon, string group, params string[] parts)
{
    public string Key { get; } = key;
    public string Title { get; } = title;
    public string Icon { get; } = icon;
    public string Group { get; } = group;
    public IReadOnlyList<string> Parts { get; } = parts;

    /// <summary>One of its tabs, or the page itself.</summary>
    public bool Owns(string page) => page == Key || Parts.Contains(page) || (page == MergedPages.SecondGpu && Key == MergedPages.CpuGpu);

    /// <summary>The old page a tab is shown and hidden with: itself, or the GPU for the second GPU's tab.</summary>
    public static string PartOf(string tab) => tab == MergedPages.SecondGpu ? "gpu" : tab;

    /// <summary>
    /// The tabs to show: the ones that aren't hidden, and one opened from a link for as long as the page stays open
    /// (<paramref name="visited"/>). With every one hidden the page itself is what's hidden, so opening it anyway (All
    /// pages, a link) shows all of them.
    /// </summary>
    public IReadOnlyList<string> Tabs(Func<string, bool> hidden, IReadOnlySet<string> visited, bool secondGpu)
    {
        IReadOnlyList<string> all = Key == MergedPages.CpuGpu && (secondGpu || visited.Contains(MergedPages.SecondGpu)) ? [.. Parts, MergedPages.SecondGpu] : Parts;
        if (Parts.All(hidden)) return all;
        return [.. all.Where(t => !hidden(PartOf(t)) || visited.Contains(t))];
    }

    /// <summary>The old page the sidebar's row is, when only one of them is shown; null otherwise.</summary>
    public string? Single(Func<string, bool> hidden) => Parts.Where(p => !hidden(p)).ToList() is [var only] ? only : null;

    /// <summary>The tab it opens on: the one it was left on while that's there, else the first.</summary>
    public static string Land(string? last, IReadOnlyList<string> tabs) => last is not null && tabs.Contains(last) ? last : tabs[0];

    /// <summary>
    /// The old page whose saved place the page takes in the sidebar: the first in the saved order among the ones shown (all
    /// of them when none is), so a page someone had moved stays about where they put it.
    /// </summary>
    public string PlaceOf(Func<string, bool> hidden, IReadOnlyList<string> order)
    {
        var from = Parts.Where(p => !hidden(p)).ToList();
        if (from.Count == 0) from = [.. Parts];
        int At(string p) { for (int i = 0; i < order.Count; i++) if (order[i] == p) return i; return int.MaxValue; }
        return from.MinBy(At)!;
    }
}

/// <summary>The pages made of tabs (1.24): 21 pages became 17.</summary>
public static class MergedPages
{
    public const string CrashesChanges = "crashes-changes", CpuGpu = "cpu-gpu", OnScreen = "on-screen";

    /// <summary>The second GPU's tab, on a PC that has one. Not an old page: it's shown and hidden with the GPU's.</summary>
    public const string SecondGpu = "gpu2";

    public static readonly IReadOnlyList<MergedPage> All =
    [
        new(CrashesChanges, Lang.Key("Crashes & Changes"), "", SidebarViewModel.MainSection, "crashes", "timeline"),
        new(CpuGpu, Lang.Key("CPU & GPU"), "", SidebarViewModel.HardwareSection, "cpu", "gpu"),
        new(OnScreen, Lang.Key("On screen"), "", SidebarViewModel.HardwareSection, "widgets", "overlay", "taskbar"),
    ];

    /// <summary>The page a tab (or the page itself) belongs to; null for a page of its own.</summary>
    public static MergedPage? Of(string? page) => page is null ? null : All.FirstOrDefault(m => m.Owns(page));
}
