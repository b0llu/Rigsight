using System.Windows;
using System.Windows.Media;
using Rigsight.Models;

namespace Rigsight.Controls;

/// <summary>
/// One bar cut into parts by their weight: an opened app's memory by kind of process (Processes), a period's time by
/// kind of app (Reports). The names and figures are under it; this only shows the proportions.
/// </summary>
public sealed class PartsBar : FrameworkElement
{
    public static readonly DependencyProperty PartsProperty = DependencyProperty.Register(
        nameof(Parts), typeof(System.Collections.IEnumerable), typeof(PartsBar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public System.Collections.IEnumerable? Parts { get => (System.Collections.IEnumerable?)GetValue(PartsProperty); set => SetValue(PartsProperty, value); }

    /// <summary>The part under the pointer says its name and figure (an opened app's memory, where nothing under the bar does).</summary>
    public static readonly DependencyProperty SaysProperty = DependencyProperty.Register(nameof(Says), typeof(bool), typeof(PartsBar), new PropertyMetadata(false));
    public bool Says { get => (bool)GetValue(SaysProperty); set => SetValue(SaysProperty, value); }

    private readonly System.Windows.Controls.ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Relative, IsHitTestVisible = false };

    public PartsBar()
    {
        Unloaded += (_, _) => _tip.IsOpen = false;
        IsVisibleChanged += (_, _) => { if (!IsVisible) _tip.IsOpen = false; };
    }

    /// <summary>What the part at <paramref name="x"/> is ("12 tabs, 1.1 GB"); null between two of them.</summary>
    internal string? SaysAt(double x)
    {
        foreach (var (part, left, width) in Laid())
            if (x >= left && x < left + width + Gap) return part is ProcShare share ? Core.Lang.T($"{share.Name}, {share.Text}") : null;
        return null;
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Says) return;
        double x = e.GetPosition(this).X;
        if (SaysAt(x) is not { } said)
        {
            _tip.IsOpen = false;
            return;
        }
        _tip.Content = said;
        _tip.PlacementTarget = this;
        _tip.HorizontalOffset = x + 12;
        _tip.VerticalOffset = -34;
        _tip.IsOpen = IsLoaded;
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _tip.IsOpen = false;
    }

    /// <summary>The parts with where each is.</summary>
    private IEnumerable<(IBarPart Part, double Left, double Width)> Laid()
    {
        var parts = Parts?.OfType<IBarPart>().ToList() ?? [];
        double total = parts.Sum(p => p.Weight), room = ActualWidth - Gap * (parts.Count - 1), x = 0;
        if (total <= 0) yield break;
        foreach (var part in parts)
        {
            double w = Math.Max(0, room * part.Weight / total);
            yield return (part, x, w);
            x += w + Gap;
        }
    }

    /// <summary>The gap between two parts.</summary>
    private const double Gap = 2;

    protected override void OnRender(DrawingContext dc)
    {
        // The thin bar answers the pointer a little above and under itself too.
        if (Says) dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, -5, ActualWidth, ActualHeight + 10));
        if (ActualWidth < 4 || ActualHeight < 2) return;
        double r = ActualHeight / 2;
        // Rounded at the bar's two ends only: the parts meet square.
        dc.PushClip(new RectangleGeometry(new Rect(RenderSize), r, r));
        foreach (var (part, x, w) in Laid())
            if (Converters.ResourceBrushConverter.Of(part.Brush) is { } brush) dc.DrawRectangle(brush, null, new Rect(x, 0, w, ActualHeight));
        dc.Pop();
    }
}
