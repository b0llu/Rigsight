using System.Text.Json;
using System.Text.Json.Serialization;
using Rigsight.Core.Apps;
using Rigsight.Core.Settings;

namespace Rigsight.Core.Protocol;

// The agent and the app talk over a named pipe using one JSON object per line.

public sealed class SensorMeta
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public SensorKind Kind { get; set; }
}

public sealed class HardwareMeta
{
    public string Name { get; set; } = "";
    /// <summary>LibreHardwareMonitor HardwareType name, e.g. "Cpu", "GpuNvidia", "SuperIO".</summary>
    public string Type { get; set; } = "";
    /// <summary>For a wireless device ("Device" type): what it is, "Mouse", "Keyboard", "Headset", "Controller" or "Other".</summary>
    public string? Device { get; set; }
    /// <summary>For a wireless device: how it's reached, "Logitech receiver", "Bluetooth", "Xbox Wireless".</summary>
    public string? Via { get; set; }
    public List<SensorMeta> Sensors { get; set; } = [];
}

/// <summary>Recent history of one key sensor, sent when the app connects so charts start filled.</summary>
public sealed class SeriesHistory
{
    public string Key { get; set; } = "";
    public long[] Times { get; set; } = [];
    public float?[] Values { get; set; } = [];
}

/// <summary>What the user is doing right now.</summary>
public sealed class ActivityInfo
{
    public string? Exe { get; set; }
    public string? Name { get; set; }
    public string? Path { get; set; }
    public AppCategory Category { get; set; }
    /// <summary>User is at the PC (recent input, or a fullscreen app is running).</summary>
    public bool Present { get; set; }
    public bool Fullscreen { get; set; }
    public bool Paused { get; set; }
    /// <summary>Unix seconds when the current session of the foreground app started (0 = none).</summary>
    public long SessionStart { get; set; }
    public double SessionActiveSec { get; set; }
    public double? SessionCpuMax { get; set; }
    public double? SessionGpuMax { get; set; }
    /// <summary>
    /// Since 1.23.0, the app in front's own GPU memory at the last process sample, in MB (the GPU page's GPU MEMORY tile).
    /// Null where Windows doesn't say, and from an older agent.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? VramMb { get; set; }
}

/// <summary>Running totals for today, kept live by the agent.</summary>
public sealed class TodayInfo
{
    public double OnSec { get; set; }
    public double ActiveSec { get; set; }
    public double IdleSec { get; set; }
    public string? TopApp { get; set; }
    public double TopAppSec { get; set; }
    public double? CpuPeak { get; set; }
    /// <summary>When the peak was (unix seconds).</summary>
    public long? CpuPeakTime { get; set; }
    /// <summary>The app working the CPU hardest just before the peak; null when no app clearly was.</summary>
    public string? CpuPeakApp { get; set; }
    public double? GpuPeak { get; set; }
    public long? GpuPeakTime { get; set; }
    public string? GpuPeakApp { get; set; }
    /// <summary>
    /// The CPU's busiest minute today, in percent, with when and the app doing the work: what Home shows where the
    /// CPU's temperature can't be read (a standard account). Null before the first full minute, or from an older agent.
    /// </summary>
    public double? CpuBusy { get; set; }
    public long? CpuBusyTime { get; set; }
    public string? CpuBusyApp { get; set; }
    public AppCategory? CpuBusyCategory { get; set; }
    /// <summary>What kind of app each peak's app is (for the words under it); null with no app, or from an older agent.</summary>
    public AppCategory? CpuPeakCategory { get; set; }
    public AppCategory? GpuPeakCategory { get; set; }

    /// <summary>"While playing Rematch", or the time when no app clearly was (null before the first reading).</summary>
    [JsonIgnore] public string? CpuPeakLine => PeakWords.Line(CpuPeak, CpuPeakApp, CpuPeakTime, CpuPeakCategory);
    [JsonIgnore] public string? GpuPeakLine => PeakWords.Line(GpuPeak, GpuPeakApp, GpuPeakTime, GpuPeakCategory);
    [JsonIgnore] public string? CpuBusyLine => PeakWords.Line(CpuBusy, CpuBusyApp, CpuBusyTime, CpuBusyCategory);
}

