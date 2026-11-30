using System.Windows;
using System.Windows.Controls;

namespace Rigsight.Controls;

/// <summary>
/// The facts of an opened app in one row of even tiles (1.24): each as wide as the next, a wider one only as much wider
/// as its words need, and two rows where the window is too narrow for one.
/// </summary>
public sealed class FactBar : Panel
{
    private int _columns = 1;
    private double _row;

    protected override Size MeasureOverride(Size available)
    {
        int n = InternalChildren.Count;
        if (n == 0) return default;
        _row = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _row = Math.Max(_row, child.DesiredSize.Height);
        }
        double width = double.IsInfinity(available.Width) ? InternalChildren.Cast<UIElement>().Sum(c => c.DesiredSize.Width) : available.Width;
        // As few rows as the words fit in.
        for (int rows = 1; ; rows++)
        {
            _columns = (n + rows - 1) / rows;
            if (_columns <= 1 || Wants(_columns).Sum() <= width + 0.5) break;
        }
        return new Size(width, _row * ((n + _columns - 1) / _columns));
    }

    /// <summary>The widest of each column.</summary>
    private double[] Wants(int columns)
    {
        var wants = new double[columns];
        for (int i = 0; i < InternalChildren.Count; i++) wants[i % columns] = Math.Max(wants[i % columns], InternalChildren[i].DesiredSize.Width);
        return wants;
    }

    /// <summary>Even shares of <paramref name="width"/>, a column that wants more taking it from the rest.</summary>
    internal static double[] Widths(double[] wants, double width)
    {
        var widths = new double[wants.Length];
        var open = Enumerable.Range(0, wants.Length).ToList();
        double left = width;
        while (open.Count > 0)
        {
            double share = left / open.Count;
            var wide = open.Where(i => wants[i] > share).ToList();
            if (wide.Count == 0)
            {
                foreach (int i in open) widths[i] = Math.Max(0, share);
                break;
            }
            foreach (int i in wide)
            {
                widths[i] = wants[i];
                left -= wants[i];
                open.Remove(i);
            }
        }
        return widths;
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (InternalChildren.Count == 0) return final;
        var widths = Widths(Wants(_columns), final.Width);
        double x = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            int column = i % _columns;
            if (column == 0) x = 0;
            InternalChildren[i].Arrange(new Rect(x, i / _columns * _row, widths[column], _row));
            x += widths[column];
        }
        return final;
    }
}

/// <summary>
/// An opened app's processes in three columns (1.24): up to <see cref="AllShown"/> of them filled down and then right, so
/// the heaviest read top to bottom; more than that filled row by row, so the box scrolls through them from the heaviest.
/// </summary>
public sealed class ProcColumns : Panel
{
    public const int Columns = 3, AllShown = 24;
    public const double RowHeight = 26, Gap = 36;

    /// <summary>Where the <paramref name="i"/>th of <paramref name="n"/> goes.</summary>
    internal static (int Column, int Row) Place(int i, int n)
    {
        if (n > AllShown) return (i % Columns, i / Columns);
        int rows = Math.Max(1, (n + Columns - 1) / Columns);
        return (i / rows, i % rows);
    }

    private static double ColumnWidth(double width) => Math.Max(0, (width - Gap * (Columns - 1)) / Columns);

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? 900 : available.Width;
        foreach (UIElement child in InternalChildren) child.Measure(new Size(ColumnWidth(width), RowHeight));
        return new Size(width, (InternalChildren.Count + Columns - 1) / Columns * RowHeight);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double column = ColumnWidth(final.Width);
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var (c, r) = Place(i, InternalChildren.Count);
            InternalChildren[i].Arrange(new Rect(c * (column + Gap), r * RowHeight, column, RowHeight));
        }
        return final;
    }
}
