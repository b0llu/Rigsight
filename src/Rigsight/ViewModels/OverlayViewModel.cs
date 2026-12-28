using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;
using Rigsight.Core.Settings;
using Rigsight.Models;
using Rigsight.Services;
using Rigsight.TaskbarDrawing;

namespace Rigsight.ViewModels;

/// <summary>One reading the overlay can show, as an on/off chip.</summary>
public sealed partial class OverlayMetricOption(OverlayMetric metric, string label, SettingsModel settings) : ObservableObject
{
    public string Label { get; } = label;

    public bool IsOn
    {
        get => settings.Current.Overlay.Metrics.Contains(metric);
        set => settings.Update(s =>
        {
            var list = s.Overlay.Metrics;
            list.Remove(metric);
            if (value) list.Add(metric);
            list.Sort();
        });
    }

    public void Refresh() => OnPropertyChanged(nameof(IsOn));
}

public sealed record OverlayMetricGroup(string Title, IReadOnlyList<OverlayMetricOption> Options);

/// <summary>One of the overlay's fonts in its list: its name, and sample readings drawn in it.</summary>
public sealed record OverlayFontChoice(string Name)
{
    public FontFamily Family { get; } = new(Name);

    /// <summary>A frame rate, a frame time and a temperature, as the overlay shows them.</summary>
    public string Sample => "56  9.9 ms  65°";

    /// <summary>Its name: what the closed list shows.</summary>
    public override string ToString() => Name;
}

/// <summary>One of the user's sensors on the overlay: what it is, and the short name shown for it.</summary>
public sealed partial class OverlaySensorRow(string id, string name, string hardware, bool found, SettingsModel settings) : ObservableObject
{
    public string Id { get; } = id;
    /// <summary>The sensor's own name (or the one given on All sensors): shown when no short name is set.</summary>
    public string Name { get; } = name;
    public string Hardware { get; } = found ? hardware : Lang.T("Not found on this PC right now");
    public bool Found { get; } = found;

    /// <summary>The short name on the overlay; empty uses <see cref="Name"/>.</summary>
    public string Label
    {
        get => settings.Current.Overlay.Sensors.FirstOrDefault(s => s.Id == Id)?.Label ?? "";
        set
        {
            var label = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            settings.Update(s =>
            {
                if (s.Overlay.Sensors.FirstOrDefault(x => x.Id == Id) is { } x) x.Label = label;
            });
            OnPropertyChanged();
        }
    }
}

/// <summary>The Overlay page: the shortcut, what the overlay shows, and how it looks.</summary>
public sealed partial class OverlayViewModel : ObservableObject
{
    private readonly SettingsModel _settings;
    private readonly AgentClient _client;

    public OverlayViewModel(SettingsModel settings, AgentClient client, LiveData live, ReportService? reports = null)
    {
        _settings = settings;
        _client = client;
        _live = live;
        _reports = reports;
        _picture = new LivePicture(Draw);
        // The tray menu can switch the overlay on or off while the page is open; the agent notes the screen a game is on.
        settings.Changed += () =>
        {
            OnPropertyChanged(nameof(Enabled));
            OnPropertyChanged(nameof(Intro));
            OnPropertyChanged(nameof(ShowsFrameTime));
            OnPropertyChanged(nameof(ShowRtssOwnStatsNote));
            OnPropertyChanged(nameof(ShowRtssOffGames));
            OnPropertyChanged(nameof(ShowRtssOsdOff));
            UpdateRtssNotice();
            // A chip, a setting, a name: the picture has it at once (only while it's on screen: drawn anew as it comes back).
            if (Shown) DrawNow(glide: false);
            if (Config.GameScreen != _gameScreen) { _gameScreen = Config.GameScreen; if (HasScreens) LoadScreens(); }
        };
        OverlayMetricOption O(OverlayMetric m, string label) => new(m, label, settings);
        Groups =
        [
            new(Lang.T("GAME"), [O(OverlayMetric.Fps, Lang.T("Frame rate (FPS)")), O(OverlayMetric.FrameTime, Lang.T("Frame time")), O(OverlayMetric.OnePercentLow, Lang.T("1% low"))]),
            new("CPU", [O(OverlayMetric.CpuTemp, Lang.T("Temperature")), O(OverlayMetric.CpuLoad, Lang.T("Load")), O(OverlayMetric.CpuClock, Lang.T("Clock speed")), O(OverlayMetric.CpuPower, Lang.T("Power"))]),
            new("GPU", [O(OverlayMetric.GpuTemp, Lang.T("Temperature")), O(OverlayMetric.GpuHotSpot, Lang.T("Hot spot")), O(OverlayMetric.GpuLoad, Lang.T("Load")),
                        O(OverlayMetric.GpuClock, Lang.T("Clock speed")), O(OverlayMetric.GpuPower, Lang.T("Power")), O(OverlayMetric.GpuMemory, Lang.T("Video memory"))]),
            new(Lang.T("MEMORY"), [O(OverlayMetric.Ram, Lang.T("RAM in use"))]),
            new(Lang.T("OTHER"), [O(OverlayMetric.Session, Lang.T("App and time on it")), O(OverlayMetric.Clock, Lang.T("Time of day"))]),
        ];
    }

