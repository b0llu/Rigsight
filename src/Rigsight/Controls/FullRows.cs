using System.Windows;
using System.Windows.Controls;

namespace Rigsight.Controls;

/// <summary>
/// Cells in rows that always come out full: of the columns that fit (at most <see cref="Most"/>), the most that leave no
/// short row (four readings: 4, else 2 and 2; ten drives: five rows of 2, not three of 3 and a lone one). A count no
/// row divides (5, 7) shares its last row's width out.
/// </summary>
public sealed class FullRows : Panel
{
    private static DependencyProperty Of<T>(string name, T value) => DependencyProperty.Register(name, typeof(T), typeof(FullRows), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty MinCellWidthProperty = Of(nameof(MinCellWidth), 130.0);
    public static readonly DependencyProperty GapProperty = Of(nameof(Gap), 10.0);
    public static readonly DependencyProperty RowGapProperty = Of(nameof(RowGap), 10.0);
    public static readonly DependencyProperty MostProperty = Of(nameof(Most), 4);
    public static readonly DependencyProperty EvenProperty = Of(nameof(Even), false);

    public double MinCellWidth { get => (double)GetValue(MinCellWidthProperty); set => SetValue(MinCellWidthProperty, value); }
    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }
    public double RowGap { get => (double)GetValue(RowGapProperty); set => SetValue(RowGapProperty, value); }
    public int Most { get => (int)GetValue(MostProperty); set => SetValue(MostProperty, value); }
    /// <summary>A list in columns: as many as fit, and a short last row keeps their width.</summary>
    public bool Even { get => (bool)GetValue(EvenProperty); set => SetValue(EvenProperty, value); }

    internal int Columns(double width, int count)
    {
        if (count <= 1) return 1;
        int fit = double.IsInfinity(width) ? Most : Math.Clamp((int)((width + Gap) / (MinCellWidth + Gap)), 1, Most);
        if (Even) return fit;
        for (int c = Math.Min(fit, count); c > 1; c--)
            if (count % c == 0) return c;
        return Math.Min(fit, count);
    }

    private List<UIElement> Shown => [.. InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed)];

    private static double Cell(double width, int inRow, double gap) => Math.Max(1, (width - gap * (inRow - 1)) / inRow);

    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement child in InternalChildren)
            if (child.Visibility == Visibility.Collapsed) child.Measure(default);
        var shown = Shown;
        if (shown.Count == 0) return default;
        int columns = Columns(available.Width, shown.Count);
        double width = double.IsInfinity(available.Width) ? columns * MinCellWidth + (columns - 1) * Gap : available.Width, height = 0;
        for (int start = 0; start < shown.Count; start += columns)
        {
            int n = Math.Min(columns, shown.Count - start);
            double row = 0;
            for (int i = start; i < start + n; i++)
            {
                shown[i].Measure(new Size(Cell(width, Even ? columns : n, Gap), double.PositiveInfinity));
                row = Math.Max(row, shown[i].DesiredSize.Height);
            }
            height += row + (start > 0 ? RowGap : 0);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var shown = Shown;
        if (shown.Count == 0) return final;
        int columns = Columns(final.Width, shown.Count), rows = (shown.Count + columns - 1) / columns;
        // Given more height than they ask for (a card beside a taller one): the rows share it.
        double more = Math.Max(0, final.Height - DesiredSize.Height) / rows, y = 0;
        for (int start = 0; start < shown.Count; start += columns)
        {
            int n = Math.Min(columns, shown.Count - start);
            double cell = Cell(final.Width, Even ? columns : n, Gap), row = 0;
            for (int i = start; i < start + n; i++) row = Math.Max(row, shown[i].DesiredSize.Height);
            row += more;
            for (int i = start; i < start + n; i++) shown[i].Arrange(new Rect((i - start) * (cell + Gap), y, cell, row));
            y += row + RowGap;
        }
        return final;
    }
}
