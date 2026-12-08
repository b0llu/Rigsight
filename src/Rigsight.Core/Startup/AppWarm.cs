using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Rigsight.Core.Startup;

/// <summary>
/// The window opens from its files every time (closing it ends it), and the first open after a while waited on the disk:
/// 3.3 to 5 seconds against 1.1 to 1.4 for the next ones (the user's log, 30 Nov to 7 Dec 2026), with the same compiling
/// each time. Windows had let the files go from its memory (on a slow SSD that's most of the wait). So the agent reads them
/// back into Windows' memory when they are likely gone, at a quiet moment, and the next open finds them there: a minute
/// after it starts (sign-in), 10 seconds after a game ends, a minute after the PC wakes, and otherwise two hours after they
/// were last read (by this or by the window itself). Never while the window is open or starting (asked to open in the last
/// 30 seconds, or its program running), a game is in front, Battery Saver is on, the PC is busy or memory is short.
/// Measured 2026-12-07 on a cold copy of the files (SATA SSD): opening 4.2-5.5 s before, 1.1-1.4 s after, the same as an
/// open straight after another. A test copy with a "warm-off" file in its data folder doesn't (the end-to-end check).
/// </summary>
public static class AppWarmPlan
{
    /// <summary>After the agent starts: a minute, then at the first quiet moment.</summary>
    public const long FirstAfterStartMs = 60_000;

    /// <summary>After a game ends: the game's own files are going, the window's can come back.</summary>
    public const long AfterGameMs = 10_000;

    /// <summary>After the PC wakes: a minute for things to settle.</summary>
    public const long AfterWakeMs = 60_000;

    /// <summary>Otherwise, this long after the files were last read (by a warm or by the window being open).</summary>
    public const long AgainAfterMs = 2 * 3600_000L;

    /// <summary>After the agent asks for the window, this long counts as the window starting.</summary>
    public const long AskedHoldMs = 30_000;

    /// <summary>The whole PC's CPU since the last check above this (percent) is too busy.</summary>
    public const double BusyCpuPercent = 20;

    /// <summary>Less memory free than this (percent of the RAM, Windows' own "available") is too little to fill.</summary>
    public const double LowMemoryPercent = 20;

    /// <summary>Faster than this (MB/s), the files were already in memory: no disk reads 76 files that fast.</summary>
    public const double AlreadyInMemoryMbPerSecond = 3000;

    /// <summary>A test copy whose data folder holds a "warm-off" file reads nothing ahead: the end-to-end check times the agent.</summary>
    public static bool Off => RigsightPaths.IsTestInstance && File.Exists(OffFile);

    public static string OffFile => Path.Combine(RigsightPaths.DataDir, "warm-off");

    public enum Why { None, AfterStart, AfterGame, AfterWake, WhileAgo }

    /// <summary>
    /// When things happened, in <see cref="Environment.TickCount64"/> milliseconds (it counts sleep too); null = not since
    /// the agent started. AskedToOpen: the agent last started the window's program.
    /// </summary>
    public readonly record struct Moments(long AgentStarted, long? LastWarm, long? WindowClosed, long? GameEnded, long? Woke, long? AskedToOpen = null);

    /// <summary>The PC right now. AppRunning: the window's program is running (it may not have connected yet).</summary>
    public readonly record struct State(long Now, bool WindowOpen, bool GameInFront, bool BatterySaver, double? CpuPercent,
        bool AppRunning = false, double? MemoryFreePercent = null);

    /// <summary>
    /// What to do now. <see cref="Decision.Run"/> when a warm is due and nothing holds it; otherwise <see cref="Decision.Why"/>
    /// is the warm that's due (None when nothing is) and <see cref="Decision.Held"/> what holds it.
    /// </summary>
    public readonly record struct Decision(Why Why, long DueAt, string? Held)
    {
        public bool Run => Why != Why.None && Held is null;
    }

