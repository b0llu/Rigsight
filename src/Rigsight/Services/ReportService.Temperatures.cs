using Rigsight.Core.Data;
using Rigsight.Core.Reports;
using Rigsight.Core.Settings;

namespace Rigsight.Services;

// What the Temperatures page's history needs beside its temperatures (1.24).
public sealed partial class ReportService
{
    /// <summary>The chart's hours (days) with each one's app in front, for the lane under it.</summary>
    private static List<SystemMinute> TempHours(RigsightDb db, long from, long to, bool byDay)
    {
        var rows = db.GetTempHours(from, to, byDay);
        if (rows.Count > 0) HeatLane.FillFront(rows, db.GetLaneFronts(from, to, byDay));
        return rows;
    }

    /// <summary>The CPU's and the GPU's usual at rest and with a game in front (see <see cref="HeatUsual"/>).</summary>
    public Task<HeatUsual?> HeatUsualAsync(string cpuName, string gpuName)
    {
        var s = Snapshot();
        return Run(db =>
        {
            var apps = db.LoadApps().ToDictionary(a => a.Id);
            var games = apps.Keys.Where(id => ReportBuilder.CategoryOf(apps, s, id) == AppCategory.Game).ToHashSet();
            return HeatUsual.Of(db, games, cpuName is "CPU" ? null : cpuName, gpuName is "GPU" ? null : gpuName, DateTime.Now);
        });
    }
}
