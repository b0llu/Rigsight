using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Ai;
using Rigsight.Core.Data;
using Rigsight.Core.Games;
using Rigsight.Core.Settings;
using Rigsight.Core.Stability;
using Rigsight.Models;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>A cover in the library: the launcher's picture, else the game's own icon in a tile with its name.</summary>
public sealed partial class GameCard : ObservableObject
{
    /// <summary>The game, as last read: a card kept from the visit before gets the fresh reading (see <see cref="Looks"/>).</summary>
    public required GameEntry Entry { get; set; }
    public string Name => Entry.Name;
    public ImageSource? Cover { get; init; }
    public ImageSource? Icon { get; init; }
    public bool HasCover => Cover is not null;
    public bool HasIcon => Icon is not null;
    public string Sub { get; init; } = "";
    /// <summary>While it runs, in place of when it was last played: "59h 04m · " before "playing now" (empty without history).</summary>
    public string PlayedBefore => Entry.HasHistory ? $"{Units.Duration(Entry.ActiveSec)} · " : "";
    public string PlayingWord => Entry.HasHistory ? Lang.T("playing now") : Lang.T("Playing now");
    /// <summary>Not installed any more: drawn faded, its history kept.</summary>
    public bool Faded => !Entry.IsInstalled;
    [ObservableProperty] private bool _isPlaying;

    /// <summary>Whether a card built again for the same game would show just what this one shows: then this one stays.</summary>
    internal bool Looks(GameCard o) => Entry.Key == o.Entry.Key && Name == o.Name && Sub == o.Sub && Faded == o.Faded
        && ReferenceEquals(Cover, o.Cover) && ReferenceEquals(Icon, o.Icon) && IsPlaying == o.IsPlaying;
}

/// <summary>An installed game not played lately, on the shelf under the library.</summary>
public sealed partial class ShelfRow(GameEntry entry, string name, string sub, string size, string drive, ImageSource? thumb, ImageSource? icon, string uninstallTip) : ObservableObject
{
    /// <summary>The game, as last read: a row kept from the visit before gets the fresh reading (see <see cref="Looks"/>).</summary>
    public GameEntry Entry { get; set; } = entry;
    public string Name { get; } = name;
    public string Sub { get; } = sub;
    public string Size { get; } = size;
    public string Drive { get; } = drive;
    public ImageSource? Thumb { get; } = thumb;
    public ImageSource? Icon { get; } = icon;
    public string UninstallTip { get; } = uninstallTip;
    public bool HasThumb => Thumb is not null;
    public bool HasFolder => GameLauncher.FolderOf(Entry) is not null;
    /// <summary>Running now: its uninstall button is off.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanUninstall))] private bool _isRunning;
    public bool CanUninstall => !IsRunning;

    /// <summary>Whether a row built again for the same game would show just what this one shows: then this one stays.</summary>
    internal bool Looks(ShelfRow o) => Entry.Key == o.Entry.Key && Name == o.Name && Sub == o.Sub && Size == o.Size && Drive == o.Drive
        && ReferenceEquals(Thumb, o.Thumb) && ReferenceEquals(Icon, o.Icon) && UninstallTip == o.UninstallTip && HasFolder == o.HasFolder && IsRunning == o.IsRunning;
}

/// <summary>A small rounded label over the banner ("Played 24h 31m").</summary>
/// <summary>A figure over the banner, one line: plain lead, the figure in bold, plain trail.</summary>
public sealed record GamePill(string Lead, string Bold, string Trail = "");

/// <summary>
/// A tile of "Problems in …", only for what happened (approved mock-up, 2026-11-14): its icon, the sentence with its count
/// picked out (<see cref="Lead"/>, <see cref="Count"/>, <see cref="Trail"/>, so the whole sentence stays one text to
/// translate) and the days. Amber, or grey for power cuts, which are said apart and never judged.
/// </summary>
public sealed record ProblemTile(string Glyph, string Lead, string Count, string Trail, string Days, bool Grey = false)
{
    public bool HasDays => Days.Length > 0;
}

/// <summary>A label and its value in "Heat and power", "Memory" and the like, with what it means on hover where that helps.</summary>
public sealed record HeatRow(string Label, string Value, Brush? Brush = null, string? Tip = null);

/// <summary>One line in "Can it run better?": an icon in the part's colour and one statement.</summary>
public sealed record BetterLine(string Glyph, string Text, Brush? Brush);

/// <summary>
/// A line of "How it's set": a group's heading, or a setting named from the game's key with its value and NVIDIA's pick (empty
/// without the NVIDIA App; "Not covered" when NVIDIA leaves the setting out).
/// </summary>
public sealed record SettingLine(bool IsGroup, string Label, string Value = "", string Pick = "", bool Differs = false, bool NotCovered = false)
{
    /// <summary>The third column's width: none without NVIDIA's pick, so the list never leaves an empty strip.</summary>
    public System.Windows.GridLength PickWidth => new(Pick.Length > 0 ? 3 : 0, System.Windows.GridUnitType.Star);
}

/// <summary>One week's bar in "Play time".</summary>
public sealed record WeekBar(string Label, string Value, double Height, bool Current);

/// <summary>A row of "Every play": a play, or a change between two plays (a driver, Windows, the game's update).</summary>
public sealed record PlayRow : INotifyPropertyChanged
{
    /// <summary>The play's start (Unix seconds): the row opens it in How it runs (issue #18).</summary>
    public long Start { get; init; }
    private bool _isOpen;
    /// <summary>Open in How it runs now: the row is outlined.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value) return;
            _isOpen = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsOpen)));
        }
    }
    private bool _isLoading;
    /// <summary>Just opened and still being read: the ring turns where its chevron is, and its panel isn't in yet.</summary>
    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            if (_isLoading == value) return;
            _isLoading = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsLoading)));
        }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool IsChange { get; init; }
    /// <summary>The opened play's own panel, right under its row (2026-12-17, approved canvas: a play opens in its row).</summary>
    public bool IsPanel { get; init; }
    public bool IsPlay => !IsChange && !IsPanel;
    public bool IsNow { get; init; }
    public string Day { get; init; } = "";
    public string Times { get; init; } = "";
    public string Played { get; init; } = "";
    public string? Fps { get; init; }
    public string? Low { get; init; }
    public bool HasFps => Fps is not null;
    /// <summary>How many stutters ("499", "None"), from every frame of the play (recorded since 2026-10-25); null before.</summary>
    public string? Stutters { get; init; }
    /// <summary>"365 an hour", so a long play and a short one compare.</summary>
    public string StutterRate { get; init; } = "";
    /// <summary>"21 at 50 ms or more": how many of them stood out (see PlayStats.LongStutters); empty without frames.</summary>
    public string LongLine { get; init; } = "";
    public bool StuttersWarm { get; init; }
    public string? Gpu { get; init; }
    public string? GpuPeak { get; init; }
    public bool HasGpu => Gpu is not null;
    public string? Usual { get; init; }
    public bool UsualWarm { get; init; }
    public string? Power { get; init; }
    /// <summary>Under the power: "average", or on battery how far it went down.</summary>
    public string PowerNote => Battery ?? Lang.T("average");
    /// <summary>The game's own RAM in the play, on average ("9.6 GB") and at most ("peak 11.4 GB"); null when not recorded.</summary>
    public string? Ram { get; init; }
    public string? RamPeak { get; init; }
    /// <summary>A play on battery: "Battery 82% to 47%"; null on the charger or a desktop.</summary>
    public string? Battery { get; init; }
    /// <summary>How a play ended, only when it ended badly ("Game crashed 1h 30m in"); a closed game says nothing.</summary>
    public string? Ended { get; init; }
    public bool EndedWarm { get; init; }
    /// <summary>A play that ended badly, else one with felt stutters: its AI button asks why ("Why did it end?").</summary>
    public AiQuestion? Ask { get; init; }
    public string AskText { get; init; } = "";
    public bool HasAsk => Ask is not null;
    // A change row
    public string Glyph { get; init; } = "";
    public string Text { get; init; } = "";
    public string When { get; init; } = "";
    public bool IsGameUpdate { get; init; }
    /// <summary>A graphics driver: its icon in the chart's driver blue; every other change is grey.</summary>
    public bool IsDriver { get; init; }
}

/// <summary>A band of an opened play's stutters by how long their frame took: its words, how many, how dark its part of the bar.</summary>
public sealed record SizeBand(string Label, int Count, double Shade)
{
    public string CountText => Count.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
    /// <summary>Its share of the bar, as a star width.</summary>
    public System.Windows.GridLength Width => new(Math.Max(Count, 0.0001), System.Windows.GridUnitType.Star);
}

/// <summary>A crash of the opened game, a line of Problems that opens it on the Crashes page.</summary>
public sealed record CrashLine(DateTime Time, string Text);

/// <summary>
/// The Games page: a library of every game on the PC from any launcher (covers the launchers keep, the game's icon
/// where they keep none), and one game opened: how it runs, what holds it back, its problems, heat and power, play
/// time and every play. Built from <see cref="GameHistory"/>; the launchers are read by <see cref="GameLibrary"/>.
/// </summary>
public sealed partial class GamesViewModel : ObservableObject
{
    private readonly ReportService _reports;
    private readonly SettingsModel _settings;
    private readonly LiveData _live;
    private readonly OverlayViewModel _overlay;

    private List<InstalledGame> _installed = [];
    private DateTime _installedRead = DateTime.MinValue;
    private List<GameEntry> _all = [];

    /// <summary>Every game in the library, as last read (for the page's Export box).</summary>
    internal IReadOnlyList<GameEntry> Library => _all;
    private string? _pendingOpen;

