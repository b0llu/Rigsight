using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Rigsight.Core.CloseUps;
using Rigsight.Core.Data;
using Rigsight.Core.Drivers;
using Rigsight.Core.Games;
using Rigsight.Core.Reports;
using Rigsight.Core.Rewind;
using Rigsight.Core.Settings;
using Rigsight.Core.Stability;
using Rigsight.Core.Startup;

namespace Rigsight.Core.Ai;

/// <summary>
/// The look-ups for the pages that had none: Home (today), All sensors (every reading now), Rewind and the person's own
/// dashboards. Each says what its page says, built from the same Core sources the page uses, and leaves out what
/// Settings › Ask RigSight says not to send. Readings the app holds live (sensors, drive health) come through hooks the
/// app sets; without them the last recorded minute stands in, with how old it is.
/// </summary>
public sealed partial class AiTools
{
    /// <summary>Every reading right now, as the app's All sensors page has them (AiLiveReadings in the app). Null: tests, or no app.</summary>
    public Func<string>? SensorsNow { get; set; }

    /// <summary>Each drive's health right now (SMART status, an SSD's life left), from the app. Null: not known here.</summary>
    public Func<string>? DrivesNow { get; set; }

    /// <summary>
    /// RivaTuner Statistics Server as the agent last said ("missing", "install-failed", "installing", "stopped", "running"),
    /// from the app: why a game has no frame rate. Null: not known here.
    /// </summary>
    public Func<string?>? RivaTuner { get; set; }

    /// <summary>
    /// What the last scan of a drive found (its biggest folders, its biggest files by kind, and the space that could be
    /// freed on it), from the app's Storage scanner, for a drive letter; null when it hasn't been scanned.
    /// </summary>
    public Func<string, string?>? DriveScan { get; set; }

    /// <summary>
    /// For a drive not scanned: the Storage page's "Space you could free" cards for it all the same, from the app; null when
    /// it lists none, or not known here.
    /// </summary>
    public Func<string, string?>? DriveCleanup { get; set; }

    /// <summary>A sensor's name as the app shows it, from its identifier (null: not known here, the identifier stands in).</summary>
    public Func<string, string?>? SensorName { get; set; }