/// <summary>A drive's SMART health, as judged the way CrystalDiskInfo does (hard drives have no wear "Life").</summary>
public sealed class DriveHealthInfo
{
    public string Name { get; set; } = "";
    /// <summary>Good · Caution · Bad · Unknown</summary>
    public string Status { get; set; } = "Unknown";
    /// <summary>Sectors moved to spares, waiting to be, and unreadable (SATA drives; null when not reported).</summary>
    public long? ReallocatedSectors { get; set; }
    public long? PendingSectors { get; set; }
    public long? UncorrectableSectors { get; set; }

    // The rest of what the drive reports (wear and drive details, 2026-11-14), read by the same SMART read.

    /// <summary>The drive's lasting name (see <see cref="Rigsight.Core.Storage.DriveKey"/>): what its daily record and its reads and writes are kept under.</summary>
    public string? Key { get; set; }
    /// <summary>Windows' number for the drive (\\.\PhysicalDriveN), which <see cref="VolumeSpace.Disk"/> gives each letter.</summary>
    public int? DiskNumber { get; set; }
    public bool IsNvme { get; set; }
    public bool IsSsd { get; set; }
    /// <summary>"NVMe", "SATA", "USB"… as Windows reports the connection.</summary>
    public string? Bus { get; set; }
    public ulong SizeBytes { get; set; }
    /// <summary>Life left, 100 new to 0 (SSDs; null for a hard drive).</summary>
    public double? Life { get; set; }
    /// <summary>Everything the drive says it has read and written in its life, in its own GB of 1,024s (see <see cref="Rigsight.Core.Storage.DriveGb"/>).</summary>
    public double? ReadGb { get; set; }
    public double? WrittenGb { get; set; }
    public long? PowerOnHours { get; set; }
    public long? PowerOnCount { get; set; }
    public double? Temperature { get; set; }
    /// <summary>The temperature the drive itself warns at (an NVMe drive's WCTEMP), when it says.</summary>
    public double? TemperatureWarning { get; set; }
    public double? TemperatureCritical { get; set; }
    /// <summary>Every attribute it reports, as CrystalDiskInfo lists them (NVMe drives' health log is given the same shape).</summary>
    public List<DriveAttribute>? Attributes { get; set; }
}

/// <summary>One SMART attribute: its number and the maker's name for it, the drive's own score now, its worst and the score it calls failing at, and the raw count.</summary>
public sealed class DriveAttribute
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Current { get; set; }
    public int Worst { get; set; }
    public int Threshold { get; set; }
    public ulong Raw { get; set; }
}

/// <summary>Sensors the agent isn't reading right now, and why (hello). Nothing skipped: no parts, no safe mode.</summary>
public sealed class SensorStatus
{
    /// <summary>What's paused for another program: e.g. { "Motherboard", ["Gigabyte Control Center"] }.</summary>
    public List<SkippedSensors> Paused { get; set; } = [];

    /// <summary>The last hardware scan didn't finish (the PC hung or had to be restarted), so the risky parts were skipped.</summary>
    public bool SafeMode { get; set; }

    /// <summary>Windows' kernel memory kept growing while the hardware was read, so reading those parts was stopped.</summary>
    public bool StoppedForMemory { get; set; }

    /// <summary>
    /// What is wrong with the PawnIO driver, which CPU readings come through: null (nothing, or the agent has no admin
    /// rights and says that instead) · "missing" (not on this PC) · "stopped" (installed, but Windows doesn't have it
    /// running and the CPU's temperature isn't read).
    /// </summary>
    public string? Driver { get; set; }

    /// <summary>The agent installing the driver after "Install": null · "installing" · "failed" · "no-winget".</summary>
    public string? DriverInstall { get; set; }

    /// <summary>The install failed while Windows saw no internet connection (1.24): Settings says that's why.</summary>
    public bool DriverInstallOffline { get; set; }
}

/// <summary>One kind of hardware that isn't being read, and the programs it was left to.</summary>
public sealed class SkippedSensors
{
    /// <summary>Motherboard · Fan hubs · Power supply</summary>
    public string Part { get; set; } = "";
    public List<string> Because { get; set; } = [];
}

