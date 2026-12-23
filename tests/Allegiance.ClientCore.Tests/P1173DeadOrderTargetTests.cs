using System.Reflection;
using Allegiance.ClientCore.Training;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using static Allegiance.ClientCore.Training.TrainingMissionIds;
using N = System.Numerics.Vector3;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// P1173 — a lesson step that waits for an order about a ship must not wait for ever once that ship is dead.
/// Native has the same race: a dead target makes the order illegal and clears it
/// (Igc/shipIGC.cpp:1934-1943, Igc/shipIGC.h:2458-2459), and training/mission5.cpp:556 only looks at the order.
/// </summary>
[Collection("Training")]
public sealed class P1173DeadOrderTargetTests : IDisposable
{
    public P1173DeadOrderTargetTests() => TrainingClock.ResetForTests();
    public void Dispose() { TrainingClock.ResetForTests(); TrainingController.EndMission(); }

    [SkippableTheory, Trait("Requires", "Artwork")]
    [InlineData(false)] // the player orders the attack while the step 4.1 voice still plays
    [InlineData(true)]  // the fighter lost its "do nothing" order (a finished Go To) and attacks by itself
    public void Mission5_finishes_when_the_fighter_kills_the_scout_before_the_attack_step(bool byItself)
    {
        Require.Artwork();
        using var host = TrainingHost.Start(TrainingHost.CommandView);
        // A joined client is what switches Mission 5 drones to real flight and combat.
        typeof(TrainingHost).GetField("_clientBound", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, true);
        var mission = new Mission5(new TrainingHostSite(host));
        TrainingController.BeginMission();
        mission.Start();
        host.SetActiveMission(mission);

        for (int i = 0; i < 4000 && mission.ActiveGoalPath != "4.1"; i++) { PlayUpToGoal4(host, mission); host.StepLight(); mission.Frame(); }
        Assert.Equal("4.1", mission.ActiveGoalPath);
        var fighter = host.Drones[mission.ScoutId];
        var scout = host.Drones[mission.EnemyScoutId];

        // Without an order the fighter holds fire, as native's does.
        var parked = fighter.Position;
        for (int i = 0; i < 200; i++) host.StepLight();
        Assert.Equal(parked, fighter.Position);
        Assert.Equal(1f, scout.Fraction);

        // The mission is not advanced here: this is the time the voice line takes.
        if (byItself) host.IssueCommand(fighter.Id, CommandAccepted, null, null, null, CmdNone);
        else foreach (int slot in new[] { CommandCurrent, CommandAccepted })
            host.IssueCommand(fighter.Id, slot, scout.Id, null, null, CmdAttack);
        for (int i = 0; i < 6000 && !host.IsDestroyed(scout.Id); i++) host.StepLight();
        Assert.True(host.IsDestroyed(scout.Id), "The fighter never killed the scout.");
        for (int i = 0; i < 20; i++) host.StepLight();
        Assert.False(host.HasCommand(fighter.Id, CmdAttack), "The finished attack order should be gone.");
        Assert.Equal("4.1", mission.ActiveGoalPath);

        bool completed = false;
        for (int i = 0; i < 1000 && !completed; i++)
        {
            if (mission.ActiveGoalPath.StartsWith("5.", StringComparison.Ordinal)) host.SetViewSector(1050);
            host.StepLight();
            completed = mission.Frame();
        }
        Assert.True(completed, $"Mission 5 is stuck at step {mission.ActiveGoalPath}.");
    }

    private static void PlayUpToGoal4(TrainingHost host, Mission5 mission)
    {
        void Order(int command, params int[] ships) { foreach (int id in ships) host.SetCommandTarget(id, null, command); }
        switch (mission.ActiveGoalPath.Split('.')[0])
        {
            case "1":
                mission.RecordKeyPress(KeyFireBooster);
                host.SetPicked(new TargetRef(ObjectType.Ship, mission.Builder1Id));
                Order(CmdBuild, mission.Builder1Id, mission.Builder2Id, mission.Builder3Id);
                break;
            case "2":
                host.SetViewSector(1051);
                host.SetPicked(new TargetRef(ObjectType.Ship, mission.Miner2Id));
                Order(CmdMine, mission.Miner2Id, mission.Miner3Id, mission.Miner4Id);
                break;
            case "3":
                Order(CmdGoto, mission.Miner2Id, mission.Miner3Id, mission.Miner4Id);
                break;
        }
    }

    /// <summary>Mission 4 asks the player to accept (INSERT) an order about a ship. Once that ship is gone the
    /// order cannot be accepted any more (WinTrek/WinTrek.cpp:10656), so the step must let the player go on.</summary>
    [Theory]
    [InlineData("CreateGoal08", CmdAttack, true)]  // training/mission4.cpp:928: attack the scout
    [InlineData("CreateGoal09", CmdGoto, false)]   // training/mission4.cpp:1004: follow the constructor
    public void Mission4_accept_steps_pass_when_the_order_target_is_dead(string factory, int command, bool scout)
    {
        var site = new FakeTrainingSite();
        var mission = new Mission4(site);
        TrainingController.BeginMission();
        mission.Start();
        int target = scout ? mission.EnemyScoutId : mission.BuilderId;
        site.AddObject(ObjectType.Ship, target, N.Zero, N.UnitX);
        var step = AcceptSteps(mission, factory, site, command).Last();

        Assert.False(step.Start());
        site.CommandIds.Clear(); // the fake has one slot: Start's queued order is not an accepted one
        Assert.False(step.Evaluate());
        site.CommandIds[site.PlayerShip.Ref.Id] = command;
        Assert.True(step.Evaluate()); // the ordinary way: the player accepted
        site.CommandIds.Clear();
        Assert.False(step.Evaluate());
        site.DestroyShip(target);
        Assert.True(step.Evaluate());
        step.Stop();
    }

    // The goals of one authored list that an accepted player order completes.
    private static List<Goal> AcceptSteps(Mission4 mission, string factory, FakeTrainingSite site, int command)
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        var root = (Goal)typeof(Mission4).GetMethod(factory, Private)!.Invoke(mission, null)!;
        var goals = (List<Goal>)typeof(GoalList).GetField("_goals", Private)!.GetValue(Success(root))!;
        site.CommandIds[site.PlayerShip.Ref.Id] = command;
        var found = goals.Where(g => Success(g) is GetCommandCondition or OrCondition && Success(g).Evaluate()).ToList();
        site.CommandIds.Clear();
        Assert.NotEmpty(found);
        return found;

        static Condition Success(Goal goal) => (Condition)typeof(Goal).GetField("_successCondition", Private)!.GetValue(goal)!;
    }
}
