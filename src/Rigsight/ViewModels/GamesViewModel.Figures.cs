using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Games;
using Rigsight.Core.Stability;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>
/// A figure of "How it runs"' strip, or of the banner (approved mock-up "A game's page, for 1.24"): a small caption, what the
/// caption means on its icon's hover, the figure with its unit, and the line under it, its last words coloured when something
/// moved ("3% lower").
/// </summary>
public sealed record FigCell(string Caption, string Value, string Unit = "", string Sub = "", string? Info = null, string Tag = "", string TagBrush = "MutedBrush", bool TagBelow = false)
{
    public bool HasInfo => Info is { Length: > 0 };
    public bool HasSub => Sub.Length > 0 || Tag.Length > 0;
    /// <summary>The space before the coloured words.</summary>
    public string TagJoin => Tag.Length > 0 && Sub.Length > 0 ? TagBelow ? Environment.NewLine : " " : "";
}

public sealed partial class GamesViewModel
{
    // ── One strip of figures over the chart (1.24.0, issue #18) ─────────

    /// <summary>What the chart shows in figures: the range's average, 1% low, smoothness, its last update and its last plays, or the opened play's.</summary>
    [ObservableProperty] private IReadOnlyList<FigCell> _figures = [];

    /// <summary>The banner's two figures: the last time played, and all of it. Empty for a game not played yet (<see cref="BannerNote"/> says so).</summary>
    [ObservableProperty] private IReadOnlyList<FigCell> _bannerFigures = [];
    [ObservableProperty] private string _bannerNote = "";

    internal static string LowInfo => Lang.T("1 frame in 100 was slower than this (the 99th percentile of the frame times). Some tools average those slowest frames instead, which gives a lower figure. Close to the average means smooth; far below it, you feel it.");
    internal static string SmoothInfo => Lang.T("Counted from every frame. A stutter is one frame at least 2.5 times as long as the ones before it, a hitch you feel.");

    /// <summary>How many plays each side of an update, and in "Last 5 plays", are set against each other.</summary>
    internal const int Against = 5;

    /// <summary>Plays' average frame rate, each by how long its frame rate was read; null for none.</summary>
    internal static double? FpsOf(IReadOnlyList<GamePlay> plays)
    {
        double sum = 0, n = 0;
        foreach (var p in plays)
            if (p.Stats.Fps is double fps)
            {
                double w = Math.Max(1, p.Stats.FpsMinutes);
                sum += fps * w;
                n += w;
            }
        return n > 0 ? sum / n : null;
    }

    /// <summary>What moved from <paramref name="was"/> to <paramref name="now"/>: nothing within 5%, else "3% lower" in amber or "8% higher" in green.</summary>
    internal static (string Tag, string Brush) Moved(double now, double was)
    {
        double by = was > 0 ? (now - was) / was * 100 : 0;
        return Math.Abs(by) < 5 ? ("", "MutedBrush") : by < 0 ? (Lang.T($"{-by:0}% lower"), "WarmBrush") : (Lang.T($"{by:0}% higher"), "GoodBrush");
    }

    /// <summary>
    /// The plays after the game's last update against the ones before it, up to <see cref="Against"/> each side, whatever range
    /// is shown as long as the update isn't after it: "71 fps average, in the 5 plays after it, against 70 fps in the 5 before".
    /// Whether it moved is said from two plays each side on.
    /// </summary>
    internal static FigCell UpdateCell(IReadOnlyList<GamePlay> withFps, DateTime? update)
    {
        if (update is not { } at) return new(Lang.T("THE LAST UPDATE"), Lang.T("No update seen"));
        string day = Day(at).ToUpper(System.Globalization.CultureInfo.CurrentCulture);
        string caption = Lang.T($"SINCE THE UPDATE ON {day}");
        var before = withFps.Where(p => p.EndTime <= at).TakeLast(Against).ToList();
        var after = withFps.Where(p => p.StartTime >= at).Take(Against).ToList();
        if (FpsOf(after) is not double now) return new(caption, Lang.T("Too soon to say"), Sub: Lang.T("No play with FPS since it."));
        if (FpsOf(before) is not double was) return new(caption, Lang.T("Too soon to say"), Sub: Lang.T("No play with FPS before it."));
        string sub = after.Count == 1 ? Lang.T($"in the 1 play after it, against {was:0} fps in the {before.Count} before") : Lang.T($"in the {after.Count} plays after it, against {was:0} fps in the {before.Count} before");
        var (tag, brush) = before.Count >= 2 && after.Count >= 2 ? Moved(now, was) : ("", "MutedBrush");
        return new(caption, $"{now:0}", Lang.T("fps average"), sub, Tag: tag, TagBrush: brush);
    }

