using Rigsight.Core.Data;

namespace Rigsight.Core.Slow;

/// <summary>The app in front stopped answering Windows at <see cref="AtMs"/> (Unix ms) and answered again <see cref="Ms"/> later.</summary>
public sealed record AppFreeze(long AtMs, long App, int Ms)
{
    public long Minute => AtMs / 60_000 * 60;
    public long LastMinute => (AtMs + Ms) / 60_000 * 60;
}

/// <summary>One drive's reads and writes in a minute: how many, and how long each took on average (µs).</summary>
public sealed record DriveAnswer(long Ts, int Drive, int Count, int AvgUs);

/// <summary>A physical drive as a person knows it: by its letters, else its model.</summary>
public sealed record SlowDrive(int Id, string Letters, string Model)
{
    /// <summary>"C drive", "drive with C and D" (one drive with two letters), or its model where it has no letter.</summary>
    public string Name => Letters.Length switch
    {
        0 => Model,
        1 => Lang.C("in a sentence", $"{Letters} drive"),
        _ => Lang.C("in a sentence", $"drive with {Wording.JoinAnd(Letters.Select(c => c.ToString()))}"),
    };
}

/// <summary>What was short while something waited; more than one can be.</summary>
[Flags]
public enum SlowShort { None = 0, Drive = 1, Cpu = 2, Memory = 4 }

/// <summary>
/// What counts as slow (R8, approved mock-up 2026-12-14). A busy PC isn't a slow one: something has to have waited while
/// the PC was in use. The app in front freezing counts by itself; a drive slow to answer only while that app was using it;
/// a full CPU or full memory never alone, they only say what was short once something waited.
/// </summary>
public static class SlowRules
{
    /// <summary>The app in front not answering for this long is a freeze. Microsoft's own table puts 2 to 5 s as no longer responsive.</summary>
    public const int FreezeMs = 2000;

    /// <summary>A game's window often answers nobody while it loads: only past the 5 s after which Windows itself calls a window hung.</summary>
    public const int GameFreezeMs = 5000;

    /// <summary>Freezes of one app this close together are one slow moment (seconds).</summary>
    public const int JoinSec = 300;

    /// <summary>A drive's average answer over a minute: slow from 25 ms, and at least this many times its own usual.</summary>
    public const int DriveSlowUs = 25_000;
    public const double DriveTimes = 5;

    /// <summary>The least reads and writes in a minute for its average to say anything, and the least hours for a usual.</summary>
    public const int DriveLeast = 30, UsualHours = 12;

    /// <summary>The app in front was using a drive: at least this many bytes a second over the minute.</summary>
    public const double UsingDrive = 1_048_576;

    /// <summary>Nearly full: the CPU's average over a minute (%), memory in use (share of it), memory promised (% of what Windows can give).</summary>
    public const double CpuFull = 80, MemoryFull = 0.92, CommitFull = 95;

    /// <summary>The longest a slow stretch is followed on either side of a freeze (minutes).</summary>
    public const int StretchMinutes = 30;

    /// <summary>The same thing this many times in 30 days: there's something to try.</summary>
    public const int TryAfter = 3;

    public static bool DriveSlow(DriveAnswer a, int? usualUs) =>
        a.Count >= DriveLeast && a.AvgUs >= DriveSlowUs && usualUs is int u && a.AvgUs >= DriveTimes * u;

    public static bool CpuShort(SystemMinute m) => m.CpuLoad >= CpuFull;

    public static bool MemoryShort(SystemMinute m, double? ramGb) => m.CommitPct >= CommitFull || ramGb is > 0 && m.RamUsed / ramGb >= MemoryFull;
}

/// <summary>A time the PC was slow: what waited, and what was short then.</summary>
/// <param name="From">Its first minute (Unix seconds).</param>
/// <param name="To">Its last minute.</param>
/// <param name="App">The app in front: the one that froze, or the one using the slow drive.</param>
/// <param name="Freezes">When it froze; empty where only a drive was slow.</param>
/// <param name="Drive">The slow drive's number, where one was.</param>
public sealed record SlowMoment(long From, long To, long App, IReadOnlyList<AppFreeze> Freezes, SlowShort Short, int? Drive)
{
    public bool Froze => Freezes.Count > 0;
    public int FrozeMs => Freezes.Sum(f => f.Ms);
    public long LongestMs => Freezes.Count == 0 ? 0 : Freezes.Max(f => f.Ms);

    /// <summary>When it happened, to the second where it froze.</summary>
    public DateTime Time => Froze ? DateTimeOffset.FromUnixTimeMilliseconds(Freezes[0].AtMs).LocalDateTime : TimeUtil.FromUnix(From);
    public int Minutes => (int)((To - From) / 60) + 1;
}

/// <summary>The slow moments in what was recorded. Pure but for the reading: <see cref="Find"/> decides on what it's given.</summary>
public static class SlowMoments
{
    /// <summary>The slow moments from <paramref name="from"/> to <paramref name="to"/> (Unix seconds), oldest first.</summary>
    /// <param name="games">The apps that are games (by the person's own categories).</param>
    public static List<SlowMoment> Read(RigsightDb db, long from, long to, IReadOnlySet<long> games)
    {
        var freezes = db.GetFreezes(from, to);
        var slow = db.GetDriveAnswers(from, to, SlowRules.DriveSlowUs);
        if (freezes.Count == 0 && slow.Count == 0) return [];

        var usual = new Dictionary<(int, long), int?>();
        int? UsualOf(int drive, long ts)
        {
            long day = TimeUtil.ToUnix(TimeUtil.FromUnix(ts).Date);
            return usual.TryGetValue((drive, day), out var u) ? u : usual[(drive, day)] = db.GetDriveUsual(drive, day);
        }

        // Only the minutes around something that waited are read: months of history are behind a handful of them.
        var minutes = new Dictionary<long, SystemMinute>();
        var apps = new Dictionary<long, List<AppMinute>>();
        foreach (var (a, b) in Stretches(freezes.SelectMany(f => new[] { f.Minute, f.LastMinute }).Concat(slow.Select(s => s.Ts))))
        {
            foreach (var m in db.GetMinutes(a, b)) minutes[m.Ts] = m;
            foreach (var g in db.GetAppMinutes(a, b).GroupBy(x => x.Ts)) apps[g.Key] = [.. g];
        }
        var ram = new Dictionary<long, double?>();
        double? RamOf(long ts)
        {
            long day = TimeUtil.ToUnix(TimeUtil.FromUnix(ts).Date);
            return ram.TryGetValue(day, out var gb) ? gb : ram[day] = db.GetRamTotalGbAt(ts);
        }
        return Find(freezes, slow, minutes, apps, games, UsualOf, RamOf);
    }

