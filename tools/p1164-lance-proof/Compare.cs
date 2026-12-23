#if LASER_PROTO
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Visual;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;
using XnaVec = Microsoft.Xna.Framework.Vector3;

namespace Prototype
{
    /// <summary>The few members the prototype's Game1 partial needs around it.</summary>
    public sealed partial class Game1(GraphicsDevice device)
    {
        private sealed class Session { public readonly Self World = new(); public readonly object Gate = new(); }
        private sealed class Self { public short? MyShipId; }
        private readonly Session _session = new();
        private readonly ClientWorld _world = new();
        private GraphicsDevice GraphicsDevice => device;

        public void Capture(Round r, short me, int mount)
        {
            _session.World.MyShipId = me;
            // The prototype's own-round path (launcher id, mount -1 for a round the server sent).
            TryCaptureLaserRound(HashCode.Combine(r.Spawn.X, r.Spawn.Y, r.Spawn.Z, r.Type), r.At, r.Velocity, r.Age, r.Visual, r.Launcher, mount);
        }
        public bool Trigger(bool down) => GateLaserTrigger(down);
        public void Draw(short me, PredictedPose pose, XnaVec eye, Matrix view, Matrix projection, float dt) =>
            DrawLaserStreaks(_world, me, PoseConverter.ToXna(pose.Position), PoseConverter.ToXnaRotation(pose.Orientation), pose, eye, view, projection, dt, 0);
    }

    public readonly record struct Round(SimVec Spawn, SimVec At, SimVec Velocity, float Age, ProjectileVisual Visual, short Launcher, short Type = 1010);
}

/// <summary>Runs both versions through the same scripted shots at 60 frames a second and compares every frame.</summary>
sealed class Compare : Game
{
    private const float Dt = 1f / 60f, Speed = 625f;
    private const short Me = 7;
    private static readonly ProjectileVisual Lance = new(ProjectileVisualKind.LaserStreak, "", "laserstreak", 2f, 0f, 3f, 1f, .04f, 0f);
    private readonly string _output;
    private readonly int _width, _height;
    public bool Failed { get; private set; }

    public Compare(string output, (int W, int H) size)
    {
        (_output, _width, _height) = (output, size.W, size.H);
        Directory.CreateDirectory(output);
        _ = new GraphicsDeviceManager(this) { GraphicsProfile = GraphicsProfile.HiDef, PreferredBackBufferWidth = 640, PreferredBackBufferHeight = 360 };
    }

    /// <summary>One frame of a script: the rounds alive now and the firing ship's pose.</summary>
    private sealed record Shot(string Name, float Seconds, Func<float, (List<Prototype.Round> Rounds, PredictedPose Ship)> At, XnaVec Eye, XnaVec Target,
        float[] Stills, float ReleaseAt = float.MaxValue, int PrototypeMount = -1);

    protected override void Draw(GameTime gameTime)
    {
        using var eight = new RenderTarget2D(GraphicsDevice, _width, _height, false, SurfaceFormat.Color, DepthFormat.Depth24);
        using var wide = new RenderTarget2D(GraphicsDevice, _width, _height, false, SurfaceFormat.HalfVector4, DepthFormat.Depth24);
        using var tonemap = new HdrOutputTransform(GraphicsDevice, new Effect(GraphicsDevice, File.ReadAllBytes("src/Allegiance.ClientCore.MonoGame/Content/Shaders/Tonemap.ogl.mgfxo")));
        using var ours = new LaserStreakRenderer(GraphicsDevice);
        using var sprites = new SpriteBatch(GraphicsDevice);
        using var backdrop = Backdrop();
        foreach (var shot in Shots())
        {
            var prototype = new Prototype.Game1(GraphicsDevice);
            var beams = new CrystalLanceBeams();
            var view = Matrix.CreateLookAt(XnaVec.Zero, shot.Target - shot.Eye, XnaVec.Up);
            var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(50f), _width / (float)_height, 1f, 10000f);
            int worst = 0, worstHdr = 0, frames = 0;
            float worstAt = 0f;
            for (int i = 0; i * Dt <= shot.Seconds; i++, frames++)
            {
                float t = i * Dt;
                bool held = t < shot.ReleaseAt;
                prototype.Trigger(held);
                beams.GateTrigger(held, t);
                var (rounds, ship) = shot.At(t);
                foreach (var r in rounds)
                {
                    prototype.Capture(r, Me, shot.PrototypeMount);
                    beams.Capture(new LanceRoundKey(r.Spawn, r.Type, 0, r.Launcher), PoseConverter.ToXna(r.At), PoseConverter.ToXna(r.Velocity), r.Age,
                        new XnaVec(r.Visual.R, r.Visual.G, r.Visual.B), r.Launcher == Me);
                }
                var before = Frame(eight, () => prototype.Draw(Me, ship, shot.Eye, view, projection, Dt));
                beams.Advance(Dt, (short id, out XnaVec at, out Matrix rotation) =>
                {
                    at = PoseConverter.ToXna(ship.Position); rotation = PoseConverter.ToXnaRotation(ship.Orientation);
                    return id == Me;
                });
                var after = Frame(eight, () => Ours(hdr: false));
                int difference = Largest(before, after);
                if (difference > worst) (worst, worstAt) = (difference, t);
                if (!shot.Stills.Any(s => Math.Abs(s - t) < Dt / 2)) continue;
                Frame(wide, () => Ours(hdr: true));
                tonemap.Render(wide, eight, new HdrGrade(HdrCurve.Neutral, 1f, 1f, 0f, 0f));
                var graded = Read(eight);
                worstHdr = Math.Max(worstHdr, Largest(before, graded));
                Save($"{shot.Name}-{(int)MathF.Round(t * 1000):0000}ms", before, after, graded);
            }
            Console.WriteLine($"[p1164] {shot.Name} {_width}x{_height}: {frames} frames, largest pixel difference {worst}/255 (at {worstAt:0.000}s); HDR scene against the prototype {worstHdr}/255");
            if (worst > 0) Fail($"{shot.Name}: pictures differ");

            void Ours(bool hdr)
            {
                ours.Begin(view, projection, GraphicsDevice.Viewport.Height);
                foreach (var b in beams.Beams) ours.Add(b.Tail - shot.Eye, b.Head - shot.Eye, b.Color);
                foreach (var g in beams.Glints) ours.AddGlint(g.Position - shot.Eye, g.WorldSize, g.MinPixels, g.Color);
                ours.Draw(view, projection, hdr);
            }
        }
        Console.WriteLine(Failed ? "P1164_COMPARE_FAIL" : "P1164_COMPARE_PASS");
        Exit();

