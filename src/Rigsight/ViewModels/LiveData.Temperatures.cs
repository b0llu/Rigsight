using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Parts;
using Rigsight.Core.Reports;
using Rigsight.Models;

namespace Rigsight.ViewModels;

/// <summary>
/// A tile of the Temperatures page's CPU or GPU card (1.24). Every tile keeps its place and size: a reading this PC doesn't
/// have is a dash with its reason, so tiles never come and go.
/// </summary>
public sealed partial class TempTile(string ink, bool context) : ObservableObject
{
    /// <summary>The part's own colour (a theme brush's name), for the line.</summary>
    public string Ink { get; } = ink;
    /// <summary>Load and power: in grey, as what the heat goes with. The heat's own figures take their reading's colour.</summary>
    public bool IsContext { get; } = context;

    [ObservableProperty] private string _caption = "";
    [ObservableProperty] private string _value = "—";
    [ObservableProperty] private string _sub = "";
    /// <summary>The temperature its colour goes by, and its part's steps (null: the plain colour).</summary>
    [ObservableProperty] private double? _reading;
    [ObservableProperty] private string? _scale;
    [ObservableProperty] private HistoryBuffer? _source;
    [ObservableProperty] private long _version;
    [ObservableProperty] private SensorKind _kind = SensorKind.Temperature;
    [ObservableProperty] private double? _minimum;
    [ObservableProperty] private double? _maximum;
}

// The Temperatures page's own parts (1.24, approved mock-up): the CPU and GPU cards' tiles, the lane in the history, a
// chip that sat hot while doing little, and when the last reading came. Worked out only while the page is on screen.
public sealed partial class LiveData
{
    // ── When the last reading came ──

    /// <summary>"Last reading at 7:26 PM, RigSight's background agent isn't running" once the agent has gone; empty while readings come.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TempSummary))]
    private string _staleNote = "";

    partial void OnStaleNoteChanged(string value) => StaleChanged?.Invoke();

    /// <summary>The agent has gone, or its readings come again (the CPU and GPU pages' line under the title).</summary>
    public event Action? StaleChanged;

    private void MarkStale()
    {
        long last = _flat.Count == 0 ? 0 : _flat.Max(s => s.History.LastTime);
        if (last > 0 && StaleNote.Length == 0)
            StaleNote = Lang.T($"Last reading at {TimeText.At(DateTimeOffset.FromUnixTimeMilliseconds(last).LocalDateTime, "h:mm tt")}, RigSight's background agent isn't running");
    }

    /// <summary>The line under the page's title: the parts, and when the last reading came once the agent has gone.</summary>
    public string TempSummary => string.Join("  ·  ", new[] { SystemSummary, StaleNote }.Where(s => s.Length > 0));

    partial void OnCpuNameChanged(string value) => OnPropertyChanged(nameof(TempSummary));
    partial void OnGpuNameChanged(string value) => OnPropertyChanged(nameof(TempSummary));

    /// <summary>The CPU's temperature, power and clock can't be read without admin rights, and RigSight hasn't them.</summary>
    internal bool NeedsAdmin => StandardAccount || AgentWithoutAdmin;

    // ── The CPU and GPU cards ──

    public IReadOnlyList<TempTile> CpuTiles { get; } = [new("CpuBrush", false), new("CpuBrush", false), new("CpuBrush", true), new("CpuBrush", true)];
    public IReadOnlyList<TempTile> GpuTiles { get; } = [new("GpuBrush", false), new("GpuBrush", false), new("GpuBrush", true), new("GpuBrush", true)];

