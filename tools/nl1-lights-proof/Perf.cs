#if !BASE
using System.Diagnostics;
using System.Globalization;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Graphics.PackedVector;

/// <summary>What the lights of one frame cost at 1920x1080: classic, A and B with 50, 400 and 1,500 lights, all at the peak of
/// their flash, half of them within reach of a hull. "cpu" is the time the calls take, "all" the time until the picture is
/// finished (one pixel read back), less that of an empty picture. A card's answer jumps by some 3 ms from frame to frame, so each
/// sample draws the scene ten times and the numbers are for one of them. The order of the cases changes every round.</summary>
sealed class Perf : Game
{
    private Perf()
    {
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 1920, PreferredBackBufferHeight = 1080, SynchronizeWithVerticalRetrace = false, GraphicsProfile = GraphicsProfile.HiDef };
        IsFixedTimeStep = false;
    }

    public static int RunAll() { using var game = new Perf(); game.Run(); return 0; }

    protected override void Draw(GameTime gameTime)
    {
        var gd = GraphicsDevice;
        using var art = NativeEffectTextures.Load(gd, new DirectoryAssetSource(ExternalPaths.Require(ExternalResourceKind.Artwork)));
        using var classic = new NavStrobeRenderer(gd, art);
        using var lamps = new ModelLampRenderer(new Effect(gd, File.ReadAllBytes(Path.Combine("src/Allegiance.ClientCore.MonoGame", ModelLampRenderer.ShaderPath))));
        using var target = new RenderTarget2D(gd, 1920, 1080, false, SurfaceFormat.HalfVector4, DepthFormat.Depth24);
        // A hull 150 units away across the whole picture.
        using var depth = new Texture2D(gd, 1920, 1080);
        depth.SetData(Enumerable.Repeat(new Color((byte)Math.Floor(255.0 * 149 / 1999), (byte)0, (byte)0, (byte)0), 1920 * 1080).ToArray());
        var soft = new SoftParticleContext(depth, 1f, 2000f, 0.01f, true);
        var view = Matrix.Identity;
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(60f), 16f / 9f, 1f, 20000f);
        Console.WriteLine($"[nl1] {gd.Adapter.Description}, {Environment.ProcessorCount} processors");
        Console.WriteLine("[nl1] lights detail   look      cpu ms   all ms  calls  bytes/frame");
        var cases = new (ModelLightsLook? Look, bool Low)[] { (null, false), (ModelLightsLook.Classic, false), (ModelLightsLook.Real, true), (ModelLightsLook.Real, false), (ModelLightsLook.Cinema, false) };
        const int Rounds = 21, Repeat = 10;
        foreach (int count in new[] { 50, 400, 1500 })
        {
            var random = new Random(4);
            float N() => (float)random.NextDouble() * 2f - 1f;
            var list = new List<LampView>(); var decals = new List<NavStrobeView>();
            for (int i = 0; i < count; i++)
            {
                // Fighters' lamps from close by to native's cutoff, and one in ten of a capital ship.
                bool capital = i % 10 == 0;
                float far = capital ? 250f + 1500f * (float)random.NextDouble() : i % 2 == 0 ? 146f + 3f * (float)random.NextDouble() : 25f + 110f * (float)random.NextDouble(), unit = capital ? 14f : 0.8f;
                var at = new Vector3(N() * far * 0.95f, N() * far * 0.55f, -far);
                var rgb = (i % 3) switch { 0 => new Vector3(1f, 0f, 0f), 1 => new Vector3(0f, 1f, 0f), _ => Vector3.One };
                list.Add(new LampView(at, unit, rgb, 0.5f, 1f, 1f, 1f));
                decals.Add(new NavStrobeView(new(at.X, at.Y, at.Z), unit, rgb, 0.5f));
            }
            var cpu = new double[cases.Length][]; var all = new double[cases.Length][]; var calls = new int[cases.Length]; var bytes = new long[cases.Length];
            for (int c = 0; c < cases.Length; c++) { cpu[c] = new double[Rounds]; all[c] = new double[Rounds]; }
            var one = new HalfVector4[1];
            for (int round = -2; round < Rounds; round++)
                for (int k = 0; k < cases.Length; k++)
                {
                    int c = (k + Math.Abs(round)) % cases.Length;
                    var (look, low) = cases[c];
                    gd.SetRenderTarget(target); gd.Clear(Color.DarkSlateGray);
                    target.GetData(0, new Rectangle(0, 0, 1, 1), one, 0, 1);
                    gd.SetRenderTarget(target);
                    long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                    for (int again = 0; again < Repeat && look is not null; again++)
                        if (look == ModelLightsLook.Classic) classic.Draw(decals, Vector3.Zero, view, projection);
                        else lamps.Draw(look.Value, list, view, projection, soft, low);
                    long submitted = Stopwatch.GetTimestamp(), after = GC.GetAllocatedBytesForCurrentThread();
                    target.GetData(0, new Rectangle(0, 0, 1, 1), one, 0, 1);
                    long finished = Stopwatch.GetTimestamp();
                    if (round < 0) continue;
                    cpu[c][round] = (submitted - start) * 1000.0 / Stopwatch.Frequency / Repeat;
                    all[c][round] = (finished - start) * 1000.0 / Stopwatch.Frequency / Repeat;
                    bytes[c] = (after - before) / Repeat;
                    calls[c] = look is null ? 0 : look == ModelLightsLook.Classic ? 1 : lamps.Last.Calls;
                }
            static double Median(double[] v) => v.Order().Skip(v.Length / 4).Take(v.Length / 2 + 1).Average();   // the middle half
            for (int c = 1; c < cases.Length; c++)
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[nl1] {count,6} {(cases[c].Look == ModelLightsLook.Classic ? "all" : cases[c].Low ? "Low" : "Med/High"),-8} {cases[c].Look,-8} {Median(cpu[c]),7:0.000} {Median(all[c]) - Median(all[0]),8:0.00} {calls[c],6} {bytes[c],8}"));
        }
        gd.SetRenderTarget(null);
        Exit();
    }
}
#endif
