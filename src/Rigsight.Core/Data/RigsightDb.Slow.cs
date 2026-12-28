using Rigsight.Core.Slow;

namespace Rigsight.Core.Data;

// When the app in front froze, and how long each drive took to answer (R8, approved mock-up 2026-12-14): what a slow moment
// is told from. A drive is kept by a small number of its own (drive_seen), since its key is long and there's a row a minute.
public sealed partial class RigsightDb
{
    private const string SlowSinceKey = "slow_since";

    /// <summary>How long each drive's minutes are kept; its hours stay as long as the rest of the history.</summary>
    internal const int DriveMinuteDays = 60;

    /// <summary>Minutes this near a freeze are kept with it, so an old slow moment still opens with its chart.</summary>
    private const int NearFreezeSec = 30 * 60;

    private void EnsureSlowSchema() => Exec("""
        CREATE TABLE IF NOT EXISTS app_freeze(ts_ms INTEGER NOT NULL, app INTEGER NOT NULL, ms INTEGER NOT NULL, PRIMARY KEY(ts_ms, app)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS drive_seen(id INTEGER PRIMARY KEY, key TEXT NOT NULL UNIQUE, letters TEXT NOT NULL, model TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS drive_minute(ts INTEGER NOT NULL, drive INTEGER NOT NULL, n INTEGER NOT NULL, us INTEGER NOT NULL, PRIMARY KEY(ts, drive)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS drive_hour(ts INTEGER NOT NULL, drive INTEGER NOT NULL, n INTEGER NOT NULL, total_us INTEGER NOT NULL, PRIMARY KEY(ts, drive)) WITHOUT ROWID;
        """);

    // The app reads a database an older agent made (no tables yet): nothing recorded then.
    private bool _hasSlow;
    private bool HasSlow => _hasSlow || (_hasSlow = HasTable("app_freeze") && HasTable("drive_hour"));

    /// <summary>When RigSight began checking for freezes (Unix seconds); null while it never has.</summary>
    public long? SlowSince => GetMeta(SlowSinceKey) is { } s && long.TryParse(s, out long ts) ? ts : null;

    /// <summary>The check is running: noted the first time only.</summary>
    public void NoteSlowSince(long now)
    {
        if (SlowSince is null) SetMeta(SlowSinceKey, now.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>An app in front that froze (written once it answers again); the same freeze twice keeps the longer.</summary>
    public void AddFreeze(AppFreeze f)
    {
        using var cmd = Cmd("INSERT INTO app_freeze(ts_ms, app, ms) VALUES($t, $a, $m) ON CONFLICT(ts_ms, app) DO UPDATE SET ms = max(ms, excluded.ms)",
            ("$t", f.AtMs), ("$a", f.App), ("$m", f.Ms));
        cmd.ExecuteNonQuery();
    }

    /// <summary>The freezes that began from <paramref name="from"/> to <paramref name="to"/> (Unix seconds, the end left out), oldest first.</summary>
    public List<AppFreeze> GetFreezes(long from, long to)
    {
        var list = new List<AppFreeze>();
        if (!HasSlow) return list;
        // Multiplied only after a clamp: "everything" is asked for with a number that would run over as milliseconds.
        using var cmd = Cmd("SELECT ts_ms, app, ms FROM app_freeze WHERE ts_ms >= $f AND ts_ms < $t ORDER BY ts_ms",
            ("$f", Math.Clamp(from, 0, int.MaxValue * 4L) * 1000), ("$t", Math.Clamp(to, 0, int.MaxValue * 4L) * 1000));
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new AppFreeze(r.GetInt64(0), r.GetInt64(1), r.GetInt32(2)));
        return list;
    }

    /// <summary>The drive's number here, made the first time it's seen; its letters and model as they are now.</summary>
    public int DriveId(string key, string letters, string model)
    {
        using var cmd = Cmd("""
            INSERT INTO drive_seen(key, letters, model) VALUES($k, $l, $m)
            ON CONFLICT(key) DO UPDATE SET letters = excluded.letters, model = excluded.model
            RETURNING id
            """, ("$k", key), ("$l", letters), ("$m", model));
        return (int)(long)cmd.ExecuteScalar()!;
    }

    /// <summary>Every drive seen, by its number here.</summary>
    public Dictionary<int, SlowDrive> GetSlowDrives()
    {
        var map = new Dictionary<int, SlowDrive>();
        if (!HasSlow) return map;
        using var cmd = Cmd("SELECT id, letters, model FROM drive_seen");
        using var r = cmd.ExecuteReader();
        while (r.Read()) map[r.GetInt32(0)] = new SlowDrive(r.GetInt32(0), r.GetString(1), r.GetString(2));
        return map;
    }

    /// <summary>Every drive the agent has recorded, by its key.</summary>
    public List<Storage.DriveSeen> GetSeenDrives()
    {
        var list = new List<Storage.DriveSeen>();
        if (!HasSlow) return list;
        using var cmd = Cmd("SELECT key, letters, model FROM drive_seen");
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new Storage.DriveSeen(r.GetString(0), r.GetString(1), r.GetString(2)));
        return list;
    }