    /// <summary>One plain line in place of a card's gauge and tiles, where the part gives none of its heat; empty while it does.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCpuHeat))]
    private string _cpuMissing = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGpuHeat))]
    private string _gpuMissing = "";
    public bool HasCpuHeat => CpuMissing.Length == 0;
    public bool HasGpuHeat => GpuMissing.Length == 0;

    /// <summary>The person's alert limit for the part, on its bar; none with the alerts off.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CpuLimitText))]
    private double? _cpuLimit;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GpuLimitText))]
    private double? _gpuLimit;
    public string CpuLimitText => CpuLimit is double l ? Lang.T($"limit {Units.TempShort(l)}") : "";
    public string GpuLimitText => GpuLimit is double l ? Lang.T($"limit {Units.TempShort(l)}") : "";

    /// <summary>"1 of 2" between the arrows of several GPUs.</summary>
    public string GpuPlaceText => SelectedGpu is null ? "" : Lang.T($"{Gpus.IndexOf(SelectedGpu) + 1} of {Gpus.Count}");

    private bool _tempsShown;
    private readonly HistoryBuffer _warmestOwn = new(120);
    private List<SensorItem>? _coreTemps;

    /// <summary>The Temperatures page came on screen (true) or went (false, also with the window minimised).</summary>
    public void SetTemperaturesShown(bool on)
    {
        if (on == _tempsShown) return;
        _tempsShown = on;
        if (on)
        {
            PropertyChanged += OnOwn;
            SensorsRebuilt += OnTempsRebuilt;
            OnTempsRebuilt();
        }
        else
        {
            PropertyChanged -= OnOwn;
            SensorsRebuilt -= OnTempsRebuilt;
        }
    }

    private void OnTempsRebuilt()
    {
        _coreTemps = null;
        FillTempTiles();
    }

    private void OnOwn(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Tick) or nameof(SelectedGpu) or nameof(StandardAccount) or nameof(AgentWithoutAdmin)
            or nameof(DriveTemps) or nameof(BoardChips)) FillTempTiles();
    }

    private void FillTempTiles()
    {
        try
        {
            var alerts = _settings.Current.Alerts;
            CpuLimit = alerts.Enabled ? alerts.CpuLimit : null;
            GpuLimit = alerts.Enabled ? alerts.GpuLimit : null;
            FillCpu();
            FillGpu();
            FillParts();
            OnPropertyChanged(nameof(GpuPlaceText));
        }
        catch (Exception ex)
        {
            Log.Write("temperatures", $"Expected the CPU and GPU cards to update, found {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Each core's own temperature, in the order the CPU page numbers the cores (performance first).</summary>
    private List<SensorItem> CoreTemps => _coreTemps ??= Hardware.FirstOrDefault(h => h.Type == "Cpu") is not { } cpu ? [] : [.. cpu.Sensors
        .Select(s => (Sensor: s, Name: s.Kind == SensorKind.Temperature ? CpuCores.TempName(s.Name) : null)).Where(x => x.Name is not null)
        .OrderBy(x => x.Name!.Value.Kind is CoreKind.Efficient ? 1 : 0).ThenBy(x => x.Name!.Value.Core).Select(x => x.Sensor)];

    private static bool EverRead(SensorItem? s) => s is not null && (s.Value is not null || s.Max is not null);

    /// <summary>The drives' rows and the board's sensors show; without admin rights, where none of theirs was ever read, one line says why instead.</summary>
    [ObservableProperty] private bool _drivesShown;
    [ObservableProperty] private bool _boardShown;
    public string DrivesMissing => NeedsAdmin ? Lang.T("No drive temperatures are being read right now. They need RigSight to run with admin rights.") : Lang.T("No drive temperatures are reported on this PC.");
    public string BoardMissing => NeedsAdmin ? Lang.T("No motherboard temperatures are being read right now. They need RigSight to run with admin rights.") : Lang.T("No motherboard temperatures are reported on this PC.");

    private void FillParts()
    {
        bool unread = NeedsAdmin && !ReadingsPending;
        DrivesShown = HasDriveTemps && !(unread && DriveTemps.All(d => !EverRead(d.Sensor)));
        BoardShown = HasBoardTemps && !(unread && BoardChips.All(c => c.Tiles.All(t => !EverRead(t.Sensor))));
        if (DrivesMissing != _saidDrives) { _saidDrives = DrivesMissing; OnPropertyChanged(nameof(DrivesMissing)); OnPropertyChanged(nameof(BoardMissing)); }
    }

    private string _saidDrives = "";

    private void FillCpu()
    {
        // Without admin rights the card is one line; before the first readings it keeps its tiles.
        CpuMissing = NeedsAdmin && !EverRead(CpuTemp) && (StandardAccount || !ReadingsPending)
            ? Lang.T("Temperature, power and clock speed need admin rights on this PC.") : "";
        if (CpuMissing.Length > 0) return;
        string none = Lang.T("Not reported by this CPU");

        var first = CpuTiles[0];
        var cores = CoreTemps;
        if (cores.Any(c => c.Value is not null))
        {
            // Intel: every core its own, the warmest named as the CPU page numbers it.
            int warm = -1;
            for (int i = 0; i < cores.Count; i++)
                if (cores[i].Value is double v && (warm < 0 || Math.Round(v) > Math.Round(cores[warm].Value!.Value))) warm = i;
            var hottest = cores[warm];
            long at = hottest.History.LastTime;
            if (_warmestOwn.Count == 0 || at > _warmestOwn.LastTime) _warmestOwn.Add(at, hottest.Value!.Value);
            Heat(first, Lang.T("WARMEST CORE"), hottest.Value, hottest.TempScale, cores.Count > 1 ? Lang.T($"Core {warm + 1} of {cores.Count}") : "", _warmestOwn, _warmestOwn.LastTime);
        }
        else if (EverRead(CpuDieTemp))
            Heat(first, DieCaption(CpuDieTemp!.Name), CpuDieTemp.Value, CpuDieTemp.TempScale, CpuDieTemp.RangeText, CpuDieTemp.History, CpuDieTemp.Version);
        else None(first, Lang.T("EACH CORE"), none);

        // The day's highest, and when it was.
        var peak = CpuTiles[1];
        if (Today.CpuPeak is double high)
            Heat(peak, Lang.T("PEAK TODAY"), high, CpuTemp?.TempScale, Today.CpuPeakTime is long t ? Lang.T($"At {TimeText.At(TimeUtil.FromUnix(t), "h:mm tt")}") : "",
                CpuTemp?.History, CpuTemp?.Version ?? 0);
        else None(peak, Lang.T("PEAK TODAY"), Lang.T("No reading yet today"));

        Context(CpuTiles[2], Lang.T("LOAD"), CpuLoad, none);
        Context(CpuTiles[3], Lang.T("POWER"), CpuPower, none);
    }

    private void FillGpu()
    {
        var g = SelectedGpu;
        GpuMissing = g is not null && !EverRead(g.Temp) && !EverRead(g.HotSpot) && !ReadingsPending
            ? Lang.T($"The {g.Name} doesn't report a temperature.") : "";
        if (GpuMissing.Length > 0) return;
        string none = Lang.T("Not reported by this GPU");
        Warm(GpuTiles[0], Lang.T("HOT SPOT"), g?.HotSpot);
        Warm(GpuTiles[1], Lang.T("MEMORY JUNCTION"), g?.MemJunction);
        Context(GpuTiles[2], Lang.T("LOAD"), g?.Load, none);
        Context(GpuTiles[3], Lang.T("POWER"), g?.Power, none);

        void Warm(TempTile tile, string caption, SensorItem? s)
        {
            if (EverRead(s)) Heat(tile, caption, s!.Value, s.TempScale, s.RangeText, s.History, s.Version);
            else None(tile, caption, g is null ? "" : none);
        }
    }

    /// <summary>The die's own reading as its tile names it: "CCD1" on a Ryzen with one, "HOTTEST CCD" on one with two, "WARMEST CORE" elsewhere.</summary>
    private static string DieCaption(string sensor) =>
        sensor.StartsWith("CCD1", StringComparison.Ordinal) ? "CCD1" : sensor.StartsWith("CCDs", StringComparison.Ordinal) ? Lang.T("HOTTEST CCD") : Lang.T("WARMEST CORE");

    private static void Heat(TempTile t, string caption, double? value, string? scale, string sub, HistoryBuffer? source, long version)
    {
        (t.Caption, t.Value, t.Sub, t.Reading, t.Scale, t.Kind, t.Minimum, t.Maximum) =
            (caption, Units.TempShort(value), sub, value, scale, SensorKind.Temperature, null, null);
        (t.Source, t.Version) = (source, version);
    }

    private static void Context(TempTile t, string caption, SensorItem? s, string none)
    {
        if (!EverRead(s)) { None(t, caption, none); return; }
        bool load = s!.Kind == SensorKind.Load;
        (t.Caption, t.Value, t.Sub, t.Reading, t.Scale, t.Kind, t.Minimum, t.Maximum) =
            (caption, s.ShortValue, s.RangeText, null, null, s.Kind, load ? 0 : null, load ? 100 : null);
        (t.Source, t.Version) = (s.History, s.Version);
    }

    private static void None(TempTile t, string caption, string why)
    {
        (t.Caption, t.Value, t.Sub, t.Reading, t.Scale, t.Source) = (caption, "—", why, null, null, null);
    }

    // ── What was in front, in the history ──

    private IReadOnlyList<LaneStretch> _laneFronts = [], _zoomFronts = [];
    private List<SystemMinute> _zoomMinutes = [], _laneMinutes = [];
    private int _zoomMinuteStep;

    /// <summary>The lane's stretches for points this many seconds apart: the period's, or a zoom's finer ones; none on the last 5 minutes (nothing is in front for ten of them).</summary>
    public Func<int, IReadOnlyList<LaneStretch>> ChartFronts => step => ChartWindowSeconds is > 0 and < 3600 ? [] : step == _minuteStep ? _laneFronts : step == _zoomMinuteStep ? _zoomFronts : [];

    /// <summary>The apps in a stretch of the chart, for the line under it: only games on a week's lane and under the columns.</summary>
    public Func<long, long, int, IReadOnlyList<LaneApp>> ChartApps => (from, to, step) => step >= 86400 ? ColumnGames()
        : step == 3600 ? [.. HeatLane.Apps(ChartFronts(step), _laneMinutes, from, to).Where(a => a.IsGame)]
        : HeatLane.Apps(ChartFronts(step), step == _minuteStep ? _minutes : _zoomMinutes, from, to);

    /// <summary>The minutes of the days drawn by the hour (the lane is made of minutes), read with them.</summary>
    public void LoadLane(List<SystemMinute> minutes)
    {
        _laneMinutes = minutes;
        LaneChanged();
    }

    /// <summary>The hover of a stretch of the lane.</summary>
    public Func<LaneStretch, RichTip> ChartFrontTip => FrontTipOf;

    /// <summary>What the lane shows was read again.</summary>
    [ObservableProperty] private long _laneVersion;

    internal RichTip FrontTipOf(LaneStretch f)
    {
        DateTime from = DateTimeOffset.FromUnixTimeMilliseconds(f.From).LocalDateTime, to = DateTimeOffset.FromUnixTimeMilliseconds(f.To).LocalDateTime;
        string fmt = TimeText.Fit("h:mm tt");
        string start = (from.Date == DateTime.Today ? "" : from.ToString("ddd d MMM, ", CultureInfo.CurrentCulture)) + from.ToString(fmt, CultureInfo.CurrentCulture);
        string end = (to.Date == from.Date ? "" : to.ToString("ddd d MMM, ", CultureInfo.CurrentCulture)) + to.ToString(fmt, CultureInfo.CurrentCulture);
        string when = Lang.T($"{start} to {end}");
        var icon = Services.IconCache.Get(f.Path) is { } image ? new RichIcon(Image: image) : new RichIcon(Letter: f.Name.Length > 0 ? f.Name[..1].ToUpperInvariant() : "?");
        string Temps(double? avg, double? high) => avg is double a && high is double h ? Lang.T($"{Units.TempShort(a)} average, {Units.TempShort(h)} highest") : "—";
        static string Load(double? l) => l is double d ? $"{Math.Round(d):0}%" : "—";
        static string Watts(double? w) => w is double d ? $"{Math.Round(d):0} W" : "—";
        var heat = f.Heat;
        var rows = new List<RichRow>();
        if (heat?.CpuAvg is not null) rows.Add(new RichRow(Converters.ResourceBrushConverter.Of("CpuBrush") ?? System.Windows.Media.Brushes.Gray, "CPU", Temps(heat.CpuAvg, heat.CpuMax)));
        if (heat?.GpuAvg is not null) rows.Add(new RichRow(Converters.ResourceBrushConverter.Of("GpuBrush") ?? System.Windows.Media.Brushes.Gray, "GPU", Temps(heat.GpuAvg, heat.GpuMax)));
        var facts = new List<RichFact>();
        if (heat?.CpuLoad is not null || heat?.GpuLoad is not null) facts.AddRange([new(Lang.T("CPU LOAD"), Load(heat.CpuLoad)), new(Lang.T("GPU LOAD"), Load(heat.GpuLoad))]);
        if (heat?.CpuPower is not null || heat?.GpuPower is not null) facts.AddRange([new(Lang.T("CPU POWER"), Watts(heat.CpuPower)), new(Lang.T("GPU POWER"), Watts(heat.GpuPower))]);
        return new RichTip(f.Name)
        {
            SubIcon = icon, Sub = when,
            Big = f.Seconds > 0 ? Units.Duration(f.Seconds) : "", BigWord = f.Seconds > 0 ? Lang.T("in front") : "",
            Rows = rows, Facts = facts,
            Aside = f.IsGame ? GameUsual() : null,
        };
    }

    /// <summary>"Usual with a game in front, GPU 60° to 70°", for comparing a game's stretch with.</summary>
    private string? GameUsual() => HeatUsual is not { } u ? null
        : u.Gpu is { GameLow: double gl, GameHigh: double gh } ? Lang.T($"Usual with a game in front, GPU {UsualRange(gl, gh)}")
        : u.Cpu is { GameLow: double cl, GameHigh: double ch } ? Lang.T($"Usual with a game in front, CPU {UsualRange(cl, ch)}") : null;

    private static string UsualRange(double low, double high) => Lang.T($"{Units.TempShort(low)} to {Units.TempShort(high)}");

    /// <summary>What's usual for this PC at rest and with a game in front (read with the chart's history).</summary>
    public HeatUsual? HeatUsual { get; private set; }

    public void LoadHeatUsual(HeatUsual usual)
    {
        HeatUsual = usual;
        FindHot();
    }

    private void LaneChanged()
    {
        _laneFronts = _minuteStep == 3600 ? FrontsOf(_laneMinutes, LaneRule.Week) : _minuteStep == 60 ? FrontsOf(_minutes, LaneRule.Day) : [];
        if (ChartDetail is null && _zoomMinutes.Count > 0) (_zoomMinutes, _zoomFronts) = ([], []);
        LaneVersion++;
        FindHot();
    }

    private void ZoomLane(List<SystemMinute> minutes, int step)
    {
        (_zoomMinutes, _zoomMinuteStep) = (minutes, step);
        _zoomFronts = step == 60 ? FrontsOf(minutes, LaneRule.Day) : [];
        LaneVersion++;
    }

    private List<LaneStretch> FrontsOf(List<SystemMinute> minutes, LaneRule rule)
    {
        var fronts = AppsById is { } apps ? HeatLane.Fronts(minutes, apps, rule) : [];
        // Their icons, before the chart draws them.
        if (_tempsShown) foreach (var path in fronts.Select(f => f.Path).Distinct()) if (!Services.IconCache.Has(path)) _ = Task.Run(() => Services.IconCache.Get(path));
        // The minute going on isn't on record yet: the app still in front goes on to the chart's end.
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (fronts.Count > 0 && now - fronts[^1].To is > 0 and < 150_000 && Activity is { Present: true, Name: var front } && front == fronts[^1].Name)
            fronts[^1] = fronts[^1] with { To = now + 90_000 };
        return fronts;
    }

    /// <summary>The load, the power and the usual over a stretch of the chart, for its hover.</summary>
    public Func<long, long, HeatMore?> ChartMore => MoreFor;

    private HeatMore? MoreFor(long fromMs, long toMs)
    {
        long from = fromMs / 1000, to = (toMs + 999) / 1000;
        int i = _minutes.BinarySearch(new SystemMinute { Ts = from }, MinuteByTime.Instance);
        if (i < 0) i = ~i;
        var rows = new List<SystemMinute>();
        for (; i < _minutes.Count && _minutes[i].Ts < to; i++) rows.Add(_minutes[i]);
        // The minute still going on isn't on record yet: the last one is, while it's recent.
        if (rows.Count == 0 && _minutes.Count > 0 && from - _minutes[^1].Ts is >= 0 and <= 180) rows.Add(_minutes[^1]);
        if (rows.Count == 0) return null;
        double? Avg(Func<SystemMinute, double?> pick) => rows.Select(pick).OfType<double>().DefaultIfEmpty(double.NaN).Average() is var a && double.IsFinite(a) ? a : null;
        double? cpu = Avg(m => m.CpuLoad), gpu = Avg(m => m.GpuLoad);
        return new HeatMore(cpu, gpu, Avg(m => m.CpuPower), Avg(m => m.GpuPower), UsualWords(rows, cpu, gpu));
    }

    /// <summary>The usual for that kind of minute: with a game in front the GPU's, at rest the CPU's (the GPU's where the CPU gives none). Nothing for a busy minute without a game.</summary>
    private string? UsualWords(List<SystemMinute> rows, double? cpu, double? gpu)
    {
        if (HeatUsual is not { } u || _minuteStep != 60) return null;
        bool game = rows.Count(m => m.FgApp is long id && m.ActiveSec > 0 && AppsById is { } apps && apps.TryGetValue(id, out var a) && a.IsGame) * 2 > rows.Count;
        if (game) return GameUsual();
        if ((cpu ?? 0) >= LoadBands.IdleMaxLoad || (gpu ?? 0) >= LoadBands.IdleMaxLoad) return null;
        return u.Cpu is { RestLow: double rl, RestHigh: double rh } ? Lang.T($"Usual at rest, CPU {UsualRange(rl, rh)}")
            : u.Gpu is { RestLow: double grl, RestHigh: double grh } ? Lang.T($"Usual at rest, GPU {UsualRange(grl, grh)}") : null;
    }

    // ── Hot while doing little ──

    private HotStretch? _hot;
    /// <summary>"The CPU sat at 55° to 58° from 2:40 AM to 4:10 AM with 3% load, against its usual 39° to 42° at rest."; empty where the history shown has none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHot))]
    private string _hotText = "";
    public bool HasHot => HotText.Length > 0;
    /// <summary>The part's own icon colours in the line (theme brushes by name).</summary>
    [ObservableProperty] private string _hotInk = "CpuBrush";
    [ObservableProperty] private string _hotBack = "CpuSoftBrush";

    /// <summary>It's marked on the chart (a click on the line).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HotMark), nameof(HotLinkText))]
    private bool _hotMarked;

    public HeatMark? HotMark => HotMarked && _hot is { } h
        ? new HeatMark(new DateTimeOffset(h.From).ToUnixTimeMilliseconds(), new DateTimeOffset(h.To).ToUnixTimeMilliseconds(), h.Low, h.High, h.Part == Part.Gpu ? "GpuColor" : "CpuColor")
        : null;

    public string HotLinkText => HotMarked ? Lang.T("Shown on the chart") : Lang.T("Show on the chart");

    [RelayCommand]
    private void ToggleHot() => HotMarked = !HotMarked;

    /// <summary>Looks in the minutes the chart shows (not on the week, month and year, whose points are hours and days).</summary>
    private void FindHot()
    {
        HotStretch? found = null;
        if (HeatUsual is { } u && _minuteStep == 60 && _minutes.Count > 0)
        {
            var (from, to) = IsChartPaged ? ChartShownPeriod : (DateTime.Now.AddSeconds(-ChartWindowSeconds), DateTime.Now);
            long f = TimeUtil.ToUnix(from), t = TimeUtil.ToUnix(to);
            var shown = _minutes.Where(m => m.Ts >= f && m.Ts < t).ToList();
            found = HotAtRest.Find(shown, new RestReading(null, 0, u.Cpu.RestLow, u.Cpu.RestHigh), new RestReading(null, 0, u.Gpu.RestLow, u.Gpu.RestHigh));
        }
        // The same one a minute later (its end a little further) keeps its mark; another one starts unmarked.
        bool same = found is not null && _hot is not null && found.Part == _hot.Part && found.From == _hot.From;
        _hot = found;
        if (!same) HotMarked = false;
        HotText = found?.Words ?? "";
        (HotInk, HotBack) = found?.Part == Part.Gpu ? ("GpuBrush", "GpuSoftBrush") : ("CpuBrush", "CpuSoftBrush");
        OnPropertyChanged(nameof(HotMark));
    }
}
