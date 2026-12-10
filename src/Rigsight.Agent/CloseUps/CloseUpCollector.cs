using System.Diagnostics;
using Rigsight.Agent.Drivers;
using Rigsight.Core;
using Rigsight.Core.CloseUps;
using Rigsight.Core.Drivers;
using Rigsight.Core.Games;

namespace Rigsight.Agent.CloseUps;

/// <summary>
/// Holds a close-up's events while it records (issue #20). The busy kinds (thread switches, samples) are held only for
/// the last couple of seconds and kept around the moments that matter: a slow frame of the game, a driver call of 1 ms or
/// more, a mark, a sound dropout. The game's main thread's own switches and samples, the drivers' calls and the game's
/// drive reads are kept throughout. Memory is bounded: past <see cref="MaxKept"/> of one kind, more are dropped and
/// counted as lost. Called from the traces' threads and the frames trace's, under one lock.
/// </summary>
internal sealed class CloseUpCollector
{
    /// <summary>How far back the busy kinds are held, so a moment found at its end can keep what led to it.</summary>
    private const double RingSec = 2.0;
    /// <summary>Kept around a moment: this long before its start and after its end.</summary>
    private const double BeforeSec = 0.6, AfterSec = 0.25;
    /// <summary>The most of one kind kept; past it the rest are counted as lost.</summary>
    internal const int MaxKept = 3_000_000;
    /// <summary>Driver calls shorter than this aren't kept (they add nothing a frame could feel).</summary>
    private const double CallFloorMs = 0.05;

    private readonly Lock _gate = new();
    private readonly CloseUpCapture _c;
    private readonly long _ringTicks, _before, _after;
    private readonly Queue<CuSwitch> _switches = new();
    private readonly Queue<CuReady> _readies = new();
    private readonly Queue<CuSample> _samples = new();
    private readonly List<(long From, long To)> _pending = [];
    private long _keptSwitchesTo, _keptReadiesTo, _keptSamplesTo, _newest, _dropped;

    // The game's frames as they come, to find slow ones while recording.
    private readonly Dictionary<ulong, (long Last, int Count)> _chains = [];
    private readonly Dictionary<int, int> _presentThreads = [];
    private readonly Queue<double> _recent = new();
    private readonly double[] _sorted = new double[StutterFinder.Window];
    private ulong _chain;
    private int _mainTid;

    // Address to module: the kernel's drivers, and the game's own modules from its image events.
    private ModuleMap _kernel = ModuleMap.Empty;
    private readonly List<(ulong Base, ulong Size, int Module)> _gameImages = [];
    private bool _imagesSorted;

    public CloseUpCollector(CloseUpCapture capture)
    {
        _c = capture;
        _ringTicks = (long)(RingSec * capture.Frequency);
        _before = (long)(BeforeSec * capture.Frequency);
        _after = (long)(AfterSec * capture.Frequency);
    }

    public CloseUpCapture Capture => _c;
    public int MainTid { get { lock (_gate) return _mainTid; } }
    public int SlowFrames { get; private set; }
    public int LongCalls { get; private set; }
    public int Marks { get; private set; }

    public void SetKernelModules(ModuleMap map)
    {
        lock (_gate) _kernel = map;
    }

    // ── Kept throughout ───────────────────────────────────────────────────

    public void Present(int pid, int tid, ulong chain, long qpc)
    {
        if (pid != _c.GamePid) return;
        lock (_gate)
        {
            if (_c.Presents.Count >= MaxKept) { _dropped++; return; }
            _c.Presents.Add(new CuPresent(qpc, pid, tid, chain));
            _presentThreads[tid] = _presentThreads.GetValueOrDefault(tid) + 1;
            var (last, count) = _chains.GetValueOrDefault(chain);
            _chains[chain] = (qpc, count + 1);
            if (_chain == 0 || count + 1 > _chains.GetValueOrDefault(_chain).Count + 30) _chain = chain;
            if (_mainTid == 0 && _c.Presents.Count >= 60) _mainTid = _presentThreads.MaxBy(kv => kv.Value).Key;
            if (chain != _chain || last == 0) return;
            double ms = _c.Ms(qpc - last);
            if (ms >= StutterFinder.PauseMs) { _recent.Clear(); return; }
            if (_recent.Count == StutterFinder.Window)
            {
                _recent.CopyTo(_sorted, 0);
                Array.Sort(_sorted);
                double usual = (_sorted[StutterFinder.Window / 2 - 1] + _sorted[StutterFinder.Window / 2]) / 2;
                if (StutterFinder.IsStutter(ms, usual))
                {
                    SlowFrames++;
                    KeepAround(last, qpc);
                }
                _recent.Dequeue();
            }
            _recent.Enqueue(ms);
        }
    }

