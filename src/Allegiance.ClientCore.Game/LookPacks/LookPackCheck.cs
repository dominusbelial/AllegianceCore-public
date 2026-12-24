using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Imaging;

namespace Allegiance.ClientCore.MonoGame.LookPacks;

/// <param name="Problem">Why the pack is refused, in one sentence, or null.</param>
/// <param name="Unused">Files that are fine but change nothing in this game.</param>
/// <param name="Sounds">The decoded sounds by name.</param>
/// <param name="Textures">The textures each model of the pack names.</param>
public sealed record LookPackReport(string? Problem, IReadOnlyList<string> Unused, IReadOnlyDictionary<string, SoundPcm> Sounds,
    IReadOnlyDictionary<string, string[]> Textures)
{
    internal static LookPackReport Refused(string why) => new(why, [], new Dictionary<string, SoundPcm>(), new Dictionary<string, string[]>());
}

/// <summary>MA-047 — reads every file of a pack to the end before the game uses any, on a worker thread. What passes here can be
/// decoded, fits the limits, and names nothing outside the pack and the game's own art.</summary>
public static class LookPackCheck
{
    public const int MaxTextureSize = 4096, MaxTriangles = 500_000;
    public const long MaxModelBytes = 16L << 20, MaxSoundBytes = 64L << 20;
    /// <summary>A model is drawn at the original's scale and hit by the original's shape, so another size would mislead.</summary>
    public const float MinSize = .8f, MaxSize = 1.25f;

