using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;
using Rigsight.Core.Settings;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>
/// The welcome a new install gets, once (approved mock-ups 2026-10-30 and 2026-12-01): what RigSight is, and Ask RigSight with
/// its trial. It asks nothing about pages any more: every one is shown, each behind its area. Open until it's answered
/// (<see cref="SidebarViewModel.AskPages"/>); never after an update.
/// </summary>
public sealed partial class WelcomeViewModel : ObservableObject
{
    private readonly SidebarViewModel _sidebar;
    private readonly SettingsModel _settings;
    private readonly Action<string?> _askFirst;
    private readonly Action<bool, bool>? _ending;

    /// <param name="askFirst">"Ask your first question", the box or an example: the top bar's Ask box opens, the example typed in it.</param>
    /// <param name="ending">It's ending: with a question or not, and whether there's Ask at all.</param>
    public WelcomeViewModel(SidebarViewModel sidebar, SettingsModel settings, Action<string?> askFirst, Action<bool, bool>? ending = null)
    {
        (_sidebar, _settings, _askFirst, _ending) = (sidebar, settings, askFirst, ending);
        sidebar.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SidebarViewModel.AskPages)) OnPropertyChanged(nameof(IsOpen)); };
    }

    public bool IsOpen => _sidebar.AskPages;

    /// <summary>1 what RigSight is, 2 Ask RigSight (left out when the AI is off).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAbout), nameof(IsAsk), nameof(CanSkip))]
    private int _step = 1;

    public bool IsAbout => Step == 1;
    public bool IsAsk => Step == 2;
    public bool HasAsk => _settings.Current.Ai.Mode != AiMode.Off;
    public bool CanSkip => IsAbout && HasAsk;

    /// <summary>The first step's button: it's the only step when the AI is off.</summary>
    public string NextText => HasAsk ? Lang.T("Next") : Lang.T("Continue");

    /// <summary>The trial, in the words the What's new card uses (2026-10-30, wording A).</summary>
    public string TrialTitle => Lang.T("7 days of Complete, free");
    public string TrialText => Lang.T("Ask about every page, with web search, up to 300 questions a day. Your 7 days start with your first question and end on their own. No card needed.");

    [RelayCommand]
    private void Next()
    {
        if (Step == 1 && HasAsk) Step = 2;
        else Finish(ask: false);
    }

    /// <summary>Skip on the first step, and Later on the second: the welcome is over.</summary>
    [RelayCommand] private void Later() => Finish(ask: false);

    /// <summary>The first question: the ask box, with an example typed in it (not sent) when one was pressed.</summary>
    [RelayCommand] private void AskFirst(string? example) => Finish(ask: true, example);

    private void Finish(bool ask, string? example = null)
    {
        Log.Write("welcome", $"Done: {(ask ? "asking a first question" : "asking later")}");
        _ending?.Invoke(ask, HasAsk);
        _sidebar.PickPagesCommand.Execute("full");
        if (ask) _askFirst(example);
    }
}
