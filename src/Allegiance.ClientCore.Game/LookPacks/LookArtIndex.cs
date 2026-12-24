using System.Text;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;

namespace Allegiance.ClientCore.MonoGame.LookPacks;

/// <summary>MA-047 — which files of the game's own art a pack can change: the models, the textures those models name, the
/// pictures behind these textures, and the sounds the client ships. Built once, off the drawing thread, from the first bytes
/// of each file.</summary>
public sealed class LookArtIndex
{
    private const int HeadBytes = 16 * 1024;
    private readonly HashSet<string> _models = new(StringComparer.OrdinalIgnoreCase), _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _pictures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, bool> _isSound;

    public IAssetSource Art { get; }
    public bool IsModel(string stem) => _models.Contains(stem);
    public bool IsTexture(string stem) => _textures.Contains(stem);
    public bool IsSound(string stem) => _isSound(stem);

    /// <summary>The textures a picture is for: those that import it (<c>ss303.png</c> is the picture of <c>ss303bmp</c>), and
    /// the one of its own name, unless that is a model (<c>ss303</c> is the station that wears it).</summary>
    public IEnumerable<string> TexturesOf(string picture)
    {
        string own = Path.GetFileNameWithoutExtension(picture);
        IEnumerable<string> stems = _pictures.TryGetValue(picture, out var importing) ? importing : [];
        return IsModel(own) ? stems : stems.Append(own);
    }

    public LookArtIndex(IAssetSource art, Func<string, bool> isSound)
    {
        Art = art;
        _isSound = isSound;
        foreach (string path in art.Enumerate(".").Where(p => p.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)))
        {
            string stem = Path.GetFileNameWithoutExtension(path);
            try
            {
                byte[] head = Head(art, path);
                if (head.Length < 4) continue;
                if (BitConverter.ToUInt32(head) != MdlTextureDecoder.MdlMagic)
                {
                    // Dialogs and other scripts have no import that matches, or none in their first bytes.
                    if (Import(head) is { } picture)
                    {
                        if (!_pictures.TryGetValue(picture, out var stems)) _pictures[picture] = stems = [];
                        stems.Add(stem);
                    }
                    continue;
                }
                var (namespaces, imports) = MdlFile.ReadNames(head);
                if (!imports.Contains("MeshGeo")) continue;
                _models.Add(stem);
                _textures.UnionWith(namespaces);
            }
            catch (Exception) { }   // a damaged original is reported by the renderer that draws it
        }
        _textures.ExceptWith(["model", "effect"]);   // native's own units, not files
    }

    private static string? Import(byte[] text)
    {
        try { return NativeStationTexture.ImportedImagePath(text); }
        catch (InvalidDataException) { return null; }
    }

    private static byte[] Head(IAssetSource art, string path)
    {
        using var stream = art.OpenRead(path);
        var head = new byte[HeadBytes];
        int count = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return head[..count];
    }
}
