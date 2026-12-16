namespace Rigsight.Core;

/// <summary>Well-known locations and names shared by the agent and the app.</summary>
public static class RigsightPaths
{
    private static readonly string? TestDataDir =
        Environment.GetEnvironmentVariable("RIGSIGHT_DATA_DIR") is { Length: > 0 } dir ? dir : null;

    /// <summary>
    /// %LocalAppData%\Rigsight. For testing, the RIGSIGHT_DATA_DIR environment variable points it elsewhere
    /// (e.g. at a folder of generated history) without touching the real data.
    /// </summary>
    public static string DataDir { get; } =
        TestDataDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rigsight");

    /// <summary>
    /// A test copy (RIGSIGHT_DATA_DIR set): its agent and app pair up only with each other, through their own pipe and
    /// names, so they run alongside the real ones without touching them. A test agent never registers itself to start
    /// with Windows, updates, asks for admin rights or starts RivaTuner.
    /// </summary>
    public static bool IsTestInstance => TestDataDir is not null;

    /// <summary>Added to every shared name by a test copy: a hash of its data folder ("" normally).</summary>
    public static string InstanceSuffix { get; } = SuffixFor(TestDataDir);

    internal static string SuffixFor(string? testDataDir) => testDataDir is null ? ""
        : "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(testDataDir.ToLowerInvariant())))[..12];

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string Database => Path.Combine(DataDir, "rigsight.db");
    public static string IconCache => Path.Combine(DataDir, "icons");
    public static string LogFile => Path.Combine(DataDir, "rigsight.log");

    /// <summary>
    /// The agent's error output: where .NET writes why it ended the agent (a crash inside .NET itself leaves nothing in
    /// <see cref="LogFile"/>). The run before's is kept as <see cref="AgentErrorsBefore"/> until the next run logs it.
    /// </summary>
    public static string AgentErrors => Path.Combine(DataDir, "agent-errors.txt");
    public static string AgentErrorsBefore => Path.Combine(DataDir, "agent-errors-before.txt");

    /// <summary>
    /// The Windows sign-in session this process runs in. Pipe names are shared by the whole PC, so anything that is one
    /// per signed-in person carries it.
    /// </summary>
    public static string SessionSuffix { get; } = "." + System.Diagnostics.Process.GetCurrentProcess().SessionId;

    /// <summary>
    /// Named pipe the agent serves live data on: one per sign-in session. With one name for the PC, the second person
    /// signed in at the same time (fast user switching, a remote session) couldn't open theirs, and their window found
    /// no agent, or an admin's window found someone else's.
    /// </summary>
    public static string PipeName { get; } = "Rigsight.Agent.v1" + InstanceSuffix + SessionSuffix;

    /// <summary>Held by the running agent (one per user).</summary>
    public static string AgentMutex { get; } = @"Local\Rigsight.Agent" + InstanceSuffix;

    /// <summary>Signalled (by "Rigsight.Agent.exe --quit", e.g. from the installer) to ask the agent to save and exit.</summary>
    public static string AgentQuitEvent { get; } = @"Local\Rigsight.Agent.Quit" + InstanceSuffix;

    /// <summary>Task Scheduler task that starts the agent at sign-in.</summary>
    public const string AgentTaskName = "Rigsight Agent";

    /// <summary>
    /// The task Windows runs as the system to install a newer Rigsight, on a PC that keeps it up to date for accounts
    /// that can't install anything. Anyone may ask it to run; what it does is its own (see the agent's UpdaterTask).
    /// </summary>
    public const string UpdaterTaskName = "Rigsight Updater";

    public const string AgentExe = "Rigsight.Agent.exe";
    public const string AppExe = "Rigsight.exe";

    /// <summary>
    /// Windows' own programs by where they are, not by name: the agent runs with admin rights, and a bare "explorer.exe"
    /// is looked for in the folder it was started from before Windows' own.
    /// </summary>
    public static string Explorer { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    public static string TaskScheduler { get; } = Path.Combine(Environment.SystemDirectory, "schtasks.exe");

    /// <summary>
    /// Deletes the files matching <paramref name="pattern"/> straight in <paramref name="folder"/> (not below it); one in use is
    /// left, said in the log under <paramref name="area"/>. Returns how many went.
    /// </summary>
    public static int DeleteFiles(string folder, string pattern, string area)
    {
        if (!Directory.Exists(folder)) return 0;
        int gone = 0;
        foreach (var file in Directory.GetFiles(folder, pattern, SearchOption.TopDirectoryOnly))
        {
            try
            {
                File.Delete(file);
                gone++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write(area, $"Couldn't remove {Path.GetFileName(file)}: {ex.Message}");
            }
        }
        return gone;
    }

    /// <summary>Finds a sibling executable (the agent and app are deployed side by side).</summary>
    public static string Sibling(string exeName) => Path.Combine(AppContext.BaseDirectory, exeName);
}
