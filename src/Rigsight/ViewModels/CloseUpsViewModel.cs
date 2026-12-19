using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.CloseUps;
using Stretch = Rigsight.Core.CloseUps.Stretch;
using Rigsight.Core.Drivers;
using Rigsight.Core.Protocol;
using Rigsight.Core.Reports;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>A chip of a whole-PC close-up's row: what it counted, and its kind's colour (a theme brush's name).</summary>
public sealed record CloseUpChip(string Text, string Brush);

/// <summary>
/// A saved close-up's card in the list (redesign mock-up 2026-12-10): the game's own art (or a tile), its title and when,
/// the headline in colour with the rest after it, one quiet line under it with a dot, and the bar of where the time went
/// under that. A whole-PC close-up has chips instead of the headline.
/// </summary>
public sealed record CloseUpRow(long StartMs, string Title, string When, ImageSource? Art, bool IsPc,
    string Head, string HeadBrush, string HeadGlyph, string HeadRest, string Sub, string SubDot, IReadOnlyList<CloseUpChip> Chips, IReadOnlyList<double>? Bar)
{
    public bool HasArt => Art is not null;
    public bool ShowTile => Art is null;
    public string TileGlyph => IsPc ? "" : "";
    public string TileBrush => IsPc ? "PurpleBrush" : "CpuBrush";
    public bool HasHead => Chips.Count == 0;
    public bool HasChips => Chips.Count > 0;
    public bool HasGlyph => HeadGlyph.Length > 0;
    public bool HasSub => Sub.Length > 0;
    public bool HasSubDot => SubDot.Length > 0 && SubDot != "hat";
    public bool SubDotHatched => SubDot == "hat";
    public bool HasBar => Bar is not null;
    /// <summary>The row in one sentence (a play's close-up line on Games).</summary>
    public string Said => HasChips ? string.Join(", ", Chips.Select(c => c.Text)) + "." : Sub.Length > 0 ? $"{Head}{HeadRest}. {Sub}." : $"{Head}{HeadRest}.";
}

/// <summary>A figure of the recording card: its icon in its colour, the figure, what it counts; lit for a moment when just marked.</summary>
public sealed record CloseUpLiveTile(string Glyph, string Brush, string Big, string Sub, bool Just = false);

/// <summary>A tile of About this recording: its icon and colour, its name, the figure in its colour, a grey line.</summary>
public sealed record CloseUpTile(string Glyph, string Brush, string Caption, string Big, string BigBrush, string Sub);

/// <summary>A part's row in the first card: its colour, its name, all slow frames (in the part's colour), one, a smooth frame.</summary>
public sealed record CloseUpPartRow(int Part, string Name, string All, string AllBrush, string Average, string Smooth);

/// <summary>A part's line under an opened frame: its colour (a <see cref="TimePart"/>), its name, its share as a bar (0 to 1), its figure.</summary>
public sealed record CloseUpPartLine(int Part, string Name, double Share, string Value);

/// <summary>Where a frame's time on the CPU was: the game's own icon or a glyph in its colour, a name, its share as a bar, its figure.</summary>
public sealed record CloseUpCpuRow(string Glyph, string Brush, ImageSource? Icon, string Name, string Sub, double Share, string Value)
{
    public bool HasIcon => Icon is not null;
    public bool HasSub => Sub.Length > 0;
}

/// <summary>Something seen with a frame or a moment: its kind's icon in its colour, the words, a grey line, the figure.</summary>
public sealed record CloseUpLine(string Glyph, string Brush, string Text, string Value, string Sub = "")
{
    public bool HasSub => Sub.Length > 0;
}

/// <summary>A driver seen inside one of Windows' drivers: its name, its file and maker, its share of the delays as a bar, "7 of 9".</summary>
public sealed record CloseUpInside(string Name, string Sub, double Share, string Count);

/// <summary>One of Windows' drivers with long delays while it recorded, in its area's colour, and whose code was seen inside them.</summary>
public sealed record CloseUpDriverGroup(string Glyph, string Brush, string Name, string File, string Count, string Longest, IReadOnlyList<CloseUpInside> Inside, string Note)
{
    public bool HasNote => Note.Length > 0;
}

/// <summary>
/// The Close-ups page (issue #20; redesign mock-up https://claude.ai/artifact/9xLRo3V8WTYxkRCkdf1gee, approved 2026-12-10):
/// Record (its dot blue, red while recording), each shortcut a button that changes that one, the recording in the same
/// card, the close-ups kept as cards with each game's art in a box of their own, and one opened in place of the list
/// until Back. Recording is the agent's; this page asks for it and reads the reports it saved.
/// </summary>
public sealed partial class CloseUpsViewModel : ObservableObject
{
    private readonly SettingsModel _settings;
    private readonly Action<string, string?> _send;

    public ICommand? RestartWithAdmin { get; init; }
    public Func<bool>? CanRestartAdmin { get; init; }

    public CloseUpsViewModel(SettingsModel settings, Action<string, string?> send)
    {
        _settings = settings;
        _send = send;
        StartShortcut = new CloseUpShortcut(settings, mark: false, ShortcutChanged);
        MarkShortcut = new CloseUpShortcut(settings, mark: true, ShortcutChanged);
        StartShortcut.Opening = () => MarkShortcut.Cancel();
        MarkShortcut.Opening = () => StartShortcut.Cancel();
    }

    /// <summary>The two shortcuts, each changed by a click on it (the user, 2026-12-10).</summary>
    public CloseUpShortcut StartShortcut { get; }
    public CloseUpShortcut MarkShortcut { get; }

    public ObservableCollection<CloseUpRow> Past { get; } = [];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PastCount))] private bool _hasPast;
    [ObservableProperty] private bool _loaded;
    public string PastCount => Past.Count == 1 ? Lang.T("1 kept") : Lang.T($"{Past.Count} kept");

    // ── Recording ──

    [ObservableProperty] private bool _isRecording;
    [ObservableProperty] private bool _isWorking;
    [ObservableProperty] private string _recTitle = "";
    [ObservableProperty] private string _recSub = "";
    [ObservableProperty] private string _clock = "";
    [ObservableProperty] private string _clockOf = "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private IReadOnlyList<CloseUpLiveTile> _recTiles = [];

    /// <summary>Not recording: the Record card (also while working one out, and without admin rights the card below says why).</summary>
    public bool ShowRecordCard => !IsRecording && !NoAdmin;

    /// <summary>The agent hasn't admin rights: the card says so (a standard account can't restart with them).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowRecordCard))] private bool _noAdmin;
    public bool CanAskAdmin => CanRestartAdmin?.Invoke() == true;

    /// <summary>Why the last press of Record didn't start one: "room" (Windows has no room for another recording), "running", "failed".</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasProblem), nameof(ProblemTitle), nameof(ProblemText))] private string? _problem;
    public bool HasProblem => Problem is not null;
    public string ProblemTitle => Problem switch
    {
        "room" => Lang.T("Windows has no room for another recording"),
        "running" => Lang.T("A close-up is already recording"),
        _ => Lang.T("The close-up couldn't start"),
    };
    public string ProblemText => Problem switch
    {
        "room" => Lang.T("Windows allows a few at a time, and other apps are using them all. Close one that records performance and try again."),
        "running" => Lang.T("Stop it first, or wait until it stops by itself."),
        _ => Lang.T("Windows didn't let it start. Try again in a moment."),
    };

    /// <summary>The last key of each shortcut, on the Mark and Stop buttons while recording ("F9", "F10").</summary>
    public string MarkKeyLast => KeyLast(_settings.Current.CloseUps.MarkShortcut);
    public string StopKeyLast => KeyLast(_settings.Current.CloseUps.Shortcut);
    public bool HasMarkKey => MarkKeyLast.Length > 0;
    public bool HasStopKey => StopKeyLast.Length > 0;
    private static string KeyLast(string? key) => key is { Length: > 0 } k ? k.Split('+')[^1] : "";

    private CloseUpState? _state;
    private long _lastSaved;
    private bool _stateSeen;

    partial void OnIsRecordingChanged(bool value) => OnPropertyChanged(nameof(ShowRecordCard));
    partial void OnIsWorkingChanged(bool value) { OnPropertyChanged(nameof(RecordTitle)); OnPropertyChanged(nameof(RecordSub)); }
    partial void OnRecTitleChanged(string value) => OnPropertyChanged(nameof(RecordTitle));
    partial void OnRecSubChanged(string value) => OnPropertyChanged(nameof(RecordSub));
    partial void OnHasPastChanged(bool value) => OnPropertyChanged(nameof(ShowEmpty));
    partial void OnLoadedChanged(bool value) => OnPropertyChanged(nameof(ShowEmpty));

    /// <summary>The Record card's words: what it does, or, while a report is worked out, that.</summary>
    public string RecordTitle => IsWorking ? RecTitle : Lang.T("Record a close-up");
    public string RecordSub => IsWorking ? RecSub : Lang.T("The game in front, or the whole PC when there's none. It stops by itself after 5 minutes.");
    /// <summary>None kept yet: one line under the card.</summary>
    public bool ShowEmpty => Loaded && !HasPast;

    /// <summary>The agent's state (hello, and every second while recording).</summary>
    public void TakeState(CloseUpState? s, bool admin)
    {
        _state = s;
        NoAdmin = !admin;
        IsRecording = s?.Recording == true;
        IsWorking = s?.Working == true && !IsRecording;
        if (s?.Problem is "room" or "running" or "failed") Problem = s.Problem;
        else if (IsRecording) Problem = null;
        if (s is { Recording: true })
        {
            RecTitle = s.Game is { } g ? Lang.T($"Recording {g}") : Lang.T("Recording the whole PC");
            int left = Math.Max(0, s.MaxSeconds - s.Seconds);
            RecSub = s.Game is not null
                ? Lang.T($"It stops by itself in {Units.DurationExact(left)}, or when the game closes. Nothing is worked out until then.")
                : Lang.T($"It stops by itself in {Units.DurationExact(left)}. Nothing is worked out until then.");
            Clock = ClockOf2(s.Seconds);
            ClockOf = Lang.T($"of {ClockOf2(s.MaxSeconds)}");
            Progress = s.MaxSeconds > 0 ? Math.Clamp((double)s.Seconds / s.MaxSeconds, 0, 1) : 0;
            var tiles = new List<CloseUpLiveTile>();
            if (s.Game is not null) tiles.Add(new("", "CpuBrush", s.SlowFrames.ToString("N0"), Lang.T("slow frames so far")));
            tiles.Add(new("", "TextBrush", s.LongDelays.ToString("N0"), Lang.T("long driver delays")));
            bool just = s.LastMarkMs > 0 && TimeUtilMs() - s.LastMarkMs < 4000;
            string marked = s.Marks == 1 ? Lang.T("moment you marked") : Lang.T("moments you marked");
            if (s.LastMarkMs > 0) marked = Lang.T($"{marked}, the last at {TimeText.At(DateTimeOffset.FromUnixTimeMilliseconds(s.LastMarkMs).LocalDateTime, "h:mm:ss tt")}");
            tiles.Add(new("", "SkyBrush", s.Marks.ToString("N0"), marked, just));
            RecTiles = tiles;
        }
        else if (s is { Working: true })
        {
            RecTitle = Lang.T("Working out the close-up");
            RecSub = Lang.T("It takes a few seconds. The recording stays in memory until then, and is dropped after.");
        }
        ApplyShortcuts();
        // The first state only says what was kept before (the list reads that itself); any newer save after it reloads the
        // list. Not "was 0": with nothing ever kept the agent says 0, and the very first close-up then never showed.
        if (s is not null)
        {
            if (!_stateSeen) (_stateSeen, _lastSaved) = (true, s.LastSaved);
            else if (s.LastSaved != 0 && s.LastSaved != _lastSaved)
            {
                _lastSaved = s.LastSaved;
                _ = LoadAsync();
            }
        }
    }

    private static long TimeUtilMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static string ClockOf2(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

    /// <summary>What the agent couldn't register, said on each shortcut.</summary>
    public void ApplyShortcuts()
    {
        StartShortcut.Taken = _state?.ShortcutTaken is { } t && StartShortcut.HasKey ? TakenBy(t) : null;
        MarkShortcut.Taken = _state?.MarkTaken is { } mt && MarkShortcut.HasKey ? TakenBy(mt) : null;
    }

    private void ShortcutChanged()
    {
        ApplyShortcuts();
        OnPropertyChanged(nameof(MarkKeyLast));
        OnPropertyChanged(nameof(StopKeyLast));
        OnPropertyChanged(nameof(HasMarkKey));
        OnPropertyChanged(nameof(HasStopKey));
    }

    public static string TakenBy(string who) => who switch
    {
        "overlay" => Lang.T("the overlay's shortcut uses it"),
        "ask" => Lang.T("the Ask shortcut uses it"),
        "other" => Lang.T("the other close-up shortcut uses it"),
        _ => Lang.T("another program uses it"),
    };

    [RelayCommand]
    private void Record()
    {
        Problem = null;
        Log.Write("closeups", "Record pressed on the page");
        _send("closeup", "start");
    }

    [RelayCommand]
    private void Stop() => _send("closeup", "stop");

    [RelayCommand]
    private void Mark() => _send("closeup", "mark");

    [RelayCommand]
    private void AskAdmin() => RestartWithAdmin?.Execute(null);

    // ── The list ──

    private List<CloseUpReport> _reports = [];

    public async Task LoadAsync()
    {
        var (reports, art) = await Task.Run(() =>
        {
            var all = CloseUpStore.All();
            // Each game's own art, as Games shows it (its launcher's banner); the list of games is read once.
            if (Core.Apps.AppCatalog.InstalledGames.Count == 0 && all.Any(r => r.GamePath is not null))
            {
                try { Core.Apps.AppCatalog.InstalledGames = Core.Games.GameLibrary.Scan(Core.Games.GameSources.ThisPc(withArt: true)); }
                catch (Exception ex) { Log.Write("closeups", $"The games' list couldn't be read for their art: {ex.Message}"); }
            }
            var banners = all.Where(r => r.GamePath is not null).Select(r => r.GamePath!).Distinct(StringComparer.OrdinalIgnoreCase)
                .ToDictionary(p => p, p => Core.Games.GameLibrary.Find(Core.Apps.AppCatalog.InstalledGames, p)?.Art.Banner, StringComparer.OrdinalIgnoreCase);
            return (all, banners);
        });
        _reports = reports;
        _banners = art;
        Past.Clear();
        foreach (var r in reports) Past.Add(RowOf(r, ArtOf(r, 300)));
        HasPast = Past.Count > 0;
        OnPropertyChanged(nameof(PastCount));
        Loaded = true;
        if (Opened is { } o && reports.FirstOrDefault(r => r.StartMs == o.StartMs) is null) Back();
        if (_openWanted is long want)
        {
            _openWanted = null;
            if (reports.FirstOrDefault(r => r.StartMs == want) is { } r) OpenReport(r);
        }
    }

    private Dictionary<string, string?> _banners = [];

    private ImageSource? ArtOf(CloseUpReport r, int width) =>
        r.GamePath is { } p && _banners.TryGetValue(p, out var banner) ? GamePictures.Picture(banner, width) : null;

    private long? _openWanted;

    /// <summary>A notification's click: that close-up opened (its start, Unix ms), once the list is read.</summary>
    public void Show(string? arg)
    {
        if (!long.TryParse(arg, out long start)) { Back(); return; }
        if (_reports.FirstOrDefault(r => r.StartMs == start) is { } r) OpenReport(r);
        else _openWanted = start;
        _ = LoadAsync();
    }

    internal static string WhenOf(long startMs, long endMs)
    {
        var t = DateTimeOffset.FromUnixTimeMilliseconds(startMs).LocalDateTime;
        return $"{HomeCards.DayWord(t.Date, DateTime.Today)}, {TimeText.Time(t)} · {Units.DurationExact((endMs - startMs) / 1000.0)}";
    }

    /// <summary>A close-up's card: the headline in its colour, a quiet line, the bar; chips for the whole PC.</summary>
    internal static CloseUpRow RowOf(CloseUpReport r, ImageSource? art)
    {
        string title = r.Game ?? Lang.T("The whole PC"), when = WhenOf(r.StartMs, r.EndMs);
        CloseUpRow Row(string head, string brush, string glyph, string rest, string sub, string dot, IReadOnlyList<CloseUpChip>? chips = null, IReadOnlyList<double>? bar = null) =>
            new(r.StartMs, title, when, art, !r.IsGame, head, brush, glyph, rest, sub, dot, chips ?? [], bar);
        const string Tick = "", Warn = "";
        switch (r.Outcome)
        {
            case CloseUpOutcome.Failed:
                return Row(Lang.T("Couldn't be worked out"), "WarmBrush", Warn, "", Lang.T("Nothing could be read from what it recorded"), "");
            case CloseUpOutcome.Incomplete:
                return Row(Lang.T("Part of it is missing"), "WarmBrush", Warn, "",
                    r.Events + r.Lost > 0 ? Lang.T($"Windows dropped {100.0 * r.Lost / (r.Events + r.Lost):0.#}% of its events") : Lang.T("Windows dropped some of its events"), "");
            case CloseUpOutcome.NoSlowFrames:
                return Row(Lang.T("No slow frames"), "TextBrush", Tick, "", r.Fps > 0 ? Lang.T($"{r.Fps:0} FPS for most of it") : "", "");
            case CloseUpOutcome.TooFew:
                return Row(r.Slow.Count == 1 ? Lang.T("1 slow frame") : Lang.T($"{r.Slow.Count} slow frames"), "TextBrush", "", "",
                    Lang.T($"Too soon to say. It needs {CloseUpAnalysis.FewestSlow} to compare."), "");
            case CloseUpOutcome.Found or CloseUpOutcome.NotClear:
            {
                string rest = Lang.T($", {Math.Round(r.ExtraTotal):N0} ms longer in all");
                int top = Core.CloseUps.Parts.All.Where(p => p != TimePart.NotKnown).Select(p => (int)p).OrderByDescending(i => r.Extra[i]).First();
                return r.Outcome == CloseUpOutcome.NotClear
                    ? Row(Lang.T($"{r.Slow.Count} slow frames"), "CpuBrush", "", rest, Lang.T($"Not known for {Math.Round(r.Extra[(int)TimePart.NotKnown]):N0} ms of it"), "hat", bar: r.Extra)
                    : Row(Lang.T($"{r.Slow.Count} slow frames"), "CpuBrush", "", rest, MostlyLine((TimePart)top, r.Extra[top]), PartInk.BrushKey((TimePart)top), bar: r.Extra);
            }
            default:
            {
                int sounds = r.Moments.Count(m => m.Kind == MomentKind.SoundLost), marks = r.Moments.Count(m => m.Kind == MomentKind.Marked),
                    delays = r.Moments.Count(m => m.Kind == MomentKind.DriverDelay);
                if (sounds + marks + delays == 0)
                    return Row(Lang.T("Nothing stood out"), "TextBrush", Tick, "", Lang.T("No long driver delays, sound dropouts or marks"), "");
                var chips = new List<CloseUpChip>();
                if (sounds > 0) chips.Add(new(sounds == 1 ? Lang.T("1 sound dropout") : Lang.T($"{sounds} sound dropouts"), "PurpleBrush"));
                if (marks > 0) chips.Add(new(marks == 1 ? Lang.T("1 marked") : Lang.T($"{marks} marked"), "SkyBrush"));
                if (delays > 0) chips.Add(new(delays == 1 ? Lang.T("1 long driver delay") : Lang.T($"{delays} long driver delays"), "TextBrush"));
                // Which driver was busiest at the sound dropouts, said only as seen.
                string sub = "";
                if (sounds > 0 && r.Moments.Where(m => m.Kind == MomentKind.SoundLost).SelectMany(m => m.Seen.Where(x => x.Kind == SeenKind.DriverCall && x.File is not null).Select(x => x.File!).Distinct())
                        .GroupBy(f => f, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).FirstOrDefault() is { } busiest)
                    sub = Lang.T($"{DriverWords.Who(busiest.Key, null)} was busy in {busiest.Count()} of the {sounds} dropouts");
                return Row("", "TextBrush", "", "", sub, "", chips);
            }
        }
    }

    private static string MostlyLine(TimePart part, double ms) => part switch
    {
        TimePart.Cpu => Lang.T($"Mostly the game's own work on the CPU, {Math.Round(ms):N0} ms"),
        TimePart.Gpu => Lang.T($"Mostly waiting for the GPU, {Math.Round(ms):N0} ms"),
        TimePart.Game => Lang.T($"Mostly waiting for other parts of the game, {Math.Round(ms):N0} ms"),
        TimePart.Core => Lang.T($"Mostly waiting for a free core, {Math.Round(ms):N0} ms"),
        TimePart.Drive => Lang.T($"Mostly reading from the drive, {Math.Round(ms):N0} ms"),
        _ => Lang.T($"Mostly a driver on its core, {Math.Round(ms):N0} ms"),
    };

    [RelayCommand]
    private void Open(CloseUpRow row)
    {
        if (_reports.FirstOrDefault(r => r.StartMs == row.StartMs) is { } r) OpenReport(r);
    }

    // ── An opened close-up ──

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsOpen))] private CloseUpOpened? _opened;
    public bool IsOpen => Opened is not null;

    private void OpenReport(CloseUpReport r)
    {
        Log.Write("closeups", $"Opened the close-up of {r.StartMs} ({r.Outcome})");
        Opened = new CloseUpOpened(r, ArtOf(r, 1600), ArtOf(r, 300), r.GamePath is { } p ? GamePictures.Icon(p) : null);
    }

    [RelayCommand]
    private void Back() => Opened = null;

    [RelayCommand]
    private void Remove()
    {
        if (Opened is not { } o) return;
        if (CloseUpStore.Remove(o.StartMs)) Log.Write("closeups", $"Removed the close-up of {o.StartMs}");
        Opened = null;
        _ = LoadAsync();
    }

    [RelayCommand]
    private void RecordAgain()
    {
        Opened = null;
        Record();
    }
}

