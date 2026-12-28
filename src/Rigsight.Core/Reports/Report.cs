using Rigsight.Core.Data;
using Rigsight.Core.Settings;
using Rigsight.Core.Stability;

namespace Rigsight.Core.Reports;

/// <summary>The kinds of period a report covers. Custom: any whole hours, from one date and time to another.</summary>
public enum ReportRange { Day, Week, Month, Year, Custom }

public sealed record Peak(double Value, DateTime Time, string? App);

public enum InsightTone { Neutral, Good, Warn, Hot }

/// <summary>One plain-language observation, e.g. "Your GPU spent 48 minutes over 75°, nearly all of it on Rematch."</summary>
/// <param name="Key">What it's about ("screen", "top-app", "peak"…), so a page can leave out what it already shows.</param>
/// <param name="Priority">Higher comes first; warnings rank above trivia.</param>
/// <param name="Detail">The numbers behind it, for whoever wants to check ("Rematch 46 min · Chrome 2 min").</param>
public sealed record Insight(string Icon, string Text, InsightTone Tone = InsightTone.Neutral, string Key = "", int Priority = 50, string Detail = "")
{
    /// <summary>The detail for a tooltip: none when there's nothing to add (a bound tooltip of "" would show an empty box).</summary>
    public string? DetailOrNull => Detail.Length == 0 ? null : Detail;

    /// <summary>
    /// The line as one statement, for Home, where it's read at a glance ("Crimson Desert runs 8° hotter than usual"); the
    /// full sentence (<see cref="Text"/>) is where it opens and on Reports.
    /// </summary>
    public string? Short { get; init; }

    /// <summary>What Home shows: the one statement, or the sentence where a line has no shorter form.</summary>
    public string Line => Short ?? Text;

    /// <summary>Where the line opens, when that page shows something the line can't (see <see cref="InsightLinks"/>).</summary>
    public InsightOpens Opens { get; init; }
    public bool CanOpen => Opens != InsightOpens.None;

    /// <summary>
    /// The question this line raises, for a new chat's starters ("Why does Discord keep crashing?"), written where the
    /// line's figures are at hand; none for a line that's a complete fact (time in games, a break).
    /// </summary>
    public string? Ask { get; init; }

    /// <summary>The page whose records answer <see cref="Ask"/> (an <see cref="Ai.AiPages"/> name).</summary>
    public string AskPage { get; init; } = "";

    /// <summary>The game a line is about (its name as shown), which the line opens on the Games page.</summary>
    public string? Game { get; init; }

    /// <summary>The fan a fan line is about (its name as the sensor gives it), so a page finds its line without reading the words.</summary>
    public string? FanName { get; init; }

    /// <summary>Whether that fan is the GPU's.</summary>
    public bool FanGpu { get; init; }

    /// <summary>
    /// What a notification about this line says (title and sentence, temperatures with their unit), written where the
    /// line's figures are at hand, as <see cref="Ask"/> is; null for a line that never becomes a notification. The agent
    /// sends it (Notices.NoticeChecks), so a notification and the line it comes from always agree.
    /// </summary>
    public NoticeText? Notice { get; init; }
}

/// <summary>A notification's words: its title (what happened) and the sentence under it (the most useful fact).</summary>
public sealed record NoticeText(string Title, string Body)
{
    /// <summary>
    /// The one figure the card draws against its usual under the words (1.23.0), for a notice that says one; null for
    /// the rest. Built with the words, from the same figures.
    /// </summary>
    public Notices.NoticeFigure? Figure { get; init; }

    /// <summary>How full the battery or drive it's about is, 0 to 1, for the card's picture (1.24); null for the rest.</summary>
    public double? Fill { get; init; }

    /// <summary>A device's battery at 5% or less (or Empty): red on the card, where one at 15% (or Low) is amber.</summary>
    public bool AlmostEmpty { get; init; }
}

/// <summary>The three kinds of bad sector a drive counts.</summary>
public enum SectorKind { Reallocated, Pending, Unreadable }

/// <summary>A page a line opens: the proof of something that moved, or an event to look at.</summary>
public enum InsightOpens { None, Usual, Crashes, Temperatures, Fans, Network, Storage, Game, Startup, YourUsual, Sensors, Slow }

/// <summary>Minutes a part spent over its warm line (<see cref="Report.HotLine"/>) put down to one app.</summary>
public sealed record HotShare(string App, int Minutes);

