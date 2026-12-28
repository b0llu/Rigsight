using Rigsight.Core.Stability;

namespace Rigsight.Core;

/// <summary>
/// The app's words for the ideas it says on more than one page, kept in one place so every page, notification and
/// export says them the same way (the rule set is WORDING.md, kept with the tests outside this repo; a test there fails on the forms it retired).
/// </summary>
public static class Wording
{
    // ── How sure: about the cause, never the event ──────────────────────

    public static string Confirmed => Lang.T("CONFIRMED");
    public static string Likely => Lang.T("LIKELY");
    public static string Possibly => Lang.T("POSSIBLY");
    public static string NotEnough => Lang.T("NOT ENOUGH TO SAY");

    /// <summary>The sentence for a problem nothing on record explains.</summary>
    public static string NotEnoughWhy => Lang.T("Not enough on record to say why.");

    /// <summary>
    /// The chip, the same in a list and on the opened crash: "CONFIRMED", "LIKELY A POWER CUT", "POSSIBLY HEAT",
    /// "NOT ENOUGH TO SAY". <paramref name="cause"/> is in capitals already.
    /// </summary>
    public static string Chip(Confidence sure, string? cause) => sure switch
    {
        Confidence.Named => Confirmed,
        Confidence.Likely => cause is null ? Likely : Lang.T($"LIKELY {cause}"),
        Confidence.Possible => cause is null ? Possibly : Lang.T($"POSSIBLY {cause}"),
        _ => NotEnough,
    };

    /// <summary>
    /// The cause as it reads after the event, with how sure it is: a confirmed one is plain fact (" with a .NET error"),
    /// the others take the chip's word (", likely a power cut"). Empty where there is no cause to say; a problem
    /// nothing explains gets its own sentence (" Not enough on record to say why.").
    /// </summary>
    public static string CauseAfter(Confidence sure, string? why) => sure switch
    {
        Confidence.NotEnough => "",
        _ when string.IsNullOrEmpty(why) => "",
        Confidence.Named => $" {why}",
        Confidence.Likely => Lang.T($", likely {why}"),
        _ => Lang.T($", possibly {why}"),
    };

    /// <summary>
    /// The cause as a sentence of its own: "Inside the NVIDIA driver.", "Likely a power cut.", "Possibly heat.",
    /// "Not enough on record to say why."; empty where a confirmed problem has no cause to add.
    /// </summary>
    public static string CauseSentence(Confidence sure, string? why) => sure switch
    {
        Confidence.NotEnough => NotEnoughWhy,
        _ when string.IsNullOrEmpty(why) => "",
        Confidence.Named => $"{Capital(why)}.",
        Confidence.Likely => Lang.T($"Likely {why}."),
        _ => Lang.T($"Possibly {why}."),
    };

    /// <summary>How sure, in a cell or after "How sure:": "Confirmed", "Likely a power cut", "Not enough to say".</summary>
    public static string HowSure(Confidence sure, string? cause) => sure switch
    {
        Confidence.Named => Lang.T("Confirmed"),
        Confidence.NotEnough => Lang.T("Not enough to say"),
        _ => Capital(Running(Chip(sure, cause))),
    };

    /// <summary>A chip's capitals as running text; "PC", "GPU" and "CPU" keep theirs.</summary>
    public static string Running(string chip) =>
        string.Join(' ', chip.ToLowerInvariant().Split(' ').Select(w => w is "pc" or "gpu" or "cpu" ? w.ToUpperInvariant() : w));

    // ── The kinds of problem ────────────────────────────────────────────

    /// <summary>All of them together: crashes, freezes, blue screens, sudden shut-offs and graphics driver resets.</summary>
    public static string Problems => Lang.T("problems");
    public static string NoProblems => Lang.T("No problems");

    /// <summary>What happened, as a fact with no time: "Dota 2 crashed", "Chrome froze", "The PC shut off suddenly".</summary>
    public static string Event(CrashKind kind, string app) => kind switch
    {
        CrashKind.AppCrash => Lang.T($"{app} crashed"),
        CrashKind.AppHang => Lang.T($"{app} froze"),
        CrashKind.GpuDriverReset => Lang.T("The graphics driver was reset"),
        CrashKind.SystemCrash => Lang.T("Windows crashed with a blue screen"),
        _ => Lang.T("The PC shut off suddenly"),
    };

