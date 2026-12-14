using Rigsight.Core.Apps;
using Rigsight.Core.Data;
using Rigsight.Core.Settings;

namespace Rigsight.Core.Reports;

public static class ReportBuilder
{
    /// <summary>
    /// A period's start and end. A week, a month and a year are the time just gone, not the calendar's (since 1.4.0):
    /// the 7 or 30 days ending on <paramref name="anchor"/>, and the 12 months ending with the anchor's month (whole
    /// months, so each bar is one). On a Thursday "This week" was 4 days and "This month" barely more on the 5th, and
    /// people read them as broken (issue #8, 2026-11-05); the Temperatures graph already counted this way.
    /// </summary>
    /// <param name="anchor">A day or a custom range: any day in it. A week or month: its last day. A year: a day of its last month.</param>
    public static (DateTime From, DateTime To) Bounds(ReportRange range, DateTime anchor)
    {
        var day = anchor.Date;
        var month = new DateTime(day.Year, day.Month, 1);
        return range switch
        {
            ReportRange.Day => (day, day.AddDays(1)),
            ReportRange.Week => (day.AddDays(1 - WeekDays), day.AddDays(1)),
            ReportRange.Year => (month.AddMonths(-11), month.AddMonths(1)),
            // A custom range has its own start and end (see BuildCustom); on its own, its first day.
            ReportRange.Custom => (day, day.AddDays(1)),
            _ => (day.AddDays(1 - MonthDays), day.AddDays(1)),
        };
    }

    /// <summary>How many days a week and a month are (see <see cref="Bounds"/>).</summary>
    public const int WeekDays = 7, MonthDays = 30;

    /// <summary>The period just before, of the same length: the 7 days before, the 30 days before, the 12 months before.</summary>
    public static DateTime Previous(ReportRange range, DateTime anchor) => range switch
    {
        ReportRange.Day => anchor.AddDays(-1),
        ReportRange.Week => anchor.AddDays(-WeekDays),
        ReportRange.Year => anchor.AddYears(-1),
        _ => anchor.AddDays(-MonthDays),
    };

    public static DateTime Next(ReportRange range, DateTime anchor) => range switch
    {
        ReportRange.Day => anchor.AddDays(1),
        ReportRange.Week => anchor.AddDays(WeekDays),
        ReportRange.Year => anchor.AddYears(1),
        _ => anchor.AddDays(MonthDays),
    };

    /// <summary>
    /// The period a report is compared with. While the period is in progress, only the same
    /// elapsed portion of the previous one, so "today so far" is fair; long periods compare whole days (their totals
    /// are per day). The portion never runs past the previous period's end (31 March against February).
    /// </summary>
    internal static (DateTime From, DateTime To) PreviousPeriod(ReportRange range, DateTime anchor, DateTime now)
    {
        var (from, to) = Bounds(range, anchor);
        var (pFrom, pTo) = Bounds(range, Previous(range, anchor));
        if (to > now && from <= now)
        {
            var sameElapsed = pFrom + (IsLong(range) ? now.Date.AddDays(1) - from : now - from);
            if (sameElapsed < pTo) pTo = sameElapsed;
        }
        return (pFrom, pTo);
    }

    /// <summary>
    /// Whether history was already being kept at <paramref name="start"/>. A period that recording began part-way
    /// through holds only part of what happened in it: nothing is compared with it ("2 hours a day more than the month
    /// before", when the month before has twelve recorded days, is false).
    /// </summary>
    internal static bool RecordedFrom(RigsightDb db, DateTime start) =>
        db.FirstMinuteTime() is long first && TimeUtil.FromUnix(first).Date <= start.Date;

    /// <summary>A year: built from the daily and monthly totals (see <see cref="BuildLong"/>).</summary>
    public static bool IsLong(ReportRange range) => range == ReportRange.Year;

    /// <summary>Sessions shorter than this (a screenshot, a quick alt-tab) still count as usage but aren't listed as sessions.</summary>
    public const double MinSessionSec = 60;

    /// <summary>Custom ranges are whole hours: history per app is kept by the hour.</summary>
    public static DateTime HourStart(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, 0, 0, t.Kind);

    /// <summary>The hour a moment falls in, rounded up (1:00 for 12:27, 1:00 for 1:00).</summary>
    public static DateTime HourEnd(DateTime t) => HourStart(t) == t ? t : HourStart(t).AddHours(1);

    /// <summary>Custom ranges up to this long read like a day: minute by minute, not in daily bars.</summary>
    public static readonly TimeSpan DayLikeLimit = TimeSpan.FromHours(48);

    /// <summary>Custom ranges longer than this are built from the monthly totals, like a year.</summary>
    public static readonly TimeSpan LongLimit = TimeSpan.FromDays(92);

    /// <summary>A day, or a custom range of up to two days: shown minute by minute.</summary>
    public static bool IsDayLike(ReportRange range, DateTime from, DateTime to) =>
        range == ReportRange.Day || (range == ReportRange.Custom && to - from <= DayLikeLimit);

    /// <summary>A year, or a custom range of more than three months: bars per month.</summary>
    public static bool IsLong(ReportRange range, DateTime from, DateTime to) =>
        IsLong(range) || (range == ReportRange.Custom && to - from > LongLimit);

    /// <summary>
    /// A custom range of more than three months, widened to whole days. Over that long it's read from each day's
    /// totals, and a day can only be counted whole: with hours on its ends, the first day was left out of the time on
    /// and the highs while the last was counted to midnight, so they disagreed with the apps (counted to the hour). The
    /// hours stop mattering long before that, so the range takes in both days entire.
    /// </summary>
    public static (DateTime From, DateTime To) WholeDaysWhenLong(DateTime from, DateTime to) =>
        to - from > LongLimit ? (from.Date, to.TimeOfDay == TimeSpan.Zero ? to : to.Date.AddDays(1)) : (from, to);

    /// <summary>
    /// A custom range (whole hours, see <see cref="HourStart"/>), with insights. Up to two days it's compared with the same
    /// hours on the day before (two days before for a range longer than a day, so the two never overlap): an evening
    /// with the evening before, not with the afternoon it followed. Longer: with the same length of time just before it.
    /// Only as much of the earlier stretch as has passed of this one, while it's still going on.
    /// </summary>
    public static Report BuildCustom(RigsightDb db, DateTime from, DateTime to, RigsightSettings settings)
    {
        (from, to) = (HourStart(from), HourEnd(to));
        if (to <= from) to = from.AddHours(1);
        (from, to) = WholeDaysWhenLong(from, to);
        var apps = db.LoadApps().ToDictionary(a => a.Id);
        Report Period(DateTime f, DateTime t) => IsLong(ReportRange.Custom, f, t)
            ? BuildLong(db, ReportRange.Custom, f, t, apps, settings) : BuildRaw(db, ReportRange.Custom, f, t, apps, settings);
        var report = Period(from, to);

        var now = DateTime.Now;
        var back = IsDayLike(ReportRange.Custom, from, to) ? TimeSpan.FromDays(Math.Ceiling((to - from).TotalDays)) : to - from;
        var (pFrom, pTo) = (from - back, to - back);
        if (from <= now && now < to) pTo = pFrom + (now - from);
        var previous = RecordedFrom(db, pFrom) ? Period(pFrom, pTo) : null;

        var usual = BuildRaw(db, ReportRange.Week, from.Date.AddDays(-7), from.Date, apps, settings);
        // A week or more is set against the PC's usual like a week; less like a day, with the 6 days before it (the same
        // usual as the Day report, so a fan set in the BIOS or a game's heat is read the same in both).
        if (!IsLong(ReportRange.Custom, from, to))
            report.Usual = PcUsual.Read(db, settings, to - from >= TimeSpan.FromDays(7) ? from : from.Date.AddDays(-6), to, PcUsual.UsualDaysFor(ReportRange.Week), DateTime.Now, id => NameOf(apps, settings, id));
        if (report.Crashes.Count > 0)
        {
            report.CrashContexts = db.GetCrashContext(TimeUtil.ToUnix(from), TimeUtil.ToUnix(to), forFindings: false);
            // The insight says the newest one, and whether every one came from outside the PC: the newest few are
            // enough for that, and a year's hundreds are not read for one line.
            report.CrashFindings = Stability.CrashCases.Of(db, [.. report.Crashes.Take(InsightEngine.CrashesJudged)], settings);
        }
        // The internet for the same hours, as Day to Year have it (the INTERNET tile and column read "Not recorded" without it).
        report.Net = NetReportBuilder.Build(db, ReportRange.Custom, from, apps, settings,
            [.. report.Apps.Where(a => a.Category == AppCategory.Game && a.ActiveSec >= 60).Select(a => a.Name)], customFrom: from, customTo: to);
        if (report.Net is { } net)
            foreach (var app in report.Apps)
                if (net.Apps.FirstOrDefault(n => n.Id == app.Id) is { } used) app.NetBytes = used.Use.Down + used.Use.Up;
        report.Insights = InsightEngine.Generate(report, previous, usual, settings.Alerts);
        return report;
    }

