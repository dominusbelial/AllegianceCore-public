using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Allegiance.Bot;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Server;
using RsOracle.Journal;
using Srv = Allegiance.Server.Server;

namespace RsOracle.Runner;

/// <summary>
/// RS-H05b — the record-side situation the fixed V1 config is meant to reach, and the
/// bot script that reaches it with real wire inputs only. The taped inputs are the
/// only things the replay side sees; the script itself never runs there.
/// </summary>
public enum ConfigScript
{
    None,
    TieCollisions,
    CrossSector,
    Backpressure,
    Rotation,
    /// <summary>RS-H16 — the combat situation: the seated pilots fire the
    /// spawn's own combat weapon through the real FM_C_SHIP_UPDATE(24)
    /// control path (and one pilot admin-relocates into the other's sector so
    /// the rounds have a target). Real wire inputs only.</summary>
    Combat,
}

/// <summary>
/// RS-H05b — the sidecar every config-boot tape carries: the exact config bytes' SHA-256,
/// the seed, the tick budget and the build the tape was recorded from. A replay refuses a
/// tape whose sidecar, config file, seed or build do not match the ones it was given.
/// </summary>
public sealed record ConfigSidecar(int Format, string ConfigSha256, int Seed, int Ticks, string Build, string Script)
{
    public const int CurrentFormat = 1;

    public string ToJson() =>
        $"{{\"format\":{Format},\"configSha256\":\"{ConfigSha256}\",\"seed\":{Seed}," +
        $"\"ticks\":{Ticks},\"build\":\"{Build}\",\"script\":\"{Script}\"}}";

    public void Write(string path) => File.WriteAllText(path, ToJson() + "\n");

    public static ConfigSidecar Read(string path) => Parse(File.ReadAllText(path));

    public static ConfigSidecar Parse(string json)
    {
        int format = Int(json, "format");
        int seed = Int(json, "seed");
        int ticks = Int(json, "ticks");
        return new ConfigSidecar(format, Str(json, "configSha256"), seed, ticks, Str(json, "build"), Str(json, "script"));
    }

    private static int Int(string json, string name) => int.Parse(Str(json, name), CultureInfo.InvariantCulture);

    private static string Str(string json, string name)
    {
        string marker = "\"" + name + "\"";
        int at = json.IndexOf(marker, StringComparison.Ordinal);
        if (at < 0) throw new FormatException("sidecar missing " + name);
        at = json.IndexOf(':', at) + 1;
        while (at < json.Length && json[at] is ' ' or '\t') at++;
        if (json[at] == '"')
        {
            int end = json.IndexOf('"', at + 1);
            return json[(at + 1)..end];
        }
        int stop = at;
        while (stop < json.Length && json[stop] is not (',' or '}')) stop++;
        return json[at..stop].Trim();
    }
}

/// <summary>
/// RS-H05b — a config-boot mismatch the replay must refuse loudly (never a divergence
/// report, which would look like a game difference).
/// </summary>
public sealed class ConfigMismatchException(string message) : Exception(message);

/// <summary>RS-H05b — config-boot helpers: the config digest, the boot itself and the
/// admission/build checks a replay makes before it compares a single tick.</summary>
public static class ConfigBoot
{
    public static string Sha256Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    public static string DigestOf(string configPath, int seed) =>
        Sha256Hex(Encoding.UTF8.GetBytes($"{Sha256Hex(File.ReadAllBytes(configPath))}|seed={seed}"));

    /// <summary>Load the real <c>server.json</c> (with the seed imposed) — the same
    /// loader <see cref="ServerMain"/> uses, so every validation, env overlay and CLI
    /// precedence rule is the production one.</summary>
    public static ServerConfig Load(string configPath, int seed)
    {
        var config = ServerConfigLoader.Load(configPath, []);
        config.BenchmarkSeed = seed;
        return config;
    }