    public void Call(long start, long end, int cpu, string driver, bool isr)
    {
        double ms = _c.Ms(end - start);
        if (ms < CallFloorMs) return;
        lock (_gate)
        {
            Newest(end);
            if (_c.Calls.Count >= MaxKept) { _dropped++; return; }
            _c.Calls.Add(new CuCall(start, end, cpu, _c.Driver(driver), isr));
            if (ms >= CloseUpAnalysis.LongCallMs)
            {
                LongCalls++;
                // The samples on that core during it (what ran inside), and the moment around it for a recording of the whole PC.
                foreach (var s in _samples)
                    if (s.Cpu == cpu && s.Qpc >= start && s.Qpc <= end && !IsMain(s.Tid)) AddSample(s);
                if (_c.GamePid == 0) KeepAround(start, end);
            }
        }
    }

    public void Read(long start, long end, int tid, int pid, uint bytes, bool write, ulong file)
    {
        lock (_gate)
        {
            if (pid < 0) pid = _c.ThreadPid.GetValueOrDefault(tid, -1);
            if (_c.Reads.Count >= MaxKept) { _dropped++; return; }
            _c.Reads.Add(new CuIo(start, end, tid, pid, bytes, write, file));
        }
    }

    public void Fault(long start, long end, int tid, uint bytes, ulong file)
    {
        lock (_gate)
        {
            int pid = _c.ThreadPid.GetValueOrDefault(tid, -1);
            if (pid != _c.GamePid || _c.GamePid == 0) return;
            if (_c.Faults.Count >= MaxKept) { _dropped++; return; }
            _c.Faults.Add(new CuIo(start, end, tid, pid, bytes, false, file));
        }
    }

    public void Compile(long start, long end, int tid, int pid)
    {
        lock (_gate) _c.Compiles.Add(new CuSpan(start, end, tid, pid, CuSpanKind.Compile));
    }

    public void Point(CuPoint p)
    {
        lock (_gate)
        {
            if (_c.Points.Count >= MaxKept) { _dropped++; return; }
            _c.Points.Add(p);
            if (p.Kind == CuPointKind.Mark) Marks++;
            if (p.Kind is CuPointKind.Mark or CuPointKind.SoundLost) KeepAround(p.Qpc - (long)(p.Value * _c.Frequency / 1000), p.Qpc);
        }
    }

    public void Thread(int tid, int pid, ulong startAddress)
    {
        lock (_gate)
        {
            _c.ThreadPid[tid] = pid;
            if (startAddress != 0 && Module(pid, startAddress) is int m and > 0) _c.ThreadStart[tid] = m;
        }
    }

    public void Image(int pid, ulong imageBase, ulong size, string path)
    {
        if (pid != _c.GamePid || _c.GamePid == 0 || size == 0) return;
        lock (_gate)
        {
            int m = _c.Module(Path.GetFileName(path).ToLowerInvariant(), path);
            _gameImages.Add((imageBase, size, m));
            _imagesSorted = false;
        }
    }

    public void FileName(ulong fileObject, string name)
    {
        if (fileObject == 0 || name.Length == 0) return;
        lock (_gate) _c.Files[fileObject] = name;
    }

    // ── Held for the last seconds, kept around moments ────────────────────

    public void Switch(long qpc, int cpu, int newTid, int oldTid, CuState state, byte reason)
    {
        var s = new CuSwitch(qpc, cpu, newTid, oldTid, state, reason);
        lock (_gate)
        {
            Newest(qpc);
            if (IsMain(newTid) || IsMain(oldTid)) Keep(_c.Switches, s);
            _switches.Enqueue(s);
            Trim(_switches, x => x.Qpc);
        }
    }

    public void Ready(long qpc, int cpu, int tid, int byTid, bool fromDpc)
    {
        var r = new CuReady(qpc, cpu, tid, byTid, fromDpc);
        lock (_gate)
        {
            Newest(qpc);
            if (IsMain(tid)) Keep(_c.Readies, r);
            _readies.Enqueue(r);
            Trim(_readies, x => x.Qpc);
        }
    }

    /// <summary>A sample with its stack (addresses, innermost first), resolved to modules now while the game's images are known.</summary>
    public void Sample(long qpc, int cpu, int tid, ReadOnlySpan<ulong> stack)
    {
        lock (_gate)
        {
            int pid = _c.ThreadPid.GetValueOrDefault(tid, -1);
            var modules = new List<int>(4);
            foreach (ulong a in stack)
            {
                int m = Module(pid, a);
                if (m > 0 && !modules.Contains(m)) modules.Add(m);
                if (modules.Count >= 8) break;
            }
            var s = new CuSample(qpc, cpu, tid, [.. modules]);
            Newest(qpc);
            if (IsMain(tid)) Keep(_c.Samples, s);
            _samples.Enqueue(s);
            Trim(_samples, x => x.Qpc);
        }
    }

