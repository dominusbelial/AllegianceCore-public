using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;

// Every ship and station of a remodel pack as a page reads it (ReadyShip), its maps as they are, and a manifest that names their sizes.
if (args.Length != 4) { Console.Error.WriteLine("usage: br1-ready-looks <pack folder> <pack folder with the largest paint> <artwork folder> <output folder>"); return 2; }
string pack = args[0], paint = args[1], artwork = args[2], output = args[3], maps = Path.Combine(output, "hd", "textures");
if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) { Console.Error.WriteLine("the output folder is not empty"); return 2; }
Directory.CreateDirectory(maps);
var original = Directory.EnumerateFiles(artwork, "*.mdl").GroupBy(f => Path.GetFileNameWithoutExtension(f).ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
var files = Directory.EnumerateFiles(pack, "*.mdl").ToDictionary(f => Path.GetFileNameWithoutExtension(f).ToLowerInvariant());
var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "hd", "manifest.json")))!;
var listed = manifest["textures"]!.AsObject();
var textures = listed.Select(t => t.Key.ToLowerInvariant()).ToHashSet();
var look = new LookAssetSource(new DirectoryAssetSource(pack), new DirectoryAssetSource(artwork));
// The rocks have their own loader; it turns their paint over.
bool Rock(string stem) => stem.StartsWith("bgrnd");
var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
long before = 0, after = 0;
Parallel.ForEach(files.Where(f => !Rock(f.Key) || !f.Key.EndsWith("_lod") && !f.Key.EndsWith("_far")), new ParallelOptions { MaxDegreeOfParallelism = 8 }, file =>
{
    try
    {
        using var to = new MemoryStream();
        byte[] source = File.ReadAllBytes(file.Value);
        if (textures.Contains(file.Key) || source.AsSpan().IndexOf("ImportImage"u8) is > 0 and < 400) ReadyShip.WriteTexture(to, File.ReadAllBytes(Path.Combine(paint, Path.GetFileName(file.Value))), flip: Rock(file.Key));
        else if (Rock(file.Key)) RemodelledRocks.WriteReady(to, look, file.Key, NativeShipResolver.MaxVertexRadius(MdlFile.Parse(File.ReadAllBytes(original[file.Key])).Meshes, MdlFile.Parse(File.ReadAllBytes(original[file.Key])).LodLevels));
        else
        {
            using (var surface = new MemoryStream())
                if (ReadyShip.WriteSurface(surface, source)) File.WriteAllBytes(Path.Combine(output, file.Key + ".hit"), surface.ToArray());
            ReadyShip.WriteShip(to, file.Key, source, original.TryGetValue(file.Key, out var classic) ? File.ReadAllBytes(classic) : null,
                texture => files.ContainsKey(texture.ToLowerInvariant()) || original.ContainsKey(texture.ToLowerInvariant()));
        }
        File.WriteAllBytes(Path.Combine(output, file.Key + ".mdl"), to.ToArray());
        if (Rock(file.Key) && textures.Contains(file.Key))
            using (var skin = File.Create(Path.Combine(output, file.Key + ".skin"))) RockSkins.WriteReady(skin, look, file.Key);
        Interlocked.Add(ref before, source.Length); Interlocked.Add(ref after, to.Length);
    }
    catch (Exception e) { failures.Add($"{file.Key}: {e.Message}"); }
});
Parallel.For(0, Allegiance.ClientCore.MonoGame.Rendering.Sky.SkyRockGround.Shapes, new ParallelOptions { MaxDegreeOfParallelism = 4 }, shape =>
{
    string stem = Allegiance.ClientCore.MonoGame.Rendering.Sky.FamiliarRock.Stems[shape];
    var classic = new DirectoryAssetSource(artwork);
    using var to = File.Create(Path.Combine(output, $"skyrock{shape}.sky"));
    if (Allegiance.ClientCore.MonoGame.Rendering.Sky.FamiliarRock.Read(classic, stem, look) is { } rock) new Allegiance.ClientCore.MonoGame.Rendering.Sky.SkyRockGround(shape, rock).Write(to);
    else failures.Add(stem + ": no rock for the sky");
});
using (var noise = File.Create(Path.Combine(output, "explosion.noise"))) Allegiance.ClientCore.MonoGame.Rendering.ExplosionNoise.Write(noise);
var ready = new JsonObject();
foreach (var (stem, entry) in listed)
{
    string from = Path.Combine(pack, "hd", "textures", stem), to = Path.Combine(maps, stem);
    Directory.CreateDirectory(to);
    var sizes = new JsonObject();
    foreach (string name in Allegiance.Core.HdPack.MapNames)
    {
        var map = HdDds.Read(Path.Combine(from, name + ".dds"), name);
        sizes[name] = new JsonArray(map.Width, map.Height, map.Bc);
        File.Copy(Path.Combine(from, name + ".dds"), Path.Combine(to, name + ".dds"));
    }
    ready[stem] = new JsonObject { ["native"] = new JsonObject { ["TextureSha256"] = "" }, ["damageAlpha"] = entry!["damageAlpha"]?.GetValue<bool>() ?? false, ["maps"] = sizes };
}
File.WriteAllText(Path.Combine(output, "hd", "manifest.json"),
    new JsonObject { ["schema"] = 3, ["ready"] = true, ["textures"] = ready, ["materialTuning"] = manifest["materialTuning"]?.DeepClone() }.ToJsonString(new JsonSerializerOptions()));
Console.WriteLine($"{Directory.GetFiles(output).Length} files, {before >> 20} -> {after >> 20} MiB, {ready.Count} materials, {failures.Count} failures");
foreach (string failure in failures.Order()) Console.WriteLine("  " + failure);
return failures.IsEmpty ? 0 : 1;
