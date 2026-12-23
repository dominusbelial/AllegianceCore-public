using Allegiance.Core.Collision;
using Allegiance.Core.Model;

namespace Allegiance.Core.Sim;

/// <summary>
/// A single resolved explosion/blast — the port of the native
/// <c>ExplosionData</c> (<c>clusterIGC.h:340-367</c>,
/// <c>src/Igc/clusterIGC.h</c>) together with the field assignment
/// <c>CclusterIGC::CreateExplosion</c> performs there. It is the payload the
/// explosion-resolution pass
/// (<see cref="Sector.ResolveExplosion"/>) applies to every target in blast
/// range: <see cref="Amount"/> of <see cref="DamageType"/> damage at the blast
/// centre <see cref="Position"/>, decaying by the squared-distance falloff
/// <c>f = 1 − d/radius; amount *= f·f</c> (<c>clusterIGC.cpp:422-429</c>).
/// </summary>
/// <remarks>
/// <para><b><c>explosionType</c> is replaced by the blast's origin (NG1).</b> The
/// native field is a <em>visual-effect</em> id passed straight to the cluster site
/// (<c>m_pClusterSite->AddExplosion(e.position, e.radius,
/// e.explosionType)</c>, <c>clusterIGC.cpp:407</c>). The host needs to know who may
/// see the blast as well as what it looks like, so a blast-power round carries
/// <c>Round</c> (native <c>c_etProjectile</c>, <c>projectileIGC.cpp:131,212</c>) and
/// an aleph bomb carries <c>BombedWarp</c> (<c>c_etBigShip</c>,
/// <c>warpIGC.h:71,81</c>). <see cref="Sector.ResolveExplosion"/> raises the
/// matching site event. A missile blast carries neither: the host already draws it
/// from <see cref="IIgcSite.MissileDestroyedEvent"/>. The remaining
/// fields map one-to-one onto the native assignment
/// (<c>clusterIGC.h:354-360</c>): <c>damageType → DamageType</c>, <c>amount →
/// Amount</c>, <c>radius → Radius</c>, <c>time → Time</c>, <c>position →
/// Position</c>, <c>launcher → Launcher</c>.</para>
/// <para><b>Pure in-memory simulation state, never serialized.</b> Unlike
/// <c>DataShipIGC</c>/<c>DataProjectileIGC</c> the native <c>ExplosionData</c>
/// is a transient stack/resident object (a member of <c>CclusterIGC</c>'s
/// <c>m_explosions</c> ring, <c>clusterIGC.cpp:406</c>), never written to the
/// wire — so this port's representation is just a plain C# type with no
/// byte-layout concern, no packing/alignment constraint, and no codec.</para>
/// <para>Resolution remains synchronous, with secondary missile blasts queued
/// during the damage walk. Targets are projected from their stored-position
/// timestamp to <see cref="Time"/> (clusterIGC.cpp:409,419), including models
/// that have already integrated past a blast in the current tick.</para>
/// </remarks>
public readonly record struct Explosion(
    byte DamageType,
    float Amount,
    float Radius,
    double Time,
    Vector3 Position,
    Model? Launcher,
    HitSource Source = default,
    Projectile? Round = null,
    ResolvedWarp? BombedWarp = null);
