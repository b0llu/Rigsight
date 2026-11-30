namespace Rigsight.Core.Data;

/// <summary>A minute on the battery: its charge at the end of it, what it gave (W; null where the battery doesn't say) and the app in front.</summary>
public readonly record struct BatteryMinute(long Ts, int Level, double? Draw, long? App);

// The time on the battery (1.24, the Power page's "On battery"): the charge has been kept each minute since 0.24.0, what
// the battery gives since 1.24, in milliwatts as a whole number and only on the battery (a few bytes a minute then, one
// byte a minute otherwise).
public sealed partial class RigsightDb
{
    private void EnsureBatterySchema()
    {
        if (!HasColumn("system_minute", "battery_draw")) Exec("ALTER TABLE system_minute ADD COLUMN battery_draw INTEGER");
    }

    private bool? _hasBatteryDraw;
    private bool HasBatteryDraw => _hasBatteryDraw ??= HasColumn("system_minute", "battery_draw");

    private void WriteBatteryDraw(long ts, double watts)
    {
        using var cmd = Cmd("UPDATE system_minute SET battery_draw = $mw WHERE ts = $ts", ("$mw", (long)Math.Round(watts * 1000)), ("$ts", ts));
        cmd.ExecuteNonQuery();
    }

    /// <summary>The minutes of [from, to) on the battery, oldest first. None on a PC without one.</summary>
    public List<BatteryMinute> GetBatteryMinutes(long from, long to)
    {
        if (!HasDrives) return [];
        using var cmd = Cmd($"""
            SELECT ts, battery, {(HasBatteryDraw ? "battery_draw" : "NULL")}, CASE WHEN active_sec > 0 THEN fg_app END
            FROM system_minute WHERE ts >= $from AND ts < $to AND on_battery = 1 AND battery IS NOT NULL ORDER BY ts
            """, ("$from", from), ("$to", to));
        using var r = cmd.ExecuteReader();
        var list = new List<BatteryMinute>();
        while (r.Read())
            list.Add(new BatteryMinute(r.GetInt64(0), r.GetInt32(1), D(r, 2) is double mw ? mw / 1000 : null, r.IsDBNull(3) ? null : r.GetInt64(3)));
        return list;
    }

    /// <summary>
    /// For each hour (or with <paramref name="byDay"/> each local day) of [from, to): the app in front and in use for the
    /// most of its minutes, and how many. The temperature chart's lane on a week, a month and a year (1.24).
    /// </summary>
    public Dictionary<long, (long App, int Minutes)> GetLaneFronts(long from, long to, bool byDay = false)
    {
        long offset = (long)TimeZoneInfo.Local.GetUtcOffset(DateTimeOffset.FromUnixTimeSeconds(to)).TotalSeconds;
        using var cmd = Cmd($"""
            SELECT {(byDay ? DayOf("ts") : "(ts + $off) / 3600 * 3600 - $off")} AS b, fg_app, count(*) FROM system_minute
            WHERE ts >= $from AND ts < $to AND fg_app IS NOT NULL AND active_sec > 0 GROUP BY b, fg_app
            """, ("$from", from), ("$to", to), ("$off", offset));
        using var r = cmd.ExecuteReader();
        var map = new Dictionary<long, (long App, int Minutes)>();
        while (r.Read())
            if (!map.TryGetValue(r.GetInt64(0), out var top) || r.GetInt32(2) > top.Minutes) map[r.GetInt64(0)] = (r.GetInt64(1), r.GetInt32(2));
        return map;
    }
}