    /// <summary>Builds the report for the period containing <paramref name="anchor"/>, including insights.</summary>
    public static Report Build(RigsightDb db, ReportRange range, DateTime anchor, RigsightSettings settings)
    {
        var apps = db.LoadApps().ToDictionary(a => a.Id);
        var (from, to) = Bounds(range, anchor);
        Report Period(DateTime f, DateTime t) => IsLong(range) ? BuildLong(db, range, f, t, apps, settings) : BuildRaw(db, range, f, t, apps, settings);
        var report = Period(from, to);

        var p = PreviousPeriod(range, anchor, DateTime.Now);
        Report? previous = RecordedFrom(db, p.From) ? Period(p.From, p.To) : null;

        // The 7 days before this period: what "usual" means (daily averages, temperatures at the same load).
        var usual = BuildRaw(db, ReportRange.Week, from.AddDays(-7), from, apps, settings);
        // And further back: the same weekday over recent weeks, and how the PC ran a few months ago.
        var context = new InsightContext(range == ReportRange.Day ? WeekdayUsualOf(db, from, apps, settings) : null,
            IsLong(range) ? null : ThenHeatOf(db, from, id => NameOf(apps, settings, id)), IsLong(range) ? null : ThenFansOf(db, from));
        if (context.Weekday is { } weekday)
            (report.UsualHours, report.UsualDay) = (weekday.Hours, weekday.Day);
        // What is normal for this PC: a day with the 6 days before it (a day alone is too little to set against a usual).
        if (!IsLong(range))
            report.Usual = PcUsual.Read(db, settings, range == ReportRange.Day ? from.AddDays(-6) : from, to, PcUsual.UsualDaysFor(range), DateTime.Now, id => NameOf(apps, settings, id));
        if (range == ReportRange.Day)
        {
            report.Records = RecordsOf(db, report, from, [.. apps.Values.Where(a => CategoryOf(apps, settings, a.Id) == AppCategory.Game).Select(a => a.Id)]);
            report.StreakDays = StreakOf(db, report, from);
        }
        if (report.Crashes.Count > 0)
        {
            report.CrashContexts = db.GetCrashContext(TimeUtil.ToUnix(from), TimeUtil.ToUnix(to), forFindings: false);
            // The insight says the newest one, and whether every one came from outside the PC: the newest few are
            // enough for that, and a year's hundreds are not read for one line.
            report.CrashFindings = Stability.CrashCases.Of(db, [.. report.Crashes.Take(InsightEngine.CrashesJudged)], settings);
        }
        if (range is ReportRange.Day or ReportRange.Week or ReportRange.Month or ReportRange.Year)
            report.Net = NetReportBuilder.Build(db, range, anchor, apps, settings,
                [.. report.Apps.Where(a => a.Category == AppCategory.Game && a.ActiveSec >= 60).Select(a => a.Name)]);
            // Each app's own share of it, beside its time and its temperatures.
            if (report.Net is { } net)
                foreach (var app in report.Apps)
                    if (net.Apps.FirstOrDefault(n => n.Id == app.Id) is { } used) app.NetBytes = used.Use.Down + used.Use.Up;
        report.Insights = InsightEngine.Generate(report, previous, usual, settings.Alerts, context);
        // Wear, for a month or a year only: a day or a week is too short to say anything about it.
        if (range is ReportRange.Month or ReportRange.Year && Wear.ReportLines(db, from, to, DateTime.Today) is { Count: > 0 } wear)
            report.Insights = InsightLinks.Apply([.. report.Insights.Concat(wear).OrderByDescending(i => i.Priority)]);
        return report;
    }

    /// <summary>
    /// The same weekday over the four weeks before <paramref name="day"/>: its active time and gaming, averaged over the
    /// ones with any use. Null under three of them (a Saturday isn't a Tuesday, but three make a habit).
    /// </summary>
    internal static WeekdayUsual? WeekdayUsualOf(RigsightDb db, DateTime day, IReadOnlyDictionary<long, AppRow> apps, RigsightSettings settings)
    {
        var rows = db.GetSystemDays(TimeUtil.ToUnix(day.AddDays(-28)), TimeUtil.ToUnix(day));
        if (rows is null) return null;
        var same = rows.Where(r => r.ActiveSec > 0 && TimeUtil.FromUnix(r.Day).DayOfWeek == day.DayOfWeek).ToList();
        if (same.Count < 3) return null;
        double gaming = 0;
        var perHour = new double[24];
        foreach (var r in same)
            foreach (var h in db.GetAppHours(r.Day, TimeUtil.ToUnix(TimeUtil.FromUnix(r.Day).Date.AddDays(1)))) // a 23- or 25-hour day too
            {
                perHour[TimeUtil.FromUnix(h.Ts).Hour] += h.FgSec;
                if (apps.TryGetValue(h.AppId, out var a) && (settings.AppCategories.TryGetValue(a.Exe, out var c) ? c : a.Category) == AppCategory.Game)
                    gaming += h.FgSec;
            }
        // Each hour's usual is at most the hour itself (two apps' rows can overlap a few seconds at a switch).
        return new WeekdayUsual(day.DayOfWeek, same.Count, same.Sum(r => r.ActiveSec) / same.Count, gaming / same.Count)
        {
            Hours = [.. perHour.Select(sec => Math.Min(3600, sec / same.Count))],
        };
    }

    public static string NameOf(IReadOnlyDictionary<long, AppRow> apps, RigsightSettings settings, long? id)
    {
        if (id is not long i || !apps.TryGetValue(i, out var a)) return Lang.T("Unknown");
        return settings.AppNames.TryGetValue(a.Exe, out var alias) ? alias : AppCatalog.KnownName(a.Exe) ?? a.Name;
    }

    public static AppCategory CategoryOf(IReadOnlyDictionary<long, AppRow> apps, RigsightSettings settings, long? id)
    {
        if (id is not long i || !apps.TryGetValue(i, out var a)) return AppCategory.Other;
        return settings.AppCategories.TryGetValue(a.Exe, out var c) ? c : a.Category;
    }

    /// <summary>How long ago "then" is: from 4 months back to 1 month back.</summary>
    private const int ThenFromDays = 120, ThenToDays = 30;

    /// <summary>
    /// How the PC ran a few months ago (the days from <see cref="ThenFromDays"/> to <see cref="ThenToDays"/> back): each
    /// app's steady load and the temperatures at rest, for spotting slow drift. Dust and old paste show over months,
    /// not days. From the daily heat totals (heat_day, added up as the minutes are written, as <see cref="SteadyOf"/>
    /// reads minutes): months of minutes would be too many to read at every refresh. Null when nothing ran steadily then.
    /// </summary>
    internal static ThenHeat? ThenHeatOf(RigsightDb db, DateTime from, Func<long?, string> nameOf)
    {
        var (start, end) = (from.Date.AddDays(-ThenFromDays), from.Date.AddDays(-ThenToDays));
        var days = db.GetHeatDays(TimeUtil.ToUnix(start), TimeUtil.ToUnix(end));
        static double? Ratio(double sum, int n) => n > 0 ? sum / n : null;
        var steady = days.Where(d => d.App != 0).GroupBy(d => d.App)
            .Select(g => (App: g.Key, Rows: g.ToList()))
            .Where(g => g.Rows.Sum(x => x.GpuN) > 0)
            .Select(g => new SteadyLoad(g.App, nameOf(g.App), g.Rows.Sum(x => x.N), g.Rows.Count, g.Rows.Sum(x => x.GpuSum) / g.Rows.Sum(x => x.GpuN),
                Ratio(g.Rows.Sum(x => x.CpuSum), g.Rows.Sum(x => x.CpuN)), Ratio(g.Rows.Sum(x => x.PowerSum), g.Rows.Sum(x => x.PowerN))) { CpuPower = Ratio(g.Rows.Sum(x => x.CpuPowerSum), g.Rows.Sum(x => x.CpuPowerN)) })
            .OrderByDescending(s => s.Minutes).ToList();
        var rest = days.Where(d => d.App == 0).ToList();
        int restN = rest.Sum(x => x.N);
        var resting = restN > 0 ? new LoadTemps(Ratio(rest.Sum(x => x.CpuSum), rest.Sum(x => x.CpuN)), Ratio(rest.Sum(x => x.GpuSum), rest.Sum(x => x.GpuN)), restN) : null;
        return steady.Count == 0 ? null : new ThenHeat(steady, resting, start, end);
    }

