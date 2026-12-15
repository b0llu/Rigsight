using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Rigsight.Core;

namespace Rigsight.Controls;

/// <summary>
/// The page loader's ring, drawn and turned on a thread of its own, so it keeps turning while the window builds the
/// page under it. <see cref="Spinner"/> turns by an animation the window's own thread steps, and that thread also lays
/// out the page that's coming: while it did (up to about 100 ms on a page switch, more on a first visit) the ring stood
/// still, then moved on (the user, 2026-12-15: "the loader is stuck ... and then the loader continues to move"). The
/// start-up loader turns freely for the same reason (Services/StartupLoader, its own thread).
/// </summary>
/// <remarks>
/// The ring lives in a <see cref="HostVisual"/> here, shown by a <see cref="VisualTarget"/> made on the ring's thread,
/// which draws it again on each of that thread's frames. Only the drawing crosses: the size, the colour (frozen) and
/// whether it shows. Opacity and visibility set on this element still apply to the ring (a fade from the window's
/// thread steps with that thread, as every fade does). Looks like <see cref="Spinner"/>: the same drawing
/// (<see cref="Spinner.Paint"/>) and turning (<see cref="Spinner.Cycle"/>); with Windows' animations turned off it
/// stands still, as that does.
/// </remarks>
public sealed class OwnThreadSpinner : FrameworkElement
{
    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(OwnThreadSpinner), new FrameworkPropertyMetadata(3.0, (d, _) => ((OwnThreadSpinner)d).Update()));

    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }

    private readonly HostVisual _host = new();
    // Only ever touched on the ring's thread.
    private Ring? _ring;

    public OwnThreadSpinner()
    {
        AddVisualChild(_host);
        IsHitTestVisible = false;
        Focusable = false;
        var host = _host;
        RingThread.BeginInvoke(() => _ring = new Ring(host));
        IsVisibleChanged += (_, _) => Update();
        SizeChanged += (_, _) => Update();
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => index == 0 ? _host : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>How many times the ring has been drawn (tests: it goes on while the window's thread is busy).</summary>
    internal long Frames => Interlocked.Read(ref _frames);
    private long _frames;

    private void Update()
    {
        bool on = IsVisible && ActualWidth > 0 && ActualHeight > 0;
        var brush = on ? Frozen(TryFindResource("AccentBrush") as Brush) : null;
        var size = new Size(ActualWidth, ActualHeight);
        double thick = StrokeThickness;
        bool still = !SystemParameters.ClientAreaAnimation;
        RingThread.BeginInvoke(() => _ring?.Show(on && brush is not null, brush, size, thick, still, () => Interlocked.Increment(ref _frames)));
    }

    private static Brush? Frozen(Brush? brush)
    {
        if (brush is null || brush.IsFrozen) return brush;
        var copy = brush.Clone();
        copy.Freeze();
        return copy;
    }

    /// <summary>The thread every page loader ring turns on: one for the app, started the first time one is made.</summary>
    private static Dispatcher RingThread => Thread.Value;

    private static readonly Lazy<Dispatcher> Thread = new(() =>
    {
        Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new System.Threading.Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.UnhandledException += (_, e) =>
            {
                // A ring that can't draw is no reason to close the app.
                Log.Write("loader", $"The page loader's ring failed: {e.Exception.GetType().Name}: {e.Exception.Message}");
                e.Handled = true;
            };
            ready.Set();
            Dispatcher.Run();
        })
        { IsBackground = true, Name = "Page loader ring" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    });

    /// <summary>The ring on its own thread: drawn again on each of that thread's frames while it shows.</summary>
    private sealed class Ring
    {
        private readonly VisualTarget _target;
        private readonly DrawingVisual _visual = new();
        private readonly Stopwatch _since = new();
        private Brush? _brush;
        private Size _size;
        private double _thick;
        private bool _on, _turning;
        private Action? _drawn;

        public Ring(HostVisual host)
        {
            _target = new VisualTarget(host) { RootVisual = _visual };
        }

        public void Show(bool on, Brush? brush, Size size, double thick, bool still, Action drawn)
        {
            (_brush, _size, _thick, _drawn) = (brush, size, thick, drawn);
            bool turning = on && !still;
            if (on && !_on) _since.Restart();
            _on = on;
            if (turning != _turning)
            {
                if (turning) CompositionTarget.Rendering += Frame;
                else CompositionTarget.Rendering -= Frame;
                _turning = turning;
            }
            Draw(still);
        }

        private void Frame(object? sender, EventArgs e) => Draw(still: false);

        private void Draw(bool still)
        {
            using (var dc = _visual.RenderOpen())
                if (_on && _brush is not null)
                {
                    double phase = _since.Elapsed.TotalSeconds / Spinner.Cycle.TotalSeconds % Spinner.Cycles;
                    Spinner.Paint(dc, _size, _brush, _thick, phase, still);
                }
            if (_on) _drawn?.Invoke();
        }
    }
}
