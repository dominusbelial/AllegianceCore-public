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

    // FX5 — a full cannon of level 2 and a Mini-LC of level 1, as ShotStyle.CannonOf makes them from the model at its file's length.
    private static readonly ShotStyle Cannon = Heavy(125f, 1f), Mini = Heavy(75f, 0.5f);
    private static ShotStyle Heavy(float radius, float thick) => ShotStyle.CannonOf(new ProjectileVisual(ProjectileVisualKind.Model, "dn_ptlascan1", "", radius, 0f, 0f, 1f, 1f, 1f),
        new ShotArt(new(1f, 0.2f, 0.04f), new(1f, 0.2f, 0.04f), 0.5f), (0f, 250f, thick))!.Value;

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
        if (style.Form == ShotForm.Cannon) _looks.AddCannon(style, at, along, 0f, time, 0.25f, 1f);
        else _looks.Add(style, at, along, 0f, time, 0.25f, 1f, 1000f);
        _looks.Draw(look, look == ShotLook.Plasma ? LaserCannonLook.Plasma : LaserCannonLook.Arc);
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
                Cannons(look, low, name);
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

    /// <summary>FX5 — a laser cannon's bolt starts at the shot's position and ends at the model's end, 250 units ahead of it.</summary>
    private void Cannons(ShotLook look, bool low, string name)
    {
        foreach (var (what, style) in new[] { ("cannon", Cannon), ("mini", Mini) })
        {
            float pixel = 2f * MathF.Tan(MathHelper.ToRadians(30f)) * 900f / 1080f;
            var (w, h, light) = Shoot(1080, style, new Vector3(-125f, 0f, -900f), Vector3.Right, look, low);
            float all = light.Sum(Sum), before = 0f, ahead = 0f, bright = 0f;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float along = (x + 0.5f - w / 2f) * pixel + 125f, v = Sum(light[y * w + x]);
                    if (along < -2f) before += v;
                    if (along > 252f) ahead += v;
                    if (along > 125f) bright += v;
                }
            Expect(all > 5f, $"{name}: no {what}");
            Expect(before / all < 0.002f, $"{name}: {what}: {before / all:P2} of the light before the muzzle");
            Expect(ahead / all < 0.02f, $"{name}: {what}: {ahead / all:P2} of the light ahead of the head");
            Expect(bright / all > 0.6f, $"{name}: {what}: the head half has only {bright / all:P0} of the light");
            // Thin lines, far flicker and depth, as for the other forms.
            float least = 99f, min = float.MaxValue, max = 0f;
            foreach (float distance in new[] { 250f, 1200f, 4000f })
                foreach (int height in new[] { 1080, 2160 })
                {
                    float unit = 2f * MathF.Tan(MathHelper.ToRadians(30f)) * distance / height;
                    var (lw, lh, line_) = Shoot(height, style, new Vector3(-215f, 0.3f * unit, -distance), Vector3.Right, look, low);
                    float sum = 0f, peak = 0f;
                    for (int y = 0; y < lh; y++) { float v = Sum(line_[y * lw + lw / 2]); sum += v; peak = MathF.Max(peak, v); }
                    least = MathF.Min(least, sum / MathF.Max(peak, 1e-6f));
                }
            Expect(least >= 1.5f, $"{name}: {what}: a line of {least:0.00} pixels");
            float far = 2f * MathF.Tan(MathHelper.ToRadians(30f)) * 3000f / 1080f;
            for (int i = 0; i < 8; i++)
            {
                float sum = Shoot(1080, style, new Vector3(far * i * 0.37f, far * i / 8f, -3000f), Vector3.Normalize(new Vector3(1f, 0.13f, 0.2f)), look, low).Light.Sum(Sum);
                min = MathF.Min(min, sum); max = MathF.Max(max, sum);
            }
            Expect(min > 0f && max / min < 1.12f, $"{name}: a far {what} flickers, light {min:0.00} to {max:0.00}");
            float hidden = Shoot(1080, style, new Vector3(-200f, 0f, -90f), Vector3.Right, look, low, wall: 80f).Light.Max(Sum);
            float shown = Shoot(1080, style, new Vector3(-200f, 0f, -90f), Vector3.Right, look, low, wall: 100f).Light.Max(Sum);
            Expect(hidden == 0f && shown > 0.3f, $"{name}: {what} behind a hull {hidden:0.00}, before it {shown:0.00}");
            // End on, towards the eye: a round light. Through the eye: never a full picture.
            var (ew, eh, end) = Shoot(1080, style, new Vector3(0f, 0f, -330f), Vector3.Backward, look, true);
            int x0 = ew, x1 = 0, y0 = eh, y1 = 0;
            for (int y = 0; y < eh; y++) for (int x = 0; x < ew; x++) if (Sum(end[y * ew + x]) > 0.3f) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            Expect(x1 - x0 > 5 && Math.Abs((x1 - x0) - (y1 - y0)) <= 3, $"{name}: {what} end on: {x1 - x0 + 1} x {y1 - y0 + 1} pixels");
            foreach (float beside in new[] { 0f, 0.5f, 1f, 3f, 6f })
            {
                var lit = Shoot(1080, style, new Vector3(beside, 0f, -150f), Vector3.Backward, look, low).Light;
                Expect(lit.Average(Sum) < 0.6f, $"{name}: {what} passing {beside} units beside the eye fills the picture, {lit.Average(Sum):0.00}");
            }
        }
        // Past the eye: the bolt runs on to the edge of the picture, and a hull behind it takes nothing away.
        foreach (float beside in new[] { -40f, 20f, 34f, 120f })
            foreach (float gone in new[] { 0f, 120f, 170f })
            {
                Vector3 gun = new(0f, 0f, -330f), way = Vector3.Normalize(new Vector3(beside, -25f, 60f) - gun);
                var at = gun + way * gone;
                var (w, h, light) = Shoot(180, Cannon, at, way, look, low);
                int dark = 0, seen = 0;
                for (float s = 30f; s < 249f; s += 0.5f)
                {
                    var p = at + way * s;
                    if (p.Z > -14f) break;
                    float scale = 90f / MathF.Tan(MathHelper.ToRadians(30f)) / -p.Z;
                    int x = (int)(w * 0.5f + p.X * scale), y = (int)(h * 0.5f - p.Y * scale);
                    if (Math.Abs(x - w / 2) >= 158 || Math.Abs(y - h / 2) >= 88) break;   // the edge of the real picture
                    if ((p - Vector3.Zero).Length() < Cannon.Radius * 3f) continue;   // right beside the eye it fades
                    seen++; if (Sum(light[y * w + x]) < 0.02f) dark++;
                }
                Expect(seen > 20 && dark == 0, $"{name}: cannon passing {beside} units beside the eye, {gone} flown: dark at {dark} of {seen} places");
                float free = light.Sum(Sum), before = Shoot(180, Cannon, at, way, look, low, wall: 420f).Light.Sum(Sum);
                Expect(before > free * 0.98f, $"{name}: cannon passing {beside} units beside the eye, {gone} flown: a hull behind it takes light, {before:0} of {free:0}");
            }
        // The Mini-LC is the smaller, level 2 the stronger.
        float Light(in ShotStyle style) => Shoot(1080, style, new Vector3(-125f, 0f, -500f), Vector3.Right, look, low).Light.Sum(Sum);
        float full1 = Light(Heavy(125f, 0.5f)), full2 = Light(Cannon), mini1 = Light(Mini), mini2 = Light(Heavy(75f, 1f));
        Expect(mini1 < full1 * 0.7f && mini2 < full2 * 0.7f && full2 > full1 * 1.15f && mini2 > mini1 * 1.15f, $"{name}: light of cannon {full1:0} and {full2:0}, of Mini-LC {mini1:0} and {mini2:0}");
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
                _looks.AddCannon(Cannon, at, Vector3.Right, 0f, 0.2f, 0.5f, 1f);
                _looks.AddCannonFlash(Cannon, at, Vector3.Right, 0.5f, 0.5f, 0.5f, false);
            }
            _looks.Draw(ShotLook.Arc, LaserCannonLook.Plasma);
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;   // the last frame counts: the lists have grown
        }
        Expect(_looks.DrawCalls is > 0 and <= 10, $"{_looks.DrawCalls} draw calls");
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
