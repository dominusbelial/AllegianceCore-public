using Allegiance.Core;
using Allegiance.Core.Wire;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    /// <summary>
    /// P425 — select the COMMANDEE: the same-side ship/drone the local player is
    /// commanding, stored in the separate <see cref="_commandee"/> slot (DISTINCT
    /// from the target reticle <see cref="_autoTarget"/> — a drone order needs
    /// two selections at once: who to command AND what to order them at). Rather
    /// than build a new candidate-gathering system, it reuses the exact same-side
    /// machinery the P415 friendly-ship keys use (<see cref="GatherSectorCandidates"/>
    /// + <see cref="FilterCandidates"/> + <see cref="StepCycle"/> with
    /// <see cref="TargetRelation.Friendly"/>, ships only), which already gathers
    /// and side-classifies every same-side ship. First press = nearest friendly
    /// ship; repeats cycle through same-side ships and wrap — the P415 shape.
    /// A friendly ship here may be an NPC drone (the interesting case) or another
    /// same-side peer; the specific ORDER issued later is gated on the commandee's
    /// role + the target's kind by <see cref="CommandOrderResolver"/>.
    /// </summary>
    private void SelectCommandee(bool cycle)
    {
        var world = _session.World;
        if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own)) return;
        if (!TryOwnPose(out var pos, out var orient, out _)) return;
        List<CandidateObject> objs;
        lock (_session.Gate)
            objs = GatherSectorCandidates(world.Ships, world.Warps, world.Stations, world.Asteroids,
                                          me, own.SectorId, ShipRoleBits, StationRoleBits);
        var filtered = FilterCandidates(objs, world.MySideId, me, pos,
                                        new TargetFilterSpec(TargetRelation.Friendly));
        if (filtered.Count == 0)
        {
            _commandGroup.Clear();
            _commandee = null;
            ClearWingRecipient();
            Console.WriteLine("[monogame] commandee: no friendly ship to command in sector");
            return;
        }
        var picked = cycle ? StepCycle(filtered, _commandee) : filtered[0];
        _commandGroup.Clear();
        _commandee = picked;
        ClearWingRecipient();
        Console.WriteLine($"[monogame] commandee: {picked.Name} (ship #{picked.Id})");
    }

    /// <summary>Issue the role/target's default command through native command
    /// chat (WinTrek/console.cpp:1450-1504). The recipient acknowledges its own
    /// queued slot; the server validates drone capabilities and target legality.</summary>
    private void TryIssueOrderToSingleCommandee()
    {
        var world = _session.World;
        if (_commandee is not { } cmd)
        {
            Console.WriteLine("[monogame] issue order: no commandee selected (cycle a friendly ship with the commandee key)");
            return;
        }
        if (_autoTarget is not { } tgt)
        {
            Console.WriteLine("[monogame] issue order: no target selected (point the reticle / T-cycle an asteroid)");
            return;
        }

        // The commandee's hull role bits come from the same ShopCatalog the P415
        // keys read (HabmCapabilities) — the client-side mirror of the server's
        // c_habmBuilder gate, so an obviously-illegal order is refused HERE first.
        short roleBits;
        bool commandeeOnParent;
        bool commandeeIsLayer;
        short? builderAbm;
        lock (_session.Gate)
        {
            if (!world.Ships.TryGetValue(cmd.Id, out var ent))
            {
                Console.WriteLine($"[monogame] issue order: commandee {cmd.Name} (#{cmd.Id}) no longer known — reselect");
                return;
            }
            roleBits = ShipRoleBits(ent.HullId);
            commandeeOnParent = ent.ParentId != -1;   // native m_pshipParent != NULL
            commandeeIsLayer = ShipIsLayer(ent.HullId);
            builderAbm = BuilderOrdersAbm(ent.HullId);
        }

        // P757 — the target profile for the full native GetDefaultOrder table
        // (Igc/shipIGC.h:2071-2161): side relationship + the target's
        // hull/station/probe capabilities, resolved from the same client-side
        // catalogues the rest of the commander UI reads.
        CommandTargetProfile profile;
        lock (_session.Gate) profile = BuildTargetProfile(world, tgt);
        var order = CommandOrderResolver.ResolveDefaultOrder(roleBits, commandeeIsLayer, commandeeOnParent, profile, builderAbm);
        if (order is not { } o)
        {
            Console.WriteLine($"[monogame] issue order: no applicable order for commandee {cmd.Name} (#{cmd.Id}) + target {tgt.Name} ({tgt.Kind}#{tgt.Id})");
            return;
        }

        // HUD-10 — a verb chosen on the native command bar overrides the
        // role/target default for this order (console.cpp:1276 SetVerb).
        short command = _commandVerb != 0 ? _commandVerb : o.CommandId;
        lock (_session.Gate)
        {
            _commanderBuildOrders.Cancel(cmd.Id);
            if (command == Allegiance.Core.Wire.OrderChange.CidBuild)
                command = _commanderBuildOrders.Begin(world, cmd.Id, o.ObjectId);
        }
        _session.SendChat("", Allegiance.Core.Sim.ChatTarget.Individual, oidRecipient: cmd.Id,
            commandId: command, otTarget: (short)o.ObjectType, oidTarget: o.ObjectId);
        Console.WriteLine($"[monogame] order: {OrderLabel(command)} at {tgt.Name} (#{tgt.Id}) issued to {cmd.Name} (#{cmd.Id}) (CHAT recipient={cmd.Id} commandID={command} {o.ObjectType}/{o.ObjectId})");
        _sound?.PlayAutopilotEngage();
    }

    /// <summary>P425 — a short human label for a <see cref="OrderChange"/> command
    /// id, for the issue-order console line.</summary>
    private static string OrderLabel(short commandId) => commandId switch
    {
        Allegiance.Core.Wire.OrderChange.CidBuild => "BUILD",
        Allegiance.Core.Wire.OrderChange.CidMine => "MINE",
        Allegiance.Core.Wire.OrderChange.CidAttack => "ATTACK",
        Allegiance.Core.Wire.OrderChange.CidDefend => "DEFEND",
        Allegiance.Core.Wire.OrderChange.CidGoto => "GOTO",
        Allegiance.Core.Wire.OrderChange.CidPickup => "PICKUP",
        _ => $"commandID={commandId}",
    };

}