    /// <summary>The fans' curves over the same days as <see cref="ThenHeatOf"/>: null when none were kept then.</summary>
    internal static ThenFans? ThenFansOf(RigsightDb db, DateTime from)
    {
        var (start, end) = (from.Date.AddDays(-ThenFromDays), from.Date.AddDays(-ThenToDays));
        var rows = db.GetFanCurveDays(TimeUtil.ToUnix(start), TimeUtil.ToUnix(end));
        if (rows.Count == 0) return null;
        var fans = db.GetFans().ToDictionary(f => f.Id);
        var curves = rows.Where(x => fans.ContainsKey(x.Fan)).GroupBy(x => (fans[x.Fan].Name, fans[x.Fan].Hardware))
            .ToDictionary(g => g.Key, g => (IReadOnlyDictionary<(long App, int Temp), FanBin>)g.GroupBy(x => (x.App, x.Temp))
                .ToDictionary(b => b.Key, b => new FanBin(b.Sum(x => x.N), b.Sum(x => x.RpmSum) / b.Sum(x => x.N))));
        // The middle of the minutes: the day by which half of them were kept.
        var byDay = rows.GroupBy(x => x.Day).OrderBy(g => g.Key).Select(g => (Day: g.Key, N: g.Sum(x => x.N))).ToList();
        long half = byDay.Sum(d => d.N) / 2, seen = 0;
        long mid = byDay.First(d => (seen += d.N) >= half).Day;
        return new ThenFans(curves, TimeUtil.FromUnix(mid));
    }

    /// <summary>The windows a record is checked over, and the days of history each needs to mean anything.</summary>
    private static readonly (int Days, int MinDays)[] RecordWindows = [(30, 15), (90, 40), (365, 120)];

    /// <summary>
    /// What this day beat: its longest game session, its peaks and its screen time against every day in the month, three
    /// months and year before it (the widest window it beats, given enough days of history in it). Only what's worth
    /// a record: an hour of a game, a peak of 70° or more, four hours of use.
    /// </summary>
    internal static List<RecordNote> RecordsOf(RigsightDb db, Report report, DateTime day, IReadOnlyCollection<long> games)
    {
        var list = new List<RecordNote>();
        long to = TimeUtil.ToUnix(day);
        var days = db.GetSystemDays(TimeUtil.ToUnix(day.AddDays(-365)), to);
        if (days is null) return list;
        // "In a year" needs about a year of history: not a year's worth of days scattered over five months.
        long first = db.FirstMinuteTime() ?? to;

        void Check(RecordKind kind, double? value, double atLeast, Func<SystemDay, double?> pick, string text, string? app = null, Func<int, double?>? other = null)
        {
            if (value is not double v || v < atLeast) return;
            int best = 0;
            foreach (var (window, minDays) in RecordWindows)
            {
                long start = TimeUtil.ToUnix(day.AddDays(-window));
                var inWindow = days.Where(d => d.Day >= start && d.OnSec() > 0).ToList();
                if (inWindow.Count < minDays || first > TimeUtil.ToUnix(day.AddDays(-window * 0.9))) break;
                double? max = other is not null ? other(window) : inWindow.Max(pick);
                if (max is double m && m >= v) break;
                best = window;
            }
            if (best > 0) list.Add(new RecordNote(kind, text, app, best));
        }

        // A session that began the night before is that day's to count, not this one's.
        var longest = report.Sessions.Where(s => s.IsGame && s.Start >= report.From).MaxBy(s => s.ActiveSec);
        Check(RecordKind.LongestGameSession, longest?.ActiveSec, 3600, _ => null, Units.Duration(longest?.ActiveSec ?? 0), longest?.Name,
            window => db.LongestGameSessionSec(TimeUtil.ToUnix(day.AddDays(-window)), to, games));
        Check(RecordKind.HottestGpu, report.GpuTempPeak?.Value, 70, d => d.GpuTempMax, Units.TempShort(report.GpuTempPeak?.Value ?? 0));
        Check(RecordKind.HottestCpu, report.CpuTempPeak?.Value, 70, d => d.CpuTempMax, Units.TempShort(report.CpuTempPeak?.Value ?? 0));
        Check(RecordKind.MostScreenTime, report.ActiveSec, 4 * 3600, d => d.ActiveSec, Units.Duration(report.ActiveSec));
        return list;
    }

    /// <summary>The least a day must beat its usual by to count towards a streak.</summary>
    private const double StreakMarginSec = 15 * 60;

    /// <summary>
    /// How many days in a row, ending with this one, screen time beat the usual (the average of the 7 days before each,
    /// three or more of them with use). Zero when this day doesn't.
    /// </summary>
    internal static int StreakOf(RigsightDb db, Report report, DateTime day)
    {
        var rows = db.GetSystemDays(TimeUtil.ToUnix(day.AddDays(-40)), TimeUtil.ToUnix(day.AddDays(1)));
        if (rows is null) return 0;
        // A date has two rows only where the PC's time zone changed during it (each zone's midnight began one): added up.
        var active = rows.GroupBy(r => TimeUtil.FromUnix(r.Day).Date).ToDictionary(g => g.Key, g => g.Sum(r => r.ActiveSec));
        active[day.Date] = report.ActiveSec;
        int streak = 0;
        for (var d = day.Date; streak < 30; d = d.AddDays(-1))
        {
            if (!active.TryGetValue(d, out double today) || today <= 0) break;
            var before = Enumerable.Range(1, 7).Select(i => active.GetValueOrDefault(d.AddDays(-i))).Where(a => a > 0).ToList();
            if (before.Count < 3 || today <= before.Average() + StreakMarginSec) break;
            streak++;
        }
        return streak;
    }

