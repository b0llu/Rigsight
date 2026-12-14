using Rigsight.Core.Data;
using Rigsight.Core.Stability;

namespace Rigsight.Core.Slow;

/// <summary>A minute of the opened page's chart; null where it wasn't recorded.</summary>
/// <param name="DriveUs">What the page's drive took to answer on average (nothing from before this was recorded, or while it wasn't used).</param>
public sealed record SlowMinute(long Ts, long? Front, double? DriveUs, double? Cpu, double? RamGb, double? CommitPct, double? DiskRate, IReadOnlyList<AppMinute> Apps);

/// <summary>What the list of other activity goes by.</summary>
public enum SlowBy { Cpu, Memory, Drives }

/// <summary>An app in the list: its share of the CPU (%), the most memory it held (MB), or what it read and wrote (bytes).</summary>
public sealed record SlowTop(long App, double Value);

/// <summary>
/// What an opened slow moment shows, or a time looked up (<see cref="Moment"/> null when none was found there): the stretch
/// itself, the minutes around it, and the apps busiest in it.
/// </summary>
/// <param name="From">The stretch's first minute (Unix seconds).</param>
/// <param name="To">Its last minute.</param>
public sealed record SlowCase(SlowMoment? Moment, long From, long To, List<SlowMinute> Minutes)
{
    /// <summary>The time asked about, where it was looked up.</summary>
    public long? Asked { get; init; }

    /// <summary>RigSight was checking for freezes by then.</summary>
    public bool Checked { get; init; }

    public SlowDrive? Drive { get; init; }
    /// <summary>The drive's answer over the stretch, weighed by how many reads and writes each minute had, and its usual (µs).</summary>
    public double? DriveUs { get; init; }
    public int? DriveUsualUs { get; init; }
    public double? Cpu { get; init; }
    public double? RamGb { get; init; }
    public double? RamTotalGb { get; init; }
    public double? CommitPct { get; init; }
    /// <summary>Every drive's reads and writes together, bytes a second.</summary>
    public double? DiskRate { get; init; }

    public SlowBy By { get; init; }
    public List<SlowTop> Top { get; init; } = [];

    /// <summary>The same app's slow moments in the 30 days up to this one, this one among them, and how many had the same thing short.</summary>
    public int Times { get; init; } = 1;
    public int SameTimes { get; init; } = 1;
    /// <summary>The app busiest in every one of those with the same thing short, where it was the same one each time.</summary>
    public long? AlwaysTop { get; init; }

    /// <summary>Windows went to another version that day: a lot of what a drive does then is that.</summary>
    public SystemChange? Windows { get; init; }

    public bool HasMinutes => Minutes.Any(m => m.Cpu is not null || m.RamGb is not null || m.DiskRate is not null);
}

public static class SlowCases
{
    /// <summary>Minutes shown on either side of the stretch, and of a time looked up the minutes counted as it.</summary>
    public const int Around = 14, LookUp = 2;

    /// <summary>Other activity is listed for this many apps.</summary>
    public const int TopMost = 3;

    private const int RepeatDays = 30;

    /// <summary>A slow moment opened.</summary>
    /// <param name="all">Every slow moment found (see <see cref="SlowMoments.Read"/>), for whether it has happened before.</param>
    public static SlowCase Open(RigsightDb db, SlowMoment m, IReadOnlyList<SlowMoment> all)
    {
        var by = m.Short.HasFlag(SlowShort.Drive) ? SlowBy.Drives : m.Short.HasFlag(SlowShort.Memory) ? SlowBy.Memory : SlowBy.Cpu;
        var same = all.Where(x => x.App == m.App && x.From <= m.From && x.From > m.From - RepeatDays * 86400L).ToList();
        var alike = m.Short == SlowShort.None ? [] : same.Where(x => (x.Short & m.Short) != 0).ToList();
        long? always = null;
        if (alike.Count >= SlowRules.TryAfter)
        {
            var tops = alike.Select(x => TopOf(db.GetAppMinutes(x.From, x.To + 60), by).FirstOrDefault()?.App).Distinct().ToList();
            if (tops is [long one]) always = one;
        }
        return Build(db, m.From, m.To, m.Drive, by, m.Froze || m.Drive is not null) with
        {
            Moment = m, Checked = true, Times = Math.Max(1, same.Count), SameTimes = alike.Count, AlwaysTop = always,
        };
    }

