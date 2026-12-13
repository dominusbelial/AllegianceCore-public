using System.Reflection;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.MonoGame.Flight;
using Srv = global::Allegiance.Server.Server;
using Cfg = global::Allegiance.Server.ServerConfig;
using Gm = global::Allegiance.Server.GameConfig;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1143 A-04 — LIVE proof that the cloak bit survives an autopilot frame.
///
/// Native carries the persistent bits every frame — <c>buttonsM =
/// GetStateM() &amp; (coastButtonIGC | cloakActiveIGC)</c> (WinTrek.cpp:8234) —
/// and the autopilot plan's own write mask <c>c_maneuverButtons</c> excludes
/// <c>cloakActiveIGC</c> (Igc/common.cpp:1800-1823), so a cloaked ship stays
/// cloaked while the autopilot flies (WinTrek.cpp:8443-8444 re-sends what was
/// carried). The port's autopilot frame sent the plan's movement buttons alone
/// (Game1.FlightInput.cs, pre-P1143: <c>sentStateM = _autopilotMovementButtons;
/// </c>= 0 for the scripted law), and the server replaces <c>Ship.StateM</c>
/// wholesale from the wire stateM (Server.Dispatch.cs:2596) — which cleared
/// CloakActive and decloaked the ship mid-flight. The fix carries the latched
/// cloak bit (<see cref="FlightInput.AutopilotStateM"/>).
///
/// Sequence, over a real in-process server and the real <c>CommandControls</c>
/// path:
///  (a) the F-key frame (Translate with Cloak latched) cloaks the ship;
///  (b) an autopilot frame built exactly like the FIXED client sends it —
///      <see cref="FlightInput.AutopilotStateM"/>(0, cloakLatched: true) —
///      leaves the ship cloaked (the pre-fix frame sent stateM 0 here and
///      decloaked);
///  (c) a stateM-0 frame (the pre-fix autopilot frame) decloaks the ship,
///      demonstrating the exact mechanism the fix removes from the autopilot
///      path.
/// </summary>
[Collection("LiveNetwork")]
public sealed class P1143CloakAutopilotLiveTests
{
    private static readonly string ArtRoot =
        ExternalPaths.Resolve(ExternalResourceKind.Artwork);

    private static readonly FieldInfo ShipSpawnerField =
        typeof(Srv).GetField("ShipSpawner", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("Allegiance.Server.Server.ShipSpawner field not found");

    /// <summary>Same near-zero-draw cloak as <see cref="CloakToggleLiveTests"/>
    /// so the ship's energy pool never throttles the cloak while this test
    /// pumps sim ticks (isolating the bit carry-over from the P269 r² gate).</summary>
    private static readonly DataPartTypeIGC LowDrawCloak = new(
        Price: 9810, TimeToBuild: 440, ModelName: "bcl1gncr.igc", IconName: "",
        Name: "P1143 Autopilot Cloak Test Cloak", Description: "", GroupId: 0,
        TtbmRequired: [], TtbmEffects: [],
        Mass: 966f, Signature: 0.0f, PartId: 9821, SuccessorPartId: -1, PartMask: 983,
        InventoryLineMdl: "", Type: new DataPartTypeIGC.Cloak(
            EnergyConsumption: 0.005f, MaxCloaking: 0.994f, OnRate: 4.0f, OffRate: 4.0f,
            EngageSound: -1, DisengageSound: -1));

    private static Cfg Config() => new()
    {
        ArtPath = ArtRoot,
        StaticCore = "PCore001.igc",
        Port = 0,
        UpdatesPerSecond = 20,
        SideSelectAutoSeatSeconds = 30,
        Games =
        [
            new Gm { Name = "P1143 Autopilot Cloak", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] },
        ],
    };

    private static LogonRequest Request(string name) => new()
    {
        CharacterName = name, ZoneTicket = [0x01, 0x02, 0x03, 0x04],
        CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
        FedsrvVer = LogonRequest.MsgVer, Time = 414u, DwCookie = uint.MaxValue,
        CrcFileList = -1, SteamAuthTicket = new byte[16], SteamAuthTicketLength = 0,
        SteamID = 94130000000000002ul, DrmHash = "p1143",
    };

