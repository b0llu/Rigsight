using System.Diagnostics;
using System.Globalization;
using Rigsight.Core;

namespace Rigsight.Services;

/// <summary>
/// How long opening took, written to the log once per start: until the window was first drawn, and until the page it
/// opens on had read its history and was drawn with it. Both are timed from the first start, the one before this that
/// only sets the memory setting (see Program.Main; it passes its start time on), and the line says when that was to the
/// millisecond, so it can be matched with the agent's "Opening the window, asked at" line. Steps on the way are timed from
/// the same moment, with the CPU used by the time the window was drawn.
/// </summary>
public static class OpeningTime
{
    /// <summary>The first start's time and CPU, handed to the start after it (see Program.Main).</summary>
    public const string FirstStartVariable = "RIGSIGHT_FIRST_START";

    // StartedAgain: only before 1.29.1, when the app started itself a second time for its memory setting.
    public enum Step { StartedAgain, SettingsRead, ShellBuilt, WindowBuilt, Shown, LoaderShown }

    private static readonly object Gate = new();
    private static long _drawnMs = -1, _filledMs = -1;
    private static double _cpuMs = -1;
    private static readonly long[] Steps = [-1, -1, -1, -1, -1, -1];
    private static string? _page;
    private static bool _logged;
    private static DateTime? _firstStart; // UTC
    private static double _firstCpuMs = -1;

    /// <summary>What the first start hands on: its start time (UTC ticks) and the CPU it used, in milliseconds.</summary>
    public static string FirstStartValue()
    {
        using var self = Process.GetCurrentProcess();
        return string.Create(CultureInfo.InvariantCulture, $"{self.StartTime.ToUniversalTime().Ticks};{self.TotalProcessorTime.TotalMilliseconds:0}");
    }

    /// <summary>
    /// The second start, with what the first one handed on (null when there was none: this is the first start, as in the
    /// tests or when starting again failed). Called as Main begins.
    /// </summary>
    public static void TakeFirstStart(string? value)
    {
        if (Parse(value) is not { } first) return;
        lock (Gate)
        {
            _firstStart = first.StartUtc;
            _firstCpuMs = first.CpuMs;
            Steps[(int)Step.StartedAgain] = Since(DateTime.UtcNow);
        }
    }

    internal static (DateTime StartUtc, double CpuMs)? Parse(string? value)
    {
        if (value?.Split(';') is not [var ticks, var cpu]) return null;
        if (!long.TryParse(ticks, NumberStyles.None, CultureInfo.InvariantCulture, out long t) || t <= 0 || t > DateTime.MaxValue.Ticks) return null;
        if (!double.TryParse(cpu, NumberStyles.Float, CultureInfo.InvariantCulture, out double c) || c < 0) return null;
        return (new DateTime(t, DateTimeKind.Utc), c);
    }

    // When the count starts: the first start when there was one, else this process's own start.
    private static DateTime? Start()
    {
        if (_firstStart is { } first) return first;
        try
        {
            using var self = Process.GetCurrentProcess();
            return self.StartTime.ToUniversalTime();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return null;
        }
    }

    private static long Since(DateTime nowUtc) => Start() is { } start ? (long)(nowUtc - start).TotalMilliseconds : -1;

    /// <summary>A step on the way was reached (the settings are read on a thread of their own).</summary>
    public static void Reached(Step step)
    {
        long ms = Since(DateTime.UtcNow);
        lock (Gate)
        {
            if (Steps[(int)step] < 0) Steps[(int)step] = ms;
        }
    }

    /// <summary>The window's first frame is on screen.</summary>
    public static void WindowDrawn()
    {
        long ms = Since(DateTime.UtcNow);
        double cpu = OwnCpuMs();
        lock (Gate)
        {
            if (_drawnMs < 0) { _drawnMs = ms; _cpuMs = cpu; }
            WriteOnce();
        }
    }

    /// <summary>The page the window opened on has read its history and been drawn with it.</summary>
    public static void PageFilled(string page)
    {
        long ms = Since(DateTime.UtcNow);
        lock (Gate)
        {
            if (_filledMs >= 0) return;
            _filledMs = ms;
            _page = page;
            WriteOnce();
        }
    }

    private static double OwnCpuMs()
    {
        try
        {
            using var self = Process.GetCurrentProcess();
            return self.TotalProcessorTime.TotalMilliseconds;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return -1;
        }
    }

    // Once both are known, whichever came last.
    private static void WriteOnce()
    {
        if (_logged || _drawnMs < 0 || _filledMs < 0) return;
        _logged = true;
        // What .NET had to compile while opening (the rest was compiled ahead, see PublishReadyToRunComposite): a few
        // hundred methods is expected; thousands means the build's ahead-of-time image wasn't used.
        long methods = System.Runtime.JitInfo.GetCompiledMethodCount();
        double compileMs = System.Runtime.JitInfo.GetCompilationTime().TotalMilliseconds;
        var start = Start()?.ToLocalTime();
        Log.Write("app", Line(_page ?? "", _drawnMs, _filledMs, methods, compileMs, start, _firstStart is not null, Steps, _cpuMs, _firstCpuMs));
    }

    /// <summary>
    /// The log line. The part up to the compile figures reads as it did before 1.27 (the E2E reads it); the start time, the
    /// steps (-1 = not reached: left out) and the CPU follow.
    /// </summary>
    internal static string Line(string page, long drawnMs, long filledMs, long methods, double compileMs, DateTime? startLocal, bool startedAgain,
        IReadOnlyList<long> steps, double cpuMs, double firstCpuMs)
    {
        var line = string.Create(CultureInfo.InvariantCulture,
            $"Opened on {page}: the window was drawn after {drawnMs} ms, the page with its history after {Math.Max(filledMs, drawnMs)} ms ({methods} methods compiled while opening, {compileMs:0} ms of it)");
        var parts = new List<string>();
        void Add(Step step, string words) { if ((int)step < steps.Count && steps[(int)step] >= 0) parts.Add($"{words} at {steps[(int)step]} ms"); }
        if (startedAgain) Add(Step.StartedAgain, "started again for its memory setting");
        Add(Step.LoaderShown, "loader shown");
        Add(Step.SettingsRead, "settings read");
        Add(Step.ShellBuilt, "pages' model built");
        Add(Step.WindowBuilt, "window built");
        Add(Step.Shown, "shown");
        string from = startedAgain ? "the first start" : "its start";
        line += startLocal is { } at ? $"; counted from {from} at {at.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)}" : $"; counted from {from}";
        if (parts.Count > 0) line += ": " + string.Join(", ", parts);
        if (cpuMs >= 0)
        {
            double total = cpuMs + Math.Max(firstCpuMs, 0);
            line += string.Create(CultureInfo.InvariantCulture, $"; {total:0} ms of CPU by the drawing");
            if (startedAgain && firstCpuMs >= 0) line += string.Create(CultureInfo.InvariantCulture, $" ({firstCpuMs:0} ms of it in the first start)");
        }
        return line;
    }
}
