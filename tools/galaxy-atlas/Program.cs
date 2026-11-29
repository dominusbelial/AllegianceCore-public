using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Imaging;
using Allegiance.Core.Rendering;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

if (args.Length is < 2 or > 3 || (args.Length == 3 && args[2] != "--verify-desktop"))
{
    Console.Error.WriteLine("Usage: galaxy-atlas ARTWORK OUTPUT_DIRECTORY [--verify-desktop]");
    return 2;
}
var sources = Directory.EnumerateFiles(Path.Combine(args[0], "p589gal"))
    .Where(p => p.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
    .Select(p => (Name: "p589gal/" + Path.GetFileName(p), Bytes: File.ReadAllBytes(p)))
    .OrderBy(s => s.Name, StringComparer.Ordinal).ToArray();
if (sources.Length == 0) throw new InvalidDataException("No galaxy sprites");
var sprites = sources.Select(s =>
{
    var png = RgbPng.Decode(s.Bytes, maxDimension: 1020, texture: true);
    return new GalaxySprite(GalaxyAtlas.Premultiply(png.Rgba), png.Width, png.Height);
}).ToArray();
var atlas = GalaxyAtlas.Build(sprites);
byte[] sourceHash = GalaxyAtlas.SourceHash(sources);
string name = GalaxyAtlas.AssetName(sourceHash);
Directory.CreateDirectory(Path.Combine(args[1], "p589gal"));
using (var file = File.Create(Path.Combine(args[1], name))) GalaxyAtlas.Write(file, atlas, sourceHash);
if (args.Length == 3)
{
    using var proof = new DesktopProof(args[0], atlas, args[1]);
    proof.Run();
}
var receipt = new
{
    version = GalaxyAtlas.Version, source = name, sourceHash = Convert.ToHexStringLower(sourceHash),
    spriteCount = atlas.SpriteCount, lrdIndex = atlas.LrdIndex, width = atlas.Width, height = atlas.Height,
    pixelSha256 = Convert.ToHexStringLower(SHA256.HashData(atlas.Rgba)),
    byteSize = new FileInfo(Path.Combine(args[1], name)).Length,
    sources = sources.Select(s => new { source = s.Name, sha256 = Convert.ToHexStringLower(SHA256.HashData(s.Bytes)), byteSize = s.Bytes.Length })
};
File.WriteAllText(Path.Combine(args[1], "galaxy-atlas-receipt.json"), JsonSerializer.Serialize(receipt, new JsonSerializerOptions { WriteIndented = true }) + "\n");
Console.WriteLine(JsonSerializer.Serialize(new { source = name, sprites = atlas.SpriteCount, atlas.Width, atlas.Height, receipt.pixelSha256 }));
return 0;

/// <summary>Optional proof only. Ordinary publication never creates a graphics device.
/// Compare the CPU decode+premultiply+pack with the actual DesktopGL renderer,
/// including its GPU PNG decoder/readbacks, UVs and final uploaded atlas.</summary>
sealed class DesktopProof : Game
{
    private readonly string _art, _output;
    private readonly GalaxyAtlasData _expected;
    public DesktopProof(string art, GalaxyAtlasData expected, string output)
    {
        _art = art; _expected = expected; _output = output;
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64 };
    }
    protected override void LoadContent()
    {
        using var renderer = new GalaxyFieldRenderer(GraphicsDevice, new DirectoryAssetSource(_art));
        renderer.SetCluster(new DataClusterIGC { ClusterId = 1057 });
        var texture = (Texture2D)typeof(GalaxyFieldRenderer).GetField("_atlas", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer)!;
        var uvs = (List<(float, float, float, float)>)typeof(GalaxyFieldRenderer).GetField("_uvs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer)!;
        var colors = new Color[texture.Width * texture.Height];
        texture.GetData(colors);
        var actual = new byte[colors.Length * 4];
        for (int i = 0; i < colors.Length; i++)
        { actual[4*i] = colors[i].R; actual[4*i+1] = colors[i].G; actual[4*i+2] = colors[i].B; actual[4*i+3] = colors[i].A; }
        if (actual.Length != _expected.Rgba.Length) throw new InvalidDataException("Desktop atlas size differs");
        int maxDifference = 0, differingChannels = 0;
        for (int i = 0; i < actual.Length; i++)
        {
            int d = Math.Abs(actual[i] - _expected.Rgba[i]);
            maxDifference = Math.Max(maxDifference, d); if (d != 0) differingChannels++;
        }
        bool uvEqual = uvs.Select(u => new GalaxyUv(u.Item1, u.Item2, u.Item3, u.Item4)).SequenceEqual(_expected.Uvs);
        File.WriteAllBytes(Path.Combine(_output, "desktop-runtime.rgba"), actual);
        File.WriteAllText(Path.Combine(_output, "desktop-proof.json"), JsonSerializer.Serialize(new
        {
            spriteCount = renderer.SpriteCount, width = texture.Width, height = texture.Height,
            maxPerChannelDifference = maxDifference, differingChannels, uvEqual,
            pixelSha256 = Convert.ToHexStringLower(SHA256.HashData(actual)),
            lowAlpha = Enumerable.Range(0, actual.Length / 4).Where(i => actual[4*i+3] is > 0 and < 16)
                .Take(12).Select(i => new { pixel = i, rgba = actual.AsSpan(4*i, 4).ToArray() })
        }, new JsonSerializerOptions { WriteIndented = true }) + "\n");
        Console.WriteLine($"DesktopGL: max channel difference={maxDifference}, differing channels={differingChannels}, UV equality={uvEqual}");
        if (differingChannels != 0 || !uvEqual) throw new InvalidDataException("CPU/desktop atlas differs; stop publication");
        Exit();
    }
}
