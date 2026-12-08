// RS-H61 export differential driver (C# arm).
//
// Runs a scripted tape against the UNCHANGED production server sweeps, then
// prints the canonical per-recipient frame trace that
// `tools/rs-export-oracle/check.py` compares against the Rust arm
// (`tools/rs-export-oracle/main.rs`).
//
// The world is synthetic (no corpus, no private data): a bare `Server` whose
// mission is assembled from a synthetic core, the CP132 visibility flags set by
// the tape, and peers seeded through the P603 test seam. Every sweep and every
// message builder is the production one, reached by reflection because the
// Server's broadcast members are private — the same discipline every rs-*-oracle
// uses. The frames are captured from the REAL `BroadcastPublisher` sink, so the
// trace is the production offer order.

using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

internal static class Program
{
    internal const BindingFlags F = BindingFlags.Instance | BindingFlags.Static
        | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly Type ServerType = typeof(Allegiance.Server.Server);
    private static readonly Assembly ServerAssembly = ServerType.Assembly;
    private static readonly List<string> Trace = new();
    private static readonly List<(uint Peer, byte[] Bytes)> Frames = new();
    private static readonly StringBuilder Out = new();

    private sealed class PeerSpec
    {
        public uint Conn;
        public int Ship;
        public int Sector;
        public short Side;
        public string Name;
    }

    private sealed class Spec
    {
        public string Kind;
        public short Id;
        public int Sector;
        public short Side;
        public Ship Ship;
        public Station Station;
        public Asteroid Rock;
        public ResolvedWarp Warp;
        public Probe Probe;
        public Mine Mine;
        public Treasure Treasure;
    }

    private static Mission _mission;
    private static readonly Dictionary<short, Ship> Ships = new();
    private static readonly Dictionary<short, Station> Stations = new();
    private static readonly Dictionary<short, Asteroid> Rocks = new();
    private static readonly Dictionary<short, ResolvedWarp> Warps = new();
    private static readonly Dictionary<short, Probe> Probes = new();
    private static readonly Dictionary<short, Mine> Mines = new();
    private static readonly Dictionary<short, Treasure> Treasures = new();
    private static readonly Dictionary<(string Kind, short Id), Spec> All = new();
    private static readonly List<PeerSpec> Peers = new();
    private static readonly List<(string Kind, short Id)> ModelOrder = new();
    private static Allegiance.Server.Server _server;
    private static bool _gate = true;

    private static object Invoke(string name, params object[] args)
        => ServerType.GetMethod(name, F)!.Invoke(_server, args);

    private static void SetField(string name, object value)
        => ServerType.GetField(name, F)!.SetValue(_server, value);

    private static object GetField(string name)
        => ServerType.GetField(name, F)!.GetValue(_server);

    /// <summary>`client <port> <side> <name>`: drive the UNCHANGED client
    /// (`Allegiance.Core.Transport.TcpTransport` plus the shipped encoders)
    /// through logon and a side choice, then print everything received after the
    /// join for `live.py` to compare against the C# server's export bytes.</summary>
    private sealed class LiveClient : ITransportSite
    {
        private readonly TcpTransport _transport;
        private readonly ConcurrentQueue<(ushort Fmid, string Hex)> _frames = new();

        internal LiveClient() => _transport = new TcpTransport(this);

        internal void Connect(ushort port, string name)
            => _transport.Join("127.0.0.1", port, name);

        internal void Send(byte[] message)
            => _transport.Send(ConnectionId.Server, FedPacket.Pack(new[] { message }), guaranteed: true);

        internal JsonArray Dump()
        {
            var array = new JsonArray();
            foreach (var (fmid, hex) in _frames)
                array.Add(new JsonObject { ["fmid"] = (int)fmid, ["hex"] = hex });
            return array;
        }

        public void OnPeerJoined(ConnectionId id, string name) { }
        public void OnPeerLeft(ConnectionId id) { }
        public void OnSessionLost() { }

        public void OnReceive(ConnectionId from, ReadOnlySpan<byte> data)
        {
            byte[][] messages;
            try { messages = FedPacket.Unpack(data); }
            catch (FedCrcException) { return; }
            foreach (var message in messages)
            {
                ushort fmid;
                try { fmid = FedMessageHeader.Read(message).Fmid; }
                catch (ArgumentException) { continue; }
                _frames.Enqueue((fmid, Convert.ToHexString(message).ToLowerInvariant()));
            }
        }

        internal void Dispose() => _transport.Shutdown();
    }

