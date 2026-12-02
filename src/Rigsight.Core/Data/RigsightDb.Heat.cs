using Rigsight.Core.Reports;

namespace Rigsight.Core.Data;

// What the Temperatures page's history reads beside its points: the minutes its long ranges' points are made of, and where the record has gaps.
public sealed partial class RigsightDb
{
    /// <summary>The temperatures of [from, to), minute by minute, one at a time (a year is half a million).</summary>
    public IEnumerable<HeatMinute> ReadHeatMinutes(long from, long to)
    {
        _hasGpuMem ??= HasColumn("system_minute", "gpu_mem_max");
        string memHigh = _hasGpuMem.Value ? "gpu_mem_max" : "NULL";
        using var cmd = Cmd($"""
            SELECT ts, fg_app, active_sec, cpu_temp, {(HasTempLows ? "cpu_temp_min" : "NULL")}, cpu_temp_max, gpu_temp, {(HasTempLows ? "gpu_temp_min" : "NULL")}, gpu_temp_max,
                   {(HasHotAvgs ? "gpu_hot_avg, gpu_mem_avg" : "NULL, NULL")}, {(HasHotLows ? "gpu_hot_min, gpu_mem_min" : "NULL, NULL")}, gpu_hot_max, {memHigh}
            FROM system_minute WHERE ts >= $from AND ts < $to ORDER BY ts
            """, ("$from", from), ("$to", to));
        using var r = cmd.ExecuteReader();
        while (r.Read())
            yield return new HeatMinute(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetInt64(1), r.GetInt32(2), D(r, 3), D(r, 4), D(r, 5), D(r, 6), D(r, 7), D(r, 8),
                D(r, 9), D(r, 11), D(r, 13), D(r, 10), D(r, 12), D(r, 14));
    }

    /// <summary>
    /// The stretches of [from, to) with nothing recorded for at least a minute: each from the end of the last minute before
    /// it to the start of the first one after (Unix seconds), also where those are outside. Not one still going on.
    /// </summary>
    public List<(long From, long To)> GetRecordGaps(long from, long to)
    {
        using var cmd = Cmd("""
            SELECT prev + 60, ts FROM (
                SELECT ts, LAG(ts) OVER (ORDER BY ts) AS prev FROM system_minute
                WHERE ts >= coalesce((SELECT max(ts) FROM system_minute WHERE ts < $from), $from)
                  AND ts <= coalesce((SELECT min(ts) FROM system_minute WHERE ts >= $to), $to))
            WHERE ts - prev >= 120 ORDER BY ts
            """, ("$from", from), ("$to", to));
        using var r = cmd.ExecuteReader();
        var gaps = new List<(long, long)>();
        while (r.Read()) gaps.Add((r.GetInt64(0), r.GetInt64(1)));
        return gaps;
    }
}
