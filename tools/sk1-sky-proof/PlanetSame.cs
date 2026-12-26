using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

/// <summary>SK3D — Ember, Tempest and Haven as exact numbers: every view into a target of 32-bit floats, and the checksum of it. Two builds
/// that print the same lines draw the same pixels. Run it with the private pack.</summary>
internal sealed class PlanetSame : Game
{
    private const int Width = 1280, Height = 720;
    public PlanetSame() => _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64, GraphicsProfile = GraphicsProfile.HiDef };

    /// <summary>The planet alone at 1920x1080, a third of the picture: processor time per frame on all cores together, which other work on the
    /// machine hardly disturbs. In software drawing only, and only good to compare worlds and versions.</summary>
    public int Speed(string pack, DataClusterIGC home, string[] worlds)
    {
        RunOneFrame();
        using var target = new RenderTarget2D(GraphicsDevice, 1920, 1080, false, SurfaceFormat.Color, DepthFormat.Depth24);
        using var planets = new PlanetRenderer(GraphicsDevice, path => new Effect(GraphicsDevice, File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, path))), HdCompressedUpload.TryCreate()!, pack) { Clock = 50, Turned = 0 };
        var one = new byte[4];
        foreach (string name in worlds)
        {
            var world = Enum.Parse<PlanetWorld>(name, ignoreCase: true);
            var (cluster, f) = PlanetProof.Posed(home, "nebplnt45bmp", 60, 168);
            var look = SectorLook.From(cluster);
            look = look with { Planet = look.Planet!.Value with { World = world } };
            PlanetGlCheck.Load(planets, world);
            var line = new List<string>();
            foreach (bool cheap in new[] { false, true })
            {
                planets.Cheap = cheap;
                TimeSpan began = default;
                const int warm = 3, frames = 12;
                for (int i = 0; i < warm + frames; i++)
                {
                    if (i == warm) began = Environment.CpuUsage.TotalTime;
                    GraphicsDevice.SetRenderTarget(target);
                    GraphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Transparent, 1f, 0);
                    GraphicsDevice.DepthStencilState = DepthStencilState.None;
                    GraphicsDevice.RasterizerState = RasterizerState.CullNone;
                    planets.Draw(new SkyDraw(Matrix.CreateLookAt(Vector3.Zero, new(f.X, f.Y, f.Z), Vector3.UnitZ), Matrix.CreatePerspectiveFieldOfView(Views.FieldOfView, 16f / 9f, 1f, 80000f), look, null));
                    GraphicsDevice.SetRenderTarget(null);
                    target.GetData(0, new Rectangle(0, 0, 1, 1), one, 0, 4);
                }
                line.Add($"{(Environment.CpuUsage.TotalTime - began).TotalMilliseconds / frames:0} ms");
            }
            if (Environment.GetEnvironmentVariable("SK3D_DUMP") is { } dump) { using var file = File.Create(dump); target.SaveAsPng(file, target.Width, target.Height); }
            Console.WriteLine($"[same] speed {name}: high {line[0]}, low {line[1]}");
        }
        return 0;
    }

    /// <summary>The planet alone, as a cut-out of the middle of a 4K picture (one pixel here is one pixel there), so that it can be looked at
    /// without the graphics card: each angle of <see cref="PlanetProof.Phases"/>, aimed a little beside the middle.</summary>
    public int Cut(string pack, DataClusterIGC home, string world, string output)
    {
        RunOneFrame();
        Directory.CreateDirectory(output);
        using var target = new RenderTarget2D(GraphicsDevice, Width, Height, false, SurfaceFormat.Color, DepthFormat.Depth24);
        using var planets = new PlanetRenderer(GraphicsDevice, path => new Effect(GraphicsDevice, File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, path))), HdCompressedUpload.TryCreate()!, pack) { Clock = 50, Turned = 0, Dim = 1f };
        var kind = Enum.Parse<PlanetWorld>(world, ignoreCase: true);
        float view = 2f * MathF.Atan(MathF.Tan(Views.FieldOfView / 2f) * Height / 2160f);
        foreach (var (name, phase) in PlanetProof.Phases)
        {
            var (cluster, f) = PlanetProof.Posed(home, "nebplnt09bmp", phase);
            var look = SectorLook.From(cluster);
            look = look with { Planet = look.Planet!.Value with { World = kind } };
            var aim = SunProof.Beside(f, phase > 100 ? 8f : 0f, 0f);
            for (bool settled = false, last = false; !last; settled = planets.Settled)
            {
                last = settled;
                PlanetGlCheck.Load(planets, kind);
                GraphicsDevice.SetRenderTarget(target);
                GraphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Black, 1f, 0);
                GraphicsDevice.DepthStencilState = DepthStencilState.None;
                GraphicsDevice.RasterizerState = RasterizerState.CullNone;
                planets.Draw(new SkyDraw(Matrix.CreateLookAt(Vector3.Zero, new(aim.X, aim.Y, aim.Z), Vector3.UnitZ), Matrix.CreatePerspectiveFieldOfView(view, (float)Width / Height, 1f, 80000f), look, null));
                GraphicsDevice.SetRenderTarget(null);
                if (planets.Failed(kind)) { Console.WriteLine($"[same] {kind} failed"); return 1; }
            }
            using var file = File.Create(Path.Combine(output, $"{world}-{name}.png"));
            target.SaveAsPng(file, Width, Height);
        }
        return 0;
    }

    public int Print(string pack, DataClusterIGC home)
    {
        RunOneFrame();
        using var target = new RenderTarget2D(GraphicsDevice, Width, Height, false, SurfaceFormat.Vector4, DepthFormat.None);
        using var planets = new PlanetRenderer(GraphicsDevice, path => new Effect(GraphicsDevice, File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, path))), HdCompressedUpload.TryCreate()!, pack) { Clock = 50 };
        var pixels = new byte[Width * Height * 16];
        foreach (var (world, picture) in new[] { (PlanetWorld.Ember, "nebplnt40bmp"), (PlanetWorld.Tempest, "nebplnt33bmp"), (PlanetWorld.Haven, "nebplnt09bmp") })
            foreach (var (name, phase) in PlanetProof.Phases)
                foreach (bool cheap in new[] { false, true })
                {
                    var (cluster, f) = PlanetProof.Posed(home, picture, phase);
                    var look = SectorLook.From(cluster);
                    look = look with { Planet = look.Planet!.Value with { World = world } };   // picture 40 was Ember's in SK3B and is Rust's now
                    (planets.Turned, planets.Cheap) = (cheap ? 137 : 0, cheap);
                    // Once more after it has settled: the last picture of the fade is not the finished one.
                    for (bool settled = false, last = false; !last;)
                    {
                        last = settled;
                        PlanetGlCheck.Load(planets, world);
                        GraphicsDevice.SetRenderTarget(target);
                        GraphicsDevice.Clear(Color.Transparent);
                        GraphicsDevice.DepthStencilState = DepthStencilState.None;
                        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
                        planets.Draw(new SkyDraw(Matrix.CreateLookAt(Vector3.Zero, new(f.X, f.Y, f.Z), Vector3.UnitZ),
                            Matrix.CreatePerspectiveFieldOfView(Views.FieldOfView, (float)Width / Height, 1f, 80000f), look, null));
                        GraphicsDevice.SetRenderTarget(null);
                        if (planets.Failed(world)) { Console.WriteLine($"[same] {world} failed"); return 1; }
                        settled = planets.Settled;
                    }
                    target.GetData(pixels);
                    Console.WriteLine($"[same] {world} {name}{(cheap ? " low turned" : "")} {Convert.ToHexString(SHA256.HashData(pixels))}");
                }
        return 0;
    }
}
