using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Rigsight.Core;

namespace Rigsight.Controls;

/// <summary>
/// An icon in a rich hover: an app's own picture (<see cref="Image"/>), a glyph of Windows' icon font in a tinted square
/// (<see cref="Ink"/> on <see cref="Back"/>, a driver's kind), or a letter on a grey square when there's neither.
/// </summary>
public sealed record RichIcon(ImageSource? Image = null, string? Glyph = null, Brush? Ink = null, Brush? Back = null, string? Letter = null);

/// <summary>A row of a rich hover's parts: a round dot in the part's own colour, its name, its figure, and a grey line under it.</summary>
public sealed record RichRow(Brush Dot, string Name, string Value, string? Under = null);

/// <summary>
/// A fact in the rich hover's shaded box: a small caps label over its value, sharing a row with the others (see
/// <see cref="RichHover.Rows"/>), or a row of its own (<see cref="Wide"/>), with an icon, and a grey <see cref="Detail"/>
/// after the value ("Windows' graphics system · dxgkrnl.sys", "85° your alert").
/// </summary>
/// <param name="Corner">Said quietly at the right of the label's line, as it's written (a side's time: "6h 48m").</param>
public sealed record RichFact(string Label, string Value, bool Wide = false, RichIcon? Icon = null, string? Detail = null, Brush? Brush = null, string? Corner = null);

/// <summary>A line of a rich hover's note: its icon, its words and a figure at its right. <see cref="Wrap"/>: a sentence, over as many lines as it takes (else cut with "…").</summary>
public sealed record RichItem(RichIcon? Icon, string Text, string? Right = null, bool Wrap = false);

/// <summary>A shaded note under the facts: a small caps label ("IN FRONT", "ALSO BUSY THIS HOUR") and its lines.</summary>
public sealed record RichNote(string Label, IReadOnlyList<RichItem> Items);

/// <summary>
/// The app a hover names, on a line of its own under the title (2026-12-13, the approved mock-up; before, "Google Chrome in
/// front" in small grey was read past): its icon, its name, and how it was used in grey under it ("In use", "Playing", "In
/// use for 21m, Google Chrome for 16m"). With no <see cref="Name"/>, <see cref="Line"/> alone ("No app in use"), in the same
/// height, so the box doesn't jump as the pointer moves. It says what was in use, never that it made the heat.
/// </summary>
public sealed record RichApp(string? Name, string Line, RichIcon Icon)
{
    /// <summary>An app with its own icon, or its first letter when it has none.</summary>
    public static RichApp Of(string name, string? path, string line) => new(name, line,
        Services.IconCache.Get(path) is { } image ? new RichIcon(Image: image) : new RichIcon(Letter: name.Length > 0 ? name[..1].ToUpperInvariant() : "?"));

    /// <summary>No app to name, and why (<see cref="NoApp"/> when none is given).</summary>
    public static RichApp None(string? line = null) => new(null, line ?? NoApp, new RichIcon(Glyph: "\uE7F4", Ink: ChartPaint.Faint));

    /// <summary>Nothing was in front and in use (the screen locked, nobody at the PC).</summary>
    public static string NoApp => Lang.T("No app in use");

    /// <summary>A minute's line.</summary>
    public static string Now(bool game) => game ? Lang.C("app", "Playing") : Lang.T("In use");

    /// <summary>A longer stretch's line, with how long.</summary>
    public static string For(bool game, double seconds) =>
        game ? Lang.T($"Played for {Units.Duration(seconds)}") : Lang.T($"In use for {Units.Duration(seconds)}");
}

