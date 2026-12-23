using System.Collections.Generic;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// MB1 — native's mining lightning bolt. While a ship mines, native draws an
/// additive <c>lightningbmp</c> bolt from its nose toward the rock
/// (<c>WinTrek/WinTrek.cpp:8008-8013</c> → <c>WinTrek/trekigc.cpp:2269-2306</c>
/// <c>ActivateBolt</c> → <c>effect/efgeo.cpp:858-980</c> <c>BoltGeo</c>). This
/// partial owns the two halves of that rule:
/// <list type="number">
/// <item><b>Gather</b> (under the session Gate, once per frame): every ship whose
/// streamed <c>stateM</c> carries <c>miningMaskIGC</c> and that the local ship can
/// see (<c>CanSee</c>) contributes one bolt anchored at its rendered pose —
/// <see cref="Rendering.MiningBoltGeometry.Endpoints"/>.
/// </item>
/// <item><b>Draw</b> (render thread, in the 3-D pass): bolts whose hull is actually
/// drawn this frame are handed to <see cref="Rendering.MiningBoltRenderer"/>, which
/// re-randomises the strip and draws it additively.</item>
/// </list>
/// </summary>
public sealed partial class Game1
{
    private Rendering.MiningBoltRenderer _miningBoltRenderer = null!;

    /// <summary>This frame's gathered bolts (world-space nose/tip), built under the Gate.</summary>
    private readonly List<Rendering.MiningBoltView> _miningBolts = new();

    /// <summary>The subset admitted by the draw pass's own visibility gates.</summary>
    private readonly List<Rendering.MiningBoltView> _drawMiningBolts = new();

    // Per-frame scratch for the SeenBySide leg of CanSee (trekigc.cpp:2098-2113),
    // reused across the (few) mining ships of a frame.
    private readonly List<VisibilityMath.SightBody> _boltOccluders = new();
    private readonly List<Rendering.TargetVisibility.SideScanner> _boltScanners = new();
    private bool _boltScannersBuilt;

    /// <summary>Drop last frame's bolts and their scanner scratch (called once per gather).</summary>
    private void ResetMiningBolts()
    {
        _miningBolts.Clear();
        _boltOccluders.Clear();
        _boltScanners.Clear();
        _boltScannersBuilt = false;
    }

    /// <summary>
    /// Gather one drawn ship's bolt. Runs under the session Gate from the pose pass,
    /// so it reads the same entity/pose/radius the hull draws with.
    /// <paramref name="radius"/> is the port's ship render radius —
    /// <c>0.5 &#183; hull length</c>, native <c>GetRadius()</c> (<c>Igc/shipIGC.cpp:1419</c>).
    /// </summary>
    private void GatherMiningBolt(ClientWorld world, ShipEntity ship, ServerShipUpdate update,
        Flight.PredictedPose pose, float radius)
    {
        // (stateM & miningMaskIGC) — WinTrek.cpp:8008; the bit rides the ship-state word.
        if (!Rendering.MiningBoltTrigger.Mining(update.StateM)) return;
        // trekClient.GetShip()->CanSee(pship) — "Uneyed miners no bolties" (WinTrek.cpp:8011).
        if (!MiningBoltSeen(world, ship, radius)) return;
        Rendering.MiningBoltGeometry.Endpoints(pose.Position, pose.Orientation, radius,
            out SimVec nose, out SimVec tip);
        _miningBolts.Add(new Rendering.MiningBoltView(ship.ShipId, nose, tip));
    }

    /// <summary>
    /// The client-side <c>trekClient.GetShip()-&gt;CanSee(pship)</c>
    /// (<c>Igc/shipIGC.h:380-389</c>) the bolt trigger is gated on, evaluated with
    /// the port's faithful scanner rule (<see cref="Rendering.TargetVisibility"/>):
    /// the same side is always seen; otherwise the own ship's scanner leg plus the
    /// SeenBySide leg over the client's friendly scanners in the target's cluster,
    /// both with the cluster's asteroids as occluders (<c>common.cpp:2349</c>).
    /// </summary>
    private bool MiningBoltSeen(ClientWorld world, ShipEntity ship, float radius)
    {
        short mySide = world.MySideId ?? -1;
        if (ship.SideId == mySide) return true;                       // shipIGC.h:383

        // No own ship (the port's spectator / director paths, which native has no
        // equivalent of): the hull is drawn only because the server delivered it,
        // so the hull-visibility gate alone decides.
        if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own)
            || own.Latest is not { } ownUpdate)
            return true;

        // Hull catalogue missing (headless weirdness): the scanner ranges are
        // unknowable; keep the bolt for a hull that is drawn rather than hide it.
        if (_hullById is null
            || !_hullById.TryGetValue(own.HullId, out var ownHull)
            || !_hullById.TryGetValue(ship.HullId, out var targetHull))
            return true;

        // shipIGC.h:355-357 — the margin divides by the TARGET side's c_gaSignature.
        float targetSideGa = ship.SideId >= 0
            ? world.GlobalAttributesFor(ship.SideId).Get(GlobalAttributeSet.Signature)
            : 0f;

        short sector = ship.SectorId;
        if (!_boltScannersBuilt)
        {
            _boltScannersBuilt = true;
            _boltOccluders.Clear();
            foreach (var ast in new HudWorldValues<DataAsteroidIGC>(world.Asteroids))
            {
                if (ast.ClusterId != sector) continue;
                _boltOccluders.Add(new VisibilityMath.SightBody(
                    new SimVec(ast.Position[0], ast.Position[1], ast.Position[2]), ast.Radius));
            }
            Rendering.TargetVisibility.FriendlyScanners(
                world, mySide, sector, _hullById,
                _shopCatalog?.ProbeTypes, _shopCatalog?.StationTypes, _boltScanners);
        }

        return Rendering.TargetVisibility.CanSeeShip(
            own, ship, ownHull, 0.5f * ownHull.Length,
            targetHull, radius, mySide, targetSideGa, _boltOccluders, _boltScanners);
    }

    /// <summary>
    /// Draw this frame's bolts. The model-visible gate (<c>m_pmodel-&gt;GetVisibleF()</c>,
    /// <c>trekigc.cpp:2269-2272</c>) is the draw pass's own admission rules: the hull
    /// must be in <see cref="_frame"/>'s drawn set and not the hull the camera hides
    /// (native's <c>SetVisibleShip</c> exemption for the local hull / turret carrier /
    /// drone cockpit, <c>trekigc.cpp:1646-1659</c>).
    /// </summary>
    private void DrawMiningBolts(short me, Vector3 cameraEye, Matrix view, Matrix projection)
    {
        _drawMiningBolts.Clear();
        // (No early return on an empty gather: the renderer call below is what resets the
        // "drawn this frame" telemetry to zero.)
        foreach (var bolt in _miningBolts)
        {
            if (!_frame.DrawShips.Contains(bolt.ShipId)) continue;
            if (_cameraMode == CameraMode.Cockpit && (bolt.ShipId == me || bolt.ShipId == _turretCarrierId)) continue;
            if (_cameraMode == CameraMode.DroneCockpit && bolt.ShipId == _commandee?.Id) continue;
            _drawMiningBolts.Add(bolt);
        }
        // Always call through: the renderer reports the drawn count (zero included) and
        // no-ops on an empty list.
        _miningBoltRenderer.Draw(_drawMiningBolts, cameraEye, view, projection);
    }
}
