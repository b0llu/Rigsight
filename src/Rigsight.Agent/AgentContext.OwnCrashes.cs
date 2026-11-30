using System.Globalization;
using Rigsight.Agent.Ui;
using Rigsight.Core;
using Rigsight.Core.Notices;
using Rigsight.Core.Stability;

namespace Rigsight.Agent;

// The agent's own runs (1.24): when it started and how each run ended (see AgentRuns), and, once it's back after crashing,
// the one notification that says so. While it's down nothing can send a card, so the window says it then.
internal sealed partial class AgentContext
{
    private readonly DateTime _runStarted = DateTime.Now;
    private bool _ownCrashesChecked, _windowsClosing;

    /// <summary>This install's agent program, as Windows names it in its crash records.</summary>
    private static string AgentPath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, RigsightPaths.AgentExe);

    /// <summary>Before the history is opened (a crash can come there too): the run before this one is judged, and this one begins.</summary>
    private void NoteRunStarted()
    {
        string dir = RigsightPaths.DataDir;
        var now = _runStarted;
        // The history is written every minute: its file's own time says until when the last run recorded.
        DateTime? lastSeen = null;
        foreach (var file in new[] { RigsightPaths.Database, RigsightPaths.Database + "-wal" })
            try
            {
                if (File.Exists(file) && File.GetLastWriteTime(file) is var t && (lastSeen is null || t > lastSeen)) lastSeen = t;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var runs = AgentRuns.Started(dir, now, System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "", last =>
            AgentRuns.Judge(last, now, AgentRuns.CrashTimes(last.Start, AgentPath), lastSeen, AgentRuns.PcStarted(now)));
        if (runs.Count > 1 && runs[^2] is { } before)
            Log.Write("agent", $"The run before this one: from {before.Start:yyyy-MM-dd HH:mm:ss} to {before.End:yyyy-MM-dd HH:mm:ss}, {before.How} (version {before.Version})");
    }

    /// <summary>The agent is closing, and who asked (<see cref="Quit"/>'s own words for the log).</summary>
    private static void NoteRunEnding(string why) =>
        AgentRuns.Ended(RigsightPaths.DataDir, DateTime.Now, why == "the tray menu" ? AgentEnd.Quit : why.StartsWith("a quit signal", StringComparison.Ordinal) ? AgentEnd.Update : AgentEnd.Restart);

    private void NoteRunEnding(AgentEnd how)
    {
        if (how == AgentEnd.WindowsClosing) _windowsClosing = true;
        AgentRuns.Ended(RigsightPaths.DataDir, DateTime.Now, how);
    }

    /// <summary>How long the agent must have run before it says it crashed: one that goes down again at once would say it over and over.</summary>
    private static readonly TimeSpan SayAfter = TimeSpan.FromMinutes(2);

    /// <summary>A crash it was back from within this is only said when it came again and again.</summary>
    internal static readonly TimeSpan ShortGap = TimeSpan.FromMinutes(5);

    /// <summary>Crashes in a row that are said even when each was back at once.</summary>
    internal const int SayFrom = 3;

    /// <summary>Sampler thread, each minute until it has run long enough: says once that it crashed, and what wasn't recorded.</summary>
    private void MaybeSayOwnCrashes()
    {
        var now = DateTime.Now;
        // Windows' shutdown was called off, and it goes on running.
        if (_windowsClosing && now - _runStarted > SayAfter) { _windowsClosing = false; AgentRuns.Resumed(RigsightPaths.DataDir); }
        if (_ownCrashesChecked || now - _runStarted < SayAfter) return;
        _ownCrashesChecked = true;
        var runs = AgentRuns.Read(RigsightPaths.DataDir);
        if (AgentRuns.Recent(runs, now, running: true, unsaid: true) is not { } crashes) return;
        var gap = AgentRuns.GapAfter(runs, crashes);
        if (!ShouldSay(crashes, gap))
        {
            Log.Write("agent", $"Crashed {crashes.Count} time(s) since {crashes.First:HH:mm}, back in {(gap is { } g ? (g.To - g.From).TotalSeconds : 0):0} s: not said");
            return;
        }
        var (title, body) = AgentWords.CrashedNotice(crashes, gap, AgentRuns.Lost(runs, crashes), now);
        AgentRuns.MarkSaid(RigsightPaths.DataDir);
        Notify(new Notice(NoticeKind.Agent, title, body, Page: "timeline", Arg: crashes.Last.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
        {
            Facts = new NoticeFacts { Why = _runStarted.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) },
        });
    }

    internal static bool ShouldSay(AgentCrashes crashes, (DateTime From, DateTime To)? gap) =>
        crashes.Count >= SayFrom || gap is { } g && g.To - g.From >= ShortGap;
}
