using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Core;
using Rigsight.ViewModels;

namespace Rigsight.Controls;

/// <summary>
/// All of the PC's memory on one bar (Memory, approved mock-up 2026-11-30): what holds it now in shades of one colour, the
/// rest of it free, and how full it usually is as a row of dots above. Each part answers the pointer.
/// </summary>
public sealed class MemorySplit : FrameworkElement
{
    private static DependencyProperty Of<T>(string name, T value, PropertyChangedCallback? changed = null) =>
        DependencyProperty.Register(name, typeof(T), typeof(MemorySplit), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender, changed));

    public static readonly DependencyProperty PartsProperty = Of<IReadOnlyList<MemoryPart>?>(nameof(Parts), null, (d, e) => ((MemorySplit)d).Follow(e));
    public static readonly DependencyProperty UsualFromProperty = Of<double?>(nameof(UsualFrom), null);
    public static readonly DependencyProperty UsualToProperty = Of<double?>(nameof(UsualTo), null);
    public static readonly DependencyProperty UsualTextProperty = Of(nameof(UsualText), "");
    public static readonly DependencyProperty UsualTipProperty = Of<string?>(nameof(UsualTip), null);
    public static readonly DependencyProperty BrushProperty = Of<Brush>(nameof(Brush), Brushes.MediumPurple);

    public IReadOnlyList<MemoryPart>? Parts { get => (IReadOnlyList<MemoryPart>?)GetValue(PartsProperty); set => SetValue(PartsProperty, value); }
    /// <summary>How full it usually is (0 to 100); null too soon.</summary>
    public double? UsualFrom { get => (double?)GetValue(UsualFromProperty); set => SetValue(UsualFromProperty, value); }
    public double? UsualTo { get => (double?)GetValue(UsualToProperty); set => SetValue(UsualToProperty, value); }
    /// <summary>"Usually 36 to 49%", beside the dots.</summary>
    public string UsualText { get => (string)GetValue(UsualTextProperty); set => SetValue(UsualTextProperty, value); }
    public string? UsualTip { get => (string?)GetValue(UsualTipProperty); set => SetValue(UsualTipProperty, value); }
    public Brush Brush { get => (Brush)GetValue(BrushProperty); set => SetValue(BrushProperty, value); }

    /// <summary>The room above the bar for the usual, and the bar.</summary>
    internal const double Above = 18, Bar = 26;
    private const double Corner = 8, Between = 2;

    private readonly RichPopup _tip;
    private Rect? _lit;

    public MemorySplit()
    {

        KeptPicture.Keep(this);
        Height = Above + Bar;
        _tip = new RichPopup(this);
        Unloaded += (_, _) => Leave();
        IsVisibleChanged += (_, _) => { if (!IsVisible) Leave(); };
    }

    private void Follow(DependencyPropertyChangedEventArgs e)
    {
        foreach (var p in e.OldValue as IReadOnlyList<MemoryPart> ?? []) p.PropertyChanged -= Changed;
        foreach (var p in e.NewValue as IReadOnlyList<MemoryPart> ?? []) p.PropertyChanged += Changed;
    }

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MemoryPart.GB) or nameof(MemoryPart.Name)) InvalidateVisual();
    }

    /// <summary>Each part with a share, and where it is across the bar.</summary>
    internal List<(MemoryPart Part, double Left, double Right)> Laid()
    {
        var laid = new List<(MemoryPart, double, double)>();
        double total = Parts?.Sum(p => p.GB) ?? 0, x = 0;
        if (total <= 0) return laid;
        foreach (var p in Parts!)
        {
            if (p.GB <= 0) continue;
            double w = p.GB / total * ActualWidth;
            laid.Add((p, x, x + w));
            x += w;
        }
        return laid;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        double w = ActualWidth;
        if (w < 40) return;
        var whole = new Rect(0, Above, w, Bar);
        dc.DrawRoundedRectangle(ChartPaint.Track, null, whole, Corner, Corner);
        var laid = Laid();
        double used = laid.Where(l => !l.Part.IsFree).Select(l => l.Right).DefaultIfEmpty(0).Max();
        if (used > 0)
        {
            // One rounded piece, its parts cut to it: it ends round wherever the last part ends.
            dc.PushClip(Frozen(new RectangleGeometry(new Rect(0, Above, used, Bar), Math.Min(Corner, used / 2), Corner)));
            foreach (var (part, left, right) in laid)
            {
                if (part.IsFree) continue;
                dc.PushOpacity(part.Opacity);
                dc.DrawRectangle(Brush, null, new Rect(left, Above, Math.Max(1, right - left - (right < used - 0.5 ? Between : 0)), Bar));
                dc.Pop();
            }
            dc.Pop();
        }
        if (_lit is { } lit) dc.DrawRectangle(ChartPaint.Brush(ChartPaint.Res("TextColor", 0xFF), 0.12), null, lit);

        if (UsualFrom is double lo && UsualTo is double hi)
        {
            double a = lo / 100 * w, b = Math.Max(a + 8, hi / 100 * w);
            var pen = new Pen(ChartPaint.Muted, 2) { DashStyle = new DashStyle([1, 1.5], 0) };
            pen.Freeze();
            dc.DrawLine(pen, new Point(a, Above / 2 - 1), new Point(b, Above / 2 - 1));
            var text = ChartPaint.Format(this, UsualText, 11.5, ChartPaint.Faint);
            double x = b + 8 + text.Width <= w ? b + 8 : a - 8 - text.Width;
            dc.DrawText(text, new Point(Math.Max(0, x), Above / 2 - 1 - text.Height / 2));
        }
        else if (UsualText.Length > 0)
        {
            var text = ChartPaint.Format(this, UsualText, 11.5, ChartPaint.Faint);
            dc.DrawText(text, new Point(0, Above / 2 - 1 - text.Height / 2));
        }
    }

    private static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        if (at.Y < Above)
        {
            Light(null);
            if (UsualTip is { Length: > 0 } tip) _tip.Show(new RichTip(UsualText) { Aside = tip }, new Rect(at.X, 0, 0, 0));
            else _tip.Hide();
            return;
        }
        var over = Laid().FirstOrDefault(l => at.X >= l.Left && at.X < l.Right);
        if (over.Part is null) { Leave(); return; }
        Light(new Rect(over.Left, Above, over.Right - over.Left, Bar));
        _tip.Show(over.Part.Tip(), new Rect(at.X, Above, 0, 0));
    }

    protected override void OnMouseLeave(MouseEventArgs e) => Leave();

    private void Leave()
    {
        Light(null);
        _tip.Hide();
    }

    private void Light(Rect? lit)
    {
        if (_lit == lit) return;
        _lit = lit;
        InvalidateVisual();
    }
}
