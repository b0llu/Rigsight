using CommunityToolkit.Mvvm.ComponentModel;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Reports;
using Rigsight.Models;
using Rigsight.Services;

namespace Rigsight.ViewModels;

// The period of Crashes & Changes (1.24.0): both tabs show the same one, Crashes holds it. How far back the records reach
// on a fresh install (P02), and how this period compares with the one before (P11).
public sealed partial class CrashesViewModel
{
    // ── A fresh install ─────────────────────────────────────────────────

    /// <summary>How far back the crash records reach; null until first read.</summary>
    internal CrashReach? Reach { get; private set; }

    /// <summary>How far back the records reach (tests swap it).</summary>
    internal Func<Task<CrashReach?>> ReadReach { get; set; } = reports.CrashReachAsync;

    /// <summary>RigSight was installed within the last week: what Windows' records held then is most of what there is to show.</summary>
    internal bool IsFresh => Reach?.IsFresh(DateTime.Now) == true;

    /// <summary>The page shows everything Windows' records hold because the install is fresh, not because someone picked it.</summary>
    private bool _fresh;

    // The page is setting its own period: not the person's choice, and no load of its own.
    private bool _setting;

    private bool _picked;

    /// <summary>A period chosen (in the picker, or by a link): the fresh install's own stays out of the way from then on.</summary>
    private void Picked()
    {
        if (_setting) return;
        _picked = true;
        _fresh = false;
    }

    private Task? _reachRead;
    private DateTime _reachDay;

    /// <summary>
    /// The period as a visit starts with it: on an install of the last week, all that Windows' records hold (90 days at
    /// most), so a shut-off 60 days ago shows without looking for it in Year; the usual month once the week has passed.
    /// </summary>
    internal Task SetFreshPeriodAsync()
    {
        // Read once a visit's period is the page's own (on a fresh install each time: the week passes).
        if (Reach is not null && (!_fresh || _picked || _reachDay == DateTime.Today)) return Task.CompletedTask;
        return _reachRead ??= ReadAsync();

        async Task ReadAsync()
        {
            try
            {
                if (await ReadReach() is not { } reach) return;
                Reach = reach;
                _reachDay = DateTime.Today;
                if (_picked) return;
                _setting = true;
                if (IsFresh)
                {
                    _fresh = true;
                    CustomFrom = reach.From;
                    CustomTo = DateTime.Today.AddDays(1);
                    Unit = ReportRange.Custom;
                }
                else if (_fresh)
                {
                    _fresh = false;
                    Unit = ReportRange.Month;
                }
            }
            finally
            {
                _setting = false;
                _reachRead = null;
            }
        }
    }

    /// <summary>Beside the dates on a fresh install: how far back Windows' records were read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodLine))]
    private string _recordsText = "";

    /// <summary>"Read from Windows' records back to 30 Aug 2026"; the two logs apart where one reaches days less far.</summary>
    internal static string RecordsLine(CrashReach? reach, DateTime now)
    {
        if (reach is null) return "";
        string Date(DateTime d) => d.ToString(d.Year == now.Year && now.Month > 3 ? "d MMM" : "d MMM yyyy");
        if (reach is { Apps: { } apps, Pc: { } pc } && Math.Abs((apps - pc).TotalDays) > 1)
            return Lang.T($"Read from Windows' records, app crashes back to {Date(apps)} and PC problems back to {Date(pc)}");
        return Lang.T($"Read from Windows' records back to {reach.From:d MMM yyyy}");
    }

    // ── Against the period before (P11) ─────────────────────────────────

    /// <summary>Beside the dates: "**6 problems**, against 1 in the 30 days before"; empty where there's nothing to compare with.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodLine))]
    private string _compareText = "";

    /// <summary>The one line beside the dates.</summary>
    public string PeriodLine => RecordsText.Length > 0 ? RecordsText : CompareText;

    private async Task<string> CompareAsync(List<CrashRow> rows)
    {
        if (Unit is not (ReportRange.Day or ReportRange.Week or ReportRange.Month) || Reach is not { } reach) return "";
        var (from, to) = Bounds;
        var before = from - (to - from);
        // Before the records start nothing was read: "against none" would be made up.
        if (before < reach.From) return "";
        int now = rows.Count(r => !settings.Current.IsCrashMuted(r.Event.AppExe));
        return await reports.CrashCountAsync(before, from) is int then ? CompareLine(Unit, now, then, IncludesToday) : "";
    }

    /// <summary>How this period's problems compare with the one before, the count to the front; empty when neither had any.</summary>
    internal static string CompareLine(ReportRange unit, int now, int before, bool current)
    {
        if (now == 0 && before == 0) return "";
        string against = before == 0 ? Lang.T("none") : before.ToString("N0");
        if (unit == ReportRange.Day)
            return current
                ? now == 0 ? Lang.T($"**No problems** today, against {against} yesterday") : now == 1 ? Lang.T($"**1 problem** today, against {against} yesterday") : Lang.T($"**{now} problems** today, against {against} yesterday")
                : now == 0 ? Lang.T($"**No problems**, against {against} the day before") : now == 1 ? Lang.T($"**1 problem**, against {against} the day before") : Lang.T($"**{now} problems**, against {against} the day before");
        if (unit == ReportRange.Week)
            return now == 0 ? Lang.T($"**No problems**, against {against} in the 7 days before") : now == 1 ? Lang.T($"**1 problem**, against {against} in the 7 days before")
                : Lang.T($"**{now} problems**, against {against} in the 7 days before");
        return now == 0 ? Lang.T($"**No problems**, against {against} in the 30 days before") : now == 1 ? Lang.T($"**1 problem**, against {against} in the 30 days before")
            : Lang.T($"**{now} problems**, against {against} in the 30 days before");
    }

    // ── Shared with Changes ─────────────────────────────────────────────

    /// <summary>The period both tabs show, for Changes.</summary>
    internal (DateTime From, DateTime To) ShownPeriod => Bounds;

    /// <summary>The period as it reads after a statement, for Changes ("today", "in the last 30 days").</summary>
    internal string ShownWords => When;

    /// <summary>A link to a day outside the period: the last 12 months where that holds it, else from that day to today.</summary>
    public void WidenTo(DateTime day)
    {
        var (from, to) = Bounds;
        if (day >= from && day < to) return;
        if (day >= ReportBuilder.Bounds(ReportRange.Year, DateTime.Today).From)
        {
            // Both at once: one load for the pair, not one for the old period's new end.
            _setting = true;
            try { Anchor = DateTime.Today; }
            finally { _setting = false; }
            Unit = ReportRange.Year;
            return;
        }
        CustomFrom = day.Date;
        CustomTo = DateTime.Today.AddDays(1);
        Unit = ReportRange.Custom;
    }
}
