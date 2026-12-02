using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Reports;
using Rigsight.Core.Stability;
using Rigsight.Models;

namespace Rigsight.ViewModels;

// The temperature history's long ranges, a point a day or a week (approved mock-up 2026-12-01), and the record's gaps on all of them.
public sealed partial class LiveData
{
    /// <summary>How many days a point of the history is; 0 where it's drawn from minutes or hours.</summary>
    public int ChartPointDays => HeatPoints.DaysOf(ChartWindowSeconds, _chartCustomFrom, _chartCustomTo);
    public bool IsChartPoints => ChartPointDays > 0;

    private IReadOnlyList<HeatPoint>? _points;
    private (int Days, DateTime From, DateTime To) _pointsOf;

    public bool ChartPointsPending => IsChartPoints && _points is null;

    /// <summary>What the long ranges' chart draws; null while it's being read.</summary>
    [ObservableProperty] private ReadingData? _pointsData;
    [ObservableProperty] private IReadOnlyList<LegendItem> _pointsLegend = [];

    /// <summary>The period has readings with a game in front: there are sides to choose from.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChartHasSides))]
    private bool _pointsHaveGames;
    public bool ChartHasSides => IsChartPoints && PointsHaveGames;

    /// <summary>Which of the time the points are of ("All", "Games", "Rest"), for as long as the app runs.</summary>
    [ObservableProperty] private string _chartSide = "Games";
    partial void OnChartSideChanged(string value) => ShowPoints();

    /// <summary>The least minutes a point needs to be drawn like the others: under it, it's hollow.</summary>
    internal const int FullMinutes = 30;

    /// <summary>The range's points, as read; <paramref name="days"/> and the period are what they were read for.</summary>
    public void LoadPoints(IReadOnlyList<HeatPoint> points, int days, DateTime from, DateTime to)
    {
        _pointsOf = (days, from, to);
        _points = points;
        PointsHaveGames = points.Any(c => c.Cpu?.Game is not null || c.Gpu?.Game is not null);
        if (_tempsShown) foreach (var path in points.SelectMany(c => c.Games).Select(g => g.Path).Distinct()) if (!Services.IconCache.Has(path)) _ = Task.Run(() => Services.IconCache.Get(path));
        ShowPoints();
        OnPropertyChanged(nameof(ChartPointsPending));
    }

    /// <summary>Another range was picked: what's shown isn't it.</summary>
    private void PointsRangeChanged()
    {
        OnPropertyChanged(nameof(ChartPointDays));
        OnPropertyChanged(nameof(IsChartPoints));
        OnPropertyChanged(nameof(ChartHasSides));
        OnPropertyChanged(nameof(ChartHasStops));
        var (from, to) = ChartPeriod;
        if (!IsChartPoints || _pointsOf != (ChartPointDays, from, to))
        {
            _points = null;
            (PointsData, PointsLegend) = (null, []);
        }
        OnPropertyChanged(nameof(ChartPointsPending));
    }

    private static readonly (Func<HeatPoint, HeatPart?> Part, string Name, string Ink)[] PointParts =
    [
        (c => c.Cpu, "CPU", "CpuBrush"), (c => c.Gpu, "GPU", "GpuBrush"), (c => c.Hot, Lang.Key("GPU hot spot"), "PurpleBrush"), (c => c.Mem, Lang.Key("GPU memory"), "PinkBrush"),
    ];

    private HeatSide? SideOf(HeatPart? part) => part is null ? null : !PointsHaveGames ? part.All : ChartSide switch { "Games" => part.Game, "Rest" => part.Rest, _ => part.All };

    private double StatOf(HeatSide s) => ChartPlot switch { ReadingStat.Highest => s.High, ReadingStat.Lowest => s.Low, _ => s.Average };

