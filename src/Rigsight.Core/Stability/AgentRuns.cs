using System.Globalization;

namespace Rigsight.Core.Stability;

/// <summary>How one run of RigSight's background agent ended. Saved by name: new ones go at the end, none is renamed.</summary>
public enum AgentEnd
{
    /// <summary>Still running, or gone without a word so far (see <see cref="AgentRuns.Judge"/>).</summary>
    Running,
    /// <summary>Quit from the tray menu.</summary>
    Quit,
    /// <summary>It started itself again (a graphics driver that changed, the sensor driver installed, admin rights given).</summary>
    Restart,
    /// <summary>Asked to stop by the installer or an update.</summary>
    Update,
    /// <summary>Windows shut down, restarted or signed out.</summary>
    WindowsClosing,
    Crashed,
    /// <summary>The PC went down with it (a power cut, a blue screen, the reset button).</summary>
    PcWentDown,
    /// <summary>It was ended from outside (Task Manager) or nothing on record says why.</summary>
    Unknown,
}

/// <summary>One run of the background agent: when it started, when it ended and how (<see cref="End"/> null while it runs).</summary>
public sealed record AgentRunRecord(DateTime Start, string Version)
{
    public DateTime? End { get; init; }
    public AgentEnd How { get; init; } = AgentEnd.Running;
    /// <summary>Its crash was already said in a notification.</summary>
    public bool Said { get; init; }
}

/// <summary>Crashes of the agent that came close together: how many, and when the first and last were.</summary>
public sealed record AgentCrashes(int Count, DateTime First, DateTime Last)
{
    /// <summary>More than one: it "keeps crashing".</summary>
    public bool Repeated => Count > 1;
}

/// <summary>
/// RigSight's background agent's own record of its runs (1.24): when each started, when it ended and how. Kept in a small
/// text file beside the history, not in it: a crash can come before the history is open, and the window reads it while no
/// agent runs. The agent writes it (<see cref="Started"/>, <see cref="Ended"/>); a run that ended without a word is judged
/// by the next one, or by the window meanwhile (<see cref="Judge"/>), from what Windows logged about the program.
/// </summary>
public static class AgentRuns
{
    public const string FileName = "agent-runs.txt";

    /// <summary>The most runs kept; a run is a line of about 80 letters.</summary>
    public const int Kept = 400;

    /// <summary>Crashes this close together are one story ("crashed 3 times since 9:14 PM").</summary>
    public static readonly TimeSpan Together = TimeSpan.FromHours(1);

    private static string PathIn(string dataDir) => Path.Combine(dataDir, FileName);

    // ── The file: a run a line, oldest first: start, end, how, said, version ──

