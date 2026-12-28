using System.Diagnostics;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>AP1E — the AI pilot flies the ship the player chose, and a turret bomber waits for its team mates.</summary>
public sealed class AP1EPlayerShipTests
{
    [Theory]
    [InlineData(2, 2, 3, 1, true)] [InlineData(1, 2, 3, 1, false)] [InlineData(2, 2, 2, 1, false)]
    [InlineData(0, 2, 0, 59, false)] [InlineData(0, 2, 0, 60, true)]
    public void It_goes_when_the_team_is_there_or_the_time_is_up(int gunners, int seats, int wing, double waited, bool goes) =>
        Assert.Equal(goes, BotManager.TeamReady(gunners, seats, wing, waited));

    [Fact]
    public void The_screen_counts_those_who_are_there_and_says_why_it_goes()
    {
        Assert.Equal("waiting for gunners 1/2, wing 3/3, 42 s", BotManager.WaitingText(1, 2, 5, 18.4));
        Assert.Equal("waiting for gunners 0/2, wing 0/3, 0 s", BotManager.WaitingText(0, 2, 0, 61));
        Assert.Equal("all aboard, launching", BotManager.LeavingText(2, 2, 4, true));
        Assert.Equal("launching with gunners 1/2, wing 2/3", BotManager.LeavingText(1, 2, 2, true));
        Assert.Equal("the base is under attack, launching", BotManager.LeavingText(1, 2, 3, false));
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void A_pod_and_an_empty_hull_are_no_choice()
    {
        Require.Artwork();
        var core = Catalog.RepresentativeCore();
        short pod = core.HullTypes.Values.First(h => Catalog.IsLifepodHull(h.HullId)).HullId, ship = core.HullTypes.Values.First(h => !Catalog.IsLifepodHull(h.HullId)).HullId;
        var gun = new ExpandedPartData(1, 1, 0, 0);
        var chosen = new BotManager.ChosenShip();
        Assert.False(chosen.Take(pod, [gun]));
        Assert.False(chosen.Take(ship, []));
        Assert.True(chosen.Take(ship, [gun]));
        Assert.False(chosen.Take(pod, [gun]));
        Assert.Equal(ship, chosen.HullId);
    }
}

/// <summary>The same against a real local server with nobody else in the battle.</summary>
[Collection("LiveNetwork")]
[Trait("Tier", "Live")]
public sealed class AP1EPlayerShipLiveTests(ITestOutputHelper output)
{
    [SkippableTheory]
    [InlineData("bomber", false)]    // bought, in the hangar: waits its minute, then leaves in it
    [InlineData("bomber", true)]     // handed over in a pod in the hangar: buys the same bomber again
    [InlineData("scout", false)]     // no turrets: goes at once
    public async Task It_launches_in_the_ship_the_player_chose(string kind, bool lost)
    {
        Require.Artwork();
        using var server = new Allegiance.Server.Server();
        server.Boot(new SkirmishOptions { Size = SkirmishSize.Small, TechMode = "unlocked", StartCountdownSeconds = 1 }.CreateConfig());
        using var stop = new CancellationTokenSource();
        var ticker = new Thread(() => { while (!stop.IsCancellationRequested) server.TickCadence(server.TickWork()); }) { IsBackground = true };
        ticker.Start();
        try { await Fly(server.BoundPort, kind, lost); }
        finally { stop.Cancel(); ticker.Join(5000); }
    }

    private async Task Fly(ushort port, string kind, bool lost)
    {
        using var session = new ConnectionSession();
        session.Connect(port, "ap1e-pilot");
        session.SendLogonRequest(new()
        {
            CharacterName = "ap1e-pilot", FedsrvVer = LogonRequest.MsgVer, ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL",
            MissionPassword = "pw", Time = 1, DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16], SteamID = 72702,
        });
        session.WaitForAck(10000);
        session.SendPositionReq(0);
        await Until(() => session.World.MyShipId is not null, 20, "seat");
        lock (session.Gate) session.SendPlayerReady(true, session.World.MyShipId!.Value);
        await Until(() => session.World.Mission?.Stage == MissionStageMessage.StageStarted, 60, "start of the battle");
        await Until(() => Shop() is not null, 20, "shop");

