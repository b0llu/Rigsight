using CommunityToolkit.Mvvm.ComponentModel;
using Rigsight.Core;
using Rigsight.Core.Protocol;

namespace Rigsight.Models;

/// <summary>One process of an app, listed under it on the Memory and Processes pages.</summary>
public sealed partial class ProcChild : ObservableObject
{
    public ProcChild(ProcDetail p)
    {
        Pid = p.Pid;
        Created = p.Created;
        Label = p.Label;
        Kind = p.Kind;
        MemMB = p.MemMB;
        Cpu = p.Cpu;
        Disk = p.Disk;
        Critical = p.Critical;
    }

    public int Pid { get; }
    /// <summary>When it started (see <see cref="ProcDetail.Created"/>): with its ID, which process it is.</summary>
    public long Created { get; }
    public string PidText => Lang.T($"PID {Pid}");
    public string Label { get; private set; }
    /// <summary>Its part in an app made of many processes ("Tab", "Extension"…); null when the app isn't one.</summary>
    public string? Kind { get; private set; }
    public bool HasKind => Kind is not null;
    /// <summary>The colour of its kind (a theme brush's name), the same as its share of the bar above the list.</summary>
    public string KindBrush => ProcShare.BrushOf(Kind);
    public double MemMB { get; private set; }
    public double Cpu { get; private set; }
    public double Disk { get; private set; }
    /// <summary>Windows marks it as a process it can't lose.</summary>
    public bool Critical { get; private set; }

    public string MemText => Units.Megabytes(MemMB);
    public string CpuText => ProcRow.FormatCpu(Cpu);

    // On the Processes page a figure of nothing is a dash.
    public string CpuCell => ProcRow.CpuCellOf(Cpu);
    public string DiskCell => ProcRow.RateCell(Disk);

    /// <summary>Its hover: its whole name, and the files it reads and writes (which have no room in its row).</summary>
    public string Tip => Disk < 1024 ? Lang.T($"{Label}\nNo files read or written right now") : Lang.T($"{Label}\n{Units.Speed(Disk)} of files read and written");

    /// <summary>It is the process that runs the rest of its app: the whole app closes with it.</summary>
    public bool IsMain => Kind == "Main";

    /// <summary>Being ended from the Processes page: its row dims until it has gone.</summary>
    [ObservableProperty] private bool _isEnding;

    /// <summary>The same process a couple of seconds on: its row stays, only what changed is said again.</summary>
    public void Update(ProcDetail p)
    {
        if (Label != p.Label)
        {
            Label = p.Label;
            OnPropertyChanged(nameof(Label));
            OnPropertyChanged(nameof(Tip));
        }
        if (Kind != p.Kind)
        {
            Kind = p.Kind;
            OnPropertyChanged(nameof(Kind));
            OnPropertyChanged(nameof(HasKind));
            OnPropertyChanged(nameof(KindBrush));
        }
        if (MemMB != p.MemMB)
        {
            MemMB = p.MemMB;
            OnPropertyChanged(nameof(MemText));
        }
        if (Cpu != p.Cpu)
        {
            Cpu = p.Cpu;
            OnPropertyChanged(nameof(CpuText));
            OnPropertyChanged(nameof(CpuCell));
        }
        Critical = p.Critical;
        if (Disk != p.Disk)
        {
            Disk = p.Disk;
            OnPropertyChanged(nameof(DiskCell));
            OnPropertyChanged(nameof(Tip));
        }
    }
}
