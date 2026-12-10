using Rigsight.Core.Games;

namespace Rigsight.Core.CloseUps;

/// <summary>
/// Works a close-up out (issue #20). For a game: its frames from the present calls, the slow ones by the stutter rule,
/// and for each slow frame what the game's main thread (the one presenting) did with its time, from Windows' own record
/// of every switch between threads: running, waiting for a free core, waiting and woken by the GPU, the drive or
/// another of the game's threads, a driver's call on its core. A part is put down only when an event says so; the rest
/// is <see cref="TimePart.NotKnown"/>. Extra time is a slow frame's part minus the same part in the recording's smooth
/// frames, so it compares like with like. For every close-up: Windows' shared drivers with delays of 1 ms or more, and
/// the drivers whose code the samples caught running inside them (seen, never "caused").
/// </summary>
public static class CloseUpAnalysis
{
    /// <summary>A frame is slow at 2.5 times the usual and 8 ms longer; 2 seconds or more is a pause (loading), see <see cref="StutterFinder"/>.</summary>
    public const double PauseMs = StutterFinder.PauseMs;
    /// <summary>A driver call this long or longer is a delay worth naming.</summary>
    public const double LongCallMs = 1.0;
    /// <summary>The window drawn around a moment.</summary>
    public const double WindowMs = 300;
    /// <summary>Fewer slow frames than this and the extra time isn't compared ("too soon to say").</summary>
    public const int FewestSlow = 5;
    /// <summary>A recording that lost more than this share of its events is said to be incomplete.</summary>
    public const double LostShare = 0.01;

    public static CloseUpReport Make(CloseUpCapture c)
    {
        long startMs = (long)Math.Round(c.UnixMs(c.StartQpc)), endMs = (long)Math.Round(c.UnixMs(c.EndQpc));
        var common = new CloseUpReport
        {
            StartMs = startMs, EndMs = endMs, Game = c.GamePid != 0 ? c.GameName : null, GameApp = c.GameApp, GamePath = c.GamePid != 0 ? c.GamePath : null, End = c.End,
            CostCpuPct = Math.Round(c.CostCpuPct, 2), CostMemoryMb = Math.Round(c.CostMemoryMb), FpsBefore = Math.Round(c.FpsBefore),
            Events = c.Events, Lost = c.Lost, Missing = [.. c.Missing.Order()],
        };
        if (c.End == CloseUpEnd.Failed) return common with { Outcome = CloseUpOutcome.Failed };

        c.Calls.Sort((a, b) => a.Start.CompareTo(b.Start));
        c.Samples.Sort((a, b) => a.Qpc.CompareTo(b.Qpc));
        c.Switches.Sort((a, b) => a.Qpc.CompareTo(b.Qpc));
        c.Readies.Sort((a, b) => a.Qpc.CompareTo(b.Qpc));
        var drivers = DriversSeen(c);
        bool incomplete = c.Events > 0 && c.Lost > c.Events * LostShare;

        if (c.GamePid == 0 || c.Presents.Count(p => p.Pid == c.GamePid) < 10)
        {
            var moments = MomentsOf(c);
            return common with
            {
                Game = c.GamePid != 0 ? c.GameName : null, Drivers = drivers, Moments = moments,
                Outcome = incomplete ? CloseUpOutcome.Incomplete : moments.Count > 0 ? CloseUpOutcome.Moments : CloseUpOutcome.Quiet,
            };
        }

        var game = new GameFrames(c);
        var thread = new MainThread(c, game.MainTid);
        var slow = new List<SlowFrame>();
        var extra = new double[Parts.Count];
        var smooth = Smooth(game, thread);
        foreach (var f in game.Slow)
        {
            var parts = thread.Parts(f.Start, f.End);
            var e = ExtraOf(parts, smooth, f.Ms - f.Usual);
            for (int i = 0; i < Parts.Count; i++) extra[i] += e[i];
            slow.Add(new SlowFrame
            {
                AtMs = (long)Math.Round(c.UnixMs(f.End)), Ms = Math.Round(f.Ms, 1), UsualMs = Math.Round(f.Usual, 1),
                Extra = [.. e.Select(v => Math.Round(v, 2))],
                CpuIn = thread.CpuIn(f.Start, f.End, parts[(int)TimePart.Cpu] + parts[(int)TimePart.Driver], game.Exe, game.Folder),
                Seen = SeenAround(c, game, f.Start, f.End),
                FromMs = 0, ToMs = 0, Lanes = [],
            });
            var (from, to, lanes) = LanesOf(c, game, thread, f.Start, f.End);
            slow[^1] = slow[^1] with { FromMs = from, ToMs = to, Lanes = lanes };
        }

        double notKnown = extra[(int)TimePart.NotKnown], total = extra.Sum();
        var outcome = incomplete ? CloseUpOutcome.Incomplete
            : slow.Count == 0 ? CloseUpOutcome.NoSlowFrames
            : slow.Count < FewestSlow ? CloseUpOutcome.TooFew
            : total > 0 && notKnown / total > 0.6 ? CloseUpOutcome.NotClear
            : CloseUpOutcome.Found;
        return common with
        {
            Outcome = outcome, UsualMs = Math.Round(game.Usual, 2), Frames = game.Frames, Pauses = game.Pauses,
            Fps = game.Usual > 0 ? Math.Round(1000 / game.Usual) : 0,
            Extra = [.. extra.Select(v => Math.Round(v, 1))], Smooth = [.. smooth.Select(v => Math.Round(v, 2))],
            Slow = slow, Drivers = drivers,
            // What the person marked and the sound dropping out, as on a recording without a game.
            Moments = [.. MomentsOf(c).Where(m => m.Kind != MomentKind.DriverDelay)],
        };
    }

