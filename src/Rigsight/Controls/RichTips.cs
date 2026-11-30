using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace Rigsight.Controls;

/// <summary>
/// <c>ctl:RichTips.Make="{Binding Tip}"</c>: the element's hover is the rich box its maker makes, only when it's shown.
/// </summary>
public static class RichTips
{
    public static readonly DependencyProperty MakeProperty = DependencyProperty.RegisterAttached(
        "Make", typeof(Func<RichTip>), typeof(RichTips), new PropertyMetadata(null, Changed));

    public static void SetMake(DependencyObject d, Func<RichTip>? value) => d.SetValue(MakeProperty, value);
    public static Func<RichTip>? GetMake(DependencyObject d) => (Func<RichTip>?)d.GetValue(MakeProperty);

    // Only the box itself: the theme's tooltip has a frame and padding of its own.
    private static ControlTemplate? _bare;
    private static ControlTemplate Bare => _bare ??= (ControlTemplate)XamlReader.Parse(
        "<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" TargetType=\"ToolTip\"><ContentPresenter /></ControlTemplate>");

    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        if (e.NewValue is not Func<RichTip>)
        {
            element.ToolTip = null;
            return;
        }
        if (element.ToolTip is ToolTip { Tag: Type }) return; // made already: it asks the maker of the moment
        var tip = new ToolTip { Template = Bare, Tag = typeof(RichTips), HasDropShadow = false, MaxWidth = double.PositiveInfinity };
        tip.Opened += (_, _) => tip.Content = GetMake(element) is { } make ? new RichTipBox { Tip = make() } : null;
        tip.Closed += (_, _) => tip.Content = null;
        element.ToolTip = tip;
        ToolTipService.SetInitialShowDelay(element, 150);
        ToolTipService.SetShowDuration(element, 60_000);
    }
}
