using Rigsight.Core.Data;
using Rigsight.Core.Reports;
using Rigsight.Core.Settings;

namespace Rigsight.Services;

// What the Temperatures page's history needs beside its temperatures (1.24).
public sealed partial class ReportService
{
    /// <summary>The columns of a long range (see <see cref="HeatColumns"/>), or null where it couldn't be read.</summary>
    public Task<List<HeatColumn>?> HeatColumnsAsync(DateTime from, DateTime to, int days, IReadOnlyList<Core.Stability.RecordGap> gaps,
        IReadOnlyDictionary<long, (string Name, string? Path, bool IsGame)> apps) => Run(db =>
    {
        var spans = HeatColumns.Spans(from, to, days, db.FirstMinuteTime() is long first ? TimeUtil.FromUnix(first) : null);
        return spans.Count == 0 ? [] : HeatColumns.Of(db.ReadHeatMinutes(Math.Max(TimeUtil.ToUnix(from), TimeUtil.ToUnix(spans[0].From)), Math.Min(TimeUtil.ToUnix(to), TimeUtil.NowUnix() + 60)), spans, gaps, apps);
    });

    /// <summary>Where the record has gaps in [from, to), to the minute (Unix seconds).</summary>
    public Task<List<(long From, long To)>?> RecordGapsAsync(long from, long to) => Run(db => db.GetRecordGaps(from, to));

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