/// <summary>
/// One close-up shortcut as a button on the Record card (the user, 2026-12-10: a click on the one to change, never a pop-up
/// that starts on the other): its keys and what it does, with a pencil. A click opens its own small pop-up, already
/// listening; Esc or Cancel keeps the keys it had; a key alone isn't taken; a key the overlay, Ask or the other close-up
/// shortcut uses is refused by name; Put back shows once it has changed. What the agent couldn't register is said on it.
/// </summary>
public sealed partial class CloseUpShortcut : ObservableObject
{
    private readonly SettingsModel _settings;
    private readonly bool _mark;
    private readonly Action _changed;

    /// <summary>Called as it opens, so the other one closes.</summary>
    public Action? Opening { get; set; }

    public CloseUpShortcut(SettingsModel settings, bool mark, Action changed)
    {
        _settings = settings;
        _mark = mark;
        _changed = changed;
    }

    /// <summary>What it does, beside its keys.</summary>
    public string Words => _mark ? Lang.T("marks a moment in it") : Lang.T("starts or stops one");
    /// <summary>The pop-up's title, and the button's name for screen readers.</summary>
    public string Title => _mark ? Lang.T("Mark a moment in a close-up") : Lang.T("Start or stop a close-up");
    private string Key => (_mark ? _settings.Current.CloseUps.MarkShortcut : _settings.Current.CloseUps.Shortcut) ?? "";
    private string Default => _mark ? Core.Settings.CloseUpSettings.DefaultMarkShortcut : Core.Settings.CloseUpSettings.DefaultShortcut;
    public bool HasKey => Key.Length > 0;
    /// <summary>Its keys as chips ("Ctrl", "Shift", "F10"); "Off" alone when it has none.</summary>
    public IReadOnlyList<string> Keys => HasKey ? Key.Split('+') : [Lang.T("Off")];
    public bool CanReset => !string.Equals(Key, Default, StringComparison.OrdinalIgnoreCase);
    public string ResetText => Lang.T($"Put back {Default}");

