using Rigsight.Agent.Sensors;
using Rigsight.Core;
using Rigsight.Core.Settings;

namespace Rigsight.Agent;

/// <summary>Raises an alert when a temperature stays above its limit for a while (brief spikes are ignored).</summary>
internal sealed class AlertMonitor
{
    private readonly Dictionary<string, long> _overSince = [];
    private long _lastAlertMs = long.MinValue / 2;

    /// <summary>The readings the last alert was about ("CPU", "GPU", the hot spot), for its "usually sits at" sentence.</summary>
    public IReadOnlyList<string> LastParts { get; private set; } = [];

    /// <summary>The reading the last alert said, when it was about one (°C), for the card's figure against the game's usual.</summary>
    public double? LastValue { get; private set; }

    /// <summary>The readings over their limit for long enough, now (1.24: whether each alert is a card is <see cref="HeatRule"/>'s).</summary>
    public IReadOnlyList<NoticeWords.Hot> Over { get; private set; } = [];

    /// <summary>Anything over its limit right now, for however short a time.</summary>
    public bool AnyOver => _overSince.Count > 0;

    /// <summary>Returns the alert's title and words when one should be shown now, else null.</summary>
    /// <param name="urgent">Asked about the readings over their limit: true shows the alert at once, without waiting for the spacing.</param>
    public (string Title, string Body)? Check(KeyValues k, string? app, AlertSettings s, long nowMs, Func<IReadOnlyList<NoticeWords.Hot>, bool>? urgent = null)
    {
        Over = [];
        if (!s.Enabled)
        {
            // Nothing is watched while off: turned back on, a limit has to be passed for the whole time again.
            _overSince.Clear();
            return null;
        }

        var over = new List<NoticeWords.Hot>();
        Track("CPU", k.CpuTemp, s.CpuLimit);
        Track("GPU", k.GpuTemp, s.GpuLimit);
        Track(Lang.Key("GPU hot spot"), k.GpuHotSpot, s.GpuHotSpotLimit);

        Over = over;
        if (over.Count == 0) return null;
        // Asked each time, so a reading above its usual is timed from when it got there, not from the next alert's turn.
        bool now = urgent?.Invoke(over) == true;
        if (!now && nowMs - _lastAlertMs < s.CooldownMinutes * 60_000L) return null;
        _lastAlertMs = nowMs;
        LastParts = [.. over.Select(h => h.Part).Distinct()];
        LastValue = over.Count == 1 ? over[0].Value : null;
        return NoticeWords.Running(over, s.SustainSeconds, app);

        void Track(string name, double? value, double limit)
        {
            if (value is double v && v > limit)
            {
                if (!_overSince.TryGetValue(name, out var since))
                    _overSince[name] = since = nowMs;
                if (nowMs - since >= s.SustainSeconds * 1000L)
                    over.Add(new NoticeWords.Hot(name, v, limit));
            }
            else
            {
                _overSince.Remove(name);
            }
        }
    }

}
