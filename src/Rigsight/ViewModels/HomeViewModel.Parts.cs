using CommunityToolkit.Mvvm.Input;
using Rigsight.Controls;
using Rigsight.Converters;
using Rigsight.Core;
using Rigsight.Core.Protocol;
using Rigsight.Core.Reports;
using Rigsight.Services;

namespace Rigsight.ViewModels;

// Home's parts by name with their readings now, under the date (1.24, mock-up "Home"), and what its tiles and rows open.
public sealed partial class HomeViewModel
{
    // ── Following the readings only while Home is on screen ──

    private bool _isShown, _followsLive;

    /// <summary>Home is on screen (set by the page): its live line follows the readings only then.</summary>
    public bool IsShown
    {
        get => _isShown;
        set
        {
            if (_isShown == value) return;
            _isShown = value;
            if (!_followsLive)
            {
                _followsLive = true;
                Live.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName is nameof(LiveData.StoppedAt) or nameof(LiveData.ReadingsPending) or nameof(LiveData.AgentWithoutAdmin) or nameof(LiveData.StandardAccount)) StateMoved();
                    if (!_isShown) return;
                    if (e.PropertyName == nameof(LiveData.Tick)) PartsMoved();
                    else if (e.PropertyName is nameof(LiveData.DriveUseSince)) _ = LoadCardsAsync();
                };
            }
            if (value) PartsMoved();
        }
    }

    private void PartsMoved()
    {
        KeepParts();
        OnPropertyChanged(nameof(CpuLabel));
        OnPropertyChanged(nameof(GpuLabel));
        OnPropertyChanged(nameof(ShowCpuFigure));
        OnPropertyChanged(nameof(ShowGpuFigure));
        OnPropertyChanged(nameof(ShowRamFigure));
        OnPropertyChanged(nameof(CpuNow));
        OnPropertyChanged(nameof(CpuNowTemp));
        OnPropertyChanged(nameof(CpuNowWord));
        OnPropertyChanged(nameof(ShowCpuPart));
        OnPropertyChanged(nameof(GpuNow));
        OnPropertyChanged(nameof(GpuNowTemp));
        OnPropertyChanged(nameof(GpuNowWord));
        OnPropertyChanged(nameof(ShowGpuPart));
        OnPropertyChanged(nameof(CpuRoom));
        OnPropertyChanged(nameof(GpuRoom));
        OnPropertyChanged(nameof(RamNow));
        OnPropertyChanged(nameof(RamRoom));
        OnPropertyChanged(nameof(RamOf));
        OnPropertyChanged(nameof(ShowRamPart));
        // An open hover moves with them; a closed one isn't asked.
        if (TipOpen == "cpu") OnPropertyChanged(nameof(CpuTip));
        if (TipOpen == "gpu") OnPropertyChanged(nameof(GpuTip));
        if (TipOpen == "ram") OnPropertyChanged(nameof(RamTip));
    }

    /// <summary>The agent stopped, came back, or its rights changed: what Home says of it, and the cards that depend on it.</summary>
    private void StateMoved()
    {
        OnPropertyChanged(nameof(NotRecordedText));
        OnPropertyChanged(nameof(CpuPeakUnread));
        PartsMoved();
        TilesFromHistory();
        if (_isShown) _ = LoadCardsAsync();
    }

    /// <summary>No agent since the window opened: the tiles say what the history has of today.</summary>
    private void TilesFromHistory()
    {
        if (Live.IsStopped && Today is { HasData: true } t)
            Live.TodayFromHistory(t.OnSec, t.ActiveSec, Math.Max(0, t.OnSec - t.ActiveSec), t.CpuTempPeak?.Value, t.GpuTempPeak?.Value);
    }

    // ── The parts ──

    /// <summary>"Not recorded since 9:41 PM" while the agent is off; null while it runs.</summary>
    public string? NotRecordedText => Live.StoppedAt is { } at ? AgentWords.NotRecordedSince(at, DateTime.Now) : null;

    private bool NoAdmin => Live.AgentWithoutAdmin || Live.StandardAccount;

    // The bar has its whole size from the first frame: until the agent has sent this PC's parts, the names it had last time,
    // each figure's room kept empty (it was built in three steps as the app opened, the user 2026-11-30).
    private HomePartsKept _kept = HomePartsKept.Read();

    public string CpuLabel => Live.HasHardware ? Live.CpuName : _kept.Cpu;
    public string GpuLabel => Live.HasHardware ? Live.GpuName : _kept.Gpu;
    private string RamTotal => Live.RamTotalText.Length > 0 ? Live.RamTotalText : _kept.Ram;

    public bool ShowCpuPart => Live.HasHardware ? Live.CpuLoad is not null || Live.CpuTemp is not null : _kept.Cpu.Length > 0;
    public bool ShowGpuPart => Live.HasHardware ? Live.GpuTemp is not null || Live.GpuLoad is not null : _kept.Gpu.Length > 0;
    public bool ShowRamPart => RamTotal.Length > 0;

    /// <summary>A figure's place is kept while readings are on their way; none while the agent is off, or where there's no reading to come.</summary>
    public bool ShowCpuFigure => !Live.IsStopped && (CpuNow.Length > 0 || Live.ReadingsPending);
    public bool ShowGpuFigure => !Live.IsStopped && (GpuNow.Length > 0 || Live.ReadingsPending);
    public bool ShowRamFigure => !Live.IsStopped && (RamNow.Length > 0 || Live.ReadingsPending);

    /// <summary>A gap this short (the window opening, the agent reached again) keeps the last reading instead of emptying the bar.</summary>
    private static readonly TimeSpan HoldFor = TimeSpan.FromSeconds(6);
    private (double? Temp, double? Load, long At) _cpuHeld, _gpuHeld;
    private (double? Used, long At) _ramHeld;

    private static (double? Temp, double? Load) Held(ref (double? Temp, double? Load, long At) held, double? temp, double? load)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (temp is not null || load is not null) held = (temp, load, now);
        else if (held.At == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(held.At) > HoldFor) return (null, null);
        return (held.Temp, held.Load);
    }

    private (double? Temp, double? Load) CpuReading => Live.IsStopped ? (null, null) : Held(ref _cpuHeld, Live.CpuTemp?.Value, Live.CpuLoad?.Value);
    private (double? Temp, double? Load) GpuReading => Live.IsStopped ? (null, null) : Held(ref _gpuHeld, Live.GpuTemp?.Value, Live.GpuLoad?.Value);
    private double? RamReading
    {
        get
        {
            if (Live.IsStopped) return null;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (Live.RamUsed?.Value is { } used) _ramHeld = (used, now);
            else if (_ramHeld.At == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(_ramHeld.At) > HoldFor) return null;
            return _ramHeld.Used;
        }
    }

    /// <summary>The parts as they are, kept for the next time the app opens.</summary>
    private void KeepParts()
    {
        if (!Live.HasHardware || Live.RamTotalText.Length == 0 || RamNow.Length == 0) return;
        var now = new HomePartsKept(ShowCpuPart ? Live.CpuName : "", ShowGpuPart ? Live.GpuName : "", Live.RamTotalText, RamRoom);
        // The room is the memory's own size, read a little differently each second: kept again only when the parts changed.
        if (now with { RamRoom = "" } == _kept with { RamRoom = "" } && _kept.RamRoom.Length == now.RamRoom.Length) return;
        _kept = now;
        now.Save();
    }

    public double? CpuNowTemp => CpuReading.Temp;
    /// <summary>"46°"; where the temperature isn't read, how busy it is ("12%", with <see cref="CpuNowWord"/>); empty while the agent is off.</summary>
    public string CpuNow => CpuNowTemp is { } t ? Units.TempShort(t) : CpuReading.Load is { } load ? Units.Short(SensorKind.Load, load) : "";
    public string CpuNowWord => CpuNow.Length > 0 && CpuNowTemp is null ? Lang.T("busy") : "";

    public double? GpuNowTemp => GpuReading.Temp;
    public string GpuNow => GpuNowTemp is { } t ? Units.TempShort(t) : GpuReading.Load is { } load ? Units.Short(SensorKind.Load, load) : "";
    public string GpuNowWord => GpuNow.Length > 0 && GpuNowTemp is null ? Lang.T("busy") : "";

    public string RamNow => RamReading is { } used ? Units.DataGb(used) : "";
    /// <summary>
    /// The widest each figure gets ("100°", 212° in °F, "100%", all the memory there is): its room under the date, so the
    /// parts beside it stay where they are whatever it reads (the user, 2026-11-30).
    /// </summary>
    public string CpuRoom => RoomOf(CpuNowTemp, CpuNow.Length == 0);
    public string GpuRoom => RoomOf(GpuNowTemp, GpuNow.Length == 0);
    public string RamRoom => Live.RamUsed?.Value is { } used && Live.RamAvailable?.Value is { } free ? Units.DataGb(used + free) : RamNow.Length > 0 && _kept.RamRoom.Length == 0 ? RamNow : _kept.RamRoom;
    private static string RoomOf(double? temp, bool pending) => temp is null && !pending ? Units.Short(SensorKind.Load, 100) : Units.TempShort(100);
    public string RamOf => ShowRamFigure ? Lang.T($"of {RamTotal}") : RamTotal;

    // ── Their hovers ──

    /// <summary>The part whose hover is open ("cpu", "gpu", "ram"), or null.</summary>
    private string? TipOpen { get; set; }

    /// <summary>A part's hover opened (null: closed): it says what's so now.</summary>
    public void OpenTip(string? part)
    {
        TipOpen = part;
        if (part is not null) PartsMoved();
    }

    private string? InFront => Live.IsStopped || Live.Activity is not { Name: { Length: > 0 } name, Present: true } ? null : Lang.T($"{name} in front");

    public RichTip CpuTip => PartTip(Lang.T("Click to open CPU."), Live.CpuName, CpuNowTemp, Live.CpuLoad, Live.CpuPower, Live.CpuClock, Lang.T("Clock"), Lang.T("CPU peak today"), Live.Today.CpuPeak, RestRange(gpu: false));
    public RichTip GpuTip => PartTip(Lang.T("Click to open GPU."), Live.GpuName, GpuNowTemp, Live.GpuLoad, Live.GpuPower, Live.GpuHotSpot, Lang.T("Hot spot"), Lang.T("GPU peak today"), Live.Today.GpuPeak, RestRange(gpu: true));

    private (double Low, double High)? RestRange(bool gpu) => Today?.Usual is { RestUsual: { } rest } usual && PcUsual.RestReady(rest.Minutes)
        ? gpu ? usual.RestGpuRange : usual.RestCpuRange : null;

    private RichTip PartTip(string foot, string name, double? temp, Models.SensorItem? load, Models.SensorItem? power, Models.SensorItem? third, string thirdLabel, string peakLabel, double? peak, (double Low, double High)? rest)
    {
        if (Live.IsStopped) return new RichTip(name) { Sub = NotRecordedText, Foot = foot };
        var facts = new List<RichFact>();
        bool unread = temp is null && NoAdmin && load is not null && name == Live.CpuName;
        if (unread)
        {
            string why = Lang.T("Not read without admin rights");
            facts.Add(new RichFact(Lang.T("Temperature"), why, Wide: true));
            facts.Add(new RichFact(Lang.T("Power"), why, Wide: true));
        }
        else
        {
            if (temp is not null && load?.Value is { } l) facts.Add(new RichFact(Lang.T("Load"), Units.Short(SensorKind.Load, l)));
            if (power?.Value is { } w) facts.Add(new RichFact(Lang.T("Power"), Units.Short(SensorKind.Power, w)));
            if (third?.Value is { } v) facts.Add(new RichFact(thirdLabel, Units.Short(third.Kind, v)));
            if (peak is { } p) facts.Add(new RichFact(peakLabel, Units.TempShort(p)));
        }
        string? aside = temp is null ? null
            : rest is { } r ? Units.TempShort(r.Low) == Units.TempShort(r.High) ? Lang.T($"Usual at rest {Units.TempShort(r.High)}.") : Lang.T($"Usual at rest {Units.TempShort(r.Low).TrimEnd('°')} to {Units.TempShort(r.High)}.")
            : Lang.T("Too soon to say what's usual at rest.");
        return new RichTip(name)
        {
            Sub = InFront,
            Big = temp is { } t ? Units.TempShort(t) : load?.Value is { } busy ? Units.Short(SensorKind.Load, busy) : "",
            BigWord = temp is not null ? Lang.T("right now") : load?.Value is not null ? Lang.T("busy right now") : "",
            Facts = facts, Aside = aside, Foot = foot,
        };
    }

    public RichTip RamTip => Live.IsStopped ? new RichTip(Lang.T("Memory")) { Sub = NotRecordedText, Foot = Lang.T("Click to open Memory.") } : new RichTip(Lang.T("Memory"))
    {
        Sub = Lang.T($"{Live.RamTotalText} in this PC"),
        Big = RamNow, BigWord = RamNow.Length > 0 ? Lang.T("in use right now") : "",
        Rows = [.. Live.TopMemory.Take(3).Select(p => new RichRow(ResourceBrushConverter.Of(p.Category is { } c ? ThemeManager.CategoryHex(c) : "MutedBrush") ?? System.Windows.Media.Brushes.Gray, p.Name, p.MemText))],
        Foot = Lang.T("Click to open Memory."),
    };

    // ── What the parts, tiles and rows open ──

    /// <summary>A page with an argument (the shell's Navigate; set by the window).</summary>
    public Action<string, string?>? NavigateTo { get; set; }

    /// <summary>Settings, on its Sensors tab (set by the window).</summary>
    public Action? OpenSensors { get; set; }

    /// <summary>The CPU tile has no figure because it isn't read: it opens Settings on Sensors, where the status says what to do.</summary>
    public bool CpuPeakUnread => Live.Today.CpuPeak is null && Live.AgentWithoutAdmin;

    [RelayCommand]
    private void OpenPart(string what)
    {
        string today = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        switch (what)
        {
            case "today": NavigateTo?.Invoke("reports", today); break;
            case "network": NavigateTo?.Invoke("network", today); break;
            case "cpu-peak" when CpuPeakUnread: OpenSensors?.Invoke(); break;
            case "cpu-peak": GoTo?.Invoke("cpu"); break;
            default: GoTo?.Invoke(what); break;
        }
    }

    /// <summary>A row of "Most used": the Apps page, on that app.</summary>
    [RelayCommand]
    private void OpenApp(AppStat app) => NavigateTo?.Invoke("apps", app.Exe);

    // ── "What stands out today" with nothing behind it yet ──

    /// <summary>Days of history before anything can stand out against the PC's other days.</summary>
    internal const int StandOutDays = 3;

    private bool TooSoonToStandOut => _firstDay is not { } first || (DateTime.Today - first).TotalDays < StandOutDays;

    /// <summary>In the place of "Nothing out of the ordinary so far." on the first days, which would compare with nothing.</summary>
    public IReadOnlyList<HomeLine> StandOutSoon => ShowNoInsights && TooSoonToStandOut ? [SoonLine] : [];
    private static readonly HomeLine SoonLine = new("\uE916", "FaintBrush", Lang.T("Too soon to say what stands out")) { TextBrush = "MutedBrush" };
    public bool ShowNothingOut => ShowNoInsights && !TooSoonToStandOut;

    /// <summary>The hover's own words for where the history can't be compared yet: the two kinds PC health adds in grey.</summary>
    private HealthGaps Gaps(HomeCards.Records? read)
    {
        bool temps = (Live.Today.CpuPeak ?? Live.Today.GpuPeak ?? Live.CpuTemp?.Value ?? Live.GpuTemp?.Value) is not null;
        return new HealthGaps(
            HeatTooSoon: temps && read?.HeatTooSoon == true,
            FansTooSoon: !NoAdmin && read?.FansTooSoon == true,
            FansUnread: NoAdmin && !Live.IsStopped,
            DriveUseSince: Live.DriveUseSince,
            ProblemsUnread: read?.ProblemsUnread == true);
    }
}
