using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>What a page is, the first time it opens: a line, and three points always in the same order.</summary>
/// <param name="Line">What the page is.</param>
/// <param name="Here">What's on it.</param>
/// <param name="Press">What to press or hover there.</param>
/// <param name="Know">Something good to know.</param>
public sealed record PageIntro(string Title, string Line, string Here, string Press, string Know);

/// <summary>
/// What points things out, once each and one at a time (approved mock-ups 2026-12-01). On a new install, after the welcome:
/// a tip at the rail, an introduction in the centre the first time each page opens, and where asking happens. After an
/// update only the sidebar's two: hovering brings an area's pages, and the button that keeps them in view. Opening another
/// page takes what's up away for good, as Got it and using it do.
/// </summary>
public sealed partial class FirstVisitTipsViewModel(SettingsModel settings, Func<bool> covered, Func<bool>? pagesOut = null) : ObservableObject
{
    public const string AskTip = "ask", RailTip = "rail", FoldTip = "fold";

    /// <summary>In the list of what was seen: Don't show these was pressed on an introduction.</summary>
    private const string IntrosOff = "intros-off";

    /// <summary>Each page's introduction (Home has the welcome instead); a dashboard of one's own shares one.</summary>
    internal static readonly IReadOnlyDictionary<string, PageIntro> Intros = new Dictionary<string, PageIntro>
    {
        ["reports"] = new(Lang.Key("Reports"), Lang.Key("Your PC's day, week, month and year in one report."),
            Lang.Key("Time in use, temperatures, internet and problems."), Lang.Key("Hover over a chart for the figures behind it."), Lang.Key("It fills in after your first full day.")),
        ["apps"] = new(Lang.Key("Apps"), Lang.Key("How long you use each app, and how hard it pushes your PC."),
            Lang.Key("Time in front and behind, with CPU, GPU and memory."), Lang.Key("Click an app for its hours and sessions."), Lang.Key("This is a game, in an app's menu, adds it to Games.")),
        ["games"] = new(Lang.Key("Games"), Lang.Key("Each game you play, with its time, temperatures and frame rate."),
            Lang.Key("Every play is kept, with its frame rate, stutters and heat."), Lang.Key("Click a game to open it, then a play to see it alone."), Lang.Key("The frame rate needs admin rights or RivaTuner.")),
        ["processes"] = new(Lang.Key("Processes"), Lang.Key("What's running right now and what it's using."),
            Lang.Key("Each app's CPU, GPU and memory, and its load today."), Lang.Key("Click an app for its charts, right-click for its menu."), Lang.Key("An opened app goes back as far as your history does.")),
        ["crashes"] = new(Lang.Key("Crashes"), Lang.Key("Crashes, blue screens and sudden shut-offs."),
            Lang.Key("The last 90 days, from Windows' own logs."), Lang.Key("Click one for its likely cause, and how sure that is."), Lang.Key("A new one shows an alert at the corner of your screen.")),
        ["timeline"] = new(Lang.Key("Timeline"), Lang.Key("What changed on this PC, and when."),
            Lang.Key("Drivers, Windows updates, apps and settings, day by day."), Lang.Key("Click a driver to see every version it had."), Lang.Key("After a big update, it says what got better or worse.")),
        ["startup"] = new(Lang.Key("Start-up"), Lang.Key("How long your PC takes to start."),
            Lang.Key("Each start in three parts, up to when you can use it."), Lang.Key("Click a start for the apps that took longer."), Lang.Key("Each start is compared only with its own kind.")),
        ["latency"] = new(Lang.Key("Latency"), Lang.Key("How long drivers kept the CPU busy and apps waited."),
            Lang.Key("Each driver busy right now, and for how long."), Lang.Key("Click a driver for its details."), Lang.Key("Driver delays are only recorded with admin rights.")),
        ["closeups"] = new(Lang.Key("Close-ups"), Lang.Key("A few minutes in fine detail, to find what slowed a game."),
            Lang.Key("Each close-up, with what took the slow frames' extra time."), Lang.Key("Click a close-up for each slow frame and busy driver."), Lang.Key("Close-ups are only recorded with admin rights.")),
        ["temperatures"] = new(Lang.Key("Temperatures"), Lang.Key("Every part's heat, now and over time."),
            Lang.Key("The bar is today's range, and the dot is now."), Lang.Key("On the longer ranges, click a day or a week to open it."), Lang.Key("An alert comes at 85° for the CPU and 83° for the GPU.")),
        ["cpu"] = new(Lang.Key("CPU"), Lang.Key("How hard the CPU works and how hot it runs."),
            Lang.Key("Each core right now, with the busiest one outlined."), Lang.Key("Hover over a day for its figures, with games apart."), Lang.Key("What works it hardest names the games and apps.")),
        ["gpu"] = new(Lang.Key("GPU"), Lang.Key("How hard the GPU works and how hot it runs."),
            Lang.Key("Load, heat, clock, power, memory and fan right now."), Lang.Key("Hover over a day for its figures, with games apart."), Lang.Key("A graphics driver update shows as a line on the history.")),
        ["power"] = new(Lang.Key("Power"), Lang.Key("Where the CPU and GPU power went."),
            Lang.Key("Energy by the hour, day or month, against the time before."), Lang.Key("Add your electricity price to see what it cost."), Lang.Key("Only the CPU and GPU are in it, not the rest of the PC.")),
        ["fans"] = new(Lang.Key("Fans"), Lang.Key("How fast each fan spins, and what it follows."),
            Lang.Key("Today as one strip from silent to loud, with the loudest hour."), Lang.Key("Click a fan's name to rename it everywhere."), Lang.Key("Armoury Crate or iCUE can keep fans from being read.")),
        ["memory"] = new(Lang.Key("Memory"), Lang.Key("What fills your memory."),
            Lang.Key("What holds it now, today's peak and your usual."), Lang.Key("Above their usual lists apps using more than normal."), Lang.Key("When RAM fills to 85%, it says when and by which apps.")),
        ["storage"] = new(Lang.Key("Storage"), Lang.Key("Every drive's space and health, and what's filling it."),
            Lang.Key("What each drive is doing now, and for which app."), Lang.Key("Click a drive to see everything it reports."), Lang.Key("Space you could free adds up what you can delete.")),
        ["network"] = new(Lang.Key("Network"), Lang.Key("Your internet use and ping, hour by hour."),
            Lang.Key("Your router, your provider and the game or call you're on."), Lang.Key("Click an hour for its apps, or drag to zoom in."), Lang.Key("The strip under the graph shows when the internet dropped.")),
        ["sensors"] = new(Lang.Key("All sensors"), Lang.Key("Every reading RigSight sees, grouped by part."),
            Lang.Key("Each reading with its lowest and highest today, and its average."), Lang.Key("Drag a group to move it, or hide a sensor with its eye."), Lang.Key("Any can go on the taskbar, overlay, a widget or dashboard.")),
        ["widgets"] = new(Lang.Key("Widgets"), Lang.Key("Readings on your desktop."),
            Lang.Key("The thin bar at the top of your desktop is one of them."), Lang.Key("Add widget puts a ready-made one on your desktop."), Lang.Key("They stay on the desktop, under your windows.")),
        ["overlay"] = new(Lang.Key("Overlay"), Lang.Key("Readings over your games."),
            Lang.Key("Pick the readings, size and colors, and see the result."), Lang.Key("Drag it into place, or show and hide it by shortcut."), Lang.Key("Fullscreen games need RivaTuner Statistics Server.")),
        ["taskbar"] = new(Lang.Key("Taskbar"), Lang.Key("Readings next to the clock in your taskbar."),
            Lang.Key("Your readings, in the order and colors you pick."), Lang.Key("Search any sensor to add it, and drag to move it."), Lang.Key("Off hides them and keeps your readings.")),
        ["dashboard"] = new(Lang.Key("Dashboards"), Lang.Key("A page of your own, from any readings you pick."),
            Lang.Key("Tiles for readings, charts, apps and your day."), Lang.Key("Choose Edit to add tiles, then drag to move or resize them."), Lang.Key("RigSight can open on it instead of Home.")),
    };

