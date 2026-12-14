using Rigsight.Core.Stability;

namespace Rigsight.Core.Reports;

/// <summary>
/// The statements about the PC against its usual (see <see cref="PcUsual"/>), each written here once: its full
/// sentence (Reports, the recap, Export) and its one statement (Home), under one key, so where it opens comes from
/// <see cref="InsightLinks"/> alone. The insight list and Home's PC health both take them from here and say them
/// the same way: neither builds a sentence of its own.
/// </summary>
public static class UsualLines
{
    // Icons (Segoe Fluent), as the insight list has them.
    private const string IconCompare = "", IconTemp = "", IconWarn = "", IconGood = "", IconFan = "", IconPower = "";

    /// <summary>
    /// The span the PC's problems are counted over, after a statement: a day is read with the 6 days before it ("in the
    /// last 7 days", "in the 7 days to 16 Oct"); a longer period as itself ("this week", "in September").
    /// </summary>
    public static string ProblemsSpan(Report r, DateTime today) =>
        ReportBuilder.IsDayLike(r.Range, r.From, r.To) ? ChartRange.Words(ChartRange.Week, r.To.AddTicks(-1).Date, today) : PeriodWords.Said(r.Range, r.From, today);

    /// <summary>
    /// A game hotter or cooler than usual: the part that moved (the GPU unless only the CPU did), the other said with it
    /// when it moved too. Its one statement follows the last day the game was played, with that day's figure, and names
    /// the day when it wasn't the period's last ("ran 11° hotter than usual on Wed 14 Oct", then "runs 5° hotter").
    /// </summary>
    public static Insight? Heat(PcUsual usual, bool inProgress, DateTime lastDay)
    {
        var moved = usual.Parts.Where(p => p.Tone != EffectTone.Same).ToList();
        if (moved.FirstOrDefault() is not { } part) return null;
        var also = moved.Skip(1).FirstOrDefault(p => p.Hotter == part.Hotter);
        bool hotter = part.Hotter;
        string app = part.App, which = part.Part, diff = part.Diff, now = Units.TempShort(part.Now), span = PcUsual.Span(part.Low, part.High);
        // What rules the room out is said as the figure that does: the part with nothing running.
        string rest = "";
        if (part.RestNow is double rn && part.RestUsual is double ru)
        {
            string restTemp = Units.TempShort(rn), restDiff = Units.Degrees(Math.Abs(rn - ru));
            rest = Math.Abs(rn - ru) < 1.5
                ? inProgress ? Lang.T($"With nothing running it sits at its usual {restTemp}") : Lang.T($"With nothing running it sat at its usual {restTemp}")
                : rn > ru ? Lang.T($"With nothing running it's only {restDiff} warmer than usual") : Lang.T($"With nothing running it's only {restDiff} cooler than usual");
        }
        string text = !part.SamePower ? (inProgress, hotter) switch
        {
            // Its power isn't read on this PC: the same game, and nothing said about power.
            (true, true) => Lang.T($"In {app}, your {which} runs {diff} hotter than usual, {now} against {span}"),
            (true, false) => Lang.T($"In {app}, your {which} runs {diff} cooler than usual, {now} against {span}"),
            (false, true) => Lang.T($"In {app}, your {which} ran {diff} hotter than usual, {now} against {span}"),
            (false, false) => Lang.T($"In {app}, your {which} ran {diff} cooler than usual, {now} against {span}"),
        } : (inProgress, hotter) switch
        {
            (true, true) => Lang.T($"In {app}, your {which} runs {diff} hotter than usual at the same power, {now} against {span}"),
            (true, false) => Lang.T($"In {app}, your {which} runs {diff} cooler than usual at the same power, {now} against {span}"),
            (false, true) => Lang.T($"In {app}, your {which} ran {diff} hotter than usual at the same power, {now} against {span}"),
            (false, false) => Lang.T($"In {app}, your {which} ran {diff} cooler than usual at the same power, {now} against {span}"),
        };
        if (also is null) text += ".";
        else
        {
            string alsoPart = also.Part, alsoDiff = also.Diff, alsoNow = Units.TempShort(also.Now), alsoSpan = PcUsual.Span(also.Low, also.High);
            text += hotter ? Lang.T($"; your {alsoPart} {alsoDiff} hotter too ({alsoNow} against {alsoSpan}).") : Lang.T($"; your {alsoPart} {alsoDiff} cooler too ({alsoNow} against {alsoSpan}).");
        }
        if (hotter) text += " " + (rest.Length > 0 ? Lang.T($"{rest}. Dust or old thermal paste can do this.") : Lang.T("Dust or old thermal paste can do this."));
        else if (rest.Length > 0) text += $" {rest}.";
        string cpu = part.Part == "CPU" ? Lang.T(" on the CPU") : "";
        string lastDiff = part.LastDiff;
        string line;
        if (part.LastDay is { } last && last.Date != lastDay.Date)
            line = hotter ? Lang.T($"{app} ran {lastDiff} hotter than usual{cpu} on {last:ddd d MMM}") : Lang.T($"{app} ran {lastDiff} cooler than usual{cpu} on {last:ddd d MMM}");
        else
            line = (inProgress, hotter) switch
            {
                (true, true) => Lang.T($"{app} runs {lastDiff} hotter than usual{cpu}"),
                (true, false) => Lang.T($"{app} runs {lastDiff} cooler than usual{cpu}"),
                (false, true) => Lang.T($"{app} ran {lastDiff} hotter than usual{cpu}"),
                (false, false) => Lang.T($"{app} ran {lastDiff} cooler than usual{cpu}"),
            };
        return new Insight(IconCompare, text, hotter ? InsightTone.Warn : InsightTone.Good, "usual-heat", hotter ? 74 : 41,
            Lang.T($"{part.NowMinutes} minutes of steady play now; usual from {part.UsualMinutes} minutes over {part.UsualDays} days"))
            { Short = line, Game = part.App, Ask = hotter ? Lang.T($"Why does {app} run {lastDiff} hotter than usual{cpu}?") : null, AskPage = Ai.AiPages.Games,
              Notice = hotter ? NoticeWords.Hotter(part) : null };
    }