    // ── The game's frames ─────────────────────────────────────────────────

    internal readonly record struct Frame(long Start, long End, double Ms, double Usual);

    /// <summary>The game's frames from its busiest swap chain, and which are slow, smooth or pauses.</summary>
    internal sealed class GameFrames
    {
        public readonly List<Frame> All = [], Slow = [], Smooth = [];
        public readonly int MainTid, Frames, Pauses;
        public readonly double Usual;
        public readonly string? Exe, Folder;

        public GameFrames(CloseUpCapture c)
        {
            var mine = c.Presents.Where(p => p.Pid == c.GamePid).ToList();
            ulong chain = mine.GroupBy(p => p.Chain).OrderByDescending(g => g.Count()).First().Key;
            var presents = mine.Where(p => p.Chain == chain).OrderBy(p => p.Qpc).ToList();
            MainTid = presents.GroupBy(p => p.Tid).OrderByDescending(g => g.Count()).First().Key;
            Exe = c.ProcessName.GetValueOrDefault(c.GamePid);
            foreach (var m in c.Modules)
                if (Exe is not null && string.Equals(m.File, Exe, StringComparison.OrdinalIgnoreCase) && m.Path.Contains('\\'))
                {
                    Folder = Path.GetDirectoryName(m.Path) + "\\";
                    break;
                }

            var recent = new Queue<double>();
            var sorted = new double[StutterFinder.Window];
            var all = new List<double>();
            for (int i = 1; i < presents.Count; i++)
            {
                long s = presents[i - 1].Qpc, e = presents[i].Qpc;
                double ms = c.Ms(e - s);
                if (ms <= 0) continue;
                Frames++;
                if (ms >= PauseMs)
                {
                    Pauses++;
                    recent.Clear();
                    continue;
                }
                all.Add(ms);
                if (recent.Count == StutterFinder.Window)
                {
                    recent.CopyTo(sorted, 0);
                    Array.Sort(sorted);
                    double usual = (sorted[StutterFinder.Window / 2 - 1] + sorted[StutterFinder.Window / 2]) / 2;
                    var f = new Frame(s, e, ms, usual);
                    All.Add(f);
                    if (StutterFinder.IsStutter(ms, usual)) Slow.Add(f);
                    else if (ms <= usual * 1.25) Smooth.Add(f);
                    recent.Dequeue();
                }
                recent.Enqueue(ms);
            }
            all.Sort();
            Usual = all.Count == 0 ? 0 : all[all.Count / 2];
        }
    }

