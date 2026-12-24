using System.IO;
using Allegiance.Core.Content;

namespace Allegiance.ClientCore.MonoGame.Assets;

/// <summary>P1191 — the files of the installed crystal pack, as a layer. It serves only what the manifest lists, and
/// only bytes that match it.</summary>
public sealed class ExpansionPackAssetSource(ExpansionPack pack) : IAssetSource, IAssetNameResolver
{
    public bool Exists(string relativePath) => pack.NameOf(relativePath) is not null;

    public string? ResolveName(string relativePath) => pack.NameOf(relativePath);

    public Stream OpenRead(string relativePath) => new MemoryStream(pack.Read(relativePath), writable: false);

    public IEnumerable<string> Enumerate(string directoryRelativePath) =>
        directoryRelativePath is "." or "" ? pack.Names : [];
}
