using Allegiance.Core;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.State;

public sealed partial class ClientWorld
{
    /// <summary>The accepted slot is independent of both selection and the queued
    /// slot (WinTrek.cpp:10408-10412,10668-10681). Access under the session gate.</summary>
    public QueuedCommandState? MyAcceptedCommand { get; private set; }

    /// <summary>HUD-8b — the native <c>c_cmdCurrent</c> slot: the current TARGET
    /// COMMAND (<c>SetTarget</c>, WinTrek.cpp:8823-8852), read by the red order
    /// turn arrow (<c>indicator.cpp:411-457,783-791</c>). It is independent of the
    /// client-local autopilot target (<c>Game1._autoTarget</c>): selecting a target
    /// (T / class keys / <c>TK_TargetCommand</c>) sets it, issuing a command sets it
    /// to the accepted target, and autopilot engage/disengage does NOT touch it.
    /// Access under the session gate.</summary>
    public QueuedCommandState? MyCurrentCommand { get; private set; }

    // training/CommandAcknowledgedCondition.cpp:21,37-46; WinTrek.cpp:986.
    public int LastAcknowledgedCommand { get; private set; } = -3;
    // training/ShowEyeballAction.cpp:34-37 writes the real status, until the next status update.
    public void SetTrainingDetected(bool detected)
    {
        if (MyShipId is { } me && _ships.TryGetValue(me, out var ship)) ship.Detected = detected;
    }
    public void AcknowledgeTrainingCommand(int commandId) => LastAcknowledgedCommand = commandId;

    public void ClearAcceptedCommand()
    {
        var replaced = MyAcceptedCommand;
        MyAcceptedCommand = null;
        ReleaseCommandBuoy(replaced);   // after the slot changes, or it still names the buoy
    }

    /// <summary>HUD-8b — install/clear the current target command mirror of native
    /// <c>SetCommand(c_cmdCurrent, …)</c> (shipIGC.h:721-772). A <c>null</c> target
    /// clears the slot exactly like native <c>SetCommand(c_cmdCurrent, NULL,
    /// c_cidNone)</c>. Access under the session gate.</summary>
    public void SetCurrentCommand(QueuedCommandState? command)
    {
        var replaced = MyCurrentCommand;
        MyCurrentCommand = command;
        ReleaseCommandBuoy(replaced);
    }

    /// <summary>Native RejectQueuedCommand(true, true), WinTrek.cpp:10583-10623.
    /// P755 also sends the native voNegativeSound reply to the order's sender.</summary>
    /// <param name="answer">AP1D — false when the caller answers itself (the AI pilot, which does not answer a flood).</param>
    public void RejectQueuedCommand(bool answer = true)
    {
        if (answer && _lastCommandOrMoneySender != MyShipId && _ships.ContainsKey(_lastCommandOrMoneySender))
            SendNegativeChat(_lastCommandOrMoneySender);
        var replaced = _myQueuedCommand;
        _myQueuedCommand = null;
        ReleaseCommandBuoy(replaced);
        _lastCommandOrMoneySender = Na;
    }

    /// <summary>Native AcceptQueuedCommand, WinTrek.cpp:10659-10712. Returns the
    /// order only when it was actually consumed — everything (the accepted slot,
    /// the wing change, the caller's accept sound / autopilot engage) is gated on
    /// <c>pmodel && LegalCommand(cid, pmodel)</c> (WinTrek.cpp:10662-10699); an
    /// illegal order is not consumed and the caller must not accept it. The
    /// voAffirmativeSound reply still goes out for any pending order, legal or
    /// not (WinTrek.cpp:10703-10706). P755.</summary>
    /// <param name="answer">AP1D — as for <see cref="RejectQueuedCommand"/>.</param>
    public QueuedCommandState? AcceptQueuedCommand(bool answer = true)
    {
        if (_myQueuedCommand is not { } command)
        {
            _lastCommandOrMoneySender = Na;
            return null;
        }
        // native sends the affirmative whenever the order's sender is not the
        // local ship, legal or not (WinTrek.cpp:10703-10706), and then drops the
        // sender (10709) — a second accept press replies no more.
        if (answer && _lastCommandOrMoneySender != MyShipId && _ships.ContainsKey(_lastCommandOrMoneySender))
            SendAffirmativeChat(_lastCommandOrMoneySender);
        _lastCommandOrMoneySender = Na;
        if (!LegalQueuedCommand(command))
        {
            // native consumes nothing for an illegal order; the pending order
            // stays until its 15 s expiry (WinTrek.cpp:10662,10699).
            return null;
        }
        if (command.CommandId == OrderChange.CidJoin)
        {
            if (MyShipId is { } me) Upsert(me).WingId = _ships[command.TargetId].WingId;
        }
        else
        {
            // P1145 item 2 — the accepted slot is REPLACED here, so the old
            // accepted order's received buoy must be released exactly like the
            // existing ClearAcceptedCommand/SetCurrentCommand helpers do (capture
            // the replaced value, assign, then release — after the slot changes, so
            // a buoy still named by another slot is kept). Pre-fix this write
            // skipped ReleaseCommandBuoy, so a teammate waypoint order that was
            // later superseded by another accepted order kept its provenance entry
            // (and its shared id) for the rest of the mission in _senderBuoys /
            // _commandBuoys.
            //
            // The native CURRENT slot write of the same accept (SetTarget,
            // WinTrek.cpp:10682) is not duplicated here: the client glue's accept
            // result carries ChangeSelection and Game1 writes + sends the
            // c_cmdCurrent half (WinTrek.cpp:8837-8849), which the local Apply turns
            // into MyCurrentCommand exactly like the real client.
            var replacedAccepted = MyAcceptedCommand;
            MyAcceptedCommand = command;
            ReleaseCommandBuoy(replacedAccepted);
        }
        _myQueuedCommand = null;
        return command;
    }