    /// <summary>The parts of a smooth frame: the average over up to 300 of them, spread through the recording.</summary>
    private static double[] Smooth(GameFrames game, MainThread thread)
    {
        var sum = new double[Parts.Count];
        if (game.Smooth.Count == 0) return sum;
        int step = Math.Max(1, game.Smooth.Count / 300), n = 0;
        for (int i = 0; i < game.Smooth.Count; i += step, n++)
        {
            var p = thread.Parts(game.Smooth[i].Start, game.Smooth[i].End);
            for (int k = 0; k < Parts.Count; k++) sum[k] += p[k];
        }
        for (int k = 0; k < Parts.Count; k++) sum[k] /= n;
        return sum;
    }

    /// <summary>
    /// A slow frame's extra time by part: each part over the smooth frame's, at least 0. When the parts over add up to
    /// more than the frame's extra time (a smooth frame spent less on one part and more on another), they are scaled down
    /// to it; when they add up to less, the rest is not known.
    /// </summary>
    internal static double[] ExtraOf(double[] parts, double[] smooth, double extraMs)
    {
        var e = new double[Parts.Count];
        if (extraMs <= 0) return e;
        double sum = 0;
        for (int k = 0; k < Parts.Count; k++)
        {
            e[k] = Math.Max(0, parts[k] - smooth[k]);
            sum += e[k];
        }
        if (sum > extraMs)
            for (int k = 0; k < Parts.Count; k++) e[k] *= extraMs / sum;
        else e[(int)TimePart.NotKnown] += extraMs - sum;
        return e;
    }

    // ── The game's main thread ────────────────────────────────────────────

    internal readonly record struct Segment(long Start, long End, TimePart TimePart, int Cpu, string? Name);

    /// <summary>The main thread's time, cut into stretches by what it was doing (from the thread switches).</summary>
    internal sealed class MainThread
    {
        private readonly CloseUpCapture _c;
        private readonly int _tid;
        public readonly List<Segment> Segments = [];

        public MainThread(CloseUpCapture c, int tid)
        {
            _c = c;
            _tid = tid;
            long onSince = -1, offSince = -1;
            int onCpu = 0;
            CuState state = CuState.Waiting;
            byte reason = 0;
            int ready = FirstReadyIndex(0);
            foreach (var s in c.Switches)
            {
                if (s.NewTid == tid)
                {
                    if (offSince >= 0) AddOff(offSince, s.Qpc, state, reason, ref ready);
                    onSince = s.Qpc;
                    onCpu = s.Cpu;
                    offSince = -1;
                }
                else if (s.OldTid == tid && onSince >= 0)
                {
                    AddRun(onSince, s.Qpc, onCpu);
                    onSince = -1;
                    offSince = s.Qpc;
                    state = s.OldState;
                    reason = s.OldWaitReason;
                }
            }
            if (onSince >= 0) AddRun(onSince, c.EndQpc, onCpu);
        }

        private int FirstReadyIndex(long qpc)
        {
            int lo = 0, hi = _c.Readies.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (_c.Readies[mid].Qpc < qpc) lo = mid + 1; else hi = mid;
            }
            return lo;
        }

        /// <summary>A run on a core, with the drivers' calls on that core taken out as their own part.</summary>
        private void AddRun(long from, long to, int cpu)
        {
            long at = from;
            foreach (var call in CallsOn(cpu, from, to))
            {
                long s = Math.Max(call.Start, from), e = Math.Min(call.End, to);
                if (e <= s) continue;
                if (s > at) Segments.Add(new Segment(at, s, TimePart.Cpu, cpu, null));
                Segments.Add(new Segment(s, e, TimePart.Driver, cpu, _c.Drivers[call.Driver]));
                at = e;
            }
            if (to > at) Segments.Add(new Segment(at, to, TimePart.Cpu, cpu, null));
        }

        private IEnumerable<CuCall> CallsOn(int cpu, long from, long to)
        {
            int i = FirstCall(_c.Calls, from - _c.Frequency / 10);
            for (; i < _c.Calls.Count && _c.Calls[i].Start < to; i++)
                if (_c.Calls[i].Cpu == cpu && _c.Calls[i].End > from) yield return _c.Calls[i];
        }

