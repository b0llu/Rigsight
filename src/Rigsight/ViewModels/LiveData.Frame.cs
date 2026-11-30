using Rigsight.Core.Protocol;

namespace Rigsight.ViewModels;

public sealed partial class LiveData
{
    /// <summary>The frames of the game in front, as the agent last said (1.24); null with no game in front, or none measured.</summary>
    public FrameLive? Frame { get; private set; }

    /// <summary>The app in front is a game (for the Overlay page's picture).</summary>
    public bool GameInFront => Activity is { Category: Core.Settings.AppCategory.Game, Paused: false, Exe: not null };

    /// <summary>A readings tick's frames, and the taskbar's FPS reading with them (its preview said "–" in a game before).</summary>
    private void ApplyFrame(AgentMessage tick)
    {
        if (tick.Values is null) return;
        Frame = tick.Frame;
        FpsSensors[0].Push(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), tick.Frame is { } f ? (float)f.Fps : null);
    }
}
