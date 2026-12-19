using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rigsight.Core.CloseUps;

/// <summary>
/// A close-up worked out (issue #20): what is saved on disk and drawn on the Close-ups page. Only measured figures; where
/// nothing recorded explains a part of a slow frame's time, that part is <see cref="TimePart.NotKnown"/>. Times are Unix ms.
/// </summary>
public sealed record CloseUpReport
{
    /// <summary>When it started (Unix ms), which is also its file's name.</summary>
    public long StartMs { get; init; }
    public long EndMs { get; init; }
    /// <summary>The game recorded, or null for the whole PC.</summary>
    public string? Game { get; init; }
    public long GameApp { get; init; }
    /// <summary>The game's program (its full path), for its own icon; null when it couldn't be read.</summary>
    public string? GamePath { get; init; }
    public CloseUpEnd End { get; init; }
    public CloseUpOutcome Outcome { get; init; }

    /// <summary>The usual frame (ms, the middle of the recording's frames) and how many frames there were.</summary>
    public double UsualMs { get; init; }
    public int Frames { get; init; }
    /// <summary>Frames of 2 seconds or more (almost always loading), left out of everything else.</summary>
    public int Pauses { get; init; }

    /// <summary>
    /// Each part's extra time over all slow frames (ms, by <see cref="TimePart"/>), and the same part's time in a smooth frame
    /// (the average of the recording's frames near the usual one).
    /// </summary>
    public double[] Extra { get; init; } = new double[Parts.Count];
    public double[] Smooth { get; init; } = new double[Parts.Count];
    public double ExtraTotal => Extra.Sum();

    public List<SlowFrame> Slow { get; init; } = [];
    public List<WindowsDriverSeen> Drivers { get; init; } = [];
    /// <summary>The whole PC's moments (no game): long driver calls, sound dropouts, the person's marks.</summary>
    public List<Moment> Moments { get; init; } = [];

    // About this recording
    public double CostCpuPct { get; init; }
    public double CostMemoryMb { get; init; }
    public double Fps { get; init; }
    public double FpsBefore { get; init; }
    public long Events { get; init; }
    public long Lost { get; init; }
    public List<CloseUpMissing> Missing { get; init; } = [];

    public bool IsGame => Game is not null;
    public double DurationSec => (EndMs - StartMs) / 1000.0;
}

/// <summary>How a close-up came out: something to show, or which kind of "no answer".</summary>
public enum CloseUpOutcome { Found, NoSlowFrames, TooFew, NotClear, Incomplete, Failed, Moments, Quiet }

/// <summary>What the game's main thread did with a slow frame's time, in the order the page shows them.</summary>
public enum TimePart { Cpu, Gpu, Game, Core, Drive, Driver, NotKnown }

public static class Parts
{
    public const int Count = 7;
    public static readonly TimePart[] All = [TimePart.Cpu, TimePart.Gpu, TimePart.Game, TimePart.Core, TimePart.Drive, TimePart.Driver, TimePart.NotKnown];

    /// <summary>A part's name, as the page's key and the AI's look-up say it.</summary>
    public static string Name(TimePart part) => part switch
    {
        TimePart.Cpu => Lang.T("Game working on the CPU"),
        TimePart.Gpu => Lang.T("Waiting for the GPU"),
        TimePart.Game => Lang.T("Waiting for other parts of the game"),
        TimePart.Core => Lang.T("Waiting for a free core"),
        TimePart.Drive => Lang.T("Reading from the drive"),
        TimePart.Driver => Lang.T("A driver on its core"),
        _ => Lang.T("Not known"),
    };
}

/// <summary>One slow frame: when it ended, how long it took against the usual, its extra time by part, and what was around it.</summary>
public sealed record SlowFrame
{
    public long AtMs { get; init; }
    public double Ms { get; init; }
    public double UsualMs { get; init; }
    public double[] Extra { get; init; } = new double[Parts.Count];
    /// <summary>Where its time on the CPU was seen, largest first (ms each; from samples).</summary>
    public List<CpuIn> CpuIn { get; init; } = [];
    /// <summary>What else happened in or just before it.</summary>
    public List<Seen> Seen { get; init; } = [];
    /// <summary>The 300 ms around it, for the lanes: where the frame starts and ends in it (ms from the window's start).</summary>
    public double FromMs { get; init; }
    public double ToMs { get; init; }
    public List<Lane> Lanes { get; init; } = [];
}

/// <summary>Where a part of the CPU time was: the game itself, an overlay, the graphics driver, anti-cheat, Windows or a module by name.</summary>
public sealed record CpuIn(CpuWho Who, string Name, string File, double Ms);

public enum CpuWho { Game, Overlay, GraphicsDriver, AntiCheat, Windows, Driver, Other }

/// <summary>Something seen with a slow frame or a moment; <see cref="Kind"/> says how the page words it.</summary>
public sealed record Seen(SeenKind Kind, double Ms = 0, long Bytes = 0, int Count = 0, string? Name = null, string? File = null, double BeforeMs = 0);

public enum SeenKind { Compile, Read, MemoryBack, Trim, LeftDirect, InputLate, GpuLimit, DriverCall, OtherApp }

