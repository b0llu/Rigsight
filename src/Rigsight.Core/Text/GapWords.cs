using Rigsight.Core.Data;

namespace Rigsight.Core;

/// <summary>A list's line on what wasn't recorded in it: the part said strongly, the rest, and each gap for the hover (none with one gap).</summary>
public sealed record GapLine(string Lead, string Rest, IReadOnlyList<string> Each)
{
    public string Text => Lead + Rest;
}

/// <summary>
/// The stretches what each app reads, writes or uses of the internet wasn't recorded (<see cref="TraceGap"/>), in words:
/// "Not recorded for 2h 10m on Thursday, from 3:10 PM." One wording for every list and total that covers one.
/// </summary>
public static class GapWords
{
    /// <summary>A gap written this recently is still going on (it's written again each minute).</summary>
    public const int OngoingSeconds = 150;
    /// <summary>Under a minute isn't worth a word.</summary>
    public const int LeastSeconds = 60;
    /// <summary>Gaps this close are one (the trace came back for a moment).</summary>
    private const int JoinSeconds = 120;

    public static bool Ongoing(TraceGap gap, DateTime now) => TimeUtil.ToUnix(now) - gap.End < OngoingSeconds;

    /// <summary>
    /// The gaps without those that end later than now: they are from before the clock was set back, and cut to now they'd
    /// read as still going on with everything recorded.
    /// </summary>
    public static IEnumerable<TraceGap> Known(IEnumerable<TraceGap> gaps, long now) => gaps.Where(g => g.End - now < OngoingSeconds);

    /// <summary>The gaps cut to [from, to), ones that all but touch joined, what's under a minute left out; oldest first.</summary>
    public static List<TraceGap> Within(IEnumerable<TraceGap> gaps, long from, long to)
    {
        var list = new List<TraceGap>();
        foreach (var g in gaps.Select(g => new TraceGap(Math.Max(g.Start, from), Math.Min(g.End, to))).Where(g => g.Seconds > 0).OrderBy(g => g.Start))
        {
            if (list.Count > 0 && g.Start - list[^1].End <= JoinSeconds) list[^1] = new(list[^1].Start, Math.Max(list[^1].End, g.End));
            else list.Add(g);
        }
        list.RemoveAll(g => g.Seconds < LeastSeconds);
        return list;
    }

    /// <summary>The line over a list that covers these gaps; null with none.</summary>
    public static GapLine? Line(IReadOnlyList<TraceGap> gaps, DateTime now)
    {
        if (gaps.Count == 0) return null;
        var last = gaps[^1];
        IReadOnlyList<string> each = gaps.Count == 1 ? [] : [.. gaps.Select(g => Each(g, now))];
        if (Ongoing(last, now))
            return Split(Lang.T($"**Not recorded since {Since(TimeUtil.FromUnix(last.Start), now)}**, when Windows stopped passing it on. Restarting your PC should bring it back."), each);
        if (gaps.Count > 1)
            return Split(Lang.T($"**Not recorded for {Units.Duration(gaps.Sum(g => g.Seconds))} in all**, at {gaps.Count} different times. These totals leave that time out."), each);
        var at = TimeUtil.FromUnix(last.Start);
        string clock = TimeText.Time(at), lasted = Units.Duration(last.Seconds);
        return Split((now.Date - at.Date).Days switch
        {
            0 => Lang.T($"**Not recorded for {lasted}** today, from {clock}. These totals leave that time out."),
            1 => Lang.T($"**Not recorded for {lasted}** yesterday, from {clock}. These totals leave that time out."),
            < 7 => Lang.T($"**Not recorded for {lasted}** on {at:dddd}, from {clock}. These totals leave that time out."),
            _ => Lang.T($"**Not recorded for {lasted}** on {TimeText.At(at, "d MMM")}, from {clock}. These totals leave that time out."),
        }, each);
    }

    /// <summary>The strong part (between the **) and the rest; whole sentences, so another language can order them its own way.</summary>
    private static GapLine Split(string text, IReadOnlyList<string> each)
    {
        int end = text.LastIndexOf("**", StringComparison.Ordinal);
        return end < 2 ? new(text, "", each) : new(text[..end].Replace("**", ""), text[(end + 2)..], each);
    }

    /// <summary>"3:10 PM", "11:40 PM yesterday", "3:10 PM on Thursday", "3:10 PM on 12 Nov".</summary>
    public static string Since(DateTime at, DateTime now)
    {
        string clock = TimeText.Time(at);
        return (now.Date - at.Date).Days switch
        {
            <= 0 => clock,
            1 => Lang.T($"{clock} yesterday"),
            < 7 => Lang.T($"{clock} on {at:dddd}"),
            _ => Lang.T($"{clock} on {TimeText.At(at, "d MMM")}"),
        };
    }

    private static string Each(TraceGap g, DateTime now)
    {
        DateTime a = TimeUtil.FromUnix(g.Start), b = TimeUtil.FromUnix(g.End);
        if (Ongoing(g, now)) return Lang.T($"Since {Since(a, now)}");
        string day = a.Date == now.Date ? "" : TimeText.At(a, "ddd d MMM") + ", ";
        return $"{day}{TimeText.Time(a)} – {TimeText.Time(b)} · {Units.Duration(g.Seconds)}";
    }
}
