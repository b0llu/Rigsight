namespace Rigsight.Core.Storage;

/// <summary>A drive the agent has recorded, as it last saw it: its key (<see cref="DriveKey"/>), its letters ("CD") and its model.</summary>
public sealed record DriveSeen(string Key, string Letters, string Model);

/// <summary>
/// Which recorded drive one in the PC is. Its key comes with its health reading, and without admin rights there is none:
/// the drive is then known by its model and letters, as they were when the agent recorded it.
/// </summary>
public static class SeenDrives
{
    /// <summary>
    /// The keys a drive's records are under: its own, or with none every recorded one of the same model that held one of
    /// its letters (an NVMe drive can have two, Windows' serial for it and its own). None for a drive that was never recorded.
    /// </summary>
    public static IReadOnlyList<string> KeysOf(string? own, string? model, IEnumerable<char> letters, IEnumerable<DriveSeen> seen)
    {
        if (own is not null) return [own];
        if (string.IsNullOrWhiteSpace(model)) return [];
        var mine = letters.Select(char.ToUpperInvariant).ToHashSet();
        return [.. seen.Where(s => string.Equals(s.Model.Trim(), model.Trim(), StringComparison.OrdinalIgnoreCase)
            && s.Letters.Any(l => mine.Contains(char.ToUpperInvariant(l)))).Select(s => s.Key)];
    }
}