    /// <summary>A minute's answer times, one row a drive, added into each drive's hour (a minute is written once).</summary>
    public void WriteDriveAnswers(IReadOnlyList<DriveAnswer> minutes)
    {
        foreach (var m in minutes)
        {
            using (var cmd = Cmd("INSERT OR REPLACE INTO drive_minute(ts, drive, n, us) VALUES($t, $d, $n, $u)", ("$t", m.Ts), ("$d", m.Drive), ("$n", m.Count), ("$u", m.AvgUs)))
                cmd.ExecuteNonQuery();
            using var hour = Cmd("""
                INSERT INTO drive_hour(ts, drive, n, total_us) VALUES($t, $d, $n, $u)
                ON CONFLICT(ts, drive) DO UPDATE SET n = n + excluded.n, total_us = total_us + excluded.total_us
                """, ("$t", m.Ts / 3600 * 3600), ("$d", m.Drive), ("$n", m.Count), ("$u", (long)m.Count * m.AvgUs));
            hour.ExecuteNonQuery();
        }
    }

    /// <summary>The drives' minutes from <paramref name="from"/> to <paramref name="to"/>, by minute; <paramref name="minUs"/>: only those that took this long or longer.</summary>
    public List<DriveAnswer> GetDriveAnswers(long from, long to, int minUs = 0)
    {
        var list = new List<DriveAnswer>();
        if (!HasSlow) return list;
        using var cmd = Cmd("SELECT ts, drive, n, us FROM drive_minute WHERE ts >= $f AND ts < $t AND us >= $u ORDER BY ts, drive", ("$f", from), ("$t", to), ("$u", minUs));
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new DriveAnswer(r.GetInt64(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3)));
        return list;
    }

    /// <summary>
    /// What a drive usually took to answer before <paramref name="before"/>: the middle of its hours' averages over the 7
    /// days before, in µs. Null with fewer than <see cref="SlowRules.UsualHours"/> hours to tell it from.
    /// </summary>
    public int? GetDriveUsual(int drive, long before)
    {
        if (!HasSlow) return null;
        var hours = new List<double>();
        using var cmd = Cmd("SELECT 1.0 * total_us / n FROM drive_hour WHERE drive = $d AND ts >= $f AND ts < $t AND n > 0 ORDER BY 1",
            ("$d", drive), ("$f", before - 7 * 86400L), ("$t", before));
        using var r = cmd.ExecuteReader();
        while (r.Read()) hours.Add(r.GetDouble(0));
        return hours.Count < SlowRules.UsualHours ? null : (int)Math.Round(hours[hours.Count / 2]);
    }

    /// <summary>The RAM the PC had at <paramref name="at"/> in GB: what the first change of it after then says it was, else what it has now.</summary>
    public double? GetRamTotalGbAt(long at)
    {
        if (!HasChanges) return GetRamTotalGb();
        using var cmd = Cmd("SELECT was FROM changes WHERE ts > $t AND subject = $s AND was IS NOT NULL ORDER BY ts LIMIT 1",
            ("$t", at), ("$s", $"{Stability.Inventory.Ram}:{Stability.Inventory.Ram}"));
        return cmd.ExecuteScalar() is string was && double.TryParse(was.Split(' ')[0], System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double gb) && gb > 0 ? gb : GetRamTotalGb();
    }

    /// <summary>How long the PC was in use from <paramref name="from"/> to <paramref name="to"/>, in seconds, by its minutes.</summary>
    public double GetActiveSec(long from, long to)
    {
        using var cmd = Cmd("SELECT total(active_sec) FROM system_minute WHERE ts >= $f AND ts < $t", ("$f", from), ("$t", to));
        return Convert.ToDouble(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Once a day: the drives' minutes past <see cref="DriveMinuteDays"/> go, except those around a freeze.</summary>
    public void ThinDriveMinutes(long now)
    {
        if (!HasSlow) return;
        using var cmd = Cmd("""
            DELETE FROM drive_minute WHERE ts < $t
                AND NOT EXISTS (SELECT 1 FROM app_freeze WHERE ts_ms >= (drive_minute.ts - $near) * 1000 AND ts_ms <= (drive_minute.ts + $near) * 1000)
            """, ("$t", now - DriveMinuteDays * 86400L), ("$near", (long)NearFreezeSec));
        cmd.ExecuteNonQuery();
    }

    private void PruneSlow(long before)
    {
        if (!HasSlow) return;
        using var cmd = Cmd("DELETE FROM app_freeze WHERE ts_ms < $t * 1000; DELETE FROM drive_minute WHERE ts < $t; DELETE FROM drive_hour WHERE ts < $t", ("$t", before));
        cmd.ExecuteNonQuery();
    }

    private void ClearSlow()
    {
        if (!HasSlow) return;
        Exec($"DELETE FROM app_freeze; DELETE FROM drive_minute; DELETE FROM drive_hour; DELETE FROM drive_seen; DELETE FROM meta WHERE key = '{SlowSinceKey}';");
    }
}
