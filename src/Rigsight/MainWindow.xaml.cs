using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Rigsight.Services;
using Rigsight.ViewModels;
using Rigsight.Views;

namespace Rigsight;

public partial class MainWindow : Window
{
    private readonly ShellViewModel _vm;
    private readonly Dictionary<string, FrameworkElement> _pages = [];
    /// <summary>The zoom the title bar is drawn at (the pages' own, see ApplyZoom).</summary>
    private double _barZoom = 1;
    /// <summary>Ctrl + wheel gathered toward the next zoom step (a touchpad pinch comes in parts of a notch).</summary>
    private int _zoomWheel;

    public MainWindow(ShellViewModel vm)
    {
        InitializeComponent();
        // A test copy's window and taskbar button show its own icon, never the installed RigSight's logo (the user, 2026-11-14).
        if (Rigsight.Core.RigsightPaths.IsTestInstance) Icon = TestLogo.Image();
        DataContext = _vm = vm;
        PreviewMouseMove += SkipStillMovesWhileScrolling;
        // A page's Export button: that page's own box.
        CommandBindings.Add(new System.Windows.Input.CommandBinding(Controls.PageCommands.Export, (_, _) => vm.ExportPageCommand.Execute(null), (_, e) => e.CanExecute = true));
        vm.PropertyChanged += OnViewModelChanged;
        vm.Games.PropertyChanged += OnGamesChanged;
        vm.ActivateRequested += BringToFront;
        vm.CustomPageDeleted += key =>
        {
            // Unbind the deleted page's view so nothing keeps it (or its tiles) updating.
            if (_pages.Remove(key, out var view)) { view.DataContext = null; PageDeck.Children.Remove(view); }
        };
        ShowPage(vm.CurrentPage);

        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        SetUpTitleBar();
        SetUpSidebar();
        SetUpAskBox();
        // Charts and lists grow with a taller window (see Roomy).
        // Zoomed, the pages have the window's room divided by the zoom.
        SizeChanged += (_, _) => ApplyZoom();
        // Ctrl + wheel zooms the window, as a browser does (nothing in the app uses Ctrl + wheel for itself). A step per
        // notch: a touchpad's pinch comes as Ctrl + wheel in small parts, gathered until they make a notch (each part
        // was a whole step, so a pinch flew through the zoom; issue #14).
        PreviewMouseWheel += (_, e) =>
        {
            if (!System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control) || e.Delta == 0) return;
            e.Handled = true;
            if (Math.Sign(_zoomWheel) == -Math.Sign(e.Delta)) _zoomWheel = 0; // turned back: start again
            _zoomWheel += e.Delta;
            int steps = _zoomWheel / 120;
            _zoomWheel -= steps * 120;
            if (steps != 0) Zoom(Math.Sign(steps));
        };
        // What's new after an update: once the window is up, so it's the first thing seen, not a popup out of nowhere.
        // One big card per start, in this order (approved journey, 2026-10-30): a new install's welcome, What's new after
        // an update, then a finished rewind full screen; the support card only on a start where none of them showed.
        ContentRendered += (_, _) =>
        {
            OpeningTime.WindowDrawn();
            if (_vm.Welcome.IsOpen) _vm.MarkBig("The welcome");
            else
            {
                _vm.WhatsNew.CheckOnStart();
                if (_vm.WhatsNew.IsOpen || _vm.WhatsNew.IsWaiting) _vm.MarkBig("What's new");
            }
            // A rewind finished since RigSight was last open: made now, and the biggest shown full screen, unless a card
            // already showed this start (then it waits as the sidebar's line, full screen next start).
            _ = _vm.Rewind.StartAsync(waitTurn: _vm.BigThisStart, shown: () => _vm.MarkBig("A rewind"));
            AskForSupportLater();
        };
        // Listened to weakly: the card outlives any one window (the tests host several).
        PropertyChangedEventManager.AddHandler(vm.WhatsNew, OnWhatsNewOpened, nameof(WhatsNewViewModel.IsOpen));
        PropertyChangedEventManager.AddHandler(vm.Support, OnSupportOpened, nameof(SupportViewModel.IsOpen));
        PropertyChangedEventManager.AddHandler(vm.Processes.Question, OnEndQuestionOpened, nameof(EndQuestionViewModel.IsOpen));
        PropertyChangedEventManager.AddHandler(vm.Update, OnUpdateScreen, nameof(UpdateViewModel.ShowOverlay));
        PreviewKeyDown += (_, e) =>
        {
            // Ctrl + plus or minus zooms, Ctrl + 0 back to 100%; not in a text box (Overlay's shortcut box records Ctrl + keys).
            if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control
                && System.Windows.Input.Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase)
            {
                int? steps = e.Key switch
                {
                    System.Windows.Input.Key.OemPlus or System.Windows.Input.Key.Add => 1,
                    System.Windows.Input.Key.OemMinus or System.Windows.Input.Key.Subtract => -1,
                    System.Windows.Input.Key.D0 or System.Windows.Input.Key.NumPad0 => 0,
                    _ => null,
                };
                if (steps is int n)
                {
                    Zoom(n);
                    e.Handled = true;
                    return;
                }
            }
            if (e.Key == System.Windows.Input.Key.Escape && (_vm.Plans.CancelOpen || _vm.Plans.SwitchOpen || _vm.Plans.BillingOpen))
            {
                _vm.Plans.CloseDialogsCommand.Execute(null);
                e.Handled = true;
                return;
            }
            if (e.Key == System.Windows.Input.Key.Escape && _vm.Plans.IsOpen)
            {
                _vm.Plans.BackCommand.Execute(null);
                e.Handled = true;
                return;
            }
            if (e.Key == System.Windows.Input.Key.Escape && _vm.Processes.Question.IsOpen)
            {
                _vm.Processes.Question.Cancel();
                e.Handled = true;
                return;
            }
            if (e.Key == System.Windows.Input.Key.Escape && _vm.SettingsPage.Ai?.Editor.IsOpen == true)
            {
                _vm.SettingsPage.Ai.Editor.Dismiss();
                e.Handled = true;
                return;
            }
            if (e.Key == System.Windows.Input.Key.Escape && _vm.Export.IsOpen)
            {
                _vm.Export.CloseCommand.Execute(null);
                e.Handled = true;
                return;
            }
            if (e.Key == System.Windows.Input.Key.Escape && _vm.PageExport.IsOpen)
            {
                _vm.PageExport.CloseCommand.Execute(null);
                e.Handled = true;
                return;
            }
            if (e.Key == System.Windows.Input.Key.Escape && _vm.Widgets.AddListOpen)
            {
                _vm.Widgets.AddListOpen = false;
                e.Handled = true;
                return;
            }
            if (e.Key == System.Windows.Input.Key.Escape && _vm.Usual.IsOpen)
            {
                _vm.Usual.CloseCommand.Execute(null);
                e.Handled = true;
                return;
            }
            if (e.Key == System.Windows.Input.Key.Escape && _vm.Presets.IsOpen)
            {
                _vm.Presets.CloseCommand.Execute(null);
                e.Handled = true;
                return;
            }
            if (e.Key == System.Windows.Input.Key.Escape && _vm.Support.IsOpen)
            {
                _vm.Support.LaterCommand.Execute(null);
                e.Handled = true;
                return;
            }
            if (e.Key == System.Windows.Input.Key.Escape && _vm.WhatsNew.IsOpen)
            {
                _vm.WhatsNew.CloseCommand.Execute(null);
                e.Handled = true;
                return;
            }
            // The Ask window last: the cards above it close first. A conversation's name being typed over gets its old name
            // back and the window stays (Esc reaches this before the name box, and closed the window with it, 2026-10-26).
            if (e.Key == System.Windows.Input.Key.Escape && _vm.Ask.IsOpen && _vm.Ask.CancelRename())
            {
                e.Handled = true;
                return;
            }
            if (e.Key == System.Windows.Input.Key.Escape && _vm.Ask.IsOpen)
            {
                _vm.Ask.CloseCommand.Execute(null);
                e.Handled = true;
            }
        };
        // Nothing is refreshed while the window is minimized: catch up as it comes back, not at the next minute.
        StateChanged += (_, _) => { if (WindowState != WindowState.Minimized) _ = _vm.RefreshOnRestoreAsync(); _vm.WindowShown(WindowState != WindowState.Minimized && IsVisible); };
        // Minimized a long while: the pages not on screen let go of what they built (see LetGoOfHiddenPages).
        _letGo = new System.Windows.Threading.DispatcherTimer { Interval = LetGoAfter };
        _letGo.Tick += (_, _) => { _letGo.Stop(); if (WindowState == WindowState.Minimized) LetGoOfHiddenPages(); };
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) _letGo.Start(); else _letGo.Stop(); };
        // Hidden or shown again (the Latency page speeds up the wake-up check only while it can be seen, issue #15).
        IsVisibleChanged += (_, _) => _vm.WindowShown(WindowState != WindowState.Minimized && IsVisible);
        ThemeManager.Changed += RebuildPages;
        // The Plans screen or a plan dialog opened from the Ask window: the main window comes in front, restored if minimized.
        _vm.Plans.WantsFront += () =>
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        };
        // Closing ends the app, except where another window takes over (the tests host several in turn).
        Closed += (_, _) => ThemeManager.Changed -= RebuildPages;
        Closing += (_, _) => { SaveBounds(); _vm.WindowClosing(); };
        RestoreBounds_();
    }

    private readonly System.Windows.Threading.DispatcherTimer _letGo;

    /// <summary>The pages built and kept now (the tests).</summary>
    internal IReadOnlyCollection<string> BuiltPages => _pages.Keys;

    /// <summary>A page's view as built now, or null (the tests).</summary>
    internal FrameworkElement? BuiltView(string page) => _pages.GetValueOrDefault(page);

    /// <summary>The page on screen: in the page host, or one of the pages kept in place (the tests).</summary>
    internal FrameworkElement? ShownView => _pages.GetValueOrDefault(_vm.CurrentPage);

    /// <summary>
    /// Pages that stay in the window once built and are hidden, not taken out, when another page opens. Taken out and
    /// put back, a page is measured and drawn again from scratch: Timeline, a long list of days, cost the window 170-210 ms
    /// every time it was opened again (the real history, 2026-12-11: about 75 ms measuring its text, 65 ms drawing it, the
    /// rest walking its tree), against about 45 ms for the other pages, and it was nearly every switch over 100 ms in the
    /// end-to-end check. Hidden, it keeps its layout and drawing. Such a page gets no Loaded or Unloaded on a switch: its
    /// view watches IsVisible instead.
    /// </summary>
    internal static readonly IReadOnlySet<string> KeptInPlace = new HashSet<string> { "timeline" };

    /// <summary>
    /// How long the window stays minimized before the hidden pages let go: ten minutes (agreed 2026-11-26). A test copy
    /// can set RIGSIGHT_LET_GO_AFTER (seconds) to measure it without waiting.
    /// </summary>
    private static TimeSpan LetGoAfter =>
        Core.RigsightPaths.IsTestInstance && int.TryParse(Environment.GetEnvironmentVariable("RIGSIGHT_LET_GO_AFTER"), out int s) && s > 0
            ? TimeSpan.FromSeconds(s) : TimeSpan.FromMinutes(10);

    /// <summary>
    /// The window has been minimized ten minutes: every page but the one it was left on lets go of its view, as a theme
    /// change does, and the Games library of its pictures (2026-11-26). Measured on a real history, the pages' views are
    /// most of what visiting them costs: about 45 MB of the window's objects after every page, against 2 MB of their
    /// data. The page that was open comes back exactly as it was; another is built again on its next visit, behind the
    /// loader a first visit shows. Then one full collection, while nobody is looking, so the memory is given back now
    /// rather than whenever the next one comes (the agent does the same when the window closes).
    /// </summary>
    internal void LetGoOfHiddenPages()
    {
        var gone = _pages.Keys.Where(k => k != _vm.CurrentPage).ToList();
        if (gone.Count == 0 && _vm.CurrentPage == "games") return;
        long before = Environment.WorkingSet, heapBefore = GC.GetTotalMemory(false);
        foreach (var key in gone)
        {
            if (!_pages.Remove(key, out var view)) continue;
            view.DataContext = null;
            PageDeck.Children.Remove(view);
            // Emptied too: a UI Automation client (a screen reader, a password manager, an input tool) can keep a list
            // item's proxy, and through the item's template the whole page. Emptied, only the item and a bare shell stay.
            if (view is ContentControl page) page.Content = null;
        }
        if (_vm.CurrentPage != "games")
        {
            _vm.Games.Release();
            Services.GamePictures.Clear();
        }
        // Collected once the window's thread is idle: work it had queued for the pages just let go (their Unloaded
        // handlers, layout) still holds them until it has run, and a collection now would keep them till the next one.
        Dispatcher.BeginInvoke(() =>
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            Core.Log.Write("app", $"Minimized {LetGoAfter.TotalMinutes:0.#} minutes: let go of {gone.Count} page(s) ({string.Join(", ", gone)}) and the game pictures; "
                + $"heap {heapBefore / 1048576.0:0.0} -> {GC.GetTotalMemory(false) / 1048576.0:0.0} MB, working set {before / 1048576.0:0} -> {Environment.WorkingSet / 1048576.0:0} MB");
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>
    /// After a theme change, build the pages again: the palette follows by itself, but the charts' colors and
    /// converted colors (temperatures, severities) are picked when a page is built.
    /// </summary>
    private void RebuildPages()
    {
        foreach (var view in _pages.Values) { view.DataContext = null; PageDeck.Children.Remove(view); }
        _pages.Clear();
        PageHost.Content = null;
        ShowPage(_vm.CurrentPage);
    }

    /// <summary>Opens where it was last closed, at that size, maximized if it was (2026-10-27), when that place is still on a screen.</summary>
    private void RestoreBounds_()
    {
        var s = _vm.Settings.Current;
        if (s.WindowBounds is [var left, var top, var width, var height] && width >= MinWidth && height >= MinHeight)
        {
            // Still on a screen (a monitor may have gone): most of its title bar must be inside the desktop.
            var desk = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            var bar = new Rect(left, top, width, 40);
            if (desk.IntersectsWith(bar) && Rect.Intersect(desk, bar).Width >= Math.Min(200, width / 2))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                (Left, Top, Width, Height) = (left, top, Math.Min(width, desk.Width), Math.Min(height, desk.Height));
            }
        }
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    /// <summary>Its place and size before maximizing, and whether it's maximized, kept for the next opening.</summary>
    private void SaveBounds()
    {
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (r.IsEmpty || double.IsNaN(r.Left) || r.Width <= 0) return;
        bool max = WindowState == WindowState.Maximized;
        double[] bounds = [Math.Round(r.Left), Math.Round(r.Top), Math.Round(r.Width), Math.Round(r.Height)];
        var now = _vm.Settings.Current;
        if (now.WindowMaximized == max && now.WindowBounds is { } was && was.SequenceEqual(bounds)) return;
        _vm.Settings.Update(x => { x.WindowBounds = bounds; x.WindowMaximized = max; });
    }

    /// <summary>One step in or out (0: back to 100%), kept in the settings, and shown for a moment in the title bar.</summary>
    private void Zoom(int steps)
    {
        double chosen = Core.Settings.AppZoom.Next(_vm.Settings.Current.Zoom, steps, ZoomRoom());
        if (chosen != _vm.Settings.Current.Zoom)
        {
            Core.Log.Write("app", $"Zoom: {_vm.Settings.Current.Zoom:P0} -> {chosen:P0}");
            _vm.Settings.Update(s => s.Zoom = chosen);
        }
        double used = ApplyZoom();
        ZoomText.Text = Core.Lang.T($"Zoom {Math.Round(used * 100):0}%");
        ZoomText.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames
        {
            KeyFrames =
            {
                new System.Windows.Media.Animation.DiscreteDoubleKeyFrame(1, TimeSpan.Zero),
                new System.Windows.Media.Animation.DiscreteDoubleKeyFrame(1, TimeSpan.FromSeconds(1.2)),
                new System.Windows.Media.Animation.EasingDoubleKeyFrame(0, TimeSpan.FromSeconds(1.2) + Motion.Standard, Motion.EaseIn),
            },
        });
    }

    /// <summary>The window's room for a zoom: all of it, the title bar zooming with the rest, so the zoom on screen doesn't change it.</summary>
    private double ZoomRoom() => Core.Settings.AppZoom.Room(
        Frame.ActualWidth - Frame.Padding.Left - Frame.Padding.Right,
        Frame.ActualHeight - Frame.Padding.Top - Frame.Padding.Bottom);

    /// <summary>
    /// The chosen zoom on everything under the title bar, as far as the window has room for it (see AppZoom), and the
    /// pages that grow with the window told the room they really have. Returns the zoom used.
    /// </summary>
    private double ApplyZoom()
    {
        double height = Frame.ActualHeight - CaptionHeight * _barZoom;
        double used = Core.Settings.AppZoom.Used(_vm.Settings.Current.Zoom, ZoomRoom());
        if (Body.LayoutTransform is not System.Windows.Media.ScaleTransform current ? used != 1 : current.ScaleX != used)
            Body.LayoutTransform = used == 1 ? System.Windows.Media.Transform.Identity : new System.Windows.Media.ScaleTransform(used, used);
        // The title bar and the ask box's drop too (2026-10-27: they stayed at 100% while everything else grew), and the
        // bell's list (2026-11-13: it stayed at 100% under a zoomed bell).
        if (used != _barZoom)
        {
            _barZoom = used;
            var scale = used == 1 ? System.Windows.Media.Transform.Identity : new System.Windows.Media.ScaleTransform(used, used);
            TitleBar.LayoutTransform = scale;
            AskDropRoot.LayoutTransform = scale;
            NoticesDropRoot.LayoutTransform = scale;
            FitFrame();
            PlaceDrop();
        }
        Controls.Roomy.Fit(double.IsNaN(height) || height <= 0 ? ActualHeight : ActualHeight / used);
        Controls.PageZoom.Set(used);
        return used;
    }

    /// <summary>
    /// The opening moment for the support card: 20 seconds after the window opened, if it settled on Home with nothing
    /// else over it, and no big card showed this start or today (one big thing at a time, 2026-10-30). Whether it may ask
    /// at all is SupportAsk's to say.
    /// </summary>
    private void AskForSupportLater()
    {
        if (_vm.BigThisStart) return;
        var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            if (!CalmOnHome()) return;
            _ = _vm.Support.TryAskAsync("opening", stillGood: CalmOnHome);
        };
        wait.Start();
    }

    private bool CalmOnHome() => IsVisible && WindowState != WindowState.Minimized && _vm.CurrentPage == "home"
        && !_vm.BigThisStart && _vm.Settings.Current.LastBigDay != DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
        && !_vm.PageCovered && !_vm.Tips.IsOpen && !AskDrop.IsOpen && !_vm.Ask.IsOpen;

    /// <summary>The support card fades in over the window, as What's new does.</summary>
    private void OnSupportOpened(object? sender, PropertyChangedEventArgs e)
    {
        if (!_vm.Support.IsOpen || !Motion.Enabled) return;
        SupportLayer.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, Motion.Reveal)
            { EasingFunction = Motion.Ease, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
        Motion.PopIn(SupportCard);
    }

    /// <summary>A click beside the support card: "Maybe later".</summary>
    private void SupportBackdrop_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => _vm.Support.LaterCommand.Execute(null);

    /// <summary>The What's new card fades in over the window when it opens.</summary>
    private void OnWhatsNewOpened(object? sender, PropertyChangedEventArgs e)
    {
        if (!_vm.WhatsNew.IsOpen || !Motion.Enabled) return;
        WhatsNewLayer.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, Motion.Reveal)
            { EasingFunction = Motion.Ease, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
        Motion.PopIn(WhatsNewCardHost);
    }

    /// <summary>
    /// While "Updating RigSight" is up, nothing of the window behind it may show through: the sidebar and the page are
    /// hidden (a scrollbar fading out was seen drawn over it), and the Settings menu, a window of its own, is closed (it
    /// stayed over the screen when the update was started from it). Back as they were if the update didn't install.
    /// </summary>
    private void OnUpdateScreen(object? sender, PropertyChangedEventArgs e)
    {
        bool up = _vm.Update.ShowOverlay;
        SidebarHost.Visibility = PagesPanel.Visibility = up ? Visibility.Hidden : Visibility.Visible;
        if (up) SettingsRow.IsChecked = false;
    }

    /// <summary>
    /// The question before ending a part of Windows takes the keyboard while it is up: Enter is its button in front,
    /// Esc cancels, and the list behind it no longer answers the keys.
    /// </summary>
    private void OnEndQuestionOpened(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm.Processes.Question.IsOpen) Dispatcher.BeginInvoke(() => EndQuestionLayer.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>
    /// A line of the Settings menu was picked: the menu goes away as its command runs. Not for the update line: the
    /// menu stays open and that line becomes the answer ("Checking…", then "Up to date" with a tick).
    /// </summary>
    /// <summary>
    /// A page pressed in the sidebar while something is open on it (a crash, a game, a change): back to the page itself, which
    /// is what its name promises. It's the one shown already, so nothing else would happen.
    /// </summary>
    private void NavClicked(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ViewModels.NavEntry { Key: var page } && page == _vm.CurrentPage)
            switch (page)
            {
                case "crashes": _vm.Crashes.CloseCaseCommand.Execute(null); break;
                case "games": _vm.Games.ShowLibrary(); break;
                case "timeline":
                    _vm.Timeline.CloseChangeCommand.Execute(null);
                    _vm.Timeline.CloseDriversCommand.Execute(null);
                    _vm.Timeline.CloseSlowCommand.Execute(null);
                    break;
            }
        // Picked from the pages that came over the page: they go, the one already open too.
        _vm.Sidebar.ClosePages(picked: true);
    }

    private void SettingsMenu_Click(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, MenuUpdate)) ShowUpdateAnswer(true);
        else SettingsRow.IsChecked = false;
    }

    /// <summary>The next time the menu opens its update line asks again: the answer shows only from a press until the menu closes.</summary>
    private void SettingsMenu_Closed(object? sender, EventArgs e) => ShowUpdateAnswer(false);

    private void ShowUpdateAnswer(bool answer)
    {
        MenuUpdateText.Visibility = answer ? Visibility.Collapsed : Visibility.Visible;
        MenuUpdateAnswer.Visibility = answer ? Visibility.Visible : Visibility.Collapsed;
        // The line's icon (its Tag) follows the answer too: a tick once it is up to date.
        if (answer) MenuUpdate.SetBinding(TagProperty, new System.Windows.Data.Binding("Update.AnswerIcon"));
        else
        {
            System.Windows.Data.BindingOperations.ClearBinding(MenuUpdate, TagProperty);
            MenuUpdate.Tag = ViewModels.UpdateViewModel.CheckIcon;
        }
    }

    private void EndQuestionBackdrop_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => _vm.Processes.Question.Cancel();

    private void InstructionsBackdrop_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => _vm.SettingsPage.Ai?.Editor.Dismiss();

    private void ExportBackdrop_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => _vm.Export.CloseCommand.Execute(null);
    private void PlanDialogBackdrop_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => _vm.Plans.CloseDialogsCommand.Execute(null);

    private void PageExportBackdrop_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => _vm.PageExport.CloseCommand.Execute(null);
    private void AddWidgetBackdrop_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => _vm.Widgets.AddListOpen = false;
    private void UsualBackdrop_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => _vm.Usual.CloseCommand.Execute(null);

    private void PresetsBackdrop_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => _vm.Presets.CloseCommand.Execute(null);

    private void WhatsNewBackdrop_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => _vm.WhatsNew.CloseCommand.Execute(null);

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.CurrentPage)) Open(_vm.CurrentPage);
    }

    // ── Opening a page: a loader at once, then the page whole (approved mock-up "Page loading, one rule", 2026-12-11) ──
    //
    // A click used to leave the old page on screen for up to 0.2 s while the window built the new one, then show the new
    // page's title over an empty body and its cards one by one as they were read (film strips of every page, 2026-12-11).
    // Now the old page goes in the same frame as the click and one loader takes its place; the page is built right after
    // that frame is drawn, and shown whole once its own history is in. A page already built with its history in shows at
    // once, as before. A part much slower than its page (Storage's Space you could free) keeps its own loader in its card.

    /// <summary>For each page, the model that says so and whether it is still reading what it shows first.</summary>
    private static readonly Dictionary<string, (Func<ShellViewModel, INotifyPropertyChanged> Of, Func<ShellViewModel, bool> Reading)> FirstRead = new()
    {
        ["home"] = (s => s.Home, s => !s.Home.Loaded),
        ["reports"] = (s => s.ReportsPage, s => !s.ReportsPage.Ready),
        ["apps"] = (s => s.Apps, s => !s.Apps.Ready),
        ["games"] = (s => s.Games, s => s.Games.IsLoading || s.Games.GameReading),
        ["processes"] = (s => s.Live, s => s.Live.AppsPending),
        ["crashes"] = (s => s.Crashes, s => !s.Crashes.Loaded),
        ["timeline"] = (s => s.Timeline, s => !s.Timeline.Loaded),
        ["startup"] = (s => s.Startup, s => s.Startup.ShowLoading),
        ["latency"] = (s => s.Latency, s => s.Latency.ShowLoading),
        ["closeups"] = (s => s.CloseUps, s => !s.CloseUps.Loaded),
        ["temperatures"] = (s => s.Live, s => s.Live.ChartPointsPending),
        ["cpu"] = (s => s.Cpu, s => s.Cpu.ShowLoading),
        ["gpu"] = (s => s.Gpu, s => s.Gpu.ShowLoading),
        ["power"] = (s => s.Power, s => s.Power.ShowLoading),
        ["fans"] = (s => s.Fans, s => s.Fans.ShowLoading),
        ["memory"] = (s => s.Memory, s => !s.Memory.Ready),
        ["storage"] = (s => s.Storage, s => !s.Storage.VolumesRead),
        ["network"] = (s => s.Network, s => !s.Network.Loaded),
    };

    /// <summary>The longest the loader stands in for a page: past it the page shows with its own loaders.</summary>
    private static readonly TimeSpan CoverAtMost = TimeSpan.FromSeconds(4);

    private string? _covering;
    private INotifyPropertyChanged? _coverWatch;
    private System.Windows.Threading.DispatcherTimer? _coverTimer;
    private DateTime _coverSince;

    // How the loader comes and goes (TRIAL 2026-12-11, the owner trying it; numbers from ChatGPT's review): the old page
    // goes at the click; the spinner waits a moment, so a quick page never flashes it, then fades in; once it shows it
    // stays long enough to be seen, not a flicker; and the page shows through as the loader fades away. First visits
    // only: a page already open is there at once, a little dimmed, and clears in a tenth of a second (Settle).
    // The app's motion since 2026-12-15 (Services/Motion.cs): the wait is the loaders' grace, the spinner comes in quick,
    // the page shows through at the standard time, a page come back to clears in the quick time.
    private static readonly TimeSpan SpinnerAfter = Motion.Grace;
    private static readonly Duration SpinnerFadeIn = new(Motion.Quick);
    private static readonly TimeSpan SpinnerAtLeast = Motion.LoaderAtLeast;
    private static readonly Duration CoverFadeOut = new(Motion.Standard);
    private static readonly Duration SettleFor = new(Motion.Quick);
    private const double SettleFrom = 0.7;
    private System.Windows.Threading.DispatcherTimer? _spinnerTimer;
    private System.Windows.Threading.DispatcherTimer? _revealTimer;
    private DateTime? _spinnerShownAt;
    // Which loader a fade belongs to: a fade that ends after another page was picked leaves the new loader alone.
    private int _coverRound;

    /// <summary>Whether the page's loader is up now (the tests).</summary>
    internal bool PageCovered => _covering is not null;

    /// <summary>Whether a loader or a page come back to is still clearing (the tests).</summary>
    internal bool PageClearing => _covering is null && PageCover.Visibility == Visibility.Visible;

    private bool Reading(string page) => FirstRead.TryGetValue(page, out var read) && read.Reading(_vm);

    private void Open(string page)
    {
        if (_pages.ContainsKey(page) && !Reading(page))
        {
            Uncover();
            ShowPage(page);
            KeepOpenPageInView();
            Settle();
            return;
        }
        // The loader in the old page's place, drawn before anything else is done: the page is built at Background, below
        // the window's drawing, so this frame reaches the screen first.
        Cover(page);
        Dispatcher.BeginInvoke(() =>
        {
            if (_vm.CurrentPage != page) return;
            ShowPage(page);
            KeepOpenPageInView();
            WatchFirstRead(page);
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// A game opened on the Games page is a page of its own: the same loader from the click until it's all in (its part of
    /// the page is built the first time one opens, which left an empty page until then), and the library come back to
    /// clears as any page does.
    /// </summary>
    private void OnGamesChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Opened from another page: Open covers it as the page changes. Not built yet: Open's own loader is up.
        if (_vm.CurrentPage != "games" || !_pages.ContainsKey("games")) return;
        if (e.PropertyName == nameof(ViewModels.GamesViewModel.GameReading) && _vm.Games.GameReading)
        {
            if (_covering is null) Cover("games");
            else if (_coverWatch is not null) return;
            StopReveal();
            WatchFirstRead("games");
        }
        else if (e.PropertyName == nameof(ViewModels.GamesViewModel.IsGame) && _vm.Games.IsLibrary && _covering is null) Settle();
    }

    private void Cover(string page)
    {
        Unwatch();
        StopCoverTimers();
        _coverRound++;
        _covering = page;
        _coverSince = DateTime.UtcNow;
        Solid();
        PageCover.IsHitTestVisible = true;
        PageCover.Visibility = Visibility.Visible;
        PageCoverSpinner.BeginAnimation(OpacityProperty, null);
        PageCoverSpinner.Visibility = Visibility.Hidden;
        _spinnerShownAt = null;
        _spinnerTimer = new System.Windows.Threading.DispatcherTimer(SpinnerAfter, System.Windows.Threading.DispatcherPriority.Normal, (_, _) =>
        {
            _spinnerTimer?.Stop();
            _spinnerTimer = null;
            if (_covering is null) return;
            _spinnerShownAt = DateTime.UtcNow;
            PageCoverSpinner.Opacity = 1;
            PageCoverSpinner.Visibility = Visibility.Visible;
            if (!Services.Motion.Enabled) return;
            var fade = Fade(0, 1, SpinnerFadeIn);
            fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
            fade.Completed += (_, _) => PageCoverSpinner.BeginAnimation(OpacityProperty, null);
            PageCoverSpinner.BeginAnimation(OpacityProperty, fade);
        }, Dispatcher);
        _spinnerTimer.Start();
    }

    /// <summary>The page is in: the loader goes, once its spinner has been seen long enough, fading to show the page.</summary>
    private void Reveal(string page)
    {
        if (_covering != page) return;
        Unwatch();
        StopCoverTimers();
        var wait = _spinnerShownAt is { } shown ? SpinnerAtLeast - (DateTime.UtcNow - shown) : TimeSpan.Zero;
        if (wait > TimeSpan.Zero)
        {
            _revealTimer = new System.Windows.Threading.DispatcherTimer(wait, System.Windows.Threading.DispatcherPriority.Normal, (_, _) => { StopCoverTimers(); FadeCover(page); }, Dispatcher);
            _revealTimer.Start();
            return;
        }
        FadeCover(page);
    }

    private void FadeCover(string page)
    {
        if (_covering != page) return;
        if (!Services.Motion.Enabled) { Uncover(); return; }
        _covering = null;
        int round = _coverRound;
        PageCover.IsHitTestVisible = false;
        var fade = Fade(1, 0, CoverFadeOut);
        fade.Completed += (_, _) => { if (round == _coverRound) Uncover(); };
        if (PageCoverSpinner.IsVisible) PageCoverSpinner.BeginAnimation(OpacityProperty, Fade(1, 0, CoverFadeOut));
        Veil(1).BeginAnimation(System.Windows.Media.Brush.OpacityProperty, fade);
    }

    /// <summary>
    /// A page come back to: there at once under a thin veil of the page's own colour, which clears (the owner, 2026-12-12:
    /// "a very small millisecond animation ... rather than like spawning the whole page"). Nothing moves and the page itself
    /// isn't see-through, so its text stays sharp. The whole-page fade and rise of 0.11 (0.2 s, from nothing) got in the way.
    /// </summary>
    private void Settle()
    {
        if (!Services.Motion.Enabled) return;
        int round = _coverRound;
        var veil = Veil(SettleFrom);
        PageCover.IsHitTestVisible = false;
        PageCover.Visibility = Visibility.Visible;
        // Begun once the page is drawn: laying a big one out would use up most of so short a time.
        Dispatcher.BeginInvoke(() =>
        {
            if (round != _coverRound) return;
            var fade = Fade(SettleFrom, 0, SettleFor);
            fade.Completed += (_, _) => { if (round == _coverRound) Uncover(); };
            veil.BeginAnimation(System.Windows.Media.Brush.OpacityProperty, fade);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>One short fade, 60 times a second at most: each frame draws the page under it again, and a 144 Hz screen asked for over twice that.</summary>
    private static System.Windows.Media.Animation.DoubleAnimation Fade(double from, double to, Duration length)
    {
        var fade = new System.Windows.Media.Animation.DoubleAnimation(from, to, length) { EasingFunction = Services.Motion.Ease };
        System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(fade, 60);
        return fade;
    }

    private Point? _pointerAt;

    /// <summary>
    /// While a page scrolls, WPF says the pointer moved each time the page moves under it, though the pointer itself
    /// stays put: every chart passing under it worked out and drew its hover on each frame of the scroll (2026-12-15, the
    /// user: chart pages lag when scrolled). Such a move, with the pointer where it was and nothing held, goes no further.
    /// A real move, a drag (a scroll bar's thumb) and any move once the scroll has settled go through as before.
    /// </summary>
    private void SkipStillMovesWhileScrolling(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        bool still = _pointerAt is { } was && Math.Abs(was.X - at.X) < 0.5 && Math.Abs(was.Y - at.Y) < 0.5;
        _pointerAt = at;
        if (still && Controls.Scrolling.IsGoing && System.Windows.Input.Mouse.Captured is null) e.Handled = true;
    }

    /// <summary>
    /// The cover's colour as one of its own, to fade. Its colour and not the cover itself: that's drawn as a layer the size
    /// of the page in every frame, on the drawing thread (timed against 1.30.0, 2026-12-12).
    /// </summary>
    private System.Windows.Media.Brush Veil(double opacity)
    {
        var veil = ((System.Windows.Media.Brush)FindResource("BgBrush")).CloneCurrentValue();
        veil.Opacity = opacity;
        PageCover.Background = veil;
        return veil;
    }

    /// <summary>The cover in the theme's own colour again, whole.</summary>
    private void Solid() => PageCover.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty, "BgBrush");

    private void StopCoverTimers()
    {
        _spinnerTimer?.Stop();
        _spinnerTimer = null;
        StopReveal();
    }

    private void StopReveal()
    {
        _revealTimer?.Stop();
        _revealTimer = null;
    }

    private void WatchFirstRead(string page)
    {
        if (_covering != page) return;
        Unwatch();
        if (!FirstRead.TryGetValue(page, out var read))
        {
            // A page with nothing to read first (Settings, Widgets): shown once it's laid out.
            Dispatcher.BeginInvoke(() => Reveal(page), System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }
        _coverWatch = read.Of(_vm);
        _coverWatch.PropertyChanged += OnCoverWatch;
        // A flag that's worked out from others may change without saying so: looked at again every tenth of a second too.
        _coverTimer = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(100), System.Windows.Threading.DispatcherPriority.Background, (_, _) => CheckCover(), Dispatcher);
        _coverTimer.Start();
        CheckCover();
    }

    private void OnCoverWatch(object? sender, PropertyChangedEventArgs e) => CheckCover();

    private void CheckCover()
    {
        if (_covering is not { } page) return;
        bool over = DateTime.UtcNow - _coverSince > CoverAtMost;
        if (!Reading(page) || over)
        {
            if (over) Core.Log.Write("app", $"{page}: still reading after {CoverAtMost.TotalSeconds:0} s, shown with its own loaders");
            Unwatch();
            // After the page's own work for the news has run (its lists filled, laid out), so it shows complete. Reading
            // again by then (Games' library is in, and now the game asked for): the loader stays for that too.
            Dispatcher.BeginInvoke(() =>
            {
                if (_covering != page || _coverWatch is not null) return;
                if (!over && Reading(page)) WatchFirstRead(page);
                else Reveal(page);
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void Unwatch()
    {
        if (_coverWatch is not null) _coverWatch.PropertyChanged -= OnCoverWatch;
        _coverWatch = null;
        _coverTimer?.Stop();
        _coverTimer = null;
    }

    private void Uncover()
    {
        Unwatch();
        StopCoverTimers();
        _coverRound++;
        _covering = null;
        _spinnerShownAt = null;
        Solid();
        PageCover.IsHitTestVisible = true;
        PageCover.Visibility = Visibility.Collapsed;
        PageCoverSpinner.BeginAnimation(OpacityProperty, null);
        PageCoverSpinner.Visibility = Visibility.Hidden;
    }

    /// <summary>
    /// Pages are built on first visit, so opening the app only pays for what you look at.
    /// </summary>
    private void ShowPage(string page)
    {
        // The page on screen, for the log: a crash that ends the app at once (a stack overflow) can write nothing itself,
        // and the agent's line about it then has this to go with it.
        Core.Log.Write("app", $"Showing {page}");
        if (!_pages.TryGetValue(page, out var view))
        {
            view = page switch
            {
                "reports" => new ReportsView { DataContext = _vm.ReportsPage },
                "apps" => new AppsView { DataContext = _vm.Apps },
                "games" => new GamesView { DataContext = _vm.Games },
                "crashes" => new CrashesView { DataContext = _vm.Crashes },
                "timeline" => new TimelineView { DataContext = _vm.Timeline },
                "temperatures" => new TemperaturesView { DataContext = _vm.Live },
                "fans" => new FansView { DataContext = _vm.Fans },
                "power" => new PowerView { DataContext = _vm.Power },
                "latency" => new LatencyView { DataContext = _vm.Latency },
                "startup" => new StartupView { DataContext = _vm.Startup },
                "closeups" => new CloseUpsView { DataContext = _vm.CloseUps },
                "gpu" => new PartView { DataContext = _vm.Gpu },
                "cpu" => new PartView { DataContext = _vm.Cpu },
                ViewModels.SidebarViewModel.SecondGpuKey => new SecondGpuView { DataContext = _vm.Gpu2 },
                ViewModels.SidebarViewModel.AllPagesKey => new AllPagesView { DataContext = _vm.AllPages },
                "network" => new NetworkView { DataContext = _vm.Network },
                "memory" => new MemoryView { DataContext = _vm.Memory },
                "processes" => new ProcessesView { DataContext = _vm.Processes },
                "storage" => new StorageView { DataContext = _vm.Storage },
                "sensors" => new SensorsView { DataContext = _vm.Live },
                "widgets" => new WidgetsView { DataContext = _vm.Widgets },
                "overlay" => new OverlayView { DataContext = _vm.Overlay },
                "taskbar" => new TaskbarView { DataContext = _vm.Taskbar },
                "settings" => new SettingsView { DataContext = _vm.SettingsPage },
                _ when _vm.FindCustomPage(page) is { } custom => new CustomPageView { DataContext = custom },
                _ => new HomeView { DataContext = _vm.Home },
            };
            _pages[page] = view;
        }
        if (KeptInPlace.Contains(page))
        {
            if (view.Parent is null) PageDeck.Children.Add(view);
            PageHost.Content = null;
            PageHost.Visibility = Visibility.Collapsed;
        }
        else
        {
            PageHost.Visibility = Visibility.Visible;
            PageHost.Content = view;
        }
        foreach (var kept in PageDeck.Children.OfType<FrameworkElement>())
            if (kept != PageHost) kept.Visibility = kept == view ? Visibility.Visible : Visibility.Collapsed;
    }

    public void BringToFront()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }
}
