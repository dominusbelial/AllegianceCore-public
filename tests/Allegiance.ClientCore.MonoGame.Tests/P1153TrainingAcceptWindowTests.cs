using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Training;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework.Input;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1153 — the REAL Mission 4 accept path, end to end: a fresh M4 universe (embedded
/// server + a real client connection), the mission driven to native goal 3.5, the
/// player's accept key pressed through <c>Game1.HandleCommandActionKeys</c> (the
/// production key path that reads <c>AcceptCommand</c>), and both halves of native
/// <c>WinTrek::AcceptQueuedCommand</c> asserted:
/// <list type="number">
/// <item><c>GetCommandCondition(player, c_cidGoto)</c> fires — the goal 3.7 gate
/// (<c>training/mission4.cpp:352-360</c>, <c>training/GetCommandCondition.cpp:49-52</c>:
/// accepted OR current slot id), so the order is no longer stuck queued;</item>
/// <item>the player's autopilot gets a REAL plan toward buoy 700 — native
/// <c>SetAutopilot(true)</c> copies <c>c_cmdCurrent</c> into <c>c_cmdPlan</c>
/// (<c>Igc/shipIGC.cpp:3974-3978</c>) and Mission 4 goal 3.9 engages it
/// (<c>training/mission4.cpp:369-372</c>).</item>
/// </list>
/// On the base both fail: the commander's queued order could not resolve the
/// mission's own buoy (P1137 keyed the lookup by sender), so the accept consumed
/// nothing; and even the accept's own <c>c_cmdCurrent</c> <c>ORDER_CHANGE</c>
/// (native SetTarget, sent by the port's ChangeSelection path) could not name the
/// buoy — the server resolved a buoy target to NULL — so the plan had nothing to
/// copy.
/// </summary>
[Collection("Training")]
public sealed class P1153TrainingAcceptWindowTests(ITestOutputHelper output) : IDisposable
{
    public void Dispose() { TrainingClock.ResetForTests(); TrainingController.EndMission(); }

    private static void Set(Game1 game, string field, object? value) =>
        typeof(Game1).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(game, value);
    private static T Get<T>(Game1 game, string field) =>
        (T)typeof(Game1).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(game)!;

    /// <summary>Drive Mission 4 from its start to the accept prompt of native goal 3.5,
    /// with the real mission actions (CreateWaypoint + the commander's queued goto) and
    /// the real wire round trip, and assert the queued order actually arrives.</summary>
    private static (TrainingSession Session, short BuoyId) DriveToAcceptPrompt(P909TrainingBindingsTests.Client c, ITestOutputHelper output)
    {
        Set(c.Game, "_trainingSounds", new Dictionary<int, Microsoft.Xna.Framework.Audio.SoundEffectInstance>());
        Get<TrainingSession>(c.Game, "_trainingSession").DetachClientHooks();
        var lesson = new Mission4(c.Site);
        c.Host.SetActiveMission(lesson);
        var session = new TrainingSession(c.Site, lesson);
        Set(c.Game, "_trainingSession", session);
        TrainingController.BeginMission();
        session.Start();

        // The waypoint the commander orders the player to: M4 goal 03's first buoy.
        // (Native takes it from the mission counter, mission4.cpp:317.)
        double t = 0;
        int spaceSeen = 0;
        bool chatted = false;
        for (int frame = 0; frame < 4000; frame++)
        {
            string goal = session.Mission.ActiveGoalPath;
            if (goal.StartsWith("3.5", StringComparison.Ordinal)) break;
            var site = c.Site;
            if (!chatted && site.Messages.Any(m => m.Contains("Press the ENTER key to begin a chat", StringComparison.Ordinal)))
            { site.RecordChat(TrainingMissionIds.ChatEveryone); chatted = true; }   // goal 2.3
            int space = site.Messages.Count(m => m.Contains("Press the SPACEBAR", StringComparison.Ordinal));
            while (spaceSeen < space) { spaceSeen++; session.RecordKeyPress(TrainingMissionIds.KeyFireBooster); }
            t += 0.1;
            Set(c.Game, "_trainingClock", t);
            session.Advance();
        }
        // The commander's queued order arrives on its own receive thread; wait for it
        // instead of racing the packet (the goal gate can be reached a frame before the
        // wire update lands).
        Assert.True(SpinWait.SpinUntil(() => c.Connection.World.MyQueuedCommand is not null, 5000),
            "the commander's queued goto never reached the client");
        output.WriteLine($"[p1153] M4 goal={session.Mission.ActiveGoalPath} queued={c.Connection.World.MyQueuedCommand}");
        Assert.StartsWith("3.5", session.Mission.ActiveGoalPath);
        var queued = Assert.NotNull(c.Connection.World.MyQueuedCommand);
        Assert.Equal(OrderChange.CidGoto, queued.CommandId);
        Assert.Equal(IgcObjectType.Buoy, queued.TargetType);
        return (session, queued.TargetId);
    }

    /// <summary>Brief item 1's keymap question: the accept action is still bound in BOTH
    /// shipped layouts, and the training gate still honours native's keys — the stall
    /// was NOT a keymap regression. Native binds '[' and INSERT to
    /// TK_AcceptCommand (Artwork/defaultinputmap.mdl:12-13); the Port layout keeps
    /// Home as its primary chord but the training gate accepts the native default.</summary>
    [Fact]
    public void Accept_command_key_is_bound_in_both_layouts()
    {
        var port = InputLayouts.Defaults(InputLayout.Port);
        var native = InputLayouts.Defaults(InputLayout.Native);
        Assert.Equal(Keys.Home, port["AcceptCommand"].Key);
        Assert.Equal(Keys.OemOpenBrackets, native["AcceptCommand"].Key);
        Assert.Contains(InputLayouts.Alternates("AcceptCommand"), b => b.Key == Keys.Insert);
        Assert.True(TrainingInputGate.NativeDefaultKeyDown(new KeyboardState(Keys.OemOpenBrackets), "AcceptCommand"));
        Assert.True(TrainingInputGate.NativeDefaultKeyDown(new KeyboardState(Keys.Insert), "AcceptCommand"));
        Assert.False(TrainingInputGate.NativeDefaultKeyDown(new KeyboardState(Keys.Home), "AcceptCommand"));
        // A real press through the Port-layout map must reach the accept action under training.
        var map = new ActionMap(InputActionCatalog.Definitions, InputLayout.Port);
        Assert.True(Game1.RemainderTargetKeyDown(map, new KeyboardState(Keys.OemOpenBrackets), "AcceptCommand", training: true));
        Assert.True(Game1.RemainderTargetKeyDown(map, new KeyboardState(Keys.Insert), "AcceptCommand", training: true));
    }

    [SkippableTheory, Trait("Requires", "Artwork"), Trait("Tier", "Live")]
    [InlineData(HudStyle.Classic)] [InlineData(HudStyle.Modern)]
    public void Mission4_queued_goto_is_accepted_and_the_player_autopilot_plans_it(HudStyle style)
    {
        Require.Artwork();
        using var c = new P909TrainingBindingsTests.Client(style, TrainingHost.EnemyEngagement);
        var (session, buoyId) = DriveToAcceptPrompt(c, output);
        Assert.Equal((short)700, buoyId);

        var world = c.Connection.World;
        var own = new TargetRef(ObjectType.Ship, c.Host.PlayerShipId);

        // The server must be running for the real ORDER_CHANGE round trip.
        c.Host.Paused = false;
        // Production key path: the native default accept key '[' (defaultinputmap.mdl:12;
        // TrainingInputGate.NativeDefaultKeyDown). Game1 keeps one CommandActionInput.
        var input = Activator.CreateInstance(
            typeof(Game1).Assembly.GetType("Allegiance.ClientCore.MonoGame.Flight.CommandActionInput")!,
            nonPublic: true)!;
        Set(c.Game, "_commandActionInput", input);
        var keys = new KeyboardState(Keys.OemOpenBrackets);
        typeof(Game1).GetMethod("HandleCommandActionKeys", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(c.Game, [keys, false]);

        // (a) the goal-3.7 gate: accepted (or current) c_cidGoto on the player ship.
        bool condition = SpinWait.SpinUntil(
            () => new GetCommandCondition(c.Site, own, TrainingMissionIds.CmdGoto).Evaluate(), 5000);
        Assert.True(condition, "GetCommandCondition(c_cidGoto) never fired — the order stayed queued");
        Assert.Null(world.MyQueuedCommand);
        Assert.Equal(OrderChange.CidGoto, world.MyAcceptedCommand!.Value.CommandId);
        Assert.Equal(OrderChange.CidGoto, world.MyCurrentCommand!.Value.CommandId);   // native SetTarget

        // (b) Mission 4 goal 3.9's constraint: SetAutopilotAction(player, true)
        // (training/mission4.cpp:369-372). Its client half (Game1.SetTrainingAutopilot →
        // EngageAutopilotToward) needs a real window — proven by the live M4 window run
        // recorded in the report; headless we drive the site's host half, the same
        // TrainingHost.SetAutopilot call the site binding makes (ClientTrainingSite.cs).
        c.Host.SetAutopilot(c.Host.PlayerShipId, true);
        var ship = c.Host.PlayerShip;
        output.WriteLine($"[p1153] accept: current={ship.CurrentCommandId} accepted={ship.AcceptedShipCommandId} " +
            $"plan={ship.PlanCommandId} goto={ship.GotoWaypoint}");
        Assert.Equal(TrainingMissionIds.CmdGoto, ship.CurrentCommandId);
        Assert.Equal(TrainingMissionIds.CmdGoto, ship.PlanCommandId);
        var plan = Assert.NotNull(ship.GotoWaypoint);
        Assert.Equal(IgcObjectType.Buoy, plan.TargetType);
        Assert.Equal(buoyId, plan.TargetId);

        // The goal actually advances past 3.5 on the next mission frames (native
        // mission4.cpp:352-372: the accept gate, then the 1.5 s wait and tm_4_09).
        c.Host.Paused = true;
        for (int frame = 0; frame < 40 && session.Mission.ActiveGoalPath == "3.5"; frame++)
        {
            Set(c.Game, "_trainingClock", 1000d + frame * .2d);
            session.Advance();
        }
        output.WriteLine($"[p1153] after accept goal={session.Mission.ActiveGoalPath}");
        Assert.NotEqual("3.5", session.Mission.ActiveGoalPath);
    }
}
