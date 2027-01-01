using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Wire;
using Reject = Allegiance.ClientCore.MonoGame.QuickPlayChoice.Reject;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA007 — the choice rules, every failure sentence and the screen geometry.</summary>
public sealed class MA007QuickPlayTests
{
    internal static GameParams Settings(bool running = true, int capacity = 200, bool slots = true) => new(
        true, 0x7fff, true, true, running, true, false, false, false, false, false, false, -1, 1000,
        MaxPlayersPerGame: capacity, AnySlotsAvailable: slots, GuaranteedSlotsAvailable: slots);

    internal static ServerListing Listing(string id, int players = 0, int port = 6073) => new(
        id, id, "127.0.0.1", port, players, 200, id, "PCore001.igc", "1.0.0",
        DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, Game: Settings(), AcceptsGuests: true);

    private static QuickPlayChoice.Result Choose(params ServerListing[] rows) => QuickPlayChoice.Choose(rows, "2.0.0", signedIn: false);

    private static ServerListing Bad(string why) => why switch
    {
        "no address" => Listing("bad") with { Address = " " },
        "no port" => Listing("bad") with { Port = 0 },
        "port too large" => Listing("bad") with { Port = 70000 },
        "no settings" => Listing("bad") with { Game = null },
        "unknown capacity" => Listing("bad") with { Game = Settings(capacity: 0) },
        "not running" => Listing("bad") with { Game = Settings(running: false) },
        "password" => Listing("bad") with { PasswordRequired = true },
        "server full" => Listing("bad") with { PlayerCount = 200 },
        "game full" => Listing("bad", players: 8) with { Game = Settings(capacity: 8) },
        "teams closed" => Listing("bad") with { Game = Settings(slots: false) },
        "newer client" => Listing("bad") with { MinClientVersion = "2.0.1" },
        "no access" => Listing("bad") with { AcceptsGuests = false },
        "sign in" => Listing("bad") with { AcceptsGuests = false, Verified = true, IdentityServerId = "issuer" },
        _ => throw new ArgumentOutOfRangeException(nameof(why)),
    };

    [Theory]
    [InlineData("no address", Reject.Unusable)]
    [InlineData("no port", Reject.Unusable)]
    [InlineData("port too large", Reject.Unusable)]
    [InlineData("no settings", Reject.Unusable)]
    [InlineData("unknown capacity", Reject.Unusable)]
    [InlineData("not running", Reject.NotRunning)]
    [InlineData("password", Reject.Password)]
    [InlineData("server full", Reject.Full)]
    [InlineData("game full", Reject.Full)]
    [InlineData("teams closed", Reject.Full)]
    [InlineData("newer client", Reject.NeedsUpdate)]
    [InlineData("no access", Reject.NoAccess)]
    [InlineData("sign in", Reject.NeedsSignIn)]
    public void A_game_that_cannot_be_joined_is_never_chosen(string why, Reject expected)
    {
        // Even when it would win on people, the good empty game after it is taken.
        var bad = Bad(why);
        if (bad.PlayerCount == 0) bad = bad with { PlayerCount = 3 };
        Assert.Equal(new QuickPlayChoice.Result(null, expected), Choose(bad));
        Assert.Equal("good", Choose(bad, Listing("good")).Server!.Id);
        Assert.Equal(Reject.None, Choose(bad, Listing("good")).Why);
    }

    [Fact]
    public void An_empty_directory_and_the_closest_reason_are_reported()
    {
        Assert.Equal(new QuickPlayChoice.Result(null, Reject.NoServers), Choose());
        Assert.Equal(Reject.Full, Choose(Bad("server full"), Bad("password"), Bad("not running")).Why);
        Assert.Equal(Reject.NeedsSignIn, Choose(Bad("sign in"), Bad("newer client"), Bad("no address")).Why);
    }

    [Fact]
    public void Account_state_decides_between_guest_and_verified_servers()
    {
        var accountOnly = Bad("sign in");
        Assert.Equal("bad", QuickPlayChoice.Choose([accountOnly], "2.0.0", signedIn: true).Server!.Id);
        // Signing in cannot open a server the lobby has not verified.
        Assert.Equal(Reject.NoAccess, QuickPlayChoice.Choose([Bad("no access")], "2.0.0", signedIn: true).Why);
        Assert.Equal(Reject.NoAccess, QuickPlayChoice.Choose([accountOnly with { IdentityServerId = "" }], "2.0.0", signedIn: true).Why);
        Assert.Equal("open", QuickPlayChoice.Choose([Listing("open")], "2.0.0", signedIn: true).Server!.Id);
    }