    private readonly LiveData _live;
    private readonly ReportService? _reports;

    private OverlaySettings Config => _settings.Current.Overlay;

    // ── The user's own sensors ──

    /// <summary>Every sensor on this PC, for the picker.</summary>
    public IReadOnlyList<SensorItem> AllSensors => _live.PickableSensors;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddSensorCommand))]
    private SensorItem? _sensorToAdd;

    public ObservableCollection<OverlaySensorRow> Sensors { get; } = [];

    public int MaxSensors => OverlaySettings.MaxSensors;
    public bool HasSensors => Sensors.Count > 0;
    public bool CanAddMoreSensors => Sensors.Count < OverlaySettings.MaxSensors;
    public string SensorsCount => Lang.T($"{Sensors.Count} of {OverlaySettings.MaxSensors}");

    private bool CanAddSensor() => SensorToAdd is not null && CanAddMoreSensors && Sensors.All(r => r.Id != SensorToAdd.Id);

    [RelayCommand(CanExecute = nameof(CanAddSensor))]
    private void AddSensor()
    {
        if (SensorToAdd is not { } sensor) return;
        _settings.Update(s =>
        {
            if (s.Overlay.Sensors.Count < OverlaySettings.MaxSensors && s.Overlay.Sensors.All(x => x.Id != sensor.Id))
                s.Overlay.Sensors.Add(new OverlaySensor { Id = sensor.Id });
        });
        SensorToAdd = null;
        LoadSensors();
    }

    [RelayCommand]
    private void RemoveSensor(OverlaySensorRow row)
    {
        _settings.Update(s => s.Overlay.Sensors.RemoveAll(x => x.Id == row.Id));
        LoadSensors();
    }

    [RelayCommand]
    private void MoveSensorUp(OverlaySensorRow row) => MoveSensor(row, -1);

    [RelayCommand]
    private void MoveSensorDown(OverlaySensorRow row) => MoveSensor(row, 1);

    private void MoveSensor(OverlaySensorRow row, int by)
    {
        _settings.Update(s =>
        {
            var list = s.Overlay.Sensors;
            int i = list.FindIndex(x => x.Id == row.Id), j = i + by;
            if (i < 0 || j < 0 || j >= list.Count) return;
            (list[i], list[j]) = (list[j], list[i]);
        });
        LoadSensors();
    }

    /// <summary>Rebuilds the list from settings (only when it changed, so a name being typed isn't disturbed).</summary>
    public void LoadSensors()
    {
        var wanted = Config.Sensors;
        // Sensor identifiers aren't always unique (NVIDIA can list one twice): the first one wins.
        var names = new Dictionary<string, SensorItem>();
        foreach (var item in _live.AllSensors) names.TryAdd(item.Id, item);
        bool same = wanted.Count == Sensors.Count && wanted.Select(x => x.Id).SequenceEqual(Sensors.Select(r => r.Id))
                    && Sensors.All(r => r.Found == names.ContainsKey(r.Id));
        if (!same)
        {
            Sensors.Clear();
            foreach (var x in wanted)
            {
                bool found = names.TryGetValue(x.Id, out var item);
                Sensors.Add(new OverlaySensorRow(x.Id, item?.DisplayName ?? x.Label ?? TrayParts.DeviceName(x.Id) ?? x.Id, item?.HardwareShown ?? "", found, _settings));
            }
        }
        OnPropertyChanged(nameof(HasSensors));
        OnPropertyChanged(nameof(CanAddMoreSensors));
        OnPropertyChanged(nameof(SensorsCount));
        OnPropertyChanged(nameof(AllSensors));
        AddSensorCommand.NotifyCanExecuteChanged();
    }

    private void Change(Action<OverlaySettings> change, string property)
    {
        _settings.Update(s => change(s.Overlay));
        OnPropertyChanged(property);
        if (property == nameof(Hotkey))
        {
            OnPropertyChanged(nameof(HotkeyParts));
            OnPropertyChanged(nameof(HotkeyChanged));
        }
    }

    public IReadOnlyList<OverlayMetricGroup> Groups { get; }

    public bool Enabled
    {
        get => Config.Enabled;
        set { Change(c => c.Enabled = value, nameof(Enabled)); OnPropertyChanged(nameof(Intro)); }
    }

    public string Hotkey => Config.Hotkey;

    /// <summary>A piece of the shortcut as the card draws it: a key (in a key cap) or the "+" between two.</summary>
    public sealed record HotkeyPart(string Text, bool IsKey);

    /// <summary>The shortcut's keys with "+" between them ("Alt", "+", "Shift", "+", "O"), each key in a key cap on the card.</summary>
    public IReadOnlyList<HotkeyPart> HotkeyParts =>
        [.. Hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany((key, i) => i == 0 ? new[] { new HotkeyPart(key, true) } : [new HotkeyPart("+", false), new HotkeyPart(key, true)])];

    /// <summary>Changed from Alt+Shift+O: only then is Reset offered.</summary>
    public bool HotkeyChanged => !string.Equals(Hotkey, OverlaySettings.DefaultHotkey, StringComparison.OrdinalIgnoreCase);

    // Off (the switch by the title) is the overlay off, hidden and its shortcut doing nothing, so this says what it does when on.
    public string Intro => Lang.T($"Press {Hotkey} in any game to show or hide a small readout on the screen. It never takes focus, and clicks pass straight through it.");

    /// <summary>Where the overlay goes (see <see cref="OverlayPlacement"/>): set by dragging it on the Overlay page's picture of the screen.</summary>
    public Controls.OverlaySpot Spot
    {
        get => new(OverlayPlacement.AnchorOf(Config), Config.OffsetX, Config.OffsetY);
        set
        {
            Change(c => (c.Anchor, c.OffsetX, c.OffsetY) = (value.Anchor, value.X, value.Y), nameof(Spot));
            OnPropertyChanged(nameof(HangsOffLeftOrTop));
            OnPropertyChanged(nameof(IsOffScreen));
            OnPropertyChanged(nameof(PreviewHorizontal));
            OnPropertyChanged(nameof(PreviewVertical));
        }
    }

    /// <summary>Whether dragging the overlay snaps it to the edges and centre (off: placed freely, to the pixel).</summary>
    public bool SnapPosition
    {
        get => Config.SnapPosition;
        set
        {
            Change(c => c.SnapPosition = value, nameof(SnapPosition));
            OnPropertyChanged(nameof(HangsOffLeftOrTop));
            OnPropertyChanged(nameof(IsOffScreen));
        }
    }

    /// <summary>Back to where it starts out: the top-left corner.</summary>
    [RelayCommand]
    private void ResetPosition() => Spot = new Controls.OverlaySpot(0, 0, 0);

    /// <summary>Placed freely right off the main screen: the page says so, next to the reset.</summary>
    public bool IsOffScreen
    {
        get
        {
            var (x, y, w, h) = TopLeftAndSize();
            return x + w <= 0 || y + h <= 0 || x >= System.Windows.SystemParameters.PrimaryScreenWidth || y >= System.Windows.SystemParameters.PrimaryScreenHeight;
        }
    }

    /// <summary>
    /// The overlay's top-left on the main screen and its size (its picture's; while it would show nothing, the size the
    /// Position picture assumes, see OverlayScreen).
    /// </summary>
    private (double X, double Y, double W, double H) TopLeftAndSize()
    {
        var size = !PreviewSize.IsEmpty
            ? (W: PreviewSize.Width * Config.Scale, H: PreviewSize.Height * Config.Scale) : (W: 220 * Config.Scale, H: 110 * Config.Scale);
        var spot = Spot;
        var (x, y) = OverlayPlacement.Place(spot.Anchor, spot.X, spot.Y, System.Windows.SystemParameters.PrimaryScreenWidth,
            System.Windows.SystemParameters.PrimaryScreenHeight, size.W, size.H, Controls.OverlayScreen.Gap, keepOnScreen: Config.SnapPosition);
        return (x, y, size.W, size.H);
    }

    /// <summary>
    /// Pushed past the left or top edge: RivaTuner (games it draws in) can't draw there and keeps it at the edge. The
    /// overlay's size is its picture's on the main screen.
    /// </summary>
    public bool HangsOffLeftOrTop
    {
        get
        {
            var (x, y, _, _) = TopLeftAndSize();
            return x < -0.5 || y < -0.5;
        }
    }
    public string Layout { get => Config.Layout.ToString(); set => Change(c => c.Layout = Enum.Parse<OverlayLayout>(value), nameof(Layout)); }
    public double BackgroundPercent { get => Math.Round(Config.BackgroundOpacity * 100); set => Change(c => c.BackgroundOpacity = value / 100, nameof(BackgroundPercent)); }
    public double ContentPercent { get => Math.Round(Config.ContentOpacity * 100); set => Change(c => c.ContentOpacity = value / 100, nameof(ContentPercent)); }
    public string Colors { get => Config.Grayscale ? "Grayscale" : "Color"; set => Change(c => c.Grayscale = value == "Grayscale", nameof(Colors)); }

    // ── Font and frame time graph (issue #21, approved mock-up GYpLwj5KFbUz8PiorWviyQ) ──

    /// <summary>
    /// The overlay's fonts that are on this PC (Cascadia Mono isn't on every Windows 10), each shown with sample readings in
    /// it; Segoe UI always. A saved one that's missing is drawn in Segoe UI, and shows as it.
    /// </summary>
    public IReadOnlyList<OverlayFontChoice> Fonts { get; } =
        [.. OverlaySettings.Fonts.Where(f => f == OverlaySettings.DefaultFont || WidgetRenderer.OverlayFamily(f) == f).Select(f => new OverlayFontChoice(f))];

    /// <summary>The font picked (one not offered, written by a newer RigSight, shows as Segoe UI, as it's drawn).</summary>
    public OverlayFontChoice Font
    {
        get => Fonts.FirstOrDefault(f => string.Equals(f.Name, Config.Font, StringComparison.OrdinalIgnoreCase)) ?? Fonts[0];
        set { if (value is not null && value.Name != Config.Font) Change(c => c.Font = value.Name, nameof(Font)); }
    }

    /// <summary>"On" (the font's semibold, as before) or "Off" (its regular weight).</summary>
    public string Bold { get => Config.Bold ? "On" : "Off"; set => Change(c => c.Bold = value == "On", nameof(Bold)); }

    /// <summary>"Number" (as before) or "Graph": frame time as its number and a graph of the latest frame times.</summary>
    public string FrameTimeShows { get => Config.FrameTimeGraph ? "Graph" : "Number"; set => Change(c => c.FrameTimeGraph = value == "Graph", nameof(FrameTimeShows)); }

    /// <summary>Frame time is one of the readings: only then does its graph switch show.</summary>
    public bool ShowsFrameTime => Config.Metrics.Contains(OverlayMetric.FrameTime);

    /// <summary>Shown only while a game is in front (see <see cref="OverlaySettings.OnlyOverGames"/>).</summary>
    public bool OnlyOverGames { get => Config.OnlyOverGames; set => Change(c => c.OnlyOverGames = value, nameof(OnlyOverGames)); }

    /// <summary>"None", "Small", "Normal" or "Large": the room between its readings (see <see cref="OverlaySettings.Gap"/>).</summary>
    public string GapText
    {
        get => Config.GapPx is null ? Config.Gap.ToString() : "Custom";
        set
        {
            if (value == GapText) return;
            if (value == "Custom")
            {
                // Starts where the preset was, then the slider moves it.
                int from = Config.Gap switch { TrayGap.None => 4, TrayGap.Small => 13, TrayGap.Large => 30, _ => 20 };
                Change(c => c.GapPx = from, nameof(GapText));
            }
            else if (Enum.TryParse<TrayGap>(value, out var gap)) Change(c => { c.Gap = gap; c.GapPx = null; }, nameof(GapText));
            OnPropertyChanged(nameof(GapPx));
            OnPropertyChanged(nameof(IsCustomGap));
        }
    }

    /// <summary>Space between set by hand (Custom): the slider's pixels.</summary>
    public double GapPx
    {
        get => Config.GapPx ?? 0;
        set => Change(c => c.GapPx = (int)Math.Clamp(Math.Round(value), 0, OverlaySettings.MaxGapPx), nameof(GapPx));
    }

    public bool IsCustomGap => Config.GapPx is not null;
    /// <summary>The top preview's side, as the overlay's anchor: left, centre or right; top, middle or bottom.</summary>
    public string PreviewHorizontal => OverlayPlacement.Column(Spot.Anchor) switch { 0 => "Left", 1 => "Center", _ => "Right" };
    public string PreviewVertical => OverlayPlacement.Row(Spot.Anchor) switch { 0 => "Top", 1 => "Center", _ => "Bottom" };

    public double ScaleValue => Config.Scale;

    public string Scale
    {
        get => Config.Scale.ToString("0.##", CultureInfo.InvariantCulture);
        set
        {
            Change(c => c.Scale = double.Parse(value, CultureInfo.InvariantCulture), nameof(Scale));
            OnPropertyChanged(nameof(ScaleValue));
            OnPropertyChanged(nameof(HangsOffLeftOrTop));
            OnPropertyChanged(nameof(IsOffScreen));
        }
    }

    // ── Fullscreen games (RivaTuner) ──

    /// <summary>running · stopped · missing · installing · install-failed (from the agent; empty until it says).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRtssWarning), nameof(RtssTitle), nameof(RtssStatus), nameof(CanInstallRtss), nameof(CanStartRtss), nameof(IsRtssBusy), nameof(ShowRtssOsdOff))]
    private string _rtssState = "";

    // The agent has news of RivaTuner: whatever was asked for has been answered.
    partial void OnRtssStateChanged(string value)
    {
        RtssAsked = false;
        UpdateRtssNotice();
    }

    /// <summary>"Install" or "Start" was pressed and the agent hasn't said how it went yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRtssBusy))]
    private bool _rtssAsked;

    /// <summary>RivaTuner is being installed, or was just asked for: something is going on.</summary>
    public bool IsRtssBusy => RtssAsked || RtssState == "installing";

    /// <summary>Sends what was pressed to the agent and says it's being seen to until the agent answers (or a while has passed).</summary>
    private async void AskRtss(string command)
    {
        if (!_client.IsConnected) return;
        _client.SendCommand(command);
        RtssAsked = true;
        await Task.Delay(TimeSpan.FromSeconds(10));
        RtssAsked = false;
    }

    /// <summary>Fullscreen games need RivaTuner; say so only when it isn't ready.</summary>
    public bool ShowRtssWarning => RtssState is not ("" or "running");
    public bool CanInstallRtss => RtssState is "missing" or "install-failed";
    public bool CanStartRtss => RtssState == "stopped";

    public string RtssTitle => RtssState == "installing" ? Lang.T("Installing RivaTuner…") : Lang.T("The overlay won't show in fullscreen games");

    public string RtssStatus => RtssState switch
    {
        "stopped" => Lang.T("Fullscreen games hide every window, so RigSight shows the overlay inside them through RivaTuner Statistics Server, and it isn't running. Start it, then restart any game that's already open."),
        "installing" => Lang.T("This takes a minute. Restart any game that's already open once it's done."),
        "install-failed" => Lang.T("Couldn't install RivaTuner automatically. Download it from Guru3D and install it, then come back here."),
        _ => Lang.T("Fullscreen games hide every window, so RigSight shows the overlay inside them through RivaTuner Statistics Server, a free tool that anti-cheat accepts. It isn't installed yet."),
    };

    [RelayCommand]
    private void StartRtss() => AskRtss("start-rtss");

    [RelayCommand]
    private void InstallRtss() => AskRtss("install-rtss");

    [RelayCommand]
    private static void OpenRtssDownload()
    {
        // No browser set for links: nothing opens, rather than an error box.
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://www.guru3d.com/download/rtss-rivatuner-statistics-server-download/") { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Core.Log.Write("overlay", $"RivaTuner's download page couldn't be opened ({ex.Message})"); }
    }

    // ── RivaTuner's own frame rate (issue #21: its "100" beside the readings) ──

    /// <summary>
    /// RigSight keeps RivaTuner's own frame rate off itself while the overlay is on, and puts RivaTuner's settings back when
    /// it's turned off (the owner, 2026-12-08; the agent has admin rights). False without admin rights: then the page keeps its
    /// note, since only the person can change RivaTuner. Null until the agent says (an older agent never does).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRtssOwnStatsNote), nameof(ShowRtssOffGames), nameof(ShowRtssOsdOff))]
    private bool? _rtssManaged;

    partial void OnRtssManagedChanged(bool? value) => UpdateRtssNotice();

    /// <summary>
    /// RigSight looks after RivaTuner now: <see cref="RtssManaged"/>, and the overlay has been shown at least once since 1.27
    /// (its switch being on by default isn't using it, the owner 2026-12-08). Null until the agent says.
    /// </summary>
    [ObservableProperty]
    private bool? _rtssActive;

    partial void OnRtssActiveChanged(bool? value) => UpdateRtssNotice();

    /// <summary>RivaTuner's Global profile turns its on-screen display off: RigSight leaves it (it would show other apps' too) and says so.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRtssOsdOff))]
    private bool? _rtssOsdOff;

    public bool ShowRtssOsdOff => RtssManaged == true && Config.Enabled && RtssOsdOff == true && RtssState is "running" or "stopped";

    /// <summary>
    /// RivaTuner shows its own frame rate too ("Show own statistics"), as the agent read its profiles; null until the agent
    /// has read them (an agent that just started says nothing yet, rather than "off"). Said only without admin rights.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRtssOwnStatsNote))]
    private bool? _rtssOwnStats;

    // Read as turned off in RivaTuner: a closed note may come back the next time it's on. Not knowing yet changes nothing.
    partial void OnRtssOwnStatsChanged(bool? value)
    {
        if (value == false && Config.RtssOwnStatsNoteClosed) _settings.Update(s => s.Overlay.RtssOwnStatsNoteClosed = false);
    }

    /// <summary>
    /// The note shows while RivaTuner's own frame rate is on, until it's closed: only where RigSight can't turn it off itself
    /// (no admin rights, or an agent from before 1.27).
    /// </summary>
    public bool ShowRtssOwnStatsNote => RtssManaged != true && RtssOwnStats == true && !Config.RtssOwnStatsNoteClosed;

    [RelayCommand]
    private void CloseRtssOwnStatsNote()
    {
        _settings.Update(s => s.Overlay.RtssOwnStatsNoteClosed = true);
        OnPropertyChanged(nameof(ShowRtssOwnStatsNote));
    }

    /// <summary>In what was seen once (<see cref="Core.Settings.RigsightSettings.TipsSeen"/>): the notice below was shown.</summary>
    internal const string RtssNoticeSeen = "rtss-managed";

    /// <summary>
    /// Said once, the first time the page is on screen with the overlay on, RivaTuner installed and RigSight looking after it
    /// (the overlay shown at least once): fair warning that RigSight changes RivaTuner's settings while the overlay is on.
    /// Marked seen as it shows; it stays until closed or the app closes.
    /// </summary>
    [ObservableProperty]
    private bool _showRtssNotice;

    private void UpdateRtssNotice()
    {
        if (ShowRtssNotice || !Shown || RtssManaged != true || RtssActive != true || !Config.Enabled || RtssState is not ("running" or "stopped")) return;
        if (_settings.Current.TipsSeen.Contains(RtssNoticeSeen)) return;
        _settings.Update(s => { if (!s.TipsSeen.Contains(RtssNoticeSeen)) s.TipsSeen.Add(RtssNoticeSeen); });
        ShowRtssNotice = true;
        Core.Log.Write("overlay", "The page said that RigSight looks after RivaTuner's settings while the overlay is on");
    }

    [RelayCommand]
    private void CloseRtssNotice() => ShowRtssNotice = false;

    /// <summary>Games whose own RivaTuner profile turns it off (the person's choice, often for anti-cheat), by name; RigSight leaves them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRtssOffGames), nameof(RtssOffGamesText))]
    private IReadOnlyList<string> _rtssOffGames = [];

    public bool ShowRtssOffGames => RtssManaged == true && Config.Enabled && RtssOffGames.Count > 0;

    public string RtssOffGamesText => Lang.T($"RivaTuner is turned off for {Wording.JoinAnd(RtssOffGames)} in its own settings, so the overlay may not show in those games.");

    /// <summary>RivaTuner's window, where Show own statistics is (the agent brings it up), from the note without admin rights.</summary>
    [RelayCommand]
    private void OpenRtss()
    {
        if (!_client.IsConnected) return;
        // The click was the user's: the agent may bring RivaTuner's window to the front.
        AllowSetForegroundWindow(-1);
        _client.SendCommand("open-rtss");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>Asks the agent for the latest shortcut and RivaTuner state (RivaTuner may have been installed meanwhile).</summary>
    public void RequestStatus() => _client.SendCommand("overlay-status");

    // ── State reported by the agent ──

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleText))]
    private bool _isVisible;

    [ObservableProperty] private bool _hotkeyTaken;

    public string ToggleText => IsVisible ? Lang.T("Hide overlay") : Lang.T("Show overlay");

    [RelayCommand]
    private void Toggle() => _client.SendCommand("overlay-toggle");

    // ── Recording a new shortcut ──

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecordText))]
    private bool _isRecording;

    /// <summary>Why the last key press wasn't accepted, if it wasn't.</summary>
    [ObservableProperty] private string _recordHint = "";

    public string RecordText => IsRecording ? Lang.T("Press the new shortcut…") : Hotkey;

    [RelayCommand]
    private void StartRecording()
    {
        IsRecording = true;
        RecordHint = Lang.T("Hold Ctrl, Alt or Shift and press a key. Esc cancels.");
    }

    public void CancelRecording()
    {
        IsRecording = false;
        RecordHint = "";
    }

    /// <summary>Called with each key pressed while recording (Windows virtual-key code). Modifier-only presses are ignored by the caller.</summary>
    public void Record(int virtualKey, HotkeyModifiers modifiers)
    {
        var hotkey = new Hotkey(modifiers, virtualKey);
        if (!Core.Settings.Hotkey.IsSupportedKey(virtualKey))
        {
            RecordHint = Lang.T("That key can't be used. Try a letter, a number or an F-key.");
            return;
        }
        if (!hotkey.IsValid)
        {
            RecordHint = Lang.T("Add Ctrl, Alt or Shift, so the shortcut doesn't clash with your games.");
            return;
        }
        Change(c => c.Hotkey = hotkey.ToString(), nameof(Hotkey));
        IsRecording = false;
        RecordHint = "";
        OnPropertyChanged(nameof(Intro));
        OnPropertyChanged(nameof(RecordText));
    }

    [RelayCommand]
    private void ResetHotkey()
    {
        Change(c => c.Hotkey = OverlaySettings.DefaultHotkey, nameof(Hotkey));
        CancelRecording();
        OnPropertyChanged(nameof(Intro));
        OnPropertyChanged(nameof(RecordText));
    }

    // ── Preview ──

    /// <summary>
    /// The overlay as it would look now, drawn with the agent's own drawing from the readings the app has (1.24; the agent
    /// used to draw it into a file, with a made-up frame rate): each second while the page shows, and at once when
    /// something it shows is changed. Null while it would show nothing.
    /// </summary>
    [ObservableProperty]
    private ImageSource? _preview;

    /// <summary>The overlay's size at size M (device-independent pixels); empty while it would show nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HangsOffLeftOrTop), nameof(IsOffScreen))]
    private System.Windows.Size _previewSize = System.Windows.Size.Empty;

    /// <summary>A game is in front: the picture's screen is one, and its readings have the game's.</summary>
    [ObservableProperty]
    private bool _inGame;

    /// <summary>In the overlay's place when it would show nothing now: nothing is picked, or only a game's readings are.</summary>
    [ObservableProperty]
    private string _emptyWord = "";

    /// <summary>
    /// The last game's own figures from its last play: what the picture's game readings show on the desktop (2026-12-28; a
    /// picked FPS was missing from it). Null with none recorded, or not read yet.
    /// </summary>
    private (string Name, FrameStats Frame)? _lastGame;

    /// <summary>Under the picture on the desktop: whose figures the game readings are, or when they join.</summary>
    [ObservableProperty]
    private string _gameNote = "";

    /// <summary>Over the whole picture when there are no readings to draw with.</summary>
    [ObservableProperty]
    private string _previewMessage = "";

    /// <summary>Under the picture on the desktop, with a game's readings picked.</summary>
    [ObservableProperty]
    private bool _showGameNote;

    /// <summary>The overlay's pixels to each of its own at size M, as the picture shows it (set by the page: drawn at it, it's pixel for pixel).</summary>
    public double PreviewScale
    {
        get => _previewScale;
        set
        {
            value = Math.Clamp(value, 0.25, 8);
            if (Math.Abs(value - _previewScale) < 0.004) return;
            _previewScale = value;
            if (Shown) Draw(1);
        }
    }

    private double _previewScale = 2;

    /// <summary>Whether the page is on screen (the view says): only then is the picture drawn.</summary>
    internal bool Shown { get; private set; }

    private readonly LivePicture _picture;
    private WidgetData? _from, _to;

    /// <summary>The page's second: the newest readings, gliding from the last ones.</summary>
    internal void Tick()
    {
        bool first = !Shown;
        Shown = true;
        if (first) UpdateRtssNotice();
        DrawNow(glide: !first);
    }

    /// <summary>The page left (or the window minimized): nothing is drawn until it's back.</summary>
    internal void Pause()
    {
        Shown = false;
        _picture.Stop();
    }

    private void DrawNow(bool glide)
    {
        PreviewMessage = _client.IsConnected ? "" : Lang.T("Preview appears when RigSight's background agent is running");
        (_from, _to) = (glide ? _to : null, WidgetPictures.OverlayData(_live, Config));
        InGame = _client.IsConnected && _live.GameInFront;
        bool onDesktop = _client.IsConnected && _to.Frame is null && !InGame;
        if (onDesktop && _lastGame is { } last)
        {
            _to.Frame = last.Frame;
            _to.FrameTimes = WidgetRenderer.SampleFrameTimes(last.Frame.FrameTimeMs);
        }
        bool game = Config.Metrics.Any(m => m is OverlayMetric.Fps or OverlayMetric.FrameTime or OverlayMetric.OnePercentLow);
        ShowGameNote = onDesktop && game;
        GameNote = _lastGame is not { } g ? Lang.T("Game readings join it once a game is in front.")
            : Config.Metrics.Any(m => m is OverlayMetric.FrameTime or OverlayMetric.OnePercentLow)
                ? Lang.T($"Game readings here are from your last {g.Name} session. In a game they're live.")
                : Lang.T($"FPS here is the average of your last {g.Name} session. In a game it's live.");
        // Its size from the readings themselves, never from a drawing: that's rounded to whole pixels at whatever scale the
        // picture asks for, which is worked out from this size (the two kept changing each other).
        var size = WidgetRenderer.OverlaySize(Config, _to);
        if (size.IsEmpty) EmptyWord = Config.Metrics.Count == 0 && Config.Sensors.Count == 0 ? Lang.T("Nothing picked")
            : ShowGameNote ? Lang.T("Shows in games") : Lang.T("No reading");
        PreviewSize = size.IsEmpty ? System.Windows.Size.Empty : new System.Windows.Size(Math.Ceiling(size.Width), Math.Ceiling(size.Height));
        _picture.Move(glide && _from is not null, must: !glide);
    }

    private void Draw(double t)
    {
        if (_to is null) return;
        try
        {
            float scale = (float)PreviewScale;
            using var bmp = WidgetRenderer.RenderOverlay(Config, LivePicture.Between(_from, _to, t), scale);
            Preview = PreviewSize.IsEmpty ? null : TaskbarBar.ToImage(bmp, 1);
        }
        catch (Exception ex) { Core.Log.Write("overlay", $"The preview couldn't be drawn: {ex.Message}"); }
    }

    /// <summary>The page is being opened: the picture, and the screens again (one may have come or gone).</summary>
    public void RequestPreview()
    {
        if (Shown) DrawNow(glide: false);
        LoadScreens();
        _ = LoadLastGameAsync();
    }

    private async Task LoadLastGameAsync()
    {
        if (_reports is null) return;
        var last = await _reports.QueryAsync((db, s) => Core.Games.GameHistory.LastWithFps(db, s, DateTime.Now));
        _lastGame = last is { Stats: { Fps: { } fps } stats } found ? (found.Name, new FrameStats(fps, 1000 / fps, stats.FpsLow)) : null;
        if (Shown) DrawNow(glide: false);
    }

    // ── Screens: with two or more, the picture is of the one picked (approved mock-up BrxrxUeSZAHcqXGrxtt4LC) ──

    /// <summary>This PC's screens as Windows numbers them, where they sit (none with only one screen).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScreens))]
    private IReadOnlyList<ScreenChoice> _screens = [];

    public bool HasScreens => Screens.Count > 1;

    /// <summary>How big the screens' little map is.</summary>
    [ObservableProperty] private double _screensWidth;
    [ObservableProperty] private double _screensHeight;

    /// <summary>The screen the picture shows (device-independent pixels); empty with one screen (the main one).</summary>
    [ObservableProperty] private System.Windows.Size _pickedScreenSize = System.Windows.Size.Empty;

    private ScreenChoice? _picked;
    private string? _gameScreen;
    internal ScreenChoice? Picked
    {
        get => _picked;
        set
        {
            if (value is null || ReferenceEquals(value, _picked)) return;
            var was = _picked;
            _picked = value;
            was?.Changed();
            value.Changed();
            PickedScreenSize = new System.Windows.Size(value.DipWidth, value.DipHeight);
        }
    }

    /// <summary>The screens now, the one games were last on picked (else the main one).</summary>
    internal void LoadScreens() => SetScreens(ScreenChoice.ReadAll(Config.GameScreen));

    internal void SetScreens(IReadOnlyList<ScreenChoice.Monitor> monitors)
    {
        if (monitors.Count < 2)
        {
            Screens = [];
            _picked = null;
            PickedScreenSize = System.Windows.Size.Empty;
            return;
        }
        const double MaxW = 220, MaxH = 64;
        int left = monitors.Min(m => m.Left), top = monitors.Min(m => m.Top);
        double spanW = monitors.Max(m => m.Left + m.Width) - left, spanH = monitors.Max(m => m.Top + m.Height) - top;
        double s = Math.Min(MaxW / spanW, MaxH / spanH);
        var list = monitors.Select(m => new ScreenChoice(this, m, (m.Left - left) * s, (m.Top - top) * s, m.Width * s, m.Height * s)).ToList();
        ScreensWidth = Math.Ceiling(spanW * s);
        ScreensHeight = Math.Ceiling(spanH * s);
        string? pickedName = _picked?.Device;
        _picked = null;
        Screens = list;
        Picked = list.FirstOrDefault(c => c.Device == pickedName) ?? list.FirstOrDefault(c => c.IsGames) ?? list.FirstOrDefault(c => c.IsMain) ?? list[0];
    }

    /// <summary>An agent from before 1.24 drew the pictures; the page draws its own now.</summary>
    public void OnPreviewsReady() { }

    public void Refresh()
    {
        OnPropertyChanged(string.Empty);
        foreach (var group in Groups)
            foreach (var option in group.Options) option.Refresh();
        LoadSensors();
    }
}
