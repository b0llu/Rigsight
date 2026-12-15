using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Slow;

namespace Rigsight.Controls;

/// <summary>
/// The minutes around a slow moment in three lanes, each with its own scale: how long the drive took to answer (or how much
/// the drives moved, from before that was recorded), the CPU, and memory. The slow stretch is a soft band across them, a
/// freeze a solid line of its own, so the two aren't taken for one length of time.
/// </summary>
public sealed class SlowChart : FrameworkElement
{
    public SlowChart() => KeptPicture.Keep(this);

    public static readonly DependencyProperty PageProperty = DependencyProperty.Register(
        nameof(Page), typeof(Models.SlowPage), typeof(SlowChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Models.SlowPage? Page { get => (Models.SlowPage?)GetValue(PageProperty); set => SetValue(PageProperty, value); }

    private const double Left = 118, Right = 8, Head = 34, FootH = 26, LaneGap = 22;

    private Point? _pointer;

    protected override void OnMouseMove(MouseEventArgs e) { _pointer = e.GetPosition(this); InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _pointer = null; InvalidateVisual(); }
    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Page is not { Minutes.Count: > 1 } page || ActualWidth < 260 || ActualHeight < 160) return;
        var list = page.Minutes;
        int n = list.Count;
        double wide = ActualWidth - Left - Right, step = wide / (n - 1), bottom = ActualHeight - FootH;
        double laneH = (bottom - Head - 2 * LaneGap) / 3;
        double X(double i) => Left + step * i;
        double At(long ts) => X((ts - list[0].Ts) / 60.0);
        var lime = ChartPaint.Res("LimeColor", 0xA0);

        // The stretch: half a minute's room on each side, so one minute is a band too.
        var band = new Rect(new Point(Math.Max(Left, At(page.From) - step / 2), 0), new Point(Math.Min(X(n - 1), At(page.To) + step / 2), bottom));
        dc.DrawRoundedRectangle(page.IsLook ? ChartPaint.Brush(ChartPaint.Res("TextColor", 0xFF), 0.06) : ChartPaint.Brush(lime, 0.10), null, band, 5, 5);

        double most = list.Max(m => page.HasAnswers ? m.DriveUs ?? 0 : m.DiskRate ?? 0);
        // At least 10 ms (50 MB/s) tall, so a drive that only ever answered quickly stays a flat line.
        double driveTop = Math.Max(most, page.HasAnswers ? 10_000 : 50e6) * 1.1;
        double ram = page.RamTotalGb ?? Math.Max(1, list.Max(m => m.RamGb ?? 0) * 1.1);
        Lane(0, page.DriveName, page.HasAnswers ? Lang.T("ms to answer") : Lang.T("read and written"), "DriveColor", m => page.HasAnswers ? m.DriveUs : m.DiskRate, driveTop);
        Lane(1, "CPU", Lang.T("% in use"), "CpuColor", m => m.Cpu, 100);
        Lane(2, Lang.T("Memory"), page.RamTotalGb is double all ? Lang.T($"GB of {all:0}") : "GB", "PurpleColor", m => m.RamGb, ram);

        // The times, every 5 minutes, as many as fit.
        int every = step * 5 >= 46 ? 5 : 10;
        for (int i = 0; i < n; i++)
        {
            var t = TimeUtil.FromUnix(list[i].Ts);
            if (t.Minute % every == 0)
                ChartPaint.Text(dc, this, t.ToString(TimeText.Is24 ? "H:mm" : "h:mm"), new Point(X(i), ActualHeight - FootH / 2 + 3), 11, ChartPaint.Label, ChartPaint.Align.Center);
        }

        if (page.Freezes.Count > 0)
        {
            var solid = ChartPaint.Brush(lime);
            double first = 0;
            foreach (var f in page.Freezes)
            {
                double x = X(Math.Clamp((f.AtMs / 1000.0 - list[0].Ts) / 60 - 0.5, 0, n - 1));
                if (first == 0) first = x;
                dc.DrawRoundedRectangle(solid, null, new Rect(Math.Round(x) - 1.5, 0, Math.Max(3, step * f.Ms / 60_000.0), bottom), 1.5, 1.5);
            }
            string text = page.FreezeText ?? "";
            double width = ChartPaint.Width(this, text, 12, solid, bold: true), at = first + 10 + step * page.Freezes[0].Ms / 60_000.0;
            bool fits = at + width < ActualWidth;
            ChartPaint.Text(dc, this, text, new Point(fits ? at : first - 8, 10), 12, solid, fits ? ChartPaint.Align.Left : ChartPaint.Align.Right, bold: true);
        }

        if (_pointer is { } p && p.X >= Left - step / 2)
        {
            int i = Math.Clamp((int)Math.Round((p.X - Left) / step), 0, n - 1);
            var column = new Rect(X(i) - step / 2, 0, step, bottom);
            RichHover.Lit(dc, column);
            RichHover.Draw(dc, this, page.Tip(list[i]), column, new Rect(0, -60, ActualWidth, ActualHeight + 60));
        }

        void Lane(int at, string name, string unit, string color, Func<SlowMinute, double?> value, double top)
        {
            double y0 = Head + at * (laneH + LaneGap), floor = y0 + laneH;
            ChartPaint.Text(dc, this, name, new Point(0, y0 + laneH / 2 - 9), 13, ChartPaint.TextBrush, bold: true);
            ChartPaint.Text(dc, this, unit, new Point(0, y0 + laneH / 2 + 9), 11.5, ChartPaint.Faint);
            var line = new Pen(ChartPaint.Grid, 1);
            line.Freeze();
            dc.DrawLine(line, new Point(Left, Math.Round(floor) + 0.5), new Point(X(n - 1), Math.Round(floor) + 0.5));
            var c = ChartPaint.Res(color, 0x80);
            var pen = new Pen(ChartPaint.Brush(c), 2) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            double Y(double v) => floor - Math.Clamp(v / top, 0, 1) * laneH;
            // Broken where a minute has nothing; a drive not used in a minute took no time to answer, so it stays on the floor.
            double? Of(int i) => value(list[i]) ?? (at == 0 && list[i].Cpu is not null ? 0 : null);
            for (int i = 0; i < n; i++)
            {
                if (Of(i) is null) continue;
                int end = i;
                while (end + 1 < n && Of(end + 1) is not null) end++;
                StreamGeometry stroke = new(), area = new();
                using (var g = stroke.Open())
                using (var a = area.Open())
                {
                    a.BeginFigure(new Point(X(i), floor), true, true);
                    for (int k = i; k <= end; k++)
                    {
                        var pt = new Point(X(k), Y(Of(k)!.Value));
                        if (k == i) g.BeginFigure(pt, false, false); else g.LineTo(pt, true, true);
                        a.LineTo(pt, false, false);
                    }
                    a.LineTo(new Point(X(end), floor), false, false);
                }
                stroke.Freeze();
                area.Freeze();
                dc.DrawGeometry(ChartPaint.Brush(c, 0.13), null, area);
                dc.DrawGeometry(null, pen, stroke);
                i = end;
            }
        }
    }
}
