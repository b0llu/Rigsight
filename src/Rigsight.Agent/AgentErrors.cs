using System.Runtime.InteropServices;
using Rigsight.Core;

namespace Rigsight.Agent;

/// <summary>
/// The agent's error output, in a file (issue #10). When .NET ends the agent itself ("Fatal error. Internal CLR error.
/// (0x80131506)", or an exception nobody caught) it writes why there, with the methods it was in, and nothing reaches
/// the log. .NET takes the error output it was started with, so the agent's start-again (see Program) hands its second
/// copy this file; the next run puts what the run before wrote into the log, where Copy logs finds it. Checked
/// 2026-12-15 on a windowed test program started again this way: the file held the crash's methods.
/// </summary>
internal static class AgentErrors
{
    private const int StdError = -12, HandleFlagInherit = 1;

    /// <summary>The most kept from the run before: its last lines, as .NET's reason comes last.</summary>
    internal const int KeepChars = 4000;

    /// <summary>
    /// Before starting again: the run before's output is put aside, and a new file is made this process's error output,
    /// which the copy it starts inherits. Null when it can't be (the copy then starts with none, as before).
    /// </summary>
    /// <param name="replacing">This start takes over from an agent that is closing (--replace): that one's file goes aside too.</param>
    public static FileStream? HandOver(bool replacing)
    {
        // An agent already runs (this start will end at its lock): its file is its own, and stays where it is.
        if (!replacing && AgentRunning()) return null;
        try
        {
            Directory.CreateDirectory(RigsightPaths.DataDir);
            var file = new FileInfo(RigsightPaths.AgentErrors);
            if (file.Exists && file.Length > 0) File.Move(file.FullName, RigsightPaths.AgentErrorsBefore, overwrite: true);
            var errors = new FileStream(RigsightPaths.AgentErrors, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            nint handle = errors.SafeFileHandle.DangerousGetHandle();
            if (SetHandleInformation(handle, HandleFlagInherit, HandleFlagInherit) && SetStdHandle(StdError, handle)) return errors;
            errors.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("agent", $"The agent's error output couldn't go to {RigsightPaths.AgentErrors}: {ex.GetType().Name}: {ex.Message}");
        }
        return null;
    }

    private static bool AgentRunning()
    {
        try
        {
            if (!Mutex.TryOpenExisting(RigsightPaths.AgentMutex, out var held)) return false;
            held.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true; // one with admin rights holds it
        }
    }

    /// <summary>
    /// In the copy that runs: what it starts (the update helper, RivaTuner) doesn't get the file as well, which would
    /// keep it open after the agent ends. Its own error output stays the file.
    /// </summary>
    public static void KeepToSelf()
    {
        nint handle = GetStdHandle(StdError);
        if (handle != 0 && handle != -1) SetHandleInformation(handle, HandleFlagInherit, 0);
    }

    /// <summary>What the run before wrote, into the log (once: the file goes after).</summary>
    public static void LogRunBefore()
    {
        try
        {
            var file = new FileInfo(RigsightPaths.AgentErrorsBefore);
            if (!file.Exists) return;
            string text;
            using (var read = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(read))
                text = reader.ReadToEnd();
            if (Said(text) is { } said)
                Log.Write("crash files", $"The run before this one wrote this to its error output (where .NET says why it ended the agent), last written {file.LastWriteTime:yyyy-MM-dd HH:mm:ss}: {said}");
            file.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("crash files", $"The run before's error output couldn't be read: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>The text on one line, lines joined by " | ", only its end when long; null when there's nothing in it.</summary>
    internal static string? Said(string text)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r').Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0) return null;
        string all = string.Join(" | ", lines);
        return all.Length <= KeepChars ? all : "… " + all[^KeepChars..];
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetStdHandle(int which, nint handle);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GetStdHandle(int which);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetHandleInformation(nint handle, int mask, int flags);
}
