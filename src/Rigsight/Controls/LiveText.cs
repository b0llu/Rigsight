using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Rigsight.Controls;

/// <summary>
/// A live figure that glides from its last reading to this one in 180 ms ("64°" to "67°", "1,460 RPM" to "1,502 RPM"), as
/// the 1.24 mock-ups move, and lights up for a moment when it has moved by a step that matters
/// (<see cref="StepProperty"/>), never on every reading. Set <c>ctl:LiveText.Text</c> in place of <c>Text</c>.
/// Only when the two read alike ("No reading" to "64°" just changes), on screen, and with Windows' animations on. A row
/// used again for another sensor or app (a recycled list row) just shows its own figure.
/// </summary>
public static partial class LiveText
{
    internal static readonly TimeSpan Glide = TimeSpan.FromMilliseconds(180);
    internal static readonly TimeSpan Lit = TimeSpan.FromMilliseconds(900);
    /// <summary>A figure lights at most this often, so one that keeps swinging isn't lit all the time.</summary>
    internal static readonly TimeSpan LitApart = TimeSpan.FromSeconds(8);
    // About 30 a second: a dozen figures gliding every second must not cost more than drawing them once did.
    private static readonly TimeSpan Apart = TimeSpan.FromMilliseconds(30);

    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(LiveText), new PropertyMetadata(null, (d, e) => Changed((TextBlock)d, e.NewValue as string)));
    public static string? GetText(DependencyObject d) => (string?)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string? value) => d.SetValue(TextProperty, value);

    /// <summary>How far the first figure has to move, since it last lit, to light up (in the unit shown); NaN: never.</summary>
    public static readonly DependencyProperty StepProperty = DependencyProperty.RegisterAttached(
        "Step", typeof(double), typeof(LiveText), new PropertyMetadata(double.NaN));
    public static double GetStep(DependencyObject d) => (double)d.GetValue(StepProperty);
    public static void SetStep(DependencyObject d, double value) => d.SetValue(StepProperty, value);

    [GeneratedRegex(@"\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?")]
    private static partial Regex Figures();

    internal readonly record struct Figure(double Value, int Decimals, bool Grouped);

    /// <summary>The words around the figures, and the figures ("1,502 RPM" is 1502 with its separator).</summary>
    internal static (string[] Words, Figure[] Figures) Parse(string text)
    {
        var words = new List<string>();
        var figures = new List<Figure>();
        int at = 0;
        foreach (Match m in Figures().Matches(text))
        {
            words.Add(text[at..m.Index]);
            at = m.Index + m.Length;
            string n = m.Value;
            int dot = n.IndexOf('.');
            figures.Add(new(double.Parse(n, NumberStyles.Number, CultureInfo.InvariantCulture), dot < 0 ? 0 : n.Length - dot - 1, n.Contains(',')));
        }
        words.Add(text[at..]);
        return ([.. words], [.. figures]);
    }

    /// <summary>Whether one can glide into the other: the same words round as many figures ("947 MB" and "1.1 GB" can't; "999 RPM" and "1,002 RPM" can).</summary>
    internal static bool Alike(string from, string to)
    {
        var a = Parse(from);
        var b = Parse(to);
        return a.Figures.Length > 0 && a.Figures.Length == b.Figures.Length && a.Words.SequenceEqual(b.Words);
    }

    internal static string Between(string from, string to, double t)
    {
        if (t >= 1) return to;
        var a = Parse(from);
        var b = Parse(to);
        var sb = new StringBuilder(b.Words[0]);
        for (int i = 0; i < b.Figures.Length; i++)
        {
            double v = a.Figures[i].Value + (b.Figures[i].Value - a.Figures[i].Value) * t;
            bool grouped = (a.Figures[i].Grouped || b.Figures[i].Grouped) && v >= 1000;
            sb.Append(v.ToString((grouped ? "N" : "F") + b.Figures[i].Decimals, CultureInfo.InvariantCulture)).Append(b.Words[i + 1]);
        }
        return sb.ToString();
    }

    /// <summary>Whether a move from <paramref name="from"/> to <paramref name="to"/> is a step worth lighting.</summary>
    internal static bool Steps(double from, double to, double step) => !double.IsNaN(step) && step > 0 && Math.Abs(to - from) >= step;

    private sealed class State
    {
        public object? Of;
        public string From = "", To = "";
        public long Started;
        public bool Gliding;
        public double LitAt = double.NaN;
        public long LastLit;
    }

    private static readonly ConditionalWeakTable<TextBlock, State> States = new();
    private static readonly List<TextBlock> Moving = [];
    private static long _lastFrame;

    private static void Changed(TextBlock block, string? now)
    {
        now ??= "";
        var state = States.GetOrCreateValue(block);
        bool same = ReferenceEquals(state.Of, block.DataContext);
        state.Of = block.DataContext;
        string shown = block.Text;
        Stop(block, state);
        double value = Parse(now).Figures is [var first, ..] ? first.Value : double.NaN;
        if (!same || double.IsNaN(state.LitAt)) state.LitAt = value;
        if (!same || !block.IsVisible || !SystemParameters.ClientAreaAnimation || !Motion.GetMoves(block) || shown == now || shown.Length == 0 || !Alike(shown, now))
        {
            block.Text = now;
            return;
        }
        if (Steps(state.LitAt, value, GetStep(block)) && (state.LastLit == 0 || Stopwatch.GetElapsedTime(state.LastLit) >= LitApart))
        {
            state.LitAt = value;
            state.LastLit = Stopwatch.GetTimestamp();
            Light(block);
        }
        state.From = shown;
        state.To = now;
        state.Started = Stopwatch.GetTimestamp();
        state.Gliding = true;
        Moving.Add(block);
        if (Moving.Count == 1) CompositionTarget.Rendering += Tick;
    }

    private static void Stop(TextBlock block, State state)
    {
        if (!state.Gliding) return;
        state.Gliding = false;
        Moving.Remove(block);
        if (Moving.Count == 0) CompositionTarget.Rendering -= Tick;
    }

    private static void Tick(object? sender, EventArgs e)
    {
        if (Stopwatch.GetElapsedTime(_lastFrame) < Apart) return;
        _lastFrame = Stopwatch.GetTimestamp();
        foreach (var block in Moving.ToArray())
        {
            if (!States.TryGetValue(block, out var state)) { Moving.Remove(block); continue; }
            double t = Math.Min(1, Stopwatch.GetElapsedTime(state.Started) / Glide);
            if (!block.IsVisible) t = 1;
            block.Text = Between(state.From, state.To, 1 - Math.Pow(1 - t, 3));
            if (t >= 1) Stop(block, state);
        }
        if (Moving.Count == 0) CompositionTarget.Rendering -= Tick;
    }

    /// <summary>The accent behind the figure, gone in under a second. Also for a tile's own change (a new peak).</summary>
    /// <param name="brushKey">The colour's theme brush: the accent, or the amber for a reading that needs a look.</param>
    public static void Light(TextBlock block, string brushKey = "AccentBrush")
    {
        if (!SystemParameters.ClientAreaAnimation || !block.IsVisible) return;
        var accent = (block.TryFindResource(brushKey) as SolidColorBrush)?.Color ?? Color.FromRgb(96, 165, 250);
        var brush = new SolidColorBrush(accent) { Opacity = 0 };
        block.Background = brush;
        var fade = new DoubleAnimation(0.32, 0, Lit) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) => { if (ReferenceEquals(block.Background, brush)) block.ClearValue(TextBlock.BackgroundProperty); };
        brush.BeginAnimation(Brush.OpacityProperty, fade);
    }
}

