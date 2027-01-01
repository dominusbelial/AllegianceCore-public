using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

/// <summary>
/// Whole landings with the real station shapes. Native flies round the station while the bay is on its far side
/// (<c>Igc/common.cpp:1260</c>, <c>2136-2226</c>); without that a ship coming from behind pressed against the back wall for good.
/// </summary>
public sealed class DockFromBehindTests
{
    private const double Limit = 90;

    /// <summary>113 lifepod, 114 scout, 121 fighter, 128 PT bomber, 289 heavy bomber.</summary>
    [SkippableTheory]
    [InlineData("ss401")]   // Ga'Taraan garrison
    [InlineData("ss402")]   // Ga'Taraan outpost
    [InlineData("rainop")]
    [InlineData("tfexp")]
    public void Every_ship_lands_from_every_side(string model)
    {
        Require.Artwork();
        string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork)!;
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        foreach (short hull in new short[] { 113, 114, 121, 128, 289 })
            foreach (int angle in new[] { 0, 90, 150, 180 })
                Assert.True(Land(core, art, model, hull, angle) < Limit, $"{core.HullTypes[hull].Name} from {angle} degrees never lands at {model}");
    }

    private static double Land(StaticCore core, string art, string model, short hullId, int angle)
    {
        CvhFile? Load(string name) => Path.Combine(art, name + ".cvh") is var path && File.Exists(path) ? CvhReader.Parse(File.ReadAllText(path)) : null;
        var mission = Mission.Assemble(core, MissionMap.Load(IgcReader.ParseFile(Path.Combine(art, "XXV_simple.igc"))),
            [new SideSpec(0, "Alpha", 3), new SideSpec(1, "Bravo", 18)], new DockingSite());
        var sector = mission.Sectors.First(s => s.StationRuntimes.Any(st => st.SideId == 0));
        sector.StationLandingBays = new StationLandingBayCache(name => Load(name)!);
        sector.CollisionHulls = new CollisionHullCache(Load);
        var type = core.StationTypes.Values.First(t => t.ModelName == model);
        var old = sector.StationRuntimes.First(st => st.SideId == 0);
        sector.RemoveStation(old);
        mission.PlaceStation(new Station(old.Data with { StationTypeId = type.StationTypeId }, type), sector);
        foreach (var rock in sector.Mineable.ToArray()) sector.RemoveAsteroid(rock);
        var station = sector.StationRuntimes.First(st => st.SideId == 0);
        var geometry = sector.StationLandingBays.Bay(type)!;
        var bays = geometry.LandSlots.Select(s => new DockApproach.DockBay(s.Planes[0].Position * station.Orientation,
            s.Planes[0].Direction.Normalize() * station.Orientation)).ToArray();

        var hull = core.HullTypes[hullId];
        int usable = DockApproach.StationBaysForClass(hull.HasCapability(DataHullTypeIGC.HabmFighter), bays, geometry.CapLandSlots);
        var axis = bays[0].Direction;
        var side = Vector3.CrossProduct(axis, MathF.Abs(axis.Z) > .9f ? new Vector3(1, 0, 0) : new Vector3(0, 0, 1)).Normalize();
        var from = axis * MathF.Cos(angle * MathF.PI / 180) + side * MathF.Sin(angle * MathF.PI / 180);
        var nose = new Orientation();
        nose.Set(from * -1f, MathF.Abs(from.Y) > .9f ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0));
        var ship = new Ship(8000, hull, station.Center + from * (station.Radius + 700), from * (-hull.Speed * .8f), nose) { SideId = 0 };
        mission.PlaceShip(ship, sector);

        double start = mission.LastUpdate;
        for (int tick = 1; tick <= Limit * 20; tick++)
        {
            float speed = ship.Velocity.Length();
            float rest = DockApproach.StoppingDistance(speed, hull.Thrust, hull.Mass, hull.Speed, hull.BackMultiplier);
            var step = DockApproach.DockStation(ship.Position, ship.Velocity, ship.Orientation, station.Center, bays, usable, rest,
                speed > .1f ? ship.Position + ship.Velocity * (rest / speed) : ship.Position, station.Radius + hull.Length / 2 + 10,
                ship.TurnRates[ControlData.AxisYaw], ship.TurnRates[ControlData.AxisPitch], experimental: false);
            ship.Controls = DockApproach.Steer(step, ship.Position, ship.Orientation, ship.Velocity, rest);
            ship.StateM = DockApproach.MovementButtons(step, ship.Position, ship.Orientation, ship.Velocity, DockApproach.TurnState.FromShip(ship));
            sector.Update(start + tick * .05);
            if (ship.StationId is not null) return tick * .05;
        }
        return Limit;
    }

    private sealed class DockingSite : IIgcSite
    {
        public bool DockWithStationEvent(IShipIgc ship, IStationIgc station) { ((Ship)ship).StationId = ((DockStation)station).Station.StationId; return true; }
    }
}
