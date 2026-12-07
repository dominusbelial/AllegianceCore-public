using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Allegiance.Core.Identity;
using Allegiance.Server;

namespace RsIdentityOracle;

/// <summary>
/// Scripted replay of the unchanged <see cref="LobbyHeartbeat"/> enrollment
/// half (EnrollAsync / DelayEnrollmentRetry / the credential file) on a mock
/// clock and a scripted HTTP handler, reached through the internal test-seam
/// constructor by reflection — the production source is never modified.
/// </summary>
internal static class EnrollOracle
{
    private sealed record Canned(int? Status, string? Body, string? Throw, string Detail);

    private sealed class MockClock : TimeProvider
    {
        public DateTimeOffset Now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class ScriptedHandler(Queue<Canned> replies, List<Program.Sent> sent) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            byte[] body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            sent.Add(new Program.Sent(request.Method.Method, request.RequestUri!.PathAndQuery,
                request.Content?.Headers.ContentType?.ToString() ?? "", Convert.ToHexString(body).ToLowerInvariant()));
            if (!replies.TryDequeue(out Canned? canned)) throw new HttpRequestException("no scripted reply");
            if (canned.Throw == "network") throw new HttpRequestException(canned.Detail);
            if (canned.Throw == "timeout") throw new TaskCanceledException(canned.Detail);
            return new HttpResponseMessage((HttpStatusCode)canned.Status!.Value)
            {
                Content = new StringContent(canned.Body ?? "", System.Text.Encoding.UTF8, "application/json"),
            };
        }
    }

    // The .NET-generated catch messages are normalised to $detail exactly like
    // the RS-H32 ClientOracle does for the heartbeat's own failures.
    private static readonly Regex Unavailable =
        new(@"enrollment unavailable: .*; enrollment retries", RegexOptions.Multiline);

    public static int Run(string scriptPath)
    {
        JsonNode root = Program.Parse(scriptPath);
        JsonNode cfg = root["config"]!;
        var clock = new MockClock { Now = Program.FromUnixMs(root["startMs"]!.GetValue<long>()) };
        var sent = new List<Program.Sent>();
        var canned = new Queue<Canned>();
        var handler = new ScriptedHandler(canned, sent);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1/") };
        string enrollmentFile = Program.Resolve(scriptPath, cfg["enrollmentFile"]!.GetValue<string>());
        var rows = new List<object>();
        int step = 0;
        object? heartbeat = null;
        try
        {
            foreach (JsonNode? node in root["actions"]!.AsArray())
            {
                JsonNode action = node!;
                string op = action["op"]!.GetValue<string>();
                sent.Clear();
                object row;
                switch (op)
                {
                    case "respond":
                        canned.Enqueue(new Canned(action["status"] is { } s ? s.GetValue<int>() : null,
                            action["body"]?.GetValue<string>(), action["throw"]?.GetValue<string>(),
                            action["detail"]?.GetValue<string>() ?? ""));
                        row = new { step, op, outcome = "queued" };
                        break;
                    case "construct":
                        heartbeat = Construct(http, cfg, clock, enrollmentFile);
                        row = new { step, op, outcome = "constructed" };
                        break;
                    case "reconstruct":
                        row = Reconstruct(step, http, cfg, clock, enrollmentFile);
                        break;
                    case "tick":
                        clock.Now = clock.Now.AddMilliseconds(action["advanceMs"]!.GetValue<long>());
                        // The heartbeat is constructed on first use when the
                        // script has no explicit `construct` op.
                        heartbeat ??= Construct(http, cfg, clock, enrollmentFile);
                        // A sentinel lastAttempt makes the C# `= null` on
                        // enrollment observable in the dump.
                        Program.Set(heartbeat, "_lastAttempt", Program.FromUnixMs(root["startMs"]!.GetValue<long>()));
                        row = Tick(step, action, heartbeat, clock, sent, enrollmentFile);
                        break;
                    case "writeFile":
                        File.WriteAllText(enrollmentFile, action["content"]!.GetValue<string>());
                        row = new { step, op, outcome = "written" };
                        break;
                    case "readFile":
                        row = new { step, op, file = ReadFileState(enrollmentFile) };
                        break;
                    default:
                        throw new InvalidDataException($"unknown op {op}");
                }
                rows.Add(row);
                step++;
            }
        }
        finally
        {
            if (heartbeat is IDisposable disposable) disposable.Dispose();
        }
        Console.WriteLine(Program.Print(rows));
        return 0;
    }

    private static object Construct(HttpClient client, JsonNode cfg, MockClock clock, string enrollmentFile)
    {
        var config = new Allegiance.Server.LobbyConfig
        {
            Url = "http://127.0.0.1/",
            DisplayName = cfg["displayName"]!.GetValue<string>(),
            EnrollmentFile = enrollmentFile,
        };
        ConstructorInfo ctor = typeof(LobbyHeartbeat)
            .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(c => c.GetParameters().Length == 14 && c.GetParameters()[0].ParameterType == typeof(HttpClient));
        return ctor.Invoke([
            client, config, (Func<int>)(() => 0), "m", "c", "1", 1, clock,
            null, null, null, null, null, false,
        ]);
    }

    private static object Reconstruct(int step, HttpClient client, JsonNode cfg, MockClock clock, string enrollmentFile)
    {
        try
        {
            var rebuilt = Construct(client, cfg, clock, enrollmentFile);
            var enrollment = Program.Get<ServerEnrollment?>(rebuilt, "_enrollment");
            return new
            {
                step,
                op = "reconstruct",
                outcome = enrollment is null ? "absent" : "loaded",
                enrollment = enrollment is null ? null : new { serverId = enrollment.ServerId, serverSecret = enrollment.ServerSecret },
                errorClass = (string?)null,
                errorMessage = (string?)null,
            };
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            var inner = e.InnerException;
            return new
            {
                step,
                op = "reconstruct",
                outcome = inner switch
                {
                    InvalidOperationException => "invalid-null",
                    System.Text.Json.JsonException => "bad-json",
                    _ => "error",
                },
                enrollment = (object?)null,
                errorClass = inner.GetType().Name,
                errorMessage = inner is InvalidOperationException ? inner.Message : "$detail",
            };
        }
    }

    private static object Tick(int step, JsonNode action, object heartbeat, MockClock clock, List<Program.Sent> sent, string enrollmentFile)
    {
        MethodInfo enroll = typeof(LobbyHeartbeat)
            .GetMethod("EnrollAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var log = new StringWriter();
        TextWriter original = Console.Out;
        Console.SetOut(TextWriter.Synchronized(log));
        try
        {
            ((Task)enroll.Invoke(heartbeat, [])!).GetAwaiter().GetResult();
        }
        finally
        {
            Console.SetOut(original);
        }
        Thread.Sleep(1);
        string text = Unavailable.Replace(log.ToString(), "enrollment unavailable: $detail; enrollment retries");
        string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var authorization = Program.Get<DeviceAuthorization?>(heartbeat, "_authorization");
        var enrollment = Program.Get<ServerEnrollment?>(heartbeat, "_enrollment");
        DateTimeOffset nextPoll = Program.Get<DateTimeOffset>(heartbeat, "_nextEnrollmentPoll");
        TimeSpan retry = Program.Get<TimeSpan>(heartbeat, "_enrollmentRetryDelay");
        DateTimeOffset? lastAttempt = Program.Get<DateTimeOffset?>(heartbeat, "_lastAttempt");
        return new
        {
            step,
            op = "tick",
            outcome = Outcome(lines, sent.Count),
            requests = sent.ToArray(),
            log = lines,
            state = new
            {
                authorization = authorization is null ? null : new
                {
                    deviceCode = authorization.DeviceCode,
                    userCode = authorization.UserCode,
                    verificationUri = authorization.VerificationUri,
                    expiresIn = authorization.ExpiresIn,
                    interval = authorization.Interval,
                },
                enrollment = enrollment is null ? null : new { serverId = enrollment.ServerId, serverSecret = enrollment.ServerSecret },
                nextPollMs = nextPoll == default ? (long?)null : Program.ToUnixMs(nextPoll),
                retryDelayMinutes = (long)retry.TotalMinutes,
                publishImmediately = lastAttempt is null,
            },
            file = ReadFileState(enrollmentFile),
        };
    }

    private static string Outcome(string[] lines, int requests)
    {
        foreach (string line in lines)
        {
            if (line.Contains("Approve server at")) return "started";
            if (line.Contains("Server enrolled")) return "enrolled";
            if (line.Contains("approval code expired")) return "expired";
            if (line.Contains("enrollment unavailable")) return "unavailable";
        }
        return requests == 0 ? "skipped" : "pending";
    }

    private sealed record FileState(bool Exists, string? Content, string? Mode);

    private static FileState ReadFileState(string enrollmentFile)
    {
        if (!File.Exists(enrollmentFile))
        {
            return new FileState(false, null, null);
        }
        // UnixFileMode is the only portable permission view; the dump uses the
        // owner bits (0600 is what both writers create). The proofs run on
        // Unix; Windows reports no mode.
        UnixFileMode? mode = OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(enrollmentFile);
        return new FileState(
            true,
            File.ReadAllText(enrollmentFile),
            mode is { } bits
                ? $"0{Convert.ToString((int)(bits & (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite)), 8)}"
                : null);
    }
}

