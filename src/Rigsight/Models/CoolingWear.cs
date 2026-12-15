using System.Globalization;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Reports;

namespace Rigsight.Models;

/// <summary>
/// One part on the Temperatures page's "Over the months" (approved mock-up, 2026-11-14): how far it climbs above its
/// resting temperature under the same load, week by week or month by month, against its usual band from its first weeks.
/// </summary>
public sealed record CoolingPart
{
    public required string Name { get; init; }
    /// <summary>The part's own colour (a theme brush's name).</summary>
    public required string Brush { get; init; }
    public required WearRow Row { get; init; }
    /// <summary>The points drawn: the last weeks, or each month.</summary>
    public IReadOnlyList<WearWeek> Points { get; init; } = [];
    public bool ByMonth { get; init; }
    /// <summary>The part's full name, under the hover's title.</summary>
    public string FullName { get; init; } = "";
    /// <summary>Its power needs admin rights RigSight hasn't (else it gives none at all).</summary>
    public bool NeedsAdmin { get; init; }
    /// <summary>How many of <see cref="Points"/>, from the first, are an older part's (faint, before the line of the new one).</summary>
    public int OldCount { get; init; }
    private bool IsGpu => Brush == "GpuBrush";
    private string NewShort => Row.NewName is { Length: > 0 } n ? Core.Parts.PartMarks.Short(IsGpu ? Core.Parts.Part.Gpu : Core.Parts.Part.Cpu, n) : "";
    /// <summary>"New GPU" over the line where the new part came in; empty without one.</summary>
    public string SwapLabel => OldCount == 0 ? "" : IsGpu ? Lang.T("New GPU") : Lang.T("New CPU");

    /// <summary>The chart's scale, its own (see <see cref="CoolingCard.Of"/>).</summary>
    public double ScaleLow { get; init; } = double.NaN;
    public double ScaleSpan { get; init; } = 8;

    /// <summary>Warmer than its usual band for two weeks running: the figure, the start of the line and the last point go amber.</summary>
    public bool IsWarmer => Row is { State: WearState.Moved, Now: double now, Then: double then } && now > then;

    /// <summary>The gap now: the last two weeks', or the one week a new part has so far.</summary>
    public string BigText => Row.Now is double now ? Units.TempGap(now) : Points.Count > OldCount ? Units.TempGap(Points[^1].Value) : "—";

    private TryBlockView? _try;
    /// <summary>What to try under a part that runs warmer (1.21.0): dust, its fan, the paste.</summary>
    public TryBlockView? Try => IsWarmer ? _try ??= new TryBlockView(Core.Advice.WhatToTry.Heat(Brush == "GpuBrush",
        Lang.T($"My {Name} climbs {BigText} above its resting temperature under the same load. {LeadText}{TailText}."))) : null;

    /// <summary>"Up 4° since late September," in amber when warmer; empty when it hasn't moved.</summary>
    public string LeadText => Row is { State: WearState.Moved, Now: double now, Then: double then, ThenDate: DateTime since }
        ? (now > then ? Lang.T($"Up {Units.TempGap(now - then)} since {Wear.WhenSaid(since)},") : Lang.T($"Down {Units.TempGap(then - now)} since {Wear.WhenSaid(since)},")) + " "
        : "";

    public string TailText => Row.State switch
    {
        WearState.Moved => Row.WeeksOutside == 1 ? Lang.T("for a week now") : Lang.T($"for {Row.WeeksOutside} weeks now"),
        WearState.Steady when Row.ThenDate is DateTime since => Lang.T($"The same as in its first weeks, {Wear.WhenSaid(since)}"),
        // No power to find the same load by (1.24): never "too soon", which would stay for ever.
        _ when Row.NoPower => NeedsAdmin ? Lang.T($"Not compared, since {Name} power needs admin rights on this PC.")
            : IsGpu ? Lang.T("Not compared, since your GPU doesn't report its power.") : Lang.T("Not compared, since your CPU doesn't report its power."),
        _ when Row.SwappedAt is DateTime at && NewShort.Length > 0 =>
            Lang.T($"Too soon to say since the {NewShort} came in on {at.ToString("d MMM", CultureInfo.CurrentCulture)}.") + " " + WearTiles.NeedsWeeks(Row.History.Count),
        _ => Lang.T("Too soon to say.") + " " + WearTiles.NeedsWeeks(Row.History.Count),
    };

