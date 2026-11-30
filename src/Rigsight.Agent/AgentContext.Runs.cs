using Rigsight.Core;
using Rigsight.Core.Stability;

namespace Rigsight.Agent;

// The agent's own starts and stops (1.24.0, see RigsightDb.AgentRuns): what Changes says about a gap in the recording.
internal sealed partial class AgentContext
{
    /// <summary>Who asked the agent to close (see <see cref="AgentStop"/>), kept with the run as the database closes.</summary>
    private volatile string _stopWhy = AgentStop.Restart;

    /// <summary>This run begins: when, which version, and when Windows started (one that never closed may have gone down with the PC).</summary>
    private void BeginRun()
    {
        try
        {
            var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
            _db.BeginAgentRun(DateTime.Now, version, DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64));
        }
        catch (Exception ex)
        {
            Log.Error("agent", ex); // a run not noted is only a line missing
        }
    }
}
