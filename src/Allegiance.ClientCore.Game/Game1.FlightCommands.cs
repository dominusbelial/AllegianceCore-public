using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;
using NumericsVec2 = System.Numerics.Vector2;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    /// <summary>AC1 — the player gives a fleet order, which takes the command. Without a body in the browser.</summary>
    partial void PlayerOrders(short ship, short command, short targetType = -1, short target = -1);
    private readonly CommanderBuildOrders _commanderBuildOrders = new();
    private void UpdateCommanderBuildOrders()
    {
        if (CommandOrdersPaused) return;
        lock (_session.Gate)
        {
            if (_session.World.Mission?.Stage != (int)Allegiance.Core.Sim.MissionStage.Started) return;
            foreach (var (ship, rock) in _commanderBuildOrders.Tick(_session.World))
                _session.SendChat("", Allegiance.Core.Sim.ChatTarget.Individual, ship,
                    commandId: Allegiance.Core.Wire.OrderChange.CidBuild,
                    otTarget: (short)Allegiance.Core.IgcObjectType.Asteroid, oidTarget: rock);
        }
    }
    private readonly List<AutopilotTarget> _commandGroup = new();
    private void TryIssueOrderToCommandee()
    {
        // P784 — per-recipient fan-out (native SendChatInternal's subject loop,
        // console.cpp:1546-1564): a multi-recipient selection — the drag-group
        // or a wing chosen on the command bar — sends ONE order message per
        // recipient, not one order to a single target.
        List<AutopilotTarget> recipients;
        lock (_session.Gate)
        {
            var world = _session.World;
            bool wingSelected = CommandRecipientColumn >= 4;   // native c_iRecipientWing0, console.cpp:18
            short wingId = (short)CommandWing;
            recipients = CommandFanout.Recipients(_commandGroup, _commandee,
                wingSelected, wingId, world.MyShipId ?? (short)-1, world.Ships, world.MySideId);
        }
        if (recipients.Count == 0)
        { TryIssueOrderToSingleCommandee(); return; }
        var primary = _commandee;
        try
        {
            foreach (var ship in recipients)
            {
                _commandee = ship;
                TryIssueOrderToSingleCommandee();
            }
        }
        finally { _commandee = primary; }
        // P784 — native SendChat ends in QuitComposing (console.cpp:1618-1620):
        // the issued order closes the mouse-command/command compose.
        if (LiveComposeState is NativeComposeState.Command or NativeComposeState.MouseCommand)
            SetComposeState(NativeComposeState.NotComposing);
    }


    private void HandleFlightCommandKeys(KeyboardState keys)
    {
        bool cycle = ActionDown(keys, "CycleCommandee");
        if (cycle && !_pageDownKeyWasDown) SelectCommandee(cycle: true);
        _pageDownKeyWasDown = cycle;
        bool issue = ActionDown(keys, "IssueBuild");
        if (issue && !_insertKeyWasDown) TryIssueOrderToCommandee();
        _insertKeyWasDown = issue;
    }
    private void HandleLeaderCommandKey(KeyboardState keys)
    {
        bool xPress = ActionDown(keys, "LeaderCommand");
        if (xPress && !_xKeyWasDown && _leaderBotCommand is { } lbCmd)
        {
            PlayerOrders(lbCmd.TargetShipId, OrderChange.CidGoto);   // AC1
            _session.SendOrderChange(lbCmd.TargetShipId, OrderChange.CidGoto, OrderChange.CmdAccepted);
            Console.WriteLine($"[monogame] leader command: {lbCmd.Label} on bot {lbCmd.TargetShipId} (ORDER_CHANGE c_cidGoto/c_cmdAccepted)");
            PlayOrderIssued();
        }
        _xKeyWasDown = xPress;
    }
    private short PrepareBuildOrder(short ship, short rock, short command)
    {
        lock (_session.Gate)
        {
            _commanderBuildOrders.Cancel(ship);
            return command == OrderChange.CidBuild ? _commanderBuildOrders.Begin(_session.World, ship, rock) : command;
        }
    }

}
