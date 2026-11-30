using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Settings;
using Rigsight.Core.Stability;

namespace Rigsight.Services;

/// <summary>How far back the crashes shown reach, for the Crashes page's first week and its comparison with the period before.</summary>
/// <param name="From">Crashes before this day were never read, so nothing can be said about then.</param>
/// <param name="Installed">When recording started; null before the first minute.</param>
public sealed record CrashReach(DateTime From, DateTime? Installed)
{
    /// <summary>On a recent install: where Windows' own records of app crashes and of the PC's problems started as RigSight read them.</summary>
    public DateTime? Apps { get; init; }
    public DateTime? Pc { get; init; }

    /// <summary>How long after installing the page opens on everything Windows' records hold (P02).</summary>
    public const int FreshDays = 7;

    /// <summary>RigSight reads this many days of Windows' records at its first look (see CrashScanner.FirstScanFrom).</summary>
    public const int FirstScanDays = 90;

    public bool IsFresh(DateTime now) => Installed is not { } at || now - at < TimeSpan.FromDays(FreshDays);
}

// Crashes & Changes (1.24.0): how far back the records go, the count of the period before, and the opened crash's other times.
public sealed partial class ReportService
{
    /// <summary>How far back the crash records reach (see <see cref="CrashReach"/>).</summary>
    public Task<CrashReach?> CrashReachAsync() => Run(db => (CrashReach?)CrashReachOf(db));

    private static CrashReach CrashReachOf(RigsightDb db)
    {
        DateTime? installed = db.FirstDataTime() is long d ? TimeUtil.FromUnix(d) : null;
        DateTime from = installed ?? DateTime.Now;
        if (db.FirstCrashTime() is long c && TimeUtil.FromUnix(c) < from) from = TimeUtil.FromUnix(c);
        var reach = new CrashReach(from.Date, installed);
        if (!reach.IsFresh(DateTime.Now)) return reach;
        // A recent install: Windows' logs as they are are what the first look read, 90 days back at most.
        var (apps, pc) = CrashLogReader.OldestRecords();
        return Reach(reach, (installed ?? DateTime.Now).AddDays(-CrashReach.FirstScanDays), apps, pc);
    }

    /// <summary>A recent install's reach: the day the first look started from, or where Windows' logs start if that's later.</summary>
    internal static CrashReach Reach(CrashReach reach, DateTime firstScan, DateTime? apps, DateTime? pc)
    {
        DateTime? Of(DateTime? oldest) => oldest is not { } o ? null : o < firstScan ? firstScan.Date : o.Date;
        var (a, p) = (Of(apps), Of(pc));
        var earliest = new[] { a, p, reach.From }.OfType<DateTime>().Min();
        return reach with { From = earliest, Apps = a, Pc = p };
    }

    /// <summary>How many problems there were in a stretch, muted apps left out (the Crashes page's "against 1 in the 30 days before").</summary>
    public Task<int?> CrashCountAsync(DateTime from, DateTime to)
    {
        var s = Snapshot();
        return Run(db => (int?)db.GetCrashes(TimeUtil.ToUnix(from), TimeUtil.ToUnix(to)).Count(e => !s.IsCrashMuted(e.AppExe)));
    }

    /// <summary>
    /// The other times an opened crash belongs with, oldest first and itself among them, each with its finding's line: an
    /// app's every crash and freeze, or every blue screen. Empty for the kinds whose card counts the same problem only.
    /// </summary>
    private static List<(CrashEvent Event, string Line)> OwnPast(RigsightDb db, RigsightSettings s, CrashEvent e)
    {
        bool app = e.Kind is CrashKind.AppCrash or CrashKind.AppHang && e.AppExe.Length > 0;
        if (!app && e.Kind != CrashKind.SystemCrash) return [];
        var all = db.GetCrashes(0, long.MaxValue / 2).Where(c => app
            ? c.Kind is CrashKind.AppCrash or CrashKind.AppHang && c.AppExe.Equals(e.AppExe, StringComparison.OrdinalIgnoreCase)
            : c.Kind == CrashKind.SystemCrash).OrderBy(c => c.Ts).ToList();
        // Only the ones the card can list are judged (a finding reads its crash's minutes).
        var listed = all.AsEnumerable().Reverse().Where(c => c.Id != e.Id).Take(5).ToList();
        var findings = CrashCases.Of(db, listed, s);
        return [.. all.Select(c => (c, findings.GetValueOrDefault(c.Id)?.Line ?? ""))];
    }

    /// <summary>The line under the opened crash's other times: how many there are, and since when.</summary>
    /// <param name="kinds">The kinds among them, for an app's (crashed, froze, or both); empty for the kinds counted as the same problem.</param>
    /// <param name="reach">How far back the records go (asked only for a blue screen that is the only one).</param>
    internal static string PastNote(CrashEvent e, string app, IReadOnlyList<CrashKind> kinds, IReadOnlyList<DateTime> all, Func<DateTime> reach)
    {
        bool one = all.Count == 1;
        if (kinds.Count > 0 && e.Kind == CrashKind.SystemCrash)
            return one ? Lang.T($"This is the only blue screen on record, back to {reach():d MMM yyyy}.") : Lang.T($"{all.Count} blue screens on record, the first on {all[0]:d MMM yyyy}.");
        if (one) return Lang.T("This is the only time on record.");
        if (kinds.Count == 0) return Lang.T($"{all.Count} times on record, the first on {all[0]:d MMM yyyy}.");
        bool crashed = kinds.Contains(CrashKind.AppCrash), froze = kinds.Contains(CrashKind.AppHang);
        return crashed && froze ? Lang.T($"{app} crashed or froze {all.Count} times on record, the first on {all[0]:d MMM yyyy}.")
            : froze ? Lang.T($"{app} froze {all.Count} times on record, the first on {all[0]:d MMM yyyy}.")
            : Lang.T($"{app} crashed {all.Count} times on record, the first on {all[0]:d MMM yyyy}.");
    }

    /// <summary>Windows' power log since a run that ended on its own, read once: what it says of a stretch that's over doesn't change.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<DateTime, List<PowerEvent>?> Power = new();

    /// <summary>RigSight's background agent's lines as the Changes tab's marks (see <see cref="AgentLines"/>).</summary>
    internal static List<TimelineMark> AgentMarks(RigsightDb db) =>
        [.. AgentLines.Read(db, since => Power.GetOrAdd(since, CrashLogReader.ReadPower)).Select(l => new TimelineMark(l.Time, l.Title) { Agent = l.Kind, Detail = l.Detail })];
}
