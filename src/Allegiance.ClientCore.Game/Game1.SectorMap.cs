using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>SM1 — what the sector map's marks need from the game itself, in the desktop client and in the browser: the teleport pane, the
/// station being bought and the builder being ordered.</summary>
public sealed partial class Game1
{
    /// <summary>Call under the session gate.</summary>
    private SectorMapContext SectorMapContextNow(ClientWorld world)
    {
        float ripcord = world.OwnRipcordAnchor is not null && world.MyShipId is { } me && world.Ships.TryGetValue(me, out var own)
            ? RipcordDurationSecondsFor(world, own) : 0f;
#if SMALLGAME
        bool teleport = false;   // no teleport pane in the browser yet
#else
        bool teleport = _teleportActive;
#endif
        return new(teleport, CommandAsteroidAabm(world), _investAsteroidAabm ?? 0, ripcord);
    }

    /// <summary>Native <c>SetCommandAsteroid</c> (<c>WinTrek/console.cpp:1282-1394,1647</c>): while composing to one builder, the rock it
    /// needs; while composing to a group, those of all its builders and, whoever is in it, any rock that can be built on.</summary>
    private short CommandAsteroidAabm(ClientWorld world)
    {
        var state = LiveComposeState;
        if (state is NativeComposeState.NotComposing or NativeComposeState.Shell) return 0;
        var ships = ComposeSubjectIds(state);
        var target = ComposeSubjectTarget(state, ships.Count);
        if (target is not (ChatTarget.Group or ChatTarget.Individual)) return 0;
        short aabm = target == ChatTarget.Group ? DataAsteroidIGC.AabmBuildable : (short)0;
        for (int i = 0; i < ships.Count; i++)
            if (world.Ships.TryGetValue(ships[i], out var ship) && !ShipPlayerPiloted(world, ship.ShipId))
                aabm |= BuilderOrdersAbm(ship.HullId) ?? 0;
        return aabm;
    }

    private SectorMapMarkFrame SectorMarksFrame() =>
        new(_flightMinimap.Marks, SectorMapMarkFrame.LookOf(_visuals), _hudSettings.ColorBlindSafe);
}
