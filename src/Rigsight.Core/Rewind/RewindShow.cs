using System.Globalization;

namespace Rigsight.Core.Rewind;

/// <summary>One scene of a rewind as it's watched: its words and figures, put together from the facts in the language in use.</summary>
public abstract record RewindScene(string Id, string Title);

public sealed record OpeningScene(string Title, string Sub, string Word) : RewindScene("opening", Title);

/// <summary>A bar a day: the hours in use, and the day with the most of them marked.</summary>
public sealed record DaysScene(string Title, double Hours, string On, string Note, int? Best, string BestDay, string BestHours) : RewindScene("days", Title);

/// <summary>A building an hour of the day; a window is <see cref="Unit"/> hours of use.</summary>
public sealed record CityScene(string Title, string Sub, string Note, double Unit, int Busiest) : RewindScene("city", Title);

public sealed record AppsScene(string Title, IReadOnlyList<RewindRun> Apps, string Sub) : RewindScene("apps", Title);

public sealed record MonthTower(DateTime Month, int From, int To, double Hours, RewindItem? Top);

public sealed record MonthsScene(string Title, string Sub, IReadOnlyList<MonthTower> Months) : RewindScene("months", Title);

/// <summary>The CPU's and GPU's energy as cables; without a reading, the hottest it got in their place.</summary>
public sealed record PcScene(string Title, string Big, string Unit, string Label, IReadOnlyList<string> Lines, double? CpuWh, double? GpuWh) : RewindScene("pc", Title);

public sealed record DownloadsScene(string Title, string Big, string Unit, string Sub, IReadOnlyList<RewindItem> Apps, string? Most) : RewindScene("downloads", Title);

public sealed record RewindCount(int Count, string Words);

/// <summary>A dot for each change above the line of days and each problem under it.</summary>
public sealed record ChangesScene(string Title, IReadOnlyList<RewindCount> Changed, IReadOnlyList<RewindCount> Wrong, string? Calm, string? Driver, string? DriverDay, int DriverAt, string? Note)
    : RewindScene("changes", Title);

public sealed record GamesScene(string Title, string Sub, IReadOnlyList<RewindRun> Games) : RewindScene("games", Title);

public sealed record KeyDay(string Day, string Big, string Line, RewindDay Spans, int Index, double? Dot);

/// <summary>Two records on days side by side in one game.</summary>
public sealed record PairScene(string Title, RewindRun Game, IReadOnlyList<KeyDay> Days) : RewindScene("pair", Title);

/// <summary>One day across the whole width: the longest sitting (its game's art in the played part), or the day with the most use.</summary>
public sealed record DayScene(string Title, KeyDay Day, RewindRun? Game) : RewindScene("day", Title);

public sealed record MainGameScene(string Title, string Name, string Big, string Line, RewindRun Game) : RewindScene("main", Title);

/// <summary>The games' (or apps') hours adding up day by day to the result, the first of them the winner.</summary>
public sealed record RaceScene(string Title, IReadOnlyList<RewindRun> Runners, bool Apps, string Won, string Why, string? Gap) : RewindScene("race", Title);

public sealed record EndScene(string Title, RewindPoster Poster) : RewindScene("end", Title);

/// <summary>
/// What the picture to share says: a year's or a month's big letters, each with a game's art, or for three and six
/// months a row per month in use (<paramref name="Months"/>), with the game or app it was spent on the most and its time.
/// </summary>
public sealed record RewindPoster(string Name, string Head, IReadOnlyList<(string Name, string Value)> Rows, string? Foot, string? Since,
    IReadOnlyList<(string Letter, RewindItem? Art)> Letters, IReadOnlyList<(string Month, RewindItem? Top)> Months, bool City);

/// <summary>
/// A rewind as it's watched (1.38.0): which scenes, in which order, and what each says. By fixed rules from the
/// period's own figures. What a PC has nothing for is left out, never shown as a zero.
/// </summary>
public sealed class RewindShow
{
    public required RewindFacts Facts { get; init; }
    public required IReadOnlyList<RewindScene> Scenes { get; init; }
    public required IReadOnlyList<RewindRun> Games { get; init; }
    public required IReadOnlyList<RewindRun> Apps { get; init; }
    /// <summary>The bars' colours say the game played most each day, or the app used most on a PC that plays little or nothing.</summary>
    public required bool ByGame { get; init; }
    /// <summary>The day recording began, counted from the period's first (0: all of it was recorded).</summary>
    public required int Start { get; init; }
    public int DayCount => Facts.DayHours.Count;

