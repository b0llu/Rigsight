using CommunityToolkit.Mvvm.ComponentModel;
using Rigsight.Core;
using Rigsight.Core.Protocol;
using Rigsight.Models;

namespace Rigsight.ViewModels;

// What Home says when readings stopped (1.24): the figures from before read as past, with their time, never as now.
public sealed partial class LiveData
{
    /// <summary>
    /// The agent is off, and nothing has been recorded since then; null while it runs, or is on its way. Set by the window
    /// (see ShellViewModel.AgentCrashes).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStopped), nameof(CpuTileNote), nameof(GpuTileNote))]
    private DateTime? _stoppedAt;

    public bool IsStopped => StoppedAt is not null;

    /// <summary>The line under Home's CPU peak: what it was doing then, when it was last recorded, or why there's no figure.</summary>
    public string CpuTileNote => PeakBefore(Today.CpuPeak) ?? CpuPeakNote;
    /// <summary>The same under the GPU's.</summary>
    public string GpuTileNote => PeakBefore(Today.GpuPeak) ?? Today.GpuPeakLine ?? Lang.T("No reading yet today");

    /// <summary>A peak of today's from before the agent stopped; null while it runs. Nothing from today: not recorded.</summary>
    private string? PeakBefore(double? peak) => StoppedAt is not { } at ? null
        : peak is null ? Lang.T("Not recorded today") : AgentWords.LastRecorded(at, DateTime.Now);

    partial void OnAgentWithoutAdminChanged(bool value) => OnPropertyChanged(nameof(CpuTileNote));

    /// <summary>Today's totals moved: the two tiles' lines follow (called where Today changes).</summary>
    private void TodayMoved()
    {
        OnPropertyChanged(nameof(CpuTileNote));
        OnPropertyChanged(nameof(GpuTileNote));
    }

    /// <summary>
    /// No agent has sent today's totals (it was off when the window opened): what the history has of today, so the tiles
    /// say it as past rather than 0.
    /// </summary>
    public void TodayFromHistory(double onSec, double activeSec, double idleSec, double? cpuPeak, double? gpuPeak)
    {
        if (!IsStopped || Today.OnSec > 0) return;
        Today = new TodayInfo { OnSec = onSec, ActiveSec = activeSec, IdleSec = idleSec, CpuPeak = cpuPeak, GpuPeak = gpuPeak };
    }

    /// <summary>When Windows stopped sending drive activity, while the agent can't get it back (null: it's recorded).</summary>
    [ObservableProperty] private DateTime? _driveUseSince;

    /// <summary>When the internet by app stopped being recorded, the same way.</summary>
    public DateTime? InternetSince => Net is { Stalled: true, StalledSince: > 0 and var since } ? DateTimeOffset.FromUnixTimeSeconds(since).LocalDateTime : null;

    private void NoteStalls(AgentMessage tick)
    {
        if (tick.Values is null) return;
        DateTime? disk = tick.DiskStalledSince is > 0 and var at ? DateTimeOffset.FromUnixTimeSeconds(at).LocalDateTime : null;
        if (disk != DriveUseSince) DriveUseSince = disk;
    }

    // ── Settings › Sensors: what's being read ──

    private readonly Dictionary<SensorItem, long> _readAt = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// How many sensors the agent lists, and how many of them gave a reading in the last minute (one that gives none now and
    /// then still counts). Asked for with each reading while Settings › Sensors is on screen, and only then.
    /// </summary>
    public (int Read, int All) CountSensors()
    {
        long now = Environment.TickCount64;
        int read = 0;
        if (_readAt.Count > _flat.Count) _readAt.Clear(); // another list of sensors since
        foreach (var s in _flat)
        {
            if (s.Value is not null) _readAt[s] = now;
            if (_readAt.TryGetValue(s, out long at) && now - at < 60_000) read++;
        }
        return (read, _flat.Count);
    }
}
