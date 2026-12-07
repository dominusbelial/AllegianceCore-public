using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Allegiance.Server;

namespace RsDirectoryOracle;

/// <summary>
/// Scripted replay of the unchanged <see cref="LobbyHeartbeat"/> listing half
/// (register/refresh/delete, publication coalesce window, 409 re-register,
/// shutdown delete) on a mock clock and a scripted HTTP handler. The internal
/// test-seam constructor is reached by reflection: the production source is
/// never modified for this oracle.
/// </summary>
internal static class ClientOracle
{
    internal sealed record Sent(string Method, string Path, string ContentType, string BodyHex);

    internal sealed record State(string Id, string Token, int? PublishedPlayers,
        long? LastAttemptMs, long? PublishedDirtyVersion, long? NextDeadlineMs);

    internal sealed record Row(int Step, string Op, Sent[] Requests, string Outcome,
        int? Status, string[] Log, State State);

    private sealed record Canned(int? Status, string? Body, string? Throw, string Detail);

    private sealed class MockClock : TimeProvider
    {
        public DateTimeOffset Now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Answers each HTTP call from the next scripted canned reply and
    /// records the exact request the heartbeat produced.</summary>
    private sealed class ScriptedHandler(Queue<Canned> replies, List<Sent> sent) : HttpMessageHandler
    {
        public Canned? Last { get; private set; }
        public void Reset() => Last = null;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            byte[] body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            sent.Add(new Sent(request.Method.Method, request.RequestUri!.PathAndQuery,
                request.Content?.Headers.ContentType?.ToString() ?? "", Convert.ToHexString(body).ToLowerInvariant()));
            if (!replies.TryDequeue(out Canned? canned)) throw new HttpRequestException("no scripted reply");
            Last = canned;
            if (canned.Throw == "network") throw new HttpRequestException(canned.Detail);
            if (canned.Throw == "timeout") throw new TaskCanceledException(canned.Detail);
            var response = new HttpResponseMessage((HttpStatusCode)canned.Status!.Value)
            {
                Content = new StringContent(canned.Body ?? "", System.Text.Encoding.UTF8, "application/json"),
            };
            return response;
        }
    }

    private static readonly Regex Failed = new(@"^\[lobby\] heartbeat failed: .*$", RegexOptions.Multiline);
    private static readonly Regex BadBody = new(@"^\[lobby\] heartbeat: bad register response: .*$", RegexOptions.Multiline);
    private static readonly Regex BadDelete = new(@"^\[lobby\] deregister failed: .*$", RegexOptions.Multiline);

    private static LobbyGameParams Game(JsonNode? node)
    {
        if (node is null)
            return new(false, 0, true, true, false, false, false, false, false, false, false, false, -1, 1000);
        T Get<T>(string key, T fallback) => node[key] is { } v ? v.GetValue<T>() : fallback;
        return new LobbyGameParams(
            Get("allowDevelopments", true), Get("lives", 0x7fff), Get("scoresCount", true),
            Get("objectModelCreated", true), Get("inProgress", false), Get("goalConquest", true),
            Get("goalDeathmatch", false), Get("goalProsperity", false), Get("goalCountdown", false),
            Get("goalArtifacts", false), Get("goalFlags", false), Get("goalTerritory", false),
            Get("minRank", (short)-1), Get("maxRank", (short)1000),
            Get("allowFriendlyFire", false), Get("allowAlliedViz", false),
            Get("numPlayers", 0), Get("numNoatPlayers", 0), Get("teams", (short)0),
            Get("maxPlayersPerGame", 0), Get("minPlayersPerTeam", (short)0), Get("maxPlayersPerTeam", (short)0),
            Get("startTimeOffsetMs", 0u), Get("countdownStarted", false), Get("squadGame", false),
            Get("ejectPods", true), Get("invulnerableStations", false),
            Get("anySlotsAvailable", false), Get("guaranteedSlotsAvailable", false),
            node["squadIds"] is { } ids ? [.. ids.AsArray().Select(i => i!.GetValue<string>())] : null);
    }

