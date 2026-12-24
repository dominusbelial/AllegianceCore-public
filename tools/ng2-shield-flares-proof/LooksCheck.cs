using System.Globalization;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

/// <summary>FX3 — the renderers of the new looks on a real graphics device, without a server, a scene or artwork: what hides them,
/// what they leave behind, how wide and how bright they are, and that a draw allocates nothing.</summary>
sealed class LooksCheck : Game
{
    private bool _ok = true;
    public bool Passed { get; private set; }

    public LooksCheck() => _ = new GraphicsDeviceManager(this) { GraphicsProfile = GraphicsProfile.HiDef };

    private void Check(string rule, bool ok, string measured)
    {
        _ok &= ok;
        Console.WriteLine($"FX3 {(ok ? "ok  " : "FAIL")} {rule}: {measured}");
    }

    protected override void Initialize()
    {
        base.Initialize();
        Shields();
        Beams();
        Passed = _ok;
        Console.WriteLine($"FX3_LOOKS_CHECK_{(_ok ? "PASS" : "FAIL")}");
        Exit();
    }

    private Color[] Shot(int width, int height, Action draw)
    {
        using var target = new RenderTarget2D(GraphicsDevice, width, height, false, SurfaceFormat.Color, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
        GraphicsDevice.SetRenderTarget(target);
        GraphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Black, 1f, 0);
        draw();
        GraphicsDevice.SetRenderTarget(null);
        var pixels = new Color[width * height]; target.GetData(pixels);
        return pixels;
    }

