using Rigsight.Core.Settings;

namespace Rigsight.Core.Data;

// All timestamps are Unix seconds (UTC). Hour and day buckets start at *local* hour/midnight
// boundaries, so reports line up with the user's clock even in half-hour time zones.

public sealed class AppRow
{
    public long Id { get; set; }
    public string Exe { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Path { get; set; }
    public AppCategory Category { get; set; }
    public long FirstSeen { get; set; }
}

/// <summary>
/// One local day of <see cref="SystemMinute"/> rows, added up (system_day): minutes on, active and away time, sums and
/// counts for the averages, and the day's highs. Long periods (a year) read these instead of every minute.
/// </summary>
public sealed class SystemDay
{
    public long Day { get; set; }
    public int Minutes { get; set; }
    public double ActiveSec { get; set; }
    public double IdleSec { get; set; }
    public double CpuTempSum { get; set; }
    public int CpuTempN { get; set; }
    public double GpuTempSum { get; set; }
    public int GpuTempN { get; set; }
    public double CpuLoadSum { get; set; }
    public int CpuLoadN { get; set; }
    public double GpuLoadSum { get; set; }
    public int GpuLoadN { get; set; }
    public double? CpuTempMax { get; set; }
    public double? GpuTempMax { get; set; }
    public double? GpuHotMax { get; set; }
    public double? CpuVoltMax { get; set; }
    public double? GpuVoltMax { get; set; }
    public double? CpuPowerMax { get; set; }
    public double? GpuPowerMax { get; set; }

    // Temperatures by load band (see LoadBands), so a day's idle and heavy-load averages can be compared with other
    // days' without reading their minutes; and the clocks. All zero in days from before 0.9.1, until recomputed.
    public double IdleCpuSum { get; set; }
    public int IdleCpuN { get; set; }
    public double IdleGpuSum { get; set; }
    public int IdleGpuN { get; set; }
    public double LoadCpuSum { get; set; }
    public int LoadCpuN { get; set; }
    public double LoadGpuSum { get; set; }
    public int LoadGpuN { get; set; }
    public double CpuClockSum { get; set; }
    public int CpuClockN { get; set; }
    public double GpuClockSum { get; set; }
    public int GpuClockN { get; set; }

    public double OnSec() => Minutes * 60.0;

