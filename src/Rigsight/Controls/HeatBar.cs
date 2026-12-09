using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Rigsight.Core;
using Rigsight.Core.Protocol;

namespace Rigsight.Controls;

/// <summary>
/// A temperature on one bar, the same on the whole Temperatures page (approved mock-up 2026-11-30): today's range in grey,
/// the reading as a dot in its own colour, and its limit as a tick where it has one. The dot moves to a new reading as a
/// gauge's arc does. In °C whatever the unit shown: only its hover says figures.
/// </summary>
public sealed class HeatBar : FrameworkElement
{
    private static DependencyProperty Of<T>(string name, T value) => DependencyProperty.Register(name, typeof(T), typeof(HeatBar), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double?), typeof(HeatBar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((HeatBar)d).Move()));
    public static readonly DependencyProperty LowProperty = Of<double?>(nameof(Low), null);
    public static readonly DependencyProperty HighProperty = Of<double?>(nameof(High), null);
    public static readonly DependencyProperty LimitProperty = Of<double?>(nameof(Limit), null);
    public static readonly DependencyProperty BrushProperty = Of<Brush>(nameof(Brush), Brushes.Gray);
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(HeatBar), new FrameworkPropertyMetadata(20.0, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((HeatBar)d).Move()));
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(HeatBar), new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((HeatBar)d).Move()));
    /// <summary>What's read, for the hover's title.</summary>
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(HeatBar), new PropertyMetadata(""));
    /// <summary>Where the limit comes from, in the hover: a word or two after it ("your alert"), a longer one as a line under the facts.</summary>
    public static readonly DependencyProperty LimitNoteProperty = DependencyProperty.Register(nameof(LimitNote), typeof(string), typeof(HeatBar), new PropertyMetadata(null));
    /// <summary>The part's usual range at rest and in games, a line under the hover's facts ("Usually 45° to 50° at rest and 70° to 78° in games."); empty without one.</summary>
    public static readonly DependencyProperty UsualProperty = DependencyProperty.Register(nameof(Usual), typeof(string), typeof(HeatBar), new PropertyMetadata(null));

    private static readonly DependencyProperty FractionProperty = Of(nameof(Fraction), 0.0);
    private static readonly DependencyProperty TrackProperty = Of<Brush?>("TrackBrush", null);
    private static readonly DependencyProperty RangeProperty = Of<Brush?>("RangeBrush", null);
    private static readonly DependencyProperty TickProperty = Of<Brush?>("TickBrush", null);

    public double? Value { get => (double?)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double? Low { get => (double?)GetValue(LowProperty); set => SetValue(LowProperty, value); }
    public double? High { get => (double?)GetValue(HighProperty); set => SetValue(HighProperty, value); }
    public double? Limit { get => (double?)GetValue(LimitProperty); set => SetValue(LimitProperty, value); }
    public Brush Brush { get => (Brush)GetValue(BrushProperty); set => SetValue(BrushProperty, value); }
    /// <summary>The scale's two ends (°C).</summary>
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? LimitNote { get => (string?)GetValue(LimitNoteProperty); set => SetValue(LimitNoteProperty, value); }
    public string? Usual { get => (string?)GetValue(UsualProperty); set => SetValue(UsualProperty, value); }

    private double Fraction => (double)GetValue(FractionProperty);
    private double _target = double.NaN;
    private readonly RichPopup _tip;

    private const double Thick = 8, Dot = 6.5, TickHeight = 18;

    public HeatBar()
    {
        Height = 20;
        SetResourceReference(TrackProperty, "HoverBrush");
        SetResourceReference(RangeProperty, "FaintBrush");
        SetResourceReference(TickProperty, "MutedBrush");
        _tip = new RichPopup(this);
        // Off screen nothing moves.
        IsVisibleChanged += (_, _) => { if (!IsVisible) Put(_target); };
    }

    internal double Share(double v) => Maximum > Minimum ? Math.Clamp((v - Minimum) / (Maximum - Minimum), 0, 1) : 0;

    private void Move()
    {
        if (Value is not double v || double.IsNaN(v)) return;
        double to = Share(v);
        bool first = double.IsNaN(_target);
        if (!first && to == _target) return;
        _target = to;
        if (first || !IsVisible || !SystemParameters.ClientAreaAnimation || !Motion.GetMoves(this)) { Put(to); return; }
        BeginAnimation(FractionProperty, new DoubleAnimation(to, LiveText.Glide) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }, HandoffBehavior.SnapshotAndReplace);
    }

    private void Put(double to)
    {
        if (double.IsNaN(to)) return;
        BeginAnimation(FractionProperty, null);
        SetValue(FractionProperty, to);
    }

    protected override void OnRender(DrawingContext dc)
    {
        // The whole row answers the pointer, not only the thin bar.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        double w = ActualWidth, y = Math.Round(ActualHeight / 2);
        if (w < 20) return;
        dc.DrawRoundedRectangle((Brush?)GetValue(TrackProperty), null, new Rect(0, y - Thick / 2, w, Thick), Thick / 2, Thick / 2);
        if (Low is double lo && High is double hi)
        {
            double a = Share(lo) * w, b = Share(hi) * w, wide = Math.Max(Thick, b - a);
            dc.PushOpacity(0.5);
            dc.DrawRoundedRectangle((Brush?)GetValue(RangeProperty), null, new Rect(Math.Min(a, w - wide), y - Thick / 2, wide, Thick), Thick / 2, Thick / 2);
            dc.Pop();
        }
        if (Limit is double limit && limit > Minimum)
            dc.DrawRoundedRectangle((Brush?)GetValue(TickProperty), null, new Rect(Math.Clamp(Math.Round(Share(limit) * w) - 1, 0, w - 2), y - TickHeight / 2, 2, TickHeight), 1, 1);
        if (Value is null) return;
        // A plain dot, no edge round it (the user, 2026-11-30).
        double x = Math.Clamp(Fraction * w, Dot, w - Dot);
        dc.DrawEllipse(Brush, null, new Point(x, y), Dot, Dot);
    }

    /// <summary>A limit's note this short goes after its figure; a longer one is a sentence under the facts.</summary>
    internal const int ShortNote = 20;

    /// <summary>
    /// The bar's hover: the reading, today's two ends and the limit in one row (2026-12-08, approved mock-up), where the
    /// limit comes from, and the part's usual range under them.
    /// </summary>
    internal RichTip TipOf()
    {
        var facts = new List<RichFact>();
        if (Low is double lo && High is double hi) facts.AddRange([new(Lang.T("LOWEST TODAY"), Units.TempShort(lo)), new(Lang.T("HIGHEST TODAY"), Units.TempShort(hi))]);
        string? note = Limit is not null && LimitNote is { Length: > 0 } n ? n : null;
        bool after = note is { Length: <= ShortNote };
        if (Limit is double limit) facts.Add(new(Lang.T("LIMIT"), Units.TempShort(limit), Detail: after ? note : null));
        var lines = new[] { after || note is null ? null : note.EndsWith('.') ? note : note + ".", Usual is { Length: > 0 } u ? u : null }.OfType<string>().ToList();
        return new RichTip(Title)
        {
            Big = Value is double v ? Units.Format(SensorKind.Temperature, v) : Wording.NoReading, BigWord = Value is null ? "" : Lang.T("now"), BigBrush = Value is null ? null : Brush,
            Facts = facts, Aside = lines.Count > 0 ? string.Join(" ", lines) : null,
        };
    }

    protected override void OnMouseEnter(MouseEventArgs e) => ShowTip(e);
    protected override void OnMouseMove(MouseEventArgs e) => ShowTip(e);
    protected override void OnMouseLeave(MouseEventArgs e) => _tip.Hide();

    private void ShowTip(MouseEventArgs e) => _tip.Show(TipOf(), new Rect(e.GetPosition(this).X, 0, 0, ActualHeight));
}
