using Rigsight.Core.Data;
using Rigsight.Core.Parts;

namespace Rigsight.Core.Reports;

/// <summary>
/// A chip that sat hot while doing little (1.24, approved mock-up, the user check's R09): from when to when, the lowest and
/// highest of its minutes' averages, its average load, and its usual at rest it's set against.
/// </summary>
public sealed record HotStretch(Part Part, DateTime From, DateTime To, double Low, double High, double Load, double UsualLow, double UsualHigh)
{
    /// <summary>"The CPU sat at 55° to 58° from 2:40 AM to 4:10 AM with 3% load, against its usual 39° to 42° at rest." What was seen, with its figures, never why.</summary>
    public string Words
    {
        get
        {
            string low = Units.TempShort(Low), high = Units.TempShort(High), from = TimeText.At(From, "h:mm tt"), to = TimeText.At(To, "h:mm tt");
            string ul = Units.TempShort(UsualLow), uh = Units.TempShort(UsualHigh);
            int load = (int)Math.Round(Load);
            return Part == Part.Gpu
                ? low == high ? Lang.T($"The GPU sat at {low} from {from} to {to} with {load}% load, against its usual {ul} to {uh} at rest.")
                    : Lang.T($"The GPU sat at {low} to {high} from {from} to {to} with {load}% load, against its usual {ul} to {uh} at rest.")
                : low == high ? Lang.T($"The CPU sat at {low} from {from} to {to} with {load}% load, against its usual {ul} to {uh} at rest.")
                    : Lang.T($"The CPU sat at {low} to {high} from {from} to {to} with {load}% load, against its usual {ul} to {uh} at rest.");
        }
    }
}

/// <summary>
/// Finds it in the minutes the temperature chart has read: at least <see cref="LeastMinutes"/> minutes with under
/// <see cref="MostLoad"/>% load, nothing in front, and at least <see cref="Above"/>° over the top of its usual at rest.
/// </summary>
public static class HotAtRest
{
    public const int LeastMinutes = 30;
    public const double MostLoad = 10, Above = 10;

    /// <summary>A minute or two that don't fit (one busy for a moment, one not recorded) don't end a stretch; more do.</summary>
    private const int MostBetween = 2;

    /// <summary>The longest one in <paramref name="minutes"/> (the CPU's, where both are as long); null for none.</summary>
    /// <param name="inFront">Whether an app was in front and in use in a minute.</param>
    public static HotStretch? Find(IReadOnlyList<SystemMinute> minutes, RestReading cpu, RestReading gpu, Func<SystemMinute, bool>? inFront = null)
    {
        inFront ??= static m => m.FgApp is not null && m.ActiveSec > 0;
        HotStretch? One(Part part, RestReading usual, Func<SystemMinute, double?> temp, Func<SystemMinute, double?> load)
        {
            if (usual.UsualLow is not double low || usual.UsualHigh is not double high) return null;
            List<SystemMinute>? best = null;
            var run = new List<SystemMinute>();
            void End()
            {
                if (run.Count >= LeastMinutes && (best is null || run.Count > best.Count)) best = run;
                run = [];
            }
            foreach (var m in minutes)
            {
                bool fits = temp(m) is double t && t >= high + Above && load(m) is double l && l < MostLoad
                    // Both chips at rest: a CPU warmed by a busy GPU beside it isn't doing little.
                    && (m.CpuLoad ?? 0) < MostLoad && (m.GpuLoad ?? 0) < MostLoad && !inFront(m);
                if (!fits) continue;
                if (run.Count > 0 && m.Ts - run[^1].Ts > (MostBetween + 1) * 60) End();
                run.Add(m);
            }
            End();
            if (best is null) return null;
            return new HotStretch(part, TimeUtil.FromUnix(best[0].Ts), TimeUtil.FromUnix(best[^1].Ts + 60),
                best.Min(m => temp(m)!.Value), best.Max(m => temp(m)!.Value), best.Average(m => load(m)!.Value), low, high);
        }
        var c = One(Part.Cpu, cpu, m => m.CpuTemp, m => m.CpuLoad);
        var g = One(Part.Gpu, gpu, m => m.GpuTemp, m => m.GpuLoad);
        return c is null ? g : g is null ? c : g.To - g.From > c.To - c.From ? g : c;
    }
}