    /// <summary>A notification's title: "Dota 2 crashed", "Chrome froze", "Blue screen", "Sudden shut-off".</summary>
    public static string Title(CrashKind kind, string app) => kind switch
    {
        CrashKind.AppCrash => Lang.T($"{app} crashed"),
        CrashKind.AppHang => Lang.T($"{app} froze"),
        CrashKind.GpuDriverReset => Lang.T("Graphics driver reset"),
        CrashKind.SystemCrash => Lang.T("Blue screen"),
        _ => Lang.T("Sudden shut-off"),
    };

    /// <summary>The kind's chip: "APP CRASH", "FROZE", "GRAPHICS DRIVER RESET", "BLUE SCREEN", "SUDDEN SHUT-OFF".</summary>
    public static string KindChip(CrashKind kind) => kind switch
    {
        CrashKind.AppCrash => Lang.T("APP CRASH"),
        CrashKind.AppHang => Lang.T("FROZE"),
        CrashKind.GpuDriverReset => Lang.T("GRAPHICS DRIVER RESET"),
        CrashKind.SystemCrash => Lang.T("BLUE SCREEN"),
        _ => Lang.T("SUDDEN SHUT-OFF"),
    };

    /// <summary>The kind as a noun, one and many: "app crash", "freeze", "graphics driver reset", "blue screen", "sudden shut-off".</summary>
    public static string Noun(CrashKind kind, bool many = false) => kind switch
    {
        CrashKind.AppCrash => many ? Lang.T("app crashes") : Lang.T("app crash"),
        CrashKind.AppHang => many ? Lang.T("freezes") : Lang.T("freeze"),
        CrashKind.GpuDriverReset => many ? Lang.T("graphics driver resets") : Lang.T("graphics driver reset"),
        CrashKind.SystemCrash => many ? Lang.T("blue screens") : Lang.T("blue screen"),
        _ => many ? Lang.T("sudden shut-offs") : Lang.T("sudden shut-off"),
    };

    /// <summary>How many of a kind, in words: "1 app crash", "2 apps froze", "3 sudden shut-offs".</summary>
    public static string Count(CrashKind kind, int n) => kind switch
    {
        CrashKind.AppHang => n == 1 ? Lang.T("1 app froze") : Lang.T($"{n} apps froze"),
        CrashKind.AppCrash => n == 1 ? Lang.T("1 app crash") : Lang.T($"{n} app crashes"),
        CrashKind.GpuDriverReset => n == 1 ? Lang.T("1 graphics driver reset") : Lang.T($"{n} graphics driver resets"),
        CrashKind.SystemCrash => n == 1 ? Lang.T("1 blue screen") : Lang.T($"{n} blue screens"),
        _ => n == 1 ? Lang.T("1 sudden shut-off") : Lang.T($"{n} sudden shut-offs"),
    };

    /// <summary>Shut-offs that were most likely the mains, said the same on every page: "1 likely power cut".</summary>
    public static string PowerCuts(int n) => n == 1 ? Lang.T("1 likely power cut") : Lang.T($"{n} likely power cuts");

    /// <summary>
    /// Shut-offs that look like the power, said the same on every page: "2 likely power cuts" when every one was likely,
    /// else "3 shut-offs, likely or possibly the power" (a power cut, a dip, the mains or the power supply).
    /// </summary>
    public static string PowerOffs(int likely, int all) =>
        all == likely ? PowerCuts(all) : all == 1 ? Lang.T("1 shut-off, possibly the power") : likely == 0 ? Lang.T($"{all} shut-offs, possibly the power") : Lang.T($"{all} shut-offs, likely or possibly the power");

    /// <summary>The same with when they were (<paramref name="when"/>: "in the last 7 days"): "2 sudden shut-offs in the last 7 days, possibly power cuts".</summary>
    public static string PowerOffsIn(int likely, int all, string when) =>
        all == likely ? $"{PowerCuts(all)} {when}" : all == 1 ? Lang.T($"1 sudden shut-off {when}, possibly a power cut")
            : likely == 0 ? Lang.T($"{all} sudden shut-offs {when}, possibly power cuts") : Lang.T($"{all} sudden shut-offs {when}, likely or possibly power cuts");

