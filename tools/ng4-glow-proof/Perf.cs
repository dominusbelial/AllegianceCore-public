using System.Diagnostics;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

/// <summary>CPU cost per frame of gathering and submitting the glows of 400 thrusting ships (every hull
/// of PCore001 in turn) and 200 missiles, through the production code. "one" is the pre-NG4 count: one
/// glow per ship and none on missiles. GPU fill is not measured.</summary>
sealed class PerfGame : Game
{
    private const int Ships = 400, Missiles = 200, Warmup = 300, Frames = 1500;

    public PerfGame() => _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 320, PreferredBackBufferHeight = 180 };

    protected override void Initialize()
    {
        base.Initialize();
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        using var textures = NativeEffectTextures.Load(GraphicsDevice, new DirectoryAssetSource(art));
        using var renderer = new EngineNozzleGlowRenderer(GraphicsDevice, textures);
        var hulls = core.HullTypes.Values.Where(h => File.Exists(Path.Combine(art, h.ModelName.Trim() + ".mdl"))).ToArray();
        var frames = hulls.ToDictionary(h => h.HullId, h => MdlFile.Parse(File.ReadAllBytes(Path.Combine(art, h.ModelName.Trim() + ".mdl"))).Frames);
        var facing = new Orientation(); facing.Set(new SimVec(.3f, .1f, -.9f));
        SimVec At(int i) => new((i % 20 - 10) * 300f, (i / 20 % 10 - 5) * 300f, -6000f - i);
        SimVec[] nozzle = [new(0, 0, -5.8f)];
        var view = Matrix.Identity;
        var projection = Matrix.CreatePerspectiveFieldOfView(1f, 16f / 9f, 1f, 20000f);
        var nozzles = hulls.ToDictionary(h => h.HullId, h => EngineNozzles.Measure(MdlFile.Parse(File.ReadAllBytes(Path.Combine(art, h.ModelName.Trim() + ".mdl")))));
        var glows = new List<EngineGlowView>(); var halos = new List<EngineHaloView>(); var discs = new List<EngineDiscView>();
        foreach (string mode in new[] { "one", "parity", "tint", "calm", "one", "parity", "tint", "calm" })
        {
            var times = new List<double>();
            long bytes = 0;
            for (int frame = 0; frame < Warmup + Frames; frame++)
            {
                if (frame == Warmup) bytes = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                glows.Clear(); halos.Clear(); discs.Clear();
                for (int i = 0; i < Ships; i++)
                {
                    var hull = hulls[i * 7 % hulls.Length];
                    if (mode == "calm")
                        NativeScene.AppendCalmGlows(discs, halos, At(i), facing, hull.Length * .5f, .5f, nozzles[hull.HullId], 1f, new Vector3(0, .54f, .85f));
                    else NativeScene.AppendShipGlows(glows, halos, At(i), facing, hull.Length * .5f, .8f,
                        mode == "one" ? null : frames[hull.HullId], 1f, mode == "tint" ? new Vector3(0, .54f, .85f) : null);
                }
                for (int i = 0; mode != "one" && i < Missiles; i++)
                    NativeScene.AppendMissileGlows(glows, At(i), facing, nozzle, 1, .25f);
                renderer.Draw(glows, halos, Vector3.Zero, view, projection, discs);
                if (frame >= Warmup) times.Add(Stopwatch.GetElapsedTime(start).TotalMicroseconds);
                if (frame % 50 == 0) GraphicsDevice.Present();
            }
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            times.Sort();
            Console.WriteLine($"[ng4-perf] {mode,-6} glows={glows.Count} halos={halos.Count} discs={discs.Count} median={times[Frames / 2]:0}us p95={times[Frames * 95 / 100]:0}us alloc={bytes / Frames}B/frame");
        }
        Exit();
    }
}
