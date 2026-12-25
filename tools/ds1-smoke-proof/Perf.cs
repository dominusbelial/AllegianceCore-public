using System.Diagnostics;
using System.Globalization;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;
using XnaVec = Microsoft.Xna.Framework.Vector3;

/// <summary>A battle of emitters round the camera, the nearest 80 units away and most of them within 1,200.</summary>
sealed class Battle
{
    public const float Step = 1f / 60f;
    public const int Vents = 5;   // half the hull gone
    private readonly (XnaVec Middle, XnaVec A, XnaVec B, float Circle, float From)[] _ways;
    private readonly float _speed;
    private readonly Orientation[] _facings;
    public readonly DamageDebrisParticles Damage = new(); public readonly MissileTrailParticles Missiles;
    private readonly RandomTrailSource _random = new(5);
    private readonly List<TrailMissile> _missiles = [];
    public readonly List<DamageDebrisView> DamageViews = []; public readonly List<TrailParticleView> MissileViews = [];
    private static readonly MissileExhaust Exhaust = new([new SimVec(0f, 0f, 2.7f)], 0.83f);
    private float _time;
    public readonly bool Ships; public readonly int Count;

    public Battle(bool ships, int count, float speed, bool ahead, int missilePool = MissileTrailParticles.DefaultCapacity)
    {
        Missiles = new(missilePool);
        _facings = Enumerable.Range(0, count).Select(_ => new Orientation()).ToArray();
        (Ships, Count, _speed) = (ships, count, speed);
        var random = new Random(4);
        float N() => (float)random.NextDouble() * 2f - 1f;
        _ways = new (XnaVec, XnaVec, XnaVec, float, float)[count];
        for (int i = 0; i < count; i++)
        {
            float far = 80f + 1100f * MathF.Pow((float)random.NextDouble(), 0.7f);
            var a = XnaVec.Normalize(new XnaVec(N(), N() * 0.5f, N())); var b = XnaVec.Normalize(XnaVec.Cross(a, new XnaVec(N(), N(), N())));
            _ways[i] = (ahead ? new XnaVec(N() * far * 0.8f, N() * far * 0.45f, -far - 60f) : XnaVec.Normalize(new XnaVec(N(), N(), N())) * (far + 60f), a, b, 80f + 60f * MathF.Abs(N()), N() * 3f);
        }
    }

    /// <summary>One frame: everything flies on, moves its smoke and lets go more. With <paramref name="old"/> only one puff per picture.</summary>
    public void Fly(float step, bool old = false)
    {
        _time += step;
        if (Ships) Damage.Update(step); else _missiles.Clear();
        for (int i = 0; i < Count; i++)
        {
            var (middle, a, b, circle, from) = _ways[i];
            float w = _speed / circle * _time + from;
            var heading = b * MathF.Cos(w) - a * MathF.Sin(w); var at = middle + (a * MathF.Cos(w) + b * MathF.Sin(w)) * circle;
            var facing = _facings[i]; facing.Set(new SimVec(heading.X, heading.Y, heading.Z), new SimVec(0f, 1f, 0f));
            float speed = old ? 10f : _speed; var velocity = new SimVec(heading.X * speed, heading.Y * speed, heading.Z * speed); var place = new SimVec(at.X, at.Y, at.Z);
            if (Ships) Damage.Emit(place, velocity, facing, 12f, (short)(i + 1), Vents, step, _random, distance: at.Length());
            else _missiles.Add(new((short)(i + 1), place, new SimVec(heading.X, heading.Y, heading.Z), facing, velocity, old ? Exhaust with { Size = 10f } : Exhaust, Distance: at.Length()));
        }
        if (Ships) Damage.CopyTo(DamageViews); else { Missiles.Update(step, _missiles, _random); Missiles.CopyTo(MissileViews); }
    }

    /// <summary>How many particles the full density would need: an endless pool.</summary>
    public int Need() => Ships ? (int)(Count * Vents * NativeSmoke.DamagePerSecond(_speed) * DamageDebrisParticles.DurationSeconds)
        : (int)(Count * NativeSmoke.ExhaustPerSecond(_speed, Exhaust.Size) * (MissileTrailParticles.FireDuration + MissileTrailParticles.SmokeDuration));
    public int Alive => Ships ? Damage.ActiveCount : Missiles.ActiveCount;
}

