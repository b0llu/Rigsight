using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Notices;
using Rigsight.Core.Reports;
using Rigsight.Core.Settings;

namespace Rigsight.Agent;

// Heat alerts in a long game (1.24): at most one card a play while the reading stays inside this PC's usual for that game
// (see HeatRule). Sampler thread.
internal sealed partial class AgentContext
{
    private readonly HeatRule _heat = new();

    /// <summary>A temperature alert as it's sent: its words, the game it's about, and whether it's a card or only kept.</summary>
    private sealed record HeatAlert(NoticeText Text, bool Card, NoticeFacts Facts);

    // This PC's usual for each reading in the game being played, read once a play (it's the days before today).
    private string? _usualsFor;
    private readonly Dictionary<string, (double Low, double High)?> _usuals = [];

    private (double Low, double High)? UsualOfPlay(string part)
    {
        if (_heat.Play is not { Length: > 0 } exe) return null;
        if (!string.Equals(_usualsFor, exe, StringComparison.OrdinalIgnoreCase)) { _usuals.Clear(); _usualsFor = exe; }
        if (!_usuals.TryGetValue(part, out var usual))
            _usuals[part] = usual = UsualForAlert(exe, [part]) is { } u ? (u.Low, u.High) : null;
        return usual;
    }

    /// <summary>
    /// The game being played: the one in front, else the one last in front while its program still runs (Alt+Tab to a
    /// browser doesn't end a play). Null: none.
    /// </summary>
    private string? PlayNow()
    {
        var a = _tracker.Activity;
        if (a is { Category: AppCategory.Game, Exe: { Length: > 0 } exe, Paused: false }) { _playName = a.Name; return _playExe = exe; }
        if (_playExe is { } was && !_running.Values.Any(x => x.Equals(was, StringComparison.OrdinalIgnoreCase))) (_playExe, _playName) = (null, null);
        return _playExe;
    }

    private string? _playExe, _playName;

    /// <summary>Each reading of the sensors: an alert when one is due, as a card or for the list only.</summary>
    private HeatAlert? CheckHeat(Sensors.KeyValues keys, AlertSettings s, long now)
    {
        string? play = PlayNow();
        long sustain = s.SustainSeconds * 1000L, spacing = s.CooldownMinutes * 60_000L;
        string? app = _tracker.Activity.Name;
        // Before the check, with what was over at the last reading: a game that has just opened starts a play of its own.
        _heat.Tick(play, _alerts.AnyOver, now);
        var said = _alerts.Check(keys, app, s, now, over => _heat.Urgent(over, UsualOfPlay, now, sustain, spacing));
        if (said is not { } alert) return null;

        var over = _alerts.Over;
        var say = _heat.Decide(over, UsualOfPlay, now, sustain, spacing);
        var one = say.Above ?? (over.Count == 1 ? over[0] : (NoticeWords.Hot?)null);
        var usual = one is { } h0 ? UsualOfPlay(h0.Part) : null;
        var text = new NoticeText(alert.Title, alert.Body);
        if (say.Above is { } above && usual is { } u)
        {
            text = NoticeWords.AboveUsual(above, u.Low, u.High, _playName ?? app ?? "");
            Log.Write("notice", $"Running hot: {above.Part} {above.Value:0.0} above its usual {u.Low:0.0}-{u.High:0.0} in {play}: a card");
        }
        // The first card of a play, as before 1.24: a fixed limit says it's hot, not whether that's new; the game's usual says
        // that (from the research, 2026-11-07), and the card draws the reading against it (1.23.0).
        else if (say.Card && one is { } h && usual is { } v)
            text = new NoticeText(alert.Title, $"{alert.Body} {NoticeWords.UsualInGame(v.Low, v.High)}") { Figure = NoticeFigure.Above(h.Value, v.Low, v.High) };
        Log.Write("notice", $"Running hot ({string.Join(", ", over.Select(o => $"{o.Part} {o.Value:0.0} over {o.Limit:0}"))}) {(play is null ? "outside a game" : $"in {play}")}: {say.Why}, {(say.Card ? "a card" : "kept in the list")}"
            + $"{(usual is { } w ? $", usual {w.Low:0.0}-{w.High:0.0}" : one is null ? "" : ", usual not known")}");
        return new HeatAlert(text, say.Card, new NoticeFacts
        {
            Value = one?.Value, Limit = one?.Limit, Low = usual?.Low, High = usual?.High, App = app,
            Part = string.Join('+', (say.Above is { } a ? [a] : over).Select(o => o.Part).Distinct()), Why = say.Why,
        });
    }
}
