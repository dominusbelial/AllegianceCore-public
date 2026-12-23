using System.Buffers.Binary;
using System.Globalization;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.StaticCoreText;
using static Allegiance.Tools.CoreCheck.CoreItems;

namespace Allegiance.Tools.CoreCheck;

/// <summary>One rule. <paramref name="Native"/> is the native line that refuses or cannot use the value (under
/// <c>Allegiance/src/Igc/</c>); an error always has one, or names the reader of this game.</summary>
public sealed record Rule(string Code, bool IsError, string Heading, string Native);

public sealed record Problem(Rule Rule, string Item, string What, string Good);

/// <summary>
/// MA-049: finds everything wrong with a core and says it in plain words. An error is something the game refuses, or that native
/// stops on, crashes on or silently cannot use. Everything else is a warning.
/// </summary>
public static class CoreChecker
{
    public static readonly Rule Unreadable = new("unreadable", true, "The core cannot be read", "missionigc.cpp:94-110, 3269-3297");
    public static readonly Rule NoConstants = new("no-constants", true, "The table of game constants is missing", "missionigc.cpp:597; StaticCore.Load");
    public static readonly Rule UnknownRecord = new("unknown-record", true, "The core holds something that is not part of a core", "missionigc.cpp:3373-3377, 3290");
    public static readonly Rule BadSize = new("bad-size", true, "A record has the wrong size", "hullTypeIGC.cpp:27; partTypeIGC.cpp:27; stationtypeigc.cpp:27; treasuresetigc.cpp:29, 40");
    public static readonly Rule BadText = new("bad-text", true, "The game cannot read these cells or lines", "TextCoreFiles.Load, TextRow (this game's reader); missionigc.cpp:597, 653, 660");
    public static readonly Rule Duplicate = new("duplicate-number", true, "The same number is used twice", "igc.h:5182-5196 (only the first is ever found); StaticCore.Load");
    public static readonly Rule Missing = new("missing-reference", true, "Something points at a number that does not exist",
        "stationtypeigc.cpp:34-36, 154-156; civilizationigc.cpp:32-39; launchertypeigc.cpp:31-33; hullTypeIGC.cpp:39-41; probetypeigc.cpp:36-38; weaponIGC.cpp:45-46; shipIGC.cpp:143-144; treasureIGC.cpp:48-49, 83-84");
    public static readonly Rule Order = new("wrong-order", true, "A station points at a station that comes later in the core", "stationtypeigc.cpp:154-156 (looked up while loading)");
    public static readonly Rule NotBuilder = new("not-a-constructor", true, "A station is built by a drone that cannot build", "stationtypeigc.cpp:37");
    public static readonly Rule NoRestart = new("no-restart", true, "A faction starts with a station nobody can start from", "civilizationigc.cpp:35");
    public static readonly Rule DamageNumber = new("damage-number", true, "A damage or armour number is outside the damage table", "missionigc.h:148-156");
    public static readonly Rule Impossible = new("impossible-value", true, "Values the game cannot work with",
        "shipIGC.cpp:161, 2867, 2924; shieldIGC.cpp:90; stationIGC.h:197; probeigc.cpp:509-511; treasuresetigc.h:102-104; treasureIGC.cpp:68");
    public static readonly Rule TooManyMounts = new("too-many-mounts", true, "A ship has more than 8 gun mounts", "igc.h:863; hullTypeIGC.h:411; hullTypeIGC.cpp:89-134");
    public static readonly Rule TreasureCodeRule = new("treasure-kind", true, "A treasure has an unknown kind", "igc.h:2086-2091; treasureIGC.cpp:46-93");

    public static readonly Rule OddReference = new("odd-reference", false, "These numbers point at nothing, and the game carries on without them", "partTypeIGC.cpp:37-38; launchertypeigc.cpp:42-45; hullTypeIGC.cpp:217-228; dronetypeigc.cpp:31-36");
    public static readonly Rule OddValue = new("odd-value", false, "Values that load but look wrong", "");
    public static readonly Rule NotReachable = new("cannot-get", false, "Nobody can ever buy or build these", "sideigc.cpp:113-255; stationIGC.h:383-391");
    public static readonly Rule Useless = new("no-effect", false, "Research that changes nothing", "developmentigc.h:110-113; sideigc.cpp:187-188");
    public static readonly Rule NoShip = new("no-ship-takes-it", false, "No ship can carry these", "hullTypeIGC.h:199-213");
    public static readonly Rule Ignored = new("not-used", false, "Text the game reads differently, or does not read", "");
    public static readonly Rule NoModel = new("no-model", false, "Model files that are not in the artwork folder", "stationtypeigc.cpp:40-47; hullTypeIGC.cpp:56-61");