    /// <summary>The last 5 plays with a frame rate up to the range's end against the 5 before them, like for like.</summary>
    internal static FigCell LastPlaysCell(IReadOnlyList<GamePlay> withFps, DateTime to)
    {
        string caption = Lang.T("LAST 5 PLAYS");
        var plays = withFps.Where(p => p.StartTime <= to).ToList();
        if (plays.Count < 2 * Against)
            return new(caption, Lang.T("Too soon to say"), Sub: Lang.T($"It needs {2 * Against} plays with FPS, and has {plays.Count} so far."));
        double now = FpsOf([.. plays.TakeLast(Against)])!.Value, was = FpsOf([.. plays.TakeLast(2 * Against).Take(Against)])!.Value;
        var (tag, brush) = Moved(now, was);
        return new(caption, $"{now:0}", "fps", Lang.T($"over the last 5 plays, {was:0} the 5 before"), Tag: tag, TagBrush: brush);
    }

    private static FigCell LowCell(double? low, double? low01, bool framed) => new(Lang.T("1% LOW"), low is double l ? $"{l:0}" : "—", low is null ? "" : "fps",
        framed && low01 is double worst ? Lang.T($"0.1% low {worst:0} fps") : "", LowInfo);

    /// <summary>
    /// A range's figures (2026-12-17, approved canvas): the average with how many plays it's from, the 1% low, the stutters
    /// an hour with how many of them were long, and the newest comparison there is. No verdict: "It stutters" stood over
    /// nearly every play of a game at 200 fps, where most stutters are hitches of 10 to 40 ms.
    /// </summary>
    private List<FigCell> RangeFigures(Core.Data.PlayStats stats, int withFps, int played, DateTime to)
    {
        bool framed = stats.StuttersAnHour is not null;
        string plays = withFps == played ? withFps == 1 ? Lang.T("1 play") : Lang.T($"{withFps} plays")
            : Lang.T($"{withFps} of {played} plays had FPS");
        DateTime? update = _updates.Where(u => u <= to).Select(u => (DateTime?)u).Max();
        return
        [
            new(Lang.T("AVERAGE"), stats.Fps is double fps ? $"{fps:0}" : "—", stats.Fps is null ? "" : "fps", plays),
            LowCell(stats.FpsLow, stats.FpsLow01, framed),
            framed ? new(Lang.T("STUTTERS"), $"{stats.StuttersAnHour!.Value:N0}", Lang.T("an hour"), LongAnHour(stats.LongStuttersAnHour), SmoothInfo)
                : new(Lang.T("STUTTERS"), Lang.T("Not recorded"), Sub: Lang.T("Frame times weren't kept for these plays."), Info: SmoothInfo),
            RecentCell(_withFps, update, to),
        ];
    }

    /// <summary>"43 an hour at 50 ms or more", "None at 50 ms or more".</summary>
    internal static string LongAnHour(double? rate) => rate is not double r ? "" : r < 0.5 ? Lang.T("None at 50 ms or more")
        : Lang.T($"{r:N0} an hour at 50 ms or more");

