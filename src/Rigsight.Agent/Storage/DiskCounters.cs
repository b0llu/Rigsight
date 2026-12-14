using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Rigsight.Agent.Storage;

/// <summary>
/// Windows' own count of the bytes each physical drive has read and written since it started (IOCTL_DISK_PERFORMANCE,
/// what Task Manager's disk graph reads), which doesn't depend on the disk trace: the sign that the drives were busy
/// while the trace said nothing (see <see cref="Network.TraceWatch"/>). The drive is opened with no read or write
/// access, which needs no admin rights and doesn't wake a sleeping hard drive.
/// </summary>
internal static class DiskCounters
{
    /// <summary>Bytes read and written by these drives together since Windows started; null when none could be read.</summary>
    public static long? TotalBytes(IEnumerable<int> disks)
    {
        long total = 0;
        bool any = false;
        foreach (var (read, write) in Each(disks).Values)
        {
            total += read + write;
            any = true;
        }
        return any ? total : null;
    }

    /// <summary>Each drive's bytes read and written since Windows started, by its number; one that can't be read is left out.</summary>
    public static Dictionary<int, (long Read, long Write)> Each(IEnumerable<int> disks)
    {
        var each = new Dictionary<int, (long, long)>();
        var buffer = new byte[88]; // DISK_PERFORMANCE
        foreach (int disk in disks)
        {
            try
            {
                using var handle = CreateFile($@"\\.\PhysicalDrive{disk}", 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                if (handle.IsInvalid || !DeviceIoControl(handle, IoctlDiskPerformance, IntPtr.Zero, 0, buffer, buffer.Length, out int got, IntPtr.Zero) || got < 16)
                    continue;
                each[disk] = (BitConverter.ToInt64(buffer, 0), BitConverter.ToInt64(buffer, 8)); // BytesRead, BytesWritten
            }
            catch
            {
                // A drive that was just unplugged: the others still count.
            }
        }
        return each;
    }

    /// <summary>
    /// How many reads and writes each drive has answered since Windows started and how long they took in all, by its number
    /// (the same counters, see <see cref="DriveAnswers"/>); one that can't be read is left out.
    /// </summary>
    public static Dictionary<int, DriveTimes> Times(IEnumerable<int> disks)
    {
        var each = new Dictionary<int, DriveTimes>();
        var buffer = new byte[88]; // DISK_PERFORMANCE: bytes read and written, then the times (read, write, idle), then the counts
        foreach (int disk in disks)
        {
            try
            {
                using var handle = CreateFile($@"\\.\PhysicalDrive{disk}", 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                if (handle.IsInvalid || !DeviceIoControl(handle, IoctlDiskPerformance, IntPtr.Zero, 0, buffer, buffer.Length, out int got, IntPtr.Zero) || got < 48)
                    continue;
                each[disk] = new DriveTimes(BitConverter.ToUInt32(buffer, 40), BitConverter.ToUInt32(buffer, 44), BitConverter.ToInt64(buffer, 16), BitConverter.ToInt64(buffer, 24));
            }
            catch
            {
                // A drive that was just unplugged: the others still count.
            }
        }
        return each;
    }

    /// <summary>
    /// The drives Windows has, asked of Windows itself: for when the sensor library gives none (it can't open a drive without
    /// admin rights). Their letters from the volumes on them; each opened with no read or write access, as the counts are.
    /// </summary>
    public static List<PhysicalDisk> Find()
    {
        var letters = new Dictionary<int, SortedSet<char>>();
        var buffer = new byte[1024];
        for (char letter = 'A'; letter <= 'Z'; letter++)
        {
            if (GetDriveType($@"{letter}:\") is not (FixedDrive or RemovableDrive)) continue;
            using var volume = CreateFile($@"\\.\{letter}:", 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            // VOLUME_DISK_EXTENTS: the count, then from 8 each extent (24 bytes) with its disk's number first.
            if (volume.IsInvalid || !DeviceIoControl(volume, IoctlVolumeExtents, IntPtr.Zero, 0, buffer, buffer.Length, out int got, IntPtr.Zero) || got < 12) continue;
            for (int i = 0; i < BitConverter.ToInt32(buffer, 0) && 8 + 24 * i + 4 <= got; i++)
            {
                int disk = BitConverter.ToInt32(buffer, 8 + 24 * i);
                if (!letters.TryGetValue(disk, out var on)) letters[disk] = on = [];
                on.Add(letter);
            }
        }
        var list = new List<PhysicalDisk>();
        for (int disk = 0; disk < MostDisks; disk++)
        {
            using var handle = CreateFile($@"\\.\PhysicalDrive{disk}", 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (handle.IsInvalid) continue;
            string model = "", serial = "";
            ulong size = 0;
            // STORAGE_DEVICE_DESCRIPTOR: the model's place at 16, the serial number's at 24. The query of it is 12 zeros.
            var query = Marshal.AllocHGlobal(12);
            try
            {
                for (int i = 0; i < 12; i++) Marshal.WriteByte(query, i, 0);
                if (DeviceIoControl(handle, IoctlStorageQuery, query, 12, buffer, buffer.Length, out int got, IntPtr.Zero) && got >= 28)
                    (model, serial) = (Text(BitConverter.ToInt32(buffer, 16), got), Text(BitConverter.ToInt32(buffer, 24), got));
            }
            finally { Marshal.FreeHGlobal(query); }
            if (DeviceIoControl(handle, IoctlDiskGeometry, IntPtr.Zero, 0, buffer, buffer.Length, out int g, IntPtr.Zero) && g >= 32) size = BitConverter.ToUInt64(buffer, 24);
            if (model.Length == 0 && size == 0) continue; // an empty card reader's slot
            if (model.Length == 0) model = $"Drive {disk}";
            list.Add(new PhysicalDisk(disk, Core.Storage.DriveKey.Of(model, serial, size), model, [.. letters.GetValueOrDefault(disk)?.Select(l => $"{l}:") ?? []]));
        }
        return list;

        string Text(int at, int length)
        {
            if (at <= 0 || at >= length) return "";
            int end = Array.IndexOf(buffer, (byte)0, at, length - at);
            return Core.Log.Printable(System.Text.Encoding.ASCII.GetString(buffer, at, (end < 0 ? length : end) - at)).Trim();
        }
    }

    private const int MostDisks = 32;
    private const uint RemovableDrive = 2, FixedDrive = 3;
    private const uint IoctlDiskPerformance = 0x70020, IoctlVolumeExtents = 0x560000, IoctlStorageQuery = 0x2D1400, IoctlDiskGeometry = 0x700A0, FileShareReadWrite = 3, OpenExisting = 3;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetDriveType(string root);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);
}
