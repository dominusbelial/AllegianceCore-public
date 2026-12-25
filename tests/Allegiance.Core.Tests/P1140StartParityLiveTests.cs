using System.Reflection;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Srv = global::Allegiance.Server.Server;
using Cfg = global::Allegiance.Server.ServerConfig;
using Gm = global::Allegiance.Server.GameConfig;
using FltBot = global::Allegiance.Bot.Bot;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1140 — game-start parity slices over the real ready-up countdown:
///   C-01 — players seated BEFORE the countdown get the native start reset
///          (fsmission.cpp:2004-2023): wallets zeroed (SetMoney(0)) and every
///          non-leader pointed at the team leader for autodonate, leader
///          included-no-one — the join-time P197 hook never runs for them;
///   C-03 — docked drones stay docked until the mission is STAGE_STARTED
///          (clusterIGC.cpp:101-140's bStarted gate), then auto-launch.
/// Both fail on the pre-fix code.
/// </summary>
[Collection("LiveNetwork")]
public sealed class P1140StartParityLiveTests
{
    private static readonly string ArtRoot = TestArtRoot.Value;

    private static Cfg Config() => new()
    {
        ArtPath = ArtRoot,
        StaticCore = "PCore001.igc",
        Port = 0,
        UpdatesPerSecond = 20,
        Games =
        [
            new Gm { Name = "P1140 Start", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] },
        ],
    };

    private static LogonRequest Request(string name) => new()
    {
        CharacterName = name, ZoneTicket = [0x01, 0x02, 0x03, 0x04],
        CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
        FedsrvVer = LogonRequest.MsgVer, Time = 942u, DwCookie = uint.MaxValue,
        CrcFileList = -1, SteamAuthTicket = new byte[16],
        SteamAuthTicketLength = 0, SteamID = 9420000000000000000ul, DrmHash = "p1140start",
    };

    private static int PumpUntil(Srv server, Func<bool> done, int max)
    {
        int n = 0;
        while (!done() && n < max) { server.TickSim(); n++; Thread.Sleep(1); }
        return n;
    }

    private static short Seat(Srv server, FltBot bot, string name)
    {
        bot.Connect(server.BoundPort, name);
        bot.SendLogonRequest(Request(name));
        int seat = PumpUntil(server, () => bot.ShipAssignment is not null, 4000);
        Assert.True(seat < 4000, $"{name} did not seat");
        return bot.ShipAssignment!.Ship.ShipId;
    }

    private static Srv.LiveShip Live(Srv server, short shipId) =>
        server.Ships.First(s => s.Ship.Id == shipId);

    private static void StopPayday(Srv server)
    {
        var prop = typeof(Mission).GetProperty("NextPaydayTime", BindingFlags.Instance | BindingFlags.NonPublic)
                   ?? throw new InvalidOperationException("Mission.NextPaydayTime property not found");
        foreach (var m in server.Missions)
            prop.SetValue(m, double.MaxValue);
    }

    // ── C-01 — start wallet zeroing + donate-to-leader for pre-seated players ──

    /// <summary>⭐ P1140 C-01 — two players seated on the SAME side before the
    /// countdown, then the real ready-up start. Native's StartCountdown
    /// (fsmission.cpp:2004-2023) runs over every seated ship at game start:
    /// the leader's own autodonate target is cleared, every wallet is zeroed
    /// (<c>pfsShip-&gt;SetMoney(0)</c>, :2015) and every non-leader is pointed
    /// at the leader (<c>SetAutoDonate(pfsLeader, 0, false)</c>, :2022-2023) —
    /// the immediate DoPayday (:2278) then pays out through those relationships.
    /// The port only wired the join-time hook (gated on Started/Starting), so
    /// pre-countdown players kept their money and never donated. Red on old
    /// code: B keeps its 500, donates to nobody, and collects its own payday
    /// share.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Pre_countdown_players_are_zeroed_and_donate_to_the_leader_at_start()
    {
        Require.Artwork();
        using var server = new Srv();
        server.Boot(Config());
        var mission = server.Missions[0];
        StopPayday(server);

        using var botA = new FltBot();
        using var botB = new FltBot();
        short aId = Seat(server, botA, "p1140_a");
        short bId = Seat(server, botB, "p1140_b");
        Assert.Equal(MissionStage.NotStarted, mission.Stage);   // still the pre-game hold

        short sideA = Live(server, aId).Ship.SideId!.Value;
        short sideB = Live(server, bId).Ship.SideId!.Value;
        if (sideA != sideB)
        {
            // Seat B on A's side BEFORE the countdown — the join-time P197
            // auto-donate hook is gated on Started/Starting, so it never fires
            // for this move (that is exactly the gap under test).
            Assert.True(server.TryJoinSide(Live(server, bId).Ship, sideA));
            PumpUntil(server, () => Live(server, bId).Ship.SideId == sideA, 200);
        }
        Assert.Equal(sideA, Live(server, bId).Ship.SideId);

        // A's side leader is A (first seated); give B money the start must clear.
        var side = mission.Sides.First(s => s.Id == sideA);
        Assert.Equal(aId, side.LeaderShipId);
        Live(server, bId).Wallet.Money = 500;

        // Both ready → the real auto-start countdown runs to Started.
        botA.SendPlayerReady(true, aId);
        botB.SendPlayerReady(true, bId);
        int started = PumpUntil(server, () => mission.Stage == MissionStage.Started, 4000);
        Assert.True(started < 4000, $"mission must reach Started via the countdown; stage={mission.Stage}");

        // The commander relationship: B donates to A; A (the leader) donates to nobody.
        Assert.Same(Live(server, aId).Ship, Live(server, bId).Wallet.AutoDonateTarget);
        Assert.Null(Live(server, aId).Wallet.AutoDonateTarget);

        // SetMoney(0) at start: B's arriving 500 is gone; the immediate payday
        // (seed split over the side's 2 players) lands entirely in the leader's
        // wallet through the donate relationship — A holds both shares, B holds
        // nothing. (NativeStartingMoney = 16000, missionigc.cpp:2752 — the same
        // literal StartingMoneyStationIncomeLiveTests pins.)
        long seed = (long)(16000 * (1.0f + side.Civilization.BonusMoney));
        int delta = (int)(seed / 2);
        Assert.Equal(0, Live(server, bId).Wallet.Money);              // old code: 500 + its own share
        Assert.Equal(2 * delta, Live(server, aId).Wallet.Money);      // old code: one share only

        Console.WriteLine($"P1140-C01: side {sideA} start — leader {aId} holds {Live(server, aId).Wallet.Money} (2×{delta}), mate {bId} zeroed and donating to the leader");
    }

    /// <summary>Under testUnlock ("Everything unlocked" in Skirmish) a pilot who sat down before the start keeps the
    /// granted money. The reset used to take it, so the big ships were offered and every purchase was refused.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Everything_unlocked_keeps_its_money_when_the_match_starts()
    {
        Require.Artwork();
        const int money = 1_000_000;
        var config = Config();
        config.LiveSettings = new() { TestUnlock = new() { Enabled = true, AllTech = true, Money = money } };
        using var server = new Srv();
        server.Boot(config);
        var mission = server.Missions[0];
        StopPayday(server);
        using var bot = new FltBot();
        short id = Seat(server, bot, "unlock_early");
        Assert.Equal(MissionStage.NotStarted, mission.Stage);
        bot.SendPlayerReady(true, id);
        Assert.True(PumpUntil(server, () => mission.Stage == MissionStage.Started, 4000) < 4000, $"stage={mission.Stage}");
        Assert.True(Live(server, id).Wallet.Money >= money, $"wallet={Live(server, id).Wallet.Money}");
    }

    // ── C-03 — docked drones stay docked until Started ─────────────────────

    /// <summary>⭐ P1140 C-03 — native's docked-drone auto-launch lives inside
    /// CclusterIGC::Update's bStarted block (clusterIGC.cpp:101-140): before
    /// STAGE_STARTED, docked drones stay docked however long they sit. The port's
    /// auto-launch pass ran at every stage (and UndockShipState clears StationId
    /// regardless of ChangeStation's STAGE_STARTED gate), launching drones during
    /// the pre-game hold. Red on old code (the NPC undocks while Starting).</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Docked_npc_stays_docked_until_the_mission_is_started()
    {
        Require.Artwork();
        using var server = new Srv();
        server.ShipSpawner = (_, m, id) =>
        {
            var sector = m.Sectors[0];
            var friendly = sector.Stations.Where(st => st.SideId >= 0).ToList();
            var station = friendly.Count > 0
                ? friendly[0]
                : m.Sectors.SelectMany(s => s.Stations).First(st => st.SideId >= 0);
            var hull = m.Core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmFighter) && !h.HasCapability(DataHullTypeIGC.HabmLifepod));
            var ship = new Ship(id, hull, new Vector3(600f, 600f, 600f), Vector3.Zero, Orientation.Identity)
            { SideId = station.SideId };
            m.PlaceShip(ship, sector);
            return (ship, sector);
        };
        server.SpawnInitialMinersAtBoot = false;
        server.Boot(Config());
        var mission = server.Missions[0];
        // The pre-game hold: Starting, NOT Started (the auto-start machinery is
        // idle — no countdown deadline is armed).
        mission.Stage = MissionStage.Starting;

        var sector = mission.Sectors.First(s => s.Stations.Any(st => st.SideId >= 0));
        var station = sector.Stations.First(st => st.SideId >= 0);
        var npcSide = station.SideId;
        var npc = server.SpawnNpcShip(mission, sector, npcSide, new Vector3(446f, 608f, 451f));
        npc.StationId = station.StationId;
        npc.LastDockTime = server.SimNow - 30;   // far past the 10 s native minimum

        // Well past the cooldown while the mission is NOT Started: stays docked
        // (the cooldown is already elapsed — 30 s > the 10 s minimum — so even
        // one tick is enough for the old code to fire). Pump REAL sim time.
        double t0 = server.SimNow;
        PumpUntil(server, () => server.SimNow > t0 + 2, 200);
        Assert.True(server.SimNow > t0 + 1, "the pump must advance sim time");
        Assert.NotNull(npc.StationId);           // old code: undocked during Starting

        // The real start: the same pass now launches it (clusterIGC.cpp:103-104).
        mission.Stage = MissionStage.Started;
        int launched = PumpUntil(server, () => npc.StationId is null, 400);
        Assert.True(launched < 400, "the drone must auto-launch once the mission is Started");
        Console.WriteLine($"P1140-C03: docked NPC {npc.Id} held through the Starting hold, auto-launched at Started");
    }
}