/// <summary>
/// What a rich hover says (1.22.0, the approved mock-up's richTip): a title and a grey line under it (or the app in use
/// then, see <see cref="RichApp"/>), one big figure with its word, a split bar in the parts' colours and their rows, the facts in a shaded box,
/// notes of what's behind it with their icons, a line in the update colour, and what a click does under a thin line. Any
/// part left empty is left out.
/// </summary>
public sealed record RichTip(string Title)
{
    public string? Sub { get; init; }
    /// <summary>The app in use then, under the title (in place of <see cref="Sub"/>).</summary>
    public RichApp? App { get; init; }
    public string Big { get; init; } = "";
    public string BigWord { get; init; } = "";
    public Brush? BigBrush { get; init; }
    public IReadOnlyList<(Brush Brush, double Value)> Split { get; init; } = [];
    public IReadOnlyList<RichRow> Rows { get; init; } = [];
    public IReadOnlyList<RichFact> Facts { get; init; } = [];
    public IReadOnlyList<RichNote> Notes { get; init; } = [];
    /// <summary>The notes go above the facts (what limited the GPU: which games it was comes before its watts).</summary>
    public bool NotesFirst { get; init; }
    public string? Mark { get; init; }
    /// <summary>A quiet line after <see cref="Mark"/>, in the faint grey (1.23.0: an older part's day on the GPU and CPU history).</summary>
    public string? Aside { get; init; }
    public string? Foot { get; init; }
}

/// <summary>
/// The rich hover box any chart can draw (1.22.0: Latency's hours, Power's days; the quality bar is Reports' Active time
/// hover, see <see cref="DailyBars"/>): about 340 px wide so names stay on one line, beside the lit column of the bar
/// hovered, kept inside the bounds it's given. Dots and icons keep their size; a line that doesn't fit is cut with "…",
/// never wrapped over the figure beside it.
/// </summary>
internal static class RichHover
{
    public const double Width = 340;
    private const double PadX = 14, PadY = 12, BoxPad = 10, Corner = 10, IconSize = 20, AppIcon = 28, AppH = 36;

    private static readonly Typeface IconFace = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    /// <summary>The hovered bar's column, lit faintly behind it (as Reports and the mock-up do).</summary>
    public static void Lit(DrawingContext dc, Rect column)
    {
        var lit = ChartPaint.Brush(ChartPaint.Res("TextColor", 0xFF), 0.05);
        dc.DrawRoundedRectangle(lit, null, column, 6, 6);
    }

    /// <summary>
    /// Draws <paramref name="tip"/> beside <paramref name="bar"/> (its right, or its left near the right edge), its top level
    /// with the bar's top and moved up to fit inside <paramref name="bounds"/>. Returns where it was drawn.
    /// </summary>
    public static Rect Draw(DrawingContext dc, Visual v, RichTip tip, Rect bar, Rect bounds)
    {
        double h = Lay(null, v, tip, 0, 0);
        double x = bar.Right + 12;
        if (x + Width > bounds.Right) x = bar.Left - 12 - Width;
        if (x < bounds.Left) x = bounds.Left;
        double y = Math.Max(bounds.Top, Math.Min(bar.Top, bounds.Bottom - h));
        x = Math.Round(x) + 0.5;
        y = Math.Round(y) + 0.5;
        dc.DrawRoundedRectangle(ChartPaint.TooltipBg, ChartPaint.TooltipBorder, new Rect(x, y, Width, h), Corner, Corner);
        Lay(dc, v, tip, x, y);
        return new Rect(x, y, Width, h);
    }

    /// <summary>How tall the box is for <paramref name="tip"/> (what <see cref="Draw"/> would draw).</summary>
    public static double Height(Visual v, RichTip tip) => Lay(null, v, tip, 0, 0);

