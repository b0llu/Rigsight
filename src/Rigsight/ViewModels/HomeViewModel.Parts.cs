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
                    if (e.PropertyName is nameof(LiveData.StoppedAt) or nameof(LiveData.AgentWithoutAdmin) or nameof(LiveData.StandardAccount)) StateMoved();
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
        OnPropertyChanged(nameof(CpuNow));
        OnPropertyChanged(nameof(CpuNowTemp));
        OnPropertyChanged(nameof(CpuNowWord));
        OnPropertyChanged(nameof(ShowCpuPart));
        OnPropertyChanged(nameof(GpuNow));
        OnPropertyChanged(nameof(GpuNowTemp));
        OnPropertyChanged(nameof(GpuNowWord));
        OnPropertyChanged(nameof(ShowGpuPart));
        OnPropertyChanged(nameof(RamNow));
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

    /// <summary>How far a temperature moves to light up: 5°, 9 in °F.</summary>
    public double LitDegrees => Units.Fahrenheit ? 9 : 5;

    /// <summary>"Not recorded since 9:41 PM" while the agent is off; null while it runs.</summary>
    public string? NotRecordedText => Live.StoppedAt is { } at ? AgentWords.NotRecordedSince(at, DateTime.Now) : null;

    private bool NoAdmin => Live.AgentWithoutAdmin || Live.StandardAccount;

    public bool ShowCpuPart => Live.CpuLoad is not null || Live.CpuTemp is not null;
    public bool ShowGpuPart => Live.GpuTemp is not null || Live.GpuLoad is not null;
    public bool ShowRamPart => Live.RamTotalText.Length > 0;

    public double? CpuNowTemp => Live.IsStopped ? null : Live.CpuTemp?.Value;
    /// <summary>"46°"; where the temperature isn't read, how busy it is ("12%", with <see cref="CpuNowWord"/>); empty while the agent is off.</summary>
    public string CpuNow => Live.IsStopped ? "" : CpuNowTemp is { } t ? Units.TempShort(t) : Live.CpuLoad?.Value is { } load ? Units.Short(SensorKind.Load, load) : "";
    public string CpuNowWord => CpuNow.Length > 0 && CpuNowTemp is null ? Lang.T("busy") : "";

    public double? GpuNowTemp => Live.IsStopped ? null : Live.GpuTemp?.Value;
    public string GpuNow => Live.IsStopped ? "" : GpuNowTemp is { } t ? Units.TempShort(t) : Live.GpuLoad?.Value is { } load ? Units.Short(SensorKind.Load, load) : "";
    public string GpuNowWord => GpuNow.Length > 0 && GpuNowTemp is null ? Lang.T("busy") : "";

    public string RamNow => Live.IsStopped || Live.RamUsed?.Value is not { } used ? "" : Units.DataGb(used);
    public string RamOf => RamNow.Length > 0 ? Lang.T($"of {Live.RamTotalText}") : Live.RamTotalText;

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

    public RichTip CpuTip => PartTip(Live.CpuName, CpuNowTemp, Live.CpuLoad, Live.CpuPower, Live.CpuClock, Lang.T("Clock"), Lang.T("CPU peak today"), Live.Today.CpuPeak, RestRange(gpu: false));
    public RichTip GpuTip => PartTip(Live.GpuName, GpuNowTemp, Live.GpuLoad, Live.GpuPower, Live.GpuHotSpot, Lang.T("Hot spot"), Lang.T("GPU peak today"), Live.Today.GpuPeak, RestRange(gpu: true));

    private (double Low, double High)? RestRange(bool gpu) => Today?.Usual is { RestUsual: { } rest } usual && PcUsual.RestReady(rest.Minutes)
        ? gpu ? usual.RestGpuRange : usual.RestCpuRange : null;

    private RichTip PartTip(string name, double? temp, Models.SensorItem? load, Models.SensorItem? power, Models.SensorItem? third, string thirdLabel, string peakLabel, double? peak, (double Low, double High)? rest)
    {
        string foot = Lang.T("Click to open CPU & GPU.");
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