    private static IEnumerable<JsonObject> PageDefinitions() =>
    [
        Def("get_today", "What RigSight's Home page shows for today so far: PC health against this PC's usual (temperatures, fans, problems in the last 7 days, drives), and today's report (time on, peaks, what stood out, apps used).", new JsonObject()),
        Def("get_sensors_now", "Every sensor reading right now, grouped by part: temperatures, loads, clocks, power, voltages, fan speeds, memory, drives. A moment, looked at again each time.", new JsonObject()),
        Def("get_rewind", "RigSight's Rewind for a month or a year: time on and in use, busiest day, top apps and games, longest play, hottest moments, new driver, apps installed, internet used, crashes and shut-offs.", new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["period"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("month", "year"), ["description"] = "month or year." },
                ["when"] = new JsonObject { ["type"] = "string", ["description"] = "yyyy-MM for a month, yyyy for a year. Leave out for last month, or this year so far." },
            },
            ["required"] = new JsonArray("period"),
        }),
        Def("get_drive_scan", "What is using the space on one drive, from RigSight's scan of it: the biggest folders, the biggest files by kind and folder, and the space that could be freed there as the Storage page's cards show it (temporary files, caches, old downloads, big files unchanged for a year, the Recycle Bin). Without a scan it says so and still gives the cards the page shows, and the answer offers [do: scan <letter>].", new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["drive"] = new JsonObject { ["type"] = "string", ["description"] = "The drive's letter, like \"C\" or \"E\"." } },
            ["required"] = new JsonArray("drive"),
        }),
        Def("get_widgets", "The Widgets page: the desktop widgets that are on, with their readings, the ones that are off, the built-in kinds, and every reading a widget can show. For suggesting widgets: suggest only from these.", new JsonObject()),
        Def("get_overlay", "The Overlay page: the in-game overlay, on or off, its shortcut and the readings it shows, and every reading it can show. For suggesting overlay readings: suggest only from these.", new JsonObject()),
        Def("get_taskbar", "The Taskbar page: the readings shown beside the clock, and every reading that can be added there. For suggesting taskbar readings: suggest only from these.", new JsonObject()),
        Def("get_dashboard", "The dashboards the person made from tiles. Without a name: their names, what tiles each has, and every tile a dashboard can have. With a name: what each of its tiles shows right now, and every tile that could be added.", new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["name"] = new JsonObject { ["type"] = "string", ["description"] = "The dashboard's name as the list gives it." } },
        }),
        Def("get_startup", "The Start-up page for a period: each start of the PC (full start, Fast Startup or waking from hibernation) with how long it took against this PC's usual, split into before Windows (the firmware, BIOS or UEFI), Windows starting and getting ready after sign-in; whether it was a restart after an update; each app launched as it started with how long it took against its own usual; what Windows itself named as slower than usual; what changed since the start before; and the programs that start with Windows. Look it up for slow starts, a long BIOS time or slow start-up apps.", Dates()),
        Def("get_power", "The Power page for a period: the energy the CPU and GPU used (kWh) against the period before, the share that went with games, how each part ran (average, in games, at low activity and highest watts, clock, time at heavy load), and the apps in front with the energy in their time. Only the CPU's and GPU's own power readings; the rest of the PC isn't measured.", Dates()),
        Def("get_latency", "The Latency page for a period: how long drivers kept a CPU core busy at a time (DPCs and interrupts), the longest delay with whose and when, how often delays went over 1 ms, each driver with its longest delay against its usual, how long apps waited to run once woken, when Windows dropped readings, and the game plays where a driver stood out at the stutters. Look it up for stutters, crackling sound, a jumpy pointer or hitches.", Dates()),
        Def("get_close_ups", "The Close-ups page: the close-ups the person recorded (a game's frames, or the whole PC), each with its slow frames and where their extra time went (the game's own work on the CPU, waiting for the GPU, a free core, the drive or a driver), the frame rate, Windows' drivers seen with long delays, and for the whole PC its sound dropouts, long driver delays and moments the person marked. Without from and to: the newest ones.", new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["from"] = new JsonObject { ["type"] = "string", ["description"] = "First day, yyyy-MM-dd (leave out for the newest)." },
                ["to"] = new JsonObject { ["type"] = "string", ["description"] = "Last day included, yyyy-MM-dd." },
            },
        }),
    ];

    private string? RunPages(string name, JsonObject args) => name switch
    {
        "get_today" => WithDb(Today),
        "get_sensors_now" => SensorsText(),
        "get_rewind" => WithDb(db => RewindText(db, AiArgs.Text(args["period"]) ?? "month", AiArgs.Text(args["when"]))),
        "get_dashboard" => AiArgs.Text(args["name"]) is { Length: > 0 } dash ? DashboardText(dash) : DashboardList(),
        "get_drive_scan" => DriveScanText(AiArgs.Text(args["drive"])),
        "get_widgets" => WidgetsText(),
        "get_overlay" => OverlayText(),
        "get_taskbar" => TaskbarText(),
        "get_startup" => WithDb(db => StartupText(db, Day(args, "from"), Day(args, "to"))),
        "get_power" => WithDb(db => NotRecorded(db, Day(args, "from"), Day(args, "to")) + PowerText(db, Day(args, "from"), Day(args, "to"))),
        "get_latency" => WithDb(db => NotRecorded(db, Day(args, "from"), Day(args, "to")) + LatencyText(db, Day(args, "from"), Day(args, "to"))),
        "get_close_ups" => args["from"] is null && args["to"] is null ? CloseUpsText(null)
            : CloseUpsText((Day(args, args["from"] is null ? "to" : "from"), Day(args, args["to"] is null ? "from" : "to"))),
        _ => null,
    };

    // ── Widgets, the overlay, the taskbar ────────────────────────────────

    /// <summary>
    /// A reading by its name: one of RigSight's own, or a sensor ("sensor:&lt;id&gt;" on a widget, the bare id on the
    /// taskbar) by the name the app shows it under.
    /// </summary>
    private string ReadingName(string id) =>
        Enum.TryParse<OverlayMetric>(id, out var m) && Enum.IsDefined(m) ? WidgetCatalog.MetricName(m)
        : id.StartsWith(WidgetCatalog.SensorPrefix, StringComparison.Ordinal) ? SensorName?.Invoke(id[WidgetCatalog.SensorPrefix.Length..]) ?? id[WidgetCatalog.SensorPrefix.Length..]
        : SensorName?.Invoke(id) ?? id;

    // What each place can show (2026-10-26: the taskbar question was offered "1% low", which the taskbar can't show): the
    // overlay its own readings, not the widgets-only ones after Clock; the taskbar the readings it shows as a sensor.
    private static readonly OverlayMetric[] OverlayReadings = [.. Enum.GetValues<OverlayMetric>().Where(m => m <= OverlayMetric.Clock)];
    private static readonly OverlayMetric[] TaskbarReadings =
    [
        OverlayMetric.CpuTemp, OverlayMetric.CpuLoad, OverlayMetric.CpuClock, OverlayMetric.CpuPower, OverlayMetric.GpuTemp, OverlayMetric.GpuHotSpot,
        OverlayMetric.GpuLoad, OverlayMetric.GpuClock, OverlayMetric.GpuPower, OverlayMetric.GpuMemory, OverlayMetric.Ram,
    ];

    /// <summary>The readings a place can show, and whether RivaTuner (which the frame readings need) is running.</summary>
    private string Pickable(IEnumerable<OverlayMetric> readings)
    {
        var sb = new StringBuilder();
        sb.AppendLine("READINGS THAT CAN BE PICKED HERE (no others): " + string.Join(", ", readings.Select(m =>
            WidgetCatalog.MetricName(m) + (m is OverlayMetric.Fps or OverlayMetric.FrameTime or OverlayMetric.OnePercentLow ? " (needs RivaTuner)" : ""))) + ", and any sensor by its name (get_sensors_now has every one).");
        if (readings.Any(m => m is OverlayMetric.Fps or OverlayMetric.FrameTime or OverlayMetric.OnePercentLow) && RivaTuner?.Invoke() is { } rtss)
            sb.AppendLine($"RivaTuner, which the frame readings need: {rtss}.");
        return sb.ToString();
    }

    // The Widgets, Overlay and Taskbar pages, said as the pages set them (2026-10-26: those pages' AI buttons had no
    // look-up, so a suggestion could name a reading RigSight doesn't have, or one already on). Suggest only from these.
    private string WidgetsText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("The desktop widgets, as the Widgets page sets them (each turned on there, moved anywhere, its readings changed). Suggest only from these, by these names, and say when one is already on.");
        var on = settings.Widgets.Where(w => w.Enabled).ToList();
        sb.AppendLine(on.Count == 0 ? "On: none." : "On: " + string.Join("; ", on.Select(w => $"{WidgetCatalog.Title(w)} ({string.Join(", ", WidgetCatalog.ItemsOf(w).Select(i => ReadingName(i.Id)))})")) + ".");
        var off = settings.Widgets.Where(w => !w.Enabled).Select(WidgetCatalog.Title).ToList();
        if (off.Count > 0) sb.AppendLine("Off: " + string.Join(", ", off) + ".");
        sb.AppendLine("Built in: " + string.Join("; ", WidgetCatalog.Listed.Select(st => $"{WidgetCatalog.Title(st)}, {WidgetCatalog.Description(st).TrimEnd('.')}")) + ".");
        sb.AppendLine($"One of their own (Create widget): a {string.Join(", ", WidgetCatalog.CustomLayouts.Select(WidgetCatalog.LayoutName))} with any readings below.");
        sb.Append(Pickable(Enum.GetValues<OverlayMetric>()));
        return sb.ToString();
    }

    private string OverlayText()
    {
        var o = settings.Overlay;
        var sb = new StringBuilder();
        sb.AppendLine("The in-game overlay, as the Overlay page sets it. Suggest only from these, by these names, and say when one is already shown.");
        sb.AppendLine(o.Enabled ? $"On: shown and hidden in a game with {o.Hotkey}." : "Off.");
        sb.AppendLine("Shows: " + string.Join(", ", o.Metrics.Select(WidgetCatalog.MetricName))
            + (o.Sensors.Count > 0 ? "; and the sensors " + string.Join(", ", o.Sensors.Select(x => x.Label ?? ReadingName(x.Id))) : "") + ".");
        sb.Append(Pickable(OverlayReadings));
        return sb.ToString();
    }

    private string TaskbarText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("The readings beside the clock, as the Taskbar page sets them. Suggest only from these, by these names, and say when one is already there.");
        sb.AppendLine(settings.TraySensors.Count == 0 ? "Shown: none." : "Shown: " + string.Join(", ", settings.TraySensors.Select(ReadingName)) + ".");
        sb.Append(Pickable(TaskbarReadings));
        return sb.ToString();
    }

    /// <summary>The last scan of a drive, or how to get one (the button the answer may offer).</summary>
    private string DriveScanText(string? drive)
    {
        if (drive is null || Regex.Match(drive, @"^\s*([A-Za-z])") is not { Success: true } m) return "Name a drive by its letter, like \"C\".";
        string letter = m.Groups[1].Value.ToUpperInvariant();
        if (DriveScan?.Invoke(letter) is { Length: > 0 } scan) return scan;
        string notScanned = $"{letter}: hasn't been scanned, so what fills it isn't known yet. Offer the button [do: scan {letter}]: pressed, RigSight scans the drive (a minute or two) and asks again by itself with what it found.";
        // The Storage page's cards for a drive it hasn't scanned (the system drive's temporary files, caches, old
        // downloads): "I can't confirm the 4.2 GB figure" was said of one (audit Q076, 2026-11-17).
        return DriveCleanup?.Invoke(letter) is { Length: > 0 } free
            ? notScanned + Environment.NewLine + free.TrimEnd() + Environment.NewLine + "The scan adds the big files on it unchanged for a year, which need one."
            : notScanned;
    }

    // ── Home: today ──────────────────────────────────────────────────────
    private string Today(RigsightDb db)
    {
        var now = DateTime.Now;
        var day = now.Date;
        var sb = new StringBuilder();
        sb.AppendLine($"Today so far, {now.ToString("dddd d MMMM yyyy, h:mm tt", CultureInfo.InvariantCulture)}, as RigSight's Home page shows it.");

        var report = BuildReport(db, day, day);
        Trim(report);
        // Recording began inside the 7 days Home reads (a new install): said first, so "no problems in the last 7 days"
        // and "as usual" aren't read as a week of history (2 minutes of it, live answer 5 Nov 2026).
        string? began = Began(db, day.AddDays(-6), now, report.Usual);
        if (began is not null) sb.AppendLine(began);
        // Before Windows' logs are first read, "no problems" would only be RigSight's few minutes: not said.
        bool unread = began is not null && db.GetMeta(RigsightDb.CrashScannedKey) is null;
        // As Home reads them: the PC's own problems in the last 7 days, shut-offs that look like the power apart.
        var problems = new List<CrashKind>();
        int mains = 0, mainsLikely = 0;
        if (On(Switch.Crashes))
        {
            var crashes = db.GetCrashes(TimeUtil.ToUnix(day.AddDays(-6)), TimeUtil.ToUnix(now.AddDays(1))).Where(e => !settings.IsCrashMuted(e.AppExe)).ToList();
            var found = CrashCases.Of(db, crashes, settings);
            problems = [.. crashes.Where(e => PcUsual.CountsAsPcProblem(e, found.GetValueOrDefault(e.Id))).Select(e => e.Kind)];
            mains = crashes.Count(e => PcUsual.LooksLikePower(e, found.GetValueOrDefault(e.Id)));
            mainsLikely = crashes.Count(e => PcUsual.ShutOffOf(e, found.GetValueOrDefault(e.Id)) == ShutOff.PowerLikely);
        }
        var health = UsualLines.Health(report, problems, mains, mainsLikely)
            .Where(i => On(Switch.Heat) || !i.Key.Contains("heat") && !i.Key.Contains("temps") && !i.Key.StartsWith("fan"))
            .Where(i => On(Switch.Crashes) || i.Key is not ("no-problems" or "pc-problems" or "usual-problems" or "usual-power" or "power-cuts"))
            .Where(i => !unread || i.Key != "no-problems")
            .ToList();
        if (health.Count > 0)
        {
            sb.AppendLine("PC health (against this PC's usual):");
            foreach (var i in health) sb.AppendLine($"  {i.Text}");
        }
        if (On(Switch.Memory))
        {
            string? drives = DrivesNow?.Invoke();
            if (!string.IsNullOrWhiteSpace(drives)) sb.AppendLine("Drives right now:" + Environment.NewLine + drives.TrimEnd());
            else if (Fullest(db) is { } full) sb.AppendLine($"Fullest drive (daily record): {full}. Drive health isn't known here; get_storage has the drives.");
        }
        sb.AppendLine();
        sb.Append(Report(db, day, day, began: false));
        return sb.ToString();
    }

    /// <summary>
    /// When recording began after <paramref name="from"/>: when it began, how much history there is, whether this PC
    /// has a usual yet, and where the crash records come from (Windows' own logs, read back 90 days when RigSight first
    /// starts). Null when the records reach back to <paramref name="from"/>.
    /// </summary>
    internal static string? Began(RigsightDb db, DateTime from, DateTime to, Reports.PcUsual? usual)
    {
        if (db.FirstDataTime() is not long data) return "NO HISTORY YET: RigSight hasn't recorded anything on this PC so far, so there's no history and no usual to compare with. Say so; don't call anything usual or normal for this PC.";
        // The first minute, when it's in the first hour of the app totals (those are by the hour; minutes are kept for less time).
        long first = db.FirstMinuteTime() is long m && m - data < 3600 ? m : data;
        var at = TimeUtil.FromUnix(first);
        if (at <= from) return null;
        var now = to > DateTime.Now ? DateTime.Now : to;
        string when = at.Date == DateTime.Today ? $"today at {at:h:mm tt}" : $"on {at:ddd d MMM yyyy} at {at:h:mm tt}";
        if (now <= at) return $"RECORDING BEGAN {when}, after this period: nothing was recorded in it, so say that rather than that nothing happened.";
        bool hasUsual = usual is { } u && (u.HasHeat || u.Fans.Count > 0 || u.Problems is not null);
        string compare = hasUsual
            ? $"This PC's usual is from only {Math.Max(1, (int)Math.Round((now.Date - at.Date).TotalDays))} days before today: say so when calling something usual."
            : "There's no usual for this PC to compare with yet: don't call temperatures, fans or problems usual or normal for this PC, and say how long it has been recording.";
        string crashes = db.GetMeta(RigsightDb.CrashScannedKey) is null
            ? " Windows' own crash records haven't been read yet, so problems from before now aren't known."
            : " Crashes, freezes and shut-offs come from Windows' own records, which reach back before recording began.";
        var held = now - at;
        string history = held.TotalDays >= 2 ? $"{(int)held.TotalDays} days" : Units.Duration(held.TotalSeconds);
        return $"RECORDING BEGAN {when}, so there's {history} of history; nothing was recorded before. {compare}{crashes}";
    }

    /// <summary>
    /// For a period that starts before RigSight's own records (a year's Rewind, crashes asked for months back): when they
    /// begin, and that the crashes come from Windows' own logs, which reach further back. Null when the records cover the
    /// period. Both dates were right when an answer said the history starts on 23 Sep while the crashes went back to 26 Jun
    /// (real PC, 26 Oct 2026); no look-up said why they differ, so it read as a mistake.
    /// </summary>
    internal static string? RecordsFrom(RigsightDb db, DateTime from)
    {
        if (db.FirstDataTime() is not long data) return null;
        // The first minute, when it's in the first hour of the app totals (as Began reads it).
        var at = TimeUtil.FromUnix(db.FirstMinuteTime() is long m && m - data < 3600 ? m : data);
        if (at <= from) return null;
        string back = db.FirstCrashTime() is long c && TimeUtil.FromUnix(c) < at ? $", which on this PC go back to {TimeUtil.FromUnix(c):d MMM yyyy}" : "";
        return $"RECORDS: RigSight's own records (time on, apps, games, temperatures, internet) begin {at:d MMM yyyy}, so they cover only part of this period. "
            + $"Crashes, freezes and shut-offs come from Windows' own logs{back}. Say which records a figure comes from, and never call one date the start of the other's records.";
    }

    /// <summary>"C: 81% full", the fullest drive by the last daily record, or null when none is recorded.</summary>
    private static string? Fullest(RigsightDb db)
    {
        var last = db.GetDriveDays(TimeUtil.ToUnix(DateTime.Today.AddDays(-7))).GroupBy(d => d.Drive).Select(g => g.OrderBy(d => d.Day).Last())
            .Where(d => d.TotalGb > 0).OrderByDescending(d => d.UsedGb / d.TotalGb).FirstOrDefault();
        return last is null ? null : $"{last.Drive.TrimEnd('\\')} {last.UsedGb / last.TotalGb * 100:0}% full ({Units.DataGb(last.UsedGb)} of {Units.DataGb(last.TotalGb)})";
    }

    // ── All sensors: now ─────────────────────────────────────────────────
    private string SensorsText()
    {
        if (SensorsNow?.Invoke() is { Length: > 0 } live) return live + LeftOut(Switch.Memory);
        return WithDb(LastMinute) + LeftOut(Switch.Memory);
    }

    /// <summary>Without the app's live readings: the agent's last recorded minute, saying how old it is.</summary>
    private string LastMinute(RigsightDb db)
    {
        long nowTs = TimeUtil.ToUnix(DateTime.Now);
        if (db.LastMinuteBefore(nowTs + 60) is not long ts) return "No readings: nothing has been recorded yet.";
        var m = db.GetMinutes(ts, ts + 60).FirstOrDefault();
        if (m is null) return "No readings: nothing has been recorded yet.";
        var at = TimeUtil.FromUnix(ts);
        double ago = (DateTime.Now - at).TotalMinutes;
        var sb = new StringBuilder();
        sb.AppendLine($"Live readings aren't available here, so this is the last minute recorded: {at.ToString("ddd d MMM h:mm tt", CultureInfo.InvariantCulture)} ({(ago < 2 ? "about a minute ago" : $"{ago:0} minutes ago")}).");
        sb.AppendLine($"  CPU: {T(m.CpuTemp)} (up to {T(m.CpuTempMax)}), {Pct(m.CpuLoad)} busy" + (m.CpuClock is double cc ? $", {cc:0} MHz" : "") + (m.CpuPower is double cp ? $", {cp:0} W" : ""));
        sb.AppendLine($"  GPU: {T(m.GpuTemp)} (up to {T(m.GpuTempMax)}), {Pct(m.GpuLoad)} busy" + (m.GpuClock is double gc ? $", {gc:0} MHz" : "") + (m.GpuPower is double gp ? $", {gp:0} W" : "")
            + (m.GpuHotMax is double h ? $", hot spot up to {h:0} °C" : "") + (m.GpuMemMax is double mj ? $", memory up to {mj:0} °C" : ""));
        if (On(Switch.Memory) && m.RamUsed is double ram) sb.AppendLine($"  Memory: {ram:0.0} GB in use");
        var fans = db.GetFans().ToDictionary(f => f.Id);
        var speeds = db.GetFanMinutes(ts, ts + 60).Select(f => fans.TryGetValue(f.Fan, out var fan) ? $"{fan.Name} {f.RpmAvg} rpm" : null).OfType<string>().ToList();
        if (speeds.Count > 0) sb.AppendLine("  Fans: " + string.Join(", ", speeds));
        return sb.ToString();
    }

    // ── Rewind ───────────────────────────────────────────────────────────
    private string RewindText(RigsightDb db, string period, string? when)
    {
        bool year = period.Equals("year", StringComparison.OrdinalIgnoreCase);
        if (!year && !period.Equals("month", StringComparison.OrdinalIgnoreCase)) throw new FormatException("'period' must be month or year.");
        var today = DateTime.Today;
        DateTime from;
        if (string.IsNullOrWhiteSpace(when)) from = year ? new DateTime(today.Year, 1, 1) : new DateTime(today.Year, today.Month, 1).AddMonths(-1);
        else if (year && DateTime.TryParseExact(when, "yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var y)) from = y;
        else if (!year && DateTime.TryParseExact(when, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var mo)) from = mo;
        else throw new FormatException(year ? "'when' must be a year like 2026." : "'when' must be a month like 2026-09.");
        if (from > today) return $"{Said(from, year)} hasn't started yet.";
        var to = year ? from.AddYears(1) : from.AddMonths(1);
        if (to > today.AddDays(1)) to = today.AddDays(1);
        var f = RewindBuilder.Build(db, year ? RewindKind.Year : RewindKind.Month, from, to, settings, DateTime.Now);
        if (f.OnSec <= 0 && f.DaysOn == 0) return $"Nothing was recorded in {Said(from, year)}.";

        var sb = new StringBuilder();
        bool soFar = to <= (year ? from.AddYears(1) : from.AddMonths(1)).AddDays(-1);
        sb.AppendLine($"Rewind of {Said(from, year)}{(soFar ? " so far" : "")} ({f.Days} days):");
        if (RecordsFrom(db, from) is { } records) sb.AppendLine("  " + records);
        if (f.Time && On(Switch.Usage))
        {
            sb.AppendLine($"  On {Units.Duration(f.OnSec)}, in use {Units.Duration(f.ActiveSec)}, on {f.DaysOn} of {f.Days} days.");
            if (f.BusiestDay is { } busy) sb.AppendLine($"  Busiest day: {busy.ToString("ddd d MMM", CultureInfo.InvariantCulture)}, {Units.Duration(f.BusiestDaySec)} in use.");
        }
        if (f.Time && On(Switch.Apps) && f.TopApps.Count > 0)
            sb.AppendLine("  Top apps: " + string.Join(", ", f.TopApps.Take(5).Select(a => $"{a.Name} {Units.Duration(a.Value)}")) + ".");
        if (f.Games && On(Switch.Apps) && f.GameCount > 0)
        {
            sb.AppendLine($"  Games: {Units.Duration(f.GamingSec)} over {f.Plays} plays of {f.GameCount} games; most played: " + string.Join(", ", f.TopGames.Take(5).Select(g => $"{g.Name} {Units.Duration(g.Value)}")) + ".");
            if (f.LongestGame is { } longest && f.LongestStart is { } ls)
                sb.AppendLine($"  Longest play: {longest.Name}, {Units.Duration(longest.Value)}, from {ls.ToString("ddd d MMM h:mm tt", CultureInfo.InvariantCulture)}.");
            if (f.NightShare > 0) sb.AppendLine($"  {f.NightShare * 100:0}% of play was at night.");
        }
        if (f.Heat && On(Switch.Heat))
        {
            void Hot(string part, RewindHeat? h)
            {
                if (h is null) return;
                string app = h.App is { Length: > 0 } a && On(Switch.Apps) ? $", with {a} {(h.InGame ? "being played" : "working it hardest")}" : "";
                sb.AppendLine($"  Hottest {part}: {h.Value:0} °C on {h.At.ToString("ddd d MMM h:mm tt", CultureInfo.InvariantCulture)}{app}.");
            }
            Hot("CPU", f.CpuHot);
            Hot("GPU", f.GpuHot);
            Hot("GPU hot spot", f.HotSpot);
        }
        if (f.Changes && On(Switch.Changes))
        {
            if (f.NewDriver is { Length: > 0 } driver) sb.AppendLine($"  New graphics driver: {driver}" + (f.NewDriverAt is { } d ? $" on {d.ToString("d MMM", CultureInfo.InvariantCulture)}." : "."));
            if (f.Installed + f.Updated + f.Removed > 0) sb.AppendLine($"  Apps: {f.Installed} installed, {f.Updated} updated, {f.Removed} removed.");
        }
        if (f.Internet && On(Switch.Network) && f.Down + f.Up > 0)
            sb.AppendLine($"  Internet: {Units.Data(f.Down)} down, {Units.Data(f.Up)} up" + (On(Switch.Apps) && f.TopInternet.Count > 0 ? "; most: " + string.Join(", ", f.TopInternet.Take(3).Select(a => $"{a.Name} {Units.Data((long)a.Value)}")) : "") + ".");
        // Counted as the Crashes page's tiles count them, and named for it: "App crashes 79, sudden shut-offs 55" here and
        // get_crashes' 72 app crashes and 58 sudden shut-offs were told as two counts of one thing (real PC, 26 Oct 2026).
        // The first has the freezes in; the second the blue screens, without the shutdowns that didn't finish.
        if (f.Problems && On(Switch.Crashes))
            sb.AppendLine($"  App crashes and freezes together: {f.AppCrashes}. Blue screens and sudden shut-offs together: {f.ShutOffs} (shutdowns that didn't finish left out, as the Crashes page's tiles count them). "
                + "get_crashes counts each kind apart, with the shutdowns that didn't finish in its sudden shut-offs: for one kind use its numbers, and never set these two against them.");
        return sb.ToString() + LeftOut(Switch.Usage, Switch.Apps, Switch.Heat, Switch.Changes, Switch.Network, Switch.Crashes);
    }

    private static string Said(DateTime from, bool year) => from.ToString(year ? "yyyy" : "MMMM yyyy", CultureInfo.InvariantCulture);

    // ── Your dashboards ──────────────────────────────────────────────────
    private string DashboardList()
    {
        var pages = settings.CustomPages;
        var sb = new StringBuilder();
        if (pages.Count == 0) sb.AppendLine("The person hasn't made any dashboards.");
        else
        {
            sb.AppendLine($"The person's dashboards ({pages.Count}):");
            foreach (var p in pages)
                sb.AppendLine($"  {Clean(p.Name)}: " + (p.Tiles.Count == 0 ? "no tiles" : string.Join(", ", p.Tiles.Select(TileName))));
        }
        sb.Append(TilesYouCanAdd());
        return sb.ToString();
    }

    private string DashboardText(string name)
    {
        var page = settings.CustomPages.FirstOrDefault(p => string.Equals(p.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (page is null)
            return settings.CustomPages.Count == 0 ? "The person hasn't made any dashboards."
                : $"No dashboard is called \"{Clean(name)}\". The dashboards are: {string.Join(", ", settings.CustomPages.Select(p => Clean(p.Name)))}.";
        // What could be added comes with it: "what tiles would help on Gaming?" is looked up by its name (2026-11-06).
        if (page.Tiles.Count == 0) return $"The dashboard \"{Clean(page.Name)}\" has no tiles.{Environment.NewLine}{TilesYouCanAdd()}";
        var kinds = page.Tiles.Select(t => t.Kind).ToHashSet();
        var sb = new StringBuilder();
        sb.AppendLine($"The dashboard \"{Clean(page.Name)}\", its tiles top to bottom: {string.Join(", ", page.Tiles.OrderBy(t => t.Y).ThenBy(t => t.X).Select(TileName))}.");
        sb.AppendLine("What they show right now:");
        // Each kind of data once, however many tiles show it, from the look-up that page's tiles read.
        if (kinds.Overlaps(LiveKinds)) sb.AppendLine("Live readings:" + Environment.NewLine + SensorsText().TrimEnd());
        if (kinds.Overlaps(DayKinds) && (On(Switch.Heat) || On(Switch.Apps)))
            sb.AppendLine("Today:" + Environment.NewLine + WithDb(db => Report(db, DateTime.Today, DateTime.Today)).TrimEnd());
        if (kinds.Contains("yesterday") && (On(Switch.Heat) || On(Switch.Apps)))
            sb.AppendLine("Yesterday:" + Environment.NewLine + WithDb(db => Report(db, DateTime.Today.AddDays(-1), DateTime.Today.AddDays(-1))).TrimEnd());
        if (kinds.Contains("crashes")) sb.AppendLine(On(Switch.Crashes) ? WithDb(RecentCrashes) : "Crashes: left out, the user turned off sharing \"Crashes and shut-offs\".");
        if (kinds.Overlaps(NetKinds))
            sb.AppendLine(On(Switch.Network) ? "Internet today:" + Environment.NewLine + WithDb(db => Network(db, DateTime.Today, DateTime.Today)).TrimEnd()
                : "Internet: left out, the user turned off sharing \"Internet use\".");
        sb.Append(TilesYouCanAdd());
        return sb.ToString();
    }

    private static readonly HashSet<string> LiveKinds = ["cpu-gauge", "gpu-gauge", "temp-chart", "usage-chart", "fans", "drives", "top-memory", "sensor"];
    private static readonly HashSet<string> DayKinds = ["today", "most-used", "insights", "peaks"];
    private static readonly HashSet<string> NetKinds = ["net-speed", "net-now", "net-today", "net-apps", "net-chart", "net-drops"];

    /// <summary>The dashboard tile's title in English, from the one list of tiles (DashboardTiles).</summary>
    private static string TileName(TileConfig t) => t.Kind == "sensor" && DashboardTiles.All.All(d => d.Sensor != t.Sensor) ? "A sensor reading"
        : DashboardTiles.For(t.Kind, t.Sensor)?.Title ?? "A tile";

    /// <summary>Every tile a dashboard can have, by group, with what each shows: what the person can add (and the AI can suggest).</summary>
    internal static string TilesYouCanAdd()
    {
        var sb = new StringBuilder("Tiles a dashboard can have (on the dashboard: Edit, then click one in the Add tiles list on the right):" + Environment.NewLine);
        foreach (var g in DashboardTiles.All.GroupBy(d => d.Group))
            sb.AppendLine($"  {g.Key[0]}{g.Key[1..].ToLowerInvariant()}: " + string.Join("; ", g.Select(d => $"{d.Title} ({d.Description.TrimEnd('.')})")));
        sb.AppendLine("  Any other sensor can be a single-reading tile too (Add sensor, under the list).");
        return sb.ToString();
    }

    /// <summary>The Crashes tile: the last 30 days' count and the latest one.</summary>
    private string RecentCrashes(RigsightDb db)
    {
        var list = db.GetCrashes(TimeUtil.ToUnix(DateTime.Today.AddDays(-29)), TimeUtil.ToUnix(DateTime.Now.AddDays(1))).Where(e => !settings.IsCrashMuted(e.AppExe)).ToList();
        if (list.Count == 0) return "Crashes: none in the last 30 days.";
        var latest = list.MaxBy(e => e.Ts)!;
        return $"Crashes: {list.Count} in the last 30 days; the latest {TimeUtil.FromUnix(latest.Ts).ToString("ddd d MMM h:mm tt", CultureInfo.InvariantCulture)}, {CrashExplainer.Explain(latest).Title}.";
    }

    // ── Start-up, Power, Latency, Close-ups ──────────────────────────────
    // Pages that came after the look-ups (2026-12-19): asked about a 13.1 s BIOS time and slow start-up apps, RigSight AI had
    // none of the Start-up page's figures and gave general advice. Each says what its page says, from the same Core report.

    /// <summary>The programs that start with Windows now, as the Start-up page lists them. Tests set their own: the real one reads this PC's registry.</summary>
    public Func<IReadOnlyList<StartupApp>> StartupAppsNow { get; set; } = StartupApps.Now;

    /// <summary>Where close-ups are kept; null for the history's own folder. Tests set their own.</summary>
    public string? CloseUpFolder { get; set; }

    private const int MostStartsInFull = 12;

    private static string At(DateTime t) => t.ToString("ddd d MMM h:mm tt", CultureInfo.InvariantCulture);

    private (Dictionary<long, AppRow> Apps, HashSet<long> Games) AppsAndGames(RigsightDb db)
    {
        var apps = db.LoadApps().ToDictionary(a => a.Id);
        return (apps, [.. apps.Keys.Where(id => ReportBuilder.CategoryOf(apps, settings, id) == AppCategory.Game)]);
    }

    private string StartupText(RigsightDb db, DateTime from, DateTime to)
    {
        var (_, _, said) = Span(from, to);
        if (to < from) (from, to) = (to, from);
        var r = StartupReport.Build(db, from == to ? ReportRange.Day : ReportRange.Custom, from.Date, to.Date.AddDays(1), DateTime.Now);
        var sb = new StringBuilder();
        sb.AppendLine($"Starts on {said}, as RigSight's Start-up page shows them, from Windows' own record of each start. A start has three parts: before Windows "
            + "(from pressing the power button until Windows begins to load: the firmware, its BIOS or UEFI), Windows starting (until the sign-in screen is ready) "
            + "and getting ready after sign-in (until the apps that start with Windows have opened). Time spent at the sign-in screen is in none of them. "
            + "A start is only set against the usual of its own kind (full start, Fast Startup, waking from hibernation); a restart after an update isn't counted in it.");
        sb.AppendLine(r.Sentence(DateTime.Today));
        if (r.Starts.Count > 0)
        {
            sb.AppendLine($"{StartupWords.Starts(r.Starts.Count)}, {StartupWords.AfterUpdates(r.AfterUpdateCount).ToLowerInvariant()}. "
                + (r.AverageFull is double a ? $"Average full start {StartupWords.Length(a)}" : "No full start with its length on record")
                + (r.SummaryUsual is { } u ? $", against the usual {StartupWords.Range(u)}." : ". Too soon to say what's usual.")
                + (r.Longest is { Measure: double m } l ? $" Longest {StartupWords.Length(m)}, {At(l.Time)}." : "")
                + (r.AnyUsual ? $" Longer than usual: {r.LongerCount}." : ""));
            // A month of starts in full ran past 50,000 characters (this PC, 2026-12-19): the longest and the newest in full, the rest as lengths.
            var full = r.Starts.Count <= MostStartsInFull ? r.Starts
                : [.. r.Starts.Where(s => s.Measure is not null && !s.AfterUpdate).OrderByDescending(s => s.Measure).Take(MostStartsInFull / 2)
                    .Union(r.Starts.TakeLast(MostStartsInFull / 2)).OrderBy(s => s.Time)];
            sb.AppendLine(full.Count == r.Starts.Count ? "Each start, oldest first:" : $"The {full.Count} longest and newest starts, oldest first:");
            foreach (var s in full)
            {
                string length = s.Length is double len ? StartupWords.Length(len) : s.NotRecorded ? "length not on record" : $"{StartupWords.Length(s.Known)} on record";
                sb.Append($"- {StartupWords.Kind(s.Kind)}, {At(s.Time)}: {length}. {StartupWords.Verdict(s).TrimEnd('.')}.");
                var parts = Enumerable.Range(0, 3).Where(p => s.PartOf(p) is not null)
                    .Select(p => $"{StartupWords.Part(p)} {s.PartOf(p)!.Value:0.0}s" + (s.PartUsuals[p] is { } pu ? $" ({StartupWords.PartUsual(pu)})" : "")).ToList();
                if (parts.Count > 0) sb.Append(" " + string.Join(", ", parts) + ".");
                if (s.Apps.Count > 0)
                    sb.Append(" Apps launched as it started, in Windows' order (how long each took to start): " + string.Join("; ", s.Apps.Select(app =>
                        $"{app.Name} {app.Seconds:0.0}s" + (app.Usual is { } au ? $" (usual {StartupWords.AppRange(au)}{(app.Longer ? ", longer than usual" : "")})" : ""))) + ".");
                if (s.Record.Slow.Count > 0) sb.Append(" Windows named as slower than usual: " + string.Join("; ", s.Record.Slow.Select(StartupWords.Reported)) + ".");
                if (s.Changes.Count > 0) sb.Append(" Changed since the start before: " + string.Join("; ", s.Changes.Select(c => c.Title)) + ".");
                sb.AppendLine();
            }
            var rest = r.Starts.Except(full).ToList();
            if (rest.Count > 0)
                sb.AppendLine($"The other {rest.Count} starts, lengths only: " + string.Join("; ", rest.Select(s =>
                    $"{At(s.Time)} {(s.Length is double len ? StartupWords.Length(len) : "not on record")}{(s.AfterUpdate ? " (after an update)" : "")}")) + ".");
        }
        var programs = StartupAppsNow();
        if (programs.Count > 0)
        {
            var on = programs.Where(p => p.On).Select(p => p.Name).ToList();
            var off = programs.Where(p => !p.On).Select(p => p.Name).ToList();
            sb.AppendLine($"Programs that start with Windows now ({on.Count} on): {(on.Count == 0 ? "none" : string.Join(", ", on))}."
                + (off.Count > 0 ? $" Turned off: {string.Join(", ", off)}." : "")
                + " Each is switched in Task Manager's Startup apps; RigSight switches none.");
        }
        return sb.ToString();
    }

    private string PowerText(RigsightDb db, DateTime from, DateTime to)
    {
        var (_, _, said) = Span(from, to);
        if (to < from) (from, to) = (to, from);
        var (apps, games) = AppsAndGames(db);
        string Name(long id) => ReportBuilder.NameOf(apps, settings, id);
        var r = PowerReport.Build(db, from == to ? PowerPeriod.Day : PowerPeriod.Custom, from.Date, to.Date.AddDays(1), Name, games, DateTime.Now);
        if (!r.HasAny) return $"Energy on {said}: the CPU and GPU gave no power reading, so the Power page has nothing to show. Their load, clocks and temperatures are still in the other look-ups.";
        var sb = new StringBuilder();
        sb.AppendLine($"Energy on {said}, as RigSight's Power page shows it: the CPU's and GPU's own power readings added up, minute by minute. The rest of the PC and the power supply aren't measured.");
        sb.Append($"{(r.HasCpu && r.HasGpu ? "CPU and GPU" : r.HasCpu ? "CPU" : "GPU")} energy {PowerReport.Kwh(r.Wh)}");
        if (r.HasCpu && r.HasGpu) sb.Append($" (CPU {PowerReport.Kwh(r.CpuWh!.Value)}, GPU {PowerReport.Kwh(r.GpuWh!.Value)})");
        if (r.Days > 1) sb.Append($", about {PowerReport.Kwh(r.Wh / r.Days)} a day");
        sb.AppendLine(".");
        if (!r.HasGpu) sb.AppendLine("The GPU gives no power reading here, so only the CPU is counted.");
        else if (!r.HasCpu) sb.AppendLine("The CPU gives no power reading here (on a standard account it needs admin rights), so only the GPU is counted.");
        foreach (var line in r.Period == PowerPeriod.Day ? new[] { r.Change, r.Reason } : [r.EnergyChange, r.GamesChange])
            if (line.Length > 0) sb.AppendLine(line);
        if (r.Parts.GameMinutes > 0 && r.Wh > 0) sb.AppendLine($"Games {r.GamesPercent}% of it, everything else {100 - r.GamesPercent}%.");
        if (r.GameLine is { Length: > 0 } game) sb.AppendLine(game);
        if (r.Parts.BatteryMinutes > 0) sb.AppendLine($"On battery for {Units.Duration(r.Parts.BatteryMinutes * 60.0)} of it.");
        string Ran(string part, PowerPart p, string clock) =>
            $"{part}: average {PowerReport.Watts(p.Average)}, in games {PowerReport.Watts(p.InGames)}, at low activity {PowerReport.Watts(p.AtRest)}, "
            + $"highest minute {PowerReport.Watts(p.Highest)}, {clock} {PowerReport.Clock(p.Clock)}, time at heavy load {PowerReport.Heavy(p.HeavyMinutes)}.";
        if (r.HasCpu) sb.AppendLine(Ran("CPU", r.Parts.Cpu, "average clock"));
        if (r.HasGpu) sb.AppendLine(Ran("GPU", r.Parts.Gpu, "clock in games"));
        var front = r.Apps.Where(a => a.Wh >= 5 && Name(a.App).Length > 0).Take(15).ToList();
        if (front.Count > 0)
            sb.AppendLine("Apps in front, the most energy first (the CPU and GPU's energy in the time each was in front, anything else running then included): "
                + string.Join("; ", front.Select(a => $"{Name(a.App)} {PowerReport.Kwh(a.Wh)} in {Units.Duration(a.Minutes * 60.0)} {(a.IsGame ? "played" : "in front")}")) + ".");
        return sb.ToString();
    }

    private string LatencyText(RigsightDb db, DateTime from, DateTime to)
    {
        var (f, t, said) = Span(from, to);
        if (to < from) (from, to) = (to, from);
        var (apps, games) = AppsAndGames(db);
        var r = LatencyReport.Read(db, from.Date, to.Date.AddDays(1), LatencyFilter.All, games);
        if (!r.HasDrivers) return $"Driver delays on {said}: none recorded. RigSight records them only while its agent runs with admin rights.";
        var sb = new StringBuilder();
        sb.AppendLine($"Driver delays on {said}, as RigSight's Latency page shows them: how long each driver kept a CPU core busy at a time (its DPCs and interrupts). {DriverWords.WhyItMatters}");
        if (r.Longest is { } l)
        {
            var part = r.Drivers.FirstOrDefault(d => d.Driver.Equals(l.Driver, StringComparison.OrdinalIgnoreCase))?.Part;
            string app = r.LongestApp is long id && apps.ContainsKey(id) ? $", with {ReportBuilder.NameOf(apps, settings, id)} in front" : "";
            sb.AppendLine($"Longest delay {LatencyWords.Ms(l.Us)}, from {LatencyWords.Mid(LatencyWords.Who(l.Driver, part))} ({LatencyWords.File(l.Driver, part)})"
                + (l.Minute == 0 ? "" : $", {At(TimeUtil.FromUnix(l.Minute))}") + app + ".");
        }
        sb.AppendLine(LatencyWords.OverLine(r.Long, r.Drivers.MaxBy(d => d.Long)));
        if (r.Wake is { } w) sb.AppendLine(LatencyWords.WakeLine(w));
        if (LatencyWords.LostLine(r.LostMinutes) is { } lost) sb.AppendLine(lost);
        if (r.TooSoon) sb.AppendLine(LatencyWords.TooSoon(r.HistoryDays));
        sb.AppendLine("Each driver, longest delay first: " + string.Join("; ", r.Drivers.OrderByDescending(d => d.LongestUs).Take(15).Select(d =>
            $"{LatencyWords.Who(d.Driver, d.Part)} ({LatencyWords.File(d.Driver, d.Part)}) longest {LatencyWords.Ms(d.LongestUs)}"
            + (d.UsualUs is int usual ? $", {DriverWords.Usually(usual)}" : "")
            + (d.Long == 0 ? "" : d.Long == 1 ? ", over 1 ms once" : $", over 1 ms {d.Long:N0} times"))) + ".");
        var plays = PlayCauses.Read(db, f, t, games, GameHistory.Stops(db, settings));
        if (plays.Count > 0)
            sb.AppendLine("Game plays where a driver stood out at the stutters, newest first: " + string.Join("; ", plays.Take(10).Select(p =>
                $"{ReportBuilder.NameOf(apps, settings, p.App)}, {At(TimeUtil.FromUnix(p.Start))}: {p.Sentence.TrimEnd('.')} ({p.Share})")) + ".");
        return sb.ToString();
    }

    /// <summary>
    /// How a close-up is recorded, for an answer that suggests one. "From the Close-ups page while a game runs" sent someone
    /// to the page's Record button, which records the whole PC: RigSight is in front when it's pressed (2026-12-28).
    /// </summary>
    private string HowToRecord() => (settings.CloseUps.Shortcut is { Length: > 0 } key
            ? $"To record a game's, press {key} while playing, with the game in front."
            : "To record a game's, set a shortcut on the Close-ups page first and press it while playing, with the game in front.")
        + " The page's Record button records the whole PC, since RigSight is in front when it's pressed. It stops by itself after 5 minutes and needs RigSight running with admin rights.";

    private string CloseUpsText((DateTime From, DateTime To)? days)
    {
        var all = CloseUpStore.All(CloseUpFolder);
        if (days is var (from, to))
        {
            if (to < from) (from, to) = (to, from);
            long f = new DateTimeOffset(from.Date).ToUnixTimeMilliseconds(), t = new DateTimeOffset(to.Date.AddDays(1)).ToUnixTimeMilliseconds();
            all = [.. all.Where(c => c.StartMs >= f && c.StartMs < t)];
        }
        if (all.Count == 0)
            return days is null ? $"No close-ups recorded. A close-up shows where each slow frame's time went. {HowToRecord()}"
                : $"No close-ups recorded in these days. {HowToRecord()}";
        var sb = new StringBuilder();
        sb.AppendLine($"Close-ups, as RigSight's Close-ups page shows them, newest first ({all.Count} in all{(all.Count > 10 ? ", the 10 newest here" : "")}). "
            + "A game's close-up times each frame: a slow frame is one well past the usual frame, and its extra time is split by what the game's main thread was doing. "
            + "Frames of 2 seconds or more are left out as loading.");
        foreach (var c in all.Take(10))
        {
            var start = DateTimeOffset.FromUnixTimeMilliseconds(c.StartMs).LocalDateTime;
            sb.Append($"- {c.Game ?? "The whole PC"}, {At(start)}, {Units.DurationExact(c.DurationSec)}: ");
            sb.AppendLine(c.Outcome switch
            {
                CloseUpOutcome.Failed => "nothing could be read from what it recorded.",
                CloseUpOutcome.Incomplete => c.Events + c.Lost > 0 ? $"part of it is missing: Windows dropped {100.0 * c.Lost / (c.Events + c.Lost):0.#}% of its events." : "part of it is missing: Windows dropped some of its events.",
                CloseUpOutcome.NoSlowFrames => "no slow frames" + (c.Fps > 0 ? $", {c.Fps:0} FPS for most of it." : "."),
                CloseUpOutcome.TooFew => $"{c.Slow.Count} slow frame{(c.Slow.Count == 1 ? "" : "s")}, too few to say where the time went (it needs {CloseUpAnalysis.FewestSlow}).",
                CloseUpOutcome.Found or CloseUpOutcome.NotClear => SlowFramesText(c),
                _ => MomentsText(c),
            });
        }
        return sb.ToString();
    }

    private static string SlowFramesText(CloseUpReport c)
    {
        var split = CloseUps.Parts.All.Select(p => (Part: p, Ms: c.Extra[(int)p])).Where(x => x.Ms >= 0.5).OrderByDescending(x => x.Ms)
            .Select(x => $"{CloseUps.Parts.Name(x.Part).ToLowerInvariant()} {Math.Round(x.Ms):N0} ms");
        string text = $"{c.Slow.Count} slow frames, {Math.Round(c.ExtraTotal):N0} ms longer than the usual frame ({c.UsualMs:0.0} ms) in all. Where that extra time went: {string.Join(", ", split)}.";
        if (c.Fps > 0) text += $" {c.Fps:0} FPS for most of it.";
        if (c.Drivers.Count > 0)
            text += " Windows' shared drivers with delays of 1 ms or more: " + string.Join("; ", c.Drivers.Select(d =>
                $"{d.File} {d.Delays} times, longest {LatencyWords.Ms(d.LongestUs)}" + (d.Inside.Count > 0 ? $", with {string.Join(", ", d.Inside.Take(3).Select(i => i.Name ?? i.File))} running inside" : ""))) + ".";
        return text;
    }

    private static string MomentsText(CloseUpReport c)
    {
        int sounds = c.Moments.Count(m => m.Kind == MomentKind.SoundLost), marks = c.Moments.Count(m => m.Kind == MomentKind.Marked),
            delays = c.Moments.Count(m => m.Kind == MomentKind.DriverDelay);
        if (sounds + marks + delays == 0) return "nothing stood out: no long driver delays, sound dropouts or marks.";
        var said = new List<string>();
        if (sounds > 0) said.Add(sounds == 1 ? "1 sound dropout" : $"{sounds} sound dropouts");
        if (marks > 0) said.Add(marks == 1 ? "1 moment the person marked" : $"{marks} moments the person marked");
        if (delays > 0) said.Add(delays == 1 ? "1 long driver delay" : $"{delays} long driver delays");
        string text = string.Join(", ", said) + ".";
        var busy = c.Moments.Where(m => m.Kind == MomentKind.SoundLost)
            .SelectMany(m => m.Seen.Where(x => x.Kind == SeenKind.DriverCall && x.File is not null).Select(x => x.File!).Distinct(StringComparer.OrdinalIgnoreCase))
            .GroupBy(file => file, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).FirstOrDefault();
        if (busy is not null) text += $" {DriverWords.Who(busy.Key, null)} ({busy.Key}) was busy in {busy.Count()} of the {sounds} sound dropouts, seen at the same time.";
        var delayed = c.Moments.Where(m => m.Kind == MomentKind.DriverDelay && m.File is not null).GroupBy(m => m.File!, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).Take(3).Select(g => $"{g.Key} {g.Count()} times, longest {g.Max(m => m.Ms):0.0} ms").ToList();
        if (delayed.Count > 0) text += " Long driver delays from: " + string.Join("; ", delayed) + ".";
        return text;
    }

    /// <summary>A name the person typed, on one line and not too long.</summary>
    private static string Clean(string text)
    {
        string one = text.ReplaceLineEndings(" ").Trim();
        return one.Length <= 60 ? one : one[..60] + "…";
    }
}
