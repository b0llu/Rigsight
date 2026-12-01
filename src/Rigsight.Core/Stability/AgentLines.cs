using Rigsight.Core.Data;

namespace Rigsight.Core.Stability;

/// <summary>Who stopped RigSight's background agent, as a run keeps it (see <see cref="AgentRun.Why"/>).</summary>
public static class AgentStop
{
    /// <summary>Quit in the tray menu.</summary>
    public const string Tray = "tray";
    /// <summary>Quit from the app (Settings, or a window of another version that starts its own).</summary>
    public const string App = "app";
    /// <summary>The installer (or --quit) asked it to close.</summary>
    public const string Signal = "signal";
    /// <summary>A copy with admin rights took over.</summary>
    public const string Elevated = "elevated";
    /// <summary>It started itself again: a graphics driver that changed, the sensor driver just installed, a history repair, or anything else.</summary>
    public const string GpuDriver = "gpu-driver", SensorDriver = "sensor-driver", Repair = "repair", Restart = "restart";
    /// <summary>Windows was shutting down or signing out.</summary>
    public const string Windows = "windows";
}

/// <summary>One run of RigSight's background agent: from its start to its stop and who asked for it; no stop when it never closed (it crashed, or the PC went down).</summary>
/// <param name="Boot">When Windows started, as the run began.</param>
public sealed record AgentRun(DateTime Start, DateTime? Stop, string? Why, string Version, DateTime Boot);

/// <summary>What a line about the agent is (its icon goes by it).</summary>
public enum AgentLineKind { Crash, Stopped, Update, Restart, Resumed }

/// <summary>A quiet line on Timeline about RigSight's background agent: what happened to the recording, and the gap it left.</summary>
public sealed record AgentLine(DateTime Time, AgentLineKind Kind, string Title, string? Detail = null);

/// <summary>
/// RigSight's background agent's crashes, quits, restarts and updates as quiet lines (1.24.0, the user check's T20: "starts
/// and crashes only in the log"). Only from records: its own runs, Windows' crash entries of Rigsight.Agent.exe, and the
/// minutes recorded. A start with Windows, or a run that ended with the PC, is no line. Two that undo each other are one.
/// </summary>
public static class AgentLines
{
    public const string AgentExe = "Rigsight.Agent.exe";

    /// <summary>How soon a crashed agent is back for the two to be one line.</summary>
    private static readonly TimeSpan BackSoon = TimeSpan.FromMinutes(5);

    /// <summary>A stop and a start this far apart are one restart, not a stop that lasted.</summary>
    private static readonly TimeSpan RestartWithin = TimeSpan.FromMinutes(10);

