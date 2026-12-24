using System.Collections.Concurrent;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// TF9 — the small skies of the shipped sectors, computed once and shared between the sky tests.
/// HullLightTests (SK2) reads <see cref="Sky"/> for the sky's light; SunTests (SU1) reads the same object
/// for its faces. One sector's sky is the same computation for both, so it is done once, on up to
/// <see cref="Workers"/> threads; <c>ProceduralSky.Create</c> promises the result does not depend on the
/// thread count (src/Allegiance.ClientCore.Game/Rendering/Sky/ProceduralSky.cs:47).
/// </summary>
internal static class ShippedSkyCache
{
    /// <summary>The maps the two tests check, in order.</summary>
    public static readonly string[] Shipped = ["m2xspiderw", "XXV_simple", "training_1", "training_3", "training_5", "training_6", "training_nan"];

    /// <summary>The tests' small sky: 64 pixels a side, as both tests used before TF9.</summary>
    public const int Size = 64;

    /// <summary>Cores the sky rows may run on: the cores that are there, at most 4.</summary>
    private static readonly int Workers = Math.Clamp(Environment.ProcessorCount, 1, 4);

    private static readonly ConcurrentDictionary<string, IReadOnlyList<DataClusterIGC>> Maps = new();
    private static readonly ConcurrentDictionary<(string Map, short Id), Lazy<ProceduralSky>> Skies = new();
    private static readonly Lazy<IReadOnlyList<(string Map, DataClusterIGC Cluster)>> AllLazy = new(AllSectors);
    private static readonly Lazy<IReadOnlyList<(string Map, DataClusterIGC Cluster)>> QuickLazy = new(QuickSectors);

    /// <summary>The clusters of one shipped map, parsed once for every test that asks.</summary>
    public static IReadOnlyList<DataClusterIGC> Sectors(string map) => Maps.GetOrAdd(map, m =>
    {
        Require.Artwork();
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        return [.. MissionMap.Load(IgcReader.ParseFile(Path.Combine(art, m + ".igc"))).Clusters];
    });

    /// <summary>Every shipped sector, in map order then cluster order.</summary>
    public static IReadOnlyList<(string Map, DataClusterIGC Cluster)> All => AllLazy.Value;

    /// <summary>The sector's small sky, computed on first ask and kept for the next asker.</summary>
    public static ProceduralSky Sky(string map, DataClusterIGC cluster) => Skies
        .GetOrAdd((map, cluster.ClusterId), _ => new Lazy<ProceduralSky>(() => ProceduralSky.Create(SectorLook.From(cluster), Size, Workers)!)).Value;

    /// <summary>
    /// The fast tier's quick set (TF9): every sky family — the three kinds of cloud — plus, per family,
    /// the brightest and the darkest sector by cloud light (colour luminance times brightness), and any
    /// sector whose map gives no usable sun direction. At most a handful of the 38; the full sweep of all
    /// 38 lives in the Live tier.
    /// </summary>
    public static IReadOnlyList<(string Map, DataClusterIGC Cluster)> Quick => QuickLazy.Value;

    private static IReadOnlyList<(string Map, DataClusterIGC Cluster)> AllSectors()
        => Shipped.SelectMany(map => Sectors(map).Select(cluster => (Map: map, Cluster: cluster))).ToArray();

    private static float Light((string Map, DataClusterIGC Cluster) s)
    {
        var look = SectorLook.From(s.Cluster);
        return SkyMath.Luminance(look.CloudColour) * look.Brightness;
    }

    private static IReadOnlyList<(string Map, DataClusterIGC Cluster)> QuickSectors()
    {
        var all = All;
        var chosen = new List<(string Map, DataClusterIGC Cluster)>();
        foreach (SkyFamily family in Enum.GetValues<SkyFamily>())
        {
            var ofFamily = all.Where(s => SectorLook.From(s.Cluster).Family == family).ToArray();
            if (ofFamily.Length == 0) continue;
            chosen.Add(ofFamily.MaxBy(Light));
            chosen.Add(ofFamily.MinBy(Light));
        }
        // A sector the map leaves without a sun is its own extreme.
        chosen.AddRange(all.Where(s => !SectorLook.From(s.Cluster).HasSun));
        return [.. chosen.DistinctBy(s => (s.Map, s.Cluster.ClusterId)).OrderBy(s => s.Map, StringComparer.Ordinal).ThenBy(s => s.Cluster.ClusterId)];
    }
}
