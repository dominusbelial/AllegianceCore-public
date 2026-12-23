using System.Buffers.Binary;
using Allegiance.Core;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>MA-019 — one HD pack and the native files it belongs to, with what is remembered about them per
/// texture name. Two looks use the same names for different art, so each has its own; the GPU maps of both
/// share one <see cref="HdMaterialRenderer"/> and its memory budget (they are keyed by folder).</summary>
/// <param name="replacesTexture">For a second look: whether it has its own version of a texture. One it does
/// not replace may use the first pack.</param>
public sealed class HdPackSource(HdPack pack, Func<string, Stream> openNative, Func<string, bool>? replacesTexture = null)
{
    public HdPack Pack => pack;
    public Func<string, Stream> OpenNative => openNative;
    private readonly Dictionary<string, bool> _reverseMeshV = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MaterialTuning> _tuning = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>False when the texture on the hull is the classic one, so the classic maps fit it.</summary>
    public bool Owns(string model, string texture) => pack.Lists(model, texture) || replacesTexture?.Invoke(texture) != false;

    /// <inheritdoc cref="HdMaterialRenderer.ReverseMeshV"/>
    public bool ReverseMeshV(string texture)
    {
        if (_reverseMeshV.TryGetValue(texture, out bool reverse)) return reverse;
        return _reverseMeshV[texture] = HasReversedRows(texture);
    }

    /// <summary>MA-020 — the file check behind <see cref="ReverseMeshV"/>, without its cache. Safe from any thread.</summary>
    internal bool HasReversedRows(string texture)
    {
        using var source = openNative(texture + ".mdl");
        Span<byte> magic = stackalloc byte[4];
        // Hash-validated custom/test packs can use a short non-MDL source.
        // Only a complete binary MDL signature proves legacy reversed rows.
        return source.ReadAtLeast(magic, magic.Length, throwOnEndOfStream: false) == magic.Length
            && BinaryPrimitives.ReadUInt32LittleEndian(magic) == MdlTextureDecoder.MdlMagic;
    }

    /// <summary>HD-6 — the per-material tuning for <paramref name="material"/>: manifest "materialTuning"
    /// overrides (keyed by atlas stem) onto the native-faithful defaults, cached per stem.</summary>
    public MaterialTuning TuningFor(HdPack.Material material)
    {
        if (_tuning.TryGetValue(material.Model, out var cached)) return cached;
        var tuning = MaterialTuning.FromOverrides(pack.TuningFor(material.Model));
        _tuning[material.Model] = tuning;
        return tuning;
    }
}
