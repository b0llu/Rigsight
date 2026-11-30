using Rigsight.Core.Data;

namespace Rigsight.Core.Reports;

/// <summary>What the PC did over a stretch of the temperature chart's lane: the average and highest temperatures (°C), the average load (%) and power (W).</summary>
public sealed record LaneHeat(double? CpuAvg, double? CpuMax, double? GpuAvg, double? GpuMax, double? CpuLoad, double? GpuLoad, double? CpuPower, double? GpuPower);

/// <summary>A stretch of the lane in the temperature chart (Unix milliseconds): one app in front, through short breaks from it.</summary>
/// <param name="Seconds">How long it was in front in it.</param>
public sealed record LaneStretch(long From, long To, long App, string Name, string? Path, bool IsGame, int Seconds = 0, LaneHeat? Heat = null);

/// <summary>What makes a stretch of the lane: the longest break it goes on through, and the least minutes in front of a game and of another app.</summary>
public readonly record struct LaneRule(int BreakSeconds, int LeastGame, int Least)
{
    /// <summary>Up to a day or two.</summary>
    public static readonly LaneRule Day = new(300, 3, 10);
    /// <summary>A week or two: a day is a couple of hundred pixels.</summary>
    public static readonly LaneRule Week = new(1800, 20, 60);
}

/// <summary>An app of the lane and all its stretches shown: how long it was in front in them and the highest temperatures then.</summary>
public sealed record LaneApp(long App, string Name, string? Path, bool IsGame, int Seconds, double? CpuMax, double? GpuMax);

/// <summary>
/// What was in front along the temperature chart (1.24, the user check's L06 and R08; stretches, approved mock-up
/// 2026-11-30): a game is one stretch through breaks of up to 5 minutes, another app only from 10 minutes in front. Minute
/// by minute a day was 106 stretches, over half of them two minutes or shorter. A week's go on through longer breaks (see
/// <see cref="LaneRule"/>; hour by hour it was 61). From the minutes the chart has already read.
/// </summary>
public static class HeatLane
{
    public static List<LaneStretch> Fronts(IReadOnlyList<SystemMinute> minutes, IReadOnlyDictionary<long, (string Name, string? Path, bool IsGame)> apps, LaneRule rule)
    {
        var shown = minutes.Where(m => m.FgApp is long id && m.ActiveSec > 0 && apps.ContainsKey(id)).ToList();
        // The longest first: where two games' stretches meet, the longer one stands.
        var kept = new List<Run>();
        foreach (var run in Runs(shown.Where(m => apps[m.FgApp!.Value].IsGame), [], rule.BreakSeconds).Where(r => r.Minutes.Count >= rule.LeastGame).OrderByDescending(r => r.Minutes.Count))
            if (kept.TrueForAll(k => !k.Meets(run))) kept.Add(run);
        List<Run> games = [.. kept];
        foreach (var run in Runs(shown.Where(m => !apps[m.FgApp!.Value].IsGame && games.TrueForAll(g => m.Ts < g.From || m.Ts >= g.To)), games, rule.BreakSeconds)
                     .Where(r => r.Minutes.Count >= rule.Least).OrderByDescending(r => r.Minutes.Count))
            if (kept.TrueForAll(k => !k.Meets(run))) kept.Add(run);
        return [.. kept.OrderBy(r => r.From).Select(r => Of(r.Minutes, r.From, r.To, r.App, r.Minutes.Sum(Seconds), apps))];
    }

    private static int Seconds(SystemMinute m) => (int)Math.Min(60, m.ActiveSec);

    private sealed record Run(long App, List<SystemMinute> Minutes)
    {
        public long From => Minutes[0].Ts;
        public long To => Minutes[^1].Ts + 60;
        public bool Meets(Run other) => From < other.To && other.From < To;
    }

    /// <summary>Each app's minutes, parted where it was away for longer than a break, or where one of <paramref name="between"/> came between.</summary>
    private static List<Run> Runs(IEnumerable<SystemMinute> minutes, List<Run> between, int breakSeconds)
    {
        var runs = new List<Run>();
        var last = new Dictionary<long, Run>();
        foreach (var m in minutes)
        {
            long app = m.FgApp!.Value;
            if (last.TryGetValue(app, out var run) && m.Ts - run.To <= breakSeconds && !between.Exists(b => b.From >= run.To && b.To <= m.Ts)) run.Minutes.Add(m);
            else runs.Add(last[app] = new Run(app, [m]));
        }
        return runs;
    }

    private static LaneStretch Of(List<SystemMinute> minutes, long from, long to, long app, int seconds, IReadOnlyDictionary<long, (string Name, string? Path, bool IsGame)> apps)
    {
        var a = apps[app];
        return new LaneStretch(from * 1000, to * 1000, app, a.Name, a.Path, a.IsGame, seconds, HeatOf(minutes));
    }

    private static LaneHeat HeatOf(List<SystemMinute> minutes)
    {
        double? Avg(Func<SystemMinute, double?> pick)
        {
            var v = minutes.Select(pick).OfType<double>().ToList();
            return v.Count == 0 ? null : v.Average();
        }
        return new LaneHeat(Avg(m => m.CpuTemp), minutes.Max(m => m.CpuTempMax ?? m.CpuTemp), Avg(m => m.GpuTemp), minutes.Max(m => m.GpuTempMax ?? m.GpuTemp),
            Avg(m => m.CpuLoad), Avg(m => m.GpuLoad), Avg(m => m.CpuPower), Avg(m => m.GpuPower));
    }

    /// <summary>The apps of the stretches in [from, to) (Unix milliseconds): games first, then the longest in front.</summary>
    public static List<LaneApp> Apps(IEnumerable<LaneStretch> stretches, IReadOnlyList<SystemMinute> minutes, long from, long to)
    {
        var apps = new List<LaneApp>();
        foreach (var group in stretches.Where(s => s.To > from && s.From < to).GroupBy(s => s.App))
        {
            var first = group.First();
            var own = group.ToList();
            int seconds = 0;
            double? cpu = null, gpu = null;
            // Its own minutes in the part shown: a break in another app isn't its heat.
            foreach (var m in minutes)
            {
                long at = m.Ts * 1000;
                if (m.FgApp != group.Key || m.ActiveSec <= 0 || at <= from - 60_000 || at >= to || !own.Exists(s => at >= s.From && at < s.To)) continue;
                seconds += Seconds(m);
                if ((m.CpuTempMax ?? m.CpuTemp) is double c) cpu = Math.Max(cpu ?? c, c);
                if ((m.GpuTempMax ?? m.GpuTemp) is double g) gpu = Math.Max(gpu ?? g, g);
            }
            apps.Add(new LaneApp(group.Key, first.Name, first.Path, first.IsGame, seconds, cpu, gpu));
        }
        return [.. apps.OrderByDescending(a => a.IsGame).ThenByDescending(a => a.Seconds)];
    }
}
