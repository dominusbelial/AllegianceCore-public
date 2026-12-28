using System.Diagnostics;
using System.Runtime.InteropServices;
using Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Time stamps written by the card. Reading a frame's stamps two frames later also keeps no more than two frames on their way.</summary>
internal sealed class Stamps
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetProc(string name);
    private delegate void Gen(int count, uint[] ids);
    private delegate void Counter(uint id, uint target);
    private delegate void Result(uint id, uint name, out ulong value);
    private delegate IntPtr Text(uint name);
    private delegate void Plain();
    private readonly Counter _counter;
    private readonly Result _result;
    private readonly Plain _flush;
    private readonly uint[][] _ids = new uint[3][];
    private readonly int[] _used = new int[3];
    private int _at;
    public string Renderer { get; }

    public Stamps()
    {
        var sdl = NativeLibrary.Load("libSDL2-2.0.so.0");
        var proc = Marshal.GetDelegateForFunctionPointer<GetProc>(NativeLibrary.GetExport(sdl, "SDL_GL_GetProcAddress"));
        T Load<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(proc(name));
        (_counter, _result) = (Load<Counter>("glQueryCounter"), Load<Result>("glGetQueryObjectui64v"));
        _flush = Load<Plain>("glFlush");
        var gen = Load<Gen>("glGenQueries");
        for (int i = 0; i < _ids.Length; i++) gen(32, _ids[i] = new uint[32]);
        Renderer = Marshal.PtrToStringAnsi(Load<Text>("glGetString")(0x1F01)) ?? "?";
    }

    public void Take() => _counter(_ids[_at][_used[_at]++], 0x8E28);

    /// <summary>Go to the next frame; the stamps of the frame two back in milliseconds, or none at the start.</summary>
    public int Next(double[] ms)
    {
        // A hidden window has no picture swap that would send the frame on its way.
        _flush();
        _at = (_at + 1) % 3;
        int count = _used[_at];
        for (int i = 0; i < count; i++) { _result(_ids[_at][i], 0x8866, out ulong ns); ms[i] = ns / 1e6; }
        _used[_at] = 0;
        return count;
    }
}

internal static class Cost
{
    private const int Parts = 16;
    private static readonly List<string> _names = [];

    /// <summary>One scene once: for each frame the time to the next picture, the card's and the processor's time for the explosion pass.</summary>
    private sealed class Pass(int frames)
    {
        public readonly double[] Interval = new double[frames], Whole = new double[frames], Gpu = new double[frames], Cpu = new double[frames];
        public readonly long[] Bytes = new long[frames], Draws = new long[frames], AllBytes = new long[frames];
        public readonly string[] Fire = new string[frames];
        public readonly double[,] PartGpu = new double[frames, Parts], PartCpu = new double[frames, Parts];
    }

    private sealed class Meter
    {
        private readonly Stage _stage;
        private readonly Stamps _stamps;
        private readonly bool _all;
        private readonly long[] _times = new long[32];
        private readonly int[][] _parts = [new int[32], new int[32], new int[32]];
        private readonly double[] _ms = new double[32];
        private readonly int[] _frameOf = [-1, -1, -1];
        private int _count, _slot;
        private bool _on;
        private long _bytes, _draws, _blockBytes, _blockDraws;

        public Meter(Stage stage, Stamps stamps, bool all)
        {
            (_stage, _stamps, _all) = (stage, stamps, all);
            PassMarks.Reached = Mark;
        }

        private void Mark(string part)
        {
            bool first = part == "before", last = part == "ring near";
            if (!_on || (!first && !last && !_all)) return;
            if (last) { _blockBytes = GC.GetAllocatedBytesForCurrentThread() - _bytes; _blockDraws = _stage.Game.GraphicsDevice.Metrics.DrawCount - _draws; }
            int name = _names.IndexOf(part);
            if (name < 0) { name = _names.Count; _names.Add(part); }
            _parts[_slot][_count] = name;
            _times[_count++] = Stopwatch.GetTimestamp();
            _stamps.Take();
            if (first) { _draws = _stage.Game.GraphicsDevice.Metrics.DrawCount; _bytes = GC.GetAllocatedBytesForCurrentThread(); }
        }

