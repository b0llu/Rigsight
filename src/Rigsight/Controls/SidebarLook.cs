using System.Windows;
using System.Windows.Media;

namespace Rigsight.Controls;

/// <summary>
/// How a button on the sidebar's rail looks (the RailItem style): an area's, All pages', Settings' and Ask's are all the same
/// shape, whatever kind of button each is.
/// </summary>
public static class SidebarLook
{
    private static DependencyProperty Make<T>(string name, T value, FrameworkPropertyMetadataOptions options = FrameworkPropertyMetadataOptions.None) =>
        DependencyProperty.RegisterAttached(name, typeof(T), typeof(SidebarLook), new FrameworkPropertyMetadata(value, options));

    /// <summary>Lit: its pages are the ones that show, or it's the page on screen.</summary>
    public static readonly DependencyProperty OnProperty = Make("On", false);
    public static bool GetOn(DependencyObject d) => (bool)d.GetValue(OnProperty);
    public static void SetOn(DependencyObject d, bool value) => d.SetValue(OnProperty, value);

    /// <summary>Its pages are out over the page: as if under the pointer.</summary>
    public static readonly DependencyProperty HotProperty = Make("Hot", false);
    public static bool GetHot(DependencyObject d) => (bool)d.GetValue(HotProperty);
    public static void SetHot(DependencyObject d, bool value) => d.SetValue(HotProperty, value);

    /// <summary>The page on screen is here: a bar at its left.</summary>
    public static readonly DependencyProperty HereProperty = Make("Here", false);
    public static bool GetHere(DependencyObject d) => (bool)d.GetValue(HereProperty);
    public static void SetHere(DependencyObject d, bool value) => d.SetValue(HereProperty, value);

    /// <summary>A dot in the accent colour: something new here.</summary>
    public static readonly DependencyProperty NewProperty = Make("New", false);
    public static bool GetNew(DependencyObject d) => (bool)d.GetValue(NewProperty);
    public static void SetNew(DependencyObject d, bool value) => d.SetValue(NewProperty, value);

    /// <summary>An amber dot: something here needs a look.</summary>
    public static readonly DependencyProperty LookProperty = Make("Look", false);
    public static bool GetLook(DependencyObject d) => (bool)d.GetValue(LookProperty);
    public static void SetLook(DependencyObject d, bool value) => d.SetValue(LookProperty, value);

    /// <summary>A page dragged over it lands here.</summary>
    public static readonly DependencyProperty DropProperty = Make("Drop", false);
    public static bool GetDrop(DependencyObject d) => (bool)d.GetValue(DropProperty);
    public static void SetDrop(DependencyObject d, bool value) => d.SetValue(DropProperty, value);

    /// <summary>Its icon's colour while lit.</summary>
    public static readonly DependencyProperty TintProperty = Make<Brush?>("Tint", null);
    public static Brush? GetTint(DependencyObject d) => (Brush?)d.GetValue(TintProperty);
    public static void SetTint(DependencyObject d, Brush? value) => d.SetValue(TintProperty, value);

    /// <summary>A short window: the rail's buttons are a little lower. Set on the sidebar, inherited by everything in it.</summary>
    public static readonly DependencyProperty ShortProperty = Make("Short", false, FrameworkPropertyMetadataOptions.Inherits);
    public static bool GetShort(DependencyObject d) => (bool)d.GetValue(ShortProperty);
    public static void SetShort(DependencyObject d, bool value) => d.SetValue(ShortProperty, value);
}
