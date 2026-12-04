using Allegiance.Core.Collision;

namespace Allegiance.Core.Sim;

/// <summary>Pod routing from actual paired alephs. Native seeds FindPath with
/// mouths ordered by distance to the ship, then expands the frontier
/// (Igc/common.cpp:917-1008). With a destination position, minimize actual flight
/// distance including intermediate crossings and the exit-to-station leg. This
/// is a port routing improvement; native only sorts the initial mouths.
/// No oxygen or transit rule changes.</summary>
public static class PodReturnNavigation
{
    /// <summary>Caller-owned scratch for repeated presentation queries. No route
    /// or tie rule changes; ordinary simulation callers retain the original API.</summary>
    public sealed class Workspace
    {
        internal readonly Dictionary<short, List<short>> Incoming = new();
        internal readonly Dictionary<short, int> Hops = new();
        internal readonly Queue<short> Queue = new();
        internal readonly Dictionary<short, float> Costs = new();
        internal readonly Dictionary<short, DataWarpIGC> First = new();
        internal readonly PriorityQueue<short, float> Frontier = new();
        private readonly Stack<List<short>> _sources = new();
        internal void Reset()
        {
            foreach (var list in Incoming.Values) { list.Clear(); _sources.Push(list); }
            Incoming.Clear(); Hops.Clear(); Queue.Clear(); Costs.Clear(); First.Clear(); Frontier.Clear();
        }
        internal List<short> Sources() => _sources.TryPop(out var list) ? list : new();
    }

    public static DataWarpIGC? NextWarp(IReadOnlyDictionary<short, DataWarpIGC> warps,
        short current, short home, Vector3 position, Vector3? homePosition = null)
        => NextWarpCore(warps, current, home, position, homePosition, null);

    public static DataWarpIGC? NextWarp(IReadOnlyDictionary<short, DataWarpIGC> warps,
        short current, short home, Vector3 position, Vector3? homePosition, Workspace workspace)
        => NextWarpCore(warps, current, home, position, homePosition, workspace);

    private static DataWarpIGC? NextWarpCore(IReadOnlyDictionary<short, DataWarpIGC> warps,
        short current, short home, Vector3 position, Vector3? homePosition, Workspace? workspace)
    {
        if (current == home) return null;
        workspace?.Reset();
        var incoming = workspace?.Incoming ?? new Dictionary<short, List<short>>();
        foreach (var w in new WarpValues(warps))
        {
            if (!warps.TryGetValue(w.DestinationId, out var exit)) continue;
            if (!incoming.TryGetValue(exit.ClusterId, out var list)) incoming[exit.ClusterId] = list = workspace?.Sources() ?? [];
            list.Add(w.ClusterId);
        }
        var hops = workspace?.Hops ?? new Dictionary<short, int>();
        hops[home] = 0;
        var queue = workspace?.Queue ?? new Queue<short>(); queue.Enqueue(home);
        while (queue.TryDequeue(out var sector))
            if (incoming.TryGetValue(sector, out var sources))
                foreach (var source in sources)
                    if (hops.TryAdd(source, hops[sector] + 1)) queue.Enqueue(source);
        if (homePosition is { } destination)
        {
            // Dijkstra over arrival mouths, not sector centers. Transit itself
            // has no travel distance (FedSrv/fsship.cpp:126-134 relocates the
            // ship). Cooldown is enforced by the existing server gate, not here.
            var costs = workspace?.Costs ?? new Dictionary<short, float>();
            var first = workspace?.First ?? new Dictionary<short, DataWarpIGC>();
            var frontier = workspace?.Frontier ?? new PriorityQueue<short, float>();
            foreach (var mouth in new WarpValues(warps))
                if (mouth.ClusterId == current && warps.TryGetValue(mouth.DestinationId, out var exit)
                    && hops.ContainsKey(exit.ClusterId))
                {
                    var p = new Vector3(mouth.Position[0], mouth.Position[1], mouth.Position[2]);
                    float cost = (p - position).Length();
                    if (!costs.TryGetValue(exit.WarpId, out float prior) || cost < prior)
                    { costs[exit.WarpId] = cost; first[exit.WarpId] = mouth; frontier.Enqueue(exit.WarpId, cost); }
                }
            DataWarpIGC? answer = null;
            float bestCost = float.PositiveInfinity;
            while (frontier.TryDequeue(out short id, out float cost))
            {
                if (cost != costs[id] || cost >= bestCost) continue;
                var exit = warps[id];
                var p = new Vector3(exit.Position[0], exit.Position[1], exit.Position[2]);
                if (exit.ClusterId == home)
                {
                    float total = cost + (p - destination).Length();
                    if (total < bestCost) { bestCost = total; answer = first[id]; }
                    continue;
                }
                foreach (var mouth in new WarpValues(warps))
                    if (mouth.ClusterId == exit.ClusterId && mouth.WarpId != id
                        && warps.TryGetValue(mouth.DestinationId, out var next) && hops.ContainsKey(next.ClusterId))
                    {
                        var q = new Vector3(mouth.Position[0], mouth.Position[1], mouth.Position[2]);
                        float total = cost + (q - p).Length();
                        if (!costs.TryGetValue(next.WarpId, out float prior) || total < prior)
                        {
                            costs[next.WarpId] = total; first[next.WarpId] = first[id];
                            frontier.Enqueue(next.WarpId, total);
                        }
                    }
            }
            return answer;
        }
        DataWarpIGC? best = null;
        int bestHops = int.MaxValue;
        float bestDistance = float.MaxValue;
        foreach (var w in new WarpValues(warps))
        {
            if (w.ClusterId != current || !warps.TryGetValue(w.DestinationId, out var exit)
                || !hops.TryGetValue(exit.ClusterId, out int remaining)) continue;
            var p = new Vector3(w.Position[0], w.Position[1], w.Position[2]);
            float distance = (p - position).Length();
            if (remaining < bestHops || (remaining == bestHops && (distance < bestDistance
                || (distance == bestDistance && w.WarpId < best!.Value.WarpId))))
            { best = w; bestHops = remaining; bestDistance = distance; }
        }
        return best;
    }
    // The production client owns a Dictionary; avoid boxing its value enumerator
    // while retaining the original IReadOnlyDictionary contract for other callers.
    private readonly struct WarpValues(IReadOnlyDictionary<short, DataWarpIGC> source)
    {
        public Enumerator GetEnumerator() => new(source);
        public struct Enumerator : IDisposable
        {
            private Dictionary<short, DataWarpIGC>.ValueCollection.Enumerator _dictionary;
            private readonly IEnumerator<DataWarpIGC>? _other;
            public Enumerator(IReadOnlyDictionary<short, DataWarpIGC> source)
            {
                if (source is Dictionary<short, DataWarpIGC> dictionary)
                { _dictionary=dictionary.Values.GetEnumerator(); _other=null; }
                else { _dictionary=default; _other=source.Values.GetEnumerator(); }
            }
            public DataWarpIGC Current => _other is null ? _dictionary.Current : _other.Current;
            public bool MoveNext() => _other is null ? _dictionary.MoveNext() : _other.MoveNext();
            public void Dispose() { if (_other is null) _dictionary.Dispose(); else _other.Dispose(); }
        }
    }

}