    /// <summary>
    /// Refuse a tape the caller cannot legitimately replay: the config file bytes, the
    /// seed, the build and the journal header's admission config must all match.
    /// </summary>
    public static void Verify(string configPath, int seed, string sidecarPath, JournalFile tape)
    {
        if (!File.Exists(sidecarPath))
            throw new ConfigMismatchException(
                $"config-boot replay needs the tape sidecar '{sidecarPath}' (config SHA-256 + seed + build); " +
                "record writes it next to the tape");
        var sidecar = ConfigSidecar.Read(sidecarPath);
        if (sidecar.Format != ConfigSidecar.CurrentFormat)
            throw new ConfigMismatchException($"sidecar format {sidecar.Format} is not supported (expected {ConfigSidecar.CurrentFormat})");
        string sha = Sha256Hex(File.ReadAllBytes(configPath));
        if (!sha.Equals(sidecar.ConfigSha256, StringComparison.OrdinalIgnoreCase))
            throw new ConfigMismatchException(
                $"config bytes differ from the recorded run: '{configPath}' is SHA-256 {sha}, " +
                $"the tape was recorded from {sidecar.ConfigSha256}");
        if (seed != sidecar.Seed)
            throw new ConfigMismatchException($"seed {seed} differs from the recorded seed {sidecar.Seed}");
        string build = InboundJournal.BuildVersion;
        if (!build.Equals(sidecar.Build, StringComparison.Ordinal))
            throw new ConfigMismatchException(
                $"build {build} differs from the recording build {sidecar.Build}");
        if (!tape.Header.OracleSha.Equals(build, StringComparison.Ordinal))
            throw new ConfigMismatchException(
                $"the tape was recorded by build '{tape.Header.OracleSha}', this host is '{build}'");
        byte[] local = InboundJournal.Digest(ServerHost.JournalConfig(tape.Header.Decouple));
        if (!local.AsSpan().SequenceEqual(tape.Header.ConfigDigest))
            throw new ConfigMismatchException(
                $"admission config digest {Convert.ToHexString(tape.Header.ConfigDigest.AsSpan(0, 8))} " +
                $"differs from this host's {Convert.ToHexString(local.AsSpan(0, 8))} (receive/queue limits or decoder mode)");
    }
}

/// <summary>
/// RS-H05b — the record-side population: real <see cref="Bot"/> clients on the real TCP
/// transport (the in-repo headless client the live tests use). Every situation is
/// produced by genuine wire inputs (LOGONREQ, POSITION_REQ, CS_PING, chat) — nothing is
/// written into the world by the harness.
/// </summary>
public sealed class BotPopulation : IDisposable
{
    private sealed class Pilot(Bot bot, string name, short side, short shipId)
    {
        public Bot Bot { get; } = bot;
        public string Name { get; } = name;
        public short Side { get; } = side;
        public short ShipId { get; set; } = shipId;
        public bool LogonSent { get; set; }
        public bool SideSent { get; set; }
        /// <summary>RS-H16 — the combat script's one-shot undock announce
        /// (FM_C_DOCKED(48) with StationID = NA): a spawned ship sits docked
        /// at its home station, and the server's control path drops a docked
        /// ship's SHIP_UPDATE (P518, FedSrv.CPP:4857 GetCluster()).</summary>
        public bool UndockSent { get; set; }
        /// <summary>RS-H16 — the combat script's one-shot ready-up (a
        /// debugMode=false mission waits for ready-up auto-start before it
        /// reaches STAGE_STARTED).</summary>
        public bool ReadySent { get; set; }
    }

    private readonly Srv _server;
    private readonly ConfigScript _script;
    private readonly List<Pilot> _pilots = [];
    private readonly Dictionary<short, int> _sectorOf = [];
    private readonly HashSet<(int Pilot, short Ballot)> _voted = [];
    private long _nextBurst;
    private long _nextWarp;
    private long _nextDraw;
    private bool _pendingDraw;

    public BotPopulation(Srv server, ConfigScript script, int bots)
    {
        _server = server;
        _script = script;
        for (int i = 0; i < bots; i++)
        {
            var bot = new Bot { AutoSelectSideAfterLogon = false, RetainRawCombatUpdates = false };
            _pilots.Add(new Pilot(bot, $"rs-h05b-{i}", (short)(i % 2), 0));
        }
        _nextBurst = 200;
        _nextWarp = 60;
        _nextDraw = 400;
    }