    /// <summary>The lines and the legend for the side and the figure chosen, in the unit shown.</summary>
    private void ShowPoints()
    {
        if (_points is not { } points || _pointsOf.Days == 0) return;
        var now = DateTime.Now;
        var lines = new List<ChartReading>();
        var legend = new List<LegendItem>();
        foreach (var (part, name, ink) in PointParts)
        {
            var sides = points.Select(p => SideOf(part(p))).ToList();
            if (!points.Any(p => part(p) is not null)) continue;
            var line = new List<ReadingPoint>();
            for (int i = 0; i < points.Count; i++)
                if (sides[i] is { } s) line.Add(new(i + 0.5, Units.Temp(StatOf(s)), Hollow: s.Minutes < FullMinutes || points[i].To > now));
            lines.Add(new ChartReading(ink, line, ink is "CpuBrush" or "GpuBrush" ? 2 : 1.5));
            var read = sides.OfType<HeatSide>().ToList();
            string figure = read.Count == 0 ? "—" : ReadingStat.Words(Units.TempShort(ChartPlot switch
            {
                ReadingStat.Highest => read.Max(s => s.High),
                ReadingStat.Lowest => read.Min(s => s.Low),
                _ => read.Sum(s => s.Average * s.Minutes) / read.Sum(s => s.Minutes),
            }), ChartPlot);
            legend.Add(new LegendItem(Lang.T(name), figure, ink));
        }
        if (points.Any(p => p.Stops.Count > 0)) legend.Add(new LegendItem(Lang.T("Sudden shut-off"), Mark: LegendMark.Stop));
        var starts = points.Select(p => p.From).ToList();
        PointsLegend = legend;
        PointsData = new ReadingData
        {
            Lines = lines, From = 0, To = points.Count, Gap = 1.01, Dots = true,
            Scale = ReadingScale.Temperatures(lines.SelectMany(l => l.Points).Select(p => p.Value)),
            Ticks = _pointsOf.Days == 1 ? ReadingChart.DayTicks(starts) : ReadingChart.WeekTicks(starts),
            Slots = [.. points.Select((p, i) => new ReadingSlot(i, i + 1, () => PointTip(p), p.Minutes > 0 ? () => OpenPoint(p) : null))],
            Stops = [.. points.Select((p, i) => (p, i)).Where(x => x.p.Stops.Count > 0).Select(x => x.i + 0.5)],
            Empty = ChartEmptyText ?? Wording.NotRecorded,
            Key = _pointsOf,
        };
    }

    /// <summary>A click on a point: that day, or that week.</summary>
    [RelayCommand]
    private void OpenPoint(HeatPoint? point)
    {
        if (point is null) return;
        var end = ReportBuilder.HourEnd(DateTime.Now);
        SetChartCustom(point.From, point.To < end ? point.To : end);
    }

    /// <summary>A day's or a week's hover.</summary>
    internal RichTip PointTip(HeatPoint c)
    {
        var culture = CultureInfo.CurrentCulture;
        bool day = (c.To - c.From).TotalDays < 2;
        string last = c.To.AddDays(-1).ToString("d MMM", culture), first = c.From.ToString("d MMM", culture);
        string title = day ? c.From.Date == DateTime.Today ? Lang.T("Today") : c.From.ToString("dddd d MMM", culture) : Lang.T($"{first} to {last}");
        if (c.Minutes == 0) return new RichTip(title) { Sub = c.Why == GapReason.ShutOff || c.Why == GapReason.Crashed ? PowerLog.Words(GapReason.Off) : PowerLog.Words(c.Why) ?? Wording.NotRecorded };

        var rows = new List<RichRow>();
        foreach (var (part, name, ink) in PointParts)
        {
            if (part(c) is null) continue;
            var brush = Converters.ResourceBrushConverter.Of(ink) ?? System.Windows.Media.Brushes.Gray;
            rows.Add(SideOf(part(c)) is { } s
                ? new RichRow(brush, Lang.T(name), ReadingStat.Words(Units.TempShort(StatOf(s)), ChartPlot), Lang.T($"{Units.TempShort(s.Low)} to {Units.TempShort(s.High)}"))
                : new RichRow(brush, Lang.T(name), ChartSide == "Games" ? Lang.T("No games") : "—"));
        }

        // Both sides, whichever the lines are of.
        static string Both(HeatSide? cpu, HeatSide? gpu) => string.Join(" · ", new[] { cpu is null ? null : $"CPU {Units.TempShort(cpu.Average)}", gpu is null ? null : $"GPU {Units.TempShort(gpu.Average)}" }.OfType<string>());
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

    /// <summary>The PC went down on its own somewhere in the period shown: its mark is in the legend.</summary>
    public bool ChartHasStops
    {
        get
        {
            var (from, to) = IsChartPaged ? ChartPeriod : (DateTime.Now.AddSeconds(-ChartWindowSeconds), DateTime.Now);
            return _recordGaps.Any(g => g.IsSudden && g.From >= from && g.From < to);
        }
    }

    /// <summary>The gaps of the period shown, to the minute, and why each is one.</summary>
    public void LoadGaps(IReadOnlyList<RecordGap> gaps)
    {
        _recordGaps = gaps;
        OnPropertyChanged(nameof(ChartHasStops));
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
