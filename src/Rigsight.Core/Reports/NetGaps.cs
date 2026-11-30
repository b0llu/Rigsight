using Rigsight.Core.Data;
using Rigsight.Core.Stability;

namespace Rigsight.Core.Reports;

/// <summary>
/// A stretch of an hourly chart with nothing recorded, and why (1.24, the user check's E30: gaps under 15 minutes couldn't
/// be seen): the PC off or asleep, the background agent not running, or Windows not passing the internet use on
/// (<see cref="Stalled"/>).
/// </summary>
public sealed record NetGap(DateTime Start, DateTime End, GapReason Why, bool Stalled = false)
{
    /// <summary>Shorter than this it doesn't show as an empty cell of the internet strip: it's marked there instead.</summary>
    public const int ShortMinutes = 15;

    public double Minutes => TimeUtil.Between(Start, End).TotalMinutes;
    public bool IsShort => Minutes < ShortMinutes;

    /// <summary>What it was, as a sentence of its own; nothing where Windows' log doesn't say.</summary>
    public string Reason => Stalled ? Lang.T("Windows stopped passing on the internet use.") : Why switch
    {
        GapReason.Off => Lang.T("The PC was off."),
        GapReason.ShutOff => Lang.T("The PC shut off suddenly."),
        GapReason.Crashed => Lang.T("Windows crashed."),
        GapReason.Asleep => Lang.T("The PC was asleep."),
        GapReason.NotRunning => Lang.T("RigSight's background agent wasn't running."),
        _ => "",
    };

    /// <summary>"Not recorded for 6m, from 2:12 PM. The PC was asleep." The part of it inside an hour that's shown.</summary>
    public string Words(DateTime from, DateTime to)
    {
        var (a, b) = (Start < from ? from : Start, End > to ? to : End);
        string said = Lang.T($"Not recorded for {Units.Duration(TimeUtil.Between(a, b).TotalSeconds)}, from {TimeText.Time(a)}.");
        return Reason is { Length: > 0 } why ? said + " " + why : said;
    }
}

public static class NetGaps
{
    /// <summary>
    /// The gaps from <paramref name="from"/> to <paramref name="to"/>: the minutes missing between two recorded ones (the
    /// PC's own record, <paramref name="minutes"/>, in order), each with why, and the stretches the internet's record stopped.
    /// The time before the first minute and after the last is nobody's gap here.
    /// </summary>
    /// <param name="runs">The background agent's own runs, oldest first: in the middle of one it was running, whatever isn't there.</param>
    public static List<NetGap> Between(IReadOnlyList<long> minutes, IReadOnlyList<TraceGap> stalled, DateTime from, DateTime to, IReadOnlyList<PowerEvent>? power,
        IReadOnlyList<AgentRun>? runs = null)
    {
        // Running as the gap began, and the minute that ended it was the same run's (the next hadn't started): the minutes
        // couldn't be saved (a busy database, a full drive), and nothing here says which.
        bool Ran(DateTime a, DateTime b) => runs?.LastOrDefault(r => r.Start <= a) is { } run && (run.Stop is not { } stop || stop >= b)
            && (runs.FirstOrDefault(r => r.Start > a) is not { } next || next.Start >= b.AddMinutes(1));
        var list = new List<NetGap>();
        for (int i = 1; i < minutes.Count; i++)
        {
            if (minutes[i] - minutes[i - 1] <= 60) continue;
            DateTime a = TimeUtil.FromUnix(minutes[i - 1] + 60), b = TimeUtil.FromUnix(minutes[i]);
            if (b <= from || a >= to) continue;
            var why = PowerLog.Reason(a, b, power, TimeSpan.FromMinutes(2));
            list.Add(new(a, b, why == GapReason.NotRunning && Ran(a, b) ? GapReason.Unknown : why));
        }
        foreach (var g in GapWords.Within(stalled, TimeUtil.ToUnix(from), TimeUtil.ToUnix(to)))
            list.Add(new(TimeUtil.FromUnix(g.Start), TimeUtil.FromUnix(g.End), GapReason.Unknown, Stalled: true));
        return [.. list.OrderBy(g => g.Start)];
    }
}
