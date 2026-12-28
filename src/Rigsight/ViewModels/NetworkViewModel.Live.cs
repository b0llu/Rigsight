using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Protocol;
using Rigsight.Core.Reports;
using Rigsight.Services;

namespace Rigsight.ViewModels;

// An app in Using it now (1.24): its swatch is its colour on the graph below, and one that has just started using the
// internet is said to be new for a moment.
public sealed partial class NetLiveRow
{
    /// <summary>The colour it has on the chart (a brush's name), or the one every other app shares.</summary>
    [ObservableProperty] private string _dotKey = NetBarsChart.OtherBrushKey;

    /// <summary>It started using the internet while the page was shown: its NEW tag, for <see cref="NetworkViewModel.NewSeconds"/>.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FadesIn))] private bool _isNew;
    /// <summary>It fades in with a brief highlight (not with Windows' animations off).</summary>
    public bool FadesIn => IsNew && SystemParameters.ClientAreaAnimation;

    internal double Speed { get; set; }
    internal long NewAt { get; set; }
}

public sealed partial class NetworkViewModel
{
    /// <summary>How long an app that started using the internet is said to be new, and how often the list's order settles.</summary>
    internal const int NewSeconds = 15, SettleSeconds = 10;
    /// <summary>An app not seen for this long counts as starting again.</summary>
    private const int ForgottenSeconds = 60;

    /// <summary>The time now, in seconds (tests move it).</summary>
    internal Func<long> Clock { get; set; } = () => Environment.TickCount64 / 1000;

    private long _settledAt, _liveSince;
    private readonly Dictionary<string, long> _seenAt = new(StringComparer.OrdinalIgnoreCase);

    // Each app's download over the last minute, as the ticks came: what the row under the pointer lights on the chart, and
    // what the chart's hover names. Kept while the page is loaded, a minute of it.
    private readonly List<(long Time, List<(string Exe, string Name, string? Path, double Down)> Apps)> _seconds = [];

    /// <summary>
    /// The apps busy now into the rows. A row stays where it is while its app is there: the order (the busiest first) and
    /// the apps gone quiet are settled every <see cref="SettleSeconds"/> seconds, never on each tick; a new app comes in at
    /// the end, with its tag.
    /// </summary>
    private void FillUsing(NetLive net)
    {
        long now = Clock();
        if (_liveSince == 0) _liveSince = now;
        var apps = net.Apps.Where(a => a.Down + a.Up >= 1024).OrderByDescending(a => a.Down + a.Up).ToList();
        foreach (var a in apps)
        {
            var row = UsingNow.FirstOrDefault(r => r.Exe.Equals(a.Exe, StringComparison.OrdinalIgnoreCase));
            if (row is null)
            {
                // Not on the first look (every app is there for the first time then), nor for one that only paused.
                bool fresh = now - _liveSince >= 3 && !(_seenAt.TryGetValue(a.Exe, out long at) && now - at < ForgottenSeconds);
                UsingNow.Add(row = new NetLiveRow { Exe = a.Exe, DotKey = DotKeyOf(a.Exe), IsNew = fresh, NewAt = now });
            }
            _seenAt[a.Exe] = now;
            row.Name = a.Name;
            row.Path = a.Path;
            row.Speed = a.Down + a.Up;
            row.DownText = Units.Speed(a.Down);
            row.UpText = Units.Speed(a.Up);
        }
        foreach (var row in UsingNow)
        {
            if (row.IsNew && now - row.NewAt >= NewSeconds) row.IsNew = false;
            if (apps.Any(a => a.Exe.Equals(row.Exe, StringComparison.OrdinalIgnoreCase))) continue;
            row.Speed = 0;
            row.DownText = row.UpText = Units.Speed(0);
        }
        if (now - _settledAt >= SettleSeconds || UsingNow.Count > 0 && UsingNow.All(r => r.Speed == 0))
        {
            _settledAt = now;
            for (int i = UsingNow.Count - 1; i >= 0; i--) if (UsingNow[i].Speed == 0) UsingNow.RemoveAt(i);
            var order = UsingNow.OrderByDescending(r => r.Speed).ToList();
            for (int i = 0; i < order.Count; i++)
                if (UsingNow.IndexOf(order[i]) is var at && at != i) UsingNow.Move(at, i);
        }

        if (net.Time > 0 && (_seconds.Count == 0 || _seconds[^1].Time < net.Time))
        {
            _seconds.Add((net.Time, [.. net.Apps.OrderByDescending(a => a.Down).Select(a => (a.Exe, a.Name, a.Path, a.Down))]));
            while (_seconds.Count > LiveData.NetHistorySeconds) _seconds.RemoveAt(0);
        }
        if (HotApp is not null) LightHot();
    }

