using System.IO.Compression;

namespace Rigsight.Core.Stability;

/// <summary>
/// The files Windows saves when one of RigSight's own programs crashes (Windows Error Reporting's "local dumps", set up
/// for both programs by the installer and by the agent when it has admin rights). A crash inside .NET itself ends the
/// program before it can log a word (issue #10: ".NET Runtime internal error" at memcpy in coreclr.dll, twice, with
/// nothing in the log), and Event Viewer only says where inside .NET it stopped. The crash file holds the thread stacks,
/// which say which part of RigSight led there. Nothing is sent anywhere: the person shares the file if they want to.
/// </summary>
public static class CrashFiles
{
    /// <summary>The programs whose crashes are saved: Windows matches them by file name, wherever RigSight is installed.</summary>
    public static readonly string[] Programs = ["Rigsight.Agent.exe", "Rigsight.exe"];

    /// <summary>One folder for the whole PC (the setting is the PC's, not one person's): C:\ProgramData\Rigsight\Crash files.</summary>
    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Rigsight", "Crash files");

    /// <summary>
    /// How Windows is asked to save them. A small dump with the thread stacks and the memory they point at: enough to see
    /// which code made the call that crashed, a few MB rather than the whole process (hundreds of MB, and everything it
    /// held). Type 0 means "custom": MiniDumpWithHandleData 0x4 | WithUnloadedModules 0x20 | WithIndirectlyReferencedMemory
    /// 0x40 | WithProcessThreadData 0x100 | WithFullMemoryInfo 0x800 | WithThreadInfo 0x1000.
    /// </summary>
    public const int DumpType = 0, CustomDumpFlags = 0x1964, DumpCount = 3;

    /// <summary>Where the setting lives for one program, under HKEY_LOCAL_MACHINE.</summary>
    public static string KeyFor(string program) => $@"SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps\{program}";

    /// <summary>
    /// .NET's own crash file of the agent, which needs no Windows Error Reporting (issue #10's PC has it off: no crash
    /// file, no "Application Error" entry, and Windows' old error box). The runtime reads these only as it starts, so
    /// the agent starts again with them set (see its Program). It saves a minidump (type 1: threads, stacks and modules,
    /// about 1.3 MB measured) named as Windows names its own ("Rigsight.Agent.exe.13588.dmp"), so About finds either.
    /// Checked 2026-12-15 on a test program crashing inside .NET's native memory copy with Windows Error Reporting
    /// left out for it: .NET Runtime 1023 "internal error" 0x80131506, no Application Error entry, and the file saved.
    /// </summary>
    public static IReadOnlyDictionary<string, string> DotNetDumpSettings(string? folder = null) => new Dictionary<string, string>
    {
        ["DOTNET_DbgEnableMiniDump"] = "1",
        ["DOTNET_DbgMiniDumpType"] = "1",
        // In quotes: .NET puts it on createdump's command line as it is, and "Crash files" has a space (without them no
        // file was saved, checked on the test program).
        ["DOTNET_DbgMiniDumpName"] = '"' + Path.Combine(folder ?? Folder, "%e.%p.dmp") + '"',
    };

