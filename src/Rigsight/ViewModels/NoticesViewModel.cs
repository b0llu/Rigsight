using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Notices;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>
/// A row of the recent list: a notification, or a day's repeats of one (see <see cref="NoticeFold"/>): its words, when, its
/// kind's icon and colour, whether it's still so, where it opens, and whether it's read.
/// </summary>
public sealed partial class NoticeRow : ObservableObject
{
    private readonly NoticeGroup _group;
    private readonly NoticeRecord n;

    internal NoticeRow(NoticeGroup group, bool unseen, DateTime now, bool connected)
    {
        _group = group;
        n = group.Newest;
        _unseen = unseen;
        Body = NoticeFold.Body(group);
        Times = NoticeFold.Times(group);
        (StatusText, StillSo) = NoticeWatch.Line(n, now, connected) is { } line ? (line.Text, line.Still) : (null, false);
        HasTip = group.All.Count > 1 || group.Back is not null;
    }

    /// <summary>Its day's heading ("Today"), on the day's first row; null on the rest.</summary>
    public string? DayHeading { get; init; }

    public long Id => n.Id;
    /// <summary>Every notification the row stands for, the "back" of a pair too: opening the row reads them all.</summary>
    internal IEnumerable<long> Ids => _group.All.Select(x => x.Id).Concat(_group.Back is { } b ? [b.Id] : []);
    public string Title => n.Title;
    public string Body { get; }
    /// <summary>"4 times" beside the title; null for one.</summary>
    public string? Times { get; }
    /// <summary>"Still stopped now" (amber) or "Connection restored at 7:41 PM" (grey, with a tick); null for what's over by itself.</summary>
    public string? StatusText { get; }
    public bool StillSo { get; }
    public bool IsGone => StatusText is not null && !StillSo;
    /// <summary>Each time, in the row's hover; built when it's asked for.</summary>
    public Controls.RichTip? Tip => NoticeFold.Tip(_group);
    public bool HasTip { get; }
    public string Time => TimeText.At(n.Time, "h:mm tt");
    internal DateTime At => n.Time;
    internal bool IsWorthSaying => n.Level is NoticeLevel.Problem or NoticeLevel.Worth;
    /// <summary>Not read yet: a dot beside it until it's opened or everything is marked as read.</summary>
    [ObservableProperty] private bool _unseen;
    /// <summary>Held back (past the day's limit, or while Windows said not to disturb): only ever here. Not said under a row
    /// that says whether it's still so (one line under a row at the most), nor for repeats, whose hover says it of each.</summary>
    public bool HeldBack => !n.Shown && StatusText is null && _group.All.Count == 1;
    /// <summary>The whole PC went down or its graphics driver was reset, not one app: a crash notice with no app's icon.</summary>
    public bool IsPcDown => n.Kind == "Crash" && n.Icon is null;
    public string? Page => n.Page;
    public string? Arg => n.Arg;
    public string Glyph => NoticeLook.Glyph(n.Kind);
    public string BrushKey => NoticeLook.BrushKey(n.Kind, n.Level, n.Key);
}

/// <summary>A day of the recent list: "Today", "Yesterday", "Wednesday", "3 November".</summary>
public sealed record NoticeDay(string Title, IReadOnlyList<NoticeRow> Rows);

/// <summary>A kind's icon and colour in the list, the colour of its card's edge.</summary>
public static class NoticeLook
{
    public static string Glyph(string kind) => kind switch
    {
        "Alert" or "Slowed" => "\uE9CA",
        "Crash" or "Agent" => "\uE7BA",
        "Internet" or "InternetBack" => "\uE774",
        "FanStopped" or "Fans" => "\uEDA8",
        "DriveFailing" or "Drive" or "Space" => "\uEDA2",
        "Usual" => "\uE8AB",
        "Change" => "\uE823",
        "Recap" or "Weekly" => "\uE787",
        "Session" or "Fps" => "\uE7FC",
        "Rewind" => "\uE768",
        "Memory" => "\uE964",
        "Startup" => "\uE7E8",
        "DeviceBattery" => "\uE83F",
        // The tray's "Something just went wrong": the flag its mark has on the Timeline.
        "LookBack" => "\uE7C1",
        "CloseUp" => "\uE7C8",
        _ => "\uE896",
    };

