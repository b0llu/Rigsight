using Rigsight.Controls;
using Rigsight.Converters;
using Rigsight.Core;
using Rigsight.Core.Notices;

namespace Rigsight.ViewModels;

/// <summary>
/// A row of the bell's list before it's shown: the notifications it stands for, newest first (one, or a day's repeats of
/// the same thing), and the "back" that undoes it (the internet's). See <see cref="NoticeFold"/>.
/// </summary>
internal sealed record NoticeGroup(IReadOnlyList<NoticeRecord> All, NoticeRecord? Back = null)
{
    public NoticeRecord Newest => All[0];
    public NoticeRecord Oldest => All[^1];
}

/// <summary>
/// The bell's rows from the kept notifications (1.24, mock-up "The notification bell"): repeats of one kind on one day are
/// one row ("4 times", the range in its text, each time in its hover), and "Your internet is back" joins the "down" row it
/// undoes. Recaps, summaries and RigSight's own stay a row each: each says something of its own.
/// </summary>
internal static class NoticeFold
{
    private static bool Folds(NoticeRecord n) => n.Level is NoticeLevel.Problem or NoticeLevel.Worth && n.Kind != "InternetBack";

    /// <param name="list">Newest first.</param>
    public static List<NoticeGroup> Of(IReadOnlyList<NoticeRecord> list)
    {
        // Each "back" with the nearest "down" before it, so the pair is one row.
        var backOf = new Dictionary<long, NoticeRecord>();
        var joined = new HashSet<NoticeRecord>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Kind != "InternetBack") continue;
            int down = i + 1;
            while (down < list.Count && list[down].Kind is not ("Internet" or "InternetBack")) down++;
            if (down >= list.Count || list[down].Kind != "Internet") continue;
            backOf[list[down].Id] = list[i];
            joined.Add(list[i]);
        }

        var groups = new List<List<NoticeRecord>>();
        var open = new Dictionary<(DateTime Day, string Kind, string Title), List<NoticeRecord>>();
        foreach (var n in list)
        {
            if (joined.Contains(n)) continue;
            // The internet coming back undoes the row, so what's over is said by it when nothing else did.
            var row = backOf.TryGetValue(n.Id, out var back) && !n.IsOver ? n with { IsOver = true, OverAt = back.Time } : n;
            if (Folds(n))
            {
                var key = (n.Time.Date, n.Kind, n.Title);
                if (open.TryGetValue(key, out var same)) { same.Add(row); continue; }
                open[key] = same = [row];
                groups.Add(same);
            }
            else groups.Add([row]);
        }
        return [.. groups.Select(g => new NoticeGroup(g, backOf.GetValueOrDefault(g[0].Id)))];
    }

    private static string At(DateTime t) => TimeText.At(t, "h:mm tt");

    private static string Range(DateTime from, DateTime to) => At(from) == At(to) ? At(from) : Lang.T($"{At(from)} to {At(to)}");

    /// <summary>The row's text: the notification's own, or, for repeats, their range and what they shared.</summary>
    public static string Body(NoticeGroup g)
    {
        if (g.All.Count == 1) return g.Newest.Body;
        string range = Range(g.Oldest.Time, g.Newest.Time);
        var values = g.All.Select(n => n.Facts?.Value).ToList();
        if (g.Newest.Kind == "Alert" && values.All(v => v is not null))
        {
            double low = values.Min()!.Value, high = values.Max()!.Value;
            string app = g.All.Select(n => n.Facts?.App).Distinct().ToList() is [{ Length: > 0 } one] ? one : "";
            string lowText = NoticeWords.Temp(low), highText = NoticeWords.Temp(high);
            return (lowText == highText, app.Length > 0) switch
            {
                (true, true) => Lang.T($"{range}, at {highText}, with {app} running."),
                (true, false) => Lang.T($"{range}, at {highText}."),
                (false, true) => Lang.T($"{range}, between {lowText} and {highText}, with {app} running."),
                _ => Lang.T($"{range}, between {lowText} and {highText}."),
            };
        }
        return $"{range}. {g.Newest.Body}";
    }

    /// <summary>"4 times"; null for one.</summary>
    public static string? Times(NoticeGroup g) => g.All.Count > 1 ? Lang.T($"{g.All.Count} times") : null;

    /// <summary>The most rows a hover lists; the oldest past it are counted on the last.</summary>
    private const int MostRows = 8;

    /// <summary>Each time in the hover of a folded row, or how long the internet was away; null for a plain row.</summary>
    public static RichTip? Tip(NoticeGroup g)
    {
        var n = g.Newest;
        if (g.All.Count == 1) return g.Back is { } back ? new RichTip(n.Title) { Sub = back.Body } : null;
        var rows = new List<RichRow>();
        var chron = g.All.Reverse().ToList();
        // A run kept in the list for one reason is one row ("9:13 PM to 10:03 PM", "6 kept in the list, inside your usual…").
        for (int i = 0; i < chron.Count;)
        {
            int j = i + 1;
            while (j < chron.Count && !chron[i].Shown && !chron[j].Shown && chron[j].Facts?.Why == chron[i].Facts?.Why) j++;
            rows.Add(Row(chron.GetRange(i, j - i)));
            i = j;
        }
        string? aside = null;
        if (rows.Count > MostRows)
        {
            int more = rows.Count - MostRows;
            aside = more == 1 ? Lang.T("1 more before these") : Lang.T($"{more} more before these");
            rows.RemoveRange(0, more);
        }
        var apps = g.All.Select(x => x.Facts?.App).Distinct().ToList();
        var limits = g.All.Select(x => x.Facts?.Limit).Distinct().ToList();
        string? limit = limits is [double l] ? NoticeWords.Temp(l) : null;
        string? app = apps is [{ Length: > 0 } a] ? a : null;
        string? sub = (app, limit) switch
        {
            ({ } p, { } q) => Lang.T($"{p} in front · limit {q}"),
            ({ } p, null) => Lang.T($"{p} in front"),
            (null, { } q) => Lang.T($"Limit {q}"),
            _ => null,
        };
        return new RichTip(Lang.T($"{n.Title}, {g.All.Count} times")) { Sub = sub, Rows = rows, Aside = aside };
    }

    private static RichRow Row(List<NoticeRecord> run)
    {
        var first = run[0];
        var dot = ResourceBrushConverter.Of(first.Shown ? "WarmBrush" : "FaintBrush") ?? System.Windows.Media.Brushes.Gray;
        var values = run.Select(n => n.Facts?.Value).OfType<double>().ToList();
        string value = values.Count == 0 ? "" : NoticeWords.Temp(values.Min()) is var lo && NoticeWords.Temp(values.Max()) is var hi && lo == hi ? hi
            : Lang.T($"{Units.TempShort(values.Min()).TrimEnd('°')} to {NoticeWords.Temp(values.Max())}");
        return new RichRow(dot, Range(first.Time, run[^1].Time), value, Why(first, run.Count));
    }

    /// <summary>Whether it came as a card or was only kept, and why.</summary>
    private static string? Why(NoticeRecord n, int count)
    {
        string usual = n.Facts is { HasUsual: true, Low: double lo, High: double hi }
            ? Units.TempShort(lo) == Units.TempShort(hi) ? NoticeWords.Temp(hi) : Lang.T($"{Units.TempShort(lo).TrimEnd('°')} to {NoticeWords.Temp(hi)}") : "";
        return n.Facts?.Why switch
        {
            NoticeFacts.First => Lang.T("Shown as a card, the first of this play"),
            NoticeFacts.Stretch => Lang.T("Shown as a card"),
            NoticeFacts.Above => Lang.T("Shown as a card, above your usual"),
            NoticeFacts.Hotter => Lang.T("Shown as a card, hotter than the last one"),
            NoticeFacts.Inside when count > 1 => usual.Length > 0 ? Lang.T($"{count} kept in the list, inside your usual {usual}") : Lang.T($"{count} kept in the list, inside your usual"),
            NoticeFacts.Inside => usual.Length > 0 ? Lang.T($"Kept in the list, inside your usual {usual}") : Lang.T("Kept in the list, inside your usual"),
            NoticeFacts.Again when count > 1 => Lang.T($"{count} kept in the list"),
            NoticeFacts.Again => Lang.T("Kept in the list"),
            _ when n.Kind == "Alert" || !n.Shown => n.Shown ? Lang.T("Shown as a card") : count > 1 ? Lang.T($"{count} kept in the list") : Lang.T("Kept in the list"),
            _ => null,
        };
    }
}
