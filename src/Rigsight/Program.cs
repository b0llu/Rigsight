using System.Diagnostics;

namespace Rigsight;

/// <summary>
/// Entry point. One copy per data folder is decided first (SingleInstance), then the loader window is put up on a thread
/// of its own (StartupLoader) so a click shows something at once, while this thread reads the settings and builds the
/// app behind it. The garbage collector's memory setting is read from the runtime's own settings file (Rigsight.csproj),
/// so the app no longer starts itself twice as it did until 1.29.1 (0.2 to 1.4 s of every opening, measured from its log).
/// </summary>
public static partial class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Opened again in another language: the old window closes first (one window at a time), and the language
        // picked is used even if the agent hasn't saved it yet.
        string? language = null;
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--after" && int.TryParse(args[i + 1], out int pid)) WaitForExit(pid);
            if (args[i] == "--language") language = args[i + 1];
        }

        // Another copy has the data folder: it was asked to come to the front, and this one ends before building anything.
        if (!Services.SingleInstance.Claim()) return 0;
        Services.StartupLoader.Show();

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
}