    /// <summary>The day the card is read on: which weeks are recent.</summary>
    public DateTime Today { get; init; } = DateTime.Today;

    /// <summary>
    /// When the part's last week compared is two whole weeks or more behind (it spent too little time at its usual load
    /// since), when that was: the line would otherwise just stop short of the other part's (the user, 2026-12-15). Empty
    /// while its weeks are recent.
    /// </summary>
    public string StaleText
    {
        get
        {
            var weeks = Row.Weeks;
            if (Points.Count <= OldCount || weeks.Count == 0) return "";
            var last = weeks[^1].Start;
            return last < Wear.WeekOf(Today).AddDays(-14)
                ? Lang.T($"Last compared in the week of {last.ToString("d MMM", CultureInfo.CurrentCulture)}. It hasn't spent long enough under its usual load since.")
                : "";
        }
    }

    /// <summary>The chart's name for screen readers.</summary>
    public string ChartName => Lang.T($"{Name} above rest under load, {(ByMonth ? Lang.T("month by month") : Lang.T("week by week"))}");

    /// <summary>"Under load 65°, was 59°": the two temperatures the gap is made of, now and in the first weeks.</summary>
    public string LoadText => Row.LoadNow is double now
        ? Row.LoadThen is double then && Row.State != WearState.TooSoon ? Lang.T($"Under load {Units.TempShort(now)}, was {Units.TempShort(then)}") : Lang.T($"Under load {Units.TempShort(now)}")
        : "";
    public string RestText => Row.RestNow is double now
        ? Row.RestThen is double then && Row.State != WearState.TooSoon ? Lang.T($"At rest {Units.TempShort(now)}, was {Units.TempShort(then)}") : Lang.T($"At rest {Units.TempShort(now)}")
        : "";
    public bool HasFacts => LoadText.Length > 0;

    public string FirstLabel => Points.Count > 0 ? $"{Units.TempGap(Points[0].Value)} · {When(Points[0].Start)}" : "";
    public string LastLabel => Points.Count > 1 ? $"{Units.TempGap(Points[^1].Value)} · {When(Points[^1].Start)}" : "";

    /// <summary>
    /// What the chart says of each point under the pointer (1.24): its week or month, the gap, the two temperatures it's made
    /// of, the power the weeks are compared at and the time behind it, and its usual band (an older part's: that it's another part).
    /// </summary>
    public IReadOnlyList<RichTip> Tips => [.. Points.Select((p, i) => TipOf(p, i < OldCount))];

    private RichTip TipOf(WearWeek p, bool old)
    {
        var facts = new List<RichFact>();
        if (p.Load is double load) facts.Add(new RichFact(Lang.T("Under load"), Units.TempShort(load)));
        if (p.Rest is double rest) facts.Add(new RichFact(Lang.T("At rest"), Units.TempShort(rest)));
        if (!old && Row is { RangeLow: double lo, RangeHigh: double hi }) facts.Add(new RichFact(Lang.T("At the same power"), Lang.T($"{lo:0} to {hi:0} W")));
        if (p.Minutes is int minutes) facts.Add(new RichFact(Lang.T("Time at that power"), Units.Duration(minutes * 60.0)));
        string? oldName = Row.OldName is { Length: > 0 } n ? Core.Parts.PartMarks.Short(IsGpu ? Core.Parts.Part.Gpu : Core.Parts.Part.Cpu, n) : null;
        return new RichTip(ByMonth ? TimeText.At(p.Start, "MMMM yyyy") : Lang.T($"Week of {p.Start.ToString("d MMM", CultureInfo.CurrentCulture)}"))
        {
            Sub = old ? Row.OldName : FullName.Length > 0 ? FullName : null,
            Big = Units.TempGap(p.Value),
            BigWord = Lang.T("above rest under the same load"),
            Facts = facts,
            Aside = old ? (IsGpu ? Lang.T($"On your GPU before, the {oldName}. The {NewShort} is compared only with itself.") : Lang.T($"On your CPU before, the {oldName}. The {NewShort} is compared only with itself."))
                : Row.SwappedAt is not null && Row.State == WearState.TooSoon ? Lang.T("Its usual comes after 4 weeks of games or other heavy use.") : null,
            Foot = !old && Row.State != WearState.TooSoon && Row is { BandLow: double bl, BandHigh: double bh }
                ? Lang.T($"Usual {Units.TempGap(bl)} to {Units.TempGap(bh)} above rest, from its first weeks") : null,
        };
    }