    /// <summary>The runs on record, oldest first; none when the file isn't there or can't be read.</summary>
    public static List<AgentRunRecord> Read(string dataDir)
    {
        try
        {
            var path = PathIn(dataDir);
            if (!File.Exists(path)) return [];
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    internal static List<AgentRunRecord> Parse(string text)
    {
        var list = new List<AgentRunRecord>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var p = line.Split('\t');
            if (p.Length < 5 || Time(p[0]) is not { } start) continue; // a line that isn't a run
            list.Add(new AgentRunRecord(start, p[4])
            {
                End = Time(p[1]),
                How = Enum.TryParse<AgentEnd>(p[2], out var how) ? how : AgentEnd.Unknown,
                Said = p[3] == "1",
            });
        }
        return list;

        static DateTime? Time(string s) =>
            DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t.ToLocalTime() : null;
    }

    internal static string Format(IEnumerable<AgentRunRecord> runs) =>
        string.Concat(runs.Select(r => string.Join('\t', Time(r.Start), r.End is { } end ? Time(end) : "-", r.How.ToString(), r.Said ? "1" : "0",
            r.Version.Replace('\t', ' ').Replace('\n', ' ')) + "\n"));

    private static string Time(DateTime t) => t.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static void Write(string dataDir, List<AgentRunRecord> runs)
    {
        if (runs.Count > Kept) runs.RemoveRange(0, runs.Count - Kept);
        SafeFile.WriteText(PathIn(dataDir), Format(runs), backup: false);
    }

    // ── Written by the agent ──

    /// <summary>
    /// The agent has started: the run before, if it ended without a word, is judged (<paramref name="judge"/>), and this one
    /// begins. Returns the runs, this one last. Never throws: the agent starts without its record rather than not at all.
    /// </summary>
    public static List<AgentRunRecord> Started(string dataDir, DateTime now, string version, Func<AgentRunRecord, (DateTime End, AgentEnd How)> judge)
    {
        var runs = Read(dataDir);
        try
        {
            if (runs.Count > 0 && runs[^1] is { How: AgentEnd.Running } last)
            {
                var (end, how) = judge(last);
                runs[^1] = last with { End = end, How = how };
            }
            runs.Add(new AgentRunRecord(now, version));
            Write(dataDir, runs);
        }
        catch (Exception ex) { Log.Write("agent", $"The record of the agent's runs couldn't be written: {ex.Message}"); }
        return runs;
    }

    /// <summary>The run going on has ended, and how; nothing when that's already said (a crash noted as it happened).</summary>
    public static void Ended(string dataDir, DateTime now, AgentEnd how) =>
        Change(dataDir, last => last.How == AgentEnd.Running ? last with { End = now, How = how } : null);

    /// <summary>The run going on goes on after all (Windows' shutdown was called off).</summary>
    public static void Resumed(string dataDir) =>
        Change(dataDir, last => last.How == AgentEnd.WindowsClosing ? last with { End = null, How = AgentEnd.Running } : null);

    private static void Change(string dataDir, Func<AgentRunRecord, AgentRunRecord?> change)
    {
        try
        {
            var runs = Read(dataDir);
            if (runs.Count == 0 || change(runs[^1]) is not { } changed) return;
            runs[^1] = changed;
            Write(dataDir, runs);
        }
        catch (Exception)
        {
            // It's on its way out, or the disk is full: the next start judges the run.
        }
    }

    /// <summary>The crashes so far have been said in a notification, so the next one only counts from here.</summary>
    public static void MarkSaid(string dataDir)
    {
        try
        {
            var runs = Read(dataDir);
            for (int i = 0; i < runs.Count; i++)
                if (runs[i] is { How: AgentEnd.Crashed, Said: false } r) runs[i] = r with { Said = true };
            Write(dataDir, runs);
        }
        catch (Exception ex) { Log.Write("agent", $"The record of the agent's runs couldn't be written: {ex.Message}"); }
    }

    /// <summary>The history was cleared: only the run going on stays.</summary>
    public static void Clear(string dataDir)
    {
        try
        {
            var runs = Read(dataDir);
            Write(dataDir, runs.Count > 0 && runs[^1].How == AgentEnd.Running ? [runs[^1]] : []);
        }
        catch (Exception ex) { Log.Write("agent", $"The record of the agent's runs couldn't be cleared: {ex.Message}"); }
    }

    // ── Worked out ──

    /// <summary>
    /// How a run that ended without a word ended. A crash Windows logged of this program while it ran is a crash; else, if
    /// the PC has started since it was last seen, it went down with the PC; else nothing says why.
    /// </summary>
    /// <param name="crashes">When Windows logged a crash of the agent, in any order.</param>
    /// <param name="lastSeen">The last minute it recorded; null: none.</param>
    /// <param name="pcStarted">When Windows started.</param>
    public static (DateTime End, AgentEnd How) Judge(AgentRunRecord run, DateTime now, IEnumerable<DateTime> crashes, DateTime? lastSeen, DateTime pcStarted)
    {
        var crash = crashes.Where(c => c >= run.Start.AddSeconds(-5) && c <= now.AddSeconds(5)).Order().Cast<DateTime?>().FirstOrDefault();
        if (crash is { } at) return (at, AgentEnd.Crashed);
        var seen = lastSeen is { } s && s > run.Start && s <= now ? s : run.Start;
        // A minute of slack: the last minute recorded is named by its start, and Windows' own start is worked out from a count.
        return (seen, pcStarted > seen.AddMinutes(-1) && pcStarted > run.Start ? AgentEnd.PcWentDown : AgentEnd.Unknown);
    }

    /// <summary>
    /// The crashes that came close together up to now, or null when that's not what's going on: the agent has run
    /// <see cref="Together"/> since the last, was quit in an ordinary way after it, or its last run isn't judged yet.
    /// </summary>
    /// <param name="running">The agent runs now (its run is the last, with no end).</param>
    /// <param name="unsaid">Only those no notification has said yet.</param>
    public static AgentCrashes? Recent(IReadOnlyList<AgentRunRecord> runs, DateTime now, bool running, bool unsaid = false)
    {
        AgentCrashes? found = null;
        for (int i = runs.Count - 1; i >= 0; i--)
        {
            var r = runs[i];
            if (i == runs.Count - 1 && r.How == AgentEnd.Running)
            {
                if (!running || now - r.Start >= Together) return null;
                continue;
            }
            // A restart of its own between two crashes (a graphics driver that changed) doesn't end the story; a quit does.
            if (r.How == AgentEnd.Restart) continue;
            if (r.How != AgentEnd.Crashed || r.End is not { } end || (unsaid && r.Said)) break;
            if (found is not null && found.First - end > Together) break;
            found = found is null ? new(1, end, end) : found with { Count = found.Count + 1, First = end };
        }
        return found;
    }

    /// <summary>When nothing was recorded after the last of <paramref name="crashes"/>: from it to the start of the next run.</summary>
    public static (DateTime From, DateTime To)? GapAfter(IReadOnlyList<AgentRunRecord> runs, AgentCrashes crashes) =>
        runs.FirstOrDefault(r => r.Start >= crashes.Last) is { } next ? (crashes.Last, next.Start) : null;

    /// <summary>How long nothing was recorded in all, over the gaps of <paramref name="crashes"/>.</summary>
    public static TimeSpan Lost(IReadOnlyList<AgentRunRecord> runs, AgentCrashes crashes)
    {
        var lost = TimeSpan.Zero;
        for (int i = 0; i + 1 < runs.Count; i++)
            if (runs[i] is { How: AgentEnd.Crashed, End: { } end } && end >= crashes.First && end <= crashes.Last && runs[i + 1].Start > end)
                lost += runs[i + 1].Start - end;
        return lost;
    }

    /// <summary>When Windows started, by its own count.</summary>
    public static DateTime PcStarted(DateTime now) => now - TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <summary>
    /// When Windows logged a crash of this install's agent since <paramref name="since"/> (its Application log, readable
    /// without admin rights). Another copy's agent (a test copy's) is told apart by its path.
    /// </summary>
    public static List<DateTime> CrashTimes(DateTime since, string agentPath)
    {
        try
        {
            string full = Path.GetFullPath(agentPath);
            return [.. CrashLogReader.AppCrashesOf(Path.GetFileName(full), since.AddMinutes(-1))
                .Where(e => e.AppPath is not { Length: > 0 } path || string.Equals(path, full, StringComparison.OrdinalIgnoreCase))
                .Select(e => e.Time)];
        }
        catch (Exception ex)
        {
            Log.Write("agent", $"Windows' record of the agent's crashes couldn't be read: {ex.Message}");
            return [];
        }
    }
}
