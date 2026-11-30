using System.Windows;
using System.Windows.Threading;

namespace Rigsight.Controls;

/// <summary>
/// A page's once-a-second work, only while it can be seen: it stops when the page or its tab is left (a tab that isn't
/// picked stays loaded, hidden), when the window is minimized or hidden, and starts again with one turn at once.
/// </summary>
public sealed class ShownTicker
{
    private readonly FrameworkElement _on;
    private readonly Action _tick;
    private readonly Action? _stopped;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Window? _window;

    /// <param name="tick">Told each second, and at once when it's seen (again).</param>
    /// <param name="stopped">Told when it's no longer seen.</param>
    public ShownTicker(FrameworkElement on, Action tick, Action? stopped = null)
    {
        (_on, _tick, _stopped) = (on, tick, stopped);
        _timer.Tick += (_, _) => _tick();
        on.Loaded += (_, _) => Watch(Window.GetWindow(on));
        on.Unloaded += (_, _) => Watch(null);
        on.IsVisibleChanged += (_, _) => Update();
    }

    /// <summary>Whether it's ticking now.</summary>
    public bool Running => _timer.IsEnabled;

    private void Watch(Window? window)
    {
        if (_window is { } old) old.StateChanged -= Window_StateChanged;
        _window = window;
        if (window is not null) window.StateChanged += Window_StateChanged;
        Update();
    }

    private void Window_StateChanged(object? sender, EventArgs e) => Update();

    private void Update()
    {
        bool seen = _window is { WindowState: not WindowState.Minimized } && _on.IsLoaded && _on.IsVisible;
        if (seen == _timer.IsEnabled) return;
        if (seen)
        {
            _timer.Start();
            _tick();
        }
        else
        {
            _timer.Stop();
            _stopped?.Invoke();
        }
    }
}
