using Rigsight.Core.Slow;

namespace Rigsight.Agent.Storage;

/// <summary>What Windows has counted for a drive since it started: its reads and writes, and the time they took in all (100 ns).</summary>
internal readonly record struct DriveTimes(uint Reads, uint Writes, long ReadTime, long WriteTime);

/// <summary>
/// Each drive's average answer time over each minute, from two reads of Windows' own counters (the same figures as
/// Performance Monitor's "Avg. Disk sec/Transfer"). The drives are by their numbers in Windows here.
/// </summary>
internal sealed class DriveAnswers
{
    private readonly Queue<DriveAnswer> _recent = new();
    private IReadOnlyDictionary<int, DriveTimes>? _before;
    private long _minute;

    /// <summary>The minute has changed since the last read (or nothing was read yet).</summary>
    public bool Due(long now) => _before is null || now / 60 * 60 != _minute;

    /// <summary>The drives changed: the next read starts over.</summary>
    public void Reset() => _before = null;

    /// <summary>Takes a new read and gives the minute that ended, a row for each drive that was used in it.</summary>
    public List<DriveAnswer> Read(long now, IReadOnlyDictionary<int, DriveTimes> times)
    {
        var (before, ended) = (_before, _minute);
        (_before, _minute) = (times, now / 60 * 60);
        // Only from one minute to the next: after a sleep or a stall the two reads are of many minutes.
        if (before is null || _minute - ended != 60) return [];
        var list = new List<DriveAnswer>();
        foreach (var (drive, t) in times.OrderBy(t => t.Key))
        {
            if (!before.TryGetValue(drive, out var b)) continue;
            // The counts are 32 bits and run over; the times don't, and go back only when a drive was taken out and put in.
            long n = (long)unchecked(t.Reads - b.Reads) + unchecked(t.Writes - b.Writes), took = t.ReadTime - b.ReadTime + t.WriteTime - b.WriteTime;
            if (n is <= 0 or > int.MaxValue || took < 0) continue;
            var a = new DriveAnswer(ended, drive, (int)n, (int)Math.Min(int.MaxValue, took / 10 / n));
            list.Add(a);
            _recent.Enqueue(a);
        }
        while (_recent.TryPeek(out var old) && old.Ts < ended - 600) _recent.Dequeue();
        return list;
    }

    /// <summary>The minutes from <paramref name="from"/> on (Unix seconds), of the last ten.</summary>
    public List<DriveAnswer> Recent(long from) => [.. _recent.Where(a => a.Ts >= from)];
}
