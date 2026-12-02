using Rigsight.Core.Data;
using Rigsight.Core.Stability;

namespace Rigsight.Core.Reports;

/// <summary>A minute's temperatures, as a point is made of (°C; null: not read).</summary>
public readonly record struct HeatMinute(long Ts, long? App, int ActiveSec, double? Cpu, double? CpuLow, double? CpuHigh, double? Gpu, double? GpuLow, double? GpuHigh,
    double? Hot, double? HotLow, double? HotHigh, double? Mem, double? MemLow, double? MemHigh);

/// <summary>A reading over some of a day or a week (°C): its average, its highest and lowest, and the minutes they are of.</summary>
public sealed record HeatSide(double Average, double High, double Low, int Minutes);

/// <summary>A part's point: with a game in front, the rest of the time, and all of it.</summary>
public sealed record HeatPart(HeatSide? Game, HeatSide? Rest, HeatSide All);

/// <summary>A game played in a day or a week: how long it was in front and the highest temperatures then.</summary>
public sealed record HeatGame(long App, string Name, string? Path, int Seconds, double? CpuMax, double? GpuMax);

/// <summary>A day or a week of the temperature history; <paramref name="Why"/> is why there's nothing in it.</summary>
public sealed record HeatPoint(DateTime From, DateTime To, int Minutes, HeatPart? Cpu, HeatPart? Gpu, HeatPart? Hot, HeatPart? Mem,
    IReadOnlyList<HeatGame> Games, IReadOnlyList<RecordGap> Stops, GapReason Why);

/// <summary>
/// The temperature history's long ranges, a point a day or a week (one chart language, approved mock-up 2026-12-01): with a
/// game in front and the rest of the time apart, since a whole day's average mostly says how long was played.
/// </summary>
public static class HeatPoints
{
    /// <summary>The least minutes of a kind (with a game, without one) that make a point.</summary>
    public const int LeastMinutes = 10;

    /// <summary>The least a game was played in a column to be named in its hover.</summary>
    public const int LeastGameSeconds = 300;

    /// <summary>A day or a week before the first recorded one isn't shown, but there are never fewer than this.</summary>
    public const int LeastPoints = 7;

    /// <summary>How many days a point stands for on this range of the graph: 0 where it's drawn from minutes or hours.</summary>
    public static int DaysOf(int window, DateTime customFrom = default, DateTime customTo = default) => window switch
    {
        ChartRange.Month => 1,
        ChartRange.Year => 7,
        ChartRange.Custom => (customTo - customFrom).TotalDays switch { <= 14 => 0, <= 62 => 1, _ => 7 },
        _ => 0,
    };

    /// <summary>The starts and ends of the points of [from, to): days, or weeks from Monday, from the first recorded one on.</summary>
    public static List<(DateTime From, DateTime To)> Spans(DateTime from, DateTime to, int days, DateTime? firstRecorded)
    {
        DateTime Start(DateTime d) => days == 7 ? Wear.WeekOf(d) : d.Date;
        var first = Start(from);
        var last = Start(to.AddTicks(-1));
        if (firstRecorded is { } f && Start(f) > first) first = Start(f);
        var least = last.AddDays(-days * (LeastPoints - 1));
        if (first > least) first = least < Start(from) ? Start(from) : least;
        var spans = new List<(DateTime, DateTime)>();
        for (var d = first; d <= last; d = d.AddDays(days)) spans.Add((d, d.AddDays(days)));
        return spans;
    }

