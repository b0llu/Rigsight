using Rigsight.Core.Data;
using Rigsight.Core.Games;
using Rigsight.Core.Reports;
using Rigsight.Core.Settings;
using Rigsight.Core.Stability;

namespace Rigsight.Core.Rewind;

/// <summary>A game or an app through the period: its hours on each day it was on screen (the day's number from the period's first).</summary>
public sealed class RewindRun
{
    public string Name { get; set; } = "";
    public string Exe { get; set; } = "";
    public string? Path { get; set; }
    public double Sec { get; set; }
    /// <summary>Times played (a game, as the Games page counts them) or opened (an app).</summary>
    public int Times { get; set; }
    public SortedDictionary<int, double> Hours { get; set; } = [];

    public int First => Hours.Count > 0 ? Hours.Keys.First() : 0;
}

/// <summary>A stretch of one day, in minutes from its midnight; <see cref="Main"/> is the part the scene is about.</summary>
public sealed record RewindSpan(int From, int To, bool Main = true);

/// <summary>One day of the period, by its stretches.</summary>
public sealed class RewindDay
{
    public DateTime Day { get; set; }
    public double Hours { get; set; }
    public List<RewindSpan> Spans { get; set; } = [];
}

/// <summary>
/// What the scenes need beyond the cards' figures: the period day by day. Saved with the rewind; one saved before
/// 1.38.0 is given its own from history at the next start (see <see cref="RewindStore.FillStories"/>).
/// </summary>
public sealed class RewindStory
{
    /// <summary>The day recording began, when that was inside the period; null when all of it could be recorded.</summary>
    public DateTime? Since { get; set; }
    /// <summary>Every game played, and the apps used the most, the most used first.</summary>
    public List<RewindRun> Games { get; set; } = [];
    public List<RewindRun> Apps { get; set; } = [];
    /// <summary>The day with the most use, the day of the longest sitting, and the day of the hottest moment.</summary>
    public RewindDay? Best { get; set; }
    public RewindDay? Longest { get; set; }
    public RewindDay? Hottest { get; set; }
    /// <summary>Apps installed, updated and removed on each day, from the first.</summary>
    public List<int> Installed { get; set; } = [];
    public List<int> Updated { get; set; } = [];
    public List<int> Removed { get; set; } = [];

    private const int AppsKept = 8, JoinSec = 600;

    public static RewindStory Read(RigsightDb db, RewindFacts f, RigsightSettings settings)
    {
        long from = TimeUtil.ToUnix(f.From), to = TimeUtil.ToUnix(f.To);
        int days = (int)Math.Round((f.To - f.From).TotalDays);
        int DayOf(DateTime t) => (int)Math.Round((t.Date - f.From.Date).TotalDays);
        var apps = db.LoadApps().ToDictionary(a => a.Id);
        var story = new RewindStory();
        if (db.FirstDataTime() is { } first && TimeUtil.FromUnix(first).Date is var began && began > f.From.Date && began < f.To) story.Since = began;

        var runs = db.GetAppDays(from, to).GroupBy(d => d.AppId).Where(g => apps.ContainsKey(g.Key)).Select(g =>
        {
            var run = new RewindRun { Name = ReportBuilder.NameOf(apps, settings, g.Key), Exe = apps[g.Key].Exe, Path = apps[g.Key].Path, Sec = g.Sum(d => d.FgSec) };
            foreach (var d in g.GroupBy(d => DayOf(TimeUtil.FromUnix(d.Day))).Where(d => d.Key >= 0 && d.Key < days))
                if (Math.Round(d.Sum(x => x.FgSec) / 3600, 3) is > 0 and var h) run.Hours[d.Key] = h;
            return (Id: g.Key, Run: run, Kind: ReportBuilder.CategoryOf(apps, settings, g.Key));
        }).Where(r => r.Run.Hours.Count > 0).OrderByDescending(r => r.Run.Sec).ToList();

        var sessions = db.GetSessions(from, to);
        // A minute or more, as the cards count them.
        var opened = sessions.Where(s => s.ActiveSec >= 60).GroupBy(s => s.AppId).ToDictionary(g => g.Key, g => g.Count());
        var stops = GameHistory.Stops(db, settings);
        foreach (var (id, run, kind) in runs)
        {
            // The cards' own figure for it, so the same app never has two (the hours' sum can be a minute off).
            if (f.TopGames.Concat(f.TopApps).FirstOrDefault(t => t.Name == run.Name) is { } said) run.Sec = said.Value;
            if (kind == AppCategory.Game && run.Sec >= 60)
            {
                run.Times = GameHistory.Spans(db, [id], stops).Count(p => p.Start >= from && p.Start < to);
                story.Games.Add(run);
            }
            else if (kind is not (AppCategory.Game or AppCategory.System) && run.Sec >= 300 && story.Apps.Count < AppsKept)
            {
                run.Times = opened.GetValueOrDefault(id);
                story.Apps.Add(run);
            }
        }

        RewindDay DayAt(DateTime day, string? name, Func<RewindSpan, bool>? main = null)
        {
            long start = TimeUtil.ToUnix(day.Date), end = TimeUtil.ToUnix(day.Date.AddDays(1));
            var spans = new List<(long From, long To)>();
            foreach (var s in sessions.Where(s => s.End > start && s.Start < end && (name is null || ReportBuilder.NameOf(apps, settings, s.AppId) == name)).OrderBy(s => s.Start))
            {
                long a = Math.Max(s.Start, start), b = Math.Min(s.End, end);
                if (spans.Count > 0 && a - spans[^1].To < JoinSec) spans[^1] = (spans[^1].From, Math.Max(spans[^1].To, b));
                else spans.Add((a, b));
            }
            int k = DayOf(day);
            return new RewindDay
            {
                Day = day.Date,
                Hours = k >= 0 && k < f.DayHours.Count ? f.DayHours[k] : 0,
                Spans = [.. spans.Where(s => s.To - s.From >= 180).Select(s => new RewindSpan((int)((s.From - start) / 60), (int)((s.To - start) / 60)))
                    .Select(s => main is null ? s : s with { Main = main(s) })],
            };
        }

        if (f.DayHours.Count > 0 && f.DayHours.Max() > 0) story.Best = DayAt(f.From.AddDays(f.DayHours.IndexOf(f.DayHours.Max())), null);
        if (f.LongestGame is { } longest && f.LongestStart is { } s0)
        {
            double a = s0.TimeOfDay.TotalMinutes, b = a + ((f.LongestEnd ?? s0.AddSeconds(longest.Value)) - s0).TotalMinutes;
            story.Longest = DayAt(s0, longest.Name, s => s.To > a && s.From < b);
        }
        if (f.Hottest() is { } hot) story.Hottest = DayAt(hot.At, hot.InGame ? hot.App : null);

        var changes = db.GetChanges(from, to);
        List<int> PerDay(ChangeKind kind)
        {
            var n = new int[days];
            foreach (var c in changes.Where(c => c.Kind == kind)) if (DayOf(c.Time) is var d && d >= 0 && d < days) n[d]++;
            return [.. n];
        }
        (story.Installed, story.Updated, story.Removed) = (PerDay(ChangeKind.AppInstalled), PerDay(ChangeKind.AppUpdated), PerDay(ChangeKind.AppRemoved));
        return story;
    }
}
