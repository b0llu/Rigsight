using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Export;
using Rigsight.Core.Parts;
using Rigsight.Core.Protocol;
using Rigsight.Core.Reports;
using Rigsight.Core.Settings;
using Rigsight.Converters;
using Rigsight.Models;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>
/// A row of the GPU's "What limited the GPU's speed": the limit, what it means in a line, its icon, its colours (brushes by
/// name), its time, its share of the time in games (0 to 1) and its hover.
/// </summary>
public sealed record GpuLimitRow(string Name, string Meaning, string Glyph, string Ink, string Back, string Time, double Share, Func<RichTip> Tip);

/// <summary>The GPU or CPU page's history for a period, with the names and files of the apps it mentions.</summary>
public sealed record PartPage(PartReport Report, IReadOnlyDictionary<long, string> Names, IReadOnlyDictionary<long, string?> Paths)
{
    /// <summary>A day's minutes, where the period is one (or two); none otherwise.</summary>
    public IReadOnlyList<SystemMinute> Minutes { get; init; } = [];
    public IReadOnlySet<long> Games { get; init; } = new HashSet<long>();
    /// <summary>The GPU's: what NVIDIA said limited its speed while a game ran (issue #20); empty on other cards.</summary>
    public GpuLimitReport Limits { get; init; } = GpuLimitReport.Empty;
}

/// <summary>
/// A live tile at the top of the GPU or CPU page: its caps label beside a coloured icon square (theme brushes by name), the
/// figure and its unit, a grey line, and the last minute as a line in its colour.
/// </summary>
public sealed partial class PartTile(string caption, string glyph, string ink, string back, SensorKind kind) : ObservableObject
{
    public string Caption { get; } = caption;
    public string Glyph { get; } = glyph;
    public string Ink { get; } = ink;
    public string Back { get; } = back;
    public SensorKind Kind { get; } = kind;
    public double? Minimum => Kind == SensorKind.Load ? 0 : null;
    public double? Maximum => Kind == SensorKind.Load ? 100 : null;

    [ObservableProperty] private string _value = "—";
    [ObservableProperty] private string _unit = "";
    [ObservableProperty] private string _sub = "";
    [ObservableProperty] private HistoryBuffer? _source;
    [ObservableProperty] private long _version;
}

/// <summary>A thread's bar in a core's tile (0 to 100).</summary>
public sealed partial class ThreadBar : ObservableObject
{
    [ObservableProperty] private double _value;
}

/// <summary>A core's tile on the CPU page: its number, load, a bar per thread, its clock, a shade that deepens with load, the busiest outlined.</summary>
public sealed partial class CoreTileView : ObservableObject
{
    public CoreTileView(int number, int threads)
    {
        Caption = Lang.T($"CORE {number}");
        for (int i = 0; i < Math.Max(1, threads); i++) Threads.Add(new ThreadBar());
    }

    public string Caption { get; }
    public ObservableCollection<ThreadBar> Threads { get; } = [];
    [ObservableProperty] private string _load = "";
    [ObservableProperty] private string _unit = "%";
    [ObservableProperty] private string _foot = "";
    /// <summary>" · 84°" after its clock, where the core reports its own temperature (1.24); empty elsewhere.</summary>
    [ObservableProperty] private string _temp = "";
    [ObservableProperty] private Brush? _shade;
    [ObservableProperty] private bool _isTop;
}

/// <summary>A group of core tiles: PERFORMANCE CORES / EFFICIENT CORES with their count on a hybrid CPU, one group without a heading otherwise.</summary>
public sealed record CoreGroupView(string Heading, string Count, int Columns, IReadOnlyList<CoreTileView> Cores)
{
    public bool HasHeading => Heading.Length > 0;
}

/// <summary>A line of "What works it hardest": an app's icon, its name, the part's load and temperature, power and time in front.</summary>
public sealed record PartAppView(string Name, string? Path, string Letter, string Figures, string Power, string Time)
{
    public bool HasIcon => Path is not null;
}

/// <summary>
/// The GPU page and the CPU page (1.23.0, approved mock-up section 10): live tiles first (the part's load, heat, clock,
/// power and more, each with its last minute), on the CPU page each core right now; then the period, one chart of the
/// part's temperature, load, power or clock that keeps the time with a game in front apart from everything else, and the
/// apps that work it hardest (on the GPU page with its graphics driver, opening the one-driver view inside Timeline).
/// Live readings are the ones the app already gets each second, followed only while the page is open; nothing new is kept.
/// </summary>
public sealed partial class PartViewModel : ObservableObject
{
    private readonly ReportService _reports;
    private readonly SettingsModel _settings;

    public LiveData Live { get; }
    public Part Part { get; }
    public bool IsGpu => Part == Part.Gpu;
    public bool IsCpu => Part == Part.Cpu;

    /// <summary>
    /// Which GPU (0: the main one, the only one whose history is kept; 1: the second, its live tiles only), 1.24. The second
    /// GPU's page is <see cref="Views.SecondGpuView"/>.
    /// </summary>
    public int GpuIndex { get; init; }
    public bool IsSecond => IsGpu && GpuIndex > 0;

    /// <summary>The second GPU's page: opens the main one's ("See the RTX 4060 Laptop GPU's history").</summary>
    public Action? OpenMainGpu { get; init; }

    private GpuView? Gpu => Live.Gpus.ElementAtOrDefault(GpuIndex);
    private string PartName => IsCpu ? Live.CpuName : GpuIndex == 0 ? Live.GpuName : Gpu?.Name ?? "";

    public string MainHistoryText => Lang.T($"See the {PartMarks.Short(Part.Gpu, Live.GpuName)}'s history");

    [RelayCommand] private void OpenMain() => OpenMainGpu?.Invoke();

    /// <summary>Opens the graphics card's driver inside Timeline (its key), the GPU page's "Every version".</summary>
    public Action<string>? OpenDriver { get; init; }

    public PartViewModel(Part part, ReportService reports, LiveData live, SettingsModel settings)
    {
        Part = part;
        _reports = reports;
        _settings = settings;
        Live = live;
    }

    public string Title => IsSecond ? Lang.T("GPU 2") : IsGpu ? Lang.T("GPU") : Lang.T("CPU");

    // ── The subtitle: the part's name, and the GPU's driver or the CPU's cores ──

    private DriverDeviceLine? _driver;

    public string Subtitle
    {
        get
        {
            // Two GPUs: which of them this is (1.24). And once the agent has gone, when the last reading came.
            string which = !IsGpu || Live.Gpus.Count < 2 ? "" : !IsSecond ? Lang.T("the main GPU") : Gpu?.Integrated == true ? Lang.T("built into the CPU") : "";
            string more = IsSecond ? "" : IsGpu ? _driver?.Short ?? "" : CpuCores.Count(CpuTopology.Cores);
            return string.Join(" · ", new[] { PartName, which, more, Live.StaleNote }.Where(s => s.Length > 0));
        }
    }

    /// <summary>The graphics driver line under "What works it hardest" ("Graphics driver 621.24, since 13 Nov, was 621.01").</summary>
    public string DriverText => _driver?.Long ?? "";
    public bool HasDriver => IsGpu && _driver is not null;

    [RelayCommand]
    private void OpenDriverVersions()
    {
        if (_driver is { } d) OpenDriver?.Invoke(d.Key);
    }

    private sealed record DriverDeviceLine(string Key, string Short, string Long);

    private static DriverDeviceLine? LineOf(Core.Stability.DriverDevice? card)
    {
        if (card is null) return null;
        var now = card.Current;
        string version = now.Shown;
        // A start not known (there at the first look) isn't a date to say.
        bool known = now.How != Core.Stability.DriverStart.Unknown;
        string since = known ? now.Since.ToString("d MMM", CultureInfo.CurrentCulture) : "";
        string? was = card.Versions.Count > 1 ? card.Versions[1].Shown : null;
        string shortText = known ? Lang.T($"driver {version}, since {since}") : Lang.T($"driver {version}");
        string longText = (known, was) switch
        {
            (true, not null) => Lang.T($"Graphics driver {version}, since {since}, was {was}"),
            (true, null) => Lang.T($"Graphics driver {version}, since {since}"),
            (false, not null) => Lang.T($"Graphics driver {version}, was {was}"),
            _ => Lang.T($"Graphics driver {version}"),
        };
        return new DriverDeviceLine(card.Key, shortText, longText);
    }

