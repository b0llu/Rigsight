using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Rigsight.Core.Settings;
using Rigsight.ViewModels;

namespace Rigsight.Views;

public partial class OverlayView : UserControl
{
    public OverlayView()
    {
        InitializeComponent();
        // The overlay's picture is live: drawn again each second while the tab shows.
        _ticker = new Controls.ShownTicker(this, Tick, () => (DataContext as OverlayViewModel)?.Pause());
        PositionScreen.Magnified += _ => SetPreviewScale();
        PreviewKeyDown += OnPreviewKeyDown;
        // Clicking elsewhere (or leaving the window) stops recording.
        IsKeyboardFocusWithinChanged += (_, e) =>
        {
            if (e.NewValue is false) (DataContext as OverlayViewModel)?.CancelRecording();
        };
    }

    /// <summary>Two columns from this page width: the left one keeps room for the longest row of reading chips.</summary>
    private const double WideFrom = 1180, RightWidth = 620;

    private bool _wide;

    private readonly Controls.ShownTicker _ticker;

    /// <summary>The preview is being drawn each second (for tests).</summary>
    internal bool Live => _ticker.Running;

    private void Tick()
    {
        SetPreviewScale();
        (DataContext as OverlayViewModel)?.Tick();
    }

    /// <summary>
    /// The overlay drawn at just the pixels it takes here (its size on the picture, the screen's scale and the page's zoom),
    /// so its readings are sharp.
    /// </summary>
    private void SetPreviewScale()
    {
        if (DataContext is not OverlayViewModel vm || Window.GetWindow(this) is not { } window) return;
        try
        {
            if (PresentationSource.FromVisual(this) is not { CompositionTarget: { } target }) return;
            var toWindow = TransformToAncestor(window);
            double zoom = (toWindow.Transform(new Point(100, 0)) - toWindow.Transform(new Point(0, 0))).Length / 100;
            PositionScreen.PagePixels = zoom * target.TransformToDevice.M11;
            if (PositionScreen.Each > 0) vm.PreviewScale = PositionScreen.Each * PositionScreen.PagePixels;
        }
        catch (InvalidOperationException) { /* not in the window yet */ }
    }

    /// <summary>The settings beside the picture from this card width, under it in a narrower one (and in the right column of two).</summary>
    private const double BesideFrom = 900;

    private (bool Beside, bool Wide)? _placed;

    private void PlaceOptions(bool wide, double cardWidth)
    {
        bool beside = !wide && cardWidth >= BesideFrom;
        if (_placed == (beside, wide)) return;
        _placed = (beside, wide);
        LookGap.Width = new GridLength(beside ? 28 : 0);
        LookOptionsColumn.Width = new GridLength(beside ? 430 : 0);
        Grid.SetColumnSpan(PositionArea, beside ? 1 : 3);
        Grid.SetRow(LookOptions, beside ? 0 : 1);
        Grid.SetColumn(LookOptions, beside ? 2 : 0);
        Grid.SetColumnSpan(LookOptions, beside ? 1 : 3);
        LookOptions.Margin = new Thickness(0, beside ? 0 : 16, 0, 0);
        PositionArea.MaxWidth = beside || wide ? double.PositiveInfinity : 640;
        PositionArea.HorizontalAlignment = beside || wide ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
    }

    private void Columns_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool wide = Controls.PageColumns.Arrange(Columns, LeftColumn, RightColumn, RightWidth, WideFrom);
        if (wide != _wide || e.PreviousSize.Width == 0)
        {
            _wide = wide;
            PlaceLook(wide);
            // The Look card shows the overlay beside the shortcut card (two columns) or right under it (one), so the
            // shortcut card has no preview of its own.
            ShortcutPreview.Visibility = Visibility.Collapsed;
            ShortcutGap.Width = new GridLength(0);
            ShortcutPreviewColumn.Width = new GridLength(0);
        }
        PlaceOptions(_wide, Columns.ActualWidth);
        Controls.PageColumns.Follow(PageScroll, Columns, LeftColumn, RightColumn, RightShift, _wide);
    }

    /// <summary>
    /// The Look card beside the others in two columns; in one, right under the shortcut card, not at the very end, since
    /// it's where the overlay is placed and sized (the user, 2026-11-09: "it's one of the most important ones").
    /// </summary>
    private void PlaceLook(bool wide)
    {
        var target = wide ? RightColumn : LeftColumn;
        if (LookCard.Parent is Panel parent && parent != target)
        {
            parent.Children.Remove(LookCard);
            if (wide) RightColumn.Children.Add(LookCard);
            else LeftColumn.Children.Insert(Math.Min(1, LeftColumn.Children.Count), LookCard);
        }
        LookCard.Margin = new Thickness(0, wide ? 0 : Controls.PageColumns.Gap, 0, 0);
        // Nothing left in the right column under one column: no empty space at the end.
        RightColumn.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PageScroll_ScrollChanged(object sender, ScrollChangedEventArgs e) =>
        Controls.PageColumns.Follow(PageScroll, Columns, LeftColumn, RightColumn, RightShift, _wide);

    /// <summary>Keys are read by the page itself, so it takes focus while recording.</summary>
    private void OnRecordClick(object sender, RoutedEventArgs e) => Focus();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not OverlayViewModel { IsRecording: true } vm) return;
        e.Handled = true;

        // With Alt held, WPF reports the key as "System".
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            vm.CancelRecording();
            return;
        }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.None)
            return;

        var mods = HotkeyModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Ctrl;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= HotkeyModifiers.Win;
        vm.Record(KeyInterop.VirtualKeyFromKey(key), mods);
    }
}