    public static readonly IReadOnlyList<Rule> Rules =
        [Unreadable, NoConstants, UnknownRecord, BadSize, BadText, Duplicate, Missing, Order, NotBuilder, NoRestart, DamageNumber, Impossible,
         TooManyMounts, TreasureCodeRule, OddReference, OddValue, NotReachable, Useless, NoShip, Ignored, NoModel];

    /// <param name="path">An .igc file or a folder of text tables.</param>
    /// <param name="art">Optional artwork folder, to look for model files.</param>
    public static List<Problem> Check(string path, string? art = null)
    {
        var problems = new List<Problem>();
        var text = new CoreTextProblems();
        CoreSource source;
        try { source = CoreSource.Open(path, text); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            AddTextProblems(problems, text, path, []);
            problems.Add(new(Unreadable, "The core", Plain(e), "an .igc core file, or a folder made by core2txt Core2Text"));
            return problems;
        }

        var good = Structure(source.File, problems);
        var items = Read(good);
        AddTextProblems(problems, text, source.Folder, items);
        var bad = text.Items.Where(p => p.Column >= 0)
            .Select(p => (KindOfTable[p.File], CoreTable.ParseInt(p.Id), Columns(p.File)[p.Column])).ToHashSet();
        if (good.Records.Any(r => r.Type == IgcObjectType.Constants))
            new Pass(StaticCore.Load(good), items, problems, bad, art).Run();
        if (source.Folder is { } folder)
        {
            TextEcho.Check(folder, good, items, text, problems);
            if (source.IgnoredBecause is { } binary)
                problems.Add(new(Ignored, "This folder", $"the game will not read it, because {binary} lies beside it and comes first",
                    $"move {binary} away while you use the folder"));
        }

        // The collecting read never stops, so ask the game's own path for the last word.
        if (!problems.Any(p => p.Rule.IsError))
            try { StaticCore.Load(source.Folder is null ? source.File : StaticCoreCache.ImportText(source.Folder)); }
            catch (Exception e) when (e is InvalidDataException or IOException)
            { problems.Add(new(Unreadable, "The core", "the game refuses it: " + Plain(e), "see the message")); }
        return problems;
    }

    /// <summary>A reader message without the folder it came from.</summary>
    private static string Plain(Exception e) => e switch
    {
        FileNotFoundException => "it has no Constants.csv, so the game does not see a core here",
        InvalidDataException when e.Message.StartsWith("No candidate", StringComparison.Ordinal) =>
            "the file is damaged, cut off, or not a core",
        InvalidDataException when e.Message.Contains("not a core text folder", StringComparison.Ordinal) => "Constants.csv is missing",
        _ => e.Message,
    };

    private static void AddTextProblems(List<Problem> problems, CoreTextProblems text, string? folder, List<CoreItem> items)
    {
        foreach (var p in text.Items)
        {
            int id = CoreTable.ParseInt(p.Id);
            string kind = KindOfTable[p.File];
            var item = p.Id.Length == 0 || p.Column < 0 ? null : items.FirstOrDefault(i => i.Kind == kind && i.Id == id);
            string where = $"{p.File}.csv" + (p.Line > 0 ? $" line {p.Line}" : "");
            string cell = p.Column >= 0 ? Columns(p.File)[p.Column] + ": " : "";
            problems.Add(new(BadText, item is null ? where : $"{item.Title}, {where}", cell + p.What, p.Good));
        }
    }

