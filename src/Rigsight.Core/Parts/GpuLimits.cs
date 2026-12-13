namespace Rigsight.Core.Parts;

/// <summary>
/// NVIDIA's reasons for keeping a card's speed down (issue #20, 9a), from its management library's bits (NVIDIA's
/// nvmlClocksEventReasons): grouped into the ones a person can do something about. Idle, the app's own clock setting,
/// sync boost and the display clock aren't limits, so they're left out.
/// </summary>
/// <remarks>
/// The power limit doesn't mean the card drew all it may: measured 2026-12-13 on an RTX 3080 Ti, the reason was on for 94% of
/// the time in games at 282 W on average (311 W the highest minute) with 370 W allowed. A card has several power limits inside
/// it and NVIDIA doesn't say which, so no text may say the card reached its maximum watts.
/// </remarks>
public static class GpuLimits
{
    public const ulong Idle = 0x1, SwPowerCap = 0x4, HwSlowdown = 0x8, SwThermal = 0x20, HwThermal = 0x40, HwPowerBrake = 0x80;

    /// <summary>Kept in recorded close-ups as these numbers: never renumber.</summary>
    [Flags]
    public enum Limit { None = 0, Power = 1, Heat = 2, Hardware = 4, Brake = 8 }

    public static Limit Of(ulong reasons)
    {
        var l = Limit.None;
        if ((reasons & SwPowerCap) != 0) l |= Limit.Power;
        if ((reasons & (SwThermal | HwThermal)) != 0) l |= Limit.Heat;
        // A signal from outside the card (the power supply's, say): apart from the card's own power limit since 2026-12-13.
        if ((reasons & HwPowerBrake) != 0) l |= Limit.Brake;
        if ((reasons & HwSlowdown) != 0 && (reasons & (HwThermal | HwPowerBrake)) == 0) l |= Limit.Hardware;
        return l;
    }
}

/// <summary>An app's seconds under a limit (the app in front for most of each minute).</summary>
public sealed record GpuLimitApp(long App, long Seconds);

/// <summary>
/// One limit's time in a period (<see cref="GpuLimits.Limit.None"/>: the time with no limit), the apps in front then, longest
/// first, and the GPU's figures: the watts only from minutes the limit was on for at least half of (a minute's average says
/// nothing about a few of its seconds), the highest temperatures from every minute it was on in.
/// </summary>
public sealed record GpuLimitTime(GpuLimits.Limit Limit, long Seconds, IReadOnlyList<GpuLimitApp> Apps, double? Watts, double? WattsHighest, double? TempHighest, double? HotSpotHighest);

/// <summary>What limited an NVIDIA card's speed in a period, while a game ran.</summary>
/// <param name="Seconds">The time read. The limits can add up to more: two can be on in the same second.</param>
public sealed record GpuLimitReport(long Seconds, IReadOnlyList<GpuLimitTime> Times)
{
    public static readonly GpuLimitReport Empty = new(0, []);

    /// <summary>In the order they're shown: the limits, longest first, then no limit, which goes first only where it's the longest of all.</summary>
    public IEnumerable<GpuLimitTime> Shown
    {
        get
        {
            var limits = Times.Where(t => t.Limit != GpuLimits.Limit.None && t.Seconds > 0).OrderByDescending(t => t.Seconds).ToList();
            var none = Times.Where(t => t.Limit == GpuLimits.Limit.None && t.Seconds > 0).ToList();
            return none.Count > 0 && none[0].Seconds > limits.Select(t => t.Seconds).DefaultIfEmpty(0).Max() ? none.Concat(limits) : limits.Concat(none);
        }
    }
}
