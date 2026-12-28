using Rigsight.Core.Settings;
using Rigsight.Core.Stability;

namespace Rigsight.Core.Reports;

/// <summary>
/// How long a change's result ("The GPU runs 6° hotter since driver 618.10") stays on Home. It's news, not the PC's
/// state: it leaves once its before and after was opened, from any page, else by itself some days after Home first showed
/// it. It's back once if it turns from possible to likely, or from better to worse. The Timeline keeps it either way.
/// </summary>
public static class HomeNews
{
    /// <summary>The days an unopened result stays, from when Home first showed it: longer when it's likely the change.</summary>
    public const int LikelyDays = 7, PossibleDays = 3;

    /// <summary>Entries are kept this long, past the last day their result could be on Home.</summary>
    private const int KeepDays = 30;

    public static string KeyOf(DateTime day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Whether a result is still news on Home, by what was shown and opened before.</summary>
    public static Func<ChangeResult, bool> Of(TrySettings shown, DateTime now) => r =>
        shown.Results?.GetValueOrDefault(KeyOf(r.Day)) is not { } was || SaysMore(was, r)
        || !was.Read && now < was.First.AddDays(was.Likely ? LikelyDays : PossibleDays);

    /// <summary>Notes a result as shown on Home from <paramref name="now"/>; one already noted keeps its first day.</summary>
    public static void Show(TrySettings shown, ChangeResult r, DateTime now)
    {
        if (shown.Results?.GetValueOrDefault(KeyOf(r.Day)) is { } was && !SaysMore(was, r)) return;
        Note(shown, r, new ShownResult(now, r.Tone == EffectTone.Worse, r.Sure == Confidence.Likely), now);
    }

    /// <summary>Notes a result's before and after as opened.</summary>
    public static void Open(TrySettings shown, ChangeResult r, DateTime now)
    {
        var was = shown.Results?.GetValueOrDefault(KeyOf(r.Day));
        if (was is { Read: true } && !SaysMore(was, r)) return;
        Note(shown, r, new ShownResult(was?.First ?? now, r.Tone == EffectTone.Worse, was?.Likely == true || r.Sure == Confidence.Likely, Read: true), now);
    }

    private static bool SaysMore(ShownResult was, ChangeResult r) => r.Sure == Confidence.Likely && !was.Likely || (r.Tone == EffectTone.Worse) != was.Worse;

    private static void Note(TrySettings shown, ChangeResult r, ShownResult entry, DateTime now)
    {
        var kept = shown.Results ??= [];
        string oldest = KeyOf(now.AddDays(-KeepDays));
        foreach (var key in kept.Keys.Where(k => string.CompareOrdinal(k, oldest) < 0).ToList()) kept.Remove(key);
        kept[KeyOf(r.Day)] = entry;
    }
}
