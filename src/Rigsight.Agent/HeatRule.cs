using Rigsight.Core;
using Rigsight.Core.Notices;

namespace Rigsight.Agent;

/// <summary>What becomes of a temperature alert: a card, or only a row in the bell's list, and why (see <see cref="NoticeFacts"/>).</summary>
internal readonly record struct HeatSay(bool Card, string Why, NoticeWords.Hot? Above = null);

/// <summary>
/// How a hot PC is said without saying it every 10 minutes (1.24, mock-up "Heat alerts in a long game"): a gaming laptop
/// that always runs its CPU at 88 to 93° in a game got the same card for as long as it was played.
/// <list type="bullet">
/// <item>In a game, the first alert of a play (the game opening to closing) is a card. After it, a card only when the
/// reading goes above this PC's usual in that game, at once and then spaced like any alert; inside its usual the alert is
/// kept in the bell's list.</item>
/// <item>With no usual for the game yet (or for that reading), a card only when it gets <see cref="Hotter"/> past the last card.</item>
/// <item>Outside a game there's no usual: the first alert of a hot stretch is a card, then the list, until everything has
/// been back under its limit for <see cref="StretchOverMs"/>.</item>
/// </list>
/// Sampler thread only; the limits and how long over them counts are <see cref="AlertMonitor"/>'s, as before.
/// </summary>
internal sealed class HeatRule
{
    /// <summary>How much hotter than the last card a reading with no usual must be for another, in °C.</summary>
    public const double Hotter = 3;

    /// <summary>How long everything must be under its limit for a hot stretch outside a game to be over.</summary>
    public const long StretchOverMs = 10 * 60_000;

    private string? _play;
    private bool _carded;
    // Each reading's value on its last card, and since when it has been above its usual.
    private readonly Dictionary<string, double> _cardAt = [];
    private readonly Dictionary<string, long> _aboveSince = [];
    private long _lastCard = long.MinValue / 2, _lastOver = long.MinValue / 2;

    /// <summary>The game being played ("" none), as the rule sees it.</summary>
    public string Play => _play ?? "";

    /// <summary>
    /// Every tick: which game is open (null: none), and whether anything is over its limit. A game that opens or closes
    /// starts again; a stretch that was already said goes on past a game that closes.
    /// </summary>
    public void Tick(string? play, bool over, long nowMs)
    {
        if (!string.Equals(play, _play, StringComparison.OrdinalIgnoreCase))
        {
            bool goesOn = play is null && _carded && nowMs - _lastOver < StretchOverMs;
            _play = play;
            _cardAt.Clear();
            _aboveSince.Clear();
            _lastCard = long.MinValue / 2;
            _carded = goesOn;
        }
        if (over) _lastOver = nowMs;
        else if (_play is null && _carded && nowMs - _lastOver >= StretchOverMs) _carded = false;
    }

    /// <summary>
    /// A reading over its limit that has been above this PC's usual for <paramref name="sustainMs"/>, with no card within
    /// <paramref name="spacingMs"/>: said at once, without waiting for the alerts' own spacing.
    /// </summary>
    public bool Urgent(IReadOnlyList<NoticeWords.Hot> over, Func<string, (double Low, double High)?> usual, long nowMs, long sustainMs, long spacingMs) =>
        _play is not null && _carded && AboveNow(over, usual, nowMs, sustainMs) is not null && nowMs - _lastCard >= spacingMs;

    private NoticeWords.Hot? AboveNow(IReadOnlyList<NoticeWords.Hot> over, Func<string, (double Low, double High)?> usual, long nowMs, long sustainMs)
    {
        NoticeWords.Hot? found = null;
        foreach (var h in over)
        {
            // As shown: 93.4° isn't above a usual of up to 93°.
            if (usual(h.Part) is { } u && NoticeFigure.Above(h.Value, u.Low, u.High) is not null)
            {
                if (!_aboveSince.TryGetValue(h.Part, out var since)) _aboveSince[h.Part] = since = nowMs;
                if (nowMs - since >= sustainMs) found ??= h;
            }
            else _aboveSince.Remove(h.Part);
        }
        foreach (var part in _aboveSince.Keys.Where(k => over.All(h => h.Part != k)).ToList()) _aboveSince.Remove(part);
        return found;
    }

    /// <summary>An alert is due for <paramref name="over"/>: a card, or the list only.</summary>
    public HeatSay Decide(IReadOnlyList<NoticeWords.Hot> over, Func<string, (double Low, double High)?> usual, long nowMs, long sustainMs, long spacingMs)
    {
        var above = AboveNow(over, usual, nowMs, sustainMs);
        if (_play is null)
        {
            bool first = !_carded;
            return Said(new(first, first ? NoticeFacts.Stretch : NoticeFacts.Again), over, nowMs);
        }
        if (!_carded)
        {
            return Said(new(true, NoticeFacts.First), over, nowMs);
        }
        if (above is not null && nowMs - _lastCard >= spacingMs)
        {
            return Said(new(true, NoticeFacts.Above, above), over, nowMs);
        }
        // A reading with a usual is judged by it alone; one without by how much hotter it is than the last card said.
        var without = over.Where(h => usual(h.Part) is null).ToList();
        if (without.Any(h => !_cardAt.TryGetValue(h.Part, out double at) || h.Value >= at + Hotter))
            return Said(new(true, NoticeFacts.Hotter), over, nowMs);
        return new(false, without.Count == 0 ? NoticeFacts.Inside : NoticeFacts.Again);
    }

    private HeatSay Said(HeatSay say, IReadOnlyList<NoticeWords.Hot> over, long nowMs)
    {
        if (!say.Card) return say;
        _carded = true;
        _lastCard = nowMs;
        foreach (var h in over) _cardAt[h.Part] = h.Value;
        return say;
    }
}
