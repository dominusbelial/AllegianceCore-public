using System.Diagnostics;
using System.Globalization;
using Allegiance.ClientCore.MonoGame.Diagnostics;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

// FO1 — real-GL proof of the async flare occlusion test, without game or artwork.
//
// (A) EXACTNESS: random depth texels and aleph depths; every GPU verdict must equal
//     the CPU rule on the same texel read back with GetData. Exit 1 on a mismatch.
// (C) SAME SPOT: a near surface DRAWN over the top quarter of the picture hides a flare there and
//     not one at the mirrored spot. (A) writes and reads texels itself and cannot see a flipped row.
// (B) MAIN-THREAD TIME: with a GPU load in the queue, time the synchronous GetData
//     and the async submit/poll. Exit 1 when an async call exceeds 5 ms. Not judged on
//     a software renderer: llvmpipe waits for ANY draw that samples a busy target.
//
// Run: dotnet run --project tools/fo1-flare-occlusion-proof -c Release -- [--size 5120x2160] [--load 40] [--frames 120]
int width = 5120, height = 2160, load = 40, frames = 120;
for (int i = 0; i < args.Length; i++)
    switch (args[i])
    {
        case "--size":
            var parts = args[++i].Split('x');
            width = int.Parse(parts[0], CultureInfo.InvariantCulture);
            height = int.Parse(parts[1], CultureInfo.InvariantCulture);
            break;
        case "--load": load = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
        case "--frames": frames = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
        default: throw new ArgumentException($"unknown option {args[i]}");
    }
using var game = new Proof(width, height, load, frames);
game.Run();
return game.Failed ? 1 : 0;

sealed class Proof : Game
{
    private readonly int _w, _h, _load, _frames;
    public bool Failed { get; private set; } = true;

    public Proof(int w, int h, int load, int frames)
    {
        (_w, _h, _load, _frames) = (w, h, load, frames);
        _ = new GraphicsDeviceManager(this)
        {
            GraphicsProfile = GraphicsProfile.HiDef, PreferredBackBufferWidth = 640,
            PreferredBackBufferHeight = 360, SynchronizeWithVerticalRetrace = false,
        };
    }

    protected override void Initialize()
    {
        base.Initialize();
        var gd = GraphicsDevice;
        using var shaders = ShaderAssetCache.ForDevice(gd);
        var soft = shaders.Load("Content/Shaders/SoftParticle.ogl.mgfxo");
        using var depth = new RenderTarget2D(gd, _w, _h, false, SurfaceFormat.Color, DepthFormat.Depth24);
        using var queries = FlareDepthQueries.TryCreate(gd, soft, () => depth, out string? reason)
            ?? throw new InvalidOperationException(reason);
        bool exact = Exactness(gd, depth, queries);
        bool sameSpot = SameSpot(gd, depth, queries);
        bool fast = Timing(gd, depth, queries);
        using var timer = GlFrameTimer.TryCreate();
        string renderer = timer?.Renderer ?? "unknown";
        bool software = renderer.Contains("llvmpipe", StringComparison.OrdinalIgnoreCase)
            || renderer.Contains("softpipe", StringComparison.OrdinalIgnoreCase);
        Failed = !(exact && sameSpot && (fast || software));
        Console.WriteLine($"[fo1] renderer: {renderer}");
        Console.WriteLine($"[fo1] same spot {(sameSpot ? "PASS" : "FAIL")}");
        Console.WriteLine($"[fo1] exactness {(exact ? "PASS" : "FAIL")}, main-thread time "
            + (software ? "NOT JUDGED (software renderer)" : fast ? "PASS" : "FAIL"));
        Exit();
    }

    private static bool Exactness(GraphicsDevice gd, RenderTarget2D depth, FlareDepthQueries queries)
    {
        var rng = new Random(1);
        // Noise in the top-left 256x256 texels, one row/column pattern per texel, plus the far clear.
        const int n = 256;
        var norms = new float[n * n];
        var texels = new Color[n * n];
        for (int i = 0; i < texels.Length; i++)
        {
            norms[i] = i % 5 == 0 ? 0.999f : (float)rng.NextDouble() * 0.99f;
            texels[i] = LinearDepth.Encode(norms[i]);
        }
        int x0 = depth.Width - n, y0 = depth.Height / 3;
        depth.SetData(0, new Rectangle(x0, y0, n, n), texels, 0, texels.Length);
        int tested = 0, wrong = 0, occluded = 0;
        for (int round = 0; round < 200; round++)
        {
            var batch = new List<FlareQueryRequest>();
            for (int slot = 0; slot < queries.Capacity; slot++)
            {
                int x = rng.Next(n), y = rng.Next(n);
                // Half the thresholds sit close to the texel's own depth: +-1e-4 is 1 world unit.
                float aleph = slot % 2 == 0 ? (float)rng.NextDouble()
                    : norms[y * n + x] + FlareOcclusionProbe.OcclusionMargin + (rng.Next(2) == 0 ? 1e-4f : -1e-4f);
                batch.Add(new FlareQueryRequest(slot, new FlareSample((short)slot, x0 + x, y0 + y, Math.Clamp(aleph, 0f, 1f))));
            }
            queries.Issue(batch);
            foreach (var (slot, s) in batch)
            {
                bool nearer;
                while (!queries.TryGetResult(slot, out nearer)) Thread.Sleep(0);   // the proof may wait
                var pixel = new Color[1];
                depth.GetData(0, new Rectangle(s.X, s.Y, 1, 1), pixel, 0, 1);
                bool want = FlareOcclusionProbe.IsSceneNearer(LinearDepth.Decode(pixel[0]), s.AlephNorm);
                tested++;
                if (want) occluded++;
                if (nearer != want) wrong++;
            }
        }
        Console.WriteLine($"[fo1] exactness: {tested} tests on a {depth.Width}x{depth.Height} target, {occluded} occluded, {wrong} mismatch(es)");
        return wrong == 0 && occluded > 0 && occluded < tested;
    }