    // The stretches to read: each minute with room on both sides, joined where they meet.
    private static IEnumerable<(long From, long To)> Stretches(IEnumerable<long> minutes)
    {
        const long room = SlowRules.StretchMinutes * 60L;
        (long From, long To)? open = null;
        foreach (long t in minutes.Distinct().Order())
        {
            if (open is { } o && t - room <= o.To) { open = (o.From, t + room + 60); continue; }
            if (open is { } done) yield return done;
            open = (t - room, t + room + 60);
        }
        if (open is { } last) yield return last;
    }

    /// <summary>The rule itself, on what was read (see <see cref="SlowRules"/>).</summary>
    public static List<SlowMoment> Find(IReadOnlyList<AppFreeze> freezes, IReadOnlyList<DriveAnswer> slowDrives, IReadOnlyDictionary<long, SystemMinute> minutes,
        IReadOnlyDictionary<long, List<AppMinute>> apps, IReadOnlySet<long> games, Func<int, long, int?> usualOf, Func<long, double?> ramOf)
    {
        // The slowest drive of each minute that had one.
        var drives = slowDrives.Where(a => SlowRules.DriveSlow(a, usualOf(a.Drive, a.Ts))).GroupBy(a => a.Ts).ToDictionary(g => g.Key, g => g.MaxBy(a => a.AvgUs)!);
        SlowShort ShortAt(long ts) => (drives.ContainsKey(ts) ? SlowShort.Drive : SlowShort.None)
            | (minutes.TryGetValue(ts, out var m)
                ? (SlowRules.CpuShort(m) ? SlowShort.Cpu : SlowShort.None) | (SlowRules.MemoryShort(m, ramOf(ts)) ? SlowShort.Memory : SlowShort.None)
                : SlowShort.None);

        var list = new List<SlowMoment>();
        var counted = freezes.Where(f => f.Ms >= (games.Contains(f.App) ? SlowRules.GameFreezeMs : SlowRules.FreezeMs));
        foreach (var byApp in counted.GroupBy(f => f.App))
        {
            var run = new List<AppFreeze>();
            foreach (var f in byApp.OrderBy(f => f.AtMs))
            {
                if (run.Count > 0 && f.AtMs - (run[^1].AtMs + run[^1].Ms) > SlowRules.JoinSec * 1000L) { list.Add(Of(run)); run = []; }
                run.Add(f);
            }
            if (run.Count > 0) list.Add(Of(run));
        }

        // A drive slow on its own: only minutes someone was there, in an app (not a game) that was using a drive too.
        var alone = drives.Keys.Where(ts => minutes.TryGetValue(ts, out var m) && m.ActiveSec >= 30 && m.FgApp is long app && !games.Contains(app)
                && apps.GetValueOrDefault(ts)?.FirstOrDefault(a => a.App == app) is { } used && used.Disk >= SlowRules.UsingDrive
                && !list.Any(s => ts >= s.From && ts <= s.To)).Order().ToList();
        for (int i = 0; i < alone.Count;)
        {
            int end = i;
            while (end + 1 < alone.Count && alone[end + 1] - alone[end] <= SlowRules.JoinSec && drives[alone[end + 1]].Drive == drives[alone[i]].Drive) end++;
            var at = alone.GetRange(i, end - i + 1);
            long app = at.GroupBy(ts => minutes[ts].FgApp!.Value).MaxBy(g => g.Count())!.Key;
            list.Add(new SlowMoment(at[0], at[^1], app, [], at.Aggregate(SlowShort.None, (s, ts) => s | ShortAt(ts)), drives[at[0]].Drive));
            i = end + 1;
        }
        return [.. list.OrderBy(s => s.Time)];

        // A run of freezes: what was short in their own minutes, and how long that went on to either side.
        SlowMoment Of(List<AppFreeze> run)
        {
            long first = run[0].Minute, last = run[^1].LastMinute;
            var within = run.SelectMany(f => Range(f.Minute, f.LastMinute)).Distinct().ToList();
            var what = within.Aggregate(SlowShort.None, (s, ts) => s | ShortAt(ts));
            int? drive = within.Where(drives.ContainsKey).Select(ts => drives[ts]).MaxBy(a => a.AvgUs)?.Drive;
            (long from, long to) = (first, last);
            if (what != SlowShort.None)
            {
                while (first - from < SlowRules.StretchMinutes * 60 && (ShortAt(from - 60) & what) != 0) from -= 60;
                while (to - last < SlowRules.StretchMinutes * 60 && (ShortAt(to + 60) & what) != 0) to += 60;
            }
            return new SlowMoment(from, to, run[0].App, [.. run], what, drive);
        }

        static IEnumerable<long> Range(long from, long to)
        {
            for (long t = from; t <= to; t += 60) yield return t;
        }
    }
}
