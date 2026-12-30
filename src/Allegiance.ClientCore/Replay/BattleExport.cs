using System.Buffers;
using System.IO.Compression;
using System.Text.Json;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Visual;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Replay;

/// <summary>
/// TR4A — turns a match recording into plain data for a trailer: where the ships and the places of a match are, at a
/// fixed rate, in the poses the client would draw. It plays the file into an offline <see cref="ConnectionSession"/>
/// exactly as the rewatch does, <c>docs/BATTLE_EXPORT.md</c> is the format's reference.
/// <para><b>The pose.</b> Every sample is <see cref="ClientWorld.TryGetRenderPose"/> — the dead-reckoner's forward
/// replay of the flight model from the last server pose (<c>ClientWorld.cs:1337</c>, <c>ShipDeadReckoner.cs:237</c>),
/// the call the flight renderer itself makes (<c>Game1.Flight.cs:745</c>) — not the last message. Ships the player could
/// not see carry no sample: their gap stays a gap.</para>
/// <para><b>Nothing personal.</b> A ship is named "ship N" from its id, never a player's, and no chat or address is
/// read: only ids, geometry, hulls and sides leave the recording.</para>
/// </summary>
public static class BattleExport
{
    /// <summary>Format word of <c>battle.json</c>; rows of <c>ships.ndjson.gz</c> are versionless and follow it.</summary>
    public const string Format = "allegiance-battle-export";
    public const int Version = 1;

    /// <summary>Native's acceptance window for a ship update (<c>Igc/shipIGC.cpp:3113-3115</c>,
    /// <see cref="Flight.ShipDeadReckoner.ExtrapolationCap"/>): a pose older than this is not something the client
    /// still knows — the ship is a gap from there.</summary>
    public const double FreshSeconds = Flight.ShipDeadReckoner.ExtrapolationCap;

    public sealed class Options
    {
        public required string Source { get; init; }
        public required string OutputFolder { get; init; }
        /// <summary>First moment exported, seconds into the match.</summary>
        public double FromSeconds { get; init; }
        /// <summary>Last moment exported (null: the end of the match).</summary>
        public double? ToSeconds { get; init; }
        /// <summary>One sector only, or null for all the client saw.</summary>
        public short? SectorId { get; init; }
        /// <summary>Samples a second (fixed).</summary>
        public int Rate { get; init; } = 30;
        /// <summary>The static core the recording names; null for the client's own resolver (the artwork path).</summary>
        public Func<string, StaticCore?>? CoreResolver { get; init; }
        /// <summary>This build's version, so a file of another version is known for one (as the client does).</summary>
        public string GameVersion { get; init; } = "0.0.0";
    }

    public sealed record Result(
        string BattleJson, string ShipsFile, double Seconds, int Rate, long Frames,
        int Ships, int Lives, long Samples, double Bytes, double LongestGapSeconds,
        string ShotsFile, string MissilesFile, string BlastsFile, string EventsFile,
        int Shots, int Missiles, int Blasts, int Events, int ShotsAlreadyFlying, long PeakMemoryBytes);

    /// <summary>Export <paramref name="options"/>, writing <c>battle.json</c>, <c>ships.ndjson.gz</c>,
    /// <c>shots.ndjson.gz</c>, <c>missiles.ndjson.gz</c>, <c>explosions.ndjson.gz</c> and <c>events.json</c>.</summary>
    public static Result Write(Options options)
    {
        if (options.Rate is < 1 or > 240) throw new ArgumentOutOfRangeException(nameof(options), "rate must be 1..240");
        if (options.FromSeconds < 0) throw new ArgumentOutOfRangeException(nameof(options), "from must not be negative");
        Directory.CreateDirectory(options.OutputFolder);
        if (Allegiance.Core.Recording.BattleLogReader.IsBattleLog(options.Source)) return BattleLogExport.Write(options);   // SB1

        using var replay = new MatchReplay(options.Source, options.GameVersion);
        using var session = new ConnectionSession();
        var world = session.World;
        if (options.CoreResolver is { } cores) world.MissionCoreResolver = cores;
        // Playback has no own-ship simulation, so the local ship is dead-reckoned from its updates like the others
        // (the rewatch does the same, Game1.Rewatch.cs:194).
        world.ReckonOwnShip = true;
        world.RemoteShipHullResolver = (side, hullId) => HullStats(world, side, hullId);

        (long from, long to) = Window(replay, options);
        var recorder = new Recorder(world, options.Rate, options.SectorId) { FromMs = (int)(from / 1000), ToMs = (int)(to / 1000) };
        // TR4B — the world's own tap: every message it applies is seen here with the recording's clock on it, so a
        // blast knows the ship it claimed and a missile its entry (ClientWorld.Applied, ClientWorld.cs:1304).
        world.Applied = recorder.Observe;
        long step = 1_000_000L / options.Rate;
        for (long at = from; at <= to; at += step)
        {
            replay.AdvanceTo(session, at);
            recorder.Frame(at);
        }
        recorder.Close(to);
        world.Applied = null;

        string ships = Path.Combine(options.OutputFolder, "ships.ndjson.gz");
        string battle = Path.Combine(options.OutputFolder, "battle.json");
        string shots = Path.Combine(options.OutputFolder, "shots.ndjson.gz");
        string missiles = Path.Combine(options.OutputFolder, "missiles.ndjson.gz");
        string blasts = Path.Combine(options.OutputFolder, "explosions.ndjson.gz");
        string events = Path.Combine(options.OutputFolder, "events.json");
        recorder.WriteShips(ships);
        recorder.WriteShots(shots);
        recorder.WriteMissiles(missiles);
        recorder.WriteBlasts(blasts);
        recorder.WriteEvents(events);
        recorder.WriteWorld(replay, options, battle);
        long bytes = new[] { ships, battle, shots, missiles, blasts, events }.Sum(f => new FileInfo(f).Length);
        return new Result(battle, ships, (to - from) / 1e6, options.Rate, recorder.Frames, recorder.ShipCount,
            recorder.LifeCount, recorder.SampleCount, bytes, recorder.LongestGapSeconds,
            shots, missiles, blasts, events, recorder.ShotCount, recorder.MissileCount, recorder.BlastCount,
            recorder.EventCount, recorder.ShotsAlreadyFlying, System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64);
    }

    private static (long From, long To) Window(MatchReplay replay, Options options)
    {
        long from = (long)Math.Round(options.FromSeconds * 1e6);
        long end = options.ToSeconds is { } s ? (long)Math.Round(s * 1e6) : replay.DurationMicroseconds;
        return (Math.Clamp(from, 0, replay.DurationMicroseconds), Math.Clamp(end, from, replay.DurationMicroseconds));
    }

    /// <summary>The <see cref="ClientWorld.RemoteShipHullResolver"/> body: the hull record from the recording's own
    /// core, times the side's global attributes — the client's own rule (<c>Game1.Prediction.cs:365-395</c>). The
    /// afterburner is absent for a ship whose parts are unknown, as it is for the client.</summary>
    internal static (Flight.ShipDeadReckoner.HullStats Stats, float AfterburnerMaxThrust)? HullStats(ClientWorld world, short side, short hullId)
    {
        if (world.MissionCore is not { } core || !core.HullTypes.TryGetValue(hullId, out var hull)) return null;
        var gas = world.GlobalAttributesFor(side);
        return (Flight.ShipDeadReckoner.HullStats.FromHull(hull,
            gas.Get(GlobalAttributeSet.Thrust), gas.Get(GlobalAttributeSet.MaxSpeed),
            gas.Get(GlobalAttributeSet.TurnRate), gas.Get(GlobalAttributeSet.TurnTorque)), 0f);
    }

    // ── what both sources write the same way (SB1) ──────────────────────────

    /// <summary><c>source</c> in <c>battle.json</c>.</summary>
    internal const string FromPlayer = "player recording", FromServer = "server log";