    [ObservableProperty] private bool _isListening;
    /// <summary>Just changed: lit for a moment.</summary>
    [ObservableProperty] private bool _saved;

    /// <summary>How to press one, or why the last press wasn't taken.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasProblem))] private string _problem = "";
    public bool HasProblem => Problem.Length > 0;
    public string Hint => Lang.T($"Hold Ctrl, Alt or Shift and press a key. Esc keeps {(HasKey ? Key : Lang.T("it off"))}.");

    /// <summary>Who has the key, when the agent couldn't register it ("another program uses it").</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Warning), nameof(HasWarning))] private string? _taken;
    public string Warning => Taken is { } who && HasKey ? Lang.T($"It does nothing now, since {who}. Click to pick another.") : "";
    public bool HasWarning => Warning.Length > 0;

    [RelayCommand]
    private void Change()
    {
        if (IsListening) { Cancel(); return; }
        Opening?.Invoke();
        Problem = "";
        Saved = false;
        IsListening = true;
    }

    [RelayCommand]
    public void Cancel()
    {
        IsListening = false;
        Problem = "";
    }

    [RelayCommand]
    private void Reset() => Save(Default);

    /// <summary>Each key pressed while listening (a Windows virtual-key code); modifier-only presses never reach here.</summary>
    public void Record(int virtualKey, Core.Settings.HotkeyModifiers modifiers)
    {
        var hotkey = new Core.Settings.Hotkey(modifiers, virtualKey);
        if (!Core.Settings.Hotkey.IsSupportedKey(virtualKey)) { Problem = Lang.T("That key can't be used. Try a letter, a number or an F-key."); return; }
        if (!hotkey.IsValid) { Problem = Lang.T("Add Ctrl, Alt or Shift, so the shortcut doesn't clash with your games."); return; }
        string text = hotkey.ToString();
        var s = _settings.Current;
        string? other = _mark ? s.CloseUps.Shortcut : s.CloseUps.MarkShortcut;
        if (s.Overlay is { Enabled: true } o && Same(o.Hotkey, text)) { Problem = Lang.T("That's the overlay's shortcut. Pick another."); return; }
        if (s.Ai.Mode != Core.Settings.AiMode.Off && Same(s.Ai.Shortcut, text)) { Problem = Lang.T("That's the Ask shortcut. Pick another."); return; }
        if (Same(other, text)) { Problem = _mark ? Lang.T("That starts or stops a close-up. Pick another.") : Lang.T("That marks a moment. Pick another."); return; }
        Save(text);
    }

