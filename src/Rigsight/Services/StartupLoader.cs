using IOException = System.IO.IOException;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Rigsight.Core;

namespace Rigsight.Services;

/// <summary>
/// The window a click on RigSight shows at once (the approved mock-up "Blue Hour", 2026-12-10): a deep blue and indigo
/// aurora drifting behind the logo, whose heartbeat line draws itself while the amber dot sends out ripples, a soft halo
/// keeping the logo apart from the sky, and a few specks rising. It stands where the window will open, at its size, and
/// fades into the window once that has drawn its first frame. Before it, nothing showed for 1 to 6 seconds after a click
/// (measured from the log, 2026-12-09 and 10), and people clicked again thinking they'd missed.
/// It runs on a thread of its own, so it keeps moving (and Windows never calls it Not responding) while the app's own
/// thread reads the settings and builds every page behind it. Nothing of the app's is used: its own brushes and shapes,
/// no styles, no resources. No taskbar button and no Alt+Tab entry: the window is the one RigSight. Closing it (Alt+F4)
/// means not opening RigSight. With Windows' animation effects off it stands still.
/// </summary>
public static partial class StartupLoader
{
    private enum State { None, Building, Open, HandingOver, Gone }

    private static readonly object Gate = new();
    private static State _state;
    private static Window? _window;
    private static Dispatcher? _dispatcher;
    private static IntPtr _hwnd;

