namespace Rigsight.Core.Settings;

/// <summary>
/// The app window's zoom (Ctrl + wheel, Ctrl + plus or minus, Ctrl + 0 for 100%): 80% to 200% in whole steps of 10,
/// never anything in between such as 131% (the user's word, 2026-10-20). Never so far in that the pages get less room
/// than they can be laid out in: on a small window zooming in stops a whole step before pages would start to clip, on
/// a big one it goes to 200% (150% until 2026-12-25).
/// </summary>
public static class AppZoom
{
    public const double Least = 0.8, Most = 2;

    /// <summary>
    /// The least room a zoomed window is laid out in, its title bar (zoomed with the rest) included: a Full HD screen's,
    /// maximized over the taskbar (1920 x 1032), at 200%, with a little to spare for a display scaling's rounding. The
    /// sidebar's pages come over the page this narrow, so the page has nearly the 908 px it always had at least. Less than
    /// the smallest window's room, which held the window's opening size to 120% (a reader, 2026-12-25).
    /// </summary>
    public const double LeastWidth = 950, LeastHeight = 510;

    /// <summary>How many times that room a window has (NaN: not laid out yet).</summary>
    public static double Room(double width, double height) =>
        width > 0 && height > 0 ? Math.Min(width / LeastWidth, height / LeastHeight) : double.NaN;

    /// <summary>
    /// The zoom chosen by a step in, out or (0) back to 100%, counted from the zoom on screen, so the first step out of a
    /// window that was full is seen. A step in that the window has no room for changes nothing.
    /// </summary>
    public static double Next(double chosen, int steps, double room)
    {
        if (steps == 0) return 1;
        double used = Used(chosen, room), next = Stepped(used, steps);
        return steps > 0 && Used(next, room) <= used ? Clamp(chosen) : next;
    }

    /// <summary>The zoom chosen, <paramref name="steps"/> tenths in (more than 0) or out.</summary>
    public static double Stepped(double zoom, int steps) => Clamp((Tenths(Clamp(zoom)) + steps) / 10.0);

    /// <summary>A zoom kept to one of the steps (a setting from before, or one edited by hand, included).</summary>
    public static double Clamp(double zoom) => double.IsFinite(zoom) ? Math.Clamp(Tenths(zoom), 8, 20) / 10.0 : 1;

    /// <summary>
    /// The zoom used: the one chosen, unless the window hasn't the room for it, then the largest whole step it has room
    /// for (never a 131%). <paramref name="room"/> is the window's <see cref="Room"/>.
    /// </summary>
    public static double Used(double chosen, double room)
    {
        chosen = Clamp(chosen);
        // Zooming out always fits; in, never below 100% for want of room.
        if (chosen <= 1 || !double.IsFinite(room)) return chosen;
        return Math.Max(1, Math.Min(chosen, Math.Floor(room * 10 + 1e-9) / 10));
    }

    private static int Tenths(double zoom) => double.IsFinite(zoom) ? (int)Math.Round(zoom * 10) : 10;
}
