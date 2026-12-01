using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Rigsight.ViewModels;

namespace Rigsight.Views;

/// <summary>
/// All pages, and arranging the sidebar on it: a page dragged by its grip within its area or to another (or onto an area's
/// button on the rail), moved with the arrow keys, and names typed over after the pencil. Every change shows in the sidebar
/// beside it at once.
/// </summary>
public partial class AllPagesView : UserControl
{
    private AllPagesViewModel? Vm => DataContext as AllPagesViewModel;

    public AllPagesView()
    {
        InitializeComponent();
        // Esc puts a page being dragged back where it was; otherwise arranging is done (a name box takes its own Esc).
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || Vm is not { Sidebar.IsEditing: true } vm || e.OriginalSource is TextBox) return;
            if (_grip is { IsDragging: true }) _grip.CancelDrag();
            else vm.Sidebar.IsEditing = false;
            e.Handled = true;
        };
    }

    // ── Renaming with the pencil ──

    /// <summary>The name box takes the keys as it appears, its words picked, ready to be typed over.</summary>
    private void NameEdit_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && sender is TextBox box) Dispatcher.BeginInvoke(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
    }

    /// <summary>Enter keeps the name, Esc leaves the box (the name is kept as typed either way: it's saved as it's typed).</summary>
    private void NameEdit_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        StopRenaming(sender);
        if (sender is FrameworkElement { DataContext: AllPageTile tile }) FocusGrip(tile.Entry);
        e.Handled = true;
    }

    private void NameEdit_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => StopRenaming(sender);

    private static void StopRenaming(object sender)
    {
        switch ((sender as FrameworkElement)?.DataContext)
        {
            case AllPageTile tile: tile.Entry.IsRenaming = false; break;
            case PageSection section: section.Group.IsRenaming = false; break;
        }
    }

    // ── Dragging a page by its grip ──

    /// <summary>Where a dragged page lands: in an area, at a place among its pages. The line is drawn where it says; without one the area itself is marked.</summary>
    private sealed record Place(SidebarGroup Group, int Index, Rect? Line, PageSection? Whole);

    private Thumb? _grip;
    private FrameworkElement? _draggedRow;
    private Place? _drop;
    private SidebarGroup? _rail;

    private void Grip_DragStarted(object sender, DragStartedEventArgs e)
    {
        if (sender is not Thumb { DataContext: AllPageTile } grip) return;
        _grip = grip;
        _draggedRow = RowOf(grip);
        if (_draggedRow is not null) _draggedRow.Opacity = 0.35;
    }

    private void Grip_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_grip?.DataContext is not AllPageTile tile) return;
        // Over an area's button on the rail: that area's end.
        var rail = (Window.GetWindow(this) as MainWindow)?.AreaUnderPointer();
        if (rail != _rail)
        {
            if (_rail is { } was) was.IsDropTarget = false;
            _rail = rail;
            if (rail is not null) rail.IsDropTarget = true;
        }
        Mark(rail is not null ? new Place(rail, rail.Pages.Count, null, null) : PlaceAt(Mouse.GetPosition(Lists), tile));

        // Near the top or bottom of the page, the lists move along so a place out of view can be reached.
        double inView = Mouse.GetPosition(Scroller).Y;
        if (inView < 28) Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset - 14);
        else if (inView > Scroller.ActualHeight - 28) Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + 14);
    }

    private void Grip_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        var (drop, tile) = (_drop, _grip?.DataContext as AllPageTile);
        Mark(null);
        if (_rail is { } rail) rail.IsDropTarget = false;
        _draggedRow?.ClearValue(OpacityProperty);
        (_grip, _draggedRow, _rail) = (null, null, null);
        if (!e.Canceled && drop is not null && tile is not null && Vm?.Sidebar.MoveTo(tile.Entry, drop.Group, drop.Index) == true) FocusGrip(tile.Entry);
    }

    /// <summary>The place nearest a point: the area it's in (or nearest to), before the first page whose middle is below it, else at its end.</summary>
    private Place? PlaceAt(Point at, AllPageTile dragged)
    {
        var areas = Areas().ToList();
        if (areas.Count == 0) return null;
        static double Away(Rect r, Point p) => Math.Max(0, Math.Max(r.Left - p.X, p.X - r.Right)) + Math.Max(0, Math.Max(r.Top - p.Y, p.Y - r.Bottom));
        var (section, host) = areas.MinBy(a => Away(Box(a.Host), at));
        var rows = Rows(host).Where(r => r.Tile.CanHide && r.Tile != dragged).ToList();
        if (rows.Count == 0) return new Place(section.Group, section.Group.Pages.Count, null, section);
        foreach (var (tile, row) in rows)
        {
            var box = Box(row);
            if (at.Y < box.Top + box.Height / 2) return new Place(section.Group, section.Group.Pages.IndexOf(tile.Entry), new Rect(box.Left, box.Top - 1, box.Width, 2), null);
        }
        var (lastTile, lastRow) = rows[^1];
        var last = Box(lastRow);
        return new Place(section.Group, section.Group.Pages.IndexOf(lastTile.Entry) + 1, new Rect(last.Left, last.Bottom - 1, last.Width, 2), null);
    }

    private void Mark(Place? place)
    {
        if (_drop?.Whole is { } was) was.IsDropTarget = false;
        _drop = place;
        if (place?.Whole is { } whole) whole.IsDropTarget = true;
        if (place?.Line is not { } line)
        {
            DropLine.Visibility = Visibility.Collapsed;
            return;
        }
        DropLine.Width = Math.Max(0, line.Width - 8);
        Canvas.SetLeft(DropLine, line.Left + 4);
        Canvas.SetTop(DropLine, line.Top);
        DropLine.Visibility = Visibility.Visible;
    }

    /// <summary>The arrow keys on a grip move its page one place, into the next area at an edge: dragging without a mouse.</summary>
    private void Grip_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down) || sender is not Thumb { DataContext: AllPageTile tile, IsDragging: false } || Vm is null) return;
        e.Handled = true; // at the very top or bottom too: the arrow mustn't walk the focus off the grip
        if (Vm.Sidebar.MoveBy(tile.Entry, e.Key == Key.Up ? -1 : 1)) FocusGrip(tile.Entry);
    }

    /// <summary>A moved page's row is built anew in its new place: its grip takes the focus back, so the next arrow press carries on from there.</summary>
    private void FocusGrip(NavEntry entry)
    {
        Lists.UpdateLayout();
        foreach (var (_, host) in Areas())
            foreach (var (tile, row) in Rows(host))
            {
                if (tile.Entry != entry || Descendant<Thumb>(row) is not { } grip) continue;
                grip.Focus();
                row.BringIntoView();
                return;
            }
    }

    private IEnumerable<(PageSection Section, FrameworkElement Host)> Areas()
    {
        foreach (var list in new[] { LeftAreas, RightAreas })
            foreach (PageSection section in list.Items)
                if (list.ItemContainerGenerator.ContainerFromItem(section) is FrameworkElement { IsLoaded: true } host) yield return (section, host);
    }

    private static IEnumerable<(AllPageTile Tile, FrameworkElement Row)> Rows(FrameworkElement host)
    {
        if (Descendant<ItemsControl>(host) is not { } pages) yield break;
        foreach (AllPageTile tile in pages.Items)
            if (pages.ItemContainerGenerator.ContainerFromItem(tile) is FrameworkElement row) yield return (tile, row);
    }

    private Rect Box(FrameworkElement element) => element.TransformToAncestor(Lists).TransformBounds(new Rect(element.RenderSize));

    private static FrameworkElement? RowOf(DependencyObject grip)
    {
        for (var at = VisualTreeHelper.GetParent(grip); at is not null; at = VisualTreeHelper.GetParent(at))
            if (at is Button { Name: "Row" } row) return row;
        return null;
    }

    private static T? Descendant<T>(DependencyObject from) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is T found) return found;
            if (Descendant<T>(child) is { } deeper) return deeper;
        }
        return null;
    }
}