    [Fact]
    public void People_come_before_delay_and_delay_before_directory_order()
    {
        var delays = new Dictionary<string, int> { ["empty-near"] = 1, ["far"] = 90, ["near"] = 20, ["near-twin"] = 20 };
        int? Delay(ServerListing s) => delays.TryGetValue(s.Id, out int ms) ? ms : null;
        string Pick(params ServerListing[] rows) => QuickPlayChoice.Choose(rows, "2.0.0", false, Delay).Server!.Id;
        Assert.Equal("far", Pick(Listing("empty-near"), Listing("far", 1)));
        Assert.Equal("near", Pick(Listing("far", 9), Listing("near", 1)));       // one person is enough; the count is no rank
        Assert.Equal("far", Pick(Listing("unknown", 9), Listing("far", 1)));     // a known delay beats an unknown one
        Assert.Equal("near", Pick(Listing("near", 1), Listing("near-twin", 1))); // ties keep directory order
        Assert.Equal("near-twin", Pick(Listing("near-twin", 1), Listing("near", 1)));
        Assert.Equal("first", Pick(Listing("first", 1), Listing("second", 5)));  // both unknown
        Assert.Equal("first", Pick(Listing("first"), Listing("second")));        // both empty
    }

    [Fact]
    public void One_open_game_is_found_on_a_server_that_also_hosts_closed_ones()
    {
        var server = Listing("server", 5) with
        {
            PasswordRequired = true,   // "one of my games is private"; the games' own flags decide
            Missions = [new(1, "private", 3, Settings(), PasswordRequired: true), new(2, "waiting", 0, Settings(running: false)),
                new(3, "empty", 0, Settings()), new(4, "open", 2, Settings())],
        };
        var choice = Choose(server);
        Assert.Equal((4u, "open"), (choice.Server!.MissionCookie, choice.Server.Name));
        Assert.Equal(Reject.Full, Choose(server with { PlayerCount = 200 }).Why);
    }

    [Fact]
    public void The_lobby_wire_carries_guest_admission_and_an_old_lobby_means_no()
    {
        Assert.True(JsonSerializer.Deserialize<ServerListing>("""{"id":"a","acceptsGuests":true}""", ServerListing.JsonOptions)!.AcceptsGuests);
        Assert.False(JsonSerializer.Deserialize<ServerListing>("""{"id":"a"}""", ServerListing.JsonOptions)!.AcceptsGuests);
    }

    public static TheoryData<string> Sentences()
    {
        var all = new TheoryData<string>();
        foreach (var why in Enum.GetValues<Reject>()) if (why != Reject.None) all.Add(QuickPlayText.NothingToJoin(why));
        foreach (var reason in Enum.GetValues<DelPositionReqReason>()) all.Add(QuickPlayText.Refused(reason));
        foreach (var reason in Enum.GetValues<QuitSideReason>()) all.Add(QuickPlayText.Departed(reason, null));
        Exception[] errors = [new HttpRequestException("x"), new HttpRequestException("x", null, HttpStatusCode.ServiceUnavailable),
            new TaskCanceledException(), new TimeoutException(), new JsonException(), new InvalidDataException(), new SocketException(10061),
            new IOException("x"), new InvalidOperationException("callsign already in use"), new InvalidOperationException(""),
            new InvalidOperationException("your client is older than this server's minimum — update")];
        foreach (var error in errors) { all.Add(QuickPlayText.Directory(error)); all.Add(QuickPlayText.Join(error, "Alpha")); }
        foreach (string text in new[] { QuickPlayText.Lost, QuickPlayText.NoAnswer, QuickPlayText.StartTimeout,
            QuickPlaySteps.NoAffordableShip, QuickPlaySteps.PurchaseRefused }) { all.Add(text); all.Add(QuickPlayText.HangarNotice(text)); }
        return all;
    }

    [Theory]
    [MemberData(nameof(Sentences))]
    public void Every_failure_is_readable_text(string sentence)
    {
        Assert.Matches(@"^[A-Z].{8,}[.!?]$", sentence);
        Assert.DoesNotContain("Exception", sentence);
        Assert.DoesNotContain("DPR_", sentence);
    }

