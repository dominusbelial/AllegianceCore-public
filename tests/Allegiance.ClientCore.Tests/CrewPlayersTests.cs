using System.Diagnostics;
using System.Text.Json;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>Bots man the turrets of a person's ship (<c>BotManager.TryCrewPlayer</c>): the person buys a turret ship, stays docked for a
/// moment and launches with a crew.</summary>
[Collection("LiveNetwork")]
public sealed class CrewPlayersTests(ITestOutputHelper output)
{
    private const short GaTaraan = 3;

    private static TechLoadoutSelector.Selection TurretShip(StaticCore core) =>
        TechLoadoutSelector.SelectAtLocal(core, GaTaraan, Showcase.HullRole.Heavy, core.ComputeRequiredTechUnion(), null)!;

    [SkippableFact, Trait("Requires", "Artwork")]
    public void Only_a_free_mount_with_a_weapon_is_a_seat()
    {
        Require.Artwork();
        var core = Catalog.RepresentativeCore();
        var ship = TurretShip(core);
        var hull = core.HullTypes[ship.HullId];
        short[] armed = [.. ship.Parts.Where(p => p.Amount > 0 && p.MountId >= hull.MaxFixedWeapons && p.MountId < hull.MaxWeapons
            && core.PartTypes[p.PartId].Type is DataPartTypeIGC.Weapon).Select(p => p.MountId).Distinct()];
        Assert.NotEmpty(armed);
        Assert.Equal(armed.Length, GunnerPolicy.OpenArmedSeats(core, hull, ship.Parts, new HashSet<short>()));
        Assert.Equal(armed.Length - 1, GunnerPolicy.OpenArmedSeats(core, hull, ship.Parts, new HashSet<short> { armed[0] }));
        Assert.Equal(0, GunnerPolicy.OpenArmedSeats(core, hull, ship.Parts.Where(p => !armed.Contains(p.MountId)), new HashSet<short>()));
        Assert.Equal(0, GunnerPolicy.OpenArmedSeats(core, hull, null, new HashSet<short>()));
    }

    [Fact]
    public void Off_ends_it_and_the_default_crews_people_only()
    {
        Assert.Equal((false, true), With(null));
        Assert.Equal((true, true), With("on"));
        Assert.Equal((false, false), With("off"));

        static (bool, bool) With(string? value) => Gunners(value, () => (GunnerPolicy.Effective.Enable, GunnerPolicy.Effective.CrewPlayers));
    }

    [SkippableTheory, Trait("Tier", "Live")]
    [InlineData(null, true)]
    [InlineData("off", false)]
    public void Docked_bots_man_a_persons_turrets_and_fly_along(string? setting, bool crew)
    {
        Require.Artwork();
        Gunners(setting, () => { Run(crew).GetAwaiter().GetResult(); return 0; });
    }

    /// <summary>Nobody is shot down here: the pilots are out and come home only because they are called.</summary>
    [SkippableFact, Trait("Tier", "Live")]
    public void Pilots_in_flight_come_home_for_a_persons_empty_turrets()
    {
        Require.Artwork();
        Gunners(null, () => { Run(crew: true, shootDown: false).GetAwaiter().GetResult(); return 0; });
    }

    private volatile object? _person;   // a boxed ship id

    private void ShootBotsDown(Allegiance.Server.Server server)
    {
        if (_person is not short person) return;
        foreach (var live in server.Ships)
            if (live.Ship is { SideId: 0, StationId: null, ParentShip: null, Dead: false } bot && bot.Id != person)
                bot.ReceiveDamage(0, 1_000_000, server.SimNow, bot.Position, Vector3.Zero, null);
    }

