using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Rigsight.Controls;

/// <summary>
/// Keeps a list's column headings at the top of its scrolling box (<c>ctl:StickyTop.Enabled="True"</c> on the headings, the
/// first thing inside the ScrollViewer): inside it they share the rows' columns exactly, with and without a scroll bar.
/// </summary>
public static class StickyTop
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(StickyTop),
        new PropertyMetadata(false, (d, e) => { if (d is FrameworkElement f && e.NewValue is true) f.Loaded += Attach; }));
    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    private static void Attach(object sender, RoutedEventArgs e)
    {
        var headings = (FrameworkElement)sender;
        DependencyObject? at = headings;
        while (at is not null and not ScrollViewer) at = VisualTreeHelper.GetParent(at);
        if (at is not ScrollViewer box || headings.RenderTransform is TranslateTransform) return;
        var move = new TranslateTransform(0, box.VerticalOffset);
        headings.RenderTransform = move;
        Panel.SetZIndex(headings, 1);
        box.ScrollChanged += (_, _) => move.Y = box.VerticalOffset;
    }
}
