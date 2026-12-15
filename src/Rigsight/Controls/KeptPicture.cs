using System.Windows;
using System.Windows.Media;

namespace Rigsight.Controls;

/// <summary>
/// A chart (or anything drawn from many shapes) kept as a picture until what it shows changes, as the Temperatures graph's
/// lines have been since 2026-11-06. Scrolling a page then moves the picture instead of drawing every bar, line and label
/// again on each frame: measured 2026-12-15 (the user: "the pages which have graphs, they lag ... when I try to scroll"),
/// the graphics thread spent 1 to 1.6 s on one sweep of Network, Power, CPU, GPU, Reports, Memory or Games against a
/// quarter of a second on Temperatures. The picture is drawn at the pages' zoom (<see cref="PageZoom"/>), or a zoom
/// would stretch it and it would blur.
/// </summary>
public static class KeptPicture
{
    /// <summary>For XAML: <c>ctl:KeptPicture.On="True"</c> on a part of a page drawn from many layers (a banner with fades over it).</summary>
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached(
        "On", typeof(bool), typeof(KeptPicture), new PropertyMetadata(false, (d, e) => { if (e.NewValue is true && d is FrameworkElement f) Keep(f); }));

    public static bool GetOn(DependencyObject d) => (bool)d.GetValue(OnProperty);
    public static void SetOn(DependencyObject d, bool value) => d.SetValue(OnProperty, value);

    /// <summary>Keeps <paramref name="element"/> as a picture, drawn again only when it changes, at the pages' zoom.</summary>
    public static void Keep(FrameworkElement element)
    {
        if (element.CacheMode is BitmapCache) return;
        var cache = new BitmapCache { SnapsToDevicePixels = true, RenderAtScale = PageZoom.Current };
        element.CacheMode = cache;
        void Zoomed()
        {
            if (cache.RenderAtScale != PageZoom.Current) cache.RenderAtScale = PageZoom.Current;
        }
        // Only while on a page: the zoom's event would otherwise hold every chart ever made.
        element.Loaded += (_, _) => { PageZoom.Changed += Zoomed; Zoomed(); };
        element.Unloaded += (_, _) => PageZoom.Changed -= Zoomed;
    }
}
