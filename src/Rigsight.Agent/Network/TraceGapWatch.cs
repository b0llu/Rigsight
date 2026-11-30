using Rigsight.Core.Data;

namespace Rigsight.Agent.Network;

/// <summary>
/// From when to when a trace delivered nothing (the user check's E36): <see cref="TraceWatch"/> says that it has gone
/// quiet, this says since when. Fed once a second with the trace's event count; a remedy of TraceWatch opens the gap at
/// the last second anything came in, and the next event closes it. The seconds the PC slept aren't part of it: nothing
/// was read or written then. Sampler thread.
/// </summary>
internal sealed class TraceGapWatch
{
    /// <summary>The sampler not heard from for this long: the PC slept (or was busy far past what a gap is worth).</summary>
    public const int SleptSeconds = 60;

    private long _last, _heardAt, _events;
    private long? _open;

    /// <summary>The gap going on now, as far as it has got; null while the trace delivers.</summary>
    public TraceGap? Open => _open is long start && _last > start ? new TraceGap(start, _last) : null;

    /// <summary>Unix seconds the gap going on now started; null while the trace delivers.</summary>
    public long? Since => _open;

    /// <summary>
    /// One second: how many events the trace has delivered since it started (0 with no trace). Returns a gap that just
    /// ended (the trace delivers again, or the PC slept through a part of it), to be written.
    /// </summary>
    public TraceGap? Second(long now, long events)
    {
        TraceGap? ended = null;
        if (_last == 0) _heardAt = now;
        else if (now - _last > SleptSeconds)
        {
            // Asleep: what was open ends where the PC went to sleep, and starts again from waking until something comes in.
            ended = Open;
            _heardAt = now;
            if (_open is not null) _open = now;
        }
        else if (_last - now > SleptSeconds)
        {
            // The clock was set back: what was open is on record up to then, and goes on from the new time.
            _heardAt = now;
            if (_open is not null) _open = now;
        }
        _last = now;
        // A trace started again counts from nothing.
        if (events < _events) _events = 0;
        bool heard = events > _events;
        _events = events;
        if (!heard) return ended;
        ended ??= Open;
        _open = null;
        _heardAt = now;
        return ended;
    }

    /// <summary>The trace has gone quiet though it shouldn't have: not recorded since the last second anything came in.</summary>
    public void Quiet() => _open ??= _heardAt;
}