    /// <summary>Under this share of the time in use, games aren't what the period was about: the apps lead.</summary>
    private const double LightShare = 0.15;
    /// <summary>A game or app with this much of the time needs no race.</summary>
    private const double MainShare = 0.5, MonthMainShare = 1.0 / 3;
    /// <summary>A finish this close is said as one.</summary>
    private const double CloseShare = 0.12;

    private static CultureInfo C => CultureInfo.CurrentCulture;
    private static string Day(DateTime d) => d.ToString("d MMMM", C);
    private static string LongDay(DateTime d) => d.ToString("dddd d MMMM", C);
    private static string Clock(DateTime d) => d.ToString(TimeText.Fit("h:mm tt"), C);
    private static string Hour(int h) => DateTime.Today.AddHours(h % 24).ToString(TimeText.Fit("h tt"), C);
    private static string Whole(double v) => Math.Round(v).ToString("N0", C);
    private static string MonthName(DateTime d) => d.ToString("MMMM", C);

    public static RewindShow Of(RewindFacts f)
    {
        bool played = f.Games && f.GamingSec >= 1800;
        bool byGame = played && f.GamingSec >= f.ActiveSec * LightShare;
        bool month = f.Kind == RewindKind.Month;
        static List<RewindRun> Runs(List<RewindRun>? read, List<RewindItem> top) => read is { Count: > 0 } ? read
            : [.. top.Select(t => new RewindRun { Name = t.Name, Exe = t.Exe, Path = t.Path, Sec = t.Value, Times = t.Count })];
        var games = played ? Runs(f.Story?.Games, f.TopGames) : [];
        var apps = Runs(f.Story?.Apps, f.TopApps);
        int start = f.Story?.Since is { } since ? Math.Clamp((int)(since.Date - f.From.Date).TotalDays, 0, Math.Max(0, f.DayHours.Count - 1)) : 0;
        string title = RewindCards.Title(f);
        string recorded = start > 0 ? Lang.T($"Recorded since {Day(f.From.AddDays(start))}") : Lang.T($"In use on {f.DayHours.Count(h => h > 0)} of its {f.DayHours.Count} days");

        var scenes = new List<RewindScene>
        {
            new OpeningScene(RewindCards.Ready(f), recorded, Word(f)),
            Days(f, byGame, start),
        };
        if (City(f) is { } city) scenes.Add(city);

        var race = month && byGame ? null : Race(byGame ? games : apps, !byGame, f);
        var climax = (RewindScene?)race ?? (byGame ? null : Desk(apps));
        if (byGame) { if (Desk(apps) is { } desk) scenes.Add(desk); }
        else if (Months(f, start) is { } months) scenes.Add(months);

        // The year's two records, when they fell on days side by side in one game.
        var pair = Pair(f, games);
        bool hotSaid = pair is not null || !f.Heat;
        var moment = (RewindScene?)pair ?? Moment(f, games, ref hotSaid);
        if (Pc(f, hotSaid) is { } pc) scenes.Add(pc);
        if (f.Internet && Downloads(f) is { } down) scenes.Add(down);
        if (f.Changes && Changes(f, start) is { } changes) scenes.Add(changes);

        var main = games.Count > 0 ? MainGame(f, games) : null;
        if (byGame && month)
        {
            // A month's main game first, then one day of it; without one game above the rest, the race.
            if (games[0].Sec >= f.GamingSec * MonthMainShare || Race(games, false, f) is not { } monthRace) { scenes.Add(main!); if (moment is not null) scenes.Add(moment); }
            else { if (moment is not null) scenes.Add(moment); scenes.Add(monthRace); }
        }
        else
        {
            if (games.Count >= 3) scenes.Add(Wall(f, games));
            else if (main is not null && !byGame) scenes.Add(main);
            if (moment is not null) scenes.Add(moment);
            if (climax is not null) scenes.Add(climax);
            else if (main is not null) scenes.Add(main);
        }

        scenes.Add(new EndScene(Lang.T($"That was your {title}"), Poster(f, byGame, games, apps, start, recorded)));
        return new RewindShow { Facts = f, Scenes = scenes, Games = games, Apps = apps, ByGame = byGame, Start = start };
    }

