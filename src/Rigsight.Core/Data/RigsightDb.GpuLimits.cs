namespace Rigsight.Core.Data;

// What held an NVIDIA card's clocks back (issue #20, 9a): each minute a game was in front, how many of its seconds NVIDIA
// said its power limit, its temperature limit or a hardware slowdown, and how many nothing did. A table of its own.
public sealed partial class RigsightDb
{
    private void EnsureGpuLimitSchema() => Exec("""
        CREATE TABLE IF NOT EXISTS gpu_limit_minute(ts INTEGER PRIMARY KEY, power INTEGER NOT NULL, heat INTEGER NOT NULL, hw INTEGER NOT NULL, none INTEGER NOT NULL);
        """);

    public void AddGpuLimitMinute(long ts, int power, int heat, int hardware, int none)
    {
        using var cmd = Cmd("""
            INSERT INTO gpu_limit_minute(ts, power, heat, hw, none) VALUES($ts, $p, $h, $w, $n)
            ON CONFLICT(ts) DO UPDATE SET power = power + excluded.power, heat = heat + excluded.heat, hw = hw + excluded.hw, none = none + excluded.none
            """, ("$ts", ts), ("$p", power), ("$h", heat), ("$w", hardware), ("$n", none));
        cmd.ExecuteNonQuery();
    }

    /// <summary>The seconds of each from <paramref name="from"/> to <paramref name="to"/> (Unix seconds); all 0 where nothing was read.</summary>
    public (long Power, long Heat, long Hardware, long None) GetGpuLimits(long from, long to)
    {
        if (!HasTable("gpu_limit_minute")) return default;
        using var cmd = Cmd("SELECT coalesce(sum(power), 0), coalesce(sum(heat), 0), coalesce(sum(hw), 0), coalesce(sum(none), 0) FROM gpu_limit_minute WHERE ts >= $f AND ts < $t",
            ("$f", from), ("$t", to));
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3)) : default;
    }
}