    // Native local buoy creation precedes SetQueuedCommand (mission4.cpp:333-337).
    // CHATBUOY imports the same geometry for ordinary remote waypoint orders.
    private readonly Dictionary<short, DataBuoyIGC> _commandBuoys = new();
    // P1137 — received buoys keyed by their PROVENANCE. Each client hands out
    // provisional waypoint ids from its own counter counting down from 30000
    // (Game1.Commanding.cs `_positionBuoyId`, browser `_waypointId`), so two
    // clients using the same number is expected; the id alone is not an identity.
    // Native never sees this: every buoy comes from one mission-wide
    // GenerateNewBuoyID counter (Igc/missionigc.h:852-855, Igc/buoyigc.cpp:58),
    // which independent client missions cannot reproduce without a wire change.
    private readonly Dictionary<(short Sender, short BuoyId), DataBuoyIGC> _senderBuoys = new();
    // Who claimed each shared id-table entry (Na = this client's own/local buoy).
    private readonly Dictionary<short, short> _commandBuoyOwners = new();
    public IReadOnlyDictionary<short, DataBuoyIGC> CommandBuoys => _commandBuoys;

    /// <summary>A locally created buoy (the player's own waypoint order, or the
    /// training host's) owns its id outright.</summary>
    public void RegisterCommandBuoy(DataBuoyIGC buoy) => RegisterCommandBuoy(buoy, Na);

    /// <summary>The local player's own orders and echoes are one provenance
    /// (whatever id the server echoes as their sender).</summary>
    private short BuoySender(short sender) =>
        sender is Na or < 0 || sender == MyShipId ? Na : sender;

    /// <summary>
    /// P1137 — register a waypoint buoy with the ship that sent it.
    /// <list type="bullet">
    /// <item>The local player's own buoy (and its own CHATBUOY echo) always wins
    /// its id (<c>sender == MyShipId</c> or <c>Na</c>).</item>
    /// <item>Every received buoy is stored under <c>(sender, id)</c>, so two
    /// senders that happen to pick the same number keep BOTH targets.</item>
    /// <item>A received buoy may fill the shared id table only while that id is
    /// free — it can never overwrite a different buoy (my own waypoint, or an
    /// earlier sender's). That is the defect this fixes: my autopilot re-resolves
    /// its target by id each frame (<c>Game1.Flight.cs</c>), so a teammate's
    /// order must never replace my point.</item>
    /// </list>
    /// </summary>
    public void RegisterCommandBuoy(DataBuoyIGC buoy, short sender)
    {
        short key = BuoySender(sender);
        _senderBuoys[(key, buoy.BuoyId)] = buoy;
        if (key < 0)
        {
            _commandBuoys[buoy.BuoyId] = buoy;
            _commandBuoyOwners[buoy.BuoyId] = key;
        }
        else if (_commandBuoys.TryAdd(buoy.BuoyId, buoy)) _commandBuoyOwners[buoy.BuoyId] = key;
    }