    /// <summary>Type, size and number of every record. Returns the file without the records that fail, so one bad record does not
    /// hide the problems of the others.</summary>
    internal static IgcFile Structure(IgcFile file, List<Problem> problems)
    {
        StaticCoreRoundtrip.RegisterCodecs();
        if (!file.IsExact)
            problems.Add(new(Unreadable, "The core", $"the last {file.BodyLength - file.BytesConsumed} bytes cannot be read; the file is damaged", "a complete core file"));
        var keep = new List<IgcRecord>();
        var seen = new Dictionary<(string Space, int Id), string>();
        bool constants = false;
        foreach (var r in file.Records)
        {
            var b = file.Body.Span.Slice(r.PayloadOffset, r.Size);
            if (TypeCodecRegistry.Get(r.Type) is null)
            {
                problems.Add(new(UnknownRecord, $"Record {file.Records.ToList().IndexOf(r) + 1}",
                    $"it has type {(short)r.Type}{(Enum.IsDefined(r.Type) ? $" ({r.Type})" : "")}, which belongs in a map or nowhere", "only ships, stations, research and the other core tables"));
                continue;
            }
            int wanted = CoreSource.WantedSize(r.Type, b);
            string kind = KindOf(r.Type, b);
            int id = b.Length == wanted ? TypeCodecRegistry.RecordId(r.Type, b) : 0;
            if (wanted != b.Length)
            {
                string name = r.Type is IgcObjectType.Constants or IgcObjectType.Civilization or IgcObjectType.TreasureSet or IgcObjectType.ProjectileType
                    ? "" : Bin.Str(b, Math.Min(35, b.Length), 25);
                bool treasure = r.Type == IgcObjectType.TreasureSet && b.Length >= 32;
                if (treasure) name = Bin.Str(b, 0, 25);
                problems.Add(new(BadSize, $"{kind} \"{name}\"",
                    treasure ? $"NUMTREASURES says {Bin.I16(b, 28)} but the list holds {(b.Length - 32) / 4}"
                        : wanted == 0 ? "its part type is unknown" : $"it is {b.Length} bytes long, but its values need {wanted}",
                    treasure ? $"{(b.Length - 32) / 4} in NUMTREASURES" : "build the file again with core2txt Text2Core"));
                continue;
            }
            if (r.Type == IgcObjectType.Constants)
            {
                if (constants) problems.Add(new(Duplicate, "The game constants", "they are in the core twice", "one table"));
                else keep.Add(r);
                constants = true;
                continue;
            }
            // Native keeps all part types in one list, and all missiles, mines, probes and chaff in one list (missionigc.h:264-275, 281-313).
            string space = r.Type switch
            {
                IgcObjectType.MissileType or IgcObjectType.MineType or IgcObjectType.ChaffType or IgcObjectType.ProbeType => "missile, mine, probe or chaff",
                IgcObjectType.PartType => "part",
                _ => kind.ToLowerInvariant(),
            };
            string title = $"{kind} \"{NameOf(r.Type, b, kind)}\" (number {id})";
            if (seen.TryGetValue((space, id), out var first))
            {
                problems.Add(new(Duplicate, title, $"{first} already uses number {id}, so this one can never be found",
                    $"a number no other {space} uses, for example {FreeNumber(file, r.Type, space)}"));
                continue;
            }
            seen.Add((space, id), title);
            keep.Add(r);
        }
        if (!constants) problems.Add(new(NoConstants, "The core", "it has no game constants (speeds, money, damage table)", "one table of constants"));
        return CoreSource.With(file, keep);

        static string NameOf(IgcObjectType type, ReadOnlySpan<byte> b, string kind) => type switch
        {
            IgcObjectType.Civilization => Bin.Str(b, 8, 25),
            IgcObjectType.TreasureSet => Bin.Str(b, 0, 25),
            IgcObjectType.ProjectileType => "",
            IgcObjectType.MissileType or IgcObjectType.MineType or IgcObjectType.ChaffType or IgcObjectType.ProbeType => Bin.Str(b, 99, 25),
            IgcObjectType.PartType when kind == Launcher => "",
            _ => Bin.Str(b, 35, 25),
        };
    }

    private static int FreeNumber(IgcFile file, IgcObjectType type, string space)
    {
        bool Same(IgcObjectType t) => t == type || space.StartsWith("missile,", StringComparison.Ordinal)
            && t is IgcObjectType.MissileType or IgcObjectType.MineType or IgcObjectType.ChaffType or IgcObjectType.ProbeType;
        var used = new HashSet<int>();
        foreach (var r in file.Records)
        {
            var b = file.Body.Span.Slice(r.PayloadOffset, r.Size);
            if (Same(r.Type) && CoreSource.WantedSize(r.Type, b) == b.Length) used.Add(TypeCodecRegistry.RecordId(r.Type, b));
        }
        return Enumerable.Range(1, short.MaxValue).First(i => !used.Contains(i));
    }

