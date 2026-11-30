using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.ViewModels;

namespace Rigsight.Models;

/// <summary>A hardware component (CPU, GPU, drive, sensor chip…) and its sensors.</summary>
public sealed partial class HardwareNode(string name, string type) : ObservableObject
{
    public string Name { get; } = name;

    /// <summary>The part's name as shown (see <see cref="SensorItem.HardwareShown"/>).</summary>
    public string ShownName => Core.SensorWords.Show(Name);

    /// <summary>What its place and its folded state are saved under: the name, or "name #2" for the second of two
    /// parts called the same (two drives of one model), so each keeps its own.</summary>
    public string Key { get; init; } = name;

    /// <summary>LibreHardwareMonitor hardware type name, e.g. "Cpu", "GpuNvidia", "Storage".</summary>
    public string Type { get; } = type;

    public ObservableCollection<SensorItem> Sensors { get; } = [];

    /// <summary>For a wireless device: what it is ("Mouse", "Headset"…), and how it's reached ("Bluetooth"…).</summary>
    public string? Device { get; init; }
    public string? Via { get; init; }

    /// <summary>How a wireless device is reached, in words ("Logitech receiver"), for its card.</summary>
    public string? ViaShown => Via is { Length: > 0 } via ? Core.TrayParts.DeviceVia(via) : null;

    [ObservableProperty] private bool _hasVisibleSensors = true;
    [ObservableProperty] private bool _isExpanded = true;

    /// <summary>Being dragged to a new place on All sensors (outlined meanwhile).</summary>
    [ObservableProperty] private bool _isBeingMoved;

    /// <summary>How many of its sensors the person hid.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private int _hidden;

    // ── What isn't read, said under the name (1.24) ──

    private int _none, _unread;
    private UnreadReason _why;

    /// <summary>"25 sensors", "24 sensors · 3 hidden", under the name; what isn't read is said after it (<see cref="NoneText"/>, <see cref="UnreadText"/>).</summary>
    public string Summary
    {
        get
        {
            int read = Sensors.Count - _unread;
            string said = read == 0 ? "" : read == 1 ? Lang.T("1 sensor") : Lang.T($"{read} sensors");
            return Hidden == 0 ? said : said + (said.Length > 0 ? " · " : "") + (Hidden == 1 ? Lang.T("1 hidden") : Lang.T($"{Hidden} hidden"));
        }
    }

    /// <summary>"5 give no reading": the part lists them and sends no value; null when every one it lists has one.</summary>
    public string? NoneText => _none == 0 ? null : _none == 1 ? Lang.T("1 gives no reading") : Lang.T($"{_none} give no reading");

    public RichTip? NoneTip => NoneText is not { } text ? null : new RichTip(text)
    {
        Sub = ShownName,
        Aside = _none == 1 ? Lang.T("It's listed, but sends no value.") : Lang.T($"These {_none} are listed, but send no value."),
    };

    /// <summary>"46 not read without admin rights": the ones with a reason that can be done something about; their rows are left out.</summary>
    public string? UnreadText => _unread == 0 ? null : _why switch
    {
        UnreadReason.Admin => Lang.T($"{_unread} not read without admin rights"),
        UnreadReason.Account => _unread == 1 ? Lang.T("1 needs admin rights") : Lang.T($"{_unread} need admin rights"),
        _ => _unread == 1 ? Lang.T("1 needs the sensor driver") : Lang.T($"{_unread} need the sensor driver"),
    };

    /// <summary>The one thing to do about them; null where there is none (a standard account).</summary>
    public string? UnreadAction => _unread == 0 ? null : _why switch
    {
        UnreadReason.Admin => Lang.T("Restart with admin"),
        UnreadReason.Driver => Lang.T("Sensor settings"),
        _ => null,
    };

    public UnreadReason UnreadWhy => _why;

    private string? _driver;