    /// <summary>Resolve a waypoint buoy by provenance: the sender's own buoy
    /// first, then a shared id-table entry owned by that same sender (or by this
    /// client for its own orders).</summary>
    public bool TryCommandBuoy(short sender, short id, out DataBuoyIGC buoy)
    {
        short key = BuoySender(sender);
        if (_senderBuoys.TryGetValue((key, id), out buoy)) return true;
        if (!_commandBuoys.TryGetValue(id, out buoy)) return false;
        return _commandBuoyOwners.GetValueOrDefault(id, Na) == key;
    }

    /// <summary>
    /// P1153 — register a buoy that this client's own mission created AND that a
    /// commander ship then orders the player to (a training script does both:
    /// <c>CreateWaypointAction</c> then <c>SetCommandAction(..., c_cmdQueued, OT_buoy, …)</c>,
    /// <c>training/mission4.cpp:331-336</c>).
    /// <para>It is registered twice on purpose, because the two facts are separate:</para>
    /// <list type="bullet">
    /// <item>as a LOCAL mission buoy (<see cref="Na"/>): the mission's own waypoint,
    /// resolvable by id the way native resolves a command target inside its single
    /// buoy id space (<c>Igc/missionigc.h:852-855</c>); the client autopilot and the
    /// by-id readers (<c>Game1.Flight</c>/<c>Game1.Training</c>) resolve it that way;</item>
    /// <item>under <paramref name="sender"/>: the provenance of the ship whose queued
    /// order names it, which is the key <see cref="TryCommandBuoy(short, short, out DataBuoyIGC)"/>
    /// consults for a received order (P1137). Without this entry the commander's order
    /// could not resolve the mission's own buoy and <c>LegalQueuedCommand</c> refused
    /// the accept, stalling Mission 4 goal 3.5.</item>
    /// </list>
    /// <para>P1137's rule itself is untouched: a RECEIVED buoy still outranks a
    /// same-numbered local one for that sender, and this method never overwrites the
    /// shared id entry a local buoy already owns.</para>
    /// </summary>
    public void RegisterMissionBuoy(DataBuoyIGC buoy, short sender)
    {
        RegisterCommandBuoy(buoy);
        if (BuoySender(sender) >= 0) RegisterCommandBuoy(buoy, sender);
    }

    /// <summary>Resolve a waypoint buoy whose provenance is unknown (a local
    /// selection or a caller that only ever sees this client's own buoys).</summary>
    public bool TryCommandBuoy(short id, out DataBuoyIGC buoy) =>
        TryCommandBuoy(Na, id, out buoy);

    /// <summary>Resolve a command's waypoint target with the order's sender.</summary>
    public bool TryCommandBuoy(QueuedCommandState command, out DataBuoyIGC buoy) =>
        TryCommandBuoy(command.SenderId, command.TargetId, out buoy);

    private (short Sender, short BuoyId)? BuoyKeyOf(QueuedCommandState? command) =>
        command is { TargetType: IgcObjectType.Buoy } c ? (BuoySender(c.SenderId), c.TargetId) : null;

    /// <summary>P1137 — drop a consumed/replaced order's received buoy once no
    /// command slot still names it, so the provenance table cannot grow with
    /// every teammate waypoint for a whole mission. The client's own buoys are
    /// never pruned (their ids are still the player's live waypoints).</summary>
    private void ReleaseCommandBuoy(QueuedCommandState? command)
    {
        if (BuoyKeyOf(command) is not { } key || key.Sender < 0) return;
        if (key == BuoyKeyOf(_myQueuedCommand) || key == BuoyKeyOf(MyAcceptedCommand) ||
            key == BuoyKeyOf(MyCurrentCommand)) return;
        _senderBuoys.Remove(key);
        // Their buoy also claimed the shared id: release it so the id is free
        // again, and so a later lookup cannot resolve the dropped order.
        if (_commandBuoyOwners.GetValueOrDefault(key.BuoyId, Na) == key.Sender)
        {
            _commandBuoyOwners.Remove(key.BuoyId);
            _commandBuoys.Remove(key.BuoyId);
        }
    }

    /// <summary>Drop every waypoint buoy (mission end / world reset).</summary>
    private void ClearCommandBuoys()
    {
        _commandBuoys.Clear();
        _senderBuoys.Clear();
        _commandBuoyOwners.Clear();
    }