    /// <summary>Puts the loader up on a thread of its own; returns at once (Program.Main).</summary>
    public static void Show()
    {
        // Started minimized or hidden (a shortcut set to Run: Minimized, a script): Windows gives that to the first window
        // shown, and it belongs to the app's window, which then opens minimized as it always did. No loader then.
        if (StartedOutOfSight()) return;
        lock (Gate)
        {
            if (_state != State.None) return;
            _state = State.Building;
        }
        var thread = new Thread(Run) { IsBackground = true, Name = "Loader" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private static void Run()
    {
        try
        {
            _dispatcher = Dispatcher.CurrentDispatcher;
            var window = Build();
            lock (Gate)
            {
                // The app was ready before the loader was (a fast start): nothing to show.
                if (_state != State.Building) { _state = State.Gone; return; }
                _window = window;
                _state = State.Open;
            }
            window.Show();
            OpeningTime.Reached(OpeningTime.Step.LoaderShown);
            Dispatcher.Run();
        }
        catch (Exception ex)
        {
            // The loader is a nicety: whatever goes wrong with it, the app opens as it always did.
            Log.Error("loader", ex);
            lock (Gate) { _state = State.Gone; _window = null; }
        }
    }

    /// <summary>A second start asked for the front while opening: the loader comes forward. False when it isn't up.</summary>
    internal static bool BringToFront()
    {
        Window? window;
        lock (Gate)
        {
            if (_state != State.Open) return false;
            window = _window;
        }
        _dispatcher?.BeginInvoke(() => { window?.Activate(); });
        return window is not null;
    }

    /// <summary>
    /// Called on the app's thread before its window is shown: the window opens just under the loader without taking the
    /// focus, and once it has drawn its first frame the loader fades away over it. The window takes the focus then only if
    /// the loader had it, so it never jumps in front of an app the person went to meanwhile.
    /// </summary>
    public static void HandOver(Window main)
    {
        IntPtr loader;
        lock (Gate)
        {
            if (_state == State.Building) { _state = State.Gone; return; } // not up yet: it won't be
            if (_state != State.Open) return;
            _state = State.HandingOver;
            loader = _hwnd;
        }
        bool wasFront = GetForegroundWindow() == loader;
        main.ShowActivated = false;
        // Under the loader in the z-order before it shows, and again after (a maximized window is shown activated).
        main.SourceInitialized += (_, _) => SetWindowPos(new WindowInteropHelper(main).Handle, loader, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        void Raise(object? s, EventArgs e) => SetWindowPos(loader, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        main.Activated += Raise;
        void Rendered(object? s, EventArgs e)
        {
            main.ContentRendered -= Rendered;
            _dispatcher?.BeginInvoke(() => FadeOut(() => main.Dispatcher.BeginInvoke(() =>
            {
                main.Activated -= Raise;
                if (wasFront) main.Activate();
                Close();
                GiveBackLater(main.Dispatcher);
            })));
        }
        main.ContentRendered += Rendered;
    }

    /// <summary>Over 0.6 s, easing out, through the window's own transparency; then <paramref name="done"/>.</summary>
    private static void FadeOut(Action done)
    {
        if (_hwnd == IntPtr.Zero || !SystemParameters.ClientAreaAnimation) { done(); return; }
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, GetWindowLongPtr(_hwnd, GWL_EXSTYLE) | WS_EX_LAYERED);
        SetLayeredWindowAttributes(_hwnd, 0, 255, LWA_ALPHA);
        var started = DateTime.UtcNow;
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            double t = Math.Min(1, (DateTime.UtcNow - started).TotalMilliseconds / 600);
            double eased = 1 - Math.Pow(1 - t, 3);
            SetLayeredWindowAttributes(_hwnd, 0, (byte)Math.Round(255 * (1 - eased)), LWA_ALPHA);
            if (t < 1) return;
            timer.Stop();
            done();
        };
        timer.Start();
    }

    /// <summary>
    /// Once the loader is gone and the app has settled (3 s, then when nothing else waits), one full collection that hands
    /// back to Windows what the loader's drawing and its thread left: the app's memory on Home was 10 to 16 MB higher with
    /// the loader than without it in the end-to-end check (2026-12-10). Logged with the memory before and after.
    /// </summary>
    private static void GiveBackLater(Dispatcher app)
    {
        var wait = new DispatcherTimer(DispatcherPriority.ApplicationIdle, app) { Interval = TimeSpan.FromSeconds(3) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            long before = self.PrivateMemorySize64;
            var started = System.Diagnostics.Stopwatch.StartNew();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            self.Refresh();
            Log.Write("loader", $"Gone; memory handed back: {before / 1048576.0:0.0} MB private before, {self.PrivateMemorySize64 / 1048576.0:0.0} MB after ({started.ElapsedMilliseconds} ms)");
        };
        wait.Start();
    }

    private static void Close()
    {
        Window? window;
        lock (Gate)
        {
            window = _window;
            _window = null;
            _state = State.Gone;
        }
        _dispatcher?.BeginInvoke(() =>
        {
            window?.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        });
    }

    // ── The window ──────────────────────────────────────────────────────

    private static Window Build()
    {
        bool moving = SystemParameters.ClientAreaAnimation;
        var window = new Window
        {
            Title = "RigSight",
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = !WindowPlace.LoaderOffScreen(),
            Background = Brushes.Black,
            UseLayoutRounding = true,
            WindowStartupLocation = WindowPlace.HasPlace() ? WindowStartupLocation.Manual : WindowStartupLocation.CenterScreen,
            MinWidth = 1140,
            MinHeight = 680,
        };
        WindowPlace.FitLoader(window, 1400, 920);
        window.Content = Content(moving);
        window.SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(window).Handle;
            // No taskbar button, no Alt+Tab entry; Windows 11's rounded corners, like the window's.
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (GetWindowLongPtr(_hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW);
            int round = DWMWCP_ROUND;
            DwmSetWindowAttribute(_hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            WindowPlace.PlaceLoader(window);
        };
        // Moved by its top, as the window is.
        window.MouseLeftButtonDown += (_, e) => { if (e.GetPosition(window).Y < 40) window.DragMove(); };
        // Closed by the person (Alt+F4): RigSight doesn't open.
        window.Closing += (_, _) =>
        {
            bool byPerson;
            lock (Gate) byPerson = _state == State.Open;
            if (byPerson)
            {
                Log.Write("loader", "Closed while RigSight was opening; not opening it");
                Environment.Exit(0);
            }
        };
        return window;
    }

    // Colours of the mock-up: the logo's tile, the amber dot, the Blue Hour sky.
    private static readonly Color Amber = Color.FromRgb(0xFF, 0xC2, 0x33);

    private static UIElement Content(bool moving)
    {
        var root = new Grid { ClipToBounds = true, Background = Brushes.Black };
        root.Children.Add(Sky(moving));
        root.Children.Add(Centre(moving));
        root.Children.Add(TitleBar());
        return root;
    }

    // The sky: five soft glows on a 1440 × 1000 field that covers the window whatever its size, drifting and swelling on
    // their own slow paths. Soft radial gradients, no blur effect (which WPF draws slowly).
    private static UIElement Sky(bool moving)
    {
        var field = new Canvas { Width = 1440, Height = 1000 };
        Glow(field, moving, 120, 120, 700, 580, Color.FromArgb(166, 43, 76, 255), 11, [(0, 0, 1), (160, 70, 1.15), (60, 150, .9), (-90, 40, 1.1)]);
        Glow(field, moving, 600, 80, 640, 520, Color.FromArgb(140, 79, 70, 229), 13, [(0, 0, 1), (-180, 60, 1.2), (-60, -90, .95)]);
        Glow(field, moving, 360, 420, 700, 460, Color.FromArgb(190, 30, 58, 138), 12, [(0, 0, 1), (120, -110, 1.15), (-140, -40, 1.05)]);
        Glow(field, moving, 940, 460, 420, 360, Color.FromArgb(72, 45, 212, 191), 15, [(0, 0, .9), (-200, 90, 1.25)]);
        Glow(field, moving, -60, 420, 520, 420, Color.FromArgb(120, 99, 102, 241), 10, [(0, 0, 1), (170, -60, 1.2)]);
        return new Viewbox { Stretch = Stretch.UniformToFill, Child = field, IsHitTestVisible = false };
    }

    private static void Glow(Canvas field, bool moving, double x, double y, double w, double h, Color color, double seconds, (double X, double Y, double S)[] path)
    {
        var brush = new RadialGradientBrush(color, Color.FromArgb(0, color.R, color.G, color.B));
        brush.Freeze();
        var move = new TranslateTransform();
        var scale = new ScaleTransform();
        var glow = new Ellipse { Width = w, Height = h, Fill = brush, RenderTransformOrigin = new Point(.5, .5) };
        glow.RenderTransform = new TransformGroup { Children = { scale, move } };
        Canvas.SetLeft(glow, x);
        Canvas.SetTop(glow, y);
        field.Children.Add(glow);
        if (!moving) return;
        // Through each point and back to the first, easing in and out.
        DoubleAnimationUsingKeyFrames Track(Func<(double X, double Y, double S), double> pick)
        {
            var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(seconds), RepeatBehavior = RepeatBehavior.Forever };
            for (int i = 0; i <= path.Length; i++)
                a.KeyFrames.Add(new EasingDoubleKeyFrame(pick(path[i % path.Length]), KeyTime.FromPercent((double)i / path.Length), new SineEase { EasingMode = EasingMode.EaseInOut }));
            return a;
        }
        move.BeginAnimation(TranslateTransform.XProperty, Track(p => p.X));
        move.BeginAnimation(TranslateTransform.YProperty, Track(p => p.Y));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Track(p => p.S));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Track(p => p.S));
    }