    internal static readonly string[] EventKinds =
        ["shot", "missile launch", "missile hit", "ship destroyed", "station destroyed", "station captured", "sector change", "launch", "dock"];

    /// <summary><c>battle.json</c> up to its sides; times in seconds.</summary>
    internal static void WriteBattleHead(Utf8JsonWriter json, string map, string madeByVersion, int rate, double from, double to, double duration)
    {
        json.WriteString("format", Format);
        json.WriteNumber("version", Version);
        json.WriteString("map", map);
        json.WriteString("madeByVersion", madeByVersion);
        json.WriteNumber("rate", rate);
        json.WriteStartObject("times");
        json.WriteNumber("from", from);
        json.WriteNumber("to", to);
        json.WriteNumber("duration", duration);
        json.WriteEndObject();
        json.WriteStartObject("axes");
        json.WriteString("forward", "-Z");
        json.WriteString("up", "+Y");
        json.WriteString("right", "+X");
        // Right x up = backward = -forward is the ordinary right-handed rule (X x Y = Z), so the exported frame
        // is right-handed. The sim's own frame (forward, up, right) is the other way round — see the docs.
        json.WriteString("handedness", "right-handed (right x up = backward = -forward)");
        json.WriteString("position", "world units, metres");
        json.WriteString("orientation", "quaternion [w,x,y,z], model local axes to world; the model's nose points -Z");
        json.WriteString("spin", "axis is unit length, rate in radians a second");
        json.WriteEndObject();
        json.WriteStartArray("shipSampleFields");
        foreach (string field in new[]
            { "timeMs", "sector", "x", "y", "z", "qw", "qx", "qy", "qz", "vx", "vy", "vz", "throttle", "booster", "hullShare" })
            json.WriteStringValue(field);
        json.WriteEndArray();
    }

    /// <summary><c>events.json</c> up to its events; times in seconds.</summary>
    internal static void WriteEventsHead(Utf8JsonWriter json, int rate, double from, double to)
    {
        json.WriteString("format", Format);
        json.WriteNumber("version", Version);
        json.WriteNumber("rate", rate);
        json.WriteStartObject("times");
        json.WriteNumber("from", from);
        json.WriteNumber("to", to);
        json.WriteEndObject();
        json.WriteStartObject("strength");
        json.WriteString("shot", "min(1, rounds in the burst / 15)");
        json.WriteString("missileLaunch", "0.35, a fixed launch");
        json.WriteString("missileHit", "0.6, a fixed hit");
        json.WriteString("shipDestroyed", "0.7, a fixed death; the size of its blast is in explosions.ndjson.gz");
        json.WriteString("stationDestroyed", "1.0, the largest blast in the preset table");
        json.WriteString("stationCaptured", "0.5, a fixed event");
        json.WriteString("sectorChange", "0.3, a fixed event");
        json.WriteString("launch", "0.35, a fixed event");
        json.WriteString("dock", "0.25, the quietest event");
        json.WriteEndObject();
    }

    /// <summary>The preset's own name for the category (<c>trekigc.cpp:95-177</c>).</summary>
    internal static string Category(int type) => type switch
    {
        ExplosionType.Mine => "mine",
        ExplosionType.Missile => "missile",
        ExplosionType.SmallShip => "small ship",
        ExplosionType.BigShip => "big ship",
        ExplosionType.SmallStation => "small station",
        ExplosionType.LargeStation => "large station",
        ExplosionType.Asteroid => "asteroid",
        _ => "unknown",
    };

    // ── the frame sampler ───────────────────────────────────────────────────

    private struct Sample
    {
        public int TimeMs;
        public short Sector;
        public float X, Y, Z;
        public float Qw, Qx, Qy, Qz;
        public float Vx, Vy, Vz;
        public float Throttle;
        public float HullShare;
        public bool Booster;
    }

    private sealed class Life
    {
        public short ShipId;
        public int Index;
        public short Side, Hull;
        public int StartMs;
        public int EndMs = -1;
        public string Ending = "end";
        public readonly List<Sample> Samples = new();
    }

    // ── TR4B: shots, missiles, explosions and the music's events ────────────

    /// <summary>How a shot ended, as the client can know it (<see cref="ProjectileEntity"/>'s lifespan expiry, or a
    /// <c>PROJECTILE_HULL_HIT(213)</c> paired with the round).</summary>
    private enum ShotEnd : byte { RanOut = 0, Hit = 1, Flying = 2 }

    private struct ShotRecord
    {
        public int StartMs;
        public int EndMs;
        public short Sector, Shooter, Side, Type;
        public IgcObjectType LauncherKind;
        public ShotEnd Ending;
        /// <summary>The round was already in the air when the window opened (fired before <c>--from</c>).</summary>
        public bool FlyingAtFrom;
        public float X, Y, Z, Vx, Vy, Vz, Ex, Ey, Ez, Life;
    }

    private struct MissileSample
    {
        public int TimeMs;
        public short Sector;
        public float X, Y, Z, Fx, Fy, Fz;
    }

    private sealed class MissileRecord
    {
        public short Id, Launcher, Side, Type, Sector, TargetId;
        public int TargetType;
        public int StartMs;
        public int EndMs = -1;
        public string Ending = "flying";
        public float X, Y, Z, Ex, Ey, Ez;
        public readonly List<MissileSample> Samples = new();
    }

    private struct BlastRecord
    {
        public int TimeMs;
        public short Sector, Id;
        public int Type;
        public string BlewUp;
        public float X, Y, Z;
    }

    private struct EventRecord
    {
        public int TimeMs;
        public short Sector, Side, Id;
        public string Kind;
        public float Strength;
        public float X, Y, Z;
        public int LengthMs;
        public int Count;
    }

    private sealed class Recorder(ClientWorld world, int rate, short? only)
    {
        private readonly Dictionary<short, Life> _current = [];
        private readonly List<Life> _lives = [];
        private readonly int _stepMs = 1000 / Math.Max(1, rate);
        public long Frames { get; private set; }
        public long SampleCount { get; private set; }
        public double LongestGapSeconds { get; private set; }
        public int ShipCount => _lives.Select(l => l.ShipId).Distinct().Count();
        public int LifeCount => _lives.Count;

        // ── TR4B state ──
        /// <summary>First moment of the window, ms: a message that arrived before it belongs to no part of the export.</summary>
        public int FromMs { get; init; }
        /// <summary>Last moment of the window, ms: a round still in the air here has no end the client knows.</summary>
        public int ToMs { get; init; }
        /// <summary>Current match time, ms — the clock the world held while it applied the message being observed.</summary>
        private int _nowMs;
        private readonly List<ShotRecord> _shots = [];
        /// <summary>Rounds delivered before <c>--from</c> that are still in the air when the window opens.</summary>
        private readonly List<ShotRecord> _preWindow = [];
        private readonly List<int> _openShots = [];          // indices into _shots whose ending is not decided yet
        private readonly List<MissileRecord> _missiles = [];
        private readonly Dictionary<short, MissileRecord> _missileById = [];
        private readonly List<BlastRecord> _blasts = [];
        private int _blastsSeen;                             // how many world.Explosions entries we have read
        private readonly List<EventRecord> _events = [];
        private readonly Dictionary<short, (short Side, double At)> _kills = [];
        private (short Id, short Sector, double At)? _stationEnd, _mineEnd;
        private (short Id, short Sector, Vector3 Position, double At)? _missileEnd;
        private int _shotsAtFrom;
        /// <summary>The match time of the last frame sampled, ms.</summary>
        private int _lastMs;

        public int ShotCount => _shots.Count;
        public int MissileCount => _missiles.Count;
        public int BlastCount => _blasts.Count;
        public int EventCount => _events.Count;
        /// <summary>Rounds already in the air when the window opened (they carry <c>flyingAtFrom</c>).</summary>
        public int ShotsAlreadyFlying => _shotsAtFrom;

