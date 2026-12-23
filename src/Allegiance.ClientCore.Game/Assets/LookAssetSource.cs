using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Allegiance.ClientCore.MonoGame.Assets;

/// <summary>MA-019 — which art a ship is drawn with.</summary>
public enum ShipLook : byte
{
    Classic = 0,
    Remodelled = 1,
}

/// <summary>
/// MA-019 — the art of a second look, over the classic art. The look may replace models and textures
/// ONLY. Every other file, above all collision hulls (<c>.cvh</c>) and cores (<c>.igc</c>), is always
/// the classic one, even when the look's folder contains a file of that name: the client reads muzzle
/// and docking positions from the <c>.cvh</c>, and the server reads its own copy. The list says what is
/// allowed, not what is refused, so an unknown kind of file is refused too.
/// Native has the same split: a mod folder can replace a model (<c>WinTrek/WinTrek.cpp:2755-2784</c>), but
/// a <c>.cvh</c> is only ever read from the main art folder (<c>_Utility/HitTest.cpp:671</c>,
/// <c>_Utility/Utility.cpp:105-128</c>).
/// </summary>
public sealed class LookAssetSource : IAssetSource, IAssetNameResolver, IAssetContentRevision
{
    /// <summary><c>.mdl</c> is a model or a texture; a text texture imports one of the images
    /// (<see cref="Rendering.NativeStationTexture.ImportedImagePath"/>).</summary>
    private static readonly string[] Replaceable = [".mdl", ".png", ".bmp", ".jpg", ".jpeg", ".tga"];

    private readonly IAssetSource _look, _classic;

    public LookAssetSource(IAssetSource look, IAssetSource classic, Action<string>? log = null)
    {
        _look = look;
        _classic = classic;
        int refused = look.Enumerate(".").Count(IsPositionOrCoreData);
        if (refused > 0)
            (log ?? Console.WriteLine)($"[look] {refused} collision or core file(s) in the remodel pack are ignored: a look replaces models and textures only");
    }

    /// <summary>Whether a look may replace this kind of file at all.</summary>
    public static bool MayReplace(string relativePath)
        => Replaceable.Contains(Path.GetExtension(relativePath), StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether the look itself has this file, so it does not come from the classic art.</summary>
    public bool Provides(string relativePath) => MayReplace(relativePath) && _look.Exists(relativePath);

    public bool Exists(string relativePath) => Provides(relativePath) || _classic.Exists(relativePath);

    public Stream OpenRead(string relativePath) => SourceOf(relativePath).OpenRead(relativePath);

    public string? ResolveName(string relativePath) => SourceOf(relativePath) is IAssetNameResolver names
        ? names.ResolveName(relativePath) : Exists(relativePath) ? relativePath : null;

    public IEnumerable<string> Enumerate(string directoryRelativePath)
        => _look.Enumerate(directoryRelativePath).Where(MayReplace)
            .Concat(_classic.Enumerate(directoryRelativePath)).Distinct(StringComparer.Ordinal);

    /// <summary>Classic art may still be arriving (a downloaded pack); misses are then retried.</summary>
    public long ContentRevision => (_classic as IAssetContentRevision)?.ContentRevision ?? 0;

    private IAssetSource SourceOf(string relativePath) => Provides(relativePath) ? _look : _classic;

    private static bool IsPositionOrCoreData(string path)
        => path.EndsWith(".cvh", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".igc", StringComparison.OrdinalIgnoreCase);
}
