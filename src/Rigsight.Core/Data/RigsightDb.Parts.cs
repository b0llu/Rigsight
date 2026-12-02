namespace Rigsight.Core.Data;

/// <summary>
/// One metric of a part over some minutes: the sum and count of its readings (the average) and its highest (for a
/// temperature, the minutes' own highest readings; for load, power and clock, the highest minute).
/// </summary>
public readonly record struct PartSum(double Sum, int N, double? Max, double? Min = null)
{
    public double? Average => N > 0 ? Sum / N : null;
    public static PartSum operator +(PartSum a, PartSum b) =>
        new(a.Sum + b.Sum, a.N + b.N, a.Max is double x ? b.Max is double y ? Math.Max(x, y) : x : b.Max, a.Min is double u ? b.Min is double v ? Math.Min(u, v) : u : b.Min);
}

/// <summary>
/// A stretch of a part's chart (an hour or a local day), the minutes with a game in front or the others: how many there
/// were and each metric's sums.
/// </summary>
public sealed record PartBucket(long Start, bool Game, int Minutes, PartSum Temp, PartSum Load, PartSum Power, PartSum Clock,
    PartSum Hot = default, PartSum Junction = default, PartSum Fan = default);

/// <summary>An app in front over a period: its minutes and the part's average load, temperature and power in them.</summary>
public sealed record PartAppRow(long App, int Minutes, double? Load, double? Temp, double? Power, bool IsGame);

/// <summary>A game's minutes in front over some time, with each of the part's metrics' sums in them.</summary>
public sealed record PartAppSums(long App, int Minutes, PartSum Temp, PartSum Load, PartSum Power, PartSum Clock,
    PartSum Hot = default, PartSum Junction = default, PartSum Fan = default);

/// <summary>A day's average hot spot and memory temperature, with a game in front and the GPU at heavy load, or with both chips nearly idle.</summary>
public sealed record PartHotDay(long Day, double? GameHot, double? GameJunction, double? RestHot, double? RestJunction);

// The GPU and CPU pages (1.23.0): each hour or day of one part from system_minute, with a game in front kept apart from
// everything else, in two grouped queries so a year reads in one pass over its minutes.
public sealed partial class RigsightDb
{
    private static string PartColumn(bool gpu, string name) => (gpu ? "s.gpu_" : "s.cpu_") + name;

    // The stretch a minute belongs to: its local hour (as the Power chart's, India's +5:30 included) or its local day.
    private static string PartStretch(bool hourly) => hourly ? "((s.ts + $off) / 3600) * 3600 - $off" : DayOf("s.ts");

    // What only a GPU has (1.24): its hot spot, its memory and its fan. The fan is the GPU's first one, from fan_minute,
    // which the Fans page already keeps; a minute with no reading (or a GPU without one) counts in none of them.
    private string GpuMore(bool gpu, IReadOnlyList<long> fans)
    {
        if (!gpu) return "0, 0, NULL, NULL, 0, 0, NULL, NULL, 0, 0, NULL, NULL";
        string Low(string column) => HasHotLows ? $"min(s.{column})" : "NULL";
        string hot = HasHotAvgs ? $"total(s.gpu_hot_avg), count(s.gpu_hot_avg), max(s.gpu_hot_max), {Low("gpu_hot_min")}" : "0, 0, NULL, NULL";
        string mem = HasHotAvgs ? $"total(s.gpu_mem_avg), count(s.gpu_mem_avg), max(s.gpu_mem_max), {Low("gpu_mem_min")}" : "0, 0, NULL, NULL";
        string One(string column) => fans.Count == 1 ? $"f0.{column}" : $"coalesce({string.Join(", ", fans.Select((_, i) => $"f{i}.{column}"))})";
        string fan = fans.Count > 0 ? $"total({One("rpm_avg")}), count({One("rpm_avg")}), max({One("rpm_max")}), NULL" : "0, 0, NULL, NULL";
        return $"{hot}, {mem}, {fan}";
    }

    private static string FanJoin(bool gpu, IReadOnlyList<long> fans) =>
        gpu ? string.Concat(fans.Select((id, i) => $" LEFT JOIN fan_minute f{i} ON f{i}.ts = s.ts AND f{i}.fan = {id}")) : "";