        public Pass Play(Scene scene, bool flag)
        {
            _stage.Begin(scene, flag);
            GC.Collect(); GC.WaitForPendingFinalizers();
            var pass = new Pass(scene.Frames);
            long last = Stopwatch.GetTimestamp();
            _on = true;
            for (int f = 0; f < scene.Frames + 2; f++)
            {
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                _count = 0;
                _stamps.Take();
                _stage.Frame();
                _stamps.Take();
                if (f < scene.Frames && _stage.Fire is { } fire)
                    pass.Fire[f] = FormattableString.Invariant($"{fire.LastVolumeCount},{fire.LastFullResVolumes},{fire.LastHalfResVolumes},{fire.LastQuarterResVolumes},{fire.LastPixelSteps / 1e6f:0.0},{fire.LastBudget / 1e6f:0.0}");
                _frameOf[_slot] = f < scene.Frames ? f : -1;
                if (f < scene.Frames && _count > 0)
                {
                    pass.AllBytes[f] = GC.GetAllocatedBytesForCurrentThread() - bytes;
                    (pass.Bytes[f], pass.Draws[f]) = (_blockBytes, _blockDraws);
                    pass.Cpu[f] = Stopwatch.GetElapsedTime(_times[0], _times[_count - 1]).TotalMilliseconds;
                    for (int i = 1; i < _count; i++) pass.PartCpu[f, _parts[_slot][i]] += Stopwatch.GetElapsedTime(_times[i - 1], _times[i]).TotalMilliseconds;
                }
                _slot = (_slot + 1) % 3;
                int got = _stamps.Next(_ms);
                if (got > 0 && _frameOf[_slot] is >= 0 and var done)
                {
                    // The first and the last stamp are those of the whole frame.
                    pass.Whole[done] = _ms[got - 1] - _ms[0];
                    if (got > 3) pass.Gpu[done] = _ms[got - 2] - _ms[1];
                    for (int i = 2; i < got - 1; i++) pass.PartGpu[done, _parts[_slot][i - 1]] += _ms[i] - _ms[i - 1];
                }
                long now = Stopwatch.GetTimestamp();
                if (f < scene.Frames) pass.Interval[f] = Stopwatch.GetElapsedTime(last, now).TotalMilliseconds;
                last = now;
            }
            _on = false;
            return pass;
        }
    }