        /// <summary>
        /// Off its core: pushed off with work left (waiting for a free core), or waiting for something; then from the moment
        /// it was made ready, waiting for a free core again. What it waited for is the one that made it ready.
        /// </summary>
        private void AddOff(long from, long to, CuState state, byte reason, ref int ready)
        {
            if (state is CuState.Ready or CuState.Standby or CuState.DeferredReady)
            {
                Segments.Add(new Segment(from, to, TimePart.Core, -1, null));
                return;
            }
            while (ready < _c.Readies.Count && _c.Readies[ready].Qpc <= from) ready++;
            int found = -1;
            for (int i = ready; i < _c.Readies.Count && _c.Readies[i].Qpc <= to; i++)
                if (_c.Readies[i].Tid == _tid) { found = i; break; }
            if (found < 0)
            {
                Segments.Add(new Segment(from, to, WaitedFor(reason, from, to, null), -1, null));
                return;
            }
            var r = _c.Readies[found];
            var (part, name) = Cause(r, reason, from);
            Segments.Add(new Segment(from, r.Qpc, part, -1, name));
            if (to > r.Qpc) Segments.Add(new Segment(r.Qpc, to, TimePart.Core, -1, null));
            ready = found + 1;
        }

        /// <summary>What a wait was for, from the one that ended it.</summary>
        private (TimePart, string?) Cause(CuReady r, byte reason, long waitFrom)
        {
            var waited = WaitedFor(reason, waitFrom, r.Qpc, null);
            if (waited == TimePart.Drive) return (TimePart.Drive, null);
            if (r.FromDpc)
            {
                foreach (var call in CallsOn(r.Cpu, r.Qpc - _c.Frequency / 1000, r.Qpc + _c.Frequency / 10000))
                {
                    string file = _c.Drivers[call.Driver];
                    if (CloseUpNames.IsGraphicsKernel(file)) return (TimePart.Gpu, file);
                    if (CloseUpNames.IsStorage(file)) return (TimePart.Drive, file);
                }
                return (TimePart.NotKnown, null);
            }
            int pid = _c.ThreadPid.GetValueOrDefault(r.ByTid, -1);
            var start = _c.ThreadStart.TryGetValue(r.ByTid, out int m) ? _c.Modules[m] : default;
            if (CloseUpNames.IsGraphicsUser(start.File) || CloseUpNames.IsGraphicsKernel(start.File)) return (TimePart.Gpu, start.File);
            if (pid == _c.GamePid) return (TimePart.Game, null);
            return (TimePart.NotKnown, pid > 0 ? _c.ProcessName.GetValueOrDefault(pid) : null);
        }

        /// <summary>Memory read back from the drive, or a read of its own, while it waited: the drive.</summary>
        private TimePart WaitedFor(byte reason, long from, long to, string? _)
        {
            if (reason is 2 or 9) return TimePart.Drive; // PageIn, WrPageIn
            foreach (var f in _c.Faults)
                if (f.Tid == _tid && f.Start < to && f.End > from) return TimePart.Drive;
            foreach (var d in _c.Reads)
                if (d.Tid == _tid && d.Start < to && d.End > from) return TimePart.Drive;
            return TimePart.NotKnown;
        }

        /// <summary>Its time from <paramref name="from"/> to <paramref name="to"/> by part (ms); time no switch covers is not known.</summary>
        public double[] Parts(long from, long to)
        {
            var p = new double[CloseUps.Parts.Count];
            long covered = 0;
            foreach (var s in Within(from, to))
            {
                long a = Math.Max(s.Start, from), b = Math.Min(s.End, to);
                if (b <= a) continue;
                p[(int)s.TimePart] += _c.Ms(b - a);
                covered += b - a;
            }
            p[(int)TimePart.NotKnown] += _c.Ms(Math.Max(0, to - from - covered));
            return p;
        }