    /// <summary>What's up ("" when nothing): a page's key for its introduction, or one of the tips.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen), nameof(IsIntro), nameof(IsRailTip), nameof(IsFoldTip), nameof(IsAskTip), nameof(Title), nameof(Text), nameof(Line), nameof(Here), nameof(Press), nameof(Know), nameof(Icon))]
    private string _showing = "";

    public bool IsOpen => Showing.Length > 0;
    public bool IsIntro => Intros.ContainsKey(Showing);
    public bool IsRailTip => Showing == RailTip;
    public bool IsFoldTip => Showing == FoldTip;
    public bool IsAskTip => Showing == AskTip;

    private PageIntro? Intro => Intros.GetValueOrDefault(Showing);
    public string Title => Showing switch
    {
        RailTip => Lang.T("Your pages are here"),
        FoldTip => Lang.T("Keep them in view"),
        AskTip => Lang.T("Asking happens here"),
        _ => Intro is { } i ? Lang.T(i.Title) : "",
    };
    public string Text => Showing switch
    {
        // A new install's first tip says both; after an update the button has a tip of its own, beside it.
        RailTip => IsNew ? Lang.T("Hover over an area to see its pages. To keep them in view, press the button above All pages or Ctrl+B.") : Lang.T("Hover over an area to see its pages, then click the one you want."),
        FoldTip => Lang.T("This button, or Ctrl+B, shows the pages all the time. Press it again to hide them."),
        AskTip => Lang.T("The box at the top of every page. Ctrl+K opens it from anywhere. The first time, it says what's shared with the AI before anything is sent."),
        _ => "",
    };
    public string Line => Intro is { } i ? Lang.T(i.Line) : "";
    public string Here => Intro is { } i ? Lang.T(i.Here) : "";
    public string Press => Intro is { } i ? Lang.T(i.Press) : "";
    public string Know => Intro is { } i ? Lang.T(i.Know) : "";
    public string Icon => SidebarViewModel.IconOf(Showing) ?? "";

