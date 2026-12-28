using Rigsight.Core.Reports;
using Rigsight.Core.Stability;

namespace Rigsight.Core;

/// <summary>
/// What RigSight's notifications say, in one place (rewritten 2026-11-05, mock-up WACp8McmbKiexv12GwViVB tab 5, the
/// user's rules): the title says what happened in plain words, the most useful fact goes under it, RigSight reports what
/// it saw and never more, nothing is said twice, temperatures carry their unit (78°C: a notification is read away from
/// the app), and no "Click for the full picture." (a click on any notification opens its page).
/// </summary>
public static partial class NoticeWords
{
    /// <summary>A temperature with its unit, in the unit picked in Settings: "78°C", "172°F".</summary>
    public static string Temp(double celsius) => Units.TempShort(celsius) + (Units.Fahrenheit ? "F" : "C");

    /// <summary>A reading over its limit: its name ("CPU", "GPU", "GPU hot spot"), the reading and the limit, in °C.</summary>
    public readonly record struct Hot(string Part, double Value, double Limit);

    /// <summary>
    /// The temperature alert: "Your GPU is running hot" / "It reached 86°C with Cyberpunk 2077 running, above your 83°C limit
    /// for more than 30 seconds."; several at once: "Your CPU and GPU are running hot" / "CPU 91°C and GPU 86°C with
    /// Cyberpunk 2077 running, above your limits for more than 30 seconds."
    /// </summary>
    public static (string Title, string Body) Running(IReadOnlyList<Hot> over, int sustainSeconds, string? app)
    {
        // The hot spot is the GPU's: the title names the parts, not the readings.
        var parts = over.Select(h => h.Part == "GPU hot spot" ? "GPU" : h.Part).Distinct().ToList();
        string title = parts.Count == 1 ? Lang.T($"Your {parts[0]} is running hot") : Lang.T("Your CPU and GPU are running hot");
        string held = Long(sustainSeconds);
        if (over.Count == 1)
        {
            var h = over[0];
            string value = Temp(h.Value), limit = Temp(h.Limit);
            bool spot = h.Part == "GPU hot spot";
            string body = (spot, app is null) switch
            {
                (false, true) => Lang.T($"It reached {value}, above your {limit} limit for more than {held}."),
                (false, false) => Lang.T($"It reached {value} with {app} running, above your {limit} limit for more than {held}."),
                (true, true) => Lang.T($"Its hot spot reached {value}, above your {limit} limit for more than {held}."),
                _ => Lang.T($"Its hot spot reached {value} with {app} running, above your {limit} limit for more than {held}."),
            };
            return (title, body);
        }
        var named = over.Select(h => $"{Lang.T(h.Part)} {Temp(h.Value)}").ToList();
        string readings = named.Count == 2 ? Lang.T($"{named[0]} and {named[1]}") : Lang.T($"{string.Join(", ", named.Take(named.Count - 1))} and {named[^1]}");
        return (title, app is null ? Lang.T($"{readings}, above your limits for more than {held}.")
            : Lang.T($"{readings} with {app} running, above your limits for more than {held}."));
    }

    /// <summary>
    /// A heat alert's card later in a play, above this PC's usual in that game (1.24): "Your CPU is running hot" / "It reached
    /// 97°C, above your usual 88 to 93°C in Cyberpunk 2077."
    /// </summary>
    public static NoticeText AboveUsual(Hot h, double low, double high, string game)
    {
        bool spot = h.Part == "GPU hot spot";
        string part = spot ? "GPU" : h.Part, value = Temp(h.Value);
        string usual = Math.Round(low) == Math.Round(high) ? Temp(high) : Lang.T($"{Units.TempShort(low).TrimEnd('°')} to {Temp(high)}");
        return new(Lang.T($"Your {part} is running hot"), spot
            ? Lang.T($"Its hot spot reached {value}, above your usual {usual} in {game}.")
            : Lang.T($"It reached {value}, above your usual {usual} in {game}."))
            { Figure = Notices.NoticeFigure.Above(h.Value, low, high) };
    }