    // Lays the box out from its top left: draws with a drawing context, only measures without one. Returns its height.
    private static double Lay(DrawingContext? dc, Visual v, RichTip t, double x, double y)
    {
        double inner = Width - 2 * PadX, left = x + PadX, top = y + PadY, ty = top;

        // The title, and the grey line under it.
        var title = One(v, t.Title, 13, ChartPaint.TextBrush, inner, bold: true);
        dc?.DrawText(title, new Point(left, ty));
        ty += title.Height;
        if (t.Sub is { Length: > 0 } subText)
        {
            ty += 2;
            var sub = One(v, subText, 12, ChartPaint.Muted, inner);
            dc?.DrawText(sub, new Point(left, ty));
            ty += sub.Height;
        }

        // The app in use then: its icon, its name, and its grey line; with none to name, that line alone, in the same height.
        if (t.App is { } app)
        {
            ty += 8;
            if (dc is not null)
            {
                double tx = left + AppIcon + 10, room = inner - AppIcon - 10;
                DrawIcon(dc, v, app.Icon, new Rect(left, ty + (AppH - AppIcon) / 2, AppIcon, AppIcon));
                if (app.Name is { Length: > 0 } appName)
                {
                    var name = One(v, appName, 15, ChartPaint.TextBrush, room, bold: true);
                    var line = One(v, app.Line, 12, ChartPaint.Muted, room);
                    double nameY = ty + (AppH - name.Height - line.Height) / 2;
                    dc.DrawText(name, new Point(tx, nameY));
                    dc.DrawText(line, new Point(tx, nameY + name.Height));
                }
                else
                {
                    var line = One(v, app.Line, 14, ChartPaint.Muted, room);
                    dc.DrawText(line, new Point(tx, ty + (AppH - line.Height) / 2));
                }
            }
            ty += AppH + 3;
        }

        // The big figure and its word on one baseline.
        if (t.Big.Length > 0)
        {
            ty += 8;
            var big = One(v, t.Big, 22, t.BigBrush ?? ChartPaint.TextBrush, inner, bold: true);
            var word = One(v, t.BigWord, 12, ChartPaint.Muted, Math.Max(10, inner - big.Width - 6));
            if (dc is not null)
            {
                dc.DrawText(big, new Point(left, ty));
                if (t.BigWord.Length > 0) dc.DrawText(word, new Point(left + big.Width + 6, ty + big.Baseline - word.Baseline));
            }
            ty += big.Height;
        }

        // The split: one thin bar of the parts in their colours, a 2 px gap between them.
        double all = t.Split.Sum(s => Math.Max(0, s.Value));
        if (all > 0)
        {
            ty += 10;
            if (dc is not null)
            {
                dc.PushClip(new RectangleGeometry(new Rect(left, ty, inner, 6), 3, 3));
                double bx = left;
                foreach (var (brush, value) in t.Split)
                {
                    if (value <= 0) continue;
                    double w = inner * value / all;
                    dc.DrawRectangle(brush, null, new Rect(bx, ty, Math.Max(0, w - 2), 6));
                    bx += w;
                }
                dc.Pop();
            }
            ty += 6;
        }

        // The parts' rows: a dot, the name, its grey line after it where there's room (else under it), the figure at the right.
        if (t.Rows.Count > 0)
        {
            ty += 9;
            for (int i = 0; i < t.Rows.Count; i++)
            {
                var r = t.Rows[i];
                var value = One(v, r.Value, 12.5, ChartPaint.TextBrush, inner / 2, bold: true);
                double room = inner - 18 - value.Width - 8;
                var name = One(v, r.Name, 12.5, ChartPaint.TextBrush, room);
                var under = r.Under is { Length: > 0 } u ? One(v, u, 11.5, ChartPaint.Faint, inner - 18) : null;
                bool beside = under is not null && name.Width + 8 + under.Width <= room;
                double rowH = Math.Max(name.Height, value.Height);
                if (dc is not null)
                {
                    dc.DrawEllipse(r.Dot, null, new Point(left + 4, ty + rowH / 2), 4, 4);
                    dc.DrawText(name, new Point(left + 18, ty + (rowH - name.Height) / 2));
                    if (beside) dc.DrawText(under!, new Point(left + 18 + name.Width + 8, ty + (rowH - name.Height) / 2 + name.Baseline - under!.Baseline));
                    dc.DrawText(value, new Point(left + inner - value.Width, ty + (rowH - value.Height) / 2));
                }
                ty += rowH;
                if (under is not null && !beside)
                {
                    dc?.DrawText(under, new Point(left + 18, ty - 1));
                    ty += under.Height - 1;
                }
                if (i < t.Rows.Count - 1) ty += 5;
            }
        }

        // Each note in a shaded box of its own: its label, then its lines with their icons and figures.
        void NoteBoxes()
        {
            foreach (var note in t.Notes)
            {
                if (note.Items.Count == 0) continue;
                ty += 8;
                double boxTop = ty, ny = ty + 9, w = inner - 2 * BoxPad;
                var drawn = new List<(FormattedText Text, Point At)>();
                var icons = new List<(RichIcon Icon, Rect At)>();
                var label = One(v, note.Label.ToUpper(CultureInfo.CurrentCulture), 10, ChartPaint.Faint, w, bold: true);
                drawn.Add((label, new Point(left + BoxPad, ny)));
                ny += label.Height;
                foreach (var item in note.Items)
                {
                    ny += 5;
                    double ix = left + BoxPad, iconW = item.Icon is null ? 0 : IconSize + 8;
                    var right = item.Right is { Length: > 0 } r ? One(v, r, 12.5, ChartPaint.TextBrush, w / 2, bold: true) : null;
                    double textW = w - iconW - (right is null ? 0 : right.Width + 8);
                    var text = item.Wrap ? Wrapped(v, item.Text, 12.5, ChartPaint.TextBrush, textW) : One(v, item.Text, 12.5, ChartPaint.TextBrush, textW);
                    double lineH = Math.Max(item.Icon is null ? 0 : IconSize, text.Height);
                    if (item.Icon is { } icon) icons.Add((icon, new Rect(ix, ny + (lineH - IconSize) / 2, IconSize, IconSize)));
                    drawn.Add((text, new Point(ix + iconW, ny + (lineH - text.Height) / 2)));
                    if (right is not null) drawn.Add((right, new Point(ix + w - right.Width, ny + (lineH - right.Height) / 2)));
                    ny += lineH;
                }
                double boxH = ny - boxTop + 9;
                if (dc is not null)
                {
                    dc.DrawRoundedRectangle(ChartPaint.Track, null, new Rect(left, boxTop, inner, boxH), 8, 8);
                    foreach (var (icon, at) in icons) DrawIcon(dc, v, icon, at);
                    foreach (var (text, at) in drawn) dc.DrawText(text, at);
                }
                ty += boxH;
            }
        }
        if (t.NotesFirst) NoteBoxes();

        // The facts in a shaded box, filling its width (2026-12-08, approved mock-up): see Rows.
        if (t.Facts.Count > 0)
        {
            ty += 10;
            double boxTop = ty, fy = ty + 9, full = inner - 2 * BoxPad;
            var rows = Rows(v, t.Facts, full);
            // Measured first (the box goes under them), drawn after it.
            var drawn = new List<(FormattedText Text, Point At)>();
            var icons = new List<(RichIcon Icon, Rect At)>();
            for (int r = 0; r < rows.Count; r++)
            {
                double rowH = 0, colW = CellWidth(full, rows[r].Count);
                // The row's values on one line, under its tallest label (one may take two lines).
                var corners = rows[r].Select(f => f.Corner is { Length: > 0 } corner ? One(v, corner, 11, ChartPaint.Faint, colW / 2) : null).ToList();
                var labels = rows[r].Select((f, c) => One(v, f.Label.ToUpper(CultureInfo.CurrentCulture), 10, ChartPaint.Faint,
                    colW - (corners[c] is { } k ? k.Width + 8 : 0), bold: true, lines: 2)).ToList();
                double labelH = labels.Max(l => l.Height);
                for (int c = 0; c < rows[r].Count; c++)
                {
                    var f = rows[r][c];
                    double cw = colW, cx = left + BoxPad + c * (colW + ColGap);
                    var label = labels[c];
                    drawn.Add((label, new Point(cx, fy)));
                    if (corners[c] is { } corner) drawn.Add((corner, new Point(cx + cw - corner.Width, fy + (label.Height > 16 ? 0 : (label.Height - corner.Height) / 2))));
                    double vy = fy + labelH + 2, h;
                    if (f.Icon is { } icon)
                    {
                        double tx = cx + IconSize + 8, room = cw - IconSize - 8;
                        var val = One(v, f.Value, 12.5, f.Brush ?? ChartPaint.TextBrush, room);
                        double lineH = Math.Max(IconSize, val.Height);
                        icons.Add((icon, new Rect(cx, vy + (lineH - IconSize) / 2, IconSize, IconSize)));
                        drawn.Add((val, new Point(tx, vy + (lineH - val.Height) / 2)));
                        if (f.Detail is { Length: > 0 } detail && room - val.Width > 30)
                        {
                            var d = One(v, $" · {detail}", 12.5, ChartPaint.Faint, room - val.Width);
                            drawn.Add((d, new Point(tx + val.Width, vy + (lineH - d.Height) / 2)));
                        }
                        h = labelH + 2 + lineH;
                    }
                    else
                    {
                        var val = One(v, f.Value, 12.5, f.Brush ?? ChartPaint.TextBrush, cw);
                        drawn.Add((val, new Point(cx, vy)));
                        // Its grey word after the value, where all of it fits ("85° your alert"); else left out, never cut.
                        if (f.Detail is { Length: > 0 } detail && ChartPaint.Format(v, detail, 11.5, ChartPaint.Faint) is var d && val.Width + 5 + d.Width <= cw)
                            drawn.Add((d, new Point(cx + val.Width + 5, vy + val.Baseline - d.Baseline)));
                        h = labelH + 2 + val.Height;
                    }
                    rowH = Math.Max(rowH, h);
                }
                fy += rowH + (r < rows.Count - 1 ? 8 : 0);
            }
            double boxH = fy - boxTop + 9;
            if (dc is not null)
            {
                dc.DrawRoundedRectangle(ChartPaint.Track, null, new Rect(left, boxTop, inner, boxH), 8, 8);
                foreach (var (icon, at) in icons) DrawIcon(dc, v, icon, at);
                foreach (var (text, at) in drawn) dc.DrawText(text, at);
            }
            ty += boxH;
        }

        if (!t.NotesFirst) NoteBoxes();

        // A line in the update colour (dropped readings, a change that day).
        if (t.Mark is { Length: > 0 } mark)
        {
            ty += 9;
            var m = Wrapped(v, mark, 12, ChartPaint.FpsMarkText, inner);
            dc?.DrawText(m, new Point(left, ty));
            ty += m.Height;
        }

        // A quiet line in the faint grey (what a stretch was on, where that isn't the part now).
        if (t.Aside is { Length: > 0 } aside)
        {
            ty += t.Mark is { Length: > 0 } ? 4 : 9;
            var a = Wrapped(v, aside, 12, ChartPaint.Faint, inner);
            dc?.DrawText(a, new Point(left, ty));
            ty += a.Height;
        }

        // What a click does, under a thin line across the box.
        if (t.Foot is { Length: > 0 } foot)
        {
            ty += 10;
            if (dc is not null) dc.DrawLine(ChartPaint.TooltipBorder, new Point(x + 1, Math.Round(ty) + 0.5), new Point(x + Width - 1, Math.Round(ty) + 0.5));
            ty += 1 + 7;
            var f = One(v, foot, 11.5, ChartPaint.Faint, inner);
            dc?.DrawText(f, new Point(left, ty));
            ty += f.Height;
        }
        return ty - y + PadY;
    }

