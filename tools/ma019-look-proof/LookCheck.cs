// MA-019 — the "check" mode: the look rules on a real GL context, with a tiny made-up pack in a temporary folder.
using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Tools.MdlToGlb;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

internal sealed partial class LookCheck : Game
{
    private const int Size = 64;
    private const string Red = "FF0000", Green = "00FF00", Blue = "0000FF", Yellow = "FFFF00";
    private readonly string _work;

    public LookCheck(string work)
    {
        _work = work;
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = Size, PreferredBackBufferHeight = Size, GraphicsProfile = GraphicsProfile.HiDef };
    }

    public void Check()
    {
        RunOneFrame();
        WritePacks();
        string output = Capture(CheckLooks);
        True(output.Split('\n').Count(l => l.StartsWith("[look] no remodel for 'plain'")) == 1, "one fallback line per ship:\n" + output);
        foreach (string stem in new[] { "broken", "hdonly", "notexture" })
            True(output.Split('\n').Count(l => l.StartsWith($"[look] no remodel for '{stem}'")) == 1, "one line for " + stem);
        True(!output.Contains("absentbmp.mdl"), "no second line about the missing texture");
        True(output.Contains("[look] 2 collision or core file(s)"), "refused files are reported");
        Console.Write(output);
        Console.WriteLine("MA019_GL_PASS");
    }

    private void CheckLooks()
    {
        var classic = new DirectoryAssetSource(Path.Combine(_work, "classic"));
        var look = new LookAssetSource(new DirectoryAssetSource(Path.Combine(_work, "look")), classic);
        HdPack ClassicHd() => new(Path.Combine(_work, "classic-hd"));
        using var hd = new HdMaterialRenderer(GraphicsDevice, NativeMaterialParts.NativeReader(classic), ClassicHd()) { Mode = HdDrawMode.Off };
        using var ships = new NativeShipRenderer(GraphicsDevice, classic, hd: hd, remodel: look, remodelHdPack: new HdPack(Path.Combine(_work, "look-hd")));
        using var plainHd = new HdMaterialRenderer(GraphicsDevice, NativeMaterialParts.NativeReader(classic), ClassicHd()) { Mode = HdDrawMode.Off };
        using var before = new NativeShipRenderer(GraphicsDevice, classic, hd: plainHd);

        // Both looks at once, each with its own mesh and texture under the same names.
        True(ships.LookFor("hull", ShipLook.Remodelled) == ShipLook.Remodelled && ships.LookFor("HULL", ShipLook.Remodelled) == ShipLook.Remodelled, "remodel found");
        var a = ships.MeshFor("hull")!; var b = ships.MeshFor("hull", ShipLook.Remodelled)!;
        True(!ReferenceEquals(a, b) && b.TriangleCount == 2 * a.TriangleCount, "two meshes");
        True(ReferenceEquals(a, ships.MeshFor("hull")) && ReferenceEquals(b, ships.MeshFor("Hull", ShipLook.Remodelled)), "both stay cached");
        True(ships.LodLevelCount("hull") == 1 && ships.LodLevelCount("hull", ShipLook.Remodelled) == 0, "detail levels of the look");
        True(ships.LodLevel("hull", 0) is not null && ships.LodLevel("hull", 0, ShipLook.Remodelled) is null, "detail level geometry");

        // Every position comes from the classic model: the remodel is larger and has a frame elsewhere.
        True(ships.MeshRadius("hull") == before.MeshRadius("hull") && b.MeshRadius > a.MeshRadius, "classic scale");
        True(ships.ShieldEllipse("hull") == before.ShieldEllipse("hull"), "classic shield");
        True(ships.FramesFor("hull")!.Select(Text).SequenceEqual(before.FramesFor("hull")!.Select(Text)) && ships.FramesFor("hull")!.Count == 2, "classic frames");
        True(EngineSockets.Measure([], ships.FramesFor("hull")!).SequenceEqual(EngineSockets.Measure([], before.FramesFor("hull")!)), "classic nozzles");
        True(Encoding.UTF8.GetString(AssetSources.ReadAllBytes(look, "hull.cvh")) == "classic hull", "classic collision");

        // The picture: each look has its own colour in every material mode, and classic equals a renderer without a pack.
        var wanted = new Dictionary<HdDrawMode, (string Classic, string Remodelled)>
        {
            [HdDrawMode.Off] = (Red, Blue), [HdDrawMode.Classic] = (Green, Yellow), [HdDrawMode.Pbr] = (Green, Yellow),
        };
        var pictures = new Dictionary<(HdDrawMode, ShipLook), string>();
        foreach (var (mode, colours) in wanted)
        {
            hd.Mode = plainHd.Mode = mode;
            foreach (var wantedLook in new[] { ShipLook.Classic, ShipLook.Remodelled, ShipLook.Classic })
            {
                var (hash, colour) = Draw(ships, "hull", wantedLook);
                True(colour == (wantedLook == ShipLook.Classic ? colours.Classic : colours.Remodelled), $"{mode} {wantedLook}: {colour}");
                True(pictures.TryAdd((mode, wantedLook), hash) || pictures[(mode, wantedLook)] == hash, "the same picture after swapping back");
                if (wantedLook == ShipLook.Classic) True(hash == Draw(before, "hull", ShipLook.Classic).Hash, $"{mode}: classic is unchanged by the pack");
            }
        }

        // A mesh-only remodel shares the classic texture (one copy) and its HD map; a remodel with its own
        // texture but no HD map must not get the classic map.
        hd.Mode = plainHd.Mode = HdDrawMode.Classic;
        True(Draw(ships, "skin", ShipLook.Remodelled).Colour == Green, "classic HD on a shared texture");
        True(ReferenceEquals(ships.TextureFor("skinbmp"), ships.TextureFor("skinbmp", ShipLook.Remodelled)), "a shared texture is loaded once");
        True(Draw(ships, "own", ShipLook.Classic).Colour == Green && Draw(ships, "own", ShipLook.Remodelled).Colour == Blue, "no classic HD on the look's texture");
        // A classic-only override texture does not fit a remodel with its own texture.
        True(ships.TextureStemFor("hull", "skinbmp") == "skinbmp" && ships.TextureStemFor("hull", "skinbmp", ShipLook.Remodelled) == "hullbmp", "texture override");

        // No usable remodel: the classic model, whatever is wrong.
        foreach (string stem in new[] { "plain", "broken", "hdonly", "notexture" })
            for (int i = 0; i < 3; i++)
                True(ReferenceEquals(ships.MeshFor(stem, ShipLook.Remodelled), ships.MeshFor(stem)) && ships.MeshFor(stem) is not null
                    && Draw(ships, stem, ShipLook.Remodelled).Hash == Draw(before, stem, ShipLook.Classic).Hash, stem + " falls back whole");
        True(ships.MeshFor("newship", ShipLook.Remodelled) is null, "a look cannot add a ship");

        // 100 swaps, all modes.
        long Resources() => ((IEnumerable)typeof(GraphicsDevice).GetField("_resources", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(GraphicsDevice)!).Cast<WeakReference>().Count(r => r.IsAlive);
        void Swap(int i)
        {
            hd.Mode = (HdDrawMode)(i / 2 % 3);
            Draw(ships, "hull", (ShipLook)(i % 2));
        }
        for (int i = 0; i < 6; i++) Swap(i);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var steady = (Resources(), ships.LoadedFor(ShipLook.Classic), ships.LoadedFor(ShipLook.Remodelled), hd.ResidentBytes, hd.ResidentMaterials);
        for (int i = 0; i < 200; i++) Swap(i);   // there and back is one swap
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var after = (Resources(), ships.LoadedFor(ShipLook.Classic), ships.LoadedFor(ShipLook.Remodelled), hd.ResidentBytes, hd.ResidentMaterials);
        True(steady == after, $"no leak: {steady} then {after}");
        Console.WriteLine($"100 swaps: {after}");
    }

    private static string Text(MdlFrame f) => $"{f.Name} {string.Join(' ', f.Position)} {string.Join(' ', f.Forward)}";

    private (string Hash, string Colour) Draw(NativeShipRenderer ships, string stem, ShipLook look)
    {
        using var target = new RenderTarget2D(GraphicsDevice, Size, Size, false, SurfaceFormat.Color, DepthFormat.Depth24);
        GraphicsDevice.SetRenderTarget(target);
        GraphicsDevice.Clear(Color.Black);
        string? texture = ships.TextureStemFor(stem, null, look);
        ships.Draw(ships.MeshFor(stem, look)!, texture is null ? null : ships.TextureFor(texture, ships.LookFor(stem, look)), Matrix.Identity,
            Matrix.CreateLookAt(new(2, 2, 6), Vector3.Zero, Vector3.Up), Matrix.CreatePerspectiveFieldOfView(.8f, 1, .5f, 100), 1, 1, null, stem, texture, wanted: look);
        GraphicsDevice.SetRenderTarget(null);
        var pixels = new Color[Size * Size];
        target.GetData(pixels);
        var middle = pixels[Size * Size / 2 + Size / 2].ToVector3();
        float top = Math.Max(middle.X, Math.Max(middle.Y, middle.Z));
        string Channel(float v) => v > .5f * top ? "FF" : "00";
        return (Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan()))), Channel(middle.X) + Channel(middle.Y) + Channel(middle.Z));
    }

    private void WritePacks()
    {
        foreach (string stem in new[] { "hull", "skin", "own", "plain", "broken", "hdonly", "notexture" })
        {
            Model("classic", stem, 1, 1, thrustZ: -1);
            Texture("classic", stem + "bmp", 255, 0, 0);
            File.WriteAllText(Path.Combine(_work, "classic", stem + ".cvh"), "classic " + stem);
        }
        Model("look", "hull", 1.5f, 2, thrustZ: -4); Texture("look", "hullbmp", 0, 0, 255);
        foreach (string folder in new[] { "classic", "look" })   // RM1 — the same lopsided shape in both looks
            Model(folder, "lop", .5f, 2, thrustZ: -1, at: new(.6f, .3f, -.8f));
        Texture("classic", "lopbmp", 255, 0, 0); Texture("look", "lopbmp", 0, 0, 255);
        Model("look", "own", 1, 1, thrustZ: -1); Texture("look", "ownbmp", 0, 0, 255);
        Model("look", "skin", 1.2f, 2, thrustZ: -1);
        Model("look", "hdonly", 1, 2, thrustZ: -1);
        Model("look", "notexture", 1, 2, thrustZ: -1, texture: "absentbmp");
        Model("look", "newship", 1, 1, thrustZ: -1); Texture("look", "newshipbmp", 0, 0, 255);
        File.WriteAllText(Path.Combine(_work, "look", "broken.mdl"), "not a model");
        File.WriteAllText(Path.Combine(_work, "look", "hull.cvh"), "moved muzzles");
        File.WriteAllText(Path.Combine(_work, "look", "PCore001.IGC"), "other core");
        Hd("classic-hd", "classic", (0, 255, 0), "hullbmp", "skinbmp", "ownbmp");
        Hd("look-hd", "look", (255, 255, 0), "hullbmp");
        // Listed, but its texture is not in the look.
        string manifest = Path.Combine(_work, "look-hd", "manifest.json");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("{\"hullbmp\"", "{\"hdonlybmp\":{\"native\":{\"TextureSha256\":\"00\"}},\"hullbmp\""));
    }

    private void Model(string folder, string stem, float half, int copies, float thrustZ, string? texture = null, Vector3 at = default)
    {
        var positions = new List<float>(); var normals = new List<float>(); var uvs = new List<float>(); var indices = new List<ushort>();
        for (int copy = 0; copy < copies; copy++)
            foreach (var n in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
            {
                Vector3 u = Math.Abs(n.Y) > 0 ? Vector3.UnitX : Vector3.UnitY, v = Vector3.Cross(n, u);
                int first = positions.Count / 3;
                foreach (var (x, y) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
                {
                    var p = (n + u * x + v * y) * half * (1 - .1f * copy) + at;
                    positions.AddRange([p.X, p.Y, p.Z]); normals.AddRange([n.X, n.Y, n.Z]); uvs.AddRange([(x + 1) / 2f, (y + 1) / 2f]);
                }
                // Native winding: clockwise seen from outside.
                foreach (int i in new[] { 0, 2, 1, 0, 3, 2 }) indices.Add((ushort)(first + i));
            }
        GlbMesh Mesh() => new("m", texture ?? stem + "bmp", [.. positions], [.. uvs], [.. normals], [.. indices]);
        Directory.CreateDirectory(Path.Combine(_work, folder));
        File.WriteAllBytes(Path.Combine(_work, folder, stem + ".mdl"), MdlWriter.Write(new GlbExportModel
        {
            Name = stem, Meshes = [Mesh()], Mounts = [], Lights = [], Collision = null, TextureStems = [texture ?? stem + "bmp"], LodPixelRadii = copies == 1 ? [20] : [],
            LodLevels = copies == 1 ? [new GlbLodLevel(20, [Mesh()])] : [],
            SourceMdlFrames = [new("thrust", [0, 0, thrustZ], [0, 0, -1], [0, 1, 0]), new("trail", [0, 0, thrustZ], [0, 0, -1], [0, 1, 0])],
        }));
    }

    private void Texture(string folder, string stem, byte r, byte g, byte b)
        => File.WriteAllBytes(Path.Combine(_work, folder, stem + ".mdl"), MdlTextureWriter.Write(stem, 16, 16, Solid(16, r, g, b)));

    private static byte[] Solid(int size, byte r, byte g, byte b) => Enumerable.Range(0, size * size).SelectMany(_ => new[] { r, g, b, (byte)255 }).ToArray();

    private void Hd(string folder, string native, (byte R, byte G, byte B) colour, params string[] stems)
    {
        var entries = new List<string>();
        foreach (string stem in stems)
        {
            string dir = Path.Combine(_work, folder, "textures", stem);
            Directory.CreateDirectory(dir);
            void Map(string name, byte r, byte g, byte b) => File.WriteAllBytes(Path.Combine(dir, name + ".png"), PngCodec.Encode(8, 8, Solid(8, r, g, b)));
            Map("basecolor", colour.R, colour.G, colour.B); Map("normal", 128, 128, 255); Map("metallic", 0, 0, 0); Map("roughness", 200, 200, 200); Map("emission", 0, 0, 0);
            string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(_work, native, stem + ".mdl"))));
            entries.Add($"\"{stem}\":{{\"native\":{{\"TextureSha256\":\"{hash}\"}}}}");
        }
        File.WriteAllText(Path.Combine(_work, folder, "manifest.json"), $"{{\"schema\":2,\"textures\":{{{string.Join(',', entries)}}}}}");
    }

    private static string Capture(Action action)
    {
        var console = Console.Out;
        using var text = new StringWriter();
        Console.SetOut(text);
        try { action(); }
        catch { console.Write(text); throw; }
        finally { Console.SetOut(console); }
        return text.ToString();
    }

    private static void True(bool ok, string what) { if (!ok) throw new InvalidOperationException("MA019 check failed: " + what); }
}
