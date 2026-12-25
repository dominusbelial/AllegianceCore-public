using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>NB1 — the warning of an enemy Nova Bomb: text, marker and voice (port addition, <c>visuals.hud.bombWarning</c>).</summary>
public sealed partial class Game1
{
    private readonly BombWarning _bombWarning = new();

    /// <summary>Called with the session gate held. True when the voice should speak.</summary>
    private bool UpdateBombWarning(ClientWorld world, bool flying)
    {
        if (!flying || !_visuals.IsOn(VisualFlags.BombWarningKey)
            || world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.SectorId is not (>= 0 and var sector)
            || own.Latest is not { } pose)
        {
            _bombWarning.Clear();
            return false;
        }
        return _bombWarning.Update(world, _shopCatalog?.Core, sector, own.SideId, pose.Position, _nowSeconds);
    }

    private bool WarnsOfBomb(short probeType, bool friendly) =>
        !friendly && _visuals.IsOn(VisualFlags.BombWarningKey) && _shopCatalog?.Core is { } core
        && core.ProbeTypes.TryGetValue(probeType, out var type) && BombWarning.IsBomb(core, type);
}