    private const double ColGap = 10;

    /// <summary>The width of each of <paramref name="count"/> facts sharing a row of <paramref name="full"/>.</summary>
    private static double CellWidth(double full, int count) => count <= 1 ? full : (full - (count - 1) * ColGap) / count;

    /// <summary>
    /// The facts' rows, filling the box at any count (2026-12-08, approved mock-up; before, two to a row left a hole beside
    /// one or three): a wide fact on a row of its own; between them, one to three plain facts in one row, four as two by
    /// two, five or more three to a row and then the rest. Three sit side by side only when every label there fits on one
    /// line (and none has an icon); else two to a row, a lone last one across the whole row.
    /// </summary>
    internal static List<List<RichFact>> Rows(Visual v, IReadOnlyList<RichFact> facts, double full)
    {
        var rows = new List<List<RichFact>>();
        var run = new List<RichFact>();
        bool FitsThree(RichFact f)
        {
            if (f.Icon is not null) return false;
            double room = CellWidth(full, 3);
            if (f.Corner is { Length: > 0 } corner) room -= ChartPaint.Format(v, corner, 11, ChartPaint.Faint).Width + 8;
            return ChartPaint.Format(v, f.Label.ToUpper(CultureInfo.CurrentCulture), 10, ChartPaint.Faint, bold: true).Width <= room;
        }
        void Flush()
        {
            if (run.Count == 0) return;
            int n = run.Count;
            List<int> sizes = n <= 3 ? [n] : n == 4 ? [2, 2] : [.. Enumerable.Range(0, (n + 2) / 3).Select(i => Math.Min(3, n - 3 * i))];
            int at = 0;
            var laid = new List<List<RichFact>>();
            foreach (int size in sizes)
            {
                laid.Add(run.GetRange(at, size));
                at += size;
            }
            if (laid.Any(r => r.Count == 3 && !r.All(FitsThree)))
                laid = [.. run.Chunk(2).Select(c => c.ToList())];
            rows.AddRange(laid);
            run.Clear();
        }
        foreach (var f in facts)
        {
            if (!f.Wide)
            {
                run.Add(f);
                continue;
            }
            Flush();
            rows.Add([f]);
        }
        Flush();
        return rows;
    }

