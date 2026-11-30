using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using Rigsight.Core;
using Rigsight.Core.Reports;
using Rigsight.Models;

namespace Rigsight.ViewModels;

/// <summary>What a fan's "Follows" band scales: the GPU's heat, the CPU's, a set speed's range, or nothing to scale.</summary>
public enum FanBandKind { None, Gpu, Cpu, Set }

/// <summary>A fan's "Follows" band (1.24): what it follows, a line about it, and its scale's ends (°C, or rpm for a set speed).</summary>
/// <param name="Silent">Where the fans start, when it's known.</param>
public sealed record FanBand(FanBandKind Kind, string Title, string Note, double Low, double High, double? Silent = null);

// The live side of a fan's row (1.24, approved mock-up): the speed now against what it follows, and its last minute.
public sealed partial class FanCard
{
    /// <summary>A speed as the page says it: "1,506 RPM".</summary>
    public static string Rpm(double? v) => v is double r ? $"{Math.Max(0, Math.Round(r)):N0} RPM" : Units.Format(SensorKind.Fan, null);

    private FanBand? Band => Detail?.Band;

    partial void OnDetailChanged(FanDetail? value)
    {
        foreach (var name in new[] { nameof(BandKind), nameof(BandBrush), nameof(HasScale), nameof(ScaleLow), nameof(ScaleHigh), nameof(FillFrom), nameof(FillTo), nameof(HasSilent),
                     nameof(LowText), nameof(HighText), nameof(SilentText), nameof(IsRange), nameof(ScaleNow), nameof(ScaleNowText) })
            OnPropertyChanged(name);
    }

    public FanBandKind BandKind => Band?.Kind ?? FanBandKind.None;
    /// <summary>The band's colour: the GPU's cyan, else the CPU's blue (a theme brush's name).</summary>
    public string BandBrush => BandKind == FanBandKind.Gpu ? "GpuBrush" : "CpuBrush";

    // The reading its scale shows: the temperature of the chip it follows, or its own speed.
    private double? _cpuTemp, _gpuTemp;
    private double? Reading => BandKind switch { FanBandKind.Gpu => _gpuTemp, FanBandKind.Cpu => _cpuTemp, FanBandKind.Set => Value, _ => null };
    public bool HasScale => BandKind != FanBandKind.None && Reading is not null;
    public bool IsRange => BandKind == FanBandKind.Set;

    // A heat past the scale's end moves the end (a chip at 92°), a set speed keeps room either side of its range.
    private double Pad => Band is { } b ? Math.Max(20, (b.High - b.Low) / 3) : 0;
    public double ScaleLow => Band is not { } b ? 0 : IsRange ? b.Low - Pad : Math.Min(b.Low, Math.Floor((Reading ?? b.Low) / 10) * 10);
    public double ScaleHigh => Band is not { } b ? 1 : IsRange ? b.High + Pad : Math.Max(b.High, Math.Ceiling((Reading ?? b.High) / 10) * 10);
    public bool HasSilent => Band?.Silent is not null;
    public double FillFrom => Band is not { } b ? 0 : IsRange ? b.Low : b.Silent ?? ScaleLow;
    public double FillTo => Band is not { } b ? 1 : IsRange ? b.High : ScaleHigh;
    public string LowText => IsRange ? $"{Band!.Low:N0}" : Units.TempShort(ScaleLow);
    public string HighText => IsRange ? $"{Band!.High:N0}" : Units.TempShort(ScaleHigh);
    public string SilentText => Band?.Silent is double s ? Lang.T($"Silent point {Units.TempShort(s)}") : "";
    public double ScaleNow => Reading ?? double.NaN;
    public string ScaleNowText => Reading is not double r ? "" : BandKind switch
    {
        FanBandKind.Gpu => Lang.T($"GPU {Units.TempShort(Math.Round(r))} now"),
        FanBandKind.Cpu => Lang.T($"CPU {Units.TempShort(Math.Round(r))} now"),
        _ => Lang.T($"{r:N0} now"),
    };

    /// <summary>A fan's slowest and fastest today: "1,760 to 1,781 RPM today".</summary>
    public string RangeToday => Sensor.Min is double lo && Sensor.Max is double hi ? Lang.T($"{lo:N0} to {hi:N0} RPM today") : "";

    // ── The last minute ──

    /// <summary>The seconds of the trend.</summary>
    internal const int TrendSeconds = 60;

    private HistoryBuffer? _average;

    /// <summary>The line of the last minute: the fan's own readings, or a card's fans averaged as its big figure is.</summary>
    public HistoryBuffer Trend => IsGroup ? _average ??= Averaged() : Sensor.History;

    private HistoryBuffer Averaged()
    {
        var buffer = new HistoryBuffer(TrendSeconds * 4);
        var first = Sensors[0].History;
        for (int i = Math.Max(0, first.Count - TrendSeconds * 2); i < first.Count; i++)
        {
            long t = first.TimeAt(i);
            // Every fan's reading of that moment (they're read together).
            var values = Sensors.Select(s => s.History).Select(h => h.Count - (first.Count - i) is >= 0 and var k ? h.ValueAt(k) : double.NaN).Where(v => !double.IsNaN(v)).ToList();
            if (values.Count > 0) buffer.Add(t, values.Average());
        }
        return buffer;
    }

    /// <summary>The trend's scale: room over and under what it moved, at least 60 rpm, from 0 standing still.</summary>
    public double TrendLow { get; private set; }
    public double TrendHigh { get; private set; } = 100;

    /// <summary>Picked in the list: its line starts from its readings so far (only the picked fan's is kept up).</summary>
    internal void Picked()
    {
        _average = null;
        OnPropertyChanged(nameof(Trend));
    }

    internal void MoveLive(double? cpuTemp, double? gpuTemp)
    {
        (_cpuTemp, _gpuTemp) = (cpuTemp, gpuTemp);
        if (IsGroup && _average is { } average && Value is double v && Sensor.History.LastTime is > 0 and var at && at > average.LastTime) average.Add(at, v);
        var trend = Trend;
        double lo = double.MaxValue, hi = double.MinValue;
        for (int i = trend.Count - 1; i >= 0 && trend.LastTime - trend.TimeAt(i) <= TrendSeconds * 1000; i--)
        {
            double x = trend.ValueAt(i);
            if (double.IsNaN(x)) continue;
            (lo, hi) = (Math.Min(lo, x), Math.Max(hi, x));
        }
        (TrendLow, TrendHigh) = TrendScale(lo, hi);
        foreach (var name in new[] { nameof(TrendLow), nameof(TrendHigh), nameof(HasScale), nameof(ScaleLow), nameof(ScaleHigh), nameof(FillFrom), nameof(FillTo), nameof(LowText), nameof(HighText),
                     nameof(ScaleNow), nameof(ScaleNowText), nameof(RangeToday) })
            OnPropertyChanged(name);
    }

    internal static (double Low, double High) TrendScale(double lo, double hi)
    {
        if (lo > hi || hi <= 0) return (0, 100);
        double span = Math.Max(hi - lo, 60), low = Math.Max(0, lo - span * 0.25);
        return (low, low + span * 1.5);
    }
}