    public double? IdleCpu => IdleCpuN > 0 ? IdleCpuSum / IdleCpuN : null;
    public double? IdleGpu => IdleGpuN > 0 ? IdleGpuSum / IdleGpuN : null;
    public double? LoadCpu => LoadCpuN > 0 ? LoadCpuSum / LoadCpuN : null;
    public double? LoadGpu => LoadGpuN > 0 ? LoadGpuSum / LoadGpuN : null;
}

/// <summary>A fan the agent has seen: its sensor, and its name and hardware as the sensors list gives them.</summary>
public sealed record FanRow(long Id, string Sensor, string Name, string Hardware);

/// <summary>One fan's speed over one minute the PC was on (rpm, averaged and the highest).</summary>
public sealed record FanMinute(long Ts, long Fan, int RpmAvg, int RpmMax);

/// <summary>One fan's minutes of a local day added up (rpm sum over the minutes and their count, the highest, and the same at idle).</summary>
public sealed record FanDay(long Day, long Fan, double RpmSum, int RpmN, int RpmMax, double IdleSum, int IdleN)
{
    public double? Rpm => RpmN > 0 ? RpmSum / RpmN : null;
    public double? IdleRpm => IdleN > 0 ? IdleSum / IdleN : null;
}

/// <summary>One row per minute the PC was on: system-wide sensor summary and what was in front.</summary>
public sealed class SystemMinute
{
    public long Ts { get; set; }
    public double? CpuTemp { get; set; }
    public double? CpuTempMax { get; set; }
    /// <summary>The minute's lowest reading (null in minutes from before it was kept).</summary>
    public double? CpuTempMin { get; set; }
    public double? GpuTemp { get; set; }
    public double? GpuTempMax { get; set; }
    public double? GpuTempMin { get; set; }
    public double? GpuHotMax { get; set; }
    public double? GpuMemMax { get; set; }
    /// <summary>The minute's average hot spot and memory temperature (null in minutes from before they were kept: those have only the highest).</summary>
    public double? GpuHotAvg { get; set; }
    public double? GpuMemAvg { get; set; }
    /// <summary>The minute's lowest hot spot and memory temperature (null in minutes from before they were kept).</summary>
    public double? GpuHotMin { get; set; }
    public double? GpuMemMin { get; set; }
    public double? CpuLoad { get; set; }
    public double? GpuLoad { get; set; }
    public double? CpuPower { get; set; }
    public double? GpuPower { get; set; }
    public double? CpuVoltMax { get; set; }
    public double? GpuVoltMax { get; set; }
    public double? RamUsed { get; set; }
    /// <summary>App that was in front for most of the minute.</summary>
    public long? FgApp { get; set; }
    /// <summary>
    /// The app working the CPU (GPU) hardest in the minute before the minute's hottest CPU (GPU) reading: what its highs
    /// are put down to. Null when no app clearly was, and in minutes from before 0.8.1.
    /// </summary>
    public long? CpuApp { get; set; }
    public long? GpuApp { get; set; }
    /// <summary>Average clocks over the minute, in MHz (null before 0.9.1, or without the sensor).</summary>
    public double? CpuClock { get; set; }
    public double? GpuClock { get; set; }
    public int ActiveSec { get; set; }
    public int IdleSec { get; set; }
    /// <summary>
    /// What every process together read from and wrote to the drives, in bytes a second: the minute's average and its
    /// highest sample. Null in minutes from before 0.24.0, as are the three below.
    /// </summary>
    public double? DiskRate { get; set; }
    public double? DiskRateMax { get; set; }
    /// <summary>
    /// The memory Windows has promised to apps, as a share of all it can promise (RAM and page file), at its highest in
    /// the minute, 0 to 100. Near 100 is Windows about to run out, which memory "in use" doesn't show.
    /// </summary>
    public double? CommitPct { get; set; }
    /// <summary>The battery's charge at the end of the minute, 0 to 100. Null on a PC without one.</summary>
    public int? Battery { get; set; }
    /// <summary>The PC ran on its battery at some point in the minute. Null on a PC without one.</summary>
    public bool? OnBattery { get; set; }
    /// <summary>What the battery gave in the minute (W, its average), as Windows reads it. Only on the battery, and null where the battery doesn't say (1.24).</summary>
    public double? BatteryDraw { get; set; }
    /// <summary>The graphics card's memory in use (the minute's average) and all it has, in MB. Null before 0.24.0 or where the card doesn't say.</summary>
    public double? VramUsed { get; set; }
    public double? VramTotal { get; set; }
    /// <summary>The app in front's own video memory (its most in the minute, MB), where VramUsed is every app's together.</summary>
    public double? FgVram { get; set; }
    /// <summary>
    /// The game in front's frames a second over the minute and its 1% low (the rate of its slowest frames), as RivaTuner
    /// measured them. Null when no game was in front, RivaTuner wasn't measuring it, and in minutes from before 0.29.0.
    /// </summary>
    public double? Fps { get; set; }
    public double? FpsLow { get; set; }
}

/// <summary>
/// One app in one minute, for the apps that did the most then (see the agent's Tracker.TopApps): its share of the
/// CPU and of the GPU (0 to 100, as Task Manager says them), its memory in MB and what it read and wrote in bytes a
/// second, each the minute's average. What an opened crash names as having driven a part hot, with how much.
/// </summary>
public sealed record AppMinute(long Ts, long App, double Cpu, double Gpu, double MemMb, double Disk);

/// <summary>Per-app totals for one local hour. Written as deltas and summed by the database.</summary>
public sealed class AppHour
{
    public long Ts { get; set; }
    public long AppId { get; set; }