    public static int Run(string scriptPath)
    {
        JsonNode root = Program.Parse(scriptPath);
        JsonNode cfg = root["config"]!;
        JsonNode payload = root["payload"]!;
        var clock = new MockClock { Now = DateTimeOffset.UnixEpoch.AddMilliseconds(root["startMs"]!.GetValue<double>()) };
        var sent = new List<Sent>();
        var canned = new Queue<Canned>();
        var handler = new ScriptedHandler(canned, sent);
        var http = new HttpClient(handler) { BaseAddress = new Uri(cfg["url"]!.GetValue<string>()) };

        var config = new LobbyConfig
        {
            Url = cfg["url"]!.GetValue<string>(),
            DisplayName = cfg["displayName"]!.GetValue<string>(),
            PublicAddress = cfg["publicAddress"]!.GetValue<string>(),
            HeartbeatIntervalSeconds = cfg["heartbeatIntervalSeconds"]!.GetValue<int>(),
            PublishPlayerNames = cfg["publishPlayerNames"]!.GetValue<bool>(),
            MinimumClientVersion = cfg["minimumClientVersion"]?.GetValue<string>(),
            Location = cfg["location"]!.GetValue<string>(),
        };
        int players = root["startPlayers"]?.GetValue<int>() ?? 0;
        long? dirty = root["startDirty"]?.GetValue<long>();
        // The dirty source is a construction-time option in production; a script
        // that never sets it must leave the heartbeat without one.
        bool hasDirty = root["startDirty"] is not null
            || root["actions"]!.AsArray().Any(action => action!["op"]!.GetValue<string>() == "setDirty");
        Func<long>? dirtySource = hasDirty ? () => dirty ?? 0L : null;
        LobbyGameParams? game = payload["game"] is { } g ? Game(g) : null;
        IReadOnlyList<LobbyMissionListing>? missions = payload["missions"] is { } m
            ? [.. m.AsArray().Select(x => new LobbyMissionListing(
                x!["cookie"]!.GetValue<uint>(), x["name"]!.GetValue<string>(),
                x["playerCount"]!.GetValue<int>(), Game(x["game"]), x["passwordRequired"]?.GetValue<bool>() ?? false))]
            : null;

        ConstructorInfo ctor = typeof(LobbyHeartbeat)
            .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(c => c.GetParameters().Length == 14 && c.GetParameters()[0].ParameterType == typeof(HttpClient));
        object heartbeat = ctor.Invoke([
            http, config, (Func<int>)(() => players),
            payload["missionName"]!.GetValue<string>(), payload["coreFile"]!.GetValue<string>(),
            payload["version"]!.GetValue<string>(), payload["port"]!.GetValue<int>(),
            clock, (Func<IReadOnlyList<string>>)(() => payload["players"] is { } p
                ? [.. p.AsArray().Select(x => x!.GetValue<string>())] : []),
            (Func<LobbyGameParams?>?)(() => game), dirtySource, null,
            cfg["minimumClientVersion"]?.GetValue<string>(), false,
        ]);
        typeof(LobbyHeartbeat).GetProperty("LiveMissions")!.SetValue(heartbeat, (Func<IReadOnlyList<LobbyMissionListing>>)(() => missions!));
        typeof(LobbyHeartbeat).GetProperty("MaxGames", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(heartbeat, payload["maxGames"]!.GetValue<int>());
        typeof(LobbyHeartbeat).GetProperty("UdpPort")!.SetValue(heartbeat, payload["udpPort"]?.GetValue<int>());
        typeof(LobbyHeartbeat).GetProperty("WebSocketUrl")!.SetValue(heartbeat, payload["webSocketUrl"]?.GetValue<string>());
        typeof(LobbyHeartbeat).GetProperty("AcceptsGuests")!.SetValue(heartbeat, payload["acceptsGuests"]!.GetValue<bool>());

        MethodInfo pump = typeof(LobbyHeartbeat).GetMethod("PumpAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var log = new StringWriter();
        TextWriter original = Console.Out;
        Console.SetOut(TextWriter.Synchronized(log));
        var rows = new List<Row>();
        int step = 0;
        try
        {
            foreach (JsonNode? node in root["actions"]!.AsArray())
            {
                JsonNode action = node!;
                string op = action["op"]!.GetValue<string>();
                sent.Clear();
                handler.Reset();
                log.GetStringBuilder().Clear();
                switch (op)
                {
                    case "respond":
                        canned.Enqueue(new Canned(action["status"]?.GetValue<int>(),
                            action["body"]?.GetValue<string>(), action["throw"]?.GetValue<string>(),
                            action["detail"]?.GetValue<string>() ?? ""));
                        break;
                    case "tick":
                        clock.Now = clock.Now.AddMilliseconds(action["advanceMs"]!.GetValue<double>());
                        ((Task)pump.Invoke(heartbeat, [action["periodic"]!.GetValue<bool>()])!).GetAwaiter().GetResult();
                        break;
                    case "setPlayers":
                        players = action["value"]!.GetValue<int>();
                        break;
                    case "setDirty":
                        dirty = action["value"]?.GetValue<long>();
                        break;
                    case "shutdown":
                        ((LobbyHeartbeat)heartbeat).Dispose();
                        break;
                    default: throw new InvalidDataException($"unknown op {op}");
                }
                Thread.Sleep(1);
                string text = log.ToString();
                string detail = handler.Last?.Detail ?? "";
                text = Failed.Replace(text, "[lobby] heartbeat failed: $detail");
                text = BadBody.Replace(text, "[lobby] heartbeat: bad register response: $detail");
                text = BadDelete.Replace(text, "[lobby] deregister failed: $detail");
                string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(line => detail.Length == 0 ? line : line.Replace(detail, "$detail")).ToArray();
                rows.Add(new Row(step++, op, [.. sent], Outcome(op, lines, sent, handler.Last), handler.Last?.Status, lines, Snapshot(heartbeat, clock, players, dirty, config)));
            }
        }
        finally
        {
            Console.SetOut(original);
            http.Dispose();
        }
        Console.WriteLine(Program.Print(rows));
        return 0;
    }

    private static State Snapshot(object heartbeat, MockClock clock, int players, long? dirty, LobbyConfig config)
    {
        string id = Program.Get<string?>(heartbeat, "_id") ?? "";
        string token = Program.Get<string?>(heartbeat, "_token") ?? "";
        int? published = Program.Get<int?>(heartbeat, "_publishedPlayerCount");
        DateTimeOffset? attempt = Program.Get<DateTimeOffset?>(heartbeat, "_lastAttempt");
        long? publishedDirty = Program.Get<long?>(heartbeat, "_publishedDirtyVersion");
        int interval = config.HeartbeatIntervalSeconds > 0 ? config.HeartbeatIntervalSeconds : 25;
        bool pending = dirty is { } version && version != publishedDirty;
        long? deadline = attempt is { } a
            ? a.ToUnixTimeMilliseconds() + (pending || token.Length == 0 || published != players ? 10_000 : Math.Max(10_000, interval * 1000L))
            : null;
        return new State(id, token, published, attempt?.ToUnixTimeMilliseconds(), publishedDirty, deadline);
    }

    private static string Outcome(string op, string[] lines, List<Sent> sent, Canned? used)
    {
        foreach (string line in lines)
        {
            if (line.Contains("heartbeat ok")) return "published";
            if (line.Contains("rejected (409)")) return "rejected-409";
            if (line.Contains("unexpected status")) return "unexpected-status";
            if (line.Contains("heartbeat: empty register response")) return "empty-response";
            if (line.Contains("heartbeat: bad register response")) return "bad-response";
            if (line.Contains("heartbeat failed")) return used?.Throw == "timeout" ? "timeout-error" : "network-error";
            if (line.Contains("deregister not answered")) return "delete-unanswered";
            if (line.Contains("deregister failed")) return "delete-error";
        }
        if (op == "shutdown") return sent.Count == 0 ? "delete-none" : "deleted";
        return "skipped";
    }
}