    // One line, cut with "…" where it doesn't fit (a name beside a figure never wraps under it); a label may take two.
    private static FormattedText One(Visual v, string text, double size, Brush brush, double width, bool bold = false, int lines = 1)
    {
        var ft = ChartPaint.Format(v, text, size, brush, bold);
        ft.MaxTextWidth = Math.Max(1, width);
        ft.MaxLineCount = lines;
        ft.Trimming = TextTrimming.CharacterEllipsis;
        return ft;
    }

    private static FormattedText Wrapped(Visual v, string text, double size, Brush brush, double width)
    {
        var ft = ChartPaint.Format(v, text, size, brush);
        ft.MaxTextWidth = Math.Max(1, width);
        return ft;
    }

    /// <summary>An icon in its square: an app's picture, a glyph on its kind's tint, or its letter on grey.</summary>
    private static void DrawIcon(DrawingContext dc, Visual v, RichIcon icon, Rect at)
    {
        if (icon.Image is { } image)
        {
            dc.DrawImage(image, at);
            return;
        }
        dc.DrawRoundedRectangle(icon.Back ?? ChartPaint.Track, null, at, 6, 6);
        if (icon.Glyph is { Length: > 0 } glyph)
        {
            var g = new FormattedText(glyph, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, IconFace, Math.Round(at.Height * 0.48),
                icon.Ink ?? ChartPaint.Muted, VisualTreeHelper.GetDpi(v).PixelsPerDip);
            dc.DrawText(g, new Point(at.Left + (at.Width - g.Width) / 2, at.Top + (at.Height - g.Height) / 2));
        }
        else if (icon.Letter is { Length: > 0 } letter)
        {
            var l = ChartPaint.Format(v, letter, Math.Round(at.Height * 0.46), icon.Ink ?? ChartPaint.Muted, bold: true);
            dc.DrawText(l, new Point(at.Left + (at.Width - l.Width) / 2, at.Top + (at.Height - l.Height) / 2));
        }
    }
}
