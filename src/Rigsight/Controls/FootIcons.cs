using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Rigsight.Controls;

/// <summary>
/// The icons at the rail's foot, each for a card there is (an update, the agent): one under another while there are up to two.
/// From three on only the last child shows, one icon with their number (approved mock-up 2026-12-01), so the areas above never
/// run out of room on the smallest window. It's amber while one of them is a problem.
/// </summary>
public sealed class FootIcons : Panel
{
    private const int Most = 2;

    /// <summary>The icon of a card that's a problem.</summary>
    public const string Problem = "";
    private const string Several = "";

    /// <summary>How many cards there are.</summary>
    public int Count { get; private set; }

    /// <summary>They share one icon.</summary>
    public bool Joined => Count > Most;

    private Button Last => (Button)InternalChildren[InternalChildren.Count - 1];

    private IEnumerable<Button> Own => InternalChildren.OfType<Button>().Take(InternalChildren.Count - 1).Where(b => b.Visibility != Visibility.Collapsed);

    private bool Shows(UIElement e) => e == Last ? Joined : !Joined && e.Visibility != Visibility.Collapsed;

    protected override Size MeasureOverride(Size room)
    {
        if (InternalChildren.Count == 0) return default;
        var own = Own.ToList();
        Count = own.Count;
        // Not there at all while each has its own (the others' Visibility is their card's).
        Last.Visibility = Joined ? Visibility.Visible : Visibility.Collapsed;
        if (Joined)
        {
            string number = Count.ToString(CultureInfo.CurrentCulture);
            if (Last.Content as string != number) Last.Content = number;
            bool problem = own.Any(b => b.Tag as string == Problem);
            Last.Tag = problem ? Problem : Several;
            Last.SetResourceReference(Control.ForegroundProperty, problem ? "WarmBrush" : "TextBrush");
            Last.SetResourceReference(Control.BorderBrushProperty, problem ? "WarmBrush" : "StrokeBrush");
        }
        double width = 0, height = 0;
        foreach (UIElement e in InternalChildren)
        {
            e.Measure(new Size(room.Width, double.PositiveInfinity));
            if (!Shows(e)) continue;
            width = Math.Max(width, e.DesiredSize.Width);
            height += e.DesiredSize.Height;
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        double y = 0;
        foreach (UIElement e in InternalChildren)
        {
            double height = Shows(e) ? e.DesiredSize.Height : 0;
            e.Arrange(new Rect(0, y, size.Width, height));
            // Left out: not drawn, not pressed, and not there for a screen reader.
            e.Opacity = height > 0 ? 1 : 0;
            e.IsHitTestVisible = height > 0;
            y += height;
        }
        return size;
    }

    /// <summary>The icon at a place in it; null for none.</summary>
    public Button? At(Point at)
    {
        if (at.X < 0 || at.X > ActualWidth || at.Y < 0 || at.Y > ActualHeight) return null;
        return InternalChildren.OfType<Button>().FirstOrDefault(b => IsVisible && Shows(b) && System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(b) is var slot && at.Y >= slot.Top && at.Y < slot.Bottom);
    }

    /// <summary>The icon for a card, as it shows now (the shared one while they share it); null when it has none.</summary>
    public Button? For(string key) => !IsVisible ? null : InternalChildren.OfType<Button>().FirstOrDefault(b => b.CommandParameter as string == key && b.Visibility != Visibility.Collapsed && Shows(b));
}
