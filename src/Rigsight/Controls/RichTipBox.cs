using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Rigsight.Controls;

/// <summary>The rich hover's box as an element of its own (1.24): what <see cref="RichPopup"/> shows over a chart too small to draw it inside.</summary>
public sealed class RichTipBox : FrameworkElement
{
    public static readonly DependencyProperty TipProperty = DependencyProperty.Register(
        nameof(Tip), typeof(RichTip), typeof(RichTipBox), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public RichTip? Tip { get => (RichTip?)GetValue(TipProperty); set => SetValue(TipProperty, value); }

    protected override Size MeasureOverride(Size available) => Tip is { } tip ? new Size(RichHover.Width + 1, Math.Ceiling(RichHover.Height(this, tip)) + 1) : new Size();

    protected override void OnRender(DrawingContext dc)
    {
        if (Tip is { } tip) RichHover.Draw(dc, this, tip, new Rect(-12, 0, 0, 0), new Rect(0, 0, ActualWidth + RichHover.Width, ActualHeight));
    }
}

/// <summary>
/// A rich hover beside a column of a small chart (a part's weeks, the week's hours), in a box of its own over the page: the
/// chart has no room to draw it. Never takes the pointer, and goes with the chart.
/// </summary>
internal sealed class RichPopup
{
    private readonly FrameworkElement _of;
    private readonly RichTipBox _box = new() { IsHitTestVisible = false };
    private readonly Popup _popup;
    private System.Windows.Threading.DispatcherTimer? _wait;
    private Rect _at;

    public RichPopup(FrameworkElement of)
    {
        _of = of;
        _popup = new Popup { Child = _box, PlacementTarget = of, Placement = PlacementMode.Relative, AllowsTransparency = true, IsHitTestVisible = false, StaysOpen = true, Focusable = false };
        of.Unloaded += (_, _) => Hide();
        of.IsVisibleChanged += (_, _) => { if (!of.IsVisible) Hide(); };
    }

    /// <summary>Shows <paramref name="tip"/> beside <paramref name="column"/> (in the chart's own coordinates), on its other side near the window's right edge.</summary>
    public void Show(RichTip tip, Rect column)
    {
        if (!_of.IsLoaded || !_of.IsVisible) return;
        _box.Tip = tip;
        _at = column;
        // While a page is scrolled nothing opens over it: a box of its own opened for every chart that passed under the
        // pointer, and the page stuttered (the user, 2026-11-30). Once it has stopped, the one still pointed at does.
        if (Scrolling.IsGoing)
        {
            _popup.IsOpen = false;
            if (_wait is null)
            {
                _wait = new() { Interval = TimeSpan.FromMilliseconds(Scrolling.SettleMs) };
                _wait.Tick += (_, _) =>
                {
                    if (Scrolling.IsGoing) return;
                    _wait.Stop();
                    if (_box.Tip is { } waiting && _of.IsMouseOver) Show(waiting, _at);
                };
            }
            _wait.Start();
            return;
        }
        double x = column.Right + 12;
        if (Window.GetWindow(_of) is { } window && _of.TransformToAncestor(window).Transform(new Point(x, 0)).X + RichHover.Width > window.ActualWidth - 12)
            x = column.Left - 12 - RichHover.Width;
        _popup.HorizontalOffset = x;
        _popup.VerticalOffset = column.Top;
        _popup.IsOpen = true;
    }

    public void Hide()
    {
        _wait?.Stop();
        _popup.IsOpen = false;
    }
}