static class Density
{
    public static int Run()
    {
        Console.WriteLine("Puffs alive for one damage vent and particles alive for one missile (fire and smoke, size 0.83).");
        Console.WriteLine("native: thinggeo.cpp:711-716,768-775, per picture; before: one per picture; now: counted in the pools after 4 s");
        Console.WriteLine("what     speed | native 30/60/144 | before 30/60/144 | now 30/60/144");
        foreach (var (ships, speed) in new[] { (true, 0f), (true, 60f), (true, 110f), (true, 130f), (true, 200f), (false, 20f), (false, 60f), (false, 150f), (false, 300f) })
        {
            float[] rates = [30f, 60f, 144f];
            string Cells(Func<float, double> f) => string.Join(" / ", rates.Select(r => f(r).ToString("0").PadLeft(4)));
            double life = ships ? 0.35 : 2.33;
            Console.WriteLine($"{(ships ? "damage " : "missile")} {speed,5} | {Cells(r => r * life * Math.Clamp((int)(ships ? speed / r : 2f * speed / r / 0.83f), 1, 3))} | {Cells(r => r * life)} | {Cells(r =>
            {
                var one = new Battle(ships, 1, speed, true);
                double sum = 0; for (int i = 0; i < (int)(4 * r); i++) { one.Fly(1f / r); if (i >= (int)(3 * r)) sum += one.Alive; }
                return sum / (int)r / (ships ? Battle.Vents : 1);
            })}");
        }
        Console.WriteLine(); Console.WriteLine("How full the pools get (5 vents a ship at 110 units a second, missiles at 150), 6 s");
        foreach (var (ships, count) in new[] { (true, 20), (true, 100), (true, 200), (true, 400), (false, 20), (false, 100), (false, 200) })
        {
            var battle = new Battle(ships, count, ships ? 110f : 150f, false);
            for (int i = 0; i < 300; i++) battle.Fly(Battle.Step);
            int peak = 0; long bytes = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            for (int i = 0; i < 60; i++) { battle.Fly(Battle.Step); peak = Math.Max(peak, battle.Alive); }
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds / 60; bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            int size = ships ? battle.Damage.Capacity : battle.Missiles.Capacity;
            Console.WriteLine($"{count,4} {(ships ? "damaged ships" : "missiles     ")}: wants {battle.Need(),6}, alive {peak,5} of {size} ({100 * peak / size} %), {ms:0.00} ms and {bytes / 60} bytes a frame");
        }
        return 0;
    }
}

