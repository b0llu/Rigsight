namespace Rigsight.Core.Data;

// The whole PC's memory in use over days, for the Memory page (1.24): read from the minutes, nothing new is kept.
public sealed partial class RigsightDb
{
    /// <summary>
    /// The minutes with the memory in use on record in [from, to), added up by the half hour (Ts: its start; a time zone
    /// may be half an hour off): how many, their sum and the highest of them (GB).
    /// </summary>
    public List<(long Ts, int Minutes, double SumGB, double HighGB)> GetMemoryHalfHours(long from, long to)
    {
        using var cmd = Cmd("""
            SELECT ts / 1800 * 1800, count(ram_used), total(ram_used), max(ram_used) FROM system_minute
            WHERE ts >= $from AND ts < $to AND ram_used IS NOT NULL GROUP BY ts / 1800 ORDER BY 1
            """, ("$from", from), ("$to", to));
        using var r = cmd.ExecuteReader();
        var list = new List<(long, int, double, double)>();
        while (r.Read()) list.Add((r.GetInt64(0), r.GetInt32(1), r.GetDouble(2), r.GetDouble(3)));
        return list;
    }

    /// <summary>Each app's highest memory (MB) in each hour of [from, to) it has one on record, a row at a time: two years are a million of them.</summary>
    public IEnumerable<(long Ts, long App, double Mb)> GetAppMemoryHighs(long from, long to)
    {
        using var cmd = Cmd("SELECT ts, app_id, mem_max FROM app_hour WHERE ts >= $from AND ts < $to AND mem_max IS NOT NULL",
            ("$from", from), ("$to", to));
        using var r = cmd.ExecuteReader();
        while (r.Read()) yield return (r.GetInt64(0), r.GetInt64(1), r.GetDouble(2));
    }
}
