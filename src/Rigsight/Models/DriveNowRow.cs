using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Protocol;
using Rigsight.Services;

namespace Rigsight.Models;

/// <summary>
/// What one drive reads and writes right now, for its row on Storage (1.24): two bars that glide to each new second, their
/// figures, and the hover with the apps behind it. Kept while the page is open, whatever else the row is given.
/// </summary>
/// <param name="scale">A bar's full length, in bytes a second: about what a drive of this sort does at most (more, once it has done more).</param>
public sealed partial class DriveNowRow(string name, string where, double scale) : ObservableObject
{
    /// <summary>Under this, both ways together, the drive is doing nothing worth reading: its figures are faint.</summary>
    public const double IdleBytes = 50_000;

    private double _scale = scale;
    private double _read, _write, _peak;
    private DiskNow? _last;
    private bool _apps;

    [ObservableProperty] private string _readText = "—";
    [ObservableProperty] private string _writeText = "—";
    [ObservableProperty] private double _readBar;
    [ObservableProperty] private double _writeBar;
    [ObservableProperty] private bool _idle = true;
    [ObservableProperty] private RichTip? _tip;

    private bool _tipOpen;
    /// <summary>The hover is open: its box follows each second (and isn't made otherwise).</summary>
    public bool TipOpen
    {
        get => _tipOpen;
        set
        {
            _tipOpen = value;
            if (value) FillTip();
            else Tip = null;
        }
    }

    /// <summary>A second's figures. The bars' lengths go by the square root, so a small read shows beside a big one.</summary>
    public void Show(DiskNow now, bool apps)
    {
        (_last, _apps) = (now, apps);
        (_read, _write) = (now.Read, now.Write);
        _peak = Math.Max(_peak, _read + _write);
        _scale = Math.Max(_scale, Math.Max(_read, _write));
        ReadText = Rate(_read);
        WriteText = Rate(_write);
        ReadBar = 100 * Math.Sqrt(_read / _scale);
        WriteBar = 100 * Math.Sqrt(_write / _scale);
        Idle = _read + _write < IdleBytes;
        if (TipOpen) FillTip();
    }

    /// <summary>Nothing is read for it now (the page was closed, or RigSight's background agent isn't there).</summary>
    public void Clear()
    {
        _last = null;
        ReadText = WriteText = "—";
        ReadBar = WriteBar = 0;
        Idle = true;
        Tip = null;
    }

    /// <summary>"0 KB/s", "150 KB/s", "1.2 MB/s", "314 MB/s": in the drives' own unit (1 MB is 1,000,000 bytes).</summary>
    public static string Rate(double bytes) => bytes switch
    {
        >= 999_500_000 => $"{bytes / 1e9:0.0} GB/s",
        >= 9_950_000 => $"{bytes / 1e6:0} MB/s",
        >= 999_500 => $"{bytes / 1e6:0.0} MB/s",
        _ => $"{bytes / 1e3:0} KB/s",
    };

    private void FillTip()
    {
        if (_last is not { } now) { Tip = null; return; }
        List<RichItem> items = now.Apps is { Count: > 0 } apps && !Idle
            ? [.. apps.Where(a => a.Bytes >= 1000).Select(a => new RichItem(Icon(a), IsWindows(a) ? Lang.T("Windows, for apps") : a.Name, Rate(a.Bytes)))]
            : [];
        Tip = new RichTip(name)
        {
            Sub = where.Length > 0 ? Lang.T("Right now") + " · " + where : Lang.T("Right now"),
            Big = Rate(_read + _write),
            BigWord = Lang.T("read and written"),
            Split = [(Res("SkyBrush"), _read), (Res("PinkBrush"), _write)],
            Rows = [new(Res("SkyBrush"), Lang.T("Read"), Rate(_read)), new(Res("PinkBrush"), Lang.T("Written"), Rate(_write))],
            Notes = items.Count > 0 ? [new(Lang.T("BUSIEST NOW"), items)] : [],
            Foot = _apps || Services.TryActions.AgentIsAdmin() ? Lang.T($"Highest since you opened the page {Rate(_peak)}") : Lang.T("Which app it is shows with admin rights"),
        };
    }

    private static bool IsWindows(DiskAppNow a) => a.Exe.Equals("System", StringComparison.OrdinalIgnoreCase);

    private static RichIcon Icon(DiskAppNow a) => IsWindows(a)
        ? new(Glyph: "", Ink: Res("MutedBrush"), Back: Res("Surface2Brush"))
        : new(Image: a.Path is { } path ? IconCache.Get(path) : IconCache.Program);

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);
}