/// <summary>One app's live resource use (all of its processes combined).</summary>
public sealed class ProcInfo
{
    public string Exe { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Path { get; set; }
    public int Count { get; set; }
    public double Cpu { get; set; }
    public double MemMB { get; set; }
    public bool HasWindow { get; set; }
    /// <summary>Its kind (Games, Browsing…), the person's choice where they made one; null from an older agent.</summary>
    public AppCategory? Category { get; set; }
    /// <summary>What its processes read and write, in bytes a second (0 from an agent that doesn't measure it). Most apps
    /// are at rest at any moment: nothing is sent for those.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Disk { get; set; }
    /// <summary>How busy it keeps the main GPU, 0–100 (its busiest engine, see GpuSampler); null where Windows gives no
    /// per-app figures, and from an older agent.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Gpu { get; set; }
    /// <summary>When the earliest of its processes started (Unix seconds; 0: not known).</summary>
    public long Started { get; set; }
    /// <summary>Windows marks one of its processes as one it can't lose: ending it stops Windows. Not said by an agent
    /// without admin rights, nor by an older one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Critical { get; set; }
    /// <summary>Each of its processes, biggest first; only for apps the app asked about ("procs-detail").</summary>
    public List<ProcDetail>? Processes { get; set; }
}

/// <summary>One process of an app.</summary>
public sealed class ProcDetail
{
    public int Pid { get; set; }
    /// <summary>When it started (a FILETIME): its ID is given to another process once it has gone. 0 from an agent before 1.24.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Created { get; set; }
    /// <summary>What it is: its window's title, or its role ("Tab", "Graphics", a service's name…).</summary>
    public string Label { get; set; } = "";
    /// <summary>
    /// Its part in an app made of many processes ("Tab", "Extension", "Graphics", "Main"…), whatever its label says (a
    /// window's title takes the label's place); null for an app that isn't built that way.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Kind { get; set; }
    public double Cpu { get; set; }
    public double MemMB { get; set; }
    /// <summary>What it reads and writes, in bytes a second.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Disk { get; set; }
    /// <summary>Windows marks it as a process it can't lose (see <see cref="ProcInfo.Critical"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Critical { get; set; }
}

/// <summary>The internet right now (the last second): the whole connection's speed and each app's, in bytes a second.</summary>
public sealed class NetLive
{
    /// <summary>When (unix seconds).</summary>
    public long Time { get; set; }
    public double Down { get; set; }
    public double Up { get; set; }
    /// <summary>The apps moving anything, fastest first.</summary>
    public List<NetAppLive> Apps { get; set; } = [];
    /// <summary>Windows has stopped delivering network events though the network is in use, and the agent couldn't get
    /// them back: nothing is being recorded for now (it keeps trying).</summary>
    public bool Stalled { get; set; }
    /// <summary>While <see cref="Stalled"/>: since when nothing is recorded (unix seconds; null from an agent before 1.24).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? StalledSince { get; set; }
    /// <summary>While <see cref="Stalled"/>: <see cref="Down"/> and <see cref="Up"/> are the whole PC's, from the network
    /// cards' own counters, with no apps (issue #13: the speeds went blank with the apps).</summary>
    public bool FromCards { get; set; }

    /// <summary>Whether <see cref="Down"/> and <see cref="Up"/> are a real speed now (the apps' sum, or the cards').</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasSpeed => !Stalled || FromCards;
}

/// <summary>
/// The line right now (the last minute of the line check): the middle ping to this PC's router (the home side) and to
/// the internet provider's first router (the provider's side), in milliseconds, how much the provider's jumped, and the
/// share of pings that went unanswered. Null times: that stop isn't known or didn't answer.
/// </summary>
public sealed class LineLive
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LanMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? IspMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Jitter { get; set; }
    public double LostPercent { get; set; }
    /// <summary>The provider's router was found: without it only the home side is checked.</summary>
    public bool ProviderFound { get; set; }
    /// <summary>The server of each game, call or picked app being checked now (null: none, or no admin trace to find them).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ServerLive>? Servers { get; set; }
}

