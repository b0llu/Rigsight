using Rigsight.Agent.CloseUps;
using Rigsight.Agent.Ui;
using Rigsight.Agent.Widgets;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.CloseUps;
using Rigsight.Core.Protocol;
using Rigsight.Core.Settings;

namespace Rigsight.Agent;

// Close-ups (issue #20): a few minutes recorded in far more detail, started and stopped from the Close-ups page or its
// shortcut, a moment marked with the other. The recorder runs on the sampler thread; the shortcuts on the UI thread.
internal sealed partial class AgentContext
{
    private CloseUpRecorder? _closeUpRecorder;
    private readonly GlobalHotkey _closeUpHotkey = new(), _closeUpMarkHotkey = new();
    private string? _closeUpRegistered, _closeUpMarkRegistered;

    /// <summary>At start: the recorder, and the shortcuts' presses (UI thread) handed to the sampler.</summary>
    private void StartCloseUps()
    {
        _closeUpRecorder = new CloseUpRecorder(
            state => _pipe.Broadcast(new AgentMessage { T = "closeup", CloseUp = state }),
            CloseUpSaved,
            SoundsBetween) { Admin = _isAdmin };
        _closeUpHotkey.Pressed += () => RunOnSampler(ToggleCloseUp);
        _closeUpMarkHotkey.Pressed += () => RunOnSampler(() => _closeUpRecorder?.Mark());
    }

    private CloseUpState? CloseUpNow() => _closeUpRecorder?.State;

    /// <summary>The page's "closeup" command: start, stop or mark.</summary>
    private void OnCloseUpCommand(string? arg) => RunOnSampler(() =>
    {
        switch (arg)
        {
            case "start" when _closeUpRecorder is { Recording: false }: StartCloseUp(); break;
            case "stop": _closeUpRecorder?.Stop(); break;
            case "mark": _closeUpRecorder?.Mark(); break;
        }
    });

    private void ToggleCloseUp()
    {
        if (_closeUpRecorder is null) return;
        if (_closeUpRecorder.Recording) _closeUpRecorder.Stop();
        else StartCloseUp();
    }

    private void StartCloseUp()
    {
        if (_closeUpRecorder is not { } r) return;
        var (pid, exe) = _tracker.FrontGame;
        var app = _tracker.FrontGameApp;
        r.Start(pid, exe, app?.Name, app?.Id ?? 0, pid != 0 && app is not null ? FpsBefore(app.Id) : 0);
        if (r.Recording)
        {
            string key = _settings.CloseUps.Shortcut is { Length: > 0 } k ? k : "";
            var (title, body) = NoticeWords.CloseUpStarted(key, CloseUpRecorder.MaxSeconds / 60);
            Notify(new Notice(NoticeKind.CloseUp, title, body, Page: "closeups", Urgent: true));
        }
    }

    /// <summary>The game's frame rate in the 5 minutes before (its frames' average), for the report's cost card.</summary>
    private double FpsBefore(long app)
    {
        try
        {
            long now = TimeUtil.NowUnix();
            var fps = _db.GetFrameMinutes(app, now - 360, now + 60).Where(m => m.Fps is > 0).Select(m => m.Fps!.Value).ToList();
            return fps.Count == 0 ? 0 : fps.Average();
        }
        catch (Exception ex) { Log.Write("closeups", $"The frame rate before couldn't be read: {ex.Message}"); return 0; }
    }

    /// <summary>A report saved: said in a notification that opens it.</summary>
    private void CloseUpSaved(CloseUpReport report)
    {
        var (title, body) = NoticeWords.CloseUpReady(report);
        Notify(new Notice(NoticeKind.CloseUp, title, body, Page: "closeups", Arg: report.StartMs.ToString(System.Globalization.CultureInfo.InvariantCulture), Urgent: true));
    }

    /// <summary>The sound dropouts heard between two times (Unix ms): written ones, the last 2 minutes', and those still settling.</summary>
    private List<(long, long?, string?)> SoundsBetween(long fromMs, long toMs)
    {
        var list = new List<(long AtMs, long? Frames, string? Device)>();
        foreach (var g in _db.GetSoundGlitches(fromMs, toMs, heardOnly: true)) list.Add((g.AtMs, g.Frames, g.Device));
        if (_soundTrace is { } t)
        {
            foreach (var g in t.Recent(fromMs)) if (g.AtMs <= toMs && list.All(x => x.AtMs != g.AtMs)) list.Add((g.AtMs, g.Frames, g.Device));
            foreach (var g in t.Waiting(fromMs)) if (g.AtMs <= toMs && list.All(x => x.AtMs != g.AtMs)) list.Add((g.AtMs, g.Frames, null));
        }
        return [.. list.Select(x => ((long)x.AtMs, x.Frames, x.Device))];
    }

