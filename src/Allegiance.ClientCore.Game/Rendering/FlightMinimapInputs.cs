using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P1124: the desktop's collapsed-map inputs, captured under the session gate
/// by either head. Collections belong to this frame owner and are reused.
/// Native: sectormap.cpp:11-50 (owners), 729-740 (flash), 1043-1082 (warnings),
/// 1095 (chat cluster); clintlib.h:998-1009 (viewed/own chat cluster).
/// </summary>
public sealed class FlightMinimapInputs
{
    public List<StarmapLayout.ClusterSite> Sites { get; } = [];
    public IReadOnlyList<ClusterInfo.WarpEdge> Edges { get; private set; } = [];
    public Dictionary<short, short> Warnings { get; } = [];
    public HashSet<short> Highlights { get; } = [];
    public Dictionary<short, SectorMapQueries.ClusterOwners> Owners { get; } = [];
    public Dictionary<short, Color> SideColors { get; } = [];
    public Dictionary<short, int> KnownEnemySectors { get; } = [];
    public short? Current { get; private set; }
    public short? ChatCluster { get; private set; }
    public bool FlashOn { get; private set; }
    public Func<short, short> WarningFor { get; }
    public Func<short, Color?> ColorFor { get; }
    /// <summary>SM1 — ships per team, ripcord targets, orders and build sites.</summary>
    public SectorMapMarks Marks { get; } = new();
    private readonly List<(short SideId, short StationTypeId)> _stations = [];
    private readonly Dictionary<short, int> _ownerCounts = [];
    private readonly Dictionary<short, Color> _stationColors = [];
    private readonly Func<short, bool> _isPedestal;
    private ShopCatalog? _catalog;

    public FlightMinimapInputs()
    {
        WarningFor = id => Warnings.GetValueOrDefault(id);
        ColorFor = id => SideColors.TryGetValue(id, out var c) ? c : null;
        _isPedestal = id => _catalog?.StationTypes is { } types && types.TryGetValue(id, out var t)
            && t.HasCapability(DataStationTypeIGC.SabmPedestal);
    }

    public void Capture(ClientWorld world, ShopCatalog? catalog, short? renderShipId, long milliseconds,
        in SectorMapContext context = default)
    {
        Marks.Update(world, catalog?.Core, context, milliseconds);
        _catalog = catalog;
        FlashOn = ((milliseconds / 400) & 1) == 0;
        Sites.Clear(); Warnings.Clear(); Highlights.Clear(); Owners.Clear(); SideColors.Clear();
        KnownEnemySectors.Clear(); _stationColors.Clear();
        Edges = []; Current = ChatCluster = null;
        if (world.HighlightedClusters is HashSet<short> highlighted)
        {
            foreach (short cluster in highlighted) Highlights.Add(cluster);
        }
        else Highlights.UnionWith(world.HighlightedClusters);
        if (world.Graph is not { } graph) return;
        Edges = graph.Warps;
        for (int ci = 0; ci < graph.Clusters.Count; ci++)
        {
            var cluster = graph.Clusters[ci];
            if (world.Clusters.TryGetValue(cluster.Id, out var data))
                Sites.Add(new(cluster.Id, data.Name, data.ScreenX, data.ScreenY));
            Warnings[cluster.Id] = world.ClusterWarningFor(cluster.Id);
        }
        if (renderShipId is { } id && world.Ships.TryGetValue(id, out var own)) Current = own.SectorId;
        ChatCluster = world.ViewedClusterId ?? Current;
        foreach (var ship in new HudWorldValues<ShipEntity>(world.Ships))
        {
            if (world.MySideId is not { } side || !ship.HasRealIdentity || ship.SideId == side
                || !ship.Seen || ship.SectorId == 0) continue;
            KnownEnemySectors[ship.SectorId] = KnownEnemySectors.GetValueOrDefault(ship.SectorId) + 1;
        }
        foreach (var station in new HudWorldValues<DataStationIGC>(world.Stations))
            if (!_stationColors.ContainsKey(station.SideId)
                && world.TryGetSideColor(station.SideId, out var r, out var g, out var b))
                _stationColors[station.SideId] = new(r, g, b);
        for (int ci = 0; ci < graph.Clusters.Count; ci++)
        {
            var cluster = graph.Clusters[ci];
            _stations.Clear();
            foreach (var station in new HudWorldValues<DataStationIGC>(world.Stations))
                if (station.ClusterId == cluster.Id) _stations.Add((station.SideId, station.StationTypeId));
            if (SectorMapQueries.GetClusterOwners(_stations, _isPedestal, _ownerCounts) is not { } owners) continue;
            Owners[cluster.Id] = owners;
            RememberColor(owners.Owner);
            if (owners.Secondary is { } secondary) RememberColor(secondary);
        }
    }

    private void RememberColor(short side)
    {
        if (_stationColors.TryGetValue(side, out var color)) SideColors[side] = color;
    }
}
