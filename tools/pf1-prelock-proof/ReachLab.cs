using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

namespace PF1PreLockProof;

/// <summary>PF1 — one real ship, one real target, one real missile from <see cref="Ship.FireMissile"/> in an empty sector, flown by the
/// simulation to its end.</summary>
public sealed class ReachLab
{
    private sealed class Quiet : IIgcSite;

    private readonly StaticCore _core;
    private readonly Func<string, CvhFile?> _shapes;

    public ReachLab(StaticCore core, Func<string, CvhFile?> shapes) => (_core, _shapes) = (core, shapes);

    /// <summary>What is flown: the ship at the origin looking along <paramref name="Nose"/>, the target along -Z.</summary>
    public readonly record struct Run(DataMissileTypeIGC Type, Vector3 ShipVelocity, Vector3 Nose, DataStationTypeIGC? Base, DataHullTypeIGC? Hull,
        Vector3 TargetVelocity, DataProbeTypeIGC? Probe = null);

    private static Vector3 At(float distance) => new(0, 0, -distance);

    /// <summary>Does the real missile hit? <paramref name="seed"/> draws its scatter.</summary>
    public bool Hits(in Run run, float distance, int seed)
    {
        short civ = _core.Civilizations.Keys.Min();
        var cluster = new DataClusterIGC(0, [0, 1, 0], 0, 0, 0, 0, 0, 0, "lab", "", "", 0, 0, 0, true, true);
        var mission = Mission.Assemble(_core, MissionMap.FromLists([cluster], [], [], []),
            [new SideSpec(0, "Owner", civ), new SideSpec(1, "Enemy", civ)], new Quiet());
        mission.Stage = MissionStage.Started;
        mission.Random = new Random(seed);
        var sector = mission.Sectors[0];
        sector.CollisionHulls = new(_shapes);
        var hull = _core.HullTypes.Values.OrderBy(h => h.HullId).First();
        var shooter = new Ship(900, hull, Vector3.Zero, run.ShipVelocity, Orientation.Identity) { SideId = 1, StateM = ShipControlState.CoastButton };
        shooter.Orientation.Set(run.Nose);
        mission.PlaceShip(shooter, sector);
        Model target;
        Func<bool> struck;
        if (run.Base is { } type)
        {
            type = type with { MaxArmorHitPoints = 1e9f, MaxShieldHitPoints = 1e9f, ShieldRegeneration = 0, ArmorRegeneration = 0 };
            var station = new Station(new([0, 0, -distance], Up: [0, 1, 0], Forward: [0, 0, 1], [0, 0, 1, 0], sector.Id, 0, 7000, type.StationTypeId, 1, 1, "lab"), type);
            mission.PlaceStation(station, sector);
            target = EquipmentTarget.Resolve(sector, IgcObjectType.Station, 7000)!;
        }
        else if (run.Probe is { } kind)
        {
            var probe = new Probe(7001, sector, kind with { HitPoints = 1e9f, Lifespan = 1e6f, EabmCapabilities = 0 }, At(distance), sector.LastUpdate, 0);
            sector.Add(probe);
            target = probe;
        }
        else
        {
            var enemy = new Ship(901, run.Hull!.Value with { HitPoints = 1e9f }, At(distance), run.TargetVelocity, Orientation.Identity)
                { SideId = 0, StateM = ShipControlState.CoastButton };
            mission.PlaceShip(enemy, sector);
            target = enemy;
        }
        var missile = shooter.FireMissile(run.Type, sector.LastUpdate, target, lockFraction: 0f);
        sector.Remove(shooter);
        struck = () => missile.EndReason == "hit";
        double now = sector.LastUpdate;
        int last = (int)(run.Type.Lifespan / MissileReach.Step) + 4;
        for (int i = 0; i < last; i++)
        {
            sector.Update(now += MissileReach.Step);
            if (!sector.Models.Contains(missile)) return struck();
        }
        return false;
    }

    private Collider? BaseShape(in Run run, float distance) => run.Base is { } type && _shapes(type.ModelName) is { } shape
        ? new(null, At(distance), Vector3.Zero, Facing(), shape, type.Radius, isStatic: true) : null;

    private static Orientation Facing() { var o = new Orientation(); o.Set(new(0, 0, 1), new(0, 1, 0)); return o; }

    private readonly MissileReach _reach = new();
    public float Touch(in Run run, float distance) => _reach.TouchTime(
        new(run.Type, 1f, Vector3.Zero, run.ShipVelocity, run.Nose, At(distance), run.TargetVelocity, run.Base?.Radius ?? run.Probe?.Radius ?? run.Hull!.Value.Length * .5f),
        BaseShape(run, distance));

    /// <summary>The largest distance, centre to centre, at which <paramref name="hits"/> says yes: looked for from far to near, because a
    /// ship that crosses can be missed at a short distance and hit at a longer one.</summary>
    public static float Edge(Func<float, bool> hits, float near, float far)
    {
        const float stride = 25;
        while (far > near && !hits(far)) far -= stride;
        if (far <= near) return 0;
        (near, far) = (far, far + stride);
        while (far - near > 1f) { float mid = (near + far) / 2; if (hits(mid)) near = mid; else far = mid; }
        return near;
    }
}
