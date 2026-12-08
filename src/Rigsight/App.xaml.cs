using System.IO;
using System.Windows;
using System.Windows.Threading;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Services;
using Rigsight.ViewModels;

namespace Rigsight;

/// <summary>
/// The Rigsight window. It runs only while open (closing it exits completely); all background
/// work is done by Rigsight.Agent, which this app connects to.
/// </summary>
public partial class App : Application
{
    private const string MutexName = @"Local\Rigsight.App";
    private const string ShowEventName = @"Local\Rigsight.App.Show";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private AgentClient? _client;
    private SettingsModel? _settings;
    private AskViewModel? _ask;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Controls.Select.Start();
        Controls.SmoothWheel.Everywhere();
        Controls.Scrolling.Watch();
        // In another language, the pages' bindings write dates with that language's day and month names (WPF's
        // bindings use US English otherwise); see LanguageStore.BindingLanguage. In English they stay exactly as they were.
        if (Lang.Pack is { } pack)
            FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
                new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(LanguageStore.BindingLanguage(pack))));
        DispatcherUnhandledException += OnUnhandledException;
        // A time zone changed while the window is open: .NET keeps the old one until told, so every day's bounds would be
        // the old zone's until a restart, while the agent already follows the new one (the user check, 2026-11-28).
        Microsoft.Win32.SystemEvents.TimeChanged += (_, _) =>
        {
            TimeZoneInfo.ClearCachedData();
            System.Globalization.CultureInfo.CurrentCulture.ClearCachedData();
        };

        // Off the UI thread nothing above sees an error: one on a thread of its own ends the app, so it's logged first;
        // one in a task nobody waited on is logged and kept from mattering.
        AppDomain.CurrentDomain.UnhandledException += (_, ev) => { if (ev.ExceptionObject is Exception ex) Log.Error("app", ex); };
        TaskScheduler.UnobservedTaskException += (_, ev) => { Log.Error("app", ev.Exception); ev.SetObserved(); };

        if (!AcquireSingleInstance())
        {
            Shutdown();
            return;
        }
        ForgetRiggy();
        if (RigsightPaths.IsTestInstance)
        {
            LogBindingErrors();
            ReportHeapOnRequest();
        }

        _client = new AgentClient(Dispatcher);
        // A page's reading that failed because the history file is damaged: the agent checks it (the check decides,
        // never the error), at most once in 10 minutes from here.
        long lastDamage = 0;
        HistoryRepair.DamageSeen += _ =>
        {
            long now = Environment.TickCount64;
            if (lastDamage != 0 && now - Interlocked.Read(ref lastDamage) < 600_000) return;
            Interlocked.Exchange(ref lastDamage, now);
            _client?.SendCommand("history-damage");
        };
        var shell = new ShellViewModel(_client);
        OpeningTime.Reached(OpeningTime.Step.ShellBuilt);
        _settings = shell.Settings;
        _ask = shell.Ask;
        ThemeManager.Apply(shell.Settings.Current.Theme, shell.Settings.Current.Accent, shell.Settings.Current.KeepStatusColors,
            shell.Settings.Current.DarkTheme, shell.Settings.Current.LightTheme);
        Motion.ApplyDurations(Resources);
        // The agent is asked for its readings now, before the window is built: they are on their way while that
        // takes its few tenths of a second, not only once the window is up. (What it sends waits its turn on this thread.)
        _client.Start();
        var window = new MainWindow(shell);
        OpeningTime.Reached(OpeningTime.Step.WindowBuilt);
        // Where it was last closed, at that size (GitHub issue #3).
        WindowPlace.Keep(window);
        MainWindow = window;
        window.Show();
        OpeningTime.Reached(OpeningTime.Step.Shown);
    }

    /// <summary>
    /// One window per data folder: a copy pointed at other data (RIGSIGHT_DATA_DIR, for testing) runs alongside the
    /// normal one instead of bringing it to the front.
    /// </summary>
    private static string InstanceSuffix => RigsightPaths.InstanceSuffix;

    private bool AcquireSingleInstance()
    {
        _mutex = new Mutex(true, MutexName + InstanceSuffix, out bool created);
        if (!created)
        {
            try
            {
                using var ev = EventWaitHandle.OpenExisting(ShowEventName + InstanceSuffix);
                ev.Set();
            }
            catch { }
            return false;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName + InstanceSuffix);
        var thread = new Thread(() =>
        {
            while (_showEvent.WaitOne())
                Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.BringToFront());
        })
        { IsBackground = true, Name = "ShowSignal" };
        thread.Start();
        return true;
    }

    /// <summary>A test copy logs every binding WPF can't resolve (normally silent), so the tests can fail on them.</summary>
    private static void LogBindingErrors()
    {
        System.Diagnostics.PresentationTraceSources.Refresh();
        var source = System.Diagnostics.PresentationTraceSources.DataBindingSource;
        source.Listeners.Add(new BindingErrorLog());
        source.Switch.Level = System.Diagnostics.SourceLevels.Warning;
    }

    /// <summary>
    /// A test copy, when signalled, collects all garbage and logs the memory still in use ("[heap] N bytes"): the tests'
    /// leak check compares that after each round of pages, which the collector's own timing would otherwise blur.
    /// </summary>
    private void ReportHeapOnRequest()
    {
        var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Rigsight.App.Heap" + InstanceSuffix);
        var thread = new Thread(() =>
        {
            while (signal.WaitOne())
                Dispatcher.Invoke(() =>
                {
                    GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                    GC.WaitForPendingFinalizers();
                    GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                    Log.Write("heap", $"{GC.GetTotalMemory(forceFullCollection: false)} bytes");
                }, DispatcherPriority.ApplicationIdle);
        })
        { IsBackground = true, Name = "HeapReport" };
        thread.Start();
    }

    private sealed class BindingErrorLog : System.Diagnostics.TraceListener
    {
        public override void Write(string? message) { }
        public override void WriteLine(string? message) => Log.Write("binding", message ?? "");
    }

    /// <summary>
    /// Riggy (0.16.0 to 0.17.1) kept the wordings it was taught and the questions it couldn't answer in a file of its
    /// own. It was removed in 0.18.0, and what it kept goes with it.
    /// </summary>
    private static void ForgetRiggy()
    {
        try { File.Delete(Path.Combine(RigsightPaths.DataDir, "ask.json")); }
        catch (Exception ex) { Log.Error("app", ex); }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        LetGoOfAnswer();
        _settings?.OnExit();
        _client?.Dispose();
        base.OnExit(e);
    }

    /// <summary>Windows signing out or shutting down: an answer under way is let go of before the app is ended.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        LetGoOfAnswer();
        base.OnSessionEnding(e);
    }

    /// <summary>
    /// Closing with an Ask answer under way (the window, a language change, Windows ending the session): RigSight AI is told
    /// now so it gives the question back, waiting a moment at most (<see cref="AskViewModel.LetGo"/>).
    /// </summary>
    private void LetGoOfAnswer()
    {
        try { _ask?.LetGo().Wait(AskViewModel.LetGoWithin + TimeSpan.FromMilliseconds(500)); }
        catch (Exception ex) { Log.Error("app", ex); }
    }

    private bool _showingError;
    private readonly HashSet<string> _shownErrors = [];

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("app", e.Exception);
        e.Handled = true;
        if (RigsightPaths.IsTestInstance) return; // the tests read the log; no dialog to click away

        // One dialog at a time, and each distinct error only once per run: an error that repeats
        // (say, on every frame while scrolling) must not bury the screen in dialogs. The log has them all.
        if (_showingError || !_shownErrors.Add(e.Exception.Message)) return;
        _showingError = true;
        try
        {
            MessageBox.Show(Lang.T($"Something went wrong:\n\n{e.Exception.Message}\n\nDetails were saved to rigsight.log in {RigsightPaths.DataDir}."),
                "RigSight", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _showingError = false;
        }
    }
}