/// <summary>
/// One app's server as checked now: its last minute's middle, the last 10 minutes' checks (null for one that didn't come
/// back), how many of those were lost, and its usual range when there's one.
/// </summary>
public sealed class ServerLive
{
    public string Exe { get; set; } = "";
    /// <summary>game · call · remote · picked</summary>
    public string Kind { get; set; } = "";
    public string Server { get; set; } = "";
    /// <summary>The city the server's name gives, when it gives one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Place { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Ms { get; set; }
    public int Sent { get; set; }
    public int Lost { get; set; }
    /// <summary>The server doesn't answer any way it's checked: its ping can't be shown.</summary>
    public bool NoAnswer { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? UsualLow { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? UsualHigh { get; set; }
    /// <summary>The last 10 minutes' checks, oldest first (-1 for one that didn't come back).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<int>? Recent { get; set; }
}

public sealed class NetAppLive
{
    public string Exe { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Path { get; set; }
    public double Down { get; set; }
    public double Up { get; set; }
}

/// <summary>Agent → app.</summary>
/// <summary>
/// The Latency page's live view (issue #15), sent with each tick only while the page is open: the last two minutes a
/// second at a time, the longest driver call and whose, and the app wake-up checks' longest and middle.
/// </summary>
public sealed class LatencyLive
{
    /// <summary>The driver trace is running (admin rights): without it the driver figures are empty.</summary>
    public bool Drivers { get; set; }
    /// <summary>The agent has admin rights: without Drivers, the trace is only down for now (Windows stopped it), not refused.</summary>
    public bool Admin { get; set; }
    /// <summary>The app wake-up check is on (its setting).</summary>
    public bool WakeOn { get; set; }
    /// <summary>Its checks a second now: 64, 8, 2, or 0 while Battery Saver is on.</summary>
    public int WakeRate { get; set; }
    /// <summary>Unix seconds, oldest first; the arrays below are the same length.</summary>
    public long[] Seconds { get; set; } = [];
    public int[] DriverUs { get; set; } = [];
    /// <summary>The driver file behind each second's longest call ("" for none, or one that matched no driver).</summary>
    public string[] Driver { get; set; } = [];
    public int[] WakeUs { get; set; } = [];
    public int[] WakeMedianUs { get; set; } = [];

    /// <summary>
    /// Since 1.23.0 (issue #18, item 11): every driver that made a call in the last <see cref="DriversNowSeconds"/>
    /// seconds, busiest first, for Drivers right now. Sent every 2 seconds; null on the ticks between (the page keeps
    /// what it has), from older agents, and while the driver trace isn't running. Empty: no driver made a call.
    /// </summary>
    public List<LatencyDriverNow>? DriversNow { get; set; }
    /// <summary>The seconds <see cref="DriversNow"/> covers: 10, fewer just after the page opened.</summary>
    public int DriversNowSeconds { get; set; }
}

/// <summary>A driver's calls over the last few seconds (see <see cref="LatencyLive.DriversNow"/>), threaded DPCs left out as everywhere else.</summary>
public sealed class LatencyDriverNow
{
    /// <summary>Its file, lower case ("nvlddmkm.sys"), or "" for calls that matched no loaded driver.</summary>
    public string Driver { get; set; } = "";
    public int Calls { get; set; }
    /// <summary>Its own time on the CPU in those seconds, all cores together (µs): its DPCs' and its interrupts' below.</summary>
    public long BusyUs { get; set; }
    public long DpcUs { get; set; }
    public long IsrUs { get; set; }
    /// <summary>Its longest single call (µs).</summary>
    public int LongestUs { get; set; }
}

public sealed class AgentMessage
{
    /// <summary>hello · tick · procs · settings · navigate · overlay · update · scanned (the answer to "scan-now") · history-cleared · drives (each time the drives are read, in <see cref="Drives"/>)</summary>
    public string T { get; set; } = "";

    // hello
    public string? Version { get; set; }
    public bool IsAdmin { get; set; }
    /// <summary>The agent runs under a standard account: admin rights would take someone else's password, so nothing asks for them.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool StandardAccount { get; set; }
    /// <summary>The PC starts Rigsight for everyone who signs in / keeps it up to date by itself (hello and "status"); see MachineSetup.</summary>
    public bool? Everyone { get; set; }
    public bool? KeepUpdated { get; set; }
    /// <summary>Whether the agent is registered to start with Windows (hello and "status").</summary>
    public bool? StartupEnabled { get; set; }
    public List<HardwareMeta>? Hardware { get; set; }
    public Dictionary<string, int>? Keys { get; set; }
    /// <summary>The graphics adapters as Windows offers them to games (the main GPU first); null from agents before 0.5.17.</summary>
    public List<KeySensors.PreferredGpu>? PreferredGpus { get; set; }
    public List<SeriesHistory>? History { get; set; }
    /// <summary>The internet's speed over the last minute (hello), oldest first; null without app network use (no admin rights).</summary>
    public List<NetLive>? NetHistory { get; set; }
    public List<DriveHealthInfo>? Drives { get; set; }
    /// <summary>Sensors left out on purpose (another program controls that hardware, or the last scan didn't finish).</summary>
    public SensorStatus? SensorStatus { get; set; }

    // hello / settings
    public RigsightSettings? Settings { get; set; }
    /// <summary>Which of the agent's copies <see cref="Settings"/> is: the app sends it back with a change, as the copy it was made on.</summary>
    public long? SettingsRev { get; set; }

    // tick
    public long Time { get; set; }
    public float?[]? Values { get; set; }
    public ActivityInfo? Activity { get; set; }
    public TodayInfo? Today { get; set; }
    /// <summary>Today's [lowest, highest] per sensor id: every sensor when <see cref="ExtremesFull"/>, else only changes.</summary>
    public Dictionary<string, double[]>? Extremes { get; set; }
    public string? ExtremesDay { get; set; }
    public bool ExtremesFull { get; set; }
    /// <summary>The internet this second (null: not read, no admin rights).</summary>
    public NetLive? Net { get; set; }
    /// <summary>The line check's last minute (null: no router found yet, or an agent from before 1.3.0).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LineLive? Line { get; set; }
    /// <summary>The taskbar readings waiting for room in "+N" (by sensor id); null when every one fits.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? TrayWaiting { get; set; }

    /// <summary>
    /// With a readings tick: since when Windows has sent no drive activity though the drives are busy (unix seconds; 1.24).
    /// Null while it's recorded, without admin rights, and from an older agent.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? DiskStalledSince { get; set; }

    // procs
    public List<ProcInfo>? Procs { get; set; }
    /// <summary>What every process together reads and writes, in bytes a second (null from an agent that doesn't measure it).</summary>
    public double? Disk { get; set; }

    // overlay (also on hello): whether it's on screen, and whether another program already owns its shortcut
    public bool? OverlayVisible { get; set; }
    public bool? OverlayHotkeyTaken { get; set; }
    /// <summary>The Ask shortcut (Settings › Ask RigSight) is already used by another program.</summary>
    public bool? AskHotkeyTaken { get; set; }
    /// <summary>RivaTuner: running · stopped · missing · installing · install-failed</summary>
    public string? RtssState { get; set; }
    /// <summary>RivaTuner draws its own frame rate too ("Show own statistics"), from its profiles (1.27, issue #21); null from an older agent.</summary>
    public bool? RtssOwnStats { get; set; }
    /// <summary>
    /// RigSight keeps RivaTuner's own frame rate off itself while the overlay is on, and puts it back after (1.27, the agent has
    /// admin rights); false without admin rights, when the page says so instead; null from an older agent.
    /// </summary>
    public bool? RtssManaged { get; set; }
    /// <summary>Games whose own RivaTuner profile turns it off (its display or detection), by name; left as they are (1.27).</summary>
    public List<string>? RtssOffGames { get; set; }
    /// <summary>RivaTuner's Global profile turns its on-screen display off, so the overlay can't show through it (1.27).</summary>
    public bool? RtssOsdOff { get; set; }
    /// <summary>RigSight looks after RivaTuner now: <see cref="RtssManaged"/> and the overlay shown at least once (1.27).</summary>
    public bool? RtssActive { get; set; }

    // navigate (also allowed on hello)
    public string? Page { get; set; }
    public string? Arg { get; set; }

    /// <summary>update: "started" once the installer is running, "failed" if the agent couldn't start it.</summary>
    public string? UpdateStatus { get; set; }

    /// <summary>tick, while the Latency page is open: its live view (issue #15).</summary>
    public LatencyLive? Latency { get; set; }

    /// <summary>closeup, and hello: a close-up's state (issue #20); null from an older agent.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CloseUpState? CloseUp { get; set; }

    /// <summary>tick: each wireless device's charging by its battery reading's id ("charging", "full", see DeviceCharge.Wire); null when no device says (1.22.0).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Charge { get; set; }

    /// <summary>
    /// tick: the frames of the game in front, as the overlay shows them (1.24, for its preview and the taskbar's); null when
    /// none is in front or RivaTuner doesn't measure it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FrameLive? Frame { get; set; }

    /// <summary>tick, while the Storage page is open: what each drive reads and writes (1.24).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DisksLive? Disks { get; set; }
}

/// <summary>A game's frame rate, its last frame's time and its 1% low, as RivaTuner measures them.</summary>
public sealed class FrameLive
{
    public double Fps { get; set; }
    public double Ms { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Low { get; set; }
}

/// <summary>
/// What each drive read and wrote over the last second (1.24), sent with each tick only while the Storage page is open:
/// Windows' own count for the drive (no admin rights needed), and the apps behind it while the disk trace runs.
/// </summary>
public sealed class DisksLive
{
    /// <summary>The disk trace runs (admin rights): without it no app is named.</summary>
    public bool Apps { get; set; }
    public List<DiskNow> Drives { get; set; } = [];
}

/// <summary>One drive, by its number in Windows: bytes a second, and the apps moving the most (at most three).</summary>
public sealed class DiskNow
{
    public int Number { get; set; }
    public double Read { get; set; }
    public double Write { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<DiskAppNow>? Apps { get; set; }
}

public sealed class DiskAppNow
{
    /// <summary>"System" for what Windows' file cache reads and writes for the apps.</summary>
    public string Exe { get; set; } = "";
    public string Name { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Path { get; set; }
    /// <summary>Read and written together, bytes a second.</summary>
    public double Bytes { get; set; }
}

/// <summary>App → agent.</summary>
public sealed class UiMessage
{
    /// <summary>settings · cmd</summary>
    public string T { get; set; } = "";
    public RigsightSettings? Settings { get; set; }
    /// <summary>
    /// The agent's copy (its <see cref="AgentMessage.SettingsRev"/>) the change was made on: what the agent changed since
    /// (a tray switch, a widget's to-do) is kept, not undone by a copy that crossed it on the way. Null from an older app.
    /// </summary>
    public long? SettingsBase { get; set; }
    /// <summary>clear-history · startup-on · startup-off · pause · resume · quit · overlay-toggle · overlay-status · install-rtss · start-rtss · open-rtss · install-update · scan-now · task-ended …</summary>
    public string? Cmd { get; set; }
    public string? Arg { get; set; }
}

/// <summary>
/// The messages' JSON code, made when the app is built. Read by reflection, the agent's first message to a window
/// just opened (its hello, with every setting in it) had .NET make a setter for each field as the window opened: about
/// 850 of the 1,750 methods compiled while opening (2026-11-12).
/// </summary>
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, UseStringEnumConverter = true)]
/// <summary>
/// A close-up's state (issue #20), sent when it changes and each second while it records: whether one records, of what,
/// since when, what it has found so far, and when the newest report was saved. <see cref="Problem"/> says why one can't
/// start ("admin", "room", "failed", "running"); the shortcuts' troubles say who has the key ("taken" by another program,
/// "overlay", "ask", "other": RigSight's other close-up key).
/// </summary>
public sealed record CloseUpState
{
    public bool Recording { get; init; }
    /// <summary>Its report is being worked out (after Stop, a few seconds).</summary>
    public bool Working { get; init; }
    public string? Game { get; init; }
    public long StartedMs { get; init; }
    public int Seconds { get; init; }
    public int MaxSeconds { get; init; }
    public int SlowFrames { get; init; }
    public int LongDelays { get; init; }
    public int Marks { get; init; }
    /// <summary>When the last moment was marked (Unix ms), so the page can say so; 0: none yet.</summary>
    public long LastMarkMs { get; init; }
    /// <summary>The newest report saved (its start, Unix ms), so the page can open it.</summary>
    public long LastSaved { get; init; }
    public string? Problem { get; init; }
    public bool Admin { get; init; }
    public string? ShortcutTaken { get; init; }
    public string? MarkTaken { get; init; }
}

[JsonSerializable(typeof(AgentMessage))]
[JsonSerializable(typeof(UiMessage))]
[JsonSerializable(typeof(ProcInfo))]
internal sealed partial class ProtocolJsonContext : JsonSerializerContext;

public static class ProtocolJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() },
        // The generated code for the messages; anything else asked of it still by reflection.
        TypeInfoResolver = System.Text.Json.Serialization.Metadata.JsonTypeInfoResolver.Combine(ProtocolJsonContext.Default, new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()),
    };

    /// <summary>The same options by reflection only, as before the generated code (for the tests: both must write the same).</summary>
    internal static readonly JsonSerializerOptions ByReflection = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() },
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
}
