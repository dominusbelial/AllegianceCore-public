using System.Diagnostics;
using System.Globalization;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

/// <summary>What the exhaust of 10, 100 and 200 boosting ships costs at 1920x1080, in every look and effects tier. Every sample is
/// ten whole frames, one after the other: a card's answer jumps by some 3 ms from one frame to the next. "cpu" is the time the calls
/// take (moving, emitting and drawing), "all" the time until the pictures are finished, less that of empty ones, per frame. The
/// order of the cases changes every round, and each number is the mean of the middle half. Only the exhaust is drawn, no hulls, so
/// nothing is hidden: the worst case. Soft edges of today's smoke at hulls are left out, which favours "standard" a little.</summary>
sealed class Perf : Game
{
    private const int Repeat = 10;
    private const float Step = 1f / 60f;

    private Perf()
    {
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 1920, PreferredBackBufferHeight = 1080, SynchronizeWithVerticalRetrace = false, GraphicsProfile = GraphicsProfile.HiDef };
        IsFixedTimeStep = false;
    }

    private double _seconds = 20;
    public static int Run(string[] args)
    {
        using var game = new Perf();
        if (args.FirstOrDefault(a => a.StartsWith("seconds=")) is { } s) game._seconds = double.Parse(s[8..], CultureInfo.InvariantCulture);
        game.Run(); return 0;
    }

    private sealed record Hull(float Radius, float Scale, IReadOnlyList<MdlFrame> Frames, IReadOnlyList<ExhaustPort> Ports);

    private sealed class Case(string look, string tier)
    {
        public readonly string Look = look, Tier = tier;
        public readonly ShipEngineTrailParticles Standard = new(); public readonly List<TrailParticleView> Views = [];
        public readonly BoosterClassicParticles Classic = new(); public readonly List<ParticleBillboard> Decals = [];
        public readonly BoosterPlumes Plumes = new(); public readonly RandomTrailSource Random = new(5);
        public float Time; public int Calls; public long Bytes;
        public readonly List<double> Cpu = [], All = [];
    }

    protected override void Draw(GameTime gameTime)
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        var gd = GraphicsDevice;
        using var textures = NativeEffectTextures.Load(gd, new DirectoryAssetSource(art));
        using var batcher = new ParticleBillboardBatcher(gd);
        using var plumes = new BoosterPlumeRenderer(new Effect(gd, File.ReadAllBytes(Path.Combine("src/Allegiance.ClientCore.MonoGame", BoosterPlumeRenderer.ShaderPath))));
        var assets = new VfxAssets(gd);
        using var native = new ShipEngineTrailRenderer(gd, textures);
        using var enhanced = new ShipEngineTrailRenderer(gd, textures, assets.Smoke.Length > 0 ? new EnhancedSmokeField(gd, assets) : null);
        using var target = new RenderTarget2D(gd, 1920, 1080, false, SurfaceFormat.HalfVector4, DepthFormat.Depth24);
        var view = Matrix.Identity;
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(60f), 16f / 9f, 1f, 20000f);
        short[] ids = [123, 288, 210, 304, 414, 281, 120, 123, 210, 591];
        var hulls = ids.Select(id =>
        {
            var hull = core.HullTypes[id]; string stem = hull.ModelName.Trim().ToLowerInvariant();
            var mdl = MdlFile.Parse(File.ReadAllBytes(Path.Combine(art, stem + ".mdl")));
            return new Hull(hull.Length / 2f, NativeShipResolver.NativeScaleForLength(hull.Length, NativeShipResolver.MaxVertexRadius(mdl.Meshes, NativeShipResolver.LevelsForRadius(stem, mdl))), mdl.Frames, ShipExhaust.Measure(mdl.Meshes, mdl.Frames));
        }).ToArray();
        Console.WriteLine($"[bp1] {gd.Adapter.Description}, {Environment.ProcessorCount} processors, enhanced smoke {(assets.Smoke.Length > 0 ? "loaded" : "MISSING")}");
        Console.WriteLine("ships  look      tier                 cpu ms   all ms  calls  bytes/frame  samples");
        foreach (int count in new[] { 10, 100, 200 })
        {
            // Each ship flies a circle of its own, up to 1,200 units away.
            var random = new Random(4);
            float N() => (float)random.NextDouble() * 2f - 1f;
            var ways = new (Vector3 Middle, Vector3 A, Vector3 B, float Circle, float From)[count];
            for (int i = 0; i < count; i++)
            {
                float far = 80f + 1100f * MathF.Pow((float)random.NextDouble(), 0.7f);
                var a = Vector3.Normalize(new Vector3(N(), N() * 0.5f, N())); var b = Vector3.Normalize(Vector3.Cross(a, new Vector3(N(), N(), N())));
                ways[i] = (new Vector3(N() * far * 0.8f, N() * far * 0.45f, -far - 60f), a, b, 80f + 60f * MathF.Abs(N()), N() * 3f);
            }
            var ships = new EngineTrailShip[count];
            void Fly(float time)
            {
                for (int i = 0; i < count; i++)
                {
                    var (middle, a, b, circle, from) = ways[i];
                    float w = 110f / circle * time + from;
                    var heading = b * MathF.Cos(w) - a * MathF.Sin(w); var at = middle + (a * MathF.Cos(w) + b * MathF.Sin(w)) * circle;
                    var facing = new Orientation(); facing.Set(new SimVec(heading.X, heading.Y, heading.Z), new SimVec(0f, 1f, 0f));
                    ships[i] = new((short)(i + 1), new SimVec(at.X, at.Y, at.Z), new SimVec(heading.X * 110f, heading.Y * 110f, heading.Z * 110f), facing, hulls[i % hulls.Length].Radius, 1f);
                }
            }
            Case[] cases = [new("empty", ""), new("standard", "Native"), new("standard", "Enhanced/Volumetric"), new("classic", "all"),
                new("a", "Low"), new("b", "Low"), new("a", "Medium/High"), new("b", "Medium/High")];
            void Frame(Case c, bool draw)
            {
                switch (c.Look)
                {
                    case "standard":
                        c.Standard.Update(Step);
                        for (int i = 0; i < count; i++) c.Standard.Emit(ships[i], Step, c.Random);
                        c.Views.Clear(); c.Views.AddRange(c.Standard.Enumerate());
                        if (draw) (c.Tier == "Native" ? native : enhanced).Draw(c.Views, Vector3.Zero, view, projection);
                        c.Calls = 2;
                        break;
                    case "classic":
                        c.Classic.Update(Step);
                        for (int i = 0; i < count; i++) { var h = hulls[i % hulls.Length]; c.Classic.Emit(ships[i], h.Frames, h.Scale, Step, c.Random); }
                        c.Classic.Gather(BoosterClassicParticles.Kind.Booster, Vector3.Zero, c.Decals);
                        if (draw && c.Decals.Count > 0) batcher.Draw(c.Decals, textures.TextureFor(NativeEffectTextures.BoosterStem)!, view, projection);
                        c.Calls = 1;
                        break;
                    case "a" or "b":
                        c.Plumes.Begin(c.Look == "a" ? BoosterLook.Jet : BoosterLook.Blaze, Step);
                        for (int i = 0; i < count; i++) { var h = hulls[i % hulls.Length]; c.Plumes.Add(BoostingShip.From(ships[i], h.Scale, h.Ports, false), Vector3.Zero); }
                        c.Plumes.End(Vector3.Zero);
                        plumes.Simple = c.Tier == "Low";
                        if (draw) { plumes.Draw(c.Plumes, Vector3.Zero, view, projection, 1080, null); c.Calls = plumes.DrawCalls; }
                        break;
                }
            }
            for (float t = 0f; t < 2.2f; t += Step) { Fly(t); foreach (var c in cases) Frame(c, false); }
            var one = new Microsoft.Xna.Framework.Graphics.PackedVector.HalfVector4[1];
            var watch = Stopwatch.StartNew();
            for (int round = -1; round < 41 && (round < 5 || watch.Elapsed.TotalSeconds < _seconds); round++)
                for (int k = 0; k < cases.Length; k++)
                {
                    var c = cases[(k + Math.Abs(round)) % cases.Length];
                    gd.SetRenderTarget(target); gd.Clear(Color.Black);
                    target.GetData(0, new Rectangle(0, 0, 1, 1), one, 0, 1);
                    gd.SetRenderTarget(target);
                    double cpu = 0; long bytes = 0, begin = Stopwatch.GetTimestamp(), idle = 0;
                    for (int again = 0; again < Repeat; again++)
                    {
                        long fly = Stopwatch.GetTimestamp();
                        Fly(2.2f + (c.Time += Step));   // the ships' own movement is not the exhaust's cost
                        long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                        idle += start - fly;
                        Frame(c, true);
                        cpu += Stopwatch.GetTimestamp() - start; bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                    }
                    target.GetData(0, new Rectangle(0, 0, 1, 1), one, 0, 1);
                    double all = Stopwatch.GetTimestamp() - begin - idle;
                    if (round < 0) continue;
                    c.Cpu.Add(cpu * 1000.0 / Stopwatch.Frequency / Repeat); c.All.Add(all * 1000.0 / Stopwatch.Frequency / Repeat); c.Bytes = bytes;
                }
            static double Middle(List<double> v) => v.Order().Skip(v.Count / 4).Take(v.Count / 2 + 1).Average();
            foreach (var c in cases.Skip(1))
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[bp1] {count,3}  {c.Look,-9} {c.Tier,-20} {Middle(c.Cpu),7:0.000} {Middle(c.All) - Middle(cases[0].All),8:0.00} {c.Calls,6} {c.Bytes,12} {c.Cpu.Count,8}"));
        }
        gd.SetRenderTarget(null);
        Exit();
    }
}
