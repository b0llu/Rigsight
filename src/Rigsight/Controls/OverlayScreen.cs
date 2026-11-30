using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rigsight.Core;
using Rigsight.Core.Settings;

namespace Rigsight.Controls;

/// <summary>Where the overlay is: its anchor and how far it's moved from it (see <see cref="OverlayPlacement"/>).</summary>
public readonly record struct OverlaySpot(int Anchor, double X, double Y);

/// <summary>
/// The overlay's spot, on a picture of the main screen: the overlay's preview at its real size relative to the screen,
/// dragged anywhere (over the edges too, cut off where the screen ends, as on the real one; placed freely, right off it). It pulls onto the nine
/// anchors (corners, edge middles, centre) when it gets close, per axis, so edges line up, unless <see cref="Snap"/> is
/// off (then it goes exactly where it's dropped). A click on an anchor's dot moves it there. Arrow keys nudge it (Shift:
/// further): by half a percent of the screen while snapping, by a pixel when placed freely. Saved once, when it's let go.
/// </summary>
public sealed class OverlayScreen : FrameworkElement
{
    public static readonly DependencyProperty PreviewProperty = DependencyProperty.Register(
        nameof(Preview), typeof(ImageSource), typeof(OverlayScreen), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The overlay's size at size M (device-independent pixels); empty: half its preview's pixels, or a guess with none.</summary>
    public static readonly DependencyProperty PreviewSizeProperty = DependencyProperty.Register(
        nameof(PreviewSize), typeof(Size), typeof(OverlayScreen), new FrameworkPropertyMetadata(Size.Empty, FrameworkPropertyMetadataOptions.AffectsRender));
    public Size PreviewSize { get => (Size)GetValue(PreviewSizeProperty); set => SetValue(PreviewSizeProperty, value); }

    /// <summary>The screen has a game on it (else the desktop).</summary>
    public static readonly DependencyProperty InGameProperty = DependencyProperty.Register(
        nameof(InGame), typeof(bool), typeof(OverlayScreen), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool InGame { get => (bool)GetValue(InGameProperty); set => SetValue(InGameProperty, value); }

    /// <summary>In the overlay's place while it would show nothing.</summary>
    public static readonly DependencyProperty EmptyWordProperty = DependencyProperty.Register(
        nameof(EmptyWord), typeof(string), typeof(OverlayScreen), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public string EmptyWord { get => (string)GetValue(EmptyWordProperty); set => SetValue(EmptyWordProperty, value); }

    /// <summary>In the middle of the picture in place of the overlay (the agent isn't running).</summary>
    public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(
        nameof(Message), typeof(string), typeof(OverlayScreen), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public string Message { get => (string)GetValue(MessageProperty); set => SetValue(MessageProperty, value); }

    /// <summary>
    /// Told how many pixels (of this picture, before the screen's scale) each of the overlay's own at size M takes here, as it
    /// changes, so the overlay is drawn at just that.
    /// </summary>
    public event Action<double>? Magnified;

    /// <summary>The overlay's size setting.</summary>
    public static readonly DependencyProperty OverlayScaleProperty = DependencyProperty.Register(
        nameof(OverlayScale), typeof(double), typeof(OverlayScreen), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SpotProperty = DependencyProperty.Register(
        nameof(Spot), typeof(OverlaySpot), typeof(OverlayScreen),
        new FrameworkPropertyMetadata(default(OverlaySpot), FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>Pull onto the edges and centre when close (off: free, to the pixel).</summary>
    public static readonly DependencyProperty SnapProperty = DependencyProperty.Register(
        nameof(Snap), typeof(bool), typeof(OverlayScreen), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender,
            (d, _) => ((OverlayScreen)d).UpdateToolTip()));

    public bool Snap { get => (bool)GetValue(SnapProperty); set => SetValue(SnapProperty, value); }

    public ImageSource? Preview { get => (ImageSource?)GetValue(PreviewProperty); set => SetValue(PreviewProperty, value); }
    public double OverlayScale { get => (double)GetValue(OverlayScaleProperty); set => SetValue(OverlayScaleProperty, value); }
    public OverlaySpot Spot { get => (OverlaySpot)GetValue(SpotProperty); set => SetValue(SpotProperty, value); }

    /// <summary>The overlay's gap from the screen edges at an anchor, as on the real screen (device-independent pixels).</summary>
    public const double Gap = 16;

    /// <summary>How close (on this picture, in its pixels) the overlay has to get to an anchor's line to snap to it.</summary>
    private const double Magnet = 7;

    private static readonly Brush ScreenBrush = Frozen(new LinearGradientBrush(
        [new GradientStop(Color.FromRgb(0x3A, 0x2F, 0x4F), 0), new GradientStop(Color.FromRgb(0x1E, 0x3B, 0x45), 0.55), new GradientStop(Color.FromRgb(0x40, 0x37, 0x2A), 1)],
        new Point(0, 0), new Point(1, 1)));
    private static readonly Brush GameBrush = Frozen(new LinearGradientBrush(
        [new GradientStop(Color.FromRgb(0x1B, 0x26, 0x35), 0), new GradientStop(Color.FromRgb(0x2C, 0x3C, 0x4C), 0.4), new GradientStop(Color.FromRgb(0x3A, 0x3A, 0x38), 0.52),
         new GradientStop(Color.FromRgb(0x27, 0x24, 0x1F), 0.53), new GradientStop(Color.FromRgb(0x1A, 0x17, 0x14), 1)],
        new Point(0, 0), new Point(0, 1)));
    private static readonly Brush PanelBrush = Frozen(new SolidColorBrush(Color.FromArgb(150, 8, 10, 14)));
    private static readonly Brush DotBrush = Frozen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)));
    private static readonly Brush DotOnBrush = Frozen(new SolidColorBrush(Colors.White));
    private static readonly Pen GuidePen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)), 1) { DashStyle = new DashStyle([4, 4], 0) });
    private static readonly Pen OutlinePen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), 1.2) { DashStyle = new DashStyle([3, 3], 0) });

    private Point? _dragFrom;
    private Point _dragStart;   // the overlay's top-left when the drag started (screen pixels)
    private Point? _dragAt;     // where it is while dragging (screen pixels), before it's saved
    private bool _snappedX, _snappedY;

    public OverlayScreen()
    {
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Arrow;
        UpdateToolTip();
    }

    private void UpdateToolTip() => ToolTip = Snap
        ? Lang.T("Drag the overlay anywhere, even partly off the screen. It snaps to the corners, edges and center; arrow keys nudge it.")
        : Lang.T("Drag the overlay anywhere, off the screen too. Arrow keys move it a pixel at a time (10 with Shift).");

    /// <summary>
    /// The screen shown (device-independent pixels): the one picked on the Overlay page when there are two or more
    /// (OverlayViewModel.Screens), else the main screen.
    /// </summary>
    public static readonly DependencyProperty ScreenSizeProperty = DependencyProperty.Register(
        nameof(ScreenSize), typeof(Size), typeof(OverlayScreen), new FrameworkPropertyMetadata(Size.Empty, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public Size ScreenSize { get => (Size)GetValue(ScreenSizeProperty); set => SetValue(ScreenSizeProperty, value); }

    private double ScreenWidth => ScreenSize is { IsEmpty: false, Width: > 0 } s ? s.Width : SystemParameters.PrimaryScreenWidth;
    private double ScreenHeight => ScreenSize is { IsEmpty: false, Height: > 0 } s ? s.Height : SystemParameters.PrimaryScreenHeight;
    private double Factor => ActualWidth / ScreenWidth;

    /// <summary>The overlay's size on the real screen (device-independent pixels).</summary>
    private Size OverlaySize => PreviewSize is { IsEmpty: false, Width: > 0 } s ? new Size(s.Width * OverlayScale, s.Height * OverlayScale)
        : Preview is BitmapSource b
        ? new Size(b.PixelWidth / 2.0 * OverlayScale, b.PixelHeight / 2.0 * OverlayScale)
        : new Size(220 * OverlayScale, 110 * OverlayScale);

    private Point TopLeft(OverlaySpot spot)
    {
        var size = OverlaySize;
        var (x, y) = OverlayPlacement.Place(spot.Anchor, spot.X, spot.Y, ScreenWidth, ScreenHeight, size.Width, size.Height, Gap, keepOnScreen: Snap);
        return new Point(x, y);
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? 420 : available.Width;
        return new Size(width, width * ScreenHeight / ScreenWidth);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var bounds = new Rect(RenderSize);
        var screenShape = new RectangleGeometry(bounds, 12, 12);
        dc.PushClip(screenShape);
        dc.DrawRectangle(InGame ? GameBrush : ScreenBrush, null, bounds);

        if (Message.Length > 0)
        {
            var text = Words(Message, 13, bounds.Width - 32);
            dc.DrawText(text, new Point((bounds.Width - text.Width) / 2, (bounds.Height - text.Height) / 2));
            dc.Pop();
            return;
        }

        var box = Box();

        // The nine anchors: where the overlay's matching corner or middle sits with no offset.
        for (int anchor = 0; anchor < 9; anchor++)
        {
            var dot = AnchorDot(anchor);
            bool on = _dragAt is null && Spot.Anchor == anchor && Spot.X == 0 && Spot.Y == 0;
            dc.DrawEllipse(on ? DotOnBrush : DotBrush, null, dot, on ? 3.5 : 2.5, on ? 3.5 : 2.5);
        }
        // While dragging, a line where it has snapped to an edge or the middle.
        if (_dragAt is not null)
        {
            if (_snappedX) dc.DrawLine(GuidePen, new Point(SnapLine(box.Left, box.Right, bounds.Width), 0), new Point(SnapLine(box.Left, box.Right, bounds.Width), bounds.Height));
            if (_snappedY) dc.DrawLine(GuidePen, new Point(0, SnapLine(box.Top, box.Bottom, bounds.Height)), new Point(bounds.Width, SnapLine(box.Top, box.Bottom, bounds.Height)));
        }

        if (Preview is { } preview) dc.DrawImage(preview, OnPixels(preview, box));
        else
        {
            dc.DrawRoundedRectangle(PanelBrush, null, box, 6, 6);
            if (EmptyWord.Length > 0 && box.Width > 30)
            {
                var text = Words(EmptyWord, 12.5, box.Width - 8);
                dc.DrawText(text, new Point(box.X + (box.Width - text.Width) / 2, box.Y + (box.Height - text.Height) / 2));
            }
        }
        TellMagnified(box);
        if (IsMouseOver || _dragAt is not null || IsKeyboardFocused) dc.DrawRectangle(null, OutlinePen, box);
        dc.Pop();
    }

    private FormattedText Words(string words, double size, double width) =>
        new(words, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, WordBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        { MaxTextWidth = Math.Max(1, width), MaxLineCount = 2, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Left };

    private static readonly Brush WordBrush = Frozen(new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)));

    /// <summary>Where the picture goes: on whole pixels, at its own size, when it was drawn for this size (else stretched to the box).</summary>
    private Rect OnPixels(ImageSource preview, Rect box)
    {
        if (preview is not BitmapSource b || PreviewSize.IsEmpty || _pagePixels <= 0) return box;
        double w = b.PixelWidth / _pagePixels, h = b.PixelHeight / _pagePixels;
        if (Math.Abs(w - box.Width) > 4 || Math.Abs(h - box.Height) > 4) return box;
        double x = Math.Round(box.X * _pagePixels) / _pagePixels, y = Math.Round(box.Y * _pagePixels) / _pagePixels;
        return new Rect(x, y, w, h);
    }

    private double _pagePixels;
    private double _told;

    /// <summary>The page's real pixels to each of this picture's units (the screen's scale times the page's zoom), as the page last said.</summary>
    public double PagePixels
    {
        get => _pagePixels;
        set { if (Math.Abs(value - _pagePixels) > 0.001) { _pagePixels = value; InvalidateVisual(); } }
    }

    private void TellMagnified(Rect box)
    {
        if (PreviewSize.IsEmpty || PreviewSize.Width <= 0) return;
        double each = box.Width / PreviewSize.Width;
        if (Math.Abs(each - _told) < 0.002) return;
        _told = each;
        Dispatcher.BeginInvoke(() => Magnified?.Invoke(each));
    }

    /// <summary>How many of this picture's units each of the overlay's own at size M takes, as last told.</summary>
    public double Each => _told;

    /// <summary>Which of the box's edges or middle a snap guide goes through: the one nearest a third of the picture.</summary>
    private static double SnapLine(double start, double end, double length)
    {
        double middle = (start + end) / 2;
        return middle < length / 3 ? start : middle > length * 2 / 3 ? end : middle;
    }

    /// <summary>An anchor's dot on the picture: the overlay's matching corner or middle when it's there with no offset.</summary>
    private Point AnchorDot(int anchor)
    {
        double f = Factor;
        var size = OverlaySize;
        var at = TopLeft(new OverlaySpot(anchor, 0, 0));
        double x = at.X + size.Width * OverlayPlacement.Column(anchor) / 2, y = at.Y + size.Height * OverlayPlacement.Row(anchor) / 2;
        return new Point(x * f, y * f);
    }

    /// <summary>Drawn at least this tall (its pixels), so a small overlay (one line) can be seen and grabbed.</summary>
    private const double MinBoxHeight = 22;

    /// <summary>Its numbers are drawn at least this tall (its pixels) where there's room, so the readings can be read (1.24, approved mock-up).</summary>
    private const double ReadableText = 12.5, OverlayText = 15;

    /// <summary>The biggest size offered (3XL), which the picture keeps room for.</summary>
    private const double MostScale = 2.5;

    /// <summary>
    /// How much larger than to scale the overlay is drawn on the picture, so its readings can be read. Worked out at size M,
    /// so S to 3XL keep their sizes against each other (worked out at its own size, every size of one line came out the same
    /// 22 px: the user, 2026-11-09, "I don't see the size changing"); a long one grows less at the bigger sizes, so it
    /// still ends inside the picture, each size larger than the one before.
    /// </summary>
    internal static double Grow(double widthAtM, double heightAtM, double scale, double factor, double width, double height)
    {
        double w = Math.Max(widthAtM * factor, 0.1), h = Math.Max(heightAtM * factor, 0.1);
        double wanted = Math.Max(MinBoxHeight / h, ReadableText / (OverlayText * Math.Max(factor, 0.01)));
        double atM = Math.Clamp(Math.Min(wanted, Math.Min(0.6 * width / w, 0.6 * height / h)), 1, 8);
        double room = Math.Min(0.96 * width / (w * atM), 0.96 * height / (h * atM));
        double steps = room >= MostScale ? 1 : Math.Max(0, Math.Log(Math.Max(room, 1)) / Math.Log(MostScale));
        return Math.Max(1, atM * (scale > 1 ? Math.Pow(scale, steps - 1) : 1));
    }

    /// <summary>
    /// The overlay on the picture, drawn larger than to scale (see <see cref="Grow"/>) from the point that keeps it as far
    /// along the screen as the real one is: at an edge it's at that edge, in the middle in the middle, and it moves
    /// smoothly between (grown from one of its nine anchors, it jumped as a drag passed from one to the next).
    /// </summary>
    internal Rect Box()
    {
        double f = Factor;
        var at = _dragAt ?? TopLeft(Spot);
        var size = OverlaySize;
        var real = new Rect(at.X * f, at.Y * f, size.Width * f, size.Height * f);
        double scale = Math.Max(OverlayScale, 0.1);
        double grow = Grow(size.Width / scale, size.Height / scale, scale, f, ActualWidth, ActualHeight);
        if (grow <= 1) return real;
        double w = real.Width * grow, h = real.Height * grow;
        return new Rect(real.X - (w - real.Width) * Along(at.X, ScreenWidth, size.Width), real.Y - (h - real.Height) * Along(at.Y, ScreenHeight, size.Height), w, h);
    }

    /// <summary>How far along the screen something is, 0 at its start to 1 at its end.</summary>
    private static double Along(double at, double screen, double size) => screen - size <= 1 ? 0 : Math.Clamp(at / (screen - size), 0, 1);

    /// <summary>A move on the picture in real screen pixels: the overlay drawn larger has less of the picture to cross, and stays under the pointer.</summary>
    private Vector RealMove(Vector moved)
    {
        var (box, size) = (Box(), OverlaySize);
        static double Each(double picture, double shown, double screen, double real) =>
            picture - shown > 1 && screen - real > 1 ? (screen - real) / (picture - shown) : screen / Math.Max(picture, 1);
        return new Vector(moved.X * Each(ActualWidth, box.Width, ScreenWidth, size.Width), moved.Y * Each(ActualHeight, box.Height, ScreenHeight, size.Height));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (Message.Length > 0) return;
        Focus();
        var p = e.GetPosition(this);
        if (Box().Contains(p))
        {
            _dragFrom = p;
            _dragStart = TopLeft(Spot);
            _dragAt = _dragStart;
            CaptureMouse();
            e.Handled = true;
            return;
        }
        // A click on an anchor's dot moves it there.
        for (int anchor = 0; anchor < 9; anchor++)
            if ((AnchorDot(anchor) - p).Length < 9)
            {
                Spot = new OverlaySpot(anchor, 0, 0);
                e.Handled = true;
                return;
            }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        Cursor = _dragFrom is not null || Message.Length == 0 && Box().Contains(p) ? Cursors.SizeAll : Cursors.Arrow;
        if (_dragFrom is not { } from) { InvalidateVisual(); return; }
        _dragAt = Dragged(_dragStart, RealMove(p - from));
        InvalidateVisual();
    }

    /// <summary>
    /// Where the overlay goes when dragged by <paramref name="moved"/> (real screen pixels) from <paramref name="start"/>:
    /// while <see cref="Snap"/> is on, pulled onto an edge or the centre when close and kept partly on the screen;
    /// placed freely, exactly there, off the screen too.
    /// </summary>
    internal Point Dragged(Point start, Vector moved)
    {
        double f = Factor;
        var size = OverlaySize;
        double x = start.X + moved.X, y = start.Y + moved.Y;
        _snappedX = _snappedY = false;
        if (Snap)
        {
            (x, _snappedX) = SnapTo(x, ScreenWidth, size.Width, f);
            (y, _snappedY) = SnapTo(y, ScreenHeight, size.Height, f);
            (x, y) = OverlayPlacement.KeepOnScreen(x, y, ScreenWidth, ScreenHeight, size.Width, size.Height);
        }
        return new Point(x, y);
    }

    /// <summary>Pulls a start onto the nearest anchor line (the gap in from an edge, or centred) when it's close.</summary>
    private static (double Value, bool Snapped) SnapTo(double start, double screen, double size, double f)
    {
        foreach (double line in new[] { Gap, (screen - size) / 2, screen - Gap - size })
            if (Math.Abs(start - line) * f < Magnet) return (line, true);
        return (start, false);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_dragFrom is null) return;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (_dragAt is { } at && at != _dragStart) Commit(at);
        _dragFrom = null;
        _dragAt = null;
        _snappedX = _snappedY = false;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        bool far = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        Nudge(e.Key, far);
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down) e.Handled = true;
    }

    /// <summary>
    /// An arrow key: half a percent of the screen (Shift: 5%) while snapping; placed freely, one pixel (Shift: 10), so it
    /// can be put exactly where wanted.
    /// </summary>
    public void Nudge(Key key, bool far)
    {
        double stepX = Snap ? (far ? 0.05 : 0.005) * ScreenWidth : far ? 10 : 1;
        double stepY = Snap ? (far ? 0.05 : 0.005) * ScreenHeight : far ? 10 : 1;
        var (dx, dy) = key switch
        {
            Key.Left => (-stepX, 0.0),
            Key.Right => (stepX, 0.0),
            Key.Up => (0.0, -stepY),
            Key.Down => (0.0, stepY),
            _ => (0.0, 0.0),
        };
        if (dx == 0 && dy == 0) return;
        var at = TopLeft(Spot);
        var size = OverlaySize;
        double x = at.X + dx, y = at.Y + dy;
        if (Snap) (x, y) = OverlayPlacement.KeepOnScreen(x, y, ScreenWidth, ScreenHeight, size.Width, size.Height);
        Commit(new Point(x, y));
    }

    /// <summary>The overlay's top-left on the real screen (device-independent pixels), where it is now.</summary>
    public Point Position => TopLeft(Spot);

    private void Commit(Point at)
    {
        var size = OverlaySize;
        var (anchor, x, y) = OverlayPlacement.FromPosition(at.X, at.Y, ScreenWidth, ScreenHeight, size.Width, size.Height, Gap);
        Spot = new OverlaySpot(anchor, x, y);
    }

    // Found by screen readers and UI Automation (a bare FrameworkElement has no peer).
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