/// <summary>
/// Work an app did in the background: the longest run of minutes it kept the CPU (or GPU) under heavy load while
/// another app was in front.
/// </summary>
public sealed record BackgroundWork(string App, string FrontApp, AppCategory FrontCategory, DateTime Start, int Minutes, bool Gpu);

public enum RecordKind { LongestGameSession, HottestGpu, HottestCpu, MostScreenTime }

/// <summary>A record this period set: the value (formatted), the app if any, and how many days back it holds (30, 90 or 365).</summary>
public sealed record RecordNote(RecordKind Kind, string Value, string? App, int Days);

/// <summary>
/// One app working the GPU hard, steadily: its minutes at heavy GPU load past the first ten of each run (still warming
/// up then), on how many days, and the average temperatures and GPU power over them. The same game at steady load is
/// the one like-for-like way to compare temperatures across time: a lighter game, a warm-up or a menu isn't.
/// </summary>
public sealed record SteadyLoad(long AppId, string App, int Minutes, int Days, double Gpu, double? Cpu, double? GpuPower)
{
    /// <summary>The CPU's average power over the same minutes: what its temperature is compared at.</summary>
    public double? CpuPower { get; init; }

    /// <summary>
    /// Two averages of a part's power are the same load: within <paramref name="share"/> of each other, or read on neither
    /// side (the same game then says it alone, and no text says "at the same power", see <see cref="PowerRead"/>). Read on
    /// one side only, they can't be compared.
    /// </summary>
    public static bool SameLoad(double? a, double? b, double share) =>
        (a, b) switch
        {
            (null, null) => true,
            (double x, double y) when y > 0 => Math.Abs(x - y) / y <= share,
            _ => false,
        };

    /// <summary>A part's power was read on both sides, so "at the same power" can be said.</summary>
    public static bool PowerRead(double? a, double? b) => a is > 0 && b is > 0;

    /// <summary>Two stretches of the same app's steady load as one (a day and the week before it).</summary>
    public static SteadyLoad Merge(SteadyLoad a, SteadyLoad b)
    {
        int n = a.Minutes + b.Minutes;
        static double? W(double? x, int nx, double? y, int ny) => x is null ? y : y is null ? x : (x * nx + y * ny) / (nx + ny);
        return new SteadyLoad(a.AppId, a.App, n, a.Days + b.Days, (a.Gpu * a.Minutes + b.Gpu * b.Minutes) / n,
            W(a.Cpu, a.Minutes, b.Cpu, b.Minutes), W(a.GpuPower, a.Minutes, b.GpuPower, b.Minutes)) { CpuPower = W(a.CpuPower, a.Minutes, b.CpuPower, b.Minutes) };
    }
}

/// <summary>
/// How a PC ran some months ago: each app's steady load and the temperatures at rest then (the room's measure), from
/// <see cref="From"/> to <see cref="To"/>.
/// </summary>
public sealed record ThenHeat(List<SteadyLoad> Steady, LoadTemps? Rest, DateTime From, DateTime To);

/// <summary>
/// A fan over a period, for telling a stopped fan from one that's meant to be still: the minutes it should have been
/// turning (for a GPU fan, the GPU at 70° or more: below that many stop on purpose; for any other, whenever the PC was
/// on), how many of them it read 0 rpm, and the longest run of those, when it started and how hot the part got in it.
/// </summary>
public sealed record FanStat(string Name, string Hardware, bool Gpu, int SpinMinutes, int StoppedMinutes, int LongestStop, DateTime? StopStart, double? StopTemp)
{
    /// <summary>What the fan's speed goes with over the period (see <see cref="FanAnalysis"/>).</summary>
    public FanFollows Follows { get; init; }

    /// <summary>A fan at a set speed (<see cref="FanFollows.Steady"/>): its usual speed while turning (the median).</summary>
    public int? SteadyRpm { get; init; }

    /// <summary>
    /// Its slow end while turning (the 10th percentile): a fan at a set speed that slowed partway through the period
    /// shows here, while the period as a whole no longer counts as steady.
    /// </summary>
    public int? SlowRpm { get; init; }

