using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>
/// The "What's new" card after an update, as Settings › Updates says (<see cref="Core.Settings.WhatsNewAfter"/>): a button in
/// the title bar until it's read (<see cref="IsWaiting"/>), the card opened the first time the app opens, or nothing; never on
/// a new install, never on its own over a game. Any time from the ⋯ menu and Settings → About. Shows what came since the version last seen, or every version.
/// </summary>
/// <param name="go">Opens a page (a new feature's "Open" button).</param>
/// <param name="factFor">Something true about this PC for a new feature's page ("31 changes already found…"), if there is.</param>
public sealed partial class WhatsNewViewModel(SettingsModel settings, Version current, Action<string>? go = null,
    Func<string, Task<string?>>? factFor = null) : ObservableObject
{
    [ObservableProperty] private bool _isOpen;

    /// <summary>An update's notes not read yet, shown as the title bar's What's new button (until the card is closed).</summary>
    [ObservableProperty] private bool _isWaiting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Heading))]
    private bool _showingAll;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Heading), nameof(Newest), nameof(Blocks))]
    private IReadOnlyList<ReleaseNotes> _shown = [];

    partial void OnShownChanged(IReadOnlyList<ReleaseNotes> value)
    {
        _lead = Lead(value);
        // The feature on top, then every update shown, each open (the timeline mock-up, 2026-12-11): one flat list, so
        // only what's on screen is built, even for every update at once.
        var blocks = new List<object>();
        if (_lead?.Feature is { } top) blocks.Add(top);
        blocks.AddRange(value.Select((r, i) => new ReleaseBlock(r, r == _lead && r.Feature is not null, IsFirst: i == 0)));
        _blocks = blocks;
        _ = LoadFactsAsync([.. value.Where(r => r.Feature is not null).Select(r => r.Feature!)]);
    }

    /// <summary>The update whose feature is the card on top (approved mock-up, 2026-10-24; kept in the timeline, 2026-12-11).</summary>
    /// <remarks>After an update that skipped some, the newest of them with a feature: going from 0.36.0 to 1.0.1 put
    /// 1.0.0's AI launch on top, not the small 1.0.1 (2026-10-29). All updates at once: the newest.</remarks>
    public ReleaseNotes? Newest => _lead;
    private ReleaseNotes? _lead;

    private ReleaseNotes? Lead(IReadOnlyList<ReleaseNotes> shown) => shown.Count == 0 ? null
        : ShowingAll ? shown[0] : shown.FirstOrDefault(r => r.Feature is { IsRemoval: false }) ?? shown[0];

    /// <summary>What the card lists: the feature on top (a <see cref="ReleaseFeature"/>) when there is one, then a
    /// <see cref="ReleaseBlock"/> per update, newest first, each with its heading, date and lines.</summary>
    public IReadOnlyList<object> Blocks => _blocks;
    private IReadOnlyList<object> _blocks = [];

    /// <summary>
    /// "Don't open this after updates", at the card's foot: ticked whenever What's new doesn't open by itself, as
    /// Settings › What's new after an update says (the title bar's button, or nothing; a choice made there before this
    /// box was here shows ticked). Ticking it leaves the button; unticking opens the card again after the next update.
    /// </summary>
    public bool DontOpenAfterUpdates
    {
        get => settings.Current.WhatsNewAfter != Core.Settings.WhatsNewAfter.Open;
        set
        {
            if (value == DontOpenAfterUpdates) return;
            var after = value ? Core.Settings.WhatsNewAfter.Button : Core.Settings.WhatsNewAfter.Open;
            settings.Update(s => s.WhatsNewAfter = after);
            Core.Log.Write("whatsnew", $"What's new after an update set to {after} from the card");
            OnPropertyChanged();
        }
    }

    /// <summary>Opens a page in the browser (a test sees the address instead).</summary>
    internal Action<string> OpenInBrowser { get; set; } = url => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();

    /// <summary>"Report a problem or suggest something" under the heading: the feedback form, with the version filled in.</summary>
    [RelayCommand]
    private void Report()
    {
        try
        {
            OpenInBrowser(ProblemReport.FeedbackFormUrl($"{current.Major}.{current.Minor}.{Math.Max(current.Build, 0)}"));
            Core.Log.Write("whatsnew", "Opened the feedback form from What's new");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Core.Log.Error("whatsnew", ex); }
    }

    /// <summary>A line naming a page: the card closes and that page opens.</summary>
    [RelayCommand]
    private void OpenLine(ReleaseLine line)
    {
        if (line.Page is null) return;
        Close();
        go?.Invoke(line.Page);
    }

    /// <summary>Asks each shown feature's page what it already has for this PC (most have nothing to add).</summary>
    private async Task LoadFactsAsync(List<ReleaseFeature> features)
    {
        foreach (var feature in features)
        {
            feature.Fact = null;
            // Only on a page's own arrival, and only while that's the news (the newest card shown): on an older card,
            // or one about something else that merely opens the page, the line had nothing to do with what the card says.
            // Ask RigSight (1.0.0) isn't a page, but has its own: the crashes it can explain.
            if (factFor is null || feature != features[0] || !(feature.IsPage || feature.Page == "ask")) continue;
            try { feature.Fact = await factFor(feature.Page); }
            catch (Exception ex) { Core.Log.Error("whatsnew", ex); }
        }
    }

    /// <summary>A feature's "Open" button: the card closes and its page opens.</summary>
    [RelayCommand]
    private void OpenFeature(ReleaseFeature feature)
    {
        Close();
        go?.Invoke(feature.Page);
    }

    public string Heading => ShowingAll ? Core.Lang.T("Every update") : Core.Lang.T("What's new");

    /// <summary>"Every update" at the card's foot, for what came before (not while every update is already shown).</summary>
    public bool CanSeeAll => !ShowingAll;
    partial void OnShowingAllChanged(bool value) => OnPropertyChanged(nameof(CanSeeAll));

    private bool _fromUpdate;

    /// <summary>The app window opened: show what's new once, if an update brought anything.</summary>
    public void CheckOnStart()
    {
        var seenText = settings.Current.WhatsNewSeen;
        if (seenText is null || !Version.TryParse(seenText, out var seen))
        {
            // A new install (or something unreadable): nothing to tell, just remember where we are.
            MarkSeen();
            return;
        }
        var since = Changelog.Since(seen, current);
        var after = settings.Current.WhatsNewAfter;
        if (since.Count == 0 || after == Core.Settings.WhatsNewAfter.Off)
        {
            // An update with nothing a person would notice, or nothing wanted after one: only remember where we are.
            if (seen < current) MarkSeen();
            return;
        }
        _since = since;
        // The button: waits in the title bar, across restarts, until the card is opened and closed.
        if (after == Core.Settings.WhatsNewAfter.Button) { IsWaiting = true; Core.Log.Write("whatsnew", $"Updated from {seen.ToString(3)}: the What's new button waits in the title bar"); return; }
        ShowSince();
    }

    private IReadOnlyList<ReleaseNotes> _since = [];

    private void ShowSince()
    {
        ShowingAll = false;
        Shown = _since;
        _fromUpdate = true;
        OnPropertyChanged(nameof(DontOpenAfterUpdates));
        IsOpen = true;
    }

    /// <summary>The title bar's What's new button: the card for this update, as it would have opened by itself.</summary>
    [RelayCommand]
    private void OpenWaiting()
    {
        Core.Log.Write("whatsnew", "What's new opened from the title bar");
        ShowSince();
    }

    /// <summary>Settings → About: "See all updates".</summary>
    [RelayCommand]
    private void SeeAll()
    {
        ShowingAll = true;
        Shown = Changelog.Releases;
        _fromUpdate = false;
        OnPropertyChanged(nameof(DontOpenAfterUpdates));
        IsOpen = true;
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        IsWaiting = false;
        MarkSeen();
        // After an update's own card: its feature's page keeps a dot in the sidebar until it's opened (a feature with a
        // page of the sidebar's, not one taken away). Someone who switched What's new off never sees the card, so never the dot.
        if (_fromUpdate && Newest?.Feature is { IsRemoval: false, ShowsButton: true } feature && ViewModels.SidebarViewModel.IconOf(feature.Page) is not null)
        {
            string version = $"{Newest.Version.Major}.{Newest.Version.Minor}.{Math.Max(Newest.Version.Build, 0)}", name = feature.Name;
            string text = Core.Lang.T($"{name} is new in {version}");
            settings.Update(s => { s.NewFeaturePage = feature.Page; s.NewFeatureText = text; });
        }
        _fromUpdate = false;
    }

    private void MarkSeen()
    {
        string now = $"{current.Major}.{current.Minor}.{Math.Max(current.Build, 0)}";
        if (settings.Current.WhatsNewSeen != now) settings.Update(s => s.WhatsNewSeen = now);
    }
}

