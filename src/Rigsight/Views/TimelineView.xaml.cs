using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using Rigsight.ViewModels;

namespace Rigsight.Views;

public partial class TimelineView : UserControl
{
    private TimelineViewModel? _vm;

    public TimelineView()
    {
        InitializeComponent();
        // The window keeps this page in place and hides it when another page opens (MainWindow.KeptInPlace), so a switch
        // is a change of Visibility, not Loaded and Unloaded; those still come when it is built and when it is let go of.
        Loaded += (_, _) => Arrive();
        Unloaded += (_, _) => Leave();
    }

    private bool _here;

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property != VisibilityProperty || !IsLoaded) return;
        if (Visibility == Visibility.Visible) Arrive(); else Leave();
        UIElementAutomationPeer.FromElement(this)?.ResetChildrenCache();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>
    /// Kept in the window while another page shows, it isn't there for a screen reader or anything else reading the window:
    /// WPF lists a hidden element's contents all the same, and reading its 200-odd lines each time made every page cost more.
    /// </summary>
    private sealed class Peer(TimelineView owner) : UserControlAutomationPeer(owner)
    {
        protected override List<AutomationPeer>? GetChildrenCore() => Owner is UIElement { Visibility: Visibility.Visible } ? base.GetChildrenCore() : null;
    }

    /// <summary>The page opened: built, or shown again.</summary>
    private void Arrive()
    {
        if (_here) return;
        _here = true;
        _vm = DataContext as TimelineViewModel;
        if (_vm is null) { _here = false; return; }
        _vm.JumpRequested += OnJump;
        _vm.ChangeOpened += OnChangeOpened;
        _vm.DriverViewChanged += OnDriverViewChanged;
        _vm.Days.CollectionChanged += OnDaysChanged;
        // Coming back to the page: its first days are already laid out, so nothing scrolls or changes to ask for more.
        FillAhead();
        // The list of every driver, built once out of sight when the window has nothing else to do. Held weakly: a
        // page replaced before then (a theme change) is let go, not kept for the wait.
        if (!_warmed)
        {
            var page = new WeakReference<TimelineView>(this);
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => { if (page.TryGetTarget(out var view)) view.WarmDrivers(); });
        }
        // Back from a driver mark opened on the Latency page: the list where it was.
        if (_vm.KeptOffset is double offset)
        {
            _vm.KeptOffset = null;
            Dispatcher.BeginInvoke(() => Scroller.ScrollToVerticalOffset(offset), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    /// <summary>Another page opened (or the page is let go of): back to the newest days, so opening it again lays out one page of them.</summary>
    private void Leave()
    {
        if (!_here) return;
        _here = false;
        if (_vm is not null)
        {
            _vm.JumpRequested -= OnJump;
            _vm.ChangeOpened -= OnChangeOpened;
            _vm.DriverViewChanged -= OnDriverViewChanged;
            _vm.Days.CollectionChanged -= OnDaysChanged;
            // A driver mark opened on the Latency page: the list stays as it is, so Back finds the same place.
            if (_vm.KeepPlace)
            {
                _vm.KeepPlace = false;
                _vm.KeptOffset = Scroller.VerticalOffset;
                _vm = null;
                return;
            }
        }
        // As many as fill the window and the screen ahead of it: fewer, and coming back would build the rest again.
        int keep = 0;
        for (double y = 0; _vm is not null && keep < _vm.Days.Count && y <= Scroller.ViewportHeight + Ahead; keep++)
            y += (List.ItemContainerGenerator.ContainerFromIndex(keep) as FrameworkElement)?.ActualHeight ?? 0;
        Scroller.ScrollToTop();
        _vm?.ShowFirstPage(keep);
        _vm = null;
    }

    // ── The Fold list ──

    // When the list last closed: a click on Fold that closed it (by leaving it) mustn't open it again at once.
    private long _foldClosedAt;

    private void FoldButton_Click(object sender, RoutedEventArgs e)
    {
        if (Environment.TickCount64 - _foldClosedAt < 250) return;
        FoldPop.IsOpen = !FoldPop.IsOpen;
    }

    /// <summary>Open: the arrow points up, and the keyboard is in the list (its first tick box).</summary>
    private void FoldPop_Opened(object? sender, EventArgs e)
    {
        if (FoldChevron.RenderTransform is System.Windows.Media.RotateTransform turn) turn.Angle = 180;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => FoldPop.Child?.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First)));
    }

    private void FoldPop_Closed(object? sender, EventArgs e)
    {
        _foldClosedAt = Environment.TickCount64;
        if (FoldChevron.RenderTransform is System.Windows.Media.RotateTransform turn) turn.Angle = 0;
    }

    /// <summary>Escape closes the list and puts the keyboard back on Fold.</summary>
    private void FoldPop_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Escape) return;
        FoldPop.IsOpen = false;
        FoldButton.Focus();
        e.Handled = true;
    }

    /// <summary>A change opened: its page starts at the top (the first one opened is built new, at its top already).</summary>
    private void OnChangeOpened() => _changeScroller?.ScrollToTop();

    // An opened change's view is built the first time one opens (a LazyTab): its scroller is found as it loads.
    private ScrollViewer? _changeScroller;

    private void Change_Loaded(object sender, RoutedEventArgs e) =>
        _changeScroller ??= (sender as FrameworkElement)?.FindName("ChangeScroller") as ScrollViewer;


    // A driver or every driver opened inside Timeline (1.22.0): each starts at its top. Their views are built the first
    // time one opens (LazyTabs): their scrollers are found as they load.
    private ScrollViewer? _driverScroller, _everyScroller;

    private void DriverScroller_Loaded(object sender, RoutedEventArgs e) => _driverScroller ??= sender as ScrollViewer;

    private void EveryScroller_Loaded(object sender, RoutedEventArgs e)
    {
        // The copy built out of sight to warm the list up isn't the one shown.
        if (sender is FrameworkElement { TemplatedParent: FrameworkElement { Tag: WarmTag } }) return;
        _everyScroller ??= sender as ScrollViewer;
    }

    // ── The list of every driver, ready before its first open ──

    private const string WarmTag = "warm";

    /// <summary>Once a run: the second visit has its look and code ready already.</summary>
    private static bool _warmed;

    /// <summary>
    /// Builds the list of every driver once, hidden, and lets it go: its rows' look is made and its code compiled before
    /// anyone opens it (a user's first "Drivers" took 3-4 s, 2026-12-08: nothing was read from disk on the click, it was
    /// all building the view). Only while this page is shown, so never under a game; only before the list was ever opened.
    /// </summary>
    private void WarmDrivers()
    {
        if (_warmed || !IsLoaded || _vm is not { } vm || EveryTab.ContentTemplate is not null || EveryTab.Body is not { } body || vm.ListToWarm() is not { } list) return;
        _warmed = true;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        var warm = new ContentPresenter
        {
            Content = new DriverWarmup(list), ContentTemplate = body, Tag = WarmTag,
            Visibility = Visibility.Hidden, IsHitTestVisible = false, Focusable = false, Width = Math.Max(600, ActualWidth),
        };
        Root.Children.Add(warm);
        try { warm.UpdateLayout(); }
        finally { Root.Children.Remove(warm); }
        Core.Log.Write("timeline", $"Drivers list warmed up in {(long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds} ms");
    }

    private void OnDriverViewChanged()
    {
        _driverScroller?.ScrollToTop();
        _everyScroller?.ScrollToTop();
    }

    private void OnDaysChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => FillAhead();

    /// <summary>Scrolls to a day picked in the calendar, once its row is laid out (it may just have been built).</summary>
    private void OnJump(TimelineDay? day)
    {
        if (day is null)
        {
            Scroller.ScrollToTop();
            return;
        }
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (List.ItemContainerGenerator.ContainerFromItem(day) is not FrameworkElement row) return;
            _jumpedTo = day.Day;
            _vm?.OnTopDay(day.Day);
            Scroller.ScrollToVerticalOffset(row.TransformToAncestor(List).Transform(new Point(0, 0)).Y);
            Flash(row);
        });
    }

    /// <summary>The day brought up lights for a moment, so the eye finds it (nothing with Windows' animations off).</summary>
    private static void Flash(FrameworkElement row)
    {
        if (!SystemParameters.ClientAreaAnimation || Lit(row) is not { } lit) return;
        var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromSeconds(1.2))
        {
            FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop,
            EasingFunction = new System.Windows.Media.Animation.QuadraticEase(),
        };
        lit.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>The day's lit background, inside its template.</summary>
    private static FrameworkElement? Lit(DependencyObject row)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(row); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(row, i);
            if (child is FrameworkElement { Name: "Lit" } lit) return lit;
            if (child is not ItemsControl && Lit(child) is { } inside) return inside;
        }
        return null;
    }

    // ── The calendar and the list, each lighting the other under the pointer ──

    private void Cell_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e) => _vm?.HoverCell((sender as FrameworkElement)?.DataContext as CalendarCell);

    private void Cell_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => _vm?.HoverCell(null);

    private void Day_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e) => _vm?.HoverRow((sender as FrameworkElement)?.DataContext as TimelineDay);

    private void Day_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => _vm?.HoverRow(null);

    private DateTime? _jumpedTo;

    /// <summary>How close to the bottom (in pixels) before older days are built: a screen ahead, so they're there in time.</summary>
    private const double Ahead = 900;
    private bool _morePending;

    /// <summary>
    /// Builds older days while the list ends within a screen of what's in view (or doesn't fill it yet): one day at a time
    /// and only once the window has nothing else to do, so scrolling, a click or a new filter never waits for them (the
    /// day is laid out and drawn before the next is asked for: input and drawing come before Background).
    /// Asked for whenever that can have changed: the page shown, the list scrolled, days added or replaced.
    /// </summary>
    private void FillAhead()
    {
        if (_vm is null || _morePending || !_vm.HasMore) return;
        _morePending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _morePending = false;
            // Laid out by now, so the list's real height is known. The days this adds ask again.
            if (_vm is { HasMore: true } vm && Scroller.ScrollableHeight - Scroller.VerticalOffset <= Ahead) vm.ShowMoreCommand.Execute(null);
        });
    }

    /// <summary>The calendar follows the month at the top of the list.</summary>
    private void Scroller_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_vm is null) return;
        FillAhead();
        if (e.VerticalChange == 0) return;
        // Brought up by a jump: the day asked for, which near the list's end can't reach its top.
        if (_jumpedTo is { } jumped)
        {
            _jumpedTo = null;
            _vm.OnTopDay(jumped);
            return;
        }
        double y = 0;
        for (int i = 0; i < _vm.Days.Count; i++)
        {
            if (List.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement row) return;
            y += row.ActualHeight;
            if (y > e.VerticalOffset + 8)
            {
                _vm.OnTopDay(_vm.Days[i].Day);
                return;
            }
        }
    }
}

