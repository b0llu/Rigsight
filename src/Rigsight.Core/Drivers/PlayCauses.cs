using Rigsight.Core.Data;
using Rigsight.Core.Games;

namespace Rigsight.Core.Drivers;

/// <summary>A play in which one part of the PC stood out at its stutters (see <see cref="StutterParts"/>).</summary>
/// <param name="Start">The play's start, Unix seconds (it opens on Games).</param>
public sealed record PlayCause(long App, long Start, StutterParts.Cause Cause)
{
    /// <summary>"During 6 stutters, your Ethernet adapter was using the CPU for much longer than usual."</summary>
    public string Sentence => Cause.Matched == 1
        ? Lang.T($"During 1 stutter, your {Cause.Part.Say} was using the CPU for much longer than usual.")
        : Lang.T($"During {Cause.Matched} stutters, your {Cause.Part.Say} was using the CPU for much longer than usual.");

    /// <summary>"6 of 41 stutters".</summary>
    public string Share => Lang.T($"{Cause.Matched} of {Cause.Total} stutters");
}

/// <summary>
/// The plays of a period where a driver stood out at stutters (1.24, the user check G09): what Latency lists for In games,
/// where it used to answer about the time outside them. The same rule as a play's own chart on Games, so the two agree.
/// </summary>
public static class PlayCauses
{
    /// <summary>The plays that began in [from, to) (Unix seconds), newest first.</summary>
    /// <param name="stops">Where a play ends though the game was soon back (its crash, the PC off), as Games joins plays.</param>
    public static List<PlayCause> Read(RigsightDb db, long from, long to, IEnumerable<long> games, IReadOnlyList<long> stops)
    {
        var found = new List<PlayCause>();
        foreach (long app in games)
        {
            // No stutters in the period at all: nothing to look at (most games, most weeks).
            if (db.GetStutters(app, from * 1000, (to + 60) * 1000).Count < StutterParts.AtLeast) continue;
            var sessions = db.GetAppSessions(app).OrderBy(s => s.Start).ToList();
            foreach (var (start, end, _, _) in GameHistory.Join(sessions, stops))
            {
                if (start < from || start >= to) continue;
                var stutters = db.GetStutters(app, start * 1000, (end + 60) * 1000);
                if (StutterParts.Find(db, stutters, start, end + 60) is { } cause) found.Add(new PlayCause(app, start, cause));
            }
        }
        return [.. found.OrderByDescending(p => p.Start)];
    }
}
