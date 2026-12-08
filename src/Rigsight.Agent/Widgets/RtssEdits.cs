using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rigsight.Core;

namespace Rigsight.Agent.Widgets;

/// <summary>One setting to change in one of RivaTuner's profiles, only if it still holds what was read.</summary>
internal sealed class RtssEdit
{
    /// <summary>"" for Global, else a game's profile by its exe ("game.exe"). The profile must be there: none is made.</summary>
    public string Profile { get; set; } = "";
    public string Section { get; set; } = "";
    public string Key { get; set; } = "";
    /// <summary>What it held when the change was planned, as written; null when it wasn't there.</summary>
    public string? Expect { get; set; }
    /// <summary>What it becomes; null takes it out (it wasn't there before RigSight changed it).</summary>
    public string? Value { get; set; }

    public override string ToString() => $"{(Profile.Length == 0 ? "Global" : Profile)} [{Section}] {Key} {Expect ?? "(none)"} → {Value ?? "(none)"}";
}

/// <summary>What the short-lived elevated helper is asked to do (<c>Rigsight.Agent.exe --rtss-profiles &lt;json&gt;</c>).</summary>
internal sealed class RtssRequest
{
    /// <summary>RivaTuner's folder, as the agent found it: the helper finds it again itself and does nothing if they differ.</summary>
    public string Dir { get; set; } = "";
    public List<RtssEdit> Edits { get; set; } = [];
    /// <summary>Have RivaTuner and the games it's in read the profiles again once something changed (only while it runs).</summary>
    public bool Reload { get; set; }
}

/// <summary>How one edit went.</summary>
internal sealed class RtssEditResult
{
    public string Profile { get; set; } = "";
    public string Section { get; set; } = "";
    public string Key { get; set; } = "";
    /// <summary>done · changed (it held something else by then: left as it was) · missing (no such profile) · refused · failed</summary>
    public string Outcome { get; set; } = "";
    /// <summary>What it held when the helper looked, as written; null when it wasn't there.</summary>
    public string? Found { get; set; }
    /// <summary>The profile file's creation and last-write times (UTC ticks) after the edit.</summary>
    public long Created { get; set; }
    public long Written { get; set; }
    public string? Error { get; set; }
}

/// <summary>The helper's answer, written to its standard output.</summary>
internal sealed class RtssResult
{
    public List<RtssEditResult> Edits { get; set; } = [];
    /// <summary>RivaTuner was asked to read its profiles again (it was running, from a folder only admins can change).</summary>
    public bool Reloaded { get; set; }
    /// <summary>Why nothing was done at all; null when the request was taken.</summary>
    public string? Error { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(RtssRequest))]
[JsonSerializable(typeof(RtssResult))]
[JsonSerializable(typeof(RtssEditResult))]
[JsonSerializable(typeof(RtssRecords))]
[JsonSerializable(typeof(Dictionary<string, RtssRecords>))]
internal sealed partial class RtssJson : JsonSerializerContext;

/// <summary>
/// Changes RivaTuner's profile files, one setting at a time, and has RivaTuner read them again. Run in a short-lived
/// elevated helper (<see cref="RunChild"/>), never in the agent itself: the reload goes through RTSSHooks64.dll, which keeps
/// one profile loaded for the whole process and isn't made to live in another program for long. The settings are edited in
/// the files directly, one line each: the DLL's own SaveProfile writes every setting it knows into a game's profile (tried on
/// a copy, 2026-12-08), which would pin Global's settings in that game and drop RivaTuner's pre-made ones for it.
/// </summary>
internal static class RtssEdits
{
    /// <summary>
    /// The only setting RigSight ever changes: RivaTuner's own frame rate. Its on-screen display as a whole ([OSD] EnableOSD)
    /// is never turned on: someone who keeps it off in Global would get MSI Afterburner's display in every app too (the lead,
    /// 2026-12-08); the Overlay page says so instead.
    /// </summary>
    internal static readonly IReadOnlyList<(string Section, string Key)> Allowed = [("OSD", "EnableStat")];

    public const string Argument = "--rtss-profiles";

