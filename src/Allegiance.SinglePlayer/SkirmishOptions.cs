using Allegiance.Server;

namespace Allegiance.SinglePlayer;

public enum SkirmishSize { Small, Medium, Large, Epic, Grand, Duo, Squad }
public enum SkirmishCommander { AI, You }
public enum SkirmishDifficulty { Easy, Normal, Hard }
/// <summary>SS2 — how a match begins for the player: outside in the race's own scout, docked in the hangar, or in
/// the observer. The order is the menu row's.</summary>
public enum SkirmishStart { Scout, Hangar, Watch }

/// <summary>SP-6 — single-player economy pace. Determines showcase income/research/finale
/// pacing for the embedded skirmish host (all local; offline).</summary>
public enum SkirmishSpeed { Normal, Fast, Showcase }

/// <summary>Local orchestration choices; race identities come from PCore001 (P702).</summary>
public sealed record SkirmishOptions
{
    public static readonly (int Id, string Name)[] Civilizations =
    [
        (1, "Dreghklar"), (2, "Technoflux"), (3, "Ga'Taraan"), (4, "Phoenix"), (5, "Omicron"),
        (18, "Gigacorp"), (25, "Iron Coalition"), (35, "Bios"), (101, "Belters"), (201, "Rixian")
    ];
    /// <summary>Explicit multiplayer exposure; ordinary skirmishes remain loopback only.</summary>
    public bool HostLan { get; init; }
    public bool HostInternet { get; init; }
    /// <summary>HO1 — a hosted game nobody on this computer plays in: bots fill both sides, their commanders command, friends join beside them.</summary>
    public bool HostOnly { get; init; }
    /// <summary>One match, then the server waits with everybody in the lobby instead of starting the next.</summary>
    public bool SingleMatch { get; init; }
    /// <summary>HO1 — the fleets a hosted game may have. More than Medium depends on the computer: <see cref="HostAdvice"/> warns, nothing forbids.</summary>
    public static readonly SkirmishSize[] HostSizes = [SkirmishSize.Small, SkirmishSize.Medium, SkirmishSize.Large, SkirmishSize.Epic];
    /// <summary>Places on each side of a hosted game beyond its bots; the bots' commander and scout pilot take some of them.</summary>
    public const int HostExtraSeats = 6;
    public string InternetLobbyUrl { get; init; } = "";
    public const int DefaultHostPort = 6073;
    public int HostPort { get; init; } = DefaultHostPort;
    public string GameName { get; init; } = "LAN game";
    public string Password { get; init; } = "";
    public int? Seed { get; init; }
    public double ResearchSpeed { get; init; } = 1;
    public bool SpectatorDefault { get; init; }
    /// <summary>P1160b — the core this match runs on. Default: the stock core. An installed expansion core brings
    /// its own races; the server, the bots and the race list all follow it.</summary>
    public SkirmishCore Core { get; init; } = SkirmishCore.Stock;
    private const int DefaultPlayerCiv = 25, DefaultEnemyCiv = 3;
    public int PlayerCiv { get; init; } = DefaultPlayerCiv;
    public int EnemyCiv { get; init; } = DefaultEnemyCiv;
    public SkirmishSize Size { get; init; }
    public SkirmishDifficulty Difficulty { get; init; } = SkirmishDifficulty.Normal;
    public SkirmishCommander Commander { get; init; }
    public SkirmishSpeed Speed { get; init; } = SkirmishSpeed.Normal;
    /// <summary>P799 — the skirmish lives option: the native per-player life
    /// budget (<c>MissionParams::iLives</c>, igc.h:1185) passed straight into
    /// <see cref="GameConfig.Lives"/>. Default
    /// <see cref="Allegiance.Core.Wire.MissionDef.UnlimitedLives"/> — the native
    /// default and every pre-P799 skirmish's behaviour.</summary>
    public Allegiance.Core.Model.MissionGoals Goals { get; init; } = new();
    /// <summary>Optional unattended goal coverage preset. Omitted preserves fixed goals.</summary>
    public GoalRotationConfig? GoalRotation { get; init; }
    /// <summary>Opt-in preset deadline rule; native ranking remains the default.</summary>
    public bool StationKillsDecideDeadline { get; init; }
    /// <summary>P856 — native <c>MissionParams::bAllowFriendlyFire</c>
    /// (igc.h:1149), the create-game option: same-side and allied damage when
    /// on. Default off, exactly native <c>MissionParams::Reset</c>
    /// (igc.h:1246 zeroes the bitfield).</summary>
    public bool AllowFriendlyFire { get; init; }
    /// <summary>P856 — native <c>MissionParams::bAllowAlliedViz</c>
    /// (igc.h:1127): allied sides share models and scans. Default off, native
    /// <c>Reset</c> (igc.h:1243).</summary>
    public bool AllowAlliedViz { get; init; }
    public short Lives { get; init; } = Allegiance.Core.Wire.MissionDef.UnlimitedLives;
    /// <summary>P799 — the values the setup screen's Lives row cycles through:
    /// the unlimited sentinel, then the finite budgets. Native's lobby option
    /// ("Lives", fsmission.cpp:4086 fLimitedLives) accepts any count.</summary>
    public static readonly short[] LivesChoices = [Allegiance.Core.Wire.MissionDef.UnlimitedLives, 5, 3, 1];
    public string TechMode { get; init; } = "research";
    public string Map { get; init; } = "m2xspiderw.igc";
    /// <summary>P814 — bot turret gunners in skirmish (item 4c): ON by default
    /// (native behaviour, not a flagged experiment); the setup screen can turn
    /// them off. Reaches the bot driver via <c>ALLEGIANCE_GUNNERS</c>.</summary>
    public bool BotGunners { get; init; } = true;
    /// <summary>P1114 — run the skirmish bot driver inside this process (threads,
    /// no child program) instead of launching <c>allegiance-mcp</c>. Default
    /// <b>off</b>: the child-process path is unchanged. <see cref="InProcessEnvVar"/>
    /// <c>=1</c> switches it on for tests and measurement runs.</summary>
    public bool InProcessBots { get; init; }
    public const string InProcessEnvVar = "ALLEGIANCE_SKIRMISH_INPROC";
    /// <summary>P1116 — this run is the Android/Quest panel host: offline, one
    /// process (in-process bots only), loopback listener, phone-class budget
    /// (<see cref="SkirmishProfile.Panel"/>). Default off, which is every desktop,
    /// LAN and test path.</summary>
    public bool OfflinePanel { get; init; }
    /// <summary>The sizing profile this run uses (see <see cref="SkirmishProfile"/>).</summary>
    public SkirmishProfile Profile => SkirmishProfile.For(OfflinePanel);
    /// <summary>The mode this process will actually use.</summary>
    public bool UsesInProcessBots => InProcessBots || OfflinePanel || Environment.GetEnvironmentVariable(InProcessEnvVar) == "1";
    /// <summary>P1114 — measurement-only per-side bot counts (they replace the
    /// <c>--skirmish {TeamSize-1}/{TeamSize}</c> argument for parity runs). Null
    /// keeps the derivation every real skirmish uses.</summary>
    public int[]? BotCounts { get; init; }
    /// <summary>Opt in to the bot driver's large-fleet home departure policy.</summary>
    public bool PaceHomeDepartures { get; init; }
    /// <summary>MA-034 — bot commanders strike a seen enemy base before the final phase, never ask for a larger wing
    /// than they have, and plan with this server's real finale timeout. Default off: bots decide as before.</summary>
    public bool EarlyBotStrikes { get; init; }
    /// <summary>What the bot driver gets for <see cref="EarlyBotStrikes"/>: null when off, else the server's finale timeout.</summary>
    internal double? EarlyStrikeDeadline => EarlyBotStrikes ? SpeedProfile.FinaleSeconds : null;
    /// <summary>MA-037 — the challenge this match is played for. It only judges; what the match needs is in the options
    /// <see cref="Challenges.Challenge.ToOptions"/> sets.</summary>
    public Challenges.Challenge? Challenge { get; init; }
    /// <summary>MA-037 — one seed for every random number of the server and of the bots' start. Unlike <see cref="Seed"/>
    /// it switches on no benchmark measurements and no admin commands. Null: random, as in every other skirmish.</summary>
    public int? StartSeed { get; init; }

