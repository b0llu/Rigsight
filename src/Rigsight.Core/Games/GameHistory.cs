using Rigsight.Core.Data;
using Rigsight.Core.Reports;
using Rigsight.Core.Settings;
using Rigsight.Core.Stability;

namespace Rigsight.Core.Games;

/// <summary>How a play ended. Only the game's own problems and the PC's (not a power cut) need a look.</summary>
public enum PlayEnd { Closed, PowerCut, ShutOff, BlueScreen, DriverReset, Crashed, Hung }

/// <summary>
/// One time a game was played: its sessions with breaks under <see cref="GameHistory.JoinGapSec"/> joined, never across
/// a shut-off, a crash or a restart. <see cref="Stats"/> is what its minutes say.
/// </summary>
public sealed record GamePlay(long Start, long End, double ActiveSec, int Parts, PlayStats Stats, PlayEnd Ending)
{
    public DateTime StartTime => TimeUtil.FromUnix(Start);
    public DateTime EndTime => TimeUtil.FromUnix(End);
    /// <summary>A power cut, or none: nothing about the game. The rest are its own or the PC's problems.</summary>
    public bool EndedBadly => Ending is not (PlayEnd.Closed or PlayEnd.PowerCut);
}

/// <summary>A game's usual while played, from its own plays at the same graphics card power (like for like).</summary>
public sealed record GameUsual(double Gpu, double Cpu, double Power, int Plays);

/// <summary>Something that changed on the PC between two plays; <see cref="After"/> is the index of the play before it.</summary>
public sealed record ChangeBetween(int After, SystemChange Change);

/// <summary>A game in the library: what RigSight saw played, what a launcher says is installed, or both.</summary>
public sealed record GameEntry
{
    public required string Name { get; init; }
    /// <summary>The game's programs RigSight has history for (usually one), the most played first.</summary>
    public IReadOnlyList<long> AppIds { get; init; } = [];
    public IReadOnlyList<string> Exes { get; init; } = [];
    public string? ExePath { get; init; }
    public InstalledGame? Installed { get; init; }
    /// <summary>Where it came from: the launcher listing it, else worked out from where it was installed.</summary>
    public Launcher? Launcher { get; init; }
    public double ActiveSec { get; init; }
    public int Sessions { get; init; }
    public DateTime? FirstPlayed { get; init; }
    public DateTime? LastPlayed { get; init; }
    /// <summary>How busy it kept the graphics card on average, for the "Hardest on your PC" order.</summary>
    public double? GpuLoad { get; init; }

    /// <summary>
    /// No launcher lists it, but the program RigSight saw played is still on the PC: a game copied into a folder, a
    /// standalone install, one from a launcher RigSight can't read. It counts as installed (it can be played from here).
    /// </summary>
    public bool OnDisk { get; init; }

    public bool IsInstalled => Installed is not null || OnDisk;
    public bool HasHistory => AppIds.Count > 0;
    public string Key => Installed?.Key ?? "app:" + (Exes.FirstOrDefault() ?? Name);
}

