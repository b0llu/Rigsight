using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;
using Rigsight.Core.Protocol;

namespace Rigsight.ViewModels;

/// <summary>A key reading in Settings › Sensors: its figure now, or why there's none (<see cref="Why"/>).</summary>
public sealed partial class KeyReading(string name) : ObservableObject
{
    public string Name { get; } = name;
    [ObservableProperty] private string _value = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsRead))] private string? _why;
    public bool IsRead => Why is null;
}

/// <summary>The parts a key reading can be of: what keeps it from being read depends on it.</summary>
internal enum KeyPart { Cpu, Fans, Board, Gpu }

/// <summary>What Settings › Sensors judges the status by: the agent's word and what Windows says of the driver.</summary>
internal sealed record SensorFacts(bool Connected, bool Pending, bool Admin, bool Standard, SensorStatus? Status, int Read, int All)
{
    /// <summary>Windows' own word about the driver and Memory integrity; null until read (or not known).</summary>
    public bool? DriverInstalled { get; init; }
    public bool? DriverRunning { get; init; }
    public bool? MemoryIntegrity { get; init; }
}

/// <summary>
/// Settings › Sensors' status in words (1.24, mock-up "Settings, Sensors tab"): how many sensors are being read, what keeps
/// the rest from it, admin rights, the driver the CPU's readings come through and Memory integrity. Pure, so every state
/// can be tested.
/// </summary>
internal static class SensorWordsNow
{
    /// <summary>Everything that should be read is: the status has nothing to point at.</summary>
    public static bool IsWell(SensorFacts f) => f is { Connected: true, Admin: true, Status: { Driver: null, SafeMode: false, StoppedForMemory: false, Paused.Count: 0 } };

    public static string Title(SensorFacts f) =>
        !f.Connected ? Lang.T("Nothing is being read")
        : !f.Admin ? Lang.T($"{f.Read:N0} sensors are being read, without admin rights")
        : !IsWell(f) ? Lang.T($"{f.Read:N0} sensors are being read")
        // Listed, and giving nothing: never counted as read.
        : f.Read < f.All ? Lang.T($"{f.Read:N0} of {f.All:N0} sensors are being read")
        : Lang.T($"All {f.All:N0} sensors are being read");

    public static string? Text(SensorFacts f)
    {
        if (!f.Connected) return Lang.T("RigSight's background agent isn't running.");
        if (!f.Admin) return Lang.T("CPU, fan and motherboard sensors need them.");
        return (f.Status?.Driver, f.Status?.DriverInstall) switch
        {
            ("missing", "failed") when f.Status!.DriverInstallOffline => Lang.T("The PawnIO driver couldn't be installed without an internet connection."),
            ("missing", "failed") => Lang.T("The PawnIO driver couldn't be installed from here. Try again, or download and install it, and the CPU's temperature and power show up by themselves."),
            ("missing", "no-winget") => Lang.T("The PawnIO driver couldn't be installed from here. Download it, install it, and the CPU's temperature and power show up by themselves."),
            ("missing", _) => Lang.T("The CPU's temperature, power and clock need the PawnIO driver."),
            ("blocked", _) => f.MemoryIntegrity == true ? Lang.T("Memory integrity is keeping the PawnIO driver from loading.") : Lang.T("Windows is keeping the PawnIO driver from loading."),
            (not null, _) => Lang.T("The PawnIO driver isn't running. Restarting your PC or installing PawnIO again usually brings it back."),
            _ when f.Status is { SafeMode: true } or { StoppedForMemory: true } => Lang.T("Some sensors are off after a problem."),
            _ => null,
        };
    }

    public static string Driver(SensorFacts f) => f.Status?.Driver switch
    {
        "blocked" => Lang.T("PawnIO, installed, kept from loading"),
        "stopped" => Lang.T("PawnIO, installed, not running"),
        "missing" => Lang.T("PawnIO, not installed"),
        _ => (f.DriverInstalled, f.DriverRunning) switch
        {
            (false, _) => Lang.T("PawnIO, not installed"),
            (true, true) => Lang.T("PawnIO, installed and running"),
            _ => Lang.T("PawnIO, installed"),
        },
    };

