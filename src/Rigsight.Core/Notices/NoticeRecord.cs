namespace Rigsight.Core.Notices;

/// <summary>
/// When a notification may interrupt (the notifications round, 2026-11-07, from the research: interrupt only where missing
/// it costs something). <see cref="Problem"/>: shown at once, even in games, never held back by the daily limit.
/// <see cref="Worth"/>: worth knowing, shown when no game is in front. <see cref="Recap"/>: recaps and news.
/// <see cref="App"/>: RigSight's own (a new version, the overlay's notes): outside the limit, and the overlay's aren't kept.
/// </summary>
public enum NoticeLevel { Problem, Worth, Recap, App }

/// <summary>
/// A notification as the recent list keeps it (30 days). <see cref="Shown"/> false: held back (the daily limit, Do not
/// disturb), so it's only in the list. <see cref="Key"/> is what it was about ("fan-stopped|CPU Fan|2026-11-07"), so the
/// same thing isn't said twice.
/// </summary>
public sealed record NoticeRecord(DateTime Time, string Kind, NoticeLevel Level, string Title, string Body, string? Page, string? Arg,
    string? Icon, string? Key, bool Shown)
{
    public long Id { get; init; }

    /// <summary>Its own figures, for the bell's folded row and hover (1.24); null for most, and for those before 1.24.</summary>
    public NoticeFacts? Facts { get; init; }

    /// <summary>
    /// What it said is over (a fan turning again, the internet back), for the kinds that can be (see <see cref="NoticeWatch"/>).
    /// False while it's still so, or when nothing has looked.
    /// </summary>
    public bool IsOver { get; init; }
    /// <summary>When it was over; null with <see cref="IsOver"/>: RigSight wasn't running then, so not known.</summary>
    public DateTime? OverAt { get; init; }
    /// <summary>The agent looked within the last minute or so and it's still so; only true of an agent that runs now.</summary>
    public bool IsStill { get; init; }
}
