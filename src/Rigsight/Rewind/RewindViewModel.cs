using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;
using Rigsight.Core.Rewind;
using Rigsight.Services;

namespace Rigsight.Rewind;

/// <summary>A rewind in Settings → Rewind's list.</summary>
public sealed partial class RewindEntry(RewindFacts facts, RewindViewModel owner) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Line), nameof(IsNew))]
    private RewindFacts _facts = facts;

    public string Title => Facts.Sample is { } sample ? $"{RewindCards.TitleWithYear(Facts)} · {sample}" : RewindCards.TitleWithYear(Facts); // a test copy's sample says so
    public RewindKind Kind => Facts.Kind;
    public string Hue => RewindCards.KindHue(Facts.Kind);
    public bool IsNew => !Facts.Seen;

    public string Line
    {
        get
        {
            string made = Lang.T($"made {Facts.Made.ToString("d MMMM", System.Globalization.CultureInfo.CurrentCulture)}");
            return $"{RewindCards.KindName(Facts.Kind)} · {made}";
        }
    }

    // Watching and sharing are all a rewind does (the user, 2026-11-13: Recreate, Remove and every setting removed).
    [RelayCommand] private void Watch() => owner.Watch(Facts);
    [RelayCommand] private void Share() => owner.Watch(Facts, toShare: true);
}

/// <summary>A picture in Share's list: the one the rewind ends on (no card), or a card. Ticked to go in the pictures, and the one previewed.</summary>
public sealed partial class SharePick(RewindCard? card, int index) : ObservableObject
{
    public RewindCard? Card { get; } = card;
    /// <summary>The card's number among the cards; -1 for the ending's picture.</summary>
    public int Index { get; } = index;
    public string Name => Card?.Name ?? Lang.T("The whole rewind");
    // The ending's picture is what people share; the cards are there to add.
    [ObservableProperty] private bool _included = card is null;
    [ObservableProperty] private bool _isPreviewed;
}

/// <summary>
/// Rewind in the app: full screen when one is ready, watched scene by scene, its cards as the full figures, Share, and
/// the list in Settings → Rewind. RigSight decides how a rewind looks while watched; the shape is Share's.
/// </summary>
public sealed partial class RewindViewModel : ObservableObject
{
    private readonly ReportService _reports;
    private readonly SettingsModel _settings;

    public RewindViewModel(ReportService reports, SettingsModel settings)
    {
        _reports = reports;
        _settings = settings;
        Reload();
    }

    private DateTime _checked = DateTime.Now;

    /// <summary>
    /// The shell's minute tick, read every half hour: one finished while RigSight stays open (the agent makes it at the
    /// month's turn) shows as the sidebar's line, never full screen over what is being done.
    /// </summary>
    public void CheckWhileOpen()
    {
        if (IsOpen || DateTime.Now - _checked < TimeSpan.FromMinutes(30)) return;
        _checked = DateTime.Now;
        Reload();
        // A rewind waiting its turn from this start keeps its full screen for the next start.
        foreach (var e in Entries.Where(e => !e.Facts.Announced && !_waitingTurn.Contains(e.Facts.Id))) { e.Facts.Announced = true; RewindStore.Save(e.Facts); }
        RaiseWaiting();
    }

    /// <summary>New rewinds that waited because another card showed this start: the sidebar's line now, full screen next start.</summary>
    private readonly HashSet<string> _waitingTurn = [];

    private Core.Settings.RewindSettings S => _settings.Current.Rewind;

    private void OnPropertyChanged(params string[] names)
    {
        foreach (var name in names) base.OnPropertyChanged(name);
    }

    // ── The list ─────────────────────────────────────────────────────────
    public ObservableCollection<RewindEntry> Entries { get; } = [];
    public bool HasEntries => Entries.Count > 0;

