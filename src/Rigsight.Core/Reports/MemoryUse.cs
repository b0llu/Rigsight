using Rigsight.Core.Data;

namespace Rigsight.Core.Reports;

/// <summary>An app among the biggest of a stretch: its name, where its program is (for its icon), and its highest memory then (MB).</summary>
public sealed record MemoryTop(string Name, string? Path, double PeakMb);

/// <summary>
/// One bar of the whole PC's memory in use: an hour, a day or a month, how many of its minutes were recorded (0: none),
/// the average and the highest minute (GB), and the apps that held the most in it.
/// </summary>
public sealed record MemoryPoint(DateTime Start, int Minutes, double AvgGB, double HighGB, IReadOnlyList<MemoryTop> Top)
{
    public bool Recorded => Minutes > 0;
}

/// <summary>
/// The whole PC's memory in use over days (1.24, the user check's T11: the Memory page knew today only), from the RAM
/// figure the agent keeps each minute. Hours for a day or two, days up to three months, months after that, as everywhere
/// days are picked (see <see cref="AppRange.StepOf"/>). Minutes are kept for less long than the daily totals: what isn't
/// there any more isn't recorded, and says so.
/// </summary>
public sealed class MemoryUse
{
    /// <summary>The first and the last day shown (both in it).</summary>
    public DateTime From { get; init; }
    public DateTime To { get; init; }
    public AppRangeStep Step { get; init; }

    /// <summary>Every hour, day or month of the stretch, oldest first.</summary>
    public IReadOnlyList<MemoryPoint> Points { get; init; } = [];

    /// <summary>The memory in use each minute (Unix seconds, GB), where the stretch is hours: a day is drawn from them.</summary>
    public IReadOnlyList<(long Ts, double GB)> Minutes { get; init; } = [];

    /// <summary>How many apps a point's hover names.</summary>
    public const int TopListed = 2;

    /// <param name="nameOf">An app's name as the person has it; its own without one.</param>
    public static MemoryUse Read(RigsightDb db, DateTime from, DateTime to, Func<AppRow, string>? nameOf = null)
    {
        (from, to) = (from.Date, to.Date);
        var step = AppRange.StepOf(from, to);
        long f = TimeUtil.ToUnix(from), t = TimeUtil.ToUnix(to.AddDays(1));
        var starts = AppRange.Starts(from, to, step);
        var at = new Dictionary<DateTime, int>(starts.Count);
        for (int i = 0; i < starts.Count; i++) at[starts[i]] = i;

        var n = new int[starts.Count];
        var sum = new double[starts.Count];
        var high = new double[starts.Count];
        foreach (var half in db.GetMemoryHalfHours(f, t))
        {
            if (!at.TryGetValue(AppRange.BucketOf(TimeUtil.FromUnix(half.Ts), step), out int i)) continue;
            n[i] += half.Minutes;
            sum[i] += half.SumGB;
            high[i] = Math.Max(high[i], half.HighGB);
        }

        var apps = db.LoadApps().ToDictionary(a => a.Id);
        var peaks = new Dictionary<long, double>?[starts.Count];
        foreach (var (ts, app, mb) in db.GetAppMemoryHighs(f, t))
        {
            if (!apps.ContainsKey(app) || !at.TryGetValue(AppRange.BucketOf(TimeUtil.FromUnix(ts), step), out int i)) continue;
            var of = peaks[i] ??= [];
            if (mb > of.GetValueOrDefault(app)) of[app] = mb;
        }
        return new MemoryUse
        {
            From = from, To = to, Step = step,
            Minutes = step != AppRangeStep.Hours ? [] : [.. db.GetMinutes(f, t).Where(m => m.RamUsed is not null).Select(m => (m.Ts, m.RamUsed!.Value))],
            Points = [.. starts.Select((s, i) => new MemoryPoint(s, n[i], n[i] > 0 ? sum[i] / n[i] : 0, high[i],
                [.. (peaks[i] ?? []).OrderByDescending(p => p.Value).Take(TopListed).Select(p => new MemoryTop(nameOf?.Invoke(apps[p.Key]) ?? apps[p.Key].Name, apps[p.Key].Path, p.Value))]))],
        };
    }
}

/// <summary>
/// How much of the PC's memory is usually in use (GB): the middle half of the days before today by each day's average, the
/// same rule as the apps' usual (see <see cref="MemoryUsual"/>). With too few days there is only how many there are.
/// </summary>
public sealed record MemoryUsualInUse(double LowGB, double HighGB, int Days)
{
    /// <summary>The median day, where its line is drawn.</summary>
    public double MiddleGB { get; init; } = (LowGB + HighGB) / 2;

    /// <summary>There are the days for one.</summary>
    public bool Known => Days >= AppPast.MinUsualDays;

    /// <summary>The fewest minutes a day counts from: a PC on for a moment says nothing about a day.</summary>
    public const int MinMinutes = 10;

    public static MemoryUsualInUse Read(RigsightDb db, DateTime now)
    {
        var today = now.Date;
        var days = db.GetMemoryHalfHours(TimeUtil.ToUnix(today.AddDays(-AppPast.UsualDays)), TimeUtil.ToUnix(today))
            .GroupBy(h => TimeUtil.FromUnix(h.Ts).Date)
            .Select(g => (Minutes: g.Sum(h => h.Minutes), Sum: g.Sum(h => h.SumGB)))
            .Where(d => d.Minutes >= MinMinutes).Select(d => d.Sum / d.Minutes).ToList();
        return MemoryUsual.Of(days) is { } usual ? new(usual.Low, usual.High, usual.Days) { MiddleGB = usual.Middle } : new(0, 0, days.Count);
    }
}