    /// <summary>A time looked up: the slow moment there, if one was found, and what the PC was doing either way.</summary>
    public static SlowCase At(RigsightDb db, long time, IReadOnlyList<SlowMoment> all)
    {
        long from = time / 60 * 60 - LookUp * 60, to = time / 60 * 60 + LookUp * 60;
        var found = all.Where(m => m.From <= to && m.To >= from).OrderBy(m => Math.Abs(TimeUtil.ToUnix(m.Time) - time)).FirstOrDefault();
        // The list goes by whatever was nearest to full; the CPU when nothing was.
        var minutes = db.GetMinutes(from, to + 60);
        double? ram = db.GetRamTotalGbAt(time);
        var by = minutes.Any(m => SlowRules.MemoryShort(m, ram)) ? SlowBy.Memory
            : minutes.Count > 0 && minutes.Average(m => m.DiskRate ?? 0) >= 150e6 ? SlowBy.Drives : SlowBy.Cpu;
        return Build(db, from, to, found?.Drive, by, true) with { Moment = found, Asked = time, Checked = db.SlowSince is long since && since <= from };
    }

    private static SlowCase Build(RigsightDb db, long from, long to, int? drive, SlowBy by, bool drives)
    {
        long first = from - Around * 60, last = to + Around * 60 + 60;
        var minutes = db.GetMinutes(first, last).ToDictionary(m => m.Ts);
        var apps = db.GetAppMinutes(first, last).GroupBy(a => a.Ts).ToDictionary(g => g.Key, g => (IReadOnlyList<AppMinute>)[.. g]);
        var answers = db.GetDriveAnswers(first, last);
        var seen = db.GetSlowDrives();
        // No drive was slow: the one Windows is on, else the one used the most.
        int? which = drive ?? seen.Values.FirstOrDefault(d => d.Letters.Contains(SystemLetter))?.Id ?? answers.GroupBy(a => a.Drive).MaxBy(g => g.Sum(a => (long)a.Count))?.Key;
        var own = answers.Where(a => a.Drive == which).ToDictionary(a => a.Ts);

        var list = new List<SlowMinute>();
        for (long ts = first; ts < last; ts += 60)
        {
            minutes.TryGetValue(ts, out var m);
            list.Add(new SlowMinute(ts, m?.FgApp, own.TryGetValue(ts, out var a) ? a.AvgUs : null, m?.CpuLoad, m?.RamUsed, m?.CommitPct, m?.DiskRate, apps.GetValueOrDefault(ts) ?? []));
        }
        var within = list.Where(m => m.Ts >= from && m.Ts <= to).ToList();
        var asked = own.Values.Where(a => a.Ts >= from && a.Ts <= to).ToList();
        long n = asked.Sum(a => (long)a.Count);
        var day = TimeUtil.FromUnix(from).Date;
        return new SlowCase(null, from, to, list)
        {
            Drive = which is int id ? seen.GetValueOrDefault(id) : null,
            DriveUs = n > 0 ? asked.Sum(a => (double)a.Count * a.AvgUs) / n : null,
            DriveUsualUs = which is int w ? db.GetDriveUsual(w, TimeUtil.ToUnix(day)) : null,
            Cpu = Average(within, m => m.Cpu),
            RamGb = within.Max(m => m.RamGb),
            RamTotalGb = db.GetRamTotalGbAt(from),
            CommitPct = within.Max(m => m.CommitPct),
            DiskRate = Average(within, m => m.DiskRate),
            By = by,
            Top = TopOf(within.SelectMany(m => m.Apps), by),
            Windows = drives && by == SlowBy.Drives
                ? db.GetChanges(TimeUtil.ToUnix(day), TimeUtil.ToUnix(day.AddDays(1))).Where(c => c.Kind == ChangeKind.Windows && c.Now is not null).MaxBy(c => c.Time) : null,
        };
    }

    /// <summary>The apps busiest over some minutes, most first; one that did next to nothing isn't listed.</summary>
    public static List<SlowTop> TopOf(IEnumerable<AppMinute> minutes, SlowBy by)
    {
        var list = minutes as IReadOnlyCollection<AppMinute> ?? minutes.ToList();
        int count = Math.Max(1, list.Select(a => a.Ts).Distinct().Count());
        double least = by switch { SlowBy.Cpu => 0.5, SlowBy.Memory => 50, _ => 10e6 };
        return [.. list.GroupBy(a => a.App)
            .Select(g => new SlowTop(g.Key, by switch { SlowBy.Cpu => g.Sum(a => a.Cpu) / count, SlowBy.Memory => g.Max(a => a.MemMb), _ => g.Sum(a => a.Disk) * 60 }))
            .Where(t => t.Value >= least).OrderByDescending(t => t.Value).Take(TopMost)];
    }

    private static char SystemLetter => Environment.SystemDirectory is { Length: > 0 } dir ? char.ToUpperInvariant(dir[0]) : 'C';

    private static double? Average(List<SlowMinute> minutes, Func<SlowMinute, double?> value)
    {
        var known = minutes.Select(value).OfType<double>().ToList();
        return known.Count == 0 ? null : known.Average();
    }
}