    /// <summary>
    /// The one the sidebar suggests while it waits: only the biggest of the last day any ended (the list's first). Once
    /// it's watched none follows it: the half year, the 3 months and the month are in Settings (2027-01-02).
    /// </summary>
    public RewindEntry? Waiting => !IsOpen && Entries.FirstOrDefault() is { IsNew: true } first && (first.Facts.Announced || _waitingTurn.Contains(first.Facts.Id)) ? first : null;
    public bool HasWaiting => Waiting is not null;
    public string WaitingTitle => Waiting is { } w ? Lang.T($"{RewindCards.Title(w.Facts)} rewind is ready") : "";
    public string WaitingLine => Waiting is { } w ? Lang.T($"{Math.Round(w.Facts.ActiveSec / 3600):N0} hours in use") : "";

    public void Reload()
    {
        Entries.Clear();
        foreach (var f in RewindStore.All()) Entries.Add(new RewindEntry(f, this));
        OnPropertyChanged(nameof(HasEntries));
        RaiseWaiting();
    }

    private void RaiseWaiting() => OnPropertyChanged(nameof(Waiting), nameof(HasWaiting), nameof(WaitingTitle), nameof(WaitingLine));

    /// <summary>
    /// At start: makes what has finished since, then shows the biggest new one full screen. A test copy can be asked to
    /// make the month so far (RIGSIGHT_REWIND_THIS_MONTH), to try it before a month ends, or to make and show none
    /// (<see cref="RewindStore.Quiet"/>).
    /// </summary>
    /// <param name="waitTurn">Another big card showed this start (the welcome, What's new): new ones wait as the sidebar's
    /// line and open full screen next start, once (2026-10-30: from 1 Nov, What's new and the first rewind stacked).</param>
    /// <param name="shown">Told when one opens full screen: this start's big card.</param>
    public async Task StartAsync(bool waitTurn = false, Action? shown = null)
    {
        var now = DateTime.Now;
        if (RewindStore.Quiet) return;
        await EnsureGamesAsync();
        bool thisMonth = RigsightPaths.IsTestInstance && Environment.GetEnvironmentVariable("RIGSIGHT_REWIND_THIS_MONTH") == "1";
        await _reports.QueryAsync((db, s) =>
        {
            RewindStore.MakeDue(db, s, now);
            RewindStore.FillStories(db, s);
            if (thisMonth)
            {
                var from = new DateTime(now.Year, now.Month, 1);
                if (!RewindStore.Exists(RewindBuilder.IdOf(RewindKind.Month, from)))
                {
                    var real = RewindBuilder.Build(db, RewindKind.Month, from, now.Date.AddDays(1), s, now);
                    real.Story = RewindStory.Read(db, real, s);
                    RewindStore.Save(real);
                    // Samples from the same history, to see the cases a gaming PC with problems doesn't show.
                    foreach (var sample in RewindSamples.Of(real)) RewindStore.Save(sample);
                    // And the longer layouts, from the same history (mostly empty months, but every card is there).
                    foreach (var (kind, start, name) in new[] { (RewindKind.Quarter, from.AddMonths(-1), "3 months"), (RewindKind.Year, new DateTime(now.Year, 1, 1), "Year") })
                    {
                        var longer = RewindBuilder.Build(db, kind, start, start.AddMonths(RewindStore.Months(kind)), s, now);
                        longer.Story = RewindStory.Read(db, longer, s);
                        (longer.Id, longer.Sample) = ($"{longer.Id}~sample", name);
                        RewindStore.Save(longer);
                    }
                }
            }
            return true;
        });
        Reload();
        var fresh = Entries.Where(e => !e.Facts.Announced && !e.Facts.Seen).ToList();
        if (fresh.Count == 0) return;
        if (waitTurn)
        {
            foreach (var e in fresh) _waitingTurn.Add(e.Facts.Id);
            Log.Write("rewind", $"{fresh.Count} new, waiting their turn: another card showed this start");
            RaiseWaiting();
            return;
        }
        // Everything new is announced now: the biggest full screen, the rest in the list.
        foreach (var e in fresh) { e.Facts.Announced = true; RewindStore.Save(e.Facts); }
        var biggest = fresh.OrderByDescending(e => e.Facts.To).ThenByDescending(e => e.Facts.Kind).First();
        Reveal(biggest.Facts);
        shown?.Invoke();
        RaiseWaiting();
    }

