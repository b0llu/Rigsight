using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Storage;
using Rigsight.Core;
using Rigsight.Core.Protocol;

namespace Rigsight.Agent.Sensors;

/// <summary>
/// Wraps LibreHardwareMonitor. To stay light, hardware is updated in tiers: only CPU, GPU and RAM
/// are read while the app is closed; everything else is read only while someone is watching.
/// </summary>
internal sealed class SensorHost
{
    private enum Tier
    {
        /// <summary>Always (tracking needs these).</summary>
        Fast,
        /// <summary>Every tick, but only while the app is open.</summary>
        Live,
        /// <summary>Every ~10 s while the app is open (SMART reads are slow).</summary>
        Slow,
        /// <summary>Only once at startup (e.g. RAM stick SPD data).</summary>
        Static,
    }

    private readonly Computer _computer;

    /// <param name="skip">Hardware not to touch at all: not even detected (see <see cref="HardwareApps"/> and <see cref="ScanGuard"/>).</param>
    /// <param name="gpus">False while a graphics driver is being changed (see <see cref="DisplayDriverWatch"/>): the cards aren't even looked for.</param>
    /// <param name="settings">The settings as written (any thread), for the devices' readings the person set up.</param>
    public SensorHost(SensorParts skip = SensorParts.None, bool gpus = true, Func<string>? settings = null)
    {
        _devices = new(settings);
        Skipped = skip;
        _gpusPaused = !gpus;
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = gpus,
            IsMotherboardEnabled = !skip.HasFlag(SensorParts.Motherboard),
            // Opened later, in the background (see OpenMemory): finding the RAM sticks takes seconds.
            IsMemoryEnabled = false,
            IsStorageEnabled = true,
            IsControllerEnabled = !skip.HasFlag(SensorParts.FanHubs),
            IsPsuEnabled = !skip.HasFlag(SensorParts.PowerSupply),
            IsBatteryEnabled = true,
        };
    }

    /// <summary>The hardware this host leaves alone.</summary>
    public SensorParts Skipped { get; }

    private readonly List<(IHardware Hw, Tier Tier)> _hardware = [];
    private readonly List<ISensor> _sensors = [];
    private readonly List<IHardware> _sensorHardware = [];   // each sensor's hardware, same order
    private readonly HashSet<IHardware> _updatedNow = [];
    private bool[] _fresh = [];
    // 0, not long.MinValue: "now - long.MinValue" overflows to a negative number, and drives would never refresh.
    private long _lastSlowMs;

    // Cheap NVIDIA readings used instead of the full GPU update while the app is closed.
    private NvidiaFastPath? _fastGpu;
    private IHardware? _fastGpuHardware;
    private readonly Dictionary<string, double?> _fastValues = [];
    private bool _usingFastValues;
    // The card's sensors those readings cover (their place in the list, with the reading's key), and its fans' last
    // speeds from NVML: a taskbar, widget or overlay reading among them is served from these (see Watch).
    private Dictionary<int, string> _fastCovered = [];
    private readonly Dictionary<int, double?> _lastFastFans = [];

    // A graphics card's driver is going or coming (see DisplayDriverWatch): no card is asked anything from here on.
    private bool _gpusPaused;

    // Temperatures the library doesn't give, from Windows (see WindowsTempSensors): read with their hardware.
    private readonly WindowsTempSensors _windowsTemps = new();

    // Wireless devices' batteries, read on a thread of their own; each device a hardware group (see DeviceBatteries).
    private readonly Devices.DeviceBatteries _devices;

    /// <summary>The wireless devices' batteries (their readings, charging and connection).</summary>
    public Devices.DeviceBatteries Devices => _devices;

    /// <summary>Sampler thread: each device's charging by its battery reading's id, for the app's tick (1.22.0); null when none says.</summary>
    public Dictionary<string, string>? Charges() => _devices.Charges();

    /// <summary>
    /// Sampler thread: the devices' newest battery readings into their sensors. True when a device came or went: the
    /// list was made again (the app needs to hear about it).
    /// </summary>
    public bool TakeDevices()
    {
        if (!_devices.Apply()) return false;
        Build(readFirst: []);
        _watchedKey = "";
        return true;
    }

    /// <summary>Sampler thread: leaves the graphics cards alone from now on; their readings are "none" until the agent starts again.</summary>
    public void PauseGpus() => _gpusPaused = true;

    private static bool IsGpu(IHardware hw) => hw.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;

    private Dictionary<string, int> _indexById = [];

    // Hardware behind the sensors the overlay shows: read every tick while it's up, whatever its tier.
    private readonly HashSet<IHardware> _watched = [];
    private string _watchedKey = "";
    private bool _watchesFastGpu;
    private long _lastWatchedSlowMs;

    public List<HardwareMeta> Schema { get; private set; } = [];
    public Dictionary<string, int> Keys { get; private set; } = [];

    /// <summary>The graphics adapters as Windows offers them to games, high-performance first (see <see cref="GpuPreference"/>).</summary>
    public List<KeySensors.PreferredGpu> PreferredGpus { get; private set; } = [];
    public int SensorCount => _sensors.Count;

    /// <summary>Each sensor's identifier, in the same order as <see cref="ReadAll"/>.</summary>
    public string[] Ids { get; private set; } = [];

    /// <summary>Whether each sensor (same order) is a temperature, where 0 means "no reading".</summary>
    public bool[] IsTemperature { get; private set; } = [];

    // The fans (their place in the list), read for the history each time the sensors are.
    private int[] _fans = [];

    // Fans are recorded every minute, so their chips are read every 10 s even with the app closed (else only while
    // it's open: a motherboard's). An NVIDIA card's through NVML (_fastFans: each NVML fan's sensor), or failing that
    // its full update once a minute. Only readings taken this time are recorded (_fanValues, _fresh): an old value
    // left over from the last time the app was open would say a fan held one speed for hours.
    private const long FanIntervalMs = 10_000, FullGpuFanIntervalMs = 60_000;
    private long _lastFansMs, _lastGpuFansMs;
    private readonly HashSet<IHardware> _fanHardware = [];
    private int[] _fastFans = [];
    private readonly Dictionary<int, double?> _fanValues = [];

    /// <summary>The speed of every fan read by the last <see cref="Update"/> (see <see cref="FanIntervalMs"/>), with its sensor, name and hardware.</summary>
    public List<Tracking.FanReading> ReadFans()
    {
        var list = new List<Tracking.FanReading>(_fans.Length);
        foreach (int i in _fans)
        {
            var s = _sensors[i];
            double? rpm;
            if (_fanValues.TryGetValue(i, out var fast)) rpm = fast;
            else if (_fresh[i]) rpm = s.Value is float f && float.IsFinite(f) ? f : null;
            else continue; // not read this time: its last value may be hours old
            list.Add(new Tracking.FanReading(Ids[i], s.Name, s.Hardware.Name, rpm));
        }
        return list;
    }

    // RAM usage until the memory group is open (see EarlyMemory), and whether that has happened.
    private readonly List<IHardware> _earlyMemory = [];
    private Task? _memoryTask;
    private volatile bool _memoryOpened;
    private bool _memoryMerged;

    /// <summary>
    /// Opens everything but the RAM sticks (about a second): CPU, GPU, RAM usage, motherboard, drives. The sticks
    /// follow from <see cref="OpenMemory"/>, and join the list at the next <see cref="TakeMemory"/>.
    /// </summary>
    public void Open()
    {
        _computer.Open();
        _earlyMemory.AddRange(EarlyMemory.Create());
        Build(readFirst: [.. Tops()]);

        var nvidia = _computer.Hardware.Where(h => h.HardwareType == HardwareType.GpuNvidia).ToList();
        // Only when that card is the main one: the quick readings answer for every "gpu" reading, and on a PC whose
        // main card is another maker's (an older NVIDIA card beside it) they'd be recorded as the main card's.
        var gpuKeys = new[] { KeySensors.GpuTemp, KeySensors.GpuLoad }.Where(Keys.ContainsKey).Select(k => Keys[k]).ToList();
        if (nvidia.Count == 1 && gpuKeys.Count > 0 && gpuKeys.All(i => _sensorHardware[i] == nvidia[0]) && NvidiaFastPath.TryCreate(nvidia[0]) is { } fast)
        {
            _fastGpu = fast;
            _fastGpuHardware = nvidia[0];
            MapFastFans();
        }
        DriveHealth = ReadDriveHealth();
    }

    /// <summary>
    /// Opens the memory group: the RAM sticks (their temperatures and details) and the library's own RAM usage. Slow
    /// (it probes the memory bus), so the agent runs it on a thread of its own while the sampler keeps reading; the
    /// library does the same when its first try finds no sticks. Takes effect at the sampler's next <see cref="TakeMemory"/>.
    /// </summary>
    public void OpenMemory()
    {
        try
        {
            _computer.IsMemoryEnabled = true;
        }
        catch (Exception ex)
        {
            Log.Error("sensors", ex);
        }
        _memoryOpened = true;
    }

    /// <summary>Runs <paramref name="open"/> (which calls <see cref="OpenMemory"/>) in the background; <see cref="Close"/> waits for it.</summary>
    public void OpenMemoryInBackground(Action open) => _memoryTask = Task.Run(open);

    /// <summary>
    /// Sampler thread: once the memory group is open, puts it in the list in place of the early RAM usage. True when
    /// the list changed (the app needs to hear about it).
    /// </summary>
    public bool TakeMemory()
    {
        if (!_memoryOpened || _memoryMerged) return false;
        _memoryMerged = true;
        var added = _computer.Hardware.Where(h => h.HardwareType == HardwareType.Memory).ToList();
        _earlyMemory.Clear(); // they only ask Windows: nothing to close
        Build(readFirst: added);
        _watchedKey = ""; // the overlay's sensors are found again in the new list
        return true;
    }

    /// <summary>
    /// The top-level hardware in the order the library lists it when everything opens at once (board, CPU, memory,
    /// GPUs, the rest), so the memory group opening last doesn't move it to the end of All sensors.
    /// </summary>
    private IEnumerable<IHardware> Tops() =>
        _computer.Hardware.Concat(_earlyMemory).Concat(_windowsTemps.OwnDrives).Concat(_devices.Hardware).Select((hw, i) => (hw, i)).OrderBy(x => x.hw.HardwareType switch
        {
            HardwareType.Motherboard => 0,
            HardwareType.Cpu => 1,
            HardwareType.Memory => 2,
            HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => 3,
            _ => 4,
        }).ThenBy(x => x.i).Select(x => x.hw);

    /// <summary>
    /// (Re)lists every sensor. <paramref name="readFirst"/> is read twice beforehand: some chips (e.g. motherboard fan
    /// headers) only expose a sensor once it has produced a reading. Everything the app's connection thread reads
    /// (Schema, Keys) is replaced whole, never changed in place.
    /// </summary>
    private void Build(List<IHardware> readFirst)
    {
        var tops = Tops().ToList();
        _hardware.Clear();
        foreach (var hw in tops) Collect(hw);
        var fresh = new HashSet<IHardware>();
        foreach (var hw in readFirst) AddWithSubs(hw, fresh);
        foreach (var (hw, _) in _hardware.Where(h => fresh.Contains(h.Hw))) SafeUpdate(hw);
        foreach (var (hw, _) in _hardware.Where(h => fresh.Contains(h.Hw))) SafeUpdate(hw);
        // Once, after the library's first readings (some sensors only show once read): the temperatures it lacks, from Windows.
        _windowsTemps.Add([.. _hardware.Select(h => h.Hw)]);
        foreach (var own in _windowsTemps.OwnDrives.Where(d => !tops.Contains(d)))
        {
            tops.Add(own);
            Collect(own);
        }

        _sensors.Clear();
        _sensorHardware.Clear();
        var schema = new List<HardwareMeta>();
        foreach (var hw in tops)
            Describe(hw, parent: null, schema);

        var candidates = new List<KeySensors.Candidate>();
        int index = 0;
        for (int hw = 0; hw < schema.Count; hw++)
            foreach (var s in schema[hw].Sensors)
                candidates.Add(new KeySensors.Candidate(index++, schema[hw].Type, schema[hw].Name, s.Name, s.Kind, hw));
        if (PreferredGpus.Count == 0)
        {
            PreferredGpus = GpuPreference.Read();
            if (PreferredGpus.Count > 0) Log.Write("sensors", $"GPUs as Windows offers them to games: {string.Join(", ", PreferredGpus.Select(g => g.Name))}");
        }
        var ids = UniqueIds([.. _sensors.Select(s => s.Identifier.ToString())], [.. _sensors.Select(s => s.Name)]);
        int flat = 0;
        foreach (var hw in schema)
            foreach (var meta in hw.Sensors)
                meta.Id = ids[flat++];
        var indexById = new Dictionary<string, int>();
        for (int i = 0; i < ids.Length; i++) indexById.TryAdd(ids[i], i);

        Keys = KeySensors.Pick(candidates, PreferredGpus);
        Ids = ids;
        _indexById = indexById;
        IsTemperature = [.. _sensors.Select(s => s.SensorType == SensorType.Temperature)];
        // Integrated graphics' fan reading isn't kept beside a graphics card (see FanList.OnIntegrated); All sensors still lists it.
        static bool Integrated(IHardware hw) => Core.Reports.FanList.OnIntegrated(hw.HardwareType.ToString(), hw.Name);
        bool card = _sensorHardware.Any(hw => IsGpu(hw) && !Integrated(hw));
        _fans = [.. Enumerable.Range(0, _sensors.Count).Where(i => _sensors[i].SensorType == SensorType.Fan && !(card && Integrated(_sensorHardware[i])))];
        _fanHardware.Clear();
        foreach (int i in _fans) _fanHardware.Add(_sensorHardware[i]);
        MapFastFans();
        _fresh = new bool[_sensors.Count];
        Schema = schema;

        static void AddWithSubs(IHardware hw, HashSet<IHardware> set)
        {
            set.Add(hw);
            foreach (var sub in hw.SubHardware) AddWithSubs(sub, set);
        }
    }

    /// <summary>The NVIDIA card's fan sensors in NVML's order, when NVML reads as many fans as the card lists.</summary>
    private void MapFastFans()
    {
        var gpuFans = _fans.Where(i => _sensorHardware[i] == _fastGpuHardware)
            .OrderBy(i => _sensors[i].Identifier.ToString(), StringComparer.Ordinal).ToArray();
        _fastFans = _fastGpu is { FanCount: > 0 } fast && gpuFans.Length == fast.FanCount ? gpuFans : [];
        _lastFastFans.Clear();
        _fastCovered = _fastGpu is { } quick
            ? FastCovered(Keys, i => i < _sensorHardware.Count && _sensorHardware[i] == _fastGpuHardware, quick.ReadsThermals)
            : [];
    }

    /// <summary>
    /// The sensors (their place in the list) the quick NVIDIA readings cover, with the key each is read by: the card's
    /// own key sensors among those <see cref="NvidiaFastPath.Covers"/> lists.
    /// </summary>
    internal static Dictionary<int, string> FastCovered(IReadOnlyDictionary<string, int> keys, Func<int, bool> onTheCard, bool thermals)
    {
        var covered = new Dictionary<int, string>();
        foreach (var key in NvidiaFastPath.Covers(thermals))
            if (keys.TryGetValue(key, out int i) && onTheCard(i)) covered[i] = key;
        return covered;
    }

    /// <summary>
    /// Whether the sensors watched (their places in the list) need the card's full update: one of them is on it and the
    /// quick readings don't give it (a fan's every 10 s isn't enough for a reading shown each second).
    /// </summary>
    internal static bool NeedsFullGpuRead(IEnumerable<int> watched, Func<int, bool> onTheCard, IReadOnlyDictionary<int, string> covered) =>
        watched.Any(i => onTheCard(i) && !covered.ContainsKey(i));

    /// <summary>
    /// A sensor of the card while the quick readings are in use: a covered one's quick reading, a fan's last speed from
    /// NVML, else nothing (its last full reading may be hours old).
    /// </summary>
    internal static double? FastReading(int index, IReadOnlyDictionary<int, string> covered, IReadOnlyDictionary<string, double?> values,
        IReadOnlyDictionary<int, double?> fans) =>
        covered.TryGetValue(index, out var key) ? values.GetValueOrDefault(key) : fans.GetValueOrDefault(index);

    /// <summary>Whether sensor <paramref name="index"/> was read by the last <see cref="Update"/> (not an old value).</summary>
    public bool IsFresh(int index) => index < _fresh.Length && _fresh[index];

    private void Collect(IHardware hw)
    {
        // Cleaned once here, for every page, the log and the copied logs: some drives pad their name with NULs.
        if (Log.Printable(hw.Name).Trim() is var name && name != hw.Name && name.Length > 0) hw.Name = name;
        NameApart(hw);
        var tier = hw.HardwareType switch
        {
            HardwareType.Cpu or HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => Tier.Fast,
            HardwareType.Memory when hw.Name.Contains("Total", StringComparison.OrdinalIgnoreCase) => Tier.Fast,
            HardwareType.Memory when hw.Name.Contains("Virtual", StringComparison.OrdinalIgnoreCase) => Tier.Live,
            HardwareType.Memory => Tier.Static,
            HardwareType.Storage => Tier.Slow,
            _ => Tier.Live,
        };
        _hardware.Add((hw, tier));
        foreach (var sub in hw.SubHardware)
            Collect(sub);
    }

    /// <summary>
    /// The library gives Virtual Memory's readings the same names as Total Memory's ("Memory", "Memory Used", "Memory
    /// Available"), so every list had two readings called "Memory", told apart only by their part (2026-11-11). Named
    /// once here, for every page, the taskbar, the overlay, widgets and the log: "Virtual Memory", "Virtual Memory
    /// Used", "Virtual Memory Available", names SensorWords (and the Spanish pack) and the strip's "Virtual" word
    /// already know. Identifiers stay as they are, so everything saved by them (names given, the taskbar, tiles) keeps
    /// working; RAM's own names stay too, as KeySensors finds RAM by them. Never prefixed twice when the list is rebuilt.
    /// </summary>
    internal static void NameApart(IHardware hw)
    {
        if (hw.HardwareType != HardwareType.Memory || !hw.Name.Contains("Virtual", StringComparison.OrdinalIgnoreCase)) return;
        foreach (var s in hw.Sensors)
            if (s.Name.StartsWith("Memory", StringComparison.Ordinal)) s.Name = "Virtual " + s.Name;
    }

    private void Describe(IHardware hw, IHardware? parent, List<HardwareMeta> schema)
    {
        var sensors = hw.Sensors.Where(s => s.SensorType != SensorType.Timing).OrderBy(s => SortKey(s.SensorType)).ThenBy(s => s.Index).ToList();
        if (sensors.Count > 0)
        {
            var meta = new HardwareMeta
            {
                Name = parent is null ? hw.Name : $"{hw.Name}  ·  {parent.Name}",
                Type = TypeOf(hw),
                Device = hw is Devices.DeviceBatteries.DeviceHardware d ? d.Kind.ToString() : null,
                Via = hw is Devices.DeviceBatteries.DeviceHardware v ? v.Via : null,
            };
            foreach (var s in sensors)
            {
                meta.Sensors.Add(new SensorMeta
                {
                    Id = s.Identifier.ToString(),
                    Name = s.Name,
                    Kind = KindOf(s),
                });
                _sensors.Add(s);
                _sensorHardware.Add(hw);
            }
            schema.Add(meta);
        }

        foreach (var sub in hw.SubHardware)
            Describe(sub, hw, schema);
    }

    /// <summary>The hardware's type as the app knows it: the library's, or "Device" for a wireless device of RigSight's own.</summary>
    private static string TypeOf(IHardware hw) => hw is Devices.DeviceBatteries.DeviceHardware ? TrayParts.DeviceHardwareType : hw.HardwareType.ToString();

    /// <summary>A sensor's kind: the library's type by name, or Battery for a wireless device's battery.</summary>
    private static SensorKind KindOf(ISensor s) => s is Devices.DeviceBatteries.BatterySensor ? SensorKind.Battery
        : Enum.TryParse<SensorKind>(s.SensorType.ToString(), out var k) ? k : SensorKind.Factor;

    /// <summary>
    /// The library sometimes gives two sensors the same identifier (on NVIDIA cards "GPU Bus" and
    /// "GPU Memory" are both load/3), and names, hiding, tiles and today's range are all kept by id.
    /// Every sensor sharing an id gets its name added, so none of them inherits a name or range that
    /// may have belonged to the other one; ids that don't clash stay as they are.
    /// </summary>
    internal static string[] UniqueIds(IReadOnlyList<string> ids, IReadOnlyList<string> names)
    {
        var clashing = ids.GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var taken = new HashSet<string>(ids.Where(id => !clashing.Contains(id)));
        var result = new string[ids.Count];
        for (int i = 0; i < ids.Count; i++)
        {
            if (!clashing.Contains(ids[i])) { result[i] = ids[i]; continue; }
            var slug = new string([.. names[i].ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-')]).Trim('-');
            if (slug.Length == 0) slug = "sensor";
            string unique = $"{ids[i]}/{slug}";
            for (int n = 2; !taken.Add(unique); n++) unique = $"{ids[i]}/{slug}-{n}";
            result[i] = unique;
        }
        return result;
    }

    private static int SortKey(SensorType t) => t switch
    {
        SensorType.Temperature => 0, SensorType.Load => 1, SensorType.Clock => 2, SensorType.Power => 3,
        SensorType.Voltage => 4, SensorType.Current => 5, SensorType.Fan => 6, SensorType.Control => 7,
        SensorType.Flow => 8, SensorType.Level => 9, SensorType.Data => 10, SensorType.SmallData => 11,
        SensorType.Throughput => 12, _ => 20,
    };

    /// <summary>Reads hardware. <paramref name="everything"/> is true while the app is open.</summary>
    public void Update(bool everything, long nowMs)
    {
        // Slow hardware (drives): every 10 s while the app is open, otherwise every 5 minutes, so today's
        // drive temperature range is known even when nobody is watching.
        bool slowDue = nowMs - _lastSlowMs >= (everything ? 10_000 : 300_000);
        if (slowDue) _lastSlowMs = nowMs;
        DrivesUpdated = slowDue;

        // The quick NVIDIA readings only cover the key GPU sensors; a GPU sensor on the overlay needs the full read.
        _usingFastValues = !_gpusPaused && !everything && _fastGpu is not null && !_watchesFastGpu;
        // Drives are slow to read: a watched drive sensor every 10 s is plenty.
        bool watchedSlowDue = nowMs - _lastWatchedSlowMs >= 10_000;
        if (watchedSlowDue) _lastWatchedSlowMs = nowMs;
        bool failed = false;
        if (_usingFastValues)
        {
            _fastValues.Clear();
            _fastGpu!.Read(_fastValues);
            // No temperature from a card that gave one before: its driver has gone from under the handle.
            if (_fastValues.GetValueOrDefault(KeySensors.GpuTemp) is not null) _fastWorked = true;
            else if (_fastWorked) failed = true;
        }
        bool fansDue = nowMs - _lastFansMs >= FanIntervalMs;
        if (fansDue) _lastFansMs = nowMs;
        _fanValues.Clear();

        _updatedNow.Clear();
        foreach (var (hw, tier) in _hardware)
        {
            if (_usingFastValues && hw == _fastGpuHardware) continue;
            if (_gpusPaused && IsGpu(hw)) continue;
            bool update = tier switch
            {
                Tier.Fast => true,
                Tier.Live => everything,
                Tier.Slow => slowDue,
                _ => false,
            } || (_watched.Contains(hw) && (tier != Tier.Slow || watchedSlowDue)) || (fansDue && _fanHardware.Contains(hw));
            // A read that failed left the old values in place: they aren't this moment's (not "fresh" below).
            if (update)
            {
                if (SafeUpdate(hw)) _updatedNow.Add(hw);
                else failed = true;
            }
        }
        if (_usingFastValues && fansDue && _fanHardware.Contains(_fastGpuHardware!))
        {
            if (_fastFans.Length > 0)
                for (int k = 0; k < _fastFans.Length; k++) _fanValues[_fastFans[k]] = _lastFastFans[_fastFans[k]] = _fastGpu!.FanRpm(k);
            else if (nowMs - _lastGpuFansMs >= FullGpuFanIntervalMs)
            {
                _lastGpuFansMs = nowMs;
                if (SafeUpdate(_fastGpuHardware!)) _updatedNow.Add(_fastGpuHardware!);
                else failed = true;
            }
        }
        Unwell = failed;
        // What Windows gives in the library's place, read when its hardware was (a drive's every 5 minutes or 10 s, a card's each pass).
        if (_windowsTemps.Any)
            _windowsTemps.Read(drives: _updatedNow.Any(h => h.HardwareType == HardwareType.Storage), gpus: _updatedNow.Any(IsGpu));
        // Sized to the sensors as they are: a rebuild that failed halfway leaves the old flags longer than the list, and
        // reading past its end every second would stop all sampling for good.
        if (_fresh.Length != _sensorHardware.Count) _fresh = new bool[_sensorHardware.Count];
        for (int i = 0; i < _fresh.Length; i++) _fresh[i] = _updatedNow.Contains(_sensorHardware[i]);
        // SMART health is read here, on the sampler thread, right after the drives were updated: the
        // library isn't thread-safe, so the app's connection thread only ever reads this cached copy.
        if (slowDue) DriveHealth = ReadDriveHealth();
    }

    /// <summary>
    /// Keeps the hardware behind these sensors (the taskbar's, the widgets', the overlay's) up to date on every
    /// <see cref="Update"/>, even with the app closed. An empty list goes back to the usual light reading.
    /// </summary>
    /// <remarks>
    /// An NVIDIA card's readings the quick ones cover (its temperature, load, power, clock, memory) stay quick: watching
    /// any sensor of the card used to mean its full update every pass, about 1.4% of a core for a GPU temperature in
    /// the taskbar (measured 2026-11-07, 2.4% of a core against 1.0% for one CPU reading). Anything else on the card
    /// (a fan, a voltage) still gets the full update.
    /// </remarks>
    public void Watch(IReadOnlyList<string> ids)
    {
        string key = string.Join('|', ids);
        if (key == _watchedKey) return;
        _watchedKey = key;
        _watched.Clear();
        var places = new List<int>();
        foreach (var id in ids)
            if (_indexById.TryGetValue(id, out int i))
            {
                _watched.Add(_sensorHardware[i]);
                places.Add(i);
            }
        _watchesFastGpu = _fastGpuHardware is not null && NeedsFullGpuRead(places, i => _sensorHardware[i] == _fastGpuHardware, _fastCovered);
    }

    /// <summary>One sensor's current reading, kind and name, by identifier (null if this PC doesn't have it).</summary>
    public (double? Value, SensorKind Kind, string Name, string HardwareType, string HardwareName)? ReadSensor(string id)
    {
        if (!_indexById.TryGetValue(id, out int i)) return null;
        var s = _sensors[i];
        var kind = KindOf(s);
        double? value = SensorValue(s) is float f && float.IsFinite(f) && !(_gpusPaused && IsGpu(_sensorHardware[i])) && !IsFalseZero(s, f) ? f : null;
        // The card isn't given its full update while the quick readings are in use (see Watch): those answer for it.
        if (_usingFastValues && _sensorHardware[i] == _fastGpuHardware) value = FastReading(i, _fastCovered, _fastValues, _lastFastFans);
        // Without driver access some temperature sensors report 0 instead of nothing.
        // A distance to a limit of 0 is the part at its limit, a reading (1.27, the taskbar's heat limits).
        if (kind == SensorKind.Temperature && value <= 0 && !HeatLimits.IsDistance(s.Name)) value = null;
        return (value, kind, s.Name, TypeOf(s.Hardware), s.Hardware.Name);
    }

    public float?[] ReadAll()
    {
        var values = new float?[_sensors.Count];
        for (int i = 0; i < values.Length; i++)
        {
            var v = SensorValue(_sensors[i]);
            values[i] = v is float f && float.IsFinite(f) && !(_gpusPaused && IsGpu(_sensorHardware[i])) && !IsFalseZero(_sensors[i], f) ? MathF.Round(f, 3) : null;
        }
        return values;
    }

    // DiskInfoToolkit clears Life, HostReads and HostWrites to zero when the SMART read fails.
    // Used space and throughput come from Windows and can still be read.
    private static bool HasSmartReadings(StorageDevice drive) => drive.Storage?.Smart?.SmartAttributes is { Count: > 0 };

    internal static float? ReportedLife(int? life, bool hasSmartReadings) =>
        hasSmartReadings && life is >= 0 and <= 100 ? life : null;

    private static float? SensorValue(ISensor sensor)
    {
        if (sensor.Hardware is StorageDevice drive)
        {
            if (sensor.SensorType == SensorType.Level && sensor.Name is "Life" or "Remaining Life")
                return ReportedLife(drive.Storage?.Smart?.Life, HasSmartReadings(drive));
            if (sensor.SensorType == SensorType.Data && sensor.Name is "Data Read" or "Data Written" && !HasSmartReadings(drive))
                return null;
        }
        return sensor.Value;
    }

    /// <summary>
    /// Nothing is read through the driver: this agent has no admin rights, or it has them but the PawnIO driver is missing,
    /// stopped or blocked (Memory integrity). Either way the CPU's clock and power then read 0, which must not be kept as a
    /// reading (the user check, 2026-11-28: an elevated agent without the driver recorded 0 W and 0 MHz). The driver's
    /// state is asked at most once a minute.
    /// </summary>
    private static bool NoDriverAccess
    {
        get
        {
            if (Account.Kind != AccountKind.Admin) return true;
            long now = Environment.TickCount64;
            if (_driverCheckedAt == 0 || now - _driverCheckedAt > 60_000)
            {
                _driverCheckedAt = now;
                try { _driverOk = PawnIoDriver.Installed && PawnIoDriver.Running() == PawnIoDriver.State.Running; }
                catch (Exception) { _driverOk = true; }
            }
            return !_driverOk;
        }
    }
    private static bool _driverOk = true;
    private static long _driverCheckedAt;

    public double? Read(string key)
    {
        if (_usingFastValues && key.StartsWith("gpu", StringComparison.Ordinal))
            return _fastValues.GetValueOrDefault(key);
        if (!Keys.TryGetValue(key, out var i) || (_gpusPaused && IsGpu(_sensorHardware[i]))) return null;
        var v = _sensors[i].Value;
        if (v is not float f || !float.IsFinite(f)) return null;
        // Some temperature sensors report 0 instead of nothing without driver access.
        var s = _sensors[i];
        return (f <= 0 && s.SensorType == SensorType.Temperature) || IsFalseZero(s, f) ? null : f;
    }

    private static bool IsFalseZero(ISensor s, float value) => value <= 0 && IsFalseZero(s.SensorType, s.Hardware.HardwareType, value, NoDriverAccess);

    /// <summary>
    /// A CPU's clock or power of 0 while nothing is read through the driver: no reading, so neither the pages nor the
    /// history say 0 W. Only the CPU's (a graphics card that is switched off really is at 0), and with the driver a 0 stays.
    /// </summary>
    internal static bool IsFalseZero(SensorType type, HardwareType part, float value, bool noDriver) =>
        noDriver && value <= 0 && type is SensorType.Clock or SensorType.Power && part == HardwareType.Cpu;

    public KeyValues ReadKeys() => new()
    {
        CpuTemp = Read(KeySensors.CpuTemp),
        CpuLoad = Read(KeySensors.CpuLoad),
        CpuPower = Read(KeySensors.CpuPower),
        // A CPU that gives neither temperature nor power isn't being read through the driver, and the voltage it
        // then shows is a figure that never moves, not a reading.
        CpuVoltage = NoDriverAccess && Read(KeySensors.CpuTemp) is null && Read(KeySensors.CpuPower) is null ? null : Read(KeySensors.CpuVoltage),
        CpuClock = Read(KeySensors.CpuClock),
        GpuTemp = Read(KeySensors.GpuTemp),
        GpuHotSpot = Read(KeySensors.GpuHotSpot),
        GpuMemJunction = Read(KeySensors.GpuMemJunction),
        GpuLoad = Read(KeySensors.GpuLoad),
        GpuPower = Read(KeySensors.GpuPower),
        GpuVoltage = Read(KeySensors.GpuVoltage),
        GpuClock = Read(KeySensors.GpuClock),
        GpuVramUsed = Read(KeySensors.GpuVramUsed),
        GpuVramTotal = Read(KeySensors.GpuVramTotal),
        RamLoad = Read(KeySensors.RamLoad),
        RamUsed = Read(KeySensors.RamUsed),
        RamAvailable = Read(KeySensors.RamAvailable),
    };

    /// <summary>
    /// For the log: every part found with its sensors counted by kind, "Cpu AMD Ryzen 5 4600H (13 load) · GpuNvidia
    /// GTX 1650 (3 temperature, 5 load…)". A CPU with loads only is one read without its driver.
    /// </summary>
    public string Summary() => string.Join(" · ", Schema.Select(hw =>
        $"{hw.Type} {hw.Name} ({string.Join(", ", hw.Sensors.GroupBy(s => s.Kind).Select(g => $"{g.Count()} {g.Key.ToString().ToLowerInvariant()}"))})"));

    private static readonly (string Key, string Name, SensorKind Kind)[] CpuKeys =
    [
        (KeySensors.CpuTemp, "temperature", SensorKind.Temperature), (KeySensors.CpuLoad, "load", SensorKind.Load),
        (KeySensors.CpuPower, "power", SensorKind.Power), (KeySensors.CpuClock, "clock", SensorKind.Clock),
    ];

    /// <summary>
    /// For the log: what a PC like this one should have been found with and wasn't, part by part: "Cpu AMD Ryzen 5 4600H:
    /// no temperature, power, clock", "no motherboard sensors (fans, voltages, board temperatures)". Each kind is one
    /// every such part gives when it is read properly, so a line here is something to look into, not a guess.
    /// </summary>
    public List<string> NotFound() => NotFound(Schema);

    internal static List<string> NotFound(IReadOnlyList<HardwareMeta> schema)
    {
        var missing = new List<string>();
        void Part(HardwareMeta hw, params SensorKind[] expected)
        {
            var none = expected.Where(kind => hw.Sensors.All(s => s.Kind != kind)).Select(kind => kind.ToString().ToLowerInvariant()).ToList();
            if (none.Count > 0) missing.Add($"{hw.Type} {hw.Name}: no {string.Join(", ", none)}");
        }
        foreach (var hw in schema)
        {
            switch (hw.Type)
            {
                case "Cpu": Part(hw, SensorKind.Temperature, SensorKind.Load, SensorKind.Power, SensorKind.Clock); break;
                case "GpuNvidia": Part(hw, SensorKind.Temperature, SensorKind.Load, SensorKind.Power); break;
                case "GpuAmd" or "GpuIntel": Part(hw, SensorKind.Load); break;
                case "Storage": Part(hw, SensorKind.Temperature); break;
            }
        }
        bool Any(Func<HardwareMeta, bool> which) => schema.Any(which);
        if (!Any(hw => hw.Type == "Cpu")) missing.Add("no CPU found");
        if (!Any(hw => hw.Type.StartsWith("Gpu", StringComparison.Ordinal))) missing.Add("no GPU found");
        if (!Any(hw => hw.Type == "Memory")) missing.Add("no memory readings");
        if (!Any(hw => hw.Type == "Storage")) missing.Add("no drives found");
        // A desktop's board chip gives the fans, voltages and board temperatures; a laptop (it has a battery) often has none to read.
        if (!Any(hw => hw.Type == "Battery"))
        {
            if (!Any(hw => hw.Type is "SuperIO" or "EmbeddedController")) missing.Add("no motherboard sensors (fans, voltages, board temperatures)");
            else if (!Any(hw => hw.Sensors.Any(s => s.Kind == SensorKind.Fan))) missing.Add("no fan speeds");
        }
        return missing;
    }

    /// <summary>
    /// For the log: sensors that are listed and were read just now, and gave nothing, counted by part and kind with
    /// the first names: "AMD Ryzen 5 4600H: 1 temperature (Core (Tctl/Tdie)), 6 clock (Core #1, Core #2…)". A
    /// temperature or clock of 0 counts, and a CPU's power: that is what a chip read without its driver says.
    /// </summary>
    public List<string> Silent()
    {
        var silent = new List<(string Hardware, string Kind, string Name)>();
        for (int i = 0; i < _sensors.Count; i++)
        {
            if (!IsFresh(i) || (_gpusPaused && IsGpu(_sensorHardware[i]))) continue;
            var s = _sensors[i];
            bool zeroIsNothing = s.SensorType is SensorType.Temperature or SensorType.Clock
                || (s.SensorType == SensorType.Power && s.Hardware.HardwareType == HardwareType.Cpu);
            if (s.Value is not float f || !float.IsFinite(f) || (zeroIsNothing && f <= 0))
                silent.Add((s.Hardware.Name, s.SensorType.ToString().ToLowerInvariant(), s.Name));
        }
        return [.. silent.GroupBy(x => x.Hardware).Select(hw => $"{hw.Key}: " + string.Join(", ", hw.GroupBy(x => x.Kind).Select(kind =>
            $"{kind.Count()} {kind.Key} ({string.Join(", ", kind.Take(2).Select(x => x.Name))}{(kind.Count() > 2 ? "…" : "")})")))];
    }

    /// <summary>
    /// For the log: what the CPU reads right now, "temperature 52 °C, load 8%, power none, clock none", and the same
    /// without the figures (which readings there are), so it is only said again when one comes or goes.
    /// </summary>
    public (string Text, string Shape) CpuReadings()
    {
        // A power or clock of nothing is no reading: what a CPU read without its driver gives.
        var read = CpuKeys.Select(k => (k.Name, k.Kind, Value: Read(k.Key) is double v && (v > 0 || k.Kind == SensorKind.Load) ? v : (double?)null)).ToList();
        return (string.Join(", ", read.Select(r => $"{r.Name} {(r.Value is null ? "none" : Units.Format(r.Kind, r.Value))}")),
            string.Join(",", read.Select(r => r.Value is null ? "-" : "+")));
    }

    /// <summary>Whether the last <see cref="Update"/> read the drives (they're read far less often than the rest).</summary>
    public bool DrivesUpdated { get; private set; }

    /// <summary>Current drive temperatures by sensor id (not their fixed warning/critical limits).</summary>
    public IEnumerable<(string Id, double Value)> DriveTemperatures()
    {
        for (int i = 0; i < _sensors.Count; i++)
        {
            var s = _sensors[i];
            if (s.SensorType != SensorType.Temperature || s.Hardware.HardwareType != HardwareType.Storage) continue;
            if (s.Name.Contains("Warning", StringComparison.OrdinalIgnoreCase) || s.Name.Contains("Critical", StringComparison.OrdinalIgnoreCase)) continue;
            if (s.Value is float v && float.IsFinite(v) && v > 0) yield return (Ids[i], v);
        }
    }

    /// <summary>Each drive's SMART health, as of the last drive update (safe to read from any thread).</summary>
    public List<DriveHealthInfo> DriveHealth { get; private set; } = [];

    /// <summary>Each drive's SMART health (status for every drive; sector counts for SATA drives only,
    /// since NVMe reports its health under different attribute numbers).</summary>
    private List<DriveHealthInfo> ReadDriveHealth()
    {
        var list = new List<DriveHealthInfo>();
        foreach (var (hw, _) in _hardware)
        {
            if (hw is not LibreHardwareMonitor.Hardware.Storage.StorageDevice device) continue;
            try
            {
                if (device.Storage?.Smart is not { } smart) continue;
                bool hasReadings = HasSmartReadings(device);
                bool sata = !device.Storage.IsNVMe;
                long? Raw(byte id) => sata && smart.SmartAttributes?.FirstOrDefault(a => a.Info.ID == id) is { } attr
                    ? (long)attr.Attribute.RawValueULong : null;
                long? reallocated = Raw(0x05), pending = Raw(0xC5), uncorrectable = Raw(0xC6);
                string status = smart.DiskStatus.ToString();
                // The library leaves SATA drives "Unknown"; judge them the way CrystalDiskInfo does: failing
                // if any attribute has fallen to its threshold, a caution for bad sectors, otherwise good.
                if (status == "Unknown" && sata && smart.SmartAttributes is { Count: > 0 } attrs)
                {
                    bool failing = attrs.Any(a => a.Attribute.Threshold > 0 && a.Attribute.CurrentValue > 0 && a.Attribute.CurrentValue <= a.Attribute.Threshold);
                    bool badSectors = reallocated > 0 || pending > 0 || uncorrectable > 0;
                    status = failing ? "Bad" : badSectors ? "Caution" : "Good";
                }
                var storage = device.Storage;
                ulong size = Convert.ToUInt64(storage.TotalSize);
                list.Add(new DriveHealthInfo
                {
                    Name = hw.Name,
                    Status = status,
                    ReallocatedSectors = reallocated,
                    PendingSectors = pending,
                    UncorrectableSectors = uncorrectable,
                    Key = Core.Storage.DriveKey.Of(storage.Model ?? hw.Name, storage.SerialNumber, size),
                    DiskNumber = Convert.ToInt32(storage.DriveNumber),
                    IsNvme = storage.IsNVMe,
                    IsSsd = storage.IsSSD,
                    Bus = storage.BusType.ToString(),
                    SizeBytes = size,
                    Life = ReportedLife(smart.Life, hasReadings),
                    ReadGb = hasReadings ? Num(smart.HostReads) : null,
                    WrittenGb = hasReadings ? Num(smart.HostWrites) : null,
                    PowerOnHours = smart.MeasuredPowerOnHours > 0 ? (long)smart.MeasuredPowerOnHours : smart.DetectedPowerOnHours > 0 ? (long)smart.DetectedPowerOnHours : null,
                    PowerOnCount = smart.PowerOnCount > 0 ? (long)smart.PowerOnCount : null,
                    Temperature = Num(smart.Temperature),
                    TemperatureWarning = Num(smart.TemperatureWarning),
                    TemperatureCritical = Num(smart.TemperatureCritical),
                    Attributes = smart.SmartAttributes?.Select(a => new DriveAttribute
                    {
                        Id = a.Info.ID,
                        Name = a.Info.Name ?? "",
                        Current = a.Attribute.CurrentValue,
                        Worst = a.Attribute.WorstValue,
                        Threshold = a.Attribute.Threshold,
                        Raw = a.Attribute.RawValueULong,
                    }).ToList(),
                });
            }
            catch (Exception ex)
            {
                Log.Error("drives", ex);
            }
        }
        return list;
    }

    /// <summary>
    /// Each physical drive the library found: its number in Windows (\\.\PhysicalDriveN, the number disk events carry),
    /// its key in the history (<see cref="Rigsight.Core.Storage.DriveKey"/>), model and letters. Sampler thread only (the library
    /// isn't thread-safe); a drive that can't be read is left out and logged.
    /// </summary>
    public List<Rigsight.Agent.Storage.PhysicalDisk> ReadDiskMap()
    {
        var list = new List<Rigsight.Agent.Storage.PhysicalDisk>();
        foreach (var (hw, _) in _hardware)
        {
            if (hw is not LibreHardwareMonitor.Hardware.Storage.StorageDevice device) continue;
            try
            {
                if (device.Storage is not { } s) continue;
                var letters = s.Partitions?.Where(p => p.DriveLetter is not null).Select(p => char.ToUpperInvariant(p.DriveLetter!.Value) + ":")
                    .Distinct().Order().ToList() ?? [];
                string model = string.IsNullOrWhiteSpace(s.Model) ? hw.Name : s.Model.Trim();
                list.Add(new Rigsight.Agent.Storage.PhysicalDisk(s.DriveNumber, Rigsight.Core.Storage.DriveKey.Of(model, s.SerialNumber, s.TotalSize), model, letters));
            }
            catch (Exception ex)
            {
                Log.Write("disk", $"Expected {hw.Name}'s drive number, model and serial for disk use, found {ex.GetType().Name}: {ex.Message}");
            }
        }
        return list;
    }

    /// <summary>A reading the drive may not give (the library's numbers come in several types): null when it gives none, or a nonsense value.</summary>
    private static double? Num(object? value)
    {
        if (value is null) return null;
        double d = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
        return double.IsFinite(d) && d >= 0 ? d : null;
    }

    /// <summary>Some hardware didn't answer on the last <see cref="Update"/> (see <see cref="SensorHealth"/>).</summary>
    public bool Unwell { get; private set; }

    private bool _fastWorked;
    private readonly HashSet<IHardware> _failedBefore = [];

    /// <summary>Reads one device; false when it threw. One misbehaving device shouldn't stop the others.</summary>
    private bool SafeUpdate(IHardware hw)
    {
        try
        {
            hw.Update();
            return true;
        }
        catch (Exception ex)
        {
            // Said once per device: it would otherwise be a line a second.
            if (_failedBefore.Add(hw)) Log.Write("sensors", $"{hw.Name} couldn't be read: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    public void Close()
    {
        // The memory group may still be opening: let it finish, or closing would pull the library out from under it.
        bool finished = true;
        try { finished = _memoryTask?.Wait(TimeSpan.FromSeconds(30)) ?? true; } catch { }
        if (!finished)
        {
            // Still stuck in the memory bus: closing under it can crash inside the driver, so the library is left open.
            Log.Write("sensors", "The RAM scan hadn't finished after 30 s: the sensor library is left open rather than closed under it");
            return;
        }
        try { _computer.Close(); } catch { }
        try { _windowsTemps.Dispose(); } catch { }
        try { _devices.Dispose(); } catch { }
    }
}

/// <summary>The readings Rigsight records over time.</summary>
internal readonly record struct KeyValues
{
    public double? CpuTemp { get; init; }
    public double? CpuLoad { get; init; }
    public double? CpuPower { get; init; }
    public double? CpuVoltage { get; init; }
    public double? CpuClock { get; init; }
    public double? GpuTemp { get; init; }
    public double? GpuHotSpot { get; init; }
    public double? GpuMemJunction { get; init; }
    public double? GpuLoad { get; init; }
    public double? GpuPower { get; init; }
    public double? GpuVoltage { get; init; }
    public double? GpuClock { get; init; }
    public double? GpuVramUsed { get; init; }
    public double? GpuVramTotal { get; init; }
    public double? RamLoad { get; init; }
    public double? RamUsed { get; init; }
    public double? RamAvailable { get; init; }
    /// <summary>
    /// Memory promised to apps, as a share of all Windows can promise, 0 to 100. Not a sensor's: this and the battery
    /// are asked of Windows by the agent as it hands the readings on (see <see cref="SystemState.With"/>).
    /// </summary>
    public double? CommitPct { get; init; }
    /// <summary>The battery's charge, 0 to 100, and whether the PC is running on it; both null on a PC without one.</summary>
    public int? Battery { get; init; }
    public bool? OnBattery { get; init; }
    /// <summary>What the battery is giving right now (W), on the battery only; null where it doesn't say (1.24).</summary>
    public double? BatteryDraw { get; init; }
}