    // The logo, a little above the middle, with its halo, its name under it and the specks rising past it.
    private static UIElement Centre(bool moving)
    {
        // A 300 × 300 square on the window's centre; the tile's centre 52 px above it (as in the mock-up).
        var c = new Canvas { Width = 300, Height = 300, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        const double cx = 150, cy = 98;

        var halo = new Ellipse
        {
            Width = 170, Height = 170, RenderTransformOrigin = new Point(.5, .5),
            Fill = Frozen(new RadialGradientBrush(Color.FromArgb(64, 120, 160, 255), Color.FromArgb(0, 120, 160, 255))),
        };
        var haloScale = new ScaleTransform();
        halo.RenderTransform = haloScale;
        Put(c, halo, cx - 85, cy - 85);
        if (moving)
        {
            var breathe = new DoubleAnimation(1, 1.08, TimeSpan.FromSeconds(2)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            haloScale.BeginAnimation(ScaleTransform.ScaleXProperty, breathe);
            haloScale.BeginAnimation(ScaleTransform.ScaleYProperty, breathe);
            halo.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.7, 1, TimeSpan.FromSeconds(2)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        }

        Put(c, Tile(moving), cx - 66, cy - 66);

        var name = new TextBlock
        {
            Text = "RigSight", Width = 300, TextAlignment = TextAlignment.Center, Foreground = Frozen(new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF4))),
            FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), FontSize = Controls.TextSize.FigureLarge, FontWeight = FontWeights.SemiBold,
        };
        var nameMove = new TranslateTransform();
        name.RenderTransform = nameMove;
        Put(c, name, 0, cy + 66 + 34);
        if (moving)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            name.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(.9)) { BeginTime = TimeSpan.FromSeconds(.2), EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
            nameMove.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromSeconds(.9)) { BeginTime = TimeSpan.FromSeconds(.2), EasingFunction = ease });
            name.Opacity = 0;
        }

        if (moving)
        {
            // Specks rising and fading, from below the logo.
            (double X, double Y, double Size, Color Tint, double Delay)[] specks =
            [
                (-130, 232, 3, Color.FromRgb(0xBF, 0xE3, 0xFF), 0), (40, 272, 2, Color.FromRgb(0xC9, 0xFF, 0xE8), 1.2), (160, 252, 3, Color.FromRgb(0xBF, 0xE3, 0xFF), 2.4),
                (-60, 292, 2, Color.FromRgb(0xFF, 0xE7, 0xA8), 3.3), (100, 312, 2, Color.FromRgb(0xC9, 0xFF, 0xE8), 4.1),
            ];
            foreach (var s in specks)
            {
                var speck = new Ellipse { Width = s.Size, Height = s.Size, Fill = Frozen(new SolidColorBrush(s.Tint)), Opacity = 0 };
                var rise = new TranslateTransform();
                speck.RenderTransform = rise;
                Put(c, speck, cx + s.X, cy + s.Y);
                var begin = TimeSpan.FromSeconds(s.Delay);
                rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -260, TimeSpan.FromSeconds(5)) { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever });
                var fade = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(5), BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever };
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)));
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(.8, KeyTime.FromPercent(.15)));
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
                speck.BeginAnimation(UIElement.OpacityProperty, fade);
            }
        }
        return c;
    }

    // The logo's tile, drawn: its gradient, the heartbeat line drawing itself, the amber dot and its ripples, a glass sheen.
    private static UIElement Tile(bool moving)
    {
        var tile = new Grid { Width = 132, Height = 132, Clip = Frozen(new RectangleGeometry(new Rect(0, 0, 132, 132), 32, 32)) };
        tile.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(32),
            Background = Frozen(new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromRgb(0x5B, 0x8C, 0xFF), 0), new(Color.FromRgb(0x36, 0xB3, 0xC9), .55), new(Color.FromRgb(0x3D, 0xDC, 0x97), 1),
            }, new Point(0, 0), new Point(1, 1))),
        });

        var art = new Canvas { Width = 132, Height = 132 };
        if (moving)
        {
            var sheen = new Rectangle
            {
                Width = 60, Height = 220,
                Fill = Frozen(new LinearGradientBrush(new GradientStopCollection
                {
                    new(Color.FromArgb(0, 255, 255, 255), 0), new(Color.FromArgb(89, 255, 255, 255), .5), new(Color.FromArgb(0, 255, 255, 255), 1),
                }, new Point(0, .5), new Point(1, .5))),
            };
            var slide = new TranslateTransform(-160, 0);
            sheen.RenderTransform = new TransformGroup { Children = { new RotateTransform(25, 30, 110), slide } };
            Put(art, sheen, 0, -40);
            var sweep = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(3.2), RepeatBehavior = RepeatBehavior.Forever };
            sweep.KeyFrames.Add(new LinearDoubleKeyFrame(-160, KeyTime.FromPercent(0)));
            sweep.KeyFrames.Add(new LinearDoubleKeyFrame(-160, KeyTime.FromPercent(.55)));
            sweep.KeyFrames.Add(new EasingDoubleKeyFrame(220, KeyTime.FromPercent(1), new SineEase { EasingMode = EasingMode.EaseInOut }));
            slide.BeginAnimation(TranslateTransform.XProperty, sweep);
        }

        // The dashes are counted in the line's thickness (8): 166 px of line is 20.75 of them.
        const double length = 20.75;
        var line = new Path
        {
            Data = Geometry.Parse("M22 70 H44 L54 44 L67 96 L78 62 L86 70 H100"),
            Stroke = Brushes.White, StrokeThickness = 8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, StrokeDashCap = PenLineCap.Round,
        };
        art.Children.Add(line);
        if (moving)
        {
            line.StrokeDashArray = [length, length];
            var draw = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(2.6), RepeatBehavior = RepeatBehavior.Forever };
            var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
            draw.KeyFrames.Add(new LinearDoubleKeyFrame(length, KeyTime.FromPercent(0)));
            draw.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(.45), ease));
            draw.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(.8)));
            draw.KeyFrames.Add(new EasingDoubleKeyFrame(-length, KeyTime.FromPercent(1), ease));
            line.BeginAnimation(Shape.StrokeDashOffsetProperty, draw);

            foreach (double delay in new[] { 0, .8 })
            {
                var ring = new Ellipse { Width = 18, Height = 18, Stroke = Frozen(new SolidColorBrush(Amber)), StrokeThickness = 2, RenderTransformOrigin = new Point(.5, .5), Opacity = 0 };
                var grow = new ScaleTransform();
                ring.RenderTransform = grow;
                Put(art, ring, 104 - 9, 70 - 9);
                var begin = TimeSpan.FromSeconds(delay);
                var ease2 = new CubicEase { EasingMode = EasingMode.EaseOut };
                var scaleUp = new DoubleAnimation(.6, 2.6, TimeSpan.FromSeconds(1.6)) { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease2 };
                grow.BeginAnimation(ScaleTransform.ScaleXProperty, scaleUp);
                grow.BeginAnimation(ScaleTransform.ScaleYProperty, scaleUp);
                ring.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.7, 0, TimeSpan.FromSeconds(1.6)) { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease2 });
            }
        }
        Put(art, new Ellipse { Width = 16, Height = 16, Fill = Frozen(new SolidColorBrush(Amber)) }, 96, 62);
        tile.Children.Add(art);
        return tile;
    }

    // The top as the window's: its logo and name, no line under it.
    private static UIElement TitleBar()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Height = 40, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Opacity = .85 };
        if (Logo() is { } logo)
            bar.Children.Add(new Image { Source = logo, Width = 16, Height = 16, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        bar.Children.Add(new TextBlock
        {
            Text = "RigSight", Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = Controls.TextSize.Detail,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), Foreground = Frozen(new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF4))),
        });
        return bar;
    }

    // The logo picture from the app's own resources, read directly: no pack URI before the app object exists.
    private static ImageSource? Logo()
    {
        try
        {
            var assembly = typeof(StartupLoader).Assembly;
            var resources = new System.Resources.ResourceManager(assembly.GetName().Name + ".g", assembly);
            if (resources.GetStream("assets/rigsight.png") is not { } stream) return null;
            using (stream)
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.DecodePixelWidth = 32;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }
        catch (Exception ex) when (ex is System.Resources.MissingManifestResourceException or IOException or NotSupportedException or InvalidOperationException)
        {
            Log.Write("loader", $"The logo couldn't be read ({ex.GetType().Name})");
            return null;
        }
    }

    private static void Put(Canvas canvas, UIElement element, double left, double top)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
        canvas.Children.Add(element);
    }

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static bool StartedOutOfSight()
    {
        var info = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
        GetStartupInfoW(ref info);
        return (info.dwFlags & STARTF_USESHOWWINDOW) != 0 && info.wShowWindow is SW_HIDE or SW_SHOWMINIMIZED or SW_MINIMIZE or SW_SHOWMINNOACTIVE or SW_FORCEMINIMIZE;
    }

    // ── Windows ─────────────────────────────────────────────────────────

    private const uint STARTF_USESHOWWINDOW = 1;
    private const ushort SW_HIDE = 0, SW_SHOWMINIMIZED = 2, SW_MINIMIZE = 6, SW_SHOWMINNOACTIVE = 7, SW_FORCEMINIMIZE = 11;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public IntPtr lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute;
        public uint dwFlags;
        public ushort wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [DllImport("kernel32.dll")] private static extern void GetStartupInfoW(ref STARTUPINFO info);

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_LAYERED = 0x80000;
    private const uint LWA_ALPHA = 2, SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10;
    private static readonly IntPtr HWND_TOP = IntPtr.Zero;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2;

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial long GetWindowLongPtr(IntPtr hWnd, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static partial long SetWindowLongPtr(IntPtr hWnd, int index, long value);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetLayeredWindowAttributes(IntPtr hWnd, uint key, byte alpha, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [LibraryImport("user32.dll")] private static partial IntPtr GetForegroundWindow();
    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(IntPtr hWnd, int attribute, ref int value, int size);
}