    /// <summary>The opening's big word: "2026", "DEC", "OCT – DEC".</summary>
    private static string Word(RewindFacts f) => f.Kind == RewindKind.Year ? RewindCards.CoverWord(f)
        : f.Kind == RewindKind.Month ? Short(f.From) : $"{Short(f.From)} – {Short(f.To.AddDays(-1))}";

    private static string Short(DateTime d) => d.ToString("MMM", C).Trim('.').ToUpper(C);

    private static DaysScene Days(RewindFacts f, bool byGame, int start)
    {
        string title = f.Kind switch
        {
            RewindKind.Month => Lang.T($"Your {MonthName(f.From)}"),
            RewindKind.Year when start > 0 => Lang.T($"Your year since {MonthName(f.From.AddDays(start))}"),
            RewindKind.Year => Lang.T("Your year"),
            _ => Lang.T($"Your {RewindCards.Title(f)}"),
        };
        // Said on a PC that plays; without games that day has a scene of its own.
        double most = f.DayHours.Count > 0 ? f.DayHours.Max() : 0;
        int? best = byGame && most > 0 ? f.DayHours.IndexOf(most) : null;
        return new DaysScene(title, f.ActiveSec / 3600, Lang.T($"Your PC was on for {Whole(f.OnSec / 3600)} hours."),
            byGame ? Lang.T("Each bar is how long you used your PC that day. Its color is the game you played most.")
                : Lang.T("Each bar is how long you used your PC that day. Its color is the app you used most."),
            best, best is { } b ? LongDay(f.From.AddDays(b)) : "", Units.Duration(most * 3600));
    }

    /// <summary>The most windows a building has, four to a floor: what fits under the words.</summary>
    private const int MostWindows = 92;

    private static CityScene? City(RewindFacts f)
    {
        double most = f.UseHours.Length == 24 ? f.UseHours.Max() : 0;
        if (most < 0.5) return null;
        double unit = new[] { 0.25, 0.5, 1, 2, 3, 4, 5, 10, 20, 50 }.First(u => most / u <= MostWindows);
        int busiest = Array.IndexOf(f.UseHours, most);
        string sub = Lang.T($"Most time in use between {Hour(busiest)} and {Hour(busiest + 1)}.");
        // The longest run of hours with next to none of it, if there is one of three hours or more.
        var (from, length) = Enumerable.Range(0, 24).Select(h => (h, n: Enumerable.Range(0, 24).TakeWhile(k => f.UseHours[(h + k) % 24] < most * 0.04).Count())).MaxBy(x => x.n);
        if (length >= 3) sub += " " + Lang.T($"Almost none from {Hour(from)} to {Hour(from + length)}.");
        string note = unit < 1 ? Lang.T($"Each window is {unit * 60:0} minutes of use.") : unit == 1 ? Lang.T("Each window is one hour of use.") : Lang.T($"Each window is {unit:0} hours of use.");
        return new CityScene(Lang.T("When you used your PC"), sub, note, unit, busiest);
    }

    private static AppsScene? Desk(IReadOnlyList<RewindRun> apps)
    {
        var shown = apps.Where(a => a.Sec >= 600).Take(5).ToList();
        if (shown.Count == 0) return null;
        var first = shown[0];
        int on = first.Hours.Count;
        string sub = on == 0 ? "" : first.Times > 1
            ? on == 1 ? Lang.T($"On your screen on 1 day, opened {first.Times:N0} times") : Lang.T($"On your screen on {on} days, opened {first.Times:N0} times")
            : on == 1 ? Lang.T("On your screen on 1 day") : Lang.T($"On your screen on {on} days");
        return new AppsScene(shown.Count == 1 ? Lang.T("The app you used most") : Lang.T("The apps you used most"), shown, sub);
    }