        public void Frame(long at)
        {
            Frames++;
            int ms = _lastMs = (int)(at / 1000);
            double now = at / 1e6;
            if (Frames == 1) PromotePreWindow();
            CaptureMissiles(ms);
            foreach (var ship in world.Ships.Values)
            {
                var life = _current.GetValueOrDefault(ship.ShipId);
                bool present = Visible(ship, now);
                if (life is not null && life.Hull != ship.HullId) { End(life, "hull change", ms); life = null; }
                if (life is not null && ship.IsDead) { End(life, "destroyed", ms); life = null; }
                if (life is not null && ship.IsGone)
                {
                    End(life, ship.State == ShipStatusMessage.StateDocked || ship.StationId >= 0 ? "docked" : "left view", ms);
                    life = null;
                }
                if (life is null)
                {
                    if (!present || only is { } id && ship.PoseSectorId != id) continue;
                    life = new Life { ShipId = ship.ShipId, Index = NextIndex(ship.ShipId), Side = ship.SideId, Hull = ship.HullId, StartMs = ms };
                    _current[ship.ShipId] = life;
                    _lives.Add(life);
                }
                if (!present) continue;
                if (only is { } sector && ship.PoseSectorId != sector) continue;
                life.Samples.Add(Pose(ship, ms, now));
                SampleCount++;
                TrackGap(life);
            }
            Prune(ms);
        }

        private int NextIndex(short shipId) => _lives.Count(l => l.ShipId == shipId);

        /// <summary>Drawable in its sector and posed recently enough to be known
        /// (<see cref="ShipEntity.CanDrawInSector"/>, <see cref="FreshSeconds"/>).</summary>
        private static bool Visible(ShipEntity ship, double now) =>
            ship.Latest is not null && ship.PoseSectorId is { } sector && ship.CanDrawInSector(sector)
            && now - ship.LatestArrivalTime <= FreshSeconds;

        private Sample Pose(ShipEntity ship, int ms, double now)
        {
            var latest = ship.Latest!;
            Vector3 position;
            Orientation orientation;
            if (!world.TryGetRenderPose(ship.ShipId, now, out position, out orientation))
            {
                position = latest.Position;
                orientation = latest.Orientation;
            }
            var velocity = world.TryGetRenderVelocity(ship.ShipId, out var v) ? v : latest.Velocity;
            var q = Quaternion(orientation);
            return new Sample
            {
                TimeMs = ms,
                Sector = ship.PoseSectorId!.Value,
                X = R(position.X), Y = R(position.Y), Z = R(position.Z),
                Qw = R4(q.W), Qx = R4(q.X), Qy = R4(q.Y), Qz = R4(q.Z),
                Vx = R(velocity.X), Vy = R(velocity.Y), Vz = R(velocity.Z),
                Throttle = R3(latest.Controls.Throttle),
                HullShare = R3(latest.HullFraction),
                Booster = latest.Power > 0f && (latest.StateM & ShipControlState.AfterburnerButton) != 0,
            };
        }

        private static float R(float v) => float.IsFinite(v) ? MathF.Round(v, 2) : 0f;
        private static float R3(float v) => float.IsFinite(v) ? MathF.Round(v, 3) : 0f;
        private static float R4(float v) => float.IsFinite(v) ? MathF.Round(v, 4) : 0f;

        private void TrackGap(Life life)
        {
            int n = life.Samples.Count;
            if (n < 2) return;
            double gap = (life.Samples[n - 1].TimeMs - life.Samples[n - 2].TimeMs) / 1000.0 - _stepMs / 1000.0;
            if (gap > LongestGapSeconds) LongestGapSeconds = gap;
        }

        private void End(Life life, string ending, int ms)
        {
            life.Ending = ending;
            life.EndMs = ms;
            _current.Remove(life.ShipId);
        }

        public void Close(long at)
        {
            int ms = (int)(at / 1000);
            foreach (var life in _current.Values) End(life, "end", ms);
        }

        // ── TR4B: shots ─────────────────────────────────────────────────────

        /// <summary>How far a round's straight path may be from a <c>PROJECTILE_HULL_HIT(213)</c> impact point and
        /// still be that round: the wire carries no round id, only the shooter (<c>ProjectileHullHit.SourceId</c>,
        /// <c>src/Allegiance.Core/Wire/ProjectileHullHit.cs:97</c>), and the round is placed from a server tick, so the
        /// impact and the extrapolated round disagree by a tick's travel. A pairing is a best guess, not a fact; the
        /// doc says so.</summary>
        private const float HitPairRadius = 250f;

        /// <summary>One line per round, never a sample: a shot flies straight (<see cref="ProjectileEntity.PositionAt"/>).
        /// The round's time is the moment the recording delivered it, not its server tick: in playback the world's
        /// clock IS the match time, and the tick-to-clock estimate (<c>ClientWorld.EffectAge</c>) belongs to a live
        /// connection, so it points at another epoch. Every <c>PROJECTILE_INSTANCE(12)</c> is seen here, however short
        /// its life, because this is the message and not a frame sample.</summary>
        private void AddShot(ProjectileInstance round)
        {
            if (_nowMs < FromMs && !StillFlyingAtWindow(round)) return;
            var (sector, side) = ShooterOf(round.LauncherId, round.LauncherType);
            if (only is { } filter && sector != filter) return;
            var record = new ShotRecord
            {
                StartMs = _nowMs,
                Sector = sector,
                Shooter = round.LauncherId,
                LauncherKind = round.LauncherType,
                Side = side,
                Type = round.ProjectileTypeId,
                X = R(round.Position.X), Y = R(round.Position.Y), Z = R(round.Position.Z),
                Vx = R(round.Velocity.X), Vy = R(round.Velocity.Y), Vz = R(round.Velocity.Z),
                Life = R4(round.Lifespan > 0f ? round.Lifespan : ProjectileLifespan(round.ProjectileTypeId)),
                Ending = ShotEnd.RanOut,
                FlyingAtFrom = _nowMs < FromMs,
            };
            if (record.FlyingAtFrom) _preWindow.Add(record);   // fired before --from, still in the air when it opens
            else Open(record);
        }

        /// <summary>Whether a round delivered before the window opens is still in the air at the window's first
        /// moment: the client's own expiry rule, on the delivery instant the recording gives it.</summary>
        private bool StillFlyingAtWindow(ProjectileInstance round) =>
            _nowMs + (round.Lifespan > 0f ? round.Lifespan : ProjectileLifespan(round.ProjectileTypeId)) * 1000f > FromMs;

        /// <summary>Admit the rounds that were already in the air when the window opened, keeping them first in the
        /// file (they are the earliest). They carry <c>flyingAtFrom</c>, and their start is the delivery the recording
        /// gave them, before the window.</summary>
        private void PromotePreWindow()
        {
            foreach (var record in _preWindow)
            {
                _openShots.Add(_shots.Count);
                _shots.Add(record);
            }
            _preWindow.Clear();
        }

        private void Open(ShotRecord record)
        {
            if (record.FlyingAtFrom) _shotsAtFrom++;
            _openShots.Add(_shots.Count);
            _shots.Add(record);
        }

        private float ProjectileLifespan(short type) =>
            world.MissionCore is { } core && core.ProjectileTypes.TryGetValue(type, out var projectile) ? projectile.Lifespan : 1f;