    /// <summary>
    /// The GPU's own fan in the recorded fans: the first of each GPU on record, none of another GPU in the PC now
    /// (<paramref name="others"/>, their sensors' id prefixes), and never integrated graphics' reading, which isn't a fan of
    /// its own (see <see cref="Reports.FanList.OnIntegrated"/>). Two makers' are both kept after one took the other's place.
    /// </summary>
    public List<long> GetGpuFans(IReadOnlyCollection<string> others)
    {
        if (!HasFans) return [];
        using var cmd = Cmd("SELECT id, sensor, hardware FROM fans WHERE sensor LIKE '/gpu%' ORDER BY id");
        using var r = cmd.ExecuteReader();
        var first = new Dictionary<string, (long Id, string Sensor)>();
        while (r.Read())
        {
            string sensor = r.GetString(1);
            if (others.Any(o => sensor.StartsWith(o, StringComparison.Ordinal))) continue;
            // With the agent off, or the graphics switched off since, others doesn't have it.
            if (Reports.FanList.OnIntegrated(Reports.FanList.GpuTypeOf(sensor), r.GetString(2))) continue;
            int fan = sensor.IndexOf("/fan/", StringComparison.Ordinal);
            string prefix = fan < 0 ? sensor : sensor[..fan];
            if (!first.TryGetValue(prefix, out var known) || string.CompareOrdinal(sensor, known.Sensor) < 0) first[prefix] = (r.GetInt64(0), sensor);
        }
        return [.. first.Values.Select(f => f.Id)];
    }

    /// <summary>Each day's hot spot and memory averages under a game's heavy load and at rest, for the GPU's usual (see <see cref="Parts.PartReport"/>).</summary>
    public List<PartHotDay> GetPartHotDays(long from, long to, IReadOnlyCollection<long> games)
    {
        if (!HasHotAvgs) return [];
        string game = $"{IsGame(games)} AND s.{Reports.LoadBands.GpuHeavySql}", rest = IdleOn("s");
        using var cmd = Cmd($"""
            SELECT {DayOf("s.ts")} AS b, avg(CASE WHEN {game} THEN s.gpu_hot_avg END), avg(CASE WHEN {game} THEN s.gpu_mem_avg END),
                   avg(CASE WHEN {rest} THEN s.gpu_hot_avg END), avg(CASE WHEN {rest} THEN s.gpu_mem_avg END)
            FROM system_minute s WHERE s.ts >= $from AND s.ts < $to GROUP BY b
            """, ("$from", from), ("$to", to));
        using var r = cmd.ExecuteReader();
        var list = new List<PartHotDay>();
        while (r.Read()) list.Add(new PartHotDay(r.GetInt64(0), D(r, 1), D(r, 2), D(r, 3), D(r, 4)));
        return list;
    }

    private static long LocalOffset(long from) => (long)TimeZoneInfo.Local.GetUtcOffset(TimeUtil.FromUnix(from)).TotalSeconds;

    /// <summary>
    /// The part's figures over [from, to) by local hour (<paramref name="hourly"/>) or local day, each stretch split into
    /// the minutes with a game in front and the rest. Stretches with no minute are left out.
    /// </summary>
    public List<PartBucket> GetPartBuckets(long from, long to, bool gpu, bool hourly, IReadOnlyCollection<long> games, IReadOnlyList<long>? fans = null)
    {
        string C(string n) => PartColumn(gpu, n);
        string clock = HasClocks ? $"total({C("clock")}), count({C("clock")}), max({C("clock")}), NULL" : "0, 0, NULL, NULL";
        using var cmd = Cmd($"""
            SELECT {PartStretch(hourly)} AS b, {IsGame(games)} AS g, count(*),
                   total({C("temp")}), count({C("temp")}), max(coalesce({C("temp_max")}, {C("temp")})), {(HasTempLows ? $"min({C("temp_min")})" : "NULL")},
                   total({C("load")}), count({C("load")}), max({C("load")}), NULL,
                   total({C("power")}), count({C("power")}), max({C("power")}), NULL,
                   {clock}, {GpuMore(gpu, fans ?? [])}
            FROM system_minute s{FanJoin(gpu, fans ?? [])} WHERE s.ts >= $from AND s.ts < $to GROUP BY b, g ORDER BY b
            """, ("$from", from), ("$to", to), ("$off", LocalOffset(from)));
        using var r = cmd.ExecuteReader();
        var list = new List<PartBucket>();
        PartSum Sum(int i) => new(r.GetDouble(i), r.GetInt32(i + 1), D(r, i + 2), D(r, i + 3));
        while (r.Read())
            list.Add(new PartBucket(r.GetInt64(0), !r.IsDBNull(1) && r.GetInt64(1) == 1, r.GetInt32(2), Sum(3), Sum(7), Sum(11), Sum(15), Sum(19), Sum(23), Sum(27)));
        return list;
    }