    /// <summary>Whether more than some 72 ships in one sector are hurt by it, as in the original (its core sets the number). The client
    /// turns it off for a match that starts in one of the new looks; challenges, benchmarks and hosted games keep it.</summary>
    public bool CrowdingDamage { get; init; } = true;

    /// <summary>These choices as a match of the look on the screen plays them.</summary>
    public SkirmishOptions ForLook(bool original) => original || HostLan || HostInternet || Challenge is not null || Seed is not null ? this : this with { CrowdingDamage = false };
    /// <summary>MA-037 — a generated map instead of <see cref="Map"/>.</summary>
    public MapGenConfig? MapGen { get; init; }
    /// <summary>MA-037 — pilots per side when they differ, the player included. <see cref="Size"/> must hold the larger side.</summary>
    public int[]? SideSizes { get; init; }
    /// <summary>MA-037 — native fStartingMoney (Igc/igc.h:1184): how many times the usual starting money.</summary>
    public float StartingMoney { get; init; } = 1;
    /// <summary>MA-045 — a named ruleset for this match (<c>modern-1</c>, part damage). Off by default; it is no menu
    /// choice yet, <see cref="RulesetEnvVar"/> sets it for a local skirmish.</summary>
    public string? Ruleset { get; init; }
    public const string RulesetEnvVar = "ALLEGIANCE_SKIRMISH_RULESET";
    private SkirmishStart? _start;
    /// <summary>SS2 — how the match begins. Code that asks for nothing keeps what it always had: the big sizes are
    /// watched, the others begin in the hangar. The player's own menu always asks (<see cref="SkirmishScreenModel"/>).</summary>
    public SkirmishStart Start
    {
        get => HostOnly ? SkirmishStart.Watch : _start ?? (Size is SkirmishSize.Large or SkirmishSize.Epic or SkirmishSize.Grand ? SkirmishStart.Watch : SkirmishStart.Hangar);
        init => _start = value;
    }
    /// <summary>The older yes/no form of <see cref="Start"/>, for benchmarks, tools and hosting.</summary>
    public bool StartAsSpectator { get => Start == SkirmishStart.Watch; init => _start = value ? SkirmishStart.Watch : SkirmishStart.Hangar; }

