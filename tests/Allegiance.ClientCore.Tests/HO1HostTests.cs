using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Server;
using Allegiance.SinglePlayer;

namespace Allegiance.ClientCore.Tests;

/// <summary>HO1 — hosting without a pilot on this computer: options, the remembered choices, <c>--serve</c> and what it says.</summary>
public sealed class HO1HostTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ho1-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);
    private string Write(string name, string text) { string path = Path.Combine(_dir, name); File.WriteAllText(path, text); return path; }

    [Fact]
    public void A_host_without_a_pilot_fills_both_sides_and_keeps_every_other_rule()
    {
        var setup = new HostSetup();
        setup.StepCommander();
        Assert.Equal(SkirmishCommander.You, setup.Create().Commander);
        Assert.False(setup.Create().StartAsSpectator);
        var only = setup.Create(hostOnly: true);
        Assert.True(only is { HostOnly: true, HostLan: true, HostInternet: false, StartAsSpectator: true, Commander: SkirmishCommander.AI });
        var (a, b) = (setup.Create().CreateConfig(), only.CreateConfig());
        Assert.Equal(JsonSerializer.Serialize(a), JsonSerializer.Serialize(b));   // the server cannot tell
        Assert.Throws<ArgumentException>(() => (only with { Commander = SkirmishCommander.You }).CreateConfig());
        Assert.Throws<ArgumentException>(() => new SkirmishOptions { HostOnly = true }.CreateConfig());
        Assert.Throws<ArgumentException>(() => (only with { ResearchSpeed = 2 }).CreateConfig());
    }

    [Fact]
    public void A_larger_game_gives_its_own_bots_more_places_and_a_guests_address_none()
    {
        foreach (var size in SkirmishOptions.HostSizes)
        {
            var o = new SkirmishOptions { HostLan = true, HostOnly = true, Size = size };
            var transport = o.CreateConfig().Transport!;
            Assert.Equal(64, transport.MaxConnectionsPerIp);
            Assert.True(transport.MaxConnectionsLoopback >= o.TeamSize * 2 + 10);
            Assert.True(transport.MaxConnections >= transport.MaxConnectionsLoopback + 30);
        }
        Assert.Null(new SkirmishOptions().CreateConfig().Transport!.MaxConnectionsLoopback);
        var before = (TcpTransport.MaxConnectionsPerIp, TcpTransport.MaxConnectionsLoopback);
        try
        {
            (TcpTransport.MaxConnectionsPerIp, TcpTransport.MaxConnectionsLoopback) = (64, 150);
            Assert.Equal((150, 64), (TcpTransport.MaxConnectionsFrom(IPAddress.Loopback), TcpTransport.MaxConnectionsFrom(IPAddress.Parse("192.0.2.7"))));
        }
        finally { (TcpTransport.MaxConnectionsPerIp, TcpTransport.MaxConnectionsLoopback) = before; }
    }

    [Fact]
    public void A_small_computer_is_warned_and_not_forbidden()
    {
        Assert.All(SkirmishOptions.HostSizes, size => Assert.Null(HostAdvice.For(size, new(4, 8))));
        Assert.Contains("processors", HostAdvice.For(SkirmishSize.Epic, new(2, 8)));
        Assert.Contains("memory", HostAdvice.For(SkirmishSize.Large, new(4, 2)));
        Assert.Null(HostAdvice.For(SkirmishSize.Medium, new(2, 2)));
    }

    [Fact]
    public void The_last_choices_come_back_without_the_password()
    {
        var setup = new HostSetup { Internet = true, StopAfterMatch = true };
        foreach (char c in "secret") setup.Type(HostField.Password, c);
        setup.Set(HostField.Name, "Friday"); setup.Set(HostField.Port, "17073");
        setup.StepSize(1); setup.StepDifficulty(1); setup.StepRace(true, 1);
        string json = JsonSerializer.Serialize(setup.Remember());
        Assert.DoesNotContain("secret", json);
        var next = new HostSetup();
        next.Apply(JsonSerializer.Deserialize<HostPrefs>(json)!);
        Assert.Equal(setup.Remember(), next.Remember());
        Assert.Equal("", next.Options.Password);
        // A file somebody edited breaks nothing.
        next.Apply(new HostPrefs(GameName: "", Port: 1, Size: SkirmishSize.Grand, PlayerCiv: 999));
        Assert.Equal((SkirmishSize.Small, "17073"), (next.Options.Size, next.PortText));
        next.Internet = false; next.Create();
    }

    [Theory, InlineData(false), InlineData(true)]
    public void One_match_only_reaches_the_server_in_both_ways_to_host(bool hostOnly)
    {
        var setup = new HostSetup();
        var next = setup.Create(hostOnly).CreateConfig().LiveSettings!.AutoNextMatch;
        Assert.Equal((true, false), (next.Enabled, next.SingleMatch));
        setup.StopAfterMatch = true;
        next = setup.Create(hostOnly).CreateConfig().LiveSettings!.AutoNextMatch;
        Assert.Equal((false, true), (next.Enabled, next.SingleMatch));
    }

    [Fact]
    public void The_internet_needs_a_lobby_somebody_named()
    {
        var setup = new HostSetup { Internet = true };
        Assert.Contains("needs a lobby", Assert.Throws<ArgumentException>(() => setup.Create()).Message);
        setup.UseLobby("https://lobby.example");
        Assert.True(setup.Create().HostInternet);
        setup.Internet = false;
        Assert.Equal(("", false), (setup.Create().InternetLobbyUrl, setup.Create().HostInternet));
    }

    [Fact]
    public void Serve_reads_switches_and_a_file_and_the_switches_win()
    {
        string password = Write("password.txt", "word\r\nsecond line\n");
        string file = Write("serve.json", """{ "name": "From file", "size": "medium", "enemyRace": "iron-coalition", "port": 17100, "internet": false, /* a remark */ "after-match": "stop", "passwordFile": "password.txt", }""");
        Assert.Equal("word", ServeCommand.Parse(["--serve-config", file]).Setup.Options.Password);   // beside the file that names it
        var command = ServeCommand.Parse(["--serve", "--serve-config", file, "--name=Mine", "--race", "gataraan", "--password-file", password]);
        var o = command.Setup.Create(hostOnly: true);
        Assert.Equal(("Mine", SkirmishSize.Medium, 17100, "word"), (o.GameName, o.Size, o.HostPort, o.Password));
        Assert.Equal(("Ga'Taraan", "Iron Coalition"), (HostSetup.RaceName(o.PlayerCiv), HostSetup.RaceName(o.EnemyCiv)));
        Assert.True(command.Setup.StopAfterMatch);
        Assert.True(ServeCommand.Wanted([$"--serve-config={file}"]));
        Assert.False(ServeCommand.Wanted(["--server", "127.0.0.1"]));
    }

    [Theory]
    [InlineData("--size", "huge")] [InlineData("--size", "3")] [InlineData("--port", "80")] [InlineData("--difficulty", "7")] [InlineData("--race", "martians")]
    [InlineData("--after-match", "later")] [InlineData("--speed", "2")] [InlineData("--serve-config", "/no/such/file")] [InlineData("--password-file", "/no/such/file")]
    [InlineData("--lobby", "https://lobby.example")] [InlineData("medium")] [InlineData("--name")]
    public async Task A_wrong_option_is_one_sentence_and_code_2(params string[] args)
    {
        var (output, errors) = (Console.Out, Console.Error);
        var said = new StringWriter();
        try { Console.SetError(said); Assert.Equal(ServeCommand.WrongArguments, await ServeCommand.RunAsync(["--serve", .. args])); }
        finally { Console.SetOut(output); Console.SetError(errors); }
        Assert.Single(said.ToString().Trim().Split('\n'));
    }

    [Fact]
    public void A_wrong_password_is_never_repeated()
        => Assert.DoesNotContain("0123456789abcdefg", Assert.Throws<ArgumentException>(() => ServeCommand.Parse(["--serve", "--password", "0123456789abcdefg"]).Setup.Create(true)).Message);

    [Fact]
    public async Task Missing_artwork_has_its_own_code()
    {
        var game = HostedGame.Start(new HostSetup().Create(hostOnly: true), artwork: _dir);
        var e = await Assert.ThrowsAsync<HostArtworkException>(() => game.Completion.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(ServeCommand.NoArtwork, ServeCommand.ExitCode(e));
        Assert.Equal(HostPhase.Ended, game.Status.Phase);
    }

    [Fact]
    public void The_lines_say_what_changed_once()
    {
        var teller = new HostTeller(new HostSetup().Create(hostOnly: true), 0);
        HostStatus Now(HostedMatch? match, HostedResult? last = null) => new(HostPhase.Running, ["192.0.2.7:6073"], match, last, null, null, null);
        HostedMatch Match(MissionStage stage, params HostedPerson[] people) => new(stage, 60, 12, people, 1);
        Assert.Empty(teller.Tell(new(HostPhase.Starting, [], null, null, null, null, null)));
        Assert.Contains("192.0.2.7:6073", string.Join("\n", teller.Tell(Now(Match(MissionStage.NotStarted)))));
        Assert.Equal(["Ann joined (1 person, 12 bots).", "Match 1 has started."], teller.Tell(Now(Match(MissionStage.Started, new HostedPerson("Ann", null)))));
        Assert.Empty(teller.Tell(Now(Match(MissionStage.Started, new HostedPerson("Ann", "Alpha")))));
        Assert.Equal(["Ann left (0 people, 12 bots).", "Match 1 ended after 10:00: Alpha won."], teller.Tell(Now(Match(MissionStage.Over), new(1, "Alpha", 600))));
        Assert.Equal(["Match 2 has started."], teller.Tell(Now(Match(MissionStage.Started), new(1, "Alpha", 600))));
    }

    [Fact]
    public async Task A_lobby_that_does_not_answer_or_refuses_is_said_in_plain_words()
    {
        int free; using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); free = ((IPEndPoint)probe.LocalEndpoint).Port; }
        var silent = await Assert.ThrowsAsync<HostLobbyException>(() => InternetHostPublisher.CheckLobbyAsync($"http://127.0.0.1:{free}"));
        Assert.Contains("does not answer", silent.Message);
        using var refusing = new HttpClient(new Answer(HttpStatusCode.NotFound, "")) { BaseAddress = new("http://127.0.0.1") };
        await Assert.ThrowsAsync<HostLobbyException>(() => InternetHostPublisher.CheckLobbyAsync("http://127.0.0.1", default, refusing));
        using var closed = new HttpClient(new Answer(HttpStatusCode.OK, """{"playerHostedGames":false}""")) { BaseAddress = new("http://127.0.0.1") };
        Assert.Contains("takes no games", (await Assert.ThrowsAsync<HostLobbyException>(() => InternetHostPublisher.CheckLobbyAsync("http://127.0.0.1", default, closed))).Message);
        using var page = new HttpClient(new Answer(HttpStatusCode.OK, "<html>")) { BaseAddress = new("http://127.0.0.1") };
        await Assert.ThrowsAsync<HostLobbyException>(() => InternetHostPublisher.CheckLobbyAsync("http://127.0.0.1", default, page));
    }

    private sealed class Answer(HttpStatusCode code, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(code) { RequestMessage = request, Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
    }
}