    public static string? Integrity(SensorFacts f) => f.MemoryIntegrity is not bool on ? null
        : on && f.Status?.Driver == "blocked" ? Lang.T("On, keeping PawnIO from loading") : on ? Lang.T("On") : Lang.T("Off");

    /// <summary>Why a key reading isn't read; null when nothing on record keeps it from being.</summary>
    public static string? Why(KeyPart part, SensorFacts f)
    {
        if (part == KeyPart.Gpu) return null;
        if (!f.Admin) return Lang.T("Not read without admin rights");
        if (part != KeyPart.Cpu)
        {
            if (f.Status is { SafeMode: true } or { StoppedForMemory: true }) return Lang.T("Skipped for now");
            var apps = f.Status?.Paused.Where(p => p.Part == "Motherboard" || part == KeyPart.Fans && p.Part == "Fan hubs").SelectMany(p => p.Because).Distinct().ToList() ?? [];
            if (apps.Count > 0) return Lang.T($"Left to {Wording.JoinAnd(apps)}");
        }
        return f.Status?.Driver switch
        {
            "missing" => Lang.T("Needs the PawnIO driver"),
            "blocked" => f.MemoryIntegrity == true ? Lang.T("Kept off by Memory integrity") : Lang.T("Kept off by Windows"),
            "stopped" => Lang.T("The PawnIO driver isn't running"),
            _ => null,
        };
    }
}

// Settings › Sensors' status card (1.24): in place of the driver's notice, which spoke only when something was wrong.
public sealed partial class SettingsViewModel
{
    private LiveData? _live;
    private bool _agentPending = true, _agentConnected, _sensorsOnScreen;
    private bool? _driverInstalled, _driverRunning, _memoryIntegrity;

    /// <summary>The sidebar card's start or restart with admin (set by the shell).</summary>
    public ICommand? RestartAgent { get; private set; }