    /// <summary>
    /// The biggest slowdown while the PC stayed on (within one run of minutes, no restart between): its speed at the run's
    /// start and at its end. A fan can't wear while the PC is off, and the BIOS needs a restart, so a fan that is simply
    /// slower from the start of a run was most likely set so.
    /// </summary>
    public (int From, int To)? RunDrop { get; init; }

    /// <summary>
    /// A fan on a curve: its speed at each temperature of the chip it follows (2° steps), per app working that chip, under
    /// steady heavy load only (past the first minutes of a run, while turning), so two periods compare speed at the same
    /// heat in the same game. (Some cards turn their fans up for memory heat too, which differs from game to game.)
    /// </summary>
    public IReadOnlyDictionary<(long App, int Temp), FanBin> Curve { get; init; } = new Dictionary<(long App, int Temp), FanBin>();
}

/// <summary>A fan's minutes at one temperature step, and its average speed in them.</summary>
public sealed record FanBin(int Minutes, double Rpm);

/// <summary>Minutes a chip ran its clocks down while hot under load, by how much, and from what temperature.</summary>
public sealed record Throttling(int Minutes, double DropPercent, double FromTemp);

/// <summary>Your usual on this weekday: the same weekday over the weeks before.</summary>
public sealed record WeekdayUsual(DayOfWeek Day, int Days, double ActiveSec, double GamingSec)
{
    /// <summary>The usual active seconds in each hour of that weekday (24 of them), for the Day graph's dashed line.</summary>
    public double[] Hours { get; init; } = new double[24];
}

/// <summary>What the insights compare a period with beyond the week before it.</summary>
public sealed record InsightContext(WeekdayUsual? Weekday = null, ThenHeat? Then = null, ThenFans? Fans = null);

/// <summary>
/// The fans' curves a few months ago (the same days as <see cref="ThenHeat"/>, from fan_curve_day), by fan name and
/// hardware as <see cref="FanStat"/> has them, and the day in the middle of their minutes (for "in June").
/// </summary>
public sealed record ThenFans(IReadOnlyDictionary<(string Name, string Hardware), IReadOnlyDictionary<(long App, int Temp), FanBin>> Curves, DateTime Mid);

public sealed class AppStat
{
    public long Id { get; init; }
    public string Exe { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Path { get; init; }
    public AppCategory Category { get; init; }

    public double ActiveSec { get; set; }
    public double AwaySec { get; set; }
    public double BackgroundSec { get; set; }
    public double MinimizedSec { get; set; }
    public double OpenSec => ActiveSec + AwaySec + BackgroundSec + MinimizedSec;

    public double? CpuTempAvg { get; set; }
    public double? CpuTempMax { get; set; }
    public double? GpuTempAvg { get; set; }
    public double? GpuTempMax { get; set; }
    public double? GpuHotMax { get; set; }
    public double? CpuVoltMax { get; set; }
    public double? GpuVoltMax { get; set; }
    public double? CpuPowerMax { get; set; }
    public double? GpuPowerMax { get; set; }
    public double? GpuLoadAvg { get; set; }
    public double? CpuAvg { get; set; }
    public double? CpuMax { get; set; }
    public double? MemAvg { get; set; }
    public double? MemMax { get; set; }

    /// <summary>What it downloaded and uploaded over the period (bytes), where the period has internet use recorded.</summary>
    public long? NetBytes { get; set; }

    public int SessionCount { get; set; }
    public double LongestSessionSec { get; set; }
}

public sealed class SessionInfo
{
    public long AppId { get; init; }
    public string Name { get; init; } = "";
    public string Exe { get; init; } = "";
    public string? Path { get; init; }
    public AppCategory Category { get; init; }
    public DateTime Start { get; init; }
    public DateTime End { get; init; }
    public double ActiveSec { get; init; }
    public double? CpuTempMax { get; init; }
    public double? GpuTempMax { get; init; }
    public bool IsGame { get; init; }
}

public sealed class TimelineSegment
{
    public DateTime Start { get; init; }
    public DateTime End { get; set; }
    public long? AppId { get; init; }
    public string? App { get; init; }
    public AppCategory Category { get; init; }
    public bool Away { get; init; }
}

/// <summary>Average temperatures over the minutes that matched a load condition (Minutes of them).</summary>
public sealed record LoadTemps(double? Cpu, double? Gpu, int Minutes);

/// <summary>A stretch of use without a break of 5 minutes or more, and the app mostly in front.</summary>
public sealed record Stretch(DateTime Start, DateTime End, string? App)
{
    public double Seconds => (End - Start).TotalSeconds;
}

/// <summary>
/// A minute of the temperature curve: its average for each part, and its highest and lowest (the lowest is kept since
/// 0.16.1: an older minute has none, and a line of lowest readings stops there rather than pass an average off as one).
/// </summary>
public sealed record TempPoint(DateTime Time, double? Cpu, double? Gpu,
    double? CpuHigh = null, double? GpuHigh = null, double? CpuLow = null, double? GpuLow = null)
{
    /// <summary>The CPU's value as the curve draws it: the minute's average ("Avg"), highest ("High") or lowest ("Low").</summary>
    public double? CpuFor(string plot) => plot == "High" ? CpuHigh : plot == "Low" ? CpuLow : Cpu;

    /// <summary>The GPU's value as the curve draws it (see <see cref="CpuFor"/>).</summary>
    public double? GpuFor(string plot) => plot == "High" ? GpuHigh : plot == "Low" ? GpuLow : Gpu;
}

/// <summary>
/// One bar of the Reports graphs: an hour (a day's report), a day (a week, a month) or a month (a year). <see cref="Day"/>
/// is its start.
/// </summary>
public sealed class DayBucket
{
    public DateTime Day { get; init; }
    public double OnSec { get; set; }
    public double ActiveSec { get; set; }
    public double? CpuTempAvg { get; set; }
    public double? CpuTempMax { get; set; }
    /// <summary>The lowest of its minutes' lowest readings (null where only the daily or hourly totals are kept).</summary>
    public double? CpuTempMin { get; set; }
    public double? GpuTempAvg { get; set; }
    public double? GpuTempMax { get; set; }
    public double? GpuTempMin { get; set; }
    public Dictionary<AppCategory, double> ActiveByCategory { get; } = [];
    public string? TopApp { get; set; }