/// <summary>
/// A live bar (a ProgressBar's value) that glides to its new reading in 180 ms. Not with Windows' animations off, off
/// screen, or when the row is used again for something else.
/// </summary>
public static class GlideBar
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.RegisterAttached(
        "Value", typeof(double), typeof(GlideBar), new PropertyMetadata(0.0, (d, e) => Changed((ProgressBar)d, (double)e.NewValue)));
    public static double GetValue(DependencyObject d) => (double)d.GetValue(ValueProperty);
    public static void SetValue(DependencyObject d, double value) => d.SetValue(ValueProperty, value);

    private static readonly ConditionalWeakTable<ProgressBar, object> Of = new();

    private static void Changed(ProgressBar bar, double to)
    {
        object of = bar.DataContext ?? bar;
        bool same = Of.TryGetValue(bar, out var was) && ReferenceEquals(was, of);
        Of.AddOrUpdate(bar, of);
        if (!same || !bar.IsVisible || !SystemParameters.ClientAreaAnimation || !Motion.GetMoves(bar) || Math.Abs(bar.Value - to) < 1e-6)
        {
            bar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
            bar.Value = to;
            return;
        }
        var glide = new DoubleAnimation(bar.Value, to, LiveText.Glide) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
        Timeline.SetDesiredFrameRate(glide, 30);
        bar.Value = to;
        bar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, glide, HandoffBehavior.SnapshotAndReplace);
    }
}