    private static bool Same(string? a, string b) => a is { Length: > 0 } && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private async void Save(string key)
    {
        Log.Write("closeups", $"{(_mark ? "Mark" : "Start")} shortcut set to {(key.Length > 0 ? key : "off")}");
        _settings.Update(s => { if (_mark) s.CloseUps.MarkShortcut = key; else s.CloseUps.Shortcut = key; });
        Taken = null;
        Cancel();
        foreach (var n in new[] { nameof(Keys), nameof(HasKey), nameof(CanReset), nameof(Hint), nameof(Warning), nameof(HasWarning) }) OnPropertyChanged(n);
        _changed();
        Saved = true;
        await Task.Delay(1800);
        Saved = false;
    }
}

/// <summary>An opened close-up: every part of the report as the page draws it.</summary>
public sealed partial class CloseUpOpened : ObservableObject
{
    private readonly CloseUpReport _r;

    public long StartMs => _r.StartMs;
    public long EndMs => _r.EndMs;
    public string Title => _r.Game ?? Lang.T("The whole PC");
    public string Sub => Lang.T($"{CloseUpsViewModel.WhenOf(_r.StartMs, _r.EndMs)} recorded");
    public bool IsGame => _r.IsGame && _r.Outcome is not (CloseUpOutcome.Moments or CloseUpOutcome.Quiet);
    public bool IsDesktop => !IsGame;