    /// <summary>The apps longest in front, longest first (up to three): the Active time hover lists them, the temperature hover says the first two.</summary>
    public List<FrontApp> Front { get; } = [];
}

/// <summary>An app in front for <see cref="Sec"/> seconds of a bar.</summary>
public sealed record FrontApp(string Name, string? Path, double Sec, bool IsGame);

public sealed class Report
{
    public ReportRange Range { get; init; }
    public DateTime From { get; init; }
    public DateTime To { get; init; }
    public bool HasData { get; set; }

    /// <summary>When this report was read: minutes after it (and the minute in progress) aren't in it yet.</summary>
    public DateTime BuiltAt { get; init; } = DateTime.Now;

    public double OnSec { get; set; }
    public double ActiveSec { get; set; }
    public double AwaySec { get; set; }

    /// <summary>The internet over the period (a day, week, month or year; null otherwise, or before any was recorded).</summary>
    public NetReport? Net { get; set; }

    /// <summary>
    /// Time left on with nobody there, in unbroken stretches of <see cref="LongAwayMinutes"/> or more with nothing working
    /// hard (a render or a download left running is work, not the PC sitting there).
    /// </summary>
    public double LongAwaySec { get; set; }
    public const int LongAwayMinutes = 30;

    public double? CpuTempAvg { get; set; }
    public double? GpuTempAvg { get; set; }
    public double? CpuLoadAvg { get; set; }
    public double? GpuLoadAvg { get; set; }

    public Peak? CpuTempPeak { get; set; }
    public Peak? GpuTempPeak { get; set; }
    /// <summary>The CPU's busiest minute (its average load, in percent) and the app doing the work then.</summary>
    public Peak? CpuLoadPeak { get; set; }

    /// <summary>The highest minute averages: how hot a chip held, not a moment's spike (as <see cref="CpuTempPeak"/> can be).</summary>
    public double? CpuTempHeld { get; set; }
    public double? GpuTempHeld { get; set; }
    public Peak? GpuHotPeak { get; set; }
    public Peak? CpuVoltPeak { get; set; }
    public Peak? GpuVoltPeak { get; set; }
    public Peak? CpuPowerPeak { get; set; }
    public Peak? GpuPowerPeak { get; set; }

    /// <summary>The most memory in use at once (GB), with the app in front then; null when the period is read by days.</summary>
    public Peak? RamPeak { get; set; }

