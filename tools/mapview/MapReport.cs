using Allegiance.Core;
using Allegiance.Core.Model;

namespace Allegiance.Tools.MapView;

/// <summary>Something that looks wrong. A warning, not a verdict. <paramref name="Sector"/> is the sector number, when there is one.</summary>
public sealed record MapWarning(string Kind, string Text, short? Sector = null);

/// <summary>Two sectors joined by warps. One way when no warp leads back.</summary>
public sealed record MapLink(short From, short To, bool BothWays);

public sealed record MapBase(DataStationIGC Data, string TypeName, float? Radius, bool IsStart);

public sealed record MapSector(DataClusterIGC Data, string Name, IReadOnlyList<MapBase> Bases,
    IReadOnlyList<DataWarpIGC> Warps, IReadOnlyList<DataAsteroidIGC> Asteroids)
{
    public short Id => Data.ClusterId;
}

public sealed record MapSide(short Id, int Bases, int StartBases);

/// <summary>
/// MA-052: what is in a map file. The file is read by the game's own loader (<see cref="IgcReader"/>, <see cref="MissionMap"/>);
/// this only groups and checks what the loader returns. Base sizes and abilities are not in a map, they come from the core.
/// </summary>
public sealed class MapReport
{
    /// <summary>Native default, missionigc.cpp:2686.</summary>
    private const float DefaultSectorRadius = 5000f;
    /// <summary>Native moves the warps of a file map through arrays of ten (missionigc.cpp:3927-3929).</summary>
    public const int MaxWarpsPerSector = 10;

    /// <summary>Order in which kinds are listed. The first four names are native's (asteroidigc.cpp:126-137).</summary>
    public static readonly string[] Kinds = ["Helium 3", "Uranium", "Silicon", "Carbonaceous", "Plain, a base fits", "Plain, no use"];

    public required string FileName { get; init; }
    /// <summary>File name of the core the base sizes come from, or null.</summary>
    public string? CoreName { get; private init; }
    public required MissionMap Map { get; init; }
    public float SectorRadius { get; private init; } = DefaultSectorRadius;
    public IReadOnlyList<MapSector> Sectors { get; private set; } = [];
    public IReadOnlyList<MapLink> Links { get; private set; } = [];
    public IReadOnlyList<MapSide> Sides { get; private set; } = [];
    public IReadOnlyList<MapWarning> Warnings => _warnings;
    /// <summary>Sectors the file leaves without asteroids. The server puts random ones there when a game starts
    /// (Mission.PopulateFileMap; missionigc.cpp:4048-4051, common.cpp:3020).</summary>
    public int SectorsFilledByServer => Sectors.Count(s => s.Asteroids.Count == 0);

    private readonly List<MapWarning> _warnings = [];
    private readonly Dictionary<short, short> _warpSector = [];

    public static MapReport Build(string fileName, MissionMap map, int bytesLeftOver = 0, StaticCore? core = null, string? coreName = null, int? teams = null)
    {
        var fc = core?.Constants.FloatConstants;
        var report = new MapReport
        {
            FileName = fileName, Map = map, CoreName = core is null ? null : coreName,
            SectorRadius = fc is { Length: > 1 } && float.IsFinite(fc[1]) && fc[1] > 0 ? fc[1] : DefaultSectorRadius,
        };
        report.Fill(core, teams, bytesLeftOver);
        return report;
    }

    public static string KindOf(DataAsteroidIGC a)
    {
        // The special bits decide which base fits (igc.h:761-766); helium decides what a miner takes.
        if (a.HasCapability(DataAsteroidIGC.AabmMineHe3 | DataAsteroidIGC.AabmMineLotsHe3)) return Kinds[0];
        for (int i = 0; i < 3; i++)
            if (a.HasCapability((short)(DataAsteroidIGC.AabmSpecial << i))) return Kinds[1 + i];
        return a.HasCapability(DataAsteroidIGC.AabmBuildable) ? Kinds[4] : Kinds[5];
    }

    public static IEnumerable<(string Kind, int Count)> CountKinds(IEnumerable<DataAsteroidIGC> asteroids)
    {
        var counts = asteroids.CountBy(KindOf).ToDictionary();
        return Kinds.Where(counts.ContainsKey).Select(k => (k, counts[k]));
    }

    /// <summary>Sector a warp leads to, found the way the game finds it (Mission.Assemble): a warp number, else a sector number.</summary>
    public short? Destination(DataWarpIGC warp) => _warpSector.TryGetValue(warp.DestinationId, out short sector) ? sector
        : Sectors.Any(s => s.Id == warp.DestinationId) ? warp.DestinationId : null;