    private static MonthsScene? Months(RewindFacts f, int start)
    {
        var towers = new List<MonthTower>();
        foreach (var m in f.Months)
        {
            int a = (int)(m.Start - f.From).TotalDays, b = Math.Min(f.DayHours.Count, (int)(m.Start.AddMonths(1) - f.From).TotalDays);
            if (b <= start || a >= b) continue; // before recording began
            a = Math.Max(a, start);
            // The app used most in it, by the days' own figures (the saved month's top can be a game).
            RewindItem? top = f.Story?.Apps.Select(r => new RewindItem(r.Name, r.Exe, r.Path, 3600 * r.Hours.Where(h => h.Key >= a && h.Key < b).Sum(h => h.Value))).MaxBy(r => r.Value);
            towers.Add(new MonthTower(m.Start, a, b, m.Hours, top is { Value: > 0 } ? top : null));
        }
        return towers.Count(t => t.Hours > 0) < 2 ? null
            : new MonthsScene(Lang.T("Month by month"), Lang.T("Your hours each month, and the app you used most in it."), towers);
    }

    private static PcScene? Pc(RewindFacts f, bool hotSaid)
    {
        string? heat = null;
        if (!hotSaid && f.Hottest() is { } hot)
        {
            string part = hot == f.HotSpot ? Lang.T("Your GPU’s hot spot") : hot == f.GpuHot ? Lang.T("Your GPU") : Lang.T("Your CPU");
            string when = hot.App is { } app
                ? hot.InGame ? Lang.T($"while you played {app} on {LongDay(hot.At)}") : Lang.T($"while {app} was in front on {LongDay(hot.At)}")
                : Lang.T($"on {LongDay(hot.At)}");
            heat = Lang.T($"{part} got to {Units.TempShort(hot.Value)}, {when}.");
        }
        if (RewindCards.EnergyCard(f) is { } energy)
        {
            var lines = new[] { energy.Sub, heat }.OfType<string>().Where(s => s.Length > 0).ToList();
            string label = f.CpuWh is not null && f.GpuWh is not null ? Lang.T("CPU and GPU together") : energy.Label;
            return new PcScene(Lang.T("Inside your PC"), energy.Big, "kWh", label, lines, f.CpuWh, f.GpuWh);
        }
        if (heat is null || f.Hottest() is not { } max) return null;
        return new PcScene(Lang.T("Inside your PC"), Units.TempShort(max.Value), "", Lang.T("The hottest it got"), [heat], null, null);
    }

    private static DownloadsScene? Downloads(RewindFacts f)
    {
        if (f.Down < 1L << 30 || f.TopInternet.Count == 0) return null;
        string data = Units.Data(f.Down);
        int space = data.LastIndexOf(' ');
        return new DownloadsScene(Lang.T("Your downloads"), data[..space], data[(space + 1)..], Lang.T($"downloaded, and {Units.Data(f.Up)} uploaded"), f.TopInternet,
            f.TopInternet.Count >= 3 ? Lang.T("These 3 apps downloaded the most.") : null);
    }

    private static ChangesScene? Changes(RewindFacts f, int start)
    {
        // Counted over the days drawn, so the figures are the dots: Windows' own log can reach back before recording.
        static int Sum(IReadOnlyList<int>? days, int start) => days?.Skip(start).Sum() ?? 0;
        var s = f.Story;
        var (installed, updated, removed) = s is { Installed.Count: > 0 } ? (Sum(s.Installed, start), Sum(s.Updated, start), Sum(s.Removed, start)) : (f.Installed, f.Updated, f.Removed);
        int crashes = Sum(f.CrashesByDay, start), offs = Sum(f.ShutOffsByDay, start);
        var changed = new List<RewindCount> { new(installed, Lang.T("installed")), new(updated, Lang.T("updated")), new(removed, Lang.T("removed")) };
        var wrong = crashes + offs == 0 ? [] : new List<RewindCount>
        {
            new(crashes, crashes == 1 ? Lang.T("app crash") : Lang.T("app crashes")),
            new(offs, offs == 1 ? Lang.T("blue screen or sudden shut-off") : Lang.T("blue screens and sudden shut-offs")),
        };
        bool any = installed + updated + removed > 0;
        if (!any && wrong.Count == 0 && f.NewDriver is null) return null;
        int driver = f.NewDriverAt is { } at ? (int)(at.Date - f.From.Date).TotalDays : -1;
        bool showDriver = f.NewDriver is not null && driver >= start && driver < f.DayHours.Count;
        return new ChangesScene(any || showDriver ? Lang.T("What changed on your PC") : Lang.T("What went wrong"), any ? changed : [], wrong,
            wrong.Count == 0 ? Lang.T("Not one app or game crashed, and your PC never shut off suddenly.") : null,
            showDriver ? Lang.T("New graphics driver") : null, showDriver ? Lang.T($"Version {f.NewDriver}, {Day(f.NewDriverAt!.Value)}") : null, driver,
            start > 0 ? Lang.T($"Counted since {Day(f.From.AddDays(start))}, when recording began.") : null);
    }

