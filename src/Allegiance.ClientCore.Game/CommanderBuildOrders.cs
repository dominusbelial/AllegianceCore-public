using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>Carry one human Build intention across the port's legal Goto/Build
/// sequence.
/// <para><b>NPC constructors get native's single order.</b> Native sends the
/// drone the commander's <c>c_cidBuild</c> directly and the DRONE plans its own
/// travel (its <c>c_cidBuild</c> plan is legal at any asteroid in the mission —
/// <c>Igc/shipIGC.h:1695-1707</c> has no cluster test — and completes on arrival,
/// <c>Igc/shipIGC.cpp:2810-2822</c>). The pre-P1151 client instead sent a Goto
/// first and only issued the Build once the constructor had arrived in the rock's
/// sector, working around the server's same-sector refusal. That refusal is gone
/// for NPCs (P1151), so a drone commandee now receives the Build order at once,
/// exactly as native.</para>
/// <para><b>Player-flown Builder hulls keep the sequence.</b> A real player can
/// only build where they are (the port registers their construction immediately
/// via <c>Sector.StartBuildingEffect</c>, whose same-sector precondition is
/// unchanged), so the intention still rides a Goto first and fires the Build on
/// arrival. No research/funding policy runs here.</para></summary>
public sealed class CommanderBuildOrders
{
    private readonly Dictionary<short, short> _travelling = new();
    private (long Generation, short? Side) _context = (-1, null);
    public void Cancel(short ship) => _travelling.Remove(ship);

    public short Begin(ClientWorld world, short ship, short rock)
    {
        Refresh(world);
        Cancel(ship);
        if (!world.Ships.TryGetValue(ship, out var builder) || !world.Asteroids.TryGetValue(rock, out var asteroid)
            || IsNpcCommandee(builder) || builder.SectorId == asteroid.ClusterId) return OrderChange.CidBuild;
        _travelling[ship] = rock;
        return OrderChange.CidGoto;
    }

    /// <summary>A drone (or a ship whose PLAYERINFO has not landed yet) is an NPC
    /// commandee — native <c>IsHuman()</c> is <c>dtidDrone == NA</c>
    /// (<c>clintlib.h:343</c>; every mission ship carries a PLAYERINFO, HUD-20).
    /// Same discriminator <see cref="LeaderBotCommandResolver"/> uses.</summary>
    private static bool IsNpcCommandee(ShipEntity ship) => ship.Player is not { IsHuman: true };

    public IReadOnlyList<(short Ship, short Rock)> Tick(ClientWorld world)
    {
        Refresh(world);
        if (_travelling.Count == 0) return Array.Empty<(short Ship, short Rock)>();
        var ready = new List<(short Ship, short Rock)>();
        foreach (var (id, rock) in _travelling.ToArray())
        {
            if (!world.Ships.TryGetValue(id, out var ship) || ship.IsDead || ship.SideId != world.MySideId
                || !world.Asteroids.TryGetValue(rock, out var asteroid)) { Cancel(id); continue; }
            if (ship.SectorId != asteroid.ClusterId) continue;
            ready.Add((id, rock));
            Cancel(id);
        }
        return ready;
    }

    private void Refresh(ClientWorld world)
    {
        var context = (world.MissionGeneration, world.MySideId);
        if (_context == context) return;
        _context = context;
        _travelling.Clear();
    }
}