    /// <summary>The game's banner across the top (Games' own art), and a small copy beside the title; a violet tile for the whole PC.</summary>
    public ImageSource? Banner { get; }
    public ImageSource? Thumb { get; }
    public ImageSource? GameIcon { get; }
    public bool HasBanner => Banner is not null;
    public bool HasThumb => Thumb is not null;
    public bool ShowTile => Thumb is null;
    public string TileGlyph => _r.IsGame ? "" : "";
    public string TileBrush => _r.IsGame ? "CpuBrush" : "PurpleBrush";

    public CloseUpOpened(CloseUpReport r, ImageSource? banner, ImageSource? thumb, ImageSource? icon)
    {
        _r = r;
        Banner = banner;
        Thumb = thumb;
        GameIcon = icon;
        Frames = [.. r.Slow.Select(f => new SlowFrameDot(f.AtMs, f.Ms, f.UsualMs, f.Extra, TimeText.At(DateTimeOffset.FromUnixTimeMilliseconds(f.AtMs).LocalDateTime, "h:mm:ss tt")))];
        PartRows = [.. Core.CloseUps.Parts.All.Select(p => (int)p).Select(i => new CloseUpPartRow(i, Core.CloseUps.Parts.Name((TimePart)i), PartInk.Ms(r.Extra[i]),
            (TimePart)i is TimePart.Game or TimePart.Driver ? "TextBrush" : (TimePart)i == TimePart.NotKnown ? "MutedBrush" : PartInk.BrushKey((TimePart)i),
            PartInk.Ms(r.Slow.Count > 0 ? r.Extra[i] / r.Slow.Count : 0), PartInk.Ms(r.Smooth[i])))];
        Drivers = [.. r.Drivers.Select(GroupOf)];
        Moments = [.. r.Moments.Select(MomentOf)];
        Tiles = AboutTiles(r);
        Chips = IsDesktop ? CloseUpsViewModel.RowOf(r, null).Chips : [];
        if (Frames.Count > 0) SelectedFrame = 0;
        if (Moments.Count > 0) SelectedMoment = 0;
    }

    // ── What it came to ──

    /// <summary>No answer to show (each kind its own card); the frames still open where there are some.</summary>
    public bool IsNoAnswer => _r.Outcome is CloseUpOutcome.NoSlowFrames or CloseUpOutcome.TooFew or CloseUpOutcome.Incomplete or CloseUpOutcome.Failed;
    public bool HasBar => IsGame && _r.Outcome is CloseUpOutcome.Found or CloseUpOutcome.NotClear && _r.ExtraTotal > 0;
    public bool IsNotClear => _r.Outcome == CloseUpOutcome.NotClear;
    public string NoAnswerGlyph => _r.Outcome is CloseUpOutcome.Incomplete or CloseUpOutcome.Failed ? "" : "";
    public string NoAnswerBrush => _r.Outcome is CloseUpOutcome.Incomplete or CloseUpOutcome.Failed ? "WarmBrush" : "MutedBrush";
    public string NoAnswerTitle => _r.Outcome switch
    {
        CloseUpOutcome.NoSlowFrames => Lang.T("No slow frames"),
        CloseUpOutcome.TooFew => Lang.T("Too soon to say"),
        CloseUpOutcome.Incomplete => Lang.T("Part of this recording is missing"),
        _ => Lang.T("This close-up couldn't be worked out"),
    };
    public string NoAnswerText => _r.Outcome switch
    {
        CloseUpOutcome.NoSlowFrames => _r.Fps > 0
            ? Lang.T($"{_r.Game} ran at {_r.Fps:0} FPS for most of it, and no frame was slow enough to count.")
            : Lang.T("No frame was slow enough to count."),
        CloseUpOutcome.TooFew => _r.Slow.Count == 1
            ? Lang.T($"It needs {CloseUpAnalysis.FewestSlow} slow frames to compare with the smooth ones, and there was 1. It can still be opened below.")
            : Lang.T($"It needs {CloseUpAnalysis.FewestSlow} slow frames to compare with the smooth ones, and there were {_r.Slow.Count}. Each can still be opened below."),
        CloseUpOutcome.Incomplete => Lang.T($"Windows dropped {LostShare} of the events while it recorded, so its figures would be wrong. What it has is below."),
        _ => _r.End == CloseUpEnd.Failed ? Lang.T("The recording stopped before anything could be read. Try again.") : Lang.T("Nothing could be read from what it recorded."),
    };
    private string LostShare => _r.Events > 0 ? $"{100.0 * _r.Lost / (_r.Events + _r.Lost):0.#}%" : Lang.T("some");

