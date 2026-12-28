using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Rigsight.Core.Apps;
using Rigsight.Core.Data;
using Rigsight.Core.Games;
using Rigsight.Core.Reports;
using Rigsight.Core.Stability;

namespace Rigsight.Core.Ai;

/// <summary>
/// The look-ups beyond the report, the crashes, the changes and the games: one minute in full, temperatures and fans
/// over a period, apps, memory, the drives, internet use and when the PC was on. Each leaves out what Settings › Ask
/// RigSight says not to send, and each answer is a summary (a peak with its minute, not every minute), so a small model
/// keeps its place and a question doesn't take long.
/// </summary>
public sealed partial class AiTools
{
    private const int MaxRows = 48;

    /// <summary>Apps get_apps lists one by one; the rest are counted.</summary>
    internal const int MostApps = 25;

    private static JsonArray MoreDefinitions() =>
    [
        Def("get_moment", "Everything RigSight recorded around one time (10 minutes either side): temperatures, loads, power, fans, memory, the app in front and the busiest apps, internet use, and any crash then. For \"what happened at 3 PM\" or right before something.", new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["time"] = new JsonObject { ["type"] = "string", ["description"] = "The local time, yyyy-MM-dd HH:mm (24-hour)." } },
            ["required"] = new JsonArray("time"),
        }),
        Def("get_temperatures", "CPU, GPU and GPU hot spot temperatures over a period: hour by hour (day by day for longer periods), with each peak's minute and what was working the part then.", Dates()),
        Def("get_fans", "Each fan's speed over a period, day by day: average, at rest, highest; and fan setting changes.", Dates()),
        Def("get_apps", "Every app used in a period, busiest first: time in front and open behind, CPU and GPU use, memory, temperatures while in use, internet.", Dates()),
        Def("get_memory", "Memory (RAM) in use over a period: hour by hour (day by day for longer), its fullest minute with the apps holding the most then, how close Windows came to running out, and the apps using the most.", Dates()),
        Def("get_storage", "Each drive: how full it is now, how much it grew over the last week and month, and the days it grew the most.", new JsonObject()),
        Def("get_network", "Internet use over a period: downloaded and uploaded day by day, the apps that used the most, big downloads (a Steam download named by its game, from Steam's own download log), and times the connection dropped.", Dates()),
        Def("get_on_times", "When the PC was on over a period, and when it was off or asleep: each stretch it was on (day by day for longer periods), with how much of it someone was using it.", Dates()),
        Def("get_running_now", "The apps running right now with their memory, CPU and graphics card use (over one second), which one is in front, which have no window, and which may be closed from an answer. For \"what's slowing it now\", loud fans or heat right now, and before offering to close an app.", new JsonObject()),
    ];

    /// <summary>
    /// Kinds of record a look-up may carry from other pages (a crash's readings, a report's apps), each left out when the
    /// page that shows it is switched off in Settings › AI.
    /// </summary>
    private enum Switch { Crashes, Heat, Apps, Changes, Memory, Network, Parts, Usage }

    private static string PageOf(Switch s) => s switch
    {
        Switch.Crashes => AiPages.Crashes,
        Switch.Heat => AiPages.Temperatures,
        Switch.Apps => AiPages.Apps,
        Switch.Changes => AiPages.Timeline,
        Switch.Memory => AiPages.Memory,
        Switch.Network => AiPages.Network,
        Switch.Usage => AiPages.Reports,
        _ => AiPages.Parts,
    };

    private bool On(Switch s) => settings.Ai.Sends(PageOf(s));

    private static string Label(Switch s) => AiPages.Get(PageOf(s))!.Name;

    private static bool Known(string name) => AiPages.Of(name) is not null;

    // ── The PC tools an answer can open (the person's case, 2026-10-24: "check that in the NVIDIA App", installed, no button) ──
    public const string AppsLookUp = "get_openable_apps";

    /// <summary>
    /// Offers <see cref="AppsLookUp"/>: RigSight AI only for now (the person's call, 2026-10-24: the other prompts stay as
    /// they are until they say), set by the relay's client. A look-up, not something sent with every question, so the AI
    /// asks only when a step happens in such an app (the person's idea), and it follows the Apps switch in Settings › AI.
    /// </summary>
    public bool OpenableAppsLookUp { get; set; }

    /// <summary>The known apps on this PC (the tests give their own).</summary>
    public Func<IReadOnlyDictionary<string, StartApp>> OpenableOnPc { get; set; } = () => OpenableApps.Installed(StartApps.List());
    /// <summary>The other PC tools on this PC, by name (the tests give their own).</summary>
    public Func<IReadOnlyList<StartApp>> OtherOnPc { get; set; } = () => OpenableApps.OtherTools(StartApps.List());

    private string AppsText()
    {
        if (!On(Switch.Apps))
            return $"Not shared: the user switched off \"{Label(Switch.Apps)}\" in Settings › Ask RigSight, so which apps are on this PC isn't sent. Give the step in words, with no app button.";
        var on = OpenableOnPc();
        var sb = new StringBuilder();
        var here = OpenableApps.All.Where(a => on.ContainsKey(a.Id)).ToList();
        sb.AppendLine(here.Count == 0 ? "None of the apps on RigSight's list are on this PC." : "On this PC, and RigSight can open them from an answer:");
        foreach (var a in here) sb.AppendLine($"  {a.Name} ([do: app {a.Id}])");
        var away = OpenableApps.All.Where(a => !on.ContainsKey(a.Id) && a.Download is not null).ToList();
        if (away.Count > 0)
        {
            sb.AppendLine("On the list but not on this PC (the button opens the maker's download page, so offer one only when installing it is the step):");
            foreach (var a in away) sb.AppendLine($"  {a.Name} ([do: app {a.Id}])");
        }
        var others = OtherOnPc();
        if (others.Count > 0)
        {
            sb.AppendLine("Other PC tools on this PC, opened by their name as written here (no download is offered for them):");
            foreach (var o in others) sb.AppendLine($"  {o.Name} ([do: app {o.Name}])");
        }
        sb.AppendLine("Another PC tool not on the list (a motherboard or fan app, a drive maker's tool): name it as it appears on the Start menu (\"[do: app MSI Center]\"). RigSight opens it only when an entry by that name is on this PC, and offers no download for it.");
        Log.Write("ask", $"{AppsLookUp}: {here.Count} on this PC ({string.Join(", ", here.Select(a => a.Id))}), {others.Count} other PC tools ({string.Join(", ", others.Select(o => o.Name))})");
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// What a switched-off look-up answers: that the person chose not to share that page, and where to switch it on, so
    /// the model tells them that rather than guessing or saying nothing was recorded.
    /// </summary>
    private static string NotShared(string name)
    {
        string page = AiPages.Of(name)!.Name;
        Log.Write("ask", $"{name} asked for, not shared (the {page} page is switched off)");
        return $"Not shared: the user switched off \"{page}\" in Settings › Ask RigSight, so none of its records are sent. "
            + $"Tell them, naming it as \"{page}\" (never \"the {page} page\"), that it's switched off, and that they can switch it on there and ask again. Don't guess what it would show.";
    }

    /// <summary>A look-up from a page the person's RigSight AI plan doesn't open (the relay leaves it out too).</summary>
    private static string NotInPlan(string name)
    {
        string page = AiPages.Of(name)!.Name;
        Log.Write("ask", $"{name} asked for, not in this plan (the {page} page)");
        return $"Not in this plan: the person's RigSight AI plan doesn't include \"{page}\" (name it so, never \"the {page} page\"). Answer from what you have, and don't guess what it would show.";
    }

    /// <summary>A line at the foot of a look-up naming what it left out because a page is switched off ("" when nothing was).</summary>
    private string LeftOut(params Switch[] relevant)
    {
        var off = relevant.Where(s => !On(s)).ToList();
        return off.Count == 0 ? "" : Environment.NewLine + $"Left out because the user switched these off in Settings › Ask RigSight: {string.Join(", ", off.Select(Label))}. If the question needs it, tell them it's switched off and where to switch it on.";
    }

    private string? RunMore(string name, JsonObject args) => name switch
    {
        "get_moment" => WithDb(db => Moment(db, At(args))) + LeftOut(Switch.Heat, Switch.Apps, Switch.Memory, Switch.Network, Switch.Crashes, Switch.Usage),
        "get_temperatures" => WithDb(db => NotRecorded(db, Day(args, "from"), Day(args, "to")) + Temperatures(db, Day(args, "from"), Day(args, "to"))) + LeftOut(Switch.Apps),
        "get_fans" => WithDb(db => NotRecorded(db, Day(args, "from"), Day(args, "to")) + Fans(db, Day(args, "from"), Day(args, "to"))),
        "get_apps" => WithDb(db => NotRecorded(db, Day(args, "from"), Day(args, "to")) + Apps(db, Day(args, "from"), Day(args, "to"))) + LeftOut(Switch.Memory, Switch.Heat, Switch.Network),
        "get_memory" => WithDb(db => NotRecorded(db, Day(args, "from"), Day(args, "to")) + Memory(db, Day(args, "from"), Day(args, "to"))) + LeftOut(Switch.Apps),
        "get_storage" => WithDb(Storage),
        "get_network" => WithDb(db => NotRecorded(db, Day(args, "from"), Day(args, "to")) + Network(db, Day(args, "from"), Day(args, "to"))) + LeftOut(Switch.Apps),
        "get_on_times" => WithDb(db => NotRecorded(db, Day(args, "from"), Day(args, "to")) + OnTimes(db, Day(args, "from"), Day(args, "to"))) + LeftOut(Switch.Crashes),
        "get_running_now" => RunningText(),
        _ => null,
    };

    /// <summary>What was running when this answer last looked: what a "Close" button is checked against.</summary>
    public RunningSnapshot? LastRunning { get; private set; }

    /// <summary>Tests give their own (a PC's processes can't be made up); otherwise Windows' own, sampled over a second.</summary>
    public Func<RunningSnapshot> SampleRunning { get; set; } = () => RunningNow.Sample();

    private string RunningText()
    {
        var snapshot = SampleRunning();
        LastRunning = snapshot;
        // Each app's usual beside its memory now, the Memory page's own figure, when memory records are shared.
        Dictionary<string, double>? usual = null;
        if (settings.Ai.Sends(AiPages.Memory))
            try { usual = WithDb(db => MemoryPast.UsualOf(db, DateTime.Now)); }
            catch (Exception ex) { Log.Write("ai", $"running now: the usual memory couldn't be read ({ex.GetType().Name}: {ex.Message})"); }
        return snapshot.Text(usual) + RivaTunerNow(snapshot);
    }

    /// <summary>
    /// Whether RivaTuner Statistics Server is running now, which every frame rate RigSight records comes from. It uses
    /// too little memory and CPU to make the list, so "RTSS isn't in the list of running apps" was told to a person whose
    /// game minutes had frame rates from it (audit Q125, Q128, 2026-11-17). Said as running only from the process list or
    /// the agent's own check now, never from old readings; a frame rate in the last few minutes is added to that.
    /// </summary>
    private string RivaTunerNow(RunningSnapshot snapshot)
    {
        var rtss = snapshot.Apps.FirstOrDefault(a => a.Exe.Equals("RTSS.exe", StringComparison.OrdinalIgnoreCase));
        string? state = RivaTuner?.Invoke();
        if (rtss is null && state != "running")
            return state is "stopped" or "missing" or "install-failed"
                ? "RivaTuner Statistics Server isn't running now, so no frame rates are being recorded from it; RigSight records them by itself only while it runs with admin rights.\n" : "";
        string fps = "";
        if (settings.Ai.Sends(AiPages.Apps))
            try
            {
                fps = WithDb(db =>
                {
                    long now = TimeUtil.ToUnix(DateTime.Now);
                    var last = db.GetMinutes(now - 240, now + 60).LastOrDefault(m => m.Fps is not null);
                    return last is { Fps: double f } ? $" It is supplying frame rates now: it gave {(last.FgApp is long app ? Namer(db)(app) : "the app in front")} {f:0} fps in the minute at {TimeUtil.FromUnix(last.Ts):h:mm tt}." : "";
                });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Log.Write("ai", $"running now: the last frame rate couldn't be read ({ex.GetType().Name}: {ex.Message})"); }
        bool listed = rtss is not null && snapshot.Shown().Contains(rtss);
        return "RivaTuner Statistics Server (RTSS.exe) is running now: we record every game's frame rate, lows and stutters from it."
            + (listed ? "" : " It isn't in the list above only because it uses little memory and CPU.") + fps + "\n";
    }

    private static DateTime At(JsonObject args)
    {
        string? s = AiArgs.Text(args["time"]);
        foreach (var f in new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd H:mm", "yyyy-MM-dd HH:mm:ss" })
            if (DateTime.TryParseExact(s, f, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return t;
        throw new FormatException("'time' must be a local time like 2026-10-20 15:00.");
    }

    /// <summary>The period as unix seconds, its days in order, and how to say it.</summary>
    private static (long From, long To, string Said) Span(DateTime from, DateTime to)
    {
        if (to < from) (from, to) = (to, from);
        string said = from == to ? from.ToString("dddd d MMM yyyy", CultureInfo.InvariantCulture) : $"{from:d MMM yyyy} to {to:d MMM yyyy}";
        return (TimeUtil.ToUnix(from.Date), TimeUtil.ToUnix(to.Date.AddDays(1)), said);
    }

    private Func<long?, string> Namer(RigsightDb db)
    {
        var apps = db.LoadApps().ToDictionary(a => a.Id);
        return id => id is long i && apps.TryGetValue(i, out var a)
            ? settings.AppNames.TryGetValue(a.Exe, out var alias) ? alias : AppCatalog.KnownName(a.Exe) ?? a.Name
            : "an app";
    }

    private static string T(double? c) => c is double v ? $"{v:0} °C" : "-";
    private static string Pct(double? p) => p is double v ? $"{v:0}%" : "-";

    // ── One minute in full ───────────────────────────────────────────────
    private string Moment(RigsightDb db, DateTime at)
    {
        long t = TimeUtil.ToUnix(at);
        var minutes = db.GetMinutes(t - 600, t + 660);
        var name = Namer(db);
        var sb = new StringBuilder();
        sb.AppendLine($"Around {at:dddd d MMM yyyy, h:mm tt} (10 minutes either side).");
        if (minutes.Count == 0)
        {
            // The whole stretch with no records, how long and why where Windows' logs can say: "last minute before: 15 Oct,
            // first after: 7 Nov" alone was read as nothing recorded at one minute, not three weeks (audit Q062, 2026-11-17).
            long? last = db.LastMinuteBefore(t), next = db.FirstMinuteFrom(t);
            long now = TimeUtil.ToUnix(DateTime.Now);
            if (last is long b)
                sb.AppendLine("Nothing was recorded then. " + GapWords(db, b + 60, next, now));
            else
                sb.AppendLine("Nothing was recorded then: our records on this PC begin "
                    + (next is long n ? $"{TimeUtil.FromUnix(n).ToString("ddd d MMM yyyy h:mm tt", CultureInfo.InvariantCulture)}, after this time." : "later.")
                    + " Say that, not that nothing happened.");
        }
        else
        {
            var a = settings.Ai;
            // Only the watts that were read: a card that gives no power reading (an RTX 3050's driver, 2026-11-02) was
            // "GPU  W" in every minute, blank where the number goes.
            if (a.Sends(AiPages.Temperatures) && minutes.All(m => m.GpuPower is null))
                sb.AppendLine("The graphics card's power wasn't read in any of these minutes (the card gave no power reading), so it isn't below. Don't guess it.");
            sb.AppendLine("Each recorded minute:");
            if (a.Sends(AiPages.Apps) && minutes.Any(m => m.Fps is not null))
                sb.AppendLine("  (A minute's fps came from RivaTuner Statistics Server while it measured the game, else from RigSight's own reading of the game's frames, which needs admin rights.)");
            foreach (var m in minutes)
            {
                var parts = new List<string>();
                if (a.Sends(AiPages.Temperatures))
                {
                    parts.Add($"CPU {T(m.CpuTempMax)} {Pct(m.CpuLoad)} busy");
                    parts.Add($"GPU {T(m.GpuTempMax)} {Pct(m.GpuLoad)} busy" + (m.GpuHotMax is double h ? $", hot spot {h:0} °C" : ""));
                    var watts = new[] { m.CpuPower is double cp ? $"CPU {cp:0} W" : null, m.GpuPower is double gp ? $"GPU {gp:0} W" : null }.OfType<string>().ToList();
                    if (watts.Count > 0) parts.Add("power " + string.Join(", ", watts));
                }
                if (a.Sends(AiPages.Memory) && m.RamUsed is double ram) parts.Add($"memory {ram:0.0} GB" + (m.CommitPct is double c && c >= 80 ? $" (Windows {c:0}% of what it can promise)" : ""));
                if (a.Sends(AiPages.Apps) && m.FgApp is long fg) parts.Add($"in front: {name(fg)}" + (m.Fps is double fps ? $" at {fps:0} fps" : ""));
                if (a.Sends(AiPages.Reports) && m.ActiveSec == 0) parts.Add("nobody at the PC");
                sb.AppendLine($"  {TimeUtil.FromUnix(m.Ts):h:mm tt}: {string.Join("; ", parts)}");
            }
            if (a.Sends(AiPages.Temperatures) && CpuHeatInMinutes(minutes) is { Length: > 0 } heat) sb.AppendLine(heat);
            if (a.Sends(AiPages.Temperatures))
            {
                var fans = db.GetFans().ToDictionary(f => f.Id);
                var speeds = db.GetFanMinutes(t - 300, t + 360).GroupBy(f => f.Fan)
                    .Select(g => fans.TryGetValue(g.Key, out var f) ? $"{f.Name} {g.Average(x => x.RpmAvg):0} rpm (up to {g.Max(x => x.RpmMax)})" : null)
                    .OfType<string>().ToList();
                if (speeds.Count > 0) sb.AppendLine("Fans in the 5 minutes either side: " + string.Join(", ", speeds) + ".");
            }
            if (a.Sends(AiPages.Apps))
            {
                var busiest = db.GetAppMinutes(t - 300, t + 360).GroupBy(x => x.App)
                    .Select(g => (App: g.Key, Cpu: g.Average(x => x.Cpu), Gpu: g.Average(x => x.Gpu), Mem: g.Max(x => x.MemMb)))
                    .OrderByDescending(x => x.Cpu + x.Gpu).Take(6).ToList();
                if (busiest.Count > 0)
                    sb.AppendLine("Busiest apps in the 5 minutes either side: " + string.Join(", ", busiest.Select(b =>
                        $"{name(b.App)} (CPU {b.Cpu:0}%, GPU {b.Gpu:0}%" + (a.Sends(AiPages.Memory) ? $", memory {Units.Megabytes(b.Mem)})" : ")"))) + ".");
            }
            if (a.Sends(AiPages.Network) && db.GetNetMinutes(t - 300, t + 360) is { Count: > 0 } net)
                sb.AppendLine($"Internet in the 5 minutes either side: {Units.Data(net.Sum(n => n.Down))} down, {Units.Data(net.Sum(n => n.Up))} up.");
        }
        if (settings.Ai.Sends(AiPages.Crashes))
        {
            var near = db.GetCrashes(t - 1800, t + 1800);
            if (near.Count > 0)
                sb.AppendLine("Problems within half an hour: " + string.Join("; ", near.Select(c => $"{TimeUtil.FromUnix(c.Ts):h:mm tt} {CrashExplainer.Explain(c).Title}")) + ".");
        }
        return sb.ToString();
    }

    // ── Temperatures ─────────────────────────────────────────────────────
    private string Temperatures(RigsightDb db, DateTime from, DateTime to)
    {
        var (f, t, said) = Span(from, to);
        bool byDay = (t - f) > 2 * 86400;
        var rows = db.GetTempHours(f, t, byDay);
        if (rows.Count == 0) return $"No temperature readings on {said}.";
        var sb = new StringBuilder();
        sb.AppendLine($"Temperatures on {said}, {(byDay ? "day by day" : "hour by hour")} (average / highest):");
        foreach (var r in rows.TakeLast(MaxRows))
            sb.AppendLine($"  {TimeUtil.FromUnix(r.Ts).ToString(byDay ? "ddd d MMM" : "ddd h tt", CultureInfo.InvariantCulture)}: CPU {T(r.CpuTemp)} / {T(r.CpuTempMax)}, GPU {T(r.GpuTemp)} / {T(r.GpuTempMax)}"
                + (r.GpuHotMax is double h ? $", hot spot up to {h:0} °C" : ""));
        if (rows.Count > MaxRows) sb.AppendLine($"  (the {rows.Count - MaxRows} earlier rows left out)");
        var range = db.TempRange(f, t);
        var name = Namer(db);
        void Peak(string part, string column, string appColumn, double? value)
        {
            if (value is not double v) return;
            bool apps = settings.Ai.Sends(AiPages.Apps);
            string when = db.FindMinute(column, v, f, t, apps ? appColumn : null) is { } m
                ? $" at {TimeUtil.FromUnix(m.Ts):ddd d MMM h:mm tt}" + (m.App is long app ? $", with {name(app)} working it hardest" : "") + InFront(m.Ts, m.App) : "";
            // The app in front that minute, said apart from the one working the part hardest: they differ when a game
            // waits in the background or a download runs behind a browser, and one was read as the other.
            string InFront(long ts, long? hardest)
            {
                if (!apps || db.GetMinutes(ts, ts + 60).FirstOrDefault()?.FgApp is not long front) return "";
                return front == hardest ? " (also the app in front)" : $"; {name(front)} was the app in front";
            }
            sb.AppendLine($"{part} peak: {v:0} °C{when}.");
        }
        Peak("CPU", "cpu_temp_max", "cpu_app", range.CpuMax);
        if (CpuHeatInPeriod(db, f, t) is { Length: > 0 } heat) sb.AppendLine(heat);
        Peak("GPU", "gpu_temp_max", "gpu_app", range.GpuMax);
        if (range.HotMax is double hot) sb.AppendLine($"GPU hot spot peak: {hot:0} °C.");
        sb.AppendLine("For how this compares with the PC's usual, see get_report for the same period.");
        return sb.ToString();
    }

    // ── Fans ─────────────────────────────────────────────────────────────
    private string Fans(RigsightDb db, DateTime from, DateTime to)
    {
        var (f, t, said) = Span(from, to);
        var fans = db.GetFans().ToDictionary(x => x.Id);
        var days = db.GetFanDays(f, t).Where(d => fans.ContainsKey(d.Fan)).ToList();
        var sb = new StringBuilder();
        if (days.Count == 0) sb.AppendLine($"No fan speeds recorded on {said}.");
        else
        {
            sb.AppendLine($"Fan speeds on {said}, day by day (average, at rest, highest):");
            var groups = days.GroupBy(d => d.Fan).ToList();
            string FanName(long id) => fans.TryGetValue(id, out var row) ? $"{row.Name} ({row.Hardware})" : "a fan";
            // A header that never read a speed has nothing on it (or a fan it can't read): one line for those, not a week of zeros.
            var still = groups.Where(g => g.All(d => d.RpmMax == 0)).ToList();
            foreach (var g in groups.Except(still))
            {
                sb.AppendLine($"  {FanName(g.Key)}:");
                if (g.Count() > 14) sb.AppendLine($"    (the newest 14 of {g.Count()} days)");
                foreach (var d in g.TakeLast(14))
                    sb.AppendLine($"    {TimeUtil.FromUnix(d.Day):ddd d MMM}: {d.Rpm:0} rpm, at rest {(d.IdleRpm is double i ? $"{i:0} rpm" : "-")}, up to {d.RpmMax} rpm");
            }
            if (still.Count > 0) sb.AppendLine($"Read 0 rpm the whole time (nothing plugged in there, or a fan it can't read): {string.Join(", ", still.Select(g => FanName(g.Key)))}.");
        }
        var changes = db.GetChanges(f, t).Where(c => c.Kind == ChangeKind.Fans).ToList();
        if (changes.Count > 0)
            sb.AppendLine("Fan setting changes: " + string.Join("; ", changes.Select(c => $"{c.Time:d MMM h:mm tt} {c.Shown}")) + ".");
        return sb.ToString();
    }

    // ── Apps ─────────────────────────────────────────────────────────────
    private string Apps(RigsightDb db, DateTime from, DateTime to)
    {
        var (f, t, said) = Span(from, to);
        var name = Namer(db);
        var totals = db.GetAppTotals(f, t).Where(a => a.FgSec + a.BgSec + a.IdleSec >= 60).OrderByDescending(a => a.FgSec).ThenByDescending(a => a.BgSec).ToList();
        if (totals.Count == 0) return $"No apps recorded on {said}.";
        var net = settings.Ai.Sends(AiPages.Network) ? db.GetNetAppTotals(f, t).ToDictionary(n => n.App) : [];
        var sound = db.GetSoundDropoutsByApp(f * 1000, t * 1000);
        var sb = new StringBuilder();
        sb.AppendLine($"Apps on {said}, most time in front first" + (totals.Count > MostApps ? $" (showing the top {MostApps} of {totals.Count} apps):" : $" (all {totals.Count}):"));
        foreach (var a in totals.Take(MostApps))
        {
            var parts = new List<string> { $"{Units.Duration(a.FgSec)} in front", $"{Units.Duration(a.BgSec + a.MinSec)} open behind" };
            if (a.CpuN > 0) parts.Add($"CPU {a.CpuSum / a.CpuN:0}% on average (up to {a.CpuMax:0}%)");
            if (a.GpuLoadN > 0) parts.Add($"GPU {a.GpuLoadSum / a.GpuLoadN:0}% busy while in front");
            if (settings.Ai.Sends(AiPages.Memory) && a.MemN > 0) parts.Add($"memory {Units.Megabytes(a.MemSum / a.MemN)} on average (up to {Units.Megabytes(a.MemMax ?? 0)})");
            if (settings.Ai.Sends(AiPages.Temperatures) && a.GpuTempN > 0) parts.Add($"GPU {a.GpuTempSum / a.GpuTempN:0} °C while in use (up to {a.GpuTempMax:0} °C)");
            if (settings.Ai.Sends(AiPages.Temperatures) && a.CpuTempN > 0) parts.Add($"CPU {a.CpuTempSum / a.CpuTempN:0} °C while in use");
            if (net.TryGetValue(a.AppId, out var n) && n.Down + n.Up > 0) parts.Add($"internet {Units.Data(n.Down)} down, {Units.Data(n.Up)} up");
            if (sound.GetValueOrDefault(a.AppId) is > 0 and var cut) parts.Add(cut == 1 ? "the sound cut out once while it was playing sound" : $"the sound cut out {cut} times while it was playing sound");
            sb.AppendLine($"  {name(a.AppId)}: {string.Join(", ", parts)}");
        }
        if (sound.Count > 0) sb.AppendLine(SoundNote(db, f * 1000, t * 1000, said, "counted for an app when it was the app playing sound at the time"));
        // Said with how to see the rest: a 30-day list left an app out and the answer said it had no history (audit Q094, 2026-11-17).
        if (totals.Count > MostApps)
            sb.AppendLine($"Showing the top {MostApps} of {totals.Count} apps; the other {totals.Count - MostApps} had less time in front and aren't listed. An app missing here may still have run in this period: "
                + "ask get_apps again for a shorter period (a day or a week) before saying it has no records.");
        return sb.ToString();
    }

    // ── Memory ───────────────────────────────────────────────────────────
    private string Memory(RigsightDb db, DateTime from, DateTime to)
    {
        var (f, t, said) = Span(from, to);
        var minutes = db.GetMinutes(f, t).Where(m => m.RamUsed is not null).ToList();
        if (minutes.Count == 0) return $"No memory readings on {said}.";
        bool byDay = (t - f) > 2 * 86400;
        var sb = new StringBuilder();
        if (db.GetInventoryValue("ram") is { Length: > 0 } ram) sb.AppendLine($"RAM in this PC: {ram}.");
        sb.AppendLine($"Memory in use on {said}, {(byDay ? "day by day" : "hour by hour")} (average / highest):");
        var groups = minutes.GroupBy(m => { var d = TimeUtil.FromUnix(m.Ts); return byDay ? d.Date : d.Date.AddHours(d.Hour); }).ToList();
        foreach (var g in groups.TakeLast(MaxRows))
            sb.AppendLine($"  {g.Key.ToString(byDay ? "ddd d MMM" : "ddd h tt", CultureInfo.InvariantCulture)}: {g.Average(m => m.RamUsed!.Value):0.0} / {g.Max(m => m.RamUsed!.Value):0.0} GB");
        if (groups.Count > MaxRows) sb.AppendLine($"  (the {groups.Count - MaxRows} earlier rows left out)");
        var full = minutes.MaxBy(m => m.RamUsed!.Value)!;
        sb.Append($"Fullest minute: {full.RamUsed:0.0} GB at {TimeUtil.FromUnix(full.Ts):ddd d MMM h:mm tt}");
        var name = Namer(db);
        if (settings.Ai.Sends(AiPages.Apps))
        {
            var holding = db.GetAppMinutes(full.Ts, full.Ts + 60).OrderByDescending(a => a.MemMb).Take(5).ToList();
            if (holding.Count > 0) sb.Append("; holding the most then: " + string.Join(", ", holding.Select(h => $"{name(h.App)} {Units.Megabytes(h.MemMb)}")));
        }
        sb.AppendLine(".");
        if (minutes.Where(m => m.CommitPct is not null).MaxBy(m => m.CommitPct) is { CommitPct: double c } tight)
            sb.AppendLine($"Closest Windows came to running out: {c:0}% of what it can promise (RAM and page file together) at {TimeUtil.FromUnix(tight.Ts):ddd d MMM h:mm tt}. Near 100% is about to run out.");
        if (settings.Ai.Sends(AiPages.Apps))
        {
            var all = db.GetAppMemoryTotals(f, t).Where(x => x.MemN > 0).ToList();
            var most = all.OrderByDescending(x => x.MemSum / x.MemN).Take(8).ToList();
            // Each with its usual, the Memory page's spread (30 days before today), so "usual" means one thing everywhere.
            var usual = MemoryPast.SpreadOf(db, DateTime.Now);
            var exes = db.LoadApps().ToDictionary(a => a.Id, a => a.Exe);
            string Usual(long app) => exes.TryGetValue(app, out var exe) && usual.TryGetValue(exe, out var u) ? $" (usual {u.Text})" : "";
            if (most.Count > 0) sb.AppendLine($"Apps using the most memory on average while open on {said}" + (all.Count > most.Count ? $" (the top {most.Count} of {all.Count} apps; get_apps has each app's memory)" : "") + ": "
                + string.Join(", ", most.Select(m => $"{name(m.AppId)} {Units.Megabytes(m.MemSum / m.MemN)}{Usual(m.AppId)}")) + ".");
            if (most.Count > 0 && usual.Count > 0) sb.AppendLine($"An app's usual is the middle half of its days over the {AppPast.UsualDays} days before today, each day its average memory over every second it ran: the spread the Memory page shows; use it when they say \"usual\". The averages above count only the moments an app was busy, big or had a window, so they can sit above its usual.");
        }
        return sb.ToString();
    }

    // ── Drives ───────────────────────────────────────────────────────────
    private string Storage(RigsightDb db)
    {
        var days = db.GetDriveDays(TimeUtil.ToUnix(DateTime.Today.AddDays(-90)));
        if (days.Count == 0) return "No drive sizes recorded.";
        var sb = new StringBuilder();
        sb.AppendLine("Drives (from the daily record of how full each is):");
        foreach (var g in days.GroupBy(d => d.Drive).OrderBy(g => g.Key))
        {
            var list = g.OrderBy(d => d.Day).ToList();
            var now = list[^1];
            double? Grew(int back) => list.LastOrDefault(d => d.Day <= TimeUtil.ToUnix(DateTime.Today.AddDays(-back))) is { } then ? now.UsedGb - then.UsedGb : null;
            string Said(double? gb) => gb is double v ? $"{(v >= 0 ? "+" : "")}{Units.DataGb(v)}" : "not recorded";
            sb.AppendLine($"  {g.Key}: {Units.DataGb(now.UsedGb)} used of {Units.DataGb(now.TotalGb)} ({now.UsedGb / Math.Max(1, now.TotalGb) * 100:0}% full), last week {Said(Grew(7))}, last month {Said(Grew(30))}");
            var jumps = list.Zip(list.Skip(1), (a, b) => (b.Day, Gb: b.UsedGb - a.UsedGb)).Where(j => Math.Abs(j.Gb) >= 1).OrderByDescending(j => Math.Abs(j.Gb)).Take(3).ToList();
            if (jumps.Count > 0) sb.AppendLine("    Biggest changes in a day: " + string.Join(", ", jumps.Select(j => $"{TimeUtil.FromUnix(j.Day):d MMM} {Said(j.Gb)}")));
        }
        sb.AppendLine("How full each drive is gets recorded once a day, not which files changed.");
        return sb.ToString();
    }

    // ── Internet ─────────────────────────────────────────────────────────
    private string Network(RigsightDb db, DateTime from, DateTime to)
    {
        var (f, t, said) = Span(from, to);
        var days = db.GetNetDays(f, t);
        if (days.Count == 0) return $"No internet use recorded on {said}.";
        var name = Namer(db);
        var sb = new StringBuilder();
        sb.AppendLine($"Internet on {said}: {Units.Data(days.Sum(d => d.Down))} downloaded, {Units.Data(days.Sum(d => d.Up))} uploaded. Day by day:");
        if (days.Count > 31) sb.AppendLine($"  (the newest 31 of {days.Count} days; the totals above count them all)");
        foreach (var d in days.TakeLast(31))
            sb.AppendLine($"  {TimeUtil.FromUnix(d.Day):ddd d MMM}: {Units.Data(d.Down)} down, {Units.Data(d.Up)} up, {Units.Data(d.Background)} of it by apps not in front"
                + (d.Best is long best ? $", fastest steady download {Units.Speed(best)}" : ""));
        if (settings.Ai.Sends(AiPages.Apps))
        {
            var used = db.GetNetAppTotals(f, t).Where(a => a.Down + a.Up > 0).ToList();
            var apps = used.OrderByDescending(a => a.Down + a.Up).Take(10).ToList();
            if (apps.Count > 0) sb.AppendLine("Apps that used the most" + (used.Count > apps.Count ? $" (the top {apps.Count} of {used.Count} apps)" : "") + ": " + string.Join(", ", apps.Select(a => $"{name(a.App)} {Units.Data(a.Down)} down, {Units.Data(a.Up)} up")) + ".");
            var big = db.GetNetTransfers(f, t, 8);
            // What Steam downloaded, from its own log: a big Steam download is named by the game whose download was
            // running then, for certain (the user, 2026-10-30: the AI called Phantom Blade Zero "a likely candidate"
            // for a 133 GB Steam download that Steam's log names).
            var steam = SteamDownloads.Read(db, TimeUtil.FromUnix(f), TimeUtil.FromUnix(t));
            string Game(NetTransfer b)
            {
                if (!name(b.App).StartsWith("Steam", StringComparison.OrdinalIgnoreCase)) return "";
                DateTime start = TimeUtil.FromUnix(b.Start), end = TimeUtil.FromUnix(b.End);
                // A download a tenth the size of the transfer or less can't be what it was.
                var during = steam.Where(d => d.Started <= end && d.Ended >= start && d.Bytes >= b.Bytes / 10).ToList();
                return during.Count == 1 ? $" (Steam's own log: {DownloadName(during[0])})" : during.Count > 1 ? $" (Steam's own log: {during.Count} downloads then: {string.Join(", ", during.Select(DownloadName))})" : "";
            }
            if (big.Count > 0) sb.AppendLine("Big downloads: " + string.Join("; ", big.Select(b => $"{TimeUtil.FromUnix(b.Start):d MMM h:mm tt} {name(b.App)} {Units.Data(b.Bytes)} at {Units.Speed(b.Speed)}{Game(b)}")) + ".");
            if (steam.Count > 0)
                sb.AppendLine("What Steam downloaded, from Steam's own download log (exact: it names the game, so no guessing): " + string.Join("; ", steam.TakeLast(12).Select(d =>
                    $"{DownloadName(d)}, {(d.NewInstall ? "a new install" : "an update")} of {Units.Data(d.Bytes)}, {d.Started:d MMM h:mm tt} " + Ending(d))) + ".");
            if (big.Count > 0) sb.AppendLine("Only Steam keeps a record of what it downloaded: a big download by another launcher (Epic, EA, Ubisoft, Battle.net) can't be named.");
        }
        var drops = db.GetNetDrops(f, t);
        sb.AppendLine(drops.Count == 0 ? "The connection didn't drop." : $"The connection dropped {drops.Count} times" + (drops.Count > 10 ? " (the newest 10)" : "") + ": " + string.Join("; ", drops.TakeLast(10).Select(d =>
            $"{TimeUtil.FromUnix(d.Start):d MMM h:mm tt} for {Units.Duration(d.Seconds)} ({(d.Kind == NetDropKind.Link ? "the cable or Wi-Fi itself" : "past the PC: the router or the provider")})")) + ".");
        // The line check (1.3.0): the ping to the router and to the provider's first router, every few seconds.
        var pings = db.GetNetPings(f, t);
        if (Reports.NetLine.Of(pings) is { } line)
        {
            sb.AppendLine($"The line check (a ping every 5 seconds to {(line.Provider ? "the internet provider's first router" : "this PC's router; the provider's didn't answer")}): usually {line.Usual} ms, highest {line.Highest} ms, "
                + $"{line.LostPercent:0.#}% of pings unanswered" + (line.Provider && line.HomeUsual is int home ? $"; the home side (this PC to its router) usually {home} ms" : "")
                + ". It measures the line up to the provider, not all the way to a game's or website's server."
                + (line.Provider && line.LostPercent > 0 ? " Many provider routers answer only some pings and pass everything else on, so unanswered pings alone don't make the connection unstable: go by the drops." : ""));
            int high = Reports.NetLinePing.HighFor(line.Usual);
            // The hours it went high, each with the app uploading the most then (one filling the upload slows everything else).
            var hours = pings.GroupBy(p => TimeUtil.ToUnix(TimeUtil.FromUnix(p.Ts) is var t ? t.Date.AddHours(t.Hour) : default)).Select(g => (Hour: g.Key, Line: Reports.NetLine.Of(g))).Where(h => h.Line is { } l && l.Highest >= high).ToList();
            if (hours.Count > 0)
            {
                var uploads = db.GetNetAppHours(f, t).ToLookup(u => u.Ts);
                sb.AppendLine($"Hours the ping went past {high} ms: " + string.Join("; ", hours.TakeLast(12).Select(h =>
                {
                    var up = uploads[h.Hour].Where(u => u.Up >= Reports.NetLine.BusyUploadBytes).MaxBy(u => u.Up);
                    return $"{TimeUtil.FromUnix(h.Hour):d MMM h tt} up to {h.Line!.Highest} ms" + (up is null ? "" : $" while {name(up.App)} uploaded {Units.Data(up.Up)}");
                })) + ".");
            }
        }
        return sb.ToString();
    }

    /// <summary>How a Steam download ended, in words: "to 7:35 PM", "stopped at 10:38 PM before it finished".</summary>
    private static string Ending(GameDownload d)
    {
        string at = d.Ended.ToString(d.Ended.Date == d.Started.Date ? "h:mm tt" : "d MMM h:mm tt", CultureInfo.InvariantCulture);
        return d.How switch
        {
            DownloadEnd.Finished => $"to {at}",
            DownloadEnd.Stopped => $"until {at}, when it stopped before it finished (cancelled or uninstalled)",
            _ => $"until at least {at}, with no finish in Steam's log (still going, or it stopped)",
        };
    }

    /// <summary>A Steam download's game, or its app number when Steam no longer has the game installed.</summary>
    private static string DownloadName(GameDownload d) => d.Name ?? $"Steam app {d.AppId} (not installed now)";

    // ── When the PC was on ───────────────────────────────────────────────
    private string OnTimes(RigsightDb db, DateTime from, DateTime to)
    {
        var (f, t, said) = Span(from, to);
        var sb = new StringBuilder();
        if ((t - f) > 3 * 86400)
        {
            var use = db.GetDayUse(f, t);
            if (use.Count == 0) return $"Not recorded on {said}: the PC was off, or recording wasn't running.";
            sb.AppendLine($"The PC on {said}, day by day (on, and in use):");
            foreach (var d in use) sb.AppendLine($"  {TimeUtil.FromUnix(d.Day):ddd d MMM}: on {Units.Duration(d.OnSec)}, in use {Units.Duration(d.ActiveSec)}");
            int days = (int)Math.Round((Math.Min(t, TimeUtil.ToUnix(DateTime.Today.AddDays(1))) - f) / 86400.0);
            if (use.Count < days) sb.AppendLine($"The other {days - use.Count} days of the period have nothing recorded: the PC was off or asleep, or we weren't recording.");
            return sb.ToString();
        }
        var minutes = db.GetMinutes(f, t);
        if (minutes.Count == 0) return $"Not recorded on {said}: the PC was off, or recording wasn't running.";
        // A gap of more than three minutes is the PC off or asleep (RigSight records every minute it's on).
        var runs = new List<(long Start, long End, int Active)>();
        foreach (var m in minutes)
        {
            if (runs.Count > 0 && m.Ts - runs[^1].End <= 180) runs[^1] = (runs[^1].Start, m.Ts + 60, runs[^1].Active + m.ActiveSec);
            else runs.Add((m.Ts, m.Ts + 60, m.ActiveSec));
        }
        sb.AppendLine($"The PC on {said}. Between these stretches nothing was recorded: the PC was off or asleep, or we weren't recording (the records can't tell which):");
        if (runs.Count > 40) sb.AppendLine($"  (the newest 40 of {runs.Count} stretches; ask a shorter period for the older ones)");
        foreach (var r in runs.TakeLast(40))
            sb.AppendLine($"  {TimeUtil.FromUnix(r.Start):ddd d MMM h:mm tt} to {TimeUtil.FromUnix(r.End):h:mm tt}: on {Units.Duration(r.End - r.Start)}, in use {Units.Duration(r.Active)}");
        if (settings.Ai.Sends(AiPages.Crashes) && db.GetCrashes(f, t).Where(c => c.Kind is CrashKind.UnexpectedShutdown or CrashKind.SystemCrash).ToList() is { Count: > 0 } downs)
            sb.AppendLine("Stretches that ended in a crash or sudden shut-off: " + string.Join("; ", downs.Select(c => $"{TimeUtil.FromUnix(c.Ts):d MMM h:mm tt} {CrashExplainer.Explain(c).Title}")) + ".");
        return sb.ToString();
    }

    // ── The report, without what isn't to be sent ────────────────────────
    private static readonly HashSet<string> HeatFree = ["screen", "screen-compare", "early", "span", "streak", "stretch", "top-app", "idle-app", "gaming", "away", "memory",
        "crash", "app-crashes", "usual-problems", "usual-power", "power-cuts", "pc-problems", "no-problems"];
    private static readonly HashSet<string> AppFree = ["screen", "screen-compare", "early", "span", "streak", "away", "comfortable", "drift", "throttle", "over-limit", "hotspot",
        "usual-heat", "temps-usual", "fans-usual", "fan-stopped", "fan-slower", "fan-older", "usual-problems", "usual-power", "power-cuts", "pc-problems", "no-problems",
        "net-recap", "net-drops", "net-upload", "net-record"];
    private static readonly HashSet<string> UsageKeys = ["screen", "screen-compare", "early", "span", "streak", "stretch", "away", "record", "gaming"];
    private static readonly HashSet<string> CrashKeys = ["crash", "app-crashes", "usual-problems", "usual-power", "power-cuts", "pc-problems", "no-problems"];

    /// <summary>
    /// Leaves out of the report what Settings › Ask RigSight says not to send: it once sent a day's internet use with the
    /// Internet switch off, as the report always includes it.
    /// </summary>
    private void Trim(Report r)
    {
        var a = settings.Ai;
        if (!a.Sends(AiPages.Network))
        {
            r.Net = null;
            r.Insights.RemoveAll(i => i.Key.StartsWith("net-", StringComparison.Ordinal));
            foreach (var app in r.Apps) app.NetBytes = null;
        }
        if (!a.Sends(AiPages.Memory))
        {
            r.Insights.RemoveAll(i => i.Key == "memory");
            foreach (var app in r.Apps) { app.MemAvg = null; app.MemMax = null; }
        }
        if (!a.Sends(AiPages.Reports)) r.Insights.RemoveAll(i => UsageKeys.Contains(i.Key));
        if (!a.Sends(AiPages.Crashes))
        {
            r.Crashes.Clear();
            r.Insights.RemoveAll(i => CrashKeys.Contains(i.Key));
        }
        if (!a.Sends(AiPages.Temperatures))
        {
            r.CpuTempPeak = r.GpuTempPeak = null;
            r.Usual = null;
            r.Insights.RemoveAll(i => !HeatFree.Contains(i.Key) && !i.Key.StartsWith("net-", StringComparison.Ordinal));
            foreach (var app in r.Apps) { app.CpuTempMax = app.GpuTempMax = app.CpuTempAvg = app.GpuTempAvg = app.GpuHotMax = null; }
        }
        if (!a.Sends(AiPages.Apps))
        {
            r.Apps.Clear();
            r.Insights.RemoveAll(i => !AppFree.Contains(i.Key));
            if (r.CpuTempPeak is { } c) r.CpuTempPeak = c with { App = null };
            if (r.GpuTempPeak is { } g) r.GpuTempPeak = g with { App = null };
        }
    }
}
