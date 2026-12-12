namespace Rigsight.ViewModels;

public sealed partial class GamesViewModel
{
    /// <summary>Opens one play from another page (Latency's plays where a driver stood out, 1.24): its game, then that play in How it runs.</summary>
    /// <param name="start">When the play began.</param>
    public async Task OpenPlayAsync(string key, DateTime start, (string Page, string Name)? from = null)
    {
        ReadingGame(1);
        try { await OpenPlayOfAsync(key, start, from); }
        finally { ReadingGame(-1); }
    }

    private async Task OpenPlayOfAsync(string key, DateTime start, (string Page, string Name)? from)
    {
        if (!Ready) await LoadAsync();
        await OpenKeyAsync(key, from);
        // The play as Games joined it (its start to the minute): none with frames there, the game stays open.
        if (_framePlays.MinBy(p => Math.Abs((p.StartTime - start).TotalSeconds)) is not { } play || Math.Abs((play.StartTime - start).TotalMinutes) > 5)
        {
            Core.Log.Write("games", $"Opening a play of {key} from {start:yyyy-MM-dd HH:mm}: none with frame data there");
            return;
        }
        _play = play;
        OnPropertyChanged(nameof(CanSeeOnLatency));
        FramesView = true;
        await ShowRunsAsync();
    }
}
