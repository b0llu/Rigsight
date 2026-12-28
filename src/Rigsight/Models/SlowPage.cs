using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Advice;
using Rigsight.Core.Ai;
using Rigsight.Core.Data;
using Rigsight.Core.Slow;
using Rigsight.Services;

namespace Rigsight.Models;

/// <summary>An app as the page names and draws it.</summary>
public sealed record SlowAppName(string Name, string? Path, string Exe, bool Game);

/// <summary>One of the three things that can be short: what it was, in a word, and the figure behind it.</summary>
public sealed record SlowCell(string Label, string Value, string Sub, bool IsShort);

/// <summary>A row of the other activity: an app, how much, and its bar against the busiest one's.</summary>
public sealed record SlowRow(string Name, string? Path, string? What, string Value, double Share)
{
    public bool HasWhat => What is not null;
    /// <summary>The app has an icon to show; one that's gone gets a plain square.</summary>
    public bool HasPath => IconCache.Get(Path) is not null;
}

/// <summary>
/// An opened slow moment, or a time looked up (R8, approved mock-up 2026-12-14): what froze and what was short, the minutes
/// around it, what else was going on, and whether it has happened before. Everything is said as "at the time": Windows
/// doesn't say what an app was waiting for.
/// </summary>
public sealed class SlowPage
{
    private readonly SlowCase _c;
    private readonly Func<long, SlowAppName?> _app;
    private readonly string _name, _drive;

    /// <param name="app">An app by its number in the history; null for one no longer in it.</param>
    public SlowPage(SlowCase c, Func<long, SlowAppName?> app)
    {
        (_c, _app) = (c, app);
        _name = c.Moment is { } m ? NameOf(m.App) : "";
        _drive = c.Drive?.Name ?? Lang.T("drive");
        var top = c.Top.Count == 0 ? 1 : Math.Max(c.Top[0].Value, 1e-9);
        Rows = [.. c.Top.Select(t => (Top: t, App: app(t.App))).Where(t => t.App is not null)
            .Select(t => new SlowRow(t.App!.Name, t.App.Path, SlowWords.WhatIs(t.App.Exe), Amount(t.Top.Value), t.Top.Value / top))];
        if (!IsLook && c.Moment is { } slow && c.AlwaysTop is var always
            && WhatToTry.Slow(slow.Short, c.SameTimes, _name, _drive, always is long a ? app(a)?.Name : null, $"{Title}. {Sub}") is { } block)
            Try = new TryBlockView(block);
    }

    public SlowCase Case => _c;
    private string NameOf(long id) => _app(id)?.Name ?? Lang.T("An app");

    /// <summary>A time looked up, not a moment opened from the Timeline.</summary>
    public bool IsLook => _c.Asked is not null;

    /// <summary>Something slow is on this page: its square is in the Timeline's colour, else grey.</summary>
    public bool IsSlow => _c.Moment is not null;
    public string IconBrush => IsSlow ? "WarmBrush" : "MutedBrush";
    public bool CanOpenMoment => IsLook && IsSlow;

    public string Title => _c.Moment is { } m ? SlowWords.Title(m, _name, _drive)
        : !_c.HasMinutes ? Wording.NotRecorded
        : _c.Checked ? Lang.T("No slow moment was found") : Lang.T("What this PC was doing");

    public string Sub
    {
        get
        {
            if (!IsLook && _c.Moment is { } m) return Lang.T($"{Day(m.Time)}, {TimeText.Time(m.Time)}.") + " " + SlowWords.Line(m, _name, _drive);
            if (_c.Moment is { } found) return Lang.T($"At {TimeText.Time(found.Time)} on {Day(found.Time)}.");
            var at = TimeUtil.FromUnix(_c.Asked ?? _c.From);
            string around = Lang.T($"Around {TimeText.Time(at)} on {Day(at)}.");
            return !_c.HasMinutes ? around + " " + Lang.T("The PC was off, or RigSight wasn't recording.")
                : _c.Checked ? around + " " + Lang.T("This is what the PC was doing.") : around + " " + Lang.T("RigSight wasn't checking for slow moments yet.");
        }
    }

    private static string Day(DateTime t) => TimeText.At(t, t.Year == DateTime.Today.Year ? "dddd d MMMM" : "dddd d MMMM yyyy");

    public bool HasCells => _c.HasMinutes;

