using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Rigsight.Controls;

/// <summary>
/// The lines inside a gauge, in the middle of its ring both ways: from the top of the first line's figures to the foot of
/// the last line, whatever font and sizes they have. A plain centred stack sits low and off to a side, since a line's box
/// has more room over its figures than under them (the user, 2026-11-30). Laid over the gauge at the gauge's own size.
/// </summary>
public sealed class GaugeText : Panel
{
    protected override Size MeasureOverride(Size available)
    {
        double w = 0, h = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(available);
            w = Math.Max(w, child.DesiredSize.Width);
            h += child.DesiredSize.Height;
        }
        return new Size(w, h);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double y = 0;
        double? top = null;
        double foot = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child is TextBlock { Visibility: Visibility.Visible, Text.Length: > 0 } line)
            {
                double baseline = y + line.Margin.Top + line.BaselineOffset;
                top ??= baseline - new Typeface(line.FontFamily, line.FontStyle, line.FontWeight, line.FontStretch).CapsHeight * line.FontSize;
                foot = baseline;
            }
            y += child.DesiredSize.Height;
        }
        double at = top is double t ? final.Height / 2 - (t + foot) / 2 : (final.Height - y) / 2;
        foreach (UIElement child in InternalChildren)
        {
            child.Arrange(new Rect((final.Width - child.DesiredSize.Width) / 2, at, child.DesiredSize.Width, child.DesiredSize.Height));
            at += child.DesiredSize.Height;
        }
        return final;
    }
}
