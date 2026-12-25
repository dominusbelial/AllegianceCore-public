#if !BASE
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Graphics.PackedVector;

/// <summary>The rules of the looks, measured on what the shader draws.</summary>
sealed class Check : Game
{
    private const int W = 640, H = 360;
    private const float Near = 1f, Far = 2000f;
    private int _failures;
    private ModelLampRenderer _lamps = null!;
    private static readonly Matrix View = Matrix.Identity;
    private static readonly Matrix Projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(60f), 16f / 9f, 1f, 20000f);

    private Check() => _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 320, PreferredBackBufferHeight = 180, GraphicsProfile = GraphicsProfile.HiDef };

    public static int RunAll()
    {
        using var game = new Check();
        game.Run();
        Console.WriteLine(game._failures == 0 ? "NL1_CHECK_PASS" : $"NL1_CHECK_FAIL {game._failures}");
        return game._failures == 0 ? 0 : 1;
    }

    private void Expect(bool ok, string what) { if (!ok) { _failures++; Console.WriteLine("[nl1] FAIL " + what); } }

    /// <summary>One lamp over a grey picture. <paramref name="scene"/> is the hull's distance along the view for a pixel.</summary>
    private Vector3[] Shoot(ModelLightsLook look, LampView lamp, Func<int, int, float>? scene, bool low = false, float grey = 0f)
    {
        using var target = new RenderTarget2D(GraphicsDevice, W, H, false, SurfaceFormat.HalfVector4, DepthFormat.Depth24);
        using var depth = new Texture2D(GraphicsDevice, W, H);
        if (scene is not null)
        {
            var packed = new Color[W * H]; var b = new byte[4];
            for (int i = 0; i < packed.Length; i++)
            {
                double v = Math.Clamp((scene(i % W, i / W) - Near) / (Far - Near), 0.0, 0.9999999);
                for (int k = 0; k < 4; k++) { v *= 255.0; b[k] = (byte)v; v -= b[k]; }   // as LinearDepth.fx packs it
                packed[i] = new Color(b[0], b[1], b[2], b[3]);
            }
            depth.SetData(packed);
        }
        GraphicsDevice.SetRenderTarget(target);
        GraphicsDevice.Clear(new Color(grey, grey, grey, 1f));
        SoftParticleContext? soft = scene is null ? null : new SoftParticleContext(depth, Near, Far, 0.01f, true);
        _lamps.Draw(look, [lamp], View, Projection, soft, low);
        GraphicsDevice.SetRenderTarget(null);
        var raw = new HalfVector4[W * H]; target.GetData(raw);
        return [.. raw.Select(v => { var c = v.ToVector4(); return new Vector3(c.X, c.Y, c.Z); })];
    }

    private static float Sum(Vector3[] picture) => picture.Sum(c => c.X + c.Y + c.Z);

    protected override void Draw(GameTime gameTime)
    {
        _lamps = new ModelLampRenderer(new Effect(GraphicsDevice, File.ReadAllBytes(Path.Combine("src/Allegiance.ClientCore.MonoGame", ModelLampRenderer.ShaderPath))));
        var red = new Vector3(1f, 0.1f, 0.1f);
        LampView Lamp(Vector3 at, float unit = 1f, float light = 1f, float alpha = 1f) => new(at, unit, red, alpha, light, light, 1f);
        foreach (var look in new[] { ModelLightsLook.Real, ModelLightsLook.Cinema })
        {
            var at = new Vector3(0f, 0f, -30f);
            float open = Sum(Shoot(look, Lamp(at), (_, _) => 1900f));
            var centre = Shoot(look, Lamp(at), (_, _) => 1900f)[H / 2 * W + W / 2];
            Expect(open > 5f && centre.X > 0.85f && centre.X <= 1f && centre.X >= centre.Y, $"{look}: the lamp is hot and red, {centre}");
            Expect(Sum(Shoot(look, Lamp(at), (_, _) => 20f)) < 0.02f * open, $"{look}: a hull in front hides the lamp");
            Expect(Sum(Shoot(look, Lamp(at), (_, _) => 30.4f)) > 0.6f * open, $"{look}: a lamp on the skin is seen");
            // A hull passes in front of the lamp: its light falls in steps, it does not snap.
            float last = open, step = 0f;
            for (int edge = W / 2 - 20; edge <= W / 2 + 20; edge++)
            {
                int e = edge; float now = Sum(Shoot(look, Lamp(at), (x, _) => x < e ? 20f : 1900f));
                step = MathF.Max(step, last - now); last = now;
            }
            Expect(last < 0.05f * open && step < 0.4f * open, $"{look}: hiding is gradual, largest step {step / open:0.00}, left {last / open:0.00}");
            // The light ends inside its quad.
            var big = Shoot(look, Lamp(new Vector3(0f, 0f, -12f)), null);
            Expect(Enumerable.Range(0, W).All(x => big[x].Length() < 0.004f), $"{look}: no light at the top edge");
            // Far away, moved by parts of a pixel: the light stays.
            float low = float.MaxValue, high = 0f;
            for (int i = 0; i < 16; i++)
            {
                float d = 200f, pixel = 2f * d / (Projection.M22 * H);
                float light = Sum(Shoot(look, Lamp(new Vector3(pixel * (i % 4) / 4f, pixel * (i / 4) / 4f, -d)), null));
                low = MathF.Min(low, light); high = MathF.Max(high, light);
            }
            Expect(low > 0f && high / low < 1.25f, $"{look}: no flicker far away, {low:0.00}..{high:0.00}");
            // Light on the hull: only on what is near the lamp, on its side, and none on black.
            float wall = Sum(Shoot(look, Lamp(at), (_, _) => 30.2f, grey: 0.2f)) - Sum(Shoot(look, Lamp(at), (_, _) => 1900f, grey: 0.2f));
            Expect(wall > 5f, $"{look}: the hull catches light, {wall:0.0}");
            Expect(Sum(Shoot(look, Lamp(at, light: 0f), (_, _) => 30.2f)) == 0f, $"{look}: a dark lamp draws nothing");
            float dim = Sum(Shoot(look, Lamp(at, alpha: 0.25f), (_, _) => 1900f));
            Expect(dim < 0.45f * open, $"{look}: a cloak dims it, {dim / open:0.00}");
            var simple = Shoot(look, Lamp(at), null, low: true);
            Expect(Sum(simple) > 1f && _lamps.Last is { Pools: 0, Calls: 1 }, $"{look}: the Low form is one call");
        }
        var many = Enumerable.Range(0, 400).Select(i => new LampView(new Vector3(i % 20 - 10, i / 20 - 10, -40f), 0.8f, red, 0.5f, 1f, 1f, 1f)).ToList();
        for (int warm = 0; warm < 3; warm++) _lamps.Draw(ModelLightsLook.Cinema, many, View, Projection, null, false);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++) _lamps.Draw(ModelLightsLook.Cinema, many, View, Projection, null, false);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Expect(bytes == 0, $"400 lamps allocate {bytes / 20} bytes a frame");
        Expect(_lamps.Last.Lamps == 400 && _lamps.Last.Calls == 1, "400 lamps are one call");
        _lamps.Dispose();
        Exit();
    }
}
#endif