    public static LookPackReport Run(LookPack pack, LookArtIndex game)
    {
        if (pack.Problem is { } problem) return LookPackReport.Refused(problem);
        var unused = new List<string>();
        var sounds = new Dictionary<string, SoundPcm>(StringComparer.OrdinalIgnoreCase);
        var textures = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var imports = new List<(string Picture, string Texture)>();
        var own = new LookPackSet([(pack, null)], game);
        long soundBytes = 0;
        foreach (var file in pack.Files)
        {
            try
            {
                if (file.IsSound)
                {
                    var pcm = LookPackSounds.Decode(file);
                    if ((soundBytes += pcm.Data.Length) > MaxSoundBytes) throw new CheckException($"is one sound too many: they need more than {MaxSoundBytes >> 20} MB");
                    if (game.IsSound(file.Stem)) sounds.Add(file.Stem, pcm); else unused.Add(file.Name);
                    continue;
                }
                byte[] data = file.Read();
                bool binary = data.Length >= 4 && BitConverter.ToUInt32(data) == MdlTextureDecoder.MdlMagic;
                if (binary && MdlFile.ReadNames(data).Imports.Contains("MeshGeo"))
                {
                    textures[file.Stem] = CheckModel(file, data, own, game);
                    if (!game.IsModel(file.Stem)) unused.Add(file.Name);
                    continue;
                }
                if (file.Kind == ".png") Decode(data);
                else if (binary) MdlTextureDecoder.Decode(data, flipVertical: false, MaxTextureSize * MaxTextureSize * 4);
                else imports.Add((CheckImport(data, own), file.Name));
                if (file.Kind == ".mdl" && game.IsModel(file.Stem)) throw new CheckException("is a picture, but the game has a model of that name");
                bool used = file.Kind == ".png" ? game.TexturesOf(file.Name).Any(game.IsTexture) || pack.Files.Any(f => f.Stem == file.Stem && f != file)
                    : game.IsTexture(file.Stem);
                if (!used) unused.Add(file.Name);
            }
            catch (CheckException e) { return LookPackReport.Refused($"'{file.Name}' {e.Message}."); }
            catch (IOException) { return LookPackReport.Refused($"'{file.Name}' cannot be read, or changed while it was checked."); }
            // Whatever a hostile file makes a decoder throw, running out of memory included.
            catch (Exception) { return LookPackReport.Refused($"'{file.Name}' is damaged or of an unsupported kind."); }
        }
        // A texture that only the pack's own models name is used after all.
        var named = textures.Where(t => game.IsModel(t.Key)).SelectMany(t => t.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        unused.RemoveAll(name => named.Contains(Path.GetFileNameWithoutExtension(name)));
        var pictures = imports.Where(i => !unused.Contains(i.Texture)).Select(i => i.Picture).ToHashSet(StringComparer.OrdinalIgnoreCase);
        unused.RemoveAll(pictures.Contains);
        return new(null, unused, sounds, textures);
    }

    private sealed class CheckException(string message) : Exception(message);

    private static void Decode(byte[] png)
    {
        // The size stands at a fixed place; saying it is too large is more useful than "damaged".
        if (png.Length > 24 && (Side(png, 16) > MaxTextureSize || Side(png, 20) > MaxTextureSize))
            throw new CheckException($"is larger than {MaxTextureSize} x {MaxTextureSize} pixels");
        RgbPng.Decode(png, MaxTextureSize, texture: true);
    }

    private static uint Side(byte[] png, int at) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at));

    /// <summary>A text <c>.mdl</c> is a script in native. Here it may only name one picture.</summary>
    private static string CheckImport(byte[] text, LookPackSet own)
    {
        string? picture = null;
        if (text.Length <= 4096)
            try { picture = NativeStationTexture.ImportedImagePath(text); }
            catch (InvalidDataException) { }
        if (picture is null) throw new CheckException("is not a model or a texture");
        if (!LookPack.IsPlainName(picture)) throw new CheckException("names a picture outside the pack");
        if (!own.Exists(picture)) throw new CheckException($"names the picture '{picture}', which is not in the pack");
        return picture;
    }

    private static string[] CheckModel(LookPackFile file, byte[] data, LookPackSet own, LookArtIndex game)
    {
        if (data.Length > MaxModelBytes) throw new CheckException($"is a model larger than {MaxModelBytes >> 20} MB");
        var model = MdlFile.Parse(data);
        int triangles = 0;
        foreach (var mesh in model.Meshes.Concat(model.LodLevels.SelectMany(l => l.Meshes)))
        {
            triangles += mesh.TriangleCount;
            if (mesh.Indices.Length % 3 != 0 || mesh.Indices.Any(i => i >= mesh.VertexCount)
                || !mesh.Positions.All(Sane) || !mesh.Normals.All(Sane) || !mesh.TexCoords.All(Sane))
                throw new CheckException("is damaged: a triangle has a corner that does not exist");
            if (mesh.TextureStem is { Length: > 0 } texture)
            {
                if (!LookPack.IsPlainName(texture + ".mdl")) throw new CheckException("names a texture outside the pack");
                if (!own.Art.Exists(texture + ".mdl")) throw new CheckException($"names the texture '{texture}', which neither the pack nor the game has");
            }
        }
        if (model.Meshes.Sum(m => m.TriangleCount) == 0) throw new CheckException("is a model without triangles");
        if (triangles > MaxTriangles) throw new CheckException($"is a model of more than {MaxTriangles} triangles");
        if (game.IsModel(file.Stem))
        {
            var original = MdlFile.Parse(AssetSources.ReadAllBytes(game.Art, file.Stem + ".mdl"));
            float size = NativeShipResolver.MaxVertexRadius(model.Meshes, model.LodLevels) / NativeShipResolver.MaxVertexRadius(original.Meshes, original.LodLevels);
            if (size is not (>= MinSize and <= MaxSize))
                throw new CheckException($"has {size * 100:F0}% of the original's size; {MinSize * 100:F0}% to {MaxSize * 100:F0}% is allowed");
        }
        else if (game.IsTexture(file.Stem)) throw new CheckException("is a model, but the game has a picture of that name");
        return model.Meshes.Concat(model.LodLevels.SelectMany(l => l.Meshes)).Select(m => m.TextureStem ?? "")
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool Sane(float value) => MathF.Abs(value) < 1e6f;   // false for NaN too
}
