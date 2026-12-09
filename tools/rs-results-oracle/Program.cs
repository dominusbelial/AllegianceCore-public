// RS-H64 proof driver — the C# arm of the lobby side-effects differential.
//
// Drives the UNCHANGED production components (LobbyHeartbeat, the
// registered-callsign cache and the play-log writer — all reached through
// their existing internal test seams by reflection, because this tools
// assembly is not on the InternalsVisibleTo list and production is read-only
// for this lane) against the shared scripted fake lobby, and writes the same
// observable schema as the Rust arm (`driver.json` plus `plays-*.jsonl`).
// `check.py` compares the ordered request records, the JSONL bytes and the
// retry outcomes of both arms.
//
// The synthetic facts (match id, scores, sides, timestamps) are mirrored
// byte-for-byte with the Rust arm's `main.rs`.
using System.Diagnostics;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Allegiance.Server;

const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

var scenario = Arg("--scenario");
var lobby = Arg("--lobby");
var outDir = Arg("--out");
Directory.CreateDirectory(outDir);

// The pinned enrollment proof (P808b: verified servers only).
string enrollmentFile = "";
if (scenario is "completed_match" or "five_xx_and_slow")
{
    enrollmentFile = Path.Combine(outDir, "enroll.json");
    File.WriteAllText(enrollmentFile, """{"serverId":"srv-enroll","serverSecret":"enroll-secret"}""");
}

var clock = new FakeClock();
var http = new HttpClient { BaseAddress = new Uri(lobby), Timeout = TimeSpan.FromSeconds(5) };
var callsignHttp = new HttpClient { BaseAddress = new Uri(lobby), Timeout = TimeSpan.FromSeconds(5) };

var config = new LobbyConfig
{
    Url = lobby,
    DisplayName = "RS-H64 Test Server",
    PublicAddress = "server.invalid",
    HeartbeatIntervalSeconds = 25,
    // P761b privacy: the default is off; the driver still supplies a roster
    // to prove the heartbeat payload drops it.
    PublishPlayerNames = false,
    Location = "Test lattice",
    EnrollmentFile = enrollmentFile,
};

long Now = 0;
bool canHost = false;
// The internal test seam: an injected HttpClient + TimeProvider, timer off.
var heartbeatCtor = typeof(LobbyHeartbeat)
    .GetConstructors(Hidden)
    .Single(c => c.GetParameters().Length == 14);
var heartbeat = (LobbyHeartbeat)heartbeatCtor.Invoke(new object?[]
{
    http,
    config,
    (Func<int>)(() => 0),
    "duel.alr",
    "alleg.igc",
    "0.64.0",
    6073,
    clock,
    (Func<IReadOnlyList<string>>?)(() => new[] { "CmdrSmith", "mcp-1" }),
    null, // liveGameParams
    null, // lobbyDirtyVersion
    (Func<bool>?)(() => canHost),
    null, // minimumClientVersion
    false, // startTimer
});

var pumpMethod = typeof(LobbyHeartbeat).GetMethod("PumpAsync", Hidden)!;
void Pump(bool periodic = true)
{
    clock.UtcNow = DateTimeOffset.UnixEpoch.AddMilliseconds(Now);
    ((Task)pumpMethod.Invoke(heartbeat, new object[] { periodic })!).GetAwaiter().GetResult();
}

var takeClaimed = typeof(LobbyHeartbeat).GetMethod("TryTakeClaimedGame", Hidden)!;
var completeGame = typeof(LobbyHeartbeat).GetMethod("CompleteGame", Hidden)!;
var reportResults = typeof(LobbyHeartbeat).GetMethod("ReportResultsAsync", Hidden)!;
var stateSnapshot = typeof(LobbyHeartbeat).GetProperty("TestStateSnapshot", Hidden)!;

var snapshots = new List<object>();
void Snapshot()
{
    string snapshot = (string)stateSnapshot.GetValue(heartbeat)!;
    string[] parts = snapshot.Split('|');
    snapshots.Add(new
    {
        at_ms = Now,
        id = parts[0] == "-" ? null : parts[0],
        token = parts[1] == "-" ? null : parts[1],
        published_players = parts[2] == "-" ? null : (int?)int.Parse(parts[2]),
    });
}

