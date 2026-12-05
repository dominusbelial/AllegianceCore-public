namespace Allegiance.Core.Determinism;

/// <summary>
/// RS-H03 — stable numeric site ids, one per taped call site. The id is what a
/// <c>RngDraw</c>/<c>TimeSample</c> record carries next to the stream (see
/// <see cref="TapeStreams"/>), so a divergence names the caller; the matching
/// <c>file:line</c>, operation, bounds, seeding and native citation are the row
/// with this <c>site_id</c> in <c>tools/rs-oracle/tapes/sites.csv</c>. Ids are
/// frozen: never renumber an existing value.
/// </summary>
public static class TapeSites
{
    // ── mission generator (stream mission) ─────────────────────────────────
    public const ushort MissionRandomSeed = 1;        // Server.Lifecycle.cs  _rand
    public const ushort MissionRandomDefault = 2;     // Core/Model/Mission.cs:34 default Random.Shared
    public const ushort MissionRandomCreate = 3;      // Core/Model/Mission.cs:977 Create(random)
    public const ushort MissionCreatedWallTime = 4;   // Server.Lifecycle.cs CreatedWallTime (UTC)
    public const ushort WeaponSpread = 5;             // Core/Sim/Weapon.cs NextRandom (dispersion)
    public const ushort TreasureChoice = 6;           // Mission.Treasure.cs set-entry choice
    public const ushort TreasurePositionZ = 7;        // Mission.Treasure.cs z ∈ [-1,1]
    public const ushort TreasurePositionAngle = 8;    // Mission.Treasure.cs angle
    public const ushort TreasurePositionDistance = 9; // Mission.Treasure.cs distance
    public const ushort TreasureAmount = 10;          // Mission.Treasure.cs amount
    public const ushort TreasureLifetime = 11;        // Mission.Treasure.cs lifetime
    public const ushort TreasureNeutralPick = 12;     // Mission.Treasure.cs neutral sector pick
    public const ushort ShipHullVector = 13;          // Ship.cs RandomDirection (hull placement)
    public const ushort ShipRoll = 14;                // Ship.cs roll draw
    public const ushort ShipChatter = 15;             // Ship.cs complaint interval draws
    public const ushort StationLaunch = 16;           // Station.cs launch jitter/direction
    public const ushort CollisionDirection = 17;      // Separate.cs coincident-centre direction

    // ── warp generator ─────────────────────────────────────────────────────
    public const ushort WarpExitSeed = 18;            // Server.Lifecycle.cs WarpExitRandom

    // ── map generator ──────────────────────────────────────────────────────
    public const ushort MapSeedShared = 19;           // Server.Lifecycle.cs Random.Shared.Next (seed)
    public const ushort MapSeedFromMission = 20;      // Server.Lifecycle.cs SimulationRandom.Next (seed)
    public const ushort MapRandomNext = 21;           // MapRandom.cs Next()
    public const ushort MapRandomNextMax = 22;        // MapRandom.cs Next(max)
    public const ushort MapRandomNextDouble = 23;     // MapRandom.cs NextDouble()

    // ── civ / goals generators ─────────────────────────────────────────────
    public const ushort CivRandomSeed = 24;           // Server.Lifecycle.cs new Random(seed)
    public const ushort CivSeedDraw = 25;             // Server.Lifecycle.cs _civSeedStreams Next()
    public const ushort CivResolveDraw = 26;          // Server/MatchCivilizations.cs Resolve
    public const ushort GoalRotationDraw = 27;        // Server/GoalRotationConfig.cs Select

    // ── cookie / GUID ──────────────────────────────────────────────────────
    public const ushort ResearchEpoch = 28;           // Core/Model/Mission.cs ResearchEpoch GUID

    // ── clocks ─────────────────────────────────────────────────────────────
    public const ushort CadenceClock = 29;            // Server.UpdateCadence.cs UpdateCadenceNow
    public const ushort TimescaleClock = 30;          // Server.Timescale.cs time-dilation wall clock
    public const ushort SimDt = 31;                   // Server tick: sim dt seconds
    public const ushort TimeScaleSample = 32;         // Server tick: sim time scale
    public const ushort RotationSeedDraw = 33;         // Server/MapRotationConfig.cs drawn seed
    public const ushort RotationSelectDraw = 34;       // Server/MapRotationConfig.cs entry select

    // ── server loot / respawn / relaunch draws (RS-H03 follow-up, RS-H04 item 0) ─
    // These were the plain `_rand.Next(5)` / `_rand.Next(n)` / `_rand.NextDouble()`
    // receivers the RS-H03 review left on the Unrouted catch-all. Each now names its
    // caller; the generator (and therefore the draw order) is unchanged.
    public const ushort LootPartRoll = 35;            // Server.Combat.cs DropKillShipLoot part treasure 1-in-5
    public const ushort LootAmmoRoll = 36;            // Server.Combat.cs DropKillShipLoot ammo 1-in-5
    public const ushort LootFuelRoll = 37;            // Server.Combat.cs DropKillShipLoot fuel 1-in-5
    public const ushort FlagPedestalPick = 38;        // Server.Combat.cs RespawnCarriedFlag pedestal candidate
    public const ushort RandomCivPick = 39;           // Server.TeamCiv.cs CHANGE_TEAM_CIV random civ
    public const ushort RelaunchJitter = 40;          // Server.cs Jitter (relaunch positional wobble)
    public const ushort EjectDirection = 41;          // Server.cs RandomDirection (eject fallback heading)

    // ── catch-all ──────────────────────────────────────────────────────────
    /// <summary>A draw made through the plain <see cref="System.Random"/> API on a
    /// taped generator (a call site not yet routed through <see cref="Rng"/>).
    /// <see cref="TapedSource"/> overrides every public draw so such a call still
    /// takes its value from the wrapped generator (recorder on == recorder off) and
    /// is still recorded/served in stream order; it just cannot name its caller.</summary>
    public const ushort Unrouted = 0xFFFF;
}
