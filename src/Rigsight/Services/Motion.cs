using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Rigsight.Services;

/// <summary>
/// The app's motion: short, eased, and only on a moment (a card over the window, a hover, a switch), never running on
/// its own, so an open window costs nothing more while it sits there. Only opacity and position move (nothing is laid
/// out again), and every animation lets go of what it animated when it ends, so nothing is held in memory. Off when
/// Windows' "Animation effects" is off (Settings → Accessibility → Visual effects), as Windows' own apps are.
/// Pages themselves appear at once: a fade from nothing on every page switch was tried (0.2 s) and got in the way. A page
/// come back to clears from slightly dimmed in 0.12 s instead (MainWindow.Settle).
/// </summary>
public static class Motion
{
    /// <summary>Whether to animate at all: Windows' own setting for it.</summary>
    public static bool Enabled => SystemParameters.ClientAreaAnimation;

    // The app's one motion (2026-12-15, the user: "each and every animation in the app should have the same feel"), the
    // same three times and pair of curves as Theme.xaml's MotionFast, MotionNormal, MotionReveal, MotionEase, MotionEaseIn.
    // Loops (spinner, shimmer, the start-up loader) and figures gliding to a new reading keep their own pace.

    /// <summary>The pointer's moves: a hover, a press, a tip.</summary>
    public static readonly TimeSpan Quick = TimeSpan.FromMilliseconds(100);

    /// <summary>A state that changes: a switch, a segment, something picked, something going.</summary>
    public static readonly TimeSpan Standard = TimeSpan.FromMilliseconds(160);

    /// <summary>A surface coming in: a card over the window, a panel, a page's figures once read.</summary>
    public static readonly TimeSpan Reveal = TimeSpan.FromMilliseconds(220);

    /// <summary>How long a loader waits before it shows, so what's ready at once never flashes one.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(110);

    /// <summary>A loader that came in stays at least this long, so it's seen and not a flicker (the page loader, an opened play).</summary>
    public static readonly TimeSpan LoaderAtLeast = TimeSpan.FromMilliseconds(300);

    /// <summary>Coming in: fast at first, settling into place.</summary>
    public static readonly IEasingFunction Ease = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });

    /// <summary>Going: slow at first, then away.</summary>
    public static readonly IEasingFunction EaseIn = Frozen(new CubicEase { EasingMode = EasingMode.EaseIn });

    private static readonly Duration CardDuration = new(Reveal);

    /// <summary>
    /// The durations the controls' hover and press animations use (Theme.xaml: MotionFast, MotionNormal): set to nothing
    /// when animations are off, so the styles need no conditions of their own. Call once, before any window.
    /// </summary>
    public static void ApplyDurations(ResourceDictionary resources)
    {
        if (Enabled) return;
        // Set where they're defined (Theme.xaml, merged in): its styles find their own dictionary's values first.
        foreach (var dictionary in resources.MergedDictionaries.Append(resources))
            foreach (var key in new[] { "MotionFast", "MotionNormal", "MotionReveal" })
                if (dictionary.Contains(key)) dictionary[key] = new Duration(TimeSpan.Zero);
    }

    /// <summary>
    /// A card over the window opening: it fades in, in place. It doesn't grow or slide: text drawn while it moves or is
    /// scaled is drawn soft, and stays so for a second or two after the animation before it is drawn sharp again
    /// (measured: pictures of the chat at set moments after opening; with a fade alone the text is sharp throughout).
    /// </summary>
    public static void PopIn(FrameworkElement element)
    {
        if (!Enabled) return;
        var fade = new DoubleAnimation(0, 1, CardDuration) { EasingFunction = Ease, FillBehavior = FillBehavior.Stop };
        // Taken off by hand when it ends: an ended fade stays attached until memory is next tidied, and for those few
        // seconds the card is still drawn as a see-through layer, where text is soft (no ClearType) however solid it looks.
        fade.Completed += (_, _) => element.BeginAnimation(UIElement.OpacityProperty, null);
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