    /// <summary>The drive, the CPU and memory, always in this order.</summary>
    public List<SlowCell> Cells => IsLook ? LookCells : [DriveCell, CpuCell, MemoryCell];

    private SlowShort Short => _c.Moment?.Short ?? SlowShort.None;

    private SlowCell DriveCell
    {
        get
        {
            string label = Wording.Capital(_drive);
            if (_c.DriveUs is not double us) return new(label, _c.Drive is null ? Wording.NotRecorded : Lang.T("Not used"), "", false);
            string sub = _c.DriveUsualUs is int usual ? Lang.T($"{SlowWords.Answer(us)}, usually {SlowWords.Answer(usual)}") : SlowWords.Answer(us);
            // What isn't short still says so when it was well past its usual: "answered as usual" at 9 ms against 0.3 wouldn't be true.
            return Short.HasFlag(SlowShort.Drive) ? new(label, Lang.T("Slow to answer"), sub, true)
                : _c.DriveUsualUs is int u && us >= SlowRules.DriveTimes * u && us >= 2_000 ? new(label, Lang.T("Slower than usual"), sub, false)
                : _c.DriveUsualUs is null ? new(label, Lang.T("Answered in"), sub, false) : new(label, Lang.T("Answered as usual"), sub, false);
        }
    }

    private SlowCell CpuCell => _c.Cpu is not double cpu ? new("CPU", Wording.NotRecorded, "", false)
        : new("CPU", Short.HasFlag(SlowShort.Cpu) ? Lang.T("Nearly full") : cpu >= 50 ? Lang.T("Busy") : Lang.T("Not busy"), Lang.T($"{cpu:0}% in use"), Short.HasFlag(SlowShort.Cpu));

    private SlowCell MemoryCell
    {
        get
        {
            string label = Lang.T("Memory");
            if (_c.RamGb is not double gb) return new(label, Wording.NotRecorded, "", false);
            double? share = _c.RamTotalGb is > 0 ? gb / _c.RamTotalGb : null;
            bool full = Short.HasFlag(SlowShort.Memory);
            // Full by what Windows had promised to apps, with RAM itself to spare: that figure is the one that says it.
            string sub = full && share is not >= 0.85 && _c.CommitPct is double promised ? Lang.T($"{promised:0}% of it and the page file promised to apps") : InUse(gb);
            return new(label, full ? Lang.T("Nearly full") : share >= 0.85 ? Lang.T("Getting full") : Lang.T("Not full"), sub, full);
        }
    }

    private string InUse(double gb) => _c.RamTotalGb is double all ? Lang.T($"{Gb(gb, all)} of {all:0} GB in use") : Lang.T($"{gb:0.0} GB in use");
    private static string Gb(double gb, double all) => gb / all >= 0.85 ? $"{gb:0.0}" : $"{gb:0}";

    private List<SlowCell> LookCells =>
    [
        _c.DiskRate is double rate ? new(Lang.T("Drives"), rate < 1e6 ? Lang.T("Hardly used") : Units.Speed(rate), Lang.T("read and written"), false) : new(Lang.T("Drives"), Wording.NotRecorded, "", false),
        _c.Cpu is double cpu ? new("CPU", $"{cpu:0}%", Lang.T("in use on average"), false) : new("CPU", Wording.NotRecorded, "", false),
        _c.RamGb is double gb ? new(Lang.T("Memory"), $"{gb:0.0} GB", _c.RamTotalGb is double all ? Lang.T($"of {all:0} GB, at its highest") : Lang.T("at its highest"), false)
            : new(Lang.T("Memory"), Wording.NotRecorded, "", false),
    ];

    // ── The chart ──

    public IReadOnlyList<SlowMinute> Minutes => _c.Minutes;
    public long From => _c.From;
    public long To => _c.To;
    /// <summary>When the app froze, as lines across the chart.</summary>
    public IReadOnlyList<AppFreeze> Freezes => IsLook ? [] : _c.Moment?.Freezes ?? [];
    public double? RamTotalGb => _c.RamTotalGb;
    /// <summary>The drive's answer times are the chart's first lane where they're on record, else how much the drives moved.</summary>
    public bool HasAnswers => _c.Minutes.Any(m => m.DriveUs is not null);
    public string DriveName => HasAnswers ? Wording.Capital(_drive) : Lang.T("Drives");
    public string? FreezeText => Freezes.Count == 0 ? null : Freezes.Count == 1 ? Lang.T($"Froze for {NoticeWords.Long(Math.Round(Freezes[0].Ms / 1000.0))}") : Lang.T($"Froze {Freezes.Count} times");