/// <summary>What the list of every driver is built on while it warms up out of sight (the page's own model has none open).</summary>
public sealed record DriverWarmup(Models.EveryDriverPage EveryDriver);

/// <summary>
/// A This PC now line's quiet line in its parts: <c>&lt;TextBlock views:NowLine.Parts="{Binding Parts}" /&gt;</c>. Plain
/// parts take the block's grey; a part with a brush (a version before, the apps installed and removed) takes that one.
/// </summary>
public static class NowLine
{
    public static readonly DependencyProperty PartsProperty = DependencyProperty.RegisterAttached(
        "Parts", typeof(IReadOnlyList<NowPart>), typeof(NowLine), new PropertyMetadata(null, OnParts));

    public static IReadOnlyList<NowPart>? GetParts(DependencyObject o) => (IReadOnlyList<NowPart>?)o.GetValue(PartsProperty);
    public static void SetParts(DependencyObject o, IReadOnlyList<NowPart>? value) => o.SetValue(PartsProperty, value);

    private static void OnParts(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not TextBlock block) return;
        block.Inlines.Clear();
        foreach (var part in e.NewValue as IReadOnlyList<NowPart> ?? [])
        {
            var run = new System.Windows.Documents.Run(part.Text);
            if (part.Brush is { } brush) run.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, brush);
            block.Inlines.Add(run);
        }
    }
}

/// <summary>Picks a timeline line's template: plain for most, so a long list stays cheap to build.</summary>
public sealed class TimelineEntryTemplates : DataTemplateSelector
{
    public DataTemplate? Plain { get; set; }
    public DataTemplate? Problem { get; set; }
    public DataTemplate? Rich { get; set; }
    public DataTemplate? Result { get; set; }
    public DataTemplate? Game { get; set; }
    public DataTemplate? Delay { get; set; }
    public DataTemplate? Driver { get; set; }
    public DataTemplate? Big { get; set; }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container) =>
        item is not TimelineEntry entry ? Plain : entry.IsDelay || entry.IsSlow ? Delay : entry.IsProblem ? Problem : entry.HasResult ? Result : entry.HasChildren ? Rich
        : entry.IsBig ? Big : entry.IsDriverLine ? Driver : entry.GameKey is not null ? Game : Plain;
}
