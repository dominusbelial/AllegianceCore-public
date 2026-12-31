namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>All persistent flight particles belong to one viewed cluster.
/// Smoke renderers and billboard batchers only consume these pools; they hold
/// no particles themselves. Keep resets together so a warp cannot strand smoke.</summary>
public sealed class FlightEffectPools
{
    public MissileTrailParticles Missiles { get; } = new();
    public WarpTransitParticles Warp { get; } = new();
    public DamageDebrisParticles Damage { get; } = new();
    public ShipEngineTrailParticles Engines { get; } = new();
    /// <summary>BP1 — empty unless <c>visuals.booster.look</c> is classic.</summary>
    public BoosterClassicParticles BoosterClassic { get; } = new();
    /// <summary>BP1 — empty unless <c>visuals.booster.look</c> is a or b.</summary>
    public BoosterPlumes BoosterPlumes { get; } = new();
    public ShipMotionTrailRibbons Motion { get; } = new();
    public HullHitSparkParticles HullHits { get; } = new();
    public ShieldFlareParticles Shields { get; } = new();
    /// <summary>HH1 — empty unless <c>visuals.hullHits.look</c> is a.</summary>
    public HullHitBursts HullBursts { get; } = new();
    /// <summary>IB1 — empty unless <c>visuals.rockHits.look</c> is a.</summary>
    public RockHits RockHits { get; } = new();
    public Flight.OwnShotEcho OwnShots { get; } = new();
    public WarpPulseController WarpPulses { get; } = new();
    /// <summary>FX3 — empty unless <c>visuals.miningBeam.look</c> is a or b.</summary>
    public MiningBeamTracker MiningBeams { get; } = new();
    /// <summary>P1164 — empty unless <c>visuals.crystalLance</c> is on.</summary>
    public CrystalLanceBeams CrystalLance { get; } = new();
    /// <summary>FX1 — null unless <c>visuals.explosions.ejecta</c> is live.</summary>
    public ExplosionEjecta? Ejecta { get; private set; }

    /// <summary>Create or drop the ejecta pool as the flag changes.</summary>
    public ExplosionEjecta? SyncEjecta(bool enabled) =>
        Ejecta = enabled ? Ejecta ?? new ExplosionEjecta() : null;

    public long Generation { get; private set; } = -1;
    public short? SectorId { get; private set; }

    public bool BeginView(long generation, short? sectorId, bool reset = false)
    {
        if (!reset && Generation == generation && SectorId == sectorId) return false;
        Generation = generation;
        SectorId = sectorId;
        Missiles.Reset();
        Warp.Reset();
        Damage.Reset();
        Engines.Reset();
        BoosterClassic.Reset();
        BoosterPlumes.Reset();
        Motion.Reset();
        HullHits.Reset();
        HullBursts.Reset();
        RockHits.Reset();
        Shields.Reset();
        // A held trigger keeps firing through an aleph, as on the server: only the
        // rounds belong to the old sector.
        if (reset) OwnShots.Reset(); else OwnShots.ClearRounds();
        WarpPulses.Reset();
        CrystalLance.Reset();
        MiningBeams.Reset();
        Ejecta?.Reset();
        return true;
    }

    /// <summary>Age detached particles even when their source no longer emits.
    /// Native particles expire by elapsed age (effect/particlegeo.cpp:366-394).
    /// Missile aging is part of its Update, which also gathers live emitters.</summary>
    public void Advance(float dt)
    {
        Warp.Update(dt);
        Damage.Update(dt);
        Engines.Update(dt);
        BoosterClassic.Update(dt);
        Motion.Advance(dt);
        HullHits.Update(dt);
        HullBursts.Update(dt);
        RockHits.Update(dt);
        Shields.Update(dt);
    }
}