    /// <summary>
    /// The newest comparison there is: since the last update once <see cref="Against"/> plays with FPS follow it, else the
    /// last 5 plays against the 5 before, else "Too soon to say".
    /// </summary>
    internal static FigCell RecentCell(IReadOnlyList<GamePlay> withFps, DateTime? update, DateTime to)
    {
        if (update is { } at && withFps.Count(p => p.StartTime >= at && p.StartTime <= to) >= Against && withFps.Count(p => p.EndTime <= at) >= 2)
            return UpdateCell(withFps, at);
        var cell = LastPlaysCell(withFps, to);
        return cell with { Caption = Lang.T("RECENTLY") };
    }

    /// <summary>"10 stutters per hour of play", "No stutters".</summary>
    internal static string PerHour(double rate) => rate < 0.5 ? Lang.T("No stutters")
        : Math.Round(rate) == 1 ? Lang.T("1 stutter per hour of play") : Lang.T($"{rate:N0} stutters per hour of play");

    internal static string StuttersIn(int n) => n switch { 0 => Lang.T("No stutters in this play"), 1 => Lang.T("1 stutter in this play"), _ => Lang.T($"{n:N0} stutters in this play") };

    /// <summary>How a play ended, when it ended badly: "Game crashed 3h 20m in" (amber; a power cut grey), else null.</summary>
    internal static (string? Text, bool Warm) EndedOf(GamePlay p)
    {
        var (ended, warm) = p.Ending switch
        {
            PlayEnd.PowerCut => (Lang.T("Power cut"), false),
            PlayEnd.ShutOff => (Lang.T("Sudden shut-off"), true),
            PlayEnd.BlueScreen => (Lang.T("Blue screen"), true),
            PlayEnd.DriverReset => (Lang.T("Graphics driver reset"), true),
            PlayEnd.Crashed => (Lang.T("Game crashed"), true),
            PlayEnd.Hung => (Lang.T("Froze"), true),
            _ => ((string?)null, false),
        };
        if (ended is null) return (null, false);
        string at = p.ActiveSec < 90 ? Lang.T("about a minute in") : Lang.T($"{Units.Duration(p.ActiveSec)} in");
        return ($"{ended} {at}", warm);
    }

    /// <summary>The banner's figures: "LAST TIME 3h 20m" over its day, "IN ALL 576h 07m" over "213 plays since 2 Nov 2024".</summary>
    private static List<FigCell> BannerCells(GameEntry e, GameStory st)
    {
        if (st.Plays.Count == 0) return [];
        var last = st.Plays[^1];
        string since = Day(st.Plays[0].StartTime);
        return
        [
            new(Lang.T("LAST TIME"), Units.Duration(last.ActiveSec), Sub: last.Ending switch
            {
                PlayEnd.Crashed => Lang.T($"{Day(last.StartTime)}, it crashed"),
                PlayEnd.Hung => Lang.T($"{Day(last.StartTime)}, it froze"),
                _ => Day(last.StartTime),
            }),
            new(Lang.T("IN ALL"), Units.Duration(e.ActiveSec), Sub: st.Plays.Count == 1 ? Lang.T($"1 play since {since}") : Lang.T($"{st.Plays.Count} plays since {since}")),
        ];
    }

    // ── An opened play ──────────────────────────────────────────────────

    /// <summary>Instead of the chart, for a play whose frames weren't kept (or with no frame rate at all): why. Empty with frames.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasPlayNote), nameof(ShowPlayNote), nameof(ShowRunsChart))] private string _playNote = "";
    public bool HasPlayNote => FramesView && PlayNote.Length > 0;
    /// <summary>The note itself, unless the game has no frame rate at all (the words under it say that).</summary>
    public bool ShowPlayNote => HasPlayNote && HasFps;
    /// <summary>An opened play's minutes: its frames were kept.</summary>
    public bool ShowPlayChart => FramesView && PlayNote.Length == 0;

