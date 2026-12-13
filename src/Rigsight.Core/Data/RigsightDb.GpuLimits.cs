using Rigsight.Core.Parts;

namespace Rigsight.Core.Data;

// What limited an NVIDIA card's speed (issue #20, 9a): each minute a game was in front, how many of its seconds NVIDIA
// said its power limit, its temperature limit, a hardware slowdown or a power brake, and how many nothing did. A table of its own.
public sealed partial class RigsightDb
{
    private void EnsureGpuLimitSchema()
    {
        Exec("""
            CREATE TABLE IF NOT EXISTS gpu_limit_minute(ts INTEGER PRIMARY KEY, power INTEGER NOT NULL, heat INTEGER NOT NULL, hw INTEGER NOT NULL, none INTEGER NOT NULL);
            """);
        // 2026-12-13: a power brake was counted in power before, and can't be told apart in those minutes.
        if (!HasColumn("gpu_limit_minute", "brake")) Exec("ALTER TABLE gpu_limit_minute ADD COLUMN brake INTEGER NOT NULL DEFAULT 0");
    }

    public void AddGpuLimitMinute(long ts, int power, int heat, int hardware, int brake, int none)
    {
        using var cmd = Cmd("""
            INSERT INTO gpu_limit_minute(ts, power, heat, hw, brake, none) VALUES($ts, $p, $h, $w, $b, $n)
            ON CONFLICT(ts) DO UPDATE SET power = power + excluded.power, heat = heat + excluded.heat, hw = hw + excluded.hw,
                brake = brake + excluded.brake, none = none + excluded.none
            """, ("$ts", ts), ("$p", power), ("$h", heat), ("$w", hardware), ("$b", brake), ("$n", none));
        cmd.ExecuteNonQuery();
    }

    /// <summary>The time of each limit from <paramref name="from"/> to <paramref name="to"/> (Unix seconds), with the apps in front then; empty where nothing was read.</summary>
    public GpuLimitReport GetGpuLimits(long from, long to)
    {
        if (!HasTable("gpu_limit_minute")) return GpuLimitReport.Empty;
        // The app may read a history its agent hasn't brought up to date yet.
        string brake = HasColumn("gpu_limit_minute", "brake") ? "g.brake" : "0";
        (GpuLimits.Limit Limit, string Column)[] kinds =
            [(GpuLimits.Limit.Power, "g.power"), (GpuLimits.Limit.Heat, "g.heat"), (GpuLimits.Limit.Hardware, "g.hw"), (GpuLimits.Limit.Brake, brake), (GpuLimits.Limit.None, "g.none")];

        // A minute holds 60 readings at most: more than that is two limits in the same second.
        string columns = string.Join(", ", kinds.Select(k => $"""
            coalesce(sum({k.Column}), 0), sum(CASE WHEN {k.Column} >= 30 THEN s.gpu_power * {k.Column} END) / sum(CASE WHEN {k.Column} >= 30 AND s.gpu_power IS NOT NULL THEN {k.Column} END),
            max(CASE WHEN {k.Column} >= 30 THEN s.gpu_power END), max(CASE WHEN {k.Column} > 0 THEN s.gpu_temp_max END), max(CASE WHEN {k.Column} > 0 THEN s.gpu_hot_max END)
            """));
        const string minutes = "FROM gpu_limit_minute g LEFT JOIN system_minute s ON s.ts = g.ts WHERE g.ts >= $f AND g.ts < $t";
        var apps = kinds.ToDictionary(k => k.Limit, _ => new List<GpuLimitApp>());
        using (var cmd = Cmd($"SELECT s.fg_app, {string.Join(", ", kinds.Select(k => $"sum({k.Column})"))} {minutes} AND s.fg_app IS NOT NULL GROUP BY s.fg_app", ("$f", from), ("$t", to)))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                for (int i = 0; i < kinds.Length; i++)
                    if (r.GetInt64(i + 1) is > 0 and var sec) apps[kinds[i].Limit].Add(new GpuLimitApp(r.GetInt64(0), sec));

        using var all = Cmd($"SELECT coalesce(sum(min(60, g.power + g.heat + g.hw + {brake} + g.none)), 0), {columns} {minutes}", ("$f", from), ("$t", to));
        using var a = all.ExecuteReader();
        if (!a.Read() || a.GetInt64(0) == 0) return GpuLimitReport.Empty;
        double? Real(int i) => a.IsDBNull(i) ? null : a.GetDouble(i);
        return new GpuLimitReport(a.GetInt64(0), [.. kinds.Select((k, i) => new GpuLimitTime(k.Limit, a.GetInt64(1 + 5 * i),
            [.. apps[k.Limit].OrderByDescending(x => x.Seconds)], Real(2 + 5 * i), Real(3 + 5 * i), Real(4 + 5 * i), Real(5 + 5 * i)))]);
    }
}