    public string SectorName(short id) => Sectors.FirstOrDefault(s => s.Id == id)?.Name ?? $"sector {id}";

    public static bool HasPlace(float[] p) => p.All(float.IsFinite);

    private void Warn(string kind, string text, short? sector = null) => _warnings.Add(new(kind, text, sector));

    private void Fill(StaticCore? core, int? teams, int bytesLeftOver)
    {
        var bases = Map.Stations.ToLookup(s => s.ClusterId, s =>
            core is null ? new MapBase(s, $"type {s.StationTypeId}", null, true)
            : core.StationTypes.TryGetValue(s.StationTypeId, out var t)
                // Players start and come back at a base with this ability (fsmission.cpp:1441, 2052).
                ? new MapBase(s, MapText.Clean(t.Name), t.Radius, t.HasCapability(DataStationTypeIGC.SabmRestart))
                : new MapBase(s, $"type {s.StationTypeId}", null, false));
        var warps = Map.Warps.ToLookup(w => w.ClusterId);
        var asteroids = Map.Asteroids.ToLookup(a => a.ClusterId);
        // The server refuses a map that uses a sector number twice. Draw the first one and say so.
        Sectors = Map.Clusters.DistinctBy(c => c.ClusterId).Select(c => new MapSector(c,
            MapText.Clean(c.Name) is { Length: > 0 } name ? name : $"sector {c.ClusterId}",
            bases[c.ClusterId].ToList(), warps[c.ClusterId].ToList(), asteroids[c.ClusterId].ToList())).ToList();
        foreach (var w in Sectors.SelectMany(s => s.Warps)) _warpSector[w.WarpId] = w.ClusterId;

        CheckFile(bytesLeftOver);
        FindLinks();
        FindSides(core, teams);
        CheckReach();
        foreach (var s in Sectors) CheckSector(s);
    }

    private void CheckFile(int bytesLeftOver)
    {
        if (bytesLeftOver > 0)
            Warn("damaged-file", $"The last {MapText.Count(bytesLeftOver, "byte")} of the file cannot be read. The game ignores them, but the file may be damaged.");
        foreach (var g in Map.Clusters.GroupBy(c => c.ClusterId).Where(g => g.Count() > 1))
            Warn("same-sector-number", $"{g.Count()} sectors have the number {g.Key} ({string.Join(", ", g.Select(c => MapText.Clean(c.Name)))}). The server refuses this map.", g.Key);
        var known = Sectors.Select(s => s.Id).ToHashSet();
        Missing("base", Map.Stations.Select(s => (s.Name, s.StationId, s.ClusterId)));
        Missing("warp", Map.Warps.Select(w => (w.Name, w.WarpId, w.ClusterId)));
        Missing("asteroid", Map.Asteroids.Select(a => (a.Name, a.AsteroidId, a.ClusterId)));

        void Missing(string what, IEnumerable<(string Name, short Id, short Sector)> things)
        {
            foreach (var t in things.Where(t => !known.Contains(t.Sector)))
                Warn("missing-sector", $"The {what} {Label(t.Name, t.Id)} is in sector {t.Sector}, which does not exist. The server refuses this map.");
        }
    }

    private static string Label(string name, short id) => MapText.Clean(name) is { Length: > 0 } n ? $"\"{n}\" (number {id})" : $"number {id}";

    private void FindLinks()
    {
        var ways = new List<(short From, short To)>();
        foreach (var s in Sectors)
            foreach (var w in s.Warps)
                if (Destination(w) is { } to) { if (!ways.Contains((s.Id, to))) ways.Add((s.Id, to)); }
                else Warn("warp-to-nowhere", $"A warp in {s.Name} (number {w.WarpId}) leads to number {w.DestinationId}, which does not exist.", s.Id);
        var links = new List<MapLink>();
        foreach (var (from, to) in ways.Where(w => w.From != w.To))
            if (!links.Any(l => l.From == to && l.To == from)) links.Add(new(from, to, ways.Contains((to, from))));
        Links = links;
    }

