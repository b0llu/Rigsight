using System.Windows;
using System.Windows.Controls;

namespace Rigsight.Controls;

/// <summary>Says when something in the app is being scrolled: what passes under the pointer then isn't being pointed at, and no hover opens for it.</summary>
public static class Scrolling
{
    private static bool _on;
    private static long _movedAt;

    /// <summary>Listens to every scrolling box in the app. Once, at startup.</summary>
    public static void Watch()
    {
        if (_on) return;
        _on = true;
        EventManager.RegisterClassHandler(typeof(ScrollViewer), ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (e.VerticalChange != 0) _movedAt = Environment.TickCount64;
        }));
    }

    /// <summary>How long after the last move it still counts as going on.</summary>
    internal const int SettleMs = 160;

    internal static bool IsGoing => _movedAt != 0 && Environment.TickCount64 - _movedAt < SettleMs;
}
