using System.IO;
using System.Runtime.InteropServices;
using Rigsight.Core;

namespace Rigsight.Services;

/// <summary>
/// One window per data folder, decided first thing as the app starts (Program.Main), before any of WPF loads: a second
/// start finds the first, asks it to come to the front and ends at once, without building anything. A copy pointed at
/// other data (RIGSIGHT_DATA_DIR, for testing) runs alongside the normal one.
/// While the first is still opening, the request brings its loader to the front (StartupLoader); after, its window.
/// Until 1.29.1 this was decided only once the app had started WPF and the request did nothing until the window existed,
/// so a second click while it opened seemed to do nothing (the user, 2026-12-10).
/// </summary>
public static partial class SingleInstance
{
    private const string MutexName = @"Local\Rigsight.App";
    private const string ShowEventName = @"Local\Rigsight.App.Show";

    private static Mutex? _mutex;
    private static EventWaitHandle? _showEvent;
    private static Action? _onShow;

    /// <summary>
    /// True when this is the one copy (now or already). False: another copy has the data folder, and it was asked to come
    /// to the front; this one should end.
    /// </summary>
    public static bool Claim()
    {
        if (_mutex is not null) return true;
        string suffix = RigsightPaths.InstanceSuffix;
        var mutex = new Mutex(true, MutexName + suffix, out bool created);
        if (!created)
        {
            mutex.Dispose();
            // This start was the user's (a click), so it may hand the right to come to the front on to the first copy.
            AllowSetForegroundWindow(-1);
            try
            {
                using var ev = EventWaitHandle.OpenExisting(ShowEventName + suffix);
                ev.Set();
            }
            catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException)
            {
                Log.Write("app", $"Another copy is open but couldn't be asked to come to the front ({ex.GetType().Name})");
            }
            return false;
        }
        _mutex = mutex;
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName + suffix);
        var thread = new Thread(() =>
        {
            while (_showEvent.WaitOne())
            {
                // The loader while opening; the window once it's there (App sets that).
                if (!StartupLoader.BringToFront()) Volatile.Read(ref _onShow)?.Invoke();
            }
        })
        { IsBackground = true, Name = "ShowSignal" };
        thread.Start();
        return true;
    }

    /// <summary>What a second start's request does once the window is open (called on the signal's own thread).</summary>
    public static void OnShow(Action action) => Volatile.Write(ref _onShow, action);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);
}
