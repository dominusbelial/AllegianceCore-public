using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Srv = global::Allegiance.Server.Server;
using Cfg = global::Allegiance.Server.ServerConfig;
using Gm = global::Allegiance.Server.GameConfig;
using FltBot = global::Allegiance.Bot.Bot;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1138 A-06 — the zero-launch-slot carrier relaunch must give the lander its
/// <b>own</b> orientation. Native keeps the launch pose in a local
/// <c>Orientation orientationBfr</c> copy-constructed from the carrier's
/// attitude in BOTH branches (<c>FedSrv.CPP:12963</c>, the fallback keeps it
/// unchanged at <c>:12971-12976</c>, the slot branch copy-constructs at
/// <c>:12984</c>), then applies it to the lander. <see cref="Orientation"/> is a
/// reference type mutated in place by the flight model
/// (<see cref="ShipKinematics.Step"/>), so the port's fallback branch
/// (<c>newOrientation = orientation;</c>) aliased the CARRIER's attitude object
/// into an NPC lander: the lander's own flight turned the carrier, and the
/// carrier's turns dragged the lander.
/// <para>Real corpus geometry (the <c>LiveRelaunchTests</c> recipe): the
/// <c>faohshcar</c> hull carries a single <c>launch</c> frame (⇒ 0 launch
/// slots) and a bay interior at carrier-local (−10,−26,36); the lander is a
/// <c>fig22</c> cloned with exactly <c>c_habmLandOnCarrier</c>.</para>
/// </summary>
[Collection("LiveNetwork")]
public class P1138CarrierLaunchOrientationTests
{
    // XXV_simple (measured, P111): 1052 = no-station fly sector.
    private const short FlySector = 1052;
    private static readonly Vector3 FaohshcarInside = new(-10f, -26f, 36f);