    /// <summary>In front and in use.</summary>
    public double FgSec { get; set; }
    /// <summary>In front but the user was away.</summary>
    public double IdleSec { get; set; }
    /// <summary>Open with a visible window, but another app was in front.</summary>
    public double BgSec { get; set; }
    /// <summary>Open with all windows minimized.</summary>
    public double MinSec { get; set; }

    public double CpuSum { get; set; }
    public int CpuN { get; set; }
    public double? CpuMax { get; set; }
    public double MemSum { get; set; }
    public int MemN { get; set; }
    public double? MemMax { get; set; }

    // Hardware readings attributed to this app while it was in use.
    public double CpuTempSum { get; set; }
    public int CpuTempN { get; set; }
    public double? CpuTempMax { get; set; }
    public double GpuTempSum { get; set; }
    public int GpuTempN { get; set; }
    public double? GpuTempMax { get; set; }
    public double? GpuHotMax { get; set; }
    public double? CpuPowerMax { get; set; }
    public double? GpuPowerMax { get; set; }
    public double? CpuVoltMax { get; set; }
    public double? GpuVoltMax { get; set; }
    public double GpuLoadSum { get; set; }
    public int GpuLoadN { get; set; }

    public bool IsEmpty => FgSec == 0 && IdleSec == 0 && BgSec == 0 && MinSec == 0 && CpuN == 0 && MemN == 0 && CpuTempN == 0;
}

/// <summary>A stretch of time actively using one app (like "played for 2h 14m").</summary>
public sealed class SessionRow
{
    public long Id { get; set; }
    public long AppId { get; set; }
    public long Start { get; set; }
    public long End { get; set; }
    public double ActiveSec { get; set; }
    public double? CpuTempMax { get; set; }
    public double? GpuTempMax { get; set; }
    public bool IsGame { get; set; }
}

public sealed class DriveDay
{
    public long Day { get; set; }
    public string Drive { get; set; } = "";
    public double UsedGb { get; set; }
    public double TotalGb { get; set; }
}

/// <summary>A physical drive's health on one day (see RigsightDb.UpsertDriveHealth): the counters as last read that day.</summary>
public sealed class DriveHealthDay
{
    public long Day { get; set; }
    /// <summary>The drive's lasting key (DriveKey).</summary>
    public string Drive { get; set; } = "";
    public string Name { get; set; } = "";
    public double? Life { get; set; }
    public long? Hours { get; set; }
    public long? PowerOns { get; set; }
    public double? ReadGb { get; set; }
    public double? WrittenGb { get; set; }
    public double? TempMax { get; set; }
    public double? TempAvg { get; set; }
    public long? Reallocated { get; set; }
    public long? Pending { get; set; }
    public long? Uncorrectable { get; set; }
    public string Status { get; set; } = "";

    // Kept since Every reading was reworked (its month-ago figures, see DriveCounts); null on older days.

    /// <summary>199, cable or connection errors (SATA).</summary>
    public long? CableErrors { get; set; }
    /// <summary>187, data it couldn't read back (SATA).</summary>
    public long? ReportedUncorrectable { get; set; }
    /// <summary>188, commands that timed out (SATA).</summary>
    public long? Timeouts { get; set; }
    /// <summary>NVMe 14, data it couldn't read back.</summary>
    public long? MediaErrors { get; set; }
    /// <summary>NVMe 3, spare blocks left (percent).</summary>
    public long? Spare { get; set; }
    /// <summary>NVMe 1, the drive's warning flag (its bits).</summary>
    public long? Warning { get; set; }
    /// <summary>Sudden shut-offs (NVMe 13; SATA 192 or 174).</summary>
    public long? ShutOffs { get; set; }
}

public static class TimeUtil
{
    public static long ToUnix(DateTime local) => new DateTimeOffset(local).ToUnixTimeSeconds();
    public static DateTime FromUnix(long unix) => DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime;
    public static long NowUnix() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public static long NowUnixMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public static DateTime LocalMinuteStart(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0, t.Kind);
    public static DateTime LocalHourStart(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, 0, 0, t.Kind);