    /// <summary>The most covers the wall holds: past it, the ones played most.</summary>
    public const int WallHolds = 27;

    private static GamesScene Wall(RewindFacts f, IReadOnlyList<RewindRun> games)
    {
        string sub = Lang.T($"{f.GameCount} games in {Spent(f.GamingSec)}.");
        // The longest run of days with a game in each.
        var on = games.SelectMany(g => g.Hours.Keys).Distinct().Order().ToList();
        int best = 0, at = 0;
        for (int i = 0, run = 0; i < on.Count; i++) { run = i > 0 && on[i] == on[i - 1] + 1 ? run + 1 : 1; if (run > best) (best, at) = (run, i); }
        if (best >= 5) sub += " " + Lang.T($"You played every day from {Day(f.From.AddDays(on[at - best + 1]))} to {Day(f.From.AddDays(on[at]))}.");
        return new GamesScene(Lang.T("The games you played"), sub, [.. games.Take(WallHolds).OrderBy(g => g.First).ThenByDescending(g => g.Sec)]);
    }

    /// <summary>A long time inside a sentence: whole hours from ten ("231 hours", never "30h 00m").</summary>
    private static string Spent(double sec) => sec >= 36000 ? Lang.T($"{Whole(sec / 3600)} hours") : Units.Duration(sec);

    private static int IndexOf(RewindFacts f, DateTime day) => (int)Math.Round((day.Date - f.From.Date).TotalDays);

    private static KeyDay? SittingDay(RewindFacts f) => f is { LongestGame: { } g, LongestStart: { } at, Story.Longest: { } day } && g.Value >= 1200
        ? new KeyDay(LongDay(at), Units.Duration(g.Value), Lang.T($"Your longest sitting, from {Clock(at)}"), day, IndexOf(f, at), null) : null;

    private static PairScene? Pair(RewindFacts f, IReadOnlyList<RewindRun> games)
    {
        if (f.Hottest() is not { InGame: true } hot || SittingDay(f) is not { } sitting || f.Story?.Hottest is not { } day
            || hot.App != f.LongestGame!.Name || games.FirstOrDefault(g => g.Name == hot.App) is not { } game) return null;
        int apart = IndexOf(f, hot.At) - sitting.Index;
        if (Math.Abs(apart) != 1) return null;
        string part = hot == f.HotSpot ? Lang.T($"The hottest your GPU hot spot got, at {Clock(hot.At)}") : hot == f.GpuHot ? Lang.T($"The hottest your GPU got, at {Clock(hot.At)}") : Lang.T($"The hottest your CPU got, at {Clock(hot.At)}");
        var heat = new KeyDay(LongDay(hot.At), Units.TempShort(hot.Value), part, day, IndexOf(f, hot.At), hot.At.TimeOfDay.TotalMinutes);
        return new PairScene(Lang.T($"Two days with {game.Name}"), game, apart < 0 ? [heat, sitting] : [sitting, heat]);
    }

    private static DayScene? Moment(RewindFacts f, IReadOnlyList<RewindRun> games, ref bool hotSaid)
    {
        if (games.Count > 0 && SittingDay(f) is { } sitting && games.FirstOrDefault(g => g.Name == f.LongestGame!.Name) is { } game)
            return new DayScene(Lang.T("Your longest sitting"), sitting with { Line = Lang.T($"{game.Name}, from {Clock(f.LongestStart!.Value)}, not counting breaks") }, game);
        if (games.Count > 0 || f.Story?.Best is not { Spans.Count: > 0, Hours: >= 1 } best) return null;
        // A minute or two after midnight isn't where the day began.
        var first = best.Spans.FirstOrDefault(s => s.To - s.From >= 30) ?? best.Spans[0];
        string line = Lang.T($"In use from {Clock(best.Day.AddMinutes(first.From))} to {Clock(best.Day.AddMinutes(best.Spans[^1].To))}, with breaks");
        return new DayScene(Lang.T("Your longest day"), new KeyDay(LongDay(best.Day), Units.Duration(best.Hours * 3600), line, best, IndexOf(f, best.Day), null), null);
    }