    /// <summary>The headline in the CPU's blue ("14 slow frames"), and the sentence beside it.</summary>
    public string Headline => _r.Slow.Count == 1 ? Lang.T("1 slow frame") : Lang.T($"{_r.Slow.Count} slow frames");
    public string HeadlineSub => (_r.Slow.Count == 1
            ? Lang.T($"{Math.Round(_r.ExtraTotal):N0} ms longer than usual.")
            : Lang.T($"{Math.Round(_r.ExtraTotal):N0} ms longer than usual in all."))
        + (PausesLine.Length > 0 ? " " + PausesLine : "");
    public IReadOnlyList<double> Extra => _r.Extra;
    public string NotClearText => Lang.T($"Not known for {Math.Round(_r.Extra[(int)TimePart.NotKnown]):N0} of the {Math.Round(_r.ExtraTotal):N0} ms. The game was waiting, and the recording doesn't show for what.");
    public string AllHeader => _r.Slow.Count == 1 ? Lang.T("THE SLOW FRAME") : Lang.T($"ALL {_r.Slow.Count}");
    public IReadOnlyList<CloseUpPartRow> PartRows { get; }
    public string PausesLine => _r.Pauses switch
    {
        0 => "",
        1 => Lang.T("1 pause of 2 seconds or more, most likely loading, is left out."),
        int n => Lang.T($"{n} pauses of 2 seconds or more, most likely loading, are left out."),
    };

    // ── Every slow frame ──

    public IReadOnlyList<SlowFrameDot> Frames { get; }
    public bool HasFrames => Frames.Count > 0;
    public double Usual => _r.UsualMs;
    public IReadOnlyList<double> Smooth => _r.Smooth;

    [ObservableProperty] private int _selectedFrame = -1;
    [ObservableProperty] private string _frameTitle = "";
    [ObservableProperty] private string _frameTook = "";
    [ObservableProperty] private string _frameUsual = "";
    [ObservableProperty] private IReadOnlyList<LaneRow> _frameLanes = [];
    [ObservableProperty] private double _frameFrom;
    [ObservableProperty] private double _frameTo;
    [ObservableProperty] private string _whereHeader = "";
    [ObservableProperty] private IReadOnlyList<CloseUpPartLine> _frameParts = [];
    [ObservableProperty] private string _cpuHeader = "";
    [ObservableProperty] private IReadOnlyList<CloseUpCpuRow> _cpuIn = [];
    [ObservableProperty] private IReadOnlyList<CloseUpLine> _frameSeen = [];

    public bool HasCpuIn => CpuIn.Count > 0;
    public bool HasFrameSeen => FrameSeen.Count > 0;
    partial void OnCpuInChanged(IReadOnlyList<CloseUpCpuRow> value) => OnPropertyChanged(nameof(HasCpuIn));
    partial void OnFrameSeenChanged(IReadOnlyList<CloseUpLine> value) => OnPropertyChanged(nameof(HasFrameSeen));

    partial void OnSelectedFrameChanged(int value)
    {
        if (value < 0 || value >= _r.Slow.Count) return;
        var f = _r.Slow[value];
        FrameTitle = Lang.T($"Slow frame {value + 1} of {_r.Slow.Count}, {TimeText.At(DateTimeOffset.FromUnixTimeMilliseconds(f.AtMs).LocalDateTime, "h:mm:ss tt")}");
        FrameTook = PartInk.Ms(f.Ms);
        FrameUsual = Lang.T($"against a usual {PartInk.Ms(f.UsualMs)}");
        FrameLanes = [.. f.Lanes.Select(LaneOf)];
        FrameFrom = f.FromMs;
        FrameTo = f.ToMs;
        double extra = f.Extra.Sum();
        WhereHeader = Lang.T($"WHERE ITS EXTRA {Math.Round(extra):N0} MS WENT");
        FrameParts = [.. f.Extra.Select((v, i) => (v, i)).Where(t => t.v >= 0.05)
            .OrderBy(t => t.i == (int)TimePart.NotKnown).ThenByDescending(t => t.v)
            .Select(t => new CloseUpPartLine(t.i, Core.CloseUps.Parts.Name((TimePart)t.i), extra > 0 ? t.v / extra : 0, PartInk.Ms(t.v)))];
        double cpu = f.CpuIn.Sum(c => c.Ms);
        CpuHeader = Lang.T($"ITS {Math.Round(cpu):N0} MS ON THE CPU WERE IN");
        CpuIn = [.. f.CpuIn.Take(5).Select(c => CpuRow(c, cpu))];
        FrameSeen = [.. f.Seen.Select(SeenLine).Where(l => l is not null).Select(l => l!)];
    }

    private CloseUpCpuRow CpuRow(CpuIn c, double all)
    {
        var (glyph, brush) = c.Who switch
        {
            CpuWho.Game => ("", "CpuBrush"),
            CpuWho.GraphicsDriver => ("", "GpuBrush"),
            CpuWho.Overlay => ("", "PurpleBrush"),
            CpuWho.AntiCheat => ("", "PinkBrush"),
            CpuWho.Windows => ("", "MutedBrush"),
            CpuWho.Driver => ("", "TextBrush"),
            _ => ("", "MutedBrush"),
        };
        return new CloseUpCpuRow(glyph, brush, c.Who == CpuWho.Game ? GameIcon : null, CpuName(c),
            c.File.Length > 0 && c.Who is not (CpuWho.Game or CpuWho.Windows) ? c.File : "", all > 0 ? c.Ms / all : 0, PartInk.Ms(c.Ms));
    }

    private string CpuName(CpuIn c) => c.Who switch
    {
        CpuWho.Game => Lang.T($"{_r.Game}'s own code"),
        CpuWho.Overlay => c.Name.Length > 0 ? Lang.T($"{c.Name}'s overlay") : Lang.T("An overlay"),
        CpuWho.GraphicsDriver => Lang.T("The graphics driver"),
        CpuWho.AntiCheat => c.Name.Length > 0 ? Lang.T($"Anti-cheat, {c.Name}") : Lang.T("Anti-cheat"),
        CpuWho.Windows => Lang.T("Windows"),
        CpuWho.Driver => c.Name.Length > 0 ? c.Name : Lang.T("A driver"),
        _ => c.Name.Length > 0 ? c.Name : Lang.T("Something not named"),
    };

