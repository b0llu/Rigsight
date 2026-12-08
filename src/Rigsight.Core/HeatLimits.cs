using System.Globalization;

namespace Rigsight.Core;

/// <summary>
/// How hot a part may get, for a temperature's meters and rings on the taskbar (1.27, the user: each part against its own
/// heat limit, not a fixed 100°C). The part's own reported limit where it gives one: a drive's "Warning Temperature" (as
/// its Storage card and the drive-hot notice read it), an Intel CPU's TjMax (its core's temperature plus its "Distance to
/// TjMax", both as the CPU reports them). Else the top of the heat scale RigSight already uses for that part on
/// Temperatures and All sensors (<see cref="Scale"/>: CPU 85°, GPU 83°, its hot spot 95°, drives 65°, the board 80°).
/// A temperature with neither (RAM, a device, a sensor of no known part) is out of 100°, as before.
/// Shared by the agent's drawing (the strip, its icons) and the Taskbar page's pictures.
/// </summary>
public static class HeatLimits
{
    /// <summary>A temperature of no known part: out of 100°, as every temperature was before 1.27.</summary>
    public const double Unknown = 100;

    /// <summary>A reported limit is believed between these (as a drive's own on Storage): outside them it's none.</summary>
    public const double Lowest = 40, Highest = 120;

    /// <summary>Limits a part reports, which never move, so they're kept out of its own temperatures.</summary>
    private static readonly string[] FixedTemperatures = ["Warning", "Critical", "Limit", "Threshold", "Distance", "TjMax", "Shutdown"];

