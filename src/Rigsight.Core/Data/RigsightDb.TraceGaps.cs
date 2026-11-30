namespace Rigsight.Core.Data;

/// <summary>
/// A stretch in which what each app reads and writes ("disk") or uses of the internet ("net") wasn't recorded though the
/// PC was on: Windows had stopped passing it on (or ended the trace). Unix seconds, the end left out. A gap still going on
/// is written again each minute, so one the PC is switched off in isn't lost.
/// </summary>
public sealed record TraceGap(long Start, long End)
{
    public const string Disk = "disk", Net = "net";

    public long Seconds => Math.Max(0, End - Start);
}

// When the per-app records stopped (2026-11-29, the user check's E36: a disk trace that stalled mid-day left totals that
// looked complete). A row a gap, in a table of its own; the pages take it from any total that covers it.
public sealed partial class RigsightDb
{
    private void EnsureTraceGapSchema() => Exec("""
        CREATE TABLE IF NOT EXISTS trace_gap(kind TEXT NOT NULL, start INTEGER NOT NULL, end INTEGER NOT NULL, PRIMARY KEY(kind, start)) WITHOUT ROWID
        """);

    // The app reads a database an older agent made (no table yet): no gap known then.
    private bool? _hasTraceGaps;
    private bool HasTraceGaps => _hasTraceGaps ??= HasTable("trace_gap");

    /// <summary>A gap as far as it has got: written again with a later end while it goes on.</summary>
    public void WriteTraceGap(string kind, TraceGap gap)
    {
        if (gap.End <= gap.Start) return;
        using var cmd = Cmd("""
            INSERT INTO trace_gap(kind, start, end) VALUES($k, $s, $e)
            ON CONFLICT(kind, start) DO UPDATE SET end = max(end, excluded.end)
            """, ("$k", kind), ("$s", gap.Start), ("$e", gap.End));
        cmd.ExecuteNonQuery();
        _hasTraceGaps = true;
    }

    /// <summary>
    /// No gap reaches past the time it is now: the clock was set back, and what comes is recorded (again). Without it the gap
    /// would be said over time that has its figures, once the clock was past it.
    /// </summary>
    public void CutTraceGaps(long now)
    {
        if (!HasTraceGaps) return;
        using var cmd = Cmd("DELETE FROM trace_gap WHERE start >= $n; UPDATE trace_gap SET end = $n WHERE end > $n", ("$n", now));
        cmd.ExecuteNonQuery();
    }

    /// <summary>The gaps that touch [from, to), whole (not cut to it), oldest first.</summary>
    public List<TraceGap> GetTraceGaps(string kind, long from, long to)
    {
        var list = new List<TraceGap>();
        if (!HasTraceGaps) return list;
        using var cmd = Cmd("SELECT start, end FROM trace_gap WHERE kind = $k AND start < $t AND end > $f ORDER BY start", ("$k", kind), ("$f", from), ("$t", to));
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new(r.GetInt64(0), r.GetInt64(1)));
        return list;
    }

    private void PruneTraceGaps(long before)
    {
        if (!HasTraceGaps) return;
        using var cmd = Cmd("DELETE FROM trace_gap WHERE kind IN ('disk', 'net') AND start < $t AND end < $t", ("$t", before));
        cmd.ExecuteNonQuery();
    }
}