        /// <summary>A hit the client received, paired with the shooter's open round nearest the impact.</summary>
        private void PairHit(ProjectileHullHit hit)
        {
            if (hit.SourceId < 0) return;
            int best = -1;
            float nearest = HitPairRadius * HitPairRadius;
            foreach (int index in _openShots)
            {
                var shot = _shots[index];
                if (shot.Shooter != hit.SourceId || shot.Sector != hit.ClusterId) continue;
                float travelMs = _nowMs - shot.StartMs;
                if (travelMs < 0f || travelMs > shot.Life * 1000f) continue;
                float t = travelMs / 1000f;
                float dx = shot.X + shot.Vx * t - hit.Position.X;
                float dy = shot.Y + shot.Vy * t - hit.Position.Y;
                float dz = shot.Z + shot.Vz * t - hit.Position.Z;
                float distance = dx * dx + dy * dy + dz * dz;
                if (distance >= nearest) continue;
                nearest = distance;
                best = index;
            }
            if (best < 0) return;
            var ended = _shots[best];
            ended.Ending = ShotEnd.Hit;
            ended.EndMs = _nowMs;
            ended.Ex = R(hit.Position.X); ended.Ey = R(hit.Position.Y); ended.Ez = R(hit.Position.Z);
            _shots[best] = ended;
            _openShots.Remove(best);
        }

        // ── TR4B: missiles ──────────────────────────────────────────────────

        private void LaunchMissiles(FireMissile fire)
        {
            var (_, side) = ShooterOf(fire.LauncherId, IgcObjectType.Ship);
            if (only is { } filter && fire.ClusterId != filter) return;
            foreach (var entry in fire.Entries)
            {
                if (_missileById.ContainsKey(entry.MissileId)) continue;   // the id is in use again (GH1)
                var missile = new MissileRecord
                {
                    Id = entry.MissileId, Launcher = fire.LauncherId, Side = side, Type = fire.MissileTypeId,
                    Sector = fire.ClusterId, TargetId = fire.TargetId, TargetType = fire.TargetType, StartMs = _nowMs,
                    X = R(entry.VecPosition.X), Y = R(entry.VecPosition.Y), Z = R(entry.VecPosition.Z),
                };
                _missiles.Add(missile);
                _missileById[missile.Id] = missile;
                _events.Add(new EventRecord
                {
                    TimeMs = _nowMs, Sector = fire.ClusterId, Kind = "missile launch", Strength = 0.35f,
                    X = missile.X, Y = missile.Y, Z = missile.Z, Side = side, Id = missile.Id,
                });
            }
        }

        /// <summary>A missile the client first met in flight (<c>MISSILE_UPDATE(205)</c> hydrates an unknown id).</summary>
        private void HydrateMissile(MissileStateRecord record)
        {
            if (_missileById.ContainsKey(record.MissileId)) return;
            if (only is { } filter && record.ClusterId != filter) return;
            var missile = new MissileRecord
            {
                Id = record.MissileId, Launcher = -1, Side = -1, Type = record.TypeId, Sector = record.ClusterId,
                StartMs = _nowMs, X = R(record.Position.X), Y = R(record.Position.Y), Z = R(record.Position.Z),
            };
            _missiles.Add(missile);
            _missileById[missile.Id] = missile;
        }

        private void EndMissile(MissileDestroyed destroyed, double now)
        {
            _missileById.Remove(destroyed.MissileId, out var missile);
            _missileEnd = (destroyed.MissileId, destroyed.ClusterId, destroyed.Position, now);
            if (missile is null) return;
            missile.EndMs = _nowMs;
            missile.Ending = "expired";     // the blast that follows says whether it hit (ClientWorld.AddExplosion)
            missile.Ex = R(destroyed.Position.X); missile.Ey = R(destroyed.Position.Y); missile.Ez = R(destroyed.Position.Z);
        }

        /// <summary>One sample per missile per frame — the same fixed rate as the ships, at the position the client
        /// draws (<see cref="MissileEntity.Position"/>, refreshed by the per-tick stream).</summary>
        private void CaptureMissiles(int ms)
        {
            foreach (var missile in world.Missiles.Values)
            {
                if (!_missileById.TryGetValue(missile.MissileId, out var record)) continue;
                if (only is { } filter && missile.ClusterId != filter) continue;
                record.Samples.Add(new MissileSample
                {
                    TimeMs = ms, Sector = missile.ClusterId,
                    X = R(missile.Position.X), Y = R(missile.Position.Y), Z = R(missile.Position.Z),
                    Fx = R4(missile.Forward.X), Fy = R4(missile.Forward.Y), Fz = R4(missile.Forward.Z),
                });
            }
        }

        // ── TR4B: explosions and the events the music is made of ────────────

        /// <summary>The messages the world just applied, in arrival order. The world's own reducer has run, so an
        /// explosion already knows the ship it claimed (<see cref="ExplosionEntity.ShipId"/>,
        /// <c>State/ClientWorld.ShockRing.cs:44-85</c>).</summary>
        public void Observe(IFedMessage message)
        {
            _nowMs = (int)(world.NowSeconds() * 1000);
            // Before the window opens only a round still in the air at its first moment is wanted: playback applies
            // every delivery up to --from in one go, so a plain skip would lose those.
            if (_nowMs < FromMs && message is not ProjectileInstance) return;
            double now = _nowMs / 1000.0;
            switch (message)
            {
                case ProjectileInstance round: AddShot(round); break;
                case ProjectileHullHit hit: PairHit(hit); break;
                case FireMissile fire: LaunchMissiles(fire); break;
                case MissileUpdate update: foreach (var record in update.Records) HydrateMissile(record); break;
                case MissileDestroyed destroyed: EndMissile(destroyed, now); break;
                case ExplosionEvent explosion: AddBlast(explosion, now); break;
                case KillShip kill: NoteKill(kill, now); break;
                case StationDestroyed destroyed: AddStationDestroyed(destroyed, now); break;
                case MineDestroyed mine: _mineEnd = (mine.MineId, mine.ClusterId, now); break;
                case StationCapture capture: AddStationCapture(capture); break;
                case SetCluster cluster: AddSectorChange(cluster); break;
                case RelaunchShip relaunch: AddLaunch(relaunch); break;
                case DockedNotify dock: AddDock(dock); break;
            }
        }

        private void AddBlast(ExplosionEvent explosion, double now)
        {
            var blasts = world.Explosions;
            if (_blastsSeen >= blasts.Count) return;        // an unknown category: the world made no entity from it
            var entity = blasts[_blastsSeen];
            if (entity.Type != explosion.Type) return;
            _blastsSeen++;
            if (only is { } filter && entity.ClusterId != filter) return;
            var record = new BlastRecord
            {
                TimeMs = (int)entity.ReceivedLocalMs, Sector = entity.ClusterId, Type = entity.Type,
                X = R(entity.Position.X), Y = R(entity.Position.Y), Z = R(entity.Position.Z),
                BlewUp = "unknown", Id = -1,
            };
            switch (entity.Type)
            {
                case ExplosionType.SmallShip or ExplosionType.BigShip:
                    // The client's claim (ShockRing.cs:44-57): a ship's blast knows its ship, a quiet removal or an
                    // aleph bomb does not. A claimed blast is one removal of that ship — a death, or an eject whose
                    // pod flies on, which is why the "ship destroyed" event comes from KILL_SHIP instead (see NoteKill).
                    if (entity.ShipId >= 0) { record.BlewUp = "ship"; record.Id = entity.ShipId; }
                    break;
                case ExplosionType.SmallStation or ExplosionType.LargeStation:
                    if (_stationEnd is { } station && SameRun(now, station.At) && station.Sector == entity.ClusterId)
                    { record.BlewUp = "station"; record.Id = station.Id; _stationEnd = null; }
                    break;
                case ExplosionType.Mine:
                    // The category IS a mine's blast (c_etMine, igc.h:37), so the name is the preset's; the id is the
                    // destroyed mine the client heard last in that sector, when one is that recent.
                    record.BlewUp = "mine";
                    if (_mineEnd is { } mine && SameRun(now, mine.At) && mine.Sector == entity.ClusterId)
                    { record.Id = mine.Id; _mineEnd = null; }
                    break;
                case ExplosionType.Missile:
                    // The client's own rule (ClientWorld.AddExplosion, ClientWorld.cs:4211-4213): a blast at the point
                    // where a missile just ended is that missile's; any other is a round's impact on something.
                    if (_missileEnd is { } end && end.Sector == entity.ClusterId && end.Position == entity.Position)
                    {
                        record.BlewUp = "missile"; record.Id = end.Id; _missileEnd = null;
                        if (_missiles.FirstOrDefault(m => m.Id == end.Id) is { } missile)
                        {
                            missile.Ending = "hit";
                            _events.Add(new EventRecord
                            {
                                TimeMs = record.TimeMs, Sector = record.Sector, Kind = "missile hit", Strength = 0.6f,
                                X = record.X, Y = record.Y, Z = record.Z, Side = missile.Side, Id = end.Id,
                            });
                        }
                    }
                    else record.BlewUp = "projectile";
                    break;
                case ExplosionType.Asteroid: record.BlewUp = "asteroid"; break;
            }
            _blasts.Add(record);
        }