    /// <summary>
    /// The launchers' games, for the cards' covers and art: read here when the Games page hasn't been opened yet (it
    /// keeps them in the same place once it has).
    /// </summary>
    private static async Task EnsureGamesAsync()
    {
        await Task.Run(Core.Games.SteamPastGames.Load);
        if (Core.Apps.AppCatalog.InstalledGames.Count > 0) return;
        try { Core.Apps.AppCatalog.InstalledGames = await Task.Run(() => Core.Games.GameLibrary.Scan(Core.Games.GameSources.ThisPc(withArt: true))); }
        catch (Exception ex) { Log.Error("rewind", ex); }
    }

    // ── Watched scene by scene ───────────────────────────────────────────
    /// <summary>The rewind on the screen, scene by scene; null while none is.</summary>
    [ObservableProperty] private RewindShow? _show;
    /// <summary>The scene: 0 is the opening with Watch and Later, the last the ending with Share.</summary>
    [ObservableProperty] private int _scene;
    public int SceneCount => Show?.Scenes.Count ?? 0;
    public bool IsPlaying => Show is not null && !IsWatching;
    /// <summary>The opening: a rewind that is ready, waiting for Watch or Later.</summary>
    public bool IsRevealing => IsPlaying && Scene == 0;
    public bool AtEnding => IsPlaying && Scene == SceneCount - 1;
    public bool IsBetween => IsPlaying && !IsRevealing;
    public bool CanSceneNext => IsBetween && !AtEnding;
    /// <summary>The layer is over the window: a rewind's scenes, or its full figures.</summary>
    public bool IsOpen => Show is not null;

    partial void OnSceneChanged(int value) => RaisePlaying();
    partial void OnShowChanged(RewindShow? value) { RaisePlaying(); OnPropertyChanged(nameof(IsOpen), nameof(SceneCount)); RaiseWaiting(); }
    private void RaisePlaying() => OnPropertyChanged(nameof(IsPlaying), nameof(IsRevealing), nameof(AtEnding), nameof(IsBetween), nameof(CanSceneNext));

    private void Play(RewindFacts f, int scene)
    {
        IsSharing = IsWatching = false;
        Watched = f;
        Cards = RewindCards.Of(f);
        Index = 0;
        OnPropertyChanged(nameof(WatchedTitle), nameof(WatchedKind), nameof(EndTitle), nameof(EndSub));
        Show = null;
        Scene = 0;
        Show = RewindShow.Of(f);
        if (scene > 0) GoTo(scene);
    }

    public void Reveal(RewindFacts f) => Play(f, 0);

    public void Watch(RewindFacts f, bool toShare = false)
    {
        Play(f, toShare ? int.MaxValue : 1);
        if (toShare) OpenShare();
    }

    /// <summary>The notification's click: that rewind (by its id).</summary>
    public void Watch(string? id)
    {
        if (id is not null && RewindStore.Get(id) is { } f) Watch(f);
    }

    private void GoTo(int scene)
    {
        if (Show is null) return;
        Scene = Math.Clamp(scene, 0, SceneCount - 1);
        // Past the opening it has been watched.
        if (Scene == 0 || Watched is not { } f) return;
        if (!f.Seen) { f.Seen = true; RewindStore.Save(f); }
        foreach (var e in Entries.Where(e => e.Facts.Id == f.Id)) e.Facts = f;
        RaiseWaiting();
    }

    [RelayCommand] private void WatchRevealed() => GoTo(1);
    [RelayCommand] private void Later() => Close();
    [RelayCommand] private void NextScene() { if (!AtEnding) GoTo(Scene + 1); }
    [RelayCommand] private void PreviousScene() { if (Scene > 0) GoTo(Scene - 1); }
    [RelayCommand] private void WatchAgain() { IsWatching = false; GoTo(1); }
    [RelayCommand] private void Close() { IsSharing = false; IsWatching = false; Show = null; }

