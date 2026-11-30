using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;

namespace Rigsight.Models;

/// <summary>
/// The order of a live list, which changes only when a row really passes another (1.24): it has to lead the row above it
/// by a margin, for two refreshes in a row. Two apps swapping by a few megabytes every second stay where they are.
/// A row that just came goes where its figure puts it.
/// </summary>
/// <param name="value">The figure the list goes by, biggest first.</param>
/// <param name="margin">How far it has to lead, as a share of the other's figure (0.1: a tenth more).</param>
/// <param name="least">And at least this much, in the figure's own unit.</param>
public sealed class HeldOrder<T>(Func<T, double> value, double margin = 0.1, double least = 0) where T : class
{
    /// <summary>How many refreshes in a row a row has to lead before it moves.</summary>
    public const int Refreshes = 2;

    private sealed class Lead { public int Count; }

    private List<T> _order = [];
    private ConditionalWeakTable<T, Lead> _leads = [];

    /// <summary>Smallest first.</summary>
    public bool Ascending { get; init; }

    /// <summary>The order as it stands.</summary>
    public IReadOnlyList<T> Order => _order;

    private bool Beats(T x, T y)
    {
        double a = value(x), b = value(y);
        return Ascending ? a < b * (1 - margin) - least : a > b * (1 + margin) + least;
    }

    /// <summary>The row at <paramref name="i"/> goes up past every row it leads.</summary>
    private void MoveUp(List<T> order, int i)
    {
        var row = order[i];
        int at = i;
        while (at > 0 && Beats(row, order[at - 1])) at--;
        if (at == i) return;
        order.RemoveAt(i);
        order.Insert(at, row);
    }

    /// <summary>Takes <paramref name="order"/> as it is given: the column was changed, or the page opened.</summary>
    public IReadOnlyList<T> Set(IEnumerable<T> order)
    {
        _order = [.. order];
        _leads = [];
        return _order;
    }

    /// <summary>
    /// The order for the rows there are now: those gone are out, those new go where their figure puts them, and one that
    /// has led the row above it for <see cref="Refreshes"/> refreshes moves up past every row it leads.
    /// </summary>
    public IReadOnlyList<T> Next(IReadOnlyCollection<T> rows)
    {
        var here = new HashSet<T>(rows);
        var order = _order.Where(here.Contains).ToList();
        // Where they would all stand if each moved at once, and so which of them passed another: those have led one refresh more.
        var would = new List<T>(order);
        for (int i = 1; i < would.Count; i++) MoveUp(would, i);
        var place = new Dictionary<T, int>(would.Count);
        for (int i = 0; i < would.Count; i++) place[would[i]] = i;
        int lowest = -1;
        foreach (var row in order)
        {
            int at = place[row];
            if (lowest > at) _leads.GetOrCreateValue(row).Count++;
            else if (_leads.TryGetValue(row, out var was)) was.Count = 0;
            lowest = Math.Max(lowest, at);
        }
        for (int i = 1; i < order.Count; i++)
        {
            if (!_leads.TryGetValue(order[i], out var lead) || lead.Count < Refreshes) continue;
            lead.Count = 0;
            MoveUp(order, i);
        }
        var known = new HashSet<T>(order);
        foreach (var row in rows)
        {
            if (!known.Add(row)) continue;
            double v = value(row);
            int at = order.FindIndex(o => Ascending ? value(o) > v : value(o) < v);
            order.Insert(at < 0 ? order.Count : at, row);
        }
        return _order = order;
    }
}

/// <summary>Puts a list on screen into an order with as few moves as it takes, so the rows that stay keep their place (and what's open in them).</summary>
public static class ListSync
{
    /// <summary>
    /// Makes <paramref name="shown"/> hold <paramref name="wanted"/> in its order; false when it already did.
    /// <paramref name="before"/> is called once, just before the first change.
    /// </summary>
    public static bool To<T>(ObservableCollection<T> shown, IReadOnlyList<T> wanted, Action? before = null) where T : class
    {
        if (shown.SequenceEqual(wanted)) return false;
        before?.Invoke();
        var keep = new HashSet<T>(wanted);
        for (int i = shown.Count - 1; i >= 0; i--)
            if (!keep.Contains(shown[i])) shown.RemoveAt(i);
        var place = new Dictionary<T, int>(wanted.Count);
        for (int i = 0; i < wanted.Count; i++) place[wanted[i]] = i;
        var there = new HashSet<T>(shown);
        for (int i = 0; i < wanted.Count; i++)
        {
            var row = wanted[i];
            if (i < shown.Count && ReferenceEquals(shown[i], row)) continue;
            if (there.Add(row))
            {
                shown.Insert(i, row);
                continue;
            }
            // The row here fell and the rest only closed up over it: that one row moves down, not each of the rest up one.
            while (i + 1 < shown.Count && ReferenceEquals(shown[i + 1], row) && place[shown[i]] is var to && to > i)
                shown.Move(i, Math.Min(to, shown.Count - 1));
            if (ReferenceEquals(shown[i], row)) continue;
            int at = i;
            while (!ReferenceEquals(shown[at], row)) at++;
            shown.Move(at, i);
        }
        return true;
    }
}
