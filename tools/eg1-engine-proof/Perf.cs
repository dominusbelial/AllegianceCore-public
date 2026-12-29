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

/// <summary>The engine glows of 400 ships at 3840x2160 in every look: "cpu" is gathering and submitting, "all" the time until the picture
/// is finished less that of an empty one, both per frame, as the mean of the middle half of the samples. Only the glows are drawn, no
/// hulls, so nothing is hidden: the worst case. "battle": 60 to 3,000 units away; "crowd": 400 ships within 400 units.</summary>
sealed class Perf : Game
{
    private readonly int _ships;
    private Perf(int ships)
    {
        _ships = ships;
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 640, PreferredBackBufferHeight = 360, SynchronizeWithVerticalRetrace = false, GraphicsProfile = GraphicsProfile.HiDef };
        IsFixedTimeStep = false;
    }

    public static int Run(string[] args) { using var game = new Perf(args.Length > 1 ? int.Parse(args[1]) : 400); game.Run(); return 0; }

    protected override void Draw(GameTime gameTime)
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        using var textures = NativeEffectTextures.Load(GraphicsDevice, new DirectoryAssetSource(art));
        using var renderer = new EngineNozzleGlowRenderer(GraphicsDevice, textures);
        using var target = new RenderTarget2D(GraphicsDevice, 3840, 2160, false, SurfaceFormat.HalfVector4, DepthFormat.Depth24);
        var hulls = new[] { "wc_gtfig", "wc_gcfig", "wc_gtint", "wc_icbmb", "wc_gtsct", "wc_gcint", "utl19", "wc_gchvy" }.Select(name =>
        {
            var hull = core.HullTypes.Values.First(h => h.ModelName.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));
            var mdl = MdlFile.Parse(File.ReadAllBytes(Path.Combine(art, name + ".mdl")));
            float scale = NativeShipResolver.NativeScaleForLength(hull.Length, NativeShipResolver.MaxVertexRadius(mdl.Meshes, NativeShipResolver.LevelsForRadius(name, mdl)));
            return (Radius: hull.Length / 2f, Scale: scale, mdl.Frames, Sockets: EngineSockets.Measure(mdl));
        }).ToArray();
        var view = Matrix.Identity; var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(60f), 16f / 9f, 1f, 20000f);
        var side = new Vector3(0.1f, 0.5f, 0.9f);
        Console.WriteLine($"[eg1] {GraphicsDevice.Adapter.Description}, {_ships} ships, 3840x2160");
        Console.WriteLine("scene   look     cpu ms   all ms  bytes/frame  glows  halos  bulbs");
        foreach (string scene in new[] { "battle", "crowd" })
        {
            var random = new Random(4);
            var places = Enumerable.Range(0, _ships).Select(_ =>
            {
                float far = scene == "crowd" ? 40f + 360f * random.NextSingle() : 60f + 2940f * MathF.Pow(random.NextSingle(), 0.7f);
                var facing = new Orientation(); facing.Set(new SimVec(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.8f));
                return (At: new SimVec((random.NextSingle() - 0.5f) * 1.8f * far, (random.NextSingle() - 0.5f) * far, -far), Facing: facing, Level: random.NextSingle());
            }).ToArray();
            string[] looks = ["none", "star", "half"];
            var glows = new List<EngineGlowView>(); var halos = new List<EngineHaloView>(); var bulbs = new List<EngineBulbView>();
            var cpu = looks.ToDictionary(l => l, _ => new List<double>()); var all = looks.ToDictionary(l => l, _ => new List<double>()); var bytes = new Dictionary<string, long>();
            for (int round = 0; round < 60; round++)
                for (int k = 0; k < looks.Length; k++)
                {
                    string look = looks[(k + round) % looks.Length];
                    GraphicsDevice.SetRenderTarget(target); GraphicsDevice.Clear(Color.Black);
                    const int repeat = 4;
                    long start = Stopwatch.GetTimestamp(), before = GC.GetAllocatedBytesForCurrentThread();
                    for (int r = 0; r < repeat; r++)
                    {
                        glows.Clear(); halos.Clear(); bulbs.Clear();
                        for (int i = 0; i < _ships && look != "none"; i++)
                        {
                            var h = hulls[i % hulls.Length]; var p = places[i];
                            if (look == "star") NativeScene.AppendShipGlows(glows, halos, p.At, p.Facing, h.Radius, p.Level, h.Frames, h.Scale, side);
                            else EngineBulb.Append(bulbs, glows, halos, p.At, p.Facing, p.Level, i % 6 == 0, h.Sockets, h.Scale, side);
                        }
                        renderer.Draw(glows, halos, Vector3.Zero, view, projection, bulbs);
                    }
                    double calls = Stopwatch.GetElapsedTime(start).TotalMilliseconds / repeat;
                    bytes[look] = (GC.GetAllocatedBytesForCurrentThread() - before) / repeat;
                    GraphicsDevice.SetRenderTarget(null);
                    var half = new Microsoft.Xna.Framework.Graphics.PackedVector.HalfVector4[1]; target.GetData(0, new Rectangle(0, 0, 1, 1), half, 0, 1);   // waits for the card
                    if (round >= 12) { cpu[look].Add(calls); all[look].Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds / repeat); }
                    if (round == 59) Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"{scene,-7} {look,-6} {Mean(cpu[look]),8:0.000} {Mean(all[look]) - (look == "none" ? 0 : Mean(all["none"])),8:0.000} {bytes[look],12} {glows.Count,6} {halos.Count,6} {bulbs.Count,6}"));
                }
        }
        Exit();
    }

    private static double Mean(List<double> v) { if (v.Count == 0) return 0; var s = v.Order().ToArray(); return s[(s.Length / 4)..Math.Max(s.Length / 4 + 1, s.Length * 3 / 4)].Average(); }

}
