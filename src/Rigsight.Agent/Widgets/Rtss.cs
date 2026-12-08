using System.Buffers.Binary;
using System.Diagnostics;
using System.Drawing;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Rigsight.Core;

namespace Rigsight.Agent.Widgets;

/// <summary>
/// Talks to RivaTuner Statistics Server (RTSS) through its documented shared memory. RTSS draws
/// text that other programs hand it inside games (the way HWiNFO and AIDA64 show in-game), so the
/// overlay also works in exclusive fullscreen. Rigsight itself never touches the game.
/// </summary>
internal static unsafe class Rtss
{
    private const string MapName = "RTSSSharedMemoryV2";
    /// <summary>The overlay's OSD slot.</summary>
    public const string Owner = "Rigsight";

    /// <summary>In-game notices (a temperature alert during an exclusive-fullscreen game): a slot of their own, placed apart from the overlay.</summary>
    public const string NoticeOwner = "Rigsight notice";
    private const uint Signature = 0x52545353; // "RTSS"

    // Header layout (RTSSSharedMemory.h): signature, version, app entry size/offset/count,
    // OSD entry size/offset/count, OSD frame counter, busy flag (2.14+).
    private const int VersionAt = 4, AppEntrySizeAt = 8, AppArrOffsetAt = 12, AppArrSizeAt = 16;
    private const int OsdEntrySizeAt = 20, OsdArrOffsetAt = 24, OsdArrSizeAt = 28, OsdFrameAt = 32, BusyAt = 36;

    // OSD entry layout: szOSD[256], szOSDOwner[256], szOSDEx[4096] (2.7+).
    private const int OsdTextAt = 0, OsdOwnerAt = 256, OsdTextExAt = 512, OsdTextExSize = 4096;

    private delegate bool MemoryAction(byte* memory);

    private static bool _loggedError;

    /// <summary>RTSS.exe if RivaTuner is installed, else null (see <see cref="RtssSetup.Find()"/>).</summary>
    public static string? FindExe() => RtssSetup.Find();

    /// <summary>RivaTuner's process is there: once found, asked of that process (no search of every process each time).</summary>
    public static bool IsRunning()
    {
        // Not known to run and no shared memory at all: it isn't running, said without a search of every process (the
        // watch asks every few seconds all day, RivaTuner installed or not). The memory alone doesn't say it runs (a hooked
        // game keeps it alive), so when it's there the process is still looked for.
        lock (Gate) return _process is null && _view is null && !MemoryExists() ? false : StillRunning();
    }