    /// <summary>The PC's own problems when they were more or fewer than usual; null when as usual.</summary>
    public static Insight? Problems(UsualProblems pr, string span) => pr.Tone switch
    {
        EffectTone.Worse => new Insight(IconWarn, Lang.T($"{Wording.Capital(pr.Words)} {span}; {pr.UsualWords} on this PC. Each one is on the Crashes page."), InsightTone.Warn, "usual-problems", 92,
            Detail(pr)) { Short = $"{Wording.Capital(pr.Words)} {span}", Ask = Lang.T("Why has my PC had more problems than usual?"), AskPage = Ai.AiPages.Crashes,
                Notice = NoticeWords.MoreProblems(pr.Words, span, pr.Rising.Count > 0 ? pr.UsualOfRising : pr.UsualCount, pr.UsualWeeks, pr.PeriodWeeks) },
        EffectTone.Better => new Insight(IconGood,
            pr.Now.Count == 0 ? Lang.T($"Fewer PC problems than usual, with none {span}, {pr.UsualWords}.") : Lang.T($"Fewer PC problems than usual, with {pr.Now.Count.ToString()} {span}, {pr.UsualWords}."),
            InsightTone.Good, "usual-problems", 45, Detail(pr)) { Short = Lang.T("Fewer PC problems than usual") },
        _ => null,
    };

    /// <summary>The shut-offs that look like the power, only when they jumped far past their own usual; null otherwise.</summary>
    public static Insight? Power(UsualProblems pr, string span) => pr.PowerTone != EffectTone.Worse ? null
        : new Insight(IconWarn, Lang.T($"More sudden shut-offs than usual, with {pr.PowerNow} {span}, {pr.PowerUsualWords}. Each looked like the power going off; if the mains was steady, check the power supply."),
            InsightTone.Warn, "usual-power", 88, Lang.T($"{pr.PowerNow} in {pr.NowHours:0}h of use; {pr.PowerUsual} in {pr.UsualHours:0}h in the weeks before"))
            { Short = Lang.T($"More sudden shut-offs than usual {span}"), Ask = Lang.T("Why does my PC keep shutting off suddenly?"), AskPage = Ai.AiPages.Crashes };

    private static string Detail(UsualProblems pr) => Lang.T($"{pr.Now.Count} in {pr.NowHours:0}h of use; {pr.UsualCount} in {pr.UsualHours:0}h in the weeks before");

