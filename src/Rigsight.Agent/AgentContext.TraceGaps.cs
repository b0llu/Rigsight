using Rigsight.Agent.Network;
using Rigsight.Core;
using Rigsight.Core.Data;

namespace Rigsight.Agent;

// When what each app reads and writes, or uses of the internet, wasn't recorded (the user check's E36): from the last
// second the trace delivered anything to the first one it did again, kept in the history so no page shows a total that
// covers it as if it were whole. Sampler thread.
internal sealed partial class AgentContext
{
    private readonly TraceGapWatch _diskGap = new(), _netGap = new();

    /// <summary>Once a second: how much the trace has delivered; a gap that just ended is written.</summary>
    private void FollowGap(string kind, TraceGapWatch watch, long events)
    {
        if (watch.Second(TimeUtil.NowUnix(), events) is not { } ended) return;
        Log.Write(kind, $"Not recorded from {TimeUtil.FromUnix(ended.Start):HH:mm:ss} to {TimeUtil.FromUnix(ended.End):HH:mm:ss} ({ended.Seconds} s)");
        WriteGap(kind, ended);
    }

    /// <summary>Each minute, with what the trace watch decided: a trace gone quiet opens a gap; one going on is written as far as it has got.</summary>
    private void KeepGap(string kind, TraceGapWatch watch, TraceRemedy remedy)
    {
        try { _db.CutTraceGaps(TimeUtil.NowUnix()); }
        catch (Exception ex) { _errors.Failed("trace gap", ex); }
        if (remedy is TraceRemedy.Restart or TraceRemedy.ClearOthers or TraceRemedy.GiveUp) watch.Quiet();
        if (watch.Open is { } open) WriteGap(kind, open);
    }

    private void WriteGap(string kind, TraceGap gap)
    {
        try { _db.WriteTraceGap(kind, gap); }
        catch (Exception ex) { _errors.Failed("trace gap", ex); }
    }
}
