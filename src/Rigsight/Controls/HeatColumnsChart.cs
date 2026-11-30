using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Core;
using Rigsight.Core.Reports;

namespace Rigsight.Controls;

/// <summary>A chart whose apps are named under it (see <see cref="FrontNames"/>).</summary>
public interface IFrontChart
{
    /// <summary>The app whose stretches are lit and the others' dimmed; null: none.</summary>
    long? LitApp { get; set; }
    /// <summary>The pointer is on something of this app's.</summary>
    bool IsHovered(long app);
    event Action? HoveredAppChanged;
    /// <summary>The stretch drawn (Unix milliseconds) and where its plot starts and ends; null with nothing drawn.</summary>
    (long From, long To, double Left, double Right)? ShownSpan { get; }
    event Action? ShownSpanChanged;
    /// <summary>How far apart its points are, in seconds.</summary>
    int DrawnStep { get; }
}

/// <summary>
/// The temperature history's long ranges: a column a day or a week, the CPU's above the GPU's (or its hot spot's, its
/// memory's), each a bright block where it sat with a game in front, its middle marked and said, and a dim one for the
/// rest of the time; under them the game played most and for how long, and a mark where the PC went down on its own
/// (approved mock-up 2026-11-30). A click opens the day or the week.
/// </summary>
public sealed class HeatColumnsChart : FrameworkElement, IFrontChart
{
    private static DependencyProperty Of<T>(string name, T value, PropertyChangedCallback? changed = null) =>
        DependencyProperty.Register(name, typeof(T), typeof(HeatColumnsChart), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender, changed));

    public static readonly DependencyProperty ColumnsProperty = Of<IReadOnlyList<HeatColumn>?>(nameof(Columns), null, (d, _) => ((HeatColumnsChart)d).Told());
    /// <summary>How many days a column is: 1 or 7.</summary>
    public static readonly DependencyProperty DaysProperty = Of(nameof(Days), 1);
    /// <summary>What the lower plot shows: "Gpu", "Hot" or "Mem".</summary>
    public static readonly DependencyProperty LowerProperty = Of(nameof(Lower), "Gpu");
    /// <summary>What's said with nothing recorded in any column.</summary>
    public static readonly DependencyProperty EmptyTextProperty = Of<string?>(nameof(EmptyText), null);
    public static readonly DependencyProperty TipProperty = DependencyProperty.Register(nameof(Tip), typeof(Func<HeatColumn, RichTip>), typeof(HeatColumnsChart));
    public static readonly DependencyProperty OpenCommandProperty = DependencyProperty.Register(nameof(OpenCommand), typeof(ICommand), typeof(HeatColumnsChart));

    public IReadOnlyList<HeatColumn>? Columns { get => (IReadOnlyList<HeatColumn>?)GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }
    public int Days { get => (int)GetValue(DaysProperty); set => SetValue(DaysProperty, value); }
    public string Lower { get => (string)GetValue(LowerProperty); set => SetValue(LowerProperty, value); }
    public string? EmptyText { get => (string?)GetValue(EmptyTextProperty); set => SetValue(EmptyTextProperty, value); }
    public Func<HeatColumn, RichTip>? Tip { get => (Func<HeatColumn, RichTip>?)GetValue(TipProperty); set => SetValue(TipProperty, value); }
    public ICommand? OpenCommand { get => (ICommand?)GetValue(OpenCommandProperty); set => SetValue(OpenCommandProperty, value); }

    private const double Left = 42, Right = 4, Head = 16, Between = 14, NumberFrom = 34;

    /// <summary>The icons, how long each was played where there is room for it, and the dates.</summary>
    private double Foot => Cell >= NumberFrom ? 66 : 50;

    private readonly ChartLayer _bars, _over;
    private readonly RichPopup _tip;
    private int? _hover;

    public HeatColumnsChart()
    {
        _bars = new ChartLayer(Draw);
        _over = new ChartLayer(DrawOver);
        RenderOptions.SetBitmapScalingMode(_bars, BitmapScalingMode.HighQuality);
        AddVisualChild(_over);
        AddVisualChild(_bars);
        _tip = new RichPopup(this);
        Unloaded += (_, _) => Point(null);
        IsVisibleChanged += (_, _) => { if (!IsVisible) Point(null); };
    }

    protected override int VisualChildrenCount => 2;
    protected override Visual GetVisualChild(int index) => index == 0 ? _over : _bars;

    protected override Size MeasureOverride(Size available)
    {
        _bars.Measure(available);
        _over.Measure(available);
        return new Size();
    }

    protected override Size ArrangeOverride(Size final)
    {
        _bars.Arrange(new Rect(final));
        _over.Arrange(new Rect(final));
        return final;
    }

    protected override void OnRender(DrawingContext dc)
    {
        _bars.InvalidateVisual();
        _over.InvalidateVisual();
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    // ── Its apps' names under it ──

    private long? _litApp;
    public long? LitApp
    {
        get => _litApp;
        set
        {
            if (_litApp == value) return;
            _litApp = value;
            _bars.InvalidateVisual();
        }
    }

    public bool IsHovered(long app) => _hover is int i && Columns is { } all && i < all.Count && all[i].Games.Any(g => g.App == app);
    public event Action? HoveredAppChanged;
    public event Action? ShownSpanChanged;
    public int DrawnStep => Days * 86400;
    public (long From, long To, double Left, double Right)? ShownSpan => Columns is { Count: > 0 } c
        ? (new DateTimeOffset(c[0].From).ToUnixTimeMilliseconds(), new DateTimeOffset(c[^1].To).ToUnixTimeMilliseconds(), Left, ActualWidth - Right) : null;

    private void Told()
    {
        Point(null);
        ShownSpanChanged?.Invoke();
    }

    // ── Where things are ──

    private double Cell => Columns is { Count: > 0 } c ? Math.Max(1, (ActualWidth - Left - Right) / c.Count) : 0;

    internal int? ColumnAt(double x)
    {
        double cell = Cell;
        if (cell <= 0 || x < Left || x >= ActualWidth - Right) return null;
        return Math.Min(Columns!.Count - 1, (int)((x - Left) / cell));
    }

    private static Func<HeatColumn, HeatPart?> PartOf(string lower) => lower switch { "Hot" => c => c.Hot, "Mem" => c => c.Mem, _ => c => c.Gpu };

    /// <summary>The scale of some parts' blocks, in the unit shown: whole tens, never narrower than 30.</summary>
    internal static (double Lo, double Hi) ScaleOf(IEnumerable<HeatPart?> parts)
    {
        double lo = double.MaxValue, hi = double.MinValue;
        foreach (var box in parts.Where(p => p is not null).SelectMany(p => new[] { p!.Game, p.Rest }))
            if (box is not null) (lo, hi) = (Math.Min(lo, Units.Temp(box.Q1)), Math.Max(hi, Units.Temp(box.Q3)));
        if (lo > hi) return (30, 80);
        lo = Math.Floor(lo / 10) * 10;
        hi = Math.Ceiling((hi + 5) / 10) * 10;
        if (hi - lo < 30) hi = lo + 30;
        return (lo, hi);
    }

    private List<(string Name, string Key, Func<HeatColumn, HeatPart?> Part, Rect Area, double Lo, double Hi)> Plots()
    {
        var plots = new List<(string, string, Func<HeatColumn, HeatPart?>, Rect, double, double)>();
        if (Columns is not { Count: > 0 } all) return plots;
        var lower = PartOf(Lower);
        bool cpu = all.Any(c => c.Cpu is not null), low = all.Any(c => lower(c) is not null);
        double room = ActualHeight - Foot - (cpu ? Head : 0) - (low ? Head : 0) - (cpu && low ? Between : 0), w = Math.Max(1, ActualWidth - Left - Right);
        if (room < 60) return plots;
        // One scale for the CPU and the GPU; the hot spot's and the memory's own.
        var (cLo, cHi) = ScaleOf(Lower is "Gpu" ? all.SelectMany(c => new[] { c.Cpu, c.Gpu }) : all.Select(c => c.Cpu));
        var (lLo, lHi) = Lower is "Gpu" ? (cLo, cHi) : ScaleOf(all.Select(lower));
        double cpuH = !low ? room : !cpu ? 0 : Math.Round(room * 0.44), top = 0;
        if (cpu)
        {
            plots.Add(("CPU", "CpuColor", c => c.Cpu, new Rect(Left, top + Head, w, cpuH), cLo, cHi));
            top += Head + cpuH + Between;
        }
        if (low)
            plots.Add((Lower switch { "Hot" => Lang.T("GPU hot spot"), "Mem" => Lang.T("GPU memory"), _ => "GPU" }, Lower switch { "Hot" => "PurpleColor", "Mem" => "PinkColor", _ => "GpuColor" },
                lower, new Rect(Left, top + Head, w, room - cpuH), lLo, lHi));
        return plots;
    }

    private void Draw(DrawingContext dc)
    {
        if (Columns is not { Count: > 0 } all || ActualWidth < Left + 60 || ActualHeight < Foot + 60) return;
        var plots = Plots();
        if (plots.Count == 0)
        {
            ChartPaint.Text(dc, this, EmptyText ?? Wording.NotRecorded, new Point(ActualWidth / 2, (ActualHeight - Foot) / 2), 12, ChartPaint.Muted, ChartPaint.Align.Center);
            return;
        }
        double cell = Cell, bar = Math.Max(5, Math.Min(Days == 1 ? 24 : 34, cell * 0.5));
        var grid = new Pen(ChartPaint.Grid, 1) { DashStyle = new DashStyle([3, 4], 0) };
        grid.Freeze();
        var middle = ChartPaint.Brush(ChartPaint.Res("SurfaceColor", 0x0A), 0.75);
        foreach (var (name, key, part, area, lo, hi) in plots)
        {
            var color = ChartPaint.Res(key, 0x80);
            var bright = ChartPaint.Brush(color);
            var dim = ChartPaint.Brush(color, 0.3);
            double Y(double celsius) => area.Bottom - (Math.Clamp(Units.Temp(celsius), lo, hi) - lo) / (hi - lo) * area.Height;
            double step = hi - lo > 60 ? 20 : 10;
            for (double v = lo; v <= hi + 0.1; v += step)
            {
                double y = Math.Round(area.Bottom - area.Height * (v - lo) / (hi - lo)) + 0.5;
                dc.DrawLine(grid, new Point(area.Left, y), new Point(area.Right, y));
                ChartPaint.Text(dc, this, $"{v:0}°", new Point(area.Left - 8, y), 11, ChartPaint.Label, ChartPaint.Align.Right);
            }
            ChartPaint.Text(dc, this, name, new Point(area.Left, area.Top - Head), 11, bright, middle: false, bold: true);
            for (int i = 0; i < all.Count; i++)
            {
                if (part(all[i]) is not { } p) continue;
                double x = Left + cell * (i + 0.5);
                bool fade = LitApp is long lit && !all[i].Games.Any(g => g.App == lit);
                if (fade) dc.PushOpacity(0.14);
                Rect Block(HeatBox b) => new(x - bar / 2, Y(b.Q3) - 2, bar, Math.Max(6, Y(b.Q1) - Y(b.Q3) + 4));
                // With no game in any column, the one kind there is isn't the dim one.
                bool games = all.Any(c => part(c)?.Game is not null);
                if (p.Rest is { } rest) dc.DrawRoundedRectangle(games ? dim : bright, null, Block(rest), 3, 3);
                if (p.Game is { } game) dc.DrawRoundedRectangle(bright, null, Block(game), 3, 3);
                if ((games ? p.Game : p.Rest) is { } said)
                {
                    dc.DrawRectangle(middle, null, new Rect(x - bar / 2, Math.Round(Y(said.Middle)) - 1, bar, 2));
                    if (cell >= NumberFrom) ChartPaint.Text(dc, this, Units.TempShort(said.Middle), new Point(x, Y(said.Q3) - 10), 10.5, ChartPaint.Muted, ChartPaint.Align.Center);
                }
                if (fade) dc.Pop();
            }
        }
        DrawFoot(dc, all, plots[^1].Area.Bottom, cell);
    }

    private void DrawFoot(DrawingContext dc, IReadOnlyList<HeatColumn> all, double bottom, double cell)
    {
        double icon = cell >= 30 ? 20 : Math.Clamp(cell - 4, 12, 18);
        int every = 1;
        while (cell * every < (cell >= 46 && Days == 1 ? 0 : Days == 1 ? 50 : 46)) every++;
        for (int i = 0; i < all.Count; i++)
        {
            var c = all[i];
            double x = Left + cell * (i + 0.5);
            if (c.Stops.Count > 0)
            {
                var mark = new PathGeometry([new PathFigure(new Point(x - 4.5, bottom), [new LineSegment(new Point(x + 4.5, bottom), false), new LineSegment(new Point(x, bottom - 7), false)], true)]);
                mark.Freeze();
                dc.DrawGeometry(ChartPaint.Hot, null, mark);
            }
            if (c.Games.Count > 0)
            {
                var game = c.Games[0];
                bool fade = LitApp is long lit && !c.Games.Any(g => g.App == lit);
                if (fade) dc.PushOpacity(0.14);
                HeatHover.DrawIcon(dc, this, game.Path, game.Name, x - icon / 2, bottom + 7, icon);
                if (cell >= NumberFrom) ChartPaint.Text(dc, this, Units.DurationShort(game.Seconds), new Point(x, bottom + 37), 10.5, ChartPaint.Faint, ChartPaint.Align.Center);
                if (fade) dc.Pop();
            }
            if (Label(all, i, cell, every) is { } label) ChartPaint.Text(dc, this, label, new Point(x, ActualHeight - 8), 11, ChartPaint.Label, ChartPaint.Align.Center);
        }
    }

    /// <summary>A day's number (its month at the first and where one begins), every few days' date where they're narrow; a week's first day, or only its month.</summary>
    private string? Label(IReadOnlyList<HeatColumn> all, int i, double cell, int every)
    {
        var culture = CultureInfo.CurrentCulture;
        var from = all[i].From;
        if (Days == 1) return cell >= 46 ? i == 0 || from.Day == 1 ? from.ToString("d MMM", culture) : from.Day.ToString(culture) : i % every == 0 ? from.ToString("d MMM", culture) : null;
        if (cell >= 56) return from.ToString("d MMM", culture);
        return from.Day <= 7 ? from.ToString(from.Month == 1 ? "yyyy" : "MMM", culture) : null;
    }

    /// <summary>The column pointed at, lit behind its blocks.</summary>
    private void DrawOver(DrawingContext dc)
    {
        if (_hover is not int i || Columns is not { } all || i >= all.Count) return;
        double cell = Cell;
        RichHover.Lit(dc, new Rect(Left + cell * i + 1, 0, Math.Max(2, cell - 2), ActualHeight - 18));
    }

    // ── The pointer ──

    protected override void OnMouseMove(MouseEventArgs e) => Point(e.GetPosition(this));
    protected override void OnMouseLeave(MouseEventArgs e) => Point(null);

    internal void Point(Point? at)
    {
        var over = at is { } p ? ColumnAt(p.X) : null;
        if (over == _hover) return;
        _hover = over;
        _over.InvalidateVisual();
        HoveredAppChanged?.Invoke();
        if (over is not int i || Tip is not { } make || Columns is not { } all)
        {
            _tip.Hide();
            Cursor = null;
            return;
        }
        Cursor = all[i].Minutes > 0 && OpenCommand is not null ? Cursors.Hand : null;
        _tip.Show(make(all[i]), new Rect(Left + Cell * i, 0, Cell, ActualHeight));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (ColumnAt(e.GetPosition(this).X) is int i && Columns is { } all && all[i].Minutes > 0 && OpenCommand?.CanExecute(all[i]) == true)
        {
            e.Handled = true;
            OpenCommand.Execute(all[i]);
        }
    }
}
