using Rigsight.Core.Data;
using Rigsight.Core.Parts;

namespace Rigsight.Core.Reports;

/// <summary>What's usual for the CPU's and the GPU's temperature, at rest and with a game in front (see <see cref="PartUsual"/>), for the Temperatures page (1.24).</summary>
public sealed record HeatUsual(PartUsual Cpu, PartUsual Gpu)
{
    /// <summary>From the 30 days before today, each part's only since it came in.</summary>
    public static HeatUsual Of(RigsightDb db, IReadOnlyCollection<long> games, string? cpuName, string? gpuName, DateTime now)
    {
        var days = db.GetHeatDays(TimeUtil.ToUnix(now.Date.AddDays(-RestTemps.LookBackDays)), TimeUtil.ToUnix(now.Date.AddDays(1)));
        var changes = db.GetChanges(0, long.MaxValue / 2);
        PartUsual One(Part part, string? name) =>
            PartReport.UsualOf(PartReport.SinceSwap(days, PartEvents.Of(part, changes, null, name).Swaps.LastOrDefault(s => s.At <= now)), part, games, now);
        return new HeatUsual(One(Part.Cpu, cpuName), One(Part.Gpu, gpuName));
    }
}