    /// <summary>
    /// Home's PC health for the PC's own parts, a statement each, against the usual of <paramref name="today"/> (the
    /// last 7 days against the weeks before): the temperatures, the fans, the PC's problems and the likely power cuts.
    /// What moved is the insight itself (the same words as the list on Reports); what didn't is said plainly. Without
    /// enough history for a usual, the last 7 days' problems are counted as they are (<paramref name="problems"/>: the
    /// kind of each of the PC's own problems; <paramref name="cuts"/>: shut-offs that look like the power, of them
    /// <paramref name="cutsLikely"/> likely a power cut, null: all of them).
    /// Where each opens is <see cref="InsightLinks"/>'s to say.
    /// </summary>
    public static List<Insight> Health(Report? today, IReadOnlyCollection<CrashKind> problems, int cuts, int? cutsLikely = null, Insight? wear = null, HealthGaps? gaps = null)
    {
        var usual = today?.Usual;
        var insights = today?.Insights ?? [];
        string week = today is null ? Lang.T("in the last 7 days") : ProblemsSpan(today, today.From.Date);
        var list = new List<Insight>();

        if (insights.FirstOrDefault(i => i.Key == "usual-heat") is { } heat) list.Add(heat);
        // Hotter at the same load than in its first weeks (Wear): in the place of "as usual", while it's true.
        else if (wear is not null) list.Add(wear);
        else if (usual is { HasHeat: true, RestMoved: false })
        {
            // Only what was compared is said to be as usual (1.24): without admin rights that's the GPU alone.
            bool gpu = usual.Parts.Any(p => p.Part == "GPU") || usual.Heat?.Part == "GPU" || usual is { RestNow.Gpu: not null, RestUsual.Gpu: not null };
            bool cpu = usual.Parts.Any(p => p.Part == "CPU") || usual.Heat?.Part == "CPU" || usual is { RestNow.Cpu: not null, RestUsual.Cpu: not null };
            if (gpu || cpu)
                list.Add(new Insight(IconTemp, gpu == cpu ? Lang.T("Temperatures as usual") : gpu ? Lang.T("GPU temperatures as usual") : Lang.T("CPU temperatures as usual"), InsightTone.Neutral, "temps-usual"));
        }
        else if (gaps?.HeatTooSoon == true) list.Add(new Insight(IconTemp, Lang.T("Too soon to say for temperatures"), InsightTone.Neutral, SoonKey));

        if (insights.FirstOrDefault(i => i.Key is "fan-stopped" or "fan-slower" or "fan-older") is { } fan) list.Add(fan);
        else if (usual?.FansAsUsual == true) list.Add(new Insight(IconFan, Lang.T("Fans at their usual speeds"), InsightTone.Neutral, "fans-usual"));
        else if (gaps?.FansTooSoon == true) list.Add(new Insight(IconFan, Lang.T("Too soon to say for fans"), InsightTone.Neutral, SoonKey));
        else if (gaps?.FansUnread == true) list.Add(new Insight(IconFan, Lang.T("Fans aren't read without admin rights"), InsightTone.Neutral, UnreadKey));

        // The power's shut-offs: said with "No PC problems" in one line (two side by side read as a contradiction, 1.24), on a
        // line of their own beside problems, and as the insight, in amber, when they jumped far past their usual.
        var power = insights.FirstOrDefault(i => i.Key == "usual-power");
        int powerAll = usual?.Problems is { } seen ? seen.PowerNow : cuts, powerLikely = usual?.Problems is { } seen2 ? seen2.PowerLikelyNow : cutsLikely ?? cuts;
        bool powerSaid = power is not null || powerAll == 0;
        if (insights.FirstOrDefault(i => i.Key == "usual-problems") is { } moved) list.Add(moved);
        else
        {
            string? words = usual?.Problems is { Now.Count: > 0 } pr ? pr.Words
                : problems.Count > 0 && usual?.Problems is null ? problems.GroupBy(k => k).OrderByDescending(g => g.Count()).Select(g => Wording.Count(g.Key, g.Count())).Aggregate((a, b) => Lang.T($"{a} and {b}"))
                : null;
            if (words is null && !powerSaid)
            {
                list.Add(new Insight(IconGood, Lang.T($"No PC problems {week}, apart from {Wording.PowerOffsThat(powerLikely, powerAll)}"), InsightTone.Good, "power-cuts"));
                powerSaid = true;
            }
            // Windows' records not read yet (a new install's first seconds): nothing is said, rather than "none".
            else if (words is not null || gaps?.ProblemsUnread != true) list.Add(words is null
                ? new Insight(IconGood, Lang.T($"No PC problems {week}"), InsightTone.Good, "no-problems")
                : new Insight(IconWarn, $"{Wording.Capital(words)} {week}", InsightTone.Neutral, "pc-problems"));
        }
        if (power is not null) list.Add(power);
        else if (!powerSaid) list.Add(new Insight(IconPower, $"{Wording.Capital(Wording.PowerOffs(powerLikely, powerAll))} {week}", InsightTone.Neutral, "power-cuts"));
        return InsightLinks.Apply(list);
    }

    /// <summary>A grey line that there's nothing to compare with yet: opens Your usual, which says what it still needs.</summary>
    public const string SoonKey = "usual-soon";
    /// <summary>A grey line that something isn't read without admin rights: opens Settings on Sensors.</summary>
    public const string UnreadKey = "not-read";
}
