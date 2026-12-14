using Rigsight.Core;

namespace Rigsight.Agent;

// Windows can drop a trace's events when it's very busy. The driver, frame and sound traces already leave such minutes out
// of what they conclude; what apps moved over the network and the drives is only added up, so there the log says that some
// went uncounted, and how many. Sampler thread.
internal sealed partial class AgentContext
{
    private long _netLostSeen, _diskLostSeen;

    /// <summary>Once a minute: whether Windows dropped any of the network's or the drives' events since the last look.</summary>
    private void CheckTraceLoss()
    {
        _netLostSeen = Note("network", _netTrace?.Lost ?? 0, _netLostSeen, "what each app sent and received");
        _diskLostSeen = Note("disk", _diskTrace?.Lost ?? 0, _diskLostSeen, "what each app read and wrote");
    }

    // A trace started again counts from nothing.
    private static long Note(string area, long lost, long seen, string what)
    {
        if (lost > seen) Log.Write(area, $"Windows dropped {lost - seen:N0} of the trace's events in the last minute ({lost:N0} since it started), so {what} reads a little low there");
        return lost;
    }
}
