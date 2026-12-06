using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Allegiance.Bot;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Srv = Allegiance.Server.Server;

namespace RsOracle.Runner;

/// <summary>
/// RS-H11 — capture the real server→client EXPORT(26) stream of one running C#
/// server and write one positive fixture per object subtype.
///
/// The server is the production <see cref="Srv.Boot"/> path on a v1 config
/// (`v1/exports.json`), with three real headless client peers
/// (<see cref="Bot"/>) on the real TCP transport. The server's own capture sink
/// (<see cref="CaptureStream"/>, `ServerConfig.CapturePath`,
/// `Server.Lifecycle.cs:1149-1203`) writes every packet it sends with its
/// direction marker, so the fixture bytes are exactly what went on the wire.
/// Mine/probe/building-effect exports are triggered through the same public Sim
/// entry points the existing live wire tests use (<c>Ship.DeployMine</c>,
/// <c>Ship.DeployProbe</c>, <c>Sector.StartBuildingEffect</c>).
///
///   capture --config PATH --capture PATH --out FIXTURE --seed N --oracle-sha HEX
/// </summary>
internal static class ExportCapture
{
    private const int TickBudget = 4000;
    private const short OtShip = 0;
    private const short OtStation = 1;
    private const short OtMine = 3;
    private const short OtProbe = 4;
    private const short OtAsteroid = 5;
    private const short OtWarp = 7;
    private const short OtBuildingEffect = 11;
    private const short OtCluster = 13;