    private bool IsMain(int tid) => _mainTid != 0 && tid == _mainTid;

    private void AddSample(CuSample s)
    {
        if (s.Qpc <= _keptSamplesTo && _c.Samples.Count > 0 && _c.Samples[^1].Qpc >= s.Qpc) return;
        Keep(_c.Samples, s);
    }

    /// <summary>A moment from <paramref name="from"/> to <paramref name="to"/>: what is held from a little before it is kept now, and what comes up to a little after it once it has come.</summary>
    private void KeepAround(long from, long to)
    {
        _pending.Add((from - _before, to + _after));
        Flush();
    }

    /// <summary>Keeps what the held kinds have of each waiting moment, up to the newest event; a moment is done once events have passed its end.</summary>
    private void Flush()
    {
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            var (from, to) = _pending[i];
            long upTo = Math.Min(to, _newest);
            // The main thread's own are kept as they come, so they are left out here.
            foreach (var s in _switches)
                if (s.Qpc >= from && s.Qpc <= upTo && s.Qpc > _keptSwitchesTo && !IsMain(s.NewTid) && !IsMain(s.OldTid)) Keep(_c.Switches, s);
            foreach (var r in _readies)
                if (r.Qpc >= from && r.Qpc <= upTo && r.Qpc > _keptReadiesTo && !IsMain(r.Tid)) Keep(_c.Readies, r);
            foreach (var s in _samples)
                if (s.Qpc >= from && s.Qpc <= upTo && s.Qpc > _keptSamplesTo && !IsMain(s.Tid)) Keep(_c.Samples, s);
            _keptSwitchesTo = Math.Max(_keptSwitchesTo, upTo);
            _keptReadiesTo = Math.Max(_keptReadiesTo, upTo);
            _keptSamplesTo = Math.Max(_keptSamplesTo, upTo);
            if (_newest >= to) _pending.RemoveAt(i);
        }
    }

    private void Newest(long qpc)
    {
        if (qpc <= _newest) return;
        _newest = qpc;
        if (_pending.Count > 0 && _pending.Exists(p => p.To <= qpc)) Flush();
    }

    private void Keep<T>(List<T> list, T item)
    {
        if (list.Count >= MaxKept) { _dropped++; return; }
        list.Add(item);
    }

    private void Trim<T>(Queue<T> q, Func<T, long> at)
    {
        while (q.Count > 0 && _newest - at(q.Peek()) > _ringTicks) q.Dequeue();
    }

    /// <summary>A code address's module number: the kernel's drivers, or one of the game's own modules (0: not known).</summary>
    private int Module(int pid, ulong address)
    {
        if (address >= 0xFFFF800000000000)
        {
            string file = _kernel.Find(address);
            return file.Length == 0 ? 0 : _c.Module(file, file);
        }
        if (pid != _c.GamePid || _gameImages.Count == 0) return 0;
        if (!_imagesSorted)
        {
            _gameImages.Sort((a, b) => a.Base.CompareTo(b.Base));
            _imagesSorted = true;
        }
        int lo = 0, hi = _gameImages.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (_gameImages[mid].Base <= address) { found = mid; lo = mid + 1; } else hi = mid - 1;
        }
        return found >= 0 && address - _gameImages[found].Base < _gameImages[found].Size ? _gameImages[found].Module : 0;
    }

    /// <summary>After Stop: everything waiting kept, names filled in, the drop count added to what Windows lost.</summary>
    public CloseUpCapture Finish()
    {
        lock (_gate)
        {
            _newest = long.MaxValue;
            Flush();
            _c.Lost += _dropped;
            var pids = new HashSet<int>(_c.ThreadPid.Values) { _c.GamePid };
            foreach (int pid in pids)
                if (pid > 4 && !_c.ProcessName.ContainsKey(pid) && ProcessFile(pid) is { } name) _c.ProcessName[pid] = name;
            foreach (var d in _c.Drivers)
                if (d.Length > 0 && !_c.Makers.ContainsKey(d) && DriverMaker(d) is { } maker) _c.Makers[d] = maker;
            return _c;
        }
    }

    private static string? ProcessFile(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName + ".exe";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    private static string? DriverMaker(string file)
    {
        try
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", file);
            if (!File.Exists(path)) return null;
            string? company = FileVersionInfo.GetVersionInfo(path).CompanyName?.Trim();
            return string.IsNullOrEmpty(company) ? null : company;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
