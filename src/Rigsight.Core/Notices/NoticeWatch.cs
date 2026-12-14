using Rigsight.Core.Reports;

namespace Rigsight.Core.Notices;

/// <summary>What the agent reads now that a notification's problem is looked at with. Null or absent: not read, so not judged.</summary>
public sealed record NoticeReadings
{
    public double? CpuTemp { get; init; }
    public double? GpuTemp { get; init; }
    public double? GpuHotSpot { get; init; }
    /// <summary>The limits now, for alerts from before 1.24, which didn't keep theirs.</summary>
    public double CpuLimit { get; init; } = 85;
    public double GpuLimit { get; init; } = 83;
    public double GpuHotSpotLimit { get; init; } = 95;
    /// <summary>Each fan read just now: its name, whether it's the GPU's, its speed.</summary>
    public IReadOnlyList<(string Name, bool Gpu, double? Rpm)> Fans { get; init; } = [];
    public IReadOnlyList<(char Letter, long Free, long Total)> Drives { get; init; } = [];
    /// <summary>Each wireless device by its key: its battery (see <see cref="Units.BatteryLevelValue"/>), charging, connected.</summary>
    public IReadOnlyDictionary<string, (double Value, bool? Charging, bool Connected)> Devices { get; init; } = new Dictionary<string, (double, bool?, bool)>();
    public IReadOnlyList<Protocol.DriveHealthInfo> Health { get; init; } = [];
    public bool? InternetUp { get; init; }
}

/// <summary>
/// Whether what a notification said is still so (1.24, mock-up "The notification bell"): a fan still stopped, a drive still
/// almost full, the internet back. Only for the kinds that can last; an event that's over (a crash, a shut-off, a recap) is
/// never watched. Pure: the agent gives it what it reads, once a minute.
/// </summary>
public static class NoticeWatch
{
    /// <summary>The kinds whose problem can still be there.</summary>
    public static bool CanLast(NoticeRecord n) => n.Kind switch
    {
        "Alert" or "Internet" or "FanStopped" or "Space" or "DeviceBattery" => true,
        "DriveFailing" => n.Key is { } k && (k.StartsWith("drive-bad|", StringComparison.Ordinal) || k.StartsWith("drive-hot|", StringComparison.Ordinal)),
        _ => false,
    };

    /// <summary>A fan turning at less than this reads as standing still (as the fan pages have it).</summary>
    private const double Turning = FanList.MinSpinRpm;

    /// <summary>The GPU's heat from which its fan standing still is the problem; cooler, many cards stop it on purpose.</summary>
    internal const double GpuFanHeat = 60;

    /// <summary>True: still so; false: over; null: nothing read to tell by.</summary>
    public static bool? StillSo(NoticeRecord n, NoticeReadings r)
    {
        string[] key = (n.Key ?? "").Split('|');
        switch (n.Kind)
        {
            case "Alert":
                // Each part the alert named, by its own limit then: still so while any of them is over it.
                var parts = (n.Facts?.Part ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) parts = n.Title.Contains("CPU", StringComparison.Ordinal) ? n.Title.Contains("GPU", StringComparison.Ordinal) ? ["CPU", "GPU"] : ["CPU"] : ["GPU"];
                bool? any = null;
                foreach (var part in parts)
                {
                    var (value, limit) = part switch
                    {
                        "CPU" => (r.CpuTemp, r.CpuLimit),
                        "GPU hot spot" => (r.GpuHotSpot, r.GpuHotSpotLimit),
                        _ => (r.GpuTemp, r.GpuLimit),
                    };
                    if (parts.Length == 1 && n.Facts?.Limit is double then) limit = then;
                    if (value is not double v) continue;
                    any = any == true || v > limit;
                }
                return any;
            case "Internet":
                return r.InternetUp is bool up ? !up : null;
            case "FanStopped" when key.Length >= 2:
                var fans = r.Fans.Where(f => f.Name == key[1] && f.Rpm is not null).ToList();
                if (fans.Count == 0) return null;
                if (fans.Any(f => f.Rpm >= Turning)) return false;
                // A GPU's fan stands still on purpose while it's cool: that says nothing about the one that stopped in the heat.
                return fans.All(f => f.Gpu) && r.GpuTemp is not >= GpuFanHeat ? null : true;
            case "Space" when key.Length >= 2 && key[1].Length == 1:
                foreach (var (letter, free, total) in r.Drives)
                    if (letter == key[1][0] && total > 0) return NoticeChecks.AlmostFull(free, total); // the rule the notification went by
                return null;
            case "DeviceBattery" when key.Length >= 2:
                // Charging and still low is neither: it's being dealt with.
                if (!r.Devices.TryGetValue(key[1], out var d) || !d.Connected || double.IsNaN(d.Value)) return null;
                return Units.BatteryState(d.Value) == 2 ? false : d.Charging == true ? null : true;
            case "DriveFailing" when key.Length >= 2:
                if (r.Health.FirstOrDefault(h => h.Key == key[1] || h.Name == key[1]) is not { } drive) return null;
                if (key[0] == "drive-hot")
                    return drive is { Temperature: double t, TemperatureWarning: double w } && w > 0 ? t >= w : null;
                return drive.Status switch { "Bad" => true, "Unknown" => null, _ => false };
            default:
                return null;
        }
    }

