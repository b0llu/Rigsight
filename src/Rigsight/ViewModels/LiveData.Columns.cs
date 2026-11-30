using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Reports;
using Rigsight.Core.Stability;
using Rigsight.Models;

namespace Rigsight.ViewModels;

// The temperature history's long ranges as columns (approved mock-up 2026-11-30), and the record's gaps on all of them.
public sealed partial class LiveData
{
    /// <summary>How many days a column of the history is; 0 where it's drawn as lines.</summary>
    public int ChartColumnDays => HeatColumns.DaysOf(ChartWindowSeconds, _chartCustomFrom, _chartCustomTo);
    public bool IsChartColumns => ChartColumnDays > 0;

    /// <summary>The columns shown; null while they're being read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChartColumnsPending))]
    private IReadOnlyList<HeatColumn>? _chartColumns;
    private (int Days, DateTime From, DateTime To) _columnsOf;

    public bool ChartColumnsPending => IsChartColumns && ChartColumns is null;

    /// <summary>Some column has readings with a game in front: the two kinds of block are told apart.</summary>
    [ObservableProperty] private bool _columnsHaveGames;
    [ObservableProperty] private bool _columnsHaveHot;
    [ObservableProperty] private bool _columnsHaveMem;
    public bool ColumnsHaveChoice => ColumnsHaveHot || ColumnsHaveMem;

    /// <summary>What the lower plot shows ("Gpu", "Hot", "Mem"), for as long as the app runs.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ColumnsLowerShown))]
    private string _columnsLower = "Gpu";
    /// <summary>The same, or the GPU where the period has none of it.</summary>
    public string ColumnsLowerShown => ColumnsLower == "Hot" && !ColumnsHaveHot || ColumnsLower == "Mem" && !ColumnsHaveMem ? "Gpu" : ColumnsLower;

    /// <summary>The range's columns, as read; <paramref name="days"/> and the period are what they were read for.</summary>
    public void LoadColumns(IReadOnlyList<HeatColumn> columns, int days, DateTime from, DateTime to)
    {
        _columnsOf = (days, from, to);
        bool any(Func<HeatColumn, HeatPart?> part) => columns.Any(c => part(c) is not null);
        ColumnsHaveGames = columns.Any(c => c.Cpu?.Game is not null || c.Gpu?.Game is not null);
        ColumnsHaveHot = any(c => c.Hot);
        ColumnsHaveMem = any(c => c.Mem);
        OnPropertyChanged(nameof(ColumnsHaveChoice));
        OnPropertyChanged(nameof(ColumnsLowerShown));
        if (_tempsShown) foreach (var path in columns.SelectMany(c => c.Games).Select(g => g.Path).Distinct()) if (!Services.IconCache.Has(path)) _ = Task.Run(() => Services.IconCache.Get(path));
        ChartColumns = columns;
        LaneVersion++;
    }

    /// <summary>Another range was picked: what's shown isn't it.</summary>
    private void ColumnsRangeChanged()
    {
        OnPropertyChanged(nameof(ChartColumnDays));
        OnPropertyChanged(nameof(IsChartColumns));
        var (from, to) = ChartPeriod;
        if (!IsChartColumns || _columnsOf != (ChartColumnDays, from, to)) ChartColumns = null;
        OnPropertyChanged(nameof(ChartColumnsPending));
    }

    /// <summary>The least a game was played in the period to be named under the columns, and how many are.</summary>
    internal const int NamedSeconds = 1800, NamedGames = 9;

    private List<LaneApp> ColumnGames() => ChartColumns is { } c ? [.. HeatColumns.Games(c).Where(g => g.Seconds >= NamedSeconds).Take(NamedGames)] : [];

    /// <summary>A click on a column: that day, or that week, as lines.</summary>
    [RelayCommand]
    private void OpenColumn(HeatColumn? column)
    {
        if (column is null) return;
        var end = ReportBuilder.HourEnd(DateTime.Now);
        SetChartCustom(column.From, column.To < end ? column.To : end);
    }

    /// <summary>A column's hover.</summary>
    public Func<HeatColumn, RichTip> ChartColumnTip => ColumnTip;