    public GamesViewModel(ReportService reports, SettingsModel settings, LiveData live, OverlayViewModel overlay)
    {
        _reports = reports;
        _settings = settings;
        _live = live;
        _overlay = overlay;
        _live.PropertyChanged += OnLiveChanged;
        _overlay.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(OverlayViewModel.RtssState)) OnPropertyChanged(nameof(FpsEmpty), nameof(CanStartRtss), nameof(CanInstallRtss)); };
        _live.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LiveData.AgentWithoutAdmin)) OnPropertyChanged(nameof(FpsEmpty), nameof(CanRestartAdmin)); };
    }

    // ── Library ──────────────────────────────────────────────────────────

    public ObservableCollection<GameCard> Cards { get; } = [];
    public ObservableCollection<ShelfRow> Shelf { get; } = [];

    [ObservableProperty] private string _shelfSummary = "";
    [ObservableProperty] private string _countText = "";
    [ObservableProperty] private bool _isLoading = true;
    [ObservableProperty] private bool _ready;

    /// <summary>recent · most · hard · size</summary>
    [ObservableProperty] private string _sort = "recent";
    /// <summary>all · installed · before</summary>
    // Installed first (the user, 2026-11-08): the games you can play now; All and the ones played before are a click away.
    // Not a setting, so no one's choice is changed: each visit starts here.
    [ObservableProperty] private string _filter = "installed";

    /// <summary>Words typed in the library's search: a game shows when its name or launcher has every one.</summary>
    [ObservableProperty] private string _search = "";
    /// <summary>Something is typed and no game has it.</summary>
    public bool NoMatch => Ready && _all.Count > 0 && Cards.Count == 0 && Core.TextMatch.Words(Search).Length > 0;

    partial void OnSortChanged(string value) { BuildCards(); _ = RefreshHeroAsync(); }
    partial void OnFilterChanged(string value) { BuildCards(); _ = RefreshHeroAsync(); }
    partial void OnSearchChanged(string value) => BuildCards();

    public bool HasShelf => Shelf.Count > 0;
    public bool IsEmpty => Ready && _all.Count == 0;

    // The banner over the library: the last game played, or the one being played right now.
    [ObservableProperty] private GameEntry? _heroGame;
    [ObservableProperty] private ImageSource? _heroBanner;
    [ObservableProperty] private ImageSource? _heroLogo;
    [ObservableProperty] private ImageSource? _heroIcon;
    /// <summary>When it was last played, or that it's being played: over the banner in capitals.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HeroEyebrow))] private string _heroState = "";
    public string HeroEyebrow => HeroState.ToUpperInvariant();
    /// <summary>The figures after it on one line, under the name of a game with no banner: " · 1s last time · 46m in all".</summary>
    [ObservableProperty] private string _heroFigures = "";
    [ObservableProperty] private IReadOnlyList<GamePill> _heroPills = [];
    [ObservableProperty] private bool _heroLive;
    public bool HasHero => HeroGame is not null;
    /// <summary>A game with wide art gets the banner; one without gets a small header with its icon and name.</summary>
    public bool HeroHasBanner => HasHero && HeroBanner is not null;
    public bool HeroIsPlain => HasHero && HeroBanner is null;
    public bool HeroHasLogo => HeroLogo is not null;
    public string HeroName => HeroGame?.Name ?? "";
    partial void OnHeroGameChanged(GameEntry? value) => OnPropertyChanged(nameof(HasHero), nameof(HeroHasBanner), nameof(HeroIsPlain), nameof(HeroName), nameof(HeroInstalled));
    partial void OnHeroBannerChanged(ImageSource? value) => OnPropertyChanged(nameof(HeroHasBanner), nameof(HeroIsPlain));
    partial void OnHeroLogoChanged(ImageSource? value) => OnPropertyChanged(nameof(HeroHasLogo));
    /// <summary>Play shows for an installed game; while the game runs it reads "Running" and can't be pressed.</summary>
    public bool HeroInstalled => HeroGame is { IsInstalled: true };
    public bool HeroNotRunning => !HeroLive;
    partial void OnHeroLiveChanged(bool value) => OnPropertyChanged(nameof(HeroNotRunning));

    private GameStory? _heroStory;

    public async Task LoadAsync()
    {
        IsLoading = true;
        if (DateTime.Now - _installedRead > TimeSpan.FromMinutes(1))
        {
            _installed = await Task.Run(() => GameLibrary.Scan(GameSources.ThisPc(withArt: true)));
            _installedRead = DateTime.Now;
            Core.Apps.AppCatalog.InstalledGames = _installed;
        }
        var installed = _installed;
        var library = await _reports.QueryAsync((db, s) => GameHistory.Library(db, installed, s)) ?? [];
        _all = library;
        var last = library.Where(g => g.LastPlayed is not null).OrderByDescending(g => g.LastPlayed).FirstOrDefault();
        SetRunning(await FindRunningAsync());
        var hero = HeroPick() ?? _running ?? last;
        _heroStory = hero is null ? null : await _reports.QueryAsync((db, s) => GameHistory.Story(db, hero, s, DateTime.Now));
        // Every picture the page shows, read before it's built: the banner, its logo and the shelf's thumbnails were read
        // on the window's thread, about 64 ms of a first visit (2026-11-08).
        var banners = new[] { hero, HeroPick() ?? last }.OfType<GameEntry>().Distinct().ToList();
        await Task.Run(() =>
        {
            foreach (var g in library) Prewarm(g);
            foreach (var g in banners)
            {
                GamePictures.Picture(g.Installed?.Art.Banner, 1600);
                GamePictures.Picture(g.Installed?.Art.Logo, 720);
            }
        });
        BuildCards();
        BuildShelf();
        BuildHero(HeroPick() ?? last);
        IsLoading = false;
        Ready = true;
        OnPropertyChanged(nameof(IsEmpty));
        _ = LoadNotGamesAsync(installed);
        if (_pendingOpen is { } key)
        {
            _pendingOpen = null;
            await OpenKeyAsync(key);
            OnPropertyChanged(nameof(GameReading)); // no such game: nothing was read for it
        }
        else if (Opened is { } open && _all.FirstOrDefault(g => g.Key == open.Entry.Key) is { } fresh) await OpenAsync(fresh, quiet: true);
    }

    /// <summary>
    /// The game's own video memory where it was recorded (since 0.31.2); older plays only kept all the card had in use,
    /// every app together, so that says so rather than passing for the game's.
    /// </summary>
    internal static string GraphicsMemory(PlayStats s)
    {
        if (s.VramTotal is not double t) return Lang.T("Not recorded");
        if (s.VramOwnMax is double own) return Lang.T($"up to {own / 1024:0.0} of {t / 1024:0} GB");
        return s.VramMax is double v ? Lang.T($"up to {v / 1024:0.0} of {t / 1024:0} GB · whole GPU, all apps") : Lang.T("Not recorded");
    }

    /// <summary>The pictures of a game read off the window's thread (they're frozen), so the cards build without a pause.</summary>
    private static void Prewarm(GameEntry g)
    {
        if (g.Installed?.Art.Cover is { } c) GamePictures.Picture(c, 300);
        else GamePictures.Icon(g.ExePath ?? GamePictures.ProgramIn(g.Installed?.InstallDir));
        // The shelf's thumbnail (an installed game not played lately), or its icon when there's none.
        if (g.Installed is { } installed && GamePictures.Picture(installed.Art.Banner, 240) is null)
            GamePictures.Icon(g.ExePath ?? GamePictures.ProgramIn(installed.InstallDir));
    }

    /// <summary>The library as the filter and order pick it (and the search, when asked), the game running now first.</summary>
    private List<GameEntry> Ordered(bool searched)
    {
        IEnumerable<GameEntry> list = Filter switch
        {
            "installed" => _all.Where(g => g.IsInstalled),
            "before" => _all.Where(g => !g.IsInstalled),
            _ => _all,
        };
        var words = searched ? Core.TextMatch.Words(Search) : [];
        if (words.Length > 0) list = list.Where(g => Core.TextMatch.Has(words, g.Name, LauncherName(g.Launcher)));
        list = Sort switch
        {
            "most" => list.OrderByDescending(g => g.ActiveSec),
            "hard" => list.OrderByDescending(g => g.GpuLoad ?? -1),
            "size" => list.OrderByDescending(g => g.Installed?.SizeBytes ?? -1),
            _ => list.OrderByDescending(g => g.LastPlayed ?? g.Installed?.LastPlayed ?? DateTime.MinValue),
        };
        var playing = PlayingEntry();
        var ordered = list.ToList();
        if (playing is not null && ordered.Remove(playing)) ordered.Insert(0, playing);
        return ordered;
    }

    /// <summary>
    /// After the window has been minimized a long while (see MainWindow): the library's cards, the shelf and the banner let
    /// go of their pictures, which the window had decoded for every game (about 15 MB for 40 games, more for a big
    /// library). The next visit reads them again, as a first visit does, behind the page's loader.
    /// </summary>
    public void Release()
    {
        Cards.Clear();
        Shelf.Clear();
        HeroBanner = null;
        HeroLogo = null;
        HeroIcon = null;
        Ready = false;
        OnPropertyChanged(nameof(HasShelf));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void BuildCards()
    {
        var playing = PlayingEntry();
        var ordered = Ordered(searched: true);
        Keep(Cards, [.. ordered.Select(g => CardOf(g, playing))], (shown, fresh) => shown.Looks(fresh), (shown, fresh) => shown.Entry = fresh.Entry);
        CountText = Cards.Count == 1 ? Lang.T("1 game") : Lang.T($"{Cards.Count} games");
        OnPropertyChanged(nameof(NoMatch));
    }

    /// <summary>
    /// The list as <paramref name="fresh"/>, keeping each row already shown at its place that would look the same (it
    /// takes the fresh reading of its game): every visit cleared the library and built all its covers again, each one
    /// laid out again (the covers' layout was 70-82 ms of the window's thread per visit, 2026-11-08).
    /// </summary>
    private static void Keep<T>(ObservableCollection<T> shown, List<T> fresh, Func<T, T, bool> looks, Action<T, T> update)
    {
        for (int i = 0; i < fresh.Count; i++)
        {
            if (i >= shown.Count) shown.Add(fresh[i]);
            else if (looks(shown[i], fresh[i])) update(shown[i], fresh[i]);
            else shown[i] = fresh[i];
        }
        while (shown.Count > fresh.Count) shown.RemoveAt(shown.Count - 1);
    }

    private static GameCard CardOf(GameEntry g, GameEntry? playing)
    {
        var cover = GamePictures.Picture(g.Installed?.Art.Cover, 300);
        string sub = g.HasHistory
            ? $"{Units.Duration(g.ActiveSec)} · {(g.IsInstalled ? Day(g.LastPlayed!.Value) : Lang.T("not installed"))}"
            : g.Installed?.LastPlayed is { } lp ? LastPlayed(lp) : NotPlayedYet;
        return new GameCard
        {
            Entry = g,
            Cover = cover,
            Icon = cover is null ? GamePictures.Icon(g.ExePath ?? GamePictures.ProgramIn(g.Installed?.InstallDir)) : null,
            Sub = sub,
            IsPlaying = ReferenceEquals(g, playing),
        };
    }

    private void BuildShelf()
    {
        var cutoff = DateTime.Now.AddDays(-14);
        // Launcher games only: their size is known. A game found from its own program (OnDisk) has none to show.
        var idle = _all.Where(g => g.Installed is not null && (g.HasHistory ? g.LastPlayed < cutoff : !(g.Installed.LastPlayed >= cutoff)))
            .OrderByDescending(g => g.Installed!.SizeBytes ?? 0).ToList();
        // The drive is said once, in the summary, when every game is on the same one (2026-12-17, approved canvas).
        var drives = idle.Select(g => DriveOf(g.Installed!.InstallDir)).Distinct().ToList();
        string? oneDrive = drives is [{ Length: > 0 } only] ? only : null;
        var rows = new List<ShelfRow>();
        foreach (var g in idle)
        {
            var thumb = GamePictures.Picture(g.Installed!.Art.Banner, 240);
            string when = g.HasHistory ? LastPlayed(g.LastPlayed!.Value) : g.Installed.LastPlayed is { } lp ? LastPlayed(lp) : NotPlayedYet;
            rows.Add(new ShelfRow(g, g.Name, when, Size(g.Installed.SizeBytes),
                oneDrive is null ? OnDrive(DriveOf(g.Installed.InstallDir)) : "", thumb, thumb is null ? GamePictures.Icon(g.ExePath ?? GamePictures.ProgramIn(g.Installed.InstallDir)) : null,
                UninstallThrough(g.Launcher)) { IsRunning = IsRunning(g) });
        }
        Keep(Shelf, rows, (shown, fresh) => shown.Looks(fresh), (shown, fresh) => shown.Entry = fresh.Entry);
        double gb = idle.Sum(g => (g.Installed!.SizeBytes ?? 0) / 1e9);
        ShelfSummary = (idle.Count == 1, oneDrive) switch
        {
            (true, null) => Lang.T($"1 game · {gb:0} GB"),
            (true, _) => Lang.T($"1 game · {gb:0} GB, on the {oneDrive} drive"),
            (false, null) => Lang.T($"{idle.Count} games · {gb:0} GB"),
            _ => Lang.T($"{idle.Count} games · {gb:0} GB, all on the {oneDrive} drive"),
        };
        OnPropertyChanged(nameof(HasShelf));
    }

    /// <summary>
    /// The banner's game: the first of the library as filtered and ordered (the search aside, so typing doesn't swap
    /// it), which is the game running now when it is in that list. Null when the list is empty.
    /// </summary>
    private GameEntry? HeroPick() => Ordered(searched: false).FirstOrDefault();

    private void BuildHero(GameEntry? last)
    {
        // The game running now takes the banner; its figures are its last play's, like any other.
        var hero = last;
        if (hero is null) { HeroGame = null; return; }
        if (_heroStory?.Entry.Key != hero.Key) _heroStory = null;
        HeroGame = hero;
        HeroLive = IsRunning(hero);
        HeroBanner = GamePictures.Picture(hero.Installed?.Art.Banner, 1600);
        HeroLogo = GamePictures.Picture(hero.Installed?.Art.Logo, 720);
        HeroIcon = HeroBanner is null ? GamePictures.Icon(hero.ExePath) : null;
        var play = _heroStory?.Plays.LastOrDefault();
        // When it was last played, not "Continue" (Play starts the game again; it resumes nothing; 2026-12-17, approved canvas).
        var lastAt = play?.StartTime ?? hero.Installed?.LastPlayed;
        HeroState = HeroLive ? Lang.T("Playing now")
            : !hero.IsInstalled ? (lastAt is not { } gone ? Lang.T("Not installed") : Lang.T($"Last played {gone:ddd d MMM} · Not installed"))
            : lastAt is { } at ? Lang.T($"Last played {at:ddd d MMM}")
            : hero.HasHistory ? ""
            : NotPlayedYet;
        var pills = new List<GamePill>();
        if (play is not null)
        {
            pills.Add(new("", Units.Duration(play.ActiveSec), Lang.T($" last time · {Units.Duration(hero.ActiveSec)} in all")));
            if (play.Stats.Fps is double fps) pills.Add(new("", $"{fps:0} fps", play.Stats.FpsLow is double low ? Lang.T($" · 1% low {low:0}") : ""));
        }
        HeroPills = pills;
        HeroFigures = string.Concat(pills.Select((p, i) => (i > 0 || HeroState.Length > 0 ? " · " : "") + p.Lead + p.Bold + p.Trail));
    }

    // ── Running ──────────────────────────────────────────────────────────

    /// <summary>Whether the Games page is in view: only then is the running game looked for every few seconds.</summary>
    public bool IsShown { get; set; }

    private GameEntry? _running;
    private DateTime _runningChecked = DateTime.MinValue;

    /// <summary>The library's game running now, in front or behind another window.</summary>
    private GameEntry? PlayingEntry() => _running;

    /// <summary>The library is read again every load, so a game is the same game by its key, not its object.</summary>
    private bool IsRunning(GameEntry? g) => g is not null && _running?.Key == g.Key;

    /// <summary>
    /// The game in front, else one still running behind another window. The agent names only the app in front, so a
    /// game tabbed out of (to RigSight itself, a browser, Discord) is found by its programs among the running ones.
    /// </summary>
    private async Task<GameEntry?> FindRunningAsync()
    {
        _runningChecked = DateTime.Now;
        if (_live.Activity is { Category: AppCategory.Game, Path: { } path } && Match(path) is { } front) return front;
        var names = new Dictionary<string, List<GameEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in _all)
            foreach (var exe in g.Exes.Append(Path.GetFileName(g.ExePath ?? "")).Where(x => x.Length > 0).Select(Path.GetFileNameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!names.TryGetValue(exe!, out var games)) names[exe!] = games = [];
                games.Add(g);
            }
        if (names.Count == 0) return null;
        // The running programs, listed away from the window's thread: listing them there took 16-21 ms, on every visit
        // and every few seconds while the page is open (2026-11-08).
        var running = await Task.Run(() =>
        {
            var list = new List<string>();
            foreach (var p in Process.GetProcesses())
                using (p) list.Add(p.ProcessName);
            return list;
        });
        var found = new List<GameEntry>();
        foreach (var name in running)
            if (names.TryGetValue(name, out var games)) found.AddRange(games);
        // The one already running stays; else the one played most lately.
        return found.FirstOrDefault(IsRunning) ?? found.OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue).FirstOrDefault();
    }

    private GameEntry? Match(string path) =>
        _all.FirstOrDefault(g => string.Equals(g.ExePath, path, StringComparison.OrdinalIgnoreCase))
        ?? _all.FirstOrDefault(g => g.Installed?.Contains(path) == true);

    private void SetRunning(GameEntry? running)
    {
        bool same = running?.Key == _running?.Key;
        _running = running;
        if (same) return;
        foreach (var c in Cards) c.IsPlaying = IsRunning(c.Entry);
        foreach (var r in Shelf) r.IsRunning = IsRunning(r.Entry);
        OnPropertyChanged(nameof(OpenedLive));
        OnPropertyChanged(nameof(OpenedNotRunning));
    }

    private void OnLiveChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!Ready || !IsShown) return;
        // The app in front changing is checked at once; a game closed behind another window within a few seconds.
        if (e.PropertyName == nameof(LiveData.Activity) || (e.PropertyName == nameof(LiveData.Tick) && DateTime.Now - _runningChecked > TimeSpan.FromSeconds(3)))
            _ = CheckRunningAsync();
    }

    private bool _checkingRunning;

    private async Task CheckRunningAsync()
    {
        if (_checkingRunning) return;
        _checkingRunning = true;
        try
        {
            var was = _running?.Key;
            var running = await FindRunningAsync();
            if (!Ready) return;
            SetRunning(running);
            if (was == _running?.Key) return;
            // The game started or closed: its cover moves to the front (or back to its place) and the banner follows.
            BuildCards();
            _ = RefreshHeroAsync();
        }
        finally
        {
            _checkingRunning = false;
        }
    }

    private int _heroAsk;

    /// <summary>
    /// The banner after a game starts or closes, or the filter or order changes: the first game of the list as shown,
    /// with its last play's figures. Of quick clicks, only the last one's game is put up.
    /// </summary>
    private async Task RefreshHeroAsync()
    {
        int ask = ++_heroAsk;
        // An empty list (nothing played before, say) keeps the last game played up there rather than no banner.
        var hero = HeroPick() ?? _all.Where(g => g.LastPlayed is not null).OrderByDescending(g => g.LastPlayed).FirstOrDefault();
        GameStory? story = _heroStory;
        if (hero is not null && story?.Entry.Key != hero.Key)
            story = await _reports.QueryAsync((db, s) => GameHistory.Story(db, hero, s, DateTime.Now));
        if (ask != _heroAsk) return;
        _heroStory = story;
        BuildHero(hero);
    }

    private static Brush? Brush(string key) => System.Windows.Application.Current?.TryFindResource(key) as Brush;

    // ── One game ─────────────────────────────────────────────────────────

    [ObservableProperty] private GameStory? _opened;
    [ObservableProperty] private bool _isOpening;
    public bool IsLibrary => Opened is null && !IsOpening;
    public bool IsGame => Opened is not null;
    partial void OnOpenedChanged(GameStory? value) => OnPropertyChanged(nameof(IsLibrary), nameof(IsGame), nameof(OpenedLive), nameof(OpenedNotRunning));
    partial void OnIsOpeningChanged(bool value) => OnPropertyChanged(nameof(IsLibrary));

    // How many openings are still reading: a play opened from another page opens its game first, then itself.
    private int _gameReads;

    /// <summary>
    /// A game asked for and not all in yet: its story, its settings and How it runs. The window's loader stands in its place
    /// until then, as for a page opened for the first time (see MainWindow.Cover).
    /// </summary>
    public bool GameReading => _gameReads > 0 || _pendingOpen is not null;

    private void ReadingGame(int by)
    {
        _gameReads += by;
        OnPropertyChanged(nameof(GameReading));
    }

    /// <summary>Where the game was opened from (Reports, Crashes…), for "Back to …"; null from the library itself.</summary>
    [ObservableProperty] private string _backText = Lang.T("Back to library");
    private string? _returnTo;
    public Action<string>? GoBackTo { get; set; }

    [ObservableProperty] private ImageSource? _gameBanner;
    [ObservableProperty] private ImageSource? _gameLogo;
    [ObservableProperty] private ImageSource? _gameIcon;
    [ObservableProperty] private string _gameEyebrow = "";
    [ObservableProperty] private string _uninstallTip = "";
    public bool GameHasBanner => GameBanner is not null;
    public bool GameHasLogo => GameLogo is not null;
    partial void OnGameBannerChanged(ImageSource? value) => OnPropertyChanged(nameof(GameHasBanner));
    partial void OnGameLogoChanged(ImageSource? value) => OnPropertyChanged(nameof(GameHasLogo));
    public string GameName => Opened?.Entry.Name ?? "";
    public bool GameInstalled => Opened?.Entry.IsInstalled == true;
    public bool GameHasFolder => Opened is { } o && GameLauncher.FolderOf(o.Entry) is not null;
    public bool OpenedLive => Opened is { } o && PlayingEntry() is { } p && p.Key == o.Entry.Key;
    /// <summary>Play and uninstall are on: the opened game isn't running.</summary>
    public bool OpenedNotRunning => !OpenedLive;

    // How it runs
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowRunsChart), nameof(ShowRunsFigures), nameof(ShowNoFps), nameof(ShowPlayNote))] private bool _hasFps;
    // ── How it runs, as one chart (approved mock-up, 2026-10-27) ─────────
    // The plays over a range (Last 7 days, 30 days, 12 months, stepped back, or custom; a point a week past two months),
    // or one play with frame data a minute at a time, on the same scale. The numbers beside it follow what's shown.

    /// <summary>Showing one play (its minutes) rather than the plays over the range.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPlaysChart))] private bool _framesView;
    public bool ShowPlaysChart => !FramesView;
    /// <summary>The switch's second side: "Mon 26 Oct play".</summary>
    [ObservableProperty] private string _framesViewName = "";
    /// <summary>
    /// Over "Where it stuttered" (1.23.0, see StutterStretches): how many stutters and how many in stretches, "41 stutters,
    /// 32 of them in two stretches." Until 1.22.0 one line over the chart of when they bunched up (StutterCauses).
    /// </summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasStutterWhy))] private string _stutterWhy = "";
    public bool HasStutterWhy => StutterWhy.Length > 0 && FramesView;
    partial void OnFramesViewChanged(bool value)
    {
        if (!value) OpenedFromList = false;
        OnPropertyChanged(nameof(HasStutterWhy), nameof(CanSeeOnLatency), nameof(ShowStretches), nameof(HasPlayNote), nameof(ShowPlayNote), nameof(ShowRunsChart), nameof(ShowRunsFigures), nameof(ShowRunsSwitch));
        MarkOpenRow();
    }

    /// <summary>A play counted by stutter rule 1 (issue #20): said once above its stretches.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasRuleNote))] private string _ruleNote = "";
    public bool HasRuleNote => RuleNote.Length > 0;

    /// <summary>The close-ups recorded during the opened play (issue #20), each opening its report.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasPlayCloseUps))] private IReadOnlyList<CloseUpRow> _playCloseUps = [];
    public bool HasPlayCloseUps => PlayCloseUps.Count > 0;

    /// <summary>Opens a close-up (its start, Unix ms) on the Close-ups page (set by the shell).</summary>
    public Action<long>? OpenCloseUp { get; set; }

    [RelayCommand]
    private void OpenPlayCloseUp(CloseUpRow row) => OpenCloseUp?.Invoke(row.StartMs);

    /// <summary>Opens the Latency page on a play's hours, In games (set by the shell, issue #15).</summary>
    public Action<DateTime, DateTime>? OpenLatency { get; set; }

    /// <summary>An opened play: its hours can be seen on the Latency page.</summary>
    public bool CanSeeOnLatency => FramesView && _play is not null && OpenLatency is not null;

    [RelayCommand]
    private void SeeOnLatency()
    {
        if (_play is not { } play || OpenLatency is not { } open) return;
        open(TimeUtil.FromUnix(play.Start / 3600 * 3600), TimeUtil.FromUnix((play.End + 3599) / 3600 * 3600));
    }

    [ObservableProperty] private IReadOnlyList<RunsPoint> _runsPoints = [];
    [ObservableProperty] private IReadOnlyList<RunsMark> _runsMarks = [];
    [ObservableProperty] private DateTime _runsFrom = DateTime.Now.AddDays(-30);
    [ObservableProperty] private DateTime _runsTo = DateTime.Now;
    [ObservableProperty] private IReadOnlyList<RunsMinute> _playMinutes = [];
    [ObservableProperty] private IReadOnlyList<Stutter> _playStutters = [];
    [ObservableProperty] private DateTime? _playStart;
    /// <summary>The pager's words: the range, or the play shown.</summary>
    [ObservableProperty] private string _runsLabel = "";
    [ObservableProperty] private bool _canRunsPrevious;
    [ObservableProperty] private bool _canRunsNext;
    /// <summary>A play with frame data to open, and something to switch back to: the switch shows.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowRunsSwitch))] private bool _hasFramePlays;
    /// <summary>
    /// The game's one play with a frame rate has frame data: How it runs opens straight on its minutes and the switch is
    /// gone, since there's nothing to switch to (approved mock-up, 2026-11-14).
    /// </summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowRunsSwitch))] private bool _onlyPlay;
    /// <summary>The key's stutter count ("Stutters in the play", or in the week) and "No plays": only where the chart draws them.</summary>
    [ObservableProperty] private string _stutterKey = "";
    [ObservableProperty] private bool _showStutterKey;
    [ObservableProperty] private bool _showNoPlaysKey;
    /// <summary>The range picked, for the menu's tick: 7, 30 or 365 days, or -1 (custom or stepped back).</summary>
    public int RunsPick => _runsCustom is null && _runsBack == 0 ? _runsDays : -1;
    /// <summary>The earliest a range can start: the game's first play with a frame rate.</summary>
    public DateTime RunsHistoryStart => _withFps.Count > 0 ? _withFps[0].StartTime.Date : DateTime.Now.Date;
    /// <summary>"Custom range…" was picked: the page opens the range editor.</summary>
    public event Action? RunsRangeEditRequested;

    private List<GamePlay> _allPlays = [], _withFps = [], _framePlays = [];
    private List<DateTime> _updates = [];
    private List<RunsMark> _allMarks = [];
    private GamePlay? _play;
    private int _runsDays = 30, _runsBack;
    private (DateTime From, DateTime To)? _runsCustom;
    private long _app;
    private int _runsAsk;

    [RelayCommand]
    private void PickRunsRange(object? days)
    {
        int d = days is int i ? i : int.TryParse(days?.ToString(), out int n) ? n : 30;
        if (d < 0) { RunsRangeEditRequested?.Invoke(); return; }
        (_runsDays, _runsBack, _runsCustom) = (d, 0, null);
        _ = ShowRunsAsync();
    }

    /// <summary>A custom range from the range editor.</summary>
    public void SetRunsCustom(DateTime from, DateTime to)
    {
        _runsCustom = (from, to > DateTime.Now ? DateTime.Now : to);
        _runsBack = 0;
        _ = ShowRunsAsync();
    }

    /// <summary>The range's own length back (or the play before, in a play).</summary>
    [RelayCommand]
    private void RunsPrevious()
    {
        if (_runsCustom is { } c) _runsCustom = (c.From - (c.To - c.From), c.From); else _runsBack++;
        _ = ShowRunsAsync();
    }

    [RelayCommand]
    private void RunsNext()
    {
        if (_runsCustom is { } c)
        {
            var to = c.To + (c.To - c.From);
            _runsCustom = to >= DateTime.Now ? (DateTime.Now - (c.To - c.From), DateTime.Now) : (c.To, to);
        }
        else _runsBack = Math.Max(0, _runsBack - 1);
        _ = ShowRunsAsync();
    }

    /// <summary>A play, or a week, clicked on the chart.</summary>
    public void OpenFromChart(RunsPoint point)
    {
        if (point.IsWeek)
        {
            var monday = point.End.AddDays(-7).Date;
            SetRunsCustom(monday, monday.AddDays(7) > DateTime.Now ? DateTime.Now : monday.AddDays(7));
            return;
        }
        if (_allPlays.FirstOrDefault(p => p.StartTime == point.At) is not { } play) return;
        OpenPlayAt(play);
    }

    private (DateTime From, DateTime To) RunsRange()
    {
        if (_runsCustom is { } c) return c;
        var to = DateTime.Now.AddDays(-_runsDays * _runsBack);
        return (to.AddDays(-_runsDays), to);
    }

    private static string RangeText(DateTime from, DateTime to) =>
        from.Year == to.Year && to.Year == DateTime.Now.Year ? $"{from:d MMM} – {to:d MMM}" : $"{from:d MMM yyyy} – {to:d MMM yyyy}";

    /// <summary>
    /// What "How it runs" shows: the plays over the range (a point a week past two months) with their numbers; and the play
    /// opened in Every play, in its row (2026-12-17, approved canvas). Reads the records off the window's thread.
    /// </summary>
    private async Task ShowRunsAsync()
    {
        if (FramesView && _play is { } open) _ = ShowPlayAsync(open);
        await ShowRangeAsync();
    }

    private async Task ShowRangeAsync()
    {
        int ask = ++_runsAsk;
        var (from, to) = RunsRange();
        var inRange = _withFps.Where(p => p.EndTime >= from && p.StartTime <= to).ToList();
        int playedInRange = _allPlays.Count(p => p.EndTime >= from && p.StartTime <= to);
        // A mark a play; a week once the plays themselves reach back past two months (the axis starts at the first one).
        bool weekly = inRange.Count > 0 && (to - (inRange[0].StartTime > from ? inRange[0].StartTime : from)).TotalDays > 62;
        RunsFrom = from;
        RunsTo = to;
        var weeks = weekly ? inRange.GroupBy(p => p.StartTime.Date.AddDays(-(((int)p.StartTime.DayOfWeek + 6) % 7))).Select(g => (Monday: g.Key, Plays: g.ToList())).ToList() : [];
        RunsPoints = weekly ? [.. weeks.Select(g => Week(g.Monday, g.Plays, to))] : [.. inRange.Select(PointOf)];
        RunsMarks = _allMarks;
        ShowStutterKey = RunsPoints.Any(p => p.LongAnHour is not null);
        StutterKey = Lang.T("Stutters of 50 ms or longer, an hour");
        ShowNoPlaysKey = RunsChart.SaysNoPlays(RunsPoints, from, to);
        CanRunsPrevious = from > RunsHistoryStart;
        CanRunsNext = to < DateTime.Now.AddMinutes(-1);
        OnPropertyChanged(nameof(RunsPick));
        RunsLabel = RunsPick switch { 7 => Lang.T("Last 7 days"), 30 => Lang.T("Last 30 days"), 365 => Lang.T("Last 12 months"), _ => RangeText(from, to) };
        long game = _app;
        var stats = await _reports.QueryAsync((db, _) => GameHistory.StatsOf(db, game, inRange)) ?? new PlayStats();
        if (ask != _runsAsk) return;
        Figures = RangeFigures(stats, inRange.Count, playedInRange, to);
        // Each mark's hover, against the range's own figures; made when it's first pointed at.
        var all = stats;
        var shownMarks = _allMarks;
        string range = RunsLabel;
        RunsPoint Hovers(RunsPoint p)
        {
            if (!p.IsWeek) return p with { Rich = () => PlayTip(p, range, all, inRange.Count, shownMarks) };
            var plays = weeks.First(w => w.Monday == p.End.AddDays(-7)).Plays;
            return p with { Rich = () => WeekTip(p, plays, range, all, inRange.Count, shownMarks) };
        }
        RunsPoints = [.. RunsPoints.Select(Hovers)];

        // Sound dropouts (approved mock-up board 7): how many times the sound cut out in each play (a week: its plays
        // together), in the game or in any app while the game was in front.
        var plays = inRange.Select(p => (p.Start, p.End)).ToList();
        var cut = await _reports.QueryAsync((db, _) => Rigsight.Core.Sound.SoundDropouts.InPlays(db, game, plays));
        if (ask != _runsAsk) return;
        if (cut is not null && cut.Any(n => n > 0))
        {
            var byStart = inRange.Select((p, i) => (p.StartTime, N: cut[i])).ToList();
            RunsPoints = RunsPoints.Select(pt => pt with
            {
                SoundCuts = pt.IsWeek ? byStart.Where(b => b.StartTime >= pt.End.AddDays(-7) && b.StartTime < pt.End).Sum(b => b.N)
                    : byStart.Where(b => b.StartTime == pt.At).Sum(b => b.N),
            }).Select(Hovers).ToList();
        }

        // Driver activity (issue #15): each play's possible cause for its stutters, in its hover ("POSSIBLE CAUSE" /
        // "Your Ethernet adapter" over the evidence). Plays with frames only; a point a week shows none.
        if (weekly) return;
        var framed = inRange.Where(p => p.Stats.FrameMinutes > 0).ToList();
        if (framed.Count == 0) return;
        // A part found: its driver's file and longest under it. None: which of the cases it was (issue #15 follow-up,
        // approved mock-up 2026-11-24), so "400 stutters" never stands without saying whether devices were looked at.
        var causes = await _reports.QueryAsync((db, _) => framed.ToDictionary(p => p.StartTime, p =>
        {
            var stutters = db.GetStutters(game, p.Start * 1000, (p.End + 60) * 1000);
            return Rigsight.Core.Drivers.StutterParts.Find(db, stutters, p.Start, p.End + 60) is { } c
                ? new HoverNote(c.Label, c.Value, c.Sentence, c.FileLine)
                : Rigsight.Core.Drivers.StutterParts.NoCause(db, stutters.Count, p.Start, p.End + 60) is { } none
                    ? new HoverNote(Lang.T("Possible cause"), null, none, Quiet: true) : (HoverNote?)null;
        }));
        if (ask != _runsAsk || causes is null || causes.Values.All(c => c is null)) return;
        RunsPoints = RunsPoints.Select(pt => !pt.IsWeek && causes.TryGetValue(pt.At, out var c) && c is not null
            ? Hovers(pt with { Cause = c }) : pt).ToList();
    }

    private int _playAsk;

    /// <summary>
    /// The play opened in Every play, in the panel under its row: a line of what isn't in its columns, its minutes with
    /// its stutters a minute, its stutters by size, the other apps open during it, and where it stuttered.
    /// </summary>
    private async Task ShowPlayAsync(GamePlay play)
    {
        int ask = ++_playAsk;
        var began = DateTime.UtcNow;
        if (_playShown != play.Start) PlayLoading = true;
        PlayStart = play.StartTime;
        PlaySummary = SummaryOf(play);
        // Another play: the one before's stretches don't stand under its figures while its own are read.
        if (_stretchesOf != play.Start) { StretchRows = []; ChartStretches = []; CauseLine = null; DevicesNote = ""; StutterWhy = ""; StutterSizes = []; UsualFrame = ""; OtherApps = []; }
        PlayNote = NoteFor(play, _framesSince);
        long app = _app;
        string gameName = GameName;
        var gameApps = Opened?.Entry.AppIds.ToHashSet() ?? [];
        if (PlayNote.Length > 0)
        {
            PlayMinutes = [];
            PlayStutters = [];
            StutterWhy = "";
            DevicesNote = "";
            StutterSizes = [];
            UsualFrame = "";
            ShowStretchRows(null, null, play.Start, null);
            var apps = await _reports.QueryAsync((db, settings) => OtherAppsOf(db, settings, play, gameApps));
            if (ask == _playAsk) OtherApps = apps ?? [];
            await PlayReadAsync(ask, play, began);
            return;
        }
        var (minutes, stutters, report, cause, devices, drivers, oldRule, closeUps, others) = await _reports.QueryAsync((db, settings) =>
        {
            var s = db.GetStutters(app, play.Start * 1000, (play.End + 60) * 1000);
            // Counted by rule 1 (issue #20, 10a): a play that began before rule 2 came to this PC.
            bool oldRule = !long.TryParse(db.GetMeta(Rigsight.Core.Games.StutterFinder.RuleSinceKey), out long ruleSince) || play.Start < ruleSince;
            // The close-ups recorded during the play (issue #20): a line each under the headline.
            var closeUps = Rigsight.Core.CloseUps.CloseUpStore.All()
                .Where(c => c.IsGame && c.StartMs < (play.End + 60) * 1000 && c.EndMs > play.Start * 1000 && (c.GameApp == app || c.GameApp == 0)).OrderBy(c => c.StartMs).ToList();
            // Driver activity (issue #15): the part of the PC whose driver was often using the CPU for much longer
            // than usual right when the game stuttered, said where it met the stutters and on the minutes it shows in.
            var cause = Rigsight.Core.Drivers.StutterParts.Find(db, s, play.Start, play.End + 60);
            long first = play.Start / 60 * 60;
            var missed = db.GetDriverMissed(first, play.End + 60);
            var partMinutes = cause is null ? new Dictionary<long, Rigsight.Core.Drivers.DriverTally>()
                : db.GetDriverMinutes(first, play.End + 60, cause.Part.Driver).ToDictionary(t => t.Ts);
            HoverNote? Note(long ts, int count) =>
                count > 0 && missed.Contains(ts) ? new HoverNote(null, null, Rigsight.Core.Drivers.StutterParts.Missed, Quiet: true)
                : cause is not null && Rigsight.Core.Drivers.StutterParts.MinuteLine(cause, count, partMinutes.GetValueOrDefault(ts)) is { } line
                    ? new HoverNote(null, null, line, Rigsight.Core.Drivers.StutterParts.Detail(cause.Part)) : null;
            // The sound cutting out in the play, a minute at a time: in the game, or in any app while the game was in front.
            var sound = Rigsight.Core.Sound.SoundDropouts.OfApp(
                Rigsight.Core.Sound.SoundDropouts.Cuts(db.GetSoundGlitches(play.Start * 1000, (play.End + 1) * 1000, heardOnly: true)), app,
                db.GetFrontMinutes(app, play.Start, play.End + 60)).CountBy(c => c.AtMs / 60_000 * 60).ToDictionary();
            // Where it stuttered (1.23.0): the stretches and what was seen around them, and each minute's readings.
            StutterReport? report;
            try { report = StutterStretches.Of(db, app, gameName, s, play.Start, play.End + 60, settings, cause); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Logs are all we get: what was asked and what went wrong, and the chart still shows without the panel.
                Log.Error("games", ex);
                Log.Write("games", $"Where it stuttered: {s.Count} stutters from {TimeUtil.FromUnix(play.Start):yyyy-MM-dd HH:mm} could not be read");
                report = null;
            }
            var m = db.GetFrameMinutes(app, play.Start, play.End + 60).Select(x =>
            {
                var note = Note(x.Ts, x.Stutters);
                int cuts = sound.GetValueOrDefault(x.Ts);
                var at = TimeUtil.FromUnix(x.Ts);
                StutterMinuteRead? read = report is not null && report.Minutes.TryGetValue(x.Ts, out var r) ? r : null;
                Func<RichTip>? rich = report is null ? null : () => MinuteTip(at, x.Fps, x.Low, x.Stutters, cuts, note, read, report, gameName);
                return new RunsMinute(at, x.Fps, x.Low, x.Stutters, note, cuts, rich);
            }).ToList();
            // No part found: which of the cases it was (issue #15 follow-up): not recorded, too soon, or none stood out.
            string? devices = cause is null ? Rigsight.Core.Drivers.StutterParts.NoCause(db, s.Count, play.Start, play.End + 60) : null;
            // Which driver was in each stutter's frame (issue #18), and the hours that was recorded in.
            var drivers = new StutterDrivers(db.GetDriverParts(), [.. db.GetDriverHours(play.Start / 3600 * 3600, play.End + 61).Select(t => t.Ts)], [.. missed]);
            return (m, s, report, cause, devices, drivers, oldRule, closeUps, OtherAppsOf(db, settings, play, gameApps));
        });
        if (ask != _playAsk) return;
        PlayMinutes = minutes ?? [];
        PlayStutters = stutters ?? [];
        StutterWhy = report?.Headline ?? "";
        DevicesNote = devices ?? "";
        (StutterSizes, UsualFrame) = SizesOf(stutters ?? []);
        OtherApps = others ?? [];
        ShowStretchRows(report, cause, play.Start, drivers);
        RuleNote = oldRule && (stutters?.Count ?? 0) > 0
            ? Lang.T($"Counted the earlier way, with only frames of {Rigsight.Core.Games.StutterFinder.OldAtLeastMs:0} ms or more. Plays from now on also count the shorter hitches of high frame rates.")
            : "";
        PlayCloseUps = closeUps is null ? [] : [.. closeUps.Select(c =>
        {
            var from = DateTimeOffset.FromUnixTimeMilliseconds(c.StartMs).LocalDateTime;
            var to = DateTimeOffset.FromUnixTimeMilliseconds(c.EndMs).LocalDateTime;
            return CloseUpsViewModel.RowOf(c, null) with { Title = Lang.T($"{TimeText.Time(from)} to {TimeText.Time(to)}") };
        })];
        await PlayReadAsync(ask, play, began);
    }

    /// <summary>
    /// A play just opened is still being read: its row shows the ring and its panel comes in only once all of it is read,
    /// whole (2026-12-18: a short box that grew when its chart came pushed every row under it down twice). A refresh of
    /// the play already open shows none.
    /// </summary>
    [ObservableProperty] private bool _playLoading;
    partial void OnPlayLoadingChanged(bool value) => MarkOpenRow();
    private long? _playShown;

    /// <summary>
    /// All of the play is in: its loader goes, once seen long enough, as the page loader's does (it comes in after
    /// <see cref="Services.Motion.Grace"/>, then stays <see cref="Services.Motion.LoaderAtLeast"/>).
    /// </summary>
    private async Task PlayReadAsync(int ask, GamePlay play, DateTime began)
    {
        if (ask != _playAsk) return;
        if (PlayLoading && DateTime.UtcNow - began > Services.Motion.Grace && Services.Motion.Grace + Services.Motion.LoaderAtLeast - (DateTime.UtcNow - began) is var hold && hold > TimeSpan.Zero)
        {
            await Task.Delay(hold);
            if (ask != _playAsk) return;
        }
        _playShown = play.Start;
        PlayLoading = false;
    }

    /// <summary>A play as a mark of the chart.</summary>
    private static RunsPoint PointOf(GamePlay p)
    {
        var (ended, warm) = EndedOf(p);
        return new RunsPoint(p.StartTime, p.EndTime, p.ActiveSec, p.Stats.Fps!.Value, p.Stats.FpsLow, p.Stats.StuttersAnHour, 1, false,
            true, p.Ending == PlayEnd.PowerCut, p.Stats.Gpu, p.Stats.GpuPower, p.Stats.MemAvg, p.Stats.MemMax,
            Stutters: p.Stats.FrameMinutes > 0 ? p.Stats.Stutters : null, GpuMax: p.Stats.GpuMax, Ended: ended, EndedWarm: warm, LongAnHour: p.Stats.LongStuttersAnHour);
    }

    /// <summary>A week of plays as one point: its plays' average and 1% low by time played, and its stutters an hour.</summary>
    /// <param name="to">The range's end: this week's point sits in the middle of its days so far, not past the end.</param>
    private static RunsPoint Week(DateTime monday, List<GamePlay> plays, DateTime to)
    {
        double sec = Math.Max(1, plays.Sum(p => p.ActiveSec));
        double fps = plays.Sum(p => p.Stats.Fps!.Value * p.ActiveSec) / sec;
        var lows = plays.Where(p => p.Stats.FpsLow is not null).ToList();
        double? low = lows.Count == 0 ? null : lows.Sum(p => p.Stats.FpsLow!.Value * p.ActiveSec) / Math.Max(1, lows.Sum(p => p.ActiveSec));
        var framed = plays.Where(p => p.Stats.FrameMinutes > 0).ToList();
        int frameMin = framed.Sum(p => p.Stats.FrameMinutes);
        double? rate = frameMin > 0 ? framed.Sum(p => p.Stats.Stutters ?? 0) * 60.0 / frameMin : null;
        var end = monday.AddDays(7) < to ? monday.AddDays(7) : to;
        return new RunsPoint(monday + (end - monday) / 2, monday.AddDays(7), plays.Sum(p => p.ActiveSec), fps, low, rate, plays.Count, true, true, false,
            plays.Where(p => p.Stats.Gpu is not null).ToList() is { Count: > 0 } warm ? warm.Sum(p => p.Stats.Gpu!.Value * p.ActiveSec) / Math.Max(1, warm.Sum(p => p.ActiveSec)) : null, null,
            Stutters: framed.Count > 0 ? framed.Sum(p => p.Stats.Stutters ?? 0) : null,
            LongAnHour: frameMin > 0 ? framed.Sum(p => p.Stats.LongStutters ?? 0) * 60.0 / frameMin : null);
    }

    /// <summary>Why a game has no frame rate yet, and what to do about it.</summary>
    public string FpsEmpty => _overlay.RtssState switch
    {
        "running" => Lang.T($"No FPS recorded for {GameName} yet. RivaTuner measures a game that starts after it, so its next play will have it."),
        "installing" => Lang.T("No FPS for these plays. RivaTuner is being installed; start the game after it's done."),
        // RigSight records frames itself when its background agent runs as administrator: then RivaTuner missing isn't why
        // there are none, and saying so would send people to install a tool that won't change it (issue #18 user check).
        var state => Services.TryActions.AgentIsAdmin()
            ? Lang.T($"No FPS for these plays. RigSight runs with admin rights, but no frames came through from {GameName}.")
            : state == "stopped" ? Lang.T("No FPS for these plays. RigSight measures it itself with admin rights, or reads it from RivaTuner, which isn't running. Start it before the game.")
            : Lang.T("No FPS for these plays. RigSight measures it itself with admin rights, or reads it from RivaTuner, which isn't installed."),
    };

    /// <summary>The sidebar's "Restart with admin", beside the no-FPS words while the background agent runs without (set by the shell).</summary>
    public System.Windows.Input.ICommand? RestartWithAdmin { get; init; }
    public bool CanRestartAdmin => RestartWithAdmin is not null && _live.AgentWithoutAdmin;
    public bool CanStartRtss => _overlay.CanStartRtss;
    public bool CanInstallRtss => _overlay.CanInstallRtss;
    [RelayCommand] private void StartRtss() => _overlay.StartRtssCommand.Execute(null);
    [RelayCommand] private void InstallRtss() => _overlay.InstallRtssCommand.Execute(null);

    // Can it run better?
    [ObservableProperty] private IReadOnlyList<BetterLine> _better = [];

    /// <summary>Only what happened; with none the card isn't there (approved mock-up, 2026-11-14).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasProblems))] private IReadOnlyList<ProblemTile> _problems = [];
    public bool HasProblems => Problems.Count > 0;
    [ObservableProperty] private IReadOnlyList<HeatRow> _heat = [];
    /// <summary>The game's RAM, the whole PC's and video memory, beside "Heat and power" with as many rows.</summary>
    [ObservableProperty] private IReadOnlyList<HeatRow> _memory = [];
    /// <summary>The game itself: launcher, size, drive, folder, version, when it was played (see <see cref="AboutRows"/>).</summary>
    [ObservableProperty] private IReadOnlyList<HeatRow> _about = [];
    [ObservableProperty] private IReadOnlyList<WeekBar> _weeks = [];
    [ObservableProperty] private string _playedMostOn = "";
    /// <summary>Every play's rows as shown, the opened play's panel among them: changed in place, so opening a play adds one row.</summary>
    public ObservableCollection<PlayRow> Rows { get; } = [];
    public string ProblemsTitle => Lang.T($"Problems in {GameName}");

    /// <summary>Opens a game from another page, by its key (see <see cref="GameEntry.Key"/>) or one of its programs.</summary>
    public async Task OpenKeyAsync(string key, (string Page, string Name)? from = null)
    {
        if (!Ready) { _pendingOpen = key; ComeFrom(from); return; }
        var game = _all.FirstOrDefault(g => g.Key == key)
            ?? _all.FirstOrDefault(g => g.Exes.Contains(key, StringComparer.OrdinalIgnoreCase))
            ?? _all.FirstOrDefault(g => string.Equals(g.ExePath, key, StringComparison.OrdinalIgnoreCase))
            ?? _all.FirstOrDefault(g => string.Equals(g.Name, key, StringComparison.OrdinalIgnoreCase));
        ComeFrom(from);
        if (game is not null) await OpenAsync(game);
    }

    private void ComeFrom((string Page, string Name)? from)
    {
        _returnTo = from?.Page;
        BackText = from is { } f ? Lang.T($"Back to {f.Name}") : Lang.T("Back to library");
    }

    [RelayCommand]
    private Task Open(GameCard card)
    {
        ComeFrom(null);
        return OpenAsync(card.Entry);
    }

    [RelayCommand]
    private Task OpenHero() => HeroGame is { } g ? OpenFromLibraryAsync(g) : Task.CompletedTask;

    [RelayCommand]
    private Task OpenShelf(ShelfRow row) => OpenFromLibraryAsync(row.Entry);

    private Task OpenFromLibraryAsync(GameEntry g)
    {
        ComeFrom(null);
        return OpenAsync(g);
    }

    private async Task OpenAsync(GameEntry entry, bool quiet = false)
    {
        // The page's own refresh of the game that's open changes it in place, with no loader.
        if (quiet) { await ReadAsync(entry, quiet); return; }
        ReadingGame(1);
        try { await ReadAsync(entry, quiet); }
        finally { ReadingGame(-1); }
    }

    private async Task ReadAsync(GameEntry entry, bool quiet)
    {
        if (!quiet) IsOpening = true;
        var story = await _reports.QueryAsync((db, s) => GameHistory.Story(db, entry, s, DateTime.Now)) ?? new GameStory { Entry = entry };
        // Another game: "How it runs" starts again on the last 30 days. A quiet refresh of the same one keeps the range,
        // the view and the play picked (2026-10-27: every refresh put it back on All plays).
        if (!quiet || Opened?.Entry.Key != entry.Key) { (_runsDays, _runsBack, _runsCustom, _play) = (30, 0, null, null); FramesView = false; OpenedFromList = false; }
        _framesSince = await _reports.QueryAsync((db, _) => db.FirstFrameMinute());
        // The first game opened builds its part of the page, which holds the window up: the loader is drawn before that.
        if (!quiet && SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext)
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        Fill(story);
        Opened = story;
        IsOpening = false;
        OnPropertyChanged(nameof(GameName), nameof(GameInstalled), nameof(GameHasFolder), nameof(OpenedLive), nameof(OpenedNotRunning), nameof(ProblemsTitle), nameof(FpsEmpty), nameof(CanStartRtss), nameof(CanInstallRtss), nameof(CanRestartAdmin), nameof(BetterAsk), nameof(NoFpsAsk), nameof(RunsAsk), nameof(SettingsAsk));
        await LoadSettingsAsync(story);
        await ShowRunsAsync();
    }

    /// <summary>How smooth, from every frame: a verdict, then the stutters an hour and the 0.1% low. Empty without frames.</summary>
    internal static (string Verdict, string Detail) SmoothOf(PlayStats all)
    {
        if (all.StuttersAnHour is not double rate) return ("", "");
        string verdict = rate < 3 ? Lang.T("Smooth") : rate < 30 ? Lang.T("Mostly smooth") : Lang.T("It stutters");
        var parts = new List<string> { PerHour(rate) };
        if (all.FpsLow01 is double low) parts.Add(Lang.T($"0.1% low {low:0} fps"));
        return (verdict, string.Join(Environment.NewLine, parts));
    }

    // ── How it's set ────────────────────────────────────────────────────

    /// <summary>Where games keep their settings (this PC's folders; a test's own).</summary>
    internal GameSettings.Places SettingsPlaces { get; set; } = GameSettings.Places.ThisPc();

    /// <summary>The game's own saved settings in plain words (the person's ask, 2026-10-25); empty when none were found.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSettings))] private IReadOnlyList<HeatRow> _settingsRows = [];
    /// <summary>Which file they came from and when the game last saved it.</summary>
    [ObservableProperty] private string _settingsNote = "";
    /// <summary>Every graphics setting named from the game's keys, by group (the person's ask, 2026-10-27; approved mock-up).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSettings), nameof(HasSettingLines))] private IReadOnlyList<SettingLine> _settingLines = [];
    /// <summary>Whether NVIDIA's pick is shown beside them (the NVIDIA App is on this PC and has one for the game).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SettingsAskText), nameof(SettingsAskNote), nameof(PickColumnWidth))] private bool _hasNvidiaPick;
    /// <summary>"NVIDIA's pick for this PC at 2560 × 1440 differs on 2 settings, anti-aliasing and shadow distance."</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSettingsDiff))] private string _settingsDiff = "";
    public bool HasSettings => SettingsRows.Count > 0 || SettingLines.Count > 0;
    public bool HasSettingLines => SettingLines.Count > 0;
    public bool HasSettingsDiff => SettingsDiff.Length > 0;
    public System.Windows.GridLength PickColumnWidth => new(HasNvidiaPick ? 3 : 0, System.Windows.GridUnitType.Star);
    public string SettingsAskText => HasNvidiaPick ? Lang.T("Should I change any of these?") : Lang.T("Compare with recommended settings");
    public string SettingsAskNote => HasNvidiaPick ? Lang.T("NVIDIA's pick is read from the NVIDIA App on this PC.")
        : Lang.T("The AI looks up what guides and players online recommend for your GPU.");
    /// <summary>The question "How it's set" asks: with NVIDIA's pick, whether to change any; without, against what's recommended online.</summary>
    public AiQuestion? SettingsAsk => Opened?.Entry is { } g
        ? new(HasNvidiaPick ? Lang.T($"Should I change any of {g.Name}'s settings?") : Lang.T($"How do {g.Name}'s settings compare with what's recommended for my PC?"), AiPages.Games)
        : null;

    /// <summary>"Ask how to make it run better": the question its AI button asks about the game that's open.</summary>
    public AiQuestion? BetterAsk => Opened?.Entry is { } g ? new(Lang.T($"How can I make {g.Name} run better?"), AiPages.Games) : null;
    /// <summary>No frame rate on record (RivaTuner wasn't running): what it can still say from the rest.</summary>
    public AiQuestion? NoFpsAsk => Opened?.Entry is { } g ? new(Lang.T($"How does {g.Name} run, from what you can see without a frame rate?"), AiPages.Games) : null;
    /// <summary>"Explain this chart", beside How it runs' range: how the game runs and what pulls it down.</summary>
    public AiQuestion? RunsAsk => Opened?.Entry is { } g ? new(Lang.T($"How does {g.Name} run, and what makes it drop when it does?"), AiPages.Games) : null;

    /// <summary>Reads the game's settings off the window's thread, then says them and lets "Can it run better?" use them.</summary>
    private async Task LoadSettingsAsync(GameStory story)
    {
        SettingsRows = [];
        SettingLines = [];
        SettingsNote = "";
        SettingsDiff = "";
        HasNvidiaPick = false;
        var places = SettingsPlaces;
        var read = await Task.Run(() => GameSettings.Read(story.Entry, places));
        if (Opened != story) return;
        SettingsRows = [.. read.Facts.Select(f => new HeatRow(Lang.T(f.Label), Shown(f.Value)))];
        // NVIDIA's column only when it has a pick for one of these settings at least; a column of "Not covered" said
        // nothing (2026-12-17, approved canvas). With the NVIDIA App there and no pick, one line says so.
        bool picks = read.Nvidia is not null && read.Rows.Any(r => r.Recommended is not null);
        HasNvidiaPick = picks;
        NvidiaNone = read.Nvidia is not null && !picks;
        SettingsOpen = false;
        SettingLines = Lines(read, picks);
        SettingsCount = SettingLines.Count(l => !l.IsGroup) is var n && n > 0
            ? read.Files.Select(f => f.Path).FirstOrDefault(f => !f.StartsWith("HKEY_", StringComparison.Ordinal)) is { } file
                ? Lang.T($"All {n} settings in {Path.GetFileName(file)}") : Lang.T($"All {n} settings")
            : "";
        SettingsDiff = DiffSentence(read);
        SettingsNote = SourceNote(read);
        OnPropertyChanged(nameof(SettingsAsk));
        var withFps = story.Plays.Where(p => p.Stats.Fps is not null).ToList();
        Better = BetterLines(story, withFps, read);
    }

    /// <summary>The settings by group, each group under its heading, with NVIDIA's pick when there is one.</summary>
    private static List<SettingLine> Lines(GameSettingsRead read, bool picks)
    {
        var lines = new List<SettingLine>();
        foreach (var group in read.Rows.GroupBy(r => r.Group))
        {
            lines.Add(new(true, Lang.T(group.Key)));
            foreach (var r in group)
                lines.Add(new(false, r.Label, Shown(r.Value), picks && r.Recommended is { } rec ? Shown(rec) : "", picks && r.Differs));
        }
        return lines;
    }

    /// <summary>The NVIDIA App is on this PC and has no pick for any of these settings: one line says so, no column.</summary>
    [ObservableProperty] private bool _nvidiaNone;
    /// <summary>"All 36 settings in video.txt": the button that shows every setting under the main ones.</summary>
    [ObservableProperty] private string _settingsCount = "";
    [ObservableProperty] private bool _settingsOpen;
    [RelayCommand] private void ToggleSettings() => SettingsOpen = !SettingsOpen;

    /// <summary>"NVIDIA's pick for this PC at 2560 × 1440 differs on 2 settings, anti-aliasing and shadow distance." Empty when none do.</summary>
    internal static string DiffSentence(GameSettingsRead read)
    {
        if (read.Nvidia is not { } pick || read.Differing is not { Count: > 0 } diff) return "";
        string names = Wording.JoinAnd(diff.Select(r => GameSettingNames.InSentence(r.Label)));
        string size = pick.Resolution.Replace("x", " × ");
        return diff.Count == 1 ? Lang.T($"NVIDIA's pick for this PC at {size} differs on {names}.")
            : Lang.T($"NVIDIA's pick for this PC at {size} differs on {diff.Count} settings, {names}.");
    }

    /// <summary>Where the settings came from and when the game last saved them: "From config.cfg and its saved preferences in Windows · saved Mon 26 Oct".</summary>
    private static string SourceNote(GameSettingsRead read)
    {
        if (read.Files.Count == 0) return "";
        var where = read.Files.OrderBy(f => f.Path.StartsWith("HKEY_", StringComparison.Ordinal))
            .Select(f => f.Path.StartsWith("HKEY_", StringComparison.Ordinal) ? Lang.T("its saved preferences in Windows") : Path.GetFileName(f.Path)).Distinct().ToList();
        string files = Wording.JoinAnd(where);
        return read.Saved is { } saved && saved > DateTime.MinValue.AddYears(1) ? Lang.T($"From {files} · saved {Day(saved)}") : Lang.T($"From {files}");
    }

    /// <summary>A setting's value in the language shown: "Borderless window", "Mostly Epic", "144 fps".</summary>
    private static string Shown(string value) =>
        value.StartsWith("Mostly ", StringComparison.Ordinal) ? Lang.T($"Mostly {Lang.T(value[7..])}")
        : value.EndsWith(" fps", StringComparison.Ordinal) && int.TryParse(value[..^4], out int n) ? Lang.T($"{n} fps")
        : Lang.T(value);

    [RelayCommand]
    private void Back()
    {
        Opened = null;
        if (_returnTo is { } page) { _returnTo = null; BackText = Lang.T("Back to library"); GoBackTo?.Invoke(page); }
    }

    /// <summary>The sidebar's Games pressed while a game is open: back to the library.</summary>
    public void ShowLibrary()
    {
        Opened = null;
        _returnTo = null;
        BackText = Lang.T("Back to library");
    }

    // A running game is never started again or uninstalled (its buttons are off too).
    [RelayCommand] private void Play(GameEntry? g) { if ((g ?? Opened?.Entry) is { } game && !IsRunning(game)) GameLauncher.Play(game); }
    [RelayCommand] private void PlayHero() { if (HeroGame is { } g && !IsRunning(g)) GameLauncher.Play(g); }
    [RelayCommand] private void OpenFolder(GameEntry? g) { if ((g ?? Opened?.Entry) is { } game) GameLauncher.OpenFolder(game); }
    [RelayCommand] private void Uninstall(GameEntry? g) { if ((g ?? Opened?.Entry) is { } game && !IsRunning(game)) GameLauncher.Uninstall(game); }

    private void Fill(GameStory st)
    {
        var e = st.Entry;
        GameBanner = GamePictures.Picture(e.Installed?.Art.Banner, 1600);
        GameLogo = GamePictures.Picture(e.Installed?.Art.Logo, 720);
        GameIcon = GameBanner is null ? GamePictures.Icon(e.ExePath ?? GamePictures.ProgramIn(e.Installed?.InstallDir)) : null;
        UninstallTip = UninstallThrough(e.Launcher);

        // Over the name, the game itself: its launcher, where it is and how big, its last update. Under it, your playing.
        // Nothing is said in both.
        var eyebrow = new List<string> { LauncherName(e.Launcher).ToUpperInvariant() };
        if (e.Installed?.SizeBytes is long size && size > 0) eyebrow.Add(Lang.T($"{Size(size)} ON THE {DriveOf(e.Installed.InstallDir)} DRIVE"));
        if (st.LastUpdate is { } upd) eyebrow.Add(Lang.T($"UPDATED {Day(upd)}").ToUpperInvariant());
        if (e.Installed?.AddedThrough is { } through) eyebrow.Add(Lang.T($"ADDED THROUGH {LauncherName(through).ToUpperInvariant()}"));
        GameEyebrow = string.Join(" · ", eyebrow.Where(x => x.Length > 0));

        BannerFigures = BannerCells(e, st);
        BannerNote = st.Plays.Count > 0 ? "" : e.Installed?.LastPlayed is { } lp ? LastPlayed(lp) : NotPlayedYet;
        About = AboutRows(e, st);
        _changes = [.. st.Changes.Select(c => c.Change).OrderBy(c => c.Time)];

        // How it runs: every play (each opens), those with a frame rate, those with frame data, and the updates. What's shown is
        // worked out for the range picked (ShowRunsAsync).
        var withFps = st.Plays.Where(p => p.Stats.Fps is not null).ToList();
        _withFps = withFps;
        HasFps = withFps.Count > 0;
        _allPlays = [.. st.Plays];
        _updates = [.. st.Changes.Where(c => c.Change.Kind == ChangeKind.GameUpdated).Select(c => c.Change.Time)];
        if (st.LastUpdate is { } seen && !_updates.Contains(seen)) _updates.Add(seen);
        _framePlays = withFps.Where(p => p.Stats.FrameMinutes > 0).ToList();
        _app = e.AppIds.Count > 0 ? e.AppIds[0] : 0;
        bool wasOnlyPlay = OnlyPlay;
        OnlyPlay = withFps.Count == 1 && _framePlays.Count == 1;
        HasFramePlays = _framePlays.Count > 0 && !OnlyPlay;
        _play = _play is { } was ? _allPlays.FirstOrDefault(p => p.Start == was.Start) : null;
        // A play opened in Every play stays open through a quiet refresh; nothing opens by itself (2026-12-17).
        if (_play is null || !(FramesView && OpenedFromList)) FramesView = false;
        _ = wasOnlyPlay;
        // Opening on the last 30 days, or longer when the game wasn't played in them.
        if (_runsCustom is null && _runsBack == 0 && withFps.Count > 0 && !withFps.Any(p => p.EndTime >= DateTime.Now.AddDays(-_runsDays)))
        {
            if (withFps.Any(p => p.EndTime >= DateTime.Now.AddDays(-365))) _runsDays = 365;
            else _runsCustom = (withFps[0].StartTime.Date, DateTime.Now);
        }
        _allMarks = st.Changes.Where(c => c.Change.IsGraphicsDriver || c.Change.Kind == ChangeKind.GameUpdated)
            .Select(c => new RunsMark(c.Change.Time,
                c.Change.Kind == ChangeKind.GameUpdated ? Lang.T("Game update") : Lang.T($"Driver {c.Change.Now ?? c.Change.Title.Split(' ').LastOrDefault() ?? ""}"),
                c.Change.Shown, Game: c.Change.Kind == ChangeKind.GameUpdated))
            .ToList();
        OnPropertyChanged(nameof(ShowRunsChart), nameof(ChartWait));

        Better = BetterLines(st, withFps);

        // Problems: the game's own, and the PC's that weren't a power cut, only those that happened. Power cuts in grey.
        Problems = ProblemTiles(st);
        CrashLines = [.. st.CrashTimes.OrderDescending().Select(t => new CrashLine(t, CrashAt(st, t)))];
        // What to try under the problems (1.21.0): a game that crashed more than once in the period.
        ProblemsTry = st.Crashes >= 2 ? new TryBlockView(Core.Advice.WhatToTry.GameCrashes(st.Entry.Key,
            st.Entry.Installed is { Launcher: Core.Games.Launcher.Steam } g && g.Key.StartsWith("steam:", StringComparison.Ordinal) ? g.Key["steam:".Length..] : null,
            Lang.T($"{st.Entry.Name} crashed {st.Crashes} times.") )) : null;

        // While you play (2026-12-17, approved canvas): Can it run better, Heat and power and Memory as one card, a column
        // each for the GPU, the CPU and memory, the game's own memory apart from every app's.
        string none = Lang.T("Not recorded");
        GpuTemp = st.Usual is { } uu ? Units.TempShort(uu.Gpu) : st.All.Gpu is double g0 ? Units.TempShort(g0) : "—";
        CpuTemp = st.Usual is { } uc ? Units.TempShort(uc.Cpu) : st.All.Cpu is double c0 ? Units.TempShort(c0) : "—";
        TempWord = st.Usual is not null ? Lang.T("usual while playing") : Lang.T("while playing");
        GameRam = st.All.MemAvg is double avgMem ? Units.Megabytes(avgMem) : "—";
        GpuRows =
        [
            new(Lang.T("Hot spot peak"), st.All.HotMax is double hot ? Units.TempShort(hot) : none, Brush("PurpleBrush")),
            new(Lang.T("Busy"), st.All.GpuLoad is double gl ? Lang.T($"{gl:0}% on average") : none),
            new(Lang.T("Video memory"), GraphicsMemory(st.All)),
        ];
        CpuRows =
        [
            new(Lang.T("Busy"), st.All.CpuLoad is double cl ? Lang.T($"{cl:0}% on average") : none),
            // Without the card's watts the figure is the CPU's alone (an RTX 3050 that gives no power reading, 2026-11-02).
            new(st.All.GpuPower is null ? Lang.T("CPU power") : Lang.T("CPU and GPU power"), st.All.Power is double p ? Lang.T($"{p:0} W on average") : none),
        ];
        MemoryRowsShown =
        [
            new(Lang.T("The game at its peak"), st.All.MemMax is double most ? Units.Megabytes(most) : none, null, Lang.T("The most the game itself held at one time.")),
            new(Lang.T("Every app together"), st.All.RamUsedMax is not double used ? none : st.RamTotalGb is double total ? Lang.T($"up to {used:0.0} of {total:0} GB") : Lang.T($"up to {used:0.0} GB"),
                null, Lang.T("Everything in use on the PC while you played, the game included.")),
        ];
        Heat = [];
        Memory = MemoryRows(st.All, st.RamTotalGb);

        // Play time over the last four weeks
        double top = Math.Max(st.WeekSec.DefaultIfEmpty(0).Max(), 1);
        string[] names = [Lang.T("3 wks ago"), Lang.T("2 wks ago"), Lang.T("Last week"), Lang.T("This week")];
        Weeks = st.WeekSec.Select((s, i) => new WeekBar(names[i], s >= 60 ? Units.Duration(s) : "", Math.Max(2, s / top * 62), i == 3)).ToList();
        // Bars only once two of the four weeks had play: one bar beside three empty ones read as broken (approved canvas).
        ShowWeeks = st.WeekSec.Count(s => s >= 60) >= 2;
        PlayTimeLine = st.Plays.Count == 1 ? Lang.T($"1 play, {Units.Duration(e.ActiveSec)} in all.") : Lang.T($"{st.Plays.Count} plays, {Units.Duration(e.ActiveSec)} in all.");
        PlayedMostOn = st.PlayedMostOn is { } d ? OnDays(d) : "—";
        LongestPlay = st.Longest is { } longest ? Lang.T($"{Units.Duration(longest.ActiveSec)} on {Day(longest.StartTime)}") : "—";

        // Every play, newest first, with the changes between them.
        var rows = new List<PlayRow>();
        for (int i = st.Plays.Count - 1; i >= 0; i--)
        {
            foreach (var c in st.Changes.Where(c => c.After == i && ShownInPlays(c.Change)).Reverse())
                if (!rows.Any(r => r.IsChange && r.Text == ChangeRow(c.Change).Text))
                    rows.Add(ChangeRow(c.Change));
            rows.Add(PlayRowOf(st.Plays[i], st.Usual, st.Entry.Name));
        }
        _plainRows = rows;
        MarkOpenRow();
    }

    /// <summary>
    /// The changes Every play lists between plays (2026-12-17, approved canvas): the game's own update, its graphics driver,
    /// and Windows' own updates. Fans, other drivers (one came "from Windows Update"), memory and apps are the Timeline's.
    /// </summary>
    internal static bool ShownInPlays(SystemChange c) => c.Kind switch
    {
        ChangeKind.GameUpdated or ChangeKind.Windows => true,
        ChangeKind.Driver => c.IsGraphicsDriver,
        ChangeKind.WindowsUpdate => !c.Subject.Contains("driver", StringComparison.OrdinalIgnoreCase) && !c.Title.Contains("driver", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    /// <summary>"Sat 12 Dec, 7:54 PM, about a minute in": a crash's line, how far into its play when one was on.</summary>
    private static string CrashAt(GameStory st, DateTime t)
    {
        string when = $"{Day(t)}, {TimeText.At(t, "h:mm tt")}";
        return st.Plays.FirstOrDefault(p => p.Ending == PlayEnd.Crashed && Math.Abs((p.EndTime - t).TotalMinutes) <= 2) is { } play
            ? play.ActiveSec < 90 ? Lang.T($"{when}, about a minute in") : Lang.T($"{when}, {Units.Duration(play.ActiveSec)} in")
            : when;
    }

    // ── While you play, Play time, Details, Problems (2026-12-17, approved canvas) ──

    [ObservableProperty] private string _gpuTemp = "";
    [ObservableProperty] private string _cpuTemp = "";
    /// <summary>"usual while playing" (the game's own usual), or "while playing" before it has one.</summary>
    [ObservableProperty] private string _tempWord = "";
    [ObservableProperty] private string _gameRam = "";
    [ObservableProperty] private IReadOnlyList<HeatRow> _gpuRows = [];
    [ObservableProperty] private IReadOnlyList<HeatRow> _cpuRows = [];
    [ObservableProperty] private IReadOnlyList<HeatRow> _memoryRowsShown = [];
    [ObservableProperty] private bool _showWeeks;
    [ObservableProperty] private string _playTimeLine = "";
    [ObservableProperty] private string _longestPlay = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasCrashLines))] private IReadOnlyList<CrashLine> _crashLines = [];
    public bool HasCrashLines => CrashLines.Count > 0;

    /// <summary>Opens a crash on the Crashes page (set by the shell).</summary>
    public Action<DateTime>? OpenCrash { get; set; }

    [RelayCommand]
    private void OpenCrashLine(CrashLine? line) { if (line is not null) OpenCrash?.Invoke(line.Time); }

    /// <summary>When frames began to be kept at all (Unix seconds), for why an older play has none; null with none.</summary>
    private long? _framesSince;

    /// <summary>
    /// "Can it run better?": whether a frame cap sets the pace, how smooth it plays (1% low against the average) and
    /// what the graphics card has left. Each line only when there's data for it.
    /// </summary>
    private static List<BetterLine> BetterLines(GameStory st, List<GamePlay> withFps, GameSettingsRead? set = null)
    {
        var lines = new List<BetterLine>();
        double? cap = null;
        if (withFps.Count >= 3)
        {
            double max = withFps.Max(p => p.Stats.Fps!.Value), median = withFps.Select(p => p.Stats.Fps!.Value).OrderBy(x => x).ElementAt(withFps.Count / 2);
            // A GPU that was full most of the time is what kept it flat, not a limit.
            if (median >= max * 0.97 && !(st.GpuFullShare >= 70))
            {
                cap = max;
                // The game's own settings say which it is, when they were read: its frame limit near the flat line, or V-Sync on.
                string? limit = set?.Facts.FirstOrDefault(f => f.Label == GameSettings.FrameLimit)?.Value;
                bool vsync = set?.Facts.Any(f => f.Label == GameSettings.VSync && f.Value == GameSettings.On) == true;
                string say = limit is { } l && l.EndsWith(" fps", StringComparison.Ordinal) && int.TryParse(l[..^4], out int n) && Math.Abs(n - max) <= Math.Max(3, max * 0.05)
                        ? Lang.T($"Flat at {max:0} fps most of the time, because the game's own frame limit of {n} fps sets the pace.")
                    : vsync ? Lang.T($"Flat at {max:0} fps most of the time, because V-Sync is on in the game's settings and sets the pace.")
                    : Lang.T($"Flat at {max:0} fps most of the time, so a frame limit or V-Sync sets the pace.");
                lines.Add(new("", say, Brush("FpsBrush")));
            }
        }
        // From the game's own settings (when they were read): no frame limit and VSync off on a screen it outruns.
        if (cap is null && set is not null && st.All.Fps is double avgFps && GameSettings.ScreenHz() is int hz && avgFps > hz * 0.95
            && set.Facts.Any(f => f.Label == GameSettings.FrameLimit && f.Value == GameSettings.NoLimit)
            && set.Facts.Any(f => f.Label == GameSettings.VSync && f.Value == GameSettings.Off))
            lines.Add(new("\ue7fc", Lang.T($"There's no frame limit and V-Sync is off on a {hz} Hz screen, at {avgFps:0} fps on average. A limit of {hz - 3} fps in its settings would keep frames even and the GPU cooler."), Brush("FpsBrush")));
        // Smoothness from every frame is said once, in "How it runs"; without frames, the lows say it here.
        if (st.All.StuttersAnHour is null && st.All.Fps is double avg && st.All.FpsLow is double low && avg > 0)
        {
            double share = low / avg;
            string say = share >= 0.7 ? Lang.T($"The 1% lows stay at {low:0} fps, close to the {avg:0} average, so it plays smoothly.")
                : share >= 0.5 ? Lang.T($"The 1% lows drop to {low:0} fps against a {avg:0} average, so you may feel the odd stutter.")
                : Lang.T($"The 1% lows fall to {low:0} fps against a {avg:0} average, so it stutters.");
            lines.Add(new("\ue9d9", say, Brush("FpsBrush")));
        }
        if (st.GpuFullShare is double full)
        {
            double busy = st.All.GpuLoad ?? 0;
            string load = full >= 1 ? Lang.T($"was at full load only {full:0}% of the time") : Lang.T("never hit full load");
            string say = full >= 70 ? Lang.T($"The GPU was 95% busy or more in {full:0}% of the minutes you played, so lower settings could give more frames.") + UpscalerHint(set)
                : full >= 30 ? Lang.T($"The GPU was 95% busy or more in {full:0}% of the minutes you played, so in busy scenes it's the limit.")
                : cap is double c ? Lang.T($"Your GPU averaged {busy:0}% busy and {load}, so you can raise the settings and keep {c:0} fps.")
                // The reading only: a frame limit or V-Sync keep a GPU under full load too (2026-12-17, approved canvas).
                : full >= 1 ? Lang.T($"The GPU was at full load only {full:0}% of the time while playing.")
                : Lang.T("The GPU never reached full load while playing.");
            lines.Add(new("", say, Brush("GpuBrush")));
        }
        // NVIDIA's pick for this PC, when the NVIDIA App has one and it differs from how the game is set.
        if (set?.Nvidia is not null && set.Differing is { Count: > 0 } diff)
        {
            string names = Wording.JoinAnd(diff.Select(r => GameSettingNames.InSentence(r.Label)));
            lines.Add(new("", diff.Count == 1 ? Lang.T($"NVIDIA's pick for this PC differs on {names}.") : Lang.T($"NVIDIA's pick for this PC differs on {diff.Count} settings, {names}."), Brush("AccentBrush")));
        }
        if (lines.Count == 0) lines.Add(new("", Lang.T("Not enough recorded yet to say."), Brush("FaintBrush")));
        return lines;
    }

    /// <summary>
    /// With the card the limit: what its upscaler could still give, by the game's own settings ("DLSS is on Balanced;
    /// Performance would add the most."). Empty when the settings don't say.
    /// </summary>
    private static string UpscalerHint(GameSettingsRead? set)
    {
        if (set?.Facts.FirstOrDefault(f => f.Label == GameSettings.Upscaling)?.Value is not { } up) return "";
        if (up == GameSettings.Off) return " " + Lang.T("Turning on DLSS or FSR in its settings could add more.");
        var parts = up.Split(' ', 2);
        if (parts.Length == 2 && !parts[1].Contains("Performance", StringComparison.OrdinalIgnoreCase))
            return " " + Lang.T($"{parts[0]} is on {parts[1]}, and Performance could add more.");
        return "";
    }

    /// <summary>
    /// "Problems in …" as tiles, one for each kind that happened, with its days: shut-offs that weren't a power cut, the
    /// game's crashes, graphics driver resets and freezes in amber, power cuts in grey. Empty when nothing happened.
    /// </summary>
    /// <summary>What to try under the opened game's problems; null unless it crashed more than once.</summary>
    [ObservableProperty] private TryBlockView? _problemsTry;

    internal static List<ProblemTile> ProblemTiles(GameStory st)
    {
        var tiles = new List<ProblemTile>();
        Add("", st.ShutOffs, st.ShutOffs == 1 ? Lang.T("1 sudden shut-off that wasn't a power cut") : Lang.T($"{st.ShutOffs} sudden shut-offs that weren't a power cut"), st.ShutOffTimes);
        // The game itself crashed: Windows recorded it as its own crash (WORDING, "crashed"); each one is a line under it.
        string game = st.Entry.Name;
        Add("", st.Crashes, st.Crashes == 1 ? Lang.T($"{game} crashed once") : Lang.T($"{game} crashed {st.Crashes} times"), st.CrashTimes);
        Add("", st.DriverResets, st.DriverResets == 1 ? Lang.T("1 graphics driver reset") : Lang.T($"{st.DriverResets} graphics driver resets"), st.DriverResetTimes);
        Add("", st.Hangs, st.Hangs == 1 ? Lang.T("1 freeze") : Lang.T($"{st.Hangs} freezes"), st.HangTimes);
        // A play a power cut ended says so on its own row of Every play, in grey: never a problem of the game (2026-12-17).
        return tiles;

        // The count picked out of the whole sentence, wherever the language puts it.
        void Add(string glyph, int n, string text, IEnumerable<DateTime> times, bool grey = false)
        {
            if (n <= 0) return;
            string count = n.ToString(System.Globalization.CultureInfo.CurrentCulture);
            // From the end: a game's name before the count may hold the same digits ("Cyberpunk 2077 crashed 2 times").
            int at = text.LastIndexOf(count, StringComparison.Ordinal);
            tiles.Add(at < 0 ? new(glyph, "", "", text, DaysOf(times), grey) : new(glyph, text[..at], count, text[(at + count.Length)..], DaysOf(times), grey));
        }
    }

    /// <summary>The days something happened: up to three named ("Sat 24 Oct and Mon 9 Nov"), else the last one.</summary>
    private static string DaysOf(IEnumerable<DateTime> times)
    {
        var days = times.Select(t => t.Date).Distinct().Order().ToList();
        if (days.Count == 0) return "";
        if (days.Count <= 3) return Wording.JoinAnd(days.Select(Day));
        string last = Day(days[^1]);
        return Lang.T($"The last one on {last}");
    }

    /// <summary>
    /// "Memory": the game's own RAM on average and at most (Task Manager's measure), all the RAM in use on the PC while it
    /// was in front, and its video memory. Plain figures: none has a usual to compare with, so none is coloured.
    /// </summary>
    internal static List<HeatRow> MemoryRows(PlayStats all, double? ramTotalGb)
    {
        string none = Lang.T("Not recorded");
        string pc = all.RamUsedMax is not double used ? none : ramTotalGb is double total ? Lang.T($"up to {used:0.0} of {total:0} GB") : Lang.T($"up to {used:0.0} GB");
        return
        [
            new(Lang.T("RAM while playing"), all.MemAvg is double avg ? Lang.T($"{Units.Megabytes(avg)} average") : none, null, Lang.T("What the game itself held, on average while it ran.")),
            new(Lang.T("RAM peak"), all.MemMax is double most ? Units.Megabytes(most) : none, null, Lang.T("The most the game itself held at one time.")),
            new(Lang.T("RAM in use, all apps"), pc, null, Lang.T("Everything in use on the PC while you played, the game included.")),
            new(Lang.T("Video memory"), GraphicsMemory(all)),
        ];
    }

    /// <summary>A play's own RAM for Every play: "9.6 GB" and "peak 11.4 GB".</summary>
    internal static (string? Ram, string? Peak) PlayRam(PlayStats s)
    {
        if (s.MemAvg is not double avg) return (null, null);
        if (s.MemMax is not double most) return (Units.Megabytes(avg), null);
        return (Units.Megabytes(avg), Lang.T($"peak {Units.Megabytes(most)}"));
    }

    private static PlayRow ChangeRow(SystemChange c) => new()
    {
        IsChange = true,
        IsGameUpdate = c.Kind == ChangeKind.GameUpdated,
        IsDriver = c.IsGraphicsDriver,
        Glyph = c.Kind switch { ChangeKind.Fans => "", ChangeKind.GameUpdated => "", ChangeKind.WindowsUpdate or ChangeKind.Windows => "", _ => "" },
        Text = c.Kind == ChangeKind.GameUpdated && c.Now is { } v ? $"{c.Shown} ({v})" : c.Shown,
        When = $"{Day(c.Time)}, {TimeText.At(c.Time, "h:mm tt")}",
    };

    private static PlayRow PlayRowOf(GamePlay p, GameUsual? usual, string game)
    {
        string? note = null;
        bool warm = false;
        if (GameHistory.LikeUsual(p, usual))
        {
            double diff = p.Stats.Gpu!.Value - usual!.Gpu;
            string degrees = Units.Degrees(diff);
            if (Math.Abs(diff) >= 4) { note = diff > 0 ? Lang.T($"{degrees} hotter than usual") : Lang.T($"{degrees} cooler than usual"); warm = diff > 0; }
        }
        // Only a play that ended badly says how: amber for a crash or the PC going off, grey for a power cut.
        var (endedIn, endWarm) = EndedOf(p);
        string? ended = p.Ending switch
        {
            PlayEnd.ShutOff => Lang.T("Sudden shut-off"), PlayEnd.BlueScreen => Lang.T("Blue screen"), PlayEnd.DriverReset => Lang.T("Graphics driver reset"),
            PlayEnd.Crashed => Lang.T("Game crashed"), PlayEnd.Hung => Lang.T("Froze"), _ => null,
        };
        return new PlayRow
        {
            Start = p.Start,
            Day = Day(p.StartTime),
            Times = Lang.T($"{p.StartTime:h:mm tt} to {p.EndTime:h:mm tt}"),
            Played = Units.Duration(p.ActiveSec),
            Fps = p.Stats.Fps is double f ? $"{f:0}" : null,
            Low = p.Stats.FpsLow is double l ? Lang.T($"1% low {l:0}") : null,
            Stutters = p.Stats.Stutters switch { null => null, 0 => Lang.T("None"), int n => n.ToString("N0", System.Globalization.CultureInfo.CurrentCulture) },
            StutterRate = p.Stats is { Stutters: > 0, StuttersAnHour: double rate } ? Lang.T($"{Math.Round(rate):N0} an hour") : "",
            LongLine = p.Stats is { Stutters: > 0, LongStutters: int longs } ? Lang.T($"{longs:N0} at 50 ms or more") : "",
            // Amber from a stutter every two minutes on: felt, not a one-off.
            StuttersWarm = p.Stats.StuttersAnHour is >= 30,
            Gpu = p.Stats.Gpu is double g ? Units.TempShort(g) : null,
            GpuPeak = p.Stats.GpuMax is double gm ? Lang.T($"peak {Units.TempShort(gm)}") : null,
            Usual = note,
            UsualWarm = warm,
            Power = p.Stats.GpuPower is double w ? $"{w:0} W" : null,
            Battery = p.Stats is { BatteryFrom: int bf, BatteryTo: int bt } ? Lang.T($"Battery {bf}% to {bt}%") : null,
            Ram = PlayRam(p.Stats).Ram,
            RamPeak = PlayRam(p.Stats).Peak,
            Ended = endedIn,
            EndedWarm = endWarm,
            Ask = endWarm && ended is not null ? new(Lang.T($"Why did my {game} play on {p.StartTime:ddd d MMM} at {p.StartTime:h:mm tt} end ({ended.ToLowerInvariant()})?"), AiPages.Games)
                : p.Stats.StuttersAnHour is >= 30 ? new(Lang.T($"Why did {game} stutter in my play on {p.StartTime:ddd d MMM} at {p.StartTime:h:mm tt}?"), AiPages.Games) : null,
            AskText = endWarm ? Lang.T("Why did it end?") : Lang.T("Why does it stutter?"),
        };
    }

    // ── Words ────────────────────────────────────────────────────────────

    public static string LauncherName(Launcher? l) => l switch
    {
        Launcher.Steam => "Steam",
        Launcher.Epic => "Epic Games",
        Launcher.Riot => "Riot Client",
        Launcher.Gog => "GOG Galaxy",
        Launcher.Ubisoft => "Ubisoft Connect",
        Launcher.Ea => Lang.T("EA app"),
        Launcher.BattleNet => "Battle.net",
        _ => "",
    };

    private static string NotPlayedYet => Lang.T("Not played yet");

    /// <summary>A weekday as a habit, whole for each day ("Saturdays"): another language says it its own way ("los sábados").</summary>
    private static string OnDays(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => Lang.T("Mondays"),
        DayOfWeek.Tuesday => Lang.T("Tuesdays"),
        DayOfWeek.Wednesday => Lang.T("Wednesdays"),
        DayOfWeek.Thursday => Lang.T("Thursdays"),
        DayOfWeek.Friday => Lang.T("Fridays"),
        DayOfWeek.Saturday => Lang.T("Saturdays"),
        _ => Lang.T("Sundays"),
    };

    private static string LastPlayed(DateTime d)
    {
        string day = Day(d);
        return Lang.T($"Last played {day}");
    }

    private static string OnDrive(string drive) => Lang.T($"on the {drive} drive");

    private static string UninstallThrough(Launcher? launcher)
    {
        string who = GameLauncher.Who(launcher);
        return Lang.T($"Uninstall through {who}");
    }

    private static string Size(long? bytes) => bytes is long b && b > 0 ? b >= 1e9 ? $"{b / 1e9:0} GB" : $"{b / 1e6:0} MB" : "";

    /// <summary>
    /// Details (2026-12-17, approved canvas): what the header doesn't say already. Its version, its program and folder,
    /// when it was first played; whether it's installed when no launcher says so.
    /// </summary>
    internal static List<HeatRow> AboutRows(GameEntry e, GameStory st)
    {
        var rows = new List<HeatRow>();
        var inst = e.Installed;
        // A game found from its own program (no launcher lists it) is installed: it has Play (it said "Not any more").
        if (inst is null) rows.Add(new(Lang.C("about", "Installed"), e.OnDisk ? Lang.T("On this PC, no launcher lists it") : Lang.T("Not any more")));
        else if (inst.AddedThrough is { } through)
        {
            string launcher = LauncherName(e.Launcher), also = LauncherName(through);
            rows.Add(new(Lang.T("Launcher"), Lang.T($"{launcher} (also in {also})")));
        }
        if (!string.IsNullOrEmpty(inst?.Version))
        {
            // Steam gives a build number ("build 1234" as the library keeps it): worded here, in the person's language.
            string build = inst.Version.StartsWith("build ", StringComparison.OrdinalIgnoreCase) ? inst.Version[6..] : inst.Version;
            rows.Add(new(Lang.T("Version"), inst.Launcher == Core.Games.Launcher.Steam || build.Length != inst.Version.Length
                ? Lang.T($"Build {build}") : char.ToUpperInvariant(inst.Version[0]) + inst.Version[1..]));
        }
        if (e.ExePath is { } exe) rows.Add(new(Lang.T("Program"), Path.GetFileName(exe)));
        if ((inst?.InstallDir ?? (e.OnDisk ? Path.GetDirectoryName(e.ExePath) : null)) is { Length: > 0 } folder) rows.Add(new(Lang.T("Folder"), folder));
        if (e.FirstPlayed is { } first) rows.Add(new(Lang.T("First played"), Day(first)));
        return rows;
    }

    private static string DriveOf(string dir) => dir.Length >= 2 && dir[1] == ':' ? char.ToUpperInvariant(dir[0]).ToString() : "";

    /// <summary>A day as the page writes it: "Wed 14 Oct" this year, "22 Aug 2025" before.</summary>
    private static string Day(DateTime d) => d.Year == DateTime.Now.Year ? d.ToString("ddd d MMM") : d.ToString("d MMM yyyy");

    private void OnPropertyChanged(params string[] names)
    {
        foreach (var n in names) base.OnPropertyChanged(n); // base: a single name would come back here, round and round
    }
}
