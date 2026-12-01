using System.Windows;
using System.Windows.Controls;

namespace Rigsight.Controls;

/// <summary>
/// Rows of text, as many as the height it's given holds, each at its own height: Reports' "What stands out" fills the card
/// that is as tall as Peaks beside it (the user, 2026-11-30: three lines with the rest in a hover over an empty card). It asks
/// only for <see cref="Least"/> rows, so it never makes its card taller to list more. Rows come a little closer, down to
/// <see cref="LeastGap"/>, when that shows them all; otherwise the last are left out, with room kept for the line that says
/// how many (<see cref="MoreHeight"/>).
/// </summary>
public sealed class FitRows : Panel
{
    /// <summary>The fewest rows shown whatever the height; with one more than that, it shows too.</summary>
    public int Least { get; set; } = 3;

    /// <summary>The room between two rows.</summary>
    public double Gap { get; set; } = 12;

    /// <summary>The least <see cref="Gap"/> goes down to.</summary>
    public double LeastGap { get; set; } = 6;

    /// <summary>The room the line under the rows takes, the gap above it included.</summary>
    public double MoreHeight { get; set; } = 28;

    /// <summary>How many rows are shown.</summary>
    public int Shown { get; private set; }

    /// <summary>How far down the last one shown reaches.</summary>
    public double Bottom { get; private set; }

    /// <summary>Said whenever <see cref="Shown"/> or <see cref="Bottom"/> changed.</summary>
    public event Action<FitRows>? Fitted;

    public FitRows() => ClipToBounds = true;

    /// <summary>How many of these rows fit, and the gap between them.</summary>
    internal static (int Shown, double Gap) Fit(IReadOnlyList<double> rows, double height, int least, double gap, double leastGap, double more)
    {
        int n = rows.Count;
        if (n <= least + 1) return (n, gap);
        double all = rows.Sum();
        if (all + gap * (n - 1) <= height + 0.5) return (n, gap);
        if (all + leastGap * (n - 1) <= height + 0.5) return (n, Math.Max(leastGap, (height - all) / (n - 1)));
        int shown = least;
        double used = rows.Take(least).Sum() + gap * (least - 1);
        while (shown < n - 1 && used + gap + rows[shown] + more <= height + 0.5) used += gap + rows[shown++];
        return (shown, gap);
    }

    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement row in InternalChildren) row.Measure(new Size(available.Width, double.PositiveInfinity));
        var rows = Heights();
        int asked = rows.Count <= Least + 1 ? rows.Count : Least;
        double height = rows.Take(asked).Sum() + Gap * Math.Max(0, asked - 1) + (asked < rows.Count ? MoreHeight : 0);
        double width = InternalChildren.Cast<UIElement>().Select(c => c.DesiredSize.Width).DefaultIfEmpty(0).Max();
        return new Size(double.IsInfinity(available.Width) ? width : Math.Min(width, available.Width), height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var rows = Heights();
        var (shown, gap) = Fit(rows, final.Height, Least, Gap, LeastGap, MoreHeight);
        double y = 0, bottom = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            // One left out sits past the foot, where nothing is drawn or pointed at.
            InternalChildren[i].Arrange(new Rect(0, i < shown ? y : final.Height + 1, final.Width, rows[i]));
            if (i >= shown) continue;
            bottom = y + rows[i];
            y = bottom + gap;
        }
        if (shown != Shown || Math.Abs(bottom - Bottom) > 0.1)
        {
            (Shown, Bottom) = (shown, bottom);
            Fitted?.Invoke(this);
        }
        return final;
    }

    private List<double> Heights() => [.. InternalChildren.Cast<UIElement>().Select(c => c.DesiredSize.Height)];
}
