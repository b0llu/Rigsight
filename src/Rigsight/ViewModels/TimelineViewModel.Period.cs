using System.ComponentModel;
using Rigsight.Core;
using Rigsight.Core.Stability;
using Rigsight.Services;

namespace Rigsight.ViewModels;

/// <summary>A line's versions as they're drawn: the old one muted, the new one with the part that changed the brightest (1.24.0).</summary>
public sealed partial class TimelineEntry
{
    /// <summary>The start the two versions share ("141.0.7390."), muted.</summary>
    public string VersionSame => TimelineKinds.Split(VersionFrom, VersionTo).Same;

    /// <summary>The part that changed ("66"), bold.</summary>
    public string VersionChanged => TimelineKinds.Split(VersionFrom, VersionTo).Changed;
}

// Changes' half of the page's one period (1.24.0): the picker is Crashes' own, and what's picked on either tab is picked on both.
// And the calendar tied to the list: the day at its top outlined, a hover on either lighting the other.
public sealed partial class TimelineViewModel
{
    private CrashesViewModel? _period;

    /// <summary>Whose period the list shows (set by the window; none in a test: the whole history).</summary>
    public CrashesViewModel? Period
    {
        get => _period;
        set
        {
            if (_period is not null) _period.PropertyChanged -= OnPeriodChanged;
            _period = value;
            if (_period is not null) _period.PropertyChanged += OnPeriodChanged;
        }
    }

    /// <summary>The period the list was last built for.</summary>
    private (DateTime From, DateTime To)? _bounds;

    /// <summary>Every day with anything on it of the kind picked, in the period or not: what the calendar shows.</summary>
    private Dictionary<DateTime, (List<SystemChange> Changes, List<TimelineProblem> Problems, List<TimelineMark> Marks)> _calendarDays = [];

    private bool _periodPending;

    private void OnPeriodChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(CrashesViewModel.Unit) or nameof(CrashesViewModel.Anchor) or nameof(CrashesViewModel.CustomFrom) or nameof(CrashesViewModel.CustomTo))) return;
        if (!Loaded || _periodPending) return;
        // The unit and its dates usually change together: one rebuild for them all.
        _periodPending = true;
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(() =>
        {
            _periodPending = false;
            if (Period is { } period && period.ShownPeriod != _bounds)
                Rebuild(keepPlace: period.Unit != Core.Reports.ReportRange.Day && _bounds is { } was && Days.Count > 0 && MovedOn(was, period.ShownPeriod, DateTime.Today));
        });
    }

    /// <summary>The same period a day on because midnight passed, not another one picked: the list stays where it's being read.</summary>
    internal static bool MovedOn((DateTime From, DateTime To) was, (DateTime From, DateTime To) now, DateTime today) =>
        was.To == today && now.To == today.AddDays(1) && (now.From == was.From || now.From == was.From.AddDays(1));

    /// <summary>The first day there is anything of, for the picker's calendar.</summary>
    public DateTime? Since
    {
        get
        {
            var first = _changes.Count > 0 ? _changes.Min(c => c.Time).Date : (DateTime?)null;
            return Period?.Since is { } since && (first is null || since < first) ? since : first;
        }
    }

    // ── The calendar and the list ───────────────────────────────────────

    /// <summary>The day at the top of the list (none by month): outlined in the calendar.</summary>
    private DateTime? _topDay;

    /// <summary>A calendar day under the pointer (null: none): its day in the list is lit.</summary>
    public void HoverCell(CalendarCell? cell)
    {
        foreach (var day in Days) day.IsLit = cell?.Day is { } d && day.Day == d && !day.IsSummary;
    }

    /// <summary>A day of the list under the pointer (null: none): its cell in the calendar is lit.</summary>
    public void HoverRow(TimelineDay? day)
    {
        foreach (var cell in CalendarCells) cell.IsHovered = day is { IsSummary: false } && cell.Day == day.Day;
    }

    /// <summary>The kinds the calendar's colours stand for, under it.</summary>
    public static IReadOnlyList<KindLegend> Legend =>
    [
        new(Lang.T("Drivers"), TimelineKinds.BrushOf(ChangeKind.Driver)), new("Windows", TimelineKinds.BrushOf(ChangeKind.Windows)),
        new(Lang.T("Apps"), TimelineKinds.BrushOf(ChangeKind.AppUpdated)), new(Lang.T("Hardware"), TimelineKinds.BrushOf(ChangeKind.Hardware)),
        new(Lang.T("Settings"), TimelineKinds.BrushOf(ChangeKind.Setting)), new(Lang.T("A problem"), "HotBrush"),
    ];
}

/// <summary>A colour of the calendar's dots and what it stands for.</summary>
public sealed record KindLegend(string Name, string Brush);