    /// <summary>"Preview a card" under the empty bell: proof that cards get through on this PC, and nothing made up.</summary>
    public static (string Title, string Body) Working() =>
        (Lang.T("Notifications are working"), Lang.T("Cards like this one show here when something needs a look."));

    /// <summary>
    /// The CPU and GPU peaks as a sentence: "The CPU peaked at 71°C and the GPU at 68°C.", or "The CPU and GPU both peaked at
    /// 70°C." (empty: neither known).
    /// </summary>
    public static string Peaks(double? cpu, double? gpu) => (cpu, gpu) switch
    {
        ({ } c, { } g) when Temp(c) == Temp(g) => Lang.T($"The CPU and GPU both peaked at {Temp(c)}."),
        ({ } c, { } g) => Lang.T($"The CPU peaked at {Temp(c)} and the GPU at {Temp(g)}."),
        ({ } c, null) => Lang.T($"The CPU peaked at {Temp(c)}."),
        (null, { } g) => Lang.T($"The GPU peaked at {Temp(g)}."),
        _ => "",
    };

    /// <summary>
    /// How long, in words, inside a notification's sentences: "48 minutes", "2 hours and 14 minutes" (the user's ruling,
    /// 2026-11-05: a notification is read as a sentence, away from the app; pages keep the short 2h 14m).
    /// </summary>
    public static string Long(double seconds) => CrashFindings.Words(seconds);