    /// <summary>
    /// The plays over the range: drawn once there are <see cref="ChartFrom"/> plays with FPS; before that a line says so
    /// (2026-12-17, approved canvas: two dots on an empty month read as broken).
    /// </summary>
    public bool ShowRunsChart => _withFps.Count >= ChartFrom;
    internal const int ChartFrom = 3;
    /// <summary>"The chart starts once 3 plays have FPS, and 2 have so far."</summary>
    public string ChartWait => !HasFps || _withFps.Count >= ChartFrom ? ""
        : _withFps.Count == 1 ? Lang.T($"The chart starts once {ChartFrom} plays have FPS, and 1 has so far.")
        : Lang.T($"The chart starts once {ChartFrom} plays have FPS, and {_withFps.Count} have so far.");
    /// <summary>The figures over it: whenever there's a frame rate.</summary>
    public bool ShowRunsFigures => HasFps;
    /// <summary>The "No FPS" words: none recorded for the game at all.</summary>
    public bool ShowNoFps => !HasFps;
    /// <summary>Gone with plays opening in their rows (2026-12-17); kept false for the layout's old bindings.</summary>
    public bool ShowRunsSwitch => false;

    /// <summary>
    /// The opened play's line over its chart: what its columns don't say. Its GPU's power (or on battery how far it went
    /// down), and the graphics driver and the game's build it was played on, where those are known.
    /// </summary>
    [ObservableProperty] private string _playSummary = "";
    /// <summary>Its stutters by how long their frame took (2026-12-17, approved canvas), and the frame it usually took.</summary>
    [ObservableProperty] private IReadOnlyList<SizeBand> _stutterSizes = [];
    [ObservableProperty] private string _usualFrame = "";
    /// <summary>The other apps open during it, with how long and how much memory (2026-12-17): said as open, never as why.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasOtherApps))] private IReadOnlyList<HeatRow> _otherApps = [];
    public bool HasOtherApps => OtherApps.Count > 0;
    public bool HasStutterSizes => StutterSizes.Count > 0;
    partial void OnStutterSizesChanged(IReadOnlyList<SizeBand> value) => OnPropertyChanged(nameof(HasStutterSizes), nameof(SizeBar));
    /// <summary>The size bar's four widths, always four (a play without stutters has none to look up, a binding error each).</summary>
    public IReadOnlyList<System.Windows.GridLength> SizeBar => StutterSizes.Count == 4 ? [.. StutterSizes.Select(b => b.Width)]
        : [.. Enumerable.Repeat(new System.Windows.GridLength(1, System.Windows.GridUnitType.Star), 4)];

    private string SummaryOf(GamePlay p)
    {
        var parts = new List<string>();
        if (p.Stats is { BatteryFrom: int bf, BatteryTo: int bt }) parts.Add(Lang.T($"Battery {bf}% to {bt}%"));
        else if (p.Stats.GpuPower is double w) parts.Add(Lang.T($"{w:0} W on the GPU on average"));
        if (_changes.Where(c => c.IsGraphicsDriver && c.Time <= p.StartTime).MaxBy(c => c.Time) is { Now: { Length: > 0 } driver }) parts.Add(Lang.T($"Graphics driver {driver}"));
        if (_changes.Where(c => c.Kind == ChangeKind.GameUpdated && c.Time <= p.StartTime).MaxBy(c => c.Time) is { Now: { Length: > 0 } build })
        {
            string name = GameName;
            parts.Add(build.StartsWith("build ", StringComparison.OrdinalIgnoreCase) ? Lang.T($"{name} build {build[6..]}") : $"{name} {build}");
        }
        return string.Join(" · ", parts);
    }

    /// <summary>The changes the story knows of, oldest first (for the driver and build a play was played on).</summary>
    private List<SystemChange> _changes = [];

    /// <summary>A play's stutters in four bands by how long their frame took, and the frame it usually took (the middle one).</summary>
    internal static (List<SizeBand> Bands, string Usual) SizesOf(IReadOnlyList<Stutter> stutters)
    {
        if (stutters.Count == 0) return ([], "");
        int a = 0, b = 0, c = 0, d = 0;
        foreach (var s in stutters)
        {
            if (s.Ms < 20) a++;
            else if (s.Ms < 50) b++;
            else if (s.Ms < 100) c++;
            else d++;
        }
        var usual = stutters.Select(s => s.UsualMs).Order().ElementAt(stutters.Count / 2);
        return ([new(Lang.T("Under 20 ms"), a, 0.25), new(Lang.T("20 to 50 ms"), b, 0.5), new(Lang.T("50 to 100 ms"), c, 0.8), new(Lang.T("100 ms or longer"), d, 1)],
            Lang.T($"Its frames usually took {usual:0.0} ms."));
    }

