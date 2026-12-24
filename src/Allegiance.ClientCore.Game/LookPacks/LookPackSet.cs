using System.Text;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Imaging;

namespace Allegiance.ClientCore.MonoGame.LookPacks;

/// <summary>MA-047 — the packs that are on, as one art source. Never changes: another choice is another set. When two packs
/// have the same file, the one turned on later wins. Read through <see cref="Art"/>, a <see cref="LookAssetSource"/> (MA-019), so
/// its rule holds here as well: models and textures only, everything else, collision hulls above all, is the original.
/// The game itself keeps reading the original art; only <see cref="Rendering.LookPackArt"/> draws from here.</summary>
public sealed class LookPackSet : IAssetSource
{
    private sealed record Entry(LookPack Pack, LookPackFile File, string? Picture);
    private readonly Dictionary<string, Entry> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (LookPack Pack, SoundPcm Pcm)> _sounds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<LookPack, Dictionary<LookPack, int>> _lost = new();
    private readonly Dictionary<string, string[]> _modelTextures = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _textures = new(StringComparer.OrdinalIgnoreCase);

    private readonly IAssetSource _game;

    /// <summary>The packs over the original art.</summary>
    public LookAssetSource Art { get; }

    /// <param name="packs">In the order they were turned on.</param>
    public LookPackSet(IEnumerable<(LookPack Pack, LookPackReport? Report)> packs, LookArtIndex game)
    {
        foreach (var (pack, report) in packs)
        {
            var names = pack.Files.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var beaten = new Dictionary<LookPack, HashSet<string>>();
            void Beat(LookPack other, string file)
            {
                if (other == pack) return;
                if (!beaten.TryGetValue(other, out var files)) beaten[other] = files = [];
                files.Add(file);
            }
            void Put(string name, Entry entry)
            {
                if (_files.TryGetValue(name, out var old)) Beat(old.Pack, old.File.Name);
                _files[name] = entry;
                if (!name.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)) return;
                string stem = Path.GetFileNameWithoutExtension(name);
                if (report?.Textures.TryGetValue(stem, out var textures) == true) { _modelTextures[stem] = textures; _textures.Remove(stem); }
                else { _modelTextures.Remove(stem); _textures.Add(stem); }
            }
            foreach (var file in pack.Files.Where(f => !f.IsSound))
            {
                Put(file.Name, new(pack, file, null));
                if (file.Kind != ".png") continue;
                // A picture alone is a texture too; no tool is needed to make one.
                foreach (string texture in game.TexturesOf(file.Name))
                    if (!names.Contains(texture + ".mdl")) Put(texture + ".mdl", new(pack, file, file.Name));
            }
            if (report is not null)
                foreach (var (stem, pcm) in report.Sounds)
                {
                    if (_sounds.TryGetValue(stem, out var old)) Beat(old.Pack, stem);
                    _sounds[stem] = (pack, pcm);
                }
            foreach (var (other, files) in beaten)
            {
                if (!_lost.TryGetValue(other, out var winners)) _lost[other] = winners = new();
                winners[pack] = files.Count;
            }
        }
        _game = game.Art;
        Art = new(this, _game);
    }

    public IReadOnlyDictionary<string, SoundPcm> Sounds => _sounds.ToDictionary(s => s.Key, s => s.Value.Pcm, StringComparer.OrdinalIgnoreCase);

    /// <summary>How many of a pack's files each later pack replaces.</summary>
    public IReadOnlyDictionary<LookPack, int> ReplacedFilesOf(LookPack pack) => _lost.TryGetValue(pack, out var winners) ? winners : new Dictionary<LookPack, int>();

    /// <summary>What a name stands for in this set, or null when the packs do not have it. Equal text, equal content.</summary>
    internal string? Identity(string stem) => _files.TryGetValue(stem + ".mdl", out var e) ? $"{e.Pack.Serial}/{e.File.Name}" : null;

    /// <summary>Whether the packs have a model of this name. Asked by every draw, so it allocates nothing.</summary>
    public bool HasModel(string stem) => _modelTextures.ContainsKey(stem);
    /// <summary>The same for a texture.</summary>
    public bool HasTexture(string stem) => _textures.Contains(stem);

    /// <summary>The textures that the packs' model of this name asks for; "" stands for parts that wear whatever the object wears.</summary>
    public IReadOnlyList<string> TexturesOfModel(string stem) => _modelTextures.TryGetValue(stem, out var textures) ? textures : [];

    /// <summary>A texture in full colour without transparency, as every texture of the original models is. A texture that
    /// names a picture gets the one from its own pack. Null when only the graphics device can decode the picture, which
    /// happens with the original art only.</summary>
    internal MdlTexture? ReadTexture(string stem)
    {
        MdlTexture result;
        byte[] data = AssetSources.ReadAllBytes(Art, stem + ".mdl");
        if (NativeStationTexture.ImportedImagePath(data) is { } picture)
        {
            byte[] png;
            if (_files.TryGetValue(stem + ".mdl", out var entry))
                png = entry.Pack.Files.First(f => string.Equals(f.Name, picture, StringComparison.OrdinalIgnoreCase)).Read();
            else png = AssetSources.ReadAllBytes(_game, picture);
            try
            {
                var image = RgbPng.Decode(png, LookPackCheck.MaxTextureSize, texture: true);
                result = new(image.Width, image.Height, image.Rgba);
            }
            catch (Exception) when (entry is null) { return null; }
        }
        else result = MdlTextureDecoder.Decode(data, flipVertical: false, LookPackCheck.MaxTextureSize * LookPackCheck.MaxTextureSize * 4);
        for (int i = 3; i < result.ByteCount; i += 4) result.Rgba[i] = 255;
        return result;
    }

    public bool Exists(string relativePath) => _files.ContainsKey(relativePath);

    public Stream OpenRead(string relativePath)
    {
        if (!_files.TryGetValue(relativePath, out var entry)) throw new FileNotFoundException("not in a look pack", relativePath);
        return new MemoryStream(entry.Picture is { } picture
            ? Encoding.ASCII.GetBytes($"ImportImageFromFile(\"{picture}\", true)") : entry.File.Read(), writable: false);
    }

    public IEnumerable<string> Enumerate(string directoryRelativePath) => directoryRelativePath is "." or "" ? _files.Keys : [];
}