    private static bool MemoryExists()
    {
        try
        {
            using var map = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.Read);
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return true; } // there, just not ours to open
    }

    /// <summary>Shows <paramref name="text"/> in games (RTSS's own tags allowed). Returns false if RTSS isn't running.</summary>
    /// <param name="graph">
    /// An embedded object the text points at (&lt;OBJ=00000000&gt;, see <see cref="FrameTimeGraph"/>), written at the start of
    /// the slot's object buffer; null leaves none there.
    /// </param>
    public static bool Show(string text, string owner = Owner, byte[]? graph = null) => Use(memory => WriteEntry(memory, text, owner, graph));

    /// <summary>
    /// Removes Rigsight's text (of that slot) from games. False only when it's still there: RivaTuner's memory stayed busy
    /// (another on-screen tool writing), so the caller tries again. With RivaTuner gone there's nothing left to clear.
    /// </summary>
    public static bool Clear(string owner = Owner) => Use(memory => WriteEntry(memory, null, owner)) || !IsLive();

    /// <summary>Whether RTSS is drawing inside this process (so our own window isn't needed there).</summary>
    /// <summary>RivaTuner is running (its shared memory is live): cheaper than looking for the process.</summary>
    public static bool IsLive() => Use(_ => true);

    // The app entry's render resolution (dwResolutionX/Y, 2.13+): found at this place by measuring (1024 × 768 for
    // DesktopOverlayHost64, RTSS 7.3.5, memory version 2.21).
    private const int ResolutionAt = 9224;

    /// <summary>The size the game RivaTuner is in renders at (the overlay's pixels), or null when it doesn't say.</summary>
    public static Size? Resolution(int pid)
    {
        Size? size = null;
        if (pid <= 0) return null;
        Use(memory =>
        {
            if (U(memory, VersionAt) < 0x0002000D) return false;
            uint entrySize = U(memory, AppEntrySizeAt), offset = U(memory, AppArrOffsetAt), count = U(memory, AppArrSizeAt);
            if (!Fits(offset, count, entrySize, ResolutionAt + 8)) return false;
            for (uint i = 0; i < count; i++)
            {
                byte* entry = memory + offset + i * entrySize;
                if (*(int*)entry != pid) continue;
                uint w = U(entry, ResolutionAt), h = U(entry, ResolutionAt + 4);
                if (w is >= 320 and <= 16384 && h is >= 200 and <= 16384) size = new Size((int)w, (int)h);
                return true;
            }
            return false;
        });
        return size;
    }

    public static bool IsHooked(int pid) => pid > 0 && Use(memory =>
    {
        uint size = U(memory, AppEntrySizeAt), offset = U(memory, AppArrOffsetAt), count = U(memory, AppArrSizeAt);
        if (!Fits(offset, count, size, 4)) return false;
        for (uint i = 0; i < count; i++)
            if (*(int*)(memory + offset + i * size) == pid) return true;
        return false;
    });

    // App entry fields (RTSSSharedMemory.h): framerate period start/end (ms) and frames in it, the last
    // frame time (µs), and a ring of the last 1,024 frame times (µs) that RTSS keeps for its graphs.
    private const int FrameTime0At = 268, FrameTime1At = 272, FramesAt = 276, FrameTimeAt = 280, FrameTimeBufAt = 924, FrameTimeBufLength = 1024;

    /// <summary>
    /// Frame rate, frame time and 1% low (over the last 1,024 frames) of a process RTSS is drawing in,
    /// or null when it isn't (not a game, or started before RTSS).
    /// </summary>
    private static readonly uint[] FrameTimes = new uint[FrameTimeBufLength];

    public static FrameStats? ReadFrameStats(int pid)
    {
        FrameStats? stats = null;
        if (pid <= 0) return null;
        Use(memory =>
        {
            uint size = U(memory, AppEntrySizeAt), offset = U(memory, AppArrOffsetAt), count = U(memory, AppArrSizeAt);
            if (!Fits(offset, count, size, FrameTimeBufAt + FrameTimeBufLength * 4)) return false;
            for (uint i = 0; i < count; i++)
            {
                byte* entry = memory + offset + i * size;
                if (*(int*)entry != pid) continue;
                uint t0 = U(entry, FrameTime0At), t1 = U(entry, FrameTime1At), frames = U(entry, FramesAt);
                if (t0 == 0 || t1 <= t0 || frames == 0) return false; // not rendering
                double fps = 1000.0 * frames / (t1 - t0);
                double frameTimeMs = U(entry, FrameTimeAt) / 1000.0;

                int n = 0;
                for (int k = 0; k < FrameTimeBufLength; k++)
                    if (U(entry, FrameTimeBufAt + 4 * k) is > 0 and var ft) FrameTimes[n++] = ft;
                double? low = null;
                if (n >= 100)
                {
                    // 1% low: the frame rate of the slowest 1% of recent frames.
                    Array.Sort(FrameTimes, 0, n);
                    low = 1_000_000.0 / FrameTimes[n - 1 - n / 100];
                }
                stats = new FrameStats(fps, frameTimeMs, low);
                return true;
            }
            return false;
        });
        return stats;
    }

    // Where RivaTuner writes its next frame time in that ring (dwStatFrameTimeBufPos, right after it): checked on this
    // PC, 2026-10-25, Risk of Rain 2 at 132 fps moved it 136 places in a second.
    private const int FrameTimePosAt = FrameTimeBufAt + FrameTimeBufLength * 4;

    /// <summary>
    /// The last <paramref name="seconds"/> of frame times (in ms, oldest first, at most <paramref name="max"/>) of a process
    /// RivaTuner draws in, for the overlay's frame time graph in our own window; null when it isn't. Only reads: the ring, its
    /// write position and <see cref="ReadNewFrames"/>' place in it stay as they were.
    /// </summary>
    // A copy of the ring to read from (under the lock), apart from ReadFrameStats' sorted one.
    private static readonly uint[] RingCopy = new uint[FrameTimeBufLength];

    public static float[]? ReadRecentFrameTimes(int pid, double seconds = 5, int max = 600)
    {
        float[]? times = null;
        if (pid <= 0) return null;
        Use(memory =>
        {
            uint size = U(memory, AppEntrySizeAt), offset = U(memory, AppArrOffsetAt), count = U(memory, AppArrSizeAt);
            if (!Fits(offset, count, size, FrameTimePosAt + 4)) return false;
            for (uint i = 0; i < count; i++)
            {
                byte* entry = memory + offset + i * size;
                if (*(int*)entry != pid) continue;
                uint t0 = U(entry, FrameTime0At), t1 = U(entry, FrameTime1At), frames = U(entry, FramesAt);
                if (t0 == 0 || t1 <= t0 || frames == 0) return false; // not rendering
                double fps = 1000.0 * frames / (t1 - t0);
                uint pos = U(entry, FrameTimePosAt) % FrameTimeBufLength;
                for (int k = 0; k < FrameTimeBufLength; k++) RingCopy[k] = U(entry, FrameTimeBufAt + 4 * k);
                times = RecentFrames(RingCopy, pos, fps, seconds, max);
                return true;
            }
            return false;
        });
        return times;
    }

    /// <summary>
    /// From a ring of frame times in µs whose next write goes at <paramref name="pos"/>: the newest ones covering
    /// <paramref name="seconds"/> at <paramref name="fps"/> (at most <paramref name="max"/>), in ms, oldest first. Empty
    /// places (a ring not yet full) are left out.
    /// </summary>
    internal static float[] RecentFrames(IReadOnlyList<uint> ring, uint pos, double fps, double seconds, int max)
    {
        int length = ring.Count;
        if (length == 0) return [];
        int n = Math.Clamp((int)Math.Round(fps * seconds), 2, Math.Min(max, length));
        var list = new List<float>(n);
        for (int k = n; k >= 1; k--)
            if (ring[(int)((pos + length - k) % length)] is > 0 and var us) list.Add(us / 1000f);
        return [.. list];
    }

    // OSD entry's object buffer (2.12+): BYTE buffer[262144] after szOSD, szOSDOwner and szOSDEx (RTSSSharedMemory.h).
    private const int OsdBufferAt = OsdTextExAt + OsdTextExSize, OsdBufferSize = 262144;

    /// <summary>RTSS_EMBEDDED_OBJECT_GRAPH with no samples: its header (signature, size, width, height, margin) and flags, min, max, count.</summary>
    internal const int GraphObjectSize = 36;

    private const uint GraphSignature = 0x47523030; // 'GR00'
    private const uint GraphFlagFrameTime = 4;      // RTSS_EMBEDDED_OBJECT_GRAPH_FLAG_FRAMETIME: RivaTuner fills it from the game's frames

    /// <summary>
    /// The frame time graph as RivaTuner's embedded object (RTSSSharedMemory.h, RTSS_EMBEDDED_OBJECT_GRAPH): <paramref name="width"/>
    /// × <paramref name="height"/> pixels, no margin, 0 to 50 ms (in µs), and no samples of ours: with the frame time flag
    /// RivaTuner draws it from its own record of each of the game's frames (as its SDK sample does).
    /// </summary>
    internal static byte[] FrameTimeGraph(int width, int height)
    {
        var bytes = new byte[GraphObjectSize];
        var span = bytes.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span[0..], GraphSignature);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], GraphObjectSize); // + 4 per sample: none
        BinaryPrimitives.WriteInt32LittleEndian(span[8..], width);
        BinaryPrimitives.WriteInt32LittleEndian(span[12..], height);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..], GraphFlagFrameTime);
        BinaryPrimitives.WriteSingleLittleEndian(span[24..], 0f);
        BinaryPrimitives.WriteSingleLittleEndian(span[28..], WidgetRenderer.FrameGraphTopMs * 1000f);
        BinaryPrimitives.WriteUInt32LittleEndian(span[32..], 0);
        return bytes;
    }

    /// <summary>RivaTuner's shared memory can hold an embedded object (2.12 and later, with entries big enough for it).</summary>
    public static bool CanEmbed() => Use(memory =>
        U(memory, VersionAt) >= 0x0002000C && U(memory, OsdEntrySizeAt) >= OsdBufferAt + GraphObjectSize);

    /// <summary>Where each game's frames were read up to, by process: its place in RivaTuner's ring and when.</summary>
    private static readonly Dictionary<int, (uint Pos, long At)> ReadUpTo = [];

    /// <summary>
    /// The frames <paramref name="pid"/> drew since this was last asked (their times in µs, oldest first, into
    /// <paramref name="into"/>), read from RivaTuner's ring of the last 1,024. Missed says frames went by that the ring
    /// no longer holds (asked too rarely for the frame rate, or the first ask): what came before them doesn't join up.
    /// False when RivaTuner doesn't measure the process.
    /// </summary>
    public static bool ReadNewFrames(int pid, List<uint> into, out bool missed)
    {
        bool ok = false, gap = true;
        into.Clear();
        if (pid <= 0) { missed = true; return false; }
        Use(memory =>
        {
            uint size = U(memory, AppEntrySizeAt), offset = U(memory, AppArrOffsetAt), count = U(memory, AppArrSizeAt);
            if (!Fits(offset, count, size, FrameTimePosAt + 4)) return false;
            for (uint i = 0; i < count; i++)
            {
                byte* entry = memory + offset + i * size;
                if (*(int*)entry != pid) continue;
                uint pos = U(entry, FrameTimePosAt) % FrameTimeBufLength;
                long now = Environment.TickCount64;
                uint t0 = U(entry, FrameTime0At), t1 = U(entry, FrameTime1At), frames = U(entry, FramesAt);
                double fps = t1 > t0 && frames > 0 ? 1000.0 * frames / (t1 - t0) : 0;
                if (ReadUpTo.TryGetValue(pid, out var last))
                {
                    uint n = (pos + FrameTimeBufLength - last.Pos) % FrameTimeBufLength;
                    // More frames than the ring holds may have gone by since: the ring has come round, and what's in it is
                    // only its last 1,024.
                    double expected = fps * (now - last.At) / 1000.0;
                    gap = expected > FrameTimeBufLength * 0.9;
                    if (gap) n = FrameTimeBufLength;
                    for (uint k = 0; k < n; k++)
                        if (U(entry, FrameTimeBufAt + 4 * (int)((pos + FrameTimeBufLength - n + k) % FrameTimeBufLength)) is > 0 and var ft) into.Add(ft);
                }
                ReadUpTo[pid] = (pos, now);
                ok = true;
                return true;
            }
            return false;
        });
        if (!ok) ReadUpTo.Remove(pid);
        if (ReadUpTo.Count > 32) foreach (var old in ReadUpTo.Keys.Where(k => k != pid).ToList()) ReadUpTo.Remove(old);
        missed = gap;
        return ok;
    }

    private static uint U(byte* memory, int at) => *(uint*)(memory + at);

    // The shared memory stays mapped between calls (it's used up to twice a second while the overlay is
    // up); when RTSS isn't running, opening it is retried at most every few seconds.
    private static readonly Lock Gate = new();
    private static MemoryMappedFile? _map;
    private static MemoryMappedViewAccessor? _view;
    private static byte* _memory;
    private static long _capacity;
    private static long _retryAfter;
    private const int RetryMs = 5000;

    private static bool Use(MemoryAction action)
    {
        lock (Gate)
        {
            try
            {
                if (_view is null && !Open()) return false;
                // "RTSS" while live; RTSS marks the memory 0xDEAD when it's closing. Ended any other way (it crashed, was
                // killed) it marks nothing, and the memory lives on for as long as anyone has it open: a hooked game,
                // and us. So RivaTuner itself must still be running, or its last words would be read as live for ever
                // (frozen frame rates, an overlay "shown" in a game where nothing draws it any more).
                if (U(_memory, 0) != Signature || U(_memory, VersionAt) < 0x00020000 || !StillRunning())
                {
                    Close();
                    _retryAfter = Environment.TickCount64 + RetryMs;
                    return false;
                }
                return action(_memory);
            }
            catch (Exception ex)
            {
                if (!_loggedError) Log.Error("rtss", ex);
                _loggedError = true;
                Close();
                _retryAfter = Environment.TickCount64 + RetryMs;
                return false;
            }
        }
    }

    private static Process? _process;

    /// <summary>RivaTuner's own process is still there (asked of the process once found: no search each time).</summary>
    private static bool StillRunning()
    {
        if (_process is { } known)
        {
            try
            {
                if (!known.HasExited) return true;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
            {
                return true; // it can't be asked (it runs with more rights than we do): its memory's own mark has to do
            }
            known.Dispose();
            _process = null;
        }
        var found = Process.GetProcessesByName("RTSS");
        foreach (var other in found.Skip(1)) other.Dispose();
        _process = found.FirstOrDefault();
        return _process is not null;
    }

    private static bool Open()
    {
        if (Environment.TickCount64 < _retryAfter) return false;
        try
        {
            _map = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.ReadWrite);
            _view = _map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.ReadWrite);
            byte* memory = null;
            _view.SafeMemoryMappedViewHandle.AcquirePointer(ref memory);
            _memory = memory + _view.PointerOffset;
            _capacity = _view.Capacity;
            return _capacity >= 64;
        }
        catch (FileNotFoundException)
        {
            Close(); // RTSS isn't running.
            _retryAfter = Environment.TickCount64 + RetryMs;
            return false;
        }
    }

    private static void Close()
    {
        if (_view is not null && _memory is not null) _view.SafeMemoryMappedViewHandle.ReleasePointer();
        _memory = null;
        _view?.Dispose();
        _map?.Dispose();
        _view = null;
        _map = null;
    }

    /// <summary>Lets go of RTSS's shared memory (when the agent exits).</summary>
    public static void Release()
    {
        lock (Gate) Close();
    }

    /// <summary>
    /// Whether an array of <paramref name="count"/> entries of <paramref name="size"/> bytes at <paramref name="offset"/>
    /// lies inside the shared memory, with at least <paramref name="needed"/> bytes per entry. Reading outside it
    /// would crash the agent (an access violation can't be caught), so every array is checked before use.
    /// </summary>
    private static bool Fits(uint offset, uint count, uint size, uint needed) =>
        size >= needed && offset + (ulong)count * size <= (ulong)_capacity;

    /// <summary>Finds (or claims) the owner's OSD slot and writes the text; null frees the slot.</summary>
    private static bool WriteEntry(byte* memory, string? text, string ownerName, byte[]? graph = null)
    {
        uint version = U(memory, VersionAt);
        uint entrySize = U(memory, OsdEntrySizeAt), offset = U(memory, OsdArrOffsetAt), count = U(memory, OsdArrSizeAt);
        uint needed = version >= 0x00020007 ? (uint)(OsdTextExAt + OsdTextExSize) : (uint)(OsdOwnerAt + 256);
        if (!Fits(offset, count, entrySize, needed)) return false;

        // 2.14+: a busy bit guards the memory against RTSS reading a half-written entry.
        int* busy = (int*)(memory + BusyAt);
        bool locking = version >= 0x0002000E;
        // Another tool (Afterburner, HWiNFO) holds it for microseconds: wait a little, then leave it for the next update
        // (false: nothing was written, so neither text nor a clear is taken as done).
        if (locking && !TakeBusy(busy)) return false;
        try
        {
            // Slot 0 belongs to RTSS itself. First look for ours, then claim a free one.
            for (int pass = 0; pass < 2; pass++)
            {
                for (uint i = 1; i < count; i++)
                {
                    byte* entry = memory + offset + i * entrySize;
                    string owner = ReadAnsi(entry + OsdOwnerAt, 256);
                    if (pass == 1 && text is not null && owner.Length == 0)
                    {
                        WriteAnsi(entry + OsdOwnerAt, ownerName, 256);
                        owner = ownerName;
                    }
                    if (owner != ownerName) continue;

                    // The object first, so RivaTuner never finds text pointing at one that isn't there yet (it waits while
                    // we're busy anyway); none wanted: an old one is cleared, so a graph switched off doesn't linger.
                    bool objects = version >= 0x0002000C && entrySize >= OsdBufferAt + GraphObjectSize;
                    if (text is not null && objects)
                    {
                        byte* buffer = entry + OsdBufferAt;
                        if (graph is { Length: > 0 and <= OsdBufferSize } && (uint)(OsdBufferAt + graph.Length) <= entrySize)
                            Marshal.Copy(graph, 0, (IntPtr)buffer, graph.Length);
                        else if (*(uint*)buffer != 0) NativeMemory.Clear(buffer, GraphObjectSize);
                    }
                    if (text is null) NativeMemory.Clear(entry, entrySize);
                    else if (version >= 0x00020007) WriteAnsi(entry + OsdTextExAt, text, OsdTextExSize);
                    else WriteAnsi(entry + OsdTextAt, text, 256);
                    (*(uint*)(memory + OsdFrameAt))++;
                    return true;
                }
                if (text is null) return true; // nothing to free
            }
            return false; // every slot taken
        }
        finally
        {
            if (locking) Interlocked.And(ref *busy, ~1);
        }
    }

    /// <summary>Sets the busy bit for us, waiting up to about a millisecond for whoever holds it.</summary>
    internal static bool TakeBusy(int* busy)
    {
        for (int i = 0; i < BusyTries; i++)
        {
            if ((Interlocked.Or(ref *busy, 1) & 1) == 0) return true;
            Thread.SpinWait(20 << Math.Min(i, 6));
        }
        return false;
    }

    private const int BusyTries = 12;

    private static string ReadAnsi(byte* at, int max)
    {
        int n = 0;
        while (n < max && at[n] != 0) n++;
        return Encoding.Latin1.GetString(at, n);
    }

    private static void WriteAnsi(byte* at, string text, int max)
    {
        // RTSS reads plain 8-bit text: keep what Latin-1 can show (° included), swap the rest.
        var bytes = Encoding.Latin1.GetBytes(text.Replace('—', '-').Replace('…', '.'));
        int n = Math.Min(bytes.Length, max - 1);
        Marshal.Copy(bytes, 0, (IntPtr)at, n);
        at[n] = 0;
    }
}

