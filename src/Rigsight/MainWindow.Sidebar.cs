using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Rigsight.Controls;
using Rigsight.Services;
using Motion = Rigsight.Services.Motion;

namespace Rigsight;

/// <summary>
/// The sidebar (a rail of areas, and an area's pages beside it): folding it, by the button at the rail's foot or Ctrl+B, at
/// once and with no animation (the user, 2026-10-25: the page widened before the sidebar finished closing); the pages that
/// come over the page while it's folded; dragging a page; the fades at the ends of pages that scroll.
/// </summary>
public partial class MainWindow
{
    private void SetUpSidebar()
    {
        // Ctrl+B folds and opens it, as in most apps with a sidebar (not while typing).
        PreviewKeyDown += (_, _) => _railMouse = false;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.B || Keyboard.Modifiers != ModifierKeys.Control || Keyboard.FocusedElement is TextBoxBase) return;
            _vm.Sidebar.ToggleIconsCommand.Execute(null);
            e.Handled = true;
        };
        // A theme change repaints the fades in the new sidebar colour (after the theme is in place).
        _vm.Settings.Changed += () => Dispatcher.BeginInvoke(() => { _fadeColor = null; NavScroll_ScrollChanged(NavScroll, null!); }, DispatcherPriority.Background);
        // Another area's pages: from their top. Over the page they have another colour.
        _vm.Sidebar.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ViewModels.SidebarViewModel.Area))
            {
                if (_vm.Sidebar.Area == _areaShown) return;
                _areaShown = _vm.Sidebar.Area;
                NavScroll.ScrollToTop();
                _fadeColor = null;
                SwapNames();
                if (_vm.Sidebar.PagesFloat) PlacePages();
            }
            if (e.PropertyName == nameof(ViewModels.SidebarViewModel.Folded)) MoveCards();
            if (e.PropertyName == nameof(ViewModels.SidebarViewModel.PagesFloat) && _vm.Sidebar.PagesFloat) { CloseCards(); SettingsRow.IsChecked = false; }
            if (e.PropertyName is nameof(ViewModels.SidebarViewModel.PagesShown) or nameof(ViewModels.SidebarViewModel.Folded)) PlaceColumn();
        };
        _pagesSlide = new BoxSlide(PagesColumn);
        _cardsSlide = new BoxSlide(FootBox);
        _cards = [.. FootCards.Children.OfType<Decorator>()];
        MoveCards();
        PlaceColumn();
        SetUpSettingsMenu();
        SetUpTips();
        // A box comes out as the pointer rests on an area, on an icon at the rail's foot or on Settings, and goes once it leaves.
        _vm.Sidebar.ByMouse = () => { bool was = _railMouse; _railMouse = false; return was; };
        _hoverOpen.Tick += (_, _) => { _hoverOpen.Stop(); HoverNow(); };
        _hoverClose.Tick += (_, _) => { _hoverClose.Stop(); if (!Stays && _drag is null) CloseOut(); };
        Body.PreviewMouseMove += (_, e) => { if (e.StylusDevice is null) HoverMove(TargetUnder(e.GetPosition), e.GetPosition(Body), e.Timestamp); };
        Body.MouseLeave += (_, e) => { if (e.StylusDevice is null) HoverMove(null, new Point(-1, -1), e.Timestamp); };
        // It goes with a press anywhere but on it and the rail. On the page that press does nothing else.
        PreviewMouseDown += (_, e) =>
        {
            if (Out is null || e.OriginalSource is not DependencyObject at || IsIn(at, PagesColumn) || IsIn(at, FootBox) || IsIn(at, RailTipBox) || IsIn(at, SidebarHost) || IsIn(at, SettingsMenu.Child)) return;
            // Out only for the pointer, the press is meant for the page under it.
            bool swallow = Stays && IsIn(at, PagesPanel);
            CloseOut();
            if (swallow) e.Handled = true;
        };
        // …and with Esc, unless something is open over the window (that closes first, see MainWindow.xaml.cs).
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || e.Handled || Out is null || _vm.PageCovered || _vm.Ask.IsOpen) return;
            CloseOut();
            e.Handled = true;
        };
        // A page can be dragged to another place, in any group, with nothing on screen to say so (the user, 2026-11-24).
        NavScroll.PreviewMouseLeftButtonDown += Drag_Down;
        NavScroll.PreviewMouseMove += Drag_Move;
        NavScroll.PreviewMouseLeftButtonUp += Drag_Up;
        // Only its own: the pressed row losing the mouse to it as a drag starts bubbles up here too, and ended the drag
        // before its line and cursor were put up, which then stayed (the user, 2026-11-30).
        NavScroll.LostMouseCapture += (_, e) => { if (e.OriginalSource == NavScroll && _drag is { Started: true }) EndDrag(drop: false); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && _drag is { Started: true }) { EndDrag(drop: false); e.Handled = true; } };
    }

    private static bool IsIn(DependencyObject at, DependencyObject inside)
    {
        for (DependencyObject? d = at; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d == inside) return true;
        return false;
    }

    /// <summary>The least width with the pages beside the rail: the page keeps the 908 px it had at least before (1140 less the 232 px sidebar).</summary>
    private const double RoomForPages = 1172;

    /// <summary>A short window: the rail's buttons are a little lower, so every area still fits. A narrow one: the pages come over the page.</summary>
    private void Body_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Its own size, before the zoom: the room there really is.
        SidebarLook.SetShort(SidebarHost, Body.ActualHeight < 700);
        _vm.Sidebar.Narrow = Body.ActualWidth < RoomForPages;
    }

    // ── The boxes beside the rail, out on hover (approved mock-up 2026-12-01): an area's pages while folded, a card at the rail's
    // foot while folded, and Settings' menu. One at a time. ──

    /// <summary>How long the pointer rests on a button before its box comes out, on the next one while one is out, and off them before it goes (ms).</summary>
    internal const int HoverWait = 90, HoverNext = 40, HoverLeave = 220;

    /// <summary>Faster than this (px a ms) the pointer is passing over, and the wait starts again.</summary>
    private const double Passing = 0.4;

    /// <summary>Settings as what the pointer is on; an icon at the rail's foot is its card's key, an area is its group.</summary>
    internal const string OnSettings = "settings";

    private readonly DispatcherTimer _hoverOpen = new(DispatcherPriority.Input), _hoverClose = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(HoverLeave) };
    private object? _hoverTarget, _hoverDone;
    private (Point At, int Time) _hoverLast;
    private bool _railMouse;

    /// <summary>The mouse pressed an area: its page opens, and its pages don't come out again until the pointer has been elsewhere.</summary>
    private void Rail_Down(object sender, MouseButtonEventArgs e)
    {
        _railMouse = e.StylusDevice is null;
        _hoverOpen.Stop();
        _hoverDone = AreaUnder(e.GetPosition(RailAreas));
    }

    /// <summary>What the box that's out is for; null for none.</summary>
    internal object? Out => _vm.Sidebar.PagesFloat ? _vm.Sidebar.Area : CardsOut ?? (SettingsMenu.IsOpen ? OnSettings : null);

    /// <summary>It was pressed for: it stays however the pointer moves.</summary>
    private bool Stays => _vm.Sidebar.PagesFloat ? !_vm.Sidebar.PagesPeek : CardsOut is not null ? _cardsStay : _menuStays;

    private void CloseOut()
    {
        _vm.Sidebar.ClosePages();
        CloseCards();
        SettingsRow.IsChecked = false;
    }

    /// <summary>What the pointer is on: an area, an icon at the rail's foot, Settings; null for none of them.</summary>
    private object? TargetUnder(Func<IInputElement, Point> at)
    {
        var row = at(SettingsRow);
        if (SettingsRow.IsVisible && row.X >= 0 && row.X < SettingsRow.ActualWidth && row.Y >= 0 && row.Y < SettingsRow.ActualHeight) return OnSettings;
        if (!_vm.Sidebar.Folded) return null;
        return FootIcons.At(at(FootIcons))?.CommandParameter ?? AreaUnder(at(RailAreas));
    }

    /// <summary>The pointer moved: over a button that has a box (null for none), at a place in the window's body.</summary>
    internal void HoverMove(object? target, Point at, int time)
    {
        var (from, then) = _hoverLast;
        _hoverLast = (at, time);
        if (_drag is not null || _vm.PageCovered || _vm.Ask.IsOpen || _vm.Tips.IsIntro)
        {
            _hoverOpen.Stop();
            return;
        }
        if (target is ViewModels.SidebarGroup && !_vm.Sidebar.Folded) target = null;
        if (_vm.Tips.IsRailTip && (target is ViewModels.SidebarGroup || OnBox(at)))
        {
            _vm.Sidebar.LetGo();
            _vm.Tips.RailUsed();
        }
        if (!Equals(target, _hoverDone)) _hoverDone = null;
        if (OnBox(at))
        {
            _hoverOpen.Stop();
            _hoverClose.Stop();
            return;
        }
        if (target is null)
        {
            _hoverOpen.Stop();
            _hoverTarget = null;
            if (Out is not null && !Stays && !_hoverClose.IsEnabled) _hoverClose.Start();
            return;
        }
        _hoverClose.Stop();
        if (Equals(target, _hoverDone) || Equals(target, Out))
        {
            _hoverOpen.Stop();
            _hoverTarget = target;
            return;
        }
        double right = at.X - from.X, down = Math.Abs(at.Y - from.Y), speed = Math.Sqrt(right * right + down * down) / Math.Max(1, time - then);
        // On its way to the box that's out, over another button: that one waits for it to stop there.
        bool onItsWay = Out is not null && right > 0 && right > down * 0.6;
        if (Equals(target, _hoverTarget) && _hoverOpen.IsEnabled && speed < Passing && !onItsWay) return;
        _hoverTarget = target;
        _hoverOpen.Stop();
        _hoverOpen.Interval = TimeSpan.FromMilliseconds(onItsWay ? 160 : Out is not null ? HoverNext : HoverWait);
        _hoverOpen.Start();
    }

    /// <summary>The pointer is on the box that's out, or in the gap between it and the rail.</summary>
    private bool OnBox(Point at)
    {
        if (SettingsMenu.IsOpen && SettingsMenu.Child.IsMouseOver) return true;
        if ((_vm.Sidebar.PagesFloat ? PagesColumn : CardsOut is not null ? FootBox : null) is not { } box) return false;
        var place = box.TranslatePoint(new Point(0, 0), Body);
        return at.X >= SidebarHost.ActualWidth && at.X < place.X + box.ActualWidth && at.Y >= place.Y - 4 && at.Y < place.Y + box.ActualHeight + 4;
    }

    /// <summary>The wait is over: the box comes out, if the pointer is still there.</summary>
    private void HoverNow()
    {
        if (_hoverTarget is not { } target || _drag is not null || !Equals(HoverUnder?.Invoke() ?? TargetUnder(Mouse.GetPosition), target)) return;
        if (target is ViewModels.SidebarGroup area)
        {
            _vm.Sidebar.Peek(area);
            return;
        }
        _vm.Sidebar.ClosePages();
        if (target is OnSettings)
        {
            CloseCards();
            _menuByPointer = true;
            SettingsRow.IsChecked = true;
            _menuByPointer = false;
        }
        else
        {
            SettingsRow.IsChecked = false;
            ShowCards((string)target, stay: false);
        }
    }

    /// <summary>What the pointer is on, for the tests (they move no pointer).</summary>
    internal Func<object?>? HoverUnder { get; set; }

    private const double Gap = 6;

    /// <summary>
    /// Puts a box beside the rail: level with a button (<paramref name="foot"/>: its end level with the button's), and never past
    /// the window's foot. Run again as its size changes.
    /// </summary>
    private void Beside(FrameworkElement box, FrameworkElement button, bool foot)
    {
        double room = PagesPanel.ActualHeight;
        if (room <= 0 || !button.IsVisible) return;
        box.MaxHeight = Math.Max(0, room - 16);
        box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double height = box.DesiredSize.Height - box.Margin.Top - box.Margin.Bottom;
        double top = button.TranslatePoint(new Point(0, 0), PagesPanel).Y;
        double y = foot ? top + button.ActualHeight - height : top + 2;
        y = Math.Round(Math.Max(8, Math.Min(y, room - height - 8)));
        if (box.Margin.Top != y || box.Margin.Left != Gap) box.Margin = new Thickness(Gap, y, 0, 0);
    }

    private void Box_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender == PagesColumn && _vm.Sidebar.PagesFloat) PlacePages();
        else if (sender == FootBox && CardsOut is not null) PlaceCards();
    }

    private bool _columnOut;
    private ViewModels.SidebarGroup? _areaShown;
    private BoxSlide _pagesSlide = null!, _cardsSlide = null!;

    private FrameworkElement? ButtonOf(ViewModels.SidebarGroup group) => RailAreas.ItemContainerGenerator.ContainerFromItem(group) as FrameworkElement;

    private void PlacePages()
    {
        if (ButtonOf(_vm.Sidebar.Area) is { } button) Beside(PagesColumn, button, foot: false);
    }

    /// <summary>
    /// The pages beside the rail, in a box beside their area or away. The box slides out a little and fades in, and back: only a
    /// transform and an opacity, let go of when done, so nothing is laid out again and the text ends sharp.
    /// </summary>
    private void PlaceColumn()
    {
        var sidebar = _vm.Sidebar;
        bool floats = sidebar.PagesFloat, shown = sidebar.PagesShown, wasOut = _columnOut, folded = sidebar.Folded;
        // A page was picked: the box goes at once, so the page opening can't hold it half faded.
        bool atOnce = sidebar.GoneAtOnce && !floats;
        sidebar.GoneAtOnce = false;
        _columnOut = floats;
        Grid.SetColumnSpan(PagesColumn, folded ? 2 : 1);
        Panel.SetZIndex(PagesColumn, folded ? 5 : 0);
        PagesColumn.IsHitTestVisible = shown;
        PagesColumn.VerticalAlignment = folded ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        PagesInner.Margin = folded ? new Thickness(6) : new Thickness(8, 8, 8, 10);
        if (!folded)
        {
            PagesColumn.Margin = default;
            PagesColumn.MaxHeight = double.PositiveInfinity;
        }
        if (floats == wasOut && floats) return;
        if (floats)
        {
            PagesColumn.Visibility = Visibility.Visible;
            PlacePages();
        }
        if (folded && (floats || wasOut) && !atOnce) _pagesSlide.Go(floats, () => PagesColumn.Visibility = _vm.Sidebar.PagesShown ? Visibility.Visible : Visibility.Collapsed);
        else
        {
            _pagesSlide.End();
            bool comes = shown && PagesColumn.Visibility != Visibility.Visible;
            PagesColumn.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            // Shown again (Ctrl + B): the page makes room at once, as before; the pages' names fade in over it in the
            // standard time rather than being there in one frame (the app's motion, Services/Motion.cs; no slide).
            if (comes && !atOnce && Motion.Enabled)
            {
                var fade = new DoubleAnimation(0, 1, Motion.Standard) { EasingFunction = Motion.Ease, FillBehavior = FillBehavior.Stop };
                fade.Completed += (_, _) => PagesInner.BeginAnimation(OpacityProperty, null);
                PagesInner.BeginAnimation(OpacityProperty, fade);
            }
        }
    }

    /// <summary>A box coming out or going: a small slide and a fade, nothing left on it after.</summary>
    private sealed class BoxSlide(FrameworkElement box)
    {
        private const double Far = 6;
        private int _run;

        public void Go(bool comes, Action done)
        {
            if (!Motion.Enabled)
            {
                End();
                done();
                return;
            }
            box.Visibility = Visibility.Visible;
            if (box.RenderTransform is not TranslateTransform slide) box.RenderTransform = slide = new TranslateTransform(comes ? -Far : 0, 0);
            // The app's motion (Services/Motion.cs): out in the standard time easing out, away in the quick time easing in.
            var time = comes ? Motion.Standard : Motion.Quick;
            var move = new DoubleAnimation(comes ? 0 : -Far, time) { EasingFunction = comes ? Motion.Ease : Motion.EaseIn };
            // From where it is, should it turn round half way.
            var fade = new DoubleAnimation(comes ? 1 : 0, comes ? Motion.Quick : time) { EasingFunction = comes ? Motion.Ease : Motion.EaseIn };
            int run = ++_run;
            move.Completed += (_, _) =>
            {
                if (run != _run) return;
                End();
                done();
            };
            if (comes && box.Opacity >= 1 && slide.X <= -Far + 0.1) fade.From = 0;
            slide.BeginAnimation(TranslateTransform.XProperty, move);
            box.BeginAnimation(OpacityProperty, fade);
        }

        public void End()
        {
            _run++;
            box.BeginAnimation(OpacityProperty, null);
            if (box.RenderTransform is TranslateTransform slide) slide.BeginAnimation(TranslateTransform.XProperty, null);
            box.ClearValue(RenderTransformProperty);
        }
    }

    private static T Frozen<T>(T freezable) where T : Freezable { freezable.Freeze(); return freezable; }

    // ── The cards at the rail's foot (an update, the agent, the history file): under the pages, or folded in a box of their own ──

    private List<Decorator> _cards = [];
    private bool _cardsStay;

    /// <summary>The cards that come first when they're all in one box: the ones that are a problem.</summary>
    private static readonly string[] ProblemsFirst = ["agent", "history", "language", "update", "standard", "rewind"];

    /// <summary>The card that's out ("all" for all of them), by its icon's key; null for none.</summary>
    internal string? CardsOut { get; private set; }

    /// <summary>Folded or not: the cards go where they're shown.</summary>
    private void MoveCards()
    {
        bool folded = _vm.Sidebar.Folded;
        CloseCards(now: true);
        (folded ? FootHome : FootAway).Child = null;
        (folded ? FootAway : FootHome).Child = FootCards;
        FootCards.Margin = new Thickness(0, folded ? 0 : 10, 0, -10); // each card has 10 px under it
        FootCards.Children.Clear();
        foreach (var card in folded ? _cards.OrderBy(c => Array.IndexOf(ProblemsFirst, (string)c.Tag)) : _cards.AsEnumerable())
        {
            card.Visibility = Visibility.Visible;
            FootCards.Children.Add(card);
        }
    }

    private void FootIcon_Click(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).CommandParameter is not string key) return;
        _hoverOpen.Stop();
        // The update tile does what its card's main button does; the card is still the pointer's, to read and to press.
        if (key == "update" && _vm.Update.PressDoesIt && _vm.Update.ActionCommand.CanExecute(null))
        {
            _vm.Update.ActionCommand.Execute(null);
            return;
        }
        if (CardsOut == key && _cardsStay)
        {
            _hoverDone = key;
            CloseCards();
            return;
        }
        _vm.Sidebar.ClosePages();
        SettingsRow.IsChecked = false;
        ShowCards(key, stay: true);
    }

    private void ShowCards(string key, bool stay)
    {
        if (FootIcons.For(key) is null) return;
        _cardsStay = stay;
        if (CardsOut == key) return;
        bool was = CardsOut is not null;
        CardsOut = key;
        bool all = key == "all";
        foreach (var card in _cards) card.Visibility = all || (string)card.Tag == key ? Visibility.Visible : Visibility.Collapsed;
        FootAway.Margin = new Thickness(all ? 10 : 0);
        FootBack.BorderThickness = new Thickness(all ? 1 : 0);
        HeatIcons();
        FootBox.IsHitTestVisible = true;
        FootBox.Visibility = Visibility.Visible;
        PlaceCards();
        if (!was) _cardsSlide.Go(comes: true, () => { });
    }

    /// <summary>The box beside its icon; one whose card has gone (put off, done) goes too.</summary>
    private void PlaceCards()
    {
        if (CardsOut is not { } key) return;
        if (FootIcons.For(key) is { } icon) Beside(FootBox, icon, foot: true);
        else CloseCards();
    }

    private void CloseCards(bool now = false)
    {
        if (CardsOut is null) return;
        CardsOut = null;
        HeatIcons();
        FootBox.IsHitTestVisible = false;
        if (!now) _cardsSlide.Go(comes: false, () => { if (CardsOut is null) FootBox.Visibility = Visibility.Collapsed; });
        else
        {
            _cardsSlide.End();
            FootBox.Visibility = Visibility.Collapsed;
        }
    }

    private void HeatIcons()
    {
        foreach (var icon in FootIcons.Children.OfType<Button>()) SidebarLook.SetHot(icon, CardsOut is { } key && icon.CommandParameter as string == key);
    }

    /// <summary>A rewind was opened from its card: that covers the window.</summary>
    private void FootBox_Click(object sender, RoutedEventArgs e)
    {
        if (CardsOut == "rewind") CloseCards(now: true);
    }

    // ── The tips (see FirstVisitTipsViewModel) ──

    private void SetUpTips()
    {
        string was = "";
        bool wasHidden = _vm.Sidebar.IconsOnly;
        _vm.Tips.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ViewModels.FirstVisitTipsViewModel.Showing)) return;
            string now = _vm.Tips.Showing;
            if (was == ViewModels.FirstVisitTipsViewModel.RailTip && now != was && Stays) _vm.Sidebar.ClosePages(); // Got it, or covered: the pages go with it
            was = now;
            PlaceRailTip();
            if (_vm.Tips.IsIntro) IntroLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Motion.Enabled ? 150 : 0)) { FillBehavior = FillBehavior.Stop });
        };
        _vm.Sidebar.PropertyChanged += (_, e) =>
        {
            // Told of on every change to the settings: only a real one is the button pressed.
            if (e.PropertyName == nameof(ViewModels.SidebarViewModel.IconsOnly) && _vm.Sidebar.IconsOnly != wasHidden)
            {
                wasHidden = _vm.Sidebar.IconsOnly;
                _vm.Tips.FoldUsed();
            }
            if (e.PropertyName != nameof(ViewModels.SidebarViewModel.PagesFloat) || _vm.Sidebar.PagesFloat) return;
            // After the page that may have taken them away has been told of, so the next tip isn't taken for one of the page before.
            Dispatcher.BeginInvoke(() => { if (_vm.Tips.IsRailTip && !_vm.Sidebar.PagesFloat) _vm.Tips.RailUsed(); else _vm.Tips.Next(); }, DispatcherPriority.Background);
        };
        // Enter or Esc: the introduction was read.
        PreviewKeyDown += (_, e) =>
        {
            if (e.Handled || !_vm.Tips.IsIntro || e.Key is not (Key.Enter or Key.Escape) || _vm.PageCovered || _vm.Ask.IsOpen || AskDrop.IsOpen) return;
            _vm.Tips.SeenCommand.Execute(null);
            e.Handled = true;
        };
        PagesPanel.SizeChanged += (_, _) => { if (_vm.Tips.IsRailTip || _vm.Tips.IsFoldTip) PlaceRailTip(); };
        PlaceRailTip();
    }

    private void IntroBackdrop_MouseDown(object sender, MouseButtonEventArgs e) => _vm.Tips.SeenCommand.Execute(null);

    /// <summary>The sidebar's tip, beside what it's about: the first area's pages, brought out for it, or the button that keeps them in view.</summary>
    private void PlaceRailTip()
    {
        bool rail = _vm.Tips.IsRailTip, fold = _vm.Tips.IsFoldTip;
        if ((rail || fold) && PagesPanel.ActualHeight > 0)
        {
            var area = _vm.Sidebar.Groups.FirstOrDefault(g => g is { HasHeading: true, InRail: true } && g.ShownPages.Count > 0);
            if (area is null || !_vm.Sidebar.Folded || (fold && _vm.Sidebar.Narrow))
            {
                RailTipBox.Visibility = Visibility.Collapsed;
                Dispatcher.BeginInvoke(_vm.Tips.NothingToPointAt);
                return;
            }
            if (rail)
            {
                if (_vm.Sidebar.Area != area || !_vm.Sidebar.PagesFloat) _vm.Sidebar.Bring(area);
                PlacePages();
                RailTipBox.Margin = new Thickness(PagesColumn.Margin.Left + PagesColumn.Width + 12, PagesColumn.Margin.Top + 2, 0, 0);
                RailTipPointer.Margin = new Thickness(-7.5, 20, 0, 0);
            }
            else
            {
                RailTipBox.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double height = RailTipBox.DesiredSize.Height - RailTipBox.Margin.Top, top = FoldButton.TranslatePoint(new Point(0, 0), PagesPanel).Y + FoldButton.ActualHeight / 2;
                double y = Math.Round(Math.Max(8, Math.Min(top - 36, PagesPanel.ActualHeight - height - 8)));
                RailTipBox.Margin = new Thickness(10, y, 0, 0);
                RailTipPointer.Margin = new Thickness(-7.5, top - y - 8, 0, 0);
            }
        }
        RailTipBox.Visibility = rail || fold ? Visibility.Visible : Visibility.Collapsed;
        if (RailTipBox.Visibility == Visibility.Visible && Motion.Enabled)
            RailTipBox.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.Quick) { EasingFunction = Motion.Ease, FillBehavior = FillBehavior.Stop });
    }

    // ── Settings' menu ──

    private bool _menuStays, _menuByPointer, _settingsDown;

    private void SetUpSettingsMenu()
    {
        SettingsMenu.CustomPopupPlacementCallback = (menu, row, _) =>
        {
            double scale = SettingsRow.ActualHeight > 0 ? row.Height / SettingsRow.ActualHeight : 1;
            return [new CustomPopupPlacement(new Point(row.Width + Gap * scale, row.Height - menu.Height), PopupPrimaryAxis.None)];
        };
        SettingsRow.Checked += (_, _) =>
        {
            _menuStays = !_menuByPointer;
            _vm.Sidebar.ClosePages();
            CloseCards();
        };
        SettingsMenu.Child.MouseEnter += (_, _) => { _hoverOpen.Stop(); _hoverClose.Stop(); };
        SettingsMenu.Child.MouseLeave += (_, _) => { if (SettingsMenu.IsOpen && !_menuStays) { _hoverClose.Stop(); _hoverClose.Start(); } };
        // The mouse's press opens Settings itself; a touch brings the menu, which has it first.
        SettingsRow.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.StylusDevice is not null) return;
            e.Handled = _settingsDown = true;
            _hoverOpen.Stop();
            _hoverDone = OnSettings;
            CloseOut();
        };
        SettingsRow.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!_settingsDown) return;
            e.Handled = true;
            _settingsDown = false;
            _vm.GoCommand.Execute("settings");
        };
        Deactivated += (_, _) => SettingsRow.IsChecked = false;
    }

    /// <summary>Another area's names while the pages are out: the drawer stays where it is, they fade in.</summary>
    private void SwapNames()
    {
        if (!Motion.Enabled || !_columnOut || !_vm.Sidebar.PagesFloat) return;
        var fade = new DoubleAnimation(0.25, 1, Motion.Quick) { EasingFunction = Motion.Ease, FillBehavior = FillBehavior.Stop };
        fade.Completed += (_, _) => NavScroll.BeginAnimation(OpacityProperty, null);
        NavScroll.BeginAnimation(OpacityProperty, fade);
    }

    // ── Dragging a page in the sidebar (approved mock-ups 2026-11-24 and 2026-11-30) ──
    // It starts once the pointer has moved 6 px with the button held, so a click still just opens the page. A line shows
    // where it will land among the area's pages; over another area's button that button's edge lights and it lands at that
    // area's end. Undo comes up below the pages.

    private sealed class DragState(RadioButton row, ViewModels.NavEntry entry, Point from)
    {
        public RadioButton Row { get; } = row;
        public ViewModels.NavEntry Entry { get; } = entry;
        public Point From { get; } = from;
        public bool Started { get; set; }
        public double Opacity { get; set; }
        public DropLine? Line { get; set; }
        public (ViewModels.SidebarGroup Group, ViewModels.NavEntry? Before)? Target { get; set; }

        /// <summary>The area whose button it's over.</summary>
        public ViewModels.SidebarGroup? Over { get; set; }
    }

    private DragState? _drag;

    /// <summary>How far past the sidebar's sides a drag still counts as over it.</summary>
    private const double Reach = 32;

    /// <summary>The panel holding the pages: positions and the line are measured in it, so they scroll with it.</summary>
    private FrameworkElement NavPanel => (FrameworkElement)NavScroll.Content;

    private void Drag_Down(object sender, MouseButtonEventArgs e)
    {
        _drag = null;
        for (var at = e.OriginalSource as DependencyObject; at is not null && at != NavScroll; at = VisualTreeHelper.GetParent(at))
            if (at is RadioButton { DataContext: ViewModels.NavEntry { CanHide: true } entry } row) // Home stays where it is
            {
                _drag = new DragState(row, entry, e.GetPosition(NavPanel));
                return;
            }
    }

    private void Drag_Move(object sender, MouseEventArgs e)
    {
        if (_drag is not { } drag) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            // Let go while moving: this move comes just before the button's own event, which drops the page. It's only
            // over without a drop if that never comes.
            if (!drag.Started) _drag = null;
            else Dispatcher.BeginInvoke(() => { if (_drag == drag) EndDrag(drop: false); }, DispatcherPriority.Background);
            return;
        }
        var at = e.GetPosition(NavPanel);
        if (!drag.Started)
        {
            if (Math.Abs(at.X - drag.From.X) < 6 && Math.Abs(at.Y - drag.From.Y) < 6) return;
            drag.Started = true;
            drag.Opacity = drag.Row.Opacity;
            drag.Row.Opacity = 0.35;
            if (!Mouse.Capture(NavScroll, CaptureMode.SubTree) || _drag != drag) { EndDrag(drop: false); return; }
            if (AdornerLayer.GetAdornerLayer(NavPanel) is { } layer) layer.Add(drag.Line = new DropLine(NavPanel));
        }
        e.Handled = true;
        var over = AreaAt(e.GetPosition(RailAreas));
        if (over != drag.Over)
        {
            if (drag.Over is { } was) was.IsDropTarget = false;
            drag.Over = over;
            if (over is not null) over.IsDropTarget = true;
        }
        if (over is not null)
        {
            drag.Target = (over, null);
            drag.Line?.Hide();
            Mouse.OverrideCursor = Cursors.Hand;
            return;
        }
        // Away over the page it lands nowhere: no line, and the cursor says so. Back over the sidebar it goes on.
        if (at.X < -Reach || at.X > NavPanel.ActualWidth + Reach)
        {
            drag.Target = null;
            drag.Line?.Hide();
            Mouse.OverrideCursor = Cursors.No;
            return;
        }
        drag.Target = FindDrop(at.Y, drag.Entry, out double lineY);
        drag.Line?.Show(lineY);
        Mouse.OverrideCursor = Cursors.SizeNS;
    }

    private void Drag_Up(object sender, MouseButtonEventArgs e)
    {
        if (_drag is not { Started: true }) { _drag = null; return; }
        e.Handled = true;
        EndDrag(drop: true);
    }

    private void EndDrag(bool drop)
    {
        if (_drag is not { } drag) return;
        _drag = null;
        if (drag.Over is { } over) over.IsDropTarget = false;
        drag.Row.Opacity = drag.Opacity;
        if (drag.Line is { } line && VisualTreeHelper.GetParent(line) is AdornerLayer layer) layer.Remove(line);
        Mouse.OverrideCursor = null;
        if (Mouse.Captured == NavScroll) Mouse.Capture(null);
        if (drop && drag.Target is { } target) _vm.Sidebar.Drop(drag.Entry, target.Group, target.Before);
    }

    /// <summary>The area whose button a point of the rail is on; none for Home's (nothing goes beside Home) and the one whose pages show.</summary>
    private ViewModels.SidebarGroup? AreaAt(Point at) => AreaUnder(at) is { } group && group != _vm.Sidebar.Area ? group : null;

    /// <summary>The area whose button the pointer is over (a page dragged from All pages); none for Home's.</summary>
    internal ViewModels.SidebarGroup? AreaUnderPointer() => AreaUnder(Mouse.GetPosition(RailAreas));

    private ViewModels.SidebarGroup? AreaUnder(Point at)
    {
        if (at.X < 0 || at.X > RailAreas.ActualWidth) return null;
        for (int i = 0; i < RailAreas.Items.Count; i++)
            if (RailAreas.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement { IsVisible: true, ActualHeight: > 1 } button
                && button.TranslatePoint(new Point(0, 0), RailAreas).Y is var top && at.Y >= top && at.Y < top + button.ActualHeight)
                return RailAreas.Items[i] is ViewModels.SidebarGroup { HasHeading: true } group ? group : null;
        return null;
    }

    /// <summary>Where a page let go at <paramref name="y"/> lands: before the first page whose middle is below the pointer, else at the area's end.</summary>
    private (ViewModels.SidebarGroup, ViewModels.NavEntry?) FindDrop(double y, ViewModels.NavEntry dragged, out double lineY)
    {
        var area = _vm.Sidebar.Area;
        var marks = new List<(double Top, double Bottom, ViewModels.NavEntry Entry)>();
        void Walk(DependencyObject from)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
            {
                var child = VisualTreeHelper.GetChild(from, i);
                if (child is RadioButton { IsVisible: true, DataContext: ViewModels.NavEntry entry } el && entry != dragged)
                {
                    var top = el.TranslatePoint(new Point(0, 0), NavPanel).Y;
                    marks.Add((top, top + el.ActualHeight, entry));
                    continue;
                }
                Walk(child);
            }
        }
        Walk(NavPanel);
        marks.Sort((a, b) => a.Top.CompareTo(b.Top));
        foreach (var m in marks)
        {
            if (y >= (m.Top + m.Bottom) / 2) continue;
            lineY = m.Top - 1;
            return (area, m.Entry);
        }
        lineY = marks.Count > 0 ? marks[^1].Bottom + 1 : 0;
        return (area, null);
    }

    /// <summary>The line that shows where a dragged page will land: the accent colour, across the sidebar, with a ring at its start.</summary>
    private sealed class DropLine(UIElement panel) : Adorner(panel)
    {
        private double _y = -100;

        public void Show(double y) { _y = y; InvalidateVisual(); }
        public void Hide() => Show(-100);

        protected override void OnRender(DrawingContext dc)
        {
            if (_y < -50) return;
            var brush = (Brush)(Application.Current.TryFindResource("AccentBrush") ?? Brushes.White);
            double width = ((FrameworkElement)AdornedElement).ActualWidth;
            dc.DrawRectangle(brush, null, new Rect(10, _y - 1, Math.Max(0, width - 14), 2));
            dc.DrawEllipse((Brush)(Application.Current.TryFindResource("SurfaceBrush") ?? Brushes.Black), new Pen(brush, 2), new Point(8, _y), 3.5, 3.5);
        }
    }

    // ── A sidebar that scrolls ──

    /// <summary>
    /// A soft fade at the end that has more (top, bottom or both); none when everything fits. Drawn as two strips over the
    /// list in the column's colour, from solid at the edge to clear: an opacity mask did the same but redrew the whole
    /// list off screen on every scroll (opening All sensors took about 37 ms longer once the list scrolled, 2026-11-25).
    /// </summary>
    private void NavScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        bool scrolls = NavScroll.ScrollableHeight >= 0.5 && NavScroll.ActualHeight >= 80;
        bool above = scrolls && NavScroll.VerticalOffset > 1, below = scrolls && NavScroll.VerticalOffset < NavScroll.ScrollableHeight - 1;
        if (above || below) PaintFades();
        NavFadeTop.Visibility = above ? Visibility.Visible : Visibility.Collapsed;
        NavFadeBottom.Visibility = below ? Visibility.Visible : Visibility.Collapsed;
    }

    private Color? _fadeColor;

    /// <summary>The strips' brushes, made again only when the column's colour changed (a theme switch, or the pages over the page).</summary>
    private void PaintFades()
    {
        Color Of(string key) => (TryFindResource(key) as SolidColorBrush)?.Color ?? Colors.Black;
        var color = Of(_vm.Sidebar.Folded ? "SurfaceBrush" : "BgBrush"); // over the page it's a card's colour, beside it the page's
        if (_fadeColor == color) return;
        _fadeColor = color;
        var clear = Color.FromArgb(0, color.R, color.G, color.B);
        static LinearGradientBrush Fade(Color from, Color to)
        {
            var brush = new LinearGradientBrush(from, to, new Point(0, 0), new Point(0, 1));
            brush.Freeze();
            return brush;
        }
        NavFadeTop.Background = Fade(color, clear);
        NavFadeBottom.Background = Fade(clear, color);
    }

    /// <summary>
    /// The open page's row is scrolled into view, before the window is drawn: at
    /// Loaded priority it ran after the new page was drawn and drew the window a second time, which made opening a page
    /// whose row is out of sight (All sensors, once All pages made the list scroll) about 35 ms slower (2026-11-25).
    /// </summary>
    private void KeepOpenPageInView() => Dispatcher.BeginInvoke(() =>
    {
        NavScroll.UpdateLayout();
        // With the fade's room on either side, so the open page is never half under it (On screen, the last one, was).
        if (Find(NavScroll) is { } item) item.BringIntoView(new Rect(0, -NavFadeTop.Height, item.ActualWidth, item.ActualHeight + 2 * NavFadeTop.Height));
    }, DispatcherPriority.Normal);

    private static FrameworkElement? Find(DependencyObject from)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is RadioButton { IsChecked: true, IsVisible: true } picked) return picked;
            if (Find(child) is { } deeper) return deeper;
        }
        return null;
    }
}