    /// <summary>Why the request can't be taken as it is (a folder, profile or setting it may not touch); null when it's fine.</summary>
    internal static string? Refuse(RtssEdit e)
    {
        if (!Allowed.Contains((e.Section, e.Key))) return $"{e.Section}/{e.Key} isn't a setting RigSight changes";
        if (e.Value is not (null or "0" or "1")) return $"{e.Value} isn't a value RigSight sets";
        if (e.Profile.Length > 0 && (e.Profile != Path.GetFileName(e.Profile) || e.Profile.Contains("..", StringComparison.Ordinal)
            || e.Profile.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || e.Profile.Equals("Global", StringComparison.OrdinalIgnoreCase)
            || e.Profile.Equals("Config", StringComparison.OrdinalIgnoreCase)))
            return $"\"{e.Profile}\" isn't a game's profile";
        return null;
    }

    internal static string PathOf(string dir, string profile) =>
        Path.Combine(dir, "Profiles", profile.Length == 0 ? "Global" : profile + ".cfg");

    /// <summary>
    /// A link (junction, symbolic link) where RivaTuner's folder, its Profiles folder or the profile should be: written through
    /// with admin rights it could land anywhere, so nothing is written. Null when none is.
    /// </summary>
    internal static string? Linked(string dir, string? file = null)
    {
        foreach (var path in new[] { dir, Path.Combine(dir, "Profiles"), file })
            if (path is not null && (File.Exists(path) || Directory.Exists(path)) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                return $"{path} is a link";
        return null;
    }

    /// <summary>
    /// Makes the edits in <paramref name="request"/>.Dir's profiles, each only if its setting still holds what was planned
    /// (the person may have changed it in RivaTuner since), telling <paramref name="each"/> how each went as soon as it's
    /// done. <paramref name="reload"/> then asks RivaTuner to read them again.
    /// </summary>
    /// <remarks>
    /// Each file is written whole to a file beside it and swapped in by Windows' ReplaceFile, never rewritten in place: a
    /// power cut or a crash halfway leaves the old file or the new one, never half of one. The swapped-in file keeps the
    /// old one's creation time, attributes and permissions. The file is read again just before the swap, and a change
    /// made since the first read (RivaTuner saving) means nothing is swapped.
    /// </remarks>
    internal static RtssResult Apply(RtssRequest request, Action<string>? reload = null, Action<RtssEditResult>? each = null)
    {
        var result = new RtssResult();
        foreach (var e in request.Edits)
        {
            var r = new RtssEditResult { Profile = e.Profile, Section = e.Section, Key = e.Key };
            result.Edits.Add(r);
            Edit(request.Dir, e, r);
            each?.Invoke(r);
        }
        if (request.Reload && result.Edits.Any(r => r.Outcome == "done") && reload is not null)
        {
            reload(request.Dir);
            result.Reloaded = true;
        }
        return result;
    }

    private static void Edit(string dir, RtssEdit e, RtssEditResult r)
    {
        if (Refuse(e) is { } why) { (r.Outcome, r.Error) = ("refused", why); return; }
        string path = PathOf(dir, e.Profile);
        string temp = path + ".rigsight-new";
        try
        {
            if (!File.Exists(path)) { r.Outcome = "missing"; return; }
            if (Linked(dir, path) is { } link) { (r.Outcome, r.Error) = ("refused", link); return; }
            byte[] bytes = RtssProfiles.ReadBytes(path);
            var (text, mark, utf16) = RtssProfiles.Decode(bytes);
            if (utf16) { (r.Outcome, r.Error) = ("refused", "the file is saved as UTF-16"); return; }
            r.Found = RtssProfiles.Raw(text, e.Section, e.Key);
            if (!RtssProfiles.Same(r.Found, e.Expect)) { r.Outcome = "changed"; return; }
            File.WriteAllBytes(temp, RtssProfiles.Encode(RtssProfiles.Set(text, e.Section, e.Key, e.Value), mark));
            if (!RtssProfiles.ReadBytes(path).AsSpan().SequenceEqual(bytes))
            {
                // Written by someone else between the read and now: theirs stands, looked at again next time.
                File.Delete(temp);
                r.Outcome = "changed";
                r.Found = RtssProfiles.Raw(RtssProfiles.ReadText(path), e.Section, e.Key);
                return;
            }
            File.Replace(temp, path, destinationBackupFileName: null);
            r.Outcome = "done";
            var info = new FileInfo(path);
            (r.Created, r.Written) = (info.CreationTimeUtc.Ticks, info.LastWriteTimeUtc.Ticks);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            (r.Outcome, r.Error) = ("failed", ex.Message);
            try { File.Delete(temp); } catch (Exception) { }
        }
    }

    // ── The elevated helper ──

    /// <summary>
    /// <c>Rigsight.Agent.exe --rtss-profiles &lt;json&gt;</c>: makes the edits and writes the result to standard output.
    /// Exit code 0 when the request was taken (each edit's own outcome is in the result), 1 when it wasn't.
    /// </summary>
    internal static int Child(string[] args)
    {
        RtssResult result;
        int at = Array.IndexOf(args, Argument);
        try
        {
            var request = at >= 0 && at + 1 < args.Length ? JsonSerializer.Deserialize(args[at + 1], RtssJson.Default.RtssRequest) : null;
            // Each edit's line goes out as soon as it's made, before RivaTuner is asked to reload: an answer cut short there
            // still says what was written.
            result = Take(request, Rtss.FindExe(), Running(), ReloadRunning, RtssSetup.InTrustedFolder, r =>
            {
                Console.Out.WriteLine(EditLine + JsonSerializer.Serialize(r, RtssJson.Default.RtssEditResult));
                Console.Out.Flush();
            });
        }
        catch (JsonException ex)
        {
            result = new RtssResult { Error = $"the request couldn't be read ({ex.Message})" };
        }
        Console.Out.WriteLine(ResultLine + JsonSerializer.Serialize(result, RtssJson.Default.RtssResult));
        Console.Out.Flush();
        return result.Error is null ? 0 : 1;
    }

    /// <summary>The start of each line of the helper's answer: one per edit as it's made, then the whole result.</summary>
    internal const string EditLine = "edit ", ResultLine = "result ";

    /// <summary>
    /// The helper's answer, read back: the whole result, or, when it was cut short (ended after 20 seconds, say while
    /// RivaTuner was reloading), what its edit lines said so far, with <see cref="RtssResult.Error"/> saying so. Null with nothing.
    /// </summary>
    internal static RtssResult? ReadAnswer(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        var edits = new List<RtssEditResult>();
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            try
            {
                if (line.StartsWith(ResultLine, StringComparison.Ordinal))
                    return JsonSerializer.Deserialize(line[ResultLine.Length..], RtssJson.Default.RtssResult);
                if (line.StartsWith(EditLine, StringComparison.Ordinal) && JsonSerializer.Deserialize(line[EditLine.Length..], RtssJson.Default.RtssEditResult) is { } e)
                    edits.Add(e);
            }
            catch (JsonException) { }
        }
        return edits.Count == 0 ? null : new RtssResult { Edits = edits, Error = "the helper's answer was cut short" };
    }