    private async Task Run(bool crew, bool shootDown = true)
    {
        using var server = new Allegiance.Server.Server();
        server.Boot(new SkirmishOptions { Size = SkirmishSize.Small, TechMode = "unlocked", StartCountdownSeconds = 1, PlayerCiv = GaTaraan, EnemyCiv = 18 }.CreateConfig());
        using var stop = new CancellationTokenSource();
        var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { ShootBotsDown(server); server.TickCadence(server.TickWork()); } }) { IsBackground = true };
        ticker.Start();
        try { await Fly(server.BoundPort, crew, shootDown); }
        finally { stop.Cancel(); ticker.Join(5000); }
    }

    private async Task Fly(ushort port, bool crew, bool shootDown)
    {
        using var session = new ConnectionSession();
        session.Connect(port, "crew-player");
        session.SendLogonRequest(new()
        {
            CharacterName = "crew-player", FedsrvVer = LogonRequest.MsgVer, ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL",
            MissionPassword = "pw", Time = 1, DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16], SteamID = 72755,
        });
        session.WaitForAck(10000);
        session.SendPositionReq(0);
        await Until(() => session.World.MyShipId is not null, 20, "seat");
        short me = session.World.MyShipId!.Value;
        lock (session.Gate) session.SendPlayerReady(true, me);
        await Until(() => session.World.Mission?.Stage == MissionStageMessage.StageStarted, 60, "start of the battle");
        await Until(() => session.World.Ships.TryGetValue(me, out var s) && s.StationId >= 0, 20, "hangar");

        var core = Catalog.RepresentativeCore();
        var ship = TurretShip(core);
        using var bots = new BotManager("127.0.0.1", port);
        for (int i = 0; i < 4; i++)
        {
            var args = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>("""{"hull":"Gat Fighter","side":0,"behavior":"combat"}""")!;
            var fighter = TechLoadoutSelector.SelectAtLocal(core, GaTaraan, Showcase.HullRole.Fighter, core.ComputeRequiredTechUnion(), null)!;
            args["hull"] = JsonSerializer.SerializeToElement(core.HullTypes[fighter.HullId].Name);
            var result = McpTools.Handle("spawn_bot", args, bots);
            Assert.False(result.IsError ?? false, JsonSerializer.Serialize(result));
        }

        if (!shootDown)
            await Until(() => session.World.Ships.Values.Count(s => s.SideId == 0 && s.ShipId != me && s is { StationId: < 0, SectorId: >= 0 }) >= 4, 60, "all pilots out");
        session.SendBuyLoadout(ship.HullId, fLaunch: false, parts: ship.Parts);
        await Until(() => session.World.Ships[me] is { StationId: >= 0 } s && s.HullId == ship.HullId, 20, "the turret ship");
        if (shootDown) _person = me;   // from here on every bot in flight is shot down, so it comes back to the hangar, as in a battle

        var watch = Stopwatch.StartNew();
        while (Crew() == 0 && watch.Elapsed.TotalSeconds < (crew ? 90 : 20)) await Task.Delay(50);
        output.WriteLine($"{core.HullTypes[ship.HullId].Name}: {Crew()} gunner(s) after {watch.Elapsed.TotalSeconds:F1} s");
        if (!crew) { Assert.Equal(0, Crew()); return; }
        Assert.True(Crew() > 0, "nobody manned the person's turret");
        await Task.Delay(4000);
        _person = null;
        int docked = Crew();

        // What the hangar's Launch button sends.
        session.SendBuyLoadout(ship.HullId, fLaunch: true, parts: ship.Parts);
        await Until(() => session.World.Ships[me] is { StationId: < 0, Latest: not null }, 20, "launch");
        await Task.Delay(3000);
        output.WriteLine($"{docked} gunner(s) in the hangar, {Crew()} in flight");
        Assert.Equal(docked, Crew());

        int Crew() { lock (session.Gate) return session.World.Ships.Values.Count(s => s.ParentId == me && s.State == ShipStatusMessage.StateTurret); }

        async Task Until(Func<bool> done, double seconds, string what)
        {
            for (var wait = Stopwatch.StartNew(); ; await Task.Delay(50))
            {
                lock (session.Gate) if (done()) return;
                if (wait.Elapsed.TotalSeconds > seconds) throw new TimeoutException(what);
            }
        }
    }

    private static T Gunners<T>(string? value, Func<T> run)
    {
        var before = Environment.GetEnvironmentVariable("ALLEGIANCE_GUNNERS");
        Environment.SetEnvironmentVariable("ALLEGIANCE_GUNNERS", value);
        GunnerPolicy.ResetCache();
        try { return run(); }
        finally { Environment.SetEnvironmentVariable("ALLEGIANCE_GUNNERS", before); GunnerPolicy.ResetCache(); }
    }
}