    private static MainGameScene MainGame(RewindFacts f, IReadOnlyList<RewindRun> games)
    {
        var g = games[0];
        string line = games.Count == 1
            ? g.Times == 1 ? Lang.T("You played it once.") : g.Times > 1 ? Lang.T($"You played it {g.Times} times.") : ""
            : Lang.T($"That’s {Math.Round(Math.Min(1, g.Sec / f.GamingSec) * 100):0}% of your {Spent(f.GamingSec)} in games.");
        if (StartedLate(g, f)) line += " " + Lang.T($"You first played it on {Day(f.From.AddDays(g.First))}.");
        return new MainGameScene(games.Count == 1 ? Lang.T("The game you played") : Lang.T("The game you played most"), g.Name, Units.Duration(g.Sec), line.Trim(), g);
    }

    /// <summary>First used in the period's later part, and so later than recording began.</summary>
    private static bool StartedLate(RewindRun r, RewindFacts f)
    {
        int start = f.Story?.Since is { } since ? IndexOf(f, since) : 0;
        return r.Hours.Count > 0 && r.First - start > (f.DayHours.Count - start) / 3.0;
    }

    /// <summary>The race, when there is one to watch: three or more with an hour each, none with half of it all, and the lead changing hands or a close finish.</summary>
    private static RaceScene? Race(IReadOnlyList<RewindRun> all, bool apps, RewindFacts f)
    {
        var runners = all.Where(r => r.Sec >= 3600 && r.Hours.Count > 0).Take(8).ToList();
        if (runners.Count < 3 || runners[0].Sec >= all.Sum(r => r.Sec) * MainShare) return null;
        var (first, second) = (runners[0], runners[1]);
        double gap = Apart(first, second);
        bool close = gap < first.Sec * CloseShare;
        int start = f.Story?.Since is { } since ? IndexOf(f, since) : 0;
        if (!close && !new RewindRace(runners, start, f.DayHours.Count).LeadChanges) return null;
        string why = (close, StartedLate(second, f)) switch
        {
            (true, true) => apps ? Lang.T($"{second.Name} came within {Units.Duration(gap)}, and you first used it on {Day(f.From.AddDays(second.First))}.")
                : Lang.T($"{second.Name} came within {Units.Duration(gap)}, and you first played it on {Day(f.From.AddDays(second.First))}."),
            (true, false) => Lang.T($"{second.Name} came within {Units.Duration(gap)}."),
            _ => Lang.T($"{second.Name} came second, {Units.Duration(gap)} behind."),
        };
        return new RaceScene(apps ? Lang.T("The apps you used most") : Lang.T("The games you played most"), runners, apps,
            apps ? Lang.T($"You used {first.Name} the most") : Lang.T($"You played {first.Name} the most"), why, close ? Units.Duration(gap) : null);
    }

    /// <summary>How far apart two times are as they're written, each in whole minutes: 185h 43m and 97h 36m are 88h 07m apart.</summary>
    private static double Apart(RewindRun first, RewindRun second) =>
        (Math.Floor(first.Sec / 60) - Math.Floor(second.Sec / 60)) * 60 is > 0 and var minutes ? minutes : first.Sec - second.Sec;