    /// <param name="withMinutes">False skips the minute-by-minute history (system totals, temperatures, timeline):
    /// the Apps page only needs the hourly per-app totals, which are far cheaper to read over long ranges.</param>
    public static Report BuildRaw(RigsightDb db, ReportRange range, DateTime from, DateTime to,
        IReadOnlyDictionary<long, AppRow> apps, RigsightSettings settings, bool withMinutes = true)
    {
        var report = new Report { Range = range, From = from, To = to };
        long f = TimeUtil.ToUnix(from), t = TimeUtil.ToUnix(to);

        var minutes = withMinutes ? db.GetMinutes(f, t) : [];
        var hours = db.GetAppHours(f, t);
        var sessions = db.GetSessions(f, t);
        report.Crashes = [.. db.GetCrashes(f, t).Where(c => !settings.IsCrashMuted(c.AppExe))];
        report.HasData = minutes.Count > 0 || hours.Count > 0;

        string NameOf(long? id)
        {
            if (id is not long i || !apps.TryGetValue(i, out var a)) return Lang.T("Unknown");
            return settings.AppNames.TryGetValue(a.Exe, out var alias) ? alias : AppCatalog.KnownName(a.Exe) ?? a.Name;
        }
        AppCategory CategoryOf(long? id)
        {
            if (id is not long i || !apps.TryGetValue(i, out var a)) return AppCategory.Other;
            return settings.AppCategories.TryGetValue(a.Exe, out var c) ? c : a.Category;
        }

        GameWork.Settle(minutes, CategoryOf);

        // System-wide totals and peaks.
        report.OnSec = minutes.Count * 60;
        report.ActiveSec = minutes.Sum(m => (double)m.ActiveSec);
        report.AwaySec = minutes.Sum(m => (double)m.IdleSec);
        report.CpuTempAvg = Avg(minutes.Select(m => m.CpuTemp));
        report.GpuTempAvg = Avg(minutes.Select(m => m.GpuTemp));
        report.CpuLoadAvg = Avg(minutes.Select(m => m.CpuLoad));
        report.GpuLoadAvg = Avg(minutes.Select(m => m.GpuLoad));

        // Each high with the app doing the work then (see SystemMinute.CpuApp), not the window in front, which often
        // isn't what made the heat. Voltage highs come at light loads, when the chip boosts: no app is named for them.
        Peak? PeakOf(Func<SystemMinute, double?> sel, Func<SystemMinute, long?>? app = null)
        {
            SystemMinute? best = null;
            double bestV = double.MinValue;
            foreach (var m in minutes)
                if (sel(m) is double v && v > bestV) { bestV = v; best = m; }
            return best is null ? null : new Peak(bestV, TimeUtil.FromUnix(best.Ts), app?.Invoke(best) is long id ? NameOf(id) : null);
        }
        report.CpuTempPeak = PeakOf(m => m.CpuTempMax, m => m.CpuApp);
        report.CpuLoadPeak = PeakOf(m => m.CpuLoad, m => m.CpuApp);
        report.GpuTempPeak = PeakOf(m => m.GpuTempMax, m => m.GpuApp);
        report.GpuHotPeak = PeakOf(m => m.GpuHotMax, m => m.GpuApp);
        report.CpuVoltPeak = PeakOf(m => m.CpuVoltMax);
        report.GpuVoltPeak = PeakOf(m => m.GpuVoltMax);
        report.CpuPowerPeak = PeakOf(m => m.CpuPower, m => m.CpuApp);
        report.GpuPowerPeak = PeakOf(m => m.GpuPower, m => m.GpuApp);
        report.RamPeak = PeakOf(m => m.RamUsed, m => m.FgApp);
        // A minute's average watts for sixty seconds is a sixtieth of that many watt-hours.
        if (minutes.Any(m => m.CpuPower is not null || m.GpuPower is not null))
        {
            report.EnergyWh = minutes.Sum(m => (m.CpuPower ?? 0) + (m.GpuPower ?? 0)) / 60;
            // A part never read is no part of it (null), not 0 Wh: a card that gives no power reading isn't a card that used none.
            report.CpuEnergyWh = minutes.Any(m => m.CpuPower is not null) ? minutes.Sum(m => m.CpuPower ?? 0) / 60 : null;
            report.GpuEnergyWh = minutes.Any(m => m.GpuPower is not null) ? minutes.Sum(m => m.GpuPower ?? 0) / 60 : null;
            report.PoweredMinutes = minutes.Count(m => m.CpuPower is not null || m.GpuPower is not null);
        }

        // All history is now kept for the same time, but versions before 0.4.13 deleted minute detail after 90 days
        // while keeping the hourly per-app rows for two years. Those rows hold the time in front, time away, and
        // temperature sums and highs, so days without minutes use them rather than showing "0 active".
        var minuteDays = minutes.Select(m => TimeUtil.FromUnix(m.Ts).Date).ToHashSet();
        AddHourlyFallback(report, [.. hours.Where(h => !minuteDays.Contains(TimeUtil.FromUnix(h.Ts).Date))], minutes.Count * 60);

        // Per-app statistics.
        var stats = AppStats(hours, apps, NameOf, CategoryOf, FrontCpu(db, f, t));

        // Sessions.
        foreach (var s in sessions)
        {
            if (s.ActiveSec < MinSessionSec) continue;
            apps.TryGetValue(s.AppId, out var row);
            report.Sessions.Add(new SessionInfo
            {
                AppId = s.AppId,
                Name = NameOf(s.AppId),
                Exe = row?.Exe ?? "?",
                Path = row?.Path,
                Category = CategoryOf(s.AppId),
                Start = TimeUtil.FromUnix(s.Start),
                End = TimeUtil.FromUnix(s.End),
                ActiveSec = s.ActiveSec,
                CpuTempMax = s.CpuTempMax,
                GpuTempMax = s.GpuTempMax,
                IsGame = s.IsGame || CategoryOf(s.AppId) == AppCategory.Game,
            });
            if (stats.TryGetValue(s.AppId, out var st))
            {
                st.SessionCount++;
                st.LongestSessionSec = Math.Max(st.LongestSessionSec, s.ActiveSec);
            }
        }

        report.GamingSec = stats.Values.Where(a => a.Category == AppCategory.Game).Sum(a => a.ActiveSec);
        AddDayShape(report, minutes, settings.Alerts, NameOf);
        // A break shorter than the away time isn't seen at all: with a long one, "without a break" can't be told.
        if (settings.Tracking.IdleMinutes > BreakMinutes * 2) report.LongestStretch = null;
        AddHeat(report, minutes, NameOf, CategoryOf);
        (report.Steady, report.RestTemps, report.HotSpotGap) = SteadyOf(minutes, NameOf);
        report.GpuThrottle = ThrottleOf(minutes);
        if (minutes.Count > 0 && to - from <= FanRangeLimit) AddFans(db, report, minutes, f, t);
        // A game being played right now: its session isn't written until it ends.
        if (from <= DateTime.Now && DateTime.Now < to && minutes.Count > 0 && minutes[^1] is { FgApp: long fg, ActiveSec: > 0 } last
            && TimeUtil.NowUnix() - last.Ts <= 180 && CategoryOf(fg) == AppCategory.Game)
            report.GameOngoing = NameOf(fg);

        report.Apps = [.. stats.Values.OrderByDescending(s => s.ActiveSec).ThenByDescending(s => s.OpenSec)];
        foreach (var s in report.Apps.Where(s => s.ActiveSec > 0))
            report.ActiveByCategory[s.Category] = report.ActiveByCategory.GetValueOrDefault(s.Category) + s.ActiveSec;

        // Minute timeline (merged runs of the same app) and temperature curve.
        TimelineSegment? current = null;
        foreach (var m in minutes)
        {
            var time = TimeUtil.FromUnix(m.Ts);
            // With each minute's highest and lowest, for the curve's Average / Highest / Lowest switch.
            report.Temps.Add(new TempPoint(time, m.CpuTemp, m.GpuTemp, m.CpuTempMax, m.GpuTempMax, m.CpuTempMin, m.GpuTempMin));

            bool away = m.IdleSec > m.ActiveSec;
            long? app = m.ActiveSec == 0 && m.IdleSec == 0 ? null : m.FgApp;
            bool contiguous = current is not null && (time - current.End).TotalSeconds < 90;
            if (current is not null && contiguous && current.AppId == app && current.Away == away)
            {
                current.End = time.AddMinutes(1);
                continue;
            }
            current = new TimelineSegment
            {
                Start = time,
                End = time.AddMinutes(1),
                AppId = app,
                App = app is null ? null : NameOf(app),
                Category = CategoryOf(app),
                Away = away,
            };
            report.Timeline.Add(current);
        }

        // The graph's bars: an hour each for a day (or a custom range of up to two), else a day each (a week, a month).
        bool hourly = IsDayLike(range, from, to);
        DateTime BarOf(DateTime t) => hourly ? t.Date.AddHours(t.Hour) : t.Date;
        for (var d = BarOf(from); d < to; d = hourly ? d.AddHours(1) : d.AddDays(1))
            report.Days.Add(new DayBucket { Day = d });
        {
            var byStart = report.Days.ToDictionary(b => b.Day);
            foreach (var g in minutes.GroupBy(m => BarOf(TimeUtil.FromUnix(m.Ts))))
            {
                if (!byStart.TryGetValue(g.Key, out var bucket)) continue;
                bucket.OnSec = g.Count() * 60;
                bucket.ActiveSec = g.Sum(m => (double)m.ActiveSec);
                bucket.CpuTempAvg = Avg(g.Select(m => m.CpuTemp));
                bucket.GpuTempAvg = Avg(g.Select(m => m.GpuTemp));
                bucket.CpuTempMax = g.Max(m => m.CpuTempMax);
                bucket.GpuTempMax = g.Max(m => m.GpuTempMax);
                bucket.CpuTempMin = g.Min(m => m.CpuTempMin);
                bucket.GpuTempMin = g.Min(m => m.GpuTempMin);
            }
            foreach (var g in hours.GroupBy(h => BarOf(TimeUtil.FromUnix(h.Ts))))
            {
                if (!byStart.TryGetValue(g.Key, out var bucket)) continue;
                foreach (var h in g.Where(h => h.FgSec > 0))
                {
                    var cat = CategoryOf(h.AppId);
                    bucket.ActiveByCategory[cat] = bucket.ActiveByCategory.GetValueOrDefault(cat) + h.FgSec;
                }
                var front = g.GroupBy(h => h.AppId).Select(x => (Id: x.Key, Sec: x.Sum(h => h.FgSec))).Where(x => x.Sec >= 60).OrderByDescending(x => x.Sec).ToList();
                if (front.Count > 0) bucket.TopApp = NameOf(front[0].Id);
                foreach (var (id, sec) in front.Take(3))
                    bucket.Front.Add(new FrontApp(NameOf(id), apps.TryGetValue(id, out var row) ? row.Path : null, sec, CategoryOf(id) == AppCategory.Game));

                // A day older than the minute detail: its totals and temperatures from the hourly rows.
                if (!minuteDays.Contains(g.Key.Date))
                {
                    var list = g.ToList();
                    bucket.ActiveSec = list.Sum(h => h.FgSec);
                    bucket.OnSec = list.GroupBy(h => h.Ts).Sum(x => Math.Min(3600, x.Sum(h => h.FgSec + h.IdleSec)));
                    bucket.CpuTempAvg = WeightedAvg(list, h => h.CpuTempSum, h => h.CpuTempN);
                    bucket.GpuTempAvg = WeightedAvg(list, h => h.GpuTempSum, h => h.GpuTempN);
                    bucket.CpuTempMax = list.Max(h => h.CpuTempMax);
                    bucket.GpuTempMax = list.Max(h => h.GpuTempMax);
                }
            }
        }
        AddNoApp(report.Days);

        return report;
    }

    /// <summary>
    /// The time in use with no app in front (the desktop, the lock screen) goes with Windows' own apps, so a bar's kinds add
    /// up to its time in use, and the bars to Reports' "Everything else".
    /// </summary>
    private static void AddNoApp(IEnumerable<DayBucket> days)
    {
        foreach (var d in days)
        {
            double noApp = d.ActiveSec - d.ActiveByCategory.Values.Sum();
            if (noApp >= 1) d.ActiveByCategory[AppCategory.System] = d.ActiveByCategory.GetValueOrDefault(AppCategory.System) + noApp;
        }
    }