    public long SectorTransfers { get; private set; }
    public int Rotations { get; private set; }

    /// <summary>The fixture admin bearer the warp config's <c>adminCheats.secret</c>
    /// names: privilege then comes from the TAPED LOGONREQ bytes (Server.Privileges.cs
    /// compares them fixed-time), not from live-transport state, so the replay reaches
    /// the same decision the recording did.</summary>
    private const string Bearer = "rs-h05b-fixture-bearer";

    private static LogonRequest Request(string name) => new()
    {
        CharacterName = name, ZoneTicket = [1, 2, 3, 4],
        CDKey = Bearer, MissionPassword = "pw",
        FedsrvVer = LogonRequest.MsgVer, Time = 941u, DwCookie = uint.MaxValue,
        CrcFileList = -1, SteamAuthTicket = new byte[16], SteamAuthTicketLength = 0,
        SteamID = 9430000000000000000ul, DrmHash = "rs-h05b",
    };

    public long ArmedAtTick { get; private set; } = -1;

    public void BeforeTick(long tick)
    {
        foreach (var p in _pilots) ConnectOrAdvance(p);
        if (!Armed())
        {
            // Real sockets need real time: a 1 ms tick lets the greet/logon/side
            // exchange complete in the first few dozen ticks instead of after the run.
            Thread.Sleep(1);
            return;
        }
        if (ArmedAtTick < 0) ArmedAtTick = tick;
        switch (_script)
        {
            case ConfigScript.TieCollisions:
                foreach (var p in _pilots) p.Bot.SendPing((uint)(tick * 1000));
                break;
            case ConfigScript.CrossSector:
                foreach (var p in _pilots) p.Bot.SendPing((uint)(tick * 1000));
                if (tick >= _nextWarp) { RelocateNext(tick); _nextWarp = tick + 40; }
                break;
            case ConfigScript.Backpressure:
                if (tick >= _nextBurst)
                {
                    // A real flood: 2,200 frames from one peer inside one drain window
                    // (over the 2,048 un-handled-event cap, and over the 256 per-peer
                    // fair share for the drains that follow).
                    for (int i = 0; i < 2200; i++) _pilots[0].Bot.SendPing((uint)(tick * 1000 + i));
                    Thread.Sleep(300);   // let the frames reach the queue before the drain
                    _nextBurst = tick + 200;
                }
                else
                {
                    foreach (var p in _pilots) p.Bot.SendPing((uint)(tick * 1000));
                }
                break;
            case ConfigScript.Rotation:
                TickRotation(tick);
                break;
            case ConfigScript.Combat:
                TickCombat(tick);
                break;
        }
    }

    public void AfterTick(long tick)
    {
        var mission = _server.Missions.Count > 0 ? _server.Missions[0] : null;
        int transfers = 0;
        var live = new HashSet<short>();
        foreach (var row in _server.Ships)
        {
            var ship = row.Ship;
            live.Add(ship.Id);
            int sector = ship.Sector?.Id ?? -1;
            if (_sectorOf.TryGetValue(ship.Id, out int before) && before != sector) transfers++;
            _sectorOf[ship.Id] = sector;
        }
        foreach (short id in _sectorOf.Keys.Where(id => !live.Contains(id)).ToArray()) _sectorOf.Remove(id);
        SectorTransfers += transfers;
        // A rotation replaces _missions[idx] with a freshly assembled Mission while
        // RETAINING the cookie (RotateMissionAfterGameOver: fresh.Cookie = mission.Cookie,
        // Server.Lobby.cs:754), so the world identity is the object, not the cookie.
        if (mission is not null)
        {
            if (_lastMission is not null && !ReferenceEquals(mission, _lastMission)) Rotations++;
            _lastMission = mission;
        }
    }

    private Mission? _lastMission;

