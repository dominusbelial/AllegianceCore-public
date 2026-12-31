using System.Numerics;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Retains measured geometry until topology, names, viewport or the
/// current sector/binding changes. Warnings/owners/flash remain live draw inputs.</summary>
public sealed class MinimapLayoutCache
{
    private readonly List<StarmapLayout.ClusterSite> _sites = [];
    private readonly List<ClusterInfo.WarpEdge> _edges = [];
    private MinimapLayout? _layout;
    private (short? Current, float Width, float Height, string Key, bool Classic, bool Native) _key;
    private Func<string, Vector2>? _measure;

    public MinimapLayout Get(IReadOnlyList<StarmapLayout.ClusterSite> sites,
        IReadOnlyList<ClusterInfo.WarpEdge> edges, short? current, float width, float height,
        Func<string, Vector2> measure, string expandKey = "TAB")
    {
        var key = (current, width, height, expandKey, HudInk.Classic, HudInk.NativePlaces);   // CH1 — another font, another place
        if (_layout is not null && _key == key && ReferenceEquals(measure, _measure)
            && Same(_sites, sites) && Same(_edges, edges)) return _layout;
        _key = key; _measure = measure;
        _sites.Clear(); for (int i = 0; i < sites.Count; i++) _sites.Add(sites[i]);
        _edges.Clear(); for (int i = 0; i < edges.Count; i++) _edges.Add(edges[i]);
        return _layout = MinimapLayout.Build(sites, edges, current, width, height, measure, expandKey);
    }

    private static bool Same<T>(List<T> previous, IReadOnlyList<T> current)
    {
        if (previous.Count != current.Count) return false;
        for (int i = 0; i < previous.Count; i++)
            if (!EqualityComparer<T>.Default.Equals(previous[i], current[i])) return false;
        return true;
    }
}
