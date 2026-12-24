using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Visual;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Graphics.PackedVector;

/// <summary>The rules of the looks, measured on what the shader draws: the thinnest line at three heights, no flicker as a far
/// shot moves by parts of a pixel, a round light when a shot flies at the camera, depth, light that ends inside the quad, no
/// allocations, and (with artwork) every projectile type of the core in its own colour.</summary>
sealed class Check : Game
{
    private int _failures;
    private ShotLookRenderer _looks = null!;
    private BasicEffect _hull = null!;
    private static readonly Matrix View = Matrix.Identity;
    private static readonly Vector3 Orange = new(1f, 0.45f, 0.2f);
    private static readonly ShotStyle Laser = new(ShotForm.Streak, ShotStyle.StreakRadius, 15f, Orange, Orange, Heart: 1f);
    private static readonly ShotStyle Ring = new(ShotForm.Ring, 3.5f, 0f, new(0.1f, 1f, 0.9f), new(0.4f, 0.6f, 1f), Heart: 0.8f);
    private static readonly ShotStyle Ball = new(ShotForm.Ball, 2f, 0f, Orange, Orange);

    private Check() => _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 320, PreferredBackBufferHeight = 180, GraphicsProfile = GraphicsProfile.HiDef };

    public static int RunAll()
    {
        using var game = new Check();
        game.Run();
        Console.WriteLine(game._failures == 0 ? "FX4_CHECK_PASS" : $"FX4_CHECK_FAIL {game._failures}");
        return game._failures == 0 ? 0 : 1;
    }

    private void Expect(bool ok, string what) { if (!ok) { _failures++; Console.WriteLine("[fx4] FAIL " + what); } }

    private static Matrix Projection => Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(60f), 16f / 9f, 1f, 20000f);

    /// <summary>Draws one shot in the middle strip of a picture this high and returns the light of each pixel.</summary>
    private (int W, int H, Vector3[] Light) Shoot(int height, in ShotStyle style, Vector3 at, Vector3 along, ShotLook look, bool low = false, float time = 0.2f, float wall = 0f)
    {
        // Only a cut around the middle of the full picture is drawn: the same pixels, a hundredth of the memory.
        const int W = 480, H = 270;
        int full = height * 16 / 9;
        using var target = new RenderTarget2D(GraphicsDevice, W, H, false, SurfaceFormat.HalfVector4, DepthFormat.Depth24);
        GraphicsDevice.SetRenderTarget(target);
        GraphicsDevice.Clear(Color.Transparent);
        var projection = Projection * Matrix.CreateScale(full / (float)W, height / (float)H, 1f);
        if (wall > 0f)
        {
            // A black hull across the whole picture. (MonoGame's Clear only works with depth 1 on this backend.)
            _hull.Projection = projection;
            GraphicsDevice.DepthStencilState = DepthStencilState.Default; GraphicsDevice.BlendState = BlendState.Opaque; GraphicsDevice.RasterizerState = RasterizerState.CullNone;
            _hull.CurrentTechnique.Passes[0].Apply();
            GraphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleList, new VertexPosition[] { new(new(-4000f, -2000f, -wall)), new(new(4000f, -2000f, -wall)), new(new(0f, 6000f, -wall)) }, 0, 1);
        }
        _looks.Simple = low;
        _looks.Begin(View, projection, H);
        _looks.Add(style, at, along, 0f, time, 0.25f, 1f, 1000f);
        _looks.Draw(look);
        GraphicsDevice.SetRenderTarget(null);
        var raw = new HalfVector4[W * H]; target.GetData(raw);
        return (W, H, [.. raw.Select(v => { var c = v.ToVector4(); return new Vector3(c.X, c.Y, c.Z); })]);
    }

    private static float Sum(Vector3 c) => c.X + c.Y + c.Z;

    protected override void Draw(GameTime gameTime)
    {
        _hull = new BasicEffect(GraphicsDevice) { DiffuseColor = Vector3.Zero };
        _looks = new ShotLookRenderer(new Effect(GraphicsDevice, File.ReadAllBytes(Path.Combine("src/Allegiance.ClientCore.MonoGame", ShotLookRenderer.ShaderPath))));
        foreach (var look in new[] { ShotLook.Arc, ShotLook.Plasma })
            foreach (bool low in new[] { false, true })
            {
                string name = $"{look}{(low ? " low" : "")}";
                Widths(look, low, name);
                Steady(look, low, name);
                EndOn(look, low, name);
                Depth(look, low, name);
            }
        Memory();
        if (ExternalPaths.IsAvailable(ExternalResourceKind.Artwork)) Types();
        _looks.Dispose(); _hull.Dispose();
        Exit();
    }

    // The light of a line over its brightest pixel is its width as the eye takes it.
    private void Widths(ShotLook look, bool low, string name)
    {
        float least = 99f;
        foreach (int height in new[] { 1080, 1440, 2160 })
            foreach (float distance in new[] { 60f, 250f, 600f, 1200f })
                foreach (float part in new[] { 0f, 0.3f, 0.6f })
                {
                    float pixel = 2f * MathF.Tan(MathHelper.ToRadians(30f)) * distance / height;
                    var (w, h, light) = Shoot(height, Laser, new Vector3(0f, part * pixel, -distance), Vector3.Right, look, low);
                    int x = w / 2 + (int)(5f / pixel);
                    if (x >= w - 2) x = w / 2;
                    float sum = 0f, peak = 0f;
                    for (int y = 0; y < h; y++) { float v = Sum(light[y * w + x]); sum += v; peak = MathF.Max(peak, v); }
                    Expect(peak > 0.01f, $"{name}: no line at {height} lines, {distance} units");
                    least = MathF.Min(least, sum / MathF.Max(peak, 1e-6f));
                }
        Console.WriteLine($"[fx4] {name}: thinnest line {least:0.00} pixels");
        Expect(least >= 1.5f, $"{name}: a line of {least:0.00} pixels");
    }

    private void Steady(ShotLook look, bool low, string name)
    {
        foreach (var (what, style) in new[] { ("laser", Laser), ("ring", Ring), ("ball", Ball) })
        {
            float pixel = 2f * MathF.Tan(MathHelper.ToRadians(30f)) * 900f / 1080f, min = float.MaxValue, max = 0f;
            for (int i = 0; i < 8; i++)
            {
                var (_, _, light) = Shoot(1080, style, new Vector3(pixel * i * 0.37f, pixel * i / 8f, -900f), Vector3.Normalize(new Vector3(1f, 0.13f, 0.2f)), look, low);
                float sum = light.Sum(Sum);
                min = MathF.Min(min, sum); max = MathF.Max(max, sum);
            }
            Expect(min > 0f && max / min < 1.12f, $"{name}: a far {what} flickers, light {min:0.00} to {max:0.00}");
        }
    }

    private void EndOn(ShotLook look, bool low, string name)
    {
        foreach (var along in new[] { Vector3.Backward, Vector3.Forward })
        {
            var (w, h, light) = Shoot(1080, Laser, new Vector3(0f, 0f, -45f), along, look, low);
            int x0 = w, x1 = 0, y0 = h, y1 = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (Sum(light[y * w + x]) > 0.3f) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            int wide = x1 - x0 + 1, high = y1 - y0 + 1;
            Expect(wide >= 5 && high >= 5 && wide < high * 1.5f && high < wide * 1.5f, $"{name}: end on, {(along.Z > 0 ? "towards" : "away")}: {wide} x {high} pixels");
        }
        // A beam of 250 units from far ahead past the eye: its glow reaches from its far end to the edge of the picture.
        var beam = new ShotStyle(ShotForm.Streak, 2f, 125f, Orange, Orange, Over: true);
        var (bw, bh, beamLight) = Shoot(1080, beam, new Vector3(8f, 0f, -60f), Vector3.Normalize(new Vector3(0.2f, 0f, 1f)), look, low);
        Expect(Enumerable.Range(0, bh).Max(y => Sum(beamLight[y * bw + bw - 20])) > 0.2f, $"{name}: no light on a beam that passes the eye");
        // The light must be gone at the edge of the quad: none of the outermost pixels of a large ball may be lit.
        foreach (var style in new[] { Ball, Ring })
        {
            var (w, h, light) = Shoot(1080, style, new Vector3(0f, 0f, -45f), Vector3.Backward, look, low);
            float edge = 0f;
            for (int x = 0; x < w; x++) edge = MathF.Max(edge, MathF.Max(Sum(light[x]), Sum(light[(h - 1) * w + x])));
            Expect(edge < 0.02f, $"{name}: light {edge:0.000} at the edge of the picture");
        }
    }

    private void Depth(ShotLook look, bool low, string name)
    {
        foreach (var style in new[] { Laser, Ring, Ball })
        {
            float hidden = Shoot(1080, style, new Vector3(0f, 0f, -60f), Vector3.Right, look, low, wall: 50f).Light.Max(Sum);
            float shown = Shoot(1080, style, new Vector3(0f, 0f, -60f), Vector3.Right, look, low, wall: 70f).Light.Max(Sum);
            Expect(hidden == 0f && shown > 0.3f, $"{name}: {style.Form} behind a hull {hidden:0.00}, before it {shown:0.00}");
        }
    }

    private void Memory()
    {
        long bytes = 0;
        for (int frame = 0; frame < 6; frame++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            _looks.Simple = false;
            _looks.Begin(View, Projection, 1080);
            for (int i = 0; i < 400; i++)
            {
                var at = new Vector3(i % 20 - 10, i / 20 - 10, -60f - i * 3f);
                _looks.Add(i % 3 == 0 ? Laser : i % 3 == 1 ? Ring : Ball, at, Vector3.Right, i, 0.2f, 0.5f, 1f, 50f);
                _looks.AddFlash(Ball, at, Vector3.Right, 0.5f, 0.5f);
            }
            _looks.Draw(ShotLook.Arc);
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;   // the last frame counts: the lists have grown
        }
        Expect(_looks.DrawCalls is > 0 and <= 7, $"{_looks.DrawCalls} draw calls");
        Expect(bytes == 0, $"a frame allocates {bytes} bytes");
    }

    private void Types()
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        var source = new DirectoryAssetSource(art);
        using var sprites = new ProjectileSpriteRenderer(GraphicsDevice, source);
        int drawn = 0;
        foreach (var (id, type) in core.ProjectileTypes)
        {
            var visual = ProjectileVisual.Resolve(type);
            if (visual.Kind == ProjectileVisualKind.Model) continue;   // the model stays
            var picture = sprites.TextureFor(visual.TextureName);
            Expect(picture is not null, $"type {id}: no picture {visual.TextureName}");
            if (picture is null || Table.StyleOf(visual, picture) is not { } style) { Expect(false, $"type {id} has no look"); continue; }
            drawn++;
            foreach (var look in new[] { ShotLook.Arc, ShotLook.Plasma })
            {
                var (_, _, light) = Shoot(1080, style, new Vector3(0f, 0f, -MathF.Max(style.Radius * 12f, 40f)), Vector3.Right, look);
                var sum = light.Aggregate(Vector3.Zero, (a, b) => a + b);
                Expect(Sum(sum) > 5f, $"type {id} {look}: no light");
                // The same strongest channel as the colour from the picture, or as good as.
                float[] seen = [sum.X, sum.Y, sum.Z], wanted = [style.Main.X, style.Main.Y, style.Main.Z];
                Expect(wanted[Array.IndexOf(seen, seen.Max())] >= wanted.Max() * 0.75f, $"type {id} {look}: light {sum / sum.Length()} for colour {style.Main}");
            }
        }
        Console.WriteLine($"[fx4] {drawn} picture types drawn in both looks");
        Expect(drawn > 90, "too few types");
    }
}