/// <summary>
/// Scripted replay of the unchanged <see cref="RegisteredCallsignCache"/>
/// (PumpAsync) on a mock clock and a scripted HTTP handler.
/// </summary>
internal static class CallsignOracle
{
    private sealed record Canned(int? Status, string? Body, string? Throw, string Detail);

    private sealed class MockClock : TimeProvider
    {
        public DateTimeOffset Now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class ScriptedHandler(Queue<Canned> replies, List<Program.Sent> sent) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            byte[] body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            sent.Add(new Program.Sent(request.Method.Method, request.RequestUri!.PathAndQuery,
                request.Content?.Headers.ContentType?.ToString() ?? "", Convert.ToHexString(body).ToLowerInvariant()));
            if (!replies.TryDequeue(out Canned? canned)) throw new HttpRequestException("no scripted reply");
            if (canned.Throw == "network") throw new HttpRequestException(canned.Detail);
            if (canned.Throw == "timeout") throw new TaskCanceledException(canned.Detail);
            return new HttpResponseMessage((HttpStatusCode)canned.Status!.Value)
            {
                Content = new StringContent(canned.Body ?? "", System.Text.Encoding.UTF8, "application/json"),
            };
        }
    }

    private static readonly Regex FetchFailed =
        new(@"reserved-callsign fetch failed \(.*?\)", RegexOptions.Multiline);

    public static int Run(string scriptPath)
    {
        JsonNode root = Program.Parse(scriptPath);
        var clock = new MockClock { Now = Program.FromUnixMs(root["startMs"]!.GetValue<long>()) };
        var sent = new List<Program.Sent>();
        var canned = new Queue<Canned>();
        var handler = new ScriptedHandler(canned, sent);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1/") };
        ConstructorInfo ctor = typeof(RegisteredCallsignCache)
            .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(c => c.GetParameters().Length == 2 && c.GetParameters()[0].ParameterType == typeof(HttpClient));
        var cache = (RegisteredCallsignCache)ctor.Invoke([http, clock]);
        // Kill the production 1 s timer immediately: the scripted replay owns
        // every pump, and a stray timer tick would race the handler queue.
        var timer = (System.Threading.Timer?)typeof(RegisteredCallsignCache)
            .GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(cache);
        timer?.Dispose();
        try
        {
            var rows = new List<object>();
            int step = 0;
            foreach (JsonNode? node in root["actions"]!.AsArray())
            {
                JsonNode action = node!;
                string op = action["op"]!.GetValue<string>();
                sent.Clear();
                object row;
                switch (op)
                {
                    case "respond":
                        canned.Enqueue(new Canned(action["status"] is { } s ? s.GetValue<int>() : null,
                            action["body"]?.GetValue<string>(), action["throw"]?.GetValue<string>(),
                            action["detail"]?.GetValue<string>() ?? ""));
                        row = new { step, op, outcome = "queued" };
                        break;
                    case "tick":
                        clock.Now = clock.Now.AddMilliseconds(action["advanceMs"]!.GetValue<long>());
                        row = Tick(step, cache, clock, sent);
                        break;
                    case "contains":
                        bool contains = cache.Contains(action["name"]!.GetValue<string>());
                        row = new { step, op, name = action["name"]!.GetValue<string>(), contains };
                        break;
                    default:
                        throw new InvalidDataException($"unknown op {op}");
                }
                rows.Add(row);
                step++;
            }
            Console.WriteLine(Program.Print(rows));
            return 0;
        }
        finally
        {
            ((IDisposable)cache).Dispose();
        }
    }

    private static object Tick(int step, object cache, MockClock clock, List<Program.Sent> sent)
    {
        MethodInfo pump = typeof(RegisteredCallsignCache)
            .GetMethod("PumpAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var log = new StringWriter();
        TextWriter original = Console.Out;
        Console.SetOut(TextWriter.Synchronized(log));
        try
        {
            ((Task)pump.Invoke(cache, [])!).GetAwaiter().GetResult();
        }
        finally
        {
            Console.SetOut(original);
        }
        Thread.Sleep(1);
        string text = FetchFailed.Replace(log.ToString(), "reserved-callsign fetch failed ($detail)");
        string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var normalized = Program.Get<IReadOnlySet<string>>(cache, "_normalized");
        string[] snapshot = [.. normalized.OrderBy(n => n, StringComparer.Ordinal)];
        DateTimeOffset lastAttempt = Program.Get<DateTimeOffset>(cache, "_lastAttempt");
        return new
        {
            step,
            op = "tick",
            outcome = Outcome(lines, sent.Count),
            requests = sent.ToArray(),
            log = lines,
            snapshot,
            lastAttemptMs = lastAttempt == default ? (long?)null : Program.ToUnixMs(lastAttempt),
        };
    }

    private static string Outcome(string[] lines, int requests)
    {
        foreach (string line in lines)
        {
            if (line.Contains("cache refreshed")) return "refreshed";
            if (line.Contains("fetch status")) return "status-kept";
            if (line.Contains("fetch failed")) return "fetch-failed";
        }
        return requests == 0 ? "skipped" : "null-body";
    }
}
/// <summary>
/// The genuine-lobby proof driver (RS-H33 item 3): the production
/// <see cref="LobbyHeartbeat"/> enrollment half against the unchanged lobby
/// on loopback, with the real clock and a real HTTP client. Prints one JSON
/// line per phase; the harness approves the device grant with a seeded
/// session while this process polls.
/// </summary>
internal static class LiveEnroll
{
    public static int Run(string[] args)
    {
        // live-enroll <url> <displayName> <enrollFile> [timeoutSeconds]
        string url = args[1];
        string displayName = args[2];
        string enrollFile = args[3];
        double timeout = args.Length > 4 ? double.Parse(args[4]) : 60;
        var config = new Allegiance.Server.LobbyConfig
        {
            Url = url,
            DisplayName = displayName,
            EnrollmentFile = enrollFile,
        };
        using var http = new HttpClient { BaseAddress = new Uri(url.EndsWith('/') ? url : url + "/"), Timeout = TimeSpan.FromSeconds(5) };
        ConstructorInfo ctor = typeof(LobbyHeartbeat)
            .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(c => c.GetParameters().Length == 14 && c.GetParameters()[0].ParameterType == typeof(HttpClient));
        var heartbeat = ctor.Invoke([
            http, config, (Func<int>)(() => 0), "m", "c", "1", 1,
            null, null, null, null, null, null, false,
        ]);
        MethodInfo enroll = typeof(LobbyHeartbeat)
            .GetMethod("EnrollAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        bool started = false;
        var deadline = DateTime.UtcNow.AddSeconds(timeout);
        while (DateTime.UtcNow < deadline)
        {
            ((Task)enroll.Invoke(heartbeat, [])!).GetAwaiter().GetResult();
            var authorization = Program.Get<DeviceAuthorization?>(heartbeat, "_authorization");
            var enrollment = Program.Get<ServerEnrollment?>(heartbeat, "_enrollment");
            if (enrollment is not null)
            {
                Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
                {
                    phase = "enrolled",
                    serverId = enrollment.ServerId,
                }));
                return 0;
            }
            if (authorization is not null && !started)
            {
                started = true;
                Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
                {
                    phase = "started",
                    userCode = authorization.UserCode,
                }));
                Console.Out.Flush();
            }
            Thread.Sleep(500);
        }
        Console.Error.WriteLine("live enrollment timed out");
        return 1;
    }
}
