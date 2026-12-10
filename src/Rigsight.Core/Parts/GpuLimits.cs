namespace Rigsight.Core.Parts;

/// <summary>
/// NVIDIA's reasons for holding a card's clocks back (issue #20, 9a), from its management library's bits (NVIDIA's
/// nvmlClocksEventReasons): grouped into the three a person can do something about. Idle, the app's own clock setting,
/// sync boost and the display clock aren't limits, so they're left out.
/// </summary>
public static class GpuLimits
{
    public const ulong Idle = 0x1, SwPowerCap = 0x4, HwSlowdown = 0x8, SwThermal = 0x20, HwThermal = 0x40, HwPowerBrake = 0x80;

    [Flags]
    public enum Limit { None = 0, Power = 1, Heat = 2, Hardware = 4 }

    public static Limit Of(ulong reasons)
    {
        var l = Limit.None;
        if ((reasons & (SwPowerCap | HwPowerBrake)) != 0) l |= Limit.Power;
        if ((reasons & (SwThermal | HwThermal)) != 0) l |= Limit.Heat;
        if ((reasons & HwSlowdown) != 0 && (reasons & (HwThermal | HwPowerBrake)) == 0) l |= Limit.Hardware;
        return l;
    }
}
