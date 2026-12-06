// RS-H21 offline boot projection. Calls unchanged production code through
// reflection; never opens a listener, starts a tick, or generates population.
using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Server;

internal static class H21
{
    internal class Options
    {
        public GameConfig Game { get; set; } = new() { Name = "fixture", Teams = 2, CivIds = [0, 0], SideNames = ["Gold", "Blue"] };
        public bool DebugMode { get; set; }
        public TestUnlockConfig? TestUnlock { get; set; }
        public bool Generated { get; set; }
        // Test the existing generated-arena debug branch with a supplied graph;
        // this does not invoke MapGen (RS-H22).
        public bool FromMapGen { get; set; }
        public int MatchNumber { get; set; } = 1;
        public int CivSeed { get; set; } = 123;
        public int SpawnCount { get; set; } = 6;
        public bool InitialPopulation { get; set; } = true;
        public bool ReplaceStations { get; set; } = true;
    }
    internal static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    internal static object? Call(object? target, Type type, string method, params object?[] arguments)
    {
        try { return type.GetMethod(method, target is null ? BindingFlags.NonPublic | BindingFlags.Static : Private)!.Invoke(target, arguments); }
        catch (TargetInvocationException ex) when (ex.InnerException is not null) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw(); throw; }
    }
    internal static object? Call(Server server, string method, params object?[] args) => Call(server, typeof(Server), method, args);
    internal static Type Internal(string name) => typeof(Server).Assembly.GetType("Allegiance.Server." + name)!;
    internal static Options Read(string path) => JsonSerializer.Deserialize<Options>(File.ReadAllText(path), Json)!;
    internal sealed record Built(Mission? Mission, Server? Server, List<string> Decisions, bool Swapped);
    internal static Built Build(StaticCore core, MissionMap map, Options options, H23.Context? population = null)
    {
        if (options.Generated && population is null) population = new H23.Context(H23.FromOptions(options), false);
        var g = options.Game;
        bool swapped = (bool)Call(null, Internal("HomeAssignments"), "Swapped", g, options.MatchNumber, options.DebugMode)!;
        int[] civs = (int[])Call(null, Internal("MatchCivilizations"), "Resolve", g, core, options.CivSeed, null)!;
        civs = (int[])Call(null, Internal("MatchCivilizations"), "Rotate", g, civs, options.MatchNumber)!;
        if (population is not null && options.Generated) {
            var p = (Allegiance.Core.MapGen.MapGenParams)Call(null, typeof(Server), "ToCoreParams", g.MapGen ?? new MapGenConfig { Type = "SingleRing" }, g.Teams, swapped ? civs.Reverse().ToArray() : civs, g.Goals, population.Seed, new ResearchSettings { AllowExpansionPath = g.AllowExpansionPath, AllowTacticalPath = g.AllowTacticalPath, AllowSupremacyPath = g.AllowSupremacyPath }, population)!;
            map = Allegiance.Core.MapGen.MissionMapGenerator.Generate(p, core, 0, population);
        }
        if (g.SideNames.Length < g.Teams) throw new InvalidDataException($"game '{g.Name}': {g.Teams} teams but {g.SideNames.Length} side names");
        map = (MissionMap)Call(null, Internal("HomeAssignments"), "Apply", map, swapped)!;
        var research = new ResearchSettings { AllowDevelopments = g.AllowDevelopments, AllowShipyardPath = g.AllowShipyardPath,
            AllowExpansionPath = g.AllowExpansionPath, AllowTacticalPath = g.AllowTacticalPath, AllowSupremacyPath = g.AllowSupremacyPath, InitialMinersPerTeam = g.InitialMinersPerTeam };
        var overrides = (TechBitOverrides)Call(g, typeof(GameConfig), "ResolveTechBitOverrides")!;
        var mission = Mission.Assemble(core, map, Enumerable.Range(0, g.Teams).Select(i => new SideSpec((short)i, g.SideNames[i], (short)civs[i])).ToArray(), new NullIgcSite(), research: research, goals: population is null ? null : g.Goals, techOverrides: overrides, random: population?.MissionRandom ?? new Random(options.CivSeed));
        if (population is null) { if (options.ReplaceStations) mission.ReplaceUnavailableStationTypes(); }
        else {
            g.Treasure.Validate(); mission.TreasureParameters = g.Treasure;
            if (options.Generated || options.FromMapGen) mission.PopulateGoalObjects(0);
            else mission.PopulateFileMap(0, Allegiance.Core.MapGen.MapGenParams.FileMapDefaults(g.Teams, population.Seed), population);
            if (g.MapGen is { } mg) mission.PopulateTreasures(0, mg.PlayerSectorTreasures ?? 0, mg.NeutralSectorTreasures ?? 0, !mission.Goals.IsArtifactsGame && (mg.ArtifactsGame ?? false));
        }
        var server = new Server();
        typeof(Server).GetField("_config", Private)!.SetValue(server, new ServerConfig { LiveSettings = new() { DebugMode = options.DebugMode, TestUnlock = options.TestUnlock ?? new() } });
        typeof(Server).GetField("_missions", Private)!.SetValue(server, new List<Mission> { mission });
        if (options.FromMapGen || population is not null && options.Generated)
        {
            var set = (HashSet<Mission>)typeof(Server).GetField("_mapGenMissions", Private)!.GetValue(server)!;
            set.Add(mission);
        }
        var previous = Console.Out; using var log = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            Console.SetOut(log);
            if (options.DebugMode) Call(server, "ApplyDebugTestTopology", mission, options.FromMapGen || population is not null && options.Generated);
            Call(server, "ApplyTestUnlock", mission);
            if (options.InitialPopulation) Call(server, "SpawnInitialMiners", mission);
        }
        finally { Console.SetOut(previous); }
        return new(mission, server, log.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => s.TrimEnd('\r'))
            .Where(s => s.StartsWith("[boot] DEBUG", StringComparison.Ordinal) || s.StartsWith("[initial-miner]", StringComparison.Ordinal) || s.StartsWith("[testunlock]", StringComparison.Ordinal)).ToList(), swapped);
    }
    private static object Pickable(IModelIgc model) => model switch {
        Station s => new { Kind = (short)1, Id = s.StationId },
        Asteroid a => new { Kind = (short)5, Id = a.Data.AsteroidId },
        ResolvedWarp w => new { Kind = (short)7, Id = w.Warp.WarpId },
        Treasure t => new { Kind = (short)8, Id = t.Id },
        _ => throw new InvalidOperationException("unexpected authored pickable"),
    };
    private static object Spawn(Ship ship, Sector sector) => new {
        ship.Id, SideId = ship.SideId, HullId = ship.HullType.HullId, ship.DroneTypeId, ship.PilotType,
        Position = new[] { ship.Position.X, ship.Position.Y, ship.Position.Z }, SectorId = sector.Id,
        ship.StationId, ship.Autopilot, ship.Name,
    };
    internal static object Project(Built built, Options options)
    {
        var m = built.Mission!;
        var server = built.Server!;
        var sides = m.Sides.Select(side => {
            var home = (Sector?)Call(null, typeof(Server), "HomeSectorForSide", m, side.Id);
            // ResolveSideHomeStation can log the documented fallback. Those
            // decisions were already captured by SpawnInitialMiners at boot.
            var previous = Console.Out; DataStationIGC? station;
            try { Console.SetOut(TextWriter.Null); station = (DataStationIGC?)Call(server, "ResolveSideHomeStation", m, side.Id); }
            finally { Console.SetOut(previous); }
            return new { side.Id, side.Name, CivilizationId = side.Civilization.CivilizationId, side.Civilization.Lifepod,
                side.Civilization.InitialStationTypeId, InitialTechs = side.InitialTechs.ToBytes(), DevelopmentTechs = side.DevelopmentTechs.ToBytes(),
                BuildingTechs = side.BuildingTechs.ToBytes(), Techs = side.Techs.ToBytes(), HomeSectorId = home?.Id, HomeStationId = station?.StationId,
                JoinSectorId = m.Sectors.Count == 0 ? (short?)null : ((Sector)Call(server, "ResolveSideHomeSector", m, side.Id)!).Id };
        }).ToArray();
        var initial = m.GetShips().Select(s => Spawn(s, s.Sector!)).ToArray();
        var spawns = new List<object>();
        var spawner = (Func<StaticCore, Mission, short, (Ship Ship, Sector Sector)>?)typeof(Server).GetField("ShipSpawner", Private)!.GetValue(server);
        var saved = Console.Out;
        try {
            Console.SetOut(TextWriter.Null);
            for (int n = 0; n < options.SpawnCount; n++) {
                var pair = spawner is not null ? spawner(m.Core, m, (short)(100 + n))
                    : ((Ship Ship, Sector Sector))Call(server, "SpawnDefaultShip", m, (short)(100 + n), (short?)(n % m.Sides.Count))!;
                spawns.Add(Spawn(pair.Ship, pair.Sector));
            }
        } finally { Console.SetOut(saved); }
        return new {
            Kind = "authored file map", built.Swapped, Decisions = built.Decisions,
            PopulationDeferred = "RS-H23: generated asteroids, treasures and goal objects",
            Sectors = m.Sectors.Select(s => new { Data = s.Cluster, Warps = s.Warps.Select(w => w.Warp.WarpId).ToArray(),
                Rocks = s.Asteroids.Select(a => a.AsteroidId).ToArray(), Stations = s.Stations.Select(st => st.StationId).ToArray(),
                RuntimeStations = s.StationRuntimes.Select(st => st.StationId).ToArray(), Pickables = s.PickableModels.Where(p => p is not Ship).Select(Pickable).ToArray() }).ToArray(),
            Warps = m.Warps.Select(w => new { Data = w.Warp, DestinationSectorId = w.Destination?.Id }).ToArray(),
            DanglingWarps = m.DanglingWarps.Select(w => w.Warp.WarpId).ToArray(),
            Rocks = m.GetAsteroids().Select(a => new { a.Data, a.OreRemaining }).ToArray(),
            Stations = m.Sectors.SelectMany(s => s.Stations.Select(st => new { Data = st,
                Runtime = s.StationRuntimes.Any(r => r.StationId == st.StationId),
                BuyableHulls = m.Sides.FirstOrDefault(side => side.Id == st.SideId) is { } side && m.Core.StationTypes.TryGetValue(st.StationTypeId, out var type)
                    ? m.Core.HullTypes.Values.Where(h => (bool)Call(null, typeof(Server), "StationSellsHull", type, side, h)!).Select(h => h.HullId).ToArray() : [] })).ToArray(),
            RuntimeStations = m.GetStations().Select(st => st.Data).ToArray(),
            Treasures = Array.Empty<object>(), Buoys = Array.Empty<object>(), Sides = sides, InitialSpawns = initial, SpawnPoints = spawns,
        };
    }
    internal static object Outcome(StaticCore core, MissionMap map, Options options, Func<object?,JsonNode?> canon)
    {
        if (options.Generated) return H23.Outcome(core,map,H23.FromOptions(options),canon);
        try { return new { Schema = "rs-decoded-tables/1", BootVersion = "rs-file-map-boot/1", Outcome = Project(Build(core, map, options), options), Error = (object?)null }; }
        catch (Exception e) { return new { Schema = "rs-decoded-tables/1", BootVersion = "rs-file-map-boot/1", Outcome = (object?)null, Error = (object)new { Class = e.GetType().FullName, e.Message } }; }
    }
    internal static void Run(string[] args, Func<object?, JsonNode?> canon)
    {
        if (args[0] == "export-h21") { Export(args[1], canon); return; }
        if (args[0] == "boot-civs") {
            var c = StaticCore.Load(IgcReader.ParseFile(args[1]));
            Console.WriteLine(JsonSerializer.Serialize(c.Civilizations.Values.Where(v=>v.CivilizationId>=0 && v.CivilizationId<300).OrderBy(v=>v.CivilizationId).Select(v=>v.CivilizationId).ToArray()));
            return;
        }
        if (args[0] == "boot-catalog") {
            var server = new Server(); typeof(Server).GetField("_config", Private)!.SetValue(server, new ServerConfig { ArtPath = args[1] });
            Call(server, "LoadStaticMapCatalog");
            Console.WriteLine(JsonSerializer.Serialize(canon(typeof(Server).GetField("_staticMaps", Private)!.GetValue(server)), new JsonSerializerOptions { WriteIndented = true }));
            return;
        }
        if (args[0] == "boot") {
            object value;
            try {
                var opts = Read(args[3]); var c = StaticCore.Load(IgcReader.ParseFile(args[1]));
                if (!opts.Generated && !File.Exists(args[2])) throw new InvalidDataException($"map '{args[2]}' not found under artPath");
                var m = opts.Generated ? MissionMap.FromLists([], [], [], []) : MissionMap.Load(IgcReader.ParseFile(args[2]));
                value = Outcome(c, m, opts, canon);
            } catch (Exception e) { value = new { Schema = "rs-decoded-tables/1", BootVersion = "rs-file-map-boot/1", Outcome = (object?)null, Error = (object)new { Class = e.GetType().FullName, e.Message } }; }
            Console.WriteLine(JsonSerializer.Serialize(canon(value), new JsonSerializerOptions { WriteIndented = true }));
            return;
        }
        var core = StaticCore.Load(IgcReader.ParseFile(args[1]));
        var options = Read(args[3]);
        // Generated deferral does not read a map file.
        var map = options.Generated ? MissionMap.FromLists([], [], [], []) : MissionMap.Load(IgcReader.ParseFile(args[2]));
        if (args[0] == "boot-bench") {
            int count = int.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture);
            for (int i = 0; i < 100; i++) GC.KeepAlive(Build(core, map, options));
            long allocated = GC.GetAllocatedBytesForCurrentThread(); long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++) GC.KeepAlive(Build(core, map, options));
            double ns = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalNanoseconds / Math.Max(1, count);
            Console.WriteLine(JsonSerializer.Serialize(new { iterations = count, nsPerBoot = ns, allocatedBytesPerBoot = (GC.GetAllocatedBytesForCurrentThread() - allocated) / Math.Max(1, count) }));
            return;
        }
        Console.WriteLine(JsonSerializer.Serialize(canon(Outcome(core, map, options, canon)), new JsonSerializerOptions { WriteIndented = true }));
    }
    private static void Export(string output, Func<object?, JsonNode?> canon)
    {
        Directory.CreateDirectory(output);
        if (Directory.EnumerateFileSystemEntries(output).Any()) throw new InvalidDataException("output must be empty");
        string root = Directory.GetCurrentDirectory();
        byte[] frozenCore = File.ReadAllBytes(Path.Combine(root, "tools/rs-oracle/bundles/v1/synthetic-core.igc"));
        byte[] frozenMap = File.ReadAllBytes(Path.Combine(root, "tools/rs-oracle/bundles/v1/synthetic-map.igc"));
        byte[] Container(bool core, params (short Kind, byte[] Data)[] rows) {
            using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
            if (core) w.Write(1); w.Write(rows.Sum(r => r.Data.Length + 6));
            foreach (var (kind, bytes) in rows) { w.Write(kind); w.Write(bytes.Length); w.Write(bytes); } return stream.ToArray();
        }
        byte[] Row(int size, params (int Offset, short Value)[] fields) { var b = new byte[size]; foreach (var (off, val) in fields) BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(off), val); return b; }
        void Name(byte[] b, int offset, string name) => Encoding.ASCII.GetBytes(name).CopyTo(b, offset);
        byte[] Hull(short id, string name) { var b = Row(540, (446, id), (448, -1)); Name(b, 35, name); return b; }
        byte[] Civ(short id) { var b = Row(268, (260, 3), (262, id), (264, 15)); Name(b, 8, "Civ" + id); b[59] = (byte)(1 << id); b[109] = (byte)(128 >> id); return b; }
        byte[] Type(short id, byte need, byte local, byte effect) { var b = Row(524, (446, id), (448, -1), (452, 6)); b[262] = need; b[396] = local; b[312] = effect; Name(b, 35, "Station" + id); return b; }
        byte[] Drone(short id, short hull, byte need) { var b = Row(384, (378, hull), (380, id)); b[262] = need; Name(b, 35, "Miner"); return b; }
        var coreRows = new List<(short, byte[])> { (34, new byte[1760]), (29, Hull(5, "Fighter")), (29, Hull(3, "Scout")), (29, Hull(1, "Miner")),
            (27, Civ(0)), (27, Civ(1)), (27, Civ(2)), (31, Type(30, 128, 0, 4)), (31, Type(15, 0, 16, 2)), (31, Type(16, 4, 0, 0)),
            (33, Drone(7, 5, 128)), (33, Drone(2, 1, 2)), (33, Drone(4, 999, 0)) };
        var bootstrapCore = Container(true, coreRows.ToArray());
        byte[] Cluster(short id, string name) { var b = Row(92, (28, id)); Name(b, 34, name); b[88] = 1; b[89] = (byte)(id != 1052 ? 1 : 0); return b; }
        byte[] Warp(short id, short dest, short sector) { var b = Row(108, (0, id), (2, dest), (104, sector)); Name(b, 32, "Warp" + id); return b; }
        byte[] Station(short id, short sector, short side, short type = 15) { var b = Row(88, (52, sector), (54, side), (56, id), (58, type)); Name(b, 62, "Home" + side); b[60] = b[61] = 240; return b; }
        byte[] Rock(short id, short sector) { var b = Row(144, (66, id), (116, sector)); Name(b, 118, "Rock" + id); return b; }
        var rows = new List<(short Kind, byte[] Data)> { (13, Cluster(1060, "Plato")), (13, Cluster(1053, "Omega")), (13, Cluster(1052, "Alderan")),
            (7, Warp(2152, 2153, 1052)), (1, Station(20, 1053, 0, 30)), (5, Rock(9, 1053)), (7, Warp(2153, 2152, 1053)),
            (1, Station(12, 1060, 1)), (5, Rock(3, 1060)), (7, Warp(2184, 2185, 1060)), (7, Warp(2185, 2184, 1052)),
            (1, Station(31, 1052, 2)), (7, Warp(2154, 1060, 1053)), (7, Warp(2156, -1, 1053)), (7, Warp(2179, 999, 1060)),
            (7, Warp(2190, 2153, 1060)), (7, Warp(2150, 1060, 1052)), (7, Warp(2183, 1060, 1052)), (7, Warp(2187, 1060, 1052)), (7, Warp(2189, 1060, 1052)) };
        var cases = new List<object>();
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        string Input(string name, byte[] bytes) { string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)); if (files.TryGetValue(hash, out var existing)) return existing; File.WriteAllBytes(Path.Combine(output, name), bytes); files[hash] = name; return name; }
        void Capture(string name, byte[] c, byte[] m, Options o) {
            string coreFile = Input(name + "-core.bin", c), mapFile = Input(name + "-map.bin", m);
            string optionsFile = Input(name + "-options.json", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(o, Json) + "\n"));
            object value;
            try { value = Outcome(StaticCore.Load(IgcReader.Parse(c)), o.Generated ? MissionMap.FromLists([], [], [], []) : MissionMap.Load(IgcReader.Parse(m)), o, canon); }
            catch (Exception e) { value = new { Schema = "rs-decoded-tables/1", BootVersion = "rs-file-map-boot/1", Outcome = (object?)null, Error = (object)new { Class = e.GetType().FullName, e.Message } }; }
            string expectedFile = Input(name + ".json", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(canon(value), new JsonSerializerOptions { WriteIndented = true }) + "\n"));
            cases.Add(new { name, coreFile, mapFile, optionsFile, expectedFile });
        }
        Options Opt(int teams = 2, bool debug = false) => new() { DebugMode = debug, Game = new() { Name = "fixture", Teams = teams, CivIds = Enumerable.Range(0, teams).ToArray(), SideNames = new[] { "Gold", "Blue", "Purple" }.Take(teams).ToArray() } };
        foreach (int teams in new[] { 2, 3 }) foreach (bool debug in new[] { false, true }) {
            var o = Opt(teams, debug); o.Game.CivIds = new int[teams]; Capture($"frozen-{teams}-{debug}", frozenCore, frozenMap, o);
            Capture($"arena-{teams}-{debug}", bootstrapCore, Container(false, rows.ToArray()), Opt(teams, debug));
        }
        foreach (string mode in new[] { "on", "alternate", "off", "bad" }) foreach (int match in new[] { 1, 2 }) { var o = Opt(); o.Game.HomeSwap = mode; o.MatchNumber = match; Capture($"homes-{mode}-{match}", bootstrapCore, Container(false, rows.ToArray()), o); }
        foreach (int seed in new[] { 0, 1, 42, -1, int.MinValue, int.MaxValue }) { var o = Opt(3); o.Game.CivIds = [-1, -1, -1]; o.CivSeed = seed; Capture("random-" + seed, bootstrapCore, Container(false, rows.ToArray()), o); }
        foreach (string label in new[] { "no-dev", "paths-off", "overrides", "debug-swap", "three-swap", "unknown-civ", "empty-civ-pool", "short-names", "bad-miners", "no-miners", "no-spawns", "generated", "generated-debug", "generated-arena", "rotate" }) {
            var o = Opt();
            switch (label) {
                case "no-dev": o.Game.AllowDevelopments = false; break;
                case "paths-off": o.Game.AllowShipyardPath = o.Game.AllowExpansionPath = o.Game.AllowTacticalPath = o.Game.AllowSupremacyPath = false; break;
                case "overrides": o.Game.TechBitOverrides = [new() { Side = 0, Bit = 0, Setting = true }, new() { Side = 0, Bit = 0, Setting = false }, new() { Side = 1, Bit = 399, Setting = true }]; break;
                case "debug-swap": o.DebugMode = true; o.Game.HomeSwap = "on"; break;
                case "three-swap": o = Opt(3); o.Game.HomeSwap = "on"; break;
                case "unknown-civ": o.Game.CivIds[0] = 99; break;
                case "empty-civ-pool": o.Game.CivIds = [0, -1]; break;
                case "short-names": o.Game.SideNames = []; break;
                case "bad-miners": o.Game.InitialMinersPerTeam = 128; break;
                case "no-miners": o.Game.InitialMinersPerTeam = 0; break;
                case "no-spawns": o.SpawnCount = 0; break;
                case "generated": o.Generated = true; break;
                case "generated-debug": o.Generated = o.DebugMode = true; break;
                case "generated-arena": o.FromMapGen = o.DebugMode = true; break;
                case "rotate": o.Game.CivRotation = "alternate"; o.MatchNumber = 2; break;
            }
            Capture(label, label == "empty-civ-pool" ? frozenCore : bootstrapCore, Container(false, rows.ToArray()), o);
        }
        foreach (string label in new[] { "duplicate-cluster", "duplicate-warp", "duplicate-station", "duplicate-rock", "missing-station-sector", "missing-rock-sector", "missing-warp-sector", "missing-type", "debug-missing-type", "debug-missing-warp", "debug-name-case", "no-stations", "empty-map", "treasure-refused", "buoy-refused", "wrong-wrapper" }) {
            var copy = rows.Select(r => (r.Kind, Data: (byte[])r.Data.Clone())).ToList(); var o = Opt(); byte[] c = bootstrapCore;
            switch (label) {
                case "duplicate-cluster": copy.Add(copy.First(r => r.Kind == 13)); break;
                case "duplicate-warp": copy.Add((7, Warp(2153, 2152, 1060))); break;
                case "duplicate-station": copy.Add((1, Station(20, 1060, 0))); break;
                case "duplicate-rock": copy.Add((5, Rock(9, 1060))); break;
                case "missing-station-sector": copy.Add((1, Station(33, 999, 0))); break;
                case "missing-rock-sector": copy.Add((5, Rock(33, 999))); break;
                case "missing-warp-sector": copy.Add((7, Warp(33, 2152, 999))); break;
                case "missing-type": copy.Add((1, Station(3, 1053, 0, 999))); break;
                case "debug-missing-type": c = Container(true, coreRows.Where(r => r.Item1 != 31 || BinaryPrimitives.ReadInt16LittleEndian(r.Item2.AsSpan(446)) != 15).ToArray()); o.DebugMode = true; break;
                case "debug-missing-warp": copy.RemoveAll(r => r.Kind == 7 && BinaryPrimitives.ReadInt16LittleEndian(r.Data) == 2154); o.DebugMode = true; break;
                case "debug-name-case": Name(copy[0].Data, 34, "plato"); o.DebugMode = true; break;
                case "no-stations": copy.RemoveAll(r => r.Kind == 1); break;
                case "empty-map": copy.Clear(); o.SpawnCount = 0; break;
                case "treasure-refused": copy.Add((8, new byte[44])); break;
                case "buoy-refused": copy.Add((9, new byte[20])); break;
            }
            Capture(label, c, Container(label == "wrong-wrapper", copy.ToArray()), o);
        }
        foreach (string label in new[] { "random-refill", "random-fixed", "missing-type-static", "missing-miner-hull", "no-hulls", "no-buyable-miner", "debug-no-scout", "override-bad-side", "override-bad-bit", "direct-sector-vs-partner", "duplicate-station-retype", "debug-false-names", "generated-invalid-map" }) {
            var copy = rows.Select(r => (r.Kind, Data: (byte[])r.Data.Clone())).ToList(); var cr = coreRows.ToList(); var o = Opt();
            switch (label) {
                case "random-refill": o.Game.Teams = 6; o.Game.CivIds = [-1,-1,-1,-1,-1,-1]; o.Game.SideNames = ["A","B","C","D","E","F"]; break;
                case "random-fixed": o.Game.CivIds = [1,-1]; break;
                case "missing-type-static": copy.Add((1, Station(3,1052,2,999))); break;
                case "missing-miner-hull": cr.RemoveAll(r=>r.Item1==33 && BinaryPrimitives.ReadInt16LittleEndian(r.Item2.AsSpan(380))==2); break;
                case "no-hulls": cr.RemoveAll(r=>r.Item1==29); break;
                case "no-buyable-miner": cr.RemoveAll(r=>r.Item1==33 && BinaryPrimitives.ReadInt16LittleEndian(r.Item2.AsSpan(380))!=7); break;
                case "debug-no-scout": o.DebugMode=true; cr.RemoveAll(r=>r.Item1==29 && BinaryPrimitives.ReadInt16LittleEndian(r.Item2.AsSpan(446))==3); break;
                case "override-bad-side": o.Game.TechBitOverrides = [new() { Side=6, Bit=0, Setting=true }]; break;
                case "override-bad-bit": o.Game.TechBitOverrides = [new() { Side=0, Bit=400, Setting=true }]; break;
                case "direct-sector-vs-partner": copy.Add((7,Warp(1060,1053,1053))); break;
                case "duplicate-station-retype": copy.Add((1,Station(20,1053,0,30))); break;
                case "debug-false-names": Name(copy[0].Data,34,"Other"); o.DebugMode=true; break;
                case "generated-invalid-map": o.Generated=true; break;
            }
            Capture(label, Container(true,cr.ToArray()), label=="generated-invalid-map" ? [0] : Container(false,copy.ToArray()), o);
        }
        foreach (var (name, enabled, allTech) in new[] { ("unlock-all",true,true), ("unlock-money-only",true,false), ("unlock-disabled",false,true) }) {
            var o=Opt(); o.TestUnlock=new() { Enabled=enabled, AllTech=allTech };
            Capture(name,bootstrapCore,Container(false,rows.ToArray()),o);
        }
        File.WriteAllText(Path.Combine(output, "cases.json"), JsonSerializer.Serialize(cases, Json) + "\n");
        Console.WriteLine($"H21 oracle: {cases.Count} independent production C# outcomes");
    }
}
