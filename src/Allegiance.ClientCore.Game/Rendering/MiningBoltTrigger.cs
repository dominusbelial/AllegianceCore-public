using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// MB1 — the pure trigger table of native's mining lightning bolt, the three gates
/// native evaluates before a bolt exists (and every frame afterwards).
/// </summary>
/// <remarks>
/// <para><b>Mining</b> — <c>(stateM &amp; miningMaskIGC)</c>
/// (<c>WinTrek/WinTrek.cpp:8008-8013</c>): native keeps the bit set while the
/// ship's mining state machine runs (<c>Igc/shipIGC.cpp:2203,2237</c>) and it rides
/// the compact ship-state word to every observer, so the port reads the same bit
/// off the wire (<see cref="ShipControlState.MiningMask"/>,
/// <c>ServerShipUpdate.StateM</c>).</para>
/// <para><b>Seen</b> — <c>trekClient.GetShip()-&gt;CanSee(pship)</c>
/// (<c>WinTrek/WinTrek.cpp:8011</c>: "Uneyed miners no bolties"), the client-side
/// <c>IshipIGC::CanSee</c> (<c>Igc/shipIGC.h:380-389</c>). The port evaluates it
/// with <see cref="Allegiance.ClientCore.State.ShipEntity.Seen"/>.</para>
/// <para><b>Model visible</b> — <c>m_pmodel-&gt;GetVisibleF()</c> inside
/// <c>ActivateBolt</c> (<c>WinTrek/trekigc.cpp:2269-2272</c>): the model must be in
/// the frame's visible set, which in the port is the hull actually admitted to the
/// draw pass (with the same internal-camera own-hull exemption native applies
/// through <c>SetVisibleShip</c>, <c>trekigc.cpp:1646-1659</c>).</para>
/// </remarks>
public static class MiningBoltTrigger
{
    /// <summary>Native <c>stateM &amp; miningMaskIGC</c> (<c>WinTrek.cpp:8008</c>).</summary>
    public static bool Mining(int stateM) => (stateM & ShipControlState.MiningMask) != 0;

    /// <summary>
    /// The three-gate table: a bolt is drawn only when the ship is mining, the
    /// client's own ship can see it, and its model is visible this frame.
    /// </summary>
    public static bool Shows(int stateM, bool seen, bool modelVisible)
        => Mining(stateM) && seen && modelVisible;
}