    private static int ClientMode(string portText, short side, string name)
    {
        var console = Console.Out;
        var client = new LiveClient();
        try
        {
            client.Connect(ushort.Parse(portText), name);
            client.Send(new LogonRequest
            {
                CharacterName = name,
                FedsrvVer = LogonRequest.MsgVer,
                Time = 100,
                DwCookie = uint.MaxValue,
                CrcFileList = -1,
            }.Encode());
            WaitUntil(() => _clientFrames(client, 2) > 0, 5000);
            client.Send(new PositionReq { SideId = side }.Encode());
            WaitUntil(() => _clientFrames(client, 128) > 0, 5000);
            Thread.Sleep(1500);          // let the export feed land
            client.Send(new Logoff().Encode());
            Thread.Sleep(300);
        }
        finally
        {
            client.Dispose();
        }
        console.Write(client.Dump().ToJsonString());
        return 0;
    }

    private static int _clientFrames(object client, int fmid)
    {
        var frames = (ConcurrentQueue<(ushort Fmid, string Hex)>)client.GetType()
            .GetField("_frames", F)!.GetValue(client)!;
        return frames.Count(f => f.Fmid == fmid);
    }

    private static void WaitUntil(Func<bool> condition, int millis)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(millis);
        while (DateTime.UtcNow < deadline && !condition()) Thread.Sleep(5);
    }

    /// <summary>Item 5 — the sweep-cost bench (`bench <sides> <ships> <ticks>`):
    /// a synthetic world where every ship is seen by every other side and each
    /// side has one seated peer, timed over whole begin/sweep/complete/flush
    /// ticks. Report only.</summary>
    private static int BenchMode(int sides, int ships, int ticks)
    {
        Console.SetOut(TextWriter.Null);
        var elements = new List<byte>();
        var records = new List<IgcRecord>();
        void AddRecord(IgcObjectType type, byte[] payload)
        {
            records.Add(new IgcRecord(type, payload.Length, elements.Count));
            elements.AddRange(payload);
        }
        AddRecord(IgcObjectType.Constants, new byte[1760]);
        var sideSpecs = new List<SideSpec>();
        for (short side = 0; side < sides; side++)
        {
            var civ = new byte[268];
            for (int k = 0; k < 25; k++) BitConverter.TryWriteBytes(civ.AsSpan(160 + 4 * k), 1.0f);
            BitConverter.TryWriteBytes(civ.AsSpan(262), side);
            AddRecord(IgcObjectType.Civilization, civ);
            sideSpecs.Add(new SideSpec(side, $"Team{side}", side));
        }
        var core = StaticCore.Load(new IgcFile
        {
            Wrapper = IgcWrapper.VersionAndDataSize, Version = 1, Body = elements.ToArray(),
            BodyLength = elements.Count, BytesConsumed = elements.Count, Records = [.. records],
        });
        var clusterData = new byte[DataClusterIGC.Size];
        BitConverter.TryWriteBytes(clusterData.AsSpan(28), (short)0);
        _mission = Mission.Assemble(core,
            MissionMap.FromLists([DataClusterIGC.Decode(clusterData)], [], [], []), sideSpecs,
            new NullIgcSite(), initialTime: 1000.0);
        _mission.Stage = MissionStage.Started;

        var hull = DataHullTypeIGC.Decode(new byte[DataHullTypeIGC.Size]);
        for (int index = 0; index < ships; index++)
        {
            short id = (short)(index + 1);
            short side = (short)(index % sides);
            var ship = new Ship(id, hull with { HullId = (short)(4000 + index) },
                new Vector3(index * 10f, 0f, 0f), Vector3.Zero, Orientation.Identity)
            { SideId = side };
            _mission.PlaceShip(ship, _mission.Sectors[0]);
            for (short other = 0; other < sides; other++)
            {
                if (other == side) continue;
                ship.SideVisibility.SetSideVisibility(other, true);
                ship.SideVisibility.SetLastSpotter(other, 0, id);
            }
            Ships[id] = ship;
            All[("ship", id)] = new Spec { Kind = "ship", Id = id, Sector = 0, Side = side, Ship = ship };
        }
        for (short side = 0; side < sides; side++)
        {
            short id = (short)(side + 1);
            Peers.Add(new PeerSpec { Conn = (uint)(side + 1), Ship = id, Sector = 0, Side = side, Name = "bench" });
        }

        _server = new Allegiance.Server.Server();
        ServerType.GetField("_missions", F)!.SetValue(_server, new List<Mission> { _mission });
        SetField("_broadcastShipStatusChangeGate", true);
        SetField("_broadcastSnapshotEnabled", true);
        SetField("_broadcastEncodeOnceEnabled", true);
        SetField("_broadcastPublisher", BuildPublisher());
        SeedPeers();

        void Tick(long tick)
        {
            SetField("_loopIterations", tick);
            Invoke("BeginBroadcastSnapshot");
            Invoke("SweepCrossSideExports");
            Invoke("SweepCrossSideMineExports");
            Invoke("SweepCrossSideDiscoveryExports");
            Invoke("SweepCrossSideShipStatuses");
            Invoke("CompleteBroadcastSnapshot");
            Invoke("FlushBroadcastSnapshots");
            lock (Frames) Frames.Clear();
        }
        for (long tick = 0; tick < 100; tick++) Tick(tick);
        long allocated = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (long tick = 100; tick < 100 + ticks; tick++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Tick(tick);
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
        }
        watch.Stop();
        Console.Error.WriteLine(
            $"bench sides={sides} ships={ships} ticks={ticks} " +
            $"ns_per_tick={watch.Elapsed.TotalNanoseconds / ticks:0} bytes_per_tick={allocated / ticks}");
        return 0;
    }

    private static void Main(string[] args)
    {
        if (args.Length >= 3 && args[0] == "bench")
        {
            Environment.Exit(BenchMode(int.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3])));
            return;
        }
        if (args.Length >= 3 && args[0] == "client")
        {
            Environment.Exit(ClientMode(args[1], short.Parse(args[2]), args.Length > 3 ? args[3] : "ExpPilot"));
            return;
        }
        var console = Console.Out;
        Console.SetOut(TextWriter.Null); // the sweeps' own logs must not reach the trace
        var root = JsonDocument.Parse(File.ReadAllBytes(args[0])).RootElement;
        BuildWorld(root);

        _server = new Allegiance.Server.Server();
        ServerType.GetField("_missions", F)!.SetValue(_server, new List<Mission> { _mission });
        _gate = root.TryGetProperty("gate", out var gateEl) ? gateEl.GetBoolean() : true;
        SetField("_broadcastShipStatusChangeGate", _gate);
        SetField("_broadcastSnapshotEnabled", true);
        // Production default (broadcast.encodeOnce) — the identity packet cache
        // is only live with it on (`ReuseBroadcastBuffers`).
        SetField("_broadcastEncodeOnceEnabled", true);
        SetField("_broadcastPublisher", BuildPublisher());
        SeedPeers();

        foreach (var step in root.GetProperty("steps").EnumerateArray())
        {
            RunStep(step);
        }

        Out.Append($"stats fmid26={_counts.GetValueOrDefault(26)} fmid6={_counts.GetValueOrDefault(6)} fmid90={_counts.GetValueOrDefault(90)} fmid28={_counts.GetValueOrDefault(28)} fmid10={_counts.GetValueOrDefault(10)} cache={CacheCount()}\n");
        console.Write(Out.ToString());
        console.Flush();
    }

    // ── world ─────────────────────────────────────────────────────────────

    private static void BuildWorld(JsonElement root)
    {
        var elements = new List<byte>();
        var records = new List<IgcRecord>();
        void AddRecord(IgcObjectType type, byte[] payload)
        {
            records.Add(new IgcRecord(type, payload.Length, elements.Count));
            elements.AddRange(payload);
        }
        AddRecord(IgcObjectType.Constants, new byte[1760]);
        var sideSpecs = new List<SideSpec>();
        int sides = root.TryGetProperty("sides", out var s) ? s.GetInt32() : 2;
        for (short side = 0; side < sides; side++)
        {
            var civ = new byte[268];
            for (int k = 0; k < 25; k++) BitConverter.TryWriteBytes(civ.AsSpan(160 + 4 * k), 1.0f);
            BitConverter.TryWriteBytes(civ.AsSpan(262), side);
            AddRecord(IgcObjectType.Civilization, civ);
            sideSpecs.Add(new SideSpec(side, $"Team{side}", side));
        }
        var core = StaticCore.Load(new IgcFile
        {
            Wrapper = IgcWrapper.VersionAndDataSize,
            Version = 1,
            Body = elements.ToArray(),
            BodyLength = elements.Count,
            BytesConsumed = elements.Count,
            Records = [.. records],
        });
        int sectorCount = root.TryGetProperty("sectors", out var sc) ? sc.GetInt32() : 1;
        var clusters = Enumerable.Range(0, sectorCount).Select(id =>
        {
            var b = new byte[DataClusterIGC.Size];
            BitConverter.TryWriteBytes(b.AsSpan(28), (short)id);
            return DataClusterIGC.Decode(b);
        }).ToArray();
        _mission = Mission.Assemble(core, MissionMap.FromLists(clusters, [], [], []), sideSpecs,
            new NullIgcSite(), initialTime: 1000.0);
        _mission.Stage = root.TryGetProperty("stage", out var stage) && stage.GetString() == "stopped"
            ? MissionStage.NotStarted : MissionStage.Started;

        foreach (var el in Array(root, "ships"))
        {
            var hull = DataHullTypeIGC.Decode(new byte[DataHullTypeIGC.Size]) with
            {
                HullId = (short)el.GetProperty("hull").GetInt32(),
                Length = el.TryGetProperty("length", out var len) ? len.GetSingle() : 0f,
            };
            var pos = Vec3(el.GetProperty("position"));
            var ship = new Ship((short)el.GetProperty("id").GetInt32(), hull,
                new Vector3(pos[0], pos[1], pos[2]), Vector3.Zero, Orientation.Identity)
            {
                SideId = Side(el),
                IsNpc = el.TryGetProperty("npc", out var npc) && npc.GetBoolean(),
            };
            _mission.PlaceShip(ship, _mission.Sectors[Sector(el)]);
            if (el.TryGetProperty("cloak", out var cloak)) SetCloak(ship, cloak.GetSingle());
            if (el.TryGetProperty("station", out var stationEl)) ship.StationId = (short)stationEl.GetInt32();
            if (el.TryGetProperty("exp", out var exp))
                typeof(Ship).GetField("_experience", F)!.SetValue(ship, exp.GetSingle());
            if (el.TryGetProperty("loadout", out var loadout))
                typeof(Ship).GetProperty("LoadoutVersion", F)!.SetValue(ship, loadout.GetInt64());
            if (el.TryGetProperty("parts", out var parts))
                foreach (var part in parts.EnumerateArray())
                    ship.MountPart(PartType((short)part.GetProperty("part").GetInt32()),
                        (short)part.GetProperty("amount").GetInt32(),
                        (byte)part.GetProperty("mount").GetInt32(), 0);
            var spec = new Spec { Kind = "ship", Id = ship.Id, Sector = Sector(el), Side = ship.SideId ?? -1, Ship = ship };
            Ships[ship.Id] = ship;
            All[(spec.Kind, spec.Id)] = spec;
        }
        foreach (var el in Array(root, "stations"))
        {
            var data = DataStationIGC.Decode(new byte[DataStationIGC.Size]) with
            {
                Position = Vec3(el.GetProperty("position")),
                Up = Vec3(el.GetProperty("up")),
                Forward = Vec3(el.GetProperty("forward")),
                Rotation = Vec4(el.GetProperty("rotation")),
                ClusterId = (short)el.GetProperty("sector").GetInt32(),
                SideId = Side(el),
                StationId = (short)el.GetProperty("id").GetInt32(),
                StationTypeId = (short)el.GetProperty("type").GetInt32(),
                BpHull = el.TryGetProperty("bp_hull", out var bp) ? (byte)bp.GetInt32() : (byte)0,
                BpShield = el.TryGetProperty("bp_shield", out var bps) ? (byte)bps.GetInt32() : (byte)0,
                Name = el.TryGetProperty("name", out var name) ? name.GetString() : "",
            };
            var type = DataStationTypeIGC.Decode(new byte[DataStationTypeIGC.Size]);
            var station = new Station(data, type);
            _mission.PlaceStation(station, _mission.Sectors[el.GetProperty("sector").GetInt32()]);
            if (el.TryGetProperty("stale", out var stale))
                foreach (var side in stale.EnumerateArray()) station.StaleRockSides.Add((short)side.GetInt32());
            if (el.TryGetProperty("consumed", out var consumed))
                typeof(Station).GetProperty("ConsumedAsteroid", F)!.SetValue(station, Rocks[(short)consumed.GetInt32()]);
            var spec = new Spec { Kind = "station", Id = station.StationId, Sector = Sector(el), Side = station.SideId, Station = station };
            Stations[station.StationId] = station;
            All[(spec.Kind, spec.Id)] = spec;
        }
        foreach (var el in Array(root, "asteroids"))
        {
            var data = DataAsteroidIGC.Decode(new byte[DataAsteroidIGC.Size]) with
            {
                Signature = el.TryGetProperty("signature", out var sig) ? sig.GetSingle() : 0f,
                Position = Vec3(el.GetProperty("position")),
                Up = [0f, 1f, 0f],
                Forward = [1f, 0f, 0f],
                Rotation = [0f, 0f, 0f, 1f],
                Ore = el.TryGetProperty("ore", out var ore) ? ore.GetSingle() : 0f,
                OreMax = el.TryGetProperty("ore_max", out var oreMax) ? oreMax.GetSingle() : 0f,
                AabmCapabilities = el.TryGetProperty("aabm", out var aabm) ? (short)aabm.GetInt32() : (short)0,
                AsteroidId = (short)el.GetProperty("id").GetInt32(),
                HitPoints = el.TryGetProperty("hp", out var hp) ? hp.GetSingle() : 0f,
                Radius = (short)el.GetProperty("radius").GetInt32(),
                ModelName = Str(el, "model"),
                TextureName = Str(el, "texture"),
                IconName = Str(el, "icon"),
                ClusterId = (short)el.GetProperty("sector").GetInt32(),
                Name = Str(el, "name"),
                Fraction = el.TryGetProperty("fraction", out var fraction) ? (byte)fraction.GetInt32() : (byte)0,
            };
            var rock = new Asteroid(data);
            _mission.PlaceAsteroid(rock, _mission.Sectors[el.GetProperty("sector").GetInt32()]);
            var spec = new Spec { Kind = "asteroid", Id = rock.Data.AsteroidId, Sector = Sector(el), Side = -1, Rock = rock };
            Rocks[rock.Data.AsteroidId] = rock;
            All[(spec.Kind, spec.Id)] = spec;
        }
        foreach (var el in Array(root, "warps"))
        {
            var data = DataWarpIGC.Decode(new byte[DataWarpIGC.Size]) with
            {
                WarpId = (short)el.GetProperty("id").GetInt32(),
                DestinationId = (short)el.GetProperty("destination").GetInt32(),
                Radius = (short)el.GetProperty("radius").GetInt32(),
                Position = Vec3(el.GetProperty("position")),
                Forward = [1f, 0f, 0f],
                Rotation = [0f, 0f, 0f, 1f],
                Signature = el.TryGetProperty("signature", out var sig) ? sig.GetSingle() : 0f,
                ClusterId = (short)el.GetProperty("sector").GetInt32(),
                Name = Str(el, "name"),
                TextureName = Str(el, "texture"),
                IconName = Str(el, "icon"),
            };
            var warp = new ResolvedWarp(data, _mission.Sectors[el.GetProperty("sector").GetInt32()]);
            _mission.AddWarp(warp);
            ((IList)typeof(Sector).GetField("_warps", F)!.GetValue(
                _mission.Sectors[el.GetProperty("sector").GetInt32()])!).Add(warp);
            var spec = new Spec { Kind = "warp", Id = warp.Warp.WarpId, Sector = Sector(el), Side = -1, Warp = warp };
            Warps[warp.Warp.WarpId] = warp;
            All[(spec.Kind, spec.Id)] = spec;
        }
        foreach (var el in Array(root, "probes"))
        {
            var type = DataProbeTypeIGC.Decode(new byte[DataProbeTypeIGC.Size]) with
            {
                ExpendableTypeId = (short)el.GetProperty("type").GetInt32(),
            };
            var sector = _mission.Sectors[el.GetProperty("sector").GetInt32()];
            var probePos = Vec3(el.GetProperty("position"));
            var probe = new Probe((short)el.GetProperty("id").GetInt32(), sector, type,
                new Vector3(probePos[0], probePos[1], probePos[2]), 1000.0, Side(el),
                el.TryGetProperty("launcher", out var pl) ? Ships[(short)pl.GetInt32()] : null);
            if (el.TryGetProperty("target", out var target))
                probe.Target = target[0].GetInt32() == 4
                    ? Probes[(short)target[1].GetInt32()]
                    : Ships[(short)target[1].GetInt32()];
            sector.Add(probe);
            var spec = new Spec { Kind = "probe", Id = probe.Id, Sector = Sector(el), Side = probe.SideId ?? -1, Probe = probe };
            Probes[probe.Id] = probe;
            All[(spec.Kind, spec.Id)] = spec;
        }
        foreach (var el in Array(root, "mines"))
        {
            var type = DataMineTypeIGC.Decode(new byte[DataMineTypeIGC.Size]) with
            {
                ExpendableTypeId = (short)el.GetProperty("type").GetInt32(),
            };
            var sector = _mission.Sectors[el.GetProperty("sector").GetInt32()];
            var launcher = el.TryGetProperty("launcher", out var l) ? Ships[(short)l.GetInt32()] : null;
            var minePos = Vec3(el.GetProperty("position"));
            var mine = new Mine((short)el.GetProperty("id").GetInt32(), sector, type,
                new Vector3(minePos[0], minePos[1], minePos[2]), 1000.0, launcher);
            if (el.TryGetProperty("fraction", out var fraction))
                typeof(Mine).GetField("_fraction", F)!.SetValue(mine, fraction.GetSingle());
            sector.Add(mine);
            var spec = new Spec { Kind = "mine", Id = mine.Id, Sector = Sector(el), Side = mine.SideId ?? -1, Mine = mine };
            Mines[mine.Id] = mine;
            All[(spec.Kind, spec.Id)] = spec;
        }
        foreach (var el in Array(root, "treasures"))
        {
            var sector = _mission.Sectors[el.GetProperty("sector").GetInt32()];
            var position = Vec3(el.GetProperty("position"));
            double created = el.TryGetProperty("created", out var c) ? c.GetDouble() : 0;
            var data = new DataTreasureIGC(position, Vec3(el.GetProperty("velocity")),
                el.TryGetProperty("lifespan", out var life) ? life.GetSingle() : 0f,
                (uint)(created * 1000), (short)el.GetProperty("id").GetInt32(),
                (short)el.GetProperty("id").GetInt32(), (short)el.GetProperty("sector").GetInt32(),
                (short)el.GetProperty("amount").GetInt32(),
                (TreasureCode)(el.TryGetProperty("code", out var code) ? code.GetInt32() : 0), false);
            var treasure = new Treasure(data.ObjectId, sector, data, created, _mission);
            sector.Add(treasure);
            var spec = new Spec { Kind = "treasure", Id = treasure.Id, Sector = Sector(el), Side = -1, Treasure = treasure };
            Treasures[treasure.Id] = treasure;
            All[(spec.Kind, spec.Id)] = spec;
        }
        foreach (var el in Array(root, "asteroids"))
        {
            if (!el.TryGetProperty("effect", out var effectEl)) continue;
            var rock = Rocks[(short)el.GetProperty("id").GetInt32()];
            var builder = Ships[(short)effectEl.GetProperty("builder").GetInt32()];
            var type = DataStationTypeIGC.Decode(new byte[DataStationTypeIGC.Size]) with
            {
                Radius = effectEl.GetProperty("radius_station").GetSingle(),
            };
            double startSeconds = effectEl.GetProperty("time").GetDouble() / 1000.0;
            var effect = new BuildingEffect(rock, builder, type, Side(el),
                completionTime: startSeconds + BuildingEffect.BuildDuration);
            typeof(Asteroid).GetProperty("BuildingEffect", F)!.SetValue(rock, effect);
        }
        foreach (var el in Array(root, "model_order"))
            ModelOrder.Add((el.GetProperty("kind").GetString(), (short)el.GetProperty("id").GetInt32()));
        foreach (var el in Array(root, "peers"))
        {
            Peers.Add(new PeerSpec
            {
                Conn = (uint)el.GetProperty("conn").GetUInt32(),
                Ship = el.GetProperty("ship").GetInt32(),
                Sector = el.TryGetProperty("sector", out var sct) ? sct.GetInt32() : 0,
                Side = Side(el),
                Name = Str(el, "name"),
            });
        }
    }

    private static DataPartTypeIGC PartType(short partId)
        => new(Price: 0, TimeToBuild: 0, ModelName: "", IconName: "", Name: $"part{partId}",
            Description: "", GroupId: 0, TtbmRequired: [], TtbmEffects: [], Mass: 0, Signature: 0,
            PartId: partId, SuccessorPartId: -1, PartMask: 0, InventoryLineMdl: "",
            Type: new DataPartTypeIGC.Pack(0, 1));

    private static IEnumerable<JsonElement> Array(JsonElement root, string name)
        => root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Array
            ? el.EnumerateArray().ToArray() : System.Array.Empty<JsonElement>();

    private static int Sector(JsonElement el) => el.TryGetProperty("sector", out var s) ? s.GetInt32() : 0;
    private static short Side(JsonElement el) => el.TryGetProperty("side", out var s) ? (short)s.GetInt32() : (short)-1;
    private static string Str(JsonElement el, string name) => el.TryGetProperty(name, out var v) ? v.GetString() : "";

    private static float[] Vec3(JsonElement el) { var a = el.EnumerateArray().ToArray(); return new[] { a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle() }; }
    private static float[] Vec4(JsonElement el) { var a = el.EnumerateArray().ToArray(); return new[] { a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle(), a[3].GetSingle() }; }

    private static void SetCloak(Ship ship, float value)
    {
        typeof(Ship).GetField("<Cloaking>k__BackingField", F)!.SetValue(ship, value);
        typeof(Ship).GetField("_cloakEmitterActive", F)!.SetValue(ship, value != 0f);
    }

    // ── publisher sink + peers ────────────────────────────────────────────

    private static object BuildPublisher()
    {
        var publisherType = ServerAssembly.GetType("Allegiance.Server.BroadcastPublisher")!;
        var deliveryType = ServerAssembly.GetType("Allegiance.Server.BroadcastDelivery")!;
        var sinkType = typeof(Action<,>).MakeGenericType(deliveryType, typeof(ReadOnlyMemory<byte>));
        var d = Expression.Parameter(deliveryType, "d");
        var b = Expression.Parameter(typeof(ReadOnlyMemory<byte>), "b");
        var call = Expression.Call(typeof(Program).GetMethod(nameof(OnOffer), F)!,
            Expression.Convert(d, typeof(object)), b);
        var sink = Expression.Lambda(sinkType, call, d, b).Compile();
        var ctor = publisherType.GetConstructors(F).First(c => c.GetParameters().Length == 4);
        return ctor.Invoke([sink, 4, true, false]);
    }

    public static void OnOffer(object delivery, ReadOnlyMemory<byte> bytes)
    {
        var peer = delivery.GetType().GetProperty("Peer", F)!.GetValue(delivery)!;
        uint value = (uint)peer.GetType().GetProperty("Value")!.GetValue(peer)!;
        lock (Frames) Frames.Add((value, bytes.ToArray()));
    }

    private static void SeedPeers()
    {
        var list = Peers.Select(p => (new ConnectionId(p.Conn), Ships[(short)p.Ship],
            _mission.Sectors[p.Sector])).ToList();
        ServerType.GetMethod("TestSeedPeers", F)!.Invoke(_server, [list]);
        var names = (Dictionary<ConnectionId, string>)GetField("_peerNames")!;
        foreach (var peer in Peers) names[new ConnectionId(peer.Conn)] = peer.Name;
    }

    // ── steps ─────────────────────────────────────────────────────────────

    private static void RunStep(JsonElement step)
    {
        string op = step.GetProperty("op").GetString()!;
        _rawStep++;
        long tick = step.TryGetProperty("tick", out var t) ? t.GetInt64() : 0;
        SetField("_loopIterations", tick);
        switch (op)
        {
            case "tick":
                Invoke("BeginBroadcastSnapshot");
                Invoke("SweepCrossSideExports");
                Invoke("SweepCrossSideMineExports");
                Invoke("SweepCrossSideDiscoveryExports");
                Invoke("SweepCrossSideShipStatuses");
                Invoke("CompleteBroadcastSnapshot");
                Invoke("FlushBroadcastSnapshots");
                Drain(stepNumber: _rawStep, tick);
                break;
            case "join":
            {
                var ship = Ships[(short)step.GetProperty("ship_index").GetInt32()];
                uint conn = step.GetProperty("conn").GetUInt32();
                short isSide = (short)step.GetProperty("side").GetInt32();
                Invoke("BeginBroadcastSnapshot");
                ServerType.GetMethod("AnnouncePlayerToMission", F)!
                    .Invoke(_server, [ship, isSide, null]);
                ServerType.GetMethod("TestSendStatusDumpToJoiner", F)!
                    .Invoke(_server, [new ConnectionId(conn)]);
                Invoke("CompleteBroadcastSnapshot");
                Invoke("FlushBroadcastSnapshots");
                Drain(stepNumber: _rawStep, tick);
                break;
            }
            case "stations":
            {
                short side = (short)step.GetProperty("side").GetInt32();
                var visible = step.GetProperty("visible").EnumerateArray()
                    .Select(v => Stations[(short)v.GetInt32()]).ToArray();
                var conns = Peers.Where(p => p.Side == side)
                    .Select(p => new ConnectionId(p.Conn)).ToList();
                Invoke("BeginBroadcastSnapshot");
                ServerType.GetMethod("ExportDiscoveredStations", F)!
                    .Invoke(_server, [side, conns, visible]);
                Invoke("CompleteBroadcastSnapshot");
                Invoke("FlushBroadcastSnapshots");
                Drain(stepNumber: _rawStep, tick);
                break;
            }
            case "destroy":
            {
                var id = (short)step.GetProperty("id").GetInt32();
                var ship = Ships[id];
                _mission.Sectors[All[("ship", id)].Sector].Remove(ship);
                // Server.Combat.cs:551 — the departing ship's identity latch.
                ServerType.GetMethod("TestInvalidateClashLatches", F)!
                    .Invoke(_server, [new ConnectionId(0xFFFF_FFFFu), id]);
                ServerType.GetMethod("DropShipStatusContent", F)!.Invoke(_server, [id]);
                break;
            }
            case "spawn":
            {
                var id = (short)step.GetProperty("id").GetInt32();
                var sector = _mission.Sectors[Sector(step)];
                var hull = DataHullTypeIGC.Decode(new byte[DataHullTypeIGC.Size]) with
                {
                    HullId = (short)step.GetProperty("hull").GetInt32(),
                    Length = 0f,
                };
                var ship = new Ship(id, hull, new Vector3(id * 100f, 0f, 0f), Vector3.Zero,
                    Orientation.Identity) { SideId = Side(step) };
                _mission.PlaceShip(ship, sector);
                Ships[id] = ship;
                All[("ship", id)] = new Spec { Kind = "ship", Id = id, Sector = Sector(step), Side = ship.SideId ?? -1, Ship = ship };
                // AnnounceFreshShip's latch drops (Server.Broadcast.cs:2008-2024).
                ServerType.GetMethod("TestInvalidateClashLatches", F)!
                    .Invoke(_server, [new ConnectionId(0xFFFF_FFFFu), id]);
                ServerType.GetMethod("DropShipStatusContent", F)!.Invoke(_server, [id]);
                var playerInfo = (HashSet<(ConnectionId, short)>)GetField("_playerInfoSent")!;
                playerInfo.RemoveWhere(e => e.Item2 == id);
                break;
            }
            case "seen":
            case "unseen":
                foreach (var entry in step.GetProperty("entries").EnumerateArray())
                {
                    var spec = All[(entry.GetProperty("kind").GetString()!, (short)entry.GetProperty("id").GetInt32())];
                    short side = (short)entry.GetProperty("side").GetInt32();
                    var vis = Vis(spec);
                    vis.SetSideVisibility(side, op == "seen");
                    if (entry.TryGetProperty("spotter", out var spotter))
                        vis.SetLastSpotter(side, (short)spotter[0].GetInt32(), (short)spotter[1].GetInt32());
                }
                break;
            case "peer":
            {
                uint conn = step.GetProperty("conn").GetUInt32();
                Peers.RemoveAll(p => p.Conn == conn);
                if (step.TryGetProperty("present", out var present) && present.GetBoolean())
                {
                    Peers.Add(new PeerSpec
                    {
                        Conn = conn,
                        Ship = step.GetProperty("ship").GetInt32(),
                        Sector = Sector(step),
                        Side = Side(step),
                        Name = Str(step, "name"),
                    });
                }
                else
                {
                    ServerType.GetMethod("TestInvalidateClashLatches", F)!
                        .Invoke(_server, [new ConnectionId(conn), (short)-1]);
                }
                break;
            }
            default:
                throw new InvalidOperationException($"unknown op {op}");
        }
        SeedPeers();
    }

    private static SideVisibilityState Vis(Spec spec) => spec.Kind switch
    {
        "ship" => spec.Ship.SideVisibility,
        "station" => spec.Station.SideVisibility,
        "asteroid" => spec.Rock.SideVisibility,
        "warp" => spec.Warp.SideVisibility,
        "probe" => spec.Probe.SideVisibility,
        "mine" => spec.Mine.SideVisibility,
        "treasure" => spec.Treasure.SideVisibility,
        _ => throw new InvalidOperationException(spec.Kind),
    };

    private static int _rawStep = -1;
    private static readonly Dictionary<int, int> _counts = new();

    private static int CacheCount()
    {
        var cache = GetField("_crossSideExportPackets")!;
        return (int)cache.GetType().GetProperty("Count", F)!.GetValue(cache)!;
    }

    private static void Drain(int stepNumber, long tick)
    {
        var frames = new List<(uint Peer, byte[] Bytes)>();
        lock (Frames)
        {
            frames.AddRange(Frames);
            Frames.Clear();
        }
        var perPeer = new Dictionary<uint, int>();
        foreach (var (peer, bytes) in frames)
        {
            perPeer.TryGetValue(peer, out int index);
            Out.Append($"step={stepNumber} tick={tick} peer={peer} idx={index} fmid={Fmids(bytes)} hex={Convert.ToHexString(bytes).ToLowerInvariant()}\n");
            perPeer[peer] = index + 1;
        }
    }

    private static string Fmids(byte[] bytes)
    {
        var ids = new List<string>();
        int pos = 0;
        while (pos + 4 <= bytes.Length)
        {
            int cb = BitConverter.ToUInt16(bytes, pos);
            if (cb < 4 || pos + cb > bytes.Length) break;
            int fmid = BitConverter.ToUInt16(bytes, pos + 2);
            ids.Add(fmid.ToString());
            _counts[fmid] = _counts.GetValueOrDefault(fmid) + 1;
            pos += cb;
        }
        return string.Join(",", ids);
    }
}
