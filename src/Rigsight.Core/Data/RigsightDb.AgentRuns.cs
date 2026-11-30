using Rigsight.Core.Stability;

namespace Rigsight.Core.Data;

// RigSight's background agent's own starts and stops (1.24.0): one small row a run, so a stretch with nothing recorded can
// say why (it was quit, it crashed, RigSight was updated). The agent writes; the app reads (see AgentLines).
public sealed partial class RigsightDb
{
    private void EnsureAgentRunSchema() => Exec("""
        CREATE TABLE IF NOT EXISTS agent_run(start INTEGER PRIMARY KEY, stop INTEGER, why TEXT, version TEXT NOT NULL, boot INTEGER NOT NULL);
        """);

    // The app reads a database an older agent made (no table yet): no runs then.
    private bool? _hasAgentRuns;
    private bool HasAgentRuns => _hasAgentRuns ??= HasTable("agent_run");

    /// <summary>The run this agent began (its start, Unix seconds), which <see cref="EndAgentRun"/> closes.</summary>
    private long? _agentRun;

    /// <summary>The agent has started.</summary>
    /// <param name="boot">When Windows started: a run that never ended before it went down with the PC.</param>
    public void BeginAgentRun(DateTime start, string version, DateTime boot)
    {
        _agentRun = TimeUtil.ToUnix(start);
        // Runs "later" than this one are from before the clock was set back: kept, this run would sort in front of them and
        // read as one that stopped without a word.
        using (var later = Cmd("DELETE FROM agent_run WHERE start >= $s", ("$s", _agentRun))) later.ExecuteNonQuery();
        using var cmd = Cmd("INSERT OR REPLACE INTO agent_run(start, stop, why, version, boot) VALUES($s, NULL, NULL, $v, $b)",
            ("$s", _agentRun), ("$v", version), ("$b", TimeUtil.ToUnix(boot)));
        cmd.ExecuteNonQuery();
    }

    /// <summary>The agent is closing, and who asked (see <see cref="AgentStop"/>). Left out, the run ended on its own.</summary>
    public void EndAgentRun(DateTime stop, string why)
    {
        if (_agentRun is not long run) return;
        using var cmd = Cmd("UPDATE agent_run SET stop = $t, why = $w WHERE start = $s", ("$t", TimeUtil.ToUnix(stop)), ("$w", why), ("$s", run));
        cmd.ExecuteNonQuery();
    }

    private void PruneAgentRuns(long before)
    {
        using var c = Cmd("DELETE FROM agent_run WHERE start < $t", ("$t", before));
        c.ExecuteNonQuery();
    }

    /// <summary>Every run kept, oldest first.</summary>
    public List<AgentRun> GetAgentRuns()
    {
        if (!HasAgentRuns) return [];
        using var cmd = Cmd("SELECT start, stop, why, version, boot FROM agent_run ORDER BY start");
        using var r = cmd.ExecuteReader();
        var list = new List<AgentRun>();
        while (r.Read())
            list.Add(new AgentRun(TimeUtil.FromUnix(r.GetInt64(0)), r.IsDBNull(1) ? null : TimeUtil.FromUnix(r.GetInt64(1)),
                r.IsDBNull(2) ? null : r.GetString(2), r.GetString(3), TimeUtil.FromUnix(r.GetInt64(4))));
        return list;
    }

    /// <summary>The last minute recorded in [from, to), for where a recording broke off.</summary>
    public DateTime? LastMinuteIn(DateTime from, DateTime to)
    {
        using var cmd = Cmd("SELECT max(ts) FROM system_minute WHERE ts >= $f AND ts < $t", ("$f", TimeUtil.ToUnix(from)), ("$t", TimeUtil.ToUnix(to)));
        return cmd.ExecuteScalar() is long v ? TimeUtil.FromUnix(v) : null;
    }

    /// <summary>The first minute recorded after a time, for where a recording carried on.</summary>
    public DateTime? FirstMinuteAfter(DateTime from)
    {
        using var cmd = Cmd("SELECT min(ts) FROM system_minute WHERE ts > $f", ("$f", TimeUtil.ToUnix(from)));
        return cmd.ExecuteScalar() is long v ? TimeUtil.FromUnix(v) : null;
    }
}
