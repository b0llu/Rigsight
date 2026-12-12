using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace Rigsight.Controls;

/// <summary>
/// A switch slides only when someone switches it. Its on or off coming from the page (a setting read as the page opens, or
/// changed somewhere else) puts the knob where it belongs at once: on a page's first visit Latency's Wake-up check was drawn
/// off and slid on over 75 ms (the film strip of 2026-12-11), as its value arrived after its look was built. Set on the
/// Switch style.
/// </summary>
public static class SwitchSnap
{
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached("IsEnabled", typeof(bool), typeof(SwitchSnap), new PropertyMetadata(false, OnEnabled));

    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject d, bool value) => d.SetValue(IsEnabledProperty, value);

    // The box's own events, not DependencyPropertyDescriptor.AddValueChanged: that holds every switch (and through it its
    // page) for good, and a theme change left seven pages in memory (MemoryLeakTests, 2026-12-11).
    private static void OnEnabled(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ToggleButton box) return;
        box.Checked -= OnChanged;
        box.Unchecked -= OnChanged;
        box.Indeterminate -= OnChanged;
        if (!(bool)e.NewValue) return;
        box.Checked += OnChanged;
        box.Unchecked += OnChanged;
        box.Indeterminate += OnChanged;
    }

    private static void OnChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton box) return;
        // Switched by hand (the pointer on it, or the keyboard's Space): it slides.
        if (box.IsMouseOver || box.IsKeyboardFocusWithin) return;
        // After the box has set its own state (with its slide): through another state and back without one, which stops it there.
        box.Dispatcher.BeginInvoke(() =>
        {
            string now = box.IsChecked switch { true => "Checked", false => "Unchecked", _ => "Indeterminate" };
            VisualStateManager.GoToState(box, now == "Unchecked" ? "Checked" : "Unchecked", false);
            VisualStateManager.GoToState(box, now, false);
        }, DispatcherPriority.Send);
    }
}