    /// <summary>Each game's minutes in front in each stretch (local hour or day) of [from, to).</summary>
    public List<(long Start, long App, int Minutes)> GetPartGameMinutes(long from, long to, bool hourly, IReadOnlyCollection<long> games)
    {
        if (games.Count == 0) return [];
        using var cmd = Cmd($"""
            SELECT {PartStretch(hourly)} AS b, s.fg_app, count(*) FROM system_minute s
            WHERE s.ts >= $from AND s.ts < $to AND {IsGame(games)} GROUP BY b, s.fg_app
            """, ("$from", from), ("$to", to), ("$off", LocalOffset(from)));
        using var r = cmd.ExecuteReader();
        var list = new List<(long, long, int)>();
        while (r.Read()) list.Add((r.GetInt64(0), r.GetInt64(1), r.GetInt32(2)));
        return list;
    }

    /// <summary>
    /// Each game's minutes in front over [from, to) with the part's sums in them (the GPU and CPU pages' marks, 1.23.0: a
    /// driver update's or a new part's days before and since).
    /// </summary>
    public List<PartAppSums> GetPartGameSums(long from, long to, bool gpu, IReadOnlyCollection<long> games, IReadOnlyList<long>? fans = null)
    {
        if (games.Count == 0 || to <= from) return [];
        string C(string n) => PartColumn(gpu, n);
        string clock = HasClocks ? $"total({C("clock")}), count({C("clock")}), max({C("clock")}), NULL" : "0, 0, NULL, NULL";
        using var cmd = Cmd($"""
            SELECT s.fg_app, count(*),
                   total({C("temp")}), count({C("temp")}), max(coalesce({C("temp_max")}, {C("temp")})), {(HasTempLows ? $"min({C("temp_min")})" : "NULL")},
                   total({C("load")}), count({C("load")}), max({C("load")}), NULL,
                   total({C("power")}), count({C("power")}), max({C("power")}), NULL,
                   {clock}, {GpuMore(gpu, fans ?? [])}
            FROM system_minute s{FanJoin(gpu, fans ?? [])} WHERE s.ts >= $from AND s.ts < $to AND {IsGame(games)} GROUP BY s.fg_app
            """, ("$from", from), ("$to", to));
        using var r = cmd.ExecuteReader();
        var list = new List<PartAppSums>();
        PartSum Sum(int i) => new(r.GetDouble(i), r.GetInt32(i + 1), D(r, i + 2), D(r, i + 3));
        while (r.Read()) list.Add(new PartAppSums(r.GetInt64(0), r.GetInt32(1), Sum(2), Sum(6), Sum(10), Sum(14), Sum(18), Sum(22), Sum(26)));
        return list;
    }

    /// <summary>Each app in front over [from, to) with the part's average load, temperature and power in its minutes there.</summary>
    public List<PartAppRow> GetPartApps(long from, long to, bool gpu, IReadOnlyCollection<long> games)
    {
        string C(string n) => PartColumn(gpu, n);
        using var cmd = Cmd($"""
            SELECT s.fg_app, count(*), avg({C("load")}), avg({C("temp")}), avg({C("power")}), max({IsGame(games)})
            FROM system_minute s WHERE s.ts >= $from AND s.ts < $to AND s.fg_app IS NOT NULL GROUP BY s.fg_app
            """, ("$from", from), ("$to", to));
        using var r = cmd.ExecuteReader();
        var list = new List<PartAppRow>();
        while (r.Read())
            list.Add(new PartAppRow(r.GetInt64(0), r.GetInt32(1), D(r, 2), D(r, 3), D(r, 4), !r.IsDBNull(5) && r.GetInt64(5) == 1));
        return list;
    }
}