    public static int Run(Dictionary<string, string?> map)
    {
        string configPath = Required(map, "config");
        string capturePath = Required(map, "capture");
        string outPath = Required(map, "out");
        string oracleSha = Required(map, "oracle-sha");
        int seed = int.Parse(Required(map, "seed"), System.Globalization.CultureInfo.InvariantCulture);

        if (File.Exists(capturePath)) File.Delete(capturePath);
        var config = ConfigBoot.Load(configPath, seed);
        config.CapturePath = capturePath;

        using var server = new Srv { SimulationRandom = new Random(seed) };
        server.Boot(config);
        // P180 — the exports under test are the Started-mission sync; bypass the
        // ready-up lobby exactly as the live wire tests do.
        foreach (var game in server.Missions) game.Stage = MissionStage.Started;

        // The side-join sync exports only objects the joining side has SEEN
        // (Server.Lobby.cs:5570-5601). A real client's first live scanner tick
        // latches those per-side flags; the capture latches every warp visible to
        // both sides here so the same join burst carries an OT_warp export.
        foreach (var game in server.Missions)
            foreach (var seeSector in game.Sectors)
                foreach (var warp in seeSector.Warps)
                {
                    warp.SideVisibility.SetSideVisibility(0, true);
                    warp.SideVisibility.SetSideVisibility(1, true);
                }

        // Three real peers, round-robin sides 0,1,0 — a guaranteed same-side
        // pair plus a cross-side peer. The logon flow is the real client order
        // (LOGONACK -> POSITION_REQ -> SET_CLUSTER), as the RS-H05b population
        // drives it.
        var bots = new[]
        {
            new Bot { AutoSelectSideAfterLogon = false, RetainRawCombatUpdates = false },
            new Bot { AutoSelectSideAfterLogon = false, RetainRawCombatUpdates = false },
            new Bot { AutoSelectSideAfterLogon = false, RetainRawCombatUpdates = false },
        };
        short[] requested = [0, 1, 0];
        var loggedOn = new bool[bots.Length];
        var sideSent = new bool[bots.Length];
        int seatTicks = 0;
        while (bots.Any(b => b.ShipAssignment is null) && seatTicks++ < TickBudget)
        {
            for (int i = 0; i < bots.Length; i++)
            {
                var bot = bots[i];
                if (!bot.Connected) { bot.Connect(server.BoundPort, $"rs-h11-{i}"); continue; }
                if (bot.Ack is null)
                {
                    if (!loggedOn[i]) { bot.SendLogonRequest(Request($"rs-h11-{i}")); loggedOn[i] = true; }
                    continue;
                }
                if (!sideSent[i]) { bot.SendPositionReq(requested[i]); sideSent[i] = true; }
            }
            server.TickSim();
            Thread.Sleep(1);
        }
        if (bots.Any(b => b.ShipAssignment is null))
            throw new InvalidOperationException("peers did not seat within the tick budget");

        // Round-robin sides 0,1,0 give a guaranteed same-side pair plus a
        // cross-side peer.
        var sides = bots
            .Select(b => server.Ships.FirstOrDefault(s => s.Ship.Id == b.ShipAssignment!.Ship.ShipId)?.Ship.SideId ?? -1)
            .ToArray();
        int subject = -1, observer = -1;
        for (int i = 0; i < bots.Length && subject < 0; i++)
            for (int j = 0; j < bots.Length; j++)
                if (j != i && sides[j] == sides[i] && sides[i] >= 0) { subject = i; observer = j; break; }
        if (subject < 0) throw new InvalidOperationException("no same-side pair among the three peers");

        short subjectId = bots[subject].ShipAssignment!.Ship.ShipId;
        var layer = server.Ships.First(s => s.Ship.Id == subjectId).Ship;
        var mission = layer.Mission ?? throw new InvalidOperationException("deployer has no mission");

        // The observer must hold the deployer's ship EXPORT first (the server
        // withholds same-side mine/probe sends until it does).
        PumpUntil(server, () => bots[observer].Exports.Any(e => e.ShipId == subjectId), TickBudget);

        // Fresh seats start docked in the hangar; undock so the deployer flies.
        bots[subject].SendDocked();
        PumpUntil(server, () => layer.StationId is null, TickBudget);

        double now = mission.LastUpdate;
        var mineType = mission.Core.MineTypes.Values.OrderBy(t => t.ExpendableTypeId).First();
        var probeType = mission.Core.ProbeTypes.Values.OrderBy(t => t.ExpendableTypeId).First();
        layer.DeployMine(mineType, now);
        layer.DeployProbe(probeType, now);
        PumpUntil(server, () => bots[observer].MineExports.Count > 0
            && bots[observer].ProbeExports.Count > 0, TickBudget);

        // A build start in the deployer's sector, with the rock visible to the
        // cross-side peer so both sides receive the OT_buildingEffect export.
        var sector = layer.Sector ?? throw new InvalidOperationException("deployer is not flying");
        var stationType = mission.Core.StationTypes.Values.First();
        var rock = new Asteroid(new DataAsteroidIGC(
            Signature: 1.0f,
            Position: [701f, 852f, 693f], Up: [0f, 1f, 0f], Forward: [1f, 0f, 0f],
            Rotation: [0f, 0f, 0f, 1f], Ore: 0f, OreMax: 0f,
            AabmCapabilities: stationType.AabmBuild, AsteroidId: 7901, HitPoints: 0f,
            Radius: 60, ModelName: "roid.mdl", TextureName: "", IconName: "",
            ClusterId: sector.Id, Name: "ROID_7901", Fraction: 0));
        mission.PlaceAsteroid(rock, sector);
        var hull = mission.Core.HullTypes.Values.OrderBy(h => h.HullId).First();
        var builder = new Ship(9961, hull, new Vector3(-350f, -390f, -410f), Vector3.Zero,
            Orientation.Identity) { SideId = sides[subject] };
        mission.PlaceShip(builder, sector);
        rock.SideVisibility.SetSideVisibility(1, true);
        sector.StartBuildingEffect(builder, rock, stationType, mission.LastUpdate);
        PumpUntil(server, () => bots.All(b => b.BuildingEffectExports.Count > 0), TickBudget);
        for (int i = 0; i < 20; i++) { server.TickSim(); Thread.Sleep(1); }

        server.Dispose();
        if (!File.Exists(capturePath)) throw new InvalidOperationException("the server wrote no capture");
        byte[] capture = File.ReadAllBytes(capturePath);
        var parsed = CaptureStream.ReadAll(capture);
        if (parsed.Truncated)
            throw new InvalidOperationException($"capture did not end on a frame boundary: {parsed.Diagnostic}");

        var frames = Extract(parsed);
        foreach (short objectType in new[]
        {
            OtShip, OtStation, OtMine, OtProbe, OtAsteroid, OtWarp, OtBuildingEffect, OtCluster,
        })
            if (!frames.ContainsKey(objectType))
                throw new InvalidOperationException($"no EXPORT frame for objecttype {objectType} in the capture");

        var fixture = new Dictionary<string, object?>
        {
            ["schema"] = "rs-export-26-frames/1",
            ["provenance"] = new Dictionary<string, object?>
            {
                ["server"] = "production Server.Boot(config) on v1/exports.json",
                ["capture"] = "the server's own capture sink (CaptureStream 'S' frames, ServerConfig.CapturePath)",
                ["configPath"] = "tools/rs-oracle/runner/v1/exports.json",
                ["configSha256"] = Sha256(File.ReadAllBytes(configPath)),
                ["captureSha256"] = Sha256(capture),
                ["oracleSha"] = oracleSha,
                ["seed"] = seed,
                ["peers"] = bots.Length,
                ["sentPackets"] = parsed.Frames.Count(f => f.Direction == CaptureDirection.Send),
                ["note"] = "raw capture stays outside the repo (allegiance-evidence); this file carries the hashes and the EXPORT frames only",
            },
            ["frames"] = frames.Values.OrderBy(f => f["objectType"]!.ToString(), StringComparer.Ordinal).ToArray(),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllBytes(outPath, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fixture,
            new JsonSerializerOptions { WriteIndented = true }) + "\n"));
        Console.WriteLine($"EXPORT frames: {frames.Count} subtype(s), {string.Join(", ", frames.Keys.OrderBy(k => k))}");
        return frames.Count == 8 ? 0 : 1;
    }

    private static Dictionary<short, Dictionary<string, object?>> Extract(CaptureParseResult parsed)
    {
        var frames = new Dictionary<short, Dictionary<string, object?>>();
        int packetIndex = 0;
        foreach (var frame in parsed.Frames)
        {
            if (frame.Direction != CaptureDirection.Send) continue;
            packetIndex++;
            byte[][] messages;
            try { messages = FedPacket.Unpack(frame.Packet); }
            catch (FedCrcException) { continue; }
            foreach (var message in messages)
            {
                if (message.Length < 12) continue;
                if (BitConverter.ToUInt16(message, 2) != 26) continue;
                short objectType = BitConverter.ToInt16(message, 8);
                if (frames.ContainsKey(objectType)) continue;
                frames[objectType] = new Dictionary<string, object?>
                {
                    ["subtype"] = objectType switch
                    {
                        OtShip => "OT_ship",
                        OtStation => "OT_station",
                        OtMine => "OT_mine",
                        OtProbe => "OT_probe",
                        OtAsteroid => "OT_asteroid",
                        OtWarp => "OT_warp",
                        OtBuildingEffect => "OT_buildingEffect",
                        OtCluster => "OT_cluster",
                        _ => "unhandled",
                    },
                    ["objectType"] = objectType,
                    ["length"] = message.Length,
                    ["hex"] = Convert.ToHexStringLower(message),
                    ["sentPacket"] = packetIndex,
                };
            }
        }
        return frames;
    }

    private static LogonRequest Request(string name) => new()
    {
        CharacterName = name, ZoneTicket = [1, 2, 3, 4],
        CDKey = "rs-h11-fixture-bearer", MissionPassword = "pw",
        FedsrvVer = LogonRequest.MsgVer, Time = 941u, DwCookie = uint.MaxValue,
        CrcFileList = -1, SteamAuthTicket = new byte[16], SteamAuthTicketLength = 0,
        SteamID = 9430000000000000000ul, DrmHash = "rs-h11",
    };

    private static int PumpUntil(Srv server, Func<bool> done, int max)
    {
        int n = 0;
        while (!done() && n < max) { server.TickSim(); n++; Thread.Sleep(1); }
        return n;
    }

    private static string Required(Dictionary<string, string?> map, string key) =>
        map.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new ArgumentException($"--{key} is required");

    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
