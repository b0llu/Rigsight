using System.Windows;
using System.Windows.Controls;
using Rigsight.Services;
using Rigsight.ViewModels;

namespace Rigsight.Views;

public partial class StorageView : UserControl
{
    public StorageView()
    {
        InitializeComponent();
        Map.ItemActivated += node =>
        {
            if (DataContext is StorageViewModel vm) vm.Open(node);
        };
        // The map and the list light the same item: the block pointed at lights its row, and back.
        Map.HoverChanged += node =>
        {
            if (DataContext is StorageViewModel vm) vm.Hot = node;
        };
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is StorageViewModel old) { old.ScanDone -= ShowScanner; old.ReviewRequested -= ShowScanner; old.DriveOpened -= ToTop; }
            if (e.NewValue is StorageViewModel vm) { vm.ScanDone += ShowScanner; vm.ReviewRequested += ShowScanner; vm.DriveOpened += ToTop; }
        };
        InsideList.LayoutUpdated += (_, _) => FitInsideBox();
        InsideBox.ScrollChanged += (_, _) => KeepInsideHead();
        InsideBox.SizeChanged += (_, _) => KeepInsideHead();
        // The drive's own readings: their headings keep clear of the list's scroll bar while it shows, so each heading
        // stays over its column (the user, 2026-11-14: "alignment not proper below the table header").
        ReadingsBox.ScrollChanged += (_, _) => KeepHeadOverColumns();
        ReadingsBox.SizeChanged += (_, _) => KeepHeadOverColumns();
    }

    private DayRangeCalendar? _useCalendar;

    /// <summary>
    /// Custom over "What reads and writes" (1.23.0): the shared day calendar (see <see cref="DayRangeCalendar"/>) opens under
    /// the switch clicked, the page-wide card's or an opened drive's; the days picked become the period.
    /// </summary>
    private void UseCustom_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button) return;
        // The switch's own box (the button's row's parent), so the calendar's right edge sits on the switch's.
        UseRangePopup.PlacementTarget = (button.Parent as FrameworkElement)?.Parent as FrameworkElement ?? button;
        _useCalendar ??= new DayRangeCalendar(UseRangePopup, UseCal, UseRangeHint, () => DataContext as StorageViewModel);
        _useCalendar.Open();
    }

    // A line of an opened drive's list: one shared hover, given the line's figures as it opens; the overview's lines have none.
    private void DiskRow_TipOpening(object sender, ToolTipEventArgs e)
    {
        var tip = ((sender as FrameworkElement)?.DataContext as Models.DiskUseRow)?.Tip();
        if (tip is null) e.Handled = true;
        else ((Controls.RichToolTip)Resources["DiskRowTip"]).Tip = tip;
    }

    // A drive's reads and writes: the hover's box is made while it's open, and not shown with nothing read.
    private void Now_Opening(object sender, ToolTipEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not Models.DriveNowRow now) return;
        now.TipOpen = true;
        if (now.Tip is null) e.Handled = true;
    }

    private void Now_Closing(object sender, ToolTipEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Models.DriveNowRow now) now.TipOpen = false;
    }

    /// <summary>A drive opened or closed: the page starts at its top.</summary>
    private void ToTop() => Page.ScrollToTop();

    /// <summary>
    /// Over six drives the table scrolls in its own box: as tall as the first six drives (with their letters) and half
    /// the seventh, so the cut line shows there is more (the user, 2026-11-14: "cut the last drive in half").
    /// </summary>
    private void FitInsideBox()
    {
        int count = InsideList.Items.Count;
        if (count <= StorageViewModel.MaxInsideRows)
        {
            if (!double.IsPositiveInfinity(InsideBox.MaxHeight)) InsideBox.MaxHeight = double.PositiveInfinity;
            return;
        }
        double height = 0;
        for (int i = 0; i <= StorageViewModel.MaxInsideRows; i++)
        {
            if (InsideList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement row || row.ActualHeight <= 0) return;
            height += i < StorageViewModel.MaxInsideRows ? row.ActualHeight : Math.Min(row.ActualHeight, 64) / 2;
        }
        if (Math.Abs(InsideBox.MaxHeight - height) > 0.5) InsideBox.MaxHeight = height;
    }

    private void KeepInsideHead()
    {
        double bar = InsideBox.ComputedVerticalScrollBarVisibility == Visibility.Visible ? Math.Max(0, InsideBox.ActualWidth - InsideList.ActualWidth) : 0;
        if (Math.Abs(InsideHead.Margin.Right - bar) > 0.5) InsideHead.Margin = new Thickness(0, 0, bar, 0);
    }

    private void KeepHeadOverColumns()
    {
        double bar = ReadingsBox.ComputedVerticalScrollBarVisibility == Visibility.Visible ? Math.Max(0, ReadingsBox.ActualWidth - ReadingsBox.ViewportWidth) : 0;
        if (Math.Abs(OwnHead.Margin.Right - bar) > 0.5) OwnHead.Margin = new Thickness(0, 0, bar, 0);
    }

    /// <summary>A scan is done, or a cleanup finding's Review was pressed: the page goes to the scan.</summary>
    private void ShowScanner() => Scanner.BringIntoView();

    private void Row_Enter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (DataContext is StorageViewModel vm && (sender as FrameworkElement)?.DataContext is FolderNode node) vm.Hot = node;
    }

    private void Row_Leave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (DataContext is StorageViewModel vm && (sender as FrameworkElement)?.DataContext is FolderNode node && ReferenceEquals(vm.Hot, node)) vm.Hot = null;
    }
}
