using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Graphics.PackedVector;

/// <summary>The rules of looks A and B, measured on what the shader draws: light that ends inside its tube, no flame in front of the
/// nozzle, a hull hides what is behind it, no step in the light at any distance, no gaps in the smoke at high speed and low frame
/// rate, a flame that bends to the outside of a turn, no light from a ship whose power is out, no allocations, few draw calls.</summary>
sealed class Check : Game
{
    private const int W = 480, H = 270;
    private int _failures;
    private BoosterPlumeRenderer _draw = null!;
    private BasicEffect _hull = null!;
    private static readonly Matrix Projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(60f), 16f / 9f, 1f, 20000f);
    private static readonly ExhaustPort[] One = [new(new(0f, 0f, -6f), 0.5f, true, true)];

    private Check() => _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 320, PreferredBackBufferHeight = 180, GraphicsProfile = GraphicsProfile.HiDef };

    public static int RunAll()
    {
        using var game = new Check();
        game.Run();
        Console.WriteLine(game._failures == 0 ? "BP1_CHECK_PASS" : $"BP1_CHECK_FAIL {game._failures}");
        return game._failures == 0 ? 0 : 1;
    }

    private void Expect(bool ok, string what) { if (!ok) { _failures++; Console.WriteLine("[bp1] FAIL " + what); } }

    private static BoostingShip Ship(Vector3 at, Vector3 heading, float speed, float power = 1f, short id = 1, ExhaustPort[]? ports = null)
    {
        var back = -Vector3.Normalize(heading); var right = Vector3.Normalize(Vector3.Cross(-back, Vector3.Up));
        return new(id, at, heading * speed, right, Vector3.Cross(right, -back), back, 7f, power, 1f, ports ?? One, false);
    }

    private Vector4[] Picture(BoosterPlumes plumes, float wall = 0f, float zoom = 1f)
    {
        using var target = new RenderTarget2D(GraphicsDevice, W, H, false, SurfaceFormat.HalfVector4, DepthFormat.Depth24);
        GraphicsDevice.SetRenderTarget(target); GraphicsDevice.Clear(Color.Transparent);
        var projection = Projection * Matrix.CreateScale(zoom, zoom, 1f);
        if (wall > 0f)
        {
            // A black hull across the whole picture.
            _hull.Projection = projection;
            GraphicsDevice.DepthStencilState = DepthStencilState.Default; GraphicsDevice.BlendState = BlendState.Opaque; GraphicsDevice.RasterizerState = RasterizerState.CullNone;
            _hull.CurrentTechnique.Passes[0].Apply();
            GraphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleList, new VertexPosition[] { new(new(-4000f, -2000f, -wall)), new(new(4000f, -2000f, -wall)), new(new(0f, 6000f, -wall)) }, 0, 1);
        }
        _draw.Draw(plumes, Vector3.Zero, Matrix.Identity, projection, (int)(H * zoom), null);
        GraphicsDevice.SetRenderTarget(null);
        var raw = new HalfVector4[W * H]; target.GetData(raw);
        return [.. raw.Select(v => v.ToVector4())];
    }

    private static float Light(Vector4 c) => c.X + c.Y + c.Z;
    private static float Sum(Vector4[] p) => p.Sum(Light);

    /// <summary>A ship that has boosted for this long on a straight way across the picture and is now at <paramref name="at"/>.</summary>
    private static BoosterPlumes Fly(BoosterLook look, Vector3 at, Vector3 heading, float speed, float fps, float seconds = 2f, float turn = 0f)
    {
        var plumes = new BoosterPlumes();
        int frames = (int)(seconds * fps); float dt = 1f / fps;
        for (int i = frames; i >= 0; i--)
        {
            float a = -turn * i * dt;
            var h = Vector3.Transform(heading, Matrix.CreateRotationZ(a));
            var side = new Vector3(-heading.Y, heading.X, 0f);
            // The way back along the circle, or along the line.
            var place = turn == 0f ? at - heading * (speed * i * dt)
                : at + (heading * MathF.Sin(a) + side * (1f - MathF.Cos(a))) * (speed / turn);
            plumes.Begin(look, dt); plumes.Add(Ship(place, h, speed), Vector3.Zero); plumes.End(Vector3.Zero);
        }
        return plumes;
    }

    protected override void Draw(GameTime gameTime)
    {
        _hull = new BasicEffect(GraphicsDevice) { DiffuseColor = Vector3.Zero };
        _draw = new BoosterPlumeRenderer(new Effect(GraphicsDevice, File.ReadAllBytes(Path.Combine("src/Allegiance.ClientCore.MonoGame", BoosterPlumeRenderer.ShaderPath))));
        foreach (var look in new[] { BoosterLook.Jet, BoosterLook.Blaze })
            foreach (bool low in new[] { false, true })
            {
                _draw.Simple = low; _draw.NoFlames = _draw.NoSmoke = false;
                string name = $"{look}{(low ? " low" : "")}";
                Flames(look, name); Hidden(look, name); Distance(look, name); Smoke(look, name); Turn(look, name); Memory(look, name);
            }
        _draw.Dispose(); _hull.Dispose();
        Exit();
    }

    private void Flames(BoosterLook look, string name)
    {
        _draw.NoSmoke = true;
        // Flies to the left: the nozzle is 6 units right of the ship's place, the flame goes on to the right.
        var p = Picture(Fly(look, new(-8f, 0f, -30f), -Vector3.UnitX, 100f, 60f));
        float unit = H / 2f / MathF.Tan(MathHelper.ToRadians(30f)) / 30f;
        int nozzle = (int)(W / 2f - 2f * unit);
        float ahead = 0f, edge = 0f, all = Sum(p), worst = 0f;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                var c = p[y * W + x];
                if (x < nozzle - 2f * unit) ahead += Light(c);
                if (x is 0 or W - 1 || y is 0 or H - 1) edge += Light(c);
                worst = MathF.Max(worst, MathF.Max(-c.X, MathF.Max(c.W - 1.001f, float.IsFinite(Light(c)) ? 0f : 9f)));
            }
        Expect(all > 50f, $"{name}: no flame ({all:0.0})");
        Expect(ahead < all * 0.002f, $"{name}: {ahead / all:0.000} of the light is ahead of the nozzle");
        Expect(edge < 0.05f && worst <= 0f, $"{name}: light at the edge {edge:0.00}, values out of range {worst:0.00}");
        // The light ends softly inside the tube: no neighbouring pixels on the outline differ by more than the flame's own detail.
        float rim = 0f;
        for (int x = 1; x < W; x++)
            for (int y = 1; y < H; y++)
                {
                    // On both sides of the outline; the light and what is hidden.
                    float here = Light(p[y * W + x]) + p[y * W + x].W, left = Light(p[y * W + x - 1]) + p[y * W + x - 1].W, up = Light(p[(y - 1) * W + x]) + p[(y - 1) * W + x].W;
                    if (here == 0f) rim = MathF.Max(rim, MathF.Max(left, up));
                    else if (x > nozzle + 3f * unit && (left == 0f || up == 0f)) rim = MathF.Max(rim, here);
                }
        Expect(rim < 0.02f, $"{name}: a hard edge of {rim:0.000} where the tube ends");
        Console.WriteLine($"[bp1] {name}: light at the outline {rim:0.0000}");
        // From straight behind, and with the eye inside the flame.
        Expect(Sum(Picture(Fly(look, new(0f, 0f, -40f), -Vector3.UnitZ, 100f, 60f))) > 20f, $"{name}: nothing from behind");
        Expect(Sum(Picture(Fly(look, new(0f, 0f, 0f), Vector3.UnitX, 100f, 60f))) < 1e4f, $"{name}: too bright from inside");
        var dead = new BoosterPlumes(); dead.Begin(look, 0.1f); dead.Add(Ship(new(0f, 0f, -30f), Vector3.UnitX, 100f, 0f), Vector3.Zero); dead.End(Vector3.Zero);
        Expect(Sum(Picture(dead)) == 0f, $"{name}: light without power");
        _draw.NoSmoke = false;
    }

    private void Hidden(BoosterLook look, string name)
    {
        var plumes = Fly(look, new(-8f, 0f, -60f), -Vector3.UnitX, 100f, 60f);
        float open = Sum(Picture(plumes)), before = Sum(Picture(plumes, wall: 40f)), behind = Sum(Picture(plumes, wall: 90f));
        Expect(before == 0f, $"{name}: {before:0.0} shines through a hull");
        Expect(behind > open * 0.98f, $"{name}: a hull behind the exhaust hides it");
    }

    // The light over the distance: it only falls, and no step is larger than the way the picture shrinks. Times and place in the
    // flicker are the same for all.
    private void Distance(BoosterLook look, string name)
    {
        float last = -1f, worst = 0f, at = 0f;
        for (float d = 60f; d < 5000f; d *= 1.04f)
        {
            float light = Sum(Picture(Fly(look, new(0f, 0f, -d), -Vector3.UnitX, 100f, 30f, 1.6f)));
            if (last > 3f)
            {
                // A perfect picture loses 8% of its light with each step of 4%.
                float step = MathF.Abs(light / last - 1f / (1.04f * 1.04f));
                if (step > worst) (worst, at) = (step, d);
            }
            last = light;
        }
        Expect(worst < 0.16f, $"{name}: the light jumps by {worst:0.00} at {at:0} units");
        Console.WriteLine($"[bp1] {name}: largest step of light over distance {worst:0.000} at {at:0} units");
    }

    // 320 units a second at 15 pictures a second: 21 units from one picture to the next.
    private void Smoke(BoosterLook look, string name)
    {
        _draw.NoFlames = true;
        float worst = 1f;
        foreach (var (speed, fps) in new[] { (100f, 60f), (320f, 15f), (320f, 144f) })
        {
            var p = Picture(Fly(look, new(-30f, 0f, -70f), -Vector3.UnitX, speed, fps));
            var columns = new float[W];
            for (int x = 0; x < W; x++) for (int y = 0; y < H; y++) columns[x] += p[y * W + x].W + Light(p[y * W + x]);
            // Inside the trail no column may be much thinner than both a little before and a little after it.
            int from = Array.FindIndex(columns, c => c > columns.Max() * 0.5f), to = Array.FindLastIndex(columns, c => c > columns.Max() * 0.5f);
            Expect(to - from > 40, $"{name}: no trail at {speed} units");
            float here = 1f; int where = 0;
            for (int x = from + 14; x < to - 14; x++)
            {
                float v = columns[x] / MathF.Min(columns[(x - 14)..x].Max(), columns[(x + 1)..(x + 15)].Max());
                if (v < here) (here, where) = (v, x);
            }
            Console.WriteLine($"[bp1] {name} smoke at {speed} units, {fps} fps: {here:0.00} at column {where} of {from}-{to}");
            worst = MathF.Min(worst, here);
        }
        Expect(worst > 0.6f, $"{name}: gaps in the smoke, {worst:0.00} of what is beside them");
        Console.WriteLine($"[bp1] {name}: thinnest place of the smoke {worst:0.00} of its neighbours");
        _draw.NoFlames = false;
    }

    // Gas that left t seconds ago keeps the ship's speed of then, and was thrown out along the ship's back of then. In a turn of w
    // radians a second it lies beside the straight line by w * t * (length - speed * t / 2): to the inside of the turn behind a
    // slow ship, as with a hose, and to the outside behind a fast one.
    private void Turn(BoosterLook look, string name)
    {
        const float T = 0.2f, Length = 10f, W_ = 1.2f;
        var straight = Fly(look, new(0f, 0f, -60f), Vector3.UnitX, 300f, 60f).Bend(1, T, Length);
        Expect(straight.Length() < 0.02f, $"{name}: bent on a straight way by {straight.Length():0.000}");
        foreach (float speed in new[] { 20f, 200f })
            foreach (float turn in new[] { W_, -W_ })
            {
                var bend = Fly(look, new(0f, 0f, -60f), Vector3.UnitX, speed, 60f, turn: turn).Bend(1, T, Length);
                float exact = Math.Clamp(turn * T * (Length - speed * T / 2f), -0.35f * Length, 0.35f * Length);
                Expect(MathF.Abs(bend.Y - exact) < 0.25f * MathF.Abs(exact), $"{name}: at {speed} units and {turn} a second it bends by {bend.Y:0.00}, not {exact:0.00}");
            }
    }

    private void Memory(BoosterLook look, string name)
    {
        var plumes = new BoosterPlumes(); long bytes = 0;
        for (int frame = 0; frame < 150; frame++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            plumes.Begin(look, 1f / 60f);
            for (short i = 1; i <= 200; i++) plumes.Add(Ship(new(i % 20 * 15f - 150f, i / 20 * 12f - 60f, -100f - i * 3f + frame * 0.2f), Vector3.UnitX, 100f, id: i), Vector3.Zero);
            plumes.End(Vector3.Zero);
            if (frame > 120) _draw.Draw(plumes, Vector3.Zero, Matrix.Identity, Projection, 1080, null);
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;   // the last frame counts: the arrays have grown
        }
        Expect(bytes == 0, $"{name}: a frame allocates {bytes} bytes");
        Expect(plumes.TrailCount == BoosterPlumes.MaxShips && _draw.Flames == 200 && _draw.DrawCalls <= 3, $"{name}: {plumes.TrailCount} trails, {_draw.Flames} flames, {_draw.DrawCalls} calls");
        GraphicsDevice.SetRenderTarget(null);
    }
}
