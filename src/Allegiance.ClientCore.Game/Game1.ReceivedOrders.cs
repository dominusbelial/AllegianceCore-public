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
    internal static bool CommandTrainingActive => Allegiance.ClientCore.Training.TrainingController.NativeKeys;
    private readonly CommandActionInput _commandActionInput = new();
    private Action<ChatMessage>? _commandReplyHandler;
    private ChatMessage? _commandReply;
    private void CaptureCommandReply(ChatMessage message) => _commandReply = message;
    private void HandleCommandActionKeys(KeyboardState keys, bool composing)
    {
        CommandActionInput.Result result;
        AutopilotTarget? selection;
        _commandReply = null;
        _commandReplyHandler ??= CaptureCommandReply;
        _session.World.OutgoingChatRequested += _commandReplyHandler;
        try
        {
            lock (_session.Gate)
            {
                result = _commandActionInput.Step(keys, composing, KeyBindingStore.Instance.Map, _session.World);
                selection = CommandSelection(_session.World, result.Selection);
                if (result.JoinWing is { } wing && _session.World.MyShipId is { } me)
                    _session.SendWingId(me, wing);
                // A rescuing ship also tells the pod to pick it up (native 10664-10677).
                if (result.Request is { CommandId: OrderChange.CidPickup } && result.Selection is { TargetType: IgcObjectType.Ship } pickup
                    && _session.World.MyShipId is { } rescuer && _session.World.Ships.TryGetValue(rescuer, out var own)
                    && _session.World.MissionCore?.HullTypes.TryGetValue(own.HullId, out var hull) == true
                    && (hull.HabmCapabilities & DataHullTypeIGC.HabmRescue) != 0)
                    _session.SendChat("", Allegiance.Core.Sim.ChatTarget.Individual, pickup.TargetId,
                        commandId: OrderChange.CidPickup, objectModel: true, oidTarget: rescuer, otTarget: (short)IgcObjectType.Ship);
            }
        }
        finally
        {
            _session.World.OutgoingChatRequested -= _commandReplyHandler;
        }
        if (_commandReply is { } chat)
            _session.SendChat(chat.Message, (Allegiance.Core.Sim.ChatTarget)chat.ChatTarget, chat.OidRecipient,
                voiceOver: chat.VoiceOver, absentMessage: chat.MessageIsAbsent);
        if (result.Donation is { } donation) _session.SendPlayerDonation(donation);
        if (result.Request is { CommandId: not OrderChange.CidNone }) PlayCommandAccepted();
        if (result.Request is { } request)
            _session.SendOrderChange(request.ShipID, request.CommandId, request.Command, request.ObjectType, request.ObjectID);
        if (result.ChangeSelection)
        {
            _autoTarget = selection;
            // HUD-8b — native command issue/target-command writes BOTH c_cmdCurrent
            // and c_cmdAccepted (WinTrek.cpp:10681-10682; TK_TargetCommand
            // WinTrek.cpp:10408-10412), so the current target command follows the
            // accepted target here — not the autopilot slot.
            SendCurrentCommandToServer(selection);
            if (selection is { } chosen && result.Engage) EngageAutopilotToward(chosen, "execute:");
            RefreshTargetTitle();
        }
    }

    // TK_TargetCommand uses the accepted slot, never the current selection or queue.
    internal static AutopilotTarget? CommandSelection(ClientWorld world, QueuedCommandState? command)
    {
        if (command is not { } c || !world.TryCommandTarget(c, out _, out var name)) return null;
        TargetKind? kind = c.TargetType switch
        {
            IgcObjectType.Ship => TargetKind.Ship, IgcObjectType.Station => TargetKind.Station,
            IgcObjectType.Asteroid => TargetKind.Asteroid, IgcObjectType.Warp => TargetKind.Warp,
            IgcObjectType.Probe => TargetKind.Probe, IgcObjectType.Buoy => TargetKind.Buoy, IgcObjectType.Treasure => TargetKind.Treasure, _ => null,
        };
        // HUD-12b — native TK_TargetCommand copies the ACCEPTED slot's id
        // verbatim into c_cmdCurrent (WinTrek.cpp:10408-10412), including
        // c_cidNone; only c_cidDefault resolves through GetDefaultOrder.
        return kind is { } k ? new AutopilotTarget(k, c.TargetId, name, c.CommandId, UseDefault: false, Sender: c.SenderId) : null;
    }

}
