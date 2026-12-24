using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Content;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.Server;

/// <summary>MA-045 — the ruleset <c>modern-1</c>: engines and guns are damaged by where a shot lands
/// (<c>docs/PART_DAMAGE_RULES.md</c>). The simulation keeps the state (<see cref="Ship.PartDamage"/>); this reads the ship
/// models at boot and tells each crew about its own ship.</summary>
public sealed partial class Server
{
    private Dictionary<short, HullPartPoints>? _hullParts;   // null: no game here uses the rules
    private readonly record struct PartDamageSent(short Ship, int EngineStep, int OfflineMount);
    private readonly Dictionary<ConnectionId, PartDamageSent> _partDamageSent = new();

    private static bool HasPartDamage(GameConfig game) => game.Ruleset == KnownRulesets.PartDamage.ToString();

    private void ResolvePartDamage(StaticCore core)
    {
        _hullParts = null;
        _partDamageSent.Clear();
        if (!_config.Games.Any(HasPartDamage)) return;
        var shapes = new Dictionary<string, (CvhFile? Collision, Vector3[]? Engines)>(StringComparer.Ordinal);
        _hullParts = [];
        var without = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var hull in core.HullTypes.Values)
        {
            if (!shapes.TryGetValue(hull.ModelName, out var shape))
                shapes[hull.ModelName] = shape = (LoadHull(hull.ModelName), LoadEngineFrames(hull.ModelName));
            if (HullPartPoints.Create(hull, shape.Collision, shape.Engines, out string? problem) is { } points) _hullParts[hull.HullId] = points;
            else
            {
                if (!without.TryGetValue(problem!, out var names)) without[problem!] = names = new(StringComparer.Ordinal);
                names.Add($"{hull.Name} ({hull.ModelName})");
            }
        }
        Console.WriteLine($"[boot] {KnownRulesets.PartDamage}: engines and guns take damage on {_hullParts.Count} of {core.HullTypes.Count} hulls");
        foreach (var (problem, names) in without)
            Console.WriteLine($"[boot] {KnownRulesets.PartDamage}: part damage is off, {problem}: {string.Join(", ", names)}");
    }

    /// <summary>The "thrust" frames of a ship model, or null when the server does not have the model: it runs without.</summary>
    private Vector3[]? LoadEngineFrames(string name)
    {
        try
        {
            var path = Path.Combine(_config.ArtPath, name + ".mdl");
            var model = File.Exists(path) ? MdlFile.Parse(path)
                : _expansionPack?.NameOf(name + ".mdl") is { } file ? MdlFile.Parse(_expansionPack.Read(file)) : null;
            return model?.Frames.Where(f => f.Name.Contains("thrust", StringComparison.Ordinal))   // case-sensitive, thinggeo.cpp:1432
                .Select(f => new Vector3(f.Position[0], f.Position[1], f.Position[2])).ToArray();
        }
        catch (Exception e)
        {
            Console.WriteLine($"[boot] {KnownRulesets.PartDamage}: cannot read the ship model {name}: {e.Message}");
            return null;
        }
    }

    /// <summary>To the pilot and the gunners of a ship, when one of its parts changes.</summary>
    private void BroadcastPartDamage()
    {
        foreach (var peer in _partDamageSent.Keys)
            if (!_peerShips.ContainsKey(peer)) _partDamageSent.Remove(peer);   // allowed while enumerating
        foreach (var (peer, live) in _peerShips)
        {
            var ship = live.Ship.ParentShip ?? live.Ship;
            var next = new PartDamageSent(ship.Id, ship.PartDamage?.EngineStep ?? 0, ship.PartDamage?.OfflineMount ?? -1);
            // A client that was told nothing takes its ship for whole.
            if (_partDamageSent.TryGetValue(peer, out var sent) ? next == sent : next is { EngineStep: 0, OfflineMount: < 0 }) continue;
            _partDamageSent[peer] = next;
            SendPeer(peer, FedPacket.Pack([new PartDamageUpdate
                { ShipId = next.Ship, EngineStep = (byte)next.EngineStep, OfflineMount = next.OfflineMount }.Encode()]));
        }
    }
}
