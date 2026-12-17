using System.Buffers.Binary;

namespace Rigsight.Core.Games;

/// <summary>
/// How long a stretch of frames took, kept as counts of frame times in narrow bands (each 5% longer than the one
/// before, 1 ms to past 400 ms), so any stretch's true 1% and 0.1% lows can be had by adding minutes together (the
/// person's ask, 2026-10-25: "track every frame's FPS, not just the average"). The 1% low before this was an average of
/// RivaTuner's own lows over the last 1,024 frames, which smoothed a stutter away. About 60 bytes a minute.
/// </summary>
public sealed class FrameSpread
{
    public const int Bands = 128;
    private const double First = 1000, Step = 1.05;
    private static readonly double[] Edges = [.. Enumerable.Range(0, Bands + 1).Select(i => First * Math.Pow(Step, i))];

    private readonly int[] _counts = new int[Bands];

    /// <summary>Frames in it.</summary>
    public long Frames { get; private set; }
    /// <summary>All their times added up, in microseconds.</summary>
    public long TotalUs { get; private set; }

    public bool IsEmpty => Frames == 0;

    public void Add(uint us)
    {
        if (us == 0) return;
        _counts[Band(us)]++;
        Frames++;
        TotalUs += us;
    }

    public void Add(FrameSpread other)
    {
        for (int i = 0; i < Bands; i++) _counts[i] += other._counts[i];
        Frames += other.Frames;
        TotalUs += other.TotalUs;
    }

    private static int Band(uint us)
    {
        if (us <= First) return 0;
        int b = (int)(Math.Log(us / First) / Math.Log(Step));
        return Math.Clamp(b, 0, Bands - 1);
    }

    /// <summary>The average frames a second: frames over the time they took.</summary>
    public double? Fps => Frames > 0 && TotalUs > 0 ? Frames * 1_000_000.0 / TotalUs : null;

    /// <summary>
    /// The frame rate the slowest <paramref name="share"/> of frames ran at (0.01: the 1% low): the frame time that
    /// many frames are as slow as or slower, read inside its band. Null with too few frames to say (100 for the 1% low,
    /// 1,000 for the 0.1%).
    /// </summary>
    public double? Low(double share)
    {
        if (Frames < Math.Ceiling(1 / share)) return null;
        double slow = Frames * share, seen = 0;
        for (int i = Bands - 1; i >= 0; i--)
        {
            if (_counts[i] == 0) continue;
            if (seen + _counts[i] >= slow)
            {
                // Where in the band, from its fast edge to its slow one, the slowest share ends.
                double into = (slow - seen) / _counts[i];
                double us = Edges[i + 1] * Math.Pow(Edges[i] / Edges[i + 1], into);
                return 1_000_000.0 / us;
            }
            seen += _counts[i];
        }
        return null;
    }

    public double? Low1 => Low(0.01);
    public double? Low01 => Low(0.001);

    /// <summary>Kept in the history: the time in all, then each band that has frames, its number and how many.</summary>
    public byte[] ToBytes()
    {
        var bytes = new List<byte>(64);
        Span<byte> eight = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(eight, TotalUs);
        bytes.AddRange(eight.ToArray());
        for (int i = 0; i < Bands; i++)
        {
            if (_counts[i] == 0) continue;
            bytes.Add((byte)i);
            // How many, 7 bits at a time.
            uint n = (uint)_counts[i];
            while (n >= 0x80) { bytes.Add((byte)(n | 0x80)); n >>= 7; }
            bytes.Add((byte)n);
        }
        return [.. bytes];
    }

    public static FrameSpread FromBytes(ReadOnlySpan<byte> bytes)
    {
        var spread = new FrameSpread();
        if (bytes.Length < 8) return spread;
        spread.TotalUs = BinaryPrimitives.ReadInt64LittleEndian(bytes);
        int at = 8;
        while (at < bytes.Length)
        {
            int band = bytes[at++];
            uint n = 0;
            for (int shift = 0; at < bytes.Length; shift += 7)
            {
                byte b = bytes[at++];
                n |= (uint)(b & 0x7F) << shift;
                if (b < 0x80) break;
            }
            if (band < Bands) { spread._counts[band] += (int)n; spread.Frames += n; }
        }
        return spread;
    }
}

/// <summary>A stutter: one frame that took far longer than the frames just before it, and when.</summary>
/// <param name="AtMs">When the frame ended (Unix milliseconds).</param>
/// <param name="Ms">How long it took.</param>
/// <param name="UsualMs">How long the frames before it took (their middle one).</param>
/// <param name="Drv">The driver whose long bursts (<see cref="Drivers.DriverRules.LongUs"/> or more) fell inside the frame, most of them, if any (driver activity, issue #15);
/// since 1.24.0, with no long burst in it, the driver with the longest call inside the frame, however short.</param>
/// <param name="DrvUs">How much of that driver's own time fell inside the frame, µs.</param>
/// <param name="Snap">What the PC was doing in the seconds around it (1.23.0, see <see cref="StutterSnaps"/>); null before then, or with nothing read near it.</param>
public sealed record Stutter(long AtMs, double Ms, double UsualMs, string? Drv = null, int DrvUs = 0, StutterSnap? Snap = null);

