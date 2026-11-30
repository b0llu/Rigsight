using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace Rigsight.Controls;

/// <summary>
/// Lights a live figure when the reading behind it moves by a step that matters (see <see cref="LiveText.Light"/>), by the
/// reading itself rather than its words: "947 MB" and "1.2 GB" are 200 MB apart whichever unit they're written in. The
/// step is counted from where it last lit, a slow drift doesn't add up to one, and a figure lights at most once in 8
/// seconds. A row used again for another app or sensor starts over.
/// </summary>
public static class LitCell
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.RegisterAttached(
        "Value", typeof(double?), typeof(LitCell), new PropertyMetadata(null, (d, e) => Changed((TextBlock)d, (double?)e.NewValue ?? double.NaN)));
    public static double? GetValue(DependencyObject d) => (double?)d.GetValue(ValueProperty);
    public static void SetValue(DependencyObject d, double? value) => d.SetValue(ValueProperty, value);

    /// <summary>How far the reading has to move; NaN: never lights.</summary>
    public static readonly DependencyProperty StepProperty = DependencyProperty.RegisterAttached(
        "Step", typeof(double), typeof(LitCell), new PropertyMetadata(double.NaN));
    public static double GetStep(DependencyObject d) => (double)d.GetValue(StepProperty);
    public static void SetStep(DependencyObject d, double value) => d.SetValue(StepProperty, value);

    /// <summary>At most this many figures light at one refresh of their page (0: as many as step).</summary>
    public static readonly DependencyProperty AtOnceProperty = DependencyProperty.RegisterAttached(
        "AtOnce", typeof(int), typeof(LitCell), new PropertyMetadata(0));
    public static int GetAtOnce(DependencyObject d) => (int)d.GetValue(AtOnceProperty);
    public static void SetAtOnce(DependencyObject d, int value) => d.SetValue(AtOnceProperty, value);

    /// <summary>How fast a figure that isn't lit forgets where it was: a tenth of the way to the new reading each time.</summary>
    internal const double Drift = 0.1;
    private static readonly TimeSpan OneRefresh = TimeSpan.FromMilliseconds(500);

    /// <summary>What a figure remembers, and whether it lights at a new reading (kept apart from the drawing for the tests).</summary>
    internal sealed class Watch
    {
        public object? Of;
        public double From = double.NaN;
        public long LitAt;

        public bool Lights(double now, double step, TimeSpan sinceLit)
        {
            if (double.IsNaN(now)) return false;
            if (double.IsNaN(From))
            {
                From = now;
                return false;
            }
            if (sinceLit < LiveText.LitApart) return false;
            if (LiveText.Steps(From, now, step))
            {
                From = now;
                return true;
            }
            From += (now - From) * Drift;
            return false;
        }
    }

    private static readonly ConditionalWeakTable<TextBlock, Watch> Watches = new();
    private static long _refreshAt;
    private static int _refreshLit;

    private static void Changed(TextBlock block, double now)
    {
        var watch = Watches.GetOrCreateValue(block);
        if (!ReferenceEquals(watch.Of, block.DataContext))
        {
            watch.Of = block.DataContext;
            watch.From = now;
            watch.LitAt = 0;
            return;
        }
        var since = watch.LitAt == 0 ? TimeSpan.MaxValue : Stopwatch.GetElapsedTime(watch.LitAt);
        if (!watch.Lights(now, GetStep(block), since) || !block.IsVisible) return;
        if (_refreshAt == 0 || Stopwatch.GetElapsedTime(_refreshAt) > OneRefresh) (_refreshAt, _refreshLit) = (Stopwatch.GetTimestamp(), 0);
        int most = GetAtOnce(block);
        if (most > 0 && _refreshLit >= most) return;
        _refreshLit++;
        watch.LitAt = Stopwatch.GetTimestamp();
        LiveText.Light(block);
    }
}
