using System.Windows;
using System.Windows.Media;
using Rigsight.Core;

namespace Rigsight.Controls;

/// <summary>A stretch marked on the temperature chart: its ends (Unix milliseconds), its lowest and highest (°C), and the palette colour of its part.</summary>
public sealed record HeatMark(long From, long To, double Low, double High, string ColorKey);

/// <summary>
/// The load and the power at a point of the temperature chart, and what's usual for that kind of minute (1.24): the rows
/// under the temperatures in its hover, so a rise during a game reads differently from a rise at rest.
/// </summary>
public sealed record HeatMore(double? CpuLoad, double? GpuLoad, double? CpuPower, double? GpuPower, string? Usual)
{
    private const double Pad = 9, RowH = 30, UsualH = 24;

    /// <summary>The room it takes, the same whether or not there's anything to say. Hours and days have no usual.</summary>
    internal static double Height(bool usual) => 8 + Pad * 2 + RowH * 2 + (usual ? UsualH : 0);

    internal static void Draw(DrawingContext dc, Visual v, HeatMore? more, double x, double y, double width)
    {
        y += 8;
        dc.DrawRoundedRectangle(ChartPaint.Track, null, new Rect(x, y, width, Pad * 2 + RowH * 2), 8, 8);
        string Load(double? l) => l is double d && double.IsFinite(d) ? $"{Math.Round(d):0}%" : "—";
        string Watts(double? w) => w is double d && double.IsFinite(d) ? $"{Math.Round(d):0} W" : "—";
        var cells = new[] { (Lang.T("CPU LOAD"), Load(more?.CpuLoad)), (Lang.T("GPU LOAD"), Load(more?.GpuLoad)), (Lang.T("CPU POWER"), Watts(more?.CpuPower)), (Lang.T("GPU POWER"), Watts(more?.GpuPower)) };
        double half = (width - Pad * 2) / 2;
        for (int i = 0; i < cells.Length; i++)
        {
            double cx = x + Pad + i % 2 * half, cy = y + Pad + i / 2 * RowH;
            ChartPaint.Text(dc, v, cells[i].Item1, new Point(cx, cy), 10, ChartPaint.Faint, middle: false, bold: true);
            ChartPaint.Text(dc, v, cells[i].Item2, new Point(cx, cy + 12), 12, ChartPaint.TextBrush, middle: false);
        }
        if (more?.Usual is { Length: > 0 } usual)
        {
            var ft = ChartPaint.Format(v, usual, 11.5, ChartPaint.Faint);
            ft.MaxTextWidth = Math.Max(10, width);
            ft.MaxLineCount = 1;
            ft.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(ft, new Point(x, y + Pad * 2 + RowH * 2 + 7));
        }
    }
}
