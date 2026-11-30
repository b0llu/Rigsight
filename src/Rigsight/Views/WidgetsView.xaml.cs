using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Core.Settings;
using Rigsight.ViewModels;

namespace Rigsight.Views;

/// <summary>
/// The Widgets page and its editor. The page, in two panes (approved mock-up UckKnwokm5kF7JjdjHZpqd): the list and the
/// settings for all widgets on the left, the picked widget with its map of the screens on the right. The editor, a page
/// of its own: tiles dragged and resized on the canvas by whole cells, the keyboard for the picked tile, and the shortcut
/// keys recorded here.
/// </summary>
public partial class WidgetsView : UserControl
{
    private WidgetsViewModel? _vm;

    public WidgetsView()
    {
        InitializeComponent();
        // The picked widget's picture is live while the page is seen.
        _ticker = new Controls.ShownTicker(this, () => _vm?.Tick(), () => _vm?.StopLive());
        IsVisibleChanged += (_, _) => TabShown();
        DataContextChanged += (_, _) => Watch(DataContext as WidgetsViewModel);
        Loaded += (_, _) =>
        {
            Watch(DataContext as WidgetsViewModel);
            WatchWindow(true);
            if (_vm is null) return;
            _vm.PageShown = IsVisible;
            if (!IsVisible) return;
            _vm.LoadMap();
            _vm.Editor?.Resume();
        };
        Unloaded += (_, _) =>
        {
            WatchWindow(false);
            if (_vm is not null)
            {
                _vm.Editor?.Pause();
                _vm.PageShown = false;
                // A shortcut left waiting for its keys doesn't wait on another page and take the keys back here.
                _vm.Recording = null;
            }
            Watch(null);
        };
        Map.Moved += (id, x, y) => _vm?.MoveWidget(id, x, y);
        BackgroundPick.Changed += (color, _, _) => _vm?.Editor?.SetBackground(color);
        BackgroundPick.CustomMade += (_, hex) => _vm?.Editor?.AddBackgroundCustom(hex);
        PreviewKeyDown += RecordShortcut;
        PreviewMouseDown += (_, e) => KeepTyped(e.OriginalSource as DependencyObject);
    }

    private readonly Controls.ShownTicker _ticker;

    /// <summary>The picked widget's picture is being drawn each second (for tests).</summary>
    internal bool Live => _ticker.Running;

    /// <summary>
    /// The page as a tab: another tab picked doesn't unload it, so what Loaded and Unloaded do is done here too (the editor's
    /// picture stops being drawn, the map isn't kept up, a shortcut stops waiting for its keys).
    /// </summary>
    private void TabShown()
    {
        if (!IsLoaded || _vm is null || _vm.PageShown == IsVisible) return;
        _vm.PageShown = IsVisible;
        if (IsVisible)
        {
            _vm.LoadMap();
            _vm.Editor?.Resume();
            return;
        }
        _vm.Editor?.Pause();
        _vm.Recording = null;
    }

    private Window? _window;

    /// <summary>Minimizing doesn't unload the page: the open editor's picture stops being drawn until the window is back.</summary>
    private void WatchWindow(bool on)
    {
        if (_window is { } old) old.StateChanged -= Window_StateChanged;
        _window = on ? Window.GetWindow(this) : null;
        if (_window is { } window) window.StateChanged += Window_StateChanged;
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (_vm?.Editor is not { } editor || sender is not Window window) return;
        if (window.WindowState == WindowState.Minimized || !IsVisible) editor.Pause();
        else editor.Resume();
    }