    /// <summary>
    /// Days older than the minute detail (versions before 0.4.13 deleted minutes after 90 days but kept the hourly
    /// per-app rows for two years): their time in front and away, temperatures and highs come from those rows, so
    /// they don't show as "0 active". <paramref name="minuteSec"/> is the time the minutes cover (for blending averages).
    /// </summary>
    private static void AddHourlyFallback(Report report, List<AppHour> older, double minuteSec)
    {
        if (older.Count == 0) return;
        double oldActive = older.Sum(h => h.FgSec);
        report.ActiveSec += oldActive;
        report.AwaySec += older.Sum(h => h.IdleSec);
        // Without minutes, "on" is the time someone was at it or away from it, hour by hour.
        report.OnSec += older.GroupBy(h => h.Ts).Sum(g => Math.Min(3600, g.Sum(h => h.FgSec + h.IdleSec)));

        // Averages: the recent part weighted by its minutes, the older part by its time in front.
        double? oldCpu = WeightedAvg(older, h => h.CpuTempSum, h => h.CpuTempN);
        double? oldGpu = WeightedAvg(older, h => h.GpuTempSum, h => h.GpuTempN);
        report.CpuTempAvg = Blend(report.CpuTempAvg, minuteSec, oldCpu, oldActive);
        report.GpuTempAvg = Blend(report.GpuTempAvg, minuteSec, oldGpu, oldActive);

        Peak? HourPeak(Func<AppHour, double?> sel)
        {
            AppHour? best = null;
            double bestV = double.MinValue;
            foreach (var h in older)
                if (sel(h) is double v && v > bestV) { bestV = v; best = h; }
            // Hours only know the app in front, not the one doing the work: no app is named.
            return best is null ? null : new Peak(bestV, TimeUtil.FromUnix(best.Ts), null);
        }
        static Peak? Higher(Peak? a, Peak? b) => a is null ? b : b is null ? a : b.Value > a.Value ? b : a;
        report.CpuTempPeak = Higher(report.CpuTempPeak, HourPeak(h => h.CpuTempMax));
        report.GpuTempPeak = Higher(report.GpuTempPeak, HourPeak(h => h.GpuTempMax));
        report.GpuHotPeak = Higher(report.GpuHotPeak, HourPeak(h => h.GpuHotMax));
        report.CpuVoltPeak = Higher(report.CpuVoltPeak, HourPeak(h => h.CpuVoltMax));
        report.GpuVoltPeak = Higher(report.GpuVoltPeak, HourPeak(h => h.GpuVoltMax));
        // Power peaks stay minute-only: they're one-minute averages, and the hourly rows hold instant highs.
    }

    /// <summary>
    /// A year (or a long custom range) from the daily totals (system_day), the monthly per-app totals (app_month) and the
    /// longest sessions: a few hundred rows instead of every minute, hour and session. The totals, averages and
    /// highs are the same as <see cref="BuildRaw"/> would give (they add up the same minutes); what needs every
    /// minute (the day's shape, longest stretch, temperatures at like-for-like load) is left out, and the bars are
    /// per month (<see cref="Report.Days"/> holds one bucket per month).
    /// </summary>
    public static Report BuildLong(RigsightDb db, ReportRange range, DateTime from, DateTime to,
        IReadOnlyDictionary<long, AppRow> apps, RigsightSettings settings)
    {
        long f = TimeUtil.ToUnix(from), t = TimeUtil.ToUnix(to);
        var days = db.GetSystemDays(f, t);
        if (days is null) return BuildRaw(db, range, from, to, apps, settings); // an agent from before the daily totals

        var report = new Report { Range = range, From = from, To = to };
        string NameOf(long? id)
        {
            if (id is not long i || !apps.TryGetValue(i, out var a)) return Lang.T("Unknown");
            return settings.AppNames.TryGetValue(a.Exe, out var alias) ? alias : AppCatalog.KnownName(a.Exe) ?? a.Name;
        }
        AppCategory CategoryOf(long? id)
        {
            if (id is not long i || !apps.TryGetValue(i, out var a)) return AppCategory.Other;
            return settings.AppCategories.TryGetValue(a.Exe, out var c) ? c : a.Category;
        }

        // System-wide totals and averages: the days added up.
        int minutes = days.Sum(d => d.Minutes);
        report.OnSec = minutes * 60.0;
        report.ActiveSec = days.Sum(d => d.ActiveSec);
        report.AwaySec = days.Sum(d => d.IdleSec);
        static double? Ratio(double sum, int n) => n > 0 ? sum / n : null;
        report.CpuTempAvg = Ratio(days.Sum(d => d.CpuTempSum), days.Sum(d => d.CpuTempN));
        report.GpuTempAvg = Ratio(days.Sum(d => d.GpuTempSum), days.Sum(d => d.GpuTempN));
        report.CpuLoadAvg = Ratio(days.Sum(d => d.CpuLoadSum), days.Sum(d => d.CpuLoadN));
        report.GpuLoadAvg = Ratio(days.Sum(d => d.GpuLoadSum), days.Sum(d => d.GpuLoadN));

        // Highs: the day with the highest value, then the first minute of that day that reached it (and what was doing the work).
        Peak? PeakOf(Func<SystemDay, double?> sel, string column, string? appColumn = null)
        {
            SystemDay? best = null;
            double bestV = double.MinValue;
            foreach (var d in days)
                if (sel(d) is double v && v > bestV) { bestV = v; best = d; }
            if (best is null) return null;
            long next = TimeUtil.ToUnix(TimeUtil.FromUnix(best.Day).Date.AddDays(1));
            var hit = db.FindMinute(column, bestV, best.Day, next, appColumn);
            return new Peak(bestV, TimeUtil.FromUnix(hit?.Ts ?? best.Day), hit?.App is long app ? NameOf(app) : null);
        }
        report.CpuTempPeak = PeakOf(d => d.CpuTempMax, "cpu_temp_max", "cpu_app");
        report.GpuTempPeak = PeakOf(d => d.GpuTempMax, "gpu_temp_max", "gpu_app");
        report.GpuHotPeak = PeakOf(d => d.GpuHotMax, "gpu_hot_max", "gpu_app");
        report.CpuVoltPeak = PeakOf(d => d.CpuVoltMax, "cpu_volt_max");
        report.GpuVoltPeak = PeakOf(d => d.GpuVoltMax, "gpu_volt_max");
        report.CpuPowerPeak = PeakOf(d => d.CpuPowerMax, "cpu_power", "cpu_app");
        report.GpuPowerPeak = PeakOf(d => d.GpuPowerMax, "gpu_power", "gpu_app");

        // Older history without minutes (only ever at the start, where old versions thinned it out).
        long firstMinuteDay = days.Count > 0 ? days[0].Day : t;
        var older = firstMinuteDay > f ? db.GetAppHours(f, firstMinuteDay) : [];
        AddHourlyFallback(report, older, report.OnSec);

        // Apps: per-app totals and session counts, summed by the database (as on the Apps page).
        var totals = db.GetAppTotals(f, t);
        var stats = AppStats(totals, apps, NameOf, CategoryOf, FrontCpu(db, f, t));
        foreach (var (id, (count, longest)) in db.GetSessionStats(f, t, MinSessionSec))
            if (stats.TryGetValue(id, out var st)) { st.SessionCount = count; st.LongestSessionSec = longest; }
        report.GamingSec = stats.Values.Where(a => a.Category == AppCategory.Game).Sum(a => a.ActiveSec);
        report.Apps = [.. stats.Values.OrderByDescending(s => s.ActiveSec).ThenByDescending(s => s.OpenSec)];
        foreach (var s in report.Apps.Where(s => s.ActiveSec > 0))
            report.ActiveByCategory[s.Category] = report.ActiveByCategory.GetValueOrDefault(s.Category) + s.ActiveSec;

        // Only the longest sessions: what the page lists (top 10) and what the insights look at (the longest game).
        foreach (var s in db.GetLongestSessions(f, t, MinSessionSec, 200))
        {
            apps.TryGetValue(s.AppId, out var row);
            report.Sessions.Add(new SessionInfo
            {
                AppId = s.AppId, Name = NameOf(s.AppId), Exe = row?.Exe ?? "?", Path = row?.Path, Category = CategoryOf(s.AppId),
                Start = TimeUtil.FromUnix(s.Start), End = TimeUtil.FromUnix(s.End), ActiveSec = s.ActiveSec,
                CpuTempMax = s.CpuTempMax, GpuTempMax = s.GpuTempMax, IsGame = s.IsGame || CategoryOf(s.AppId) == AppCategory.Game,
            });
        }
        report.Crashes = [.. db.GetCrashes(f, t).Where(c => !settings.IsCrashMuted(c.AppExe))];
        report.HasData = days.Count > 0 || totals.Count > 0;

        // One bar per month.
        var firstMonth = new DateTime(from.Year, from.Month, 1);
        var buckets = new Dictionary<DateTime, DayBucket>();
        for (var m = firstMonth; m < to; m = m.AddMonths(1))
            report.Days.Add(buckets[m] = new DayBucket { Day = m });
        DayBucket? BucketOf(long unix)
        {
            var d = TimeUtil.FromUnix(unix);
            return buckets.GetValueOrDefault(new DateTime(d.Year, d.Month, 1));
        }
        foreach (var g in days.GroupBy(d => BucketOf(d.Day)))
        {
            if (g.Key is not { } bucket) continue;
            bucket.OnSec = g.Sum(d => d.Minutes) * 60.0;
            bucket.ActiveSec = g.Sum(d => d.ActiveSec);
            bucket.CpuTempAvg = Ratio(g.Sum(d => d.CpuTempSum), g.Sum(d => d.CpuTempN));
            bucket.GpuTempAvg = Ratio(g.Sum(d => d.GpuTempSum), g.Sum(d => d.GpuTempN));
            bucket.CpuTempMax = g.Max(d => d.CpuTempMax);
            bucket.GpuTempMax = g.Max(d => d.GpuTempMax);
        }
        foreach (var g in older.GroupBy(h => BucketOf(h.Ts)))
        {
            if (g.Key is not { } bucket) continue;
            var list = g.ToList();
            bucket.ActiveSec += list.Sum(h => h.FgSec);
            bucket.OnSec += list.GroupBy(h => h.Ts).Sum(x => Math.Min(3600, x.Sum(h => h.FgSec + h.IdleSec)));
            bucket.CpuTempAvg ??= WeightedAvg(list, h => h.CpuTempSum, h => h.CpuTempN);
            bucket.GpuTempAvg ??= WeightedAvg(list, h => h.GpuTempSum, h => h.GpuTempN);
            bucket.CpuTempMax = Max(bucket.CpuTempMax, list.Max(h => h.CpuTempMax));
            bucket.GpuTempMax = Max(bucket.GpuTempMax, list.Max(h => h.GpuTempMax));
        }
        // What each month's time went on: whole months from the monthly totals. A custom range can begin or end inside a
        // month: that month from its hours within the range (its monthly total would show the whole month's time on a
        // bar that covers ten days of it, and a month entered part-way had no total picked up at all).
        var perMonth = new List<(long Month, long AppId, double FgSec)>();
        long wholeFrom = f, wholeTo = t;
        if (range == ReportRange.Custom)
        {
            var firstWhole = from == firstMonth ? from : firstMonth.AddMonths(1);
            var lastStart = new DateTime(to.Year, to.Month, 1);
            (wholeFrom, wholeTo) = (TimeUtil.ToUnix(firstWhole), TimeUtil.ToUnix(lastStart));
            void Part(DateTime a, DateTime b, DateTime month)
            {
                if (b <= a) return;
                perMonth.AddRange(db.GetAppHours(TimeUtil.ToUnix(a), TimeUtil.ToUnix(b)).GroupBy(h => h.AppId)
                    .Select(g => (TimeUtil.ToUnix(month), g.Key, g.Sum(h => h.FgSec))).Where(x => x.Item3 > 0));
            }
            Part(from, firstWhole < to ? firstWhole : to, firstMonth);
            if (lastStart >= firstWhole) Part(lastStart, to, lastStart);
        }
        if (wholeTo > wholeFrom) perMonth.AddRange(db.GetAppMonths(wholeFrom, wholeTo));
        foreach (var g in perMonth.GroupBy(x => BucketOf(x.Month)))
        {
            if (g.Key is not { } bucket) continue;
            foreach (var (_, app, sec) in g)
            {
                var cat = CategoryOf(app);
                bucket.ActiveByCategory[cat] = bucket.ActiveByCategory.GetValueOrDefault(cat) + sec;
            }
            bucket.TopApp = NameOf(g.MaxBy(x => x.FgSec).AppId);
        }
        AddNoApp(report.Days);
        return report;
    }