    /// <summary>
    /// Only the newest <see cref="DumpCount"/> of each program are kept: Windows keeps its own to that count, .NET's
    /// own crash files aren't counted by anything. What can't be deleted stays. Returns how many went.
    /// </summary>
    public static int KeepNewest(string? folder = null)
    {
        int gone = 0;
        foreach (var group in All(folder).GroupBy(ProgramOf, StringComparer.OrdinalIgnoreCase))
            foreach (var old in group.Skip(DumpCount))
                try
                {
                    old.Delete();
                    gone++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return gone;
    }

    /// <summary>
    /// Why Windows Error Reporting won't handle a crash of the agent on this PC, in the words of what was found; null
    /// when nothing turns it off. With it off, Windows saves no crash file of its own and logs no "Application Error"
    /// entry; .NET's own crash file of the agent is still saved.
    /// </summary>
    public static string? ReportingOff() => ReportingOff(ReadRegistry);

    /// <param name="read">A registry value by its full key ("HKLM\SOFTWARE\…" or "HKCU\Software\…") and name; null when it isn't there.</param>
    internal static string? ReportingOff(Func<string, string, object?> read)
    {
        const string Wer = @"Microsoft\Windows\Windows Error Reporting";
        var found = new List<string>();
        foreach (var (key, what) in new[]
                 {
                     ($@"HKLM\SOFTWARE\Policies\{Wer}", "a policy for this PC"),
                     ($@"HKLM\SOFTWARE\{Wer}", "this PC's setting"),
                     ($@"HKCU\Software\Policies\{Wer}", "a policy for this account"),
                     ($@"HKCU\Software\{Wer}", "this account's setting"),
                 })
            if (IsOne(read(key, "Disabled"))) found.Add($"Windows Error Reporting is turned off by {what} (Disabled = 1 in {key})");
        if (read(@"HKLM\SYSTEM\CurrentControlSet\Services\WerSvc", "Start") is int start && start == 4)
            found.Add("Windows Error Reporting's service (WerSvc) is disabled");
        foreach (var hive in new[] { @"HKLM\SOFTWARE", @"HKCU\Software" })
            if (IsOne(read($@"{hive}\{Wer}\ExcludedApplications", Programs[0])))
                found.Add($"{Programs[0]} is left out of Windows Error Reporting (ExcludedApplications in {hive})");
        return found.Count == 0 ? null : string.Join("; ", found);

        static bool IsOne(object? value) => value is int i && i == 1;
    }

    private static object? ReadRegistry(string key, string name)
    {
        try
        {
            var (root, path) = key.StartsWith(@"HKLM\", StringComparison.Ordinal)
                ? (Microsoft.Win32.Registry.LocalMachine, key[5..])
                : (Microsoft.Win32.Registry.CurrentUser, key[5..]);
            using var open = root.OpenSubKey(path);
            return open?.GetValue(name);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>The crash files there are, newest first; none when the folder isn't there or can't be read.</summary>
    public static IReadOnlyList<FileInfo> All(string? folder = null)
    {
        try
        {
            var dir = new DirectoryInfo(folder ?? Folder);
            if (!dir.Exists) return [];
            return dir.GetFiles("*.dmp").Where(f => f.Length > 0).OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return [];
        }
    }

    /// <summary>The newest crash file, or null.</summary>
    public static FileInfo? Newest(string? folder = null) => All(folder).FirstOrDefault();

    /// <summary>Which program a crash file is of, from the name Windows gives it ("Rigsight.Agent.exe.13588.dmp").</summary>
    public static string ProgramOf(FileInfo file) =>
        Programs.FirstOrDefault(p => file.Name.StartsWith(p + ".", StringComparison.OrdinalIgnoreCase)) ?? file.Name;

    /// <summary>One line for the copied logs: how many there are and the newest ("Crash files: 2, newest Rigsight.Agent.exe on 2026-11-21 22:10, 3.1 MB").</summary>
    public static string ReportLine(string? folder = null) => ReportLine(folder, ReportingOff());

    /// <param name="reportingOff">What <see cref="ReportingOff()"/> found, said after the files ("…; Windows Error Reporting is turned off by…").</param>
    internal static string ReportLine(string? folder, string? reportingOff)
    {
        var all = All(folder);
        string files = all.Count == 0 ? "Crash files: none"
            : $"Crash files: {all.Count}, newest {ProgramOf(all[0])} on {all[0].LastWriteTime:yyyy-MM-dd HH:mm}, {all[0].Length / 1048576.0:0.0} MB";
        return reportingOff is null ? files : $"{files}; {reportingOff}";
    }

    /// <summary>
    /// The newest crash file zipped, ready to attach (GitHub takes .zip but not .dmp, and a dump packs down to a fraction):
    /// RigSight-crash-2026-11-21-2210.zip in <paramref name="into"/>, replacing one of the same name. Null with none.
    /// </summary>
    public static string? ZipNewest(string into, string? folder = null)
    {
        if (Newest(folder) is not { } newest) return null;
        Directory.CreateDirectory(into);
        string zip = Path.Combine(into, $"RigSight-crash-{newest.LastWriteTime:yyyy-MM-dd-HHmm}.zip");
        string part = zip + ".part";
        File.Delete(part);
        using (var archive = ZipFile.Open(part, ZipArchiveMode.Create))
        using (var source = new FileStream(newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            var entry = archive.CreateEntry(newest.Name, CompressionLevel.Optimal);
            entry.LastWriteTime = newest.LastWriteTime;
            using var target = entry.Open();
            source.CopyTo(target);
        }
        File.Move(part, zip, overwrite: true);
        return zip;
    }
}
