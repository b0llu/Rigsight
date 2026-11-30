using System.Diagnostics;
using System.Globalization;
using Rigsight.Agent.Storage;
using Rigsight.Core;
using Rigsight.Core.Protocol;

namespace Rigsight.Agent;

// What each drive reads and writes right now, for the Storage page (1.24): the app says when the page opens ("storage-page
// 0,1,2", the drives it shows) and closes; only while it's open are Windows' own counters read, once a second (no admin
// rights needed, no drive woken), and sent with the tick. A closed page costs nothing.
internal sealed partial class AgentContext
{
    /// <summary>How many apps a drive's hover names.</summary>
    private const int DiskAppsNowMax = 3;

    private volatile int[]? _storagePageDisks;
    private Dictionary<int, (long Read, long Write)>? _diskCountersBefore;
    private long _diskCountersAt;
    private DisksLive? _disksNow;

    /// <summary>The app opened the Storage page with these drives on it (their numbers in Windows), or closed it ("closed").</summary>
    private void OnStoragePage(string? arg)
    {
        var disks = ParseDisks(arg);
        if ((disks is null) != (_storagePageDisks is null))
            Log.Write("disk", disks is null ? "The Storage page closed" : $"The Storage page opened: reading what drive(s) {string.Join(", ", disks)} read and write each second");
        _storagePageDisks = disks;
    }

    /// <summary>The numbers in "0,1,2" (at most 64 drives); null for "closed" or nothing at all.</summary>
    internal static int[]? ParseDisks(string? arg)
    {
        if (arg is null or "closed") return null;
        return [.. arg.Split(',').Select(s => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : -1).Where(n => n is >= 0 and < 256).Distinct().Take(64)];
    }

    /// <summary>Sampler thread, once a second, while the page is open: each drive's speed since the last second, and its busiest apps.</summary>
    private void MeasureDisksNow(Dictionary<DiskIoKey, DiskCounts>? counts)
    {
        // The window closed without saying so (it crashed): no client is left, so the page isn't open either.
        if (_pipe.ClientCount == 0) _storagePageDisks = null;
        if (_storagePageDisks is not { } disks)
        {
            (_diskCountersBefore, _disksNow) = (null, null);
            return;
        }
        long at = Stopwatch.GetTimestamp();
        var now = DiskCounters.Each(disks);
        var (before, seconds) = (_diskCountersBefore, Stopwatch.GetElapsedTime(_diskCountersAt, at).TotalSeconds);
        (_diskCountersBefore, _diskCountersAt) = (now, at);
        _disksNow = null;
        if (before is null || seconds is < 0.2 or > 30) return;
        bool trace = _diskTrace is { Ended: false } && !_diskWatch.Stalled;
        var apps = trace && counts is { Count: > 0 } ? _tracker.DiskAppsNow(counts, _running, DiskAppsNowMax) : [];
        _disksNow = new DisksLive { Apps = trace, Drives = Speeds(before, now, seconds, apps) };
    }

    /// <summary>Two reads of the counters, as speeds; a drive in only one of them, or whose count started over, is left out.</summary>
    internal static List<DiskNow> Speeds(IReadOnlyDictionary<int, (long Read, long Write)> before, IReadOnlyDictionary<int, (long Read, long Write)> now, double seconds,
        IReadOnlyDictionary<int, List<(string Exe, string Name, string? Path, long Bytes)>> apps)
    {
        var list = new List<DiskNow>();
        foreach (var (disk, n) in now.OrderBy(d => d.Key))
        {
            if (!before.TryGetValue(disk, out var b) || n.Read < b.Read || n.Write < b.Write) continue;
            list.Add(new DiskNow
            {
                Number = disk,
                Read = (n.Read - b.Read) / seconds,
                Write = (n.Write - b.Write) / seconds,
                Apps = apps.TryGetValue(disk, out var a) ? [.. a.Select(x => new DiskAppNow { Exe = x.Exe, Name = x.Name, Path = x.Path, Bytes = x.Bytes / seconds })] : null,
            });
        }
        return list;
    }

    /// <summary>For the tick; null while the Storage page isn't open.</summary>
    private DisksLive? DisksNow() => _storagePageDisks is null ? null : _disksNow;
}
