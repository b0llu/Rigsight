using System.Windows;
using System.Windows.Media;
using Rigsight.Core.Settings;
using Rigsight.Services;

namespace Rigsight.Controls;

/// <summary>
/// The drawn art of an illustrated theme (1.32.0), behind the page: a motif in the top right corner and a strip along the
/// bottom edge, still while the page scrolls over it. All of it is drawn in code (see <see cref="ThemeArtwork"/>): no
/// pictures, no characters or places from anywhere. It never moves and takes no clicks. It is drawn once for the window's
/// size and kept as one picture, so a chart redrawn over it costs what it does on any theme. Its colours are the page's own
/// with a little of the motif mixed in, so a text that happens to pass over it still reads (ThemeArtTests hold each to it).
/// </summary>
/// <remarks>With <see cref="ThemeKey"/> set it draws that theme's art, small, for its card in Settings; else the theme in use.</remarks>
public sealed class ThemeArt : FrameworkElement
{
    public static readonly DependencyProperty ThemeKeyProperty = DependencyProperty.Register(nameof(ThemeKey), typeof(string), typeof(ThemeArt),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ScaleProperty = DependencyProperty.Register(nameof(Scale), typeof(double), typeof(ThemeArt),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty RoundProperty = DependencyProperty.Register(nameof(Round), typeof(double), typeof(ThemeArt),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>A theme to draw whatever is in use (a card in Settings); null follows the app.</summary>
    public string? ThemeKey { get => (string?)GetValue(ThemeKeyProperty); set => SetValue(ThemeKeyProperty, value); }
    public double Scale { get => (double)GetValue(ScaleProperty); set => SetValue(ScaleProperty, value); }
    /// <summary>Its corners' radius, where it sits in a rounded card.</summary>
    public double Round { get => (double)GetValue(RoundProperty); set => SetValue(RoundProperty, value); }

    public ThemeArt()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Loaded += (_, _) =>
        {
            ThemeManager.Changed -= Redraw;
            ThemeManager.Changed += Redraw;
            Redraw();
        };
        Unloaded += (_, _) => ThemeManager.Changed -= Redraw;
    }

    private void Redraw()
    {
        // One picture of the whole layer, kept; none at all while the theme has no art.
        CacheMode = ThemeKey is null && ThemeManager.Art is not null ? new BitmapCache(VisualTreeHelper.GetDpi(this).DpiScaleX) { SnapsToDevicePixels = true } : null;
        InvalidateVisual();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Redraw();
    }

    protected override void OnRender(DrawingContext dc)
    {
        string? key = ThemeKey ?? ThemeManager.Art;
        if (key is null || ThemeArtwork.Of(key) is not { } art || ActualWidth <= 0 || ActualHeight <= 0) return;
        if (Round > 0) dc.PushClip(new RectangleGeometry(new Rect(RenderSize), Round, Round));
        dc.PushTransform(new ScaleTransform(Scale, Scale));
        double w = ActualWidth / Scale, h = ActualHeight / Scale;
        // The strip is drawn once, as wide as any screen, and shown from its left edge.
        dc.PushTransform(new TranslateTransform(0, h - art.BottomHeight));
        dc.DrawDrawing(art.Bottom);
        dc.Pop();
        dc.PushTransform(new TranslateTransform(w - ThemeArtwork.CornerSize, 0));
        dc.DrawDrawing(art.Corner);
        dc.Pop();
        dc.Pop();
        if (Round > 0) dc.Pop();
    }
}

/// <summary>The small friend of an illustrated theme, beside Home's greeting and in its card in Settings; nothing on any other theme.</summary>
public sealed class ThemeSticker : FrameworkElement
{
    public static readonly DependencyProperty ThemeKeyProperty = DependencyProperty.Register(nameof(ThemeKey), typeof(string), typeof(ThemeSticker),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public string? ThemeKey { get => (string?)GetValue(ThemeKeyProperty); set => SetValue(ThemeKeyProperty, value); }

    public ThemeSticker()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) =>
        {
            ThemeManager.Changed -= Redraw;
            ThemeManager.Changed += Redraw;
            Redraw();
        };
        Unloaded += (_, _) => ThemeManager.Changed -= Redraw;
    }

    /// <summary>Its theme, when that one has art; else nothing is drawn and it takes no room.</summary>
    private string? Key => (ThemeKey ?? ThemeManager.Art) is { } key && ThemeCatalog.Find(key) is { Group: ThemeCatalog.Group.Illustrated } ? key : null;

    private void Redraw()
    {
        Visibility = Key is not null ? Visibility.Visible : Visibility.Collapsed;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Key is not { } key || ThemeArtwork.Of(key) is not { } art || ActualWidth <= 0) return;
        double s = Math.Min(ActualWidth, ActualHeight) / ThemeArtwork.StickerSize;
        dc.PushTransform(new ScaleTransform(s, s));
        dc.DrawDrawing(art.Sticker);
        dc.Pop();
    }
}
