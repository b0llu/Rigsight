namespace Rigsight.Core.Stability;

/// <summary>Something Windows logged about the PC's power: it started, it had gone down without shutting down, it went to sleep or woke.</summary>
public enum PowerEventKind
{
    /// <summary>Windows started (after a shutdown, a restart, or going down some other way).</summary>
    Started,
    /// <summary>Logged at a start: the PC had gone down without shutting down (power lost, held power button, a hang).</summary>
    ShutOff,
    /// <summary>Logged at a start: Windows had crashed (a blue screen).</summary>
    Crashed,
    Sleep,
    Wake,
}

public sealed record PowerEvent(DateTime Time, PowerEventKind Kind);

/// <summary>Why a stretch of history has nothing recorded, as far as Windows' own log says.</summary>
public enum GapReason
{
    /// <summary>Windows' log doesn't say (it doesn't reach back that far, or couldn't be read).</summary>
    Unknown,
    /// <summary>The PC was shut down (or restarted) and started again.</summary>
    Off,
    /// <summary>The PC went down without shutting down, and was off until it was started again.</summary>
    ShutOff,
    /// <summary>Windows crashed (a blue screen), and the PC was down until it started again.</summary>
    Crashed,
    Asleep,
    /// <summary>The PC was on the whole time: nothing was recording.</summary>
    NotRunning,
}

/// <summary>A stretch with nothing recorded, its ends to the minute, and why.</summary>
public sealed record RecordGap(DateTime From, DateTime To, GapReason Reason)
{
    /// <summary>The PC went down on its own: its power was lost, or Windows crashed.</summary>
    public bool IsSudden => Reason is GapReason.ShutOff or GapReason.Crashed;
}

public static class PowerLog
{
    /// <summary>How far outside a gap known to the minute an event still belongs to it.</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromMinutes(2);

    /// <summary>Each of the record's gaps (Unix seconds) with why.</summary>
    public static List<RecordGap> Gaps(IEnumerable<(long From, long To)> gaps, IReadOnlyList<PowerEvent>? events) =>
        [.. gaps.Select(g => (From: Data.TimeUtil.FromUnix(g.From), To: Data.TimeUtil.FromUnix(g.To))).Select(g => new RecordGap(g.From, g.To, Reason(g.From, g.To, events, Margin)))];

    /// <summary>
    /// Why nothing was recorded from <paramref name="from"/> to <paramref name="to"/>, from what Windows logged in and
    /// around that time (<paramref name="events"/>, oldest first). A start with "it had gone down without shutting
    /// down" beside it is that; a plain start is the PC having been off; sleep or a wake with no start is sleep; and
    /// with none of those, on a log that reaches back before the gap, the PC ran throughout and nothing was recording.
    /// </summary>
    /// <param name="margin">How far outside the gap an event still belongs to it: the gap's ends are whole minutes (or
    /// hours), and Windows writes "it had gone down" some seconds after the start.</param>
    public static GapReason Reason(DateTime from, DateTime to, IReadOnlyList<PowerEvent>? events, TimeSpan margin)
    {
        if (events is null || events.Count == 0) return GapReason.Unknown;
        var inside = events.Where(e => e.Time >= from - margin && e.Time <= to + margin).ToList();
        // How it went down is logged beside the start after it. A later start's is another time it went down: a normal
        // shutdown of three days was called sudden for one that came hours after it was on again (the user, 2026-11-30).
        var started = inside.FirstOrDefault(e => e.Kind == PowerEventKind.Started);
        bool Down(PowerEventKind kind) => inside.Any(e => e.Kind == kind && (started is null || (e.Time - started.Time).Duration() <= TimeSpan.FromMinutes(5)));
        if (Down(PowerEventKind.Crashed)) return GapReason.Crashed;
        if (Down(PowerEventKind.ShutOff)) return GapReason.ShutOff;
        if (started is not null) return GapReason.Off;
        if (inside.Any(e => e.Kind is PowerEventKind.Sleep or PowerEventKind.Wake)) return GapReason.Asleep;
        // Nothing about power in it. That means "on throughout" only if the log goes back past it.
        return events[0].Time < from - margin ? GapReason.NotRunning : GapReason.Unknown;
    }

    /// <summary>The reason in the words the chart shows (null: not known, nothing to add to "Not recorded").</summary>
    public static string? Words(GapReason reason) => reason switch
    {
        GapReason.Off => Lang.T("PC was off"),
        GapReason.ShutOff => Lang.T("PC shut off suddenly"),
        GapReason.Crashed => Lang.T("Windows crashed"),
        GapReason.Asleep => Lang.T("PC was asleep"),
        GapReason.NotRunning => Wording.NotRecorded, // on, and nothing recording: said as every other gap is
        _ => null,
    };
}
