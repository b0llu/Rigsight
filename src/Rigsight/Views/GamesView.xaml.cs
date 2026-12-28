using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Rigsight.Controls;
using Rigsight.Core;

namespace Rigsight.Views;

public partial class GamesView : UserControl
{
    public GamesView()
    {
        InitializeComponent();
        Covers.LayoutUpdated += (_, _) => FitLibrary();
        PageScroll.ScrollChanged += HoldPointerWhileScrolling;
        // A game opened is its own page: it starts at its top, and the library keeps its place for the way back.
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is ViewModels.GamesViewModel old) { old.PropertyChanged -= OnChanged; old.RunsRangeEditRequested -= OpenRunsRangeEditor; old.PlayOpened -= ShowRuns; old.BackToList -= ShowList; old.Rows.CollectionChanged -= OnRowsChanged; }
            if (e.NewValue is ViewModels.GamesViewModel vm) { vm.PropertyChanged += OnChanged; vm.RunsRangeEditRequested += OpenRunsRangeEditor; vm.PlayOpened += ShowRuns; vm.BackToList += ShowList; vm.Rows.CollectionChanged += OnRowsChanged; }
        };
    }

    // ── One game: built the first time a game opens (a LazyTab), so its named parts are found as it loads ──
    private FrameworkElement? _game;
    private DatePager? RunsPager;
    private System.Windows.Controls.Primitives.Popup? RunsMenu;
    private RangeEditor? RunsRangeEditor;
    private ScrollViewer? SettingsScroll;
    private ItemsControl? SettingsList;
    private Button? SettingsMore;
    private FrameworkElement? RunsCard, EveryPlayCard;
    private ScrollViewer? PlaysScroll;
    private TextBlock? SettingsMoreText;

    private void Game_Loaded(object sender, RoutedEventArgs e)
    {
        // Loaded again on every return to the page: wired once.
        if (sender is not FrameworkElement root || root == _game) return;
        _game = root;
        T? Part<T>(string name) where T : class => root.FindName(name) as T;
        RunsPager = Part<DatePager>("RunsPager");
        RunsMenu = Part<System.Windows.Controls.Primitives.Popup>("RunsMenu");
        RunsRangeEditor = Part<RangeEditor>("RunsRangeEditor");
        SettingsScroll = Part<ScrollViewer>("SettingsScroll");
        SettingsList = Part<ItemsControl>("SettingsList");
        SettingsMore = Part<Button>("SettingsMore");
        RunsCard = Part<FrameworkElement>("RunsCard");
        EveryPlayCard = Part<FrameworkElement>("EveryPlayCard");
        PlaysScroll = Part<ScrollViewer>("PlaysScroll");
        SettingsMoreText = Part<TextBlock>("SettingsMoreText");
        // "How it runs": the range menu and editor as on Temperatures, and a play or week clicked on the chart.
        if (RunsPager is not null) RunsPager.LabelCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(OpenRunsMenu);
        if (RunsMenu is not null)
            RunsMenu.CustomPopupPlacementCallback = (popup, target, _) =>
                [new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point(target.Width - popup.Width + 8, target.Height + 6), System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)];
        if (RunsRangeEditor is not null) RunsRangeEditor.Applied += (from, to) => (DataContext as ViewModels.GamesViewModel)?.SetRunsCustom(from, to);
        if (Part<RunsChart>("Runs") is { } runs) runs.Opened += point => (DataContext as ViewModels.GamesViewModel)?.OpenFromChart(point);
    }

    /// <summary>
    /// A play opened in Every play (2026-12-17, approved canvas: in its row): the list lets go of its height so the panel
    /// under the row isn't a box inside a box, and the page brings the row to the top of the window.
    /// </summary>
    private void ShowRuns()
    {
        if (PlaysScroll is null) return;
        // Opened from the chart, its row may be off the window: the page glides to it. A row pressed is in view already and
        // the page stays (it jumped on every press, 2026-12-18).
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            if (OpenRow() is not { } row) return;
            // Half hidden in the box (or opened from the chart): brought in by the least scroll, at once, so the panel's grow
            // starts from where the row really is.
            double inBox = row.TranslatePoint(new Point(), PlaysScroll).Y;
            if (inBox < 0) PlaysScroll.ScrollToVerticalOffset(PlaysScroll.VerticalOffset + inBox);
            else if (inBox + row.ActualHeight > PlaysScroll.ViewportHeight) PlaysScroll.ScrollToVerticalOffset(PlaysScroll.VerticalOffset + inBox + row.ActualHeight - PlaysScroll.ViewportHeight);
            double at = row.TranslatePoint(new Point(), PageScroll).Y;
            if (at < 0 || at + row.ActualHeight > PageScroll.ViewportHeight)
                SmoothWheel.GlideTo(PageScroll, PageScroll.VerticalOffset + at - 90, Services.Motion.Reveal);
        });
    }

    /// <summary>The opened play's row in Every play, if it's there.</summary>
    private FrameworkElement? OpenRow() =>
        PlaysScroll?.Content is ItemsControl list && list.Items.OfType<ViewModels.PlayRow>().FirstOrDefault(r => r.IsOpen) is { } open
            ? list.ItemContainerGenerator.ContainerFromItem(open) as FrameworkElement : null;

    /// <summary>A panel was just added to Every play (a play read after opening): it grows in, not one shown again.</summary>
    private bool _panelComing;

    private void OnRowsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems?.OfType<ViewModels.PlayRow>().Any(r => r.IsPanel) == true) _panelComing = true;
    }

    /// <summary>
    /// The opened play's panel, all of it read, grows from its row to its full height while its parts fade in. Every play
    /// stays a box (2026-12-18, way A on the canvas: turning into the whole list pushed every card under it thousands of
    /// pixels down): the box grows down by the panel in the same move, so only the cards under it move, once. If the panel
    /// would then end below the window the page glides with it, never so far its row leaves the top.
    /// </summary>
    private void PlayPanel_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Border panel || !_panelComing) return;
        _panelComing = false;
        double full = panel.ActualHeight + panel.Margin.Top + panel.Margin.Bottom;
        if (full <= 0 || PlaysScroll is null || OpenRow() is not { } row) return;
        // The pressed row stays where it is: the box grows down by what the panel needs below it (2026-12-18: gliding the
        // play to the box's top took it off the window when the box's top was above it).
        double usual = Math.Round(400 * Roomy.Factor), was = PlaysScroll.ActualHeight;
        double rowInBox = Math.Max(0, row.TranslatePoint(new Point(), PlaysScroll).Y);
        double tall = Math.Max(usual, rowInBox + row.ActualHeight + full);
        var length = Services.Motion.Enabled ? Services.Motion.Reveal : TimeSpan.Zero;
        PlaysScroll.BeginAnimation(MaxHeightProperty, new System.Windows.Media.Animation.DoubleAnimation(was, tall, length) { EasingFunction = Services.Motion.Ease });
        double top = PlaysScroll.TranslatePoint(new Point(), PageScroll).Y;
        double over = top + rowInBox + row.ActualHeight + full + 26 - PageScroll.ViewportHeight;
        if (over > 0 && Math.Min(over, top + rowInBox - 90) is var by && by > 0)
            SmoothWheel.GlideTo(PageScroll, PageScroll.VerticalOffset + by, Services.Motion.Reveal);
        // The box follows the panel from now on: a stretch opened under Where it stuttered makes it taller, and the box grows
        // with it rather than scrolling inside the page (2026-12-18, the user: the page lagged with a stretch open).
        panel.SizeChanged -= FollowPanel;
        if (!Services.Motion.Enabled) { panel.SizeChanged += FollowPanel; return; }
        var grow = new System.Windows.Media.Animation.DoubleAnimation(0, panel.ActualHeight, Services.Motion.Reveal) { EasingFunction = Services.Motion.Ease, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop };
        // Back to its own height when done (its stutter lines open and close in it), and its parts drawn sharp again.
        grow.Completed += (_, _) => { panel.BeginAnimation(HeightProperty, null); panel.ClipToBounds = false; panel.SizeChanged += FollowPanel; };
        panel.ClipToBounds = true;
        panel.BeginAnimation(HeightProperty, grow);
        if (panel.Child is UIElement parts)
        {
            var fade = new System.Windows.Media.Animation.DoubleAnimation(0, 1, Services.Motion.Reveal) { EasingFunction = Services.Motion.Ease, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop };
            fade.Completed += (_, _) => parts.BeginAnimation(OpacityProperty, null);
            parts.BeginAnimation(OpacityProperty, fade);
        }
    }

    private System.Windows.Threading.DispatcherTimer? _scrollSettle;

    /// <summary>
    /// While the page scrolls, Every play takes no pointer (2026-12-18: with a play open the list fills most of the page,
    /// and each row passing under a still pointer faded its hover in and out, the cost the animation notes measured for
    /// long lists). It takes the pointer again once the scroll has settled, as <see cref="Scrolling.SettleMs"/> counts it.
    /// </summary>
    private void HoldPointerWhileScrolling(object sender, System.Windows.Controls.ScrollChangedEventArgs e)
    {
        if (e.VerticalChange == 0 || e.OriginalSource != PageScroll || PlaysScroll?.Content is not UIElement list) return;
        list.IsHitTestVisible = false;
        _scrollSettle ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(Scrolling.SettleMs), System.Windows.Threading.DispatcherPriority.Input,
            (_, _) => { _scrollSettle!.Stop(); if (PlaysScroll?.Content is UIElement l) l.IsHitTestVisible = true; }, Dispatcher);
        _scrollSettle.Stop();
        _scrollSettle.Start();
    }

    /// <summary>The opened play's panel changed height (a stretch opened or closed in it): the box takes the new height.</summary>
    private void FollowPanel(object sender, SizeChangedEventArgs e)
    {
        if (!e.HeightChanged || sender is not Border panel || PlaysScroll is null || OpenRow() is not { } row) return;
        double usual = Math.Round(400 * Roomy.Factor);
        double rowInBox = Math.Max(0, row.TranslatePoint(new Point(), PlaysScroll).Y);
        double tall = Math.Max(usual, rowInBox + row.ActualHeight + panel.ActualHeight + panel.Margin.Top + panel.Margin.Bottom);
        var length = Services.Motion.Enabled ? Services.Motion.Standard : TimeSpan.Zero;
        PlaysScroll.BeginAnimation(MaxHeightProperty, new System.Windows.Media.Animation.DoubleAnimation(PlaysScroll.ActualHeight, tall, length) { EasingFunction = Services.Motion.Ease });
    }

    /// <summary>The opened play closed: the box shrinks back to its usual height in the same time it grew.</summary>
    private void ShowList()
    {
        if (PlaysScroll is null) return;
        double usual = Math.Round(400 * Roomy.Factor), was = PlaysScroll.ActualHeight;
        if (!Services.Motion.Enabled || was <= usual) { PlaysScroll.BeginAnimation(MaxHeightProperty, null); return; }
        var shrink = new System.Windows.Media.Animation.DoubleAnimation(was, usual, Services.Motion.Reveal) { EasingFunction = Services.Motion.Ease, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop };
        PlaysScroll.BeginAnimation(MaxHeightProperty, shrink);
    }

    /// <summary>
    /// The opened game's ⋯ (1.23.0, approved mock-up): Not a game, then the game's folder. Built as Apps' menu is, under
    /// the button with the right edges lined up, an icon on every item so the words line up.
    /// </summary>
    private void GameMore_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.GamesViewModel vm || vm.Opened is null || sender is not Button button) return;
        var menu = new ContextMenu
        {
            PlacementTarget = button,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Custom,
            CustomPopupPlacementCallback = (popup, target, _) =>
                [new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point(target.Width - popup.Width, target.Height + 4), System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)],
        };
        static MenuItem Item(string header, string glyph) => new()
        {
            Header = header,
            Icon = new TextBlock { Text = glyph, Style = (Style)Application.Current.FindResource("Icon"), FontSize = Controls.IconSize.S14 },
            FocusVisualStyle = null,
        };
        var notGame = Item(Lang.T("Not a game"), ""); // game controller
        notGame.Command = vm.NotAGameCommand;
        menu.Items.Add(notGame);
        var folder = Item(Lang.T("Open game folder"), ""); // folder
        folder.Command = vm.OpenFolderCommand;
        folder.IsEnabled = vm.GameHasFolder;
        menu.Items.Add(folder);
        menu.IsOpen = true;
    }

    /// <summary>"N apps you marked as not games": opens the list to put them back (closes on a click outside it).</summary>
    private void NotGames_Click(object sender, RoutedEventArgs e)
    {
        // A click on the line while the list is open closes it (a click outside it) and must not open it again.
        if (Environment.TickCount64 - _notGamesClosedAt < 250) return;
        NotGamesMenu.Closed -= NotGamesMenu_Closed;
        NotGamesMenu.Closed += NotGamesMenu_Closed;
        NotGamesMenu.IsOpen = true;
    }

    private long _notGamesClosedAt;
    private void NotGamesMenu_Closed(object? sender, EventArgs e) => _notGamesClosedAt = Environment.TickCount64;

    private long _runsMenuClosedAt;

    private void OpenRunsMenu()
    {
        // In a play the label only says which play; a click on it while the menu is open closes it and must not open it again.
        if (DataContext is not ViewModels.GamesViewModel { FramesView: false } || RunsMenu is null) return;
        if (Environment.TickCount64 - _runsMenuClosedAt < 250) return;
        RunsMenu.IsOpen = true;
    }

    private void RunsMenu_Closed(object? sender, EventArgs e) => _runsMenuClosedAt = Environment.TickCount64;

    private void RunsMenu_Click(object sender, RoutedEventArgs e) { if (RunsMenu is not null) RunsMenu.IsOpen = false; }

    private void OpenRunsRangeEditor()
    {
        if (DataContext is not ViewModels.GamesViewModel vm || RunsRangeEditor is null || RunsPager is null) return;
        var (from, to) = (vm.RunsFrom, vm.RunsTo);
        Dispatcher.BeginInvoke(() => RunsRangeEditor.Open(RunsPager, from, to, vm.RunsHistoryStart), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// The library's search and buttons beside its title where they fit, else on a line of their own under it (at the
    /// window's narrowest they ran over the title and the search box was cut).
    /// </summary>
    private void LibraryHead_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        LibraryTitle.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        LibraryTools.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        bool below = LibraryTitle.DesiredSize.Width + 20 + LibraryTools.DesiredSize.Width > LibraryHead.ActualWidth;
        Grid.SetRow(LibraryTools, below ? 1 : 0);
        Grid.SetColumn(LibraryTools, below ? 0 : 1);
        Grid.SetColumnSpan(LibraryTools, below ? 2 : 1);
        LibraryTools.HorizontalAlignment = below ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        LibraryTools.Margin = below ? new Thickness(0, 6, 0, 0) : new Thickness(20, -8, 0, 0); // each tool has 8 above it, for when they wrap
    }

    private double _libraryOffset;
    private bool _wasGame;
    private string? _openKey;

    private void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModels.GamesViewModel.Search) && sender is ViewModels.GamesViewModel searched)
        {
            // While searching, the box keeps the height it had: fewer covers (or none) don't pull the shelf up.
            bool searching = Core.TextMatch.Words(searched.Search).Length > 0;
            if (searching && LibraryBox.MinHeight == 0) LibraryBox.MinHeight = LibraryBox.ActualHeight;
            else if (!searching) LibraryBox.MinHeight = 0;
            return;
        }
        // The last one put back: the list it was in goes with its line.
        if (e.PropertyName == nameof(ViewModels.GamesViewModel.HasNotGames) && sender is ViewModels.GamesViewModel { HasNotGames: false })
        {
            NotGamesMenu.IsOpen = false;
            return;
        }
        if (e.PropertyName != nameof(ViewModels.GamesViewModel.IsGame) || sender is not ViewModels.GamesViewModel vm) return;
        bool wasGame = _wasGame;
        _wasGame = vm.IsGame;
        string? key = vm.Opened?.Entry.Key;
        bool sameGame = wasGame && key == _openKey;
        _openKey = key;
        if (vm.IsGame)
        {
            if (!wasGame) _libraryOffset = PageScroll.VerticalOffset;
            // The page's own refresh opens the same game again: the reader stays where they were.
            if (!sameGame) PageScroll.ScrollToTop();
        }
        else if (wasGame)
        {
            double back = _libraryOffset;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => PageScroll.ScrollToVerticalOffset(back));
        }
    }

    /// <summary>
    /// The library box shows two full rows of covers and half of the third, so it's plain there's more to scroll and the
    /// shelf under it stays in sight; with fewer games it shrinks to them (no empty space).
    /// </summary>
    private void FitLibrary()
    {
        if (FindGrid(Covers) is not { RowHeight: > 0 } grid) return;
        double max = grid.RowHeight * 2.5 + grid.RowGap * 2 + 12;
        if (Math.Abs(LibraryBox.MaxHeight - max) > 0.5) LibraryBox.MaxHeight = max;
    }

    // ── How it's set: a list that plainly scrolls ──

    private const double SettingsTallest = 372, SettingsFade = 36;

    /// <summary>
    /// The list stops halfway through a line (a list that ended on a line's edge looked complete), the end with more fades as
    /// the sidebar's does, and "N more settings" counts the lines not wholly in sight; none of it when everything fits.
    /// </summary>
    private void SettingsScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // Its first layout can come before the section's Loaded: its parts found here then.
        if (sender is not ScrollViewer box) return;
        SettingsScroll = box;
        SettingsList ??= box.FindName("SettingsList") as ItemsControl;
        SettingsMore ??= box.FindName("SettingsMore") as Button;
        SettingsMoreText ??= box.FindName("SettingsMoreText") as TextBlock;
        if (SettingsList is null || SettingsMore is null || SettingsMoreText is null) return;
        double cut = SettingsTallest;
        int below = 0;
        for (int i = 0; i < SettingsList.Items.Count; i++)
        {
            if (SettingsList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement line || line.ActualHeight <= 0) continue;
            double top = line.TranslatePoint(new Point(), SettingsList).Y;
            if (top < SettingsTallest && top + line.ActualHeight > SettingsTallest) cut = top + line.ActualHeight / 2;
            double inView = line.TranslatePoint(new Point(), box).Y;
            if (SettingsList.Items[i] is ViewModels.SettingLine { IsGroup: false } && inView + line.ActualHeight > box.ViewportHeight + 1) below++;
        }
        if (Math.Abs(box.MaxHeight - cut) > 0.5) box.MaxHeight = cut;

        if (box.ScrollableHeight < 0.5) { box.OpacityMask = null; ShowSettingsMore(false); return; }
        bool above = box.VerticalOffset > 1, more = box.VerticalOffset < box.ScrollableHeight - 1;
        double f = SettingsFade / Math.Max(box.ActualHeight, SettingsFade * 2);
        var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        mask.GradientStops.Add(new GradientStop(above ? Colors.Transparent : Colors.Black, 0));
        mask.GradientStops.Add(new GradientStop(Colors.Black, f));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 1 - f));
        mask.GradientStops.Add(new GradientStop(more ? Colors.Transparent : Colors.Black, 1));
        mask.Freeze();
        box.OpacityMask = mask;
        if (more && below > 0)
        {
            SettingsMoreText.Text = below == 1 ? Lang.T("1 more setting") : Lang.T($"{below} more settings");
            System.Windows.Automation.AutomationProperties.SetName(SettingsMore, SettingsMoreText.Text);
        }
        ShowSettingsMore(more && below > 0);
    }

    /// <summary>The button fades in and out (pop-ins fade only).</summary>
    private void ShowSettingsMore(bool show)
    {
        if (SettingsMore is null) return;
        bool shown = SettingsMore.Visibility == Visibility.Visible && SettingsMore.Tag is not "hiding";
        if (show == shown) return;
        var fade = new System.Windows.Media.Animation.DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(150));
        if (show) { if (SettingsMore.Visibility != Visibility.Visible) fade.From = 0; SettingsMore.Tag = null; SettingsMore.Visibility = Visibility.Visible; }
        else
        {
            SettingsMore.Tag = "hiding";
            fade.Completed += (_, _) => { if (SettingsMore.Tag is "hiding") { SettingsMore.Visibility = Visibility.Collapsed; SettingsMore.Tag = null; } };
        }
        SettingsMore.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>On by most of a box, so the line that was cut in half is whole at the top.</summary>
    private void SettingsMore_Click(object sender, RoutedEventArgs e) =>
        SettingsScroll?.ScrollToVerticalOffset(SettingsScroll.VerticalOffset + Math.Max(SettingsScroll.ViewportHeight - 60, 40));

    private static CoverGrid? FindGrid(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is CoverGrid g) return g;
            if (FindGrid(child) is { } found) return found;
        }
        return null;
    }
}
