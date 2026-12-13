using Rigsight.Core.Data;

namespace Rigsight.Core.Storage;

/// <summary>
/// How much a game read over a period (Storage's "What reads and writes the most", a game opened; approved mock-up
/// 2026-12-13): for each hour it was open, and how much of it was the same data again in the same play.
/// </summary>
/// <param name="PerHour">Bytes read for each hour open, on average; null when it was open for under <see cref="GameReads.LeastSeconds"/>.</param>
/// <param name="OpenSeconds">How long it was open while its reads were being recorded.</param>
/// <param name="First">Bytes read for the first time in a play, and <paramref name="Again"/> again in the same play; both null when none of it was told apart.</param>
/// <param name="Since">When telling them apart began, where the period holds reads from before that; null when it covers them all.</param>
public sealed record GameReading(double? PerHour, double OpenSeconds, long? First, long? Again, long? Since)
{
    public bool HasSplit => First is not null;
    /// <summary>Nothing to say under the game's name.</summary>
    public bool IsEmpty => PerHour is null && !HasSplit;
}

public static class GameReads
{
    /// <summary>Open for less than this, an hour's figure would be a guess.</summary>
    public const double LeastSeconds = 15 * 60;

    /// <summary>Reads from before they were told apart matter from this share of the period's on.</summary>
    private const double UntoldShare = 0.01;

    /// <summary>
    /// Each game's figures from the period's rows (per hour or per day, every drive), its plays and the times no reads
    /// were recorded. Only plays on days the game has a row for count as open: an agent without admin rights records plays
    /// and no reads, and those hours would thin the figure out.
    /// </summary>
    public static Dictionary<long, GameReading> Of(IReadOnlyList<DiskAppUse> rows, IEnumerable<SessionRow> sessions, IReadOnlyList<TraceGap> gaps, (long From, long To, bool ByHour) span)
    {
        // The last 24 hours are read from the first whole hour on (the local one: India's start at half past in UTC): a
        // play's part before it has no reads here either.
        var start = TimeUtil.FromUnix(span.From);
        long from = span.ByHour ? span.From + (3600 - start.Minute * 60 - start.Second) % 3600 : span.From;
        var open = new Dictionary<long, double>();
        var games = new HashSet<long>();
        var days = rows.Select(r => (r.App, TimeUtil.FromUnix(r.Ts).Date)).ToHashSet();
        foreach (var s in sessions.Where(s => s.IsGame))
        {
            games.Add(s.AppId);
            for (long at = Math.Max(s.Start, from), end = Math.Min(s.End, span.To); at < end;)
            {
                var day = TimeUtil.FromUnix(at).Date;
                long next = Math.Min(end, TimeUtil.ToUnix(day.AddDays(1)));
                if (next <= at) break;
                if (days.Contains((s.AppId, day)))
                    open[s.AppId] = open.GetValueOrDefault(s.AppId) + (next - at) - gaps.Sum(g => Math.Max(0, Math.Min(next, g.End) - Math.Max(at, g.Start)));
                at = next;
            }
        }

        var result = new Dictionary<long, GameReading>();
        foreach (var app in rows.GroupBy(r => r.App))
        {
            var told = app.Where(r => r.Split is not null).ToList();
            if (told.Count == 0 && !games.Contains(app.Key)) continue;
            long read = app.Sum(r => r.Read);
            double seconds = open.GetValueOrDefault(app.Key);
            double? perHour = seconds >= LeastSeconds && read > 0 ? read / (seconds / 3600) : null;
            GameReading g;
            if (told.Count == 0) g = new(perHour, seconds, null, null, null);
            else
            {
                long began = told.Min(r => r.Ts);
                // What was read before, and in the hour or day it began, without being told apart.
                long untold = app.Where(r => r.Ts <= began).Sum(r => r.Read - (r.Split is { } x ? x.First + x.Again : 0));
                g = new(perHour, seconds, told.Sum(r => r.Split!.Value.First), told.Sum(r => r.Split!.Value.Again), untold > read * UntoldShare ? began : null);
            }
            if (!g.IsEmpty) result[app.Key] = g;
        }
        return result;
    }
}