    private static double Middle(IEnumerable<double> values) { var s = values.Order().ToArray(); return s.Length % 2 == 1 ? s[s.Length / 2] : (s[s.Length / 2 - 1] + s[s.Length / 2]) / 2; }
    private static double At(double[] sorted, double share) => sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * share))];

    public static void Run(Stage stage, string output, string[] scenes, int passes, bool all)
    {
        Directory.CreateDirectory(output);
        var stamps = new Stamps();
        string where = $"{stage.Width}x{stage.Height} {stage.Detail}{(stage.Msaa == "Off" ? "" : " " + stage.Msaa)}{(stage.Battle ? " in a battle" : "")}";
        Console.WriteLine($"HX1_CARD {stamps.Renderer}; {where}; {passes} passes each");
        var meter = new Meter(stage, stamps, all);
        foreach (string name in scenes)
        {
            var scene = Scene.Named(name);
            meter.Play(scene, true); meter.Play(scene, false);   // everything for the first time
            var off = new List<Pass>(); var on = new List<Pass>();
            for (int i = 0; i < passes; i++)
            {
                bool first = i % 2 == 0;
                (first ? off : on).Add(meter.Play(scene, !first));
                (first ? on : off).Add(meter.Play(scene, first));
            }
            int from = scene.Skip, count = scene.Frames - scene.Skip;
            // The same frame of every pass shows the same picture, so its middle value is free of chance disturbances.
            double[] Each(List<Pass> of, Func<Pass, int, double> what) => [.. Enumerable.Range(from, count).Select(f => Middle(of.Select(p => what(p, f))))];
            double[] offMs = Each(off, (p, f) => p.Interval[f]), onMs = Each(on, (p, f) => p.Interval[f]);
            double[] offGpu = Each(off, (p, f) => p.Gpu[f]), onGpu = Each(on, (p, f) => p.Gpu[f]), offCpu = Each(off, (p, f) => p.Cpu[f]), onCpu = Each(on, (p, f) => p.Cpu[f]);
            void Line(string what, double[] a, double[] b)
            {
                double[] x = [.. a.Order()], y = [.. b.Order()], more = [.. a.Zip(b, (u, v) => v - u).Order()];
                Console.WriteLine($"HX1_{what} {name} [{where}] off {At(x, .5):0.00}/{At(x, .95):0.00}/{At(x, .99):0.00}/{x[^1]:0.00} on {At(y, .5):0.00}/{At(y, .95):0.00}/{At(y, .99):0.00}/{y[^1]:0.00} "
                    + $"more: mean {more.Average():+0.00;-0.00} p50 {At(more, .5):+0.00;-0.00} p95 {At(more, .95):+0.00;-0.00} worst {more[^1]:+0.00;-0.00} ms");
            }
            double[] offWhole = Each(off, (p, f) => p.Whole[f]), onWhole = Each(on, (p, f) => p.Whole[f]);
            Line("FRAME", offMs, onMs); Line("WHOLE", offWhole, onWhole); Line("GPU", offGpu, onGpu); Line("CPU", offCpu, onCpu);
            double[] Raw(List<Pass> of) => [.. of.SelectMany(p => p.Interval[from..]).Order()];
            double[] r0 = Raw(off), r1 = Raw(on);
            Console.WriteLine($"HX1_RAW {name} [{where}] every single frame: off p99 {At(r0, .99):0.00} worst {r0[^1]:0.00}, on p99 {At(r1, .99):0.00} worst {r1[^1]:0.00}; "
                + $"card over 8.3 ms only with the flag: {offWhole.Zip(onWhole).Count(p => p.Second > 8.3 && p.First <= 8.3)} of {count}, with both {offWhole.Zip(onWhole).Count(p => p.Second > 8.3 && p.First > 8.3)}");
            Console.WriteLine($"HX1_LOAD {name} [{where}] draws {Each(off, (p, f) => p.Draws[f]).Average():0} -> {Each(on, (p, f) => p.Draws[f]).Average():0}; bytes a frame in the pass "
                + $"{Each(off, (p, f) => p.Bytes[f]).Average():0} -> {Each(on, (p, f) => p.Bytes[f]).Average():0}, whole game thread {Each(off, (p, f) => p.AllBytes[f]).Average():0} -> {Each(on, (p, f) => p.AllBytes[f]).Average():0}");
            for (int part = 0; all && part < _names.Count; part++)
            {
                int k = part;
                double[] g = Each(on, (p, f) => p.PartGpu[f, k]), c = Each(on, (p, f) => p.PartCpu[f, k]), g0 = Each(off, (p, f) => p.PartGpu[f, k]), c0 = Each(off, (p, f) => p.PartCpu[f, k]);
                if (g.Average() + g0.Average() + c.Average() < 0.002) continue;
                Console.WriteLine($"HX1_PART {name} [{where}] {_names[part],-15} gpu off {g0.Average():0.000} on mean {g.Average():0.000} p95 {At([.. g.Order()], .95):0.000} worst {g.Max():0.000}   cpu off {c0.Average():0.000} on {c.Average():0.000} worst {c.Max():0.000}");
            }
            using var csv = new StreamWriter(Path.Combine(output, $"{name}-{stage.Width}x{stage.Height}-{stage.Detail}-{stage.Msaa}{(stage.Battle ? "-battle" : "")}{(all ? "-parts" : "")}.csv"));
            csv.WriteLine("frame,off_ms,on_ms,off_whole,on_whole,off_gpu,on_gpu,off_cpu,on_cpu,on_balls,on_full,on_half,on_quarter,on_msteps,on_budget");
            for (int i = 0; i < count; i++) csv.WriteLine($"{from + i},{offMs[i]:0.000},{onMs[i]:0.000},{offWhole[i]:0.000},{onWhole[i]:0.000},{offGpu[i]:0.000},{onGpu[i]:0.000},{offCpu[i]:0.000},{onCpu[i]:0.000},{on[0].Fire[from + i]}");
        }
        PassMarks.Reached = null;
    }

    /// <summary>The first blasts of a fresh game: each kind once, two seconds apart.</summary>
    public static void First(Stage stage, bool flag)
    {
        var stamps = new Stamps();
        stage.Begin(Scene.Named("calm"), flag);
        var ms = new double[32];
        double Step()
        {
            long start = Stopwatch.GetTimestamp();
            stage.Frame();
            stamps.Take(); stamps.Next(ms);
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        double[] calm = [.. Enumerable.Range(0, 60).Select(_ => Step())];
        Console.WriteLine($"HX1_CARD {stamps.Renderer}; {stage.Width}x{stage.Height} {stage.Detail}, flag {(flag ? "on" : "off")}; before any blast {Middle(calm):0.00} ms, worst {calm.Max():0.00}");
        foreach (var (type, share) in new[] { (3, 0.2f), (3, 1f), (4, 0.5f), (2, 0.1f), (1, 0.3f), (7, 0.8f) })
        {
            stage.Blast(type, stage.DistanceFor(type, share));
            double[] after = [.. Enumerable.Range(0, 120).Select(_ => Step())];
            Console.WriteLine($"HX1_FIRST type {type}: first ten {string.Join(' ', after.Take(10).Select(m => m.ToString("0.0")))}; worst of two seconds {after.Max():0.0} (frame {Array.IndexOf(after, after.Max())}), middle {Middle(after):0.0} ms");
        }
    }
}
