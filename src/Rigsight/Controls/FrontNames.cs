using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using Rigsight.Core;
using Rigsight.Core.Reports;

namespace Rigsight.Controls;

/// <summary>An app of the line under the temperature chart: its name, how long it was in front and the highest temperatures then.</summary>
public sealed partial class FrontName(LaneApp app) : ObservableObject
{
    public long App { get; } = app.App;
    public string Name { get; } = app.Name;
    public string? Path { get; } = app.Path;
    public string Letter { get; } = app.Name.Length > 0 ? app.Name[..1].ToUpperInvariant() : "?";
    public string Time { get; } = app.Seconds > 0 ? Units.Duration(app.Seconds) : "";
    public string Cpu { get; } = app.CpuMax is double c ? Units.TempShort(c) : "";
    public string Gpu { get; } = app.GpuMax is double g ? Units.TempShort(g) : "";

    /// <summary>The pointer is in one of its stretches on the chart.</summary>
    [ObservableProperty] private bool _isLit;

    internal bool Same(FrontName o) => (App, Name, Path, Time, Cpu, Gpu) == (o.App, o.Name, o.Path, o.Time, o.Cpu, o.Gpu);
}

/// <summary>
/// The line under the temperature chart that names every app of its lane (approved mock-up 2026-11-30): a stretch too
/// narrow for a name is named here. The pointer on a name lights its stretches, and in a stretch lights its name.
/// </summary>
public sealed class FrontNames : ItemsControl
{
    public static readonly DependencyProperty ChartProperty = DependencyProperty.Register(
        nameof(Chart), typeof(IFrontChart), typeof(FrontNames), new PropertyMetadata(null, (d, e) => ((FrontNames)d).Follow(e.OldValue as IFrontChart, e.NewValue as IFrontChart)));
    /// <summary>The apps of a stretch of the chart (Unix milliseconds) whose points are this many seconds apart.</summary>
    public static readonly DependencyProperty AppsProperty = DependencyProperty.Register(
        nameof(Apps), typeof(Func<long, long, int, IReadOnlyList<LaneApp>>), typeof(FrontNames), new PropertyMetadata(null, (d, _) => ((FrontNames)d).Fill()));
    /// <summary>What the lane shows changed.</summary>
    public static readonly DependencyProperty VersionProperty = DependencyProperty.Register(
        nameof(Version), typeof(long), typeof(FrontNames), new PropertyMetadata(0L, (d, _) => ((FrontNames)d).Fill()));

    public IFrontChart? Chart { get => (IFrontChart?)GetValue(ChartProperty); set => SetValue(ChartProperty, value); }
    public Func<long, long, int, IReadOnlyList<LaneApp>>? Apps { get => (Func<long, long, int, IReadOnlyList<LaneApp>>?)GetValue(AppsProperty); set => SetValue(AppsProperty, value); }
    public long Version { get => (long)GetValue(VersionProperty); set => SetValue(VersionProperty, value); }

    private List<FrontName> _shown = [];

    public FrontNames()
    {
        Focusable = false;
        IsVisibleChanged += (_, _) => { if (IsVisible) Fill(); else if (Chart is { } chart) chart.LitApp = null; };
    }

    private void Follow(IFrontChart? old, IFrontChart? now)
    {
        if (old is not null) { old.ShownSpanChanged -= Fill; old.HoveredAppChanged -= Light; }
        if (now is not null) { now.ShownSpanChanged += Fill; now.HoveredAppChanged += Light; }
        Fill();
    }

    private void Fill()
    {
        if (Chart?.ShownSpan is not var (from, to, _, _) || Apps is not { } apps)
        {
            if (_shown.Count > 0) ItemsSource = _shown = [];
            return;
        }
        var now = apps(from, to, Chart.DrawnStep).Select(a => new FrontName(a)).ToList();
        if (now.Count == _shown.Count && now.Zip(_shown).All(p => p.First.Same(p.Second))) return;
        ItemsSource = _shown = now;
        if (Chart.LitApp is { } lit && !now.Exists(n => n.App == lit)) Chart.LitApp = null;
        Light();
    }

    private void Light()
    {
        foreach (var name in _shown) name.IsLit = Chart?.IsHovered(name.App) == true;
    }

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        if (element is not FrameworkElement container) return;
        container.MouseEnter += Enter;
        container.MouseLeave += Leave;
    }

    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        if (element is FrameworkElement container)
        {
            container.MouseEnter -= Enter;
            container.MouseLeave -= Leave;
        }
        base.ClearContainerForItemOverride(element, item);
    }

    private void Enter(object sender, RoutedEventArgs e)
    {
        if (Chart is { } chart && sender is FrameworkElement { DataContext: FrontName name }) chart.LitApp = name.App;
    }

    private void Leave(object sender, RoutedEventArgs e)
    {
        if (Chart is { } chart) chart.LitApp = null;
    }
}