    /// <summary>Per-app totals from hourly rows (or rows already summed per app, as GetAppTotals returns).</summary>
    private static Dictionary<long, AppStat> AppStats(IEnumerable<AppHour> hours, IReadOnlyDictionary<long, AppRow> apps,
        Func<long?, string> NameOf, Func<long?, AppCategory> CategoryOf, IReadOnlyDictionary<long, AppCpuUse> front)
    {
        var stats = new Dictionary<long, AppStat>();
        var acc = new Dictionary<long, double[]>(); // cpuTempSum, n, gpuTempSum, n, cpuSum, n, memSum, n, gpuLoadSum, n
        foreach (var h in hours)
        {
            if (!stats.TryGetValue(h.AppId, out var s))
            {
                apps.TryGetValue(h.AppId, out var row);
                s = new AppStat
                {
                    Id = h.AppId,
                    Exe = row?.Exe ?? "?",
                    Name = NameOf(h.AppId),
                    Path = row?.Path,
                    Category = CategoryOf(h.AppId),
                };
                stats[h.AppId] = s;
                acc[h.AppId] = new double[10];
            }
            var a = acc[h.AppId];
            s.ActiveSec += h.FgSec;
            s.AwaySec += h.IdleSec;
            s.BackgroundSec += h.BgSec;
            s.MinimizedSec += h.MinSec;
            a[0] += h.CpuTempSum; a[1] += h.CpuTempN;
            a[2] += h.GpuTempSum; a[3] += h.GpuTempN;
            a[4] += h.CpuSum; a[5] += h.CpuN;
            a[6] += h.MemSum; a[7] += h.MemN;
            a[8] += h.GpuLoadSum; a[9] += h.GpuLoadN;
            s.CpuTempMax = Max(s.CpuTempMax, h.CpuTempMax);
            s.GpuTempMax = Max(s.GpuTempMax, h.GpuTempMax);
            s.GpuHotMax = Max(s.GpuHotMax, h.GpuHotMax);
            s.CpuVoltMax = Max(s.CpuVoltMax, h.CpuVoltMax);
            s.GpuVoltMax = Max(s.GpuVoltMax, h.GpuVoltMax);
            s.CpuPowerMax = Max(s.CpuPowerMax, h.CpuPowerMax);
            s.GpuPowerMax = Max(s.GpuPowerMax, h.GpuPowerMax);
            s.CpuMax = Max(s.CpuMax, h.CpuMax);
            s.MemMax = Max(s.MemMax, h.MemMax);
        }
        foreach (var (id, s) in stats)
        {
            var a = acc[id];
            s.CpuTempAvg = a[1] > 0 ? a[0] / a[1] : null;
            s.GpuTempAvg = a[3] > 0 ? a[2] / a[3] : null;
            // Its CPU use while in front, as the Apps page heads it: the hourly averages count every moment it was
            // running, in front or not, so they would say something else.
            // Hours from before CPU time was kept per app (1.14.0) have only the hourly figure: it stays theirs, so the
            // Apps page on an older period doesn't go blank.
            s.CpuAvg = front.TryGetValue(id, out var fg) && fg.FgSec > 0 ? fg.FgCpuMs / 1000.0 / (fg.FgSec * (double)Environment.ProcessorCount) * 100
                : a[5] > 0 ? a[4] / a[5] : null;
            s.MemAvg = a[7] > 0 ? a[6] / a[7] : null;
            s.GpuLoadAvg = a[9] > 0 ? a[8] / a[9] : null;
        }
        return stats;
    }

    /// <summary>Each app's CPU time while in front and the time it was in front over [<paramref name="f"/>, <paramref name="t"/>), by app.</summary>
    private static Dictionary<long, AppCpuUse> FrontCpu(RigsightDb db, long f, long t) =>
        db.GetAppCpuTotals(f, t, byHour: true).Where(u => u.App != AppCpuUse.AllApps).ToDictionary(u => u.App);

    /// <summary>
    /// What the Apps page needs for a range: per-app totals and session counts, summed by the database. Much
    /// cheaper than <see cref="BuildRaw"/> over long ranges (a year or more), which reads every hourly row and session.
    /// </summary>
    public static Report BuildAppTotals(RigsightDb db, DateTime from, DateTime to, IReadOnlyDictionary<long, AppRow> apps, RigsightSettings settings)
    {
        var report = new Report { Range = ReportRange.Month, From = from, To = to };
        long f = TimeUtil.ToUnix(from), t = TimeUtil.ToUnix(to);
        string NameOf(long? id)
        {
            if (id is not long i || !apps.TryGetValue(i, out var a)) return Lang.T("Unknown");
            return settings.AppNames.TryGetValue(a.Exe, out var alias) ? alias : AppCatalog.KnownName(a.Exe) ?? a.Name;
        }
        AppCategory CategoryOf(long? id)
        {
            if (id is not long i || !apps.TryGetValue(i, out var a)) return AppCategory.Other;
            return settings.AppCategories.TryGetValue(a.Exe, out var c) ? c : a.Category;
        }

        var totals = db.GetAppTotals(f, t);
        report.HasData = totals.Count > 0;
        var stats = AppStats(totals, apps, NameOf, CategoryOf, FrontCpu(db, f, t));
        foreach (var (id, (count, longest)) in db.GetSessionStats(f, t, MinSessionSec))
            if (stats.TryGetValue(id, out var st)) { st.SessionCount = count; st.LongestSessionSec = longest; }
        report.ActiveSec = stats.Values.Sum(a => a.ActiveSec);
        report.GamingSec = stats.Values.Where(a => a.Category == AppCategory.Game).Sum(a => a.ActiveSec);
        report.Apps = [.. stats.Values.OrderByDescending(s => s.ActiveSec).ThenByDescending(s => s.OpenSec)];
        foreach (var s in report.Apps.Where(s => s.ActiveSec > 0))
            report.ActiveByCategory[s.Category] = report.ActiveByCategory.GetValueOrDefault(s.Category) + s.ActiveSec;
        return report;
    }

    // A minute counts as "at the desk" with at least this much active time, and a break is this many minutes away.
    private const int ActiveMinuteSec = 20;
    private const int BreakMinutes = 5;
    private const int LateNightEndsHour = 5;