    /// <summary>
    /// Start of the current local hour as Unix seconds, counted back from now. Unlike converting a local
    /// time, this can't be off by an hour in the repeated hour when clocks go back, and it keeps local hour
    /// boundaries for half-hour time zones (e.g. India, UTC+5:30).
    /// </summary>
    public static long LocalHourStartUnix()
    {
        var now = DateTime.Now;
        return NowUnix() - (now.Minute * 60 + now.Second);
    }

    /// <summary>An hour the clock skipped (2 AM on the night it goes forward): there was nothing in it to record.</summary>
    /// <param name="zone">This PC's time zone; a test gives its own.</param>
    public static bool IsSkipped(DateTime hour, TimeZoneInfo? zone = null) =>
        (zone ?? TimeZoneInfo.Local).IsInvalidTime(DateTime.SpecifyKind(hour, DateTimeKind.Unspecified));

    /// <summary>How long really passed between two local times: across a night the clock changes, subtracting them is an hour off.</summary>
    public static TimeSpan Between(DateTime from, DateTime to) => to.ToUniversalTime() - from.ToUniversalTime();
}

/// <summary>What was going on just before a crash (see RigsightDb.GetCrashContext).</summary>
/// <summary>
/// A day's heat (heat_day): for an app, its minutes of steady heavy GPU load with the GPU and CPU temperatures and GPU
/// power summed; for app 0, the minutes at rest with their temperatures.
/// </summary>
/// <summary>One fan's steady-load minutes at one temperature step for one app on one day, and their speed sum (fan_curve_day).</summary>
public sealed record FanCurveDay(long Day, long Fan, long App, int Temp, int N, double RpmSum);

/// <summary>
/// One finished day of the fans' loudness (fan_level_day, see <see cref="Reports.FanLevels"/>): its minutes at each
/// level, how many times the fans started up (<paramref name="Kind"/> says what was counted, a <see cref="Reports.FanStartKind"/>),
/// its longest stretch still (or quiet) and when it began, its minutes' scores added up, and the app in front while the
/// fans ran hardest with that app's share of the scores.
/// </summary>
public sealed record FanLevelDay(long Day, int Silent, int Quiet, int Busy, int Loud, int Starts, int Kind, int LongestN, long LongestFrom,
    double ScoreSum, long? LoudApp, double LoudAppScore)
{
    public int Minutes => Silent + Quiet + Busy + Loud;
    public int[] Levels => [Silent, Quiet, Busy, Loud];
}

/// <param name="PowerSum">The GPU's power; <paramref name="CpuPowerSum"/> the CPU's (kept since 1.31.0, filled in for the days before).</param>
public sealed record HeatDay(long Day, long App, int N, double GpuSum, int GpuN, double CpuSum, int CpuN, double PowerSum, int PowerN, double CpuPowerSum = 0, int CpuPowerN = 0);

/// <param name="NoReadings">Nothing at all was recorded in the five minutes before it, though recording had begun by then
/// (not the same as a temperature that wasn't read in a recorded minute).</param>
public sealed record CrashContext(double? CpuBefore, double? GpuBefore, long? FrontApp, double? SessionSec, bool NoReadings = false)
{
    /// <summary>How busy the processor and the graphics card were over the ten minutes before, on average (percent), and the card's power (watts).</summary>
    public double? CpuLoad { get; init; }
    public double? GpuLoad { get; init; }
    public double? GpuPower { get; init; }
    /// <summary>How many of those ten minutes were recorded.</summary>
    public int Minutes { get; init; }
    /// <summary>The last minute somebody was at the PC, within the four hours before (Unix seconds).</summary>
    public long? LastActive { get; init; }
    /// <summary>The first minute recorded again after it, within a day (Unix seconds): when a PC that went down was back on.</summary>
    public long? BackOn { get; init; }
    /// <summary>Memory in use in the last recorded minute before it (GB).</summary>
    public double? RamUsed { get; init; }
}

/// <summary>
/// One minute of internet use, all apps together (net_minute), in bytes: downloaded and uploaded, the part by apps that
/// weren't in front, and the part while nobody was at the PC; the local network apart. <see cref="Steady"/> is the speed
/// the download held for most of the minute (bytes a second: three seconds in four were at least this fast), and
/// <see cref="App"/> the app that downloaded the most in it.
/// </summary>
public sealed record NetMinute(long Ts, long Down, long Up, long BgDown, long BgUp, long AwayDown, long AwayUp, long Lan, long? Steady, long? App);

/// <summary>
/// A local day of <see cref="NetMinute"/> rows added up (net_day). <see cref="Best"/> is the day's fastest steady download
/// (bytes a second; null when nothing downloaded steadily enough to say), and <see cref="BestTs"/> its minute.
/// </summary>
public sealed record NetDay(long Day, int Minutes, long Down, long Up, long BgDown, long BgUp, long AwayDown, long AwayUp, long Lan, long? Best, long? BestTs)
{
    /// <summary>Everything that moved while the app doing it wasn't in front, someone there or not.</summary>
    public long Background => BgDown + BgUp + AwayDown + AwayUp;
}

/// <summary>
/// One app's internet use in an hour (net_app_hour) or a day (net_app_day), in bytes: written as deltas and summed by the
/// database. Down and Up are all of it; the Bg and Away parts are while it wasn't in front (with someone at the PC, and
/// without); GameDown what it downloaded while a game was in front; Lan its local network traffic both ways.
/// </summary>
public sealed class NetAppUse
{
    public long Ts { get; set; }
    public long App { get; set; }
    public long Down { get; set; }
    public long Up { get; set; }
    public long BgDown { get; set; }
    public long BgUp { get; set; }
    public long AwayDown { get; set; }
    public long AwayUp { get; set; }
    public long GameDown { get; set; }
    public long Lan { get; set; }
    /// <summary>TCP sent again to the internet because it wasn't answered (issue #20), in its own table; 0 where not recorded.</summary>
    public long Resent { get; set; }