    // ── The full figures: the same rewind as cards ───────────────────────
    [ObservableProperty] private bool _isWatching;
    [ObservableProperty] private RewindFacts? _watched;
    [ObservableProperty] private IReadOnlyList<RewindCard> _cards = [];
    [ObservableProperty] private int _index;
    public bool AtEnd => Index >= Cards.Count;
    public bool CanGoBack => Index > 0;
    public bool CanGoNext => Index < Cards.Count;
    public string WatchedTitle => Watched is { } f ? RewindCards.TitleWithYear(f) : "";
    public string WatchedKind => Watched is { } f ? (f.Sample is { } sample ? $"{RewindCards.KindName(f.Kind)} · {sample}" : RewindCards.KindName(f.Kind)) : "";
    public string EndTitle => Watched is { } f ? Lang.T($"That was your {RewindCards.Title(f)}") : "";
    public string EndSub => Cards.Count == 1 ? Lang.T("1 card") : Lang.T($"{Cards.Count} cards");
    public RewindCard? Current => Index < Cards.Count ? Cards[Index] : null;
    partial void OnIndexChanged(int value) => OnPropertyChanged(nameof(AtEnd), nameof(CanGoBack), nameof(CanGoNext), nameof(Current));
    // The cards arriving change where the end is: without this the screen kept "at the end" from before (no cards),
    // so a rewind opened straight onto its end screen with the arrow to the next card greyed out.
    partial void OnCardsChanged(IReadOnlyList<RewindCard> value) => OnPropertyChanged(nameof(AtEnd), nameof(CanGoBack), nameof(CanGoNext), nameof(Current), nameof(EndSub));
    partial void OnIsWatchingChanged(bool value) { RaiseWaiting(); RaisePlaying(); }

    [RelayCommand] private void ShowFigures() { Index = 0; IsWatching = true; }
    /// <summary>Back to the ending the full figures were opened from.</summary>
    [RelayCommand] private void CloseFigures() { IsSharing = false; IsWatching = false; }
    [RelayCommand] private void Next() { if (Index < Cards.Count) Index++; }
    [RelayCommand] private void Previous() { if (Index > 0) Index--; }
    [RelayCommand] private void Again() => Index = 0;

    // ── Share ────────────────────────────────────────────────────────────
    [ObservableProperty] private bool _isSharing;
    public ObservableCollection<SharePick> Picks { get; } = [];
    [ObservableProperty] private SharePick? _previewed;
    public string Shape { get => S.ShareShape is "story" or "post" or "wide" ? S.ShareShape : "story"; set { _settings.Update(s => s.Rewind.ShareShape = value); OnPropertyChanged(); OnPropertyChanged(nameof(ShapeSize)); LookChanged?.Invoke(); } }
    public string ShapeSize => RewindPainter.Sizes[Shape] is var (w, h) ? $"{w} × {h}" : "";
    /// <summary>RigSight's own colours for the cards, watched and shared alike (Share's colours removed 2026-11-13).</summary>
    public RewindLook Own => new(Accents.Mono);
    public RewindLook Look => Own;
    public string ShareTitle => Watched is { } f ? Lang.T($"Share your {RewindCards.Title(f)} rewind") : "";
    public int IncludedCount => Picks.Count(p => p.Included);
    public string PickCount => Lang.T($"{IncludedCount} of {Picks.Count}");
    public string CopyText => IncludedCount == 1 ? Lang.T("Copy 1 picture") : Lang.T($"Copy {IncludedCount} pictures");

    /// <summary>The view redraws the preview and the small pictures when the shape changes.</summary>
    public event Action? LookChanged;