    /// <summary>SS2 — the side the player sits on. It decides base, colour and place; the races follow it, so the player
    /// flies <see cref="PlayerCiv"/> on either one. 0 unless <see cref="OnDrawnSide"/> drew it.</summary>
    public short PlayerSide { get; init; }
    /// <summary>SS2 — the number <see cref="PlayerSide"/> was drawn from; null when nothing was drawn.</summary>
    public int? SideSeed { get; init; }
    /// <summary>SS2 — test hook: <c>0</c> or <c>1</c> fixes the side a skirmish of the player's own would draw.</summary>
    public const string SideEnvVar = "ALLEGIANCE_SKIRMISH_SIDE";
    /// <summary>SS2 — the side a seed gives. The same seed always gives the same side.</summary>
    public static short SideFor(int seed) => (short)new Random(seed).Next(2);
    /// <summary>SS2 — these options with a side drawn for this match. Watching has no side of its own, and a challenge or
    /// a hosted game keeps its fixed one.</summary>
    public SkirmishOptions OnDrawnSide(int? seed = null)
    {
        if (StartAsSpectator || HostLan || HostInternet || Challenge is not null) return this;
        int drawn = seed ?? Random.Shared.Next();
        short side = Environment.GetEnvironmentVariable(SideEnvVar) switch { "0" => 0, "1" => 1, _ => SideFor(drawn) };
        return this with { PlayerSide = side, SideSeed = drawn };
    }
    /// <summary>
    /// P889 — the skirmish sizing candidate a calibration run is testing
    /// (null fields keep the resolver's choice). Explicit values reach the
    /// server config exactly like hand-written config, so the boot resolvers'
    /// precedence is unchanged.
    /// </summary>
    public SkirmishSizing? Sizing { get; init; }

    /// <summary>P889 — measurement-only override of the pre-launch countdown
    /// (native default 60 s / <c>fStartCountdown</c> 15 s). The bounded
    /// calibration uses a short countdown so each candidate measures fight time
    /// rather than lobby time; a normal skirmish leaves it null.</summary>
    public double? StartCountdownSeconds { get; init; }

