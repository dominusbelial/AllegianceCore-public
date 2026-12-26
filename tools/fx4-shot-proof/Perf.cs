using System.Diagnostics;
using System.Globalization;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Visual;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

/// <summary>What the shots of one frame cost: classic against each look, with 50, 400 and 1,500 shots at 1920x1080. "cpu" is the
/// time the calls take, "all" the time until the picture is finished (one pixel read back), less that of an empty picture.
/// The order of the cases changes every round, and each number is the median. Medium and High draw the same shots.</summary>
sealed class Perf : Game
{
    private static readonly short[] Types = [66, 39, 73, 42, 58, 1, 34, 13, 81, 10, 45, 48, 87, 21];
    private readonly record struct Shot(Vector3 At, Vector3 Along, float Spin, ShotStyle Style, ProjectileVisual Visual, float Age, float Seed);

    private Perf()
    {
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 1920, PreferredBackBufferHeight = 1080, SynchronizeWithVerticalRetrace = false, GraphicsProfile = GraphicsProfile.HiDef };
        IsFixedTimeStep = false;
    }

    /// <summary>FX5 — <c>perf cannons</c>: 20 and 200 bolts of the four laser cannon types, the native model alone, today's model with its
    /// glow (standard), A and B.</summary>
    private bool _cannons;

    public static int Run(string[] args) { using var game = new Perf { _cannons = args.Contains("cannons") }; game.Run(); return 0; }

    protected override void Draw(GameTime gameTime)
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        var gd = GraphicsDevice;
        using var sprites = new ProjectileSpriteRenderer(gd, new DirectoryAssetSource(art));
        string shader = Path.Combine("src/Allegiance.ClientCore.MonoGame", ShotLookRenderer.ShaderPath);
        using var looks = new ShotLookRenderer(new Effect(gd, File.ReadAllBytes(shader)));
        using var target = new RenderTarget2D(gd, 1920, 1080, false, SurfaceFormat.HalfVector4, DepthFormat.Depth24);
        var view = Matrix.Identity;
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(60f), 16f / 9f, 1f, 20000f);
        Console.WriteLine($"[fx4] {gd.Adapter.Description}, {Environment.ProcessorCount} processors");
        if (_cannons) { Cannons(core, art, looks, target, view, projection); gd.SetRenderTarget(null); Exit(); return; }
        Console.WriteLine("shots detail look     cpu ms   all ms  calls  bytes/frame");
        var styles = Types.Select(type =>
        {
            var visual = ProjectileVisual.Resolve(core.ProjectileTypes[type]);
            var picture = sprites.TextureFor(visual.TextureName)!;
            var pixels = new Color[picture.Width * picture.Height]; picture.GetData(pixels);
            return ShotStyle.Of(visual, ShotStyle.RingOf(visual.TextureName) is { } ring ? ShotArt.RingFromPixels(pixels, picture.Width, picture.Height, ring.Ring)
                : ShotArt.FromPixels(pixels, picture.Width, picture.Height))!.Value;
        }).ToArray();
        foreach (int count in new[] { 50, 400, 1500 })
        {
            var random = new Random(4);
            float N() => (float)random.NextDouble() * 2f - 1f;
            var shots = new Shot[count];
            for (int i = 0; i < count; i++)
            {
                float far = 60f + 1200f * MathF.Pow((float)random.NextDouble(), 0.7f);
                var visual = ProjectileVisual.Resolve(core.ProjectileTypes[Types[i % Types.Length]]);
                shots[i] = new(new Vector3(N() * far * 0.9f, N() * far * 0.5f, -far), Vector3.Normalize(new Vector3(N(), N() * 0.4f, N())), i, styles[i % Types.Length], visual, 0.02f + 0.3f * (float)random.NextDouble(), (i & 255) / 256f);
            }
            // -1 is the empty picture.
            var cases = new (int Look, bool Low)[] { (-1, false), (0, false), (1, true), (2, true), (1, false), (2, false) };
            int rounds = count > 1000 ? 25 : 41;
            var cpu = new double[cases.Length][]; var all = new double[cases.Length][]; var calls = new int[cases.Length]; var bytes = new long[cases.Length];
            for (int c = 0; c < cases.Length; c++) { cpu[c] = new double[rounds]; all[c] = new double[rounds]; }
            var one = new Microsoft.Xna.Framework.Graphics.PackedVector.HalfVector4[1];
            for (int round = -4; round < rounds; round++)
                for (int k = 0; k < cases.Length; k++)
                {
                    int c = (k + Math.Abs(round)) % cases.Length;
                    var (look, low) = cases[c];
                    gd.SetRenderTarget(target); gd.Clear(Color.Black);
                    target.GetData(0, new Rectangle(0, 0, 1, 1), one, 0, 1);
                    gd.SetRenderTarget(target);
                    long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                    if (look == 0) Classic(sprites, shots, view, projection);
                    else if (look > 0) New(looks, shots, view, projection, (ShotLook)look, low);
                    long submitted = Stopwatch.GetTimestamp(), after = GC.GetAllocatedBytesForCurrentThread();
                    target.GetData(0, new Rectangle(0, 0, 1, 1), one, 0, 1);
                    long finished = Stopwatch.GetTimestamp();
                    if (round < 0) continue;
                    cpu[c][round] = (submitted - start) * 1000.0 / Stopwatch.Frequency;
                    all[c][round] = (finished - start) * 1000.0 / Stopwatch.Frequency;
                    bytes[c] = after - before;
                    calls[c] = look == 0 ? count : look > 0 ? looks.DrawCalls : 0;
                }
            double Median(double[] v) { var s = v.Order().ToArray(); return s[s.Length / 2]; }
            for (int c = 1; c < cases.Length; c++)
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[fx4] {count,5} {(cases[c].Look == 0 ? "all" : cases[c].Low ? "Low" : "Med/High"),-8} {(ShotLook)cases[c].Look,-8} {Median(cpu[c]),7:0.000} {Median(all[c]) - Median(all[0]),8:0.00} {calls[c],6} {bytes[c],8}"));
        }
        gd.SetRenderTarget(null);
        Exit();
    }

    private void Cannons(StaticCore core, string art, ShotLookRenderer looks, RenderTarget2D target, Matrix view, Matrix projection)
    {
        var gd = GraphicsDevice;
        using var models = new ProjectileModelRenderer(gd, new DirectoryAssetSource(art));
        short[] types = [75, 76, 79, 80];
        var kinds = types.Select(t =>
        {
            var visual = ProjectileVisual.Resolve(core.ProjectileTypes[t]);
            var skin = models.TextureFor(visual.ModelName)!; var pixels = new Color[skin.Width * skin.Height]; skin.GetData(pixels);
            var picture = ShotArt.FromPixels(pixels, skin.Width, skin.Height); var (from, to) = models.SpanOf(visual.ModelName);
            return (Visual: visual, Mesh: models.MeshFor(visual.ModelName)!, Skin: skin, Glow: ShotStyle.Of(visual, picture, (from, to), models.ScaleOf(visual))!.Value,
                Heavy: ShotStyle.CannonOf(visual, picture, (from, to, models.ThicknessOf(visual.ModelName)), models.ScaleOf(visual))!.Value);
        }).ToArray();
        var cases = new (string Name, bool Low)[] { ("empty", false), ("classic", false), ("standard", true), ("a", true), ("b", true), ("standard", false), ("a", false), ("b", false) };
        Console.WriteLine("bolts detail    look       cpu ms   all ms  calls  bytes/frame     (all = until the picture is finished, less the empty one)");
        foreach (int count in new[] { 20, 200 })
        {
            var random = new Random(4);
            float N() => (float)random.NextDouble() * 2f - 1f;
            var shots = new (int Kind, Vector3 At, Vector3 Along, float Age, float Seed)[count];
            for (int i = 0; i < count; i++)
            {
                float far = 120f + 1400f * MathF.Pow((float)random.NextDouble(), 0.7f);
                var along = Vector3.Normalize(new Vector3(N(), N() * 0.4f, N()));
                shots[i] = (i % 4, new Vector3(N() * far * 0.8f, N() * far * 0.45f, -far) - along * 125f, along, 0.02f + 0.25f * (float)random.NextDouble(), (i & 255) / 256f);
            }
            // The time a card takes to answer jumps by some 3 ms from one frame to the next. Each sample draws the scene ten times.
            const int Rounds = 41, Repeat = 10;
            var cpu = new double[cases.Length][]; var all = new double[cases.Length][]; var calls = new int[cases.Length]; var bytes = new long[cases.Length];
            for (int c = 0; c < cases.Length; c++) { cpu[c] = new double[Rounds]; all[c] = new double[Rounds]; }
            var one = new Microsoft.Xna.Framework.Graphics.PackedVector.HalfVector4[1];
            for (int round = -4; round < Rounds; round++)
                for (int k = 0; k < cases.Length; k++)
                {
                    int c = (k + Math.Abs(round)) % cases.Length;
                    var (name, low) = cases[c];
                    gd.SetRenderTarget(target); gd.Clear(Color.Black);
                    target.GetData(0, new Rectangle(0, 0, 1, 1), one, 0, 1);
                    gd.SetRenderTarget(target);
                    long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                    int drawn = 0;
                    for (int again = 0; again < Repeat && name != "empty"; again++)
                    {
                        looks.Simple = low;
                        looks.Begin(view, projection, 1080);
                        foreach (ref readonly var s in shots.AsSpan())
                        {
                            ref readonly var kind = ref kinds[s.Kind];
                            if (name is "classic" or "standard")
                            {
                                gd.BlendState = BlendState.Opaque; gd.DepthStencilState = DepthStencilState.Default;
                                models.Draw(kind.Mesh, kind.Skin, s.At, s.Along, 0f, view, projection, models.ScaleOf(kind.Visual), modelName: kind.Visual.ModelName);
                                drawn++;
                            }
                            if (name == "standard")
                            {
                                looks.Add(kind.Glow, s.At, s.Along, 0f, s.Age, s.Seed, 1f, 3000f * s.Age);
                                looks.AddFlash(kind.Glow, s.At, s.Along, s.Seed, ShotLookShape.Flash(s.Age, s.At.Length(), false));
                            }
                            else if (name != "classic")
                            {
                                looks.AddCannon(kind.Heavy, s.At, s.Along, 0f, s.Age, s.Seed, 1f);
                                looks.AddCannonFlash(kind.Heavy, s.At, s.Along, s.Age / ShotLookShape.CannonFlashSeconds, s.Seed, ShotLookShape.CannonFlash(s.Age, s.At.Length(), false), false);
                            }
                        }
                        looks.Draw(ShotLook.Arc, name == "b" ? LaserCannonLook.Plasma : LaserCannonLook.Arc);
                        drawn += looks.DrawCalls;
                    }
                    long submitted = Stopwatch.GetTimestamp(), after = GC.GetAllocatedBytesForCurrentThread();
                    target.GetData(0, new Rectangle(0, 0, 1, 1), one, 0, 1);
                    long finished = Stopwatch.GetTimestamp();
                    if (round < 0) continue;
                    cpu[c][round] = (submitted - start) * 1000.0 / Stopwatch.Frequency / Repeat; all[c][round] = (finished - start) * 1000.0 / Stopwatch.Frequency / Repeat;
                    bytes[c] = (after - before) / Repeat; calls[c] = drawn / Repeat;
                }
            static double Median(double[] v) => v.Order().Skip(v.Length / 4).Take(v.Length / 2 + 1).Average();   // the middle half
            for (int c = 1; c < cases.Length; c++)
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[fx5] {count,3} {(cases[c].Name == "classic" ? "all" : cases[c].Low ? "Low" : "Med/High"),-9} {cases[c].Name,-9} {Median(cpu[c]),7:0.000} {Median(all[c]) - Median(all[0]),8:0.00} {calls[c],6} {bytes[c],8}"));
        }
    }

    private static void Classic(ProjectileSpriteRenderer sprites, Shot[] shots, in Matrix view, in Matrix projection)
    {
        foreach (var s in shots)
        {
            var picture = sprites.TextureFor(s.Visual.TextureName)!;
            var tint = new Vector3(s.Visual.R, s.Visual.G, s.Visual.B);
            if (s.Visual.Kind == ProjectileVisualKind.Directional) sprites.DrawDirectional(s.At, s.Along, picture, s.Visual.Radius, NativeDecalSize.BeamHalfWidth(s.Visual), tint, view, projection);
            else sprites.DrawBillboard(s.At, picture, s.Visual.Radius * ProjectileSpriteRenderer.HalfExtentScale, s.Spin, tint, view, projection);
        }
    }

    private static void New(ShotLookRenderer looks, Shot[] shots, in Matrix view, in Matrix projection, ShotLook look, bool low)
    {
        looks.Simple = low;
        looks.Begin(view, projection, 1080);
        foreach (var s in shots)
        {
            looks.Add(s.Style, s.At, s.Along, s.Spin, s.Age, s.Seed, ShotLookShape.Life(s.Age, 1f), 1000f * s.Age);
            if (s.Age < ShotLookShape.FlashSeconds) looks.AddFlash(s.Style, s.At, s.Along, s.Seed, ShotLookShape.Flash(s.Age, s.At.Length(), false));
        }
        looks.Draw(look);
    }
}
