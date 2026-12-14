using System.Windows.Media;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Stability;

namespace Rigsight.ViewModels;

/// <summary>
/// How each kind of row looks on Timeline (approved mock-up timeline-colours v3, the user 2026-12-08: "each variation needs
/// a proper color"). On this page colour says what happened, which overrides the app's rule of never green, amber or red
/// for a kind: installed and a startup program turned on green, removed and turned off red (the icon only), updated blue,
/// a driver violet, hardware and the BIOS cyan, sound cut-outs amber, drivers keeping the CPU busy orange, problems marked
/// pink, a slow moment lime, settings and the rest grey, a problem red. The same colours on the rows' icons, the day dots, the calendar's
/// dots and the Show list.
/// </summary>
internal static class TimelineKinds
{
    public const string Installed = "GoodBrush", Removed = "HotBrush", Updated = "CpuBrush", Driver = "PurpleBrush", Hardware = "GpuBrush",
        Sound = "WarmBrush", Delay = "OrangeBrush", Marked = "PinkBrush", Slow = "LimeBrush", Other = "MutedBrush", Agent = "FaintBrush", Problem = "HotBrush";

    /// <summary>A kind's palette brush, where the kind alone says it (a startup change goes by its own line, see <see cref="BrushOf(SystemChange)"/>).</summary>
    public static string BrushOf(ChangeKind kind) => kind switch
    {
        ChangeKind.AppInstalled or ChangeKind.Startup => Installed,
        ChangeKind.AppRemoved => Removed,
        ChangeKind.AppUpdated or ChangeKind.GameUpdated or ChangeKind.WindowsUpdate or ChangeKind.Windows => Updated,
        ChangeKind.Driver => Driver,
        ChangeKind.Hardware or ChangeKind.Firmware or ChangeKind.CpuCap => Hardware,
        _ => Other,
    };

    /// <summary>A change's own colour: a startup program turned on green, turned off red, gone and straight back grey.</summary>
    public static string BrushOf(SystemChange c) => c.Kind != ChangeKind.Startup ? BrushOf(c.Kind)
        : c.Title.EndsWith(" now starts with Windows", StringComparison.Ordinal) || c.Title.EndsWith(" turned on at startup", StringComparison.Ordinal) ? Installed
        : c.Title.EndsWith(" no longer starts with Windows", StringComparison.Ordinal) || c.Title.EndsWith(" turned off at startup", StringComparison.Ordinal) ? Removed
        : Other;

    /// <summary>
    /// The colour square beside a list in the Show list: apps, games and Windows blue, drivers violet, driver delays orange,
    /// problems marked pink, hardware cyan, startup green, the rest grey; null for a list that isn't one kind of row.
    /// </summary>
    public static string? BrushOf(string filter) => filter switch
    {
        "apps" or "games" or "windows" => Updated,
        "drivers" => Driver,
        "hardware" => Hardware,
        "startup" => Installed,
        TimelineViewModel.MarkedKey => Marked,
        TimelineViewModel.DelaysKey => Delay,
        TimelineViewModel.SlowKey => Slow,
        _ => TimelineViewModel.KindsOf(filter) is not null ? Other : null,
    };

    /// <summary>A line's mark (a stretch of sound cut-outs, a driver delay, a problem marked, a line about the agent).</summary>
    public static string BrushOf(Services.TimelineMark m) => m.Agent is not null ? Agent : m.Sound ? Sound : m.Delay is not null ? Delay : m.Slow is not null ? Slow : Marked;

    /// <summary>Several changes as one line (a month's "5 startup changes"): their colour when they share one, else the kind's.</summary>
    public static string BrushOf(IReadOnlyCollection<SystemChange> changes) =>
        changes.Select(BrushOf).Distinct().ToList() is [var one] ? one : BrushOf(changes.First().Kind);

    /// <summary>The same colour for a chart that draws it.</summary>
    public static SolidColorBrush Ink(ChangeKind kind) => ChartPaint.Brush(ChartPaint.Res(BrushOf(kind).Replace("Brush", "Color"), 0xA3));

    public static string IconOf(ChangeKind kind) => TimelineViewModel.IconOf(kind);

    /// <summary>
    /// A change that can move the whole PC: a graphics driver, the BIOS, a part, a new Windows. On a soft panel with a
    /// coloured icon and a rail, where a routine update is one quiet line.
    /// </summary>
    public static bool IsBig(SystemChange c) => c.IsGraphicsDriver || c.Kind is ChangeKind.Hardware or ChangeKind.Firmware or ChangeKind.Windows;

    /// <summary>One of the PC's own problems (a blue screen, a sudden shut-off, a graphics driver reset), not one app's, and not a likely power cut.</summary>
    public static bool IsPcProblem(Services.TimelineProblem p) =>
        !p.Outside && p.Kind is CrashKind.SystemCrash or CrashKind.UnexpectedShutdown or CrashKind.GpuDriverReset;

    /// <summary>Between colours seen as often on a day, the first of these goes first.</summary>
    private static readonly string[] Order = [Updated, Driver, Hardware, Installed, Removed, Marked, Slow, Delay, Sound, Other, Agent];

    /// <summary>
    /// A day's colours by how often each happened, most first: each change once, each kind of mark once a day (a day's
    /// stretches of sound cut-outs, or its driver delays, are one thing going on). RigSight's own lines come last.
    /// </summary>
    private static List<string> ByHowOften(IReadOnlyCollection<SystemChange> changes, IReadOnlyCollection<Services.TimelineMark> marks) =>
        [.. changes.Select(BrushOf).Concat(marks.Select(BrushOf).Distinct())
            .GroupBy(b => b).OrderBy(g => g.Key == Agent).ThenByDescending(g => g.Count()).ThenBy(g => Array.IndexOf(Order, g.Key)).Select(g => g.Key)];

    /// <summary>
    /// A day's dot: red and larger for a problem; else the newest big change's colour, larger; else the colour of what
    /// happened most that day. A day with only a likely power cut is grey; one with only lines about RigSight's agent faint.
    /// </summary>
    public static (string Brush, bool Big) NodeOf(IReadOnlyCollection<SystemChange> changes, IReadOnlyCollection<Services.TimelineProblem> problems, IReadOnlyCollection<Services.TimelineMark> marks)
    {
        if (problems.Any(p => !p.Outside)) return (Problem, true);
        if (changes.Where(IsBig).MaxBy(c => c.Time) is { } big) return (BrushOf(big), true);
        if (ByHowOften(changes, marks) is [var most, ..] && (most != Agent || problems.Count == 0)) return (most, false);
        return (problems.Count > 0 ? Other : Agent, false);
    }

    /// <summary>The calendar's dots for a day, up to three: problems first, then what happened by how often.</summary>
    public static List<string> DotsOf(IReadOnlyCollection<SystemChange> changes, IReadOnlyCollection<Services.TimelineProblem> problems, IReadOnlyCollection<Services.TimelineMark> marks)
    {
        var dots = new List<string>();
        void Add(string brush) { if (dots.Count < 3 && !dots.Contains(brush)) dots.Add(brush); }
        foreach (var p in problems.OrderBy(p => p.Outside)) Add(p.Outside ? Other : Problem);
        foreach (var b in ByHowOften(changes, marks).Where(b => b != Agent)) Add(b);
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