    /// <summary>An install this version made: it has the introductions.</summary>
    public bool IsNew => settings.Current.PageIntros;

    /// <summary>The page's key as an introduction knows it: every dashboard of one's own shares "dashboard".</summary>
    public static string KeyOf(string page) => page.StartsWith("custom", StringComparison.OrdinalIgnoreCase) ? "dashboard" : page;

    private bool Saw(string key) => settings.Current.TipsSeen.Contains(key);

    /// <summary>Whether a page's introduction is still to come.</summary>
    public bool Due(string page) => IsNew && !Saw(IntrosOff) && Intros.ContainsKey(KeyOf(page)) && !Saw(KeyOf(page));

    private string _page = "";
    private bool _askAfter, _held;

    /// <summary>How long after its page opened an introduction comes, so what it's about is there behind it.</summary>
    internal TimeSpan Wait { get; init; } = TimeSpan.FromMilliseconds(400);
    private System.Windows.Threading.DispatcherTimer? _wait;

    /// <summary>A page opened, or the card over it closed: what's due there, if nothing covers it.</summary>
    public void Visit(string page)
    {
        if (page != _page)
        {
            if (_page.Length > 0) _held = false;
            _page = page;
            if (IsOpen) Done(Showing); // another page: what was up is over
        }
        if (covered()) { Hide(); return; }
        Next();
    }

    /// <summary>The next thing due, if any and nothing is up.</summary>
    public void Next()
    {
        _wait?.Stop();
        if (IsOpen || _held || covered()) return;
        if (!Saw(RailTip)) { Show(RailTip); return; }
        if (pagesOut?.Invoke() == true) return; // asked again as they go
        if (!IsNew && !Saw(FoldTip)) Show(FoldTip);
        else if (Due(_page)) ShowSoon(KeyOf(_page));
        else if (_askAfter && !Saw(AskTip)) Show(AskTip);
    }

    private void ShowSoon(string key)
    {
        if (Wait == TimeSpan.Zero) { Show(key); return; }
        _wait ??= new System.Windows.Threading.DispatcherTimer { Interval = Wait };
        _wait.Tick -= WaitOver;
        _wait.Tick += WaitOver;
        _wait.Start();
    }

    private void WaitOver(object? sender, EventArgs e)
    {
        _wait!.Stop();
        if (!IsOpen && !_held && !covered() && pagesOut?.Invoke() != true && Due(_page)) Show(KeyOf(_page));
    }

    private void Show(string key)
    {
        Showing = key;
        Log.Write("tips", $"{key} shows on {_page}");
    }

    private void Hide()
    {
        _wait?.Stop();
        if (IsOpen) Showing = "";
    }

    private void Done(string key)
    {
        settings.Update(s => { if (!s.TipsSeen.Contains(key)) s.TipsSeen.Add(key); });
        if (Showing == key) Showing = "";
    }

    /// <summary>The welcome is ending: with a first question nothing comes until the ask box is closed; with Later, where asking happens is pointed out after the rail's tip.</summary>
    public void WelcomeEnds(bool asks, bool hasAsk)
    {
        _held = asks;
        _askAfter = hasAsk && !asks;
    }

    /// <summary>The ask box, or the chat, closed.</summary>
    public void Release()
    {
        if (!_held) return;
        _held = false;
        Next();
    }

    /// <summary>The ask box was used: its tip has done its job, and a page's introduction isn't left behind it.</summary>
    public void AskUsed()
    {
        _askAfter = false;
        if (IsAskTip || IsIntro) Done(Showing);
        else Hide();
    }

    /// <summary>The pointer is on an area or its pages: that's what the rail's tip was for.</summary>
    public void RailUsed()
    {
        if (!IsRailTip) return;
        Done(RailTip);
        Next();
    }

    /// <summary>The pages were shown or hidden with the button: that's what its tip was for.</summary>
    public void FoldUsed()
    {
        if (IsFoldTip) Done(FoldTip);
        else if (!IsNew && !Saw(FoldTip)) Done(FoldTip);
    }

    /// <summary>The sidebar has nothing to point at (the pages are beside it already).</summary>
    public void NothingToPointAt()
    {
        Done(RailTip);
        if (!IsNew) Done(FoldTip);
        Next();
    }

    /// <summary>A card came over the page: what's up goes, and comes back once it's clear.</summary>
    public void Covered() => Hide();

    /// <summary>"Got it": seen for good.</summary>
    [RelayCommand]
    private void Seen()
    {
        if (!IsOpen) return;
        Done(Showing);
        Next();
    }

    /// <summary>"Don't show these": no page introduces itself any more.</summary>
    [RelayCommand]
    private void NoMore()
    {
        if (!IsIntro) return;
        Done(Showing);
        Done(IntrosOff);
        Next();
    }
}