    public long Total => Down + Up;
    public long Background => BgDown + BgUp + AwayDown + AwayUp;
    public bool IsEmpty => Down == 0 && Up == 0 && Lan == 0;
}

/// <summary>A big download: one app taking in a lot in one go (net_transfer). Sec is the seconds it was moving, for its speed.</summary>
public sealed record NetTransfer(long Start, long App, long End, long Bytes, int Sec)
{
    /// <summary>Bytes a second while it was moving.</summary>
    public double Speed => Sec > 0 ? (double)Bytes / Sec : 0;
}

/// <summary>Why the internet went: the cable or Wi-Fi itself, or past the PC (the router, the provider).</summary>
public enum NetDropKind { Link, Internet }

/// <summary>
/// A minute of the line check (net_ping): the pings sent to each of the two stops (this PC's router, and the internet
/// provider's first router after it), the middle and the longest time they took (milliseconds), how many of each went
/// unanswered, and how much the provider's times jumped from one to the next (jitter). A stop not found (or not
/// answering at all) has no times: null, never 0.
/// </summary>
public sealed record NetPing(long Ts, int Sent, int? LanMs, int? LanMax, int LanLost, int? IspMs, int? IspMax, int IspLost, int? Jitter);

/// <summary>A time the internet dropped (net_drop), from when to when (unix seconds).</summary>
public sealed record NetDrop(long Start, long End, NetDropKind Kind)
{
    public long Seconds => End - Start;
}
