using System.Collections;
using System.Reflection;
using System.Text.Json;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Tools.McpSpawner;
using Srv = Allegiance.Server.Server;

/// <summary>BB2 — how often a client has to fall back on native's fixed axes because it does not know the object. The
/// real server and real bots over loopback, as in p1133-deathmatch. Every bot has its own connection and here its own
/// world, as a player's client does, so each one is an observer.</summary>
static class MatchCount
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static object? Field(object of, string name) => of.GetType().GetField(name, Any)!.GetValue(of);

    public static void Run(int seconds, int perSide, bool economy)
    {
        Environment.SetEnvironmentVariable("ALLEGIANCE_BOT_SHARED_WORLD", "off");   // else bots share one world per side
        using var server = new Srv { SpawnInitialMinersAtBoot = economy };
        server.Boot(new Allegiance.Server.ServerConfig
        {
            Port = 0, UpdatesPerSecond = 20,
            LiveSettings = new() { TimeDilation = "off", TestHarness = null, TestUnlock = null },
            Showcase = new() { TechMode = "research", IncomeMultiplier = 5000, ResearchTimeScale = 8, MatchCapSeconds = 0 },
            Games = [new()
            {
                Name = "BB2 match", Teams = 2, CivIds = [25, 25], SideNames = ["Alpha", "Bravo"], MaxTeamImbalance = 0x7fff,
                MapGen = new() { Type = "Brawl", Seed = 1133, PlayerSectorAsteroids = 8, PlayerSectorMineableAsteroids = economy ? 4 : 0,
                    PlayerSectorSpecialAsteroids = 8, NeutralSectorAsteroids = 8, NeutralSectorMineableAsteroids = economy ? 4 : 0,
                    NeutralSectorSpecialAsteroids = 8 },
                Goals = new() { TeamKills = 10000 }, InitialMinersPerTeam = economy ? 1 : 0, StartCountdownSeconds = 3,
            }],
        });
        using var stop = new CancellationTokenSource();
        var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(50); } }) { IsBackground = true };
        ticker.Start();
        try
        {
            using var manager = new BotManager("127.0.0.1", server.BoundPort);
            var spawn = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                $$"""{"preset":"{{(economy ? "showcase" : "kills")}}","count_a":{{perSide}},"count_b":{{perSide}},"loadout_mode":"best","staging":false}""")!;
            if (McpTools.Handle("spawn_scenario", spawn, manager).IsError ?? false) throw new InvalidOperationException("the bots did not start");
            Watch(manager, seconds, perSide, economy);
        }
        finally { stop.Cancel(); ticker.Join(5000); }
    }

    private static void Watch(BotManager manager, int seconds, int perSide, bool economy)
    {
        var bots = (IEnumerable)Field(manager, "_bots")!;
        object gate = Field(manager, "_gate")!;
        var seen = new HashSet<ExplosionEntity>(ReferenceEqualityComparer.Instance);
        var blasts = new HashSet<(int, short, float, float, float)>();
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < end)
        {
            object[] now;
            lock (gate) now = bots.Cast<object>().ToArray();
            foreach (var bot in now)
                if (Field(bot, "Cs") is ConnectionSession session)
                    lock (session.Gate)
                    {
                        var world = session.World;
                        if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own)) continue;
                        foreach (var blast in world.Explosions)
                            if (blast.ClusterId == own.SectorId && seen.Add(blast))
                                blasts.Add((blast.Type, blast.ClusterId, blast.Position.X, blast.Position.Y, blast.Position.Z));
                    }
            Thread.Sleep(20);
        }
        Console.WriteLine($"[bb2] match: {seconds} s, {perSide} v {perSide}, economy {economy}: {blasts.Count} blasts, seen {seen.Count} times");
        foreach (var group in seen.GroupBy(b => (b.Type, b.RingSource)).OrderBy(g => g.Key.Type).ThenBy(g => g.Key.RingSource))
            Console.WriteLine($"[bb2]   type {group.Key.Type} ring={ExplosionPresets.For(group.Key.Type).HasShockWave} {group.Key.RingSource}: {group.Count()}");
    }
}
