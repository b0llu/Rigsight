using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;

namespace Rigsight;

/// <summary>
/// The window's own title bar. Windows' title bar was used before, coloured to match, but Windows makes it shorter when
/// the window is maximized and squeezes its buttons; other apps draw their own and keep one height. Dragging, a double
/// click and the window menu are WindowChrome's caption; maximize answers Windows as a maximize button, so hovering it
/// shows Windows 11's snap layouts.
/// </summary>
public partial class MainWindow
{
    private const int WM_NCHITTEST = 0x0084, WM_NCMOUSEMOVE = 0x00A0, WM_NCLBUTTONDOWN = 0x00A1, WM_NCLBUTTONUP = 0x00A2, WM_NCMOUSELEAVE = 0x02A2,
        WM_ENTERSIZEMOVE = 0x0231, WM_EXITSIZEMOVE = 0x0232;
    private const int HTMAXBUTTON = 9;
    /// <summary>The bar's height at 100% (40 since the ask box, 2026-10-27); zoomed with the pages.</summary>
    private const double CaptionHeight = 40;
    private bool _maxPressed;

    private void SetUpTitleBar()
    {
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(TitleBarHook);
        StateChanged += (_, _) => { FitFrame(); ApplyZoom(); };
        Activated += (_, _) => TitleText.Opacity = 1;
        Deactivated += (_, _) => TitleText.Opacity = 0.55;
        TitleBar.SizeChanged += (_, _) => FitBar();
        AskBox.IsVisibleChanged += (_, _) => FitBar();
        FitFrame();
    }

    /// <summary>
    /// The ask box gives way in a bar zoomed in narrower than the smallest window, so its chat button stays clear of the
    /// bell and What's new. What's new has its words while there is room for them between the box and the window's buttons;
    /// otherwise its dot and icon alone.
    /// </summary>
    private void FitBar()
    {
        if (TitleBar.ActualWidth <= 0) return;
        double box = Math.Clamp(TitleBar.ActualWidth - 584, 300, 480);
        if (AskBox.Width != box)
        {
            AskBox.Width = box;
            AskChats.Margin = new Thickness(box + 46, 0, 0, 0); // centred like the box: 8 px after it, 30 wide
        }
        // The chat button ends 38 px after the box; the window's buttons take 138 at the right; 16 to spare.
        double room = AskBox.IsVisible ? TitleBar.ActualWidth / 2 - (box / 2 + 38) - 138 - 16 : double.MaxValue;
        string? tag = room < 112 ? "compact" : null;
        if (!Equals(WhatsNewButton.Tag, tag)) WhatsNewButton.Tag = tag;
    }

    /// <summary>
    /// Maximized, the window reaches a frame's width past each screen edge: the padding keeps the title bar and pages
    /// on screen, and the drag area grows by the same so it still ends under the bar.
    /// </summary>
    private void FitFrame()
    {
        bool max = WindowState == WindowState.Maximized;
        var edge = max ? FrameEdge() : new Thickness(0);
        Frame.Padding = edge;
        if (WindowChrome.GetWindowChrome(this) is { } chrome) chrome.CaptionHeight = CaptionHeight * _barZoom + edge.Top;
        MaxButton.Content = max ? "" : "";
        System.Windows.Automation.AutomationProperties.SetName(MaxButton, max ? "Restore" : "Maximize");
    }

    /// <summary>The frame's width as Windows sizes it (resize border plus padding), in the window's own units.</summary>
    private Thickness FrameEdge()
    {
        var r = SystemParameters.WindowResizeBorderThickness;
        var n = SystemParameters.WindowNonClientFrameThickness;
        // Resize border alone is short by the padded border; the non-client frame's sides are the whole of it.
        double side = Math.Max(r.Left, n.Left);
        return new Thickness(side, Math.Max(r.Top, n.Left), side, Math.Max(r.Bottom, n.Bottom));
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private IntPtr TitleBarHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_ENTERSIZEMOVE:
                HoldPageSize();
                break;
            case WM_EXITSIZEMOVE:
                ReleasePageSize();
                break;
            case WM_NCHITTEST when OverMaxButton(lParam):
                handled = true;
                return HTMAXBUTTON;
            case WM_NCMOUSEMOVE:
                MaxButton.Tag = wParam == HTMAXBUTTON ? (_maxPressed ? "pressed" : "hover") : null;
                break;
            case WM_NCMOUSELEAVE:
                MaxButton.Tag = null;
                _maxPressed = false;
                break;
            case WM_NCLBUTTONDOWN when wParam == HTMAXBUTTON:
                _maxPressed = true;
                MaxButton.Tag = "pressed";
                handled = true; // left to Windows, it would draw an old-style button of its own over ours
                break;
            case WM_NCLBUTTONUP when wParam == HTMAXBUTTON:
                if (_maxPressed) Maximize_Click(MaxButton, new RoutedEventArgs());
                _maxPressed = false;
                MaxButton.Tag = "hover";
                handled = true;
                break;
        }
        return IntPtr.Zero;
    }

    private bool _pageHeld;

    /// <summary>
    /// While the window's edge is dragged, the page keeps its size and is laid out once when the drag ends: laid out again
    /// at every step, a page took 10-35 ms a step (Home up to 170 ms, Timeline more with a long history) and the drag
    /// lagged on every page (the user, 2026-12-09). The title bar and sidebar still follow the drag; the page is clipped,
    /// or has room beside it, until the mouse is let go. Moving the window holds nothing that changes.
    /// </summary>
    internal void HoldPageSize()
    {
        if (_pageHeld || PageDeck.ActualWidth <= 0 || PageDeck.ActualHeight <= 0) return;
        _pageHeld = true;
        PageDeck.Width = PageDeck.ActualWidth;
        PageDeck.Height = PageDeck.ActualHeight;
        PageDeck.HorizontalAlignment = HorizontalAlignment.Left;
        PageDeck.VerticalAlignment = VerticalAlignment.Top;
    }

    /// <summary>The drag ended: the page takes the window's new size, laid out once.</summary>
    internal void ReleasePageSize()
    {
        if (!_pageHeld) return;
        _pageHeld = false;
        PageDeck.ClearValue(WidthProperty);
        PageDeck.ClearValue(HeightProperty);
        PageDeck.ClearValue(HorizontalAlignmentProperty);
        PageDeck.ClearValue(VerticalAlignmentProperty);
    }

    private bool OverMaxButton(IntPtr lParam)
    {
        if (!MaxButton.IsVisible) return false;
        int x = unchecked((short)(long)lParam), y = unchecked((short)((long)lParam >> 16));
        try
        {
            var p = MaxButton.PointFromScreen(new Point(x, y));
            return p.X >= 0 && p.Y >= 0 && p.X < MaxButton.ActualWidth && p.Y < MaxButton.ActualHeight;
        }
        catch (InvalidOperationException) { return false; } // not connected to a window yet
    }
}
