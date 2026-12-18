using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Models;
using Rigsight.ViewModels;

namespace Rigsight.Views;

public partial class ProcessesView : UserControl
{
    public ProcessesView()
    {
        InitializeComponent();
        _slide = new Controls.RowSlide(LiveList);
        // Keeping the list sorted and the totals up costs work on every update; only while this page is shown.
        Loaded += (_, _) =>
        {
            if (Vm is not { } vm) return;
            vm.SetShown(true);
            vm.Moving -= _slide.Before;
            vm.Moving += _slide.Before;
        };
        Unloaded += (_, _) =>
        {
            if (Vm is not { } vm) return;
            vm.Moving -= _slide.Before;
            vm.SetShown(false);
        };
        Scroller.SizeChanged += (_, _) => FitLiveList();
        LiveList.SizeChanged += (_, e) => FitColumns(e.NewSize.Width);
        Layout.SizeChanged += (_, _) => FitLiveList();
        LiveList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            // The list's own scrolling alone: an opened app's processes scroll in a box of theirs inside it.
            if ((e.OriginalSource as FrameworkElement)?.TemplatedParent == LiveList) AlignHeadings(e.ViewportWidth);
        }));
    }

    /// <summary>The rows slide to their places when the order really changes (1.24).</summary>
    private readonly Controls.RowSlide _slide;

    private ProcessesViewModel? Vm => DataContext as ProcessesViewModel;

    /// <summary>The CATEGORY column, given up on a narrow window: the app's name comes first.</summary>
    public static readonly DependencyProperty CategoryWidthProperty = DependencyProperty.Register(nameof(CategoryWidth), typeof(GridLength), typeof(ProcessesView), new PropertyMetadata(new GridLength(120)));
    public GridLength CategoryWidth { get => (GridLength)GetValue(CategoryWidthProperty); set => SetValue(CategoryWidthProperty, value); }

    /// <summary>The list's width under which the CATEGORY column goes.</summary>
    internal const double CategoryFrom = 900;

    private void FitColumns(double width)
    {
        var fit = new GridLength(width < CategoryFrom ? 0 : 120);
        if (CategoryWidth != fit) CategoryWidth = fit;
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
        if (Math.Abs(LiveHead.Margin.Right - right) > 0.1) LiveHead.Margin = new Thickness(LiveHead.Margin.Left, 0, right, LiveHead.Margin.Bottom);
    }

    /// <summary>
    /// The list fills what the window has left under the totals, as tall as the window allows, and stops shrinking at
    /// its MinHeight: a smaller window scrolls the page instead of squeezing the list to a few rows.
    /// </summary>
    private void FitLiveList()
    {
        double above = Layout.RowDefinitions[0].ActualHeight + Layout.RowDefinitions[1].ActualHeight;
        double room = Math.Floor(Scroller.ActualHeight - Layout.Margin.Top - Layout.Margin.Bottom - LiveCard.Margin.Top - above);
        double height = Math.Max(LiveCard.MinHeight, room);
        if (LiveCard.Height != height) LiveCard.Height = height;
    }

    // ── Custom on an opened app (1.22.0) ──

    /// <summary>
    /// Custom in an opened app's box: the shared day calendar (see <see cref="DayRangeCalendar"/>) opens beside the segments;
    /// the days picked become the period. Closed without a pick, the segments show the period as it was.
    /// </summary>
    private void Custom_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ProcRow { History: { } history } } button) return;
        if (button.TemplatedParent is not ContentPresenter presenter || presenter.ContentTemplate is not { } template) return;
        if (template.FindName("RangePopup", presenter) is not Popup popup || template.FindName("Cal", presenter) is not Calendar cal
            || template.FindName("RangeHint", presenter) is not TextBlock hint) return;
        if (popup.Tag is not DayRangeCalendar calendar)
        {
            calendar = new DayRangeCalendar(popup, cal, hint, () => (button.DataContext as ProcRow)?.History);
            popup.Tag = calendar;
            popup.Closed += (_, _) => (button.DataContext as ProcRow)?.History?.KeepPeriod();
        }
        history.KeepPeriod();
        calendar.Open();
    }

    // ── Opening an app ──

    private void App_Click(object sender, MouseButtonEventArgs e)
    {
        // Ctrl or Shift with the click picks rows (the list does that itself); a plain click opens the app.
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0) return;
        if (sender is FrameworkElement { DataContext: ProcRow row }) Open(row);
    }

    /// <summary>Opens or closes an app's box; one being opened shows its grey box first (see <see cref="OpenedSkeleton_Loaded"/>).</summary>
    private void Open(ProcRow row)
    {
        Vm?.ToggleCommand.Execute(row);
        if (!row.IsExpanded) { _opening = default; row.IsOpening = false; return; }
        _opening = (row, Environment.TickCount64);
        _skeletonShown = 0;
        row.IsOpening = true;
        var hold = new System.Windows.Threading.DispatcherTimer { Interval = LeastGrey };
        hold.Tick += (_, _) => { hold.Stop(); row.IsOpening = false; };
        hold.Start();
    }

    /// <summary>How long an app just opened shows its grey box at least, its answer in or not (the user: 200 to 300 ms).</summary>
    internal static readonly TimeSpan LeastGrey = TimeSpan.FromMilliseconds(250);

    /// <summary>The app just opened by a click or a key, and when: only its box grows in, not one built again on scrolling back.</summary>
    private (ProcRow? Row, long At) _opening;

    /// <summary>How tall the grey box had grown before the app's own box took its place.</summary>
    private double _skeletonShown;

    private bool JustOpened(object? data) => data is ProcRow row && ReferenceEquals(row, _opening.Row) && Environment.TickCount64 - _opening.At < 15_000;

    /// <summary>The grey box of an app just opened: it grows in at once, margin and all, so no gap shows under the row first.</summary>
    private void OpenedSkeleton_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement box) return;
        double full = box.ActualHeight;
        if (!JustOpened(box.DataContext) || full <= 0 || !Services.Motion.Enabled) return;
        var grow = new System.Windows.Media.Animation.DoubleAnimation(0, full, Services.Motion.Reveal) { EasingFunction = Services.Motion.Ease, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop };
        box.BeginAnimation(HeightProperty, grow);
    }

    /// <summary>
    /// The grey box's height, kept as it grows: the app's own box starts from it. Read only when the grey box was taken
    /// away, it was sometimes not read yet when the app's box came in, which then grew from nothing and let the rows
    /// under it jump up and back (2026-12-18, the user saw it flash).
    /// </summary>
    private void OpenedSkeleton_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is FrameworkElement box && JustOpened(box.DataContext)) _skeletonShown = Math.Max(0, e.NewSize.Height - 12);
    }

    /// <summary>
    /// An app's box, all its processes in: it grows from its row (or from the grey box's height) to its full height while
    /// its parts fade in, so what's under it moves once (2026-12-18: it appeared at once, then grew as its parts came).
    /// </summary>
    private void OpenedApp_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Border box || !JustOpened(box.DataContext)) return;
        _opening = default;
        double full = box.ActualHeight, from = _skeletonShown; // from the grey box's height, taller or shorter
        if (full <= 0 || !Services.Motion.Enabled) return;
        var grow = new System.Windows.Media.Animation.DoubleAnimation(from, full, Services.Motion.Reveal) { EasingFunction = Services.Motion.Ease, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop };
        grow.Completed += (_, _) => { box.BeginAnimation(HeightProperty, null); box.ClipToBounds = false; };
        box.ClipToBounds = true;
        box.BeginAnimation(HeightProperty, grow);
        if (box.Child is UIElement parts)
        {
            var fade = new System.Windows.Media.Animation.DoubleAnimation(0, 1, Services.Motion.Reveal) { EasingFunction = Services.Motion.Ease, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop };
            fade.Completed += (_, _) => parts.BeginAnimation(OpacityProperty, null);
            parts.BeginAnimation(OpacityProperty, fade);
        }
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is not { } vm || vm.Question.IsOpen || e.OriginalSource is not ListBoxItem { DataContext: ProcRow row } item) return;
        if (e.Key is Key.Enter or Key.Space && Keyboard.Modifiers == ModifierKeys.None)
        {
            Open(row);
            e.Handled = true;
        }
        else if (e.Key == Key.Apps || (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift) || (e.SystemKey == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
        {
            Pick(row);
            Open(vm.MenuFor(Picked()), item, PlacementMode.Bottom);
            e.Handled = true;
        }
    }

    // ── The menus: right-click a row, or its dots ──

    /// <summary>The rows picked, in the list's order.</summary>
    private List<ProcRow> Picked() => [.. LiveList.Items.Cast<ProcRow>().Where(LiveList.SelectedItems.Contains)];

    /// <summary>A row not among the picked ones becomes the only one picked; one that is leaves them as they are.</summary>
    private void Pick(ProcRow row)
    {
        if (LiveList.SelectedItems.Contains(row)) return;
        LiveList.SelectedItems.Clear();
        LiveList.SelectedItems.Add(row);
    }

    private void App_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm is not { } vm || sender is not FrameworkElement { DataContext: ProcRow row } head) return;
        e.Handled = true;
        if (row.IsEnding) return;
        Pick(row);
        Open(vm.MenuFor(Picked()), head, PlacementMode.MousePoint);
    }

    private void AppMore_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || sender is not Button { DataContext: ProcRow row } button) return;
        Pick(row);
        Open(vm.MenuFor(Picked()), button, PlacementMode.Custom);
    }

    // The process whose menu a press just closed: the same press on it must not open it again at once.
    private ProcChild? _closedOf;
    private int _closedAt;

    /// <summary>A left or a right click on a process opens its menu (1.24; the dots at its end went).</summary>
    private void Process_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement line) return;
        e.Handled = true;
        if (line.DataContext is ProcChild process && process == _closedOf && Environment.TickCount - _closedAt < 250) return;
        OpenProcess(line, PlacementMode.MousePoint);
    }

    /// <summary>Enter (or the menu key) on a focused process opens its menu; the arrows go from one to the next.</summary>
    private void Process_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not FrameworkElement line) return;
        FocusNavigationDirection? to = e.Key switch
        {
            Key.Down => FocusNavigationDirection.Down, Key.Up => FocusNavigationDirection.Up, Key.Left => FocusNavigationDirection.Left, Key.Right => FocusNavigationDirection.Right, _ => null,
        };
        if (to is { } way) line.MoveFocus(new TraversalRequest(way));
        else if (e.Key is Key.Enter or Key.Space or Key.Apps || ((e.Key == Key.F10 || e.SystemKey == Key.F10) && Keyboard.Modifiers == ModifierKeys.Shift)) OpenProcess(line, PlacementMode.Bottom);
        else return;
        e.Handled = true;
    }

    private void OpenProcess(FrameworkElement line, PlacementMode placement)
    {
        if (Vm is not { } vm || line.DataContext is not ProcChild process || AppOf(line) is not { } app) return;
        if (process.IsEnding || app.IsEnding) return;
        // Lit while its menu is open, wherever the pointer is.
        line.Tag = "menu";
        Open(vm.MenuFor(app, process), line, placement, () =>
        {
            line.Tag = null;
            (_closedOf, _closedAt) = (process, Environment.TickCount);
        });
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm is { } vm) vm.SeveralPicked = LiveList.SelectedItems.Count > 1;
    }

    /// <summary>Which GPU the column counts is looked at when its hover opens.</summary>
    private void Gpu_TipOpening(object sender, ToolTipEventArgs e) => GpuTip.Tip = Vm?.GpuTip;

    /// <summary>The app a process's line belongs to: the row of the list it sits in.</summary>
    private ProcRow? AppOf(DependencyObject element) =>
        (ItemsControl.ContainerFromElement(LiveList, element) as ListBoxItem)?.DataContext as ProcRow;

    /// <summary>
    /// Shows a menu the page built. While it is open the list holds still (the page is told), so the row it belongs to
    /// stays under it. From the dots it opens under them, right edges lined up: they sit near the window's edge.
    /// </summary>
    private void Open(IReadOnlyList<ProcMenuEntry> entries, UIElement target, PlacementMode placement, Action? closed = null)
    {
        if (entries.Count == 0 || Vm is not { } vm)
        {
            closed?.Invoke();
            return;
        }
        var menu = new ContextMenu { PlacementTarget = target, Placement = placement };
        if (placement == PlacementMode.Custom)
            menu.CustomPopupPlacementCallback = (popup, at, _) => [new CustomPopupPlacement(new Point(at.Width - popup.Width, at.Height + 4), PopupPrimaryAxis.Horizontal)];

        foreach (var entry in entries) menu.Items.Add(Line(entry));

        menu.Opened += (_, _) => vm.SetMenuOpen(true);
        menu.Closed += (_, _) =>
        {
            closed?.Invoke();
            vm.SetMenuOpen(false);
        };
        menu.IsOpen = true;
    }

    /// <summary>One line of a menu the page built; a line with lines of its own opens them beside it (the kinds).</summary>
    private static Control Line(ProcMenuEntry entry)
    {
        switch (entry.Kind)
        {
            case ProcMenuKind.Separator:
                return new Separator();
            case ProcMenuKind.Header:
                return new MenuItem { Header = entry.Text, IsEnabled = false };
            case ProcMenuKind.Note:
                // Why the entry above it is off, in a few words that wrap.
                return new MenuItem
                {
                    IsEnabled = false,
                    Header = new TextBlock { Text = entry.Text, FontSize = Controls.TextSize.Label, TextWrapping = TextWrapping.Wrap, MaxWidth = 230 },
                };
        }
        // One of a choice (a kind): ticked or not, as on the Apps page's Category menu.
        if (entry.Checked is { } ticked)
        {
            var choice = new MenuItem { Header = entry.Text, IsCheckable = true, IsChecked = ticked, IsEnabled = entry.Enabled, FocusVisualStyle = null };
            if (entry.Run is { } pick) choice.Click += (_, _) => _ = pick();
            return choice;
        }
        // Every item has an icon, so their words line up (see the Apps page's menu).
        var icon = new TextBlock { Text = entry.Glyph, Style = (Style)Application.Current.FindResource("Icon"), FontSize = Controls.IconSize.S14 };
        var item = new MenuItem { Header = entry.Text, Icon = icon, InputGestureText = entry.Hint ?? "", IsEnabled = entry.Enabled, FocusVisualStyle = null };
        if (entry.Ai) item.Icon = AiIcon();
        // Ending is set apart from the rest: after the line, and in the colour of a warning.
        if (entry.Danger && entry.Enabled)
        {
            item.SetResourceReference(ForegroundProperty, "HotBrush");
            icon.SetResourceReference(TextBlock.ForegroundProperty, "HotBrush");
        }
        if (entry.Items is { } lines)
            foreach (var line in lines) item.Items.Add(Line(line));
        else if (entry.Run is { } run) item.Click += (_, _) => _ = run();
        return item;
    }

    /// <summary>The AI's sparkle, for an AI line of a menu (as on every AI button).</summary>
    internal static System.Windows.Shapes.Path AiIcon()
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = (Geometry)Application.Current.FindResource("AiSparkle"), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Stretch = Stretch.Uniform, Width = 13, Height = 13,
        };
        path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "AiBrush");
        return path;
    }
}
