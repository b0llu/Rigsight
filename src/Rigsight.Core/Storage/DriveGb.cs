namespace Rigsight.Core.Storage;

/// <summary>
/// The "GB" a drive's own lifetime counts come in (its data read and written, now and in the history) is 1,024³ bytes, not
/// 1,000³ (2026-12-13): the library divides a count in sectors by 1,024s, and drives that keep the count in GB themselves
/// mean the same. Measured day by day against RigSight's own record: a Samsung 980 (NVMe) at 1.07 GB to each of its, and a
/// Kingston A400 (SATA) up to 1.073, more than a GB of 1,000s could hold. Shown as they were, every drive read about 7% low.
/// </summary>
public static class DriveGb
{
    public const double Bytes = 1024.0 * 1024 * 1024;

    /// <summary>An amount in a drive's own GB as RigSight writes every other size ("30.3 TB").</summary>
    public static string Text(double gb) => Units.DiskBytes(gb * Bytes);
}