    public bool TryCommandTarget(QueuedCommandState command, out short sector, out string name)
    {
        sector = -1; name = "";
        switch (command.TargetType)
        {
            case IgcObjectType.Ship when _ships.TryGetValue(command.TargetId, out var ship) && !ship.IsDead:
                sector = ship.SectorId; name = ship.CharacterName; return true;
            case IgcObjectType.Station when _stations.TryGetValue(command.TargetId, out var station):
                sector = station.ClusterId; name = station.Name; return true;
            case IgcObjectType.Asteroid when _asteroids.TryGetValue(command.TargetId, out var asteroid):
                sector = asteroid.ClusterId; name = asteroid.Name; return true;
            case IgcObjectType.Warp when _warps.TryGetValue(command.TargetId, out var warp):
                sector = warp.ClusterId; name = warp.Name; return true;
            case IgcObjectType.Buoy when TryCommandBuoy(command, out var buoy):
                sector = buoy.ClusterId; name = "waypoint"; return true;
            case IgcObjectType.Probe when _probes.TryGetValue(command.TargetId, out var probe):
                sector = probe.ClusterId; name = $"probe {probe.ProbeId}"; return true;
            case IgcObjectType.Treasure when _treasures.TryGetValue(command.TargetId, out var treasure):
                sector = treasure.ClusterId; name = $"treasure {treasure.TreasureId}"; return true;
            default: return false;
        }
    }

    // Igc/shipIGC.h:1604-1717: player command legality. Ship-type abilities
    // come from the mission's static core, never from guessed hull names.
    public bool LegalQueuedCommand(QueuedCommandState command)
    {
        if (MyShipId is not { } me || !_ships.TryGetValue(me, out var own)
            || !TryCommandTarget(command, out _, out _) || (command.TargetType == IgcObjectType.Ship && command.TargetId == me)
            || (own.Latest is { } pose && (pose.StateM & 0x100000) != 0)) return false;
        short? side = command.TargetType switch
        {
            IgcObjectType.Ship => _ships[command.TargetId].SideId,
            IgcObjectType.Station => _stations[command.TargetId].SideId,
            IgcObjectType.Probe => _probes[command.TargetId].SideId,
            _ => null,
        };
        bool friendly = side is { } other && (own.SideId == other || AreAllied(own.SideId, other));
        return command.CommandId switch
        {
            OrderChange.CidDefault or OrderChange.CidGoto or OrderChange.CidDefend => true,
            OrderChange.CidAttack => command.TargetType is not (IgcObjectType.Warp or IgcObjectType.Treasure) && !friendly
                && (command.TargetType != IgcObjectType.Ship || _ships[command.TargetId].SectorId >= 0),
            OrderChange.CidCapture => command.TargetType == IgcObjectType.Station && !friendly,
            OrderChange.CidRepair => command.TargetType is IgcObjectType.Ship or IgcObjectType.Station && friendly,
            OrderChange.CidJoin => command.TargetType == IgcObjectType.Ship,
            OrderChange.CidPickup => own.ParentId < 0 && (command.TargetType == IgcObjectType.Treasure
                || (command.TargetType == IgcObjectType.Ship && CanPickup(own, _ships[command.TargetId]))),
            _ => false,
        };
    }

    private bool CanPickup(ShipEntity own, ShipEntity target)
    {
        if (MissionCore is not { } core || !core.HullTypes.TryGetValue(own.HullId, out var a)
            || !core.HullTypes.TryGetValue(target.HullId, out var b)) return false;
        return ((a.HabmCapabilities & DataHullTypeIGC.HabmRescue) != 0 && (b.HabmCapabilities & DataHullTypeIGC.HabmLifepod) != 0)
            || ((b.HabmCapabilities & DataHullTypeIGC.HabmRescue) != 0 && (a.HabmCapabilities & DataHullTypeIGC.HabmLifepod) != 0);
    }

    // GetCluster resolves the target or last-known ship sector; it does not
    // require a warp route. WinTrek.cpp:10683-10691; clintlib/clintlib.h:1031-1048.
    public bool CanExecuteCommand(QueuedCommandState command)
    {
        if (command.CommandId == OrderChange.CidJoin || MyShipId is not { } me || !_ships.TryGetValue(me, out var own)
            || own.StationId >= 0 || own.ParentId >= 0 || own.SectorId < 0
            || !TryCommandTarget(command, out short targetSector, out _) || targetSector < 0) return false;
        return true;
    }