    /// <summary>
    /// The apps open during a play besides the game, the ones holding the most memory first, up to four: how long each was
    /// open in it and how much memory. System parts and RigSight itself aren't listed.
    /// </summary>
    internal static List<HeatRow> OtherAppsOf(Core.Data.RigsightDb db, Core.Settings.RigsightSettings settings, GamePlay play, HashSet<long> game)
    {
        var apps = db.LoadApps().ToDictionary(a => a.Id);
        int span = Math.Max(1, (int)Math.Round((play.End - play.Start) / 60.0));
        return [.. db.GetAppMinutes(play.Start / 60 * 60, play.End + 60)
            .Where(m => !game.Contains(m.App) && Core.Reports.ReportBuilder.CategoryOf(apps, settings, m.App) != Core.Settings.AppCategory.System)
            .GroupBy(m => m.App)
            .Select(g => (App: g.Key, Minutes: g.Count(), Avg: g.Average(m => m.MemMb), Max: g.Max(m => m.MemMb)))
            .Where(x => x.Max >= 300)
            .OrderByDescending(x => x.Max).Take(4)
            .Select(x => new HeatRow(Core.Reports.ReportBuilder.NameOf(apps, settings, x.App),
                x.Minutes >= span - 1 ? Lang.T($"the whole play · {Units.Megabytes(x.Avg)}")
                : x.Minutes == 1 ? Lang.T($"1 minute · {Units.Megabytes(x.Max)}") : Lang.T($"{x.Minutes} minutes · up to {Units.Megabytes(x.Max)}")))];
    }

    /// <summary>Opened from Every play: "Back to Every play" shows, and goes back to the same place in the list.</summary>
    [ObservableProperty] private bool _openedFromList;

    /// <summary>The view takes the reader up to How it runs (a row opened), and back to where the list was.</summary>
    public event Action? PlayOpened;
    public event Action? BackToList;

    /// <summary>A row of Every play: opens its play under it (2026-12-17, approved canvas), or closes it when it's the one open.</summary>
    [RelayCommand]
    private void OpenPlay(PlayRow? row)
    {
        if (row is not { IsPlay: true } || _allPlays.FirstOrDefault(p => p.Start == row.Start) is not { } play) return;
        if (FramesView && _play?.Start == play.Start) { BackToPlays(); return; }
        OpenPlayAt(play);
    }

    /// <summary>Opens a play in its row (from the list, or a click on its mark in the chart) and takes the page to it.</summary>
    private void OpenPlayAt(GamePlay play)
    {
        _play = play;
        // Before the rows are marked open: a play not yet read gets no panel, not one put in and taken out again.
        PlayLoading = _playShown != play.Start;
        OpenedFromList = true;
        FramesView = true;
        OnPropertyChanged(nameof(CanSeeOnLatency));
        MarkOpenRow();
        PlayOpened?.Invoke();
        _ = ShowPlayAsync(play);
    }

    [RelayCommand]
    private void BackToPlays()
    {
        _playShown = null;
        PlayLoading = false;
        OpenedFromList = false;
        FramesView = false;
        MarkOpenRow();
        BackToList?.Invoke();
    }

    /// <summary>The rows of Every play, without the opened play's panel.</summary>
    private List<PlayRow> _plainRows = [];