    private void FindSides(StaticCore? core, int? teams)
    {
        // A map file does not say how many teams it is for. Without --teams, the highest side with a base decides.
        int n = Math.Max(teams ?? 0, Map.Stations.Select(s => s.SideId + 1).DefaultIfEmpty(0).Max());
        Sides = Enumerable.Range(0, n).Select(i =>
        {
            var own = Sectors.SelectMany(s => s.Bases).Where(b => b.Data.SideId == i).ToList();
            return new MapSide((short)i, own.Count, own.Count(b => b.IsStart));
        }).ToList();
        if (n == 0) Warn("no-start-base", "The map has no bases, so no side has a place to start.");
        foreach (var side in Sides.Where(s => s.StartBases == 0))
            Warn("no-start-base", side.Bases == 0 ? $"Side {side.Id + 1} has no base, so it has no place to start."
                : $"Side {side.Id + 1} has {MapText.Count(side.Bases, "base")}, but players cannot start at {(side.Bases == 1 ? "it" : "any of them")}.");
        if (core is not null)
            foreach (var s in Sectors)
                foreach (var b in s.Bases.Where(b => !core.StationTypes.ContainsKey(b.Data.StationTypeId)))
                    Warn("unknown-base-type", $"The base {Label(b.Data.Name, b.Data.StationId)} in {s.Name} has type {b.Data.StationTypeId}, which is not in {CoreName}.", s.Id);
    }

    private void CheckReach()
    {
        var starts = Sectors.Where(s => s.Bases.Any(b => b.IsStart)).Select(s => s.Id).ToList();
        if (starts.Count == 0) starts = Sectors.Where(s => s.Bases.Count > 0).Select(s => s.Id).ToList();
        bool fromBase = starts.Count > 0;
        if (!fromBase) starts = Sectors.Take(1).Select(s => s.Id).ToList();
        var reached = Reach(starts);
        foreach (var s in Sectors.Where(s => !reached.Contains(s.Id)))
            Warn("unreachable-sector", $"Nobody can reach {s.Name}: no chain of warps leads there from {(fromBase ? "any base" : SectorName(starts[0]))}.", s.Id);
        foreach (var a in Sides.Where(x => x.Bases > 0))
        {
            var from = Reach(SectorsOf(a));
            foreach (var b in Sides.Where(x => x.Bases > 0 && x.Id != a.Id))
                if (!SectorsOf(b).Any(from.Contains))
                    Warn("sides-cut-off", $"Side {a.Id + 1} cannot fly to any base of side {b.Id + 1}: no chain of warps leads there.");
        }

        List<short> SectorsOf(MapSide side) => Sectors.Where(s => s.Bases.Any(b => b.Data.SideId == side.Id)).Select(s => s.Id).ToList();
    }

    private HashSet<short> Reach(IEnumerable<short> starts)
    {
        var next = Links.SelectMany(l => l.BothWays ? [(l.From, l.To), (l.To, l.From)] : new[] { (l.From, l.To) }).ToLookup(x => x.Item1, x => x.Item2);
        var reached = new HashSet<short>(starts);
        var todo = new Queue<short>(reached);
        while (todo.TryDequeue(out short at))
            foreach (short to in next[at]) if (reached.Add(to)) todo.Enqueue(to);
        return reached;
    }

    private void CheckSector(MapSector s)
    {
        if (s.Warps.Count > MaxWarpsPerSector)
            Warn("too-many-warps", $"{s.Name} has {s.Warps.Count} warps. The original game has room for {MaxWarpsPerSector} in a sector.", s.Id);

        var things = s.Bases.Select(b => (Name: $"the base {Label(b.Data.Name, b.Data.StationId)}", b.Data.Position, Radius: b.Radius ?? 0))
            .Concat(s.Warps.Select(w => (Name: $"the warp to {(Destination(w) is { } to ? SectorName(to) : "nowhere")} (number {w.WarpId})", w.Position, Radius: (float)Math.Max((short)0, w.Radius)))).ToList();
        foreach (var name in things.Where(t => !HasPlace(t.Position)).Select(t => t.Name)
                     .Concat(s.Asteroids.Where(a => !HasPlace(a.Position)).Select(a => $"the asteroid {Label(a.Name, a.AsteroidId)}")))
            Warn("no-position", $"In {s.Name}, {name} has a position that is not a number. It is not drawn.", s.Id);

        things.RemoveAll(t => !HasPlace(t.Position));
        for (int i = 0; i < things.Count; i++)
            for (int j = i + 1; j < things.Count; j++)
            {
                var (a, b) = (things[i], things[j]);
                double d = Math.Sqrt(a.Position.Zip(b.Position, (x, y) => ((double)x - y) * ((double)x - y)).Sum());
                if (d == 0) Warn("inside-each-other", $"In {s.Name}, {a.Name} and {b.Name} are at the same place.", s.Id);
                else if (d < a.Radius + b.Radius)
                    Warn("inside-each-other", $"In {s.Name}, {a.Name} and {b.Name} are inside each other: {d:0} apart, but they need {a.Radius + b.Radius:0}.", s.Id);
            }
    }
}

public static class MapText
{
    /// <summary>Names come from a file anyone can make: no control characters on a terminal or in a page.</summary>
    public static string Clean(string s) => new string(s.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
    public static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";
}