    public Func<SlowMinute, RichTip> Tip => TipOf;

    private RichTip TipOf(SlowMinute m)
    {
        var at = TimeUtil.FromUnix(m.Ts);
        if (m.Cpu is null && m.RamGb is null && m.DiskRate is null) return new(TimeText.Time(at)) { Big = Wording.NotRecorded, BigBrush = ChartPaint.Muted };
        var by = m.Ts >= _c.From && m.Ts <= _c.To ? _c.By : SlowBy.Cpu;
        var top = SlowCases.TopOf(m.Apps, by).FirstOrDefault();
        var app = top is null ? null : _app(top.App);
        return new(TimeText.Time(at))
        {
            App = m.Front is long f && _app(f) is { } front ? RichApp.Of(front.Name, front.Path, RichApp.Now(front.Game)) : RichApp.None(),
            Facts =
            [
                HasAnswers ? new(DriveName, m.DriveUs is double us ? SlowWords.Answer(us) : Lang.T("Not used")) : new(Lang.T("Drives"), m.DiskRate is double r ? Units.Speed(r) : Wording.NoReading),
                new("CPU", m.Cpu is double c ? $"{c:0}%" : Wording.NoReading),
                new(Lang.T("Memory"), m.RamGb is double gb ? $"{gb:0.0} GB" : Wording.NoReading),
            ],
            Notes = app is null || top is null ? [] : [new(ListName(by), [new RichItem(RichApp.Of(app.Name, app.Path, "").Icon, app.Name, AmountOf(by, top.Value))])],
        };
    }

    private static string ListName(SlowBy by) => by switch
    {
        SlowBy.Drives => Lang.T("Read and wrote the most"), SlowBy.Memory => Lang.T("Held the most memory"), _ => Lang.T("Used the CPU most"),
    };

    // ── What else was going on ──

    public List<SlowRow> Rows { get; }
    public bool HasRows => Rows.Count > 0;
    public string RowsBrush => _c.By switch { SlowBy.Drives => "DriveBrush", SlowBy.Memory => "PurpleBrush", _ => "CpuBrush" };

    /// <summary>The list counts every drive, not only the slow one, and its title says so.</summary>
    public string RowsTitle => _c.By == SlowBy.Drives ? Lang.T("Disk activity across all drives") : Lang.T("Other activity at the time");

    public string RowsNote
    {
        get
        {
            string from = TimeText.Time(TimeUtil.FromUnix(_c.From)), to = TimeText.Time(TimeUtil.FromUnix(_c.To));
            return _c.By switch
            {
                SlowBy.Drives => _c.To > _c.From ? Lang.T($"Read and written from {from} to {to}, every drive together") : Lang.T($"Read and written at {from}, every drive together"),
                SlowBy.Memory => Lang.T("The most memory each app held"),
                _ => Lang.T("Share of the whole CPU"),
            };
        }
    }

    private string Amount(double value) => AmountOf(_c.By, value);

    private static string AmountOf(SlowBy by, double value) => by switch
    {
        SlowBy.Drives => Units.Data(value), SlowBy.Memory => Units.Megabytes(value), _ => value < 1 ? Lang.T("under 1%") : $"{value:0}%",
    };

    /// <summary>Under the list on an opened freeze: what it can't say.</summary>
    public string? Unknown => !IsLook && _c.Moment is { Froze: true } ? Lang.T($"Windows doesn't say what {_name} was waiting for.") : null;

    // ── Whether it has happened before ──

    public bool HasBefore => !IsLook && IsSlow;
    public string Before => _c.Moment is not { } m ? ""
        : SlowWords.Before(_name, _c.Times, _c.SameTimes, m.Short, _drive, m.From >= TimeUtil.NowUnix() - 30 * 86400L);

    /// <summary>"Windows 11 updated to 26H2 that day, at 5:05 PM."</summary>
    public string? Also => _c.Windows is { } w ? Lang.T($"{w.Shown} that day, at {TimeText.Time(w.Time)}.") : null;
    public bool HasAlso => Also is not null;

    public TryBlockView? Try { get; }

    public AiQuestion? Ask => IsSlow && Try is null ? new(Lang.T($"{Title}. {Sub} What could have been behind it?"), AiPages.Timeline) : null;
}