    private static int PumpUntil(Srv server, Func<bool> done, int max)
    {
        int n = 0;
        while (!done() && n < max) { server.TickSim(); n++; Thread.Sleep(1); }
        return n;
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void AutopilotFrame_CarriesCloakBit_ShipStaysCloaked_UntilToggledOff()
    {
        Require.Artwork();
        using var server = new Srv();
        ConnectionSession? pilot = null;
        Mission? mission = null;
        Sector? sector = null;

        ShipSpawnerField.SetValue(server, (StaticCore core, Mission m, short id) =>
        {
            mission = m;
            sector = m.Sectors[0];
            var hull = core.HullTypes.Values.First(h => h.ModelName == "faohshcar");
            var ship = new Ship(id, hull, new Vector3(0f, 0f, 0f), Vector3.Zero, Orientation.Identity)
            {
                SideId = m.Sides[0].Id,
            };
            mission.PlaceShip(ship, sector);
            return (ship, sector);
        });

        server.Boot(Config());
        foreach (var m in server.Missions) m.Stage = MissionStage.Started;

        try
        {
            pilot = new ConnectionSession();
            pilot.Connect(server.BoundPort, "p1143_pilot");
            pilot.SendLogonRequest(Request("p1143_pilot"));

            int seated = PumpUntil(server, () => pilot.World.MyShipId is { }, 4000);
            Assert.True(seated < 4000, "pilot seated");

            Ship ship = mission!.Sectors.SelectMany(s => s.Models.OfType<Ship>())
                                        .First(sh => sh.Id == pilot.World.MyShipId!.Value);

            // Mount the cloak and seed a full energy pool (same harness as
            // CloakToggleLiveTests: ChangeHull would not reset a drained pool).
            ship.MountPart(LowDrawCloak, 1, mountId: 0, fractionMounted: 255);
            ship.Energy = ship.HullType.MaxEnergy * 100f;

            // (a) The F-key frame — the REAL translator output with the cloak
            // latched, exactly what Game1 sends every frame while cloaked.
            var cloakFrame = FlightInput.Translate(new FlightInputState(
                false, false, false, false, false, false, false, false, false, false,
                Cloak: true));
            Assert.NotEqual(0, cloakFrame.StateM & ShipControlState.CloakActive);
            pilot.CommandControls(cloakFrame.Controls, cloakFrame.StateM);
            PumpUntil(server, () => ship.IsCloaked, 3000);
            Assert.True(ship.IsCloaked, "(a) the cloak engages from the client control frame");

            // (b) An autopilot frame built EXACTLY like the fixed client sends
            // it (Game1.FlightInput.cs: FlightInput.AutopilotStateM(
            // _autopilotMovementButtons, _cloakToggled); the scripted law
            // contributes 0 movement buttons). The ship must STAY cloaked —
            // native WinTrek.cpp:8234 carries the bit across this frame.
            int autopilotFrameStateM = FlightInput.AutopilotStateM(0, cloakLatched: true);
            pilot.CommandControls(ControlData.Neutral, autopilotFrameStateM);
            for (int i = 0; i < 60; i++) { server.TickSim(); Thread.Sleep(1); }   // ~3 s of sim
            Assert.True(ship.IsCloaked,
                "(b) a fixed autopilot frame (movement buttons + carried cloak bit) keeps the ship cloaked");

            // (c) The PRE-FIX autopilot frame sent stateM 0 (the plan buttons
            // alone). The server replaces Ship.StateM wholesale
            // (Server.Dispatch.cs:2596), so that frame decloaks the ship —
            // the exact mechanism A-04 removes from the autopilot path.
            pilot.CommandControls(ControlData.Neutral, 0);
            PumpUntil(server, () => !ship.IsCloaked, 3000);
            Assert.False(ship.IsCloaked,
                "(c) the old stateM-0 autopilot frame decloaks (mechanism the fix addresses)");

            Console.WriteLine($"P1143-LIVE: ship {ship.Id} cloak survived the autopilot frame " +
                $"(stateM=0x{autopilotFrameStateM:X}) and fell only on the old stateM=0 frame.");
        }
        finally
        {
            pilot?.Dispose();
        }
    }
}
