using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;
using Rigsight.Models;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>One thing that makes up what the Windows drive could free: its colour in the bar, its icon and how much.</summary>
public sealed record FreePart(string Title, string Detail, long Size, string Brush, string Glyph, bool IsBin) : IBarPart
{
    public double Weight => Size;
    public string SizeText => Units.Bytes(Size);
}

/// <summary>A drive whose space to free isn't known yet (it hasn't been scanned), or what its scan found.</summary>
public sealed record FreeDrive(string Root, string Letter, string Name, string Text, bool NeedsScan, bool Scanning);

// "Space you could free" on the overview as one figure (1.24): the Windows drive's places added up, a bar of what makes it
// up, and under it the drives that aren't scanned yet, each with its Scan (done in place; the figure takes the button's room).
public sealed partial class StorageViewModel
{
    // In the bar's order, biggest first; never a warning colour.
    private static readonly string[] FreeBrushes = ["SkyBrush", "PurpleBrush", "CpuBrush", "GpuBrush", "MutedBrush", "OtherAppsBrush"];

    /// <summary>What makes the figure up: the Recycle Bin first (it has the buttons), then the rest, biggest first.</summary>
    [ObservableProperty] private IReadOnlyList<FreePart> _freeParts = [];
    [ObservableProperty] private IReadOnlyList<FreePart> _freeRows = [];
    /// <summary>"12.8 GB".</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasFree), nameof(NoFree))] private string _freeTotal = "";
    public bool HasFree => FreeTotal.Length > 0;
    public bool NoFree => CleanupRead && !HasFree && !HasBinDone;
    partial void OnCleanupReadChanged(bool value) => OnPropertyChanged(nameof(NoFree));
    /// <summary>"on the C drive", or that other drives' Recycle Bins are in it too.</summary>
    [ObservableProperty] private string _freeWhere = "";
    public string FreeOpenText => Lang.T($"What fills the {SystemRoot.TrimEnd('\\', ':')} drive");
    public string NoFreeText => Lang.T($"Nothing to free on the {SystemRoot.TrimEnd('\\', ':')} drive");

    /// <summary>The other drives: what their scan and bin found, then the ones not scanned yet.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasFreeFound))] private IReadOnlyList<FreeDrive> _freeFound = [];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasFreeUnknown))] private IReadOnlyList<FreeDrive> _freeUnknown = [];
    public bool HasFreeFound => FreeFound.Count > 0;
    public bool HasFreeUnknown => FreeUnknown.Count > 0;

    /// <summary>The figure, its parts and the other drives, from what was read and scanned.</summary>
    private void BuildFree()
    {
        var parts = new List<FreePart>();
        // Every drive's Recycle Bin is one line (it's emptied as one); pink is its own.
        var bin = Bin;
        foreach (var i in ItemsFor(SystemRoot).Where(i => !i.IsRecycleBin))
            parts.Add(new(i.Title, i.Description, i.Size, FreeBrushes[Math.Min(parts.Count, FreeBrushes.Length - 1)], GlyphOf(i), false));
        if (bin is not null && BinDoneText.Length == 0) parts.Insert(0, new(Lang.T("Recycle Bin"), BinCountText, bin.Size, "PinkBrush", "", true));
        if (!FreeParts.SequenceEqual(parts))
        {
            FreeParts = parts;
            FreeRows = [.. parts.Where(p => !p.IsBin)];
        }
        long total = parts.Sum(p => p.Size);
        FreeTotal = total > 0 ? Units.Bytes(total) : "";
        bool otherBins = bin is not null && _binsRead.Values.Any(b => b.Size > 0);
        string drive = SystemRoot.TrimEnd('\\', ':');
        FreeWhere = otherBins ? Lang.T($"on the {drive} drive and in the other drives' Recycle Bins") : Lang.T($"on the {drive} drive");

        var found = new List<FreeDrive>();
        var unknown = new List<FreeDrive>();
        foreach (var v in Volumes.Where(v => !IsSystemRoot(v.Root)).OrderBy(v => v.Root, StringComparer.OrdinalIgnoreCase))
        {
            string name = Lang.T($"The {v.Letter.TrimEnd(':')} drive");
            var items = ItemsFor(v.Root).Where(i => !i.IsRecycleBin).ToList();
            if (DriveScans.Letter(v.Root) is not { } l) continue;
            if (!DriveScans.Has(l)) unknown.Add(new(v.Root, v.Letter, name, Lang.T("Unknown"), true, v.IsScanning));
            else found.Add(new(v.Root, v.Letter, items.Count == 0 ? name : name + " · " + Lang.T("Big files unchanged for a year"),
                items.Count == 0 ? Lang.T("Nothing found") : Units.Bytes(items.Sum(i => i.Size)), false, false));
        }
        // The Windows drive not scanned yet can still hold big old files the places above don't count.
        if (DriveScans.Letter(SystemRoot) is { } sys && !DriveScans.Has(sys) && Volumes.FirstOrDefault(v => IsSystemRoot(v.Root)) is { } win && !HasFree)
            unknown.Insert(0, new(win.Root, win.Letter, Lang.T($"The {drive} drive"), Lang.T("Unknown"), true, win.IsScanning));
        if (!FreeFound.SequenceEqual(found)) FreeFound = found;
        if (!FreeUnknown.SequenceEqual(unknown)) FreeUnknown = unknown;
    }

    private static string GlyphOf(CleanupItem i) => i.ReviewRoot is not null ? ""
        : i.Path is not { } p ? ""
        : p.Contains("SoftwareDistribution", StringComparison.OrdinalIgnoreCase) || p.EndsWith("Windows.old", StringComparison.OrdinalIgnoreCase) ? ""
        : p.EndsWith("Downloads", StringComparison.OrdinalIgnoreCase) ? ""
        : p.Contains("Cache", StringComparison.OrdinalIgnoreCase) ? ""
        : p.EndsWith("CrashDumps", StringComparison.OrdinalIgnoreCase) ? "" : "";

    /// <summary>A not-scanned drive's Scan: done here, in its line (the drives' own rows open the drive instead).</summary>
    [RelayCommand]
    private async Task ScanFree(FreeDrive? drive)
    {
        if (drive is not { NeedsScan: true }) return;
        await Scan(drive.Root);
        BuildFree();
    }

    /// <summary>The figure's lines and "What fills the C drive": that drive opened on its space to free.</summary>
    [RelayCommand]
    private async Task OpenFree(FreeDrive? drive)
    {
        string root = drive?.Root ?? SystemRoot;
        var group = Looks.Concat(Inside).Concat(Others).FirstOrDefault(g => g.Letters.Any(l => string.Equals(l.Root, root, StringComparison.OrdinalIgnoreCase)));
        if (group is not null) await OpenDrive(group);
        CleanupRoot = root;
    }
}