        private void AddStationDestroyed(StationDestroyed destroyed, double now)
        {
            short sector = -1;
            float x = 0, y = 0, z = 0;
            short side = -1;
            if (world.Stations.TryGetValue(destroyed.StationId, out var station))
            {
                sector = station.ClusterId;
                x = R(station.Position[0]); y = R(station.Position[1]); z = R(station.Position[2]);
                side = station.SideId;
            }
            _stationEnd = (destroyed.StationId, sector, now);
            if (only is { } filter && sector != filter) return;
            _events.Add(new EventRecord
            {
                TimeMs = _nowMs, Sector = sector, Kind = "station destroyed", Strength = 1f,
                X = x, Y = y, Z = z, Side = side, Id = destroyed.StationId,
            });
        }

        private void AddStationCapture(StationCapture capture)
        {
            short sector = -1;
            float x = 0, y = 0, z = 0;
            if (world.Stations.TryGetValue(capture.StationId, out var station))
            {
                sector = station.ClusterId;
                x = R(station.Position[0]); y = R(station.Position[1]); z = R(station.Position[2]);
            }
            if (only is { } filter && sector != filter) return;
            _events.Add(new EventRecord
            {
                TimeMs = _nowMs, Sector = sector, Kind = "station captured", Strength = 0.5f,
                X = x, Y = y, Z = z, Side = capture.SidNew, Id = capture.StationId,
            });
        }

        private void AddSectorChange(SetCluster cluster)
        {
            var ship = cluster.Ship;
            if (only is { } filter && cluster.SectorId != filter) return;
            _events.Add(new EventRecord
            {
                TimeMs = _nowMs, Sector = cluster.SectorId, Kind = "sector change", Strength = 0.3f,
                X = R(ship.Position.X), Y = R(ship.Position.Y), Z = R(ship.Position.Z),
                Side = SideOf(ship.ShipId), Id = ship.ShipId,
            });
        }

        private void AddLaunch(RelaunchShip relaunch)
        {
            var (sector, side) = ShooterOf(relaunch.ShipId, IgcObjectType.Ship);
            if (only is { } filter && sector != filter) return;
            _events.Add(new EventRecord
            {
                TimeMs = _nowMs, Sector = sector, Kind = "launch", Strength = 0.35f,
                X = R(relaunch.Position.X), Y = R(relaunch.Position.Y), Z = R(relaunch.Position.Z),
                Side = side, Id = relaunch.ShipId,
            });
        }

        private void AddDock(DockedNotify dock)
        {
            short sector = -1;
            float x = 0, y = 0, z = 0;
            if (world.Stations.TryGetValue(dock.StationId, out var station))
            {
                sector = station.ClusterId;
                x = R(station.Position[0]); y = R(station.Position[1]); z = R(station.Position[2]);
            }
            if (only is { } filter && sector != filter) return;
            _events.Add(new EventRecord
            {
                TimeMs = _nowMs, Sector = sector, Kind = "dock", Strength = 0.25f,
                X = x, Y = y, Z = z, Side = world.MySideId ?? -1, Id = dock.StationId,
            });
        }

        /// <summary><c>KILL_SHIP(105)</c> — the one message per death. Native distinguishes a true death from an
        /// in-space eject by <c>bDeathCredit</c> (<c>ClientWorld.Apply(KillShip)</c>, ClientWorld.cs:5222-5236), so
        /// only a death makes an event; an eject's ship flies on as a lifepod. The victim's side and last pose are read
        /// here, before its pose is retired; a death the recording's player could not see has no pose and no sector.
        /// </summary>
        private void NoteKill(KillShip kill, double now)
        {
            _kills[kill.ShipId] = (SideOf(kill.ShipId), now);
            if (!kill.BDeathCredit) return;
            short sector = -1;
            float x = 0, y = 0, z = 0;
            if (world.Ships.TryGetValue(kill.ShipId, out var ship))
            {
                sector = SectorOf(ship);
                if (ship.Latest is { } pose)
                { x = R(pose.Position.X); y = R(pose.Position.Y); z = R(pose.Position.Z); }
            }
            if (only is { } filter && sector != filter) return;
            _events.Add(new EventRecord
            {
                TimeMs = _nowMs, Sector = sector, Kind = "ship destroyed", Strength = 0.7f,
                X = x, Y = y, Z = z, Side = SideOf(kill.ShipId), Id = kill.ShipId,
            });
        }

        /// <summary>The one death run's window (native: a death's messages arrive together;
        /// <c>ClientWorld.ShockRing.cs:22</c> allows 1 s).</summary>
        private static bool SameRun(double now, double at) => Math.Abs(now - at) <= 1.0;

        private short SideOf(short shipId) => world.Ships.TryGetValue(shipId, out var ship) ? ship.SideId : (short)-1;

        /// <summary>The sector a shooter is in: its own pose's sector, else the sector its status named.</summary>
        private (short Sector, short Side) ShooterOf(short launcher, IgcObjectType kind)
        {
            if (kind == IgcObjectType.Probe && world.Probes.TryGetValue(launcher, out var probe))
                return (probe.ClusterId, probe.SideId);
            if (world.Ships.TryGetValue(launcher, out var ship))
                return (SectorOf(ship), ship.SideId);
            return (OwnSector(), world.MySideId ?? -1);
        }

        /// <summary>The sector the recording's own ship is in at this moment — the only sector a shot the client was
        /// sent could be in (the server relays a round to viewers in its sector only,
        /// <c>src/Allegiance.Server/Server.Combat.cs:69</c>).</summary>
        private short OwnSector() => world.MyShipId is { } id && world.Ships.TryGetValue(id, out var own) ? SectorOf(own) : (short)-1;

        private static short SectorOf(ShipEntity ship) =>
            ship.PoseSectorId ?? (ship.StatusSectorKnown ? ship.SectorId : (short)-1);

        /// <summary>The client's own expiry and the world's own stale horizon, so a long match keeps the three
        /// transient lists small (<c>ClientWorld.PruneExpiredProjectiles</c>, <c>:4448</c>).</summary>
        private void Prune(int ms)
        {
            // Every round is already recorded from its message, so the client's own expiry here only bounds memory:
            // its test uses the round's local receipt instant, which playback does not hold.
            world.PruneExpiredProjectiles(ms);
            world.PruneExpiredExplosions(ms);
            world.PruneExpiredMissiles(ms);
            _blastsSeen = world.Explosions.Count;
            int keep = 0;
            for (int i = 0; i < _openShots.Count; i++)
            {
                var shot = _shots[_openShots[i]];
                if (shot.StartMs + shot.Life * 1000f + 1000f >= ms) _openShots[keep++] = _openShots[i];
            }
            if (keep < _openShots.Count) _openShots.RemoveRange(keep, _openShots.Count - keep);
        }

        // ── battle.json ─────────────────────────────────────────────────────