    /// <summary>
    /// A card's text with each number kept on its unit's line ("10 seconds", "1,650 rpm"): the space between them doesn't
    /// break. Only where it's drawn, so the words kept in the history stay plain.
    /// </summary>
    public static string KeepUnits(string text) => UnitGap().Replace(text, "\u00A0");

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<=\d) (?=(?:[KMGT]?B|rpm|ms|milliseconds?|seconds?|minutes?|hours?|days?|years?|milisegundos?|segundos?|minutos?|horas?|días?|años?)\b)")]
    private static partial System.Text.RegularExpressions.Regex UnitGap();

    /// <summary>A widget's timer has run its length: "Your timer is up" / "25 minutes, on Desk."</summary>
    public static (string Title, string Body) TimerUp(int minutes, string widget) =>
        (Lang.T("Your timer is up"), Lang.T($"{Long(minutes * 60.0)}, on {widget}."));

    /// <summary>A game session's end: "You played Dota 2 for 2 hours and 14 minutes" / "The CPU peaked at 71°C and the GPU at 68°C."</summary>
    public static (string Title, string Body) Session(string game, double activeSec, double? cpuPeak, double? gpuPeak) =>
        (Lang.T($"You played {Name(game)} for {Long(activeSec)}"), Peaks(cpuPeak, gpuPeak));

    /// <summary>Longest app or game name a notification's title holds whole.</summary>
    public const int NameMax = 30;

    /// <summary>
    /// An app or game's name for a notification's title, so the words after it (how long it was played, "crashed") always
    /// fit the card's two title lines: a name past <see cref="NameMax"/> letters ends at a word with "…" ("Warhammer
    /// 40,000: Space Marine 2…"). Seen 2026-11-05: "You played Phantom Blade Zero for 2h…" never said how long.
    /// </summary>
    public static string Name(string name)
    {
        name = name.Trim();
        if (name.Length <= NameMax) return name;
        int cut = name.LastIndexOf(' ', NameMax - 1);
        string head = (cut > NameMax / 2 ? name[..cut] : name[..(NameMax - 1)]).TrimEnd(' ', '-', ':', ',', '–', '—', '|', '.');
        return head + "…";
    }

    /// <summary>
    /// The day's recap: "6h 12m active yesterday" / "You spent 3 hours and 5 minutes of it in Dota 2. The CPU peaked at 78°C
    /// and the GPU at 72°C." A day of the last week by its name, an older one by its date. The title is a figure, so it
    /// keeps the short form; the sentence under it says time in words.
    /// </summary>
    public static (string Title, string Body) Recap(DateTime day, DateTime today, double activeSec, string? top, double topSec, double? cpuPeak, double? gpuPeak)
    {
        var names = Lang.Translating ? System.Globalization.CultureInfo.GetCultureInfo(Lang.Code) : System.Globalization.CultureInfo.InvariantCulture;
        string active = Units.Duration(activeSec), weekday = day.ToString("dddd", names), date = day.ToString("d MMMM", names);
        string title = (today.Date - day.Date).Days switch
        {
            1 => Lang.T($"{active} active yesterday"),
            < 7 => Lang.T($"{active} active on {weekday}"),
            _ => Lang.T($"{active} active on {date}"),
        };
        return (title, string.Join(" ", new[] { MostIn(top, topSec), Peaks(cpuPeak, gpuPeak) }.Where(s => s.Length > 0)));
    }

    /// <summary>What most of a recap's time went to: "You spent 3 hours and 5 minutes of it in Dota 2." (empty: nothing to name).</summary>
    private static string MostIn(string? top, double topSec) => top is null ? "" : Lang.T($"You spent {Long(topSec)} of it in {top}.");

    /// <summary>
    /// An app or game that crashed or froze, under its title ("Dota 2 crashed"): what the record names, then how long it had
    /// been in use ("Windows named the NVIDIA driver in the crash record. You were 48 minutes into the game."). A cause
    /// worked out from other signs keeps its confidence word ("Likely stuck waiting on Discord."). One that crashed as it was
    /// starting says only how short that was; with nothing to go on, that there isn't enough to say why. A notification never
    /// states a cause nothing was read for.
    /// </summary>
    public static string AppDown(CrashFinding? finding, bool game, double activeSec)
    {
        string time = Long(activeSec);
        string used = game ? Lang.T($"You were {time} into the game.") : Lang.T($"It had been in use for {time}.");
        if (finding is null or { AtStart: true }) return used;
        if (finding.Confidence == Confidence.NotEnough) return $"{used} {Lang.T("There isn't enough on record to say why.")}";
        string cause = finding.Recorded ?? finding.Verdict;
        return cause.Length == 0 ? used : $"{cause} {used}";
    }

    // ── The notifications round (2026-11-07, mock-up LWycKU9ZC8jzeVH8bVjPWm, written by WORDING.md) ──

    /// <summary>A difference between two temperatures with its unit, as shown: "7°C" (each side rounded first, so it adds up).</summary>
    public static string Diff(double a, double b) => Units.ShownDiff(a, b) + (Units.Fahrenheit ? "F" : "C");

    /// <summary>A page's line with its temperatures given their unit ("runs 6° hotter" → "runs 6°C hotter"): a notification is read away from the app.</summary>
    public static string WithUnit(string line) =>
        System.Text.RegularExpressions.Regex.Replace(line, @"(\d)°(?![CF])", "$1°" + (Units.Fahrenheit ? "F" : "C"));

    /// <summary>The temperature alert's last sentence when the game's usual is known: "In this game it usually sits at 69–72°C."</summary>
    public static string UsualInGame(double low, double high) =>
        Math.Round(low) == Math.Round(high) ? Lang.T($"In this game it usually sits at {Temp(low)}.")
            : Lang.T($"In this game it usually sits at {Units.TempShort(low).TrimEnd('°')}–{Temp(high)}.");

    /// <summary>
    /// A fan reading 0 rpm where it always turns: "Your GPU fan showed 0 rpm for 4 minutes" / "The GPU was at 74°C, where the
    /// fan usually turns. With the PC off, check it isn't blocked or unplugged."
    /// </summary>
    public static NoticeText FanStopped(string name, bool gpu, int minutes, double? temp)
    {
        string mins = Long(minutes * 60), check = Lang.T("With the PC off, check it isn't blocked or unplugged.");
        return gpu
            ? new(Lang.T($"Your GPU fan showed 0 rpm for {mins}"),
                (temp is double t ? Lang.T($"The GPU was at {Temp(t)}, where the fan usually turns.") : Lang.T("It usually turns when the GPU is this warm.")) + " " + check)
            : new(Lang.T($"{name} on your motherboard showed 0 rpm for {mins}"), Lang.T("It usually turns whenever your PC is on.") + " " + check);
    }

    /// <summary>
    /// A fan on a curve turning slower than usual at the same heat: "Your GPU fans spun 18% slower than usual" / "At 72°C they
    /// turned at 1,650 rpm, against 2,010 rpm in the 7 days before."
    /// </summary>
    public static NoticeText FanSlower(string name, bool gpu, double percent, double now, double was, string part, double temp, string usualLabel) => gpu
        ? new(Lang.T($"Your GPU fans spun {percent:0}% slower than usual"),
            Lang.T($"At {Temp(temp)} they turned at {now:N0} rpm, against {was:N0} rpm {usualLabel}."))
        : new(Lang.T($"{name} on your motherboard spun {percent:0}% slower than usual"),
            Lang.T($"With the {part} at {Temp(temp)} it turned at {now:N0} rpm, against {was:N0} rpm {usualLabel}."));

    /// <summary>A fan at a set speed slowing while the PC was on: "CPU Fan on your motherboard slowed to 820 rpm" / "It went from 1,200 to 820 rpm while your PC was on."</summary>
    public static NoticeText FanSlowed(string name, int from, int to) =>
        new(Lang.T($"{name} on your motherboard slowed to {to:N0} rpm"), Lang.T($"It went from {from:N0} to {to:N0} rpm while your PC was on."));

    /// <summary>Slower than months ago at the same heat: "Your GPU fans now spin 12% slower than in June" / "At 72°C they turn at 1,650 rpm, against 1,880 rpm then."</summary>
    public static NoticeText FanOlder(string name, bool gpu, double percent, double now, double was, string part, double temp, string when) => gpu
        ? new(Lang.T($"Your GPU fans now spin {percent:0}% slower than {when}"),
            Lang.T($"At {Temp(temp)} they turn at {now:N0} rpm, against {was:N0} rpm then."))
        : new(Lang.T($"{name} on your motherboard now spins {percent:0}% slower than {when}"),
            Lang.T($"With the {part} at {Temp(temp)} it turns at {now:N0} rpm, against {was:N0} rpm then."));

    /// <summary>The GPU slowing down once hot: "Your GPU slowed down for 12 minutes at 83°C" / "Its clock speed was about 9% lower than when it was cool."</summary>
    public static NoticeText Slowed(Throttling t) =>
        new(Lang.T($"Your GPU slowed down for {Long(t.Minutes * 60)} at {Temp(t.FromTemp)}"), Lang.T($"Its clock speed was about {t.DropPercent:0}% lower than when it was cool."));

    /// <summary>The same, as the last sentence of a game's summary: "The GPU slowed down for 12 minutes at 83°C."</summary>
    public static string SlowedInSummary(Throttling t) => Lang.T($"The GPU slowed down for {Long(t.Minutes * 60)} at {Temp(t.FromTemp)}.");

    /// <summary>
    /// A game hotter than its usual: "Your GPU ran hotter than usual in Crimson Desert" / "It ran at the same power as usual. At
    /// rest it's still at its usual 41°C." How hot, and its usual, are the figure the card draws under the words; the words
    /// say them where there is no figure, or nothing else to say.
    /// </summary>
    public static NoticeText Hotter(UsualHeat h)
    {
        var figure = Notices.NoticeFigure.Above(h.Now, h.Low, h.High);
        var said = new List<string>();
        if (h.SamePower) said.Add(Lang.T("It ran at the same power as usual."));
        if (h.RestNow is double rn && h.RestUsual is double ru)
            said.Add(Math.Abs(rn - ru) < 1.5 ? Lang.T($"At rest it's still at its usual {Temp(rn)}.")
                : rn > ru ? Lang.T($"At rest it's only {Diff(rn, ru)} warmer than usual.") : Lang.T($"At rest it's only {Diff(rn, ru)} cooler than usual."));
        if (figure is null || said.Count == 0)
            said.Insert(0, Lang.T($"It averaged {Temp(h.Now)}, against its usual {(Math.Round(h.Low) == Math.Round(h.High) ? Temp(h.Low) : $"{Units.TempShort(h.Low).TrimEnd('°')}–{Temp(h.High)}")}."));
        return new(Lang.T($"Your {h.Part} ran hotter than usual in {Name(h.App)}"), string.Join(" ", said)) { Figure = figure };
    }

    /// <summary>The same, as the last sentence of the game's summary: "The GPU ran 7°C hotter than usual at the same power."</summary>
    public static string HotterInSummary(UsualHeat h) => !h.SamePower ? Lang.T($"The {h.Part} ran {Diff(h.Now, h.Usual)} hotter than usual.") : Lang.T($"The {h.Part} ran {Diff(h.Now, h.Usual)} hotter than usual at the same power.");

    /// <summary>The PC's own problems past their usual: "3 graphics driver resets in the last 7 days" / "Your PC usually has none."</summary>
    public static NoticeText MoreProblems(string what, string span, int usual, double usualWeeks, double periodWeeks) =>
        new(Wording.Capital($"{what} {span}"), usual == 0 ? Lang.T("Your PC usually has none.")
            : Lang.T($"Your PC usually has {Reports.PcUsual.About(usual, usualWeeks, periodWeeks)}."));

    /// <summary>A change that made a game worse, its headline with the unit, and what it's compared with.</summary>
    public static NoticeText WorseChange(ChangeResult r)
    {
        string context = WithUnit(r.Context).Trim();
        if (context.Length > 0 && !context.EndsWith('.')) context += ".";
        return new(WithUnit(r.Said), Wording.Capital(context));
    }

    /// <summary>A drive whose own health check (SMART) reports a failure.</summary>
    public static NoticeText DriveFailing(string drive) =>
        new(Lang.T($"Your {drive} reports poor health"), Lang.T("Its own health check says Bad. Back it up now."));

    /// <summary>A drive whose health check turned Caution without bad sectors to name.</summary>
    public static NoticeText DriveCaution(string drive) =>
        new(Lang.T($"Your {drive} reports early warning signs"), Lang.T("Its own health check says Caution. Keep a backup of what's on it."));

    /// <summary>
    /// A drive's bad sectors, the first or more than before: "Your Samsung SSD reports 3 reallocated sectors" / "It had none
    /// before. Keep a backup of what's on it." Several kinds together are bad sectors in the title, each named under it.
    /// </summary>
    /// <param name="sectors">Its count of each kind it has.</param>
    /// <param name="before">How many it had when last said; null where that isn't known.</param>
    public static NoticeText DriveSectors(string drive, IReadOnlyList<(SectorKind Kind, long Count)> sectors, long? before)
    {
        string title = sectors is [var (kind, n)]
            ? (kind, n) switch
            {
                (SectorKind.Reallocated, 1) => Lang.T($"Your {drive} reports 1 reallocated sector"),
                (SectorKind.Reallocated, _) => Lang.T($"Your {drive} reports {n:N0} reallocated sectors"),
                (SectorKind.Pending, 1) => Lang.T($"Your {drive} reports 1 pending sector"),
                (SectorKind.Pending, _) => Lang.T($"Your {drive} reports {n:N0} pending sectors"),
                (_, 1) => Lang.T($"Your {drive} reports 1 unreadable sector"),
                _ => Lang.T($"Your {drive} reports {n:N0} unreadable sectors"),
            }
            : Lang.T($"Your {drive} reports {sectors.Sum(s => s.Count):N0} bad sectors");
        var said = new List<string>();
        if (sectors.Count > 1) said.Add(Lang.T($"It counts {Wording.JoinAnd([.. sectors.Select(s => Sectors(s.Kind, s.Count))])}."));
        if (before is long was) said.Add(was == 0 ? Lang.T("It had none before.") : Lang.T($"It had {was:N0} before."));
        said.Add(Lang.T("Keep a backup of what's on it."));
        return new(title, string.Join(" ", said));
    }

    /// <summary>"3 reallocated": one kind of bad sector, as a drive's Storage card lists it.</summary>
    private static string Sectors(SectorKind kind, long count) => kind switch
    {
        SectorKind.Reallocated => Lang.T($"{count:N0} reallocated"),
        SectorKind.Pending => Lang.T($"{count:N0} pending"),
        _ => Lang.T($"{count:N0} unreadable"),
    };

    /// <summary>An SSD reporting almost all of its rated life used: "It has 8% of its rated life left. Keep a backup of what's on it."</summary>
    public static NoticeText DriveWorn(string drive, double left) =>
        new(Lang.T($"Your {drive} reports most of its rated life used"), Lang.T($"It has {left:0}% of its rated life left. Keep a backup of what's on it."));

    /// <summary>A drive at or past its own warning temperature: "Your Samsung SSD 980 is running hot" / "It reached 72°C, above its own 70°C warning point."</summary>
    public static NoticeText DriveHot(string drive, double temp, double warning) =>
        new(Lang.T($"Your {drive} is running hot"), temp > warning
            ? Lang.T($"It reached {Temp(temp)}, above its own {Temp(warning)} warning point.")
            : Lang.T($"It reached {Temp(warning)}, its own warning point."));

    /// <summary>
    /// A wireless device's battery running low: "Your G309 LIGHTSPEED battery is at 15%" / "It was last at 100% 6 days ago."; a
    /// device that reports only a level: "Your Xbox controller battery is low" / "Xbox controllers only report Full, Medium,
    /// Low and Empty." A second line only where it teaches something.
    /// </summary>
    public static NoticeText DeviceLow(string device, double value, DateTime? lastFull, bool xbox, DateTime now)
    {
        string title = value >= 0 ? Lang.T($"Your {device} battery is at {Math.Round(value):0}%") : Lang.T($"Your {device} battery is low");
        string body = lastFull is DateTime full ? Lang.T($"It was last at 100% {Ago(full, now)}.")
            : xbox && value < 0 ? Lang.T("Xbox controllers only report Full, Medium, Low and Empty.") : "";
        return new(title, body) { Fill = value >= 0 ? value / 100 : null, AlmostEmpty = Units.BatteryState(value) == 0 };
    }

    /// <summary>How long ago, in words for a sentence: "today", "yesterday", "9 hours ago", "6 days ago".</summary>
    internal static string Ago(DateTime at, DateTime now)
    {
        var span = now - at;
        if (span.TotalHours < 1) return Lang.T("less than an hour ago");
        if (span.TotalHours < 24) return (int)span.TotalHours == 1 ? Lang.T("1 hour ago") : Lang.T($"{(int)span.TotalHours} hours ago");
        int days = (now.Date - at.Date).Days;
        return days <= 1 ? Lang.T("yesterday") : Lang.T($"{days} days ago");
    }

    /// <summary>
    /// An SSD passing half or a quarter of its rated life: "Your KINGSTON SA400 has half its rated life left" / "It uses about
    /// 8% a year, so at this pace that's around 6 more years." (without a pace yet: how much it has left).
    /// </summary>
    public static NoticeText DriveLife(string drive, int mark, double left, double? perYear) =>
        new(mark == 50 ? Lang.T($"Your {drive} has half its rated life left") : Lang.T($"Your {drive} has a quarter of its rated life left"),
            perYear is double p && p >= 0.5
                ? Lang.T($"It uses about {p:0}% a year, so at this pace that's around {Math.Max(1, Math.Round(left / p)):0} more years.")
                : Lang.T($"It has {left:0}% of its rated life left, by its own count."));

    /// <summary>
    /// A chip that sits further above its rest under the same load than in its first weeks (Wear): "Your CPU runs hotter
    /// under load than it used to" / "At the same load it now sits 18°C above its resting temperature, against 14°C in late
    /// September."
    /// </summary>
    public static NoticeText RunsHotter(string part, double gapNow, double gapThen, string when) =>
        new(Lang.T($"Your {part} runs hotter under load than it used to"),
            Lang.T($"At the same load it now sits {Units.TempGap(gapNow)}{(Units.Fahrenheit ? "F" : "C")} above its resting temperature, against {Units.TempGap(gapThen)}{(Units.Fahrenheit ? "F" : "C")} in {when}."));

    /// <summary>
    /// A drive almost full: "Your C drive is almost full" / "It has 8 GB free of 476 GB."
    /// </summary>
    public static NoticeText DriveFull(char letter, long freeBytes, long totalBytes) =>
        new(Lang.T($"Your {letter} drive is almost full"), Lang.T($"It has {Space(freeBytes)} free of {Space(totalBytes)}."))
            { Fill = totalBytes > 0 ? 1 - (double)freeBytes / totalBytes : null };

    /// <summary>A drive's space with no ".0": "8 GB", "8.4 GB", and past 100 GB whole ("476 GB").</summary>
    private static string Space(long bytes) => bytes switch
    {
        >= 1L << 40 => $"{bytes / (double)(1L << 40):0.##} TB",
        >= 100L << 30 => $"{bytes / (double)(1L << 30):0} GB",
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.#} GB",
        _ => Units.Bytes(bytes),
    };

    /// <summary>
    /// RivaTuner installed but off for a while on a PC that plays games, so no game's FPS is being recorded: "RivaTuner
    /// isn't running" / "FPS isn't being recorded. Click to start it." The click
    /// starts it. The user, 2026-11-14: "rivatuner was turned off and i did not even know it"; said of RivaTuner, not of
    /// one game ("i want it generic").
    /// </summary>
    public static NoticeText RivaTunerOff() =>
        new(Lang.T("RivaTuner isn't running"), Lang.T("FPS isn't being recorded. Click to start it."));

    /// <summary>An app whose memory keeps growing: "Google Chrome's memory use grew by 7.1 GB" / "It went from 2.1 GB to 9.2 GB in 3 hours, and hasn't come back down."</summary>
    public static NoticeText MemoryGrowing(string app, long fromBytes, long toBytes, double seconds)
    {
        // From the two as shown, so the title is what the sentence under it adds up to.
        long Shown(long bytes) => bytes >= 1L << 30 ? (long)(Math.Round(bytes / (double)(1L << 30), 1) * (1L << 30)) : bytes;
        return new(Lang.T($"{Name(app)}'s memory use grew by {Units.Bytes(Shown(toBytes) - Shown(fromBytes))}"),
            Lang.T($"It went from {Units.Bytes(fromBytes)} to {Units.Bytes(toBytes)} in {Long(seconds)}, and hasn't come back down."));
    }

    /// <summary>A new app starting with Windows, as the Timeline records it: its own title ("FACEIT now starts with Windows") / "It was added at 4:12 PM."</summary>
    public static NoticeText StartsWithWindows(string title, DateTime at, DateTime now)
    {
        string clock = TimeText.At(at, "h:mm tt");
        return new(title, at.Date == now.Date ? Lang.T($"It was added at {clock}.") : at.Date == now.Date.AddDays(-1) ? Lang.T($"It was added yesterday at {clock}.")
            : Lang.T($"It was added on {at:dddd} at {clock}."));
    }

    /// <summary>
    /// The last 7 days' recap: "31h 20m active in the last 7 days" / "You spent 9 hours and 5 minutes of it in Crimson
    /// Desert. You were active 4 hours less than in the 7 days before." The title is a figure, so it keeps the short form.
    /// </summary>
    public static (string Title, string Body) Weekly(double activeSec, string? top, double topSec, double? beforeSec)
    {
        string title = Lang.T($"{Units.Duration(activeSec)} active in the last 7 days");
        var parts = new List<string>();
        if (top is not null) parts.Add(MostIn(top, topSec));
        if (beforeSec is double b && Math.Abs(activeSec - b) >= 1800)
        {
            string by = Long(Math.Round(Math.Abs(activeSec - b) / 1800) * 1800);
            parts.Add(activeSec < b ? Lang.T($"You were active {by} less than in the 7 days before.") : Lang.T($"You were active {by} more than in the 7 days before."));
        }
        return (title, string.Join(" ", parts));
    }

    /// <summary>The PC-wide problem's title, a sentence: "Your PC shut off suddenly", "Windows crashed with a blue screen".</summary>
    public static string PcDownTitle(CrashKind kind) => kind switch
    {
        CrashKind.SystemCrash => Lang.T("Windows crashed with a blue screen"),
        CrashKind.GpuDriverReset => Lang.T("The graphics driver was reset"),
        _ => Lang.T("Your PC shut off suddenly"),
    };

    /// <summary>
    /// Under it, when and why, without saying what happened twice: "It happened on Wednesday at 9:14 PM, likely a power
    /// cut." With no finding, when and Windows' own reason.
    /// </summary>
    public static string PcDownBody(DateTime at, DateTime now, CrashFinding? finding, string? reason)
    {
        string clock = TimeText.At(at, "h:mm tt");
        string when = at.Date == now.Date ? Lang.T($"at {clock}") : at.Date == now.Date.AddDays(-1) ? Lang.T($"yesterday at {clock}")
            : Lang.T($"on {at:dddd} at {clock}");
        if (finding is null) return $"{Lang.T($"It happened {when}.")}{(string.IsNullOrEmpty(reason) ? "" : " " + reason)}";
        string head = Lang.T($"It happened {when}") + Wording.CauseAfter(finding.Confidence, finding.Why) + ".";
        return finding.Confidence == Confidence.NotEnough ? $"{head} {Lang.T("There isn't enough on record to say why.")}" : head;
    }

    /// <summary>A close-up started (issue #20): how to stop it.</summary>
    public static (string Title, string Body) CloseUpStarted(string shortcut, int minutes) =>
        (Lang.T("Recording a close-up"), shortcut.Length > 0
            ? Lang.T($"Press {shortcut} to stop. It stops by itself after {minutes} minutes.")
            : Lang.T($"It stops by itself after {minutes} minutes."));

    /// <summary>A close-up's report saved: what it found, in one sentence.</summary>
    public static (string Title, string Body) CloseUpReady(CloseUps.CloseUpReport r)
    {
        if (r.Outcome == CloseUps.CloseUpOutcome.Failed)
            return (Lang.T("The close-up couldn't be worked out"), Lang.T("Nothing could be read from what it recorded."));
        string title = r.Game is { } game ? Lang.T($"Your close-up of {game} is ready") : Lang.T("Your close-up is ready");
        if (r.Outcome == CloseUps.CloseUpOutcome.Incomplete) return (title, Lang.T("Part of it is missing, because Windows dropped some of its events."));
        if (r.IsGame)
        {
            int n = r.Slow.Count;
            if (n == 0) return (title, Lang.T("No slow frames in it."));
            long ms = (long)Math.Round(r.ExtraTotal);
            return (title, n == 1 ? Lang.T($"1 slow frame, {ms} milliseconds longer than usual.") : Lang.T($"{n} slow frames, {ms} milliseconds longer than usual in all."));
        }
        int sounds = r.Moments.Count(m => m.Kind == CloseUps.MomentKind.SoundLost), marks = r.Moments.Count(m => m.Kind == CloseUps.MomentKind.Marked),
            delays = r.Moments.Count(m => m.Kind == CloseUps.MomentKind.DriverDelay);
        if (sounds + marks + delays == 0) return (title, Lang.T("No long driver delays, sound dropouts or marked moments in it."));
        var parts = new List<string>();
        if (sounds > 0) parts.Add(sounds == 1 ? Lang.T("1 sound dropout") : Lang.T($"{sounds} sound dropouts"));
        if (marks > 0) parts.Add(marks == 1 ? Lang.T("1 moment you marked") : Lang.T($"{marks} moments you marked"));
        if (delays > 0) parts.Add(delays == 1 ? Lang.T("1 long driver delay") : Lang.T($"{delays} long driver delays"));
        var said = Wording.JoinAnd(parts);
        return (title, char.ToUpperInvariant(said[0]) + said[1..] + ".");
    }
}