    /// <summary>
    /// The helper's checks before it changes anything (RivaTuner installed where only admins can change it, the request's
    /// folder being that one, no links), then the edits; the reload only while RivaTuner runs.
    /// </summary>
    internal static RtssResult Take(RtssRequest? request, string? rtssExe, bool rtssRunning, Action<string> reload,
        Func<string, bool> trusted, Action<RtssEditResult>? each = null)
    {
        if (request is null) return new RtssResult { Error = "no request" };
        if (rtssExe is null || Path.GetDirectoryName(rtssExe) is not { } dir) return new RtssResult { Error = "RivaTuner isn't installed" };
        // Found running from a folder anyone can write to (RtssSetup.Find's last ways): nothing there is changed with admin rights.
        if (!trusted(rtssExe)) return new RtssResult { Error = $"RivaTuner isn't in Program Files ({dir})" };
        // Only the folder RivaTuner is installed in, whatever the request says.
        if (!string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), Path.GetFullPath(request.Dir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            return new RtssResult { Error = $"{request.Dir} isn't where RivaTuner is installed ({dir})" };
        if (Linked(dir) is { } link) return new RtssResult { Error = link };
        var result = Apply(request, rtssRunning ? reload : null, each);
        Log.Write("overlay", $"RivaTuner's profiles: {string.Join("; ", request.Edits.Zip(result.Edits, (e, r) => $"{e} {r.Outcome}{(r.Outcome == "done" ? "" : $" (found {r.Found ?? "none"}{(r.Error is null ? "" : ", " + r.Error)})")}"))}"
            + (request.Reload ? result.Reloaded ? ", RivaTuner asked to read them again" : rtssRunning ? "" : ", RivaTuner isn't running (it reads them as it starts)" : ""));
        return result;
    }

    internal static bool Running()
    {
        var found = Process.GetProcessesByName("RTSS");
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    // ── RivaTuner reads its profiles again ──

    private const int WM_RTSS_UPDATESETTINGS = 0x8000 + 100; // WM_APP + 100 (RTSSHooksInterface.h)

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void UpdateProfilesFn();

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);

    [DllImport("kernel32", CharSet = CharSet.Ansi, BestFitMapping = false)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? className, string? title);

    [DllImport("user32")]
    private static extern bool PostMessageW(IntPtr window, int message, IntPtr w, IntPtr l);

    /// <summary>
    /// The games RivaTuner is in read their profiles again (RTSSHooks64.dll's UpdateProfiles, as Unwinder's own samples do
    /// after a change), and RivaTuner's window reads its settings again (WM_RTSS_UPDATESETTINGS), so an open window doesn't
    /// later write back what it had. The DLL only from a folder only admins can change: this helper runs elevated.
    /// </summary>
    internal static void ReloadRunning(string dir)
    {
        string dll = Path.Combine(dir, Environment.Is64BitProcess ? "RTSSHooks64.dll" : "RTSSHooks.dll");
        if (!RtssSetup.InTrustedFolder(dll) || !File.Exists(dll))
        {
            Log.Write("overlay", $"RivaTuner isn't in Program Files ({dir}): its running games read the change the next time they start");
        }
        else
        {
            // LOAD_WITH_ALTERED_SEARCH_PATH: what it needs comes from its own folder. Never unloaded: this process ends next.
            IntPtr module = LoadLibraryExW(dll, IntPtr.Zero, 0x8);
            IntPtr update = module == IntPtr.Zero ? IntPtr.Zero : GetProcAddress(module, "UpdateProfiles");
            if (update == IntPtr.Zero) Log.Write("overlay", $"RivaTuner's {Path.GetFileName(dll)} couldn't be used (error {Marshal.GetLastWin32Error()}): its games read the change the next time they start");
            else Marshal.GetDelegateForFunctionPointer<UpdateProfilesFn>(update)();
        }
        IntPtr window = FindWindowW(null, "RTSS");
        if (window == IntPtr.Zero) window = FindWindowW(null, "RivaTuner Statistics Server");
        if (window != IntPtr.Zero) PostMessageW(window, WM_RTSS_UPDATESETTINGS, IntPtr.Zero, IntPtr.Zero);
    }

    // ── The agent's side ──

    /// <summary>
    /// Runs the helper (this same program, with admin rights as the agent has) and waits for its answer, at most 20 seconds.
    /// Null when it couldn't be run or didn't answer (said in the log).
    /// </summary>
    internal static RtssResult? RunChild(RtssRequest request)
    {
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath ?? RigsightPaths.Sibling(RigsightPaths.AgentExe))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
            };
            psi.ArgumentList.Add(Argument);
            psi.ArgumentList.Add(JsonSerializer.Serialize(request, RtssJson.Default.RtssRequest));
            // A test copy's helper works in the same data folder (an elevated start needs it on its command line, see Program).
            if (RigsightPaths.IsTestInstance) { psi.ArgumentList.Add("--data-dir"); psi.ArgumentList.Add(RigsightPaths.DataDir); }
            using var child = Process.Start(psi);
            if (child is null) { Log.Write("overlay", "The helper that changes RivaTuner's profiles didn't start"); return null; }
            var output = child.StandardOutput.ReadToEndAsync();
            if (!child.WaitForExit(20_000))
            {
                try { child.Kill(); } catch (InvalidOperationException) { }
                Log.Write("overlay", "The helper that changes RivaTuner's profiles didn't finish in 20 seconds and was ended");
            }
            // What it said before it ended (its output closes with it).
            string? text = output.Wait(5_000) ? output.Result : null;
            var result = ReadAnswer(text);
            if (result is null) Log.Write("overlay", $"The helper that changes RivaTuner's profiles gave no answer{(child.HasExited ? $" (exit code {child.ExitCode})" : "")}");
            else if (result.Error is not null) Log.Write("overlay", $"The helper that changes RivaTuner's profiles: {result.Error}");
            return result;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or JsonException)
        {
            Log.Write("overlay", $"The helper that changes RivaTuner's profiles couldn't be run ({ex.Message})");
            return null;
        }
    }
}
