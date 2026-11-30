using Rigsight.Core.Stability;

namespace Rigsight.Core;

/// <summary>What RigSight says about its own background agent crashing (1.24), in one place for the sidebar's card, the notification and Home.</summary>
public static class AgentWords
{
    /// <summary>"9:41 PM" today, "Thursday 9:41 PM" before it, "12 Nov 9:41 PM" a week and more back.</summary>
    public static string Clock(DateTime t, DateTime now)
    {
        string time = TimeText.At(t, "h:mm tt");
        var names = Lang.Translating ? System.Globalization.CultureInfo.GetCultureInfo(Lang.Code) : System.Globalization.CultureInfo.InvariantCulture;
        int days = (now.Date - t.Date).Days;
        // Their own words in a pack: Spanish says "las 9:41 PM" and "el jueves a las 9:41 PM" after "desde".
        return days <= 0 ? Lang.C("clock", $"{time}")
            : days == 1 ? Lang.C("clock", $"{time} yesterday")
            : days < 7 ? Lang.C("clock", $"{t.ToString("dddd", names)} {time}")
            : Lang.C("clock", $"{t.ToString("d MMM", names)} {time}");
    }

    /// <summary>The notification once it runs again: "RigSight's background agent crashed 3 times" / "Nothing was recorded from 9:41 PM to 11:58 PM."</summary>
    public static (string Title, string Body) CrashedNotice(AgentCrashes crashes, (DateTime From, DateTime To)? gap, TimeSpan lost, DateTime now)
    {
        string title = crashes.Count == 1 ? Lang.T("RigSight's background agent crashed") : Lang.T($"RigSight's background agent crashed {crashes.Count} times");
        if (gap is { } g && g.To - g.From >= TimeSpan.FromMinutes(5))
            return (title, Lang.T($"Nothing was recorded from {Clock(g.From, now)} to {Clock(g.To, now)}."));
        // Back at once each time: how much of the stretch isn't on record.
        string time = NoticeWords.Long(Math.Max(1, lost.TotalSeconds));
        return (title, Lang.T($"It was between {Clock(crashes.First, now)} and {Clock(crashes.Last, now)}, and {time} of it wasn't recorded."));
    }

    /// <summary>The sidebar card's heading while it's off after crashing.</summary>
    public static string CardTitle(AgentCrashes crashes) =>
        crashes.Repeated ? Lang.T("RigSight's background agent keeps crashing") : Lang.T("RigSight's background agent crashed");

    /// <summary>"It crashed 3 times since 9:14 PM and is off."</summary>
    public static string CardText(AgentCrashes crashes, DateTime now) => crashes.Repeated
        ? Lang.T($"It crashed {crashes.Count} times since {Clock(crashes.First, now)} and is off.")
        : (now.Date - crashes.Last.Date).Days < 2 ? Lang.T($"It crashed at {Clock(crashes.Last, now)} and is off.")
        : Lang.T($"It crashed on {Clock(crashes.Last, now)} and is off.");

    /// <summary>Home's quiet line while the agent is off: "Not recorded since 9:41 PM".</summary>
    public static string NotRecordedSince(DateTime since, DateTime now) => Lang.T($"Not recorded since {Clock(since, now)}");

    /// <summary>Under a figure from before it stopped: "Last recorded 9:41 PM".</summary>
    public static string LastRecorded(DateTime at, DateTime now) => Lang.T($"Last recorded {Clock(at, now)}");
}