    public RichTip? UnreadTip => UnreadText is not { } text ? null : new RichTip(text)
    {
        Sub = ShownName,
        Aside = (Badge, _why) switch
        {
            ("CPU", UnreadReason.Driver) => _driver switch
            {
                "missing" => Lang.T("CPU temperatures, clocks, power and voltages need the sensor driver, and it isn't installed."),
                "blocked" => Lang.T("CPU temperatures, clocks, power and voltages need the sensor driver, and Windows has blocked it."),
                _ => Lang.T("CPU temperatures, clocks, power and voltages need the sensor driver, and it isn't running."),
            },
            ("CPU", _) => Lang.T("CPU temperatures, clocks, power and voltages aren't read without admin rights."),
            (_, UnreadReason.Driver) => _driver switch
            {
                "missing" => Lang.T("This board's sensors need the sensor driver, and it isn't installed."),
                "blocked" => Lang.T("This board's sensors need the sensor driver, and Windows has blocked it."),
                _ => Lang.T("This board's sensors need the sensor driver, and it isn't running."),
            },
            _ => Lang.T("This board's sensors aren't read without admin rights."),
        },
    };

    /// <summary>
    /// Counts what has no value, and why. A CPU's and a board's readings come through the driver (a CPU's load doesn't):
    /// with it out of reach, those without a value are put down to it and their rows left out. True when the rows change.
    /// </summary>
    public bool CountUnread(UnreadReason why, string? driver)
    {
        int none = 0, unread = 0;
        bool rows = false;
        foreach (var s in Sensors)
        {
            bool blank = s.Value is null && !s.IsStopped;
            bool byReason = blank && why != UnreadReason.None && ThroughDriver(s.Kind);
            rows |= s.IsUnread != byReason;
            s.IsUnread = byReason;
            if (byReason) unread++;
            else if (blank) none++;
        }
        if ((none, unread, why, driver) == (_none, _unread, _why, _driver)) return rows;
        (_none, _unread, _why, _driver) = (none, unread, why, driver);
        foreach (var name in new[] { nameof(Summary), nameof(NoneText), nameof(NoneTip), nameof(UnreadText), nameof(UnreadTip), nameof(UnreadAction), nameof(UnreadWhy) })
            OnPropertyChanged(name);
        return rows;
    }

    private bool ThroughDriver(Core.SensorKind kind) => Badge switch
    {
        "BOARD" => true,
        "CPU" => kind is Core.SensorKind.Temperature or Core.SensorKind.Clock or Core.SensorKind.Power or Core.SensorKind.Voltage or Core.SensorKind.Current or Core.SensorKind.Factor,
        _ => false,
    };

    // ── Its rows: a small caption once per run of a kind, then the readings ──

    private readonly Dictionary<(Core.SensorKind Kind, int Nth), SensorRun> _runs = [];

    /// <summary>It has readings to list when opened (none when all of them can't be read).</summary>
    [ObservableProperty] private bool _hasRows = true;

    /// <summary>Adds its readings to the list, each run of one kind under its caption.</summary>
    public void AddRows(List<object> rows)
    {
        Core.SensorKind? last = null;
        var seen = new Dictionary<Core.SensorKind, int>();
        foreach (var s in Sensors)
        {
            if (!s.IsShown || s.IsUnread) continue;
            if (s.Kind != last)
            {
                last = s.Kind;
                int nth = seen[s.Kind] = seen.GetValueOrDefault(s.Kind) + 1;
                if (!_runs.TryGetValue((s.Kind, nth), out var run)) _runs[(s.Kind, nth)] = run = new SensorRun(this, s.Kind);
                rows.Add(run);
            }
            rows.Add(s);
        }
    }

    /// <summary>The colour of its square and its bars (a theme brush's name): the part's own, on every page.</summary>
    public string PartBrush => PartBrushOf(Type);

    internal static string PartBrushOf(string type) => type switch
    {
        "Cpu" => "CpuBrush",
        "GpuNvidia" or "GpuAmd" or "GpuIntel" => "GpuBrush",
        "Memory" => "PurpleBrush",
        "Storage" => "PinkBrush",
        _ => "MutedBrush",
    };

