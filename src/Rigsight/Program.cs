using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Rigsight;

/// <summary>
/// Entry point. The .NET garbage collector sizes its short-lived allocation area from the CPU's cache, which on
/// large-cache CPUs (a Ryzen X3D has 96 MB of L3) means tens of megabytes held for a UI that needs a few.
/// That size can only be set before the runtime starts, through an environment variable, so the app sets it
/// for itself and starts again (about a tenth of a second), then clears it so nothing it opens inherits it.
/// </summary>
public static partial class Program
{
    private const string Gen0Variable = "DOTNET_GCgen0size";
    private const string Gen0Size = "0x400000"; // 4 MB: garbage collections stay rare, memory stays small

    [STAThread]
    public static int Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable(Gen0Variable) is null && Environment.ProcessPath is { } exe)
        {
            try
            {
                var start = new ProcessStartInfo(exe) { UseShellExecute = false };
                foreach (var a in args) start.ArgumentList.Add(a);
                start.Environment[Gen0Variable] = Gen0Size;
                // Opening is timed from this start, not the next one (Services.OpeningTime). On its own: without it the next
                // start times itself, as before.
                try { start.Environment[Services.OpeningTime.FirstStartVariable] = Services.OpeningTime.FirstStartValue(); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
                // This process was started by the user, so it may bring a window to the front; pass that on.
                AllowSetForegroundWindow(-1);
                using var child = Process.Start(start);
                if (child is not null) return 0;
            }
            catch
            {
                // Couldn't start again: run as we are (just with the runtime's default GC sizing).
            }
        }
        Environment.SetEnvironmentVariable(Gen0Variable, null);
        Services.OpeningTime.TakeFirstStart(Environment.GetEnvironmentVariable(Services.OpeningTime.FirstStartVariable));
        Environment.SetEnvironmentVariable(Services.OpeningTime.FirstStartVariable, null);

        // Opened again in another language: the old window closes first (one window at a time), and the language
        // picked is used even if the agent hasn't saved it yet.
        string? language = null;
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--after" && int.TryParse(args[i + 1], out int pid)) WaitForExit(pid);
            if (args[i] == "--language") language = args[i + 1];
        }

        // The settings are read on a thread of their own while this one starts WPF and reads the window's styles (both
        // about a tenth of a second, measured 2026-11-06); the shell takes them from here (TakeEarlySettings). After the
        // wait above: a window closing for another language may still be saving them.
        _earlySettings = Task.Run(() =>
        {
            var settings = Core.Settings.SettingsStore.Load();
            Services.OpeningTime.Reached(Services.OpeningTime.Step.SettingsRead);
            return settings;
        });

        // The language first: every page reads its text once as it's built, and picking another language starts the
        // app again (see LanguageStore). It's read from the file on its own, so it doesn't wait for the rest.
        Core.LanguageStore.Apply(language ?? Core.Settings.SettingsStore.LanguageIn(Core.RigsightPaths.SettingsFile) ?? _earlySettings.Result.Language);

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    private static Task<Core.Settings.RigsightSettings>? _earlySettings;

    /// <summary>
    /// The settings read as the app started (see Main), the first time they're asked for; null after that, or when Main
    /// didn't run (the tests build the shell themselves), and the file is read then.
    /// </summary>
    public static Core.Settings.RigsightSettings? TakeEarlySettings() => Interlocked.Exchange(ref _earlySettings, null)?.Result;

    private static void WaitForExit(int pid)
    {
        try
        {
            using var old = Process.GetProcessById(pid);
            old.WaitForExit(10_000);
        }
        catch (ArgumentException) { } // already gone
        catch (InvalidOperationException) { }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);
}
