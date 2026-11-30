using Rigsight.Core.Data;

namespace Rigsight.Core.Reports;

/// <summary>One stretch on the battery, from the charger out to the charger in (or the PC off): its minutes, oldest first.</summary>
public sealed record BatteryStretch(IReadOnlyList<BatteryMinute> Minutes)
{
    public DateTime From => TimeUtil.FromUnix(Minutes[0].Ts);
    /// <summary>The end of its last minute.</summary>
    public DateTime To => TimeUtil.FromUnix(Minutes[^1].Ts + 60);
    public int Start => Minutes[0].Level;
    public int End => Minutes[^1].Level;
    /// <summary>How long it was, its recorded minutes.</summary>
    public int Length => Minutes.Count;
    /// <summary>It was on the charger before <paramref name="next"/>: the charge went up in between (asleep on the battery it didn't).</summary>
    public bool ChargedBefore(BatteryStretch next) => next.Start > End;
}

/// <summary>
/// The time on the battery over a period (1.24, the Power page, laptops only): each stretch, and over all of them the
/// time, the average and highest draw and the lowest charge. Both measured by Windows, nothing worked out; a battery that
/// doesn't say what it gives has only its charge.
/// </summary>
public sealed record BatteryUse(IReadOnlyList<BatteryStretch> Stretches)
{
    /// <summary>Two minutes on the battery this far apart (s) or nearer are one stretch: a minute can be missed, the charger put in and taken out again can't.</summary>
    public const int SameStretch = 180;

    /// <summary>The stretches drawn, the latest, and the shortest one drawn (minutes): a moment while the plug was moved is counted, not drawn.</summary>
    public const int MostDrawn = 8, LeastDrawn = 5;

    public bool Any => Stretches.Count > 0;
    public int Minutes => Stretches.Sum(s => s.Length);

    private IEnumerable<BatteryMinute> All => Stretches.SelectMany(s => s.Minutes);

    public bool HasDraw => All.Any(m => m.Draw is not null);
    public double? AverageDraw => All.Where(m => m.Draw is not null).Select(m => m.Draw!.Value).DefaultIfEmpty(double.NaN).Average() is var a && double.IsFinite(a) ? a : null;

    /// <summary>The minute it gave the most, and the one it was lowest in (the first of equals).</summary>
    public BatteryMinute? Highest => All.Where(m => m.Draw is not null).Select(m => (BatteryMinute?)m).Aggregate((BatteryMinute?)null, (b, m) => b is null || m!.Value.Draw > b.Value.Draw ? m : b);
    public BatteryMinute? Lowest => All.Select(m => (BatteryMinute?)m).Aggregate((BatteryMinute?)null, (b, m) => b is null || m!.Value.Level < b.Value.Level ? m : b);

    /// <summary>The stretches the chart draws, side by side: the latest <see cref="MostDrawn"/> of <see cref="LeastDrawn"/> minutes or more (all of them, where none is that long).</summary>
    public IReadOnlyList<BatteryStretch> Drawn
    {
        get
        {
            var long_ = Stretches.Where(s => s.Length >= LeastDrawn).ToList();
            return [.. (long_.Count > 0 ? long_ : Stretches).TakeLast(MostDrawn)];
        }
    }

    public static BatteryUse Of(IReadOnlyList<BatteryMinute> minutes)
    {
        var list = new List<BatteryStretch>();
        var now = new List<BatteryMinute>();
        foreach (var m in minutes)
        {
            // On the charger in between (the charge went up), or too long since the last minute.
            if (now.Count > 0 && (m.Ts - now[^1].Ts > SameStretch || m.Level > now[^1].Level + 1)) { list.Add(new BatteryStretch(now)); now = []; }
            now.Add(m);
        }
        if (now.Count > 0) list.Add(new BatteryStretch(now));
        return new BatteryUse(list);
    }
}