        Color[] Frame(RenderTarget2D target, Action draw)
        {
            GraphicsDevice.SetRenderTarget(target);
            GraphicsDevice.Clear(Color.Black);
            sprites.Begin(blendState: BlendState.Opaque, depthStencilState: DepthStencilState.None);
            sprites.Draw(backdrop, new Rectangle(0, 0, _width, _height), Color.White);
            sprites.End();
            draw();
            GraphicsDevice.SetRenderTarget(null);
            return target.Format == SurfaceFormat.Color ? Read(target) : [];
        }
    }

    private static IEnumerable<Shot> Shots()
    {
        // The prototype's own check: three far-apart emitters meeting at a point this far ahead of a parked camera.
        foreach (int distance in new[] { 150, 600, 1500 })
        {
            float span = distance * .55f;
            var target = new SimVec(0, 0, -distance);
            SimVec[] from = [new(-span, span * .25f, -distance), new(span, span * .12f, -distance), new(0, -span * .7f, -distance - span)];
            float reach = from.Max(f => (f - target).Length()) / Speed;
            yield return new($"volley-{distance}", reach + .5f, t =>
            {
                var rounds = new List<Prototype.Round>();
                foreach (var f in from)
                {
                    var way = target - f;
                    if (Speed * t < way.Length()) rounds.Add(new(f, f + way.Normalize() * (Speed * t), way.Normalize() * Speed, t, Lance, -1));
                }
                return (rounds, new PredictedPose(default, Orientation.Identity));
            }, XnaVec.Zero, new XnaVec(0, 0, -distance), [MathF.Round(reach * .5f / Dt) * Dt, MathF.Round(reach / Dt) * Dt + 4 * Dt]);
        }
        // A fighter firing both Lances while it flies and turns: held to the end, then the same with the key let go.
        // The prototype only frees a beam it predicted itself (mount >= 0), which is how the look was approved.
        yield return Fighter("held", float.MaxValue, -1);
        yield return Fighter("released", .3f, 0);
    }

    private static Shot Fighter(string name, float releaseAt, int prototypeMount) => new($"fighter-{name}", 1.4f, t =>
    {
        var facing = new Orientation();
        facing.Set(new SimVec(MathF.Sin(.5f * t), 0, -MathF.Cos(.5f * t)));
        var ship = new PredictedPose(new SimVec(20f * t, 0, -90f * t), facing);
        var rounds = new List<Prototype.Round>();
        foreach (float side in new[] { -2.4f, 2.4f })
        {
            var spawn = new SimVec(side, 0, -6f);
            var velocity = new SimVec(0, 0, -Speed);
            if (t < 1f) rounds.Add(new(spawn, spawn + velocity * t, velocity, t, Lance, Me));
        }
        return (rounds, ship);
    }, new XnaVec(12f, 9f, 32f), new XnaVec(0, 0, -160f), [6 * Dt, 24 * Dt, 62 * Dt], releaseAt, prototypeMount);

    private Texture2D Backdrop()
    {
        // Dark space with a brighter cloud, so additive light is checked over more than black.
        var pixels = new Color[256 * 144];
        for (int i = 0; i < pixels.Length; i++)
        {
            float x = i % 256 / 256f - .62f, y = i / 256 / 144f - .45f, cloud = MathF.Exp(-(x * x + y * y) * 22f);
            pixels[i] = new Color(.02f + .30f * cloud, .02f + .34f * cloud, .05f + .42f * cloud);
        }
        var texture = new Texture2D(GraphicsDevice, 256, 144);
        texture.SetData(pixels);
        return texture;
    }

    private static Color[] Read(RenderTarget2D target)
    {
        var pixels = new Color[target.Width * target.Height];
        target.GetData(pixels);
        return pixels;
    }

    private static int Largest(Color[] a, Color[] b)
    {
        int worst = 0;
        for (int i = 0; i < a.Length; i++)
            worst = Math.Max(worst, Math.Max(Math.Abs(a[i].R - b[i].R), Math.Max(Math.Abs(a[i].G - b[i].G), Math.Abs(a[i].B - b[i].B))));
        return worst;
    }

    /// <summary>Prototype, ours and ours in the HDR scene, side by side.</summary>
    private void Save(string name, params Color[][] pictures)
    {
        using var strip = new Texture2D(GraphicsDevice, _width * pictures.Length, _height);
        for (int p = 0; p < pictures.Length; p++)
        {
            for (int i = 0; i < pictures[p].Length; i++) pictures[p][i].A = 255;
            strip.SetData(0, new Rectangle(p * _width, 0, _width, _height), pictures[p], 0, pictures[p].Length);
        }
        using var file = File.Create(Path.Combine(_output, $"{name}.png"));
        strip.SaveAsPng(file, strip.Width, strip.Height);
    }

    private void Fail(string why) { Failed = true; Console.WriteLine("[p1164] FAIL " + why); }
}
#endif