/// <summary>What the smoke costs at 1920x1080 in both ways of drawing it (Enhanced and Volumetric share one), against the smoke before
/// DS1. Every sample is ten whole frames, one after the other: a card's answer jumps by some 3 ms from one frame to the next. "cpu" is
/// the time the calls take (moving, emitting and drawing), "all" the time until the pictures are finished, less that of empty ones, per
/// frame. The order of the cases changes every round, and each number is the mean of the middle half. No hulls are drawn, so nothing is
/// hidden: the worst case.</summary>
sealed class Perf : Game
{
    private const int Repeat = 10;
    private double _seconds = 9;
    private Perf()
    {
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 1920, PreferredBackBufferHeight = 1080, SynchronizeWithVerticalRetrace = false, GraphicsProfile = GraphicsProfile.HiDef };
        IsFixedTimeStep = false;
    }

    public static int Run(string[] args)
    {
        using var game = new Perf();
        if (args.FirstOrDefault(a => a.StartsWith("seconds=")) is { } s) game._seconds = double.Parse(s[8..], CultureInfo.InvariantCulture);
        game.Run(); return 0;
    }

    private sealed class Case(string name, string tier, Battle? battle)
    {
        public readonly string Name = name, Tier = tier; public readonly Battle? Battle = battle; public long Bytes;
        public readonly List<TrailParticleView> Views = new(8192); public readonly List<double> Cpu = [], All = [];
    }

    protected override void Draw(GameTime gameTime)
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var gd = GraphicsDevice;
        using var textures = NativeEffectTextures.Load(gd, new DirectoryAssetSource(art));
        var assets = new VfxAssets(gd);
        EnhancedSmokeField? Field() => assets.Smoke.Length > 0 ? new EnhancedSmokeField(gd, assets) : null;
        using var damage = new DamageDebrisRenderer(gd, textures); using var damageEnhanced = new DamageDebrisRenderer(gd, textures, Field());
        using var trail = new MissileTrailRenderer(gd, textures); using var trailEnhanced = new MissileTrailRenderer(gd, textures, Field());
        // The engine trail still draws half-size puffs, three for one in the enhanced look, as all smoke did before DS1.
        using var before = new ShipEngineTrailRenderer(gd, textures); using var beforeEnhanced = new ShipEngineTrailRenderer(gd, textures, Field());
        using var target = new RenderTarget2D(gd, 1920, 1080, false, SurfaceFormat.HalfVector4, DepthFormat.Depth24);
        var view = Matrix.Identity;
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(60f), 16f / 9f, 1f, 20000f);
        Console.WriteLine($"[ds1] {gd.Adapter.Description}, {Environment.ProcessorCount} processors, enhanced smoke {(assets.Smoke.Length > 0 ? "loaded" : "MISSING")}");
        Console.WriteLine("scene                smoke   tier                 cpu ms   all ms  particles  bytes/frame  samples");
        foreach (var (ships, count) in new[] { (true, 20), (true, 100), (true, 200), (false, 20), (false, 100) })
        {
            Battle New(bool old) { var b = new Battle(ships, count, ships ? 110f : 150f, true, old ? 768 : MissileTrailParticles.DefaultCapacity); for (int i = 0; i < 150; i++) b.Fly(Battle.Step, old); return b; }
            Case[] cases = [new("empty", "", null), new("before", "Native", New(true)), new("now", "Native", New(false)),
                new("before", "Enhanced/Volumetric", New(true)), new("now", "Enhanced/Volumetric", New(false))];
            void Frame(Case c)
            {
                if (c.Battle is not { } b) return;
                bool old = c.Name == "before", native = c.Tier == "Native";
                b.Fly(Battle.Step, old);
                if (old)
                {
                    var views = b.MissileViews;
                    if (ships) { (views = c.Views).Clear(); foreach (var p in b.DamageViews) views.Add(new(p.Position, p.Size, TrailParticleKind.Smoke, p.RemainingFrac)); }
                    (native ? before : beforeEnhanced).Draw(views, XnaVec.Zero, view, projection);
                }
                else if (ships) (native ? damage : damageEnhanced).Draw(b.DamageViews, XnaVec.Zero, view, projection);
                else (native ? trail : trailEnhanced).Draw(b.MissileViews, XnaVec.Zero, view, projection);
            }
            var one = new Microsoft.Xna.Framework.Graphics.PackedVector.HalfVector4[1];
            var watch = Stopwatch.StartNew();
            for (int round = -1; round < 41 && (round < 5 || watch.Elapsed.TotalSeconds < _seconds); round++)
                for (int k = 0; k < cases.Length; k++)
                {
                    var c = cases[(k + Math.Abs(round)) % cases.Length];
                    gd.SetRenderTarget(target); gd.Clear(Color.Black);
                    target.GetData(0, new Rectangle(0, 0, 1, 1), one, 0, 1);
                    gd.SetRenderTarget(target);
                    double cpu = 0; long bytes = 0, begin = Stopwatch.GetTimestamp();
                    for (int again = 0; again < Repeat; again++)
                    {
                        long had = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                        Frame(c);
                        cpu += Stopwatch.GetTimestamp() - start; bytes = GC.GetAllocatedBytesForCurrentThread() - had;
                    }
                    target.GetData(0, new Rectangle(0, 0, 1, 1), one, 0, 1);
                    double all = Stopwatch.GetTimestamp() - begin;
                    if (round < 0) continue;
                    c.Cpu.Add(cpu * 1000.0 / Stopwatch.Frequency / Repeat); c.All.Add(all * 1000.0 / Stopwatch.Frequency / Repeat); c.Bytes = bytes;
                }
            static double Middle(List<double> v) => v.Order().Skip(v.Count / 4).Take(v.Count / 2 + 1).Average();
            foreach (var c in cases.Skip(1))
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{count,3} {(ships ? "damaged ships" : "missiles"),-16} {c.Name,-7} {c.Tier,-20} {Middle(c.Cpu),6:0.00} {Middle(c.All) - Middle(cases[0].All),8:0.00} {c.Battle!.Alive,10} {c.Bytes,12} {c.All.Count,8}"));
        }
        gd.SetRenderTarget(null);
        Exit();
    }
}