    /// <summary>
    /// A press anywhere but in a box that's saved when it's left (the name, a note, a short name) saves what was typed in
    /// it first. Most buttons here don't take the keyboard, so the box was never left: a click on another tile in the list,
    /// on Whole widget or on Back showed the next thing and what was typed was lost.
    /// </summary>
    private void KeepTyped(DependencyObject? pressed)
    {
        // A word in a text (a Run) isn't on the visual tree: the text it's in is.
        while (pressed is not null and not Visual) pressed = LogicalTreeHelper.GetParent(pressed);
        // The readings' names in a tile's settings too (see NameRow): each a box in the list of them.
        var boxes = new List<TextBox> { NameBox, NoteBox };
        void Find(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is TextBox { DataContext: NameRow } box) boxes.Add(box);
                else Find(child);
            }
        }
        Find(NameRowsList);
        foreach (var box in boxes)
            if (box.GetBindingExpression(TextBox.TextProperty) is { IsDirty: true } typed && (pressed is null || !box.IsAncestorOf(pressed)))
                typed.UpdateSource();
    }

    private void Watch(WidgetsViewModel? vm)
    {
        if (_vm is not null) _vm.PropertyChanged -= OnViewModelChanged;
        _vm = vm;
        if (vm is null) return;
        vm.PropertyChanged += OnViewModelChanged;
        SetUpEditor();
    }

    // Enter in the place box searches; Enter in the web address box adds it.
    private void PlaceBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _vm?.Editor is not { } ed) return;
        e.Handled = true;
        ed.FindPlaceCommand.Execute(null);
    }

    private void NewLink_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _vm?.Editor is not { } ed) return;
        e.Handled = true;
        ed.AddWebLinkCommand.Execute(null);
    }

    // The Add widget pop-up opens with its search ready to type in.
    private void AddPopup_Opened(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() => { AddSearch.Focus(); Keyboard.Focus(AddSearch); }, System.Windows.Threading.DispatcherPriority.Input);

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The picked widget's row is shown in the list (one just added, or picked on the map, may be below its end).
        if (e.PropertyName is nameof(WidgetsViewModel.Picked))
        {
            Dispatcher.BeginInvoke(() => { if (_vm?.Picked is { } picked) MineList.ScrollIntoView(picked); }, System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }
        if (e.PropertyName != nameof(WidgetsViewModel.Editor)) return;
        SetUpEditor();
        // The editor opens at its top, and the page comes back where it was.
        EditorScroll.ScrollToTop();
        if (_vm?.Editor is not null) Dispatcher.BeginInvoke(() => CanvasScroll.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The widget's own background colour: the picker the Taskbar page uses, floating from its button.</summary>
    private void BackgroundPick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button || _vm?.Editor is not { } ed) return;
        BackgroundPick.OpenOne(button, ed.BackgroundLabel, ed.BackgroundColor, WidgetEditorViewModel.BackgroundColors, ed.BackgroundCustoms);
    }

    /// <summary>Enter in a reading's name keeps it; Esc puts back what it was (as on All sensors).</summary>
    private void RenameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box) return;
        if (e.Key == Key.Enter) box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        else if (e.Key == Key.Escape) box.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
        else return;
        Keyboard.ClearFocus();
        e.Handled = true;
    }

    /// <summary>The editor draws the widget pixel for pixel at this screen's scale, as wide as the canvas is.</summary>
    private void SetUpEditor()
    {
        if (_vm?.Editor is not { } ed) return;
        ed.ScreenScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (CanvasFrame.ActualWidth > 0) ed.CanvasWidth = CanvasFrame.ActualWidth;
    }

    /// <summary>Enter in a to-do list's add box adds the item (and the box stays, for the next one).</summary>
    private void NewTodo_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _vm?.Editor is not { } ed) return;
        if (sender is TextBox box) box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        ed.AddTodoCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>The reading list just opened: typing goes to its search at once.</summary>
    private void ReadingPicker_Opened(object? sender, EventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.Popup { Child: ContentControl host }) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (FindDown<TextBox>(host) is { } box) { box.Focus(); Keyboard.Focus(box); }
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private static T? FindDown<T>(DependencyObject d) where T : DependencyObject
    {
        if (d is T t) return t;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            if (FindDown<T>(VisualTreeHelper.GetChild(d, i)) is { } found) return found;
        return null;
    }

    private void CanvasFrame_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_vm?.Editor is { } ed && e.NewSize.Width > 0) ed.CanvasWidth = e.NewSize.Width;
        // Inside the card's rounded top corners: the backdrop, and a widget scrolled under them, stay in (the user,
        // 2026-11-10: the preview's box went outside its card).
        if (sender is Border frame && e.NewSize.Width > 0 && e.NewSize.Height > 0)
        {
            double r = frame.CornerRadius.TopLeft, w = e.NewSize.Width, h = e.NewSize.Height;
            var figure = new PathFigure { StartPoint = new Point(0, h), IsClosed = true };
            figure.Segments.Add(new LineSegment(new Point(0, r), false));
            figure.Segments.Add(new ArcSegment(new Point(r, 0), new Size(r, r), 0, false, SweepDirection.Clockwise, false));
            figure.Segments.Add(new LineSegment(new Point(w - r, 0), false));
            figure.Segments.Add(new ArcSegment(new Point(w, r), new Size(r, r), 0, false, SweepDirection.Clockwise, false));
            figure.Segments.Add(new LineSegment(new Point(w, h), false));
            var clip = new PathGeometry([figure]);
            clip.Freeze();
            frame.Clip = clip;
        }
    }

    // ── Shortcut keys ──

    /// <summary>While a shortcut waits for its keys, the keys pressed are it (Esc stops waiting).</summary>
    private void RecordShortcut(object sender, KeyEventArgs e)
    {
        if (_vm is not { Recording: not null } vm) return;
        e.Handled = true;
        // With Alt held, WPF reports the key as "System".
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { vm.Recording = null; return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None) return;
        var mods = HotkeyModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Ctrl;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= HotkeyModifiers.Win;
        vm.Record(KeyInterop.VirtualKeyFromKey(key), mods);
    }

    // ── The editor ──

    /// <summary>Enter keeps the new name, Esc puts the old one back; either way the canvas has the keyboard again.</summary>
    private void NameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) NameBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        else if (e.Key == Key.Escape) NameBox.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
        else return;
        CanvasScroll.Focus();
        e.Handled = true;
    }

    /// <summary>Arrow keys move the picked tile a cell; Delete removes it; Ctrl+Z and Ctrl+Y undo and redo.</summary>
    private void Canvas_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm?.Editor is not { } ed) return;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        switch (e.Key)
        {
            case Key.Left: ed.Nudge(-1, 0); break;
            case Key.Right: ed.Nudge(1, 0); break;
            case Key.Up: ed.Nudge(0, -1); break;
            case Key.Down: ed.Nudge(0, 1); break;
            case Key.Delete or Key.Back when ed.Selected >= 0: ed.RemoveTileAt(ed.Selected); break;
            case Key.Z when ctrl: ed.UndoCommand.Execute(null); break;
            case Key.Y when ctrl: ed.RedoCommand.Execute(null); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>A click on the canvas away from every tile picks none.</summary>
    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        CanvasScroll.Focus();
        if (_vm?.Editor is { } ed && !e.Handled) ed.SelectTile(-1);
    }

    private FrameworkElement? _grip;
    private TileBox? _box;
    private string _mode = "move";
    private Point _from;
    private int _dx, _dy;

    /// <summary>Pressed on a tile (to move it) or on its edge or corner (to resize it): the tile is picked and follows the pointer.</summary>
    private void Tile_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement el || el.DataContext is not TileBox box || _vm?.Editor is not { } ed) return;
        e.Handled = true;
        CanvasScroll.Focus();
        ed.SelectTile(box.Index);
        (_grip, _box, _mode, _from, _dx, _dy) = (el, box, el.Tag as string ?? "move", e.GetPosition(EditCanvas), 0, 0);
        el.CaptureMouse();
    }

    /// <summary>The tile's outline where it would land, in whole cells.</summary>
    private void Tile_MouseMove(object sender, MouseEventArgs e)
    {
        if (_grip is null || _box is null || sender != _grip || e.LeftButton != MouseButtonState.Pressed || _vm?.Editor is not { } ed) return;
        var p = e.GetPosition(EditCanvas);
        double cw = WidgetTiles.CellWidth * ed.Zoom, ch = WidgetTiles.CellHeight * ed.Zoom;
        int dx = (int)Math.Round((p.X - _from.X) / cw), dy = (int)Math.Round((p.Y - _from.Y) / ch);
        if (_mode == "e") dy = 0;
        if (_mode == "s") dx = 0;
        (_dx, _dy) = (dx, dy);
        double left = _box.Left, top = _box.Top, width = _box.Width, height = _box.Height;
        if (_mode == "move") { left += dx * cw; top += dy * ch; }
        else { width = Math.Max(cw, width + dx * cw); height = Math.Max(ch, height + dy * ch); }
        Canvas.SetLeft(DropOutline, left);
        Canvas.SetTop(DropOutline, top);
        DropOutline.Width = width;
        DropOutline.Height = height;
        DropOutline.Visibility = dx != 0 || dy != 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Let go: the tile moves or resizes by the cells dragged (a tile dropped on another swaps with it where they fit).</summary>
    private void Tile_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_grip is null || sender != _grip) return;
        e.Handled = true;
        _grip.ReleaseMouseCapture();
        DropOutline.Visibility = Visibility.Collapsed;
        var (box, mode, dx, dy) = (_box, _mode, _dx, _dy);
        (_grip, _box) = (null, null);
        if (box is null || _vm?.Editor is not { } ed) return;
        if (mode == "move") ed.MoveTile(box.Index, dx, dy);
        else ed.ResizeTile(box.Index, dx, dy);
    }
}