    internal void FollowSensors(LiveData live, ICommand restart)
    {
        _live = live;
        RestartAgent = restart;
        live.PropertyChanged += (_, e) =>
        {
            // Only while the tab is on screen; leaving the page stops it with the next reading.
            if (e.PropertyName == nameof(LiveData.Tick) && _sensorsOnScreen && IsSensors) RefreshStatus();
        };
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SensorStatus)) { IsCheckingDriver = false; _ = ReadDriverFactsAsync(); }
            // The tab changed (every property at once).
            else if (e.PropertyName is null or "" && IsSensors && _sensorsOnScreen) _ = ReadDriverFactsAsync();
        };
    }

    internal void AgentMoved(bool connected, bool pending)
    {
        (_agentConnected, _agentPending) = (connected, pending);
        IsWaitingForAdmin = false;
        OnPropertyChanged(nameof(ShowSensorsDot));
        RefreshStatus();
    }

    /// <summary>The Settings page came on screen, or went: its Sensors tab follows the readings only then.</summary>
    internal void SensorsShown(bool shown = true)
    {
        _sensorsOnScreen = shown;
        if (shown) _ = ReadDriverFactsAsync();
    }

    /// <summary>Tests tell what Windows would say (installed, running, Memory integrity).</summary>
    internal Func<(bool? Installed, bool? Running, bool? Integrity)>? DriverFactsForTest { get; set; }

    private async Task ReadDriverFactsAsync()
    {
        (_driverInstalled, _driverRunning, _memoryIntegrity) = DriverFactsForTest?.Invoke() ?? await Task.Run(() =>
            ((bool?)PawnIoDriver.Installed, (bool?)(PawnIoDriver.Running() == PawnIoDriver.State.Running), PawnIoDriver.MemoryIntegrity));
        RefreshStatus();
    }

    private SensorFacts Facts
    {
        get
        {
            var (read, all) = _live?.CountSensors() ?? (0, 0);
            return new SensorFacts(_agentConnected, _agentPending, AgentIsAdmin, StandardAccount, SensorStatus, read, all)
                { DriverInstalled = _driverInstalled, DriverRunning = _driverRunning, MemoryIntegrity = _memoryIntegrity };
        }
    }

    /// <summary>The agent is on its way, or hasn't said yet what it reads: a spinner, never a status.</summary>
    [ObservableProperty] private bool _sensorsLoading = true;
    [ObservableProperty] private bool _sensorsWell;
    /// <summary>The status needs a look: an amber sign (a standard account can't give admin rights, so there it's grey).</summary>
    [ObservableProperty] private bool _sensorsWarm;
    /// <summary>...and it hasn't been put off with "Not now": an amber edge.</summary>
    [ObservableProperty] private bool _sensorsPointed;
    [ObservableProperty] private string _sensorsTitle = "";
    [ObservableProperty] private string? _sensorsText;
    [ObservableProperty] private string _adminText = "";
    [ObservableProperty] private bool _adminWarm;
    [ObservableProperty] private string _driverFact = "";
    [ObservableProperty] private bool _driverWarm;
    [ObservableProperty] private string? _integrityFact;
    [ObservableProperty] private bool _integrityWarm;

    /// <summary>The dot on the Sensors tab: what needs a look, and an agent without the admin rights it could have.</summary>
    public bool ShowSensorsDot => SensorsNeedAttention || _agentConnected && !AgentIsAdmin && !StandardAccount;

    /// <summary>The key readings, in two columns; only those this PC has, or has a reason not to show.</summary>
    [ObservableProperty] private IReadOnlyList<KeyReading> _keyLeft = [];
    [ObservableProperty] private IReadOnlyList<KeyReading> _keyRight = [];
    private readonly Dictionary<string, KeyReading> _keys = [];

    // ── The buttons ──

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SensorsBusyText), nameof(IsSensorsBusy))] private bool _isCheckingDriver;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SensorsBusyText), nameof(IsSensorsBusy))] private bool _isWaitingForAdmin;
    public bool IsSensorsBusy => IsInstallingDriver || IsCheckingDriver || IsWaitingForAdmin;
    public string SensorsBusyText => IsInstallingDriver ? Lang.T("Installing it. This can take a minute or two.")
        : IsCheckingDriver ? Lang.T("Checking the driver again.") : IsWaitingForAdmin ? Lang.T("Waiting for Windows to ask for admin rights.") : "";

    public bool ShowSensorsStart => !_agentConnected && !_agentPending;
    public bool ShowSensorsAdmin => _agentConnected && !AgentIsAdmin && !StandardAccount && !IsSensorsBusy;
    /// <summary>Install, Try again or Download (<see cref="DriverButtonText"/>); a driver Windows keeps out gets Check again instead.</summary>
    public bool ShowDriverGet => _agentConnected && AgentIsAdmin && DriverTitle is not null && SensorStatus?.Driver != "blocked" && !IsSensorsBusy;
    public bool ShowDriverCheck => _agentConnected && AgentIsAdmin && SensorStatus?.Driver == "blocked" && !IsSensorsBusy;
    public bool ShowStatusDownload => ShowDriverDownload && !IsSensorsBusy;
    public bool ShowStatusNotNow => ShowDriverNotNow && _agentConnected && AgentIsAdmin && !IsSensorsBusy;
    public bool HasSensorsActions => IsSensorsBusy || ShowSensorsStart || ShowSensorsAdmin || ShowDriverGet || ShowDriverCheck;

    [RelayCommand]
    private void RestartWithAdmin()
    {
        bool admin = _agentConnected;
        RestartAgent?.Execute(null);
        // Over when the agent comes back (AgentMoved), or Windows' prompt was left for a while.
        if (admin) _ = BusyUntilAsync(() => IsWaitingForAdmin, v => { IsWaitingForAdmin = v; RefreshStatus(); }, seconds: 30);
    }

    [RelayCommand]
    private void CheckDriver()
    {
        if (!client.IsConnected) return;
        client.SendCommand("check-driver");
        _ = BusyUntilAsync(() => IsCheckingDriver, v => { IsCheckingDriver = v; RefreshStatus(); }, seconds: 10);
    }

    internal void RefreshStatus()
    {
        var f = Facts;
        SensorsLoading = f.Connected ? f.All == 0 || f.Status is null : f.Pending;
        SensorsWell = SensorWordsNow.IsWell(f);
        SensorsWarm = !SensorsLoading && !SensorsWell && !(f.Connected && f.Standard) && (!f.Connected || !f.Admin || f.Status?.Driver is not null || f.Status is { SafeMode: true } or { StoppedForMemory: true });
        SensorsPointed = SensorsWarm && (!f.Connected || !f.Admin || f.Status?.Driver is not null && (ShowDriverNotNow || IsSensorsBusy));
        SensorsTitle = SensorWordsNow.Title(f);
        SensorsText = SensorWordsNow.Text(f);
        AdminText = !f.Connected ? "—" : f.Admin ? Lang.T("Yes") : Lang.T("No");
        AdminWarm = f is { Connected: true, Admin: false, Standard: false };
        DriverFact = SensorWordsNow.Driver(f);
        DriverWarm = f.Connected && f.Admin && f.Status?.Driver is not null;
        IntegrityFact = SensorWordsNow.Integrity(f);
        IntegrityWarm = DriverWarm && f is { MemoryIntegrity: true, Status.Driver: "blocked" };
        RefreshKeys(f);
        foreach (var name in new[] { nameof(ShowSensorsStart), nameof(ShowSensorsAdmin), nameof(ShowDriverGet), nameof(ShowDriverCheck), nameof(ShowStatusDownload), nameof(ShowStatusNotNow),
                     nameof(HasSensorsActions), nameof(IsSensorsBusy), nameof(SensorsBusyText), nameof(ShowSensorsDot) })
            OnPropertyChanged(name);
    }

    private void RefreshKeys(SensorFacts f)
    {
        var rows = new List<KeyReading>();
        if (f.Connected && _live is { } live)
        {
            void Add(string name, KeyPart part, string? value, bool listed, string? none = null)
            {
                string? why = value is not null ? null : SensorWordsNow.Why(part, f) ?? (listed ? Lang.T("No reading") : none);
                if (value is null && why is null) return; // nothing this PC has, or ever gives
                if (!_keys.TryGetValue(name, out var row)) _keys[name] = row = new KeyReading(name);
                row.Value = value ?? "";
                row.Why = why;
                rows.Add(row);
            }
            static string? Figure(Models.SensorItem? s) => s?.Value is { } v ? Units.Short(s.Kind, v) : null;
            Add(Lang.T("CPU temperature"), KeyPart.Cpu, Figure(live.CpuTemp), live.CpuTemp is not null);
            Add(Lang.T("CPU power"), KeyPart.Cpu, Figure(live.CpuPower), live.CpuPower is not null);
            Add(Lang.T("CPU clock"), KeyPart.Cpu, Figure(live.CpuClock), live.CpuClock is not null);
            var fans = live.Fans.Where(x => x.Value is not null).ToList();
            int turning = fans.Count(x => x.Value > 0);
            Add(Lang.T("Fans"), KeyPart.Fans, fans.Count == 0 ? null : turning == 0 ? Lang.T("None spinning") : turning == 1 ? Lang.T("1 fan spinning") : Lang.T($"{turning} fans spinning"),
                live.Fans.Count > 0, f.All > 0 ? Lang.T("No fan sensor on this PC") : null);
            int board = live.BoardTemps.Count(x => x.Value is not null);
            Add(Lang.T("Motherboard temperatures"), KeyPart.Board, board == 0 ? null : board == 1 ? Lang.T("1 read") : Lang.T($"{board} read"), live.BoardTemps.Count > 0);
            Add(Lang.T("GPU temperature"), KeyPart.Gpu, Figure(live.GpuTemp), live.GpuTemp is not null);
            Add(Lang.T("GPU hot spot"), KeyPart.Gpu, Figure(live.GpuHotSpot), live.GpuHotSpot is not null);
            Add(Lang.T("GPU power"), KeyPart.Gpu, Figure(live.GpuPower), live.GpuPower is not null);
        }
        int half = (rows.Count + 1) / 2;
        KeyLeft = Models.Kept.Or(KeyLeft, rows.Take(half).ToList());
        KeyRight = Models.Kept.Or(KeyRight, rows.Skip(half).ToList());
    }
}