    // ── Live: the tiles and each core, followed only while the page is on screen ──

    public ObservableCollection<PartTile> Tiles { get; } = [];
    public bool HasTiles => Tiles.Count > 0;
    public int TileColumns => Math.Max(1, Tiles.Count);

    /// <summary>Why the CPU's other tiles aren't there (no admin rights), in their place; empty otherwise.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasTilesMissing), nameof(MissingWidth))] private string _tilesMissing = "";
    public bool HasTilesMissing => TilesMissing.Length > 0;
    public System.Windows.GridLength TilesWidth => new(TileColumns, System.Windows.GridUnitType.Star);
    public System.Windows.GridLength MissingWidth => new(HasTilesMissing ? Math.Max(1, 5 - TileColumns) : 0, System.Windows.GridUnitType.Star);

    public ObservableCollection<CoreGroupView> CoreGroups { get; } = [];
    [ObservableProperty] private string _coreSentence = "";
    /// <summary>Under the cores: that this CPU reports no core's own temperature and what the chip is at, or that it needs admin rights.</summary>
    [ObservableProperty] private string _coreNote = "";
    [ObservableProperty] private bool _coresNeedAdmin;
    public bool HasCores => IsCpu && CoreGroups.Count > 0;

    private bool _live;
    // Null: look for the tiles again (the page came on screen, the sensors were found again).
    private string? _tilesShape;
    private int _tilesLooked;
    private readonly List<TileSpec> _tileSpecs = [];

    /// <summary>A tile, its reading now, its grey line, the sensor whose history it draws (or its own, for a figure worked out from several), and the figure with its unit.</summary>
    private sealed record TileSpec(PartTile Tile, Func<double?> Read, Func<string> Sub, SensorItem? Sensor, HistoryBuffer? Own, Func<double, (string, string)> Shown);
    private readonly HistoryBuffer _clockOwn = new(120), _voltOwn = new(120);
    private List<CoreTileView> _coreTiles = [];
    private string _coresShape = "";
    private List<(SensorItem Sensor, CoreName Name)>? _coreSensors;

    /// <summary>The page came on screen (true) or went (false, also with the window minimised).</summary>
    public void SetLive(bool on)
    {
        if (on == _live) return;
        _live = on;
        if (on)
        {
            Live.PropertyChanged += OnLive;
            Live.SensorsRebuilt += OnSensorsRebuilt;
            Live.StaleChanged += OnStale;
            _tilesShape = null;
            _coresShape = "";
            _coreSensors = null;
            OnPropertyChanged(nameof(Subtitle));
            UpdateLive();
        }
        else
        {
            Live.PropertyChanged -= OnLive;
            Live.SensorsRebuilt -= OnSensorsRebuilt;
            Live.StaleChanged -= OnStale;
        }
    }

    private void OnStale() => OnPropertyChanged(nameof(Subtitle));