    /// <summary>When the day started and ended, the longest stretch without a break, and temperatures at like-for-like load.</summary>
    private static void AddDayShape(Report report, List<SystemMinute> minutes, AlertSettings alerts, Func<long?, string> nameOf)
    {
        // Start, end, and the longest stretch without a break (gaps shorter than a break don't end a stretch).
        long runStart = 0, runEnd = 0, bestStart = 0, bestEnd = 0;
        var runApps = new Dictionary<long, int>();
        long? bestApp = null;
        foreach (var m in minutes)
        {
            if (m.ActiveSec < ActiveMinuteSec) continue;
            var time = TimeUtil.FromUnix(m.Ts);
            report.FirstActive ??= time;
            report.LastActive = time.AddMinutes(1);
            // Use in the small hours belongs to the night before, not to "when the day started" (except in a custom
            // range, which starts when it's asked to: its small hours are the end of its own day).
            if (time.Hour < LateNightEndsHour && report.Range != ReportRange.Custom) report.LateUntil = time.AddMinutes(1);
            else report.DayStart ??= time;
            if (runEnd == 0 || m.Ts - runEnd >= BreakMinutes * 60)
            {
                runStart = m.Ts;
                runApps.Clear();
            }
            runEnd = m.Ts + 60;
            if (m.FgApp is long app) runApps[app] = runApps.GetValueOrDefault(app) + 1;
            if (runEnd - runStart > bestEnd - bestStart)
            {
                bestStart = runStart;
                bestEnd = runEnd;
                bestApp = runApps.Count > 0 ? runApps.MaxBy(x => x.Value).Key : null;
            }
        }
        if (bestEnd > bestStart)
            report.LongestStretch = new Stretch(TimeUtil.FromUnix(bestStart), TimeUtil.FromUnix(bestEnd), bestApp is null ? null : nameOf(bestApp));
        // The small hours are the night before running late only when they carry on from it (use in the first half
        // hour after midnight); up at 4:30 after a quiet night is the day starting early.
        if (report.LateUntil is not null && report.FirstActive is { } firstUse && firstUse - report.From >= LateNightCarriesOn)
        {
            report.DayStart = firstUse;
            report.LateUntil = null;
        }

        int awayRun = 0;
        long awayEnd = 0;
        void CloseAway()
        {
            if (awayRun >= Report.LongAwayMinutes) report.LongAwaySec += awayRun * 60;
            awayRun = 0;
        }
        foreach (var m in minutes)
        {
            bool away = m.IdleSec > m.ActiveSec && !(m.CpuLoad >= LoadBands.CpuHeavyLoad) && !(m.GpuLoad >= LoadBands.GpuHeavyLoad);
            if (!away || m.Ts != awayEnd) CloseAway();
            if (!away) continue;
            awayRun++;
            awayEnd = m.Ts + 60;
        }
        CloseAway();

        // By the minute's average: a moment's spike isn't holding a temperature (nor is it for the alert).
        report.CpuTempHeld = minutes.Max(m => m.CpuTemp);
        report.GpuTempHeld = minutes.Max(m => m.GpuTemp);
        report.CpuOverLimitMin = minutes.Count(m => m.CpuTemp >= alerts.CpuLimit);
        report.GpuOverLimitMin = minutes.Count(m => m.GpuTemp >= alerts.GpuLimit);
    }

    private static readonly TimeSpan LateNightCarriesOn = TimeSpan.FromMinutes(30);

    /// <summary>Fan minutes are read for ranges up to this (a week and its "usual"): a month of them per fan is too many.</summary>
    private static readonly TimeSpan FanRangeLimit = TimeSpan.FromDays(8);

    private const int BackgroundMinMinutes = 5;

    /// <summary>
    /// The heat and who made it: minutes over the warm line by the app working the part; heavy work an app did in the
    /// background; clocks running down when hot; how long the GPU took to cool after heavy load.
    /// </summary>
    private static void AddHeat(Report report, List<SystemMinute> minutes, Func<long?, string> nameOf, Func<long?, AppCategory> categoryOf)
    {
        var cpuBy = new Dictionary<long, int>();
        var gpuBy = new Dictionary<long, int>();
        foreach (var m in minutes)
        {
            if (m.CpuTempMax >= Report.HotLine) { report.CpuHotMinutes++; if (m.CpuApp is long a) cpuBy[a] = cpuBy.GetValueOrDefault(a) + 1; }
            if (m.GpuTempMax >= Report.HotLine) { report.GpuHotMinutes++; if (m.GpuApp is long b) gpuBy[b] = gpuBy.GetValueOrDefault(b) + 1; }
        }
        report.CpuHotByApp = [.. cpuBy.OrderByDescending(x => x.Value).Select(x => new HotShare(nameOf(x.Key), x.Value))];
        report.GpuHotByApp = [.. gpuBy.OrderByDescending(x => x.Value).Select(x => new HotShare(nameOf(x.Key), x.Value))];

        // Background work: the longest run of heavy minutes where the app working the part wasn't the one in front
        // (and someone was at the PC to be in front of something).
        BackgroundWork? best = null;
        void Runs(bool gpu, Func<SystemMinute, bool> heavy, Func<SystemMinute, long?> busy)
        {
            long? runApp = null;
            long runStart = 0, runEnd = 0;
            var fronts = new Dictionary<long, int>();
            void Close()
            {
                int length = (int)((runEnd - runStart) / 60);
                if (runApp is long app && length >= BackgroundMinMinutes && (best is null || length > best.Minutes))
                {
                    long front = fronts.MaxBy(x => x.Value).Key;
                    best = new BackgroundWork(nameOf(app), nameOf(front), categoryOf(front), TimeUtil.FromUnix(runStart), length, gpu);
                }
                runApp = null;
                fronts.Clear();
            }
            foreach (var m in minutes)
            {
                bool inRun = heavy(m) && busy(m) is long b && m.FgApp is long f && b != f && m.ActiveSec >= ActiveMinuteSec;
                if (!inRun || busy(m) != runApp || m.Ts != runEnd)
                {
                    if (runApp is not null) Close();
                    if (!inRun) continue;
                    runApp = busy(m);
                    runStart = m.Ts;
                }
                runEnd = m.Ts + 60;
                fronts[m.FgApp!.Value] = fronts.GetValueOrDefault(m.FgApp.Value) + 1;
            }
            if (runApp is not null) Close();
        }
        Runs(false, m => m.CpuLoad >= LoadBands.CpuHeavyLoad, m => m.CpuApp);
        Runs(true, m => m.GpuLoad >= LoadBands.GpuHeavyLoad, m => m.GpuApp);
        report.BackgroundWork = best;
    }

    /// <summary>A run of heavy GPU load is still warming up for this many minutes; after them it's steady.</summary>
    internal const int WarmUpMinutes = 10;

    /// <summary>After heavy work (either chip) ends, this long until the PC counts as at rest again.</summary>
    internal const int RestAfterMinutes = 15;

    private sealed class SteadyAcc
    {
        public int N, CpuN, PowerN, CpuPowerN;
        public double Gpu, Cpu, Power, CpuPower;
        public readonly HashSet<DateTime> Days = [];
    }

    /// <summary>
    /// Each app's steady heavy GPU load (see <see cref="SteadyLoad"/>), the temperatures at rest (see
    /// <see cref="Report.RestTemps"/>), and the hot spot's gap over the core under steady load.
    /// </summary>
    internal static (List<SteadyLoad> Steady, LoadTemps? Resting, LoadTemps? Gap) SteadyOf(List<SystemMinute> minutes, Func<long?, string> nameOf)
    {
        var byApp = new Dictionary<long, SteadyAcc>();
        long? runApp = null;
        long runEnd = 0, busyUntil = 0;
        int runLength = 0, restN = 0, restCpuN = 0, restGpuN = 0, gapN = 0;
        double restCpu = 0, restGpu = 0, gap = 0;
        foreach (var m in minutes)
        {
            bool gpuHeavy = m.GpuLoad >= LoadBands.GpuHeavyLoad;
            if (gpuHeavy || m.CpuLoad >= LoadBands.CpuHeavyLoad) busyUntil = m.Ts + 60 + RestAfterMinutes * 60;
            if (!gpuHeavy)
            {
                runApp = null;
                if (m.Ts < busyUntil || m.ActiveSec < ActiveMinuteSec || !(m.CpuLoad < LoadBands.IdleMaxLoad && m.GpuLoad < LoadBands.IdleMaxLoad)) continue;
                restN++;
                if (m.CpuTemp is double rc) { restCpu += rc; restCpuN++; }
                if (m.GpuTemp is double rg) { restGpu += rg; restGpuN++; }
                continue;
            }
            long app = m.GpuApp ?? 0;
            if (runApp != app || m.Ts != runEnd) (runApp, runLength) = (app, 0);
            runLength++;
            runEnd = m.Ts + 60;
            if (runLength <= WarmUpMinutes || m.GpuTemp is not double gpu) continue;
            if (m.GpuHotMax is double hot && m.GpuTempMax is double top) { gap += hot - top; gapN++; }
            if (m.GpuApp is not long id) continue;
            if (!byApp.TryGetValue(id, out var a)) byApp[id] = a = new SteadyAcc();
            a.N++;
            a.Gpu += gpu;
            if (m.CpuTemp is double c) { a.Cpu += c; a.CpuN++; }
            if (m.GpuPower is double p) { a.Power += p; a.PowerN++; }
            if (m.CpuPower is double cp) { a.CpuPower += cp; a.CpuPowerN++; }
            a.Days.Add(TimeUtil.FromUnix(m.Ts).Date);
        }
        var steady = byApp.Select(x => new SteadyLoad(x.Key, nameOf(x.Key), x.Value.N, x.Value.Days.Count, x.Value.Gpu / x.Value.N,
                x.Value.CpuN > 0 ? x.Value.Cpu / x.Value.CpuN : null, x.Value.PowerN > 0 ? x.Value.Power / x.Value.PowerN : null)
                { CpuPower = x.Value.CpuPowerN > 0 ? x.Value.CpuPower / x.Value.CpuPowerN : null })
            .OrderByDescending(s => s.Minutes).ToList();
        var rest = restN > 0 ? new LoadTemps(restCpuN > 0 ? restCpu / restCpuN : null, restGpuN > 0 ? restGpu / restGpuN : null, restN) : null;
        return (steady, rest, gapN > 0 ? new LoadTemps(null, gap / gapN, gapN) : null);
    }