    private string When(DateTime start) => start.ToString(ByMonth ? "MMM" : "d MMM", CultureInfo.CurrentCulture);
}

/// <summary>The card's parts, each drawn on its own scale of at least a few degrees, so a flat line stays flat.</summary>
public static class CoolingCard
{
    /// <summary>The smallest span the scale shows (°C): a wobble of a degree stays a wobble.</summary>
    public const double MinSpan = 4;

    public static IReadOnlyList<CoolingPart> Of(WearRow cpu, WearRow? gpu, bool byMonth, string cpuName = "", string gpuName = "", bool needsAdmin = false, DateTime? today = null)
    {
        var day = today ?? DateTime.Today;
        var parts = new List<CoolingPart> { Part("CPU", "CpuBrush", cpu, byMonth) with { FullName = cpuName, NeedsAdmin = needsAdmin, Today = day } };
        if (gpu is not null) parts.Add(Part("GPU", "GpuBrush", gpu, byMonth) with { FullName = gpuName, Today = day });
        return [.. parts.Select(Scaled)];
    }

    /// <summary>
    /// The part's own scale, centred on its line and usual level, at least <see cref="MinSpan"/> with a degree to spare
    /// each side. One scale for both (until 2026-12-15) put a CPU at 9 to 11° along the bottom of its box and a GPU at
    /// 17 to 19° against the top, labels squeezed to the edges (the user: "not look good"; ChatGPT agreed). The big
    /// figures say which climbs more; the lines show how each moved.
    /// </summary>
    private static CoolingPart Scaled(CoolingPart p)
    {
        var values = p.Points.Select(w => w.Value)
            .Concat(p.Row.BandLow is double lo ? [lo] : []).Concat(p.Row.BandHigh is double hi ? [hi] : []).ToList();
        if (values.Count == 0) return p;
        double low = values.Min(), high = values.Max();
        double span = Math.Max(MinSpan, high - low) + 2;
        return p with { ScaleLow = low - (span - (high - low)) / 2, ScaleSpan = span };
    }

    private static CoolingPart Part(string name, string brush, WearRow row, bool byMonth)
    {
        var now = byMonth ? Months(row.History) : row.Weeks;
        // After a new part, the old one's last points before it, as many as the chart has room for.
        var old = row.OldWeeks.Count == 0 ? [] : (byMonth ? Months(row.OldWeeks) : row.OldWeeks).TakeLast(Math.Max(0, Wear.ChartWeeks - now.Count)).ToList();
        return new CoolingPart { Name = name, Brush = brush, Row = row, ByMonth = byMonth, Points = [.. old, .. now], OldCount = old.Count };
    }

    /// <summary>Each month's average of its weeks (a week counts in the month it starts in), the last twelve.</summary>
    public static IReadOnlyList<WearWeek> Months(IReadOnlyList<WearWeek> weeks) =>
        [.. weeks.GroupBy(w => new DateTime(w.Start.Year, w.Start.Month, 1))
            .OrderBy(g => g.Key)
            .Select(g => new WearWeek(g.Key, g.Average(w => w.Value),
                g.All(w => w.Load is not null) ? g.Average(w => w.Load!.Value) : null,
                g.All(w => w.Rest is not null) ? g.Average(w => w.Rest!.Value) : null,
                g.All(w => w.Minutes is not null) ? g.Sum(w => w.Minutes!.Value) : null))
            .TakeLast(12)];
}