    private void OnLive(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LiveData.Tick)) UpdateLive();
    }

    private void OnSensorsRebuilt()
    {
        _tilesShape = null;
        _coresShape = "";
        _coreSensors = null;
        OnPropertyChanged(nameof(Subtitle));
    }

    private void UpdateLive()
    {
        try
        {
            UpdateTiles();
            if (IsCpu) UpdateCores();
        }
        catch (Exception ex)
        {
            Log.Write(IsGpu ? "gpu" : "cpu", $"Expected the live tiles to update, found {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static bool Read(SensorItem? s) => s is not null && (s.Value is not null || s.Max is not null);

    private HardwareNode? GpuNode => NodeOf(Gpu);

    /// <summary>A GPU's group of sensors, by a sensor of its own: two of one model have one name.</summary>
    private HardwareNode? NodeOf(GpuView? gpu) =>
        (gpu?.Load ?? gpu?.Temp ?? gpu?.Clock ?? gpu?.VramUsed) is { } own ? Live.Hardware.FirstOrDefault(h => h.Sensors.Contains(own)) : null;

    /// <summary>The sensor id prefixes of the PC's other GPUs ("/gpu-intel-integrated/0"), so their fans aren't taken for this one's.</summary>
    private List<string> OtherGpus => [.. Live.Hardware.Where(h => h.Type is "GpuNvidia" or "GpuAmd" or "GpuIntel" && (NodeOf(Live.Gpus.FirstOrDefault()) is { } main ? h != main : h.Name != Live.GpuName))
        .Select(h => h.Sensors.FirstOrDefault()?.Id).OfType<string>().Select(id => string.Join('/', id.Split('/').Take(3)) + "/").Distinct()];
    private HardwareNode? CpuNode => Live.Hardware.FirstOrDefault(h => h.Type == "Cpu");

    private static string N0(double v) => v.ToString("N0", CultureInfo.CurrentCulture);

    private void UpdateTiles()
    {
        // The tiles this PC has a reading for, in their order; a tile with none is left out (the same parts in every tile).
        // Looked at again every 10 seconds (a reading can start or stop), at once after the sensors were found again.
        var specs = _tilesShape is null || ++_tilesLooked % 10 == 0 ? IsGpu ? GpuSpecs() : CpuSpecs() : null;
        if (specs is not null && string.Join("|", specs.Select(s => s.Tile.Caption)) is var shape && shape != _tilesShape)
        {
            _tilesShape = shape;
            _tileSpecs.Clear();
            _tileSpecs.AddRange(specs);
            Tiles.Clear();
            foreach (var s in specs) Tiles.Add(s.Tile);
            OnPropertyChanged(nameof(HasTiles));
            OnPropertyChanged(nameof(TileColumns));
            OnPropertyChanged(nameof(TilesWidth));
            Log.Write(IsGpu ? "gpu" : "cpu", $"Live tiles: {(shape.Length == 0 ? "none (no readings)" : shape)}");
        }
        // Without admin rights the CPU's other readings are one block beside its load, with why (1.24).
        TilesMissing = IsCpu && Live.NeedsAdmin && !Read(Live.CpuTemp) && (Live.StandardAccount || !Live.ReadingsPending)
            ? Lang.T("Temperature, power and clock speed need admin rights on this PC.") : "";
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (var (tile, read, sub, sensor, own, shown) in _tileSpecs)
        {
            double? v = read();
            if (own is not null)
            {
                if (own.Count == 0 || now - own.LastTime >= 500) own.Add(now, v ?? double.NaN);
                tile.Source = own;
                tile.Version++;
            }
            else if (sensor is not null)
            {
                tile.Source = sensor.History;
                tile.Version = sensor.Version;
            }
            (tile.Value, tile.Unit) = v is double x ? shown(x) : ("—", tile.Unit);
            tile.Sub = sub();
        }
    }

    private TileSpec Spec(
        string caption, string glyph, string ink, string back, SensorKind kind, SensorItem? sensor, Func<string> sub,
        Func<double, (string, string)> shown, Func<double?>? read = null, HistoryBuffer? own = null)
    {
        var existing = _tileSpecs.FirstOrDefault(s => s.Tile.Caption == caption)?.Tile;
        var tile = existing is not null && existing.Ink == ink ? existing : new PartTile(caption, glyph, ink, back, kind);
        return new TileSpec(tile, read ?? (() => sensor?.Value), sub, sensor, own, shown);
    }

    private static (string, string) Percent(double v) => ($"{Math.Round(v):0}", "%");
    private static (string, string) Degrees(double v) => ($"{Math.Round(Units.Temp(v)):0}", "°");
    private static (string, string) Mhz(double v) => (N0(Math.Round(v)), "MHz");
    private static (string, string) Watts(double v) => ($"{Math.Round(v):0}", "W");
    private static (string, string) Rpm(double v) => (N0(Math.Max(0, Math.Round(v))), "RPM");

    private List<TileSpec> GpuSpecs()
    {
        var list = new List<TileSpec>();
        var node = GpuNode;
        if (Gpu is not { } gpu) return list;
        // The app in front is named on the main GPU only: it's the one its figures are read from.
        bool main = !IsSecond;
        if (Read(gpu.Load))
            list.Add(Spec(Lang.T("LOAD"), "", "GpuBrush", "GpuSoftBrush", SensorKind.Load, gpu.Load,
                () => main && Live.Activity is { Category: AppCategory.Game, Name: { Length: > 0 } game } ? Lang.T($"In {game}") : "", Percent));
        if (Read(gpu.Temp))
            list.Add(Spec(Lang.T("TEMPERATURE"), "", "GpuBrush", "GpuSoftBrush", SensorKind.Temperature, gpu.Temp,
                () => (gpu.HotSpot?.Value, gpu.MemJunction?.Value) switch
                {
                    (double hot, double mem) => Lang.T($"Hot spot {Units.TempShort(hot)}, memory {Units.TempShort(mem)}"),
                    (double hot, null) => Lang.T($"Hot spot {Units.TempShort(hot)}"),
                    (null, double mem) => Lang.T($"Memory {Units.TempShort(mem)}"),
                    _ => "",
                }, Degrees));
        if (Read(gpu.Clock))
        {
            var memory = node?.Sensors.FirstOrDefault(s => s.Kind == SensorKind.Clock && s.Name == "GPU Memory");
            list.Add(Spec(Lang.T("CLOCK"), "", "PurpleBrush", "PurpleSoftBrush", SensorKind.Clock, gpu.Clock,
                () => memory?.Value is double m ? Lang.T($"Memory {N0(Math.Round(m))} MHz") : "", Mhz));
        }
        // The power limit isn't read on any card yet, so the grey line stays empty (the mock-up's "Of 220 W allowed").
        if (Read(gpu.Power))
            list.Add(Spec(Lang.T("POWER"), "", "IndigoBrush", "IndigoSoftBrush", SensorKind.Power, gpu.Power, () => "", Watts));
        if (Read(gpu.VramUsed))
            list.Add(Spec(Lang.T("GPU MEMORY"), "", "PinkBrush", "PinkSoftBrush", SensorKind.SmallData, gpu.VramUsed,
                () => main && Live.Activity is { VramMb: double vram and >= 1, Name: { Length: > 0 } app } ? $"{app} {Units.Megabytes(vram)}" : "",
                v => gpu.VramTotal?.Value is double total and > 0
                    ? ((v / 1024).ToString("0.0", CultureInfo.CurrentCulture), Lang.T($"of {(total / 1024).ToString("0.#", CultureInfo.CurrentCulture)} GB"))
                    : ((v / 1024).ToString("0.0", CultureInfo.CurrentCulture), "GB")));
        // A CPU's own graphics has no memory of its own: what it takes of the system's (1.24).
        else if (node?.Sensors.FirstOrDefault(s => s.Kind == SensorKind.SmallData && s.Name == "D3D Shared Memory Used") is { } shared && Read(shared))
            list.Add(Spec(Lang.T("GPU MEMORY"), "", "PinkBrush", "PinkSoftBrush", SensorKind.SmallData, shared, () => Lang.T("Shared with the system"),
                v => ((v / 1024).ToString("0.0", CultureInfo.CurrentCulture), "GB")));
        if (Read(gpu.Fan))
        {
            var control = node?.Sensors.FirstOrDefault(s => s.Kind == SensorKind.Control && s.Name.StartsWith("GPU Fan", StringComparison.Ordinal));
            list.Add(Spec(Lang.T("FAN"), "", "MutedBrush", "Surface2Brush", SensorKind.Fan, gpu.Fan,
                () => control?.Value is double c ? $"{Math.Round(c):0}%" : "", Rpm));
        }
        return list;
    }

    private List<TileSpec> CpuSpecs()
    {
        var list = new List<TileSpec>();
        var cpu = CpuNode;
        var sensors = cpu?.Sensors.ToList() ?? [];
        if (Read(Live.CpuLoad))
            list.Add(Spec(Lang.T("LOAD"), "", "CpuBrush", "CpuSoftBrush", SensorKind.Load, Live.CpuLoad, () => Lang.T("All cores together"), Percent));
        if (Read(Live.CpuTemp))
        {
            string where = Live.CpuTemp!.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ? Lang.T("Package") : SensorWords.Show(Live.CpuTemp.Name);
            list.Add(Spec(Lang.T("TEMPERATURE"), "", "CpuBrush", "CpuSoftBrush", SensorKind.Temperature, Live.CpuTemp, () => where, Degrees));
        }
        // The clock: the library's own average of the cores, else one worked out from each core's.
        var coreClocks = sensors.Where(s => s.Kind == SensorKind.Clock && CpuCores.ClockName(s.Name) is not null).ToList();
        if (Read(Live.CpuClock) && Live.CpuClock!.Name == "Cores (Average)")
            list.Add(Spec(Lang.T("CLOCK"), "", "PurpleBrush", "PurpleSoftBrush", SensorKind.Clock, Live.CpuClock, () => Lang.T("Average of the cores"), Mhz));
        else if (coreClocks.Any(Read))
            list.Add(Spec(Lang.T("CLOCK"), "", "PurpleBrush", "PurpleSoftBrush", SensorKind.Clock, null, () => Lang.T("Average of the cores"), Mhz,
                () => coreClocks.Select(s => s.Value).OfType<double>().Where(v => v > 0).DefaultIfEmpty(double.NaN).Average() is var a && double.IsFinite(a) ? a : null, _clockOwn));
        else if (Read(Live.CpuClock))
            list.Add(Spec(Lang.T("CLOCK"), "", "PurpleBrush", "PurpleSoftBrush", SensorKind.Clock, Live.CpuClock, () => "", Mhz));
        if (Read(Live.CpuPower))
        {
            string where = Live.CpuPower!.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ? Lang.T("Package") : "";
            list.Add(Spec(Lang.T("POWER"), "", "IndigoBrush", "IndigoSoftBrush", SensorKind.Power, Live.CpuPower, () => where, Watts));
        }
        // The voltage: the highest of each core's, else the one the CPU gives.
        var vids = sensors.Where(s => s.Kind == SensorKind.Voltage && CpuCores.VidName(s.Name) is not null).ToList();
        static (string, string) Volts(double v) => (v.ToString("0.00", CultureInfo.CurrentCulture), "V");
        if (vids.Any(Read))
            list.Add(Spec(Lang.T("VOLTAGE"), "", "PinkBrush", "PinkSoftBrush", SensorKind.Voltage, null, () => Lang.T("Highest core"), Volts,
                () => vids.Select(s => s.Value).OfType<double>().Where(v => v > 0).DefaultIfEmpty(double.NaN).Max() is var m && double.IsFinite(m) ? m : null, _voltOwn));
        else if (Read(Live.CpuVoltage))
            list.Add(Spec(Lang.T("VOLTAGE"), "", "PinkBrush", "PinkSoftBrush", SensorKind.Voltage, Live.CpuVoltage, () => "", Volts));
        // The CPU's fan where the board or the person names one so ("CPU Fan", "CPU_FAN", a label with CPU in it).
        var fan = Live.Fans.FirstOrDefault(f => Read(f) && (f.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) || f.DisplayName.Contains("CPU", StringComparison.OrdinalIgnoreCase)));
        if (fan is not null)
            list.Add(Spec(Lang.T("FAN"), "", "MutedBrush", "Surface2Brush", SensorKind.Fan, fan, () => fan.DisplayName, Rpm));
        return list;
    }

    private void UpdateCores()
    {
        // The per-core sensors, found by name once after the sensors were (re)built.
        if (_coresShape.Length == 0 || _coreSensors is null)
        {
            var cpu = CpuNode;
            _coreSensors = cpu is null ? [] : [.. cpu.Sensors
                .Select(s => (Sensor: s, Name: s.Kind == SensorKind.Load ? CpuCores.LoadName(s.Name) : s.Kind == SensorKind.Clock ? CpuCores.ClockName(s.Name)
                    : s.Kind == SensorKind.Temperature ? CpuCores.TempName(s.Name) : null))
                .Where(x => x.Name is not null).Select(x => (x.Sensor, x.Name!.Value))];
        }
        if (_coreSensors.Count == 0) { if (CoreGroups.Count > 0) { CoreGroups.Clear(); OnPropertyChanged(nameof(HasCores)); } return; }
        // Each core's load (its own, or its threads') and clock, by its kind and number as the sensor library names them.
        var loads = new Dictionary<(CoreKind?, int), (double? Core, SortedDictionary<int, double> Threads)>();
        var clocks = new Dictionary<(CoreKind?, int), double?>();
        var temps = new Dictionary<(CoreKind?, int), double?>();
        foreach (var (s, n) in _coreSensors)
        {
            var key = (n.Kind, n.Core);
            if (s.Kind == SensorKind.Load)
            {
                if (!loads.TryGetValue(key, out var e)) loads[key] = e = (null, new SortedDictionary<int, double>());
                if (n.Thread is int t) { if (s.Value is double v) e.Threads[t] = v; }
                else loads[key] = (s.Value, e.Threads);
            }
            else if (s.Kind == SensorKind.Temperature) temps[key] = s.Value;
            else clocks[key] = s.Value;
        }
        var now = loads.Select(kv => new CoreNow(kv.Key.Item1, kv.Key.Item2, kv.Value.Core, [.. kv.Value.Threads.Values], clocks.GetValueOrDefault(kv.Key), temps.GetValueOrDefault(kv.Key))).ToList();
        var groups = CpuCores.Group(now, CpuTopology.Cores);
        var all = groups.SelectMany(g => g.Cores).ToList();
        string shape = string.Join("|", groups.Select(g => $"{g.Kind}:{string.Join(",", g.Cores.Select(c => c.ThreadCount))}"));
        if (shape != _coresShape)
        {
            _coresShape = shape;
            CoreGroups.Clear();
            _coreTiles = [];
            foreach (var g in groups)
            {
                var tiles = g.Cores.Select(c => new CoreTileView(c.Number, c.ThreadCount)).ToList();
                _coreTiles.AddRange(tiles);
                string heading = g.Kind switch { CoreKind.Performance => Lang.T("PERFORMANCE CORES"), CoreKind.Efficient => Lang.T("EFFICIENT CORES"), _ => "" };
                CoreGroups.Add(new CoreGroupView(heading, g.Cores.Count.ToString(CultureInfo.CurrentCulture), Math.Min(8, g.Cores.Count), tiles));
            }
            OnPropertyChanged(nameof(HasCores));
            Log.Write("cpu", $"Each core: {all.Count} cores in {groups.Count} group(s) ({shape}); Windows lists {CpuTopology.Cores.Count} cores");
        }
        // The agent has gone: no reading of any core, so none is the busiest at 0%.
        bool read = now.Any(c => c.Load is not null || c.Threads.Count > 0);
        var top = read ? CpuCores.Busiest(all) : null;
        for (int i = 0; i < all.Count && i < _coreTiles.Count; i++)
        {
            var c = all[i];
            var tile = _coreTiles[i];
            tile.Unit = read ? "%" : "";
            tile.Load = read ? $"{Math.Round(c.Load):0}" : "—";
            tile.Foot = CpuCores.Foot(c);
            tile.Temp = c.Temp is double deg ? $" · {Units.TempShort(deg)}" : "";
            tile.IsTop = ReferenceEquals(c, top);
            // The shade deepens as the core gets busier (the mock-up's 0.04 to 0.24 of the CPU's blue).
            tile.Shade = ChartPaint.Brush(ChartPaint.Cpu, 0.04 + c.Load / 100 * 0.2);
            for (int t = 0; t < tile.Threads.Count; t++)
                tile.Threads[t].Value = t < c.Threads.Count ? c.Threads[t] : c.Load;
        }
        CoreSentence = read ? CpuCores.Sentence(all) : "";
        // Each core's own temperature, or why there's none (1.24).
        CoresNeedAdmin = Live.NeedsAdmin && !Read(Live.CpuTemp);
        CoreNote = CoresNeedAdmin ? Lang.T("Each core's clock and temperature need admin rights on this PC.")
            : temps.Values.All(t => t is null) && Live.CpuTemp?.Value is double chip
                ? Lang.T($"This CPU doesn't report each core's temperature. The chip as a whole is at {Units.TempShort(chip)}.") : "";
    }

    // ── The period ──

    /// <summary>Opens on the last 7 days (the approved mock-up).</summary>
    [ObservableProperty] private ReportRange _unit = ReportRange.Week;
    [ObservableProperty] private DateTime _anchor = DateTime.Today;
    [ObservableProperty] private DateTime? _firstDay;
    [ObservableProperty] private DateTime _customFrom;
    [ObservableProperty] private DateTime _customTo;

    private (DateTime From, DateTime To) Period => PeriodPicker.Bounds(Unit, Anchor, CustomFrom, CustomTo);
    public bool IncludesToday => Period.To > DateTime.Today;
    public string RangeNote => PeriodPicker.Span(Unit, Anchor, CustomFrom, CustomTo);

    partial void OnUnitChanged(ReportRange value) { OnPropertyChanged(nameof(RangeNote)); if (!_quiet && (value != ReportRange.Custom || CustomTo > CustomFrom)) _ = RefreshAsync(); }
    partial void OnAnchorChanged(DateTime value) { OnPropertyChanged(nameof(RangeNote)); if (!_quiet) _ = RefreshAsync(); }
    partial void OnCustomFromChanged(DateTime value) => CustomChanged();
    partial void OnCustomToChanged(DateTime value) => CustomChanged();

    private void CustomChanged()
    {
        OnPropertyChanged(nameof(RangeNote));
        if (!_quiet && Unit == ReportRange.Custom && CustomTo > CustomFrom) _ = RefreshAsync();
    }

    public void NewDay(DateTime was)
    {
        var anchor = PeriodPicker.AfterMidnight(Unit, Anchor, was, DateTime.Today);
        if (anchor != Anchor) { Anchor = anchor; return; }
        OnPropertyChanged(nameof(RangeNote));
        _ = RefreshAsync();
    }

    // Set while a page that's never shown is given its period (see SummaryAsync): one read, not one per step.
    private bool _quiet;

    [ObservableProperty] private bool _isLoading;
    /// <summary>Read at least once: until then only the loader shows.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowLoading), nameof(ShowEmpty), nameof(ShowHistory))] private bool _loaded;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(ShowHistory))] private bool _hasHistory;

    public bool ShowLoading => !Loaded;
    public bool ShowEmpty => Loaded && !HasHistory;
    public bool ShowHistory => Loaded && HasHistory;
    public string EmptyText => IncludesToday ? Lang.T("Nothing measured yet") : Wording.NotRecorded;

    private PartPage? _page;
    private int _load;
    private int _driverRead;

    public async Task RefreshAsync()
    {
        // The second GPU's history isn't kept.
        if (IsSecond) return;
        int id = ++_load;
        IsLoading = true;
        try
        {
            FirstDay ??= await _reports.FirstMinuteDayAsync();
            var (from, to) = Period;
            if (to <= from) return;
            // The graphics driver: read on the first visit and every tenth read after (it changes a few times a year).
            if (IsGpu && _driverRead++ % 10 == 0)
            {
                _driver = LineOf(await _reports.GraphicsDriverAsync());
                OnPropertyChanged(nameof(Subtitle));
                OnPropertyChanged(nameof(DriverText));
                OnPropertyChanged(nameof(HasDriver));
            }
            // The part's name now: the last new part on record must have put it in (none known yet: every change counts).
            string name = PartName;
            var page = await _reports.PartAsync(Part, Unit, from, to, name is "GPU" or "CPU" ? null : name, IsGpu ? OtherGpus : null);
            if (id != _load) return;
            _page = page;
            Fill();
            Loaded = true;
        }
        finally
        {
            if (id == _load) IsLoading = false;
        }
    }

    // ── The chart ──

    /// <summary>What the chart shows (Temperature first, as the mock-up opens).</summary>
    [ObservableProperty] private PartMetric _metric = PartMetric.Temperature;

    partial void OnMetricChanged(PartMetric value)
    {
        OnPropertyChanged(nameof(HasStats));
        OnPropertyChanged(nameof(HasLowest));
        FillChart();
    }

    /// <summary>The chart: a day's minutes as one line (bright with a game in front), or two lines over days or weeks.</summary>
    [ObservableProperty] private ReadingData? _chart;
    [ObservableProperty] private IReadOnlyList<LegendItem> _legend = [];

    /// <summary>What a point of the lines is: its average, its highest or (temperatures) its lowest, for as long as the app runs.</summary>
    [ObservableProperty] private string _stat = ReadingStat.Average;
    partial void OnStatChanged(string value) => FillChart();

    /// <summary>
    /// No switch on these pages since 2026-12-02 (the user: choosing Average, Highest, Lowest "feels odd" here): the line is
    /// the average, a day's highest is in its hover. Temperatures keeps its switch, the page for highs and lows.
    /// </summary>
    public bool HasStats => false;
    public bool HasLowest => PartReport.IsTemperature(Metric);

    /// <summary>The choice, or the average where there's none of it.</summary>
    private string StatShown => !HasStats || Stat == ReadingStat.Lowest && !HasLowest ? ReadingStat.Average : Stat;

    public string OldLegend => IsGpu ? Lang.T("Your GPU before") : Lang.T("Your CPU before");
    [ObservableProperty] private string _chartTitle = "";
    [ObservableProperty] private bool _isHourly;
    [ObservableProperty] private bool _hasTemperature;
    [ObservableProperty] private bool _hasLoad;
    [ObservableProperty] private bool _hasPower;
    [ObservableProperty] private bool _hasClock;
    [ObservableProperty] private bool _hasHotSpot;
    [ObservableProperty] private bool _hasMemoryJunction;
    [ObservableProperty] private bool _hasFan;
    /// <summary>Only the load is on record, for want of admin rights (1.24); empty otherwise.</summary>
    [ObservableProperty] private string _historyNote = "";

    /// <summary>The soft line's name: within a day, with no game in front; over days or weeks, everything else.</summary>
    public string RestLegend => IsHourly ? Lang.T("No game in front") : Lang.T("Everything else");
    partial void OnIsHourlyChanged(bool value)
    {
        OnPropertyChanged(nameof(RestLegend));
        OnPropertyChanged(nameof(HasStats));
    }

    /// <summary>The part's own colour, for the chart, its legend and the hover (a theme brush's name).</summary>
    public string PartBrush => IsGpu ? "GpuBrush" : "CpuBrush";

    [ObservableProperty] private IReadOnlyList<PartAppView> _apps = [];
    public bool HasApps => Apps.Count > 0;
    partial void OnAppsChanged(IReadOnlyList<PartAppView> value) => OnPropertyChanged(nameof(HasApps));

    // ── What limited the GPU's speed (issue #20, 9a; redrawn 2026-12-13, approved mock-up) ──

    /// <summary>NVIDIA's reasons while a game ran in the period: a row each, with what it means, its time and its share as a bar.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasLimits))] private IReadOnlyList<GpuLimitRow> _limitRows = [];
    /// <summary>The time read, at the card's right: "6h 23m in games".</summary>
    [ObservableProperty] private string _limitsCaption = "";
    public bool HasLimits => LimitRows.Count > 0 && !IsSecond;

    private void FillLimits()
    {
        if (_page is not { Limits: { Seconds: >= 60 } limits } page) { LimitRows = []; LimitsCaption = ""; return; }
        LimitsCaption = Lang.T($"{Units.Duration(limits.Seconds)} in games");
        LimitRows = LimitRowsOf(page);
    }

    internal static IReadOnlyList<GpuLimitRow> LimitRowsOf(PartPage page) => [.. page.Limits.Shown.Select(t => RowOf(t, page.Limits, page))];

    // The colours are the tiles' above: power indigo, temperature cyan; amber only for the two that are worth a look.
    private static GpuLimitRow RowOf(GpuLimitTime t, GpuLimitReport all, PartPage page)
    {
        var (name, meaning, glyph, ink, back) = t.Limit switch
        {
            GpuLimits.Limit.Power => (Lang.T("Power limit"), Lang.T("Speed was kept down to stay within the GPU's power limits. Common in games."), "\uE945", "IndigoBrush", "IndigoSoftBrush"),
            GpuLimits.Limit.Heat => (Lang.T("Temperature limit"), Lang.T("Speed was kept down to stop it getting too hot."), "\uE9CA", "GpuBrush", "GpuSoftBrush"),
            GpuLimits.Limit.Hardware => (Lang.T("Hardware slowdown"), Lang.T("The GPU's own protection cut its speed. Worth a look if it keeps happening."), "\uEA18", "WarmBrush", "WarmSoftBrush"),
            GpuLimits.Limit.Brake => (Lang.T("Power brake"), Lang.T("A signal from outside the GPU, such as from the power supply, cut its speed. Worth a look if it keeps happening."), "\uE7BA", "WarmBrush", "WarmSoftBrush"),
            _ => (Lang.T("No limit"), Lang.T("None of these was keeping its speed down."), "\uE73E", "MutedBrush", "Surface2Brush"),
        };
        return new GpuLimitRow(name, meaning, glyph, ink, back, Units.Duration(t.Seconds), Math.Min(1, (double)t.Seconds / all.Seconds), () => LimitTip(name, t, all, page));
    }

    /// <summary>A limit's hover: its time, the games it was in, and the GPU's watts or its highest temperatures then.</summary>
    internal static RichTip LimitTip(string name, GpuLimitTime t, GpuLimitReport all, PartPage page)
    {
        const int shown = 5;
        var games = t.Apps.Where(a => page.Games.Contains(a.App) && page.Names.ContainsKey(a.App)).ToList();
        var items = games.Take(shown).Select(a => new RichItem(IconOf(page, a.App), page.Names[a.App], Units.Duration(a.Seconds))).ToList();
        if (games.Count > shown)
        {
            int more = games.Count - shown;
            items.Add(new RichItem(null, more == 1 ? Lang.T("1 more game") : Lang.T($"{more} more games"), Units.Duration(games.Skip(shown).Sum(a => a.Seconds))));
        }
        var facts = new List<RichFact>();
        if (t.Limit is GpuLimits.Limit.Power or GpuLimits.Limit.Brake or GpuLimits.Limit.None)
        {
            if (t.Watts is double w) facts.Add(new RichFact(Lang.T("Average GPU power"), $"{Math.Round(w):0} W"));
            if (t.WattsHighest is double high) facts.Add(new RichFact(Lang.T("Highest minute"), $"{Math.Round(high):0} W"));
        }
        else
        {
            if (t.TempHighest is double temp) facts.Add(new RichFact(Lang.T("Highest temperature"), Units.TempShort(temp)));
            if (t.HotSpotHighest is double hot) facts.Add(new RichFact(Lang.T("Highest hot spot"), Units.TempShort(hot)));
        }
        return new RichTip(name)
        {
            Big = Units.Duration(t.Seconds),
            BigWord = Lang.T($"of {Units.Duration(all.Seconds)} in games"),
            Notes = items.Count > 0 ? [new RichNote(Lang.T("Games"), items)] : [],
            NotesFirst = true,
            Facts = facts,
            Aside = t.Limit == GpuLimits.Limit.Power ? Lang.T("This doesn't mean your power supply is too weak.") : null,
        };
    }

    private void Fill()
    {
        FillLimits();
        var r = _page?.Report;
        HasHistory = r is { HasAny: true };
        OnPropertyChanged(nameof(EmptyText));
        if (r is null) { Chart = null; Legend = []; Apps = []; return; }
        HasTemperature = r.Has(PartMetric.Temperature);
        HasLoad = r.Has(PartMetric.Load);
        HasPower = r.Has(PartMetric.Power);
        HasClock = r.Has(PartMetric.Clock);
        HasHotSpot = r.Has(PartMetric.HotSpot);
        HasMemoryJunction = r.Has(PartMetric.MemoryJunction);
        HasFan = r.Has(PartMetric.Fan);
        HistoryNote = IsCpu && Live.NeedsAdmin && HasLoad && !HasTemperature && !HasPower
            ? Lang.T("Temperature, power and clock speed aren't recorded without admin rights, so only load is shown.") : "";
        // The metric picked stays when the period has it; else the first one it has.
        bool Has(PartMetric m) => m switch
        {
            PartMetric.Temperature => HasTemperature, PartMetric.Load => HasLoad, PartMetric.Power => HasPower,
            PartMetric.HotSpot => HasHotSpot, PartMetric.MemoryJunction => HasMemoryJunction, PartMetric.Fan => HasFan, _ => HasClock,
        };
        if (!Has(Metric) && AllMetrics.FirstOrDefault(Has) is var first && Has(first))
            Metric = first;
        else FillChart();
        Apps = AppsOf(_page!);
        HasAppPower = r.Apps.Any(a => a.Power is not null);
        HasAppTemp = r.Apps.Any(a => a.Temp is not null);
        // Two GPUs: which one the figures are of.
        AppsCaption = IsGpu && Live.Gpus.Count > 1 ? Lang.T($"Average while in front, on the {PartMarks.Short(Part.Gpu, Live.GpuName)}") : Lang.T("Average while in front");
    }

    /// <summary>The chart's metrics in the order their buttons have.</summary>
    private static readonly PartMetric[] AllMetrics =
        [PartMetric.Temperature, PartMetric.HotSpot, PartMetric.MemoryJunction, PartMetric.Load, PartMetric.Power, PartMetric.Clock, PartMetric.Fan];

    [ObservableProperty] private bool _hasAppPower;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FiguresHeading))] private bool _hasAppTemp;
    [ObservableProperty] private string _appsCaption = "";
    public string FiguresHeading => HasAppTemp ? Lang.T("AVERAGE LOAD · TEMPERATURE") : Lang.T("AVERAGE LOAD");

    private void FillChart()
    {
        if (_page is not { } page) return;
        var r = page.Report;
        IsHourly = r.Step == PartStep.Hour;
        ChartTitle = PartReport.Title(Metric, r.Step);
        (Chart, Legend) = (ChartOf(page), LegendOf(page));
    }

    // Temperatures in the unit picked (°F too), the rest as read.
    private double Shown(double v) => PartReport.IsTemperature(Metric) ? Units.Temp(v) : v;

    private ReadingScale ScaleOf(IEnumerable<double> values) => PartReport.IsTemperature(Metric) ? ReadingScale.Temperatures(values)
        : Metric == PartMetric.Load ? new ReadingScale(0, 100, 25, v => $"{v:0}%")
        : ReadingScale.FromZero(values, v => v == 0 ? "0" : Metric switch
        {
            PartMetric.Power => $"{v:0} W",
            PartMetric.Fan => $"{v.ToString("N0", CultureInfo.CurrentCulture)} RPM",
            _ => $"{v.ToString("N0", CultureInfo.CurrentCulture)} MHz",
        });

    private double? Of(PartSum s) => StatShown switch { ReadingStat.Highest => s.Max, ReadingStat.Lowest => s.Min, _ => s.Average };

    private ReadingData ChartOf(PartPage page)
    {
        var r = page.Report;
        object key = (r.From, r.To, r.Step);
        if (r.Step == PartStep.Hour) return MinutesOf(page, key);

        // Days or weeks: the time with a game in front and everything else, a line each, so the two sit side by side.
        var now = DateTime.Now;
        var (games, rest) = (new List<ReadingPoint>(), new List<ReadingPoint>());
        for (int i = 0; i < r.Slots.Count; i++)
        {
            var s = r.Slots[i];
            void Add(List<ReadingPoint> line, PartSide? side)
            {
                if (side is not { } of || Of(of.Of(Metric)) is not double v) return;
                line.Add(new(i + 0.5, Shown(v), Hollow: of.Minutes < LiveData.FullMinutes || s.To > now, Old: s.Old));
            }
            Add(games, s.Games);
            Add(rest, s.Rest);
        }
        var starts = r.Slots.Select(s => s.From).ToList();
        return new ReadingData
        {
            Lines = [new ChartReading(PartBrush, rest, 2, Soft: true), new ChartReading(PartBrush, games)],
            From = 0, To = r.Slots.Count, Gap = 1.01, Dots = true, Key = key,
            Scale = ScaleOf(games.Concat(rest).Select(p => p.Value)),
            Ticks = r.Step == PartStep.Week ? ReadingChart.WeekTicks(starts) : ReadingChart.DayTicks(starts),
            Slots = [.. r.Slots.Select((s, i) => new ReadingSlot(i, i + 1, () => TipOf(s, i, r.Step, page), s.Recorded && !s.Ahead ? () => OpenSlot(s, r.Step) : null))],
            Marks = MarksOf(page, m => m.Slot),
            Empty = EmptyText,
        };
    }

    /// <summary>A click on a day or a week: the page goes to it.</summary>
    private void OpenSlot(PartSlot s, PartStep step)
    {
        _quiet = true;
        if (step == PartStep.Day) Anchor = s.From;
        else (CustomFrom, CustomTo) = (s.From, s.To < DateTime.Today.AddDays(1) ? s.To : DateTime.Today.AddDays(1));
        Unit = step == PartStep.Day ? ReportRange.Day : ReportRange.Custom;
        _quiet = false;
        OnPropertyChanged(nameof(RangeNote));
        _ = RefreshAsync();
    }

    /// <summary>A day's minutes: one line, bright while a game was in front. A fan's are its hours (its minutes are the Fans page's).</summary>
    private ReadingData MinutesOf(PartPage page, object key)
    {
        var r = page.Report;
        var points = new List<ReadingPoint>();
        if (Metric == PartMetric.Fan)
        {
            foreach (var s in r.Slots)
                if (s.All?.Of(Metric).Average is double v)
                    points.Add(new((TimeUtil.ToUnix(s.From) + TimeUtil.ToUnix(s.To)) / 2.0, v, Soft: (s.Games?.Minutes ?? 0) < (s.Rest?.Minutes ?? 0), Old: s.Old));
        }
        else
            foreach (var m in page.Minutes)
                if (MinuteOf(m) is double v)
                    points.Add(new(m.Ts + 30, Shown(v), Soft: !IsGame(page, m), Old: r.Swap is { } swap && TimeUtil.FromUnix(m.Ts) < swap.At));
        double Mid(DateTime h) => TimeUtil.ToUnix(h);
        var byTime = page.Minutes.ToDictionary(m => (double)(m.Ts + 30));
        return new ReadingData
        {
            Lines = [new ChartReading(PartBrush, points)],
            From = TimeUtil.ToUnix(r.From), To = TimeUtil.ToUnix(r.To), Gap = Metric == PartMetric.Fan ? 5400 : 150, Key = key,
            Scale = ScaleOf(points.Select(p => p.Value)),
            Ticks = ReadingChart.HourTicks(r.From, r.To, Mid),
            Slots = Metric == PartMetric.Fan ? [.. r.Slots.Select((s, i) => new ReadingSlot(TimeUtil.ToUnix(s.From), TimeUtil.ToUnix(s.To), () => TipOf(s, i, r.Step, page)))] : [],
            PointTip = at => byTime.TryGetValue(at, out var m) ? MinuteTip(m, page) : new RichTip(Minute(at)),
            GapTip = at => new RichTip(Minute(at)) { Sub = TimeUtil.FromUnix((long)at) > DateTime.Now ? Lang.T("Still to come") : Wording.NotRecorded },
            Marks = MarksOf(page, m => TimeUtil.ToUnix(r.Slots[m.Slot].From)),
            Empty = EmptyText,
        };
    }

    private static bool IsGame(PartPage page, SystemMinute m) => m.FgApp is long app && m.ActiveSec > 0 && page.Games.Contains(app);

    private static string Minute(double at)
    {
        var t = TimeUtil.FromUnix((long)at);
        return $"{t.ToString("ddd d MMM", CultureInfo.CurrentCulture)}, {TimeText.At(t, "h:mm tt")}";
    }

    private double? MinuteOf(SystemMinute m) => (Metric, IsGpu, StatShown) switch
    {
        (PartMetric.Temperature, false, ReadingStat.Highest) => m.CpuTempMax, (PartMetric.Temperature, false, ReadingStat.Lowest) => m.CpuTempMin, (PartMetric.Temperature, false, _) => m.CpuTemp,
        (PartMetric.Temperature, true, ReadingStat.Highest) => m.GpuTempMax, (PartMetric.Temperature, true, ReadingStat.Lowest) => m.GpuTempMin, (PartMetric.Temperature, true, _) => m.GpuTemp,
        (PartMetric.HotSpot, _, ReadingStat.Highest) => m.GpuHotMax, (PartMetric.HotSpot, _, ReadingStat.Lowest) => m.GpuHotMin, (PartMetric.HotSpot, _, _) => m.GpuHotAvg,
        (PartMetric.MemoryJunction, _, ReadingStat.Highest) => m.GpuMemMax, (PartMetric.MemoryJunction, _, ReadingStat.Lowest) => m.GpuMemMin, (PartMetric.MemoryJunction, _, _) => m.GpuMemAvg,
        (PartMetric.Load, false, _) => m.CpuLoad, (PartMetric.Load, true, _) => m.GpuLoad,
        (PartMetric.Power, false, _) => m.CpuPower, (PartMetric.Power, true, _) => m.GpuPower,
        (PartMetric.Clock, false, _) => m.CpuClock, (PartMetric.Clock, true, _) => m.GpuClock,
        _ => null,
    };

    /// <summary>A minute's hover: what was in front, the figure, and what else the part did then.</summary>
    private RichTip MinuteTip(SystemMinute m, PartPage page)
    {
        string? name = m.FgApp is long app && page.Names.TryGetValue(app, out var n) && n.Length > 0 ? n : null;
        var facts = new List<RichFact>();
        void Fact(PartMetric metric, double? v)
        {
            if (metric != Metric && v is double d) facts.Add(new(PartReport.Name(metric), PartReport.Figure(metric, d)));
        }
        if (PartReport.IsTemperature(Metric))
        {
            var (high, low) = Metric switch { PartMetric.HotSpot => (m.GpuHotMax, m.GpuHotMin), PartMetric.MemoryJunction => (m.GpuMemMax, m.GpuMemMin), _ => IsGpu ? (m.GpuTempMax, m.GpuTempMin) : (m.CpuTempMax, m.CpuTempMin) };
            if (StatShown != ReadingStat.Highest && high is double h) facts.Add(new(Wording.Highest, PartReport.Figure(Metric, h)));
            if (StatShown != ReadingStat.Lowest && low is double l) facts.Add(new(Wording.Lowest, PartReport.Figure(Metric, l)));
        }
        Fact(PartMetric.Temperature, IsGpu ? m.GpuTemp : m.CpuTemp);
        Fact(PartMetric.Load, IsGpu ? m.GpuLoad : m.CpuLoad);
        Fact(PartMetric.Power, IsGpu ? m.GpuPower : m.CpuPower);
        Fact(PartMetric.Clock, IsGpu ? m.GpuClock : m.CpuClock);
        return new RichTip(Minute(m.Ts))
        {
            App = m.FgApp is not long front ? RichApp.None() : name is null ? null : RichApp.Of(name, page.Paths.GetValueOrDefault(front), RichApp.Now(page.Games.Contains(front))),
            Big = MinuteOf(m) is double v ? PartReport.Figure(Metric, v) : "—",
            BigWord = StatShown switch { ReadingStat.Highest => Lang.T("highest"), ReadingStat.Lowest => Lang.T("lowest"), _ => Lang.T("average") },
            Facts = facts,
            Foot = page.Report.UsualFor(Metric)?.Words(page.Report.UsualPart),
        };
    }

    /// <summary>The legend: each side with its figures over the period, and the kinds of mark it has.</summary>
    private List<LegendItem> LegendOf(PartPage page)
    {
        var r = page.Report;
        // Only the part counted: never added up across a new part.
        PartSide? Total(Func<PartSlot, PartSide?> pick) => r.Slots.Where(r.Counts).Select(pick).OfType<PartSide>().Aggregate((PartSide?)null, (a, s) => a is null ? s : a + s);
        string Words(PartSide? side)
        {
            if (side is not { } s || s.Of(Metric) is not { Average: double avg } sum) return Lang.T("none");
            string average = PartReport.Figure(Metric, avg);
            return StatShown switch
            {
                ReadingStat.Lowest => sum.Min is double low ? ReadingStat.Words(PartReport.Figure(Metric, low), ReadingStat.Lowest) : "—",
                ReadingStat.Highest => sum.Max is double high ? ReadingStat.Words(PartReport.Figure(Metric, high), ReadingStat.Highest) : "—",
                _ => ReadingStat.Words(average, ReadingStat.Average),
            };
        }
        var list = new List<LegendItem>
        {
            new(Lang.T("With a game in front"), Words(Total(s => s.Games)), PartBrush),
            new(RestLegend, Words(Total(s => s.Rest)), PartBrush, Opacity: ReadingChart.SoftOpacity),
        };
        if (r.Slots.Any(s => s.Old && s.Recorded)) list.Add(new(OldLegend, Ink: "MutedBrush", Opacity: 0.6));
        if (r.Marks.Any(m => m.Kind == PartMarkKind.Driver)) list.Add(new(Lang.T("Driver update"), Mark: LegendMark.Update));
        return list;
    }

    // ── The marks: a driver update, a new part ──

    private List<ReadingMark> MarksOf(PartPage page, Func<PartMark, double> at)
    {
        var r = page.Report;
        var list = new List<ReadingMark>(r.Marks.Count);
        foreach (var m in r.Marks)
        {
            var mark = m;
            if (m.Kind == PartMarkKind.Driver)
            {
                var (label, shortLabel) = PartMarks.DriverLabel(m);
                string? key = m.DeviceKey ?? _driver?.Key;
                list.Add(new ReadingMark(at(m), false, label, shortLabel, () => DriverTip(mark, page), key is null || OpenDriver is null ? null : () => OpenDriver(key)));
            }
            else
            {
                var (pill, shortPill) = PartMarks.PillLabels(Part, m);
                list.Add(new ReadingMark(at(m), true, pill, shortPill, () => NewPartTip(mark, page), null));
            }
        }
        return list;
    }

    private Brush FullBrush => ResourceBrushConverter.Of(PartBrush) ?? ChartPaint.CpuBrush;

    private Brush SoftBrush(double opacity)
    {
        Brush soft = FullBrush.Clone();
        soft.Opacity = opacity;
        soft.Freeze();
        return soft;
    }

    private static RichIcon IconOf(PartPage page, long id)
    {
        string n = page.Names.TryGetValue(id, out var name) ? name : "";
        return IconCache.Get(page.Paths.GetValueOrDefault(id)) is { } img ? new RichIcon(Image: img) : new RichIcon(Letter: n.Length > 0 ? n[..1].ToUpperInvariant() : "?");
    }

    /// <summary>
    /// A driver mark's hover (the approved mock-up's): the driver and its version, when it came and after which, the chosen
    /// metric with a game in front before and since (average, highest, each with its dot), the games played on both sides
    /// with their icons, and what a click does.
    /// </summary>
    private RichTip DriverTip(PartMark m, PartPage page)
    {
        var facts = new List<RichFact>();
        void Side(PartSpan span, string label, Brush dot)
        {
            if (PartReport.SideWords(span.Games, Metric) is var (avg, high))
                facts.Add(new RichFact(label, avg, Wide: true, Icon: new RichIcon(Back: dot), Detail: high.Length > 0 ? high : null));
            else facts.Add(new RichFact(label, Lang.T("No games"), Wide: true, Icon: new RichIcon(Back: dot)));
        }
        Side(m.Before, PartMarks.BeforeLabel(m.Before), SoftBrush(0.45));
        Side(m.After, PartMarks.AfterLabel(m.After), FullBrush);
        var both = m.BothSides()
            .Where(id => page.Names.TryGetValue(id, out var n) && n.Length > 0)
            .Select(id => PartMarks.Then(Metric, m.Before.ByGame[id], m.After.ByGame[id]) is { } then ? new RichItem(IconOf(page, id), page.Names[id], then) : null)
            .OfType<RichItem>().ToList();
        return new RichTip(m.Title)
        {
            Sub = PartMarks.DriverSub(m),
            Facts = facts,
            Notes = both.Count > 0 ? [new RichNote(Lang.T("Played on both sides"), both)] : [],
            Foot = m.DeviceKey is not null || _driver is not null ? Lang.T("Click to see the driver's versions") : null,
        };
    }

    /// <summary>
    /// A new part's hover: which part and since when, the one before it and since when, the chosen metric with a game in
    /// front on each, and that the page's usual and What works it hardest count the new one only.
    /// </summary>
    private RichTip NewPartTip(PartMark m, PartPage page)
    {
        var facts = new List<RichFact>();
        if (PartMarks.BeforeIt(m) is { } beforeIt) facts.Add(new RichFact(Lang.T("Before it"), beforeIt, Wide: true));
        string Figure(PartSpan span) => span.Games?.Of(Metric).Average is double avg ? PartReport.Figure(Metric, avg) : Lang.T("No games");
        if (m.Was is { Length: > 0 } was)
            facts.Add(new RichFact(PartMarks.WithAGame(Part, was), Figure(m.Before), Icon: new RichIcon(Back: SoftBrush(0.4))));
        facts.Add(new RichFact(PartMarks.WithAGame(Part, m.Now), Figure(m.After), Wide: m.Was is not { Length: > 0 }, Icon: new RichIcon(Back: FullBrush)));
        return new RichTip(PartMarks.PartTitle(Part))
        {
            Sub = PartMarks.PartSub(m),
            Facts = facts,
            Foot = PartMarks.PartFoot(Part, m),
        };
    }

    /// <summary>
    /// A stretch's hover (the mock-up's histTip): its title, the time split, the averages and highests with a game in front
    /// and of everything else, the games with their icons and times, and the part's usual temperature at the foot.
    /// </summary>
    private RichTip TipOf(PartSlot s, int index, PartStep step, PartPage page)
    {
        string title = PartReport.SlotTitle(s, step);
        if (s.Ahead) return new RichTip(title) { Sub = Lang.T("Still to come") };
        if (!s.Recorded) return new RichTip(title) { Big = Wording.NotRecorded };
        Brush full = ResourceBrushConverter.Of(PartBrush) ?? ChartPaint.CpuBrush;
        Brush soft = full.Clone();
        soft.Opacity = ReadingChart.SoftOpacity;
        soft.Freeze();
        string Name(long id) => page.Names.TryGetValue(id, out var n) ? n : "";
        RichIcon IconOf(long id)
        {
            string n = Name(id);
            return IconCache.Get(page.Paths.GetValueOrDefault(id)) is { } img ? new RichIcon(Image: img) : new RichIcon(Letter: n.Length > 0 ? n[..1].ToUpperInvariant() : "?");
        }
        var games = s.GameTimes.Where(g => Name(g.App).Length > 0).ToList();
        // A day's or a week's split is on each side's own label (2026-12-02: the sentence under the date wrapped and said the sides twice).
        RichApp? app = step != PartStep.Hour ? null
            : games.Count > 0 ? RichApp.Of(Name(games[0].App), page.Paths.GetValueOrDefault(games[0].App), RichApp.For(true, games[0].Minutes * 60.0))
            : RichApp.None(Lang.T("No game played"));

        var facts = new List<RichFact>();
        void Side(PartSide? side, string label, Brush brush)
        {
            if (PartReport.SideWords(side, Metric) is not var (avg, high)) return;
            facts.Add(new RichFact(label, avg, Wide: true, Icon: new RichIcon(Back: brush), Detail: high.Length > 0 ? high : null,
                Corner: step != PartStep.Hour && side is { Minutes: > 0 } some ? Units.Duration(some.Minutes * 60.0) : null));
        }
        Side(s.Games, Lang.T("With a game in front"), full);
        Side(s.Rest, step == PartStep.Hour ? Lang.T("No game in front") : Lang.T("Everything else"), soft);
        var notes = games.Count > 0 && (step != PartStep.Hour || games.Count > 1)
            ? new List<RichNote> { new(Lang.T("Games"), [.. games.Take(5).Select(g => new RichItem(IconOf(g.App), Name(g.App), Units.Duration(g.Minutes * 60.0)))]) }
            : [];
        // A driver that came in this stretch (in the update colour), and an older part's stretch (faint, not in the usual).
        var driver = page.Report.Marks.FirstOrDefault(m => m.Kind == PartMarkKind.Driver && m.Slot == index);
        return new RichTip(title)
        {
            App = app,
            Facts = facts,
            Notes = notes,
            Mark = driver is null ? null : PartMarks.DayLine(driver, step),
            Aside = s.Old ? PartMarks.OldLine(Part, s.OldName) : step != PartStep.Hour ? page.Report.UsualFor(Metric)?.Words(page.Report.UsualPart) : null,
            Foot = step != PartStep.Hour ? step == PartStep.Week ? Lang.T("Click to open this week") : Lang.T("Click to open this day")
                : !s.Old ? page.Report.UsualFor(Metric)?.Words(page.Report.UsualPart) : null,
        };
    }

    private static List<PartAppView> AppsOf(PartPage page)
    {
        var list = new List<PartAppView>();
        foreach (var a in page.Report.Apps.Take(30))
        {
            string name = page.Names.TryGetValue(a.App, out var n) ? n : "";
            if (name.Length == 0) continue;
            string figures = string.Join(" · ", new[] { a.Load is double l ? $"{Math.Round(l):0}%" : null, a.Temp is double t ? Units.TempShort(t) : null }.OfType<string>());
            string power = a.Power is double p ? $"{Math.Round(p):0} W" : "–";
            string path = page.Paths.GetValueOrDefault(a.App) ?? "";
            list.Add(new PartAppView(name, path.Length > 0 ? path : null, name[..1].ToUpperInvariant(), figures, power, Units.Duration(a.Minutes * 60.0)));
        }
        return list;
    }

    // ── Export ──

    /// <summary>The summary for a period other than the one on screen, worked out by a page of its own that's never shown.</summary>
    internal static async Task<List<FactRow>> SummaryAsync(Part part, ReportService reports, LiveData live, SettingsModel settings, ReportRange unit, DateTime anchor)
    {
        var page = new PartViewModel(part, reports, live, settings) { _quiet = true };
        (page.Unit, page.Anchor) = (unit, anchor);
        page._quiet = false;
        await page.RefreshAsync();
        return page.SummaryFacts();
    }

    /// <summary>The page's figures as facts (the Export box's summary): each metric with a game in front and otherwise, then the apps.</summary>
    internal List<FactRow> SummaryFacts()
    {
        if (_page?.Report is not { HasAny: true } r) return [new(Title, Wording.NotRecorded, "")];
        var facts = new List<FactRow>();
        // Only the part counted: never added up across a new part.
        PartSide? Total(Func<PartSlot, PartSide?> pick) => r.Slots.Where(r.Counts).Select(pick).OfType<PartSide>().Aggregate((PartSide?)null, (a, s) => a is null ? s : a + s);
        var games = Total(s => s.Games);
        var rest = Total(s => s.Rest);
        foreach (var m in AllMetrics)
        {
            if (!r.Has(m)) continue;
            string label = PartReport.Name(m);
            if (PartReport.SideWords(games, m) is var (ga, gh)) facts.Add(new(label, ga, Lang.T($"With a game in front, {gh}")));
            if (PartReport.SideWords(rest, m) is var (ra, rh)) facts.Add(new(label, ra, Lang.T($"Everything else, {rh}")));
        }
        foreach (var a in Apps.Take(10)) facts.Add(new(a.Name, a.Figures, $"{a.Power} · {a.Time}"));
        return facts;
    }
}