    /// <summary>Clocks under this share of their run's cool ones count as running down.</summary>
    private const double ThrottleClockShare = 0.88;
    private const int ThrottleMinReference = 3, ThrottleMinMinutes = 3; // a GPU is warm within minutes of a game starting

    /// <summary>The GPU is at its slow-down point from here (NVIDIA's default target is 83°).</summary>
    private const double ThrottleHot = 83;

    /// <summary>
    /// The GPU slowing itself to stay in bounds: within one run of one app's heavy load, minutes at its slow-down point
    /// with clocks well under the same run's while it was cool, at no more power than then. A different game, a
    /// heavier scene drawing more power, or clocks easing a step or two as it warms (as boost does) aren't that.
    /// </summary>
    private static Throttling? ThrottleOf(List<SystemMinute> minutes)
    {
        int slowed = 0;
        double dropSum = 0, fromTemp = double.MaxValue;
        var run = new List<SystemMinute>();
        void Close()
        {
            var cool = run.Where(m => m.GpuTempMax < ThrottleHot - 5 && m.GpuPower is not null).ToList();
            if (cool.Count >= ThrottleMinReference)
            {
                double clock = Median(cool.Select(m => m.GpuClock!.Value)), power = Median(cool.Select(m => m.GpuPower!.Value));
                foreach (var m in run)
                    if (m.GpuTempMax >= ThrottleHot && m.GpuClock < clock * ThrottleClockShare && m.GpuPower <= power * 1.02)
                    {
                        slowed++;
                        dropSum += 1 - m.GpuClock!.Value / clock;
                        fromTemp = Math.Min(fromTemp, m.GpuTempMax!.Value);
                    }
            }
            run.Clear();
        }
        long? app = null;
        long end = 0;
        foreach (var m in minutes)
        {
            bool heavy = m.GpuLoad >= LoadBands.GpuHeavyLoad && m.GpuClock is > 0 && m.GpuTempMax is not null;
            if (!heavy || m.GpuApp != app || m.Ts != end)
            {
                Close();
                if (!heavy) continue;
                app = m.GpuApp;
            }
            run.Add(m);
            end = m.Ts + 60;
        }
        Close();
        return slowed >= ThrottleMinMinutes ? new Throttling(slowed, dropSum / slowed * 100, fromTemp) : null;
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted[sorted.Count / 2];
    }

    /// <summary>
    /// From here a GPU's fans turn: many stop below about 60° on purpose (and keep turning down to about 50° once
    /// started), so only minutes at this or more can say a GPU fan has stopped when it shouldn't.
    /// </summary>
    internal const double GpuFanSpinTemp = 70;


    /// <summary>A fan's run of minutes ends at a gap longer than this (the PC off, asleep or restarting); its start and end
    /// are read from this many minutes each (see <see cref="FanStat.RunDrop"/>).</summary>
    private const int FanRunGapSeconds = 180, FanRunEdgeMinutes = 10;

    /// <summary>
    /// Each fan over the period: the minutes it should have been turning (a GPU fan with the GPU at
    /// <see cref="GpuFanSpinTemp"/> or more; any other fan while the PC was on), how many it read 0 rpm, and the longest
    /// run of those (see <see cref="FanStat"/>). A fan that never should have turned isn't listed.
    /// </summary>
    private static void AddFans(RigsightDb db, Report report, List<SystemMinute> minutes, long from, long to)
    {
        var fans = db.GetFans();
        if (fans.Count == 0) return;
        var byFan = db.GetFanMinutes(from, to).GroupBy(fm => fm.Fan).ToDictionary(g => g.Key, g => g.ToList());
        if (byFan.Count == 0) return;
        var byTs = minutes.ToDictionary(m => m.Ts);
        var steady = FanCurves.Steady(minutes);
        foreach (var fan in fans)
        {
            if (!byFan.TryGetValue(fan.Id, out var fanMinutes)) continue;
            bool gpu = fan.Sensor.StartsWith("/gpu", StringComparison.Ordinal);
            int spin = 0, stopped = 0, run = 0, longest = 0;
            long runStart = 0, last = 0, bestStart = 0;
            double runTemp = 0, bestTemp = 0;
            foreach (var fm in fanMinutes)
            {
                if (!byTs.TryGetValue(fm.Ts, out var m)) continue;
                double? temp = gpu ? m.GpuTemp : m.CpuTemp;
                if (gpu && !(temp >= GpuFanSpinTemp)) { run = 0; continue; } // cool enough to be still on purpose
                spin++;
                if (fm.RpmMax > 0) { run = 0; continue; }
                stopped++;
                if (run == 0 || fm.Ts != last + 60) (run, runStart, runTemp) = (0, fm.Ts, 0);
                run++;
                last = fm.Ts;
                runTemp = Math.Max(runTemp, temp ?? 0);
                if (run > longest) (longest, bestStart, bestTemp) = (run, runStart, runTemp);
            }
            if (spin == 0) continue;
            var follows = FanAnalysis.Of(gpu, fanMinutes, byTs).Follows;
            var turning = fanMinutes.Where(x => x.RpmAvg > 0).Select(x => x.RpmAvg).Order().ToList();
            int? steadyRpm = follows == FanFollows.Steady ? turning[turning.Count / 2] : null;
            int? slowRpm = turning.Count >= FanAnalysis.MinMinutes ? turning[turning.Count / 10] : null;
            // Runs of turning minutes without a gap (the PC on throughout): the speed at each run's start against its end.
            (int From, int To)? runDrop = null;
            var runRpm = new List<int>();
            long lastTs = 0;
            void CloseRun()
            {
                if (runRpm.Count >= 2 * FanRunEdgeMinutes)
                {
                    int head = (int)Median(runRpm.Take(FanRunEdgeMinutes).Select(v => (double)v)), tail = (int)Median(runRpm.TakeLast(FanRunEdgeMinutes).Select(v => (double)v));
                    if (tail < head && (runDrop is null || head - tail > runDrop.Value.From - runDrop.Value.To)) runDrop = (head, tail);
                }
                runRpm.Clear();
            }
            foreach (var x in fanMinutes)
            {
                if (x.RpmAvg <= 0) continue;
                if (runRpm.Count > 0 && x.Ts - lastTs > FanRunGapSeconds) CloseRun();
                runRpm.Add(x.RpmAvg);
                lastTs = x.Ts;
            }
            CloseRun();
            var curve = FanCurves.Of(follows, fanMinutes, byTs, steady);
            report.Fans.Add(new FanStat(fan.Name, fan.Hardware, gpu, spin, stopped, longest,
                longest > 0 ? TimeUtil.FromUnix(bestStart) : null, longest > 0 && bestTemp > 0 ? bestTemp : null)
            {
                Follows = follows,
                SteadyRpm = steadyRpm,
                SlowRpm = slowRpm,
                RunDrop = runDrop,
                Curve = curve.ToDictionary(x => x.Key, x => new FanBin(x.Value.N, x.Value.Sum / x.Value.N)),
            });
        }
    }

    private static double? Avg(IEnumerable<double?> values)
    {
        double sum = 0;
        int n = 0;
        foreach (var v in values)
            if (v is double d) { sum += d; n++; }
        return n > 0 ? sum / n : null;
    }

    private static double? WeightedAvg(IEnumerable<AppHour> hours, Func<AppHour, double> sum, Func<AppHour, int> n)
    {
        double s = 0, c = 0;
        foreach (var h in hours) { s += sum(h); c += n(h); }
        return c > 0 ? s / c : null;
    }

    private static double? Blend(double? a, double weightA, double? b, double weightB) =>
        a is null ? b : b is null ? a : (a * weightA + b * weightB) / (weightA + weightB);

    private static double? Max(double? a, double? b) => a is null ? b : b is null ? a : Math.Max(a.Value, b.Value);
}