/// <summary>
/// One update in the card: "Version 1.29.1" and its date, then its lines in groups (new, better, fixed), each group under
/// one pill with a dot per line on a thread (the timeline mock-up, 2026-12-11).
/// </summary>
/// <param name="featureOnTop">Its feature is the card above the list, so it isn't said again as a line here.</param>
/// <param name="IsFirst">The newest shown: no line above it.</param>
public sealed class ReleaseBlock(ReleaseNotes notes, bool featureOnTop, bool IsFirst = false)
{
    public bool IsFirst { get; } = IsFirst;
    public ReleaseNotes Notes { get; } = notes;
    public string Title
    {
        get
        {
            string version = $"{Notes.Version.Major}.{Notes.Version.Minor}.{Math.Max(Notes.Version.Build, 0)}";
            return Core.Lang.T($"Version {version}");
        }
    }
    public string DateText => Notes.DateText;

    /// <summary>Its groups, in order, none empty. A feature not shown on top is its first new line: its name and what it's for.</summary>
    /// <remarks>Worked out the first time the update is drawn, not when the card opens: finding the page each line names
    /// is a search per page name, and every update at once is over a thousand lines, most of them never scrolled to.</remarks>
    public IReadOnlyList<ReleaseGroup> Groups => _groups ??= Build(notes, featureOnTop);
    private IReadOnlyList<ReleaseGroup>? _groups;

