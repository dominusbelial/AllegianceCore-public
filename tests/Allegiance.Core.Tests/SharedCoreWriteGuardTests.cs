using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

/// <summary>
/// TF16 — a guard against tests that write into the core every server in this process shares. The cache keeps one
/// core per path (<see cref="StaticCoreCache.Shared"/>), so a test that casts <c>Mission.Core.HullTypes</c> (or
/// PartTypes / StationTypes / MissileTypes) to a dictionary and puts its own type in changes what every later test
/// sees, even though those tests load the same file. This one boots the stock core through the shared cache — the
/// same instance any earlier test saw — and compares it, field by field, with a fresh parse of the same file. Equal
/// means nothing wrote into it; a difference names the leftover type.
/// </summary>
public sealed class SharedCoreWriteGuardTests
{
    /// <summary>Every table a test can reach with a cast, plus the constants it can edit in place.</summary>
    private static object Semantics(StaticCore c) => new
    {
        c.Constants, c.ProjectileTypes, c.MissileTypes, c.MineTypes, c.ProbeTypes, c.ChaffTypes,
        c.HullTypes, c.PartTypes, c.Launchers, c.StationTypes, c.Developments, c.DroneTypes,
        c.Civilizations, c.TreasureSets,
    };

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void The_shared_stock_core_holds_only_the_types_the_file_has()
    {
        Require.Artwork();
        string path = Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), "PCore001.igc");
        using var shared = StaticCoreCache.Shared.Load(path, path);
        var fresh = StaticCore.Load(IgcReader.ParseFile(path));
        Assert.Equivalent(Semantics(fresh), Semantics(shared.Core), strict: true);
    }

    /// <summary>The comparison above is what makes the guard work: a type put into a core is visible to it.</summary>
    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void A_type_put_into_a_core_is_visible_to_the_guard()
    {
        Require.Artwork();
        string path = Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), "PCore001.igc");
        var file = StaticCore.Load(IgcReader.ParseFile(path));
        var edited = StaticCore.Load(IgcReader.ParseFile(path));
        ((Dictionary<short, DataHullTypeIGC>)edited.HullTypes)[4242] = file.HullTypes.Values.First() with { HullId = 4242 };
        Assert.ThrowsAny<Exception>(() => Assert.Equivalent(Semantics(file), Semantics(edited), strict: true));
    }
}
