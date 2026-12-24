using Allegiance.Core.Collision;

namespace Allegiance.Core.Sim;

/// <summary>MA-045 — the numbers of the ruleset <c>modern-1</c>, in plain words in <c>docs/PART_DAMAGE_RULES.md</c>.
/// Server and client read the same ones. Damage is counted in shares of the hull's own strength.</summary>
public static class PartDamageRules
{
    public const int EngineSteps = 4;
    /// <summary>What is left of the thrust when the engines are at their worst.</summary>
    public const float EngineFloor = 0.5f;
    /// <summary>Hull share the engines take per step.</summary>
    public const float EngineStepDamage = 0.09f;
    /// <summary>Hull share one gun mount takes before it goes offline.</summary>
    public const float GunMountDamage = 0.12f;
    /// <summary>How long the old top speed is still accepted from a pilot whose engines were just hit: the window in
    /// which the server takes a delayed pose at all (native <c>c_susOutOfDate</c>, <c>shipIGC.cpp:3146</c>).</summary>
    public const double SpeedGraceSeconds = 1.5;

    public static float EngineShare(int step) => 1f - (1f - EngineFloor) * Math.Clamp(step, 0, EngineSteps) / EngineSteps;
}

/// <summary>MA-045 — the damaged parts of one ship. Made by the first hit that counts, dropped by whatever makes the hull
/// full, so it is null on every ship of a game without the ruleset.</summary>
public sealed class ShipPartDamage
{
    private readonly float[] _guns;
    private float _speedShareBefore;
    private double _speedGraceUntil = double.NegativeInfinity;

    internal ShipPartDamage(int mounts) => _guns = new float[mounts];

    /// <summary>Hull share the engines have lost, at most the four steps.</summary>
    public float EngineDamage { get; private set; }
    /// <summary>Hull share each mount has lost, by hardpoint number.</summary>
    public IReadOnlyList<float> GunDamage => _guns;
    /// <summary>The mount that does not fire, or -1.</summary>
    public int OfflineMount { get; private set; } = -1;
    // The tolerance keeps four hits of one step's size at four steps.
    public int EngineStep => Math.Min(PartDamageRules.EngineSteps, (int)(EngineDamage / PartDamageRules.EngineStepDamage + 1e-3f));
    public float EngineShare => PartDamageRules.EngineShare(EngineStep);

    /// <summary>The share a pilot's reported speed is held to.</summary>
    internal float SpeedShare(double now) => now < _speedGraceUntil ? Math.Max(_speedShareBefore, EngineShare) : EngineShare;

    internal void HitEngine(float hullShare, double now)
    {
        float before = EngineShare, allowed = SpeedShare(now);
        EngineDamage = Math.Min(EngineDamage + hullShare, PartDamageRules.EngineSteps * PartDamageRules.EngineStepDamage);
        if (EngineShare < before) (_speedShareBefore, _speedGraceUntil) = (allowed, now + PartDamageRules.SpeedGraceSeconds);
    }

    /// <param name="mayFail">False for the last gun that works.</param>
    internal void HitGun(int mount, float hullShare, bool mayFail)
    {
        _guns[mount] = Math.Min(_guns[mount] + hullShare, PartDamageRules.GunMountDamage);
        if (OfflineMount < 0 && mayFail && _guns[mount] > PartDamageRules.GunMountDamage - 1e-5f) OfflineMount = mount;
    }

    /// <summary>A nanite round: every part gets the points the hull gets. An offline mount fires again once it is whole.</summary>
    internal void Repair(float hullShare)
    {
        EngineDamage = Math.Max(0f, EngineDamage - hullShare);
        for (int i = 0; i < _guns.Length; i++) _guns[i] = Math.Max(0f, _guns[i] - hullShare);
        if (OfflineMount >= 0 && _guns[OfflineMount] <= 0f) OfflineMount = -1;
    }

    internal bool IsWhole => EngineDamage <= 0f && _guns.All(g => g <= 0f);
}

/// <summary>MA-045 — the ruleset <c>modern-1</c> in one mission; <c>Mission.PartDamage</c> is null without it.</summary>
/// <param name="points">Engine and gun points by hull id. A hull that is not here has no part damage.</param>
public sealed class PartDamage(IReadOnlyDictionary<short, HullPartPoints> points)
{
    internal HitContacts Contacts { get; } = new();

    /// <summary>For measurements: called after each hit that counted.</summary>
    public Action<Ship, HullPart>? Counted { get; set; }

    public HullPartPoints? PointsOf(DataHullTypeIGC hull) => points.GetValueOrDefault(hull.HullId);
}