    /// <summary>
    /// The opened play's row is shaded, its panel right under it once it's read. Only the panel goes in or out: the other
    /// rows stay as they are, so their chevrons turn and nothing else is built again (2026-12-18).
    /// </summary>
    private void MarkOpenRow()
    {
        long? opened = FramesView ? _play?.Start : null;
        long? open = PlayLoading ? null : opened;
        foreach (var row in _plainRows)
        {
            row.IsOpen = row.IsPlay && row.Start == opened;
            row.IsLoading = row.IsOpen && PlayLoading;
        }
        if (!Rows.Where(r => !r.IsPanel).SequenceEqual(_plainRows, ReferenceEqualityComparer.Instance))
        {
            Rows.Clear();
            foreach (var row in _plainRows) Rows.Add(row);
        }
        for (int i = Rows.Count - 1; i >= 0; i--)
            if (Rows[i].IsPanel && Rows[i].Start != open) Rows.RemoveAt(i);
        if (open is long start && !Rows.Any(r => r.IsPanel) && Rows.ToList().FindIndex(r => r.IsOpen) is var at and >= 0)
            Rows.Insert(at + 1, new PlayRow { IsPanel = true, Start = start });
    }

    /// <summary>Why there's no chart of a play's minutes: no frame rate at all, or its frames weren't kept.</summary>
    internal static string NoteFor(GamePlay p, long? firstFrames)
    {
        if (p.Stats.Fps is null && p.Stats.FrameMinutes == 0) return Lang.T("No frame rate was recorded for this play.");
        if (p.Stats.FrameMinutes > 0) return "";
        return firstFrames is long since && p.Start >= since ? Lang.T("Only this play's averages were recorded, not its frames minute by minute.")
            : Lang.T("Only this play's averages were recorded, not its frames minute by minute. It's from before RigSight kept them.");
    }

    // ── The hovers over the plays ───────────────────────────────────────

    /// <summary>A play's hover (approved mock-up's tipPlay): its figures, itself against the range, its stutters' possible cause, an update just before.</summary>
    private static RichTip PlayTip(RunsPoint p, string range, Core.Data.PlayStats all, int plays, IReadOnlyList<RunsMark> marks)
    {
        var facts = new List<RichFact>();
        if (p.Low is double low) facts.Add(new(Lang.T("1% low"), Lang.T($"{low:0} fps")));
        if (p.StuttersAnHour is double rate)
            facts.Add(p.Stutters is 0 or null || rate < 0.5 ? new(Lang.T("Stutters"), p.Stutters is > 0 ? $"{p.Stutters:N0}" : Lang.T("None"))
                : new(Lang.T("Stutters"), Lang.T($"{p.Stutters:N0}, {rate:N0} an hour"), Brush: ChartPaint.Warm));
        if (p.Gpu is double gpu) facts.Add(new(Lang.T("GPU, average"), p.GpuMax is double peak ? Lang.T($"{Units.TempShort(gpu)}, peak {Units.TempShort(peak)}") : Units.TempShort(gpu)));
        if (p.Watts is double watts) facts.Add(new(Lang.T("GPU power, average"), $"{watts:0} W"));
        if (p.MemAvg is double mem) facts.Add(new(Lang.T("RAM, average"), p.MemMax is double most ? Lang.T($"{Units.Megabytes(mem)}, peak {Units.Megabytes(most)}") : Units.Megabytes(mem), Wide: facts.Count % 2 == 0));
        if (p.SoundCuts > 0) facts.Add(new(Lang.T("Sound"), p.SoundCuts == 1 ? Lang.T("Cut out once") : Lang.T($"Cut out {p.SoundCuts} times"), Brush: ChartPaint.Warm));
        if (p.Ended is { } ended) facts.Add(new(Lang.T("Ended"), ended, Wide: true, Brush: p.EndedWarm ? ChartPaint.Warm : null));
        return new RichTip(Day(p.At))
        {
            Sub = Lang.T($"{p.At:h:mm tt} to {p.End:h:mm tt} · {Units.Duration(p.ActiveSec)}"),
            Big = Lang.T($"{p.Fps:0} fps"),
            BigWord = Lang.T("average"),
            Rows = AgainstRange(Lang.T("This play"), p.Fps, p.Low, range, all, plays),
            Facts = facts,
            Notes = p.Cause is { } cause ? [CauseNote(cause)] : [],
            Mark = MarkBefore(marks, p.At.AddDays(-7), p.End),
            Foot = Lang.T("Click to open this play"),
        };
    }