    /// <summary>
    /// P889 — the seats a skirmish actually asks the server to size for: both
    /// teams plus the commanders/probes they seat (one research commander and
    /// one probe pilot per side). The server uses this with
    /// <c>hostProfile = "shared"</c> instead of the 200v200 capacity default.
    /// </summary>
    public int SeatCount => TeamSize * 2 + 4;

    public int TeamSize => TeamSizeOf(Size);

    /// <summary>P1160b — these options on another core. A race that core does not have becomes the default one.</summary>
    public SkirmishOptions On(SkirmishCore core) => this with
    {
        Core = core,
        PlayerCiv = core.RaceName(PlayerCiv) is null ? DefaultPlayerCiv : PlayerCiv,
        EnemyCiv = core.RaceName(EnemyCiv) is null ? DefaultEnemyCiv : EnemyCiv,
    };

    /// <summary>The team size a <see cref="SkirmishSize"/> denotes. P1116 appends the
    /// panel fleets (<see cref="SkirmishSize.Duo"/> 2v2, <see cref="SkirmishSize.Squad"/>
    /// 4v4) after the five native-scale sizes so every existing enum value keeps its
    /// number (the benchmark menu casts the enum's value to an index).</summary>
    public static int TeamSizeOf(SkirmishSize size) => size switch
    {
        SkirmishSize.Duo => 2,
        SkirmishSize.Squad => 4,
        SkirmishSize.Small => 5, SkirmishSize.Medium => 15, SkirmishSize.Large => 30,
        SkirmishSize.Epic => 60,
        // P789 — the largest size the local host's own limits already support:
        // transport MaxConnections floors at 1024 (2×200 + commanders + workers
        // fit easily) and MaxPlayersPerTeam is TeamSize + 10. No bot or server
        // behaviour changes — Grand is just the rig's 200v200 preset exposed.
        SkirmishSize.Grand => 200, _ => throw new ArgumentOutOfRangeException(nameof(size), size, null)
    };
    public string Warning => Size switch
    {
        SkirmishSize.Epic => "Epic runs 120 pilots on this machine. Expect higher CPU use and automatic slow motion.",
        SkirmishSize.Grand => "Grand runs 400 pilots - the rig's 200v200 Showcase preset. Expect heavy CPU use and automatic slow motion.",
        _ => ""
    };
    /// <summary>From the table Humans vs AI uses too (<see cref="Allegiance.Tools.McpSpawner.BotLevel"/>).</summary>
    public (float Accuracy, double Reaction, float Aggression) Knobs
    {
        get
        {
            var level = Difficulty switch
            {
                SkirmishDifficulty.Easy => Allegiance.Tools.McpSpawner.BotLevel.Easy,
                SkirmishDifficulty.Normal => Allegiance.Tools.McpSpawner.BotLevel.Normal,
                SkirmishDifficulty.Hard => Allegiance.Tools.McpSpawner.BotLevel.Hard,
                _ => throw new ArgumentOutOfRangeException(nameof(Difficulty))
            };
            return (level.Accuracy, level.ReactionSeconds, level.Aggression);
        }
    }

    // SP-6 economy pace constants. Showcase mirrors the rig's authored showcase config
    // (docs/reports/P733_assets/rig-showcase-delta.json: incomeMultiplier 5000,
    // researchTimeScale 8, finaleTimeoutSeconds 300). Fast is a local SP-6 measurement:
    // a Small/Medium match reaches mid tech in ~20-30 min at these values.
    public const double ShowcaseIncomeMultiplier = 5000;
    public const double ShowcaseResearchTimeScale = 8;
    public const double RigFinaleTimeoutSeconds = 300;
    /// <summary>P763 — showcase (rig and single-player) keeps the pre-flag 30 s
    /// side-select auto-seat, which is a port adaptation, not native; normal
    /// matches leave <c>ServerConfig.SideSelectAutoSeatSeconds</c> null so they
    /// wait for a POSITIONREQ exactly like native.</summary>
    public const double ShowcaseSideSelectAutoSeatSeconds = 30;
    /// <summary>Remote-ship pose floor for a loopback (non-LAN, non-Grand) skirmish: the full 20 Hz tick rate.</summary>
    public const double LoopbackMinUpdateHz = 20;
    public const double FastIncomeMultiplier = 8;
    public const double FastResearchTimeScale = 4;

