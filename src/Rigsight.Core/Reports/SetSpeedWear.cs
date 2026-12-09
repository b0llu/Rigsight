using Rigsight.Core.Data;

namespace Rigsight.Core.Reports;

/// <summary>
/// A board fan at a set speed, against itself at that speed (1.24, the user check's bug 2): its average each week now and
/// in its first weeks. Such a fan has no speed at each temperature to compare (see <see cref="Wear.FanOf"/>), so it said
/// "Too soon to say" for ever. Read from each day's totals. Only while its setting stayed the same: days under an earlier
/// speed (see <see cref="FanSetting"/>) aren't set against these.
/// </summary>
public static class SetSpeedWear
{
    /// <summary>A day counts with this many minutes turning, and this many of them idle.</summary>
    public const int DayMinutes = 60, DayIdleMinutes = 20;

    /// <summary>A day is at a set speed when its idle speed and its whole day's are this close (the share, or so many rpm).</summary>
    public const double SameShare = 0.04;
    public const int SameRpm = 50;

    /// <summary>A fan counts as set when this share of its days were.</summary>
    public const double MostDays = 0.9;

    /// <summary>A change worth a line: this much of its speed, and at least so many rpm.</summary>
    public const double MovedShare = 0.04;
    public const int MovedRpm = 60;

    /// <summary>Every fan that ran at a set speed, by its part ("fan:&lt;id&gt;"); fans on a curve and graphics cards' own aren't here.</summary>
    public static Dictionary<string, WearRow> Fans(RigsightDb db, DateTime today)
    {
        var origin = Wear.Origin(today);
        long from = TimeUtil.ToUnix(origin), to = TimeUtil.ToUnix(today.Date.AddDays(1));
        var days = db.GetFanDays(from, to).GroupBy(d => d.Fan).ToDictionary(g => g.Key, g => g.ToList());
        var found = new Dictionary<string, WearRow>();
        foreach (var fan in db.GetFans())
        {
            if (fan.Sensor.StartsWith("/gpu", StringComparison.Ordinal) || !days.TryGetValue(fan.Id, out var mine)) continue;
            if (Of(fan.Id, fan.Name, origin, mine) is { } row) found[row.Part] = row;
        }
        return found;
    }

    /// <summary>One fan's weeks at its set speed; null when it isn't at one.</summary>
    public static WearRow? Of(long id, string name, DateTime origin, IReadOnlyList<FanDay> days)
    {
        long from = TimeUtil.ToUnix(origin);
        var counted = Counted(days);
        if (counted is null) return null;
        var weeks = counted.GroupBy(d => (int)((d.Day - from) / 604800)).OrderBy(g => g.Key)
            .Select(g => new WearWeek(origin.AddDays(7 * g.Key), g.Sum(d => d.RpmSum) / g.Sum(d => d.RpmN))).ToList();
        return Wear.Judge($"fan:{id}", name, weeks, 0, Moved);
    }

    private static bool Moved(double now, double then) => then > 0 && Math.Abs(now - then) >= MovedRpm && Math.Abs(now - then) / then >= MovedShare;

    /// <summary>The days that count under the setting it's on now (only those), in order; null when it isn't at a set speed.</summary>
    private static List<FanDay>? Counted(IReadOnlyList<FanDay> days)
    {
        long since = FanSetting.ChangedOn(days) ?? 0;
        var counted = days.Where(d => d.Day >= since && d.RpmN >= DayMinutes && d.IdleN >= DayIdleMinutes && d.Rpm >= FanList.MinSpinRpm).OrderBy(d => d.Day).ToList();
        if (counted.Count == 0) return null;
        int set = counted.Count(d => Math.Abs(d.Rpm!.Value - d.IdleRpm!.Value) <= Math.Max(SameRpm, d.Rpm!.Value * SameShare));
        return set < counted.Count * MostDays ? null : counted;
    }

    /// <summary>
    /// A fan at a set speed over a period against its first weeks (the Fans page's Over the months, 2026-12-08): its
    /// speed over the period's counted days; null when it isn't at a set speed.
    /// </summary>
    public static FanPeriod? Over(long id, string name, DateTime origin, IReadOnlyList<FanDay> days, DateTime from, DateTime to)
    {
        if (Of(id, name, origin, days) is not { } all || Counted(days) is not { } counted) return null;
        var weeks = all.History.Where(w => w.Start < to).TakeLast(Wear.ChartWeeks).ToList();
        long f = TimeUtil.ToUnix(from), t = TimeUtil.ToUnix(to);
        var inside = counted.Where(d => d.Day >= f && d.Day < t).ToList();
        double? rpm = inside.Count == 0 ? null : inside.Sum(d => d.RpmSum) / inside.Sum(d => d.RpmN);
        if (all.State is WearState.TooSoon or WearState.NoReading || all.Then is not double then) return new FanPeriod(all, null, false, weeks);
        bool moved = rpm is double now && (now > all.BandHigh || now < all.BandLow) && Moved(now, then);
        return new FanPeriod(all, rpm, moved, weeks);
    }
}