    /// <summary>Why there's no live view: no admin rights, or no background agent.</summary>
    [ObservableProperty] private string _noLiveText = "";
    [ObservableProperty] private string _noLiveAppsText = "";

    /// <summary>Nothing live any more: no row, speed or line stays up as if it were right now.</summary>
    private void NotLive()
    {
        if (UsingNow.Count > 0) UsingNow.Clear();
        DownNow = UpNow = "—";
        UsingNowTitle = Lang.T("USING IT NOW");
        NobodyNow = false;
        _seconds.Clear();
        LitLine = null;
        (_liveSince, _settledAt) = (0, 0);
    }

    private string DotKeyOf(string exe) => _report?.Apps.FirstOrDefault(a => a.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)) is { } app ? DotKey(app.Id) : NetBarsChart.OtherBrushKey;

    /// <summary>The period was read: the rows take the colours its graph has now.</summary>
    private void ColourUsing()
    {
        foreach (var row in UsingNow) row.DotKey = DotKeyOf(row.Exe);
    }

    // ── A row and the chart are one ─────────────────────────────────────

    /// <summary>The app (exe) whose row the pointer is on: its own line is drawn in the live chart, the whole steps back.</summary>
    internal string? HotApp
    {
        get => _hotApp;
        set
        {
            if (_hotApp == value) return;
            _hotApp = value;
            LightHot();
        }
    }
    private string? _hotApp;

    [ObservableProperty] private IReadOnlyList<(long Time, double Down)>? _litLine;
    [ObservableProperty] private string _litKey = NetBarsChart.OtherBrushKey;

    private void LightHot()
    {
        if (_hotApp is not { } exe) { LitLine = null; return; }
        string key = DotKeyOf(exe);
        LitKey = key == NetBarsChart.OtherBrushKey ? "TextBrush" : key;
        LitLine = [.. _seconds.Select(s => (s.Time, s.Apps.FirstOrDefault(a => a.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)).Down))];
    }

    /// <summary>The app of the period's list the pointer is on (its id; 0: none): its part of each bar is lit.</summary>
    [ObservableProperty] private long _litApp;

    /// <summary>The live chart's hover: the second's speeds, and the apps that moved the most in it.</summary>
    internal RichTip LiveTip(NetLive at)
    {
        long last = Live.NetHistory.Count > 0 ? Live.NetHistory[^1].Time : at.Time, ago = last - at.Time;
        var apps = _seconds.FirstOrDefault(s => s.Time == at.Time).Apps?.Where(a => a.Down >= 1024).Take(3).ToList() ?? [];
        Brush down = Res("SkyBrush"), up = Res("PurpleBrush");
        return new RichTip(ago <= 0 ? Lang.T("Now") : ago == 1 ? Lang.T("1 second ago") : Lang.T($"{ago} seconds ago"))
        {
            Sub = Lang.T("Whole PC"),
            Big = Units.Speed(at.Down),
            BigWord = Lang.T("download"),
            Rows = [new(down, Lang.T("Download"), Units.Speed(at.Down)), new(up, Lang.T("Upload"), Units.Speed(at.Up))],
            Notes = apps.Count == 0 ? [] : [new(Lang.T("APPS IN THAT SECOND"),
                [.. apps.Select(a => new RichItem(new RichIcon(Image: a.Path is { } p ? IconCache.Get(p) : IconCache.Program), a.Name, Units.Speed(a.Down)))])],
            Foot = Lang.T($"Highest in this minute {Units.Speed(Live.NetHistory.Select(p => p.Down).DefaultIfEmpty(0).Max())}"),
        };
    }

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    // ── The checks, as they are made ────────────────────────────────────

    /// <summary>Checking for this long with nothing found: it isn't being checked, and the strip says so instead of going on.</summary>
    internal const int CheckingSeconds = 30;
    private long _checkingSince;

    /// <summary>The spinner in the dot's place: the line is being checked and nothing has answered.</summary>
    public bool IsChecking => LineState == LineState.Checking;
    /// <summary>Your router hasn't answered yet; then your provider (each shows the spinner until its answer is in).</summary>
    [ObservableProperty] private bool _routerChecking;
    [ObservableProperty] private bool _providerChecking;

    partial void OnLineStateChanged(LineState value) => OnPropertyChanged(nameof(IsChecking));

    /// <summary>The line's state, with checking that never ends said as not checked; and who is still being waited for.</summary>
    private void SetLine(LineLive? line)
    {
        var (state, words) = LineNow(PingChecksOn ? line : null, _online, _usualPing, PingChecksOn);
        long now = Clock();
        if (state != LineState.Checking) _checkingSince = 0;
        else
        {
            if (_checkingSince == 0) _checkingSince = now;
            if (!Live.AgentHere) (state, words) = (LineState.NotChecked, Lang.T("Not checked"));
            else if (now - _checkingSince >= CheckingSeconds) (state, words) = (LineState.NotChecked, Lang.T("Not checked"));
        }
        LineWords = words;
        LineState = state;
        RouterChecking = PingChecksOn && state == LineState.Checking && line?.LanMs is null;
        ProviderChecking = PingChecksOn && line is { LanMs: not null, IspMs: null, ProviderFound: true };
        LineTip = state != LineState.NotChecked ? null
            : !Live.AgentHere ? Lang.T("RigSight's background agent isn't running, so the connection isn't being checked.")
            : Lang.T("No router has answered a check yet.");
    }

    [ObservableProperty] private string? _lineTip;

    // ── What the period leaves out ──────────────────────────────────────

    /// <summary>When Windows stopped passing the internet use on in the period (the totals leave it out); null when it never did.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasGap))] private GapLine? _gap;
    public bool HasGap => Gap is not null;

    /// <summary>Under the live list: nothing is recorded right now, rather than "No app is using the internet".</summary>
    public string NobodyText => Stalled ? Lang.T("Not recorded right now.") : Lang.T("No app is using the internet right now.");
    partial void OnStalledChanged(bool value) => OnPropertyChanged(nameof(NobodyText));

    /// <summary>"Stayed connected", "1 drop", "3 drops".</summary>
    [ObservableProperty] private string _connectionTitle = "";

    /// <summary>
    /// The Connection figure: what was checked and no more (1.24). With no drop it's that the PC stayed connected while it
    /// was on, beside the usual ping when that was checked, and how long wasn't recorded when some of it wasn't.
    /// </summary>
    internal static (string Title, string Text) Connection(NetReport r, bool stopped)
    {
        long downFor = r.Drops.Sum(d => d.End - d.Start);
        string ping = r.Line is not { } ln ? "" : stopped ? Lang.T($"usual ping {ln.Usual} ms until checks were paused") : Lang.T($"usual ping {ln.Usual} ms");
        if (r.Drops.Count > 0)
        {
            string title = r.Drops.Count == 1 ? Lang.T("1 drop") : Lang.T($"{r.Drops.Count} drops");
            string down = Lang.T($"Down for {Units.DurationExact(downFor)} in all");
            return (title, ping.Length > 0 ? $"{down} · {ping}" : down);
        }
        double missed = r.Unrecorded.Sum(u => (u.End - u.Start).TotalSeconds);
        string was = missed >= 60 ? Lang.T($"{Took(missed)} not recorded") : Lang.T("While the PC was on");
        return (Lang.T("Stayed connected"), ping.Length > 0 ? $"{was} · {ping}" : was);
    }

    /// <summary>How much of the time the PC was on and recorded the internet was down, in percent.</summary>
    internal static double DroppedOf(NetReport r)
    {
        double on = r.Link.Where(c => c.State is NetLinkState.Up or NetLinkState.Dropped).Sum(c => (c.End - c.Start).TotalSeconds);
        double down = r.Drops.Sum(d => d.End - d.Start);
        return down <= 0 ? 0 : on <= down ? 100 : 100 * down / on;
    }

    /// <summary>The gaps of a bar with why, for its hover: up to two, then how many more and how long in all.</summary>
    private string? GapText(NetBin b, DateTime end)
    {
        if (_report is not { } r || b.OffWhy is not null) return null;
        var gaps = r.Gaps.Where(g => g.Start < end && g.End > b.Start && (g.End < end || g.Start > b.Start)).ToList();
        if (gaps.Count == 0) return null;
        var lines = gaps.Take(2).Select(g => g.Words(b.Start, end)).ToList();
        if (gaps.Count > 2) lines.Add(gaps.Count == 3 ? Lang.T("And once more.") : Lang.T($"And {gaps.Count - 2} more times."));
        return string.Join("\n", lines);
    }

    /// <summary>The graph's bars are cut at this (see <see cref="NetBarsChart.CutTop"/>); null when none is.</summary>
    private double? Cut => NetBarsChart.CutTop((Zoomed is { } z ? Bins.Where(x => x.Start >= z.From && x.Start < z.To) : Bins).Select(x => (double)x.Total));
}