    /// <summary>The lines of everything recorded.</summary>
    /// <param name="power">Windows' own power log since a time, read only when a run ended with nothing else to say why.</param>
    public static List<AgentLine> Read(RigsightDb db, Func<DateTime, IReadOnlyList<PowerEvent>?> power)
    {
        var all = db.GetCrashes(0, long.MaxValue / 2);
        var crashes = all.Where(c => c.Kind is CrashKind.AppCrash or CrashKind.AppHang && c.AppExe.Equals(AgentExe, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Time).OrderBy(t => t).ToList();
        var down = all.Where(c => c.Kind is CrashKind.SystemCrash or CrashKind.UnexpectedShutdown).Select(c => c.Time).ToList();
        return Build(db.GetAgentRuns(), crashes, down, db.LastMinuteIn, db.FirstMinuteAfter, power);
    }

    /// <param name="crashes">Windows' crash entries of the agent, oldest first.</param>
    /// <param name="down">When the PC itself went down (blue screens, sudden shut-offs).</param>
    /// <param name="lastMinute">The last minute recorded in a stretch.</param>
    /// <param name="nextMinute">The first minute recorded after a time.</param>
    internal static List<AgentLine> Build(IReadOnlyList<AgentRun> runs, IReadOnlyList<DateTime> crashes, IReadOnlyList<DateTime> down,
        Func<DateTime, DateTime, DateTime?> lastMinute, Func<DateTime, DateTime?> nextMinute, Func<DateTime, IReadOnlyList<PowerEvent>?> power)
    {
        var lines = new List<AgentLine>();
        DateTime? crashed = null;
        bool Again(DateTime t)
        {
            bool again = crashed is { } last && last.Date == t.Date;
            crashed = t;
            return again;
        }

        // Crashes from before runs were kept: Windows' entry, and the minutes recorded after it.
        var firstRun = runs.Count > 0 ? runs[0].Start : DateTime.MaxValue;
        foreach (var t in crashes.Where(t => t < firstRun))
        {
            bool again = Again(t);
            string title = again ? Lang.T("RigSight's background agent crashed again") : Lang.T("RigSight's background agent crashed");
            if (nextMinute(t) is not { } back) lines.Add(new(t, AgentLineKind.Crash, title));
            else if (TimeUtil.Between(t, back) is var away && away <= BackSoon) lines.Add(new(t, AgentLineKind.Crash, CrashedAndBack(again, away)));
            else lines.Add(new(t, AgentLineKind.Crash, title, Resumed(t, back)));
        }

        for (int i = 0; i + 1 < runs.Count; i++)
        {
            var (run, next) = (runs[i], runs[i + 1]);
            if (next.Version != run.Version)
            {
                // Its installer closes it one way or another: the update is what happened. The gap only where both ends are its own.
                string title = IsNewer(next.Version, run.Version) ? Lang.T($"RigSight updated to {next.Version}") : Lang.T($"RigSight changed to {next.Version}");
                lines.Add(new(next.Start, AgentLineKind.Update, title,
                    run is { Stop: { } off, Why: not AgentStop.Windows } && TimeUtil.Between(off, next.Start) is var away && away >= TimeSpan.Zero && away <= RestartWithin ? Gap(away) : null));
                continue;
            }
            if (run.Stop is { } stop)
            {
                // Started before it stopped: the clock was set back in between, and how long the gap was isn't known.
                if (TimeUtil.Between(stop, next.Start) < TimeSpan.Zero) continue;
                if (Stopped(run.Why, stop, next.Start) is { } line) lines.Add(line);
                continue;
            }
            // It never closed. Windows' crash entry says when; the PC going down, or starting again since, says it wasn't the agent.
            DateTime at = crashes.LastOrDefault(t => t >= run.Start && t < next.Start);
            if (at != default)
            {
                bool again = Again(at);
                var gap = TimeUtil.Between(at, next.Start);
                if (gap <= BackSoon)
                {
                    lines.Add(new(at, AgentLineKind.Crash, CrashedAndBack(again, gap)));
                    continue;
                }
                lines.Add(new(at, AgentLineKind.Crash, again ? Lang.T("RigSight's background agent crashed again and stayed off") : Lang.T("RigSight's background agent crashed and stayed off")));
                string length = Units.Duration(Math.Round(gap.TotalSeconds));
                lines.Add(new(next.Start, AgentLineKind.Resumed, Lang.T($"Recording resumed after a gap of {length}")));
                continue;
            }
            var seen = lastMinute(run.Start, next.Start)?.AddMinutes(1) ?? run.Start;
            if (seen > next.Start) seen = next.Start;
            if (next.Boot > seen || down.Any(t => t >= run.Start && t <= next.Start)) continue;
            // Fast Startup keeps Windows' clock running through a shutdown: only its log tells that apart.
            // From before Windows started: a PC on for days logs nothing in between, and a log with nothing in it says nothing.
            var since = run.Boot < run.Start.AddDays(-2) ? run.Boot.AddMinutes(-5) : run.Start.AddDays(-2);
            if (PowerLog.Reason(seen, next.Start, power(since), TimeSpan.FromMinutes(2)) != GapReason.NotRunning) continue;
            lines.Add(new(seen, AgentLineKind.Stopped, Lang.T("RigSight's background agent stopped on its own"), Resumed(seen, next.Start)));
        }
        return lines;
    }

    /// <summary>A run that was asked to close: one line with the gap, or none when it closed with Windows.</summary>
    private static AgentLine? Stopped(string? why, DateTime stop, DateTime back)
    {
        string gap = Gap(TimeUtil.Between(stop, back));
        return why switch
        {
            AgentStop.Windows => null,
            AgentStop.Tray => new(stop, AgentLineKind.Stopped, Lang.T("RigSight's background agent was quit from the tray"), Resumed(stop, back)),
            AgentStop.App => new(stop, AgentLineKind.Stopped, Lang.T("RigSight's background agent was quit from Settings"), Resumed(stop, back)),
            AgentStop.GpuDriver => new(back, AgentLineKind.Restart, Lang.T("RigSight's background agent started again after the graphics driver changed"), gap),
            AgentStop.SensorDriver => new(back, AgentLineKind.Restart, Lang.T("RigSight's background agent started again after the PawnIO driver was installed"), gap),
            AgentStop.Repair => new(back, AgentLineKind.Restart, Lang.T("RigSight's background agent started again to repair the history"), gap),
            AgentStop.Elevated => new(back, AgentLineKind.Restart, Lang.T("RigSight's background agent started again with admin rights"), gap),
            _ => TimeUtil.Between(stop, back) <= RestartWithin
                ? new(back, AgentLineKind.Restart, Lang.T("RigSight's background agent was stopped and started again"), gap)
                : new(stop, AgentLineKind.Stopped, Lang.T("RigSight's background agent was stopped"), Resumed(stop, back)),
        };
    }

    private static string CrashedAndBack(bool again, TimeSpan gap)
    {
        string length = CrashFindings.Words(Math.Max(1, Math.Round(gap.TotalSeconds)));
        return again ? Lang.T($"RigSight's background agent crashed again and was back {length} later") : Lang.T($"RigSight's background agent crashed and was back {length} later");
    }

    private static string Gap(TimeSpan gap)
    {
        string length = Units.Duration(Math.Max(1, Math.Round(gap.TotalSeconds)));
        return Lang.T($"a gap of {length}");
    }

    private static string Resumed(DateTime from, DateTime back)
    {
        string when = back.Date == from.Date ? TimeText.Time(back) : TimeText.At(back, "ddd d MMM, h:mm tt");
        string length = Units.Duration(Math.Round(TimeUtil.Between(from, back).TotalSeconds));
        return Lang.T($"Recording resumed at {when} after a gap of {length}");
    }

    private static bool IsNewer(string version, string than) => Version.TryParse(version, out var a) && Version.TryParse(than, out var b) && a > b;
}
