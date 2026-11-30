using CommunityToolkit.Mvvm.ComponentModel;
using Rigsight.Controls;
using Rigsight.Core;

namespace Rigsight.ViewModels;

/// <summary>A part of the bar of all memory: an app, every other app, what Windows compressed, or what's free.</summary>
public sealed partial class MemoryPart(double opacity, bool isFree = false, string? note = null) : ObservableObject
{
    /// <summary>Its shade of the bar's colour.</summary>
    public double Opacity { get; } = opacity;
    public bool IsFree { get; } = isFree;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown))]
    private string _name = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown))]
    private double _gB;

    /// <summary>"2.4 GB"; a dash with nothing read.</summary>
    [ObservableProperty] private string _figure = "—";

    /// <summary>An app's usual, in its hover; null for the rest.</summary>
    public string? Usual { get; private set; }
    private double _share;

    public bool IsShown => Name.Length > 0;

    /// <param name="holds">What it says it holds, where the bar has less left for it (apps' figures can add up to more than is in use).</param>
    internal void Set(string name, double gb, double total, string? usual = null, double? holds = null)
    {
        double figure = holds ?? gb;
        (Name, Usual, _share) = (name, usual, total > 0 ? figure / total * 100 : 0);
        Figure = total > 0 ? Units.Megabytes(figure * 1024) : "—";
        GB = gb;
    }

    internal RichTip Tip()
    {
        var facts = new List<RichFact> { new(Lang.T("OF ALL MEMORY"), $"{_share:0}%") };
        if (Usual is { Length: > 0 }) facts.Add(new(Lang.T("USUALLY"), Usual));
        return new RichTip(Name) { Big = Figure, BigWord = Lang.T("now"), Facts = facts, Aside = note };
    }
}
