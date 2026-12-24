using Allegiance.Core;

namespace Allegiance.TestInfra;

/// <summary>
/// The artwork folder under a name of its own, so that a server booted with it reads a private copy of the
/// static core. <c>StaticCoreCache.Shared</c> keeps one core per path
/// (<see cref="Allegiance.Core.Model.StaticCoreCache"/>), so every server started with the plain artwork path
/// gets the same instance; a test that puts its own hull, part or station types into that core changes what
/// every later test in the same process sees. Use this as a <c>ServerConfig.ArtPath</c> in any test that
/// writes into a core: the extra <c>.</c> segments name the same folder, so the files are the same and the
/// cache entry is not.
/// </summary>
public static class OwnCoreArtRoot
{
    private static int _cores;

    public static string Path() =>
        ExternalPaths.Resolve(ExternalResourceKind.Artwork) + string.Concat(Enumerable.Repeat("/.", Interlocked.Increment(ref _cores)));
}