    [RelayCommand]
    private void OpenShare()
    {
        Picks.Clear();
        for (int i = -1; i < Cards.Count; i++)
        {
            var p = new SharePick(i < 0 ? null : Cards[i], i);
            p.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SharePick.Included)) OnPropertyChanged(nameof(IncludedCount), nameof(PickCount), nameof(CopyText)); };
            Picks.Add(p);
        }
        Preview(Picks.FirstOrDefault());
        OnPropertyChanged(nameof(ShareTitle), nameof(IncludedCount), nameof(PickCount), nameof(CopyText), nameof(Shape), nameof(ShapeSize));
        IsSharing = true;
    }

    [RelayCommand] private void CloseShare() { IsSharing = false; Toast = ""; }

    [RelayCommand]
    private void Preview(SharePick? pick)
    {
        foreach (var p in Picks) p.IsPreviewed = p == pick;
        Previewed = pick;
    }

    private System.Windows.Media.Imaging.BitmapSource PictureOf(SharePick p) => p.Card is { } card
        ? RewindPainter.Picture(card, Watched!, p.Index, Cards.Count, Shape, Look)
        : RewindPosterArt.Picture(Show!, Shape);

    /// <summary>Every ticked picture, in order, onto the clipboard: pasted into a post anywhere, they go in as they are.</summary>
    [RelayCommand]
    private void Copy()
    {
        var picks = Included;
        if (Watched is null || picks.Count == 0 || !CopyPictures(picks)) return;
        Say(picks.Count == 1 ? Lang.T("1 picture copied.") : Lang.T($"{picks.Count} pictures copied."));
    }

    /// <summary>
    /// Pictures on the clipboard the way browsers take them: each as a PNG file (so a post can take several at once,
    /// in order), and the first also as PNG and bitmap data (for apps that take one picture). WPF's own SetImage gave
    /// only a bitmap with transparency, which browsers pasted as nothing.
    /// </summary>
    /// <summary>The pictures as PNG files in a folder of their own under Temp, named in order; the first picture too.</summary>
    private (List<string> Files, System.Windows.Media.Imaging.BitmapSource First) SavePictures(IReadOnlyList<SharePick> picks)
    {
        string folder = Path.Combine(Path.GetTempPath(), "RigSight Rewind");
        Directory.CreateDirectory(folder);
        foreach (var old in Directory.GetFiles(folder, "*.png")) { try { File.Delete(old); } catch (IOException) { } }
        var files = new List<string>();
        System.Windows.Media.Imaging.BitmapSource? first = null;
        foreach (var p in picks)
        {
            var picture = PictureOf(p);
            first ??= picture;
            string path = Path.Combine(folder, $"{p.Index + 2:00} {string.Concat(p.Name.Split(Path.GetInvalidFileNameChars()))}.png");
            RewindPainter.SavePng(picture, path);
            files.Add(path);
        }
        return (files, first!);
    }

    private bool CopyPictures(IReadOnlyList<SharePick> picks)
    {
        if (picks.Count == 0) return false;
        try
        {
            var (saved, first) = SavePictures(picks);
            var files = new System.Collections.Specialized.StringCollection();
            files.AddRange([.. saved]);
            var data = new DataObject();
            data.SetFileDropList(files);
            var png = new MemoryStream();
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(first!));
            encoder.Save(png);
            data.SetData("PNG", png, false);
            // Opaque for the bitmap form: the cards are opaque anyway, and a bitmap with transparency pastes black or empty.
            data.SetImage(new System.Windows.Media.Imaging.FormatConvertedBitmap(first, System.Windows.Media.PixelFormats.Bgr24, null, 0));
            Clipboard.SetDataObject(data, copy: true);
            Log.Write("rewind", $"Copied {picks.Count} picture(s) as files, the first also as PNG and bitmap");
            return true;
        }
        catch (Exception ex) { Log.Error("rewind", ex); Say(Lang.T("The pictures couldn't be copied. Try again in a moment.")); return false; }
    }

    private List<SharePick> Included => [.. Picks.Where(p => p.Included)];

    // ── A short message at the foot of the screen ────────────────────────
    [ObservableProperty] private string _toast = "";
    public bool HasToast => Toast.Length > 0;
    partial void OnToastChanged(string value) => OnPropertyChanged(nameof(HasToast));
    private int _toastAsk;

    private async void Say(string text)
    {
        int ask = ++_toastAsk;
        Toast = text;
        await Task.Delay(3500);
        if (ask == _toastAsk) Toast = "";
    }
}
