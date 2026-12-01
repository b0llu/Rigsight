using System.Windows.Media;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Stability;

namespace Rigsight.ViewModels;

/// <summary>
/// How each kind of change looks on Timeline (1.24.0, approved mock-up): one palette colour a kind, the same on the rows'
/// icons, the day dots, the calendar's dots and the kind list. Never green, amber or red: those stay the problems'.
/// </summary>
internal static class TimelineKinds
{
    /// <summary>A kind's palette brush: drivers violet, Windows blue, apps and games pink, hardware cyan, the rest grey.</summary>
    public static string BrushOf(ChangeKind kind) => kind switch
    {
        ChangeKind.Driver => "PurpleBrush",
        ChangeKind.WindowsUpdate or ChangeKind.Windows => "CpuBrush",
        ChangeKind.AppInstalled or ChangeKind.AppRemoved or ChangeKind.AppUpdated or ChangeKind.GameUpdated => "PinkBrush",
        ChangeKind.Hardware or ChangeKind.Firmware => "GpuBrush",
        _ => "MutedBrush",
    };

    /// <summary>The colour square beside a kind in the kind list; null for a list that isn't one kind of change.</summary>
    public static string? BrushOf(string filter) => TimelineViewModel.KindsOf(filter) is [var first, ..] ? BrushOf(first)
        : filter is TimelineViewModel.MarkedKey or TimelineViewModel.DelaysKey ? "PurpleBrush" : null;

    /// <summary>The same colour for a chart that draws it.</summary>
    public static SolidColorBrush Ink(ChangeKind kind) => ChartPaint.Brush(ChartPaint.Res(BrushOf(kind).Replace("Brush", "Color"), 0xA3));

    public static string IconOf(ChangeKind kind) => TimelineViewModel.IconOf(kind);

    /// <summary>
    /// A change that can move the whole PC: a graphics driver, the BIOS, a part, a new Windows. On a soft panel with a
    /// coloured icon and a rail, where a routine update is one quiet line.
    /// </summary>
    public static bool IsBig(SystemChange c) => c.IsGraphicsDriver || c.Kind is ChangeKind.Hardware or ChangeKind.Firmware or ChangeKind.Windows;

    /// <summary>A day's dot goes by its first of these, when it has no problem and nothing big.</summary>
    private static readonly string[] Order = ["CpuBrush", "PurpleBrush", "GpuBrush", "MutedBrush", "PinkBrush"];

    /// <summary>
    /// A day's dot: its worst problem's colour, else its big change's, else the first kind on it; whether it's a larger one
    /// (a problem or a big change). A day with only marks keeps their colour; one with only lines about RigSight's background agent is faint.
    /// </summary>
    public static (string Brush, bool Big) NodeOf(IReadOnlyCollection<SystemChange> changes, IReadOnlyCollection<Services.TimelineProblem> problems, IReadOnlyCollection<Services.TimelineMark> marks)
    {
        var real = problems.Where(p => !p.Outside).ToList();
        if (real.Count > 0) return (real.Any(p => p.IsCritical) ? "HotBrush" : "WarmBrush", true);
        if (changes.FirstOrDefault(IsBig) is { } big) return (BrushOf(big.Kind), true);
        if (changes.Count > 0) return (changes.Select(c => BrushOf(c.Kind)).MinBy(b => Array.IndexOf(Order, b))!, false);
        if (problems.Count > 0) return ("MutedBrush", false);
        if (marks.Any(m => m is { Sound: false, Agent: null })) return ("PurpleBrush", false);
        return (marks.Any(m => m.Sound) ? "WarmBrush" : "FaintBrush", false);
    }

    /// <summary>The calendar's dots for a day, up to three: problems first, then its kinds of change.</summary>
    public static List<string> DotsOf(IReadOnlyCollection<SystemChange> changes, IReadOnlyCollection<Services.TimelineProblem> problems, IReadOnlyCollection<Services.TimelineMark> marks)
    {
        var dots = new List<string>();
        void Add(string brush) { if (dots.Count < 3 && !dots.Contains(brush)) dots.Add(brush); }
        foreach (var p in problems.OrderByDescending(p => p.IsCritical)) Add(p.Outside ? "MutedBrush" : p.IsCritical ? "HotBrush" : "WarmBrush");
        foreach (var b in changes.Select(c => BrushOf(c.Kind)).Distinct().OrderBy(b => Array.IndexOf(Order, b))) Add(b);
        if (dots.Count == 0) Add(NodeOf(changes, problems, marks).Brush);
        return dots;
    }

    /// <summary>
    /// A change's title without the version it went to, where the versions stand beside it ("Google Chrome updated" with
    /// "141.0.7390.55 → 141.0.7390.66"), the versions as shown, or null where there's no pair to show.
    /// </summary>
    public static (string Title, string From, string To)? Versions(SystemChange c)
    {
        if (c.Was is not { Length: > 0 } was || c.Now is not { Length: > 0 } now) return null;
        if (c.Kind is ChangeKind.Storage or ChangeKind.Fans or ChangeKind.TaskEnded or ChangeKind.GameUpdated) return null;
        string tail = $" to {now}";
        // A power plan's name is Windows' own words for it, translated where RigSight knows it.
        string Value(string v) => c.Kind == ChangeKind.Setting ? Lang.T(v) : v;
        if (c.Title.EndsWith(tail, StringComparison.Ordinal)) return (SavedText.Show(c.Title[..^tail.Length]), Value(was), Value(now));
        // A driver's own line: "NVIDIA graphics driver 621.01".
        if (c.Kind == ChangeKind.Driver && !Lang.Translating && c.Title.EndsWith(" " + now, StringComparison.Ordinal)) return (c.Title[..^(now.Length + 1)], was, now);
        return null;
    }

    /// <summary>
    /// Where the new version starts to differ from the old one, at a whole part ("141.0.7390.55" and "141.0.7390.66" share
    /// "141.0.7390."): the shared start and the rest. Two that share nothing are all rest.
    /// </summary>
    public static (string Same, string Changed) Split(string from, string to)
    {
        if (from.Length == 0) return ("", to);
        int i = 0;
        while (i < from.Length && i < to.Length && from[i] == to[i]) i++;
        // Back to the start of the part it differs in: digits and letters stay whole ("F65" and "F66d").
        while (i > 0 && char.IsLetterOrDigit(to[i - 1])) i--;
        return i >= to.Length ? ("", to) : (to[..i], to[i..]);
    }
}
