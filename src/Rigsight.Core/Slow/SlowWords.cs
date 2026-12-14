namespace Rigsight.Core.Slow;

/// <summary>
/// How a slow moment is said, the same on the Timeline, its opened page, Home and the tray's notification. What was short is
/// only ever "at the same time", never why: Windows doesn't say what an app was waiting for.
/// </summary>
public static class SlowWords
{
    /// <summary>"Google Chrome froze for 9 seconds", "Google Chrome froze 3 times, for 14 seconds in all".</summary>
    public static string Froze(string app, int times, long ms)
    {
        string how = NoticeWords.Long(Math.Round(ms / 1000.0));
        return times == 1 ? Lang.T($"{app} froze for {how}") : Lang.T($"{app} froze {times} times, for {how} in all");
    }

    public static string Title(SlowMoment m, string app, string drive) =>
        m.Froze ? Froze(app, m.Freezes.Count, m.FrozeMs) : Lang.T($"The {drive} was slow to answer");

    /// <summary>Grey beside the Timeline's line: what was short, or how long a drive alone was slow and what was in front.</summary>
    public static string Detail(SlowMoment m, string app, string drive) =>
        !m.Froze ? Lang.T($"for {Wording.Minutes(m.Minutes)} while you used {app}")
        : m.Short == SlowShort.None ? Lang.T("nothing else stood out")
        : Wording.JoinAnd(Shorts(m.Short, drive));

    private static IEnumerable<string> Shorts(SlowShort what, string drive)
    {
        if (what.HasFlag(SlowShort.Drive)) yield return Lang.T($"the {drive} was slow to answer");
        if (what.HasFlag(SlowShort.Cpu)) yield return Lang.T("the CPU was nearly full");
        if (what.HasFlag(SlowShort.Memory)) yield return Lang.T("memory was nearly full");
    }

    /// <summary>After the date on the opened page, a sentence of its own.</summary>
    public static string Line(SlowMoment m, string app, string drive)
    {
        if (!m.Froze) return Lang.T($"You were using {app} at the time.");
        if (m.Short == SlowShort.None) return Lang.T("Nothing RigSight records stood out at the same time.");
        string what = Wording.Capital(Wording.JoinAnd(Shorts(m.Short, drive)));
        if (m.Minutes < 2) return Lang.T($"{what} at the same time.");
        string from = TimeText.Time(Data.TimeUtil.FromUnix(m.From)), to = TimeText.Time(Data.TimeUtil.FromUnix(m.To));
        return Lang.T($"{what} from {from} to {to}.");
    }

    /// <summary>Several of a day folded into one line: "Slow 14 times".</summary>
    public static string Times(int n) => Lang.T($"Slow {n} times");

    /// <summary>Whether it has happened before, from the moments of the 30 days up to this one (itself among them).</summary>
    /// <param name="app">How many of them were this app's.</param>
    /// <param name="same">How many of those had the same thing short.</param>
    public static string Before(string name, int app, int same, SlowShort what, string drive, bool recent)
    {
        if (app <= 1) return recent ? Lang.T("This is the first time in the last 30 days.") : Lang.T("This was the first time in 30 days.");
        string times = recent ? Lang.T($"{name} was slow {app} times in the last 30 days.") : Lang.T($"{name} was slow {app} times in the 30 days up to this one.");
        if (what == SlowShort.None || same <= 1) return times;
        if (same >= app)
            return times + " " + (what.HasFlag(SlowShort.Drive) ? Lang.T($"The {drive} was slow to answer each time.")
                : what.HasFlag(SlowShort.Memory) ? Lang.T("Memory was nearly full each time.") : Lang.T("The CPU was nearly full each time."));
        string was = what.HasFlag(SlowShort.Drive) ? Lang.T($"The {drive} was slow to answer in {same} of them.")
            : what.HasFlag(SlowShort.Memory) ? Lang.T($"Memory was nearly full in {same} of them.") : Lang.T($"The CPU was nearly full in {same} of them.");
        return times + " " + was;
    }

    /// <summary>How long a drive took to answer: "0.3 ms", "36 ms", "1.2 s".</summary>
    public static string Answer(double us) =>
        us >= 999_500 ? Lang.T($"{us / 1_000_000:0.0} s") : us >= 9_950 ? Lang.T($"{us / 1000:0} ms") : us >= 50 ? Lang.T($"{us / 1000:0.0} ms") : Lang.T("under 0.1 ms");

    /// <summary>Under the name of a part of Windows few know by it; null for anything else.</summary>
    public static string? WhatIs(string exe) => exe.ToLowerInvariant() switch
    {
        "dismhost.exe" or "dism.exe" => Lang.T("Part of Windows, for installing and repairing it"),
        "tiworker.exe" or "trustedinstaller.exe" or "setuphost.exe" => Lang.T("Part of Windows, for installing updates"),
        "searchindexer.exe" or "svchost.exe:wsearch" => Lang.T("Part of Windows, for finding your files in search"),
        "msmpeng.exe" => Lang.T("Windows' own antivirus"),
        _ => null,
    };
}