    internal RichTip ColumnTip(HeatColumn c)
    {
        var culture = CultureInfo.CurrentCulture;
        bool day = (c.To - c.From).TotalDays < 2;
        string last = c.To.AddDays(-1).ToString("d MMM", culture), first = c.From.ToString("d MMM", culture);
        string title = day ? c.From.ToString("dddd d MMM", culture) : Lang.T($"{first} to {last}");
        if (c.Minutes == 0) return new RichTip(title) { Sub = c.Why == GapReason.ShutOff || c.Why == GapReason.Crashed ? PowerLog.Words(GapReason.Off) : PowerLog.Words(c.Why) ?? Wording.NotRecorded };

        static System.Windows.Media.Brush Ink(string key) => Converters.ResourceBrushConverter.Of(key) ?? System.Windows.Media.Brushes.Gray;
        var rows = new List<RichRow>();
        void Row(string name, string ink, HeatPart? p)
        {
            if (p is null) return;
            rows.Add(new RichRow(Ink(ink), name, Lang.T($"{Units.TempShort(p.Average)} average"), Lang.T($"{Units.TempShort(p.Low)} to {Units.TempShort(p.High)}")));
        }
        Row("CPU", "CpuBrush", c.Cpu);
        Row("GPU", "GpuBrush", c.Gpu);
        Row(Lang.T("GPU hot spot"), "PurpleBrush", c.Hot);
        Row(Lang.T("GPU memory"), "PinkBrush", c.Mem);

        // The blocks' middles, as they're drawn.
        static string Both(HeatBox? cpu, HeatBox? gpu) => string.Join(" · ", new[] { cpu is null ? null : $"CPU {Units.TempShort(cpu.Middle)}", gpu is null ? null : $"GPU {Units.TempShort(gpu.Middle)}" }.OfType<string>());
        var facts = new List<RichFact>();
        if (Both(c.Cpu?.Game, c.Gpu?.Game) is { Length: > 0 } game)
        {
            facts.Add(new(Lang.T("With a game in front"), game));
            if (Both(c.Cpu?.Rest, c.Gpu?.Rest) is { Length: > 0 } rest) facts.Add(new(Lang.T("The rest of the time"), rest));
        }
        var notes = new List<RichNote>();
        if (c.Games.Count > 0)
            notes.Add(new RichNote(Lang.T("GAMES"), [.. c.Games.Take(3).Select(g => new RichItem(Services.IconCache.Get(g.Path) is { } image ? new RichIcon(Image: image) : new RichIcon(Letter: g.Name.Length > 0 ? g.Name[..1].ToUpperInvariant() : "?"),
                g.Name, Units.Duration(g.Seconds)))]));
        foreach (var kind in c.Stops.GroupBy(s => s.Reason))
            notes.Add(new RichNote((PowerLog.Words(kind.Key) ?? "").ToUpper(culture), [.. kind.Take(3).Select(s => new RichItem(null, Moment(s.From, day), Lang.T($"back on {Moment(s.To, s.To.Date == s.From.Date)}")))]));
        return new RichTip(title)
        {
            Sub = Lang.T($"{Units.Duration(c.Minutes * 60)} on record"), Rows = rows, Facts = facts, Notes = notes,
            Foot = day ? Lang.T("Click to open this day") : Lang.T("Click to open this week"),
        };
    }

    private static string Moment(DateTime t, bool timeOnly) =>
        timeOnly ? t.ToString(TimeText.Fit("h:mm tt"), CultureInfo.CurrentCulture) : t.ToString(TimeText.Fit("ddd d MMM, h:mm tt"), CultureInfo.CurrentCulture);

    // ── Where the record has gaps ──

    private IReadOnlyList<RecordGap> _recordGaps = [];

    /// <summary>The gaps of the period shown, to the minute, and why each is one.</summary>
    public void LoadGaps(IReadOnlyList<RecordGap> gaps)
    {
        _recordGaps = gaps;
        Tick++;
    }

    private static DateTime Local(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;

    /// <summary>The gap most of a stretch of the graph is in (Unix milliseconds): on hours, the graph's own ends are up to an hour out.</summary>
    internal RecordGap? GapIn(long fromMs, long toMs)
    {
        DateTime from = Local(fromMs), to = Local(toMs);
        return _recordGaps.Where(g => g.From < to && g.To > from).MaxBy(g => (g.To < to ? g.To : to) - (g.From > from ? g.From : from));
    }

    public Func<long, long, RecordGap?> ChartGapOf => GapIn;

    /// <summary>The moments in a stretch of the graph where the PC went down on its own.</summary>
    public Func<long, long, IReadOnlyList<RecordGap>> ChartStops => (from, to) => [.. _recordGaps.Where(g => g.IsSudden && g.From >= Local(from) && g.From < Local(to))];

    /// <summary>Why a stretch of the temperature graph has nothing recorded (its ends in Unix milliseconds), from what Windows logged.</summary>
    public Func<long, long, GapReason> ChartGapReason => (from, to) => GapIn(from, to)?.Reason ?? GapReason.Unknown;
}
