// MA-047 — packs for the real game, made from numbers. From the game's art only names and sizes are used.
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;

internal static class GamePacks
{
    public static void Write(string root)
    {
        var art = AssetSources.Artwork;
        var core = StaticCore.Load(IgcReader.Parse(AssetSources.ReadAllBytes(art, "PCore001.igc")));
        string blue = Pack("blue-spikes", "Blue spikes"), orange = Pack("orange-stations", "Orange stations"), green = Pack("green-paint", "Green paint");
        void Put(string dir, string name, byte[] data) => File.WriteAllBytes(Path.Combine(dir, name), data);
        string Pack(string id, string name) => PackMaker.Folder(root, id, PackMaker.NamedManifest(name));
        Put(blue, "ma047blue.png", PackMaker.Png((40, 90, 255), (230, 240, 255), 512));
        Put(orange, "ma047orange.png", PackMaker.Png((255, 130, 20), (60, 30, 10), 512));
        byte[] paint = PackMaker.Png((60, 220, 80), (10, 70, 30), 256);
        int ships = 0, stations = 0;
        var textures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Models(IEnumerable<string?> names, Action<string, float> write)
        {
            foreach (string stem in names.Select(n => n?.Trim().ToLowerInvariant() ?? "").Where(s => s.Length > 0 && art.Exists(s + ".mdl")).Distinct().Order())
            {
                var file = MdlFile.Parse(AssetSources.ReadAllBytes(art, stem + ".mdl"));
                float radius = NativeShipResolver.MaxVertexRadius(file.Meshes, file.LodLevels);
                if (radius <= 0 || file.Meshes.Sum(m => m.TriangleCount) == 0) continue;
                write(stem, radius);
                textures.UnionWith(file.Meshes.Select(m => m.TextureStem).OfType<string>());
            }
        }
        Models(core.HullTypes.Values.Select(h => h.ModelName), (stem, radius) => { Put(blue, stem + ".mdl", PackMaker.Model(stem, [PackMaker.Ball("ma047blue", radius, 20, spikes: true)])); ships++; });
        Models(core.StationTypes.Values.Select(s => s.ModelName), (stem, radius) =>
        {
            Put(blue, stem + ".mdl", PackMaker.Model(stem, [PackMaker.Ball("ma047blue", radius, 28, spikes: true)]));
            Put(orange, stem + ".mdl", PackMaker.Model(stem, [PackMaker.Ball("ma047orange", radius, 48)]));
            stations++;
        });
        foreach (string texture in textures.Where(t => art.Exists(t + ".mdl"))) Put(green, texture + ".png", paint);
        Put(blue, "accelsmall.wav", PackMaker.Wave(1, 110));
        Put(blue, "pulselaser.wav", PackMaker.Wave(.15, 1200));
        Put(Pack("unfair-hits", "Small targets"), "fig05.cvh", [1, 2, 3]);
        string damaged = Pack("damaged", "Damaged download");
        Put(damaged, "fig05.mdl", File.ReadAllBytes(Path.Combine(blue, "fig05.mdl"))[..500]);
        Console.WriteLine($"MA047_PACKS {ships} ships, {stations} stations, {textures.Count} textures");
    }
}