    private static RewindPoster Poster(RewindFacts f, bool byGame, IReadOnlyList<RewindRun> games, IReadOnlyList<RewindRun> apps, int start, string recorded)
    {
        var two = (byGame ? games : apps).Take(2).ToList();
        string head = !byGame ? Lang.T($"{Whole(f.ActiveSec / 3600)} hours in use")
            : f.GameCount == 1 ? Lang.T($"1 game, {Whole(f.GamingSec / 3600)} hours played") : Lang.T($"{f.GameCount} games, {Whole(f.GamingSec / 3600)} hours played");
        string? foot = two.Count == 2 && Apart(two[0], two[1]) is var gap && gap < two[0].Sec * CloseShare ? Lang.T($"{Units.Duration(gap)} apart") : null;
        static RewindItem Item(RewindRun r) => new(r.Name, r.Exe, r.Path, r.Sec);
        var letters = f.Kind switch
        {
            RewindKind.Year => f.From.Year.ToString(CultureInfo.InvariantCulture).Select((c, i) => (c.ToString(), games.Count > 0 ? Item(games[i % Math.Min(4, games.Count)]) : null)),
            RewindKind.Month => Short(f.From).Select(c => (c.ToString(), games.Count > 0 ? (RewindItem?)Item(games[0]) : null)),
            _ => [],
        };
        RewindItem? TopOf(DateTime month)
        {
            int a = IndexOf(f, month), b = IndexOf(f, month.AddMonths(1));
            return (byGame ? games : apps).Select(r => new RewindItem(r.Name, r.Exe, r.Path, 3600 * r.Hours.Where(h => h.Key >= a && h.Key < b).Sum(h => h.Value)))
                .Where(r => r.Value >= 60).MaxBy(r => r.Value);
        }
        // Their first letters alone ("SOND") read as a word that means nothing (the user, 2027-01-02).
        var months = f.Kind is RewindKind.Quarter or RewindKind.Half ? f.Months.Where(m => m.Hours > 0).Select(m => (Short(m.Start), TopOf(m.Start))) : [];
        return new RewindPoster($"{RewindCards.TitleWithYear(f)}", head, [.. two.Select(r => (r.Name, Units.Duration(r.Sec)))], foot, start > 0 ? recorded : null, [.. letters], [.. months], !byGame);
    }
}

/// <summary>
/// The race's own clock: who has how many hours at any moment of it, and who leads. It runs steadily to the day a late
/// finisher joins (or the last fifth), then on to the last stretch, which goes slowest.
/// </summary>
public sealed class RewindRace
{
    public const double Run = 12200;
    private const double First = 6500, Then = 8700;
    private readonly double[][] _sums;
    private readonly double _a, _b;
    private readonly List<(int Day, int Who)> _leads = [];

    public int Days { get; }
    /// <summary>The runner that joined in the second half and still finished in the top two; -1 for none.</summary>
    public int Late { get; } = -1;
    public double LateDay => _a;
    public double Top { get; }

    public RewindRace(IReadOnlyList<RewindRun> runners, int start, int dayCount)
    {
        Days = Math.Max(2, dayCount - start);
        _sums = [.. runners.Select(r =>
        {
            var sums = new double[Days];
            double sum = 0;
            for (int d = 0; d < Days; d++) sums[d] = sum += r.Hours.GetValueOrDefault(start + d);
            return sums;
        })];
        for (int i = Math.Min(2, runners.Count) - 1; i >= 0; i--) if (runners[i].First - start > Days * 0.5 && Late < 0) Late = i;
        _a = Late >= 0 ? Math.Min(Days - 2, runners[Late].First - start) : Days * 0.8;
        _b = Math.Min(Days, Math.Max(_a + 1, Days * 0.92));
        Top = Math.Max(0.01, _sums.Max(s => s[^1]));
        int was = -1;
        for (int d = 0; d < Days; d++)
        {
            int who = Array.IndexOf(Ranks(d + 0.999), 0);
            if (who != was) _leads.Add((d, who));
            was = who;
        }
    }

    /// <summary>The lead changed hands after the first tenth, when who's ahead says something.</summary>
    public bool LeadChanges => _leads.Any(l => l.Day > Days * 0.1);

    /// <summary>The day of the race, and how far into it, at <paramref name="t"/> ms from its start.</summary>
    public double DayAt(double t) => t <= 0 ? 0 : t < First ? t / First * _a : t < Then ? _a + (t - First) / (Then - First) * (_b - _a) : t < Run ? _b + (t - Then) / (Run - Then) * (Days - _b) : Days;

    public double HoursAt(int runner, double day)
    {
        int i = Math.Clamp((int)Math.Floor(day), 0, Days - 1);
        double f = Math.Clamp(day - i, 0, 1), before = i > 0 ? _sums[runner][i - 1] : 0;
        return before + (_sums[runner][i] - before) * f;
    }

    /// <summary>Each runner's place (0 is first).</summary>
    public int[] Ranks(double day)
    {
        var order = Enumerable.Range(0, _sums.Length).OrderByDescending(i => HoursAt(i, day)).ThenBy(i => i).ToArray();
        var ranks = new int[order.Length];
        for (int k = 0; k < order.Length; k++) ranks[order[k]] = k;
        return ranks;
    }

    /// <summary>Who leads on a day, and since which.</summary>
    public (int Since, int Who) LeadAt(double day) => _leads.Last(l => l.Day <= day + 0.001);
}