    private static List<ReleaseGroup> Build(ReleaseNotes notes, bool featureOnTop)
    {
        var lines = notes.Lines.ToList();
        if (!featureOnTop && notes.Feature is { } f)
            lines.Insert(0, new ReleaseLine($"{f.Name} · {f.Pitch}", f.IsRemoval ? "fixed" : "new", f.Icon, f.ShowsButton ? f.Page : null,
                f.ShowsButton ? SidebarViewModel.BuiltInNames().FirstOrDefault(n => n.Key == f.Page).Name ?? f.Name : null));
        return [.. lines.GroupBy(l => l.Kind).OrderBy(g => g.Key switch { "new" => 0, "better" => 1, _ => 2 })
            .Select(g => new ReleaseGroup(g.Key, [.. g.Select((l, i) => new TimelineLine(l, i < g.Count() - 1))]))];
    }
}

/// <summary>One kind's lines in an update: the pill's word once, then the lines.</summary>
public sealed record ReleaseGroup(string Kind, IReadOnlyList<TimelineLine> Lines)
{
    public string Title => Kind switch { "new" => Core.Lang.T("New"), "better" => Core.Lang.T("Better"), _ => Core.Lang.T("Fixed") };
}

/// <summary>A line on the thread; <see cref="HasNext"/> draws the thread on to the next dot of its group.</summary>
public sealed record TimelineLine(ReleaseLine Line, bool HasNext);
