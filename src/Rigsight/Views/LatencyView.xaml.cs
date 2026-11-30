using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Rigsight.Controls;
using Rigsight.ViewModels;

namespace Rigsight.Views;

/// <summary>The Latency page (issue #15): an opened driver's view starts at its top.</summary>
public partial class LatencyView : UserControl
{
    private LatencyViewModel? _vm;
    private ScrollViewer? _driverScroller;

    public LatencyView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _vm = DataContext as LatencyViewModel;
            if (_vm is null) return;
            _vm.DriverOpened += OnDriverOpened;
            _vm.LongReading += OnLongReading;
        };
        Unloaded += (_, _) =>
        {
            if (_vm is not null)
            {
                _vm.DriverOpened -= OnDriverOpened;
                _vm.LongReading -= OnLongReading;
            }
            _vm = null;
        };
    }

    private void OnDriverOpened() => _driverScroller?.ScrollToTop();

    // 1 ms or more in the newest 2 seconds: the big figure lights amber for a moment, not again while it keeps coming (1.24).
    private DateTime _litAt;

    private void OnLongReading()
    {
        if (DateTime.UtcNow - _litAt < LiveText.LitApart) return;
        _litAt = DateTime.UtcNow;
        LiveText.Light(DriverFigure, "WarmBrush");
    }

    // A row of Drivers right now under the pointer: its driver's bars light up.
    private void LiveRow_Enter(object sender, MouseEventArgs e) => _vm?.HoverLiveDriver((sender as FrameworkElement)?.DataContext as LiveDriverRow);

    private void LiveRow_Leave(object sender, MouseEventArgs e) => _vm?.HoverLiveDriver(null);

    // The opened driver's view is built the first time one opens (a LazyTab): its scroller is found as it loads.
    private void Driver_Loaded(object sender, RoutedEventArgs e) =>
        _driverScroller ??= (sender as FrameworkElement)?.FindName("DriverScroller") as ScrollViewer;
}
