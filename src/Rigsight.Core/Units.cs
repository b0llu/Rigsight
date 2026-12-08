namespace Rigsight.Core;

/// <summary>Sensor kinds (mirrors LibreHardwareMonitor's SensorType so the app doesn't need that library).</summary>
public enum SensorKind
{
    Voltage, Current, Power, Clock, Temperature, Load, Frequency, Fan, Flow, Control, Level,
    Factor, Data, SmallData, Throughput, TimeSpan, Timing, Energy, Noise, Conductivity, Humidity,
    /// <summary>A game's frames a second (RigSight's own taskbar reading, see TrayParts.Fps); last, so stored kinds keep their numbers.</summary>
    FrameRate,
    /// <summary>Milliseconds to a server and back (RigSight's own taskbar reading, see TrayParts.Ping).</summary>
    Latency,
    /// <summary>
    /// A wireless device's battery (RigSight's own reading, see the agent's DeviceBatteries): 0 to 100 percent, or for a
    /// device that only reports a level, <see cref="Units.BatteryLevelValue"/> (below 0).
    /// </summary>
    Battery,
    /// <summary>
    /// The longest a single driver just kept a CPU core busy, in ms (RigSight's own taskbar reading, see
    /// TrayParts.DriverDelay; issue #15 follow-up). Last, so stored kinds keep their numbers.
    /// </summary>
    Delay,
}

/// <summary>Formatting of raw values. Temperatures are always stored in °C and converted for display.</summary>
public static class Units
{
    public static bool Fahrenheit { get; set; }

    public static string TempUnit => Fahrenheit ? "°F" : "°C";

    public static double Temp(double celsius) => Fahrenheit ? celsius * 9 / 5 + 32 : celsius;

    public static string Format(SensorKind kind, double? value)
    {
        if (value is not double v || double.IsNaN(v))
            return "—";

        return kind switch
        {
            SensorKind.Temperature => $"{Temp(v):0.0} {TempUnit}",
            SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity => $"{v:0.0} %",
            SensorKind.Clock => v >= 1000 ? $"{v / 1000:0.00} GHz" : $"{v:0} MHz",
            SensorKind.Power => $"{v:0.0} W",
            SensorKind.Voltage => $"{v:0.000} V",
            SensorKind.Current => $"{v:0.00} A",
            // A fan can't turn backwards: a hair under 0 is 0, never "-0".
            SensorKind.Fan => $"{Math.Max(0, v):0} RPM",
            SensorKind.Flow => $"{v:0.0} L/h",
            SensorKind.Data => DataGb(v),
            SensorKind.SmallData => $"{v:0} MB",
            SensorKind.Throughput => Rate(v),
            SensorKind.Frequency => $"{v:0} Hz",
            SensorKind.FrameRate => $"{v:0} " + Lang.T("FPS"),
            SensorKind.Latency => $"{v:0} ms",
            SensorKind.Delay => $"{v:0.0} ms",
            SensorKind.Battery => BatteryWord(v) ?? $"{v:0} %",
            SensorKind.Energy => $"{v:0} mWh",
            SensorKind.Noise => $"{v:0} dBA",
            SensorKind.Timing => $"{v:0.00} ns",
            _ => $"{v:0.##}",
        };
    }

    /// <summary>Compact form, e.g. "46°" for temperatures or "37%" for load.</summary>
    public static string Short(SensorKind kind, double? value)
    {
        if (value is not double v || double.IsNaN(v))
            return "—";

        return kind switch
        {
            SensorKind.Temperature => $"{Temp(v):0}°",
            SensorKind.Load or SensorKind.Control or SensorKind.Level => $"{v:0}%",
            SensorKind.Power => $"{v:0} W",
            SensorKind.Battery => BatteryWord(v) ?? $"{v:0}%",
            _ => Format(kind, v),
        };
    }

    /// <summary>Number only, for tight spaces next to a value that already shows the unit.</summary>
    public static string Compact(SensorKind kind, double? value)
    {
        if (value is not double v || double.IsNaN(v))
            return "—";

        return kind switch
        {
            SensorKind.Temperature => $"{Temp(v):0}°",
            SensorKind.Clock when v >= 1000 => $"{v / 1000:0.00}",
            SensorKind.Voltage => $"{v:0.00}",
            SensorKind.Data when v >= 1000 => DataGb(v), // a value read as GB would be off by a thousand
            SensorKind.Data when v < 100 => $"{v:0.0}", // "↓ 9.6 ↑ 10.2" GB, not "↓ 10 ↑ 10"
            _ => $"{v:0}",
        };
    }