/// <summary>One lane of the 300 ms around a moment: its kind and the stretches in it (ms from the window's start).</summary>
public sealed record Lane(LaneKind Kind, List<Stretch> Stretches);

public enum LaneKind { Game, Drive, Drivers, OtherApps, Sound }

/// <summary>A stretch of a lane, with what it was (a <see cref="TimePart"/> for the game's lane) and a name for its hover.</summary>
public sealed record Stretch(double From, double To, TimePart TimePart, string? Name = null);

/// <summary>One of Windows' shared drivers with delays of 1 ms or more, and the drivers seen running inside them.</summary>
public sealed record WindowsDriverSeen(string File, int Delays, int LongestUs, List<InsideDriver> Inside, int Nothing, int OnlyWindows, int Both);

public sealed record InsideDriver(string File, string? Name, string? Maker, int Delays);

/// <summary>A moment of a recording without a game.</summary>
public sealed record Moment(long AtMs, MomentKind Kind, double Ms, string? Name, string? File, List<Seen> Seen, double FromMs, double ToMs, List<Lane> Lanes);

public enum MomentKind { DriverDelay, SoundLost, Marked }

[JsonSourceGenerationOptions(UseStringEnumConverter = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(CloseUpReport))]
[JsonSerializable(typeof(List<CloseUpSummary>))]
internal sealed partial class CloseUpReportJson : JsonSerializerContext;

/// <summary>A close-up's line in the list: enough to draw it without reading the whole report.</summary>
public sealed record CloseUpSummary(long StartMs, long EndMs, string? Game, long GameApp, CloseUpOutcome Outcome, int Slow, double ExtraMs, double[] Extra, int Moments, int Sounds, int Marks, string? Top);

/// <summary>Close-ups on disk: one file each under the history's folder ("closeups\1796136904000.json").</summary>
public static class CloseUpStore
{
    public static string Folder => Path.Combine(RigsightPaths.DataDir, "closeups");

    public static string Save(CloseUpReport report, string? folder = null)
    {
        folder ??= Folder;
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, $"{report.StartMs}.json");
        SafeFile.WriteText(path, JsonSerializer.Serialize(report, CloseUpReportJson.Default.CloseUpReport), backup: false);
        return path;
    }

    public static CloseUpReport? Read(long startMs, string? folder = null)
    {
        string path = Path.Combine(folder ?? Folder, $"{startMs}.json");
        try { return File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), CloseUpReportJson.Default.CloseUpReport) : null; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write("closeups", $"Couldn't read close-up {startMs}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Every close-up kept, newest first.</summary>
    public static List<CloseUpReport> All(string? folder = null)
    {
        folder ??= Folder;
        var list = new List<CloseUpReport>();
        if (!Directory.Exists(folder)) return list;
        foreach (var file in Directory.GetFiles(folder, "*.json"))
            if (long.TryParse(Path.GetFileNameWithoutExtension(file), out long ts) && Read(ts, folder) is { } r) list.Add(r);
        list.Sort((a, b) => b.StartMs.CompareTo(a.StartMs));
        return list;
    }

    /// <summary>Removes one (the Remove button). Done by the app with the person's own rights.</summary>
    public static bool Remove(long startMs, string? folder = null)
    {
        string path = Path.Combine(folder ?? Folder, $"{startMs}.json");
        try
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("closeups", $"Couldn't remove close-up {startMs}: {ex.Message}");
            return false;
        }
    }

    /// <summary>Clear history: every close-up goes with it.</summary>
    public static int RemoveAll() => RigsightPaths.DeleteFiles(Folder, "*.json", "closeups");
}

/// <summary>What the close-ups kept saw inside one of Windows' shared drivers (issue #20, Latency's "Seen inside it").</summary>
public sealed record SeenInside(int CloseUps, long FirstMs, long LastMs, int Delays, IReadOnlyList<InsideDriver> Inside)
{
    /// <summary>Over every close-up kept: the delays of <paramref name="file"/> and the drivers seen inside them, most first. Null when none had it.</summary>
    public static SeenInside? Of(string file, IEnumerable<CloseUpReport> reports)
    {
        int n = 0, delays = 0;
        long first = long.MaxValue, last = 0;
        var inside = new Dictionary<string, (string? Maker, int Delays)>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in reports)
        {
            var d = r.Drivers.FirstOrDefault(x => string.Equals(x.File, file, StringComparison.OrdinalIgnoreCase));
            if (d is null) continue;
            n++;
            delays += d.Delays;
            first = Math.Min(first, r.StartMs);
            last = Math.Max(last, r.StartMs);
            foreach (var i in d.Inside)
                inside[i.File] = (i.Maker ?? inside.GetValueOrDefault(i.File).Maker, inside.GetValueOrDefault(i.File).Delays + i.Delays);
        }
        return n == 0 ? null : new SeenInside(n, first, last, delays,
            [.. inside.OrderByDescending(kv => kv.Value.Delays).Select(kv => new InsideDriver(kv.Key, null, kv.Value.Maker, kv.Value.Delays))]);
    }
}