    /// <summary>"8:51 PM", "Friday 8:51 PM" within a week, else the date: when something was over, after "since" or "at".</summary>
    public static string When(DateTime t, DateTime now, bool clock)
    {
        var names = Lang.Translating ? System.Globalization.CultureInfo.GetCultureInfo(Lang.Code) : System.Globalization.CultureInfo.InvariantCulture;
        int days = (now.Date - t.Date).Days;
        if (days <= 0 || clock) return Lang.C("clock", $"{TimeText.At(t, "h:mm tt")}");
        return days < 7 ? Lang.C("day", $"{t.ToString("dddd", names)}") : Lang.C("day", $"{t.Day} {t.ToString("MMMM", names)}");
    }

    /// <summary>
    /// The one line under a notification in the bell: that it's still so (amber), or that it's over and since when (grey).
    /// Null for the kinds that can't last, and where nothing has looked.
    /// </summary>
    /// <param name="connected">The agent is running: without it nothing is known to be so now.</param>
    public static (string Text, bool Still)? Line(NoticeRecord n, DateTime now, bool connected)
    {
        if (n.Kind == "Agent")
            // Its card is only ever sent by the agent that runs again: since it started.
            return n.Facts?.Why is { Length: > 0 } since && DateTime.TryParse(since, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var started)
                ? (Lang.T($"Running since {When(started.ToLocalTime(), n.Time, clock: started.ToLocalTime().Date == n.Time.Date)}"), false) : null;
        if (!CanLast(n)) return null;
        if (n.IsOver)
        {
            string? when = n.OverAt is { } at ? When(at, now, clock: at.Date == n.Time.Date) : null;
            bool clock = n.OverAt is { } o && (o.Date == n.Time.Date || o.Date == now.Date);
            bool hot = n.Key?.StartsWith("drive-hot|", StringComparison.Ordinal) == true;
            return (n.Kind switch
            {
                "Alert" => when is null ? Lang.T("Back under your limit") : Lang.T($"Back under your limit since {when}"),
                "Internet" => when is null ? Lang.T("Connection restored") : clock ? Lang.T($"Connection restored at {when}") : Lang.T($"Connection restored on {when}"),
                "FanStopped" => when is null ? Lang.T("Turning again") : Lang.T($"Turning again since {when}"),
                "Space" => when is null ? Lang.T("No longer almost full") : Lang.T($"No longer almost full since {when}"),
                "DeviceBattery" => when is null ? Lang.T("Charged again") : Lang.T($"Charged since {when}"),
                _ when hot => when is null ? Lang.T("Back under its warning temperature") : Lang.T($"Back under its warning temperature since {when}"),
                _ => when is null ? Lang.T("Passes its own check again") : Lang.T($"Passes its own check again since {when}"),
            }, false);
        }
        if (!connected || !n.IsStill) return null;
        return (n.Kind switch
        {
            "Alert" => Lang.T("Still over your limit now"),
            "Internet" => Lang.T("Still down now"),
            "FanStopped" => Lang.T("Still stopped now"),
            "Space" => Lang.T("Still almost full now"),
            "DeviceBattery" => Lang.T("Still low now"),
            _ when n.Key?.StartsWith("drive-hot|", StringComparison.Ordinal) == true => Lang.T("Still over its warning temperature now"),
            _ => Lang.T("Still failing its own check now"),
        }, true);
    }
}