    /// <summary>A Data reading (decimal GB, as the drives report it): TB from 1,000 GB, so "97.8 TB" and not "97771.0 GB".</summary>
    public static string DataGb(double gb) => Math.Abs(gb) >= 1000 ? $"{gb / 1000:0.0} TB" : $"{gb:0.0} GB";

    public static string TempShort(double? celsius) => Short(SensorKind.Temperature, celsius);

    /// <summary>A difference between two temperatures in the unit picked (a gap of 10°C is 18°F, with no offset).</summary>
    public static double TempSpan(double celsius) => Fahrenheit ? celsius * 9 / 5 : celsius;

    /// <summary>A difference between two temperatures, "4°" (or "4.5°" with a format of "0.0").</summary>
    public static string TempGap(double celsius, string format = "0") => $"{TempSpan(celsius).ToString(format, System.Globalization.CultureInfo.CurrentCulture)}°";

    /// <summary>
    /// A reading as short as it can be and still say the number: at most about three characters, since a tray icon is
    /// 16 px square at normal scaling. Units are left out (the tooltip has them): 62 (°), 45 (%), 1.2k (RPM), 4.4 (GHz).
    /// </summary>
    public static string TrayText(SensorKind kind, double? value)
    {
        if (value is not double v || !double.IsFinite(v)) return "–";
        string Whole(double x) => Math.Round(x).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        string OneDecimal(double x) => x.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        string Short(double x) => Math.Abs(x) < 10 ? OneDecimal(x) : Whole(x);
        return kind switch
        {
            SensorKind.Temperature => Whole(Temp(v)),
            SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity or SensorKind.Power => Whole(v),
            SensorKind.Fan or SensorKind.Flow => v >= 1000 ? OneDecimal(v / 1000) + "k" : Whole(v),
            SensorKind.Clock => v >= 1000 ? OneDecimal(v / 1000) : Whole(v),    // MHz; GHz from 1000
            SensorKind.Voltage => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
            SensorKind.SmallData => Short(v >= 1024 ? v / 1024 : v),             // MB; GB from 1024
            SensorKind.Throughput => Short(v / (1024 * 1024)),                   // bytes/s as MB/s
            SensorKind.FrameRate or SensorKind.Latency => Whole(v),
            SensorKind.Battery => BatteryWord(v) ?? Whole(v),
            _ => Short(v),
        };
    }

    /// <summary>
    /// A reading as the taskbar strip shows it: <see cref="TrayText"/> with a short unit, since the strip has the room
    /// ("48°", "7%", "88 W", "4.5 GHz", "1.2k rpm").
    /// </summary>
    public static string StripText(SensorKind kind, double? value)
    {
        string text = TrayText(kind, value);
        if (value is not double v || !double.IsFinite(v)) return text;
        return kind switch
        {
            SensorKind.Temperature => text + "°",
            SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity => text + "%",
            SensorKind.Power => text + " W",
            SensorKind.Fan => text + " rpm",
            SensorKind.Flow => text + " L/h",
            SensorKind.Clock => text + (v >= 1000 ? " GHz" : " MHz"),
            SensorKind.Voltage => text + " V",
            SensorKind.Current => text + " A",
            SensorKind.SmallData => text + (v >= 1024 ? " GB" : " MB"),
            SensorKind.Data => v >= 1000 ? TrayText(kind, v / 1000) + " TB" : text + " GB",
            SensorKind.Throughput => text + " MB/s",
            SensorKind.Battery => v >= 0 ? text + "%" : text,
            // With their units like the rest (1.27): "50 Hz", "32 dBA", "18 ms".
            SensorKind.Frequency => text + " Hz",
            SensorKind.Noise => text + " dBA",
            SensorKind.Latency or SensorKind.Delay => text + " ms",
            _ => text,
        };
    }

