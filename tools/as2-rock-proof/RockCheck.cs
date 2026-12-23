// AS2 — the "check" mode: the rules on a real GL context, with a tiny made-up pack in a temporary folder.
using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Tools.MdlToGlb;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

internal sealed class RockCheck : Game
{
    private const int Size = 96;
    /// <summary>Good rocks, then what is wrong with each of the others.</summary>
    private static readonly string[] Good = ["bgrnd90", "bgrnd91", "bgrnd92"];
    private static readonly string[] Bad = ["notexture", "brokenclose", "brokendistance", "nodistance", "halfsize", "nowhere", "brokentexture"];
    private readonly string _work;
    private readonly List<string> _log = [];
    private IAssetSource _classic = null!;
    private LookAssetSource _pack = null!;

    public RockCheck(string work)
    {
        _work = work;
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = Size, PreferredBackBufferHeight = Size, GraphicsProfile = GraphicsProfile.HiDef };
    }

    public void Check()
    {
        RunOneFrame();
        WritePacks();
        _classic = new DirectoryAssetSource(Path.Combine(_work, "classic"));
        _pack = new LookAssetSource(new DirectoryAssetSource(Path.Combine(_work, "pack")), _classic);
        True(RemodelledRocks.PackHasRocks(_pack), "the pack has rocks");
        Pictures();
        Fallback();
        Loading();
        Switches();
        Console.WriteLine("AS2_GL_PASS");
    }

    private (NativeAsteroidRenderer Rocks, HdMaterialRenderer Hd) Make(bool streaming, bool pack = true)
    {
        var hd = new HdMaterialRenderer(GraphicsDevice, NativeMaterialParts.NativeReader(_classic), new HdPack(Path.Combine(_work, "none"), _ => { }))
            { Mode = HdDrawMode.Classic, Streaming = streaming };
        return (new NativeAsteroidRenderer(GraphicsDevice, _classic, hd, pack ? h => new RemodelledRocks(GraphicsDevice, _pack, h,
            new HdPack(Path.Combine(_work, "pack-hd"), _log.Add), _log.Add) : null), hd);
    }

    private void Pictures()
    {
        var (rocks, hd) = Make(streaming: false);
        var (plain, plainHd) = Make(streaming: false, pack: false);
        using var a = hd; using var b = rocks; using var c = plainHd; using var d = plain;
        foreach (var mode in new[] { HdDrawMode.Off, HdDrawMode.Classic, HdDrawMode.Pbr })
        {
            hd.Mode = plainHd.Mode = mode;
            rocks.Remodel!.Enabled = false;
            var before = Draw(plain, "bgrnd90", RockDetail.Close);
            True(Draw(rocks, "bgrnd90", RockDetail.Close) == before && before.Red, $"{mode}: off is the classic picture");
            rocks.Remodel.Enabled = true;
            { var tiny = Draw(rocks, "bgrnd90", RockDetail.Classic); True(tiny == before, $"{mode}: a tiny rock is the classic picture: {tiny} {before}"); }
            var near = Draw(rocks, "bgrnd90", RockDetail.Close); var far = Draw(rocks, "bgrnd90", RockDetail.Distance);
            True(!near.Red && !far.Red, $"{mode}: the remodel has its own colour");
            True(near.Triangles > far.Triangles && far.Triangles > before.Triangles, $"{mode}: three meshes: {before.Triangles} {far.Triangles} {near.Triangles}");
            True(new[] { near, far }.All(p => Math.Abs(p.Covered - before.Covered) < before.Covered / 50), $"{mode}: the same outline: {before.Covered} {far.Covered} {near.Covered}");
        }
        rocks.Remodel!.Enabled = false;
        True(rocks.Remodel.Loaded == (0, 0L) && Draw(rocks, "bgrnd90", RockDetail.Close).Red, "off frees the rocks");
    }

    private void Fallback()
    {
        foreach (bool streaming in new[] { false, true })
        {
            _log.Clear();
            var (rocks, hd) = Make(streaming);
            using var a = hd; using var b = rocks;
            rocks.Remodel!.Enabled = true;
            foreach (string stem in Bad)
            {
                var classic = Draw(rocks, stem, RockDetail.Classic);
                for (int i = 0; i < 3; i++)
                {
                    True(Draw(rocks, stem, RockDetail.Close) == classic, stem + " is drawn classic");
                    Settle(rocks, hd);
                }
                // Switching off and on does not say it again.
                rocks.Remodel.Enabled = false; rocks.Remodel.Enabled = true;
                Draw(rocks, stem, RockDetail.Distance); Settle(rocks, hd);
                True(_log.Count(l => l.StartsWith($"[look] no remodelled rock for '{stem}'")) == 1, $"one line for {stem}:\n{string.Join('\n', _log)}");
            }
            True(!Draw(rocks, Good[0], RockDetail.Close).Red || streaming, "good rocks still work");
            if (!streaming) Console.WriteLine(string.Join('\n', _log));
            True(rocks.Remodel.Loading == 0 || streaming, "nothing is left over");
        }
    }

    /// <summary>Streamed loading, stopped at every point: switched off, sector changed, rock destroyed, renderer closed.</summary>
    private void Loading()
    {
        int slices = 0;
        {
            var (rocks, hd) = Make(streaming: true);
            using var a = hd; using var b = rocks;
            rocks.Remodel!.Enabled = true;
            foreach (string stem in Good) rocks.WarmRemodel(stem);
            while (rocks.Remodel.Loading > 0)
            {
                bool ready = rocks.Remodel.Loaded.Rocks > 0;
                if (!ready) True(Draw(rocks, Good[0], RockDetail.Close).Red, "classic until it is complete");
                hd.PumpUploads(0);   // one slice
                slices++;
                Thread.Sleep(1);
            }
            True(Good.All(stem => !Draw(rocks, stem, RockDetail.Close).Red), "complete");
        }
        long before = Resources();
        for (int stop = 0; stop < 40; stop++)
        {
            var (rocks, hd) = Make(streaming: true);
            rocks.Remodel!.Enabled = true;
            rocks.WarmRemodel(Good[0]);
            if (stop % 2 == 0) Settle(rocks, hd, slices: stop); else for (int i = 0; i < stop; i++) hd.PumpUploads(0);
            switch (stop % 4)
            {
                case 0: rocks.Remodel.Enabled = false; True(rocks.Remodel.Loading == 0, "nothing loads while off"); break;
                case 1: rocks.WarmRemodel(Good[1]); rocks.WarmRemodel(Good[2]); break;   // the next sector's rocks join
                case 2: Settle(rocks, hd); True(rocks.Remodel.Loaded.Rocks == 1, "a destroyed rock's model still finishes"); break;   // no more draws
                case 3: break;   // closed while loading
            }
            Settle(rocks, hd);
            rocks.Dispose(); hd.Dispose();
        }
        True(Resources() == before, $"stopped loads leave nothing behind: {before} then {Resources()}");
        Console.WriteLine($"loading: three rocks in {slices} steps, stopped at 40 points");
    }

    private void Switches()
    {
        foreach (bool streaming in new[] { false, true })
        {
            var (rocks, hd) = Make(streaming);
            using var a = hd; using var b = rocks;
            var pictures = new Dictionary<(HdDrawMode, string), Picture>();
            void Switch(int i)
            {
                hd.Mode = (HdDrawMode)(i % 3);
                rocks.Remodel!.Enabled = true;
                foreach (string stem in Good) Draw(rocks, stem, i % 2 == 0 ? RockDetail.Close : RockDetail.Distance);
                if (i % 5 != 4) Settle(rocks, hd);   // now and then switched off while loading
                foreach (string stem in Good)
                {
                    var picture = Draw(rocks, stem, RockDetail.Close);
                    // Streamed, a rock may not be there yet, and the first one's HD maps come later.
                    if (streaming && (stem == Good[0] || picture.Red)) continue;
                    True(!picture.Red && (pictures.TryAdd((hd.Mode, stem), picture) || pictures[(hd.Mode, stem)] == picture), $"the same picture after every reload: {picture} {pictures[(hd.Mode, stem)]}");
                }
                rocks.Remodel.Enabled = false;
                foreach (string stem in Good) True(Draw(rocks, stem, RockDetail.Close).Red, "classic when off");
            }
            for (int i = 0; i < 15; i++) Switch(i);
            for (int i = 0; i < 200; i++) { hd.PumpUploads(5); Thread.Sleep(1); }
            var steady = (Resources(), rocks.Remodel!.Loaded, hd.ResidentBytes);
            for (int i = 0; i < 50; i++) Switch(i % 15);
            for (int i = 0; i < 200; i++) { hd.PumpUploads(5); Thread.Sleep(1); }
            var after = (Resources(), rocks.Remodel.Loaded, hd.ResidentBytes);
            True(steady == after, $"no leak over 50 switches: {steady} then {after}");
            Console.WriteLine($"50 switches, streaming={streaming}: {after}");
        }
    }

    private static void Settle(NativeAsteroidRenderer rocks, HdMaterialRenderer hd, int slices = 20_000)
    {
        for (int i = 0; i < slices && rocks.Remodel!.Loading > 0; i++) { hd.PumpUploads(0); Thread.Sleep(1); }
    }

    private long Resources()
    {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        RunOneFrame();   // frees what finalizers put aside
        return ((IEnumerable)typeof(GraphicsDevice).GetField("_resources", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(GraphicsDevice)!).Cast<WeakReference>().Count(r => r.IsAlive);
    }

    private readonly record struct Picture(string Hash, bool Red, int Covered, long Triangles);

    private Picture Draw(NativeAsteroidRenderer rocks, string stem, RockDetail wanted)
    {
        using var target = new RenderTarget2D(GraphicsDevice, Size, Size, false, SurfaceFormat.Color, DepthFormat.Depth24);
        GraphicsDevice.SetRenderTarget(target);
        GraphicsDevice.Clear(Color.Transparent);
        long triangles = GraphicsDevice.Metrics.PrimitiveCount;
        rocks.Draw(rocks.GeometryFor(stem)!, rocks.TextureFor(stem + "bmp"), Matrix.CreateTranslation(0, 0, -60),
            Matrix.Identity, Matrix.CreatePerspectiveFieldOfView(.8f, 1, .5f, 1000), 1, null, stem, stem + "bmp", rocks.DetailFor(stem, wanted));
        triangles = GraphicsDevice.Metrics.PrimitiveCount - triangles;
        GraphicsDevice.SetRenderTarget(null);
        var pixels = new Color[Size * Size];
        target.GetData(pixels);
        var middle = pixels[Size * Size / 2 + Size / 2];
        return new(Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan()))), middle.R > 2 * middle.B, pixels.Count(p => p.A > 0), triangles);
    }

    private void WritePacks()
    {
        foreach (string stem in Good.Concat(Bad))
        {
            Model("classic", stem, stem, 20, 32); Texture("classic", stem, 200, 30, 30);
            Model("pack", stem, stem, 20, 64); Model("pack", stem + "_lod", stem, 20, 48); Texture("pack", stem, 40, 60, 200);
        }
        string At(string file) => Path.Combine(_work, "pack", file);
        File.Delete(At("notexturebmp.mdl"));
        File.WriteAllText(At("brokenclose.mdl"), "not a model");
        File.WriteAllBytes(At("brokendistance_lod.mdl"), File.ReadAllBytes(At("brokendistance_lod.mdl"))[..5000]);
        File.Delete(At("nodistance_lod.mdl"));
        Model("pack", "halfsize", "halfsize", 10, 64);
        Model("pack", "nowhere", "nowhere", 20, 64, bad: true);
        File.WriteAllBytes(At("brokentexturebmp.mdl"), File.ReadAllBytes(At("brokentexturebmp.mdl"))[..200]);
        // HD maps for one rock: greenish, so the HD map is known to be the one in use.
        string dir = Path.Combine(_work, "pack-hd", "textures", "bgrnd90bmp");
        Directory.CreateDirectory(dir);
        void Map(string name, byte r, byte g, byte b) => File.WriteAllBytes(Path.Combine(dir, name + ".png"), PngCodec.Encode(8, 8, Solid(8, r, g, b)));
        Map("basecolor", 40, 200, 100); Map("normal", 128, 128, 255); Map("metallic", 0, 0, 0); Map("roughness", 200, 200, 200); Map("emission", 0, 0, 0);
        string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(At("bgrnd90bmp.mdl"))));
        File.WriteAllText(Path.Combine(_work, "pack-hd", "manifest.json"), $"{{\"schema\":2,\"textures\":{{\"bgrnd90bmp\":{{\"native\":{{\"TextureSha256\":\"{hash}\"}}}}}}}}");
    }

    /// <summary>A sphere.</summary>
    private void Model(string folder, string stem, string texture, float radius, int sides, bool bad = false)
    {
        int rings = sides / 2;
        var positions = new List<float>(); var uvs = new List<float>(); var normals = new List<float>(); var indices = new List<ushort>();
        for (int i = 0; i <= rings; i++)
            for (int j = 0; j <= sides; j++)
            {
                float a = MathF.PI * i / rings, b = MathF.Tau * j / sides;
                var n = new Vector3(MathF.Sin(a) * MathF.Cos(b), MathF.Cos(a), MathF.Sin(a) * MathF.Sin(b));
                positions.AddRange([n.X * radius, n.Y * radius, n.Z * radius]); normals.AddRange([n.X, n.Y, n.Z]); uvs.AddRange([(float)j / sides, (float)i / rings]);
                if (i == rings || j == sides) continue;
                int q = i * (sides + 1) + j, d = q + sides + 1;
                // Native winding: clockwise seen from outside.
                indices.AddRange([(ushort)q, (ushort)d, (ushort)(q + 1), (ushort)(q + 1), (ushort)d, (ushort)(d + 1)]);
            }
        if (bad) positions[300] = float.NaN;
        Directory.CreateDirectory(Path.Combine(_work, folder));
        File.WriteAllBytes(Path.Combine(_work, folder, stem + ".mdl"), MdlWriter.Write(new GlbExportModel
        {
            Name = stem, Meshes = [new("rock", texture + "bmp", [.. positions], [.. uvs], [.. normals], [.. indices])],
            TextureStems = [texture + "bmp"], LodPixelRadii = [], Mounts = [], Lights = [], Collision = null
        }));
    }

    private void Texture(string folder, string stem, byte r, byte g, byte b)
        => File.WriteAllBytes(Path.Combine(_work, folder, stem + "bmp.mdl"), MdlTextureWriter.Write(stem + "bmp", 16, 16, Solid(16, r, g, b)));

    private static byte[] Solid(int size, byte r, byte g, byte b) => Enumerable.Range(0, size * size).SelectMany(_ => new[] { r, g, b, (byte)255 }).ToArray();

    private static void True(bool ok, string what) { if (!ok) throw new InvalidOperationException("AS2 check failed: " + what); }
}