    /// <summary>
    /// What the CPU and the graphics card drew over the period (watt-hours), from each minute's average power; null
    /// when neither was read, or the period is read by days. Those two parts only: the screen, the drives and the
    /// power supply's own loss aren't measured.
    /// </summary>
    public double? EnergyWh { get; set; }
    /// <summary>The CPU's and the graphics card's own parts of <see cref="EnergyWh"/>, and the minutes it was read over.</summary>
    public double? CpuEnergyWh { get; set; }
    public double? GpuEnergyWh { get; set; }
    public int PoweredMinutes { get; set; }

    public double GamingSec { get; set; }
    public DateTime? FirstActive { get; set; }
    public DateTime? LastActive { get; set; }
    /// <summary>First use from 5 AM on (earlier use is the night before running late).</summary>
    public DateTime? DayStart { get; set; }
    /// <summary>End of the last use before 5 AM, if the night before ran late.</summary>
    public DateTime? LateUntil { get; set; }
    public Stretch? LongestStretch { get; set; }

    /// <summary>
    /// Temperatures at rest: someone at the PC, nothing working the CPU or GPU, and a quarter of an hour since either
    /// last worked hard (a GPU cooling down from a game isn't at rest). They follow the room.
    /// </summary>
    public LoadTemps? RestTemps { get; set; }

    /// <summary>Each app's steady heavy GPU load (see <see cref="SteadyLoad"/>), most minutes first.</summary>
    public List<SteadyLoad> Steady { get; set; } = [];

    /// <summary>Gpu = average hot-spot-minus-core gap under steady heavy GPU load (Minutes of it).</summary>
    public LoadTemps? HotSpotGap { get; set; }

    /// <summary>Minutes a chip averaged at or over its alert limit (a moment's spike doesn't count, as it doesn't for the alert).</summary>
    public int CpuOverLimitMin { get; set; }
    public int GpuOverLimitMin { get; set; }

    /// <summary>Over this, a minute counts as hot (its highest reading): what the hot minutes by app are counted from.</summary>
    public const double HotLine = 75;

    /// <summary>Minutes over <see cref="HotLine"/>, and how they split between the apps working the part (unknown ones left out).</summary>
    public int CpuHotMinutes { get; set; }
    public int GpuHotMinutes { get; set; }
    public List<HotShare> CpuHotByApp { get; set; } = [];
    public List<HotShare> GpuHotByApp { get; set; } = [];

    /// <summary>The longest run of heavy work an app did while another was in front, if any lasted.</summary>
    public BackgroundWork? BackgroundWork { get; set; }

    /// <summary>What was going on just before each crash (by crash ID), when there were any.</summary>
    public Dictionary<long, CrashContext> CrashContexts { get; set; } = [];

    /// <summary>What most likely happened in each crash, and how sure that is (by crash ID): what the crash insight says.</summary>
    public Dictionary<long, Stability.CrashFinding> CrashFindings { get; set; } = [];

    /// <summary>Records this period set against the days before it, and how many days in a row screen time beat its usual.</summary>
    public List<RecordNote> Records { get; set; } = [];
    public int StreakDays { get; set; }

    public List<FanStat> Fans { get; set; } = [];
    public Throttling? GpuThrottle { get; set; }

    /// <summary>
    /// The period against what is normal for this PC (see <see cref="PcUsual"/>): for a day, the 7 days to its end;
    /// null for a year.
    /// </summary>
    public PcUsual? Usual { get; set; }

    /// <summary>
    /// The game in front for the last minutes of a period still going on: its session isn't over, so it isn't among
    /// <see cref="Sessions"/> yet.
    /// </summary>
    public string? GameOngoing { get; set; }

    /// <summary>Days in <see cref="Days"/> with anything recorded (for daily averages).</summary>
    public int DaysWithData => Days.Count(d => d.OnSec > 0);

    public List<AppStat> Apps { get; set; } = [];
    public List<SessionInfo> Sessions { get; set; } = [];
    public List<TimelineSegment> Timeline { get; set; } = [];
    public List<TempPoint> Temps { get; set; } = [];
    public List<DayBucket> Days { get; set; } = [];

    /// <summary>A day's report: the usual active seconds in each of its hours on that weekday (null with too few such days).</summary>
    public double[]? UsualHours { get; set; }