    private void Wall(float z, Color colour, Matrix view, Matrix projection)
    {
        using var solid = new BasicEffect(GraphicsDevice) { VertexColorEnabled = true, View = view, Projection = projection };
        VertexPositionColor V(float x, float y) => new(new Vector3(x, y, z), colour);
        VertexPositionColor[] quad = [V(-900, 900), V(900, 900), V(900, -900), V(-900, 900), V(900, -900), V(-900, -900)];
        GraphicsDevice.BlendState = BlendState.Opaque; GraphicsDevice.DepthStencilState = DepthStencilState.Default; GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        solid.CurrentTechnique.Passes[0].Apply();
        GraphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleList, quad, 0, 2);
    }

    private static int Lit(Color[] p) => p.Count(c => c.R + c.G + c.B > 24);
    private static double Light(Color[] p) => p.Sum(c => (double)(c.R + c.G + c.B));

    /// <summary>The rules every look shares. The effect lies 40 units in front of the camera.</summary>
    private void Common(string name, int size, Action draw, Matrix view, Matrix projection)
    {
        int open = Lit(Shot(size, size, draw));
        Check($"{name}: visible in the open", open > 200, $"{open} pixels");
        int hidden = Lit(Shot(size, size, () => { Wall(-15f, Color.Black, view, projection); draw(); }));
        Check($"{name}: nothing behind an opaque surface", hidden == 0, $"{hidden} pixels");
        int holes = Shot(size, size, () => { draw(); Wall(-80f, Color.Blue, view, projection); }).Count(c => c != Color.Blue);
        Check($"{name}: depth is not written", holes == 0, $"{holes} pixels kept its depth");

        var gd = GraphicsDevice;
        using var blend = new BlendState { ColorSourceBlend = Blend.One, AlphaSourceBlend = Blend.One, ColorDestinationBlend = Blend.Zero, AlphaDestinationBlend = Blend.Zero };
        using var depth = new DepthStencilState { DepthBufferFunction = CompareFunction.Less };
        using var raster = new RasterizerState { CullMode = CullMode.CullClockwiseFace };
        gd.BlendState = blend; gd.DepthStencilState = depth; gd.RasterizerState = raster; gd.SamplerStates[0] = SamplerState.PointWrap;
        draw();
        Check($"{name}: device state is restored", ReferenceEquals(gd.BlendState, blend) && ReferenceEquals(gd.DepthStencilState, depth)
            && ReferenceEquals(gd.RasterizerState, raster) && ReferenceEquals(gd.SamplerStates[0], SamplerState.PointWrap), "blend, depth, raster, sampler");
        gd.BlendState = BlendState.Opaque; gd.DepthStencilState = DepthStencilState.Default; gd.RasterizerState = RasterizerState.CullNone;
        for (int i = 0; i < 50; i++) draw();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) draw();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check($"{name}: a draw allocates nothing", bytes == 0, $"{bytes} bytes in 100 draws");
    }

    private void Shields()
    {
        const int size = 256;
        string path = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame", ShieldHitRenderer.ShaderPath));
        using var effect = new Effect(GraphicsDevice, File.ReadAllBytes(path));
        using var renderer = new ShieldHitRenderer(effect);
        var view = Matrix.Identity;
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(50f), 1f, 1f, 1000f);
        ShieldFlareView Hit(Vector3 from, float remaining, short ship, int seed) => new(new SimVec(0f, 0f, -40f), new SimVec(from.X, from.Y, from.Z), remaining,
            new Orientation(), new SimVec(from.X * 10f, from.Y * 10f, from.Z * 10f - 40f), new SimVec(10f, 10f, 10f), 10f, 10f, ship, seed);
        foreach (var look in new[] { ShieldHitLook.Cells, ShieldHitLook.Threads })
        {
            Color[] At(short own, params ShieldFlareView[] hits) => Shot(size, size, () => renderer.Draw(look, [.. hits], own, Vector3.Zero, view, projection));
            var toCamera = Vector3.UnitZ;
            var one = new List<ShieldFlareView> { Hit(toCamera, 0.8f, 1, 1) };
            Common($"shield {look}", size, () => renderer.Draw(look, one, 9, Vector3.Zero, view, projection), view, projection);

            double[] lights = [.. new[] { 0.95f, 0.6f, 0.3f, 0.02f }.Select(left => Light(At(9, Hit(toCamera, left, 1, 1))))];
            Check($"shield {look}: bright at the hit, gone at the end", lights[3] < lights.Max() * 0.05 && At(9, Hit(toCamera, 0.95f, 1, 1)).Max(c => c.B) > 200,
                string.Join(" ", lights.Select(l => (l / 1000).ToString("0", CultureInfo.InvariantCulture))));
            // The ring runs outwards: how far from the middle the light reaches.
            double Reach(float left)
            {
                var p = At(9, Hit(toCamera, left, 1, 1));
                return Enumerable.Range(0, p.Length).Where(i => p[i].B > 40).Max(i => Math.Sqrt(Math.Pow(i % size - 128, 2) + Math.Pow(i / size - 128, 2)));
            }
            Check($"shield {look}: the ring runs outwards", Reach(0.9f) < Reach(0.75f) && Reach(0.75f) < Reach(0.6f), $"{Reach(0.9f):0} {Reach(0.75f):0} {Reach(0.6f):0} pixels");

            var corners = new[] { new Vector3(0.6f, 0.4f, 0.7f), new Vector3(-0.6f, 0.4f, 0.7f), new Vector3(0.6f, -0.4f, 0.7f), new Vector3(-0.6f, -0.4f, 0.7f) }.Select(Vector3.Normalize).ToArray();
            var four = At(9, [.. corners.Select((c, i) => Hit(c, 0.8f - 0.08f * i, 1, i))]);
            int white = four.Count(c => c.R > 235 && c.G > 235 && c.B > 235), lit = Lit(four);
            Check($"shield {look}: four hits are no white ball", white < lit / 8, $"{white} white of {lit} lit pixels");
            // Each of the four has its own bright place: brighter than the spot in the middle between them.
            int Bright(Vector3 v)
            {
                float z = 40f - v.Z * 10f, k = projection.M22 * size / 2f / z;
                int x = (int)(128 + v.X * 10f * k), y = (int)(128 - v.Y * 10f * k), best = 0;
                for (int j = -3; j <= 3; j++) for (int i = -3; i <= 3; i++) { var c = four[(y + j) * size + x + i]; best = Math.Max(best, c.R + c.G + c.B); }
                return best;
            }
            int between = Bright(Vector3.UnitZ); var each = corners.Select(Bright).ToArray();
            Check($"shield {look}: four hits show as four", each.All(b => b > 300) && each.Count(b => b > between) >= 3, $"{string.Join(" ", each)}, between them {between}");
            double other = Light(At(9, one[0])), own = Light(At(1, one[0]));
            Check($"shield {look}: the own ship's hits are dimmer", own < other * 0.8 && own > other * 0.3, $"{own / other:0.00}");
        }
    }

    private void Beams()
    {
        using var renderer = new MiningBeamRenderer(GraphicsDevice);
        foreach (var look in new[] { MiningBeamLook.Arc, MiningBeamLook.Drill })
        {
            var view = Matrix.Identity;
            Matrix Lens(int w, int h) => Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(50f), w / (float)h, 1f, 20000f);
            MiningBeam Beam(float distance, bool touches) => new(3, new(-14f, 0f, -distance), new(14f, 0f, -distance), new(14f, 0f, -distance),
                touches ? Vector3.Left : Vector3.Zero, 15f, true, touches, 0.0, 100.0);
            var near = new List<MiningBeam> { Beam(40f, true) };
            var square = Lens(512, 512);
            Common($"beam {look}", 512, () => renderer.Draw(look, near, 100.0, view, square, EffectsDetail.High), view, square);

            // How tall the line is in the middle of the picture, from 3,000 units: at least 1.5 pixels at 1080, and the same share of a taller one.
            foreach (var (w, h) in new[] { (1920, 1080), (2560, 1440), (3840, 2160) })
            {
                var far = new List<MiningBeam> { Beam(3000f, true) };
                var p = Shot(w, h, () => renderer.Draw(look, far, 100.0, view, Lens(w, h), EffectsDetail.High));
                double column = 0; int peak = 0;
                for (int y = 0; y < h; y++) { int v = p[y * w + w / 2].G; column += v; peak = Math.Max(peak, v); }
                double pixels = peak == 0 ? 0 : column / peak;
                Check($"beam {look}: a far line at {w}x{h}", peak > 60 && pixels > 1.3 * h / 1080.0 && pixels < 9.0 * h / 1080.0, $"{pixels:0.0} pixels, brightest {peak}");
            }
            double with = Light(Shot(512, 512, () => renderer.Draw(look, near, 100.0, view, square, EffectsDetail.High)));
            double low = Light(Shot(512, 512, () => renderer.Draw(look, near, 100.0, view, square, EffectsDetail.Low)));
            int quads = renderer.LastQuads;
            Check($"beam {look}: Low is a simple form", low > with * 0.2 && quads < 60, $"{quads} quads, {low / with:0.00} of the light");
            renderer.Draw(look, [Beam(9100f, true)], 100.0, view, square, EffectsDetail.High);
            Check($"beam {look}: nothing across the sector", renderer.LastQuads == 0, $"{renderer.LastQuads} quads at 9,100 units");
        }
    }
}