    private bool Armed()
    {
        int seated = 0;
        foreach (var p in _pilots)
        {
            var row = _server.Ships.FirstOrDefault(r => r.Ship.Id == p.ShipId);
            if (row?.Ship is { SideId: >= 0 } ship && ship.Sector is not null)
            {
                seated++;
                p.ShipId = ship.Id;
            }
        }
        return seated == _pilots.Count;
    }

    private void ConnectOrAdvance(Pilot p)
    {
        if (!p.Bot.Connected)
        {
            p.Bot.Connect(_server.BoundPort, p.Name);
            return;
        }
        if (p.Bot.Ack is null)
        {
            if (!p.LogonSent) { p.Bot.SendLogonRequest(Request(p.Name)); p.LogonSent = true; }
            return;
        }
        // The logon ack reserves the ship id; the SET_CLUSTER assignment only follows
        // the side choice, so the side request is sent from the ack (the real client's
        // order: LOGONACK -> POSITION_REQ -> SET_CLUSTER).
        if (p.Bot.Ack is { } ack)
        {
            if (ack.ShipID > 0) p.ShipId = ack.ShipID;
            if (!p.SideSent)
            {
                p.Bot.SendPositionReq(p.Side);
                p.SideSent = true;
            }
        }
        // Migration after a rotation re-assigns a fresh ship: always follow the
        // latest SET_CLUSTER.
        if (p.Bot.ShipAssignment is { } assignment) p.ShipId = assignment.Ship.ShipId;
    }

    private void RelocateNext(long tick)
    {
        var mission = _server.Missions.FirstOrDefault();
        var p = _pilots[0];
        var row = _server.Ships.FirstOrDefault(r => r.Ship.Id == p.ShipId);
        if (mission is null || row?.Ship is null) return;
        var sectors = mission.Sectors.OrderBy(s => s.Id).ToArray();
        if (sectors.Length < 2) return;
        var ship = row.Ship;
        short here = ship.Sector?.Id ?? sectors[0].Id;
        int index = Array.FindIndex(sectors, s => s.Id == here);
        var dest = sectors[(index + 1) % sectors.Length];
        float[] at = dest.Stations.Count > 0
            ? [dest.Stations[0].Position[0], dest.Stations[0].Position[1] + 100f, dest.Stations[0].Position[2]]
            : [0f, 100f, 0f];
        // A genuine client chat line; the server's admin-relocate handler calls the
        // SAME warp-transit body (RelocateShipToSector) a real warp uses.
        p.Bot.SendChat(FormattableString.Invariant(
            $"relocate {ship.Id} {dest.Id} {at[0]:0.###} {at[1]:0.###} {at[2]:0.###}"));
    }

    private void TickRotation(long tick)
    {
        // The draw needs a STARTED mission (the boot countdown is 15 s = 300 ticks), so a
        // request that produces no ballot is re-sent until one appears.
        var accept = _pilots[0].Bot.Ballots.FirstOrDefault(b => b.OtInitiator == (short)IgcObjectType.Side);
        if (accept is not null)
        {
            // Every eligible voter on the accepting side must vote (PendingBallot
            // resolves only when all votes are in, fsmission.cpp:5836-5875).
            for (int i = 0; i < _pilots.Count; i++)
                if (_pilots[i].Side == 0 && _voted.Add((i, accept.BallotId)))
                    _pilots[i].Bot.SendVote(accept.BallotId, true);
            _pendingDraw = false;
        }
        if (_pilots[1].Bot.GameOvers.Count > 0)
        {
            _pilots[1].Bot.ResetGameOvers();
            _voted.Clear();
            _pendingDraw = false;
            _nextDraw = tick + 250;
        }
        if (tick < _nextDraw) return;
        if (_pendingDraw && accept is null)
        {
            _pendingDraw = false;   // the last request produced no ballot: retry below
            _nextDraw = tick;
        }
        if (!_pendingDraw)
        {
            _pilots[1].Bot.SendChat("#draw");
            _pendingDraw = true;
            _nextDraw = tick + 40;
        }
    }

