using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

namespace Allegiance.Server;

/// <summary>P1189 — the Cure Lance (port-only, <c>games[].zombieMode.curingPartIds</c>): who can be cured, and which side
/// may buy the gun. The meter is P1166's, the way home is P1168's (<c>Server.Conversion.cs</c>).</summary>
public sealed partial class Server
{
    /// <summary>The tech bit the Cure Lance requires (<c>expansions/crystal/rows/Weapons.json</c>). No stock record uses it.</summary>
    internal const int CureTechBit = 398;

    private static readonly TechTreeBitMask CureTech = TechBit(CureTechBit);

    private static TechTreeBitMask TechBit(int bit)
    {
        var bytes = new byte[TechTreeBitMask.ByteCount];
        bytes[bit / 8] = (byte)(0x80 >> (bit % 8));   // zlib/mask.h:159-181
        return TechTreeBitMask.FromBytes(bytes);
    }

    /// <summary>The human in this ship, if they were converted and fly for the hive now; also inside the reconnect
    /// grace. Null for bots, drones and everybody who was never converted or has been cured.</summary>
    private InfectionReturn? ConvertedPilot(Mission mission, Ship ship)
    {
        if (!_infectionReturns.TryGetValue(mission, out var all)) return null;
        var pilot = ConnOf(ship) is { } conn ? FindReturn(mission, conn, null)
            : AwayPilot(ship) is { } away ? FindReturn(all, away.Identity?.Sub, away.Name) : null;
        return pilot?.HiveSide is { } hive && hive == ship.SideId ? pilot : null;
    }

    /// <summary>Gives the human side the Cure Lance's tech bit for nothing. Asked every tick, because a new match, a change
    /// of civilization and the start of the countdown each rebuild a side's techs. P1190 replaces this method with a
    /// development whose effect is <see cref="CureTechBit"/>.</summary>
    private void OfferCure(Mission mission)
    {
        var game = GameSettingsSafe(mission);
        if (!game.ZombieEnabled) return;
        foreach (var side in mission.Sides)
        {
            if (CureTech.IsSubsetOf(side.DevelopmentTechs) || !MayCure(game, mission, side)) continue;
            side.DevelopmentTechs = side.DevelopmentTechs.Or(CureTech);
            if (_peerShips.Values.Any(l => ReferenceEquals(l.Ship.Mission, mission) && l.Ship.SideId == side.Id))
                BroadcastSideTechChange(mission, side);
        }
    }

    /// <summary>The human side of a Humans vs AI game; elsewhere every side that does not start with an infecting gun.
    /// Nobody, when no curing gun of this core asks for the bit.</summary>
    private static bool MayCure(GameConfig game, Mission mission, Side side)
    {
        bool Any(short[] ids, Func<TechTreeBitMask, bool> requires) => ids.Any(id =>
            mission.Core.PartTypes.TryGetValue(id, out var part) && part.Type is DataPartTypeIGC.Weapon
            && requires(TechTreeBitMask.FromBytes(part.TtbmRequired)));
        if (!Any(game.ZombieMode!.CuringPartIds, CureTech.IsSubsetOf)) return false;
        if (game.HumansVsAi is { } mode) return side.Id == mode.HumanSide;
        var start = mission.Research.StartingTechs(side.Civilization);
        return !Any(game.ZombieMode.InfectingPartIds, needed => needed.IsSubsetOf(start));
    }
}
