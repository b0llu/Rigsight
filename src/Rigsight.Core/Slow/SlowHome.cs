using Rigsight.Core.Data;
using Rigsight.Core.Reports;
using Rigsight.Core.Settings;

namespace Rigsight.Core.Slow;

/// <summary>
/// PC health's line on Home about slow moments (R8, approved mock-up 2026-12-14): only when the same thing keeps coming
/// back. One slow moment, or several with nothing in common, is the Timeline's to show. Once opened it leaves, and is back
/// when it has kept happening since (<see cref="TrySettings.SlowRead"/>).
/// </summary>
public static class SlowHome
{
    public const string Key = "slow-moments";
    /// <summary>A stopwatch, as on the Timeline.</summary>
    public const string Icon = "\uE916";

    /// <summary>The days looked over, and how many times the same thing must have happened in them.</summary>
    public const int Days = 7, Least = 3;

    public static Insight? Read(RigsightDb db, RigsightSettings settings, DateTime now)
    {
        var apps = db.LoadApps().ToDictionary(a => a.Id);
        var games = apps.Keys.Where(id => ReportBuilder.CategoryOf(apps, settings, id) == AppCategory.Game).ToHashSet();
        long to = TimeUtil.ToUnix(now) + 60;
        var moments = SlowMoments.Read(db, to - Days * 86400L, to, games);
        if (moments.Count < Least) return null;
        var drives = db.GetSlowDrives();
        var told = moments.Select(m => (Moment: m, By: ByOf(m.Short),
            Top: m.Short == SlowShort.None ? null : SlowCases.TopOf(db.GetAppMinutes(m.From, m.To + 60), ByOf(m.Short)).FirstOrDefault()?.App)).ToList();
        string? LineOf(IReadOnlyList<(SlowMoment Moment, SlowBy By, long? Top)> of) => Line(of, id => ReportBuilder.NameOf(apps, settings, id), id => drives.GetValueOrDefault(id)?.Name);
        if (settings.Try.SlowRead is { } read && LineOf([.. told.Where(t => t.Moment.Time > read)]) is null) return null;
        return LineOf(told) is { } line
            ? new Insight(Icon, line, InsightTone.Warn, Key, 70) { Short = line, Opens = InsightOpens.Slow } : null;
    }

    private static SlowBy ByOf(SlowShort what) => what.HasFlag(SlowShort.Drive) ? SlowBy.Drives : what.HasFlag(SlowShort.Memory) ? SlowBy.Memory : SlowBy.Cpu;

    /// <summary>The rule: the same app busiest on the same part in at least <see cref="Least"/> of them, else one app that froze that often.</summary>
    internal static string? Line(IReadOnlyList<(SlowMoment Moment, SlowBy By, long? Top)> moments, Func<long, string> nameOf, Func<int, string?> driveOf)
    {
        int all = moments.Count;
        var busiest = moments.Where(m => m.Top is not null).GroupBy(m => (m.By, Top: m.Top!.Value)).MaxBy(g => g.Count());
        if (busiest is not null && busiest.Count() is var n && n >= Least)
        {
            string app = nameOf(busiest.Key.Top);
            string drive = busiest.Select(m => m.Moment.Drive).Distinct().ToList() is [int one] ? driveOf(one) ?? Lang.T("drives") : Lang.T("drives");
            return (busiest.Key.By, n == all) switch
            {
                (SlowBy.Drives, true) => Lang.T($"Slow {all} times in the last 7 days, with {app} using the {drive} the most each time"),
                (SlowBy.Drives, _) => Lang.T($"Slow {all} times in the last 7 days, with {app} using the {drive} the most in {n} of them"),
                (SlowBy.Memory, true) => Lang.T($"Slow {all} times in the last 7 days, with {app} holding the most memory each time"),
                (SlowBy.Memory, _) => Lang.T($"Slow {all} times in the last 7 days, with {app} holding the most memory in {n} of them"),
                (_, true) => Lang.T($"Slow {all} times in the last 7 days, with {app} using the CPU the most each time"),
                _ => Lang.T($"Slow {all} times in the last 7 days, with {app} using the CPU the most in {n} of them"),
            };
        }
        return moments.Where(m => m.Moment.Froze).GroupBy(m => m.Moment.App).MaxBy(g => g.Count()) is { } froze && froze.Count() is var times && times >= Least
            ? Lang.T($"{nameOf(froze.Key)} froze {times} times in the last 7 days") : null;
    }
}
