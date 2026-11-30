using Rigsight.Core.Notices;

namespace Rigsight.Core.Data;

// The recent notifications (2026-11-07): every notification RigSight sent or held back, kept 30 days for the bell's list,
// and what each was about, so the same thing isn't said twice (across restarts too). The agent writes; the app reads.
public sealed partial class RigsightDb
{
    /// <summary>How long the list keeps a notification.</summary>
    public static readonly TimeSpan NoticesKept = TimeSpan.FromDays(30);

    private void EnsureNoticeSchema()
    {
        Exec("""
        CREATE TABLE IF NOT EXISTS notice(id INTEGER PRIMARY KEY, ts INTEGER NOT NULL, kind TEXT NOT NULL, level INTEGER NOT NULL,
            title TEXT NOT NULL, body TEXT NOT NULL, page TEXT, arg TEXT, icon TEXT, key TEXT, shown INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_notice_ts ON notice(ts);
        CREATE INDEX IF NOT EXISTS ix_notice_key ON notice(key);
        CREATE TABLE IF NOT EXISTS notice_said(key TEXT PRIMARY KEY, ts INTEGER NOT NULL, value TEXT) WITHOUT ROWID;
        """);
        // Its own figures, and when what it said was over (1.24): empty in older rows.
        if (!HasColumn("notice", "facts")) Exec("ALTER TABLE notice ADD COLUMN facts TEXT");
        if (!HasColumn("notice", "over")) Exec("ALTER TABLE notice ADD COLUMN over INTEGER");
    }

    // The app reads a database an older agent made (no table yet): nothing kept then.
    private bool? _hasNotices, _hasNoticeFacts;
    private bool HasNotices => _hasNotices ??= HasTable("notice");
    private bool HasNoticeFacts => _hasNoticeFacts ??= HasColumn("notice", "facts") && HasColumn("notice", "over");

    /// <summary>The highest notification id ever given, kept apart from the table so ids never start again at 1.</summary>
    internal const string NoticeLastKey = "notice_last";