var claimedIds = new List<string>();
void DrainClaimed()
{
    while (true)
    {
        var args = new object?[] { null };
        if (!(bool)takeClaimed.Invoke(heartbeat, args)!) break;
        claimedIds.Add(((ClaimedGame)args[0]!).Id);
    }
}

int reports = 0;
bool disposed = false;
var callsigns = new Dictionary<string, object>();

switch (scenario)
{
    case "duplicate_claim":
        canHost = true;
        Now = 0;
        Pump(periodic: false);
        Snapshot();
        Now = 2_000;
        Pump();
        Snapshot();
        Now = 4_000;
        Pump();
        Snapshot();
        Now = 7_000;
        Pump();
        Snapshot();
        Now = 9_000;
        completeGame.Invoke(heartbeat, new object?[] { "g-1", (uint?)42 });
        Now = 9_000;
        Pump();
        Snapshot();
        Now = 13_000;
        Pump();
        Snapshot();
        Now = 18_000;
        Pump();
        Snapshot();
        DrainClaimed();
        heartbeat.Dispose();
        disposed = true;
        break;
    case "full_server":
        Now = 0;
        Pump(periodic: false);
        Snapshot();
        Now = 5_000;
        Pump();
        Snapshot();
        break;
    case "completed_match":
    case "five_xx_and_slow":
        Now = 0;
        Pump(periodic: false);
        Snapshot();
        // The same frozen facts the Rust arm reads out of its RS-H52A
        // game-over record (Server.Lobby.cs:1461-1596, verified accounts
        // only, P841).
        var entry = new LobbyMatchResultEntry(
            AccountId: "acct-verified-1", Civ: 3, Score: 123.5f, CombatRating: 2.5f,
            Kills: 3, Deaths: 1, BaseKills: 1.5f, BaseCaptures: 0.5f, Minutes: 5,
            Win: true, Loss: false, CommanderWin: true, CommanderLoss: false, ScoresCount: true,
            Ejections: 1, Rescues: 2, Flags: 4, Artifacts: 1, TechsRecovered: 3,
            WarpsSpotted: 1, AsteroidsSpotted: 2, TimePlayedSeconds: 300f);
        var game = new LobbyGameResult(
            GameName: "Duel One", WinnerSideId: 0, WinnerName: "Alpha", DurationSeconds: 600f,
            GoalConquest: true, GoalCountdown: false, GoalTeamKills: false, GoalProsperity: false,
            GoalArtifacts: false, GoalFlags: false, GoalConquestPercentage: 42,
            GoalCountdownLength: 0f, GoalTeamKillsCount: 0, GoalProsperityMoney: 0f,
            GoalArtifactsCount: 0, GoalFlagsCount: 0, GameId: "ctx-1");
        var teams = new[]
        {
            new LobbyTeamResult(0, "Alpha", "Civ Alpha", 5, 1, 0, 2, 1, 0, 0, 42, 3),
            new LobbyTeamResult(1, "Bravo", "Civ Bravo", 2, 0, 0, 5, 0, 0, 0, 17, 0),
        };
        var report = new LobbyMatchReport(
            "m000001-600", new[] { entry }, SquadGame: null, Game: game, Teams: teams);
        reports = 1;
        ((Task)reportResults.Invoke(heartbeat, new object?[] { report })!)
            .GetAwaiter().GetResult();
        break;
    case "abandoned_match":
        Now = 0;
        Pump(periodic: false);
        Snapshot();
        WritePlayLog();
        break;
    case "outage_recovery":
        Now = 0;
        Pump(periodic: false);
        Snapshot();
        Now = 26_000;
        Pump();
        Snapshot();
        break;
    default:
        throw new ArgumentException($"unknown scenario {scenario}");
}

if (scenario == "five_xx_and_slow")
{
    // The reserved-callsign cache (P808c): a slow first fetch times out
    // (fail open), the second refreshes within the 60 s window.
    var cacheCtor = typeof(RegisteredCallsignCache)
        .GetConstructors(Hidden)
        .Single(c => c.GetParameters().Length == 2
            && c.GetParameters()[0].ParameterType == typeof(HttpClient));
    var cache = (RegisteredCallsignCache)cacheCtor.Invoke(new object?[] { callsignHttp, clock });
    var cachePump = typeof(RegisteredCallsignCache).GetMethod("PumpAsync", Hidden)!;
    clock.UtcNow = DateTimeOffset.UnixEpoch; // 0 ms — the slow answer times out
    ((Task)cachePump.Invoke(cache, Array.Empty<object>())!).GetAwaiter().GetResult();
    callsigns["snapshot_after_slow"] = cache.Snapshot.Count;
    clock.UtcNow = DateTimeOffset.UnixEpoch.AddMilliseconds(61_000);
    ((Task)cachePump.Invoke(cache, Array.Empty<object>())!).GetAwaiter().GetResult();
    callsigns["snapshot_count"] = cache.Snapshot.Count;
    callsigns["contains_CmdrSmith"] = cache.Contains("CmdrSmith");
    callsigns["contains_Other"] = cache.Contains("Other");
    cache.Dispose();
}

