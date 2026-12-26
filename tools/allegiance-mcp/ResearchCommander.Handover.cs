using Allegiance.Core.Model;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>AC1 — the commander goes on after the player commanded: from the world as it is now, and without undoing what the player chose.</summary>
internal sealed partial class ResearchCommander
{
    /// <summary>A builder the player sent somewhere, and its rock; -1 when the player keeps it somewhere else.</summary>
    private readonly Dictionary<short, short> _playerSites = [];
    /// <summary>Ships the player bought, by type: each stands for one such step of the plan.</summary>
    private readonly Dictionary<short, int> _delivered = [];
    private Unit[]? _units;     // as of the last tick

    /// <param name="world">The side as the player leaves it.</param>
    /// <param name="orders">The player's last order to each miner and builder.</param>
    /// <param name="initialMiners">Miners the match gave away, which are nobody's purchase.</param>
    internal void Resume(Snapshot world, IEnumerable<DroneOrder> orders, int initialMiners)
    {
        // What the plan already knows, or, for a commander that starts now, what every side starts with.
        var known = (_units ?? world.Units.Where(u => _tree.Core.DroneTypes.TryGetValue(u.DroneType, out var d) && d.PilotType == Ship.PilotTypeMiner)
            .OrderBy(u => u.Id).Take(initialMiners)).Select(u => u.Id).ToHashSet();
        _delivered.Clear();
        foreach (var unit in world.Units)
            if (unit.StationType < 0 && !known.Contains(unit.Id))
            {
                _delivered[unit.DroneType] = _delivered.GetValueOrDefault(unit.DroneType) + 1;
                _portfolioDrones.Add(unit.DroneType);
            }
        _playerSites.Clear();
        foreach (var order in orders)
            if (world.Units.Any(u => u.Id == order.Ship && u.Alive && u.StationType >= 0))
                _playerSites[order.Ship] = order.Command == OrderChange.CidBuild && order.TargetType == (short)IgcObjectType.Asteroid ? order.TargetId : (short)-1;

        // Money in flight is long settled, and the player's gift is no income.
        _lastWallet = _prosperityWallet = null;
        _pendingDebit = _pendingTail = 0;
        foreach (var work in _work.Values.Concat(_repairs.Values).Concat(_portfolioWork.Values).Append(_prosperityWork))
        {
            work.PendingWallet = null;
            work.LastOrder = work.LastDonation = double.NegativeInfinity;
            work.ProgressAt = double.NaN;
            work.ProgressDistance = float.MaxValue;
            work.TripAt = world.Time;
            if (work.Rock is not { } rock) continue;
            work.Began = world.Time;
            if (world.Rocks.Any(r => r.Id == rock && (r.Available || r.Building)) && _reservations.TryAdd(rock, Side)) continue;
            work.Rock = null;
        }
        // A step under way knows its own ships already.
        if (_index < _plan.Steps.Count && _plan.Steps[_index] is { Action: "drone" } now && _work.TryGetValue(_index, out var running) && running.Before is not null)
            TakeDelivered(now.Id);
        // What the player did of the plan is done, without a word for every step.
        while (_index < _plan.Steps.Count && _plan.Steps[_index] is var step && !_work.ContainsKey(_index) && step.Action switch
        {
            "develop" => world.CompletedDevelopments.Contains(step.Id) || DevelopmentLogic.IsObsolete(_tree.Core.Developments[step.Id], world.Developments),
            "station" => HasStation(world, step.Id),
            "drone" => TakeDelivered(step.Id),
            _ => false,
        }) _index++;
        _units = world.Units;
        RefreshPlayerSites(world);
    }

    private bool TakeDelivered(short droneType)
    {
        if (_delivered.GetValueOrDefault(droneType) <= 0) return false;
        _delivered[droneType]--;
        return true;
    }

    /// <summary>An order of the player ends with its builder or with its rock.</summary>
    private void RefreshPlayerSites(Snapshot world)
    {
        if (_playerSites.Count == 0) return;
        foreach (var (ship, rock) in _playerSites.ToArray())
            if (!world.Units.Any(u => u.Id == ship && u.Alive) || rock >= 0 && !world.Rocks.Any(r => r.Id == rock && (r.Available || r.Building)))
                _playerSites.Remove(ship);
    }

    /// <summary>The player keeps this builder somewhere: the plan does without it.</summary>
    private bool KeptByPlayer(short constructor) => _playerSites.TryGetValue(constructor, out short rock) && rock < 0;
    /// <summary>The player has chosen this builder's rock: the plan counts on it and gives no order.</summary>
    private bool SentByPlayer(short constructor) => _playerSites.TryGetValue(constructor, out short rock) && rock >= 0;

    private void FollowPlayerSite(Work work, short constructor, Snapshot world)
    {
        if (!SentByPlayer(constructor) || work.Rock == _playerSites[constructor]) return;
        Release(work);
        Reserve(work, world.Rocks.First(r => r.Id == _playerSites[constructor]), world);
    }
}