    /// <summary>A week's hover: its plays together, against the range, then the plays themselves.</summary>
    private static RichTip WeekTip(RunsPoint w, IReadOnlyList<GamePlay> plays, string range, Core.Data.PlayStats all, int inRange, IReadOnlyList<RunsMark> marks)
    {
        var facts = new List<RichFact>();
        if (w.Low is double low) facts.Add(new(Lang.T("1% low"), Lang.T($"{low:0} fps")));
        if (w.StuttersAnHour is double rate)
            facts.Add(w.Stutters is 0 or null ? new(Lang.T("Stutters"), Lang.T("None")) : new(Lang.T("Stutters"), Lang.T($"{w.Stutters:N0}, {rate:N0} an hour"), Brush: ChartPaint.Warm));
        if (w.Gpu is double gpu) facts.Add(new(Lang.T("GPU, average"), Units.TempShort(gpu)));
        facts.Add(new(Lang.T("Played"), Units.Duration(w.ActiveSec)));
        if (w.SoundCuts > 0) facts.Add(new(Lang.T("Sound"), w.SoundCuts == 1 ? Lang.T("Cut out once") : Lang.T($"Cut out {w.SoundCuts} times"), Brush: ChartPaint.Warm));
        var items = plays.Take(4).Select(p => new RichItem(null, Lang.T($"{p.StartTime:ddd d MMM}, {p.StartTime:h:mm tt}"), Lang.T($"{p.Stats.Fps:0} fps"))).ToList();
        if (plays.Count > 4) items.Add(new RichItem(null, Lang.T($"and {plays.Count - 4} more")));
        string monday = w.End.AddDays(-7) is var m && m.Year == DateTime.Today.Year ? m.ToString("d MMM") : m.ToString("d MMM yyyy");
        return new RichTip(Lang.T($"Week of {monday}"))
        {
            Sub = w.Plays == 1 ? Lang.T("1 play") : Lang.T($"{w.Plays} plays"),
            Big = Lang.T($"{w.Fps:0} fps"),
            BigWord = Lang.T("average"),
            Rows = AgainstRange(Lang.T("This week"), w.Fps, w.Low, range, all, inRange),
            Facts = facts,
            Notes = [new RichNote(Lang.T("Its plays"), items)],
            Mark = MarkBefore(marks, w.End.AddDays(-7), w.End),
            Foot = Lang.T("Click to see this week"),
        };
    }

    private static List<RichRow> AgainstRange(string name, double fps, double? low, string range, Core.Data.PlayStats all, int plays)
    {
        string? Under(double? l) => l is double v ? Lang.T($"1% low {v:0}") : null;
        var rows = new List<RichRow> { new(ChartPaint.Fps, name, Lang.T($"{fps:0} fps"), Under(low)) };
        if (all.Fps is double avg && plays > 1) rows.Add(new(ChartPaint.Faint, range, Lang.T($"{avg:0} fps"), Under(all.FpsLow)));
        return rows;
    }

    /// <summary>An update shortly before: what may explain a change.</summary>
    private static string? MarkBefore(IReadOnlyList<RunsMark> marks, DateTime from, DateTime to) =>
        marks.Where(m => m.Time <= to && m.Time > from).MaxBy(m => m.Time) is { } m ? Lang.T($"{m.Time:d MMM}: {m.Title}") : null;

    private static RichNote CauseNote(HoverNote cause) => new(cause.Label ?? Lang.T("Possible cause"),
        cause.Quiet || cause.Value is null ? [new RichItem(null, cause.Sentence, Wrap: true)]
            : cause.Detail is { Length: > 0 } detail ? [new RichItem(null, cause.Value), new RichItem(null, detail, Wrap: true)] : [new RichItem(null, cause.Value)]);
}
