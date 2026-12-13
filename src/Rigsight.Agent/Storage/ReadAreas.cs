using System.Numerics;

namespace Rigsight.Agent.Storage;

/// <summary>
/// Which parts of each drive a process has read since it started, so a game's reads can be told apart: the first time, or
/// again in the same play (2026-12-13: CONTROL Resonant read 17.5 TB in 33 hours and the figure looked broken). One bit for
/// every 4 KB, kept in pieces of 16 MB made only where something was read: 100 GB of a game is about 4 MB. A process is
/// remembered from its very first read, before anyone can say whether it's a game (a game reads the most while it loads);
/// the sampler settles that within a second and everything else is dropped. Gone when the process ends.
/// Not thread-safe: the trace uses it under its own lock.
/// </summary>
internal sealed class ReadAreas
{
    private const int BlockShift = 12, PieceShift = 24, BlocksPerPiece = 1 << (PieceShift - BlockShift);

    /// <summary>The most pieces kept for all processes together: 512 GB of different places, about 18 MB of memory.</summary>
    internal const int MaxPieces = 32768;

    /// <summary>How many process lists a process may be missing from before it was ever in one (it may have just started).</summary>
    private const int MaxMissed = 3;

    private sealed class Seen
    {
        public readonly Dictionary<(int Disk, long Piece), ulong[]> Pieces = [];
        /// <summary>Not a game, or there was no room for more: nothing is remembered for it until it ends.</summary>
        public bool Skip;
        public string? Exe;
        public int Missed;
    }

    private readonly Dictionary<int, Seen> _byPid = [];
    private readonly int _max;

    public ReadAreas(int maxPieces = MaxPieces) => _max = maxPieces;

    /// <summary>Pieces in memory now.</summary>
    public int Pieces { get; private set; }
    /// <summary>Processes remembered now.</summary>
    public int Processes => _byPid.Values.Count(s => !s.Skip);
    /// <summary>Processes given up on because there was no room, since the start.</summary>
    public int GivenUp { get; private set; }

    /// <summary>
    /// One read of <paramref name="size"/> bytes at <paramref name="offset"/> on a drive. False when this process's reads
    /// aren't told apart (Windows' own, not a game, no room). Else <paramref name="first"/> is how many of the bytes this
    /// process hadn't read before; the rest it had.
    /// </summary>
    public bool Count(int pid, int disk, long offset, long size, out long first)
    {
        first = 0;
        if (pid <= 4 || offset < 0 || size <= 0) return false;
        if (!_byPid.TryGetValue(pid, out var seen)) _byPid[pid] = seen = new Seen();
        if (seen.Skip) return false;

        long block = offset >> BlockShift, last = (offset + size - 1) >> BlockShift, all = last - block + 1, fresh = 0;
        while (block <= last)
        {
            long piece = block >> (PieceShift - BlockShift);
            if (!seen.Pieces.TryGetValue((disk, piece), out var bits))
            {
                if (Pieces >= _max)
                {
                    Drop(seen);
                    GivenUp++;
                    return false;
                }
                seen.Pieces[(disk, piece)] = bits = new ulong[BlocksPerPiece / 64];
                Pieces++;
            }
            int from = (int)(block & (BlocksPerPiece - 1)), to = (int)Math.Min(BlocksPerPiece - 1, from + (last - block));
            fresh += Mark(bits, from, to);
            block += to - from + 1;
        }
        // A read that starts or ends inside a block counts for its share of the blocks it touched.
        first = fresh == all ? size : fresh == 0 ? 0 : (long)Math.Round(size * (double)fresh / all);
        return true;
    }

    /// <summary>Sets the bits from <paramref name="from"/> to <paramref name="to"/> (both in it); how many weren't set yet.</summary>
    private static int Mark(ulong[] bits, int from, int to)
    {
        int fresh = 0;
        for (int word = from >> 6; word <= to >> 6; word++)
        {
            ulong mask = ulong.MaxValue;
            if (word == from >> 6) mask &= ulong.MaxValue << (from & 63);
            if (word == to >> 6) mask &= ulong.MaxValue >> (63 - (to & 63));
            fresh += BitOperations.PopCount(mask & ~bits[word]);
            bits[word] |= mask;
        }
        return fresh;
    }

    /// <summary>These processes aren't games: what was remembered goes, and nothing more is until they end.</summary>
    public void NotGames(IEnumerable<int> pids)
    {
        foreach (int pid in pids)
            if (_byPid.TryGetValue(pid, out var seen) && !seen.Skip) Drop(seen);
    }

    /// <summary>The processes running now: the ones that have ended are forgotten, and a number used again starts afresh.</summary>
    public void KeepRunning(IReadOnlyDictionary<int, string> running)
    {
        List<int>? ended = null;
        foreach (var (pid, seen) in _byPid)
        {
            if (running.TryGetValue(pid, out var exe))
            {
                seen.Missed = 0;
                if (seen.Exe is null) { seen.Exe = exe; continue; }
                if (seen.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)) continue;
            }
            // Never in a list yet: it may have started since this one was made.
            else if (seen.Exe is null && ++seen.Missed < MaxMissed) continue;
            (ended ??= []).Add(pid);
        }
        if (ended is null) return;
        foreach (int pid in ended)
        {
            Pieces -= _byPid[pid].Pieces.Count;
            _byPid.Remove(pid);
        }
    }

    /// <summary>Starts again from nothing (tracking paused).</summary>
    public void Clear()
    {
        _byPid.Clear();
        Pieces = 0;
    }

    private void Drop(Seen seen)
    {
        Pieces -= seen.Pieces.Count;
        seen.Pieces.Clear();
        seen.Pieces.TrimExcess();
        seen.Skip = true;
    }
}