    /// <summary>
    /// The PC shutting off by itself in a period, as one line: how often, in which game (null: none, or not the same one) and
    /// when. <paramref name="times"/> newest first; <paramref name="power"/>: every one was possibly a power cut.
    /// </summary>
    public static string ShutOffs(IReadOnlyList<DateTime> times, string? game, bool power, DateTime today, bool isDay)
    {
        string When(DateTime t) => isDay ? Lang.T($"at {TimeText.Time(t)}")
            : t.Date == today ? Lang.T("today") : t.Date == today.AddDays(-1) ? Lang.T("yesterday") : Lang.T($"on {TimeText.At(t, "ddd d MMM")}");
        int n = times.Count;
        string when = n > 2 ? When(times[0]) : JoinAnd(times.Reverse().Select(When).Distinct());
        return (n, game, power) switch
        {
            (1, null, true) => Lang.T($"The PC shut off suddenly {when}, possibly a power cut."),
            (1, null, false) => Lang.T($"The PC shut off suddenly {when}."),
            (1, _, true) => Lang.T($"The PC shut off suddenly in {game} {when}, possibly a power cut."),
            (1, _, false) => Lang.T($"The PC shut off suddenly in {game} {when}."),
            (2, null, true) => Lang.T($"The PC shut off suddenly twice, {when}, possibly a power cut each time."),
            (2, null, false) => Lang.T($"The PC shut off suddenly twice, {when}."),
            (2, _, true) => Lang.T($"The PC shut off suddenly twice in {game}, {when}, possibly a power cut each time."),
            (2, _, false) => Lang.T($"The PC shut off suddenly twice in {game}, {when}."),
            (_, null, true) => Lang.T($"The PC shut off suddenly {n} times, most recently {when}, possibly a power cut each time."),
            (_, null, false) => Lang.T($"The PC shut off suddenly {n} times, most recently {when}."),
            (_, _, true) => Lang.T($"The PC shut off suddenly {n} times in {game}, most recently {when}, possibly a power cut each time."),
            _ => Lang.T($"The PC shut off suddenly {n} times in {game}, most recently {when}."),
        };
    }

    /// <summary>
    /// Under Reports' PC PROBLEMS, where they're not among them (1.24.0): the shut-offs that were the mains, said as no surer
    /// than they are: "1 likely power cut", "1 possible power cut", "1 likely and 2 possible power cuts".
    /// </summary>
    public static string PowerCutsApart(int likely, int all) => all == likely ? PowerCuts(all)
        : likely == 0 ? all == 1 ? Lang.T("1 possible power cut") : Lang.T($"{all} possible power cuts")
        : all - likely == 1 ? Lang.T($"{likely} likely and 1 possible power cut") : Lang.T($"{likely} likely and {all - likely} possible power cuts");

    // ── Notifications ───────────────────────────────────────────────────

    // ── Readings ────────────────────────────────────────────────────────

    /// <summary>Rigsight wasn't recording then (the PC was off, the agent stopped).</summary>
    public static string NotRecorded => Lang.T("Not recorded");
    /// <summary>It was recording, and the sensor gave nothing.</summary>
    public static string NoReading => Lang.T("No reading");

    public static string Average => Lang.T("Average");
    public static string Highest => Lang.T("Highest");
    public static string Lowest => Lang.T("Lowest");

    /// <summary>A part's peak, part first: "CPU peak", "GPU peak".</summary>
    public static string Peak(string part) => Lang.T($"{part} peak");

    /// <summary>The first letter in capitals ("graphics driver resets" as "Graphics driver resets"): every page's one copy.</summary>
    public static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>"A, B and C" ("A and B", "A"; nothing for none).</summary>
    public static string JoinAnd(IEnumerable<string> items)
    {
        var list = items as IReadOnlyList<string> ?? items.ToList();
        if (list.Count <= 1) return string.Concat(list);
        string first = string.Join(", ", list.Take(list.Count - 1)), last = list[^1];
        return Lang.T($"{first} and {last}");
    }

    /// <summary>A number of minutes in words: "1 minute", "45 minutes", and from an hour on as every other duration ("1h 30m").</summary>
    public static string Minutes(int minutes) => minutes >= 60 ? Units.Duration(minutes * 60.0) : minutes == 1 ? Lang.T("1 minute") : Lang.T($"{minutes} minutes");
}
