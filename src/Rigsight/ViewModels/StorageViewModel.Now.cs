using CommunityToolkit.Mvvm.ComponentModel;
using Rigsight.Core;
using Rigsight.Core.Protocol;
using Rigsight.Models;

namespace Rigsight.ViewModels;

// What each drive reads and writes right now (1.24): while the overview is on screen the agent is asked for it and sends it
// with each tick; nothing is asked for, read or drawn otherwise.
public sealed partial class StorageViewModel
{
    /// <summary>Sends the agent the drives to read each second ("0,1,2"), or "closed" (set by the shell).</summary>
    public Action<string>? TellAgent { get; init; }

    private bool _live, _liveHooked;
    private string _liveAsked = "closed";

    /// <summary>The page came on screen, or left it (minimised counts as left).</summary>
    public void SetLive(bool shown)
    {
        _live = shown;
        if (shown && !_liveHooked) Live.DisksChanged += OnDisksNow;
        else if (!shown && _liveHooked) Live.DisksChanged -= OnDisksNow;
        _liveHooked = shown;
        LiveAgain(onlyIfChanged: true);
    }

    /// <summary>The drives to read, as they are now: said to the agent when they changed, or again to one that was restarted.</summary>
    public void LiveAgain(bool onlyIfChanged = false)
    {
        // An opened drive's page doesn't show them.
        var drives = _live && Opened is null ? Looks.Concat(Inside).Concat(Others).Where(g => g.HasNow).Select(g => g.DiskNumber!.Value).Distinct().Order().ToList() : [];
        string ask = drives.Count == 0 ? "closed" : string.Join(',', drives);
        // A hello just came: whether the agent can read each app's reads and writes is known again.
        if (!onlyIfChanged) foreach (var n in new[] { nameof(DiskNeedsAdmin), nameof(DiskSaysAdmin), nameof(DiskNotRecorded) }) OnPropertyChanged(n);
        if (onlyIfChanged && ask == _liveAsked) return;
        _liveAsked = ask;
        TellAgent?.Invoke(ask);
        if (ask == "closed") foreach (var g in Looks.Concat(Inside).Concat(Others)) g.Now.Clear();
    }

    /// <summary>The background agent is gone: nothing is being read, so no figure stays up as if it were.</summary>
    public void NowGone()
    {
        foreach (var g in Looks.Concat(Inside).Concat(Others)) g.Now.Clear();
    }

    private void OnDisksNow(DisksLive disks)
    {
        foreach (var g in Looks.Concat(Inside).Concat(Others).Where(g => g.HasNow))
        {
            if (disks.Drives.FirstOrDefault(d => d.Number == g.DiskNumber) is { } now) g.Now.Show(now, disks.Apps);
            else g.Now.Clear(); // not among them (unplugged): its last figures don't stay up as if they were now
        }
    }

    /// <summary>A list made anew keeps each drive's figures (its bars don't start again from nothing).</summary>
    private void GiveNow(IEnumerable<DriveGroup> groups)
    {
        var was = Looks.Concat(Inside).Concat(Others).DistinctBy(g => g.Id).ToDictionary(g => g.Id);
        foreach (var g in groups)
            if (was.TryGetValue(g.Id, out var kept) && kept.Name == g.Name) g.KeepNow(kept); // not another drive's, put in under the same number
    }

    partial void OnOpenedChanged(DriveGroup? value) => LiveAgain(onlyIfChanged: true);

    // ── What the list of reads and writes is missing ────────────────────

    /// <summary>When the record of reads and writes stopped in the period shown (E36): the totals leave it out, and the list says so.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasDiskGap), nameof(DiskNotRecorded))] private GapLine? _diskGap;
    public bool HasDiskGap => DiskGap is not null;

    /// <summary>The agent has no admin rights: no app's reads and writes are read, whatever the list still holds from before.</summary>
    public bool DiskNeedsAdmin => DiskUseRead && (Live.AgentWithoutAdmin || Live.StandardAccount);
    /// <summary>Said in a box over the overview's list; an opened drive's says it beside its search.</summary>
    public bool DiskSaysAdmin => DiskNeedsAdmin && !IsDriveOpen;
    /// <summary>Nothing in the period, and no line says why.</summary>
    public bool DiskNotRecorded => DiskUseEmpty && !DiskNeedsAdmin && !HasDiskGap;
}