/// <summary>
/// Finds stutters in a game's frames as they come: a frame at least 2.5 times as long as the middle of the 30 frames
/// before it, and at least 8 ms longer than it. Nothing is found while the game runs under 20 fps on the whole (a loading
/// screen), or right after frames were missed. A frame of 2 seconds or more is a pause (almost always loading): it is
/// counted in <see cref="Pauses"/>, never as a stutter, and the frames before it no longer count.
/// </summary>
/// <remarks>
/// Rule 2, from 1.29.0 (issue #20, 10a). Rule 1 also wanted the frame to be 20 ms or more, which left out most of the
/// hitches a 144 fps or faster game has: replaying the kept frames on the developer's PC, Slay the Spire 2 had 40,687
/// frames at 2.5 times usual and 8 ms longer under 20 ms against 16,061 counted. Plays recorded before the change keep
/// what rule 1 found (see <see cref="RuleSinceKey"/>).
/// </remarks>
public sealed class StutterFinder
{
    public const double Times = 2.5, ExtraMs = 8, LoadingMs = 50, PauseMs = 2000;
    /// <summary>
    /// A stutter that stands out (2026-12-17, approved canvas): its frame took this long or longer. Counted apart, never as
    /// another rule: of 35,731 stutters in a month of Dota 2 at 210 fps, 1,489 were this long (on the developer's PC).
    /// </summary>
    public const double LongMs = 50;
    /// <summary>Rule 1's floor, said where an old play shows how it was counted.</summary>
    public const double OldAtLeastMs = 20;
    /// <summary>The meta key holding when rule 2 began on this PC (Unix seconds): plays before it were counted by rule 1.</summary>
    public const string RuleSinceKey = "stutter-rule-2-since";
    /// <summary>
    /// Slow frames this close together are one stutter, kept as its longest frame: a hitch often takes several frames, and
    /// counting each made one hitch read as several (on the developer's PC, 142,579 slow frames were 98,445 stutters).
    /// </summary>
    public const double JoinMs = 100;
    /// <summary>The meta key saying the stutters kept before were joined the same way (see <see cref="Data.RigsightDb.JoinStutters"/>).</summary>
    public const string JoinedKey = "stutters-joined";
    public const int Window = 30;
    private readonly Queue<uint> _recent = new();
    private readonly uint[] _sorted = new uint[Window];
    private double _slowEnd = double.NegativeInfinity; // when the last slow frame ended (Unix ms)
    private bool _kept;                                // that stutter is the last one in the caller's list

    /// <summary>Frames of 2 seconds or more seen since this was made (they reset the window, see the class).</summary>
    public int Pauses { get; private set; }

    /// <summary>Rule 2 for one frame (ms) against its usual (ms).</summary>
    public static bool IsStutter(double ms, double usual) => usual <= LoadingMs && ms < PauseMs && ms >= Times * usual && ms - usual >= ExtraMs;

    /// <summary>Frames were missed (the game left the front, RivaTuner's list ran over): the frames before don't count.</summary>
    public void Reset()
    {
        _recent.Clear();
        _slowEnd = double.NegativeInfinity;
    }

    /// <summary>
    /// Frames in the order they came, the last one ending at <paramref name="endMs"/>: the stutters among them, each
    /// with the time it ended.
    /// </summary>
    public List<Stutter> Feed(ReadOnlySpan<uint> frames, long endMs)
    {
        var found = new List<Stutter>();
        Feed(frames, endMs, found);
        return found;
    }

    /// <summary>
    /// The same, added to <paramref name="into"/> (the minute's, at most <paramref name="most"/>): a slow frame within
    /// <see cref="JoinMs"/> of the last one is the same stutter, which then keeps the longer of the two.
    /// </summary>
    public void Feed(ReadOnlySpan<uint> frames, long endMs, List<Stutter> into, int most = int.MaxValue)
    {
        // The end of each frame, counted back from the last one.
        long total = 0;
        foreach (var f in frames) total += f;
        double at = endMs - total / 1000.0;
        foreach (var us in frames)
        {
            at += us / 1000.0;
            if (us >= PauseMs * 1000)
            {
                Pauses++;
                _recent.Clear();
                continue;
            }
            if (_recent.Count == Window)
            {
                _recent.CopyTo(_sorted, 0);
                Array.Sort(_sorted);
                double usual = (_sorted[Window / 2 - 1] + _sorted[Window / 2]) / 2000.0, ms = us / 1000.0;
                if (IsStutter(ms, usual))
                {
                    bool same = at - ms - _slowEnd <= JoinMs;
                    _slowEnd = at;
                    var stutter = new Stutter((long)Math.Round(at), ms, usual);
                    if (same)
                    {
                        // A minute that has just begun has an empty list: the stutter is already in the one before.
                        if (_kept && into.Count > 0 && into[^1].Ms < ms) into[^1] = stutter;
                    }
                    else if (_kept = into.Count < most) into.Add(stutter);
                }
                _recent.Dequeue();
            }
            _recent.Enqueue(us);
        }
    }
}
