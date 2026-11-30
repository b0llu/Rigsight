using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using Rigsight.Controls;
using Rigsight.Core.Settings;
using Rigsight.TaskbarDrawing;

namespace Rigsight.Services;

/// <summary>
/// A picture of live readings on the On screen tabs (a widget, the overlay, the taskbar) drawn again each second, its
/// figures gliding from the last reading to this one in 180 ms as <see cref="LiveText"/>'s do: the drawing is the agent's
/// own, so it's drawn a few times on the way. Not with Windows' animations off, and not for a drawing that takes long
/// (a big widget): that one is drawn once, and as seldom as keeps the drawing under a twentieth of the time. <paramref name="draw"/> is given the way along, 1 at the end.
/// </summary>
internal sealed class LivePicture(Action<double> draw)
{
    /// <summary>The drawings on the way are this far apart: about four for a glide.</summary>
    private static readonly TimeSpan Apart = TimeSpan.FromMilliseconds(45);

    /// <summary>A drawing longer than this isn't repeated on the way.</summary>
    private static readonly TimeSpan Long = TimeSpan.FromMilliseconds(9);

    private long _started, _last, _drawn;
    private bool _gliding;
    private TimeSpan _took;

    /// <summary>
    /// The readings moved: the picture glides to them when <paramref name="glide"/>, else is there at once; something was
    /// changed by hand (<paramref name="must"/>): drawn however long a drawing takes.
    /// </summary>
    public void Move(bool glide, bool must)
    {
        if (!must && _drawn != 0 && Stopwatch.GetElapsedTime(_drawn) < _took * 20) return;
        Stop();
        if (!glide || !SystemParameters.ClientAreaAnimation || _took > Long)
        {
            Draw(1);
            return;
        }
        _started = Stopwatch.GetTimestamp();
        _last = 0;
        _gliding = true;
        CompositionTarget.Rendering += Frame;
    }

    /// <summary>Stops where it is (the tab left).</summary>
    public void Stop()
    {
        if (!_gliding) return;
        _gliding = false;
        CompositionTarget.Rendering -= Frame;
    }

    private void Frame(object? sender, EventArgs e)
    {
        if (_last != 0 && Stopwatch.GetElapsedTime(_last) < Apart) return;
        _last = Stopwatch.GetTimestamp();
        double t = Math.Min(1, Stopwatch.GetElapsedTime(_started) / LiveText.Glide);
        if (t >= 1 || _took > Long) { Stop(); t = 1; }
        Draw(1 - Math.Pow(1 - t, 3));
    }

    private void Draw(double t)
    {
        long from = Stopwatch.GetTimestamp();
        draw(t);
        _drawn = Stopwatch.GetTimestamp();
        _took = Stopwatch.GetElapsedTime(from, _drawn);
    }

    /// <summary>A figure on its way; one that had no reading, or has none now, just changes.</summary>
    internal static double? Between(double? from, double? to, double t) => t >= 1 || from is not double a || to is not double b ? to : a + (b - a) * t;

    /// <summary>What a widget or the overlay shows on the way from <paramref name="from"/> to <paramref name="to"/>: its figures between, the rest as it is now.</summary>
    internal static WidgetData Between(WidgetData? from, WidgetData to, double t)
    {
        if (from is null || t >= 1) return to;
        var d = to.Copy();
        d.CpuTemp = Between(from.CpuTemp, to.CpuTemp, t);
        d.CpuLoad = Between(from.CpuLoad, to.CpuLoad, t);
        d.CpuPower = Between(from.CpuPower, to.CpuPower, t);
        d.CpuClock = Between(from.CpuClock, to.CpuClock, t);
        d.GpuTemp = Between(from.GpuTemp, to.GpuTemp, t);
        d.GpuLoad = Between(from.GpuLoad, to.GpuLoad, t);
        d.GpuPower = Between(from.GpuPower, to.GpuPower, t);
        d.GpuHotSpot = Between(from.GpuHotSpot, to.GpuHotSpot, t);
        d.GpuClock = Between(from.GpuClock, to.GpuClock, t);
        d.RamLoad = Between(from.RamLoad, to.RamLoad, t);
        d.RamUsedGb = Between(from.RamUsedGb, to.RamUsedGb, t);
        d.VramUsedMb = Between(from.VramUsedMb, to.VramUsedMb, t);
        if (from.Frame is { } f && to.Frame is { } g)
            d.Frame = new FrameStats(Between(f.Fps, g.Fps, t)!.Value, Between(f.FrameTimeMs, g.FrameTimeMs, t)!.Value, Between(f.OnePercentLow, g.OnePercentLow, t));
        if (to.Sensors.Count == from.Sensors.Count)
            d.Sensors = [.. to.Sensors.Zip(from.Sensors, (b, a) => a.Label == b.Label && a.Kind == b.Kind ? b with { Value = Between(a.Value, b.Value, t) } : b)];
        if (to.Readings.Count > 0)
            d.Readings = to.Readings.ToDictionary(kv => kv.Key, kv => from.Readings.TryGetValue(kv.Key, out var a) ? kv.Value with { Value = Between(a.Value, kv.Value.Value, t) } : kv.Value);
        return d;
    }
}