/// <summary>Everything the Games page shows for one game.</summary>
public sealed record GameStory
{
    public required GameEntry Entry { get; init; }
    public IReadOnlyList<GamePlay> Plays { get; init; } = [];
    /// <summary>The one play with frames, minute by minute, while it's the only one (empty from the second on).</summary>
    public IReadOnlyList<SystemMinute> OnlyPlayMinutes { get; init; } = [];
    public GameUsual? Usual { get; init; }
    public IReadOnlyList<ChangeBetween> Changes { get; init; } = [];
    /// <summary>Time in front over the last four weeks, oldest first, ending today.</summary>
    public IReadOnlyList<double> WeekSec { get; init; } = [0, 0, 0, 0];
    public DayOfWeek? PlayedMostOn { get; init; }
    public PlayStats All { get; init; } = new();
    /// <summary>The game's own crashes and hangs, driver resets, and shut-offs that weren't a power cut, in its plays.</summary>
    public int Crashes { get; init; }
    public int Hangs { get; init; }
    public int DriverResets { get; init; }
    public int ShutOffs { get; init; }
    public IReadOnlyList<GamePlay> PowerCuts { get; init; } = [];
    /// <summary>When each of those happened, oldest first (a play's end for one that ended it, else the crash's own time).</summary>
    public IReadOnlyList<DateTime> CrashTimes { get; init; } = [];
    public IReadOnlyList<DateTime> HangTimes { get; init; } = [];
    public IReadOnlyList<DateTime> DriverResetTimes { get; init; } = [];
    public IReadOnlyList<DateTime> ShutOffTimes { get; init; } = [];
    /// <summary>The PC's installed RAM (GB), for "up to 21.7 of 32 GB"; null when the inventory hasn't read it.</summary>
    public double? RamTotalGb { get; init; }
    /// <summary>"No change","12% lower"…: the frame rate since the game's last update against before, or null.</summary>
    public string? SinceUpdate { get; init; }
    public DateTime? LastUpdate { get; init; }

    public double? GpuFullShare => All.Minutes > 0 ? 100.0 * All.GpuFullMinutes / All.Minutes : null;
    public GamePlay? Longest => Plays.MaxBy(p => p.ActiveSec);
}

/// <summary>The Games library and each game's story, built from the history already recorded (see the Games page).</summary>
public static class GameHistory
{
    /// <summary>Sessions of one game closer than this are one play (a restart, a menu, a match loading).</summary>
    public const int JoinGapSec = 15 * 60;

    /// <summary>A play counted towards a game's usual: long enough to be steady.</summary>
    public const double UsualPlaySec = 15 * 60;

