using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Slow;
using Rigsight.Models;
using Rigsight.Services;

namespace Rigsight.ViewModels;

public sealed partial class TimelineEntry
{
    /// <summary>A time the PC was slow: the whole line opens what was going on.</summary>
    public SlowMoment? Slow { get; init; }
    public bool IsSlow => Slow is not null;
}

/// <summary>A time of day in Look up a time's list.</summary>
public sealed record LookTime(int Minute)
{
    public string Label => TimeText.Time(DateTime.Today.AddMinutes(Minute));
    public override string ToString() => Label;
}

// Slow moments (R8, approved mock-up 2026-12-14): lines on the Timeline, each opening a page in place of the list, and
// Look up a time, the same page for a time someone remembers, found or not.
public sealed partial class TimelineViewModel
{
    /// <summary>The filter that lists only slow moments. Always there once RigSight checks for them: with none it says so, and leads to Look up a time.</summary>
    internal const string SlowKey = "slow";

    /// <summary>A slow moment: a stopwatch, lime.</summary>
    private const string SlowIcon = "";

    /// <summary>A day with this many folds them into one line; fewer are each worth their own.</summary>
    internal const int SlowFold = 4;

    /// <summary>The times to pick from are this many minutes apart.</summary>
    private const int LookStep = 5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListShown), nameof(IsSlowShown), nameof(IsDriverShown), nameof(IsEveryDriverShown))]
    private SlowPage? _slowPage;

    /// <summary>Look up a time is open: the day and the time to pick, over what was found there.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListShown), nameof(IsSlowShown), nameof(IsDriverShown), nameof(IsEveryDriverShown))]
    [NotifyPropertyChangedFor(nameof(SlowBackText))]
    private bool _isLooking;

    public bool IsSlowShown => Opened is null && (SlowPage is not null || IsLooking);

    /// <summary>Raised when the page opens or shows another moment, to scroll it to the top.</summary>
    public event Action? SlowOpened;

    /// <summary>Asked for while another is still being read: only the last one shows.</summary>
    private int _slowAsked;

    [RelayCommand]
    private Task OpenSlow(TimelineEntry entry) => entry.Slow is { } slow ? ShowSlowAsync(slow, fromLook: false) : Task.CompletedTask;

    private async Task ShowSlowAsync(SlowMoment slow, bool fromLook)
    {
        int asked = ++_slowAsked;
        if (await reports.SlowCaseAsync(slow, _data?.Slow ?? []) is not { } page || asked != _slowAsked) return;
        _fromLook = fromLook;
        IsLooking = false;
        SlowPage = page;
        OnPropertyChanged(nameof(SlowBackText));
        SlowOpened?.Invoke();
    }

    // A moment opened from Look up a time goes back to it.
    private bool _fromLook;

    /// <summary>What Back goes to: the list, or the time looked up before.</summary>
    public string SlowBackText => _fromLook && !IsLooking ? Lang.T("Look up a time") : Lang.T("Timeline");

    [RelayCommand]
    private async Task SlowBack()
    {
        if (_fromLook && !IsLooking)
        {
            _fromLook = false;
            IsLooking = true;
            await LookAsync();
            return;
        }
        CloseSlow();
    }

    /// <summary>Back to the list from a slow moment or a time looked up (also the sidebar's Timeline).</summary>
    [RelayCommand]
    private void CloseSlow()
    {
        _slowAsked++;
        _fromLook = false;
        IsLooking = false;
        SlowPage = null;
    }

    /// <summary>Opens the list on slow moments alone (Home's line about them).</summary>
    public async Task ShowSlowMomentsAsync()
    {
        Opened = null;
        CloseDrivers();
        CloseSlow();
        await LoadAsync();
        if (Filters.FirstOrDefault(f => f.Key == SlowKey) is { } slow) Filter = slow;
    }

    // ── Look up a time ──

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LookDayText), nameof(CanLookNext), nameof(CanLookPrevious))]
    private DateTime _lookDay = DateTime.Today;

    [ObservableProperty] private List<LookTime> _lookTimes = [];
    [ObservableProperty] private LookTime? _lookAt;
    private bool _settingLook;

    public string LookDayText => LookDay == DateTime.Today ? Lang.T("Today") : LookDay == DateTime.Today.AddDays(-1) ? Lang.T("Yesterday")
        : TimeText.At(LookDay, LookDay.Year == DateTime.Today.Year ? "ddd d MMM" : "ddd d MMM yyyy");

    public bool CanLookNext => LookDay < DateTime.Today;
    public bool CanLookPrevious => Since is not { } since || LookDay > since.Date;

    /// <summary>The page's button, and the link under an empty list of slow moments: opens on half an hour ago.</summary>
    [RelayCommand]
    private async Task LookUp()
    {
        var at = DateTime.Now.AddMinutes(-30);
        _settingLook = true;
        LookDay = at.Date;
        FillTimes(at.Hour * 60 + at.Minute);
        _settingLook = false;
        _fromLook = false;
        IsLooking = true;
        await LookAsync();
    }

    [RelayCommand]
    private void LookPrevious() { if (CanLookPrevious) LookDay = LookDay.AddDays(-1); }

    [RelayCommand]
    private void LookNext() { if (CanLookNext) LookDay = LookDay.AddDays(1); }

    partial void OnLookDayChanged(DateTime value)
    {
        if (_settingLook) return;
        _settingLook = true;
        FillTimes(LookAt?.Minute ?? 12 * 60);
        _settingLook = false;
        _ = LookAsync();
    }

    partial void OnLookAtChanged(LookTime? value)
    {
        if (!_settingLook && value is not null) _ = LookAsync();
    }

    /// <summary>The day's times (today's up to now), the one nearest <paramref name="minute"/> picked.</summary>
    private void FillTimes(int minute)
    {
        int last = LookDay == DateTime.Today ? (int)DateTime.Now.TimeOfDay.TotalMinutes : 24 * 60 - 1;
        LookTimes = [.. Enumerable.Range(0, last / LookStep + 1).Select(i => new LookTime(i * LookStep))];
        LookAt = LookTimes[Math.Clamp(minute / LookStep, 0, LookTimes.Count - 1)];
    }

    private async Task LookAsync()
    {
        if (LookAt is not { } at) return;
        int asked = ++_slowAsked;
        if (await reports.LookUpAsync(LookDay.AddMinutes(at.Minute), _data?.Slow ?? []) is not { } page || asked != _slowAsked || !IsLooking) return;
        SlowPage = page;
        SlowOpened?.Invoke();
    }

    /// <summary>The moment a time looked up found, opened.</summary>
    [RelayCommand]
    private Task OpenFound() => SlowPage is { CanOpenMoment: true, Case.Moment: { } slow } ? ShowSlowAsync(slow, fromLook: true) : Task.CompletedTask;

    /// <summary>What "Open Memory" and the like do is the block's own; this is the marks' line for a moment.</summary>
    private static TimelineEntry SlowEntry(TimelineMark m, string when) =>
        new() { TimeText = when, Icon = SlowIcon, IconBrush = TimelineKinds.Slow, Title = m.Text, Detail = m.Detail, Slow = m.Slow };

    // ── With none to list ──

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasEmptyNote))] private string _emptyNote = "";
    public bool HasEmptyNote => EmptyNote.Length > 0;

    /// <summary>How long RigSight was checking in the period while the PC was used, under "No slow moments"; nothing for under an hour.</summary>
    private string CheckedNote()
    {
        if (_data is not { SlowSince: { } since } data) return "";
        var (from, to) = _bounds ?? (since, DateTime.MaxValue);
        double hours = data.SlowUse.Where(d => d.Day >= from.Date && d.Day < to).Sum(d => d.ActiveSec) / 3600;
        return hours < 1 ? "" : hours < 1.5 ? Lang.T("RigSight was checking for 1 hour while you used the PC.")
            : Lang.T($"RigSight was checking for {Math.Round(hours):N0} hours while you used the PC.");
    }
}