    /// <summary>Sampler thread, once a second.</summary>
    private void SampleCloseUp()
    {
        _closeUpRecorder?.Tick();
        SampleGpuLimits();
    }

    // What limited an NVIDIA card's speed while a game was in front (issue #20, 9a): seconds of each, written a minute
    // at a time. Nothing on other cards.
    private long _gpuLimitMinute;
    private int _gpuPower, _gpuHeat, _gpuHardware, _gpuBrake, _gpuNone;

    private void SampleGpuLimits()
    {
        long minute = TimeUtil.NowUnix() / 60 * 60;
        if (minute != _gpuLimitMinute)
        {
            if (_gpuPower + _gpuHeat + _gpuHardware + _gpuBrake + _gpuNone > 0)
            {
                try { _db.AddGpuLimitMinute(_gpuLimitMinute, _gpuPower, _gpuHeat, _gpuHardware, _gpuBrake, _gpuNone); }
                catch (Exception ex) { _errors.Failed("gpu limits", ex); }
            }
            _gpuLimitMinute = minute;
            _gpuPower = _gpuHeat = _gpuHardware = _gpuBrake = _gpuNone = 0;
        }
        if (_tracker.FrontGame.Pid == 0 || Sensors.NvidiaReasons.Read() is not { } reasons) return;
        var limit = Core.Parts.GpuLimits.Of(reasons);
        if (limit == Core.Parts.GpuLimits.Limit.None) { _gpuNone++; return; }
        if (limit.HasFlag(Core.Parts.GpuLimits.Limit.Power)) _gpuPower++;
        if (limit.HasFlag(Core.Parts.GpuLimits.Limit.Heat)) _gpuHeat++;
        if (limit.HasFlag(Core.Parts.GpuLimits.Limit.Hardware)) _gpuHardware++;
        if (limit.HasFlag(Core.Parts.GpuLimits.Limit.Brake)) _gpuBrake++;
    }

    /// <summary>
    /// The two shortcuts, registered from Settings (UI thread). A key the overlay or Ask already uses, or the other
    /// close-up key, isn't registered, and the page says who has it; one another program has is said as taken.
    /// </summary>
    private void ApplyCloseUpShortcuts(RigsightSettings settings)
    {
        string? overlay = settings.Overlay.Enabled ? settings.Overlay.Hotkey : null;
        string? ask = settings.Ai.Mode != AiMode.Off ? settings.Ai.Shortcut : null;
        string? start = settings.CloseUps.Shortcut is { Length: > 0 } s ? s : null;
        string? mark = settings.CloseUps.MarkShortcut is { Length: > 0 } m ? m : null;
        string? startTaken = Clash(start, overlay, ask, null), markTaken = Clash(mark, overlay, ask, start);
        Register(_closeUpHotkey, startTaken is null ? start : null, ref _closeUpRegistered, ref startTaken);
        Register(_closeUpMarkHotkey, markTaken is null ? mark : null, ref _closeUpMarkRegistered, ref markTaken);
        RunOnSampler(() =>
        {
            if (_closeUpRecorder is not { } r || (r.ShortcutTaken == startTaken && r.MarkTaken == markTaken)) return;
            r.ShortcutTaken = startTaken;
            r.MarkTaken = markTaken;
            _pipe.Broadcast(new AgentMessage { T = "closeup", CloseUp = r.State });
        });

        static string? Clash(string? key, string? overlay, string? ask, string? other) =>
            key is null ? null
            : Same(key, overlay) ? "overlay"
            : Same(key, ask) ? "ask"
            : Same(key, other) ? "other"
            : null;

        static bool Same(string a, string? b) => b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    private static void Register(GlobalHotkey hotkey, string? wanted, ref string? registered, ref string? taken)
    {
        if (wanted == registered && taken is null) return;
        registered = wanted;
        if (!hotkey.Register(Hotkey.TryParse(wanted, out var key) ? key : null))
        {
            taken = "taken";
            Log.Write("closeups", $"Shortcut {wanted} is already used by another program");
        }
        else if (wanted is not null) Log.Write("closeups", $"Shortcut {wanted} is set");
    }
}