    /// <summary>Showcase economy/research/finale pacing for the chosen speed. Normal uses
    /// <see cref="ResearchSpeed"/> (the native ×1 default, or a benchmark/legacy override).</summary>
    public (double Income, double Research, double FinaleSeconds) SpeedProfile => Speed switch
    {
        SkirmishSpeed.Normal => (1, ResearchSpeed, RigFinaleTimeoutSeconds),
        SkirmishSpeed.Fast => (FastIncomeMultiplier, FastResearchTimeScale, RigFinaleTimeoutSeconds),
        SkirmishSpeed.Showcase => (ShowcaseIncomeMultiplier, ShowcaseResearchTimeScale, RigFinaleTimeoutSeconds),
        _ => throw new ArgumentOutOfRangeException(nameof(Speed))
    };

    public ServerConfig CreateConfig(string? artwork = null)
    {
        // P1116 — the panel host is offline by construction: no LAN discovery, no
        // internet lobby, no second process, and only the fleets its budget sizes.
        if (OfflinePanel)
        {
            if (HostLan || HostInternet) throw new ArgumentException("The offline panel host cannot host on the LAN or the internet.");
            if (!Profile.Sizes.Contains(Size)) throw new ArgumentException($"The offline panel host offers {string.Join("/", Profile.Sizes)} fleets only (max {Profile.MaxTeamSize}v{Profile.MaxTeamSize}).");
        }
        if (HostInternet)
        {
            if (!HostLan) throw new ArgumentException("Internet hosting requires the multiplayer host listeners.");
            Allegiance.Core.Transport.NatTraversalClient.ValidateLobbyUrl(InternetLobbyUrl);
        }
        // P1160b — joining players and the panel's packed files only have the stock core (hosting an expansion from here is a task of its own; a dedicated server can).
        if (!Core.IsStock && (HostLan || HostInternet || OfflinePanel))
            throw new ArgumentException($"{Core.Name} can only be played in a local skirmish.");
        if (Core.RaceName(PlayerCiv) is not { } playerRace || Core.RaceName(EnemyCiv) is not { } enemyRace)
            throw new ArgumentException($"Select a {Path.GetFileNameWithoutExtension(Core.FileName)} civilization");
        if (TechMode is not ("research" or "unlocked")) throw new ArgumentException("Invalid tech mode");
        if (!Enum.IsDefined(Commander)) throw new ArgumentException("Invalid commander");
        _ = Knobs;
        if (PlayerSide is not (0 or 1) || PlayerSide != 0 && (HostLan || Challenge is not null))
            throw new ArgumentException("The player's side must be 0 or 1, and 0 in a hosted game or a challenge.");
        if (SideSizes is not null && (SideSizes.Length != 2 || SideSizes.Any(n => n < 1 || n > TeamSize)))
            throw new ArgumentException($"Side sizes must be two numbers from 1 to {TeamSize}.");
        if (HostLan && (Challenge is not null || StartSeed is not null || MapGen is not null || SideSizes is not null || StartingMoney != 1))
            throw new ArgumentException("A challenge is played alone, in a local skirmish.");
        if (HostLan && Ruleset is not null) throw new ArgumentException("A ruleset is for local skirmish only.");
        if (HostLan)
        {
            if (HostPort is < 1024 or > 65534) throw new ArgumentException("LAN port must be 1024..65534 (discovery uses port + 1).");
            if (string.IsNullOrWhiteSpace(GameName) || GameName.Length > 63 || GameName.Any(char.IsControl))
                throw new ArgumentException("Enter a game name of 1..63 characters.");
            if (Password.Length > 15 || Password.Any(c => c < 32 || c > 126))
                throw new ArgumentException("Password must be at most 15 printable ASCII characters.");
            if (TechMode != "research" || Seed is not null || Sizing is not null || StartCountdownSeconds is not null
                || ResearchSpeed != 1 || Speed != SkirmishSpeed.Normal || GoalRotation is not null)
                throw new ArgumentException("LAN hosting requires research tech and normal speed; benchmark and test overrides are unavailable.");
            if (StartAsSpectator && !HostOnly || SpectatorDefault) throw new ArgumentException("The LAN host must join as a normal pilot.");
            if (HostOnly && Commander == SkirmishCommander.You) throw new ArgumentException("Nobody plays on this computer, so the AI commands.");
            if (!HostSizes.Contains(Size)) throw new ArgumentException($"A hosted game can be {string.Join(", ", HostSizes)}.");
        }
        else if (HostOnly) throw new ArgumentException("A game without a player here must be hosted for others.");
        var sizing = Sizing ?? new SkirmishSizing();
        return new()
        {
            BenchmarkSeed = Seed,
            // P889 — single-player: the server shares this PC with the game
            // client and the bot driver, and it is sized for the seats the
            // skirmish actually asks for (not the configured 200v200 capacity).
            HostProfile = "shared",
            ExpectedPlayers = SeatCount,
            // All owned pilots, commanders and probes originate from loopback.
            Transport = new()
            {
                // HO1 — the bots of this computer need more places in a larger game; a guest's address never gets more than 64.
                MaxConnections = HostLan ? Math.Max(128, TeamSize * 2 + 68) : Math.Max(1024, TeamSize * 2 + 32),
                MaxConnectionsLoopback = HostLan ? Math.Max(64, TeamSize * 2 + 32) : null,
                MaxConnectionsPerIp = HostLan ? 64 : Math.Max(64, TeamSize * 2 + 32),
                Protocol = HostLan ? "udp" : "tcp",
                Mode = sizing.TransportMode,
                PoolWorkers = sizing.PoolWorkers,
            },
            // A calibration candidate may pin the build; otherwise the resolver
            // sizes it from the shared profile (an absent section = resolver).
            // ParallelBuild/BuildWorkers null = the resolver sizes the build.
            // Single-player runs over loopback, so bandwidth is free: raise the
            // remote-ship pose floor from the 2 Hz default to the full tick
            // rate (native single-player simulated every ship locally, so
            // remote ships never jumped). Measured at 50v50 (~37 KB/s per
            // peer, server ~30 % of a core). A LAN host and Grand (400 loopback
            // peers on one PC, ~60 MB/s of serialisation) keep the default.
            Broadcast = new()
            {
                ParallelBuild = sizing.ParallelBuild, MaxDegreeOfParallelism = sizing.BuildWorkers,
                MinUpdateHz = HostLan || Size == SkirmishSize.Grand ? new BroadcastConfig().MinUpdateHz : LoopbackMinUpdateHz,
            },
            ArtPath = artwork ?? Allegiance.Core.ExternalPaths.Resolve(Allegiance.Core.ExternalResourceKind.Artwork),
            StaticCore = Core.FileName,
            Sim = new() { CrowdingPenalty = CrowdingDamage ? "native" : "off" },
            Port = HostLan ? HostPort : 0, BindAddress = HostLan ? "0.0.0.0" : "127.0.0.1",
            Discovery = new() { Enabled = HostLan },
            SideSelectAutoSeatSeconds = Speed == SkirmishSpeed.Showcase ? ShowcaseSideSelectAutoSeatSeconds : null,
            Showcase = new() { TechMode = TechMode, ResearchTimeScale = SpeedProfile.Research, IncomeMultiplier = SpeedProfile.Income, FinaleTimeoutSeconds = SpeedProfile.FinaleSeconds, GoalRotation = GoalRotation, StationKillsDecideDeadline = StationKillsDecideDeadline,
                // P930's match cap is rig/showcase orchestration; a human skirmish keeps native open-ended games.
                MatchCapSeconds = 0 },
            LiveSettings = new()
            {
                TestUnlock = new() { Enabled = !HostLan && TechMode == "unlocked", Money = 1_000_000 },
                AdminCheats = !HostLan && Seed is not null ? new() { Enabled = true, AllowNames = [Benchmark.BenchmarkCommand.PilotName] } : null,
                TimeDilation = "auto", AutoNextMatch = new() { Enabled = !SingleMatch, SingleMatch = SingleMatch }, FinalExplosionSeconds = 6,
                TestHarness = new() { Enabled = !HostLan && TechMode == "unlocked", Money = 1_000_000, IgnoreTechGate = TechMode == "unlocked" }
            },
            Games = [new()
            {
                SkirmishPreset = !HostLan,
                Ruleset = HostLan ? null : Ruleset ?? (Environment.GetEnvironmentVariable(RulesetEnvVar) is { Length: > 0 } named ? named : null),
                Name = HostLan ? GameName.Trim() : "Skirmish", Password = HostLan ? Password : "", Map = Map, MapSeed = Seed, MapGen = MapGen, Teams = 2, CivIds = PlayerSide == 0 ? [PlayerCiv, EnemyCiv] : [EnemyCiv, PlayerCiv],
                SideNames = PlayerSide == 0 ? [playerRace, enemyRace] : [enemyRace, playerRace],
                // Worker probes and the research commander may occupy additional seats.
                MaxPlayersPerTeam = TeamSize + (HostLan ? HostExtraSeats : 10), MaxTeamImbalance = HostLan ? 1 : 0x7fff,
                ResearchPlans = new() { [0] = "auto", [1] = "auto" },
                // P798 — native fog on the rig scale: the bot scouts unveil the map
                // and the clash forms around the resources they find.
                // P837 — the reveal scales with the match. Native bShowMap reveals
                // the WARPS only, never stations or rocks (Igc/igc.h:1123,
                // Igc/mapmakerigc.cpp:1002-1017 RevealMap), and a Small/Medium game
                // is a quick single-player fight on the authored 13-sector map with
                // two-to-five scouts: measured on master, the first aleph out of the
                // home sector alone costs 100-160 s of sweeping, so a 9-bot skirmish
                // had fired ZERO shots after 210 s (P727 live test) — bots that never
                // meet never fight, and bot offence is a single-player feature.
                // Revealing the warps lets both fleets route and meet in about a
                // minute while the objects they fight over stay per-side discovery;
                // Large and up (the 30v30+ showcase/rig scale P798/P830/P831 were
                // designed and measured on) keep native fog exactly as shipped.
                ShowMap = TeamSize < 30,
                // P799 — the skirmish lives option reaches the wire (MISSIONDEF
                // iLives) and the server's ghost gates through the game config.
                Lives = Lives, Goals = Goals with { }, CivSeed = StartSeed ?? (GoalRotation is null ? null : Seed), StartingMoney = StartingMoney,
                StartCountdownSeconds = StartCountdownSeconds,
                AllowFriendlyFire = AllowFriendlyFire, AllowAlliedViz = AllowAlliedViz,
                // P767 / SIM-0100 — a skirmish embeds the offline case: native's
                // wingman resupply latch only fires when the client runs the sim
                // (clintlib.cpp:3672-3715, disconnected else branch).
                NpcWingmanAmmoResupply = !HostLan
            }]
        };
    }
}