    public static string BrushKey(string kind, NoticeLevel level, string? key = null) => kind switch
    {
        // Red at 5%, amber at 15%, as its card: which one it was is the step in its key (see NoticeChecks.DeviceBattery).
        "DeviceBattery" => key?.Split('|') is [_, _, "0", ..] ? "HotBrush" : "WarmBrush",
        "Alert" or "FanStopped" or "DriveFailing" => "HotBrush",
        "Session" or "InternetBack" => "GoodBrush",
        "Crash" or "Internet" or "Agent" => "WarmBrush",
        _ => level switch { NoticeLevel.Worth => "WarmBrush", NoticeLevel.Recap => "CoolBrush", NoticeLevel.Problem => "HotBrush", _ => "PurpleBrush" },
    };
}

/// <summary>
/// The bell in the title bar and its list (the notifications round, 2026-11-07): every notification of the last 30 days,
/// newest first by day, the ones held back too; the bell counts those newer than the list was last opened on. Read from
/// the history the agent keeps, again whenever it says a new one came ("notice").
/// </summary>
public sealed partial class NoticesViewModel(ReportService reports, SettingsModel settings) : ObservableObject
{
    public ObservableCollection<NoticeDay> Days { get; } = [];

    /// <summary>
    /// The list as the bell draws it: every day's rows in one flat list, so only the rows on screen are built (2026-11-26:
    /// 30 days held over 100 rows, all built each time the bell opened, and it took a moment to show). All of one kind, a
    /// day's heading on its first row, so a row scrolled away is used again for one coming in.
    /// </summary>
    public ObservableCollection<NoticeRow> Items { get; } = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasUnseen), nameof(UnseenText))] private int _unseen;
    public bool HasUnseen => Unseen > 0;
    public string UnseenText => Unseen > 9 ? "9+" : Unseen.ToString();

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsEmpty))] private bool _loaded;
    public bool IsEmpty => Loaded && Days.Count == 0;

    [ObservableProperty] private bool _isOpen;

    private long _closedAt = long.MinValue / 2;
    partial void OnIsOpenChanged(bool value) { if (!value) _closedAt = Environment.TickCount64; }

    /// <summary>A row clicked: its page (the shell's Navigate), as its card would have.</summary>
    public Action<string?, string?>? Open { get; set; }
    /// <summary>"Settings ›" in the list's foot: Settings, on Notifications.</summary>
    public Action? OpenSettings { get; set; }

    /// <summary>The agent runs (set by the shell): only then is anything known to be still so, and only it can send a card.</summary>
    public Func<bool> Connected { get; set; } = () => false;
    /// <summary>"Preview a card": has the agent send a real one (set by the shell).</summary>
    public Action? PreviewCard { get; set; }
    public bool CanPreview => Connected();

    /// <summary>The agent came or went: what's still so is known again, or not any more.</summary>
    public void ConnectionMoved()
    {
        OnPropertyChanged(nameof(CanPreview));
        if (Loaded) _ = LoadAsync();
    }

    [RelayCommand]
    private void Preview() => PreviewCard?.Invoke();

    /// <summary>Under "No notifications in the last 30 days": how one would arrive, as Settings has it.</summary>
    public string EmptyText => settings.Current.Alerts.Style == Core.Settings.NotificationStyle.Windows
        ? Lang.T("Alerts show as Windows notifications, even with RigSight closed.")
        : Lang.T("Alerts show as a card at the bottom right of your screen, even with RigSight closed.");
    public string PreviewText => settings.Current.Alerts.Style == Core.Settings.NotificationStyle.Windows ? Lang.T("Preview one") : Lang.T("Preview a card");

    private long _newest;

    public async Task LoadAsync()
    {
        var list = await reports.QueryAsync((db, _) => db.GetNotices(TimeUtil.ToUnix(DateTime.Now - RigsightDb.NoticesKept))) ?? [];
        _newest = list.Count > 0 ? list.Max(n => n.Id) : 0;
        var today = DateTime.Today;
        Days.Clear();
        var now = DateTime.Now;
        bool connected = Connected();
        foreach (var g in NoticeFold.Of(list).GroupBy(n => n.Newest.Time.Date))
        {
            string title = DayTitle(g.Key, today);
            Days.Add(new NoticeDay(title, [.. g.Select((n, i) => new NoticeRow(n, n.All.Any(x => IsUnread(x.Id)) || n.Back is { } back && IsUnread(back.Id), now, connected)
                { DayHeading = i == 0 ? title : null })]));
        }
        Items.Clear();
        foreach (var row in Days.SelectMany(d => d.Rows)) Items.Add(row);
        Count();
        Loaded = true;
        OnPropertyChanged(nameof(IsEmpty));
    }

    private bool IsUnread(long id) => id > settings.Current.NoticesSeen && !settings.Current.NoticesRead.Contains(id);

    private void Count()
    {
        Unseen = Days.SelectMany(d => d.Rows).Count(r => r.Unseen);
        SaysChanged?.Invoke();
    }

    /// <summary>Which pages have something to say may have changed: notifications read, or new ones.</summary>
    public event Action? SaysChanged;

    /// <summary>
    /// What the sidebar says a page has to say (approved mock-up 2026-11-30): problems and things worth knowing of the last
    /// day, not read yet and not over, newest first.
    /// </summary>
    public IEnumerable<PageSay> Says(DateTime now) =>
        from row in Days.SelectMany(d => d.Rows)
        where row.Unseen && !row.IsGone && row.Page is not null && row.IsWorthSaying && now - row.At < TimeSpan.FromDays(1)
        select new PageSay(row.Page!, row.Title, row.At, () => OpenRow(row));

    internal static string DayTitle(DateTime day, DateTime today)
    {
        var names = Lang.Translating ? System.Globalization.CultureInfo.GetCultureInfo(Lang.Code) : System.Globalization.CultureInfo.InvariantCulture;
        return (today - day).Days switch
        {
            0 => Lang.T("Today"),
            1 => Lang.T("Yesterday"),
            < 7 => Wording.Capital(day.ToString("dddd", names)),
            _ => day.ToString("d MMMM", names),
        };
    }

    /// <summary>The bell: opens or closes the list. Opening it reads nothing by itself: a notification is read once it's opened, or with Mark all as read.</summary>
    [RelayCommand]
    private void Toggle()
    {
        if (!IsOpen)
        {
            // Pressed while the list was open: the press itself closed it (a press outside it), and must not open it again.
            if (Environment.TickCount64 - _closedAt < 250) return;
            OnPropertyChanged(nameof(EmptyText));
            OnPropertyChanged(nameof(PreviewText));
        }
        IsOpen = !IsOpen;
    }

    /// <summary>"Mark all as read": every notification in the list, and the bell's number gone.</summary>
    [RelayCommand]
    private void MarkAllRead()
    {
        foreach (var row in Days.SelectMany(d => d.Rows)) row.Unseen = false;
        Unseen = 0;
        SaysChanged?.Invoke();
        long newest = _newest;
        settings.Update(s => { if (newest > s.NoticesSeen) s.NoticesSeen = newest; s.NoticesRead.Clear(); });
    }

    /// <param name="item">A <see cref="NoticeRow"/>; anything else (WPF's stand-in for a row it has let go of) is left alone.</param>
    [RelayCommand]
    private void OpenRow(object? item)
    {
        if (item is not NoticeRow row) return;
        IsOpen = false;
        if (row.Unseen)
        {
            row.Unseen = false;
            Count();
            // Kept as its id, and forgotten once Mark all as read reaches past it.
            var ids = row.Ids.ToList();
            settings.Update(s =>
            {
                s.NoticesRead.RemoveAll(id => id <= s.NoticesSeen);
                foreach (long id in ids)
                    if (id > s.NoticesSeen && !s.NoticesRead.Contains(id)) s.NoticesRead.Add(id);
            });
        }
        Open?.Invoke(row.Page, row.Arg);
    }

    [RelayCommand]
    private void GoToSettings()
    {
        IsOpen = false;
        OpenSettings?.Invoke();
    }
}
