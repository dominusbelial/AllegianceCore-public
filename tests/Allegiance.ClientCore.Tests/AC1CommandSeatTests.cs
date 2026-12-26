using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

/// <summary>AC1 — the bots' side of the command switch: one seat, the same commander before and after, and nothing the player chose undone.</summary>
public sealed class AC1CommandSeatTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>The purchase loop runs beside a thousand random changes, as in the worker. The commander acts only under the gate, so this is
    /// the whole promise "stops at once".</summary>
    [SkippableFact]
    public async Task In_a_thousand_random_changes_there_is_one_commander_and_none_acts_after_a_take_over()
    {
        Require.Artwork();
        var f = new Plan();
        var manager = (BotManager)RuntimeHelpers.GetUninitializedObject(typeof(BotManager));
        FieldInfo Field(string name) => typeof(BotManager).GetField(name, Hidden) ?? throw new MissingFieldException(name);
        foreach (string name in new[] { "_researchGate", "_research", "_researchTactics", "_playerRan", "_parkedCommanders" })
            Field(name).SetValue(manager, Activator.CreateInstance(Field(name).FieldType));
        Field("_humanCommanderName").SetValue(manager, "");
        Field("_localPilotName").SetValue(manager, "Ada");
        object gate = Field("_researchGate").GetValue(manager)!;
        var research = (Dictionary<short, ResearchCommander>)Field("_research").GetValue(manager)!;
        var unpark = typeof(BotManager).GetMethod("UnparkCommander", Hidden)!;
        var resume = typeof(BotManager).GetMethod("ResumeAfterPlayer", Hidden)!;

        long acts = 0; int made = 0, both = 0;
        using var stop = new CancellationTokenSource();
        var loop = Task.Factory.StartNew(() =>
        {
            for (double time = 1; !stop.IsCancellationRequested; time += .25)
            {
                Thread.Yield();                   // without it the loop takes the gate straight back and a busy machine starves the changes
                lock (gate)
                {
                    if (manager.HumanCommands(0)) { if (research.ContainsKey(0)) both++; continue; }
                    unpark.Invoke(manager, [(short)0]);
                    if (!research.TryGetValue(0, out var commander)) { research[0] = commander = f.NewCommander(); made++; }
                    var world = f.World with { Time = time };
                    resume.Invoke(manager, [(short)0, commander, world, 0]);
                    commander.Tick(world);
                    Interlocked.Increment(ref acts);
                }
            }
        }, TaskCreationOptions.LongRunning);

        var random = new Random(7);
        double longest = 0;
        for (int i = 0; i < 1000; i++)
        {
            manager.SetPlayerCommands(new(true));
            long before = Interlocked.Read(ref acts);
            Thread.SpinWait(random.Next(20_000));
            Assert.Equal(before, Interlocked.Read(ref acts));
            manager.SetPlayerCommands(new(false, []));
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            while (Interlocked.Read(ref acts) == before) { Assert.False(loop.IsCompleted, loop.Exception?.ToString()); Thread.Yield(); }
            longest = Math.Max(longest, System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds);
            Thread.SpinWait(random.Next(20_000));
        }
        stop.Cancel();
        await loop;
        Assert.Equal(0, both);
        Assert.Equal(1, made);                    // parked and resumed, never a second one
        Assert.True(longest < 2000, $"no commander for {longest:F0} ms");
    }

    /// <summary>Leader and money: every bot follows <see cref="BotManager.SettleStep"/> against the server's rules
    /// (FedSrv/fsship.cpp:1293-1352, FedSrv.CPP:7624-7687), in random order, through a thousand random changes.</summary>
    [Fact]
    public void Leader_and_money_always_find_their_way_and_no_money_is_lost()
    {
        const short player = 0, commander = 1;
        var random = new Random(3);
        var pays = new short?[6];
        var money = new int[] { 0, 40, 14_000, 100, 7, 0 };
        for (int i = 2; i < 6; i++) pays[i] = 2;            // an AI start: the probe leads and holds the money
        pays[player] = 2;
        pays[5] = null;                                     // one keeps its own pay, by its own choice
        short leader = 2;
        int all = money.Sum();
        for (int change = 0; change < 1000; change++)
        {
            bool playerCommands = change % 2 == 0;
            int steps = random.Next(4) == 0 ? random.Next(6) : 60;      // sometimes the next change comes before all is settled
            for (int s = 0; s < steps; s++)
            {
                short me = (short)random.Next(6);
                if (me == player)
                {
                    if (playerCommands) pays[player] = null;
                    else if (leader == player) { leader = commander; Give(player, commander); }
                    else if (pays[player] != leader) Give(player, leader);
                    continue;
                }
                if (me == commander && !playerCommands) { pays[me] = null; continue; }      // the research loop's own rule
                if (BotManager.SettleStep(playerCommands, me, player, leader, pays[me], pays[player] is not null, me == commander) is not { } to) continue;
                if (to < 0) { pays[me] = null; continue; }
                bool purse = to == player && (leader == me || me == commander);
                if (to == player && leader == me) leader = player;
                if (purse) Give(me, to); else Donate(me, to);
            }
            Assert.Equal(all, money.Sum());
            Assert.Null(pays[5]);
            if (steps < 60) continue;
            Assert.Equal(playerCommands ? player : commander, leader);
            Assert.All(new[] { 2, 3, 4 }.Where(i => pays[i] is not null), i => Assert.Equal(leader, pays[i]));
            Assert.NotNull(pays[3]); Assert.NotNull(pays[4]);
            Assert.Null(pays[leader]);
        }

        void Donate(short from, short to)
        {
            if (pays[to] == from) pays[to] = null;
            pays[from] = pays[to] ?? to;
            for (int i = 0; i < 6; i++) if (pays[i] == from) pays[i] = pays[from];
        }
        void Give(short from, short to) { Donate(from, to); money[pays[from]!.Value] += money[from]; money[from] = 0; }
    }

    // ---- the commander goes on ----

    /// <summary>A plan of one development, one station, one ship and a pause.</summary>
    private sealed class Plan
    {
        internal readonly ResearchTree Tree = new(Catalog.RepresentativeCore(), 1);
        internal readonly ResearchPlan Steps;
        internal readonly Dictionary<short, short> Reservations = [];
        internal ResearchCommander.Snapshot World;
        internal short Station => Steps.Steps[1].Id;
        internal short StationShip => Tree.Core.StationTypes[Station].ConstructionDroneTypeId;
        internal short Drone => Steps.Steps[2].Id;

        internal Plan()
        {
            var state = new ResearchState(Tree);
            var dev = Tree.Nodes.First(n => n.Kind == "develop" && state.CanApply(n));
            var develop = new ResearchStep { Action = "develop", Id = dev.Id, Name = dev.Name };
            state.Apply(develop);
            var station = Tree.Nodes.First(n => n.Kind == "station" && n.Id != Tree.Civ.InitialStationTypeId && state.CanApply(n));
            var build = new ResearchStep { Action = "station", Id = station.Id, Name = station.Name, AsteroidClass = (short)(station.AsteroidMask & -station.AsteroidMask) };
            state.Apply(build);
            var drone = Tree.Nodes.First(n => n.Kind == "drone" && state.CanApply(n));
            var buy = new ResearchStep { Action = "drone", Id = drone.Id, Name = drone.Name };
            Steps = new() { Core = "PCore001", CoreVersion = Tree.Core.Version, CivId = 1, Name = "ac1", Steps = [develop, build, buy, new() { Action = "wait", Name = "hold", WaitSeconds = 1e6, RequiredTechs = state.Techs.ToBytes() }] };
            World = new(1, true, 1_000_000, Tree.Settings.StartingTechs(Tree.Civ), [Tree.Civ.InitialStationTypeId], [], [],
                [new(10, station.AsteroidMask, true), new(11, station.AsteroidMask, true)], new Dictionary<short, ResearchCommander.Funding>());
        }
        internal ResearchCommander NewCommander() => new(0, "epoch", Tree, Steps, Tree.Settings.StartingTechs(Tree.Civ), Reservations);
        internal void Developed() => World = World with { CompletedDevelopments = [Steps.Steps[0].Id],
            Developments = World.Developments.Or(TechTreeBitMask.FromBytes(Tree.Core.Developments[Steps.Steps[0].Id].TtbmEffects)) };
        internal ResearchCommander.Unit Builder(short id) => new(id, StationShip, Station, true, 1);
        internal static DroneOrder Build(short ship, short rock) => new(ship, OrderChange.CidBuild, (short)IgcObjectType.Asteroid, rock);
    }

    [SkippableTheory]
    [InlineData(false)] [InlineData(true)]
    public void It_goes_on_after_what_the_player_researched_and_bought(bool commandedBefore)
    {
        Require.Artwork();
        var f = new Plan();
        var commander = f.NewCommander();
        if (commandedBefore) Assert.Contains(commander.Tick(f.World), c => c.Kind == "donate");
        // The player finished the research, built the station and bought the ship.
        f.Developed();
        f.World = f.World with { Time = 50, Stations = [f.Tree.Civ.InitialStationTypeId, f.Station], Units = [new(100, f.Drone, -1, true, 1)] };
        commander.Resume(f.World, [], 0);
        var first = commander.Tick(f.World);
        if (commandedBefore) first = [.. first, .. commander.Tick(f.World = f.World with { Time = 51 }), .. commander.Tick(f.World = f.World with { Time = 52 }), .. commander.Tick(f.World = f.World with { Time = 53 })];
        Assert.Equal("wait", commander.Telemetry!.Action);                                  // the ship is not bought a second time
        Assert.DoesNotContain(first, c => c.Kind == "donate");
    }

    [SkippableFact]
    public void A_builder_the_player_sent_keeps_its_rock_and_gets_no_order()
    {
        Require.Artwork();
        var f = new Plan(); f.Developed();
        var commander = f.NewCommander();
        f.World = f.World with { Units = [f.Builder(100)] };
        commander.Resume(f.World, [Plan.Build(100, 11)], 0);
        for (int time = 2; time < 60; time++)
        {
            var orders = commander.Tick(f.World = f.World with { Time = time });
            Assert.DoesNotContain(orders, c => c.Kind is "build" or "goto" or "donate");
        }
        Assert.Equal((short)11, commander.Telemetry!.ReservedRock);
        // It died on the way: now the step is the commander's own again.
        f.World = f.World with { Time = 61, Units = [] };
        Assert.Contains(Enumerable.Range(61, 5).SelectMany(t => commander.Tick(f.World = f.World with { Time = t })), c => c.Kind == "donate");
    }

    [SkippableFact]
    public void A_builder_the_player_keeps_somewhere_stays_there_and_another_is_the_commanders()
    {
        Require.Artwork();
        var f = new Plan(); f.Developed();
        var commander = f.NewCommander();
        f.World = f.World with { Units = [f.Builder(100), f.Builder(101)] };
        commander.Resume(f.World, [new(100, OrderChange.CidGoto, -1, -1)], 0);
        var orders = Enumerable.Range(2, 20).SelectMany(t => commander.Tick(f.World = f.World with { Time = t })).ToArray();
        Assert.DoesNotContain(orders, c => c.Id == 100 && c.Kind is "build" or "goto");
        Assert.Contains(orders, c => c.Id == 101 && c.Kind is "build" or "goto");
    }

    [SkippableFact]
    public void Its_own_builder_under_way_goes_on_to_the_same_rock()
    {
        Require.Artwork();
        var f = new Plan(); f.Developed();
        var commander = f.NewCommander();
        f.World = f.World with { Units = [f.Builder(100)] };
        for (int t = 2; t < 6; t++) commander.Tick(f.World = f.World with { Time = t });
        short rock = commander.Telemetry!.ReservedRock!.Value;
        commander.ReleaseReservations();                                                     // parked
        commander.Resume(f.World = f.World with { Time = 400 }, [], 0);
        commander.Tick(f.World);
        Assert.Equal(rock, commander.Telemetry!.ReservedRock);
        Assert.Equal((short)100, commander.Telemetry.Constructor);
        Assert.Equal((short)0, f.Reservations[rock]);
    }
}