    /// <summary>RS-H16 — one combat tick. Every seated pilot holds full
    /// throttle with EVERY weapon selected and fires: the server resolves the
    /// fire from the real <c>FM_C_SHIP_UPDATE(24)</c> control/state path
    /// (<c>Weapon.cs:429-434</c> reads the <c>AllWeapons</c> bit), so the
    /// rounds, hits, explosions and the GUNFIRE_BATCH(221) coalescing are all
    /// genuine sim outcomes. At <c>_combatRelocateTick</c> pilot 1
    /// admin-relocates into pilot 0's sector (the same genuine chat handler
    /// the CrossSector script uses) so the two ships share a sector and the
    /// rounds have a target. The cloak bit is toggled on a cadence so the
    /// owner-only cloak channel is exercised too.</summary>
    private long _combatRelocateTick = -1;

    private void TickCombat(long tick)
    {
        // A debugMode=false mission waits for ready-up auto-start; every
        // seated pilot readies once (the genuine FM_C_PLAYER_READY wire
        // input), then the mission runs its countdown to STAGE_STARTED.
        var mission = _server.Missions.FirstOrDefault();
        if (mission is null) return;
        if (mission.Stage != MissionStage.Started)
        {
            foreach (var p in _pilots)
            {
                if (!p.ReadySent && p.ShipId > 0)
                {
                    p.Bot.SendPlayerReady(true, p.ShipId);
                    p.ReadySent = true;
                }
            }
            return;
        }
        // Phase machine from the first STAGE_STARTED tick (the trial-7
        // recipe — the one recording that produced real collisions and
        // kills): full-throttle flight with a slow yaw sweep from the start;
        // pilot 1 admin-relocates into pilot 0's sector 10 ticks in; the
        // sim's own wingman-combat leg holds the ships' standoff throttle
        // whatever the wire commands say, so the flight legs stay genuine
        // wire inputs and the situation stays honest.
        if (_combatRelocateTick < 0)
        {
            // A spawned ship sits docked at its home station; the control
            // path drops a docked ship's SHIP_UPDATE (P518), so every pilot
            // sends the pure-undock announce (FM_C_DOCKED(48), StationID NA)
            // first — the same genuine wire input a real client's launch
            // button follows.
            foreach (var p in _pilots)
            {
                if (!p.UndockSent)
                {
                    p.Bot.SendDocked();
                    p.UndockSent = true;
                }
            }
            _combatRelocateTick = tick + 10;
            return;
        }
        long elapsed = tick - _combatRelocateTick;
        if (elapsed == 0) RelocatePilotToPilotSector(_pilots[1], _pilots[0]);
        // Phase 2: the sweep-fire.
        // A same-side command chat every 80 ticks: pilot 0 sends a legal
        // order chat (CommandID != c_cidNone, non-Everyone target) aimed at
        // pilot 2's ship — the server's P457 relay queues it on the
        // same-side real-player recipient and unicasts
        // QUEUED_COMMAND_UPDATE(215) to its owner (the genuine wire input
        // WinTrek's commander chat uses; the 15 s auto-reject then unicasts
        // the CidNone clear).
        if (elapsed % 80 == 0 && _pilots[2].ShipId > 0)
        {
            _pilots[0].Bot.SendChat(
                "order",
                ChatTarget.Team,
                commandId: OrderChange.CidAttack,
                objectModel: false,
                oidTarget: _pilots[2].ShipId,
                otTarget: (short)IgcObjectType.Ship);
        }
        foreach (var (p, index) in _pilots.Select((p, i) => (p, i)))
        {
            float yaw = index % 2 == 0 ? 0.05f : -0.05f;
            int state = ShipControlState.AllWeapons
                | ShipControlState.SelectedWeaponOne
                | ShipControlState.ForwardButton;
            // Toggle the cloak bit every 40 ticks: the owner-only cloak
            // channel (OwnShipCloakUpdate 220) rides state changes.
            if ((tick / 40) % 2 == 0) state |= ShipControlState.CloakActive;
            p.Bot.CommandControls(new ControlData(yaw, 0f, 0f, 1f), state);
        }
    }

