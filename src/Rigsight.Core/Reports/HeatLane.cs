using Rigsight.Core.Data;

namespace Rigsight.Core.Reports;

/// <summary>A stretch of the lane under the temperature chart (Unix milliseconds): the app in front all through it.</summary>
public sealed record LaneStretch(long From, long To, long App, string Name, string? Path, bool IsGame);

/// <summary>A point of the lane's loads (its middle, Unix milliseconds); a load is NaN where it wasn't read.</summary>
public readonly record struct LaneLoad(long At, double Cpu, double Gpu);

/// <summary>
/// What was happening under the temperature chart (1.24, approved mock-up, the user check's L06 and R08): the app in front
/// minute by minute (hour by hour, or day by day, where the chart's points are), and the CPU's and the GPU's load. From
/// the minutes the chart has already read. Where nothing was in front there is no stretch.
/// </summary>
public static class HeatLane
{
    /// <summary>On the longer ranges an app counts as an hour's (a day's) with this many minutes in front, else nothing was.</summary>
    public const int LeastMinutes = 10;

    public static List<LaneStretch> Fronts(IReadOnlyList<SystemMinute> minutes, int stepSeconds, IReadOnlyDictionary<long, (string Name, string? Path, bool IsGame)> apps)
    {
        var list = new List<LaneStretch>();
        foreach (var m in minutes)
        {
            if (m.FgApp is not long id || m.ActiveSec <= 0 || !apps.TryGetValue(id, out var app)) continue;
            long from = m.Ts * 1000, to = from + stepSeconds * 1000L;
            // The same app right after (or one minute missed): the same stretch.
            if (list.Count > 0 && list[^1].App == id && from - list[^1].To <= stepSeconds * 1000L) list[^1] = list[^1] with { To = to };
            else list.Add(new LaneStretch(from, to, id, app.Name, app.Path, app.IsGame));
        }
        return list;
    }

    public static List<LaneLoad> Loads(IReadOnlyList<SystemMinute> minutes, int stepSeconds)
    {
        var list = new List<LaneLoad>(minutes.Count);
        long before = 0;
        foreach (var m in minutes)
        {
            long at = m.Ts * 1000 + stepSeconds * 500L;
            // Not recorded in between: a break in the line.
            if (before != 0 && at - before > stepSeconds * 2500L) list.Add(new LaneLoad(before + stepSeconds * 1000L, double.NaN, double.NaN));
            list.Add(new LaneLoad(at, m.CpuLoad ?? double.NaN, m.GpuLoad ?? double.NaN));
            before = at;
        }
        return list;
    }

    /// <summary>A chart hour's (day's) app in front, put on its row as a minute has it (see <see cref="RigsightDb.GetLaneFronts"/>).</summary>
    public static void FillFront(IEnumerable<SystemMinute> rows, IReadOnlyDictionary<long, (long App, int Minutes)> front)
    {
        foreach (var m in rows)
            if (front.TryGetValue(m.Ts, out var top) && top.Minutes >= LeastMinutes) (m.FgApp, m.ActiveSec) = (top.App, 60);
    }
}