        public void WriteWorld(MatchReplay replay, Options options, string path)
        {
            using var file = File.Create(path);
            using var json = new Utf8JsonWriter(file, new JsonWriterOptions
            {
                Indented = true,
                // Plain text in the file: "+Y" and "model's" are read by people and by hand-written importers.
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            });
            var (from, to) = Window(replay, options);
            var core = world.MissionCore;
            json.WriteStartObject();
            WriteBattleHead(json, replay.Header.Map, replay.Header.GameVersion, rate, from / 1e6, to / 1e6, replay.DurationMicroseconds / 1e6);

            json.WriteStartArray("sides");
            foreach (var side in Sides(world, core))
            {
                json.WriteStartObject();
                json.WriteNumber("id", side.Id);
                json.WriteNumber("race", side.Race);
                json.WriteString("raceName", side.RaceName);
                WriteColour(json, "colour", side.R, side.G, side.B);
                json.WriteEndObject();
            }
            json.WriteEndArray();

            json.WriteStartArray("sectors");
            foreach (var cluster in world.Clusters.Values.Where(c => options.SectorId is not { } id || c.ClusterId == id)
                         .OrderBy(c => c.ClusterId))
            {
                json.WriteStartObject();
                json.WriteNumber("id", cluster.ClusterId);
                json.WriteString("name", cluster.Name);
                json.WriteStartArray("stations");
                foreach (var station in world.Stations.Values.Where(s => s.ClusterId == cluster.ClusterId).OrderBy(s => s.StationId))
                {
                    json.WriteStartObject();
                    json.WriteNumber("id", station.StationId);
                    json.WriteNumber("side", station.SideId);
                    json.WriteString("model", StationModel(core, station.StationTypeId));
                    WriteVector(json, "position", station.Position);
                    WriteOrientation(json, "orientation", station.Forward, station.Up);
                    json.WriteNumber("radius", StationRadius(core, station.StationTypeId));
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteStartArray("asteroids");
                foreach (var rock in world.Asteroids.Values.Where(a => a.ClusterId == cluster.ClusterId).OrderBy(a => a.AsteroidId))
                {
                    json.WriteStartObject();
                    json.WriteNumber("id", rock.AsteroidId);
                    json.WriteString("model", rock.ModelName);
                    WriteVector(json, "position", rock.Position);
                    WriteOrientation(json, "orientation", rock.Forward, rock.Up);
                    json.WriteStartObject("spin");
                    WriteDirection(json, "axis", SpinAxis(rock.Rotation));
                    json.WriteNumber("rate", rock.Rotation is { Length: 4 } r ? R4(r[3]) : 0f);
                    // The export attitude was true this long before the window's end (server seconds since the
                    // export, RockSpin.cs:55-60), so a viewer can turn the rock by rate x (T - atMs).
                    json.WriteNumber("atMs", Math.Max(0, (int)(replay.PositionMicroseconds / 1000
                        - world.AsteroidSpinSeconds(rock.AsteroidId) * 1000)));
                    json.WriteEndObject();
                    json.WriteNumber("radius", rock.Radius);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteStartArray("alephs");
                foreach (var warp in world.Warps.Values.Where(w => w.ClusterId == cluster.ClusterId).OrderBy(w => w.WarpId))
                {
                    json.WriteStartObject();
                    json.WriteNumber("id", warp.WarpId);
                    json.WriteNumber("target", warp.DestinationId);
                    WriteVector(json, "position", warp.Position);
                    json.WriteNumber("radius", warp.Radius);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteString("source", FromPlayer);
            json.WriteEndObject();
        }

        private static void WriteColour(Utf8JsonWriter json, string name, float r, float g, float b)
        {
            json.WriteStartArray(name);
            json.WriteNumberValue(R3(r)); json.WriteNumberValue(R3(g)); json.WriteNumberValue(R3(b));
            json.WriteEndArray();
        }

        private static void WriteVector(Utf8JsonWriter json, string name, float[]? v)
        {
            json.WriteStartArray(name);
            json.WriteNumberValue(R2(v is { Length: 3 } a ? a[0] : 0f));
            json.WriteNumberValue(R2(v is { Length: 3 } b ? b[1] : 0f));
            json.WriteNumberValue(R2(v is { Length: 3 } c ? c[2] : 0f));
            json.WriteEndArray();
        }

        /// <summary>A direction written at R4: a unit axis rounded to 2 decimals is not unit length any more.</summary>
        private static void WriteDirection(Utf8JsonWriter json, string name, float[] v)
        {
            json.WriteStartArray(name);
            foreach (float component in v) json.WriteNumberValue(R4(component));
            json.WriteEndArray();
        }

        private static float R2(float v) => float.IsFinite(v) ? MathF.Round(v, 2) : 0f;

        private static void WriteOrientation(Utf8JsonWriter json, string name, float[]? forward, float[]? up)
        {
            var o = new Orientation();
            if (forward is { Length: 3 } f && up is { Length: 3 } u)
                o.Set(new Vector3(f[0], f[1], f[2]), new Vector3(u[0], u[1], u[2]));
            var q = Quaternion(o);
            // R4, as for a ship's pose: the 3-component rounding of TR4A was up to about half a degree out and not a
            // unit quaternion, so a rock or station could not be turned by an importer without a visible wobble.
            json.WriteStartArray(name);
            json.WriteNumberValue(R4(q.W)); json.WriteNumberValue(R4(q.X));
            json.WriteNumberValue(R4(q.Y)); json.WriteNumberValue(R4(q.Z));
            json.WriteEndArray();
        }

        private static float[] SpinAxis(float[]? rotation)
        {
            if (rotation is not { Length: 4 } r) return [0f, 0f, 1f];
            var axis = new Vector3(r[0], r[1], r[2]);
            float length = axis.Length();
            return length > 1e-6f ? [R4(axis.X / length), R4(axis.Y / length), R4(axis.Z / length)] : [0f, 0f, 1f];
        }

        private static string StationModel(StaticCore? core, short type) =>
            core is not null && core.StationTypes.TryGetValue(type, out var station) ? station.ModelName : "";

        private static float StationRadius(StaticCore? core, short type) =>
            core is not null && core.StationTypes.TryGetValue(type, out var station) ? R2(station.Radius) : 0f;

        private static List<(short Id, short Race, string RaceName, float R, float G, float B)> Sides(ClientWorld world, StaticCore? core)
        {
            var sides = new List<(short, short, string, float, float, float)>();
            if (world.SideRoster is not { } roster) return sides;
            foreach (var side in roster.Sides)
            {
                string race = core is not null && core.Civilizations.TryGetValue(side.CivId, out var civ) ? civ.Name : "";
                sides.Add((side.SideId, side.CivId, race, side.R, side.G, side.B));
            }
            return sides.OrderBy(s => s.Item1).ToList();
        }

        // ── ships.ndjson.gz ─────────────────────────────────────────────────

        public void WriteShips(string path)
        {
            using var gzip = new GzipLines(path);
            foreach (var life in _lives.OrderBy(l => l.ShipId).ThenBy(l => l.Index))
            {
                gzip.Line(json =>
                {
                    json.WriteStartObject();
                    json.WriteNumber("id", life.ShipId);
                    json.WriteString("name", "ship " + life.ShipId);
                    json.WriteNumber("life", life.Index);
                    json.WriteNumber("side", life.Side);
                    json.WriteNumber("hull", life.Hull);
                    json.WriteString("hullName", HullName(life.Hull));
                    json.WriteString("model", HullModel(life.Hull));
                    json.WriteNumber("scale", HullLength(life.Hull));
                    json.WriteNumber("startMs", life.StartMs);
                    json.WriteNumber("endMs", life.EndMs);
                    json.WriteString("ended", life.Ending);
                    json.WriteStartArray("gaps");
                    foreach (var (a, b) in Gaps(life)) { json.WriteStartArray(); json.WriteNumberValue(a); json.WriteNumberValue(b); json.WriteEndArray(); }
                    json.WriteEndArray();
                    json.WriteStartArray("samples");
                    foreach (var s in life.Samples)
                    {
                        json.WriteStartArray();
                        json.WriteNumberValue(s.TimeMs);
                        json.WriteNumberValue(s.Sector);
                        json.WriteNumberValue(s.X); json.WriteNumberValue(s.Y); json.WriteNumberValue(s.Z);
                        json.WriteNumberValue(s.Qw); json.WriteNumberValue(s.Qx); json.WriteNumberValue(s.Qy); json.WriteNumberValue(s.Qz);
                        json.WriteNumberValue(s.Vx); json.WriteNumberValue(s.Vy); json.WriteNumberValue(s.Vz);
                        json.WriteNumberValue(s.Throttle);
                        json.WriteNumberValue(s.Booster ? 1 : 0);
                        json.WriteNumberValue(s.HullShare);
                        json.WriteEndArray();
                    }
                    json.WriteEndArray();
                    json.WriteEndObject();
                });
            }
        }

        // ── TR4B: shots.ndjson.gz ───────────────────────────────────────────

        /// <summary>One line per round, in the order the recording delivered them. A hit's line says so; a round
        /// whose life runs past the window's end is <c>flying</c> — the client stopped watching.</summary>
        public void WriteShots(string path)
        {
            using var gzip = new GzipLines(path);
            foreach (var shot in _shots) gzip.Line(json => WriteShot(json, shot));
        }

        private void WriteShot(Utf8JsonWriter json, ShotRecord shot)
        {
            bool ranOut = shot.Ending != ShotEnd.Hit;
            int endMs = ranOut ? shot.StartMs + (int)(shot.Life * 1000f) : shot.EndMs;
            bool ended = !ranOut || endMs <= ToMs;
            json.WriteStartObject();
            json.WriteNumber("startMs", shot.StartMs);
            json.WriteNumber("sector", shot.Sector);
            json.WriteNumber("shooter", shot.Shooter);
            json.WriteString("shooterKind", shot.LauncherKind == IgcObjectType.Probe ? "probe" : "ship");
            json.WriteNumber("side", shot.Side);
            json.WriteNumber("type", shot.Type);
            json.WriteString("model", ProjectileModel(shot.Type));
            json.WriteString("texture", ProjectileTexture(shot.Type));
            var style = ProjectileStyle.For(shot.Type, world.MissionCore?.ProjectileTypes);
            WriteColour(json, "colour", style.R, style.G, style.B);
            json.WriteNumber("width", R3(style.Width));
            WriteTriple(json, "position", shot.X, shot.Y, shot.Z);
            WriteTriple(json, "velocity", shot.Vx, shot.Vy, shot.Vz);
            json.WriteNumber("life", shot.Life);
            if (ended)
            {
                json.WriteNumber("endMs", endMs);
                json.WriteString("ended", ranOut ? "ran out" : "hit");
                if (ranOut) WriteTriple(json, "endPosition", R(shot.X + shot.Vx * shot.Life), R(shot.Y + shot.Vy * shot.Life), R(shot.Z + shot.Vz * shot.Life));
                else WriteTriple(json, "endPosition", shot.Ex, shot.Ey, shot.Ez);
            }
            else json.WriteString("ended", "flying");
            if (shot.FlyingAtFrom) json.WriteBoolean("flyingAtFrom", true);
            json.WriteEndObject();
        }

        // ── TR4B: missiles.ndjson.gz ────────────────────────────────────────

        public void WriteMissiles(string path)
        {
            using var gzip = new GzipLines(path);
            foreach (var missile in _missiles.OrderBy(m => m.Id))
            {
                gzip.Line(json =>
                {
                    json.WriteStartObject();
                    json.WriteNumber("id", missile.Id);
                    json.WriteNumber("launcher", missile.Launcher);
                    json.WriteNumber("target", missile.TargetId);
                    json.WriteNumber("targetType", missile.TargetType);
                    json.WriteNumber("side", missile.Side);
                    json.WriteNumber("type", missile.Type);
                    json.WriteString("model", MissileModel(missile.Type));
                    json.WriteNumber("sector", missile.Sector);
                    json.WriteNumber("startMs", missile.StartMs);
                    json.WriteNumber("endMs", missile.EndMs);
                    json.WriteString("ended", missile.Ending);
                    WriteTriple(json, "start", missile.X, missile.Y, missile.Z);
                    if (missile.EndMs >= 0) WriteTriple(json, "end", missile.Ex, missile.Ey, missile.Ez);
                    json.WriteStartArray("samples");
                    foreach (var s in missile.Samples)
                    {
                        json.WriteStartArray();
                        json.WriteNumberValue(s.TimeMs);
                        json.WriteNumberValue(s.Sector);
                        json.WriteNumberValue(s.X); json.WriteNumberValue(s.Y); json.WriteNumberValue(s.Z);
                        json.WriteNumberValue(s.Fx); json.WriteNumberValue(s.Fy); json.WriteNumberValue(s.Fz);
                        json.WriteEndArray();
                    }
                    json.WriteEndArray();
                    json.WriteEndObject();
                });
            }
        }

        // ── TR4B: explosions.ndjson.gz ──────────────────────────────────────

        public void WriteBlasts(string path)
        {
            using var gzip = new GzipLines(path);
            foreach (var blast in _blasts.OrderBy(b => b.TimeMs))
            {
                gzip.Line(json =>
                {
                    var preset = ExplosionPresets.For(blast.Type);
                    json.WriteStartObject();
                    json.WriteNumber("timeMs", blast.TimeMs);
                    json.WriteNumber("sector", blast.Sector);
                    WriteTriple(json, "position", blast.X, blast.Y, blast.Z);
                    json.WriteNumber("size", R2(preset.RadiusExplosion));
                    json.WriteNumber("shockRadius", R2(preset.RadiusShockWave));
                    json.WriteString("kind", Category(blast.Type));
                    json.WriteString("blewUp", blast.BlewUp);
                    json.WriteNumber("id", blast.Id);
                    json.WriteNumber("type", blast.Type);
                    json.WriteEndObject();
                });
            }
        }

        // ── TR4B: events.json ──────────────────────────────────────────────

        /// <summary>A shot burst: one shooter's rounds with less than <see cref="BurstGapMs"/> between them are one
        /// event with a length and a count, so a composer hears a burst and not a machine-gun of separate notes.
        /// </summary>
        private const int BurstGapMs = 250;

        private IEnumerable<EventRecord> ShotBursts()
        {
            var order = Enumerable.Range(0, _shots.Count).OrderBy(i => _shots[i].StartMs).ThenBy(i => i).ToArray();
            int at = 0;
            while (at < order.Length)
            {
                var first = _shots[order[at]];
                int last = at, count = 1;
                while (last + 1 < order.Length)
                {
                    var next = _shots[order[last + 1]];
                    if (next.Shooter != first.Shooter || next.Sector != first.Sector
                        || next.StartMs - _shots[order[last]].StartMs >= BurstGapMs) break;
                    last++;
                    count++;
                }
                var final = _shots[order[last]];
                yield return new EventRecord
                {
                    TimeMs = first.StartMs, Sector = first.Sector, Kind = "shot",
                    Strength = Math.Min(1f, count / 15f), X = first.X, Y = first.Y, Z = first.Z,
                    Side = first.Side, Id = first.Shooter, LengthMs = final.StartMs - first.StartMs, Count = count,
                };
                at = last + 1;
            }
        }

        public void WriteEvents(string path)
        {
            var events = new List<EventRecord>(_events);
            events.AddRange(ShotBursts());
            events = events.OrderBy(e => e.TimeMs).ToList();

            // Per second: how many of each kind, and how many ships were in each sector (from the ship samples, so it
            // is the same rate and the same visibility rule as ships.ndjson.gz).
            int first = FromMs / 1000, lastSecond = Math.Max(first, _lastMs / 1000);
            var kinds = new Dictionary<int, Dictionary<string, int>>();
            var ships = new Dictionary<(int Second, short Sector), HashSet<short>>();
            foreach (var e in events)
            {
                int second = e.TimeMs / 1000;
                if (!kinds.TryGetValue(second, out var row)) kinds[second] = row = new Dictionary<string, int>();
                row[e.Kind] = row.GetValueOrDefault(e.Kind) + 1;
            }
            foreach (var life in _lives)
                foreach (var sample in life.Samples)
                {
                    var key = (sample.TimeMs / 1000, sample.Sector);
                    if (!ships.TryGetValue(key, out var set)) ships[key] = set = [];
                    set.Add(life.ShipId);
                }

            using var file = File.Create(path);
            using var json = new Utf8JsonWriter(file, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            json.WriteStartObject();
            WriteEventsHead(json, rate, FromMs / 1000.0, ToMs / 1000.0);
            json.WriteStartArray("events");
            foreach (var e in events)
            {
                json.WriteStartObject();
                json.WriteNumber("timeMs", e.TimeMs);
                json.WriteNumber("sector", e.Sector);
                json.WriteString("kind", e.Kind);
                json.WriteNumber("strength", R3(e.Strength));
                WriteTriple(json, "position", e.X, e.Y, e.Z);
                json.WriteNumber("side", e.Side);
                json.WriteNumber("id", e.Id);
                if (e.Kind == "shot")
                {
                    json.WriteNumber("lengthMs", e.LengthMs);
                    json.WriteNumber("count", e.Count);
                }
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartArray("perSecond");
            for (int second = first; second <= lastSecond; second++)
            {
                json.WriteStartObject();
                json.WriteNumber("second", second);
                json.WriteStartObject("counts");
                var row = kinds.GetValueOrDefault(second);
                foreach (string kind in EventKinds)
                    json.WriteNumber(kind.Replace(' ', '_'), row?.GetValueOrDefault(kind) ?? 0);
                json.WriteEndObject();
                json.WriteStartArray("shipsInSector");
                foreach (var entry in ships.Where(kv => kv.Key.Second == second).OrderBy(kv => kv.Key.Sector))
                {
                    json.WriteStartObject();
                    json.WriteNumber("sector", entry.Key.Sector);
                    json.WriteNumber("ships", entry.Value.Count);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }

        private void WriteTriple(Utf8JsonWriter json, string name, float x, float y, float z)
        {
            json.WriteStartArray(name);
            json.WriteNumberValue(x);
            json.WriteNumberValue(y);
            json.WriteNumberValue(z);
            json.WriteEndArray();
        }

        private string ProjectileModel(short type) =>
            world.MissionCore is { } core && core.ProjectileTypes.TryGetValue(type, out var projectile) ? projectile.ModelName : "";

        private string ProjectileTexture(short type) =>
            world.MissionCore is { } core && core.ProjectileTypes.TryGetValue(type, out var projectile) ? projectile.TextureName : "";

        private string MissileModel(short type) =>
            world.MissionCore is { } core && core.MissileTypes.TryGetValue(type, out var missile) ? missile.ModelName : "";


        private IEnumerable<(int From, int To)> Gaps(Life life)
        {
            for (int i = 1; i < life.Samples.Count; i++)
            {
                int missed = (life.Samples[i].TimeMs - life.Samples[i - 1].TimeMs) / _stepMs - 1;
                if (missed > 0) yield return (life.Samples[i - 1].TimeMs + _stepMs, life.Samples[i].TimeMs - _stepMs);
            }
        }

        private string HullName(short hull) =>
            world.MissionCore is { } core && core.HullTypes.TryGetValue(hull, out var h) ? h.Name : "";

        private string HullModel(short hull) =>
            world.MissionCore is { } core && core.HullTypes.TryGetValue(hull, out var h) ? h.ModelName : "";

        private float HullLength(short hull) =>
            world.MissionCore is { } core && core.HullTypes.TryGetValue(hull, out var h) ? R2(h.Length) : 0f;
    }

    /// <summary>The one quaternion convention of this format: a proper rotation whose columns are the sim
    /// <see cref="Orientation"/>'s rows — right, up, backward (<c>Orientation.cs:39-42</c>) — so it maps the model's
    /// local +X to right, +Y to up and +Z to backward, its nose staying on -Z, exactly as
    /// <c>PoseConverter.ToXnaRotation</c> builds the drawn matrix (<c>PoseConverter.cs:25-35</c>).</summary>
    public static (float W, float X, float Y, float Z) Quaternion(in Orientation o)
    {
        var r = o.GetRight();
        var u = o.GetUp();
        var b = o.GetBackward();
        float m00 = r.X, m01 = u.X, m02 = b.X;
        float m10 = r.Y, m11 = u.Y, m12 = b.Y;
        float m20 = r.Z, m21 = u.Z, m22 = b.Z;
        float trace = m00 + m11 + m22;
        if (trace > 0f)
        {
            float s = MathF.Sqrt(trace + 1f) * 2f;
            return (s / 4f, (m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s);
        }
        if (m00 > m11 && m00 > m22)
        {
            float s = MathF.Sqrt(1f + m00 - m11 - m22) * 2f;
            return ((m21 - m12) / s, s / 4f, (m01 + m10) / s, (m02 + m20) / s);
        }
        if (m11 > m22)
        {
            float s = MathF.Sqrt(1f + m11 - m00 - m22) * 2f;
            return ((m02 - m20) / s, (m01 + m10) / s, s / 4f, (m12 + m21) / s);
        }
        float t = MathF.Sqrt(1f + m22 - m00 - m11) * 2f;
        return ((m10 - m01) / t, (m02 + m20) / t, (m12 + m21) / t, t / 4f);
    }
}

/// <summary>A real gzip whose head is written by hand (no name, no time), so two runs of the same recording give the
/// same bytes. TR4A wrote this inline for one file; TR4B has four streams, every one of them identical in the same
/// input's bytes.</summary>
internal sealed class GzipLines : IDisposable
{
    private readonly FileStream _file;
    private readonly DeflateStream _deflate;
    private readonly Crc32 _crc = new();
    private readonly ArrayBufferWriter<byte> _buffer = new();
    private long _raw;

    public GzipLines(string path)
    {
        _file = File.Create(path);
        _file.Write([0x1f, 0x8b, 8, 0, 0, 0, 0, 0, 0, 255]);
        _deflate = new DeflateStream(_file, CompressionLevel.Optimal, leaveOpen: true);
    }

    /// <summary>Write one JSON value as a line.</summary>
    public void Line(Action<Utf8JsonWriter> write)
    {
        _buffer.ResetWrittenCount();
        using (var json = new Utf8JsonWriter(_buffer)) write(json);
        var line = _buffer.WrittenSpan;
        _deflate.Write(line);
        _deflate.WriteByte((byte)'\n');
        _crc.Update(line);
        _crc.Update([(byte)'\n']);
        _raw += line.Length + 1;
    }

    public void Dispose()
    {
        _deflate.Dispose();
        // An archive with no lines still needs one (empty) deflate block, or a reader cannot open it at all.
        if (_raw == 0) _file.Write([0x03, 0x00]);
        Span<byte> trailer = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(trailer, _crc.Value);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(trailer[4..], (uint)(_raw & 0xFFFFFFFF));
        _file.Write(trailer);
        _file.Dispose();
    }
}

/// <summary>CRC-32 (gzip's own polynomial), so the archive is a real .gz and nothing in it depends on the framework.</summary>
internal sealed class Crc32
{
    private static readonly uint[] Table = Build();
    private uint _crc = 0xFFFFFFFFu;
    public uint Value => _crc ^ 0xFFFFFFFFu;

    private static uint[] Build()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    public void Update(ReadOnlySpan<byte> bytes)
    {
        uint crc = _crc;
        foreach (byte b in bytes) crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        _crc = crc;
    }
}
