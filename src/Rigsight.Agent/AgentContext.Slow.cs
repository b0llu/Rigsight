using Rigsight.Agent.Storage;
using Rigsight.Agent.Tracking;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Drivers;
using Rigsight.Core.Slow;

namespace Rigsight.Agent;

// What a slow moment is told from (R8, approved mock-up 2026-12-14): the app in front freezing (see FreezeWatch), and how
// long each drive takes to answer, from the counters Windows keeps for it (see DiskCounters), a minute at a time. Both work
// without admin rights. Sampler thread.
internal sealed partial class AgentContext
{
    private FreezeWatch? _freezeWatch;
    private readonly DriveAnswers _driveAnswers = new();
    /// <summary>Each drive's number in the history, by its number in Windows, and its name.</summary>
    private Dictionary<int, SlowDrive> _slowDrives = [];
    private readonly Dictionary<int, int?> _driveUsual = [];
    private DateTime _driveUsualDay;
    private string? _slowDrivesAs;

    /// <summary>Sampler thread, once a second: the freezes that ended kept, and each finished minute's answer times.</summary>
    private void SampleSlow()
    {
        if (_freezeWatch is null)
        {
            _freezeWatch = FreezeWatch.Start();
            _db.NoteSlowSince(TimeUtil.NowUnix());
        }
        foreach (var f in _freezeWatch.Take())
            if (_tracker.AppIdOf(f.Exe, f.Pid) is long app) _db.AddFreeze(new AppFreeze(f.AtMs, app, f.Ms));

        long now = TimeUtil.NowUnix();
        if (!_driveAnswers.Due(now) || _slowDrives.Count == 0) return;
        var ended = _driveAnswers.Read(now, DiskCounters.Times(_slowDrives.Keys));
        if (ended.Count == 0) return;
        _db.WriteDriveAnswers([.. ended.Where(a => _slowDrives.ContainsKey(a.Drive)).Select(a => a with { Drive = _slowDrives[a.Drive].Id })]);
    }

    /// <summary>The drives found (or changed): each with its number in the history and the letters it has now.</summary>
    private void NoteSlowDrives(IReadOnlyList<PhysicalDisk> disks)
    {
        // Asked each minute: nothing to do, and the count going on isn't started over, while they're the same drives.
        string now = string.Join(";", disks.OrderBy(d => d.Number).Select(d => $"{d.Number}={d.Key}={string.Concat(d.Letters)}"));
        if (now == _slowDrivesAs) return;
        _slowDrivesAs = now;
        var map = new Dictionary<int, SlowDrive>();
        foreach (var d in disks)
        {
            string letters = string.Concat(d.Letters.Where(l => l.Length > 0).Select(l => char.ToUpperInvariant(l[0])).Order());
            map.TryAdd(d.Number, new SlowDrive(_db.DriveId(d.Key, letters, d.Model), letters, d.Model));
        }
        _slowDrives = map;
        _driveAnswers.Reset();
        Log.Write("slow", map.Count == 0 ? "Expected the PC's drives for their answer times, found none"
            : $"Answer times for {string.Join("; ", map.OrderBy(d => d.Key).Select(d => $"drive {d.Key}, {d.Value.Model} ({(d.Value.Letters.Length == 0 ? "no letter" : d.Value.Letters)})"))}");
    }

    /// <summary>The freezes of the 2 minutes before, for the tray's "Something just went wrong", and a drive slow to answer in them.</summary>
    private (List<LookBackFreeze> Freezes, string? SlowDrive) SlowLookBack(long nowMs)
    {
        var freezes = (_freezeWatch?.Since(nowMs - DriverRules.LookBackSec * 1000L) ?? [])
            .Where(f => _tracker.AppIdOf(f.Exe, f.Pid) is not null)
            .Select(f => new LookBackFreeze(_tracker.NameOf(f.Exe, f.Pid), f.Ms)).ToList();
        if (DateTime.Today != _driveUsualDay) { _driveUsual.Clear(); _driveUsualDay = DateTime.Today; }
        long today = TimeUtil.ToUnix(DateTime.Today);
        var slow = _driveAnswers.Recent(nowMs / 1000 - DriverRules.LookBackSec - 60)
            .Where(a => _slowDrives.TryGetValue(a.Drive, out var d) && SlowRules.DriveSlow(a,
                _driveUsual.TryGetValue(d.Id, out var u) ? u : _driveUsual[d.Id] = _db.GetDriveUsual(d.Id, today)))
            .OrderByDescending(a => a.AvgUs).FirstOrDefault();
        return (freezes, slow is null ? null : _slowDrives[slow.Drive].Name);
    }
}