    public static Decision Decide(Moments m, State s)
    {
        // The window open: its files are in use, so in memory. Closed, they count as read when it closed.
        if (s.WindowOpen) return new(Why.None, 0, "the window is open");
        long? fresh = Max(m.LastWarm, m.WindowClosed);
        Why why;
        long dueAt;
        if (fresh is null) { why = Why.AfterStart; dueAt = m.AgentStarted + FirstAfterStartMs; }
        else if (m.GameEnded is long game && game > fresh) { why = Why.AfterGame; dueAt = game + AfterGameMs; }
        else if (m.Woke is long woke && woke > fresh) { why = Why.AfterWake; dueAt = woke + AfterWakeMs; }
        else { why = Why.WhileAgo; dueAt = fresh.Value + AgainAfterMs; }
        if (s.Now < dueAt) return new(Why.None, dueAt, null);
        if (s.AppRunning || m.AskedToOpen is long asked && s.Now - asked < AskedHoldMs) return new(why, dueAt, "the window is starting");
        if (s.GameInFront) return new(why, dueAt, "a game is in front");
        if (s.BatterySaver) return new(why, dueAt, "Battery Saver is on");
        var c = System.Globalization.CultureInfo.InvariantCulture;
        if (s.CpuPercent is double cpu && cpu > BusyCpuPercent) return new(why, dueAt, string.Create(c, $"the PC is busy ({cpu:0} % CPU)"));
        if (s.MemoryFreePercent is double free && free < LowMemoryPercent) return new(why, dueAt, string.Create(c, $"memory is short ({free:0} % free)"));
        return new(why, dueAt, null);
    }

    private static long? Max(long? a, long? b) => a is null ? b : b is null ? a : Math.Max(a.Value, b.Value);

    /// <summary>The log's words for why a warm ran.</summary>
    public static string Words(Why why) => why switch
    {
        Why.AfterStart => "after the agent started",
        Why.AfterGame => "after a game",
        Why.AfterWake => "after the PC woke",
        Why.WhileAgo => $"{AgainAfterMs / 3600_000} hours after they were last read",
        _ => "",
    };

    /// <summary>The log line for one warm, with how long it waited for a quiet moment when that was over a minute.</summary>
    public static string Line(Why why, AppWarmFiles.Result r, long waitedMs)
    {
        double mb = r.Bytes / 1048576.0, seconds = r.Ms / 1000.0;
        var c = System.Globalization.CultureInfo.InvariantCulture;
        bool already = r.Bytes > 0 && (r.Ms == 0 || mb / seconds >= AlreadyInMemoryMbPerSecond);
        string took = already ? string.Create(c, $"already in memory, {seconds:0.00} s")
            : r.Ms > 0 ? string.Create(c, $"{seconds:0.0} s ({mb / seconds:0} MB/s)") : string.Create(c, $"{seconds:0.0} s");
        string line = string.Create(c, $"Read the window's files into Windows' memory {Words(why)}: {mb:0} MB in {r.Files} files, {took}");
        if (r.LowPriority) line += ", at low priority";
        if (r.Missing > 0) line += $", {r.Missing} not in the folder";
        if (r.Failed > 0) line += $", {r.Failed} couldn't be read ({r.FirstError})";
        if (r.Stopped) line += "; stopped early because the window was starting";
        if (r.MemoryBefore >= 0 && r.MemoryAfter >= 0)
            line += string.Create(c, $"; the agent's own memory {r.MemoryBefore / 1048576.0:0.0} MB before, {r.MemoryAfter / 1048576.0:0.0} MB after");
        if (waitedMs >= 60_000) line += $"; waited {waitedMs / 60_000} min for a quiet moment";
        return line;
    }
}

/// <summary>
/// The files the window maps as it opens, read into Windows' memory (its standby list) without keeping them in the
/// reader's own memory: each is mapped the way Windows loads a program file (as an image, no code run), prefetched in one
/// go and let go. Windows keeps those pages and hands them to the window when it maps the same file. Measured 2026-12-07
/// against reading the files as plain data: both let the window open in 1.1 s, the image way was faster to map later
/// (98 vs 176 ms to touch every page) and took no reading buffer (the reader's private memory +0.7 MB vs +2.9 MB).
/// </summary>
public static unsafe partial class AppFilesWarmLoader
{
    private const uint LoadLibraryAsImageResource = 0x20;
    private const int ThreadModeBackgroundBegin = 0x10000, ThreadModeBackgroundEnd = 0x20000;
    private const int ThreadMemoryPriority = 0;
    // MEMORY_PRIORITY_BELOW_NORMAL: just under the window's own pages (normal, 5), well above background mode's (very low, 1).
    private const uint MemoryPriorityBelowNormal = 4;

    /// <summary>Prefetched this much at a time, with a look between for the window starting.</summary>
    private const uint ChunkBytes = 16 << 20;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryRange { public nint Address; public nuint Size; }