var driver = new
{
    scenario,
    snapshots,
    claimed = claimedIds,
    reports,
    callsigns,
    disposed,
};
File.WriteAllText(
    Path.Combine(outDir, "driver.json"),
    JsonSerializer.Serialize(driver, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"results_oracle: wrote {Path.Combine(outDir, "driver.json")}");

// The abandoned match: the play-log writer's monthly file, with the same
// pinned instants as the Rust arm (bots are counted, never written).
void WritePlayLog()
{
    var assembly = typeof(LobbyHeartbeat).Assembly;
    var writerType = assembly.GetType("Allegiance.Server.PlayLogWriter")
        ?? throw new InvalidOperationException("PlayLogWriter missing");
    var playConfig = new PlayLogConfig
    {
        Enabled = true,
        Path = Path.Combine(outDir, "plays.jsonl"),
        QueueCapacity = 1024,
        MaxFileBytes = 64L * 1024 * 1024,
    };
    var writer = Activator.CreateInstance(writerType, Hidden | BindingFlags.Instance, null, new object[] { playConfig }, null)!;
    var tryWrite = writerType.GetMethod("TryWrite", Hidden)!;
    var civType = assembly.GetType("Allegiance.Server.PlayCiv")!;
    var civ0 = Activator.CreateInstance(civType, Hidden | BindingFlags.Instance, null, new object[] { (short)0, 3, "Civ Alpha" }, null)!;
    var civ1 = Activator.CreateInstance(civType, Hidden | BindingFlags.Instance, null, new object[] { (short)1, 4, "Civ Bravo" }, null)!;
    var start = new DateTimeOffset(
        DateTime.SpecifyKind(new DateTime(2026, 12, 9, 18, 0, 0), DateTimeKind.Utc),
        TimeSpan.Zero);
    var sessionType = assembly.GetType("Allegiance.Server.PlaySessionEntry")!;
    var civArray = Array.CreateInstance(civType, 2);
    civArray.SetValue(civ0, 0);
    civArray.SetValue(civ1, 1);
    var session = Activator.CreateInstance(sessionType, Hidden | BindingFlags.Instance, null, new object?[]
    {
        start, start.AddSeconds(90), 90.0, "CmdrSmith", "account", "desktop", "run-1-1",
        civArray, civ0, 3, 1, 0, true,
    }, null)!;
    if (!(bool)tryWrite.Invoke(writer, new object[] { session })!)
        throw new InvalidOperationException("session write dropped");
    var matchType = assembly.GetType("Allegiance.Server.PlayMatchEntry")!;
    var matchArray = Array.CreateInstance(civType, 2);
    matchArray.SetValue(civ0, 0);
    matchArray.SetValue(civ1, 1);
    var match = Activator.CreateInstance(matchType, Hidden | BindingFlags.Instance, null, new object?[]
    {
        "run-1-1", start, start.AddSeconds(120), matchArray, "quaoar", 1, 1,
        (short?)null,
    }, null)!;
    if (!(bool)tryWrite.Invoke(writer, new object[] { match })!)
        throw new InvalidOperationException("match write dropped");
    ((IDisposable)writer).Dispose();
}

string Arg(string name)
{
    string[] args = Environment.GetCommandLineArgs();
    for (int i = 0; i < args.Length - 1; i++)
        if (args[i] == name) return args[i + 1];
    throw new ArgumentException($"{name} is required");
}

/// <summary>The injected clock — nothing sleeps, every schedule reads this.</summary>
sealed class FakeClock : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UnixEpoch;
    public override DateTimeOffset GetUtcNow() => UtcNow;
    public override long GetTimestamp() => UtcNow.ToUnixTimeMilliseconds();
    public override long TimestampFrequency => 1_000;
}