    /// <summary>What's in its square.</summary>
    public string PartGlyph => Badge switch
    {
        "CPU" => "\uE950",
        "GPU" => "\uE7F4",
        "RAM" => "\uE964",
        "DRIVE" => "\uEDA2",
        "NET" => "\uE968",
        "COOLER" => "\uE9CA",
        "PSU" => "\uE945",
        "BATTERY" => "\uE83F",
        _ => "\uE9D9",
    };

    public bool IsGpu => Type is "GpuNvidia" or "GpuAmd" or "GpuIntel";

    /// <summary>The few readings that sum the part up, shown on its card's header, so a folded card still says
    /// something: a CPU's temperature, load and power; a drive's temperature and how full it is; a board's warmest
    /// reading and how many of its fans are spinning.</summary>
    public IReadOnlyList<HardwareKey> Keys { get; private set; } = [];

    /// <summary>Picks <see cref="Keys"/>, once the sensors are in.</summary>
    public void BuildKeys()
    {
        SensorItem? One(Core.SensorKind kind, params string[] names) =>
            names.Select(n => Sensors.FirstOrDefault(s => s.Kind == kind && s.Name.Contains(n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(s => s is not null);
        var keys = new List<HardwareKey>();
        void Add(SensorItem? sensor, string label = "") { if (sensor is not null) keys.Add(new HardwareKey(() => sensor, label)); }
        switch (Badge)
        {
            case "CPU":
                Add(One(Core.SensorKind.Temperature, "Tctl", "Package", "Core"));
                Add(One(Core.SensorKind.Load, "Total"), Lang.T("load"));
                Add(One(Core.SensorKind.Power, "Package"));
                break;
            case "GPU":
                Add(Sensors.FirstOrDefault(s => s.Kind == Core.SensorKind.Temperature && s.Name == "GPU Core") ?? One(Core.SensorKind.Temperature, ""));
                Add(Sensors.FirstOrDefault(s => s.Kind == Core.SensorKind.Load && s.Name == "GPU Core") ?? One(Core.SensorKind.Load, ""), Lang.T("load"));
                Add(One(Core.SensorKind.Power, "Package", ""));
                break;
            case "DRIVE":
                Add(Sensors.FirstOrDefault(s => s.Kind == Core.SensorKind.Temperature && s.HasTempScale));
                Add(One(Core.SensorKind.Load, "Used Space"), Lang.T("full"));
                break;
            case "MOUSE" or "KEYBOARD" or "HEADSET" or "CONTROLLER" or "DEVICE" when Type == Core.TrayParts.DeviceHardwareType:
                Add(Sensors.FirstOrDefault(s => s.Kind == Core.SensorKind.Battery), Lang.T("battery"));
                if (Via is { Length: > 0 } via) keys.Add(new HardwareKey(() => Core.TrayParts.DeviceVia(via)));
                break;
            case "RAM":
                Add(One(Core.SensorKind.Load, ""), Lang.T("in use"));
                Add(One(Core.SensorKind.Temperature, ""));
                break;
            default:
                // A sensor chip's readings have no names worth showing ("Temperature #3"): its warmest, and its fans.
                keys.Add(new HardwareKey(() => Sensors.Where(s => s.Kind == Core.SensorKind.Temperature && s.Value > 0).MaxBy(s => s.Value), Lang.T("warmest")));
                keys.Add(new HardwareKey(() => Sensors.Count(s => s.Kind == Core.SensorKind.Fan && s.Value > 0) is int n and > 0 ? n == 1 ? Lang.T("1 fan spinning") : Lang.T($"{n} fans spinning") : null));
                break;
        }
        Keys = keys;
        RefreshKeys();
    }

    /// <summary>After new readings: the ones that are picked by what the readings are (the warmest, the fans spinning).</summary>
    public void RefreshKeys()
    {
        foreach (var key in Keys) key.Refresh();
    }

    /// <summary>
    /// A wireless device with its battery alone (1.22.0): one card on All sensors with no table, since there's one
    /// sensor (the approved mock-up's B). Null for every other part.
    /// </summary>
    public DeviceCard? Card => Type == Core.TrayParts.DeviceHardwareType && Sensors is [{ Kind: Core.SensorKind.Battery } battery]
        ? _card is { } c && c.Battery == battery ? c : _card = new(this, battery) : null;
    private DeviceCard? _card;

    /// <summary>Marks the bottom edge of this component's card in the All sensors list.</summary>
    public SensorGroupEnd End => _end ??= new(this);
    private SensorGroupEnd? _end;

    /// <summary>The kind of part, as a key the code goes by ("CPU", "BOARD"): <see cref="BadgeText"/> is what's shown.</summary>
    public string Badge => Type switch
    {
        "Cpu" => "CPU",
        "GpuNvidia" or "GpuAmd" or "GpuIntel" => "GPU",
        "Motherboard" or "SuperIO" or "EmbeddedController" => Lang.Key("BOARD"),
        "Memory" => "RAM",
        "Storage" => Lang.Key("DRIVE"),
        "Cooler" => Lang.Key("COOLER"),
        "Psu" => "PSU",
        "Battery" => Lang.Key("BATTERY"),
        "Network" => Lang.Key("NET"),
        Core.TrayParts.DeviceHardwareType => Device switch
        {
            "Mouse" => Lang.Key("MOUSE"),
            "Keyboard" => Lang.Key("KEYBOARD"),
            "Headset" => Lang.Key("HEADSET"),
            "Controller" => Lang.Key("CONTROLLER"),
            _ => Lang.Key("DEVICE"),
        },
        _ => Lang.Key("DEVICE"),
    };

    /// <summary>The badge as shown, in the person's language.</summary>
    public string BadgeText => Lang.T(Badge);
}

/// <summary>One reading on a part's header: a sensor's value with a word after it ("5% load"), or plain words ("4 fans spinning").</summary>
public sealed partial class HardwareKey : ObservableObject
{
    private readonly Func<SensorItem?>? _pick;
    private readonly Func<string?>? _words;

    public HardwareKey(Func<SensorItem?> sensor, string label)
    {
        _pick = sensor;
        Label = label;
    }

    public HardwareKey(Func<string?> text) => _words = text;

    /// <summary>The sensor read (it can change: a board's warmest), or none for plain words.</summary>
    [ObservableProperty] private SensorItem? _sensor;
    [ObservableProperty] private string? _text;
    public string Label { get; } = "";

    /// <summary>Whether there is anything to show: a reading that has a value, or words.</summary>
    [ObservableProperty] private bool _isShown;

    public void Refresh()
    {
        if (_pick is not null)
        {
            Sensor = _pick();
            IsShown = Sensor?.Value is not null;
        }
        else
        {
            Text = _words!();
            IsShown = Text is not null;
        }
    }
}

/// <summary>
/// The All sensors page is one flat, virtualized list (so only rows on screen are built): each card is
/// a <see cref="HardwareNode"/> header, its <see cref="SensorItem"/> rows, then one of these.
/// </summary>
public sealed class SensorGroupEnd(HardwareNode owner)
{
    public HardwareNode Owner { get; } = owner;
}

/// <summary>The caption over a run of readings of one kind in a card ("TEMPERATURES"): the kind is said once, not on every row (1.24).</summary>
public sealed class SensorRun(HardwareNode owner, Core.SensorKind kind)
{
    public HardwareNode Owner { get; } = owner;
    public Core.SensorKind Kind { get; } = kind;
    public string Name { get; } = NameOf(kind).ToUpper(System.Globalization.CultureInfo.CurrentCulture);

    private static string NameOf(Core.SensorKind kind) => kind switch
    {
        Core.SensorKind.Temperature => Lang.T("Temperatures"),
        Core.SensorKind.Voltage => Lang.T("Voltages"),
        Core.SensorKind.Fan => Lang.T("Fans"),
        Core.SensorKind.Control => Lang.T("Fan controls"),
        Core.SensorKind.Clock => Lang.T("Clocks"),
        _ => Core.Units.TypeLabel(kind),
    };
}

/// <summary>A wireless device's whole card on All sensors: the device (its heading, drag to move) and its battery.</summary>
public sealed class DeviceCard(HardwareNode node, SensorItem battery)
{
    public HardwareNode Node { get; } = node;
    public SensorItem Battery { get; } = battery;
}