        var core = Catalog.RepresentativeCore();
        var role = kind == "bomber" ? Showcase.HullRole.Bomber : Showcase.HullRole.Scout;
        BotManager.LoadoutShop shop;
        lock (session.Gate) shop = Shop()!;
        var pick = BotManager.PickTechLoadout(shop, role, allowRoleFallback: false, preferTurretBomber: true)!;
        await Task.Delay(1000);
        session.ResetBuyLoadoutAcks();   // the battle's start gave a ship too
        Buy(pick.HullId, pick.Parts);
        await Until(() => session.BuyLoadoutAcks.Count > 0, 10, "purchase");
        var chosen = session.BuyLoadoutAcks[^1];
        output.WriteLine($"asked {pick.HullId}, got {chosen.HullId}, everything {chosen.FBoughtEverything}, money {shop.Budget}, price {pick.Price}");
        Assert.Equal(pick.HullId, chosen.HullId);

        using var pilot = new AiPilot(() => null);
        var lease = pilot.HandOver(session)!;
        if (lost)   // the pilot has learned the ship; then it is gone, as after a hit
        {
            await Task.Delay(1500);
            lease.Revoke();
            short other = core.HullTypes.Values.First(h => h.HullId != pick.HullId && TechLoadoutSelector.Legal(core, shop.Civ, shop.Techs, shop.DockType, h.HullId, [])).HullId;
            Buy(other, []);   // a bare hull, which is no choice
            await Until(() => session.World.Ships[session.World.MyShipId!.Value].HullId == other, 10, "the other hull");
            lease = pilot.HandOver(session)!;
        }
        var watch = Stopwatch.StartNew();
        short flown = -1;
        var said = new List<string>();
        IReadOnlyList<ExpandedPartData>? parts = null;
        while (watch.Elapsed.TotalSeconds < 90 && flown < 0)
        {
            lock (session.Gate)
                if (session.World.MyShipId is { } id && session.World.Ships.TryGetValue(id, out var ship) && ship.StationId < 0 && ship.Latest is not null)
                    (flown, parts) = (ship.HullId, ship.Loadout);
            if (said.LastOrDefault() != lease.Moment.Doing) said.Add(lease.Moment.Doing);
            await Task.Delay(40);
        }
        double after = watch.Elapsed.TotalSeconds;
        for (int i = 0; i < 25; i++) { if (said.LastOrDefault() != lease.Moment.Doing) said.Add(lease.Moment.Doing); await Task.Delay(40); }
        lease.Revoke();
        output.WriteLine($"{core.HullTypes[pick.HullId].Name}: flown {flown} after {after:F1} s");
        Assert.Equal(pick.HullId, flown);
        Assert.Equal(chosen.Parts.Where(p => p.MountId < 0x80).Select(p => p.PartId).Order(), parts!.Select(p => p.PartId).Order());
        output.WriteLine(string.Join(" | ", said));
        if (kind == "bomber")
        {
            Assert.InRange(after, 50, 75);
            Assert.True(said.Count(s => s.StartsWith("waiting for gunners 0/")) > 40, "the seconds run down on the screen");
            Assert.Contains(said, s => s.StartsWith("launching with gunners 0/"));
        }
        else Assert.InRange(after, 0, 30);

        BotManager.LoadoutShop? Shop() => session.World is { MySideId: { } side, MyShipId: { } ship } ? BotManager.CurrentLoadoutShop(session, side, ship) : null;
        void Buy(short hull, IReadOnlyList<ExpandedPartData> fit) { lock (session.Gate) { session.SendBuyLoadout(hull, fLaunch: false, fit); } }
        async Task Until(Func<bool> done, double seconds, string what)
        {
            for (var wait = Stopwatch.StartNew(); ; await Task.Delay(50))
            {
                lock (session.Gate) if (done()) return;
                if (wait.Elapsed.TotalSeconds > seconds) throw new TimeoutException(what);
            }
        }
    }
}