    /// <summary>Whether a temperature sensor is a limit the part reports ("Warning Temperature", "… Distance to TjMax"), not a temperature.</summary>
    public static bool IsLimit(string sensorName) => FixedTemperatures.Any(word => sensorName.Contains(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Where a temperature turns from cool to good to warm to hot ("45,70,85"), the same steps its part has on Temperatures
    /// and Storage, by the hardware library's type ("Cpu", "GpuNvidia", "Storage"…). None for a limit the part reports and
    /// for parts with no known steps. (Moved here from the app's SensorItem in 1.27, unchanged.)
    /// </summary>
    public static string? Scale(string? hardwareType, string sensorName)
    {
        if (IsLimit(sensorName)) return null;
        return hardwareType switch
        {
            "Cpu" => "45,70,85",
            "GpuNvidia" or "GpuAmd" or "GpuIntel" =>
                sensorName.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase) ? "50,80,95"
                : sensorName.Contains("Junction", StringComparison.OrdinalIgnoreCase) ? "55,85,100"
                : "45,70,83",
            "Storage" => "35,50,65",
            "Motherboard" or "SuperIO" or "EmbeddedController" => "40,60,80",
            _ => null,
        };
    }

    /// <summary>The top of its part's heat scale (its hot step), or none.</summary>
    public static double? DefaultTop(string? hardwareType, string sensorName) =>
        Scale(hardwareType, sensorName)?.Split(',') is [.., var last] && double.TryParse(last, NumberStyles.Float, CultureInfo.InvariantCulture, out double top) ? top : null;

    /// <summary>
    /// The limit a part reports for a temperature, from the sensors of the same part (each one's name and value now): a
    /// drive's "Warning Temperature"; an Intel CPU's TjMax, its core's own temperature plus that core's "Distance to TjMax"
    /// (for a reading of the whole CPU, its first core's). Null when it reports none, or none believable.
    /// </summary>
    public static double? Reported(string? hardwareType, string sensorName, IReadOnlyList<(string Name, SensorKind Kind, double? Value)> part)
    {
        if (IsLimit(sensorName)) return null;
        var temps = part.Where(s => s.Kind == SensorKind.Temperature).ToList();
        if (hardwareType == "Storage")
            return temps.FirstOrDefault(s => s.Name.Contains("Warning", StringComparison.OrdinalIgnoreCase)).Value is double w && Believable(w) ? w : null;
        if (hardwareType == "Cpu")
        {
            // Its own core's distance first ("CPU Core #3" and "CPU Core #3 Distance to TjMax"), else any core's: TjMax is the chip's.
            var pairs = temps.Where(s => s.Name.EndsWith("Distance to TjMax", StringComparison.OrdinalIgnoreCase))
                .Select(d => (Core: d.Name[..^"Distance to TjMax".Length].Trim(), Distance: d.Value))
                .Select(d => (d.Core, d.Distance, Temp: temps.FirstOrDefault(t => t.Name.Equals(d.Core, StringComparison.OrdinalIgnoreCase)).Value))
                .Where(d => d.Distance is double && d.Temp is double).ToList();
            var mine = pairs.Where(d => d.Core.Equals(sensorName, StringComparison.OrdinalIgnoreCase)).Concat(pairs).FirstOrDefault();
            if (mine.Distance is double dist && mine.Temp is double t && Believable(Math.Round(t + dist))) return Math.Round(t + dist);
        }
        return null;
    }

    /// <summary>
    /// A part's reported distance to its limit ("CPU Core #1 Distance to TjMax"): 0 is a reading (the core at its limit),
    /// never "no reading" as a temperature of 0 is.
    /// </summary>
    public static bool IsDistance(string sensorName) => sensorName.Contains("Distance", StringComparison.OrdinalIgnoreCase);

    /// <summary>A limit as a part could really have it: between <see cref="Lowest"/> and <see cref="Highest"/> °C.</summary>
    public static bool Believable(double celsius) => double.IsFinite(celsius) && celsius >= Lowest && celsius <= Highest;

    /// <summary>A temperature's top: its part's reported limit, else its part's heat scale's top, else <see cref="Unknown"/>.</summary>
    public static double Top(double? reported, string? hardwareType, string sensorName) =>
        reported is double r && Believable(r) ? r : DefaultTop(hardwareType, sensorName) ?? Unknown;

    /// <summary>The hardware library's type a taskbar part stands for, for <see cref="Scale"/> (a reading drawn by its part).</summary>
    public static string? TypeOf(TrayPart part) => part switch
    {
        TrayPart.Cpu => "Cpu",
        TrayPart.Gpu => "GpuNvidia",
        TrayPart.Drive => "Storage",
        TrayPart.Board => "Motherboard",
        _ => null,
    };

    /// <summary>Where a temperature's top came from: its part's own report, its part's usual limit, or none known (100°).</summary>
    public enum From { Reported, Usual, Unknown }

    /// <summary>
    /// Each temperature's top, as the agent and the Taskbar page keep it while running: a reported limit, once found, kept
    /// for good (a fill's scale never moves after it); the usual one asked again every <see cref="RetryMs"/> while none is
    /// reported, as a part's limit can come a little after its temperature (a drive's warning, an Intel CPU's distance to
    /// TjMax read as none at first), so it changes once, to the reported one, and then stays.
    /// </summary>
    public sealed class Keeper
    {
        /// <summary>How often a temperature without a reported limit asks again.</summary>
        public const long RetryMs = 5000;

        private readonly Dictionary<string, (double Top, From From, long At)> _tops = [];

        /// <summary>
        /// The top for <paramref name="id"/>: <paramref name="part"/> gives its part's type, its own name and the part's
        /// sensors now (null: not found, out of 100), asked only when it's due; <paramref name="now"/> in milliseconds.
        /// </summary>
        public (double Top, From From) Top(string id, Func<(string? Type, string Name, IReadOnlyList<(string Name, SensorKind Kind, double? Value)> Part)?> part, long now)
        {
            if (_tops.TryGetValue(id, out var kept) && (kept.From == From.Reported || now - kept.At < RetryMs)) return (kept.Top, kept.From);
            if (part() is not { } p) return (Unknown, From.Unknown);
            double? reported = Reported(p.Type, p.Name, p.Part);
            var from = reported is not null ? From.Reported : DefaultTop(p.Type, p.Name) is not null ? From.Usual : From.Unknown;
            double top = HeatLimits.Top(reported, p.Type, p.Name);
            _tops[id] = (top, from, now);
            return (top, from);
        }
    }
}
