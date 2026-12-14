using System.Runtime.InteropServices;

namespace Rigsight.Agent.Sensors;

/// <summary>
/// Two things asked of Windows itself with each reading of the sensors, for what an opened crash shows of its minutes:
/// how much memory Windows has promised to apps, and the battery. Neither needs admin rights or a driver.
/// </summary>
internal static partial class SystemState
{
    /// <summary>
    /// The memory promised to apps as a share of all Windows can promise (RAM and page file together), 0 to 100; null if
    /// Windows won't say. This is what runs out when apps fail with "out of memory": memory "in use" can sit at 70%
    /// while this is at 99.
    /// </summary>
    public static double? CommitPct()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? CommitPct(status.TotalPageFile, status.AvailPageFile) : null;
    }

    /// <summary>The sensors' readings with these two beside them, as the tracker keeps them for the minute.</summary>
    public static KeyValues With(KeyValues readings)
    {
        var (charge, onBattery) = Battery();
        return readings with { CommitPct = CommitPct(), Battery = charge, OnBattery = onBattery, BatteryDraw = onBattery == true ? BatteryDraw() : null };
    }

    internal static double? CommitPct(ulong limit, ulong free) =>
        limit == 0 || free > limit ? null : 100.0 * (limit - free) / limit;

    /// <summary>The battery's charge (0 to 100) and whether the PC is running on it; both null on a PC without a battery.</summary>
    public static (int? Charge, bool? OnBattery) Battery() =>
        GetSystemPowerStatus(out var status) ? Battery(status.AcLine, status.BatteryFlag, status.BatteryPercent) : (null, null);

    /// <summary>
    /// What the battery is giving right now (W), as Windows reads it (1.24); null where it doesn't say. Asked only on the
    /// battery: a PC without one, or plugged in, never asks.
    /// </summary>
    public static double? BatteryDraw() =>
        CallNtPowerInformation(SystemBatteryState, 0, 0, out var state, (uint)Marshal.SizeOf<BatteryState>()) == 0
            ? BatteryDraw(state.BatteryPresent != 0, state.Discharging != 0, state.MaxCapacity, state.Rate) : null;

    /// <param name="maxCapacity">mWh; a battery that counts in percent instead gives 100 or so, and its rate isn't in mW.</param>
    /// <param name="rate">mW, below 0 while it gives; 0 or 0x80000000 where it doesn't say.</param>
    internal static double? BatteryDraw(bool present, bool discharging, uint maxCapacity, int rate) =>
        !present || !discharging || maxCapacity < 1000 || rate is 0 or int.MinValue || Math.Abs(rate) > 1_000_000 ? null : Math.Abs(rate) / 1000.0;

    private const int SystemBatteryState = 5;

    [StructLayout(LayoutKind.Sequential)]
    private struct BatteryState
    {
        public byte AcOnLine, BatteryPresent, Charging, Discharging, Spare0, Spare1, Spare2, Tag;
        public uint MaxCapacity, RemainingCapacity;
        public int Rate;
        public uint EstimatedTime, DefaultAlert1, DefaultAlert2;
    }

    [LibraryImport("powrprof.dll")]
    private static partial int CallNtPowerInformation(int level, nint input, uint inputLength, out BatteryState output, uint outputLength);

    /// <summary>The RAM Windows has available (free and standby) as a share of all of it, 0 to 100; null if Windows won't say.</summary>
    public static double? AvailableMemoryPct()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) && status.TotalPhys > 0 ? 100.0 * status.AvailPhys / status.TotalPhys : null;
    }

    /// <summary>The PC is running on its battery.</summary>
    public static bool OnBattery() => GetSystemPowerStatus(out var status) && Battery(status.AcLine, status.BatteryFlag, status.BatteryPercent).OnBattery == true;

    /// <summary>Battery Saver (Energy Saver) is on: SYSTEM_POWER_STATUS's SystemStatusFlag is 1 (the app wake-up check pauses).</summary>
    public static bool BatterySaver() => GetSystemPowerStatus(out var status) && status.SystemStatusFlag == 1;

    /// <param name="acLine">0 on the battery, 1 plugged in, 255 not known.</param>
    /// <param name="flag">128 = no battery, 255 = not known.</param>
    /// <param name="percent">0 to 100, or 255 for not known.</param>
    internal static (int? Charge, bool? OnBattery) Battery(byte acLine, byte flag, byte percent)
    {
        if (flag == 255 || (flag & 128) != 0) return (null, null);
        return (percent <= 100 ? percent : null, acLine == 0 ? true : acLine == 1 ? false : null);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLine, BatteryFlag, BatteryPercent, SystemStatusFlag;
        public uint BatteryLifeTime, BatteryFullLifeTime;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out PowerStatus status);
}