/// <summary>One measured/declared bot-driver sizing for a skirmish.</summary>
public sealed record SkirmishSizing(
    bool? ParallelBuild = null, int? BuildWorkers = null, string? TransportMode = null,
    int? PoolWorkers = null, int? BotWorkers = null, int? BotCoresPerWorker = null);

/// <summary>Reserve the client's cores for rendering and sim; bound compute workers even on large machines.</summary>
public sealed record SkirmishBudget(int Workers, int CoresPerWorker)
{
    /// <summary>P1116 — the decision-pass threads a bot manager may use. The same
    /// bound the child process got from <c>ALLEGIANCE_BOT_COMPUTE_THREADS</c>
    /// (<c>min(2, cores per worker)</c>), now readable from the budget so a panel
    /// profile can state how much CPU the bots may take.</summary>
    public int ComputeThreads => Math.Max(1, Math.Min(2, CoresPerWorker));

    public static SkirmishBudget ForCores(int cores, int bots = 120)
    {
        int available = Math.Max(1, cores - 2);
        int workers = Math.Min(Math.Clamp(available / 2, 1, 4), Math.Max(1, (bots + 63) / 64));
        return new(workers, Math.Max(1, available / workers));
    }

    /// <summary>
    /// P889 — size the bot driver from the SAME shared-machine budget the
    /// server resolver uses: the resolver's client/bot reserve is what the bots
    /// and the renderer keep, and any calibration override replaces only its
    /// own value. This replaces <see cref="ForCores"/>'s flat "cores - 2" for a
    /// real skirmish host.
    /// </summary>
    /// <remarks>
    /// P1116 — an <see cref="SkirmishOptions.OfflinePanel"/> run uses its profile
    /// instead: one worker, three cores reserved (render thread + server ticker +
    /// OS) and the worker's compute budget capped at
    /// <see cref="SkirmishProfile.MaxCoresPerWorker"/>, so the bots never take the
    /// render thread's core on a phone-class CPU. A calibration override still
    /// replaces only its own value.
    /// </remarks>
    public static SkirmishBudget ForOptions(SkirmishOptions options, int cores)
    {
        cores = Math.Max(1, cores);
        var profile = options.Profile;
        if (profile.OfflinePanel)
        {
            int available = Math.Max(1, cores - profile.ReservedCores);
            int perWorker = Math.Clamp(available, 1, profile.MaxCoresPerWorker);
            int workers = Math.Clamp(options.Sizing?.BotWorkers ?? profile.BotWorkers, 1, available);
            return new(workers, options.Sizing?.BotCoresPerWorker ?? Math.Max(1, perWorker));
        }
        int bots = Math.Max(1, options.SeatCount);
        var sizing = PoolSizingResolver.Resolve(cores, bots, HostProfile.Shared);
        int shared = Math.Max(1, cores - sizing.ClientReservedCores);
        int derived = options.Sizing?.BotWorkers
            ?? Math.Min(Math.Clamp(shared / 2, 1, 4), Math.Max(1, (bots + 63) / 64));
        derived = Math.Clamp(derived, 1, Math.Max(1, shared));
        int perWorkerCores = options.Sizing?.BotCoresPerWorker ?? Math.Max(1, shared / derived);
        return new(derived, perWorkerCores);
    }
}