    /// <summary>The weekday <see cref="UsualHours"/> is the usual of ("Usual Thursday").</summary>
    public DayOfWeek? UsualDay { get; set; }
    public Dictionary<AppCategory, double> ActiveByCategory { get; } = [];
    public List<CrashEvent> Crashes { get; set; } = [];
    public List<Insight> Insights { get; set; } = [];

    /// <summary>
    /// "Thu 25 Sep, 8 AM – Fri 26 Sep, 1 AM"; the day once when it's the same day ("Thu 25 Sep, 8 AM – 11 PM"); the year on
    /// both ends when either isn't this year ("Thu 25 Sep 2025, 12 AM – Thu 17 Sep 2026, 11 AM").
    /// </summary>
    public static string CustomTitle(DateTime from, DateTime to)
    {
        static string Hour(DateTime t) => t.ToString(t.Minute == 0 ? TimeText.Fit("h tt") : TimeText.Fit("h:mm tt"));
        // Ending at midnight belongs to the day it ends (Thu 8 AM – 12 AM), not the next.
        var lastDay = to.TimeOfDay == TimeSpan.Zero && to > from ? to.AddDays(-1).Date : to.Date;
        bool years = from.Year != DateTime.Today.Year || lastDay.Year != DateTime.Today.Year;
        string Day(DateTime t) => t.ToString(years ? "ddd d MMM yyyy" : "ddd d MMM");
        // Over three months it's read in whole days (see ReportBuilder.WholeDaysWhenLong): the days, without hours.
        if (to - from > ReportBuilder.LongLimit) return $"{Day(from)} – {Day(lastDay)}";
        // Whole days: the days, without two midnights.
        if (from.TimeOfDay == TimeSpan.Zero && to.TimeOfDay == TimeSpan.Zero && lastDay > from.Date) return $"{Day(from)} – {Day(lastDay)}";
        return from.Date == lastDay
            ? $"{Day(from)}, {Hour(from)} – {Hour(to)}"
            : $"{Day(from)}, {Hour(from)} – {Day(to)}, {Hour(to)}";
    }

    /// <summary>
    /// The AI button's words for this period, the question it asks by the period's own name (audit item 5, 2026-10-29):
    /// "What stood out today?", "…in the last 7 days?", "…in the 7 days to 29 Oct?".
    /// </summary>
    public string StoodOut
    {
        get
        {
            var today = DateTime.Today;
            bool now = From <= DateTime.Now && DateTime.Now < To;
            return Range switch
            {
                ReportRange.Day when From.Date == today => Lang.T("What stood out today?"),
                ReportRange.Day when From.Date == today.AddDays(-1) => Lang.T("What stood out yesterday?"),
                ReportRange.Day => Lang.T($"What stood out on {From.ToString(TimeText.Fit("ddd d MMM"))}?"),
                ReportRange.Week or ReportRange.Month or ReportRange.Year when PeriodWords.Said(Range, From, today) is var when => Lang.T($"What stood out {when}?"),
                ReportRange.Custom => CustomStoodOut(From, To),
                _ => Lang.T("What stood out?"),
            };
        }
    }

    /// <summary>A custom range by its own dates: "What stood out from 12 Oct to 26 Oct?" ("on 12 Oct" for one day).</summary>
    private static string CustomStoodOut(DateTime from, DateTime to)
    {
        // Ending at midnight belongs to the day it ends, as in CustomTitle.
        var lastDay = to.TimeOfDay == TimeSpan.Zero && to > from ? to.AddDays(-1).Date : to.Date;
        bool years = from.Year != DateTime.Today.Year || lastDay.Year != DateTime.Today.Year;
        string format = years ? "d MMM yyyy" : "d MMM", first = from.ToString(format), last = lastDay.ToString(format);
        return from.Date == lastDay ? Lang.T($"What stood out on {first}?") : Lang.T($"What stood out from {first} to {last}?");
    }

    public string Title => Range switch
    {
        ReportRange.Custom => CustomTitle(From, To),
        ReportRange.Day when From.Date == DateTime.Today => Lang.T("Today"),
        ReportRange.Day when From.Date == DateTime.Today.AddDays(-1) => Lang.T("Yesterday"),
        ReportRange.Day => From.ToString("dddd, d MMMM"),
        ReportRange.Week or ReportRange.Month or ReportRange.Year => PeriodWords.Label(Range, From, DateTime.Today),
        _ => TimeText.At(From, "MMMM yyyy"),
    };
}
