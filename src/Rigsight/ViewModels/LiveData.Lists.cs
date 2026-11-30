using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Rigsight.Controls;
using Rigsight.Core;
using Rigsight.Core.Protocol;
using Rigsight.Models;

namespace Rigsight.ViewModels;

// The three live lists (1.24: All sensors, Processes, Memory): an order that only moves when a row really passes another,
// what isn't read and why, and that nothing has come since the agent went.
public sealed partial class LiveData
{
    // ── The Memory page's list ──

    private readonly HeldOrder<ProcRow> _procOrder = new(p => p.MemMB, 0.1, 20);

    /// <summary>The Memory page's list is about to change (its rows slide to their new places).</summary>
    public event Action? ProcsMoving;

    /// <summary>The list as the search, the switch and the filter leave it, in the order it stands in.</summary>
    private void ShowProcs() => ListSync.To(ProcsView, [.. _procOrder.Order.Where(Listed)], () => ProcsMoving?.Invoke());

    /// <summary>The Memory page came on screen: the order is taken afresh, biggest first.</summary>
    public void SortProcs()
    {
        _procOrder.Set(Procs.OrderByDescending(p => p.MemMB));
        ShowProcs();
    }

    // ── Nothing has come since the agent went ──

    private DateTime? _procsAt;

    /// <summary>The agent has gone and the lists show what it last said; off again with its next word.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StoppedText))]
    private bool _stopped;

    /// <summary>"Not updating since 9:41 PM", beside a live list's title; nothing while it is updating.</summary>
    public string? StoppedText => Stopped && _procsAt is { } at
        ? Lang.T($"Not updating since {at.ToString(TimeText.Fit("h:mm tt"), CultureInfo.CurrentCulture)}") : null;

    private void ProcsCame()
    {
        _procsAt = DateTime.Now;
        Stopped = false;
    }

    private void ReadingsStopped()
    {
        Stopped = _procsAt is not null || _flat.Count > 0;
        foreach (var item in _flat) item.IsStopped = true;
    }

    private void ReadingsCame()
    {
        Stopped = false;
        if (_flat.Count > 0 && _flat[0].IsStopped)
            foreach (var item in _flat) item.IsStopped = false;
        CountUnread();
    }

    // ── All sensors: what isn't read, and why ──

    /// <summary>What the agent leaves out on purpose or can't read through the driver, as it last said.</summary>
    public SensorStatus? SensorStatus { get; private set; }

    internal void TakeSensorStatus(SensorStatus? status)
    {
        SensorStatus = status;
        OnPropertyChanged(nameof(SensorStatus));
        CountUnread();
    }

    /// <summary>The one reason that stands between RigSight and the readings that need the driver; none when nothing does.</summary>
    internal UnreadReason Unread => AgentWithoutAdmin ? UnreadReason.Admin
        : StandardAccount ? UnreadReason.Account
        : SensorStatus?.Driver is { Length: > 0 } ? UnreadReason.Driver
        : UnreadReason.None;

    // A couple of readings in: before that every sensor has no value yet.
    private const int UnreadAfter = 2;

    private void CountUnread()
    {
        if (_ticksSinceBuild < UnreadAfter) return;
        var why = Unread;
        bool rows = false;
        foreach (var node in Hardware) rows |= node.CountUnread(why, SensorStatus?.Driver);
        bool board = Hardware.Any(n => n.Badge == "BOARD" && n.Sensors.Count > 0);
        var missing = board ? null : MissingBoard.For(why, SensorStatus);
        if (!Equals(missing, _missingBoard))
        {
            _missingBoard = missing;
            rows = true;
        }
        if (rows) RebuildRows();
    }

    private MissingBoard? _missingBoard;

    // ── All sensors: "Right now" beside the list, rows that keep their place until one really passes another ──

    /// <summary>The pane's rows are about to change places.</summary>
    public event Action? GlanceMoving;

    private readonly HeldOrder<SensorItem> _warmOrder, _hardOrder = new(s => s.Value ?? 0, 0.02, 0.5), _fanOrder = new(s => s.Value ?? 0, 0.02, 40), _powerOrder = new(s => s.Value ?? 0, 0.02, 0.5);
    private readonly Dictionary<SensorItem, (double Share, string Note)> _warm = [];

    /// <summary>The four parts of the pane, from what each is now (the first time in strict order).</summary>
    private static IReadOnlyList<SensorItem> Placed(HeldOrder<SensorItem> order, List<SensorItem> strict) => order.Order.Count == 0 ? order.Set(strict) : order.Next(strict);

    /// <summary>Rows kept with their sensor, given what they now show, and moved to their places.</summary>
    private void FillGlance(System.Collections.ObjectModel.ObservableCollection<GlanceRow> rows, IReadOnlyList<SensorItem> sensors, Func<SensorItem, (double? Bar, string Note)> of)
    {
        var wanted = new List<GlanceRow>(sensors.Count);
        foreach (var sensor in sensors)
        {
            var row = rows.FirstOrDefault(r => r.Sensor == sensor) ?? new GlanceRow { Sensor = sensor };
            var (bar, note) = of(sensor);
            row.Bar = Math.Clamp(bar ?? 0, 0, 1);
            row.HasBar = bar is not null;
            row.Note = note;
            wanted.Add(row);
        }
        ListSync.To(rows, wanted, () => GlanceMoving?.Invoke());
    }
}

/// <summary>Why readings that go through the sensor driver aren't there.</summary>
public enum UnreadReason { None, Admin, Account, Driver }

/// <summary>
/// All sensors' last card where no motherboard readings come at all: what is missing, why, and the one thing to do about
/// it. Without it they were missing without a word (the user check, 2026-11-28).
/// </summary>
public sealed record MissingBoard(string Name, string Why, string? Action, UnreadReason Reason)
{
    internal static MissingBoard? For(UnreadReason why, SensorStatus? status)
    {
        string name = Lang.T("Motherboard");
        if (status?.Paused.FirstOrDefault(p => p.Part == "Motherboard") is { } paused)
            return new(name, Lang.T($"Left to {string.Join(", ", paused.Because)}, already reading it."), Lang.T("Sensor settings"), UnreadReason.Driver);
        if (status is { SafeMode: true } or { StoppedForMemory: true })
            return new(name, Lang.T("Skipped after a problem reading it."), Lang.T("Sensor settings"), UnreadReason.Driver);
        return why switch
        {
            UnreadReason.Admin => new(name, Lang.T("Not read without admin rights."), Lang.T("Restart with admin"), why),
            UnreadReason.Account => new(name, Lang.T("Its sensors need admin rights."), null, why),
            UnreadReason.Driver => new(name, Lang.T("Its sensors need the sensor driver."), Lang.T("Sensor settings"), why),
            _ => null,
        };
    }
}