        public IEnumerable<Segment> Within(long from, long to)
        {
            int lo = 0, hi = Segments.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (Segments[mid].End <= from) lo = mid + 1; else hi = mid;
            }
            for (int i = lo; i < Segments.Count && Segments[i].Start < to; i++) yield return Segments[i];
        }

        /// <summary>Where its CPU time between the two was seen, by the samples on it, scaled to <paramref name="cpuMs"/>.</summary>
        public List<CpuIn> CpuIn(long from, long to, double cpuMs, string? exe, string? folder)
        {
            var counts = new Dictionary<(CpuWho, string), (int N, string File)>();
            int total = 0;
            int i = FirstSample(_c.Samples, from);
            for (; i < _c.Samples.Count && _c.Samples[i].Qpc < to; i++)
            {
                var s = _c.Samples[i];
                if (s.Tid != _tid || s.Modules.Length == 0) continue;
                var m = _c.Modules[s.Modules[0]];
                var (who, name) = CloseUpNames.Who(m, exe, folder);
                var key = (who, name);
                counts[key] = (counts.GetValueOrDefault(key).N + 1, m.File);
                total++;
            }
            if (total == 0 || cpuMs <= 0) return [];
            return [.. counts.OrderByDescending(kv => kv.Value.N)
                .Select(kv => new CpuIn(kv.Key.Item1, kv.Key.Item2, kv.Value.File, Math.Round(cpuMs * kv.Value.N / total, 1)))];
        }
    }

    // ── Around a slow frame ───────────────────────────────────────────────

    /// <summary>What else happened in a slow frame, or just before it.</summary>
    private static List<Seen> SeenAround(CloseUpCapture c, GameFrames game, long from, long to)
    {
        var seen = new List<Seen>();
        long sec = c.Frequency;
        double compile = 0;
        int compiles = 0;
        foreach (var s in c.Compiles)
            if (s.Pid == c.GamePid && s.Start < to && s.End > from)
            {
                compile += c.Ms(Math.Min(s.End, to) - Math.Max(s.Start, from));
                compiles++;
            }
        if (compiles > 0) seen.Add(new Seen(SeenKind.Compile, Math.Round(compile, 1), Count: compiles));

        CuIo? longest = null;
        foreach (var d in c.Reads)
            if (d.Pid == c.GamePid && !d.Write && d.Start < to && d.End > from && (longest is null || d.End - d.Start > longest.Value.End - longest.Value.Start))
                longest = d;
        if (longest is { } read)
            seen.Add(new Seen(SeenKind.Read, Math.Round(c.Ms(read.End - read.Start), 1), read.Bytes, 1, c.Files.TryGetValue(read.File, out var path) ? Path.GetFileName(path) : null));

        int faults = 0;
        long faultBytes = 0;
        double faultMs = 0;
        foreach (var f in c.Faults)
            if (f.Pid == c.GamePid && f.Start < to && f.End > from)
            {
                faults++;
                faultBytes += f.Bytes;
                faultMs += c.Ms(f.End - f.Start);
            }
        if (faults > 0) seen.Add(new Seen(SeenKind.MemoryBack, Math.Round(faultMs, 1), faultBytes, faults));

        foreach (var p in c.Points)
        {
            double before = c.Ms(from - p.Qpc);
            switch (p.Kind)
            {
                case CuPointKind.Trim when p.Pid == c.GamePid && p.Qpc <= to && p.Qpc >= from - sec:
                    seen.Add(new Seen(SeenKind.Trim, Bytes: p.Value, BeforeMs: Math.Round(Math.Max(0, before))));
                    break;
                case CuPointKind.LeftDirect when p.Qpc <= to && p.Qpc >= from - sec * 3 / 2:
                    seen.Add(new Seen(SeenKind.LeftDirect, Name: p.Text, BeforeMs: Math.Round(Math.Max(0, before))));
                    break;
                case CuPointKind.InputLate when p.Qpc <= to && p.Qpc >= from - sec / 2 && Matches(p.Text, game.Exe):
                    seen.Add(new Seen(SeenKind.InputLate, p.Value));
                    break;
            }
        }
        var limit = c.Points.Where(p => p.Kind == CuPointKind.GpuLimit && p.Qpc <= to && p.Qpc >= to - 2 * sec).OrderByDescending(p => p.Qpc).FirstOrDefault();
        if (limit.Value != 0) seen.Add(new Seen(SeenKind.GpuLimit, Count: (int)limit.Value));

        CuCall? call = null;
        for (int i = FirstCall(c.Calls, from - sec / 10); i < c.Calls.Count && c.Calls[i].Start < to; i++)
        {
            var k = c.Calls[i];
            if (k.End > from && c.Ms(k.End - k.Start) >= LongCallMs && (call is null || k.End - k.Start > call.Value.End - call.Value.Start)) call = k;
        }
        if (call is { } longCall) seen.Add(new Seen(SeenKind.DriverCall, Math.Round(c.Ms(longCall.End - longCall.Start), 2), File: c.Drivers[longCall.Driver]));
        return seen;
    }

    private static bool Matches(string? image, string? exe) =>
        image is not null && exe is not null && image.EndsWith(exe, StringComparison.OrdinalIgnoreCase);

    /// <summary>The lanes of the window around a slow frame: the game's thread, its drive reads, drivers' calls, other apps on its core.</summary>
    private static (double From, double To, List<Lane> Lanes) LanesOf(CloseUpCapture c, GameFrames game, MainThread thread, long from, long to)
    {
        long half = (long)(WindowMs / 2 * c.Frequency / 1000);
        long mid = (from + to) / 2, w0 = Math.Min(mid - half, from - c.Frequency / 50), w1 = Math.Max(mid + half, to + c.Frequency / 50);
        double Off(long q) => Math.Round(c.Ms(Math.Clamp(q, w0, w1) - w0), 2);

        var gameLane = new List<Stretch>();
        var cpus = new HashSet<int>();
        foreach (var s in thread.Within(w0, w1))
        {
            gameLane.Add(new Stretch(Off(s.Start), Off(s.End), s.TimePart, s.Name));
            if (s.Cpu >= 0) cpus.Add(s.Cpu);
        }
        var drive = new List<Stretch>();
        foreach (var d in c.Reads)
            if (d.Pid == c.GamePid && d.Start < w1 && d.End > w0)
                drive.Add(new Stretch(Off(d.Start), Off(d.End), TimePart.Drive, c.Files.TryGetValue(d.File, out var p) ? Path.GetFileName(p) : null));
        foreach (var f in c.Faults)
            if (f.Pid == c.GamePid && f.Start < w1 && f.End > w0)
                drive.Add(new Stretch(Off(f.Start), Off(f.End), TimePart.Drive, "memory"));
        var calls = new List<Stretch>();
        for (int i = FirstCall(c.Calls, w0 - c.Frequency / 10); i < c.Calls.Count && c.Calls[i].Start < w1; i++)
        {
            var k = c.Calls[i];
            if (k.End > w0 && (cpus.Count == 0 || cpus.Contains(k.Cpu)) && c.Ms(k.End - k.Start) >= 0.1)
                calls.Add(new Stretch(Off(k.Start), Off(k.End), TimePart.Driver, c.Drivers[k.Driver]));
        }
        var others = OtherApps(c, thread, w0, w1, Off);
        var lanes = new List<Lane> { new(LaneKind.Game, gameLane), new(LaneKind.Drive, drive), new(LaneKind.Drivers, calls), new(LaneKind.OtherApps, others) };
        return (Off(from), Off(to), lanes);
    }

    /// <summary>Who ran on the core the main thread was waiting for, while it waited for a free core.</summary>
    private static List<Stretch> OtherApps(CloseUpCapture c, MainThread thread, long w0, long w1, Func<long, double> off)
    {
        var list = new List<Stretch>();
        int lastCpu = -1;
        foreach (var s in thread.Within(w0, w1))
        {
            if (s.Cpu >= 0) lastCpu = s.Cpu;
            if (s.TimePart != TimePart.Core || lastCpu < 0) continue;
            // Every other thread that held that core during the stretch.
            int on = -1;
            long since = s.Start;
            foreach (var sw in SwitchesOn(c, lastCpu, s.Start - c.Frequency, s.End))
            {
                if (sw.Qpc <= s.Start) { on = sw.NewTid; since = s.Start; continue; }
                Add(on, since, sw.Qpc);
                on = sw.NewTid;
                since = sw.Qpc;
            }
            Add(on, since, s.End);
        }
        return list;

        void Add(int tid, long a, long b)
        {
            if (tid <= 0 || b <= a) return;
            int pid = c.ThreadPid.GetValueOrDefault(tid, -1);
            if (pid == c.GamePid) return;
            list.Add(new Stretch(off(a), off(b), TimePart.Core, pid > 0 ? c.ProcessName.GetValueOrDefault(pid) : null));
        }
    }

    private static IEnumerable<CuSwitch> SwitchesOn(CloseUpCapture c, int cpu, long from, long to)
    {
        int lo = 0, hi = c.Switches.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (c.Switches[mid].Qpc < from) lo = mid + 1; else hi = mid;
        }
        for (int i = lo; i < c.Switches.Count && c.Switches[i].Qpc < to; i++)
            if (c.Switches[i].Cpu == cpu) yield return c.Switches[i];
    }

    // ── Windows' shared drivers, and what ran inside them ─────────────────

    /// <summary>
    /// For each of Windows' shared drivers with calls of 1 ms or more: how many, the longest, and the drivers the samples
    /// caught running inside them (on that core, between the call's start and end). A call with no sample inside is
    /// "nothing seen"; one with only Windows' own code is "only Windows".
    /// </summary>
    internal static List<WindowsDriverSeen> DriversSeen(CloseUpCapture c)
    {
        var by = new Dictionary<string, (int Delays, int Longest, Dictionary<string, int> Inside, int Nothing, int OnlyWindows, int Both)>(StringComparer.OrdinalIgnoreCase);
        foreach (var call in c.Calls)
        {
            string file = c.Drivers[call.Driver];
            double ms = c.Ms(call.End - call.Start);
            if (ms < LongCallMs || !CloseUpNames.IsShared(file)) continue;
            var entry = by.TryGetValue(file, out var e) ? e : (Delays: 0, Longest: 0, Inside: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase), Nothing: 0, OnlyWindows: 0, Both: 0);
            entry.Delays++;
            entry.Longest = Math.Max(entry.Longest, (int)Math.Round(ms * 1000));
            var inner = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int samples = 0;
            for (int i = FirstSample(c.Samples, call.Start); i < c.Samples.Count && c.Samples[i].Qpc <= call.End; i++)
            {
                var s = c.Samples[i];
                if (s.Cpu != call.Cpu) continue;
                samples++;
                foreach (int m in s.Modules)
                {
                    var mod = c.Modules[m];
                    if (mod.File.Length > 0 && CloseUpNames.IsKernel(mod) && !CloseUpNames.IsShared(mod.File)) inner.Add(mod.File);
                }
            }
            if (samples == 0) entry.Nothing++;
            else if (inner.Count == 0) entry.OnlyWindows++;
            else
            {
                if (inner.Count > 1) entry.Both++;
                foreach (var f in inner) entry.Inside[f] = entry.Inside.GetValueOrDefault(f) + 1;
            }
            by[file] = entry;
        }
        return [.. by.OrderByDescending(kv => kv.Value.Delays).Select(kv => new WindowsDriverSeen(kv.Key, kv.Value.Delays, kv.Value.Longest,
            [.. kv.Value.Inside.OrderByDescending(i => i.Value).Select(i => new InsideDriver(i.Key, null, c.Makers.GetValueOrDefault(i.Key), i.Value))],
            kv.Value.Nothing, kv.Value.OnlyWindows, kv.Value.Both))];
    }

    // ── A recording without a game ────────────────────────────────────────

    /// <summary>The moments of a recording of the whole PC: the person's marks, sound dropouts and the longest driver calls (at most 40 in all).</summary>
    internal static List<Moment> MomentsOf(CloseUpCapture c)
    {
        var raw = new List<(long Qpc, MomentKind Kind, double Ms, string? Name, string? File, int Call)>();
        foreach (var p in c.Points)
        {
            if (p.Kind == CuPointKind.Mark) raw.Add((p.Qpc, MomentKind.Marked, 0, null, null, -1));
            else if (p.Kind == CuPointKind.SoundLost) raw.Add((p.Qpc, MomentKind.SoundLost, p.Value, p.Text, null, -1));
        }
        var longCalls = c.Calls.Select((k, i) => (k, i)).Where(t => c.Ms(t.k.End - t.k.Start) >= LongCallMs)
            .OrderByDescending(t => t.k.End - t.k.Start).Take(30).ToList();
        foreach (var (k, i) in longCalls)
            if (!raw.Any(r => Math.Abs(r.Qpc - k.End) < c.Frequency / 10))
                raw.Add((k.End, MomentKind.DriverDelay, c.Ms(k.End - k.Start), null, c.Drivers[k.Driver], i));
        raw.Sort((a, b) => a.Qpc.CompareTo(b.Qpc));

        var moments = new List<Moment>();
        long sec = c.Frequency;
        foreach (var r in raw.Take(40))
        {
            long from = r.Kind == MomentKind.DriverDelay ? c.Calls[r.Call].Start : r.Qpc - (long)(r.Ms * sec / 1000), to = r.Qpc;
            long half = (long)(WindowMs / 2 * sec / 1000), mid = (from + to) / 2, w0 = mid - half, w1 = mid + half;
            double Off(long q) => Math.Round(c.Ms(Math.Clamp(q, w0, w1) - w0), 2);
            var seen = new List<Seen>();
            CuCall? near = null;
            for (int i = FirstCall(c.Calls, w0 - sec / 10); i < c.Calls.Count && c.Calls[i].Start < w1; i++)
            {
                var k = c.Calls[i];
                if (k.End > w0 && (near is null || k.End - k.Start > near.Value.End - near.Value.Start)) near = k;
            }
            if (near is { } n && r.Kind != MomentKind.DriverDelay && c.Ms(n.End - n.Start) >= 0.5)
                seen.Add(new Seen(SeenKind.DriverCall, Math.Round(c.Ms(n.End - n.Start), 2), File: c.Drivers[n.Driver]));
            var calls = new List<Stretch>();
            for (int i = FirstCall(c.Calls, w0 - sec / 10); i < c.Calls.Count && c.Calls[i].Start < w1; i++)
            {
                var k = c.Calls[i];
                if (k.End > w0 && c.Ms(k.End - k.Start) >= 0.1) calls.Add(new Stretch(Off(k.Start), Off(k.End), TimePart.Driver, c.Drivers[k.Driver]));
            }
            var busy = Busiest(c, w0, w1);
            foreach (var (name, ms) in busy.Take(2)) seen.Add(new Seen(SeenKind.OtherApp, Math.Round(ms, 1), Name: name));
            var lanes = new List<Lane> { new(LaneKind.Drivers, calls) };
            if (r.Kind == MomentKind.SoundLost) lanes.Insert(0, new Lane(LaneKind.Sound, [new Stretch(Off(from), Off(to), TimePart.NotKnown, r.Name)]));
            moments.Add(new Moment((long)Math.Round(c.UnixMs(r.Qpc)), r.Kind, Math.Round(r.Ms, 2), r.Name, r.File, seen, Off(from), Off(to), lanes));
        }
        return moments;
    }

    /// <summary>The processes that ran the most CPU time in a window, from the switches (ms each).</summary>
    private static List<(string Name, double Ms)> Busiest(CloseUpCapture c, long from, long to)
    {
        var on = new Dictionary<int, (int Tid, long Since)>();
        var ms = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        int lo = 0, hi = c.Switches.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (c.Switches[mid].Qpc < from) lo = mid + 1; else hi = mid;
        }
        for (int i = lo; i < c.Switches.Count && c.Switches[i].Qpc < to; i++)
        {
            var s = c.Switches[i];
            if (on.TryGetValue(s.Cpu, out var cur)) Add(cur.Tid, s.Qpc - cur.Since);
            on[s.Cpu] = (s.NewTid, s.Qpc);
        }
        foreach (var cur in on.Values) Add(cur.Tid, to - cur.Since);
        return [.. ms.OrderByDescending(kv => kv.Value).Where(kv => kv.Value >= 1).Select(kv => (kv.Key, kv.Value))];

        void Add(int tid, long ticks)
        {
            if (tid == 0 || ticks <= 0) return;
            int pid = c.ThreadPid.GetValueOrDefault(tid, -1);
            if (pid <= 4 || c.ProcessName.GetValueOrDefault(pid) is not { } name) return;
            ms[name] = ms.GetValueOrDefault(name) + c.Ms(ticks);
        }
    }

    private static int FirstCall(List<CuCall> calls, long qpc)
    {
        int lo = 0, hi = calls.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (calls[mid].Start < qpc) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    private static int FirstSample(List<CuSample> samples, long qpc)
    {
        int lo = 0, hi = samples.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (samples[mid].Qpc < qpc) lo = mid + 1; else hi = mid;
        }
        return lo;
    }
}
