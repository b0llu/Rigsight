using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Rigsight.Controls;

/// <summary>
/// Rows that slide from where they were to where they are when a list's order changes, in place of jumping (1.24):
/// <see cref="Before"/> notes where each row on screen is, the list is changed, and the rows slide once it has been laid
/// out again. Only rows on screen before and after move; with Windows' animations off, or the list out of sight, nothing does.
/// </summary>
public sealed class RowSlide(ItemsControl list)
{
    private readonly Dictionary<object, double> _before = [];
    private bool _waiting;

    /// <summary>How long the rows take.</summary>
    public TimeSpan Takes { get; set; } = TimeSpan.FromMilliseconds(260);

    /// <summary>The rows that weren't there before come in with a fade (a group opened), not at once.</summary>
    public bool FadeNew { get; init; }

    /// <summary>The order is about to change: where the rows are now.</summary>
    public void Before()
    {
        if (_waiting || !list.IsVisible || !SystemParameters.ClientAreaAnimation || !Motion.GetMoves(list)) return;
        _before.Clear();
        foreach (var (item, row) in Rows()) _before[item] = Seen(row);
        if (_before.Count == 0) return;
        _waiting = true;
        list.LayoutUpdated += After;
        // Nothing is left waiting for a layout that has nothing to do with the change (it may turn out to change nothing).
        list.Dispatcher.BeginInvoke(Stop, DispatcherPriority.Loaded);
    }

    private void Stop()
    {
        if (!_waiting) return;
        _waiting = false;
        list.LayoutUpdated -= After;
    }

    private void After(object? sender, EventArgs e)
    {
        // Laid out before the list took the change (its rows are still to be made): the next layout is the one.
        if (list.ItemContainerGenerator.Status != GeneratorStatus.ContainersGenerated) return;
        Stop();
        foreach (var (item, row) in Rows())
        {
            if (!_before.TryGetValue(item, out double was))
            {
                Still(row);
                if (FadeNew) row.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Takes) { FillBehavior = FillBehavior.Stop });
                continue;
            }
            double by = was - Place(row);
            if (Math.Abs(by) < 1)
            {
                Still(row);
                continue;
            }
            var shift = new TranslateTransform();
            row.RenderTransform = shift;
            // The rows going up pass over those going down.
            Panel.SetZIndex(row, by > 0 ? 2 : 1);
            var slide = new DoubleAnimation(by, 0, Takes) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
            slide.Completed += (_, _) => { if (ReferenceEquals(row.RenderTransform, shift)) Still(row); };
            shift.BeginAnimation(TranslateTransform.YProperty, slide);
        }
        _before.Clear();
    }

    private static void Still(FrameworkElement row)
    {
        if (row.RenderTransform is not TranslateTransform) return;
        row.ClearValue(UIElement.RenderTransformProperty);
        row.ClearValue(Panel.ZIndexProperty);
    }

    /// <summary>The rows built now, with what each shows.</summary>
    private IEnumerable<(object Item, FrameworkElement Row)> Rows()
    {
        if (_panel is not { IsItemsHost: true, IsVisible: true }) _panel = Host(list);
        if (_panel is null) yield break;
        foreach (UIElement child in _panel.Children)
        {
            if (child is not FrameworkElement { IsVisible: true } row) continue;
            if (list.ItemContainerGenerator.ItemFromContainer(row) is { } item && item != DependencyProperty.UnsetValue) yield return (item, row);
        }
    }

    /// <summary>Where a row is seen in the list (in the middle of a slide, where it has got to).</summary>
    private double Seen(FrameworkElement row) => row.TranslatePoint(new Point(0, 0), list).Y;

    /// <summary>Where a row belongs in the list, whatever slide it is in.</summary>
    private double Place(FrameworkElement row) => Seen(row) - (row.RenderTransform is TranslateTransform t ? t.Y : 0);

    private Panel? _panel;

    private static Panel? Host(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Panel { IsItemsHost: true } host) return host;
            if (Host(child) is { } deeper) return deeper;
        }
        return null;
    }
}