    internal static CloseUpLine? SeenLine(Seen s) => s.Kind switch
    {
        SeenKind.Compile => new("", "GpuBrush", s.Count == 1 ? Lang.T("DirectX 12 compiled graphics code once") : Lang.T($"DirectX 12 compiled graphics code {s.Count} times"), PartInk.Ms(s.Ms)),
        SeenKind.Read => new("", "PinkBrush", s.Name is { } file ? Lang.T($"A read of {Units.Bytes(s.Bytes)} from {file}") : Lang.T($"A read of {Units.Bytes(s.Bytes)} from the drive"), PartInk.Ms(s.Ms)),
        SeenKind.MemoryBack => new("", "PurpleBrush", s.Count == 1 ? Lang.T($"Memory read back from the drive, {Units.Bytes(s.Bytes)}") : Lang.T($"Memory read back from the drive {s.Count} times, {Units.Bytes(s.Bytes)}"), PartInk.Ms(s.Ms)),
        SeenKind.Trim => new("", "PurpleBrush", Lang.T($"Windows took back {Units.Bytes(s.Bytes)} of the game's memory"), Before(s.BeforeMs)),
        SeenKind.LeftDirect => new("", "GpuBrush", Lang.T("The game left its fast path to the screen"), Before(s.BeforeMs), s.Name ?? ""),
        SeenKind.InputLate => new("", "SkyBrush", Lang.T("Windows was slow to hand the game its input"), PartInk.Ms(s.Ms)),
        SeenKind.GpuLimit => new("", "GpuBrush", Lang.T($"NVIDIA said {GpuLimitWords((Core.Parts.GpuLimits.Limit)s.Count)} held the GPU's clocks back"), ""),
        SeenKind.DriverCall => new(LatencyWords.Icon(s.File ?? "", null), AreaBrush(s.File ?? ""), Lang.T($"{DriverWords.Who(s.File ?? "", null)} kept a core busy"), PartInk.Ms(s.Ms), s.File ?? ""),
        SeenKind.OtherApp => new("", "CpuBrush", Lang.T($"{s.Name} was busy on the CPU"), PartInk.Ms(s.Ms)),
        _ => null,
    };

    private static string Before(double ms) => ms < 1 ? Lang.T("in the frame") : Lang.T($"{ms:0} ms before");

    /// <summary>The limits a close-up recorded, which it keeps already grouped (not NVIDIA's own bits: read as those, the power limit came out as "a limit").</summary>
    internal static string GpuLimitWords(Core.Parts.GpuLimits.Limit l)
    {
        var words = new List<string>();
        if (l.HasFlag(Core.Parts.GpuLimits.Limit.Power)) words.Add(Lang.T("its power limit"));
        if (l.HasFlag(Core.Parts.GpuLimits.Limit.Heat)) words.Add(Lang.T("its temperature limit"));
        if (l.HasFlag(Core.Parts.GpuLimits.Limit.Hardware)) words.Add(Lang.T("a hardware slowdown"));
        if (l.HasFlag(Core.Parts.GpuLimits.Limit.Brake)) words.Add(Lang.T("a power brake"));
        return words.Count == 0 ? Lang.T("a limit") : Wording.JoinAnd(words);
    }

    /// <summary>A Windows driver's colour by its area (graphics cyan, network sky, drives pink, the rest violet): the same in every card.</summary>
    internal static string AreaBrush(string file) => DriverWords.AreaOf(file, null) switch
    {
        DriverArea.Graphics => "GpuBrush",
        DriverArea.Network => "SkyBrush",
        DriverArea.Storage => "PinkBrush",
        DriverArea.Sound => "PurpleBrush",
        DriverArea.Usb or DriverArea.Framework or DriverArea.Input or DriverArea.Bluetooth => "PurpleBrush",
        _ => "CpuBrush",
    };

    internal LaneRow LaneOf(Lane l) => new(l.Kind switch
    {
        LaneKind.Game => Lang.T("The game"),
        LaneKind.Drive => Lang.T("Drive"),
        LaneKind.Drivers => Lang.T("Drivers"),
        LaneKind.OtherApps => Lang.T("Other apps"),
        _ => Lang.T("Sound"),
    }, [.. l.Stretches.Select(s => s with { Name = StretchName(l.Kind, s) })], l.Kind);

    private static string? StretchName(LaneKind kind, Stretch s) => kind switch
    {
        LaneKind.Drivers when s.Name is { Length: > 0 } file => DriverWords.Who(file, null),
        LaneKind.Sound => s.Name is { Length: > 0 } n ? Lang.T($"Sound lost, {n}") : Lang.T("Sound lost"),
        _ => s.Name,
    };

    // ── Drivers ──

    public IReadOnlyList<CloseUpDriverGroup> Drivers { get; }
    public bool HasDrivers => Drivers.Count > 0;

    private static CloseUpDriverGroup GroupOf(WindowsDriverSeen d)
    {
        var inside = d.Inside.Select(i => new CloseUpInside(i.Name ?? i.File, i.Maker is { Length: > 0 } m ? (i.Name is null ? m : $"{i.File}, {m}") : i.Name is null ? "" : i.File,
            d.Delays > 0 ? (double)i.Delays / d.Delays : 0, Lang.T($"{i.Delays} of {d.Delays}"))).ToList();
        string note = d.Inside.Count == 0 ? (d.Delays == 1 ? Lang.T("Only Windows' own code was seen in it.") : Lang.T($"Only Windows' own code was seen in all {d.Delays}."))
            : string.Join(" ", new[]
            {
                d.Both > 0 ? Lang.T($"More than one was seen in {d.Both} of the {d.Delays}.") : "",
                d.OnlyWindows > 0 ? Lang.T($"Only Windows' own code in {d.OnlyWindows} of the {d.Delays}.") : "",
                d.Nothing > 0 ? Lang.T($"Nothing was seen in {d.Nothing}, as they were too short to catch.") : "",
            }.Where(s => s.Length > 0));
        return new(LatencyWords.Icon(d.File, null), AreaBrush(d.File), DriverWords.Who(d.File, null), d.File, d.Delays.ToString("N0"),
            Lang.T($"delays, longest {LatencyWords.Number(d.LongestUs)} ms"), inside, note);
    }

    // ── Moments (a recording without a game; marks and sound dropouts in a game's) ──

    public IReadOnlyList<MomentDot> Moments { get; }
    public IReadOnlyList<CloseUpChip> Chips { get; }
    public bool HasChips => Chips.Count > 0;
    public bool HasMoments => Moments.Count > 0;
    public bool ShowMoments => HasMoments;
    public string MomentsHeader => IsGame
        ? (Moments.Count == 1 ? Lang.T("1 moment marked or with sound lost") : Lang.T($"{Moments.Count} moments marked or with sound lost"))
        : Moments.Count == 1 ? Lang.T("1 moment") : Lang.T($"{Moments.Count} moments");
    public bool IsQuiet => _r.Outcome == CloseUpOutcome.Quiet;