    /// <summary>RS-H16 — relocate <paramref name="pilot"/> into
    /// <paramref name="target"/>'s current sector with the same genuine admin
    /// chat line the CrossSector script uses (the server's admin-relocate
    /// handler calls the same warp-transit body a real warp uses).</summary>
    private void RelocatePilotToPilotSector(Pilot pilot, Pilot target)
    {
        var mission = _server.Missions.FirstOrDefault();
        var row = _server.Ships.FirstOrDefault(r => r.Ship.Id == target.ShipId);
        if (mission is null || row?.Ship is null) return;
        var here = row.Ship.Sector;
        if (here is null) return;
        // Aim 25 units off the TARGET ship's live position: the relocating
        // pilot lands right next to the enemy it is about to sweep-fire at
        // (the trials' station/origin/60-unit fallbacks left the ships apart
        // or drifting, so the held fire only ever connected with rocks).
        float[] at = [
            row.Ship.Position.X + 25f,
            row.Ship.Position.Y,
            row.Ship.Position.Z,
        ];
        pilot.Bot.SendChat(FormattableString.Invariant(
            $"relocate {pilot.ShipId} {here.Id} {at[0]:0.###} {at[1]:0.###} {at[2]:0.###}"));
    }

    private bool _disposed;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var p in _pilots) p.Bot.Dispose();
    }
}

/// <summary>RS-H05b — the counters a recording proves its situation with; printed as
/// one JSON line by <c>record</c> and quoted in the report.</summary>
public sealed record ConfigCounters(
    int Ticks, long Bytes, int Arrivals, int Joins, int Leaves, int DrainedReceives,
    int TieDrains, int TieFramePairs, int RefusedFrames, int CarriedSegments, int MaxDeferred,
    int SectorTransfers, int Rotations)
{
    public string ToJson() =>
        $"{{\"ticks\":{Ticks},\"tapeBytes\":{Bytes},\"arrivals\":{Arrivals},\"joins\":{Joins}," +
        $"\"leaves\":{Leaves},\"drainedReceives\":{DrainedReceives}," +
        $"\"tieDrains\":{TieDrains},\"tieFramePairs\":{TieFramePairs}," +
        $"\"refusedFrames\":{RefusedFrames},\"carriedSegments\":{CarriedSegments},\"maxDeferred\":{MaxDeferred}," +
        $"\"sectorTransfers\":{SectorTransfers},\"rotations\":{Rotations}}}";

    /// <summary>Derive the tape-visible counters from the recorded tape (the same file the
    /// replay reads, so the numbers describe exactly what the replay must reproduce).</summary>
    public static ConfigCounters FromTape(string tapePath, int transfers, int rotations)
    {
        var tape = JournalFile.ReadFile(tapePath);
        int ties = 0, pairs = 0, drained = 0;
        foreach (var segment in tape.Segments)
        {
            if (segment.Drain is not { } drain) continue;
            var perPeer = new Dictionary<uint, int>();
            foreach (var entry in drain.Selected)
            {
                if (entry.Kind != 0) continue;
                drained++;
                perPeer[entry.Peer] = perPeer.GetValueOrDefault(entry.Peer) + 1;
            }
            if (perPeer.Count >= 2)
            {
                ties++;
                // Every receive in this drain happened in the same drain window (the
                // tape's equal-time case): count the unordered frame pairs across peers.
                int frames = perPeer.Values.Sum();
                pairs += frames * (frames - 1) / 2;
            }
        }
        int carried = tape.Segments.Count(s => s.Drain is { Lanes.Count: > 0 });
        int maxDeferred = tape.Segments.Max(s => s.End?.Deferred ?? 0);
        return new ConfigCounters(
            tape.Segments.Count, new FileInfo(tapePath).Length, tape.Arrivals.Count,
            tape.Arrivals.Count(a => a.Kind == 1), tape.Arrivals.Count(a => a.Kind == 2),
            drained, ties, pairs, tape.Refusals.Count, carried, maxDeferred, transfers, rotations);
    }
}