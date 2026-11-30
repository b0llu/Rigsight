using System.Windows;
using System.Windows.Controls;

namespace Rigsight.Controls;

/// <summary>
/// A scrolling list that asks for no more than <see cref="Cap"/> and takes all the height its card has: as long as the
/// card beside it is taller, the list fills its own (Storage's "What reads and writes the most", the user, 2026-11-30:
/// it stopped short of the card's foot). Given its real height, its rows are built for it.
/// </summary>
public sealed class FillTo : Decorator
{
    public static readonly DependencyProperty CapProperty = DependencyProperty.Register(
        nameof(Cap), typeof(double), typeof(FillTo), new FrameworkPropertyMetadata(double.PositiveInfinity, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double Cap { get => (double)GetValue(CapProperty); set => SetValue(CapProperty, value); }

    /// <summary>The height it was last given: measured with again, so a pass in between doesn't take its rows away and back.</summary>
    private double _given;

    protected override Size MeasureOverride(Size available)
    {
        if (Child is null) return default;
        double most = Math.Min(available.Height, Cap);
        Child.Measure(new Size(available.Width, Math.Max(most, double.IsInfinity(most) ? 0 : _given)));
        return new Size(Child.DesiredSize.Width, Math.Min(Child.DesiredSize.Height, most));
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (Child is null) return final;
        if (Math.Abs(final.Height - _given) > 0.5)
        {
            _given = final.Height;
            Child.Measure(new Size(final.Width, final.Height));
        }
        Child.Arrange(new Rect(final));
        return final;
    }
}
