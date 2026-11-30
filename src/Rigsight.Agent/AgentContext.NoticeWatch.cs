using Rigsight.Agent.Native;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Notices;
using Rigsight.Core.Protocol;

namespace Rigsight.Agent;

// Whether what the bell's notifications said is still so (1.24, see NoticeWatch): looked at once a minute while any is open,
// and kept with each, so the bell says "Still stopped now" or "Back under your limit since 8:51 PM". Sampler thread.
internal sealed partial class AgentContext
{
    private List<NoticeRecord>? _openNotices;
    // Found over once, waiting for the next look to agree (a temperature swings around its limit), and since when.
    private readonly Dictionary<long, DateTime> _overOnce = [];

    /// <summary>A notification was kept: watched from now on, when what it says can last.</summary>
    private void WatchNotice(NoticeRecord n)
    {
        if (_openNotices is { } open && NoticeWatch.CanLast(n)) open.Add(n); // not read yet: the first look reads it with the rest
    }

    private List<NoticeRecord> LoadOpenNotices() =>
        [.. _db.GetNotices(TimeUtil.ToUnix(DateTime.Now - RigsightDb.NoticesKept)).Where(n => NoticeWatch.CanLast(n) && !n.IsOver)];

    private void WatchNotices()
    {
        if (!_sensorsReady) return;
        var open = _openNotices ??= LoadOpenNotices();
        if (open.Count == 0) return;
        var now = DateTime.Now;
        var readings = NoticeReadingsNow(open);
        bool changed = false;
        for (int i = open.Count - 1; i >= 0; i--)
        {
            var n = open[i];
            switch (NoticeWatch.StillSo(n, readings))
            {
                case true:
                    _overOnce.Remove(n.Id);
                    if (n.IsStill) break;
                    _db.MarkNoticeStill(n.Id);
                    open[i] = n with { IsStill = true };
                    changed = true;
                    break;
                case false:
                    // Over at this look; said once the next one agrees. From before this start, when it was over isn't known.
                    if (!_overOnce.TryGetValue(n.Id, out var since)) { _overOnce[n.Id] = now; break; }
                    _overOnce.Remove(n.Id);
                    NoticeOver(n, n.Time < _runStarted && !n.IsStill ? null : since);
                    open.RemoveAt(i);
                    changed = true;
                    break;
            }
        }
        if (changed && _pipe.ClientCount > 0) _pipe.Broadcast(new AgentMessage { T = "notice" });
    }

    private void NoticeOver(NoticeRecord n, DateTime? at)
    {
        _db.MarkNoticeOver(n.Id, at);
        Log.Write("notice", $"\"{n.Title}\" of {n.Time:yyyy-MM-dd HH:mm} is over{(at is { } t ? $", since {t:HH:mm}" : "")}");
    }

    /// <summary>The internet is back (said or not): the rows that said it was down are over now, to the minute.</summary>
    private void InternetNoticesOver(DateTime at)
    {
        var open = _openNotices ??= LoadOpenNotices();
        foreach (var n in open.Where(n => n.Kind == "Internet").ToList())
        {
            NoticeOver(n, at);
            open.Remove(n);
        }
    }

    /// <summary>Only what the open notifications need is read.</summary>
    private NoticeReadings NoticeReadingsNow(List<NoticeRecord> open)
    {
        bool Any(string kind) => open.Any(n => n.Kind == kind);
        var s = _settings.Alerts;
        var keys = Any("Alert") || Any("FanStopped") ? _sensors.ReadKeys() : default;
        return new NoticeReadings
        {
            CpuTemp = keys.CpuTemp, GpuTemp = keys.GpuTemp, GpuHotSpot = keys.GpuHotSpot,
            CpuLimit = s.CpuLimit, GpuLimit = s.GpuLimit, GpuHotSpotLimit = s.GpuHotSpotLimit,
            Fans = Any("FanStopped") ? [.. _sensors.ReadFans().Select(f => (f.Name, f.Id.StartsWith("/gpu", StringComparison.Ordinal), f.Rpm))] : [],
            Drives = Any("Space") ? [.. DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => (d.Name[0], d.AvailableFreeSpace, d.TotalSize))] : [],
            Devices = Any("DeviceBattery")
                ? _sensors.Devices.Current.GroupBy(d => d.Key).ToDictionary(g => g.Key, g => (g.First().Percent ?? (g.First().Level is { } l ? Units.BatteryLevelValue((int)l) : double.NaN), g.First().Charging, g.First().Connected))
                : new Dictionary<string, (double, bool?, bool)>(),
            Health = Any("DriveFailing") ? [.. _sensors.DriveHealth] : [],
            InternetUp = Any("Internet") ? NetAdapters.WindowsSeesInternet() : null,
        };
    }
}