    /// <summary>Every game: those RigSight saw played (any launcher, or none) and those the launchers list as installed.</summary>
    /// <summary>The game's program still at the path it was played from (a drive unplugged or a game deleted: not).</summary>
    private static bool ProgramThere(string? path)
    {
        // Only on a local drive that's there: a network path or an unplugged drive could hold the page up for seconds.
        try { return Apps.ReadyDisk.Holds(path) && File.Exists(path); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { return false; }
    }

    public static List<GameEntry> Library(RigsightDb db, IReadOnlyList<InstalledGame> installed, RigsightSettings s)
    {
        var apps = db.LoadApps();
        var totals = db.GetSessionTotals().ToDictionary(t => t.AppId);
        var loads = db.GetAppGpuLoads();
        var byKey = new Dictionary<string, List<(AppRow App, AppTotal Total)>>();
        // The person's choice first, both ways (1.23.0): a launcher's game they marked not a game (see NotGames) leaves with
        // its programs, unless they said a program of it is a game; and its listing doesn't come back as installed.
        var notGames = NotGames.MarkedInstalled(installed, s);
        foreach (var app in apps)
        {
            bool chosen = s.AppCategories.TryGetValue(app.Exe, out var c);
            var category = chosen ? c : app.Category;
            if (category != AppCategory.Game || !totals.TryGetValue(app.Id, out var total) || total.ActiveSec < 60) continue;
            var game = GameLibrary.Find(installed, app.Path);
            if (!chosen && game is not null && notGames.Contains(game.Key)) continue;
            var key = game?.Key ?? "app:" + app.Exe;
            (byKey.TryGetValue(key, out var list) ? list : byKey[key] = []).Add((app, total));
        }

        var entries = new List<GameEntry>();
        foreach (var (key, list) in byKey)
        {
            var ordered = list.OrderByDescending(x => x.Total.ActiveSec).ToList();
            var main = ordered[0].App;
            var game = installed.FirstOrDefault(g => g.Key == key);
            double active = ordered.Sum(x => x.Total.ActiveSec);
            entries.Add(new GameEntry
            {
                Name = NameOf(main, game, s),
                AppIds = ordered.Select(x => x.App.Id).ToList(),
                Exes = ordered.Select(x => x.App.Exe).ToList(),
                ExePath = main.Path,
                Installed = game,
                OnDisk = game is null && ProgramThere(main.Path),
                Launcher = game?.Launcher ?? LauncherOfPath(main.Path),
                ActiveSec = active,
                Sessions = ordered.Sum(x => x.Total.Sessions),
                FirstPlayed = TimeUtil.FromUnix(ordered.Min(x => x.Total.First)),
                LastPlayed = TimeUtil.FromUnix(ordered.Max(x => x.Total.Last)),
                GpuLoad = loads.TryGetValue(main.Id, out var load) ? load : null,
            });
        }
        // An installed game whose played program the person said isn't a game (on Apps, before 1.23.0 wrote the game's own
        // key too) doesn't come back as installed and never played.
        notGames.UnionWith(NotGames.LeftByPrograms(apps, installed, s, id => totals.TryGetValue(id, out var t) ? t.ActiveSec : 0));
        foreach (var game in installed.Where(g => !byKey.ContainsKey(g.Key) && !notGames.Contains(g.Key)))
            entries.Add(new GameEntry { Name = game.Name, Installed = game, Launcher = game.Launcher, LastPlayed = null });
        return entries;
    }

    /// <summary>The user's name for it, else the launcher's, else what RigSight read from the exe.</summary>
    private static string NameOf(AppRow app, InstalledGame? game, RigsightSettings s) =>
        s.AppNames.TryGetValue(app.Exe, out var alias) ? alias : app.Name is { Length: > 0 } n ? n : game?.Name ?? app.Exe;

    /// <summary>
    /// The game played last that has a frame rate for its last play, and that play's figures; null when none of the five
    /// played last has one.
    /// </summary>
    public static (string Name, PlayStats Stats)? LastWithFps(RigsightDb db, RigsightSettings s, DateTime now)
    {
        foreach (var game in Library(db, [], s).Where(g => g.HasHistory).OrderByDescending(g => g.LastPlayed).Take(5))
            if (LastPlay(db, game, s, now)?.Stats is { Fps: > 0 } stats) return (game.Name, stats);
        return null;
    }

    /// <summary>The launcher a game came from, by where it was installed (for a game that's since been removed).</summary>
    public static Launcher? LauncherOfPath(string? path)
    {
        if (path is null) return null;
        var p = path.ToLowerInvariant();
        return p.Contains(@"\steamapps\") ? Games.Launcher.Steam
            : p.Contains(@"\epic games\") ? Games.Launcher.Epic
            : p.Contains(@"\riot games\") ? Games.Launcher.Riot
            : p.Contains(@"\gog galaxy\") ? Games.Launcher.Gog
            : p.Contains(@"\ubisoft game launcher\") ? Games.Launcher.Ubisoft
            : p.Contains(@"\ea games\") ? Games.Launcher.Ea
            : null;
    }

    /// <summary>One game's plays, usual, problems and the changes between its plays.</summary>
    public static GameStory Story(RigsightDb db, GameEntry entry, RigsightSettings s, DateTime now)
    {
        if (!entry.HasHistory) return new GameStory { Entry = entry };
        var sessions = entry.AppIds.SelectMany(db.GetAppSessions).OrderBy(x => x.Start).ToList();
        long first = sessions[0].Start, last = sessions.Max(x => x.End);
        var crashes = db.GetCrashes(first - 60, Math.Max(last, TimeUtil.ToUnix(now)) + 3600).Where(c => !s.IsCrashMuted(c.AppExe)).ToList();
        var spans = Join(sessions, Stops(crashes, s));

        var mainApp = entry.AppIds[0];
        var exes = new HashSet<string>(entry.Exes, StringComparer.OrdinalIgnoreCase);
        var shutOffs = crashes.Where(c => c.Kind == CrashKind.UnexpectedShutdown).ToList();
        var verdicts = shutOffs.Count > 0 ? CrashCases.Of(db, shutOffs, s) : [];

        var plays = new List<GamePlay>();
        int gameCrashes = 0, hangs = 0, resets = 0, offs = 0;
        List<DateTime> crashTimes = [], hangTimes = [], resetTimes = [], offTimes = [];
        var inPlay = new HashSet<long>();
        foreach (var (start, end, active, parts) in spans)
        {
            var ending = PlayEnd.Closed;
            long endedAt = end;
            // Oldest first (they're read newest first), so what came last says how the play ended: a reset at 20:30, then
            // the PC off at 21:01, ended in the shut-off.
            foreach (var c in Enumerable.Reverse(crashes))
            {
                // The game's own crash or hang as it ended; the PC's problems while it ran or just after.
                if (c.Kind is CrashKind.AppCrash or CrashKind.AppHang && exes.Contains(c.AppExe) && c.Ts >= start && c.Ts <= end + 120)
                {
                    ending = c.Kind == CrashKind.AppCrash ? PlayEnd.Crashed : PlayEnd.Hung;
                    endedAt = c.Ts;
                    inPlay.Add(c.Id);
                }
                else if (c.Kind == CrashKind.GpuDriverReset && c.Ts >= start && c.Ts <= end + 120) (ending, endedAt) = (PlayEnd.DriverReset, c.Ts);
                else if (c.Kind == CrashKind.SystemCrash && c.Ts >= start && c.Ts <= end + 600) (ending, endedAt) = (PlayEnd.BlueScreen, c.Ts);
                // At the play's end, not an earlier problem's time in the same play (a reset at 20:30, then off at 21:01).
                else if (c.Kind == CrashKind.UnexpectedShutdown && c.Ts >= end - 120 && c.Ts <= end + 600)
                    (ending, endedAt) = (PcUsual.LooksLikePower(c, verdicts.GetValueOrDefault(c.Id)) ? PlayEnd.PowerCut : PlayEnd.ShutOff, end);
            }
            var at = TimeUtil.FromUnix(endedAt);
            switch (ending)
            {
                case PlayEnd.Crashed: gameCrashes++; crashTimes.Add(at); break;
                case PlayEnd.Hung: hangs++; hangTimes.Add(at); break;
                case PlayEnd.DriverReset: resets++; resetTimes.Add(at); break;
                case PlayEnd.ShutOff or PlayEnd.BlueScreen: offs++; offTimes.Add(at); break;
            }
            plays.Add(new GamePlay(start, end, active, parts, db.GetPlayStats(mainApp, start, end + 60), ending));
        }
        // The game's own crashes and freezes before it was ever in front long enough to be a play: REMATCH froze 19
        // seconds after it started and the game said "hangs 0" while Crashes listed it (real PC, 19 Oct 2026).
        foreach (var c in crashes.Where(c => c.Kind is CrashKind.AppCrash or CrashKind.AppHang && exes.Contains(c.AppExe) && !inPlay.Contains(c.Id)))
            if (c.Kind == CrashKind.AppCrash) { gameCrashes++; crashTimes.Add(c.Time); } else { hangs++; hangTimes.Add(c.Time); }

        // Changes between plays: graphics drivers, Windows and BIOS updates, hardware and fan settings, and this game's own updates.
        var gameKey = entry.Installed is { } inst ? Inventory.Game + ":" + inst.Key : null;
        var changes = new List<ChangeBetween>();
        foreach (var c in db.GetChanges(first, TimeUtil.ToUnix(now) + 60))
        {
            bool relevant = c.IsGraphicsDriver || c.Kind is ChangeKind.WindowsUpdate or ChangeKind.Windows or ChangeKind.Firmware or ChangeKind.Hardware or ChangeKind.Fans
                || c.Kind == ChangeKind.GameUpdated && gameKey is not null && string.Equals(c.Subject, gameKey, StringComparison.OrdinalIgnoreCase);
            if (!relevant) continue;
            long ts = TimeUtil.ToUnix(c.Time);
            int before = plays.FindLastIndex(p => p.Start <= ts);
            if (before >= 0 && before < plays.Count - 1 || before == plays.Count - 1 && c.Kind == ChangeKind.GameUpdated) changes.Add(new ChangeBetween(before, c));
        }

        var weeks = new double[4];
        var today = now.Date.AddDays(1);
        for (int w = 0; w < 4; w++)
        {
            long from = TimeUtil.ToUnix(today.AddDays(-7 * (4 - w))), to = TimeUtil.ToUnix(today.AddDays(-7 * (3 - w)));
            weeks[w] = entry.AppIds.Sum(id => db.GetAppFrontSec(id, from, to));
        }
        var lastUpdate = changes.Where(c => c.Change.Kind == ChangeKind.GameUpdated).Select(c => (DateTime?)c.Change.Time).LastOrDefault();

        // While one play alone has frames, its minutes stand in for the play-by-play chart (one dot draws nothing).
        var framed = plays.Where(p => p.Stats.Fps is not null).ToList();
        var onlyPlayMinutes = framed.Count == 1 ? db.GetMinutes(framed[0].Start, framed[0].End + 60).Where(m => m.Fps is not null).ToList() : [];
        return new GameStory
        {
            Entry = entry,
            Plays = plays,
            OnlyPlayMinutes = onlyPlayMinutes,
            Usual = UsualOf(plays),
            Changes = changes,
            WeekSec = weeks,
            PlayedMostOn = plays.Count == 0 ? null : plays.GroupBy(p => p.StartTime.DayOfWeek).MaxBy(g => g.Sum(p => p.ActiveSec))!.Key,
            All = WithFrames(db, mainApp, Sum(plays.Select(p => p.Stats)), first - 60, last + 120),
            Crashes = gameCrashes, Hangs = hangs, DriverResets = resets, ShutOffs = offs,
            PowerCuts = plays.Where(p => p.Ending == PlayEnd.PowerCut).ToList(),
            CrashTimes = [.. crashTimes.Order()], HangTimes = [.. hangTimes.Order()], DriverResetTimes = [.. resetTimes.Order()], ShutOffTimes = [.. offTimes.Order()],
            RamTotalGb = db.GetRamTotalGb(),
            LastUpdate = lastUpdate ?? entry.Installed?.Updated,
            SinceUpdate = SinceUpdate(plays, lastUpdate ?? entry.Installed?.Updated),
        };
    }

    /// <summary>Anything that stops the PC (a sudden shut-off, a blue screen) ends a play: two sessions either side of it are two plays.</summary>
    public static List<long> Stops(IEnumerable<CrashEvent> crashes, RigsightSettings s) =>
        [.. crashes.Where(c => !s.IsCrashMuted(c.AppExe) && c.Kind is CrashKind.UnexpectedShutdown or CrashKind.SystemCrash).Select(c => c.Ts)];

    /// <summary>Every stop of the PC on record (see <see cref="Stops(IEnumerable{CrashEvent}, RigsightSettings)"/>), read once for many games.</summary>
    public static List<long> Stops(RigsightDb db, RigsightSettings s) => Stops(db.GetCrashes(0, long.MaxValue), s);

    /// <summary>
    /// A game's plays without each one's readings: its programs' sessions joined as <see cref="Story"/> joins them, the one
    /// count of plays for the Games page, Rewind and the AI's look-ups. Sessions were counted two other ways before: the
    /// AI's list of games said Dota 2 had 48 "sessions" (every stretch in front, even 20 seconds) where its own look-up
    /// said 32 plays, and Rewind counted each session of a minute or more, 27 Dota 2 plays in October against the Games
    /// page's 22 (real PC, 26 Oct and 11 Nov 2026).
    /// </summary>
    public static List<(long Start, long End, double Active, int Parts)> Spans(RigsightDb db, IEnumerable<long> appIds, IReadOnlyList<long> stops) =>
        Join([.. appIds.SelectMany(db.GetAppSessions)], stops);

    /// <summary>
    /// A game's last play, joined from its sessions as <see cref="Story"/> joins them (a stop of the PC between two keeps
    /// them apart), with its figures (its average frame rate among them); null when it has none. Only what the last play
    /// needs is read: the widgets' Last game tile asks for it once a minute.
    /// </summary>
    public static GamePlay? LastPlay(RigsightDb db, GameEntry entry, RigsightSettings s, DateTime now)
    {
        if (!entry.HasHistory) return null;
        var sessions = entry.AppIds.SelectMany(db.GetAppSessions).OrderBy(x => x.Start).ToList();
        if (sessions.Count == 0) return null;
        long first = sessions[0].Start, last = sessions.Max(x => x.End);
        var stops = db.GetCrashes(first - 60, Math.Max(last, TimeUtil.ToUnix(now)) + 3600)
            .Where(c => !s.IsCrashMuted(c.AppExe) && c.Kind is CrashKind.UnexpectedShutdown or CrashKind.SystemCrash).Select(c => c.Ts).ToList();
        var (start, end, active, parts) = Join(sessions, stops)[^1];
        return new GamePlay(start, end, active, parts, db.GetPlayStats(entry.AppIds[0], start, end + 60), PlayEnd.Closed);
    }

    /// <summary>
    /// Sessions joined into plays: a break under <see cref="JoinGapSec"/> joins two, a stop of the PC between them
    /// (<paramref name="stops"/>) never does.
    /// </summary>
    internal static List<(long Start, long End, double Active, int Parts)> Join(IReadOnlyList<SessionRow> sessions, IReadOnlyList<long> stops)
    {
        var plays = new List<(long Start, long End, double Active, int Parts)>();
        foreach (var x in sessions.OrderBy(x => x.Start))
        {
            if (plays.Count > 0)
            {
                var p = plays[^1];
                bool stopBetween = stops.Any(t => t >= p.End - 120 && t <= x.Start);
                if (x.Start - p.End < JoinGapSec && !stopBetween)
                {
                    plays[^1] = (p.Start, Math.Max(p.End, x.End), p.Active + x.ActiveSec, p.Parts + 1);
                    continue;
                }
            }
            plays.Add((x.Start, x.End, x.ActiveSec, 1));
        }
        return plays;
    }

    /// <summary>
    /// The game's usual: its plays of a quarter of an hour or more, at its usual graphics card power give or take 15%
    /// (a lighter scene or a frame cap isn't compared with full load). Three such plays at least, or none.
    /// </summary>
    internal static GameUsual? UsualOf(IReadOnlyList<GamePlay> plays)
    {
        var full = plays.Where(p => p.ActiveSec >= UsualPlaySec && p.Stats.Gpu is not null && p.Stats.GpuPower is > 0).ToList();
        if (full.Count < 3) return null;
        double power = Median(full.Select(p => p.Stats.GpuPower!.Value));
        var band = full.Where(p => Math.Abs(p.Stats.GpuPower!.Value - power) / power <= 0.15).ToList();
        if (band.Count < 3) return null;
        return new GameUsual(Median(band.Select(p => p.Stats.Gpu!.Value)), Median(band.Where(p => p.Stats.Cpu is not null).Select(p => p.Stats.Cpu!.Value).DefaultIfEmpty()),
            power, band.Count);
    }

    /// <summary>Whether a play counts towards and can be set against the usual (long enough, at the usual power).</summary>
    public static bool LikeUsual(GamePlay p, GameUsual? u) =>
        u is not null && p.ActiveSec >= UsualPlaySec && p.Stats.GpuPower is double w && Math.Abs(w - u.Power) / u.Power <= 0.15 && p.Stats.Gpu is not null;

    /// <summary>
    /// The frame rate since the last update against before it: up to five plays with frames each side, two at least.
    /// Within 5% is no change.
    /// </summary>
    internal static string? SinceUpdate(IReadOnlyList<GamePlay> plays, DateTime? update)
    {
        if (update is not { } u) return null;
        long t = TimeUtil.ToUnix(u);
        var before = plays.Where(p => p.End <= t && p.Stats.Fps is not null).TakeLast(5).Select(p => p.Stats.Fps!.Value).ToList();
        var after = plays.Where(p => p.Start >= t && p.Stats.Fps is not null).Take(5).Select(p => p.Stats.Fps!.Value).ToList();
        if (before.Count < 2 || after.Count < 2) return null;
        double change = (Median(after) - Median(before)) / Median(before) * 100;
        double by = Math.Abs(change);
        return by < 5 ? Lang.T("No change") : change < 0 ? Lang.T($"{by:0}% lower") : Lang.T($"{by:0}% higher");
    }

    /// <summary>
    /// All plays together with what every frame says (where frames were recorded): the true lows of all those frames,
    /// not an average of each play's, and every stutter.
    /// </summary>
    /// <summary>
    /// Some of a game's plays together, the way <see cref="GameStory.All"/> is for all of them: "How it runs" over the
    /// range picked (2026-10-27). Empty for no plays.
    /// </summary>
    public static PlayStats StatsOf(RigsightDb db, long app, IReadOnlyList<GamePlay> plays) =>
        plays.Count == 0 ? new PlayStats() : WithFrames(db, app, Sum(plays.Select(p => p.Stats)), plays.Min(p => p.Start) - 60, plays.Max(p => p.End) + 120);

    private static PlayStats WithFrames(RigsightDb db, long app, PlayStats all, long from, long to)
    {
        var (spread, minutes, stutters) = db.GetFrameSpread(app, from, to);
        if (minutes == 0 || spread.IsEmpty) return all;
        return all with
        {
            Fps = all.Fps ?? spread.Fps, FpsLow = spread.Low1 ?? all.FpsLow, FpsLow01 = spread.Low01, Stutters = stutters, FrameMinutes = minutes,
            Worst = db.GetStutters(app, from * 1000, to * 1000).MaxBy(x => x.Ms), LongStutters = db.CountStutters(app, from * 1000, to * 1000, StutterFinder.LongMs),
        };
    }

    private static PlayStats Sum(IEnumerable<PlayStats> all)
    {
        var list = all.Where(p => p.Minutes > 0).ToList();
        if (list.Count == 0) return new PlayStats();
        double? W(Func<PlayStats, double?> f, Func<PlayStats, int>? weight = null)
        {
            weight ??= p => p.Minutes;
            double sum = 0, n = 0;
            foreach (var p in list) if (f(p) is double v) { sum += v * weight(p); n += weight(p); }
            return n > 0 ? sum / n : null;
        }
        return new PlayStats
        {
            Minutes = list.Sum(p => p.Minutes),
            Gpu = W(p => p.Gpu), Cpu = W(p => p.Cpu), GpuLoad = W(p => p.GpuLoad), CpuLoad = W(p => p.CpuLoad), GpuPower = W(p => p.GpuPower), Power = W(p => p.Power),
            GpuMax = list.Max(p => p.GpuMax), CpuMax = list.Max(p => p.CpuMax), HotMax = list.Max(p => p.HotMax),
            GpuFullMinutes = list.Sum(p => p.GpuFullMinutes),
            VramMax = list.Max(p => p.VramMax), VramTotal = list.Max(p => p.VramTotal), VramOwnMax = list.Max(p => p.VramOwnMax),
            Fps = W(p => p.Fps, p => p.FpsMinutes), FpsLow = W(p => p.FpsLow, p => p.FpsMinutes), FpsMinutes = list.Sum(p => p.FpsMinutes),
            MemAvg = W(p => p.MemAvg), MemMax = list.Max(p => p.MemMax), RamUsedMax = list.Max(p => p.RamUsedMax),
        };
    }

    private static double Median(IEnumerable<double> values)
    {
        var v = values.OrderBy(x => x).ToList();
        if (v.Count == 0) return 0;
        return v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
    }
}
