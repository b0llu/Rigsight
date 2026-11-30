using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Rigsight.Models;
using Rigsight.ViewModels;

namespace Rigsight.Views;

public partial class MemoryView : UserControl
{
    public MemoryView()
    {
        InitializeComponent();
        _slide = new Controls.RowSlide(LiveList);
        Loaded += (_, _) => SetShown(true);
        Unloaded += (_, _) => SetShown(false);
        Scroller.SizeChanged += (_, _) => FitLiveList();
        Layout.SizeChanged += (_, _) => FitLiveList();
        LiveList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) => AlignHeadings(e.ViewportWidth)));
    }

    // Giving apps that start their usual costs work on every update: only while this page is shown.
    private void SetShown(bool shown)
    {
        if (DataContext is not MemoryViewModel vm) return;
        vm.SetShown(shown);
        vm.Live.ProcsMoving -= _slide.Before;
        vm.PropertyChanged -= OnVmChanged;
        if (!shown) return;
        vm.Live.ProcsMoving += _slide.Before;
        vm.PropertyChanged += OnVmChanged;
        FitColumns();
    }

    /// <summary>The rows slide to their places when the order really changes (1.24).</summary>
    private readonly Controls.RowSlide _slide;

    // ── The USUAL column: only once there is a usual to show ──

    public static readonly DependencyProperty UsualWidthProperty = DependencyProperty.Register(nameof(UsualWidth), typeof(GridLength), typeof(MemoryView), new PropertyMetadata(new GridLength(120)));
    public GridLength UsualWidth { get => (GridLength)GetValue(UsualWidthProperty); set => SetValue(UsualWidthProperty, value); }

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MemoryViewModel.TooSoonText)) FitColumns();
    }

    private void FitColumns() => UsualWidth = new GridLength(DataContext is MemoryViewModel { TooSoonText: not null } ? 0 : 120);

    // ── Custom: the shared day calendar, under the buttons ──

    private DayRangeCalendar? _calendar;

    private void Custom_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MemoryViewModel vm) return;
        if (_calendar is null)
        {
            _calendar = new DayRangeCalendar(RangePopup, Cal, RangeHint, () => DataContext as MemoryViewModel);
            RangePopup.Closed += (_, _) => (DataContext as MemoryViewModel)?.KeepPeriod();
        }
        vm.KeepPeriod();
        _calendar.Open();
    }

    /// <summary>What a row keeps clear on its right: its own margin (8) and the padding of its highlight (10).</summary>
    private const double RowInset = 18;

    /// <summary>
    /// The column headings end where the rows' figures end: the rows lose the scrollbar's width (and its gap) when the
    /// list is long enough to scroll, and the headings above the list don't.
    /// </summary>
    private void AlignHeadings(double viewportWidth)
    {
        if (viewportWidth <= 0) return;
        double right = RowInset + Math.Max(0, LiveList.ActualWidth - viewportWidth);
        if (Math.Abs(LiveHead.Margin.Right - right) > 0.1) LiveHead.Margin = new Thickness(0, 0, right, 6);
    }

    /// <summary>How much of the page's own height the live list takes at the least.</summary>
    private const double MostOfWindow = 0.85;

    /// <summary>
    /// The live list fills what the window has left under the cards above it, as tall as the window allows, and stops
    /// shrinking at its MinHeight: a smaller window scrolls the page instead of squeezing the list to a few rows.
    /// </summary>
    private void FitLiveList()
    {
        double above = Layout.RowDefinitions[0].ActualHeight + Layout.RowDefinitions[1].ActualHeight;
        double room = Math.Floor(Scroller.ActualHeight - Layout.Margin.Top - Layout.Margin.Bottom - LiveCard.Margin.Top - above);
        // Most of the window at least, so an app opened to its processes has room (the user, 2026-11-30: 440 was too small).
        double height = Math.Max(LiveCard.MinHeight, Math.Max(room, Math.Floor(Scroller.ActualHeight * MostOfWindow)));
        if (LiveCard.Height != height) LiveCard.Height = height;
    }

    private void App_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ProcRow row }) (DataContext as MemoryViewModel)?.Live.ToggleProcessesCommand.Execute(row);
    }
}