    /// <summary>The rules about values and references, over a core that loads.</summary>
    private sealed class Pass(StaticCore core, List<CoreItem> items, List<Problem> problems,
        HashSet<(string, int, string)> unreadable, string? art)
    {
        private readonly Dictionary<(string, int), CoreItem> _byId = items.Where(i => i.Kind != ConstantKind).ToDictionary(i => (i.Kind, i.Id));
        private readonly List<CoreItem> _parts = items.Where(i => i.Kind is Gun or Shield or Cloak or Booster or Pack or Launcher).ToList();
        private readonly List<CoreItem> _thrown = items.Where(i => i.Kind is Missile or Mine or Probe or Chaff).ToList();

        private void Add(Rule rule, CoreItem item, string column, string what, string good)
        {
            if (!unreadable.Contains((item.Kind, item.Id, column))) problems.Add(new(rule, item.Title, $"{column} {what}", good));
        }

        /// <summary>What nobody can buy or build.</summary>
        private readonly HashSet<CoreItem> _never = [];

        private static string N(float v) => CoreTable.FormatFloat(v);

        public void Run()
        {
            Numbers();
            Reach();
            References();
            Values();
            Mounting();
            if (art is not null) Models(art);
        }

        private CoreItem? Part(int id) => _parts.FirstOrDefault(p => p.Id == id);
        private CoreItem? Thrown(int id) => _thrown.FirstOrDefault(p => p.Id == id);
        private CoreItem? Get(string kind, int id) => _byId.GetValueOrDefault((kind, id));

        private static string A(string what) => ("aeiou".Contains(what[0]) ? "an " : "a ") + what;

        private static string Example(IEnumerable<CoreItem> from, string what)
        {
            var e = from.FirstOrDefault(i => i.Name.Length > 0);
            return e is null ? $"the number of {A(what)}" : $"the number of {A(what)}, for example {e.Id} for \"{e.Name}\"";
        }

        private void Ref(CoreItem item, string column, int id, CoreItem? found, IEnumerable<CoreItem> from, string what,
            bool none = false, Rule? rule = null, string end = "")
        {
            if (none && id == -1 || found is not null) return;
            Add(rule ?? Missing, item, column, $"is {id}, but there is no {what} with that number",
                Example(from, what) + (none ? ", or -1 for none" : end));
        }

        /// <summary>A station without its upgrade stops native (AddRef on nothing); a part or ship only loses the upgrade.</summary>
        private void Successor(CoreItem item, string column, int id, CoreItem? found, IEnumerable<CoreItem> from, string what)
        {
            bool stops = item.Kind == Station;
            Ref(item, column, id, found, from, what, none: true, stops ? Missing : OddReference);
            if (found is not null && found.Order >= item.Order)
                Add(stops ? Order : OddReference, item, column, found == item ? "points at itself" : $"is {id}, but \"{found.Name}\" comes later in the core, and the original game only finds what it has already read",
                    found == item ? "-1 for none" : $"put the line of \"{found.Name}\" above the line of \"{item.Name}\"");
        }

        private void References()
        {
            var ships = items.Where(i => i.Kind == Ship).ToList();
            var stations = items.Where(i => i.Kind == Station).ToList();
            var shots = items.Where(i => i.Kind == Shot).ToList();
            var builders = items.Where(i => i.Kind == Drone && core.DroneTypes[(short)i.Id].PilotType == Allegiance.Core.Sim.Ship.PilotTypeBuilder).ToList();

            foreach (var s in core.StationTypes.Values)
            {
                var item = _byId[(Station, s.StationTypeId)];
                var drone = Get(Drone, s.ConstructionDroneTypeId);
                Ref(item, "CON DRONE ID", s.ConstructionDroneTypeId, drone, builders, "constructor drone");
                if (drone is not null && !builders.Contains(drone))
                    Add(NotBuilder, item, "CON DRONE ID", $"is {drone.Id}, and \"{drone.Name}\" has PILOT TYPE {core.DroneTypes[(short)drone.Id].PilotType}",
                        Example(builders, "constructor drone") + " (PILOT TYPE 6)");
                Successor(item, "SUCCESSOR STATION TYPE ID", s.SuccessorStationTypeId, Get(Station, s.SuccessorStationTypeId), stations, "station");
            }
            foreach (var c in core.Civilizations.Values)
            {
                var item = _byId[(Faction, c.CivilizationId)];
                var home = Get(Station, c.InitialStationTypeId);
                var start = stations.Where(i => core.StationTypes[(short)i.Id].HasCapability(DataStationTypeIGC.SabmRestart)).ToList();
                Ref(item, "INITIAL STATION TYPE ID", c.InitialStationTypeId, home, start, "station");
                if (home is not null && !start.Contains(home))
                    Add(NoRestart, item, "INITIAL STATION TYPE ID", $"is {home.Id}, and \"{home.Name}\" does not have the ability CanRestartHere",
                        Example(start, "station with CanRestartHere"));
                Ref(item, "POD HULL TYPE ID", c.Lifepod, Get(Ship, c.Lifepod),
                    ships.Where(i => core.HullTypes[(short)i.Id].HasCapability(DataHullTypeIGC.HabmLifepod)), "escape pod");
            }
            foreach (var h in core.HullTypes.Values)
            {
                var item = _byId[(Ship, h.HullId)];
                foreach (short p in h.PreferredPartsTypes.TakeWhile(p => p != -1).Distinct())
                    Ref(item, "PREFERRED PART TYPES", p, Part(p), _parts, "part", end: ", and -1 after the last one");
                Successor(item, "SUCCESSOR HULL ID", h.SuccessorHullId, Get(Ship, h.SuccessorHullId), ships, "ship");
            }
            foreach (var p in core.PartTypes.Values)
            {
                var item = Part(p.PartId)!;
                Successor(item, "SUCCESSOR PART ID", p.SuccessorPartId, Part(p.SuccessorPartId), _parts, "part");
                if (p.Type is DataPartTypeIGC.Weapon w)
                    Ref(item, "PROJECTILE TYPE ID", w.ProjectileTypeId, Get(Shot, w.ProjectileTypeId), shots.Where(s => s.Name != "not used"), "shot");
            }
            foreach (var l in core.Launchers.Values)
            {
                var item = Part(l.PartId)!;
                Ref(item, "EXPENDABLE ID", l.ExpendabletypeId, Thrown(l.ExpendabletypeId), _thrown, "missile, mine, probe or chaff");
                Successor(item, "SUCCESSOR PART ID", l.SuccessorPartId, Part(l.SuccessorPartId), _parts, "part");
            }
            foreach (var p in core.ProbeTypes.Values)
                Ref(_byId[(Probe, p.ExpendableTypeId)], "PROJECTILE TYPE ID", p.ProjectileTypeId, Get(Shot, p.ProjectileTypeId), shots.Where(s => s.Name != "not used"), "shot", none: true);
            // Native looks the ship up when the drone is built (shipIGC.cpp:143-144), so it matters only for a drone that some
            // faction reaches with its own research. Shipped cores keep unfinished drones without a ship behind closed techs.
            var built = core.Civilizations.Values.Where(c => core.StationTypes.ContainsKey(c.InitialStationTypeId))
                .SelectMany(c => new ResearchTree(core, c.CivilizationId).ReachableNodes())
                .Select(n => n.Kind switch { "station" => n.ConstructorId, "drone" when n.PilotType != Allegiance.Core.Sim.Ship.PilotTypeBuilder => n.Id, _ => (short)-1 }).ToHashSet();
            foreach (var d in core.DroneTypes.Values)
            {
                var item = _byId[(Drone, d.DroneTypeId)];
                Ref(item, "HULL TYPE ID", d.HullTypeId, Get(Ship, d.HullTypeId), ships, "ship", rule: built.Contains(d.DroneTypeId) ? Missing : OddReference);
                Ref(item, "EXPENDABLE TYPE ID", d.EtidLaid, Thrown(d.EtidLaid), _thrown, "mine or probe", none: true, OddReference);
            }
            foreach (var t in core.TreasureSets.Values)
            {
                var item = _byId[(Treasure, t.TreasureSetId)];
                const string column = "TREASURES  OBJID TYPE CHANCEPCT";
                foreach (var e in t.Entries)
                    switch (e.Code)
                    {
                        case TreasureCode.Part:
                            Ref(item, column, e.TreasureId, Part((short)e.TreasureId), _parts, "part");
                            if (core.PartTypes.TryGetValue((short)e.TreasureId, out var part) && part.Type is DataPartTypeIGC.Pack { Amount: <= 2 } pack)
                                Add(Impossible, item, column, $"gives \"{part.Name}\", whose AMOUNT is {pack.Amount}", "an AMOUNT of 3 or more on a pack that is a treasure");
                            break;
                        case TreasureCode.Development:
                            Ref(item, column, e.TreasureId, Get(Research, (short)e.TreasureId), items.Where(i => i.Kind == Research), "research");
                            break;
                        case TreasureCode.Powerup:
                            if (e.TreasureId is 0 or > 0x1f)
                                Add(OddValue, item, column, $"has the powerup {e.TreasureId}, which gives nothing known",
                                    "a sum of 1 hull, 2 shield, 4 energy, 8 fuel, 16 ammo");
                            break;
                        case TreasureCode.Cash or TreasureCode.Flag: break;
                        default:
                            Add(TreasureCodeRule, item, column, $"has an entry of unknown kind {(int)e.Code}", "Part, Powerup, Development, Cash or Flag");
                            break;
                    }
                if (t.Entries.Sum(e => e.Chance) < 1)
                    Add(Impossible, item, column, "has no entry with a chance above 0", "at least one entry with a chance, for example 10");
            }
        }

        private void Must(CoreItem item, string column, float v, bool ok, string good, Rule? rule = null)
        {
            if (!ok && float.IsFinite(v)) Add(rule ?? OddValue, item, column, $"is {N(v)}", good);
        }

        /// <summary>Every cell that holds a number that is not one, or armour and damage numbers outside the table.</summary>
        private void Numbers()
        {
            foreach (var item in items)
                foreach (var (column, value) in item.Fields)
                {
                    if (item.Kind != ConstantKind && (column is "NAME" or "DESCRIPTION" || column.EndsWith(" NAME", StringComparison.Ordinal))) continue;
                    if (value.Split(' ').Any(t => t is "NaN" or "Infinity" or "-Infinity"))
                        Add(OddValue, item, column, "is not a real number", "an ordinary number");
                    int? n = column switch
                    {
                        "DAMAGE TYPE" or "DAMAGE CONSTANT ID" => CoreTable.ParseTokenInt(value) & 0x1f, // c_dmgidMask, igc.h:559-562
                        "ARMOR DEFENSE ID" or "SHIELD DEFENSE ID" or "DEFENSE CONSTANT ID" or "DEFENSE CONSTNAT ID"
                            or "DEFENSE CONSTANT ID (COMMENT)" => CoreTable.ParseTokenInt(value),
                        _ => null,
                    };
                    if (n >= CoreTable.CDefidMax) Add(DamageNumber, item, column, $"is {n}", "0 to 19, a line of the damage table in Constants.csv");
                    if (column == "PRICE" && CoreTable.ParseInt(value) < 0) Add(OddValue, item, column, $"is {value}, so buying it gives money", "0 or more");
                    if (column == "NAME" && value.Trim().Length == 0) Add(OddValue, item, column, "is empty", "a short name");
                }
        }

        private void Values()
        {
            foreach (var h in core.HullTypes.Values)
            {
                var i = _byId[(Ship, h.HullId)];
                Must(i, "MASS", h.Mass, h.Mass > 0, "above 0, for example 25", Impossible);
                Must(i, "SPEED", h.Speed, h.Speed > 0, "above 0, for example 100", Impossible);
                Must(i, "THRUST", h.Thrust, h.Thrust > 0, "above 0, or the ship cannot fly");
                Must(i, "LENGTH", h.Length, h.Length > 0, "above 0, or the ship has no size");
                Must(i, "HIT POINTS", h.HitPoints, h.HitPoints > 0, "above 0, or the ship dies at once");
                if (h.MaxWeapons > 8) Add(TooManyMounts, i, "MAX WEAPONS", $"is {h.MaxWeapons}", "0 to 8");
                if (h.MaxFixedWeapons > h.MaxWeapons)
                    Add(OddValue, i, "MAX FIXED WEAPONS", $"is {h.MaxFixedWeapons}, more than the {h.MaxWeapons} mounts of the ship", $"0 to {h.MaxWeapons}");
                for (int m = h.MaxFixedWeapons; m < h.Hardpoints.Length; m++)
                    if (h.Hardpoints[m].Fixed)
                        Add(OddValue, i, $"MOUNT {m + 1} FIXED", $"is true, but MAX FIXED WEAPONS is {h.MaxFixedWeapons}, so a gunner sits at a gun that cannot turn",
                            $"MAX FIXED WEAPONS {h.Hardpoints.Count(x => x.Fixed)}, with the fixed mounts first");
            }
            foreach (var s in core.StationTypes.Values)
            {
                var i = _byId[(Station, s.StationTypeId)];
                Must(i, "MAX ARMOR HP", s.MaxArmorHitPoints, s.MaxArmorHitPoints > 0, "above 0, for example 1000", Impossible);
                Must(i, "RADIUS", s.Radius, s.Radius > 0, "above 0, or the station has no size");
            }
            foreach (var p in core.PartTypes.Values)
            {
                var i = Part(p.PartId)!;
                switch (p.Type)
                {
                    case DataPartTypeIGC.Weapon w:
                        Must(i, "BURST TIME", w.DtimeBurst, w.DtimeBurst > 0, "the seconds between two shots, for example 0.2");
                        break;
                    case DataPartTypeIGC.Shield s:
                        Must(i, "MAX STRENGTH", s.MaxStrength, s.MaxStrength > 0, "above 0, for example 100", Impossible);
                        break;
                    case DataPartTypeIGC.Pack k when k.PackType > 1:
                        Add(OddValue, i, "TYPE", $"is {k.PackType}, which is neither ammo nor fuel", "0 for ammo, 1 for fuel");
                        break;
                }
            }
            foreach (var p in core.ProbeTypes.Values)
            {
                var i = _byId[(Probe, p.ExpendableTypeId)];
                if (p.ProjectileTypeId != -1)
                    Must(i, "TIME TO LIVE", p.DtimeBurst, p.DtimeBurst > 0,
                        "the seconds between two shots, for example 0.5 (the title of this column is wrong; LIFE SPAN is how long it lives)", Impossible);
                Must(i, "LIFE SPAN", p.Lifespan, p.Lifespan > 0, "the seconds it lives, for example 600");
            }
            foreach (var m in core.MissileTypes.Values)
            {
                var i = _byId[(Missile, m.ExpendableTypeId)];
                Must(i, "LIFE SPAN", m.Lifespan, m.Lifespan > 0, "the seconds it flies, for example 10");
                if (m.MaxLock != 0)
                {
                    Must(i, "LOCK TIME", m.LockTime, m.LockTime > 0, "above 0 for a missile with a MAX LOCK");
                    Must(i, "LOCK ANGLE", m.LockAngle, m.LockAngle > 0, "above 0 for a missile with a MAX LOCK");
                }
            }
            foreach (var m in core.MineTypes.Values)
                Must(_byId[(Mine, m.ExpendableTypeId)], "LIFE SPAN", m.Lifespan, m.Lifespan > 0, "the seconds it lives, for example 600");
            foreach (var s in core.ProjectileTypes.Values)
            {
                var i = _byId[(Shot, s.ProjectileTypeId)];
                if (i.Name == "not used") continue;
                Must(i, "LIFE SPAN", s.Lifespan, s.Lifespan > 0, "the seconds it flies, for example 1.5");
            }
            foreach (var d in core.DroneTypes.Values)
            {
                var i = _byId[(Drone, d.DroneTypeId)];
                if (!_never.Contains(i) && d.PilotType is not (0 or 2 or 5 or 6 or 9)) // igc.h:685-692
                    Add(OddValue, i, "PILOT TYPE", $"is {d.PilotType}", "0 miner, 2 wingman, 5 layer, 6 constructor or 9 carrier");
            }
            foreach (var c in core.Civilizations.Values) Factors(_byId[(Faction, c.CivilizationId)], c.GasBaseAttributes);
            foreach (var d in core.Developments.Values) Factors(_byId[(Research, d.DevelopmentId)], d.Gas);
            if (core.Civilizations.Count == 0)
                problems.Add(new(OddValue, "The core", "it has no faction, so no team can play it", "at least one line in Civilizations.csv"));

            void Factors(CoreItem i, float[] gas)
            {
                string[] c = Columns("GlobalAttributes");
                for (int k = 0; k < gas.Length; k++)
                    Must(i, "BONUS " + c[k + 2], gas[k], gas[k] > 0, "a factor above 0; 1 changes nothing, 1.1 adds a tenth");
            }
        }

        /// <summary>Native decides once per match what a side could ever have, assuming it captures every kind of station
        /// (CreateBuckets, sideigc.cpp:113-255); ships and parts use the same test per station (stationIGC.h:383-391).</summary>
        private void Reach()
        {
            static TechTreeBitMask M(byte[] b) => TechTreeBitMask.FromBytes(b);
            var settings = new ResearchSettings();
            var sides = new List<(TechTreeBitMask Start, TechTreeBitMask Side, TechTreeBitMask Station)>();
            foreach (var civ in core.Civilizations.Values)
            {
                var start = settings.StartingTechs(civ);
                var side = start;
                foreach (var p in core.PartTypes.Values) side = side.Or(M(p.TtbmEffects));
                foreach (short l in core.Launchers.Keys)
                    if (core.TryBuildExpendableLauncher(l, out var p)) side = side.Or(M(p.TtbmEffects));
                foreach (var s in core.StationTypes.Values) side = side.Or(M(s.TtbmEffects));
                for (var before = TechTreeBitMask.Empty; before != side;)
                {
                    before = side;
                    foreach (var d in core.Developments.Values)
                        if (M(d.TtbmRequired).IsSubsetOf(side)) side = side.Or(M(d.TtbmEffects));
                }
                sides.Add((start, side, core.StationTypes.Values.Aggregate(side, (t, s) => t.Or(M(s.TtbmLocal)))));
            }
            if (sides.Count == 0) return;

            bool Can(byte[] need, bool local) => sides.Any(s => M(need).IsSubsetOf(local ? s.Station : s.Side));
            void Test(CoreItem item, byte[] need)
            {
                bool local = item.Kind != Research;
                if (Can(need, local)) return;
                _never.Add(item);
                var missing = sides.Select(s => (local ? s.Station : s.Side).ToBytes())
                    .Select(have => need.Select((b, i) => (byte)(b & ~have[i])).ToArray()).MinBy(m => m.Sum(b => int.PopCount(b)))!;
                Add(NotReachable, item, "TECH REQUIRED", $"asks for {CoreItems.Techs(missing)}, and nothing in this core gives {(missing.Sum(b => int.PopCount(b)) == 1 ? "it" : "them")}",
                    "a tech that a faction, station, part or research gives (TECH EFFECT, TECH SELF, STARTING TECH)");
            }

            foreach (var d in core.Developments.Values.Where(d => d.DevelopmentId != Mission.TeamMoneyDevelopmentId))
            {
                var item = _byId[(Research, d.DevelopmentId)];
                Test(item, d.TtbmRequired);
                if (Can(d.TtbmRequired, false) && sides.All(s => DevelopmentLogic.IsObsolete(d, s.Start)))
                    problems.Add(new(Useless, item.Title, M(d.TtbmEffects).IsEmpty ? "it gives no tech and no bonus, so the game never offers it"
                        : "every faction starts with the tech it gives, so the game never offers it", "a TECH EFFECT nobody has at the start, or a bonus in GlobalAttributes.csv"));
            }
            var homes = core.Civilizations.Values.Select(c => c.InitialStationTypeId).ToHashSet();
            foreach (var s in core.StationTypes.Values.Where(s => !homes.Contains(s.StationTypeId))) Test(_byId[(Station, s.StationTypeId)], s.TtbmRequired);
            // A constructor is paid for through its station, so its own tech does not matter once a station names it.
            var stationsOf = core.StationTypes.Values.ToLookup(s => s.ConstructionDroneTypeId, s => _byId[(Station, s.StationTypeId)]);
            foreach (var d in core.DroneTypes.Values)
                if (!stationsOf[d.DroneTypeId].Any()) Test(_byId[(Drone, d.DroneTypeId)], d.TtbmRequired);
                else if (stationsOf[d.DroneTypeId].All(_never.Contains)) _never.Add(_byId[(Drone, d.DroneTypeId)]);
            var given = core.Civilizations.Values.Select(c => c.Lifepod).Concat(core.DroneTypes.Values.Select(d => d.HullTypeId)).ToHashSet();
            foreach (var h in core.HullTypes.Values.Where(h => !given.Contains(h.HullId))) Test(_byId[(Ship, h.HullId)], h.TtbmRequired);
            var found = core.TreasureSets.Values.SelectMany(t => t.Entries).Where(e => e.Code == TreasureCode.Part).Select(e => (short)e.TreasureId).ToHashSet();
            foreach (var p in Parts().Where(p => !found.Contains(p.PartId))) Test(Part(p.PartId)!, p.TtbmRequired);
        }

        private IEnumerable<DataPartTypeIGC> Parts()
        {
            foreach (var p in core.PartTypes.Values) yield return p;
            foreach (short l in core.Launchers.Keys)
                if (core.TryBuildExpendableLauncher(l, out var p)) yield return p;
        }

        private void Mounting()
        {
            // Packs ride in the hold, which takes anything (hullTypeIGC.h:204-205).
            foreach (var p in Parts().Where(p => p.EquipmentType != EquipmentType.Pack))
                if (!core.HullTypes.Values.Any(h => h.CanMountPart(p)))
                    Add(NoShip, Part(p.PartId)!, "PART MASK", $"is {p.PartMask}, and no ship allows all of that", "a mask that at least one ship or gun mount allows");
        }

        private void Models(string folder)
        {
            var files = Directory.EnumerateFiles(folder).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var i in items.Where(i => i.Kind is Ship or Station or Probe))
            {
                string model = i.Value("MODEL NAME") ?? "";
                if (!files.Contains(model + ".cvh")) Add(NoModel, i, "MODEL NAME", $"is \"{model}\", and there is no {model}.cvh", "the name of a model in the artwork folder, without its ending");
            }
        }
    }
}