    /// <summary>
    /// Keeps a notification, and forgets those past <see cref="NoticesKept"/>. Returns its id. Ids only ever grow: the
    /// app counts as unread every id above the last one it saw (<c>NoticesSeen</c>), so an id given again after the table
    /// emptied (Clear history, or 30 quiet days) would show as read. <paramref name="seen"/> is that marker, so a PC that
    /// already met the restart catches up at once.
    /// </summary>
    public long SaveNotice(NoticeRecord n, long seen = 0)
    {
        long ts = TimeUtil.ToUnix(n.Time);
        using (var del = Cmd("DELETE FROM notice WHERE ts < $old", ("$old", ts - (long)NoticesKept.TotalSeconds))) del.ExecuteNonQuery();
        long last;
        using (var max = Cmd("SELECT coalesce(max(id), 0) FROM notice")) last = Convert.ToInt64(max.ExecuteScalar());
        if (long.TryParse(GetMeta(NoticeLastKey), out long kept)) last = Math.Max(last, kept);
        long id = Math.Max(last, seen) + 1;
        using var cmd = Cmd("""
            INSERT INTO notice(id, ts, kind, level, title, body, page, arg, icon, key, shown, facts) VALUES($id, $ts, $kind, $level, $title, $body, $page, $arg, $icon, $key, $shown, $facts);
            """, ("$facts", n.Facts?.Format()), ("$id", id), ("$ts", ts), ("$kind", n.Kind), ("$level", (int)n.Level), ("$title", n.Title), ("$body", n.Body), ("$page", n.Page), ("$arg", n.Arg),
            ("$icon", n.Icon), ("$key", n.Key), ("$shown", n.Shown ? 1 : 0));
        cmd.ExecuteNonQuery();
        SetMeta(NoticeLastKey, id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _hasNotices = true;
        return id;
    }

    /// <summary>The notifications kept since <paramref name="from"/> (unix seconds), newest first.</summary>
    public List<NoticeRecord> GetNotices(long from)
    {
        var list = new List<NoticeRecord>();
        if (!HasNotices) return list;
        using var cmd = Cmd($"SELECT id, ts, kind, level, title, body, page, arg, icon, key, shown{(HasNoticeFacts ? ", facts, over" : ", NULL, NULL")} FROM notice WHERE ts >= $from ORDER BY ts DESC, id DESC", ("$from", from));
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new NoticeRecord(TimeUtil.FromUnix(r.GetInt64(1)), r.GetString(2), (NoticeLevel)r.GetInt32(3), r.GetString(4), r.GetString(5),
                r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8),
                r.IsDBNull(9) ? null : r.GetString(9), r.GetInt64(10) == 1)
            {
                Id = r.GetInt64(0), Facts = r.IsDBNull(11) ? null : NoticeFacts.Parse(r.GetString(11)),
                IsOver = !r.IsDBNull(12) && r.GetInt64(12) >= 0, OverAt = !r.IsDBNull(12) && r.GetInt64(12) > 0 ? TimeUtil.FromUnix(r.GetInt64(12)) : null,
                IsStill = !r.IsDBNull(12) && r.GetInt64(12) == StillSo,
            });
        return list;
    }

    // The "over" column: when it was over (unix), 0 for a time not known, this while the agent sees it's still so, empty
    // when nothing has looked.
    private const long StillSo = -1;

    /// <summary>What a notification said is over: at <paramref name="at"/>, or at a time not known (null).</summary>
    public void MarkNoticeOver(long id, DateTime? at) => SetOver(id, at is { } t ? TimeUtil.ToUnix(t) : 0L);

    /// <summary>The agent looked, and what a notification said is still so.</summary>
    public void MarkNoticeStill(long id) => SetOver(id, StillSo);

    /// <summary>At the agent's start: what was still so when it last ran isn't known to be so now, until it has looked.</summary>
    public void ForgetNoticesStill()
    {
        if (!HasNotices) return;
        using var cmd = Cmd("UPDATE notice SET over = NULL WHERE over = $still", ("$still", StillSo));
        cmd.ExecuteNonQuery();
    }

    private void SetOver(long id, long over)
    {
        using var cmd = Cmd("UPDATE notice SET over = $over WHERE id = $id", ("$over", over), ("$id", id));
        cmd.ExecuteNonQuery();
    }

    /// <summary>How many cards of these levels were shown since <paramref name="from"/> (the daily limit counts them).</summary>
    public int CountShownNotices(long from, params NoticeLevel[] levels)
    {
        if (!HasNotices || levels.Length == 0) return 0;
        using var cmd = Cmd($"SELECT count(*) FROM notice WHERE ts >= $from AND shown = 1 AND level IN ({string.Join(",", levels.Select(l => (int)l))})", ("$from", from));
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <summary>When something was last said, and what it was then (a drive's bad sector count); null: never.</summary>
    public (DateTime At, string? Value)? Said(string key)
    {
        if (!HasTable("notice_said")) return null;
        using var cmd = Cmd("SELECT ts, value FROM notice_said WHERE key = $key", ("$key", key));
        using var r = cmd.ExecuteReader();
        return r.Read() ? (TimeUtil.FromUnix(r.GetInt64(0)), r.IsDBNull(1) ? null : r.GetString(1)) : null;
    }

    /// <summary>
    /// Each app's memory a minute since <paramref name="from"/> (unix seconds), for the apps that reached
    /// <paramref name="minBytes"/> in that time, oldest first (the "keeps using more memory" check).
    /// </summary>
    public Dictionary<long, List<(DateTime At, long Bytes)>> GetAppMemory(long from, long minBytes)
    {
        var map = new Dictionary<long, List<(DateTime, long)>>();
        using var cmd = Cmd("""
            SELECT ts, app, mem FROM app_minute WHERE ts >= $from AND app IN (SELECT app FROM app_minute WHERE ts >= $from GROUP BY app HAVING max(mem) >= $min)
            ORDER BY ts
            """, ("$from", from), ("$min", minBytes / 1048576.0));
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            long app = r.GetInt64(1);
            if (!map.TryGetValue(app, out var list)) map[app] = list = [];
            list.Add((TimeUtil.FromUnix(r.GetInt64(0)), (long)(r.GetDouble(2) * 1048576))); // kept in MB
        }
        return map;
    }

    /// <summary>Marks something as said now (or seen, for a drive's state first read), with what it was.</summary>
    public void MarkSaid(string key, DateTime at, string? value = null)
    {
        using var cmd = Cmd("INSERT INTO notice_said(key, ts, value) VALUES($key, $ts, $value) ON CONFLICT(key) DO UPDATE SET ts = excluded.ts, value = excluded.value",
            ("$key", key), ("$ts", TimeUtil.ToUnix(at)), ("$value", value));
        cmd.ExecuteNonQuery();
    }
}