    public static List<HeatPoint> Of(IEnumerable<HeatMinute> minutes, IReadOnlyList<(DateTime From, DateTime To)> spans, IReadOnlyList<RecordGap> gaps,
        IReadOnlyDictionary<long, (string Name, string? Path, bool IsGame)> apps)
    {
        var sums = spans.Select(_ => new Sum()).ToList();
        var starts = spans.Select(s => TimeUtil.ToUnix(s.From)).ToArray();
        long end = spans.Count == 0 ? 0 : TimeUtil.ToUnix(spans[^1].To);
        int at = 0;
        foreach (var m in minutes)
        {
            if (spans.Count == 0 || m.Ts < starts[0] || m.Ts >= end) continue;
            while (at + 1 < starts.Length && m.Ts >= starts[at + 1]) at++;
            sums[at].Add(m, m.App is long id && m.ActiveSec > 0 && apps.TryGetValue(id, out var a) && a.IsGame);
        }
        var points = new List<HeatPoint>(spans.Count);
        for (int i = 0; i < spans.Count; i++)
        {
            var (from, to) = spans[i];
            var s = sums[i];
            var why = s.Minutes > 0 ? GapReason.Unknown
                : gaps.Where(g => g.From < to && g.To > from).OrderByDescending(g => Min(g.To, to) - Max(g.From, from)).FirstOrDefault()?.Reason ?? GapReason.Unknown;
            points.Add(new HeatPoint(from, to, s.Minutes, s.Cpu.Made(), s.Gpu.Made(), s.Hot.Made(), s.Mem.Made(),
                [.. s.Games.Where(g => g.Value.Seconds >= LeastGameSeconds && apps.ContainsKey(g.Key)).OrderByDescending(g => g.Value.Seconds)
                    .Select(g => new HeatGame(g.Key, apps[g.Key].Name, apps[g.Key].Path, g.Value.Seconds, g.Value.Cpu, g.Value.Gpu))],
                [.. gaps.Where(g => g.IsSudden && g.From >= from && g.From < to)], why));
        }
        return points;
    }

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    private sealed class Played
    {
        public int Seconds;
        public double? Cpu, Gpu;
    }

    private sealed class Sum
    {
        public int Minutes;
        public readonly PartSum Cpu = new(), Gpu = new(), Hot = new(), Mem = new();
        public readonly Dictionary<long, Played> Games = [];

        public void Add(HeatMinute m, bool game)
        {
            Minutes++;
            Cpu.Add(m.Cpu, m.CpuLow, m.CpuHigh, game);
            Gpu.Add(m.Gpu, m.GpuLow, m.GpuHigh, game);
            Hot.Add(m.Hot, m.HotLow, m.HotHigh, game);
            Mem.Add(m.Mem, m.MemLow, m.MemHigh, game);
            if (!game) return;
            if (!Games.TryGetValue(m.App!.Value, out var p)) Games[m.App.Value] = p = new Played();
            p.Seconds += Math.Min(60, m.ActiveSec);
            if ((m.CpuHigh ?? m.Cpu) is double c) p.Cpu = Math.Max(p.Cpu ?? c, c);
            if ((m.GpuHigh ?? m.Gpu) is double g) p.Gpu = Math.Max(p.Gpu ?? g, g);
        }
    }

    private sealed class PartSum
    {
        private readonly SideSum _game = new(), _rest = new();

        public void Add(double? value, double? low, double? high, bool game)
        {
            if (value is double v && double.IsFinite(v)) (game ? _game : _rest).Add(v, low ?? v, high ?? v);
        }

        public HeatPart? Made() => _game.N + _rest.N == 0 ? null
            : new HeatPart(_game.Made(LeastMinutes), _rest.Made(LeastMinutes), SideSum.Both(_game, _rest).Made(1)!);
    }

    private sealed class SideSum
    {
        public int N { get; private set; }
        private double _sum, _low = double.MaxValue, _high = double.MinValue;

        public void Add(double v, double low, double high)
        {
            N++;
            _sum += v;
            (_low, _high) = (Math.Min(_low, low), Math.Max(_high, high));
        }

        public HeatSide? Made(int least) => N < least ? null : new HeatSide(_sum / N, _high, _low, N);

        public static SideSum Both(SideSum a, SideSum b) =>
            new() { N = a.N + b.N, _sum = a._sum + b._sum, _low = Math.Min(a._low, b._low), _high = Math.Max(a._high, b._high) };
    }
}
