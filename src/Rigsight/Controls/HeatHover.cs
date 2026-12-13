using Rigsight.Core;
using Rigsight.Core.Reports;

namespace Rigsight.Controls;

/// <summary>
/// What a temperature hover says was on screen (2026-11-06, the user: "show which app was active so the user will
/// easily know why temps were high, like you show on Network"): the apps in front then, under the time in the Temperatures
/// and Fans pages' hovers. (Its list of the apps using the CPU and GPU most was taken out the same day, at the user's word.)
/// </summary>
/// <param name="Front">The apps longest in front, longest first (one for a minute); none when nobody was using the PC.</param>
/// <param name="Timed">Whether the front apps are said with how long (an hour, a day), not for a minute.</param>
public sealed record HeatWho(IReadOnlyList<FrontApp> Front, bool Timed = true)
{
    /// <summary>
    /// The app's line in the hover: the one longest in front, with "In use" or "Playing" under its name; over a stretch with
    /// how long, and the second longest after it ("In use for 18m, Google Chrome for 17m": the two longest, not an order in time).
    /// </summary>
    public RichApp App
    {
        get
        {
            if (Front.Count == 0) return RichApp.None();
            var a = Front[0];
            if (!Timed) return RichApp.Of(a.Name, a.Path, RichApp.Now(a.IsGame));
            if (Front.Count < 2) return RichApp.Of(a.Name, a.Path, RichApp.For(a.IsGame, a.Sec));
            var b = Front[1];
            string time = Units.Duration(a.Sec), second = Units.Duration(b.Sec);
            return RichApp.Of(a.Name, a.Path, a.IsGame ? Lang.T($"Played for {time}, {b.Name} for {second}") : Lang.T($"In use for {time}, {b.Name} for {second}"));
        }
    }
}