    [Fact]
    public void Failure_text_names_the_cause()
    {
        Assert.Equal("No servers are online right now.", QuickPlayText.NothingToJoin(Reject.NoServers));
        Assert.Equal("No match is running right now.", QuickPlayText.NothingToJoin(Reject.NotRunning));
        Assert.Contains("password", QuickPlayText.NothingToJoin(Reject.Password));
        Assert.Contains("full", QuickPlayText.NothingToJoin(Reject.Full));
        Assert.Contains("newer version", QuickPlayText.NothingToJoin(Reject.NeedsUpdate));
        Assert.Contains("F2", QuickPlayText.NothingToJoin(Reject.NeedsSignIn));
        Assert.Contains("503", QuickPlayText.Directory(new HttpRequestException("x", null, HttpStatusCode.ServiceUnavailable)));
        Assert.Equal("The lobby could not be reached.", QuickPlayText.Directory(new HttpRequestException("x")));
        Assert.Equal("Alpha could not be reached.", QuickPlayText.Join(new SocketException(10061), "Alpha"));
        Assert.Equal("Alpha did not answer in time.", QuickPlayText.Join(new TimeoutException(), "Alpha"));
        Assert.Contains("already in use", QuickPlayText.Join(new InvalidOperationException("callsign already in use"), "Alpha"));
        Assert.Contains("Update the game", QuickPlayText.Join(new InvalidOperationException("client version 1 is too old"), "Alpha"));
        Assert.Equal("Both teams are full.", QuickPlayText.Refused(DelPositionReqReason.TeamFull));
        Assert.Equal("Closing for repairs", QuickPlayText.Departed(QuitSideReason.ServerShutdown, "Closing for repairs"));
    }

    [Fact]
    public void A_lost_connection_ends_the_flow_without_a_retry_or_a_hangar()
    {
        var flow = new QuickPlayFlow();
        flow.Joined(); flow.RosterReady(); flow.Disconnected("gone");
        Assert.Equal((QuickPlayFlow.Step.Failed, "gone"), (flow.Current, flow.Reason));
        flow.Disconnected("again");
        Assert.Equal("gone", flow.Reason);
    }

    [Theory]
    [InlineData(800, 480)]
    [InlineData(800, 600)]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    public void The_entry_and_the_rows_fit_beside_the_unmoved_native_column(int w, int h)
    {
        var entries = IntroScreenModel.Entries(lanHosting: true, lanDiscovery: true);
        Assert.Equal(IntroScreenModel.MainLabels.Length, entries.Length);   // no row was added
        var layout = IntroLayout.Compute(w, h, entries.Length);
        var entry = QuickPlayScreenModel.Entry(w, h, entries)!.Value;
        Assert.All(layout.Rows, row => Assert.True(entry.X > row.Right));
        Assert.True(entry.Right <= w && entry.Width >= 90);
        Assert.Equal(layout.Rows[1].Y, entry.Y);   // level with Play Online
        foreach (var (count, message) in new[] { (1, 24f), (3, 72f) })
        {
            var rows = QuickPlayScreenModel.Rows(w, h, count, message);
            Assert.True(rows[0].Y >= QuickPlayScreenModel.MessageY(h) + message);
            Assert.True(rows[^1].Bottom < h - 40);
        }
    }

    [Fact]
    public void A_window_with_no_room_beside_the_column_has_no_entry()
        => Assert.Null(QuickPlayScreenModel.Entry(400, 480, IntroScreenModel.Entries(true, true)));

    [Fact]
    public void A_page_published_for_one_server_looks_at_no_other()
    {
        ServerListing big = Listing("big", players: 9) with { Name = "Perpetual 20v20" }, own = Listing("own") with { Name = "Ga'Taraan vs Gigacorp" };
        Assert.Equal("own", Choose([.. QuickPlayChoice.Only([big, own], "ga'taraan vs")]).Server!.Id);
        Assert.Empty(QuickPlayChoice.Only([big], "Ga'Taraan vs"));   // not open: say so instead of joining another
        Assert.Equal(2, QuickPlayChoice.Only([big, own], "").Count);
        // The lobby lists no address for a server nobody approved: the page brings its own, and it also beats a listed one.
        const string route = "wss://play.example/game-next";
        Assert.Equal(route, QuickPlayChoice.Only([own], "Gigacorp", route)[0].WebSocketUrl);
        Assert.Equal(route, QuickPlayChoice.Only([own with { WebSocketUrl = "wss://other.example/game" }], "Gigacorp", route)[0].WebSocketUrl);
    }

    [Fact]
    public void Visitors_of_a_page_get_different_names_until_they_choose_one()
    {
        string first = QuickPlayChoice.VisitorName("pilot");
        Assert.Matches("^Pilot-[0-9]{5}$", first);
        Assert.True(Enumerable.Range(0, 20).Select(_ => QuickPlayChoice.VisitorName(first)).Distinct().Count() > 10);
        Assert.Equal("Pilot-Ace", QuickPlayChoice.VisitorName("Pilot-Ace"));
        Assert.Equal("Raptor", QuickPlayChoice.VisitorName("Raptor"));
    }
}
