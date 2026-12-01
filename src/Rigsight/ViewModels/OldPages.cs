using Rigsight.Core;

namespace Rigsight.ViewModels;

/// <summary>
/// A page of 1.24 that held two or three pages as its tabs. They're pages of their own again (2026-11-30); its key still
/// opens the one of them it was left on, its name still finds them, and past What's new lines still name it.
/// </summary>
/// <param name="Title">Its name in English, shown translated.</param>
public sealed record OldPage(string Key, string Title, IReadOnlyList<string> Parts);

/// <summary>The pages of 1.24 that aren't any more.</summary>
public static class OldPages
{
    public static readonly IReadOnlyList<OldPage> All =
    [
        new("crashes-changes", Lang.Key("Crashes & Changes"), ["crashes", "timeline"]),
        new("cpu-gpu", Lang.Key("CPU & GPU"), ["cpu", "gpu"]),
        new("on-screen", Lang.Key("On screen"), ["widgets", "overlay", "taskbar"]),
    ];

    /// <summary>The first of the pages it held, for a page of before; any other key as it is.</summary>
    public static string FirstPartOf(string key) => All.FirstOrDefault(p => p.Key == key)?.Parts[0] ?? key;
}