    private static Cfg Config(int port = 0) => new()
    {
        ArtPath = TestArtRoot.Value,
        StaticCore = "PCore001.igc",
        Port = port,
        UpdatesPerSecond = 20,
        Games =
        [
            new Gm { Name = "P1138 Launch Pose", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] },
        ],
    };

    private static LogonRequest Request(string name) => new()
    {
        CharacterName = name, ZoneTicket = [0x01, 0x02, 0x03, 0x04],
        CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
        FedsrvVer = LogonRequest.MsgVer, Time = 761u, DwCookie = uint.MaxValue,
        CrcFileList = -1, SteamAuthTicket = new byte[16],
        SteamAuthTicketLength = 0, SteamID = 7700000000000000000ul, DrmHash = "p1138",
    };

    private static int PumpUntil(Srv server, Func<bool> done, int max)
    {
        int n = 0;
        while (!done() && n < max) { server.TickSim(); n++; Thread.Sleep(1); }
        return n;
    }

    private static Ship ServerShip(Srv server, short id) => server.Ships.First(s => s.Ship.Id == id).Ship;

    private sealed class LauncherSpawn
    {
        public Ship Carrier = null!, Lander = null!;
    }

    private static LauncherSpawn Inject(Srv server, string carrierModel, Vector3 carrierPos, Vector3 landerPos)
    {
        var sp = new LauncherSpawn();
        int n = 0;
        server.ShipSpawner = (core, mission, shipId) =>
        {
            var fly = mission.Sectors.First(s => s.Id == FlySector);
            if (n == 0)
            {
                sp.Carrier = new Ship(shipId,
                    core.HullTypes.Values.First(h => h.ModelName == carrierModel),
                    carrierPos, Vector3.Zero, Orientation.Identity) { SideId = 0 };
                mission.PlaceShip(sp.Carrier, fly);
            }
            else
            {
                var fig = core.HullTypes.Values.First(h => h.ModelName == "fig22");
                sp.Lander = new Ship(shipId,
                    fig with { HabmCapabilities = DataHullTypeIGC.HabmLandOnCarrier },
                    landerPos, Vector3.Zero, Orientation.Identity) { SideId = 0 };
                mission.PlaceShip(sp.Lander, fly);
            }
            n++;
            return n == 1 ? (sp.Carrier!, fly) : (sp.Lander!, fly);
        };
        return sp;
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Zero_slot_relaunch_gives_the_lander_its_own_orientation()
    {
        Require.Artwork();
        var server = new Srv();
        var carrierPos = new Vector3(1300f, 970f, 910f);
        var sp = Inject(server, "faohshcar", carrierPos, carrierPos + new Vector3(0f, 400f, 0f));
        server.Boot(Config());
        foreach (var m in server.Missions) m.Stage = MissionStage.Started;

        var carBot = new FltBot(); var lanBot = new FltBot();
        carBot.Connect(server.BoundPort, "CRRR"); lanBot.Connect(server.BoundPort, "LNDR");
        carBot.SendLogonRequest(Request("CRRR")); lanBot.SendLogonRequest(Request("LNDR"));
        PumpUntil(server, () => carBot.ShipAssignment is not null && lanBot.ShipAssignment is not null, 4000);
        Assert.NotNull(sp.Carrier);
        Assert.NotNull(sp.Lander);
        carBot.ResetRelaunchShips(); lanBot.ResetRelaunchShips();

        var carrier = sp.Carrier;
        var lander = sp.Lander;
        // Park the lander inside faohshcar's real bay (identity carrier attitude).
        lander.Position = carrier.Position + FaohshcarInside;
        lander.Velocity = Vector3.Zero;
        var bay = carrier.Sector!.LandingBays!.Bay(carrier.HullType);
        Assert.NotNull(bay);
        Assert.Empty(bay!.LaunchSlots);   // the zero-slot fallback branch under test
        Assert.True(carrier.InGarage(lander, 0f, bay), "lander not parked inside the faohshcar bay");

        int ticks = PumpUntil(server, () => lanBot.RelaunchShips.Count >= 1, 4000);
        Assert.True(ticks < 4000, "no fallback relaunch");

        var moved = ServerShip(server, lander.Id);
        var message = Assert.Single(lanBot.RelaunchShips);
        Assert.Equal(lander.Id, message.ShipId);
        Assert.Equal(carrier.Id, message.CarrierId);

        // The fallback keeps the carrier's ATTITUDE but must hand the lander its
        // own object (native's copy-constructed orientationBfr, FedSrv.CPP:12963).
        Assert.NotSame(carrier.Orientation, moved.Orientation);
        Assert.NotSame(carrier.Orientation, message.Orientation);
        Assert.Equal(carrier.Orientation.GetForward().X, moved.Orientation.GetForward().X, precision: 4);
        Assert.Equal(carrier.Orientation.GetForward().Y, moved.Orientation.GetForward().Y, precision: 4);
        Assert.Equal(carrier.Orientation.GetForward().Z, moved.Orientation.GetForward().Z, precision: 4);

        // Rotating the LANDER must not turn the CARRIER: with an aliased object
        // both ships shared one attitude, so this was the live corruption.
        var carrierForward = carrier.Orientation.GetForward();
        var carrierUp = carrier.Orientation.GetUp();
        moved.Orientation.Yaw(0.5f);
        var afterForward = carrier.Orientation.GetForward();
        var afterUp = carrier.Orientation.GetUp();
        Assert.Equal(carrierForward.X, afterForward.X, precision: 5);
        Assert.Equal(carrierForward.Y, afterForward.Y, precision: 5);
        Assert.Equal(carrierForward.Z, afterForward.Z, precision: 5);
        Assert.Equal(carrierUp.X, afterUp.X, precision: 5);
        Assert.Equal(carrierUp.Y, afterUp.Y, precision: 5);
        Assert.Equal(carrierUp.Z, afterUp.Z, precision: 5);

        Console.WriteLine($"P1138-A06: faohshcar (0 launch slots) relaunched ship {lander.Id} off carrier {carrier.Id} with its OWN orientation object; a 0.5 rad yaw of the lander left the carrier's attitude unchanged (FedSrv.CPP:12963,12971-12976).");
    }
}