    /// <summary>
    /// A speed as the taskbar shows it, its unit stepping up by itself: "850 KB/s", "12 MB/s", "1.2 GB/s" (as Windows counts
    /// them, 1 MB = 1,024 KB), or in bits as internet plans say them (<paramref name="bits"/>): "850 Kbps", "99 Mbps".
    /// Under 10 with one decimal ("4.5 MB/s"), so the room for it stays about the same.
    /// </summary>
    public static string StripSpeed(double? bytesPerSec, bool bits)
    {
        if (bytesPerSec is not double v || !double.IsFinite(v)) return "–";
        v = Math.Max(0, v);
        string Num(double x) => (x < 10 ? x.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
            : Math.Round(x).ToString("0", System.Globalization.CultureInfo.InvariantCulture));
        if (bits)
        {
            double b = v * 8;
            return b >= 1e9 ? Num(b / 1e9) + " Gbps" : b >= 1e6 ? Num(b / 1e6) + " Mbps" : Num(b / 1e3) + " Kbps";
        }
        return v >= 1L << 30 ? Num(v / (1L << 30)) + " GB/s" : v >= 1L << 20 ? Num(v / (1L << 20)) + " MB/s" : Num(v / 1024) + " KB/s";
    }

    /// <summary>
    /// A battery level kept as a reading, for a device that reports no percent (an Xbox controller): below 0, so it
    /// can never be taken for one. Empty -1, Low -2, Medium -3, Full -4.
    /// </summary>
    public static double BatteryLevelValue(int level) => -1 - Math.Clamp(level, 0, 3);

    /// <summary>The word for a level kept by <see cref="BatteryLevelValue"/>; null for a percent.</summary>
    public static string? BatteryWord(double value) => value >= 0 ? null : Math.Round(-value) switch
    {
        1 => Lang.C("battery", "Empty"),
        2 => Lang.C("battery", "Low"),
        3 => Lang.C("battery", "Medium"),
        _ => Lang.C("battery", "Full"),
    };

    /// <summary>
    /// How a battery reading is doing: 2 above 15% (or Medium, Full), 1 at 15% or less (or Low), 0 at 5% or less (or
    /// Empty). Shared by the taskbar's colours, All sensors and the alert.
    /// </summary>
    public static int BatteryState(double value) => value < 0
        ? Math.Round(-value) switch { 1 => 0, 2 => 1, _ => 2 }
        : value <= 5 ? 0 : value <= 15 ? 1 : 2;

    public static string TypeLabel(SensorKind kind) => kind switch
    {
        SensorKind.Temperature => Lang.T("TEMPERATURE"),
        SensorKind.Voltage => Lang.T("VOLTAGE"),
        SensorKind.Current => Lang.T("CURRENT"),
        SensorKind.Control => Lang.T("FAN CONTROL"),
        SensorKind.Data or SensorKind.SmallData => Lang.T("DATA"),
        SensorKind.Throughput => Lang.T("THROUGHPUT"),
        SensorKind.Factor => Lang.T("OTHER"),
        SensorKind.Power => Lang.T("POWER"),
        SensorKind.Clock => Lang.T("CLOCK"),
        SensorKind.Load => Lang.T("LOAD"),
        SensorKind.Fan => Lang.T("FAN"),
        SensorKind.Flow => Lang.T("FLOW"),
        SensorKind.Level => Lang.T("LEVEL"),
        SensorKind.Battery => Lang.T("BATTERY"),
        SensorKind.Frequency => Lang.T("FREQUENCY"),
        SensorKind.Energy => Lang.T("ENERGY"),
        SensorKind.Noise => Lang.T("NOISE"),
        SensorKind.Humidity => Lang.T("HUMIDITY"),
        SensorKind.Timing => Lang.T("TIMING"),
        SensorKind.FrameRate => Lang.T("FPS"),
        SensorKind.Latency => Lang.T("PING"),
        SensorKind.Delay => Lang.T("DRIVER DELAY"),
        _ => kind.ToString().ToUpperInvariant(),
    };

