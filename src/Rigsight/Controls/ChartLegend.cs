using System.Windows.Controls;
using Rigsight.Core;

namespace Rigsight.Controls;

/// <summary>What stands before a legend's name.</summary>
public enum LegendMark { Dot, Square, Usual, Stop, Update, None }

/// <summary>
/// A name in a chart's legend, with its figure for the period shown ("CPU", "52° average, 83° highest").
/// <paramref name="Ink"/> is its theme brush by name, or a colour ("#34D399").
/// </summary>
public sealed record LegendItem(string Name, string Value = "", string? Ink = null, LegendMark Mark = LegendMark.Dot, double Opacity = 1)
{
    public static LegendItem Usual(string name, string value = "") => new(name, value, Mark: LegendMark.Usual);
}

/// <summary>What a point of a reading's line is, as the page's switch says ("Avg", "High", "Low"), and the words for it.</summary>
public static class ReadingStat
{
    public const string Average = "Avg", Highest = "High", Lowest = "Low";

    /// <summary>"52° average", "83° highest", "37° lowest".</summary>
    public static string Words(string figure, string stat) => stat switch
    {
        Highest => Lang.T($"{figure} highest"),
        Lowest => Lang.T($"{figure} lowest"),
        _ => Lang.T($"{figure} average"),
    };
}

/// <summary>
/// A chart's legend, the same on every page (one chart language, approved mock-up 2026-12-01): one row under the title,
/// from the left, each name with the period's own figure. It wraps where it doesn't fit.
/// </summary>
public sealed class ChartLegend : ItemsControl
{
    public ChartLegend() => Focusable = false;
}
