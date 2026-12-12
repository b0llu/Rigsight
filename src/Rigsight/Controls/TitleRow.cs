using System.Windows;
using System.Windows.Controls;

namespace Rigsight.Controls;

/// <summary>
/// A chart card's title with its legend (the owner's rule, 2026-12-11): on a card whose title row holds nothing else, the
/// legend sits at the right of the title, on the same line, when the whole legend fits there; when it doesn't (a narrow card,
/// a long legend), it takes its own row under the title, from the left, wrapping. A card with switches in its title row keeps
/// the legend in a row of its own under it (a <see cref="ChartLegend"/> on its own), so the legend never squeezes a switch.
/// The first child is the title, the second the legend (give it Margin="0,0,-22,0": its items carry 22 px after them).
/// </summary>
public sealed class TitleRow : Panel
{
    /// <summary>Room kept between the title and a legend beside it.</summary>
    public const double Gap = 24;

    /// <summary>Above and below a legend that went under the title, as a <see cref="ChartLegend"/> in its own row has.</summary>
    private const double Above = 8, Below = 10;

    /// <summary>The room a legend under the title needs beyond its own width to come back beside it.</summary>
    private const double Hysteresis = 24;

    private bool _beside = true;

    private UIElement? Title => InternalChildren.Count > 0 ? InternalChildren[0] : null;
    private UIElement? Legend => InternalChildren.Count > 1 ? InternalChildren[1] : null;

    /// <summary>Whether the legend sits beside the title now (the tests).</summary>
    internal bool Beside => _beside;

    protected override Size MeasureOverride(Size available)
    {
        var title = Title;
        var legend = Legend;
        if (title is null) return default;
        title.Measure(new Size(double.PositiveInfinity, available.Height));
        if (legend is null || legend.Visibility == Visibility.Collapsed)
        {
            _beside = false;
            return title.DesiredSize;
        }
        // The legend as one line: what it needs to sit beside the title whole.
        legend.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double oneLine = legend.DesiredSize.Width;
        // Once under, it goes back beside only with some room to spare: a legend with a live figure in it ("3.1% now") changes
        // width every couple of seconds and would hop between the two at the edge.
        double spare = _beside ? 0 : Hysteresis;
        _beside = double.IsInfinity(available.Width) || title.DesiredSize.Width + Gap + oneLine + spare <= available.Width;
        if (_beside)
            return new Size(Math.Min(available.Width, title.DesiredSize.Width + Gap + oneLine), Math.Max(title.DesiredSize.Height, legend.DesiredSize.Height));
        // Not whole beside it: under the title, wrapping in the card's width.
        title.Measure(new Size(available.Width, available.Height));
        legend.Measure(new Size(available.Width, double.PositiveInfinity));
        return new Size(available.Width, title.DesiredSize.Height + Above + legend.DesiredSize.Height + Below);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var title = Title;
        var legend = Legend;
        if (title is null) return final;
        if (legend is null || legend.Visibility == Visibility.Collapsed)
        {
            title.Arrange(new Rect(0, 0, final.Width, title.DesiredSize.Height));
            return final;
        }
        if (_beside)
        {
            double h = Math.Max(title.DesiredSize.Height, legend.DesiredSize.Height);
            title.Arrange(new Rect(0, (h - title.DesiredSize.Height) / 2, title.DesiredSize.Width, title.DesiredSize.Height));
            legend.Arrange(new Rect(final.Width - legend.DesiredSize.Width, (h - legend.DesiredSize.Height) / 2, legend.DesiredSize.Width, legend.DesiredSize.Height));
            return final;
        }
        title.Arrange(new Rect(0, 0, final.Width, title.DesiredSize.Height));
        legend.Arrange(new Rect(0, title.DesiredSize.Height + Above, final.Width, legend.DesiredSize.Height));
        return final;
    }
}
