using Rigsight.Core.Data;
using Rigsight.Core.Stability;

namespace Rigsight.Core.Reports;

/// <summary>A minute's temperatures, as a column is made of (°C; null: not read).</summary>
public readonly record struct HeatMinute(long Ts, long? App, int ActiveSec, double? Cpu, double? CpuLow, double? CpuHigh, double? Gpu, double? GpuLow, double? GpuHigh,
    double? Hot, double? HotLow, double? HotHigh, double? Mem, double? MemLow, double? MemHigh);

/// <summary>Where a reading sat for half of its time (from <paramref name="Q1"/> to <paramref name="Q3"/>), and its middle (°C).</summary>
public sealed record HeatBox(double Q1, double Middle, double Q3, int Minutes);

/// <summary>A part's column: with a game in front, the rest of the time, and the whole of it.</summary>
public sealed record HeatPart(HeatBox? Game, HeatBox? Rest, double Low, double Average, double High);

/// <summary>A game played in a column: how long it was in front and the highest temperatures then.</summary>
public sealed record HeatGame(long App, string Name, string? Path, int Seconds, double? CpuMax, double? GpuMax);

/// <summary>A day or a week of the temperature history; <paramref name="Why"/> is why there's nothing in it.</summary>
public sealed record HeatColumn(DateTime From, DateTime To, int Minutes, HeatPart? Cpu, HeatPart? Gpu, HeatPart? Hot, HeatPart? Mem,
    IReadOnlyList<HeatGame> Games, IReadOnlyList<RecordGap> Stops, GapReason Why);

/// <summary>
/// The temperature history's long ranges, a column a day or a week (approved mock-up 2026-11-30): 30 days of hours in four
/// lines were stripes that answered nothing. Each column says where each part sat with a game in front and the rest of
/// the time (half of its readings, not its ends: every day of a PC that plays goes from 40° to 82°), and what was played.
/// </summary>
public static class HeatColumns
{
    /// <summary>The least minutes of a kind (with a game, without one) that make a block.</summary>
    public const int LeastMinutes = 10;

    /// <summary>The least a game was played in a column to be named in it.</summary>
    public const int LeastGameSeconds = 300;

    /// <summary>A day or a week before the first recorded one isn't shown, but there are never fewer columns than this.</summary>
    public const int LeastColumns = 7;

    /// <summary>How many days a column stands for on this range of the graph: 0 where it's drawn as lines.</summary>
    public static int DaysOf(int window, DateTime customFrom = default, DateTime customTo = default) => window switch
    {
        ChartRange.Month => 1,
        ChartRange.Year => 7,
        ChartRange.Custom => (customTo - customFrom).TotalDays switch { <= 14 => 0, <= 62 => 1, _ => 7 },
        _ => 0,
    };

    /// <summary>The starts and ends of the columns of [from, to): days, or weeks from Monday, from the first recorded one on.</summary>
    public static List<(DateTime From, DateTime To)> Spans(DateTime from, DateTime to, int days, DateTime? firstRecorded)
    {
        DateTime Start(DateTime d) => days == 7 ? Wear.WeekOf(d) : d.Date;
        var first = Start(from);
        var last = Start(to.AddTicks(-1));
        if (firstRecorded is { } f && Start(f) > first) first = Start(f);
        var least = last.AddDays(-days * (LeastColumns - 1));
        if (first > least) first = least < Start(from) ? Start(from) : least;
        var spans = new List<(DateTime, DateTime)>();
        for (var d = first; d <= last; d = d.AddDays(days)) spans.Add((d, d.AddDays(days)));
        return spans;
    }

    public static List<HeatColumn> Of(IEnumerable<HeatMinute> minutes, IReadOnlyList<(DateTime From, DateTime To)> spans, IReadOnlyList<RecordGap> gaps,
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
        var columns = new List<HeatColumn>(spans.Count);
        for (int i = 0; i < spans.Count; i++)
        {
            var (from, to) = spans[i];
            var s = sums[i];
            var why = s.Minutes > 0 ? GapReason.Unknown
                : gaps.Where(g => g.From < to && g.To > from).OrderByDescending(g => Min(g.To, to) - Max(g.From, from)).FirstOrDefault()?.Reason ?? GapReason.Unknown;
            columns.Add(new HeatColumn(from, to, s.Minutes, s.Cpu.Made(), s.Gpu.Made(), s.Hot.Made(), s.Mem.Made(),
                [.. s.Games.Where(g => g.Value.Seconds >= LeastGameSeconds && apps.ContainsKey(g.Key)).OrderByDescending(g => g.Value.Seconds)
                    .Select(g => new HeatGame(g.Key, apps[g.Key].Name, apps[g.Key].Path, g.Value.Seconds, g.Value.Cpu, g.Value.Gpu))],
                [.. gaps.Where(g => g.IsSudden && g.From >= from && g.From < to)], why));
        }
        return columns;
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

    /// <summary>A part's minutes counted by the half degree: a year of them without keeping each.</summary>
    private sealed class PartSum
    {
        private const int Bins = 400; // -40° to 160°
        private int[]? _game, _rest;
        private int _games, _rests;
        private double _sum, _low = double.MaxValue, _high = double.MinValue;

        public void Add(double? value, double? low, double? high, bool game)
        {
            if (value is not double v || !double.IsFinite(v)) return;
            int bin = Math.Clamp((int)Math.Round((v + 40) * 2), 0, Bins - 1);
            if (game) { (_game ??= new int[Bins])[bin]++; _games++; }
            else { (_rest ??= new int[Bins])[bin]++; _rests++; }
            _sum += v;
            _low = Math.Min(_low, low ?? v);
            _high = Math.Max(_high, high ?? v);
        }

        public HeatPart? Made() => _games + _rests == 0 ? null
            : new HeatPart(Box(_game, _games), Box(_rest, _rests), _low, _sum / (_games + _rests), _high);

        private static HeatBox? Box(int[]? bins, int count)
        {
            if (bins is null || count < LeastMinutes) return null;
            double At(double share)
            {
                int want = (int)Math.Floor(share * (count - 1)), seen = 0;
                for (int i = 0; i < Bins; i++)
                    if ((seen += bins[i]) > want) return i / 2.0 - 40;
                return (Bins - 1) / 2.0 - 40;
            }
            return new HeatBox(At(0.25), At(0.5), At(0.75), count);
        }
    }

    /// <summary>The games of all the columns, longest in front first.</summary>
    public static List<LaneApp> Games(IReadOnlyList<HeatColumn> columns) =>
        [.. columns.SelectMany(c => c.Games).GroupBy(g => g.App).Select(g => new LaneApp(g.Key, g.First().Name, g.First().Path, true, g.Sum(x => x.Seconds), g.Max(x => x.CpuMax), g.Max(x => x.GpuMax)))
            .OrderByDescending(a => a.Seconds)];
}