    [LibraryImport("kernel32.dll", EntryPoint = "LoadLibraryExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint LoadLibraryEx(string file, nint reserved, uint flags);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FreeLibrary(nint module);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PrefetchVirtualMemory(nint process, nuint count, MemoryRange* ranges, uint flags);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentThread();

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetThreadPriority(nint thread, int priority);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetThreadInformation(nint thread, int infoClass, void* info, uint size);

    /// <summary>
    /// Reads the files on the calling thread, which it puts in background mode meanwhile (its disk reads and CPU go after
    /// everything else's). Background mode would also mark the pages read as the first to be reused; they are kept just
    /// below normal priority instead. Every 16 MB, and at most every quarter second, <paramref name="stop"/> is asked
    /// whether to stop (the window is starting: its own reads go first). Takes seconds on a slow disk: call it on a
    /// thread of its own.
    /// </summary>
    public static AppWarmFiles.Result Load(IReadOnlyList<string> files, int missing, Func<bool>? stop = null)
    {
        long memoryBefore = PrivateWorkingSet();
        var clock = Stopwatch.StartNew();
        nint thread = GetCurrentThread();
        bool background = SetThreadPriority(thread, ThreadModeBackgroundBegin);
        uint priority = MemoryPriorityBelowNormal;
        SetThreadInformation(thread, ThreadMemoryPriority, &priority, sizeof(uint));
        long bytes = 0, lookedAt = long.MinValue;
        int done = 0, failed = 0;
        bool stopped = false;
        string? firstError = null;
        bool ShouldStop()
        {
            if (stop is null || stopped) return stopped;
            if (lookedAt != long.MinValue && clock.ElapsedMilliseconds - lookedAt < 250) return false;
            lookedAt = clock.ElapsedMilliseconds;
            return stopped = stop();
        }
        try
        {
            foreach (var file in files)
            {
                if (ShouldStop()) break;
                long size = Load(file, ShouldStop, out string? error);
                bytes += size;
                if (stopped) break;
                if (error is null) done++;
                else { failed++; firstError ??= $"{Path.GetFileName(file)}: {error}"; }
            }
        }
        finally
        {
            if (background) SetThreadPriority(thread, ThreadModeBackgroundEnd);
        }
        long ms = clock.ElapsedMilliseconds;
        return new AppWarmFiles.Result(done, missing, failed, bytes, ms, firstError, memoryBefore, PrivateWorkingSet(), background, stopped);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VmCounters
    {
        public nuint PeakVirtualSize, VirtualSize;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage,
            QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage, PrivateWorkingSetSize, SharedCommitUsage;
    }

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryInformationProcess(nint process, int infoClass, void* info, int length, int* returned);

    /// <summary>
    /// This process's private working set (Task Manager's "Memory"), in bytes; -1 if Windows won't say. Logged before and
    /// after a read, to show it keeps nothing.
    /// </summary>
    public static long PrivateWorkingSet()
    {
        VmCounters counters;
        int returned;
        // ProcessVmCounters (3) with the extended size: VM_COUNTERS_EX2, which carries the private working set (Windows 10+).
        return NtQueryInformationProcess(GetCurrentProcess(), 3, &counters, sizeof(VmCounters), &returned) == 0 ? (long)counters.PrivateWorkingSetSize : -1;
    }

    // One file: how much of it was prefetched (all of it, unless stopped), or an error.
    private static long Load(string file, Func<bool> stop, out string? error)
    {
        error = null;
        nint handle = LoadLibraryEx(file, 0, LoadLibraryAsImageResource);
        if (handle == 0)
        {
            error = $"error {Marshal.GetLastPInvokeError()}";
            return 0;
        }
        try
        {
            // A module loaded as an image resource comes with its low bits set; the image starts at the handle without them.
            byte* image = (byte*)(handle & ~(nint)3);
            if (image[0] != (byte)'M' || image[1] != (byte)'Z') { error = "not a program file"; return 0; }
            int headers = *(int*)(image + 0x3C);
            if (headers <= 0 || headers > 4096 || *(uint*)(image + headers) != 0x00004550) { error = "not a program file"; return 0; }
            // SizeOfImage: at the same place in 32- and 64-bit headers (after the 4-byte signature and the 20-byte file header).
            uint size = *(uint*)(image + headers + 24 + 56);
            uint read = 0;
            while (read < size)
            {
                if (read > 0 && stop()) break;
                var range = new MemoryRange { Address = (nint)(image + read), Size = Math.Min(ChunkBytes, size - read) };
                if (!PrefetchVirtualMemory(GetCurrentProcess(), 1, &range, 0)) { error = $"prefetch error {Marshal.GetLastPInvokeError()}"; return read; }
                read += (uint)range.Size;
            }
            return read;
        }
        finally
        {
            FreeLibrary(handle);
        }
    }
}

/// <summary>Which files the window maps as it opens, found in its own folder.</summary>
public static class AppWarmFiles
{
    /// <summary>
    /// One warm: files read, files not in the folder, files that couldn't be read (the first one's error), bytes and time,
    /// the reader's private working set before and after, in bytes (-1 = not known), whether it really ran at low
    /// priority (background mode began), and whether it stopped early for the window.
    /// </summary>
    public readonly record struct Result(int Files, int Missing, int Failed, long Bytes, long Ms, string? FirstError, long MemoryBefore = -1, long MemoryAfter = -1,
        bool LowPriority = true, bool Stopped = false);

    /// <summary>
    /// Every file of its own folder the window had mapped once it was open (listed from a published 1.26.1 on 2026-12-07,
    /// 178 MB, by size): its own program, the image .NET and WPF are compiled into (Rigsight.r2r.dll, 125 MB), .NET, WPF and
    /// the libraries it uses. One that's gone in a later version is skipped; one that's new and missing here is just not
    /// read ahead (it is then read as the window opens, as before).
    /// </summary>
    public static readonly string[] Names =
    [
        "Rigsight.r2r.dll", "Rigsight.dll", "PresentationFramework.dll", "System.Private.CoreLib.dll", "D3DCompiler_47_cor3.dll",
        "coreclr.dll", "Rigsight.Core.dll", "PresentationCore.dll", "System.Private.Xml.dll", "clrjit.dll", "wpfgfx_cor3.dll",
        "PresentationNative_cor3.dll", "WindowsBase.dll", "System.Data.Common.dll", "System.Security.Cryptography.dll",
        "PresentationFramework.Fluent.dll", "System.Windows.Controls.Ribbon.dll", "System.Text.Json.dll", "System.Xaml.dll",
        "System.Configuration.ConfigurationManager.dll", "hostpolicy.dll", "hostfxr.dll", "System.Text.RegularExpressions.dll",
        "System.ComponentModel.TypeConverter.dll", "PresentationFramework.Aero2.dll", "DirectWriteForwarder.dll",
        "UIAutomationTypes.dll", "System.Net.Sockets.dll", "Rigsight.exe", "System.Linq.dll", "Microsoft.Data.Sqlite.dll",
        "System.Net.Requests.dll", "System.IO.Packaging.dll", "System.Runtime.Numerics.dll", "System.Diagnostics.Process.dll",
        "CommunityToolkit.Mvvm.dll", "System.Collections.dll", "System.Private.Uri.dll", "System.Net.Primitives.dll",
        "WindowsFormsIntegration.dll", "System.Collections.Concurrent.dll", "System.Net.NetworkInformation.dll", "System.IO.Pipes.dll",
        "System.IO.Pipelines.dll", "Microsoft.Win32.SystemEvents.dll", "System.Windows.Extensions.dll", "System.Net.WebClient.dll",
        "System.Text.Encodings.Web.dll", "System.Runtime.InteropServices.dll", "System.Diagnostics.TraceSource.dll", "System.Memory.dll",
        "Microsoft.Win32.Registry.dll", "System.IO.FileSystem.AccessControl.dll", "System.Collections.Specialized.dll",
        "System.Collections.NonGeneric.dll", "System.Threading.dll", "System.Runtime.dll", "UIAutomationProvider.dll",
        "System.ObjectModel.dll", "System.ComponentModel.Primitives.dll", "System.Net.WebHeaderCollection.dll",
        "System.IO.FileSystem.DriveInfo.dll", "System.ComponentModel.EventBasedAsync.dll", "System.Xml.ReaderWriter.dll",
        "System.Threading.Thread.dll", "System.Runtime.Extensions.dll", "System.Runtime.CompilerServices.VisualC.dll",
        "System.Diagnostics.Tracing.dll", "System.ComponentModel.dll", "PresentationFramework-SystemXml.dll",
        "PresentationFramework-SystemData.dll", "System.Runtime.Loader.dll", "System.Reflection.Emit.ILGeneration.dll",
        "System.Numerics.Vectors.dll", "System.Diagnostics.Debug.dll", "Microsoft.Win32.Primitives.dll",
    ];

    /// <summary>The files of <see cref="Names"/> that are in <paramref name="folder"/>, and how many aren't. Nothing outside it.</summary>
    public static (List<string> Files, int Missing) In(string folder)
    {
        var files = new List<string>(Names.Length);
        int missing = 0;
        foreach (var name in Names)
        {
            var path = Path.Combine(folder, name);
            if (File.Exists(path)) files.Add(path);
            else missing++;
        }
        return (files, missing);
    }
}
