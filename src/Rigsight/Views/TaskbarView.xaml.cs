using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Rigsight.Core;
using Rigsight.Services;
using Rigsight.ViewModels;

namespace Rigsight.Views;

public partial class TaskbarView : UserControl
{
    /// <summary>The reading the colour picker is open for, by id: the list may be made again while it's open (sensors rebuilt).</summary>
    private string? _pickingId;

    private TaskbarSensorRow? Picking => _pickingId is { } id && DataContext is TaskbarViewModel vm ? vm.Sensors.FirstOrDefault(r => r.Id == id) : null;

    /// <summary>Which of its colours the picker is open for: "number", "name" or "tile".</summary>
    private string _pickingPart = "number";

    /// <summary>Side by side from this page width: the readings' rows keep room for their name, look and picture.</summary>
    private const double WideFrom = 1240, RightWidth = 640;

    private void Columns_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Under the readings, the whole taskbar's own title keeps the space it had (its 26 px over it).
        bool wide = Controls.PageColumns.Arrange(Columns, LeftColumn, RightColumn, RightWidth, WideFrom, stackedGap: 0);
        WholeHeader.Height = wide && ReadingsHeader.ActualHeight > 0 ? ReadingsHeader.ActualHeight : double.NaN;
        Follow();
    }

    public TaskbarView()
    {
        InitializeComponent();
        ColorPick.Changed += (number, name, tile) =>
        {
            if (Picking is not { } row || DataContext is not TaskbarViewModel vm) return;
            if (_pickingPart == "tile") { vm.SetTile(row, tile); return; }
            vm.SetColors(row, number, name, tile);
            // A colour picked for its number or name is in use at once: out of grayscale (Default, which drops it, leaves grayscale as it was).
            if (row.IsGray && (_pickingPart == "number" ? number : name) is not null) vm.SetOwnGray(row, false);
        };
        ColorPick.GrayPicked += gray => { if (Picking is { } row) (DataContext as TaskbarViewModel)?.SetOwnGray(row, gray); };
        ColorPick.NoTilePicked += () => { if (Picking is { } row) (DataContext as TaskbarViewModel)?.SetNoTile(row); };
        ColorPick.CustomMade += (kind, hex) => (DataContext as TaskbarViewModel)?.AddCustomColor(kind, hex);
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is TaskbarViewModel old) old.PropertyChanged -= Page_PropertyChanged;
            if (e.NewValue is TaskbarViewModel now) { now.PropertyChanged += Page_PropertyChanged; _page = now; }
        };
        // Tests: the popups drawn see-through, so none shows on the screen (a popup goes on a real screen even from a window
        // placed off it); their pictures are taken from their content.
        if (PopupsUnseen)
            foreach (var pop in new[] { EditorPop, LookPop, PartnerPop, AddPop, ColorPick.Pop }) pop.Child.Opacity = 0;
        Editor.SizeChanged += (_, _) => Follow();
        // They follow their row when the page changes under them: the window moved or resized, the page scrolled, the columns
        // rearranged, rows added or removed above, the "+N" note coming or going (one look per layout pass at most).
        SpotList.LayoutUpdated += (_, _) => Follow();
        PageScroll.ScrollChanged += (_, e) => { if (e.OriginalSource == PageScroll) Follow(); };
        // Closed by itself (a theme change remakes the window's resources, the window going): the page closes it too. The page
        // is kept apart from DataContext, which can be gone by then.
        EditorPop.Closed += (_, _) => { if (_page is { OpenSpot: not null } vm && !_reopening) vm.CloseEditor(); };
        // The preview is the taskbar's own drawing: drawn again each second while the page is seen (its numbers, its graphs).
        _ticker = new Controls.ShownTicker(this, Tick, () => { CloseAddList(); (DataContext as TaskbarViewModel)?.Pause(); });
        Loaded += (_, _) => WatchWindow(true);
        Unloaded += (_, _) => { CloseAddList(); CloseEditor(focusRow: false); WatchWindow(false); };
        // The page scrolling away from the box (the list stays where it opened): closed. The list's own scrolling isn't the page's.
        PageScroll.ScrollChanged += (_, e) => { if (e.OriginalSource == PageScroll && e.VerticalChange != 0) CloseAddList(); };
    }

    private Window? _window;

    /// <summary>The page's view model, kept when DataContext goes (the editor's popup can close after it).</summary>
    private TaskbarViewModel? _page;

    /// <summary>
    /// The keyboard moved inside the editor or its lists, and kept by them: the one asked for last (Esc's way back, the
    /// arrows in a Look's list), which the arrows go on from when the keyboard itself isn't there yet. Tests read it too: a
    /// window that's never in front gives a popup no keyboard of its own.
    /// </summary>
    internal FrameworkElement? FocusAsked { get; private set; }

    private void Ask(UIElement? e)
    {
        if (e is null) return;
        FocusAsked = e as FrameworkElement;
        e.Focus();
    }

    /// <summary>Tests: every popup of the page see-through (see the constructor). Set before the page is made.</summary>
    internal static bool PopupsUnseen { get; set; }

    /// <summary>
    /// The preview and pictures drawn again, at the page's own pixels: the screen's scale times the app's zoom (the whole
    /// page is scaled by Ctrl + wheel, so a picture drawn at the taskbar's size would be stretched and smeared).
    /// </summary>
    private void Tick()
    {
        if (DataContext is not TaskbarViewModel vm) return;
        try
        {
            if (PresentationSource.FromVisual(this) is { CompositionTarget: { } target } && Window.GetWindow(this) is { } window)
            {
                var toWindow = TransformToAncestor(window);
                double zoom = (toWindow.Transform(new Point(100, 0)) - toWindow.Transform(new Point(0, 0))).Length / 100;
                vm.PageScale = zoom * target.TransformToDevice.M11;
                // The floating lists (a reading's looks) are zoomed with the page too: a popup takes its parent's scale. Drawn at
                // the screen's scale alone, at 110% their pictures were stretched a tenth, pixel by pixel, with every tenth column
                // twice, so stems came out thick and thin ("very blurry and distorted", the user, 2026-11-20).
                vm.PopupScale = vm.PageScale;
            }
        }
        catch (InvalidOperationException) { /* not in the window yet */ }
        vm.Tick();
    }

    private readonly Controls.ShownTicker _ticker;

    /// <summary>The preview is being drawn each second (for tests).</summary>
    internal bool Live => _ticker.Running;

    /// <summary>A size the taskbar is too short for: Windows' taskbar settings, where "Show smaller taskbar buttons" is.</summary>
    private void OpenTaskbarSettings_Click(object sender, RoutedEventArgs e) => Rigsight.Services.TaskbarBar.OpenSettings();

    /// <summary>The window's clicks, another window coming to the front, and moves close the "Add a reading" list, as the title bar's ask drop's.</summary>
    private void WatchWindow(bool on)
    {
        if (_window is { } old)
        {
            old.PreviewMouseDown -= Window_PreviewMouseDown;
            old.PreviewKeyDown -= Window_PreviewKeyDown;
            old.Deactivated -= Window_Away;
            old.LocationChanged -= Window_Away;
            old.StateChanged -= Window_Away;
            old.Deactivated -= Window_Left;
            old.LocationChanged -= Window_Moved;
            old.SizeChanged -= Window_Moved;
            _window = null;
        }
        if (!on || Window.GetWindow(this) is not { } window) return;
        _window = window;
        window.PreviewMouseDown += Window_PreviewMouseDown;
        window.PreviewKeyDown += Window_PreviewKeyDown;
        window.Deactivated += Window_Away;
        window.LocationChanged += Window_Away;
        window.StateChanged += Window_Away;
        window.Deactivated += Window_Left;
        window.LocationChanged += Window_Moved;
        window.SizeChanged += Window_Moved;
    }

    /// <summary>Another window to the front (a click outside RigSight): the editor and its lists close, as Windows' own popups do.</summary>
    private void Window_Left(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        // RigSight's own window coming to the front (one of its popups) is no click outside.
        if (OursInFront()) return;
        CloseLooks();
        CloseEditor(focusRow: false);
    }, System.Windows.Threading.DispatcherPriority.Input);

    /// <summary>Whether the window in front is one of this app's (a popup of its own, its own window).</summary>
    private static bool OursInFront()
    {
        var front = GetForegroundWindow();
        if (front == IntPtr.Zero) return false;
        GetWindowThreadProcessId(front, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    /// <summary>The window moved or resized: the editor and its list follow their row (a popup stays where it was put).</summary>
    private void Window_Moved(object? sender, EventArgs e) => Follow();

    /// <summary>A click anywhere in the window but the box (the list is a window of its own: its clicks don't come here).</summary>
    private void Window_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (AddPop.IsOpen && !AddSearchText.IsMouseOver) CloseAddList();
        // The editor and a Look's list close on a click anywhere else (a click on a row or a reading on the preview opens that one).
        var at = e.OriginalSource as DependencyObject;
        // The editor's own floating lists (its colours, Paired with) are windows of their own: inside them is inside it.
        if (InEditorsPopups(at)) return;
        if (LookPop.IsOpen && !Within(at, LookPop)) CloseLooks();
        if (EditorPop.IsOpen && !Within(at, EditorPop) && !Within(at, LookPop) && !OpensASpot(at)) CloseEditor(focusRow: false);
    }

    /// <summary>
    /// Esc closes the innermost: the colour picker or the Paired with list (the keyboard back on what opened it), then a
    /// Look's list (back on its Look button), then the editor (back on its row). The add box's own list is its own.
    /// </summary>
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || AddPop.IsOpen) return;
        if (ColorPick.Pop.IsOpen || PartnerPop.IsOpen || InEditorsPopups(e.OriginalSource as DependencyObject))
        {
            var back = (ColorPick.Pop.IsOpen ? ColorPick.Pop.PlacementTarget : PartnerPop.IsOpen ? PartnerPop.PlacementTarget : null) as UIElement;
            ColorPick.Pop.IsOpen = false;
            PartnerPop.IsOpen = false;
            Ask(back);
            e.Handled = true;
        }
        else if (LookPop.IsOpen)
        {
            var button = _looksUnder;
            CloseLooks();
            Ask(button);
            e.Handled = true;
        }
        else if (EditorPop.IsOpen) { CloseEditor(focusRow: true); e.Handled = true; }
    }

    /// <summary>Within the colour picker or the Paired with list (each a popup of its own, its tree reached through the popup).</summary>
    private bool InEditorsPopups(DependencyObject? d) => Within(d, ColorPick.Pop) || Within(d, PartnerPop);

    private void Window_Away(object? sender, EventArgs e) => CloseAddList();

    private void CloseAddList() => AddPop.IsOpen = false;

    // ── The reading's editor (1.27): a popup of its own under its row, over everything, the page under it never moving or
    // growing; Esc, its close button, a click outside or another window closes it, and the keyboard goes back to the row ──

    private void Page_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TaskbarViewModel.OpenSpot)) Dispatcher.BeginInvoke(ShowEditor, System.Windows.Threading.DispatcherPriority.Loaded);
        // Once the new picture is laid out (it may be wider or narrower than the last).
        else if (e.PropertyName == nameof(TaskbarViewModel.PreviewImage)) Dispatcher.BeginInvoke(() => Outline(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The spot whose editor was last shown (its row gets the keyboard back when it closes).</summary>
    private string? _shownKey;

    /// <summary>When the editor last opened on a row (its row may still be scrolling into view).</summary>
    private long _openedAt;

    /// <summary>The editor is being moved to another row: its popup closing on the way isn't a close.</summary>
    private bool _reopening;

    /// <summary>The editor's room round its card for its shadow (its margin), so its card, not its shadow, sits where it's put.</summary>
    private Thickness EditorRoom => Editor.Margin;

    /// <summary>From the row's right side to the editor's (the mock-up's place, so it never covers the row's picture).</summary>
    internal const double EditorInset = 70;

    /// <summary>The editor's top over its row's bottom.</summary>
    internal const double EditorOverlap = 6;

    private void ShowEditor()
    {
        if (DataContext is not TaskbarViewModel vm) return;
        if (vm.OpenSpot is not { } spot)
        {
            bool hadFocus = Editor.IsKeyboardFocusWithin || LookPanel.IsKeyboardFocusWithin;
            CloseLooks();
            EditorPop.IsOpen = false;
            if (hadFocus) FocusRow(_shownKey);
            _shownKey = null;
            Outline();
            return;
        }
        bool fresh = !EditorPop.IsOpen || _shownKey != spot.Key;
        _shownKey = spot.Key;
        if (fresh) CloseLooks();
        Dispatcher.BeginInvoke(() =>
        {
            if (DataContext is not TaskbarViewModel { OpenSpot: { } now } || now.Key != spot.Key || RowOf(now) is not { } at) return;
            // Opened from the preview with its row out of view: the row comes into view first, so the editor has it to sit under.
            if (fresh && !InView(at)) at.BringIntoView();
            if (fresh) _openedAt = Environment.TickCount64;
            PlaceEditor(at);
            if (!EditorPop.IsOpen) EditorPop.IsOpen = true;
            Outline();
            // Opened from the keyboard (Enter or Space on its row): the keyboard goes into it.
            if (fresh && _openedByKey)
                Dispatcher.BeginInvoke(() => { FocusAsked = Editor; Editor.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); }, System.Windows.Threading.DispatcherPriority.Input);
            _openedByKey = false;
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The editor opened from the keyboard (Enter or Space on its row's button).</summary>
    private bool _openedByKey;

    /// <summary>
    /// Under its row, its right side <see cref="EditorInset"/> in from the row's and its top <see cref="EditorOverlap"/> over the
    /// row's bottom; above the row when there's no room under it on the screen, and kept on the screen (the popup's own
    /// placement does both, in the screen's own scaling). The page's zoom is the popup's too.
    /// </summary>
    private void PlaceEditor(FrameworkElement row)
    {
        var room = EditorRoom;
        bool moved = !ReferenceEquals(EditorPop.PlacementTarget, row);
        if (moved && EditorPop.IsOpen)
        {
            // Another reading: the editor moves to its row without closing.
            _reopening = true;
            EditorPop.PlacementTarget = row;
            _reopening = false;
        }
        else if (moved) EditorPop.PlacementTarget = row;
        double h = Math.Round(row.ActualWidth - EditorInset - Editor.Width - room.Left), v = -EditorOverlap - room.Top;
        // Taller than the work area of the screen its row is on: it scrolls inside.
        EditorScroll.MaxHeight = Math.Max(200, WorkHeight(row) - room.Top - room.Bottom - 16);
        if (EditorPop.HorizontalOffset != h || EditorPop.VerticalOffset != v)
        {
            EditorPop.HorizontalOffset = h;
            EditorPop.VerticalOffset = v;
        }
        else if (moved || Where(row) != _rowWas) Nudge(EditorPop);
        _rowWas = Where(row);
    }

    /// <summary>Where the editor's row was last placed by, on the screen (moving it when it hasn't moved would be a layout pass, which calls Follow again).</summary>
    private (Point, double, double) _rowWas, _dropWas;

    private static (Point, double, double) Where(FrameworkElement e)
    {
        try { return (e.PointToScreen(new Point(0, 0)), e.ActualWidth, e.ActualHeight); }
        catch (InvalidOperationException) { return default; }
    }

    /// <summary>
    /// The height of the work area of the monitor <paramref name="row"/> is on, in the editor's own units: that monitor's
    /// pixels at its own scaling, and the page's zoom (the popup takes it from its row).
    /// </summary>
    private double WorkHeight(FrameworkElement row)
    {
        try
        {
            var at = row.PointToScreen(new Point(row.ActualWidth / 2, row.ActualHeight / 2));
            var monitor = MonitorFromPoint(new PointStruct { X = (int)at.X, Y = (int)at.Y }, 2 /* nearest */);
            var info = new MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<MonitorInfo>() };
            if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
            {
                double scale = GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : System.Windows.Media.VisualTreeHelper.GetDpi(row).DpiScaleY;
                double zoom = DataContext is TaskbarViewModel vm ? vm.PageScale / System.Windows.Media.VisualTreeHelper.GetDpi(row).DpiScaleY : 1;
                return (info.Work.Bottom - info.Work.Top) / scale / Math.Max(0.25, zoom);
            }
        }
        catch (InvalidOperationException) { }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        return SystemParameters.WorkArea.Height;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct PointStruct { public int X, Y; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct RectStruct { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public RectStruct Monitor, Work; public uint Flags; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(PointStruct point, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [System.Runtime.InteropServices.DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    /// <summary>A popup placed again where its target is now (it doesn't follow a target that moves by itself).</summary>
    private static void Nudge(System.Windows.Controls.Primitives.Popup pop)
    {
        if (!pop.IsOpen) return;
        double h = pop.HorizontalOffset;
        pop.HorizontalOffset = h + 0.01;
        pop.HorizontalOffset = h;
    }

    private bool _following;

    /// <summary>
    /// The editor and a Look's list placed again by their row and dropdown, once the page has settled; the row scrolled out of
    /// the page's view, they close (as the add list does), so they never float over nothing.
    /// </summary>
    private void Follow()
    {
        if (_following || !EditorPop.IsOpen && !LookPop.IsOpen) return;
        _following = true;
        Dispatcher.BeginInvoke(() =>
        {
            _following = false;
            if (DataContext is not TaskbarViewModel { OpenSpot: { } spot } || RowOf(spot) is not { } row) return;
            if (!row.IsVisible || !InView(row))
            {
                // Just opened, its row still on its way into view (the page scrolling to it): wait for it, don't close.
                if (Environment.TickCount64 - _openedAt < 1000) { if (row.IsVisible) row.BringIntoView(); Follow(); return; }
                CloseLooks();
                CloseEditor(focusRow: false);
                return;
            }
            if (EditorPop.IsOpen) PlaceEditor(row);
            if (LookPop.IsOpen && _looksUnder is { } drop && Where(drop) != _dropWas)
            {
                _dropWas = Where(drop);
                Nudge(LookPop);
            }
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Whether any of <paramref name="row"/> is in the page's view.</summary>
    private bool InView(FrameworkElement row)
    {
        try
        {
            var box = row.TransformToVisual(PageScroll).TransformBounds(new Rect(0, 0, row.ActualWidth, row.ActualHeight));
            return box.Bottom > 0 && box.Top < PageScroll.ViewportHeight;
        }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>A spot's row on the page.</summary>
    private FrameworkElement? RowOf(TaskbarSpot spot) => SpotList.ItemContainerGenerator.ContainerFromItem(spot) as FrameworkElement;

    private void EditorClose_Click(object sender, RoutedEventArgs e) => CloseEditor(focusRow: true);

    private void CloseEditor(bool focusRow)
    {
        if (DataContext is not TaskbarViewModel vm || vm.OpenSpot is null) return;
        string? key = _shownKey;
        bool hadFocus = Editor.IsKeyboardFocusWithin || LookPanel.IsKeyboardFocusWithin;
        CloseLooks();
        EditorPop.IsOpen = false;
        vm.CloseEditor();
        if (focusRow || hadFocus) Dispatcher.BeginInvoke(() => FocusRow(key), System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>The keyboard back on a spot's row (by its key: the list may have been made again).</summary>
    private void FocusRow(string? key)
    {
        if (key is null || DataContext is not TaskbarViewModel vm || vm.Spots.FirstOrDefault(s => s.Key == key) is not { } spot || RowOf(spot) is not { } row) return;
        if (Find<Button>(row, b => b.Name == "HeadButton") is { } head) head.Focus();
    }

    private static T? Find<T>(DependencyObject root, Func<T, bool> where) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t && where(t)) return t;
            if (Find(child, where) is { } found) return found;
        }
        return null;
    }

    /// <summary>
    /// Whether <paramref name="d"/> is <paramref name="panel"/> or inside it: up the visual tree, and where it ends (a
    /// popup's own window) on through the logical tree, so what's in a popup counts as inside the popup and what holds it.
    /// </summary>
    private static bool Within(DependencyObject? d, DependencyObject panel)
    {
        for (; d is not null; d = Up(d))
            if (d == panel) return true;
        return false;
    }

    private static DependencyObject? Up(DependencyObject d) =>
        // A popup's content goes to its popup (its window's root has no parent of its own).
        LogicalTreeHelper.GetParent(d) is System.Windows.Controls.Primitives.Popup popup ? popup
        : (d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(d) : null)
            ?? LogicalTreeHelper.GetParent(d);

    /// <summary>A click that opens a spot itself: on a row (not its remove or its handle's drag) or on the preview.</summary>
    private bool OpensASpot(DependencyObject? d)
    {
        for (; d is not null; d = Up(d))
        {
            if (d == PreviewPic) return true;
            if (d is Button { Name: "QuickX" }) return false;
            if (d is FrameworkElement { Name: "Head" }) return true;
            if (d == SpotList) return false;
        }
        return false;
    }

    // ── The preview: a click on a reading opens its editor; the one under the pointer and the open one outlined ──

    private TaskbarSpot? SpotUnder(MouseEventArgs e) =>
        DataContext is TaskbarViewModel vm && PreviewPic.ActualWidth > 0 ? vm.SpotAt(e.GetPosition(PreviewPic).X / PreviewPic.ActualWidth) : null;

    private void Preview_Move(object sender, MouseEventArgs e) => Outline(HoverOutline, SpotUnder(e)?.Key, 0.35);

    private void Preview_Leave(object sender, MouseEventArgs e) => HoverOutline.Visibility = Visibility.Collapsed;

    private void Preview_Click(object sender, MouseButtonEventArgs e)
    {
        if (PreviewPic.ActualWidth > 0 && OpenFromPreview(e.GetPosition(PreviewPic).X / PreviewPic.ActualWidth)) e.Handled = true;
    }

    /// <summary>A click <paramref name="at"/> across the preview (0 to 1): the reading there opens its editor, as its row would.</summary>
    internal bool OpenFromPreview(double at)
    {
        if (DataContext is not TaskbarViewModel vm || vm.SpotAt(at) is not { } spot) return false;
        vm.Open(spot);
        return true;
    }

    /// <summary>The open spot's soft outline on the preview, drawn again with each picture (its readings change width).</summary>
    private void Outline() => Outline(OpenOutline, (DataContext as TaskbarViewModel)?.OpenSpot?.Key, 0.55);

    private void Outline(Border outline, string? key, double strength)
    {
        if (key is null || DataContext is not TaskbarViewModel vm || PreviewPic.ActualWidth <= 0
            || vm.PreviewSpots.FirstOrDefault(p => p.Key == key) is not { Key: not null } at)
        {
            outline.Visibility = Visibility.Collapsed;
            return;
        }
        double w = PreviewPic.ActualWidth, h = PreviewPic.ActualHeight;
        var ink = vm.TaskbarLight ? System.Windows.Media.Colors.Black : System.Windows.Media.Colors.White;
        outline.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb((byte)(strength * 255), ink.R, ink.G, ink.B));
        Canvas.SetLeft(outline, Math.Round(at.Left * w) - 1.5);
        Canvas.SetTop(outline, 1);
        outline.Width = Math.Max(4, Math.Round((at.Right - at.Left) * w) + 3);
        outline.Height = Math.Max(4, h - 2);
        outline.Visibility = Visibility.Visible;
    }

    // ── A reading's looks: a popup of its own under its Look ──

    private FrameworkElement? _looksUnder;

    /// <summary>
    /// The wheel over a floating list (or the editor) scrolls that one alone: a popup is a window of its own whose events
    /// still reach the page, which scrolled too once the list reached its end. It glides as every other list does (SmoothWheel).
    /// </summary>
    private void List_Wheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not DependencyObject d) return;
        e.Handled = true;
        if (FindScroll(d) is not { ScrollableHeight: > 0 } scroll) return;
        if (!Controls.SmoothWheel.TryGlide(scroll, e.Delta) && !Controls.SmoothWheel.TryPart(scroll, e.Delta))
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset - (Controls.SmoothWheel.ByItem(scroll) ? Math.Sign(e.Delta) * 3 : e.Delta / 3.0));
    }

    private static ScrollViewer? FindScroll(DependencyObject d)
    {
        if (d is ScrollViewer s) return s;
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
            if (FindScroll(System.Windows.Media.VisualTreeHelper.GetChild(d, i)) is { } found) return found;
        return null;
    }

    private void Choice_Click(object sender, RoutedEventArgs e)
    {
        var button = _looksUnder;
        var choice = (sender as FrameworkElement)?.DataContext as TaskbarChoice; // before the list goes (and the button's DataContext with it)
        if (choice is { Enabled: false }) return;
        CloseLooks();
        choice?.Pick();
        // The keyboard stays in the editor, on the Look it came from.
        if (button is { IsVisible: true }) Ask(button);
    }

    /// <summary>
    /// A reading's look: every look, grouped, each with its small picture, the ones it can't have greyed with why; under its
    /// dropdown (its left edge under the picture beside it), above it when the screen has no room under it. Picked again, it closes.
    /// </summary>
    private void Look_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TaskbarSensorRow row } button) return;
        if (LookPop.IsOpen && _looksUnder == button) { CloseLooks(); return; }
        _looksUnder = button;
        LookItems.ItemsSource = row.LookList();
        LookPop.PlacementTarget = button;
        // The list's pictures in line with the one beside the dropdown (32 and its 10 px gap), its shadow's room outside it.
        LookPop.HorizontalOffset = -(LookGlyphs.Width + 10) - LookPanel.Margin.Left - 6;
        LookPop.VerticalOffset = 4 - LookPanel.Margin.Top;
        LookPop.IsOpen = true;
        _dropWas = Where(button);
        LookScroll.ScrollToTop();
        LookPanel.UpdateLayout();
        // The one in use in view, with the keyboard on it: the arrows move through the list, Enter picks, Esc goes back.
        if ((LookChoices().FirstOrDefault(b => b.DataContext is TaskbarChoice { Selected: true, Enabled: true }) ?? LookChoices().FirstOrDefault(b => b.IsEnabled)) is { } picked)
        {
            picked.BringIntoView();
            Ask(picked);
        }
    }

    /// <summary>The looks' buttons in the open list, in order.</summary>
    private List<Button> LookChoices() => [.. Find(LookItems)];

    private static IEnumerable<Button> Find(DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is Button { DataContext: TaskbarChoice { IsChoice: true } } b) { yield return b; continue; }
            foreach (var found in Find(child)) yield return found;
        }
    }

    /// <summary>Up and Down move through the looks that can be picked (the list's own scrolling follows).</summary>
    private void LookItems_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down)) return;
        var all = LookChoices().Where(b => b.IsEnabled).ToList();
        // The one with the keyboard (or, before it gets there, the one last asked for).
        int at = all.FindIndex(b => b.IsKeyboardFocused);
        if (at < 0) at = all.FindIndex(b => ReferenceEquals(b, FocusAsked));
        int to = at < 0 ? 0 : Math.Clamp(at + (e.Key == Key.Down ? 1 : -1), 0, all.Count - 1);
        if (to < all.Count)
        {
            Ask(all[to]);
            all[to].BringIntoView();
        }
        e.Handled = true;
    }

    private void CloseLooks()
    {
        LookPop.IsOpen = false;
        LookItems.ItemsSource = null;
        _looksUnder = null;
    }

    // A reading's label: kept as it's typed; left empty, RigSight's word comes back (never while it's being typed).

    private void Label_Focus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TaskbarSensorRow row }) row.Typing = true;
    }

    private void Label_Left(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TaskbarSensorRow row }) row.Typing = false;
    }

    /// <summary>Enter is done: the label is kept, the box stays.</summary>
    private void Label_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox { DataContext: TaskbarSensorRow row } box) return;
        row.Typing = false;
        row.Typing = true;
        box.SelectAll();
        e.Handled = true;
    }

    private TaskbarSpot? _pairFor;

    /// <summary>Paired with: every reading of this PC, a search box over them, under the button.</summary>
    private void Partner_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TaskbarSpot spot } button) return;
        _pairFor = spot;
        PartnerSearch.Text = "";
        FillPartners();
        PartnerPop.PlacementTarget = button;
        PartnerPop.IsOpen = true;
    }

    private void FillPartners()
    {
        if (_pairFor is not { } spot || DataContext is not TaskbarViewModel vm) return;
        var items = vm.PartnerItems(spot, PartnerSearch.Text);
        PartnerList.ItemsSource = items;
        PartnerEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PartnerPop_Opened(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() => { PartnerSearch.Focus(); Keyboard.Focus(PartnerSearch); },
        System.Windows.Threading.DispatcherPriority.Input);

    private void PartnerSearch_Changed(object sender, TextChangedEventArgs e) => FillPartners();

    private void PartnerSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        PartnerPop.IsOpen = false;
        e.Handled = true;
    }

    private void PartnerPick_Click(object sender, RoutedEventArgs e)
    {
        PartnerPop.IsOpen = false;
        if (sender is FrameworkElement { DataContext: TaskbarPartnerItem { Pick: { } pick } }) pick();
    }

    /// <summary>A reading's swatch (Number, Name or Tile): the picker for that colour alone, under it.</summary>
    private void Swatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TaskbarSensorRow row, CommandParameter: string part } button || DataContext is not TaskbarViewModel vm) return;
        _pickingId = row.Id;
        _pickingPart = part;
        ColorPick.OpenPart(button, part, row.Name, row.IsTemperature, row.NumberColor, row.NameColor, row.TileColor, TaskbarViewModel.PartHex(row.Part),
            Lang.T("Default puts back RigSight's colors."), vm.NumberCustomColors, vm.NameCustomColors, vm.TileCustomColors,
            row.SecondWord.ToUpper(System.Globalization.CultureInfo.CurrentCulture), row.IsGray, !row.OnTile);
    }

    /// <summary>
    /// A click anywhere on a row's head opens its editor: its edges and the room round its picture too, not only its words
    /// (a plain click on the handle too; the quick remove and a drag keep their own). Its button opens it from the keyboard.
    /// </summary>
    private void Head_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TaskbarSpot spot } head || _dragged) { _dragged = false; return; }
        for (var d = e.OriginalSource as DependencyObject; d is not null && d != head; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
            if (d is System.Windows.Controls.Primitives.ButtonBase { Name: not "HeadButton" }) return;
        spot.OpenCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>Enter or Space on a row: the editor opens with the keyboard in it.</summary>
    private void HeadButton_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space) _openedByKey = true;
    }

    /// <summary>A drag just ended on the handle: the button coming up after it isn't a click.</summary>
    private bool _dragged;

    // ── Moving a spot: drag its handle onto another row (a line shows where it goes), or the arrow keys on the handle ──

    private Point _gripAt;
    private TaskbarSpot? _gripSpot;

    private void Grip_Down(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TaskbarSpot spot } grip) return;
        _gripSpot = spot;
        _dragged = false;
        _gripAt = e.GetPosition(this);
        grip.Focus();
    }

    private void Grip_Move(object sender, MouseEventArgs e)
    {
        if (_gripSpot is not { } spot || e.LeftButton != MouseButtonState.Pressed || sender is not DependencyObject grip) return;
        var at = e.GetPosition(this);
        if (Math.Abs(at.Y - _gripAt.Y) < SystemParameters.MinimumVerticalDragDistance && Math.Abs(at.X - _gripAt.X) < SystemParameters.MinimumHorizontalDragDistance) return;
        _gripSpot = null;
        _dragged = true;
        DragDrop.DoDragDrop(grip, new DataObject(typeof(TaskbarSpot), spot), DragDropEffects.Move);
        ClearDropLines();
    }

    private void Grip_Key(object sender, KeyEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TaskbarSpot spot } || DataContext is not TaskbarViewModel vm) return;
        int by = e.Key switch { Key.Up => -1, Key.Down => 1, _ => 0 };
        if (by == 0) return;
        e.Handled = true;
        string key = spot.Key;
        vm.MoveSpot(spot, vm.Spots.IndexOf(spot) + by);
        // The list was made again: the handle of the same spot keeps the focus, for the next press.
        Dispatcher.BeginInvoke(() =>
        {
            if (vm.Spots.FirstOrDefault(s => s.Key == key) is { } moved && SpotList.ItemContainerGenerator.ContainerFromItem(moved) is DependencyObject row
                && FindGrip(row) is { } grip) grip.Focus();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static FrameworkElement? FindGrip(DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement { Focusable: true } f && f.Cursor == Cursors.SizeAll) return f;
            if (FindGrip(child) is { } found) return found;
        }
        return null;
    }

    /// <summary>Above or below a row: by which half of it the pointer is in.</summary>
    private static bool Above(FrameworkElement row, DragEventArgs e) => e.GetPosition(row).Y < row.ActualHeight / 2;

    private void Spot_DragOver(object sender, DragEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TaskbarSpot target } row || e.Data.GetData(typeof(TaskbarSpot)) is not TaskbarSpot dragged || dragged == target)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        bool above = Above(row, e);
        ClearDropLines();
        target.DropAbove = above;
        target.DropBelow = !above;
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void Spot_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TaskbarSpot target }) target.DropAbove = target.DropBelow = false;
    }

    private void Spot_Drop(object sender, DragEventArgs e)
    {
        ClearDropLines();
        if (sender is not FrameworkElement { DataContext: TaskbarSpot target } row || e.Data.GetData(typeof(TaskbarSpot)) is not TaskbarSpot dragged
            || dragged == target || DataContext is not TaskbarViewModel vm) return;
        int from = vm.Spots.IndexOf(dragged), at = vm.Spots.IndexOf(target);
        int to = Above(row, e) ? at : at + 1;
        if (from < to) to--; // it leaves its place first
        vm.MoveSpot(dragged, to);
        e.Handled = true;
    }

    private void ClearDropLines()
    {
        if (DataContext is not TaskbarViewModel vm) return;
        foreach (var spot in vm.Spots) spot.DropAbove = spot.DropBelow = false;
    }

    // ── Adding ──

    /// <summary>The "Add a reading" box: its list floats under it while it has the focus or is typed in.</summary>
    private void AddBox_Focus(object sender, RoutedEventArgs e) => AddPop.IsOpen = true;

    /// <summary>A click in the box after its list was closed (Esc, a click elsewhere) while it kept the focus: the list again.</summary>
    private void AddBox_Click(object sender, MouseButtonEventArgs e)
    {
        if (AddSearchText.IsKeyboardFocusWithin) AddPop.IsOpen = true;
    }

    private void AddBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { CloseAddList(); e.Handled = true; }
        else if (e.Key == Key.Tab) CloseAddList(); // on to the next control
        else AddPop.IsOpen = true;
    }
}
