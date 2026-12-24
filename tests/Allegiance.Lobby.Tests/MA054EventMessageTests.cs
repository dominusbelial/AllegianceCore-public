using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Allegiance.Lobby.Events;
using Allegiance.Lobby.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Allegiance.Lobby.Tests;

/// <summary>MA-054 — the chat message about events, against a receiver on loopback
/// only. Every run also searches all log output for the address.</summary>
public sealed class MA054EventMessageTests
{
    private const string Key = "s3cretWebhookKey";
    private const string OperatorId = "00000000000000000000000000000001";
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(20);
    private static readonly EventMessageTiming Quick = new(TimeSpan.FromSeconds(5), [TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(60)]);

    [Fact]
    public async Task Publish_and_cancel_send_one_message_each_and_edit_sends_none()
    {
        using var receiver = new Receiver();
        using var lobby = new Lobby(receiver.Url);
        string id = await lobby.Publish("Season @everyone <!channel>", "2099-11-05", "21:00 +02:00");
        await lobby.Edit(id, "Season closer");
        Assert.Equal(HttpStatusCode.OK, await lobby.Cancel(id));
        Assert.Equal(HttpStatusCode.NotFound, await lobby.Cancel(id));
        // Messages keep their order, so this one arriving proves nothing else is on its way.
        await lobby.Publish("Last", "2099-11-06", "19:00");
        await receiver.Received(3);

        var published = receiver.Body(0);
        Assert.Equal(["content", "name", "start", "status", "text", "url"], published.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal("published", published.GetProperty("status").GetString());
        Assert.Equal("Season @everyone <!channel>", published.GetProperty("name").GetString());
        Assert.Equal("2099-11-05T19:00:00Z", published.GetProperty("start").GetString());
        string link = $"https://lobby.example/events.html#event-{id}";
        Assert.Equal(link, published.GetProperty("url").GetString());
        string text = published.GetProperty("text").GetString()!;
        Assert.Equal($"New event: Season @\u200beveryone ‹!channel› — 2099-11-05 19:00 UTC — {link}", text);
        Assert.Equal(text, published.GetProperty("content").GetString());

        var cancelled = receiver.Body(1);
        Assert.Equal("cancelled", cancelled.GetProperty("status").GetString());
        Assert.Equal("Event cancelled: Season closer — 2099-11-05 19:00 UTC", cancelled.GetProperty("text").GetString());
        Assert.Equal("Last", receiver.Body(2).GetProperty("name").GetString());
        // Nothing the operator typed elsewhere, and no account, leaves the lobby.
        Assert.DoesNotContain(receiver.Requests, r => r.Contains("private words") || r.Contains("signup.example") || r.Contains("Operator")
            || r.Contains(OperatorId) || r.Contains("traceparent", StringComparison.OrdinalIgnoreCase));
        lobby.AssertAddressNotLogged(receiver.Port);
    }

    [Fact]
    public async Task Restart_sends_nothing_again_and_removing_an_old_event_is_no_cancellation()
    {
        using var receiver = new Receiver();
        string dir;
        string id, old;
        using (var lobby = new Lobby(receiver.Url))
        {
            dir = lobby.Directory;
            id = await lobby.Publish("Kept", "2099-01-01", "19:00");
            old = await lobby.Publish("Old", "2001-01-01", "19:00");
            await receiver.Received(2);
            lobby.AssertAddressNotLogged(receiver.Port);
        }
        using (var lobby = new Lobby(receiver.Url, directory: dir))
        {
            Assert.Equal(HttpStatusCode.OK, await lobby.Cancel(old));
            Assert.Equal(HttpStatusCode.OK, await lobby.Cancel(id));
            await receiver.Received(3);
            await lobby.Publish("After", "2099-01-02", "19:00");
            await receiver.Received(4);
            Assert.Equal(["Kept", "Old", "Kept", "After"], Enumerable.Range(0, 4).Select(i => receiver.Body(i).GetProperty("name").GetString()));
            Assert.Equal("cancelled", receiver.Body(2).GetProperty("status").GetString());
            lobby.AssertAddressNotLogged(receiver.Port);
        }
    }

    [Fact]
    public async Task A_receiver_that_hangs_does_not_delay_publishing()
    {
        using var off = new Lobby("");
        using var receiver = new Receiver(answer: null);
        using var on = new Lobby(receiver.Url, Quick with { PerTry = TimeSpan.FromSeconds(1) });
        await off.Publish("Warm up", "2099-01-01", "19:00");
        await on.Publish("Warm up", "2099-01-01", "19:00");
        await receiver.Received(1); // from here on a try is always hanging
        var without = await Median(off);
        var with = await Median(on);
        // The first try alone takes 1 s; a request that waited for it could not be this quick.
        Assert.True(with < without + TimeSpan.FromMilliseconds(500), $"with {with.TotalMilliseconds} ms, without {without.TotalMilliseconds} ms");

        await on.Log.Contains("not sent after 3 tries: no answer in time");
        on.AssertAddressNotLogged(receiver.Port);

        static async Task<TimeSpan> Median(Lobby lobby)
        {
            var times = new List<TimeSpan>();
            for (int i = 0; i < 5; i++)
            {
                var watch = Stopwatch.StartNew();
                await lobby.Publish("Timed", "2099-01-01", "19:00");
                times.Add(watch.Elapsed);
            }
            return times.Order().ElementAt(2);
        }
    }

    [Theory]
    [InlineData("500 Internal Server Error", "it answered 500")]
    [InlineData("307 Temporary Redirect", "it answered with a redirect (307), which is not followed")]
    public async Task A_refusal_is_tried_three_times_and_logged_once(string answer, string reason)
    {
        using var other = new Receiver();
        using var receiver = new Receiver($"HTTP/1.1 {answer}\r\nLocation: {other.Url}\r\nContent-Length: 5\r\n\r\nwrong");
        using var lobby = new Lobby(receiver.Url);
        await lobby.Publish("Refused", "2099-01-01", "19:00");
        await lobby.Log.Contains("not sent after 3 tries: " + reason);
        Assert.Equal(3, receiver.Requests.Count);
        Assert.Empty(other.Requests);
        Assert.Single(lobby.Log.Lines, l => l.Contains("not sent"));
        lobby.AssertAddressNotLogged(receiver.Port);
        lobby.AssertAddressNotLogged(other.Port);
    }

    [Fact]
    public async Task A_dead_address_fails_quietly()
    {
        int port;
        using (var gone = new Receiver()) port = gone.Port;
        using var lobby = new Lobby($"http://127.0.0.1:{port}/hook/{Key}");
        await lobby.Publish("Nobody there", "2099-01-01", "19:00");
        await lobby.Log.Contains("not sent after 3 tries: no connection");
        lobby.AssertAddressNotLogged(port);
    }

    [Theory]
    [InlineData("not an address " + Key)]
    [InlineData("http://chat.example/hook/" + Key)]
    [InlineData("ftp://chat.example/hook/" + Key)]
    [InlineData("https://user:" + Key + "@chat.example/hook")]
    public async Task An_unusable_address_turns_messages_off_and_the_lobby_still_works(string url)
    {
        using var lobby = new Lobby(url);
        await lobby.Publish("Still works", "2099-01-01", "19:00");
        await lobby.Log.Contains("Event messages are off.");
        lobby.AssertAddressNotLogged(null);
        Assert.DoesNotContain(lobby.Log.Lines, l => l.Contains("chat.example"));
    }

    [Fact]
    public async Task A_private_address_is_refused_unless_allowed()
    {
        using var receiver = new Receiver();
        // https to a literal and to a name that resolves to loopback; plain http needs the permission too.
        foreach (string host in new[] { "127.0.0.1", "localhost" })
        {
            using var lobby = new Lobby($"https://{host}:{receiver.Port}/hook/{Key}", allowPrivate: false);
            await lobby.Publish("Private", "2099-01-01", "19:00");
            await lobby.Log.Contains("not sent after 3 tries: its address is private or link-local");
            lobby.AssertAddressNotLogged(receiver.Port);
        }
        using (var lobby = new Lobby(receiver.Url, allowPrivate: false))
        {
            await lobby.Publish("Plain", "2099-01-01", "19:00");
            await lobby.Log.Contains("Event messages are off.");
            lobby.AssertAddressNotLogged(receiver.Port);
        }
        Assert.Equal(0, receiver.Connections);
    }

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("172.32.0.1", true)]
    [InlineData("2606:4700::1111", true)]
    [InlineData("64:ff9b::808:808", true)]
    [InlineData("0.0.0.0", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("127.9.9.9", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("ff02::1", false)]
    [InlineData("64:ff9b::a00:1", false)]
    [InlineData("2002:a00:1::", false)]
    public void Only_public_addresses_pass_without_permission(string address, bool expected)
        => Assert.Equal(expected, EventMessageSender.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("2026-11-05", "19:00", "2026-11-05T19:00:00Z", "2026-11-05 19:00 UTC")]
    [InlineData("2026-11-05", "19:00 UTC", "2026-11-05T19:00:00Z", "2026-11-05 19:00 UTC")]
    [InlineData("2026-11-05", "01:30 +0200", "2026-11-04T23:30:00Z", "2026-11-04 23:30 UTC")]
    [InlineData("2026-11-05", "20:00 CET", null, "2026-11-05 20:00 CET")]
    [InlineData("2026-11-05", "25:00", null, "2026-11-05 25:00")]
    [InlineData("2026-11-05", "", null, "2026-11-05")]
    [InlineData("Friday", "evening\nlate", null, "Friday evening late")]
    public void Start_is_utc_or_the_operators_own_words(string date, string time, string? start, string shown)
    {
        var message = EventMessage.Cancelled(new("1", date, time, "Cup", "", "", [], 0), "https://lobby.example");
        Assert.Equal(start, message.Start);
        Assert.Equal($"Event cancelled: Cup — {shown}", message.Text);
    }

    [Fact]
    public void The_shipped_limits_are_five_seconds_and_three_tries_with_growing_pauses()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), EventMessageTiming.Default.PerTry);
        Assert.Equal(2, EventMessageTiming.Default.Pauses.Count);
        Assert.True(EventMessageTiming.Default.Pauses[0] < EventMessageTiming.Default.Pauses[1]);
        Assert.Equal("", new EventMessageSettings().Url);
    }

    /// <summary>Program.cs itself: the setting's name, the binding and the hosted service.</summary>
    [Fact]
    public async Task The_unchanged_lobby_reads_the_setting_and_sends()
    {
        using var receiver = new Receiver();
        using var app = new ConfiguredApp(new()
        {
            ["Lobby:EventMessage:Url"] = receiver.Url,
            ["Lobby:EventMessage:AllowPrivateAddresses"] = "true",
            ["Lobby:Identity:OperatorAccountIds:0"] = OperatorId,
        });
        await Lobby.Post(app, "Configured");
        await receiver.Received(1);
        Assert.Equal("Configured", receiver.Body(0).GetProperty("name").GetString());
        app.Log.AssertClean(receiver.Port);
    }

    private sealed class ConfiguredApp(Dictionary<string, string?> values) : WebApplicationFactory<Program>
    {
        public LogCapture Log { get; } = new();
        protected override IHost CreateHost(IHostBuilder builder)
        {
            string dir = NewDirectory();
            values["Lobby:Identity:ConnectionString"] = "Data Source=" + Path.Combine(dir, "accounts.db");
            values["Lobby:Identity:SigningKeyFile"] = Path.Combine(dir, "key.pem");
            values["Lobby:Identity:PublicKeyFile"] = Path.Combine(dir, "public.pem");
            builder.ConfigureHostConfiguration(c => c.AddInMemoryCollection(values));
            builder.ConfigureLogging(Log.Attach);
            return base.CreateHost(builder);
        }
    }

    private static string NewDirectory() =>
        Path.Combine(System.IO.Directory.GetCurrentDirectory(), ".scratch", "ma054-" + Guid.NewGuid().ToString("N"));

    /// <summary>The shared test host plus the sender, an operator session and a log capture.</summary>
    private sealed class Lobby : IDisposable
    {
        private readonly LobbyTestApp _shared = new();
        private readonly WebApplicationFactory<Program> _app;
        private readonly HttpClient _http;
        public string Directory { get; }
        public LogCapture Log { get; } = new();

        public Lobby(string url, EventMessageTiming? timing = null, bool allowPrivate = true, string? directory = null)
        {
            Directory = directory ?? NewDirectory();
            _shared.IdentityConfiguration = new IdentitySettings
            {
                PublicUrl = "https://lobby.example",
                ConnectionString = "Data Source=" + Path.Combine(Directory, "accounts.db"),
                SigningKeyFile = Path.Combine(Directory, "key.pem"),
                PublicKeyFile = Path.Combine(Directory, "public.pem"),
                OperatorAccountIds = [OperatorId],
            };
            _app = _shared.WithWebHostBuilder(b => b.ConfigureLogging(Log.Attach).ConfigureServices(services =>
            {
                services.AddSingleton(new EventMessageSettings { Url = url, AllowPrivateAddresses = allowPrivate });
                services.AddSingleton(timing ?? Quick);
                services.AddHostedService(sp => sp.GetRequiredService<EventMessageSender>());
            }));
            _http = Operator(_app);
        }

        private static HttpClient Operator(WebApplicationFactory<Program> app)
        {
            var http = app.CreateClient();
            var accounts = app.Services.GetRequiredService<IdentityStore>();
            if (accounts.Account(OperatorId) is null) accounts.CreateAccount("Operator", OperatorId);
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accounts.Session(OperatorId));
            return http;
        }

        private static async Task PostEvent(HttpClient http, string name, string date, string time)
        {
            using var r = await http.PostAsJsonAsync("/api/events",
                new EventContracts.CreateEventRequest(date, time, name, "private words", "https://signup.example/a", []));
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        }

        public static async Task Post(WebApplicationFactory<Program> app, string name)
        {
            using var http = Operator(app);
            await PostEvent(http, name, "2099-01-01", "19:00");
        }

        public async Task<string> Publish(string name, string date, string time)
        {
            await PostEvent(_http, name, date, time);
            return _app.Services.GetRequiredService<EventStore>().List().Last(e => e.Name == name).Id;
        }

        public async Task Edit(string id, string name)
        {
            using var r = await _http.PutAsJsonAsync("/api/events/" + id,
                new EventContracts.UpdateEventRequest("2099-11-05", "19:00", name, "", "", []));
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        }

        public async Task<HttpStatusCode> Cancel(string id)
        {
            using var r = await _http.DeleteAsync("/api/events/" + id);
            return r.StatusCode;
        }

        public void AssertAddressNotLogged(int? port) => Log.AssertClean(port);

        public void Dispose() { _http.Dispose(); _app.Dispose(); _shared.Dispose(); }
    }

    /// <summary>Everything any category logs, from Trace up, with exceptions and values.</summary>
    private sealed class LogCapture : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<string> _lines = new();
        public IReadOnlyCollection<string> Lines => _lines;

        public void Attach(ILoggingBuilder logging)
        {
            logging.SetMinimumLevel(LogLevel.Trace).AddFilter<LogCapture>(null, LogLevel.Trace);
            logging.AddProvider(this);
        }
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull { _lines.Enqueue("scope " + state); return null; }
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> format)
        {
            string values = state is IEnumerable<KeyValuePair<string, object?>> pairs ? string.Join(' ', pairs) : "";
            _lines.Enqueue($"{level} {format(state, e)} {values} {e}");
        }
        public void Dispose() { }

        public async Task Contains(string text)
        {
            var watch = Stopwatch.StartNew();
            while (!_lines.Any(l => l.Contains(text)))
            {
                Assert.True(watch.Elapsed < Soon, $"no log line with '{text}'");
                await Task.Delay(10);
            }
        }

        public void AssertClean(int? port)
        {
            Assert.NotEmpty(_lines);
            Assert.DoesNotContain(_lines, l => l.Contains(Key, StringComparison.OrdinalIgnoreCase) || l.Contains("/hook")
                || port is not null && l.Contains(":" + port));
        }
    }

    /// <summary>A one-request-per-connection HTTP receiver on loopback. A <c>null</c>
    /// answer reads the request and then hangs.</summary>
    private sealed class Receiver : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly string? _answer;
        private readonly ConcurrentQueue<string> _requests = new();
        private int _connections;

        public Receiver(string? answer = "HTTP/1.1 204 No Content\r\n\r\n")
        {
            _answer = answer;
            _listener.Start();
            _ = AcceptAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public string Url => $"http://127.0.0.1:{Port}/hook/{Key}";
        public int Connections => Volatile.Read(ref _connections);
        public IReadOnlyCollection<string> Requests => _requests;
        public JsonElement Body(int i) => JsonDocument.Parse(_requests.ElementAt(i).Split("\r\n\r\n", 2)[1]).RootElement;

        public async Task Received(int count)
        {
            var watch = Stopwatch.StartNew();
            while (_requests.Count < count)
            {
                Assert.True(watch.Elapsed < Soon, $"{_requests.Count} of {count} messages arrived");
                await Task.Delay(10);
            }
            Assert.Equal(count, _requests.Count);
        }

        private async Task AcceptAsync()
        {
            try
            {
                while (true) _ = ServeAsync(await _listener.AcceptTcpClientAsync(_stop.Token));
            }
            catch (Exception) when (_stop.IsCancellationRequested) { }
        }

        private async Task ServeAsync(TcpClient client)
        {
            Interlocked.Increment(ref _connections);
            using (client)
                try
                {
                    var stream = client.GetStream();
                    using var data = new MemoryStream();
                    var buffer = new byte[4096];
                    while (true)
                    {
                        int n = await stream.ReadAsync(buffer, _stop.Token);
                        if (n == 0) return;
                        data.Write(buffer, 0, n);
                        string text = Encoding.UTF8.GetString(data.ToArray());
                        int end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                        if (end < 0) continue;
                        string length = text[..end].Split("\r\n").Single(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
                        if (Encoding.UTF8.GetByteCount(text[(end + 4)..]) < int.Parse(length.Split(':')[1])) continue;
                        _requests.Enqueue(text);
                        break;
                    }
                    if (_answer is null) await Task.Delay(Timeout.Infinite, _stop.Token);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(_answer!), _stop.Token);
                }
                catch (Exception e) when (e is IOException or OperationCanceledException or SocketException) { }
        }

        public void Dispose() { _stop.Cancel(); _listener.Stop(); }
    }
}