    private static bool SameSpot(GraphicsDevice gd, RenderTarget2D depth, FlareDepthQueries queries)
    {
        using var batch = new SpriteBatch(gd);
        using var white = new Texture2D(gd, 1, 1);
        white.SetData(new[] { Color.White });
        gd.SetRenderTarget(depth);
        gd.Clear(LinearDepth.Encode(0.999f));
        batch.Begin(SpriteSortMode.Deferred, BlendState.Opaque);
        batch.Draw(white, new Rectangle(0, 0, depth.Width, depth.Height / 4), LinearDepth.Encode(0.1f));
        batch.End();
        gd.SetRenderTarget(null);

        bool Hidden(int slot, int screenY)
        {
            FlareOcclusionProbe.TryPixel(depth.Width / 2, screenY, depth.Width, depth.Height, depth.Width, depth.Height, out int x, out int y);
            queries.Issue([new FlareQueryRequest(slot, new FlareSample((short)slot, x, y, 0.5f))]);
            bool nearer;
            while (!queries.TryGetResult(slot, out nearer)) Thread.Sleep(0);
            return nearer;
        }
        return Hidden(0, depth.Height / 8) && !Hidden(1, depth.Height * 7 / 8);
    }

    private bool Timing(GraphicsDevice gd, RenderTarget2D depth, FlareDepthQueries queries)
    {
        using var batch = new SpriteBatch(gd);
        using var white = new Texture2D(gd, 1, 1);
        white.SetData(new[] { Color.White });

        void Frame()
        {
            gd.SetRenderTarget(depth);
            gd.Clear(LinearDepth.Encode(0.1f));
            batch.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied);
            for (int i = 0; i < _load; i++) batch.Draw(white, new Rectangle(0, 0, _w, _h), new Color(26, 128, 0, 3));
            batch.End();
            gd.SetRenderTarget(null);
            gd.Clear(Color.Black);
            gd.Present();
        }

        string Stats(List<double> ms)
        {
            ms.Sort();
            return string.Create(CultureInfo.InvariantCulture,
                $"{ms.Count} calls, median {ms[ms.Count / 2]:F3} ms, max {ms[^1]:F3} ms");
        }

        var sync = new List<double>();
        // At most 15 s an arm: a software renderer needs seconds per loaded frame.
        long armStart = Stopwatch.GetTimestamp();
        bool TimeLeft() => Stopwatch.GetElapsedTime(armStart).TotalSeconds < 15;
        for (int f = 0; f < _frames && TimeLeft(); f++)
        {
            Frame();
            if (f % FlareOcclusionProbe.RefreshFrames != 0) continue;
            long t = Stopwatch.GetTimestamp();
            depth.GetData(0, new Rectangle(_w / 2, _h / 2, 1, 1), new Color[1], 0, 1);
            sync.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
        }
        Console.WriteLine($"[fo1] synchronous GetData under load {_load}: {Stats(sync)}");

        var submit = new List<double>();
        var poll = new List<double>();
        var request = new[] { new FlareQueryRequest(0, new FlareSample(1, _w / 2, _h / 2, 0.9f)) };
        int issued = -1, worst = 0, answers = 0;
        armStart = Stopwatch.GetTimestamp();
        for (int f = 0; f < _frames && TimeLeft(); f++)
        {
            Frame();
            if (issued >= 0)
            {
                long t = Stopwatch.GetTimestamp();
                bool ready = queries.TryGetResult(0, out _);
                poll.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
                if (ready) { worst = Math.Max(worst, f - issued); issued = -1; answers++; }
            }
            if (issued < 0)
            {
                long t = Stopwatch.GetTimestamp();
                queries.Issue(request);
                submit.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
                issued = f;
            }
        }
        Console.WriteLine($"[fo1] async submit under load {_load}: {Stats(submit)}");
        Console.WriteLine($"[fo1] async poll under load {_load}: {Stats(poll)}; {answers} answers, latest after {worst} frame(s)");
        return submit[^1] <= 5 && poll[^1] <= 5 && answers > 0;
    }
}