    [ObservableProperty] private int _selectedMoment = -1;
    [ObservableProperty] private string _momentTitle = "";
    [ObservableProperty] private string _momentSub = "";
    [ObservableProperty] private string _momentGlyph = "";
    [ObservableProperty] private string _momentBrush = "TextBrush";
    [ObservableProperty] private IReadOnlyList<LaneRow> _momentLanes = [];
    [ObservableProperty] private double _momentFrom;
    [ObservableProperty] private double _momentTo;
    /// <summary>The opened moment's colour, for its edges on the lanes.</summary>
    [ObservableProperty] private Brush? _momentLineInk;
    [ObservableProperty] private IReadOnlyList<CloseUpLine> _momentSeen = [];
    [ObservableProperty] private string _momentNote = "";

    public bool HasMomentSeen => MomentSeen.Count > 0;
    partial void OnMomentSeenChanged(IReadOnlyList<CloseUpLine> value) => OnPropertyChanged(nameof(HasMomentSeen));

    private MomentDot MomentOf(Moment m)
    {
        var at = DateTimeOffset.FromUnixTimeMilliseconds(m.AtMs).LocalDateTime;
        var (title, big, word) = MomentWords(m);
        return new MomentDot(m.AtMs, MomentInk(m.Kind), title, TimeText.At(at, "h:mm:ss tt"), big, word);
    }

    private static string MomentKey(MomentKind k) => k switch
    {
        MomentKind.SoundLost => "PurpleBrush",
        MomentKind.Marked => "SkyBrush",
        _ => "TextBrush",
    };

    private static Brush MomentInk(MomentKind k) => (System.Windows.Application.Current?.TryFindResource(MomentKey(k)) as Brush) ?? Brushes.Gray;

    private static (string Title, string Big, string Word) MomentWords(Moment m) => m.Kind switch
    {
        MomentKind.SoundLost => (Lang.T("Sound dropout"), PartInk.Ms(m.Ms), m.Name is { Length: > 0 } dev ? Lang.T($"of sound lost on {dev}") : Lang.T("of sound lost")),
        MomentKind.Marked => (Lang.T("Marked by you"), "", ""),
        _ => (Lang.T("Long driver delay"), PartInk.Ms(m.Ms), DriverWords.Who(m.File ?? "", null)),
    };

    partial void OnSelectedMomentChanged(int value)
    {
        if (value < 0 || value >= _r.Moments.Count) return;
        var m = _r.Moments[value];
        var (_, big, word) = MomentWords(m);
        string at = TimeText.At(DateTimeOffset.FromUnixTimeMilliseconds(m.AtMs).LocalDateTime, "h:mm:ss tt");
        MomentTitle = m.Kind switch
        {
            MomentKind.SoundLost => Lang.T($"Sound dropout at {at}"),
            MomentKind.Marked => Lang.T($"Marked by you at {at}"),
            _ => Lang.T($"Long driver delay at {at}"),
        };
        MomentGlyph = m.Kind switch { MomentKind.SoundLost => "", MomentKind.Marked => "", _ => LatencyWords.Icon(m.File ?? "", null) };
        MomentBrush = m.Kind == MomentKind.DriverDelay ? AreaBrush(m.File ?? "") : MomentKey(m.Kind);
        MomentSub = big.Length > 0 ? $"{big} {word}" : Lang.T("The moment you pressed the shortcut");
        MomentLanes = [.. m.Lanes.Select(LaneOf)];
        MomentFrom = m.FromMs;
        MomentTo = m.ToMs;
        MomentLineInk = MomentInk(m.Kind);
        MomentSeen = [.. m.Seen.Select(SeenLine).Where(l => l is not null).Select(l => l!)];
        MomentNote = MomentSeen.Count > 0 ? Lang.T("Seen at the same time, which isn't proof that it caused it.") : Lang.T("Nothing else stood out in the 300 ms around it.");
    }

    // ── About this recording ──

    public IReadOnlyList<CloseUpTile> Tiles { get; }

    private static IReadOnlyList<CloseUpTile> AboutTiles(CloseUpReport r)
    {
        var tiles = new List<CloseUpTile>
        {
            new("", "CpuBrush", Lang.T("Its own cost"), Lang.T($"{r.CostCpuPct:0.0}% CPU"), "CpuBrush",
                r.CostMemoryMb > 0 ? Lang.T($"and {r.CostMemoryMb:N0} MB of memory") : Lang.T("measured while it ran")),
        };
        if (r.IsGame && r.Fps > 0)
            tiles.Add(new("", "GpuBrush", Lang.T("Frame rate"), $"{r.Fps:0} FPS", "GpuBrush",
                r.FpsBefore > 0 ? Lang.T($"{r.FpsBefore:0} FPS in the 5 minutes before") : Lang.T("while it recorded")));
        else if (!r.IsGame)
            tiles.Add(new("", "PurpleBrush", Lang.T("Moments"), r.Moments.Count.ToString("N0"), "PurpleBrush", Lang.T($"kept from {Units.DurationExact(r.DurationSec)}")));
        long all = r.Events + r.Lost;
        bool lost = r.Lost > 0;
        tiles.Add(new(lost ? "" : "", lost ? "WarmBrush" : "MutedBrush", Lang.T("Events lost"), lost ? r.Lost.ToString("N0") : Lang.T("None"),
            lost ? "WarmBrush" : "TextBrush", Lang.T($"of {Many(all)}")));
        tiles.Add(new("", "MutedBrush", Lang.T("Not recorded"), r.Missing.Count == 0 ? Lang.T("Firmware pauses") : MissingWord(r.Missing[0]), "MutedBrush",
            r.Missing.Count == 0 ? (r.IsGame ? Lang.T("and the game's server") : Lang.T("which happen below Windows")) : r.Missing.Count > 1 ? Lang.T($"and {r.Missing.Count - 1} more") : Lang.T("Windows didn't allow it")));
        return tiles;
    }

    private static string Many(long n) => n >= 1_000_000 ? Lang.T($"{n / 1e6:0.0} million") : n.ToString("N0");

    private static string MissingWord(CloseUpMissing m) => m switch
    {
        CloseUpMissing.Switches => Lang.T("What the game waited for"),
        CloseUpMissing.Samples => Lang.T("Drivers inside delays"),
        CloseUpMissing.Drive => Lang.T("Drive reads"),
        CloseUpMissing.Compiles => Lang.T("DirectX 12 compiling"),
        CloseUpMissing.Memory => Lang.T("Memory taken back"),
        CloseUpMissing.Flips => Lang.T("The fast path to the screen"),
        CloseUpMissing.Input => Lang.T("Input delays"),
        _ => Lang.T("The game's frames"),
    };

    public string AboutNote => Lang.T("The recording stayed in memory and was dropped once this report was made. Only the report is kept, on this PC.");
}