/// <summary>SP-6 — remembered local skirmish choices, persisted in the player config
/// (player.json via <c>IntroPreferences</c>) so a fresh launch restores them offline.
/// Mirrors the setup rows; absent JSON fields fall back to defaults.</summary>
public sealed record SkirmishPrefs(
    SkirmishSize Size = SkirmishSize.Small,
    SkirmishDifficulty Difficulty = SkirmishDifficulty.Normal,
    SkirmishCommander Commander = SkirmishCommander.AI,
    SkirmishSpeed Speed = SkirmishSpeed.Normal,
    int PlayerCiv = 25,
    int EnemyCiv = 3,
    string TechMode = "research",
    bool BotGunners = true,
    short Lives = Allegiance.Core.Wire.MissionDef.UnlimitedLives,
    Allegiance.Core.Model.MissionGoals? Goals = null,
    bool AllowFriendlyFire = false,
    bool AllowAlliedViz = false,
    // P1160b — the expansion core's file name. Left out of the file for the stock core.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Core = null,
    // SS2 — a new name on purpose. Older files say "StartAsSpectator", which was true by itself for the big sizes and
    // cannot be told from a choice, and "SpectatorDefault", a benchmark's advice. Both are ignored: no Start means flying.
    SkirmishStart Start = SkirmishStart.Scout)
{
    public static SkirmishPrefs From(SkirmishOptions o) => new(o.Size, o.Difficulty, o.Commander, o.Speed,
        o.PlayerCiv, o.EnemyCiv, o.TechMode, o.BotGunners, o.Lives, o.Goals with { },
        o.AllowFriendlyFire, o.AllowAlliedViz, o.Core.IsStock ? null : o.Core.FileName, o.Start);

    /// <summary>The remembered choices as options. A remembered expansion core that is not in
    /// <paramref name="installed"/> any more falls back to the stock core and stock races.</summary>
    public SkirmishOptions ToOptions(IReadOnlyList<SkirmishCore>? installed = null) => new SkirmishOptions
    {
        Size = Size, Difficulty = Difficulty, Commander = Commander, Speed = Speed,
        PlayerCiv = PlayerCiv, EnemyCiv = EnemyCiv, TechMode = TechMode,
        Start = Enum.IsDefined(Start) ? Start : SkirmishStart.Scout, BotGunners = BotGunners, Lives = Lives, Goals = Goals is { } goals ? goals with { } : new(),
        AllowFriendlyFire = AllowFriendlyFire, AllowAlliedViz = AllowAlliedViz
    }.On((Core is null ? null : installed?.FirstOrDefault(c => c.FileName == Core)) ?? SkirmishCore.Stock);
}