    /// <summary>P761b — the ship's accepted-command text, the native
    /// <c>CurrentCommandText(pship)</c> (<c>WinTrek/teampane.cpp:1660-1676</c>):
    /// <c>szVerb</c> plus " " + the target's model name, or just the verb when
    /// the slot has no target. Empty when the slot is unset (<c>c_cidNone</c>) or
    /// carries an id outside native's <c>[0, c_cidMax)</c> verb table
    /// (<c>Igc/common.cpp:41-52</c>) — the same empty string native returns from
    /// its <c>!LegalCommand</c> guard.</summary>
    public string AcceptedCommandText(short shipId)
    {
        // P761c — the OWN ship's accepted text comes from the client-local
        // MyAcceptedCommand, exactly like native (the server never echoes an
        // ORDER_CHANGE back to the commanded ship; appmsg.cpp:1838). The other
        // ships' text comes from the relayed entity slot.
        if (shipId == MyShipId)
            return MyAcceptedCommand is { } mine
                ? OrderChange.AcceptedCommandText(mine.CommandId,
                    mine.TargetId == Na ? null : TargetNameFor((short)mine.TargetType, mine.TargetId))
                : "";
        return _ships.TryGetValue(shipId, out var ship)
            ? OrderChange.AcceptedCommandText(ship.AcceptedCommandId,
                ship.AcceptedTargetType is { } type
                    ? TargetNameFor(type, ship.AcceptedTargetId)
                    : null)
            : "";
    }

    /// <summary>The model name of a command target, or null when the id does not
    /// resolve in this client's tables (native <c>GetModelName(NULL)</c> → the
    /// bare-verb branch). Reuses <see cref="TryCommandTarget"/>'s per-type name
    /// resolution.</summary>
    public string? TargetNameFor(short objectType, short objectId)
        => TryCommandTarget(
                new QueuedCommandState(OrderChange.CidNone, (IgcObjectType)objectType, objectId),
                out _, out string name)
            ? name
            : null;

    private void Apply(OrderChange order)
    {
        // P761b — native applies ORDER_CHANGE to ANY ship in the client core
        // (clintlib/appmsg.cpp:1831-1855: `if (pship != m_ship)
        // pship->SetCommand(...)`); the server forwards every accepted-command
        // change to the whole side (FedSrv/FedSrv.CPP:13695-13732). Storing the
        // slot on the ship entity is what lets the team pane's OBJECTIVE column
        // sort by command text (CurrentCommandText, WinTrek/teampane.cpp:1660-1676).
        // P761c — NEVER write the entity slot for the OWN ship: native's client
        // skips `pship == m_ship` (appmsg.cpp:1838), and an echo would wipe a
        // station order's locally-set target. Own text reads MyAcceptedCommand.
        if (order.Command == OrderChange.CmdAccepted && order.ShipID != MyShipId
            && _ships.TryGetValue(order.ShipID, out var commanded))
        {
            commanded.AcceptedCommandId = order.CommandId;
            commanded.AcceptedTargetType = order.ObjectID == Na ? null : (short)order.ObjectType;
            commanded.AcceptedTargetId = order.ObjectID;
        }
        if (order.ShipID != MyShipId) return;
        // P1137 — a waypoint order's buoy id is unique per SENDER, so a slot that
        // keeps naming the same target as a slot that already knows the sender
        // keeps that provenance (the native accepted→current copy,
        // WinTrek.cpp:10408-10412, carries the whole command).
        QueuedCommandState WithKnownSender(QueuedCommandState next, QueuedCommandState? previous) =>
            previous is { } p && p.TargetType == next.TargetType && p.TargetId == next.TargetId
                ? next with { SenderId = p.SenderId } : next;
        if (order.Command == OrderChange.CmdAccepted)
        {
            // P1145 item 2 — this slot write REPLACES the accepted command, so the
            // replaced order's received buoy is released after the assignment
            // exactly like ClearAcceptedCommand (ReleaseCommandBuoy keeps a buoy
            // still named by a sibling slot). Pre-fix this path skipped the release,
            // so the replaced accepted order's provenance entry stayed for good.
            var replacedAccepted = MyAcceptedCommand;
            MyAcceptedCommand = order.CommandId == OrderChange.CidNone ? null
                : WithKnownSender(new QueuedCommandState(order.CommandId, order.ObjectType, order.ObjectID),
                    MyAcceptedCommand);
            ReleaseCommandBuoy(replacedAccepted);
        }
        else if (order.Command == OrderChange.CmdCurrent)
        {
            // HUD-8b — the current target command slot (WinTrek.cpp:8838-8844:
            // SetTarget sends command=c_cmdCurrent; objectID=NA clears it).
            // P1145 item 2 — same release for the replaced current command.
            var replacedCurrent = MyCurrentCommand;
            MyCurrentCommand = order.ObjectID == Na
                ? null
                : WithKnownSender(new QueuedCommandState(order.CommandId, order.ObjectType, order.ObjectID),
                    MyAcceptedCommand);
            ReleaseCommandBuoy(replacedCurrent);
        }
    }
}
