using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P804 — one friendly relay's <c>ps-&gt;InScannerRange(targetModel)</c> for the lead indicator
/// (<c>WinTrek/indicator.cpp:280-315</c>), by the shared <see cref="VisibilityMath"/> rule. Whether the pilot can see a
/// ship is not asked here: that is <see cref="Allegiance.ClientCore.State.ShipEntity.Seen"/>.
/// </summary>
public static class TargetVisibility
{
    /// <summary>A scanner as its native <c>InScannerRange</c> reads it. A ship also needs its nose direction, because
    /// it reaches a quarter as far astern (<c>Igc/shipIGC.h:361-366</c>); stations and probes are round
    /// (<c>Igc/stationIGC.h:308-333</c>, <c>Igc/probeigc.h:163-191</c>).</summary>
    public readonly record struct SideScanner(
        Vector3 Position, float Radius, float ScannerRange, bool IsShip, Vector3 ForwardNose);

    public static bool InScannerRange(
        in SideScanner scanner, Vector3 targetPosition, float targetRadius, float targetSignature,
        float targetSideSignatureAttribute, IReadOnlyList<VisibilityMath.SightBody> occluders)
    {
        if (targetSideSignatureAttribute > 0f) targetSignature /= targetSideSignatureAttribute;
        Vector3? backward = null;
        if (scanner.IsShip)
            backward = scanner.ForwardNose.LengthSquared() > 1e-6f ? scanner.ForwardNose.Normalize() * -1f : new(0f, 0f, 1f);
        return VisibilityMath.InScannerRange(new(scanner.Position, scanner.Radius), scanner.ScannerRange, 0,
            new(targetPosition, targetRadius), targetSignature, 0, occluders, shipBackward: backward);
    }
}