    /// <summary>"4h 05m", "45m", "30s".</summary>
    /// <summary>
    /// A length told to the second under an hour ("7m 38s", "40s"), as <see cref="Duration"/> past it ("1h 05m"): for
    /// what's measured to the second, like how long the internet was down, where "7m" would round a real figure away.
    /// </summary>
    public static string DurationExact(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) seconds = 0;
        var t = TimeSpan.FromSeconds(Math.Round(seconds));
        if (t.TotalHours >= 1) return Duration(seconds);
        return t.TotalMinutes >= 1 ? Lang.T($"{t.Minutes}m {t.Seconds:00}s") : Lang.T($"{t.Seconds}s");
    }

    /// <summary>A duration where there's no room for both: "3h", "45m" (the nearest hour from one up).</summary>
    public static string DurationShort(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) seconds = 0;
        int hours = (int)Math.Round(seconds / 3600), minutes = (int)Math.Round(seconds / 60);
        return minutes >= 60 ? Lang.T($"{Math.Max(1, hours)}h") : Lang.T($"{minutes}m");
    }

    public static string Duration(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) seconds = 0;
        var t = TimeSpan.FromSeconds(seconds);
        int hours = (int)t.TotalHours, minutes = t.Minutes, secs = t.Seconds;
        if (t.TotalHours >= 1) return Lang.T($"{hours}h {minutes:00}m");
        if (t.TotalMinutes >= 1) return Lang.T($"{minutes}m");
        return Lang.T($"{secs}s");
    }

    public static string Bytes(double bytes) => bytes switch
    {
        >= 1L << 40 => $"{bytes / (1L << 40):0.00} TB",
        >= 1L << 30 => $"{bytes / (1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (1L << 20):0} MB",
        >= 1L << 10 => $"{bytes / (1L << 10):0} KB",
        _ => $"{bytes:0} B",
    };

    /// <summary>A drive's size or what it has written, the way drives are sold and report it (1 GB = 1,000,000,000 bytes): "480 GB", "9.8 TB".</summary>
    public static string DiskBytes(double bytes) => bytes switch
    {
        >= 1e12 => $"{bytes / 1e12:0.#} TB",
        >= 100e9 => $"{bytes / 1e9:0} GB",
        >= 1e9 => $"{bytes / 1e9:0.#} GB",
        >= 1e6 => $"{bytes / 1e6:0} MB",
        _ => $"{bytes / 1e3:0} KB",
    };

    public static string Megabytes(double mb) => mb >= 1024 ? $"{mb / 1024:0.0} GB" : $"{mb:0} MB";

    /// <summary>An app's share of the CPU, as the Processes page writes it: "0%", "3.4%", "12%".</summary>
    public static string AppCpu(double cpu) => cpu < 0.05 ? "0%" : cpu < 10 ? $"{cpu:0.0}%" : $"{cpu:0}%";

    private static string Rate(double bytesPerSec) => Bytes(bytesPerSec) + "/s";

    /// <summary>
    /// Data moved, as Windows counts it (1 GB = 1,024 MB): "640 MB", "3.4 GB", "118 GB" (a decimal only where it says
    /// something), "1.25 TB".
    /// </summary>
    public static string Data(double bytes) => bytes switch
    {
        >= 1L << 40 => $"{bytes / (1L << 40):0.00} TB",
        >= 10L << 30 => $"{bytes / (1L << 30):0} GB",
        >= 1L << 30 => $"{bytes / (1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (1L << 20):0} MB",
        >= 1L << 10 => $"{bytes / (1L << 10):0} KB",
        _ => $"{bytes:0} B",
    };

    /// <summary>A speed in bytes a second: "11.8 MB/s", "312 KB/s".</summary>
    public static string Speed(double bytesPerSec) => bytesPerSec switch
    {
        >= 1L << 30 => $"{bytesPerSec / (1L << 30):0.0} GB/s",
        >= 1L << 20 => $"{bytesPerSec / (1L << 20):0.0} MB/s",
        >= 1L << 10 => $"{bytesPerSec / (1L << 10):0} KB/s",
        _ => $"{bytesPerSec:0} B/s",
    };

    /// <summary>A speed as internet plans state it, in megabits a second: "99 Mbps", "1.2 Gbps".</summary>
    public static string Mbps(double bytesPerSec)
    {
        double mbps = bytesPerSec * 8 / 1_000_000;
        return mbps >= 1000 ? $"{mbps / 1000:0.0} Gbps" : mbps >= 10 ? $"{mbps:0} Mbps" : $"{mbps:0.0} Mbps";
    }

    /// <summary>A temperature difference in the user's unit, rounded ("5°"), its sign dropped.</summary>
    public static string Degrees(double celsiusDiff) => $"{Math.Round(Math.Abs(celsiusDiff) * (Fahrenheit ? 9.0 / 5 : 1)):0}°";

    /// <summary>The difference between two temperatures as they're shown (each rounded), so "3° hotter (63° vs 60°)" adds up.</summary>
    public static string ShownDiff(double a, double b)
    {
        static double Shown(double c) => Math.Round(Fahrenheit ? c * 9 / 5 + 32 : c);
        return $"{Math.Abs(Shown(a) - Shown(b)):0}°";
    }
}
