using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>P1162 — the client's own-shot clock against the server's real
/// <see cref="Weapon"/> (the port of native <c>CweaponIGC</c>): both see the same
/// trigger at the same instants and must fire on the same frames, for every burst
/// time in the installed core.</summary>
public sealed class OwnShotClockParityTests
{
    private sealed class Counter : IIgcSite
    {
        public int Shots;
        void IIgcSite.ProjectileCreatedEvent(Projectile p) => Shots++;
    }

    [Fact, Trait("Requires", "Artwork")]
    public void Every_burst_time_fires_on_the_same_frames_as_the_server_weapon()
    {
        string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        var map = MissionMap.Load(IgcReader.ParseFile(Path.Combine(art, "XXV_simple.igc")));
        var hull = core.HullTypes.Values.OrderBy(h => h.HullId)
            .First(h => h.MaxEnergy > 0 && h.MaxAmmo > 0 && h.Hardpoints.Length > 0 && h.Hardpoints[0].Fixed);
        var side = new SideSpec(0, "Team 1", core.Civilizations.Values.Min(c => c.CivilizationId));

        int guns = 0, shots = 0;
        // Both clocks know a gun only by its burst time, so one gun per burst time covers them all.
        foreach (var part in core.PartTypes.Values.OrderBy(p => p.PartId)
                     .Where(p => p.Type is DataPartTypeIGC.Weapon w && core.ProjectileTypes.ContainsKey(w.ProjectileTypeId))
                     .DistinctBy(p => ((DataPartTypeIGC.Weapon)p.Type).DtimeBurst))
        {
            var type = (DataPartTypeIGC.Weapon)part.Type;
            guns++;
            var site = new Counter();
            var mission = Mission.Assemble(core, map, [side], site);
            mission.Stage = MissionStage.Started;
            var ship = new Ship(9301, hull, new Vector3(5000f, 5000f, 0f), Vector3.Zero, Orientation.Identity) { SideId = 0 };
            mission.PlaceShip(ship, mission.Sectors[0]);
            ship.MountWeapon(type);
            var echo = new OwnShotEcho();
            // No energy or ammo cost: the client gates on the server's numbers, this is about time.
            var spec = new[] { new OwnShotWeapon(0, type.ProjectileTypeId, type.DtimeBurst, 0f, 0, 0f, 1f, 1f, true, 0f, 0, 0) };

            var random = new Random(1162 + part.PartId);
            double now = mission.LastUpdate, change = 0;
            bool trigger = false;
            echo.Update(spec, default, At(now));
            for (int frame = 0; frame < 800; frame++)
            {
                now += 0.008 + random.NextDouble() * 0.03;
                if (now >= change)
                {
                    trigger = !trigger;
                    // Taps, holds and pauses on both sides of this gun's burst.
                    change = now + (0.05 + random.NextDouble() * 4) * type.DtimeBurst;
                }
                ship.StateM = trigger ? ShipControlState.AllWeapons : 0;
                ship.Energy = 1e6f;
                ship.Ammo = 30000;
                site.Shots = 0;
                mission.Update(now);
                int drawn = echo.Update(spec, new OwnShotFireState(ship.StateM), At(now)).Count;
                Assert.True(site.Shots == drawn,
                    $"part {part.PartId} frame {frame}: server fired {site.Shots}, client drew {drawn}");
                shots += drawn;
            }
        }
        Assert.True(guns > 10 && shots > guns * 10, $"{guns} guns, {shots} shots");
    }

    private static OwnShotContext At(double seconds) =>
        new(Vector3.Zero, Orientation.Identity, Vector3.Zero, 1f, 1f, seconds, (long)(seconds * 1000));
}
