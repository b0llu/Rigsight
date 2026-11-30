using System.Windows;
using System.Windows.Controls;

namespace Rigsight.Controls;

/// <summary>
/// The rich hover over something that isn't a drawn chart (a column's heading, a row of a list): the same box as the
/// charts', in Windows' own tooltip, so it opens and closes as every tooltip does and can stand outside the card.
/// </summary>
public sealed class RichToolTip : ToolTip
{
    public static readonly DependencyProperty TipProperty = DependencyProperty.Register(nameof(Tip), typeof(RichTip), typeof(RichToolTip),
        new PropertyMetadata(null, (d, e) => ((RichToolTip)d)._box.Tip = e.NewValue as RichTip));
    public RichTip? Tip { get => (RichTip?)GetValue(TipProperty); set => SetValue(TipProperty, value); }

    private readonly RichTipBox _box = new();

    // The box draws its own edge and shade: the tooltip round it is bare.
    private static readonly ControlTemplate Bare = new(typeof(ToolTip)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };

    public RichToolTip()
    {
        Template = Bare;
        HasDropShadow = false;
        IsHitTestVisible = false;
        Padding = new Thickness(0);
        MaxWidth = double.PositiveInfinity;
        Content = _box;
    }
}
