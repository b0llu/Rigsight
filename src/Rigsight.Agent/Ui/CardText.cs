using System.Drawing;
using System.Drawing.Drawing2D;
using Rigsight.Agent.Widgets;

namespace Rigsight.Agent.Ui;

/// <summary>
/// A notification card's words, drawn by DirectWrite in grey as Windows' own notifications are, in the screen's own pixels.
/// GDI+ spaced small letters unevenly at 100%, put ClearType's coloured edges on them (soft on OLED and some other screens)
/// and drew them thin and patchy with ClearType off. Each line starts on a whole pixel up and down. Writing DirectWrite's
/// plain glyphs can't set (Chinese, Arabic, Hindi…) is left to GDI+, which finds a font and shapes it.
/// </summary>
internal sealed class CardText : IDisposable
{
    private readonly Font _font;
    private readonly int _step, _ascent;

    public IReadOnlyList<string> Lines { get; }
    /// <summary>The height its lines take, in pixels.</summary>
    public int Height => Lines.Count * _step;

    private CardText(Font font, Func<Font, IReadOnlyList<string>> lines)
    {
        _font = font;
        var family = font.FontFamily;
        float em = font.Size / family.GetEmHeight(font.Style);
        _step = (int)MathF.Round(family.GetLineSpacing(font.Style) * em);
        _ascent = (int)MathF.Round(family.GetCellAscent(font.Style) * em);
        Lines = lines(font);
    }

    /// <summary>The text laid out in lines no wider than <paramref name="room"/> pixels; null when it has to be drawn the old way.</summary>
    /// <param name="most">The most lines it may take; what's past them ends in "…".</param>
    public static CardText? Lay(string text, string family, float size, float scale, float room, int most = int.MaxValue)
    {
        if (!Plain(text)) return null;
        var font = new Font(family, MathF.Round(size * scale), FontStyle.Regular, GraphicsUnit.Pixel);
        if (DirectWriteText.Width(text.Replace("\n", " ").Replace("\r", ""), font) is null)
        {
            font.Dispose();
            return null;
        }
        return new CardText(font, f => Wrap(text, t => DirectWriteText.Width(t, f) ?? 0, room, most));
    }

    /// <summary>Its width in pixels, the widest line's.</summary>
    public float Width => Lines.Max(l => DirectWriteText.Width(l, _font) ?? 0);

    /// <summary>Draws it with its top-left at a whole pixel of the picture, whatever <paramref name="g"/>'s own scale; false when it couldn't.</summary>
    public bool Draw(Graphics g, Color color, int x, int y)
    {
        var state = g.Save();
        try
        {
            g.ResetTransform();
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            for (int i = 0; i < Lines.Count; i++)
                if (!DirectWriteText.Draw(g, Lines[i], _font, color, x, y + i * _step + _ascent)) return false;
            return true;
        }
        finally { g.Restore(state); }
    }

    /// <summary>Whether each letter stands on its own, left to right: Latin, Greek and Cyrillic with their punctuation and signs.</summary>
    internal static bool Plain(string text) => text.All(c =>
        c is '\n' or '\r' or (>= ' ' and < '\u0300') or (>= '\u0370' and < '\u0483') or (>= '\u048A' and < '\u0590')
            or (>= '\u1E00' and <= '\u200A') or (>= '\u2010' and <= '\u2027') or (>= '\u202F' and <= '\u205F') or (>= '\u2070' and < '\u20D0') or (>= '\u2100' and < '\u2300'));

    /// <summary>The text in lines: broken at spaces, a word wider than the room at a letter.</summary>
    internal static List<string> Wrap(string text, Func<string, float> width, float room, int most)
    {
        var lines = new List<string>();
        foreach (string paragraph in text.Replace("\r", "").Split('\n'))
        {
            string line = "";
            foreach (string word in paragraph.Split(' '))
            {
                string next = line.Length == 0 ? word : $"{line} {word}";
                if (width(next) <= room) { line = next; continue; }
                if (line.Length > 0) lines.Add(line);
                line = word;
                while (line.Length > 1 && width(line) > room)
                {
                    int fits = line.Length - 1;
                    while (fits > 1 && width(line[..fits]) > room) fits--;
                    lines.Add(line[..fits]);
                    line = line[fits..];
                }
            }
            lines.Add(line);
        }
        if (lines.Count <= most) return lines;
        // Past the most: the last line kept ends in "…", at a word where it can.
        var kept = lines.Take(most).ToList();
        string last = kept[^1].TrimEnd();
        while (last.Length > 1 && width(last + "…") > room)
            last = last.LastIndexOf(' ') is > 0 and var space ? last[..space] : last[..^1];
        kept[^1] = last.TrimEnd(' ', ',', '.', ':', ';') + "…";
        return kept;
    }

    public void Dispose() => _font.Dispose();
}
