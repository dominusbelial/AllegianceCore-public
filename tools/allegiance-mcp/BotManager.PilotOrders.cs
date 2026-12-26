using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>AP1D — the AI pilot obeys the persons of its side (port addition). They order it as they order a bot: a chat with a command that the
/// server queues (WinTrek.cpp:4860-4890, here <c>Server.ShipCommands.cs</c>). The pilot answers in the player's place as native's accept and
/// reject keys do (WinTrek.cpp:10583-10623, 10659-10712) and flies the order with <see cref="DriveCommanderOrder"/>, before any key moment.
/// Only orders that move the ship count: an order cannot spend money, give away the command or leave the ship. Bots keep the place their orders
/// had: between two key moments, and never against a person's.</summary>
internal sealed partial class BotManager
{
    private const short VoiceAffirmative = 1178, VoiceNegative = 1185;   // sounddef.mdl:458, :465
    private readonly PilotOrders _playerOrders = new();

    private sealed partial class ActiveBot
    {
        /// <summary>The AI pilot's; null for every other bot.</summary>
        public PilotOrders? Orders;
        public QueuedCommandState? JudgedOrder;
        /// <summary>The enemy base a bomber was flying to when it was handed over.</summary>
        public short LedBase = -1;
    }

    /// <summary>The AI pilot's part of <see cref="HandleOrders"/>.</summary>
    private void HandlePilotOrders(ActiveBot bot, ConnectionSession cs, PilotOrders orders, double now)
    {
        QueuedCommandState? pending;
        bool ours = false, person = false, possible = false;
        string giver = "";
        PilotOrders.Order order = default;
        lock (cs.Gate)
        {
            var world = cs.World;
            pending = world.MyQueuedCommand;
            if (orders.Open is { } open && !OnOurSide(world, bot, open.Command.SenderId)) EndPilotOrder(bot, cs, "its giver is no longer on our side");
            if (orders.Next is { } waits && !OnOurSide(world, bot, waits.Command.SenderId)) orders.DropNext();
            if (pending is { } asked && asked != bot.JudgedOrder && world.Ships.TryGetValue(asked.SenderId, out var sender))
            {
                ours = OnOurSide(world, bot, asked.SenderId);
                person = HeroPerson(world, sender);
                giver = sender.CharacterName ?? $"ship {asked.SenderId}";
                order = new(Plain(world, bot, asked), giver);
                possible = ours && CanObey(world, bot, order.Command);
            }
        }
        if (pending is null) bot.JudgedOrder = null;
        else if (pending != bot.JudgedOrder)
        {
            bot.JudgedOrder = pending;
            bool take = ours && possible && (person || orders is { Open: null, Next: null });
            // Accepting or rejecting frees the server's slot, exactly as the player's two keys do. The accepted one is on the player's screen
            // from then on, also after taking over.
            lock (cs.Gate)
                if (bot.Lease!.Valid && cs.World.MyQueuedCommand == pending)
                {
                    if (!take) cs.World.RejectQueuedCommand(answer: false);
                    else if (cs.World.AcceptQueuedCommand(answer: false) is null) take = false;
                }
            if (take) cs.SendOrderChange(bot.ShipId, pending.Value.CommandId, OrderChange.CmdQueued, pending.Value.TargetType, pending.Value.TargetId);
            else cs.SendOrderChange(bot.ShipId, OrderChange.CidNone, OrderChange.CmdQueued);
            if (ours && person && orders.MayAnswer(pending.Value.SenderId, now))
                cs.SendChat(take ? "Affirmative." : "Negative.", ChatTarget.Individual, pending.Value.SenderId, voiceOver: take ? VoiceAffirmative : VoiceNegative);
            Console.WriteLine($"[ai-pilot] order from {(person ? "a person" : "a bot")} (ship {pending.Value.SenderId}): command={pending.Value.CommandId} target={pending.Value.TargetType}#{pending.Value.TargetId} {(take ? "taken" : "refused")}");
            if (take && person)
            {
                var before = orders.Open;
                orders.Take(order, now);
                if (before != orders.Open) BeginPilotOrder(bot);
            }
            else if (take) (bot.OrderedCommand, bot.OrderedTargetId, bot.OrderedWarpOrigin) = (order.Command, null, null);
        }
        if (orders.Step(now)) BeginPilotOrder(bot);
        else if (orders.Next is not null && orders.Open is null) bot.TargetId = null;
    }

    private static bool OnOurSide(ClientWorld world, ActiveBot bot, short giver) =>
        giver != bot.ShipId && world.Ships.TryGetValue(giver, out var ship) && ship.SideId == bot.Side;

    /// <summary>"Default" in plain words: attack what is an enemy's, go to everything else.</summary>
    private static QueuedCommandState Plain(ClientWorld world, ActiveBot bot, QueuedCommandState order)
    {
        if (order.CommandId != OrderChange.CidDefault) return order;
        short? side = order.TargetType switch
        {
            IgcObjectType.Ship when world.Ships.TryGetValue(order.TargetId, out var ship) => ship.SideId,
            IgcObjectType.Station when world.Stations.TryGetValue(order.TargetId, out var station) => station.SideId,
            _ => null,
        };
        bool enemy = side is >= 0 and var other && other != bot.Side && !world.AreAllied(bot.Side, other);
        return order with { CommandId = enemy ? OrderChange.CidAttack : OrderChange.CidGoto };
    }

    /// <summary>An order that moves the ship, that this ship can carry out, at a place it can reach.</summary>
    private static bool CanObey(ClientWorld world, ActiveBot bot, QueuedCommandState order)
    {
        if (!world.Ships.TryGetValue(bot.ShipId, out var me) || me.ParentId >= 0 || Catalog.IsLifepodHull(me.HullId)) return false;
        bool known = order.CommandId switch
        {
            OrderChange.CidGoto or OrderChange.CidDefend => order.TargetType is IgcObjectType.Ship or IgcObjectType.Station or IgcObjectType.Asteroid
                or IgcObjectType.Warp or IgcObjectType.Buoy,
            OrderChange.CidAttack => order.TargetType is IgcObjectType.Ship or IgcObjectType.Station,
            OrderChange.CidRepair => HasNanite(bot),
            OrderChange.CidPickup => order.TargetType == IgcObjectType.Ship,
            _ => false,
        };
        return known && StillThere(world, bot, order, out short sector) && Reaches(world, me, sector);
    }

    private static bool Reaches(ClientWorld world, ShipEntity me, short sector)
    {
        short from = me.StationId >= 0 && world.Stations.TryGetValue(me.StationId, out var home) ? home.ClusterId : me.SectorId;
        return from == sector || from >= 0 && world.Graph?.FindShortestPath(from, sector) is { Count: >= 2 };
    }

    /// <summary>The order still makes sense: its target exists, and what native allows for it (Igc/shipIGC.h:1604-1717) holds.</summary>
    private static bool StillThere(ClientWorld world, ActiveBot bot, QueuedCommandState order, out short sector)
    {
        if (!world.TryCommandTarget(order, out sector, out _) || sector < 0 || !world.LegalQueuedCommand(order)) return false;
        if (order.TargetType != IgcObjectType.Ship) return true;
        var ship = world.Ships[order.TargetId];
        return ship.StationId < 0 && Catalog.IsLifepodHull(ship.HullId) == (order.CommandId == OrderChange.CidPickup);
    }

    private static void BeginPilotOrder(ActiveBot bot)
    {
        ForgetOrderedFlight(bot);
        var order = bot.Orders!.Open!.Value;
        Console.WriteLine($"[ai-pilot] carries out command={order.Command.CommandId} target={order.Command.TargetType}#{order.Command.TargetId} from ship {order.Command.SenderId}");
    }

    private static void ForgetOrderedFlight(ActiveBot bot)
    {
        bot.OrderedCommand = null;
        bot.OrderedTargetId = bot.TargetId = null;
        bot.OrderedWarpOrigin = null;
    }

    private static void EndPilotOrder(ActiveBot bot, ConnectionSession cs, string why)
    {
        bot.Orders!.End();
        ForgetOrderedFlight(bot);
        lock (cs.Gate) if (bot.Lease!.Valid && bot.Orders.Next is null) cs.World.ClearAcceptedCommand();
        cs.SendOrderChange(bot.ShipId, OrderChange.CidNone, OrderChange.CmdAccepted);
        Console.WriteLine($"[ai-pilot] order ends: {why}");
    }

    /// <summary>Before each pass, for a person's order: is it over? True while it stands, then no key moment is chosen.</summary>
    private static bool KeepPilotOrder(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (bot.Orders is not { Open: { } order } orders) return false;
        string? over = null;
        lock (cs.Gate)
        {
            var command = order.Command;
            var world = cs.World;
            if (!world.Ships.TryGetValue(bot.ShipId, out var me)) return true;
            if (me.StationId < 0) orders.Flown = true;
            if (Catalog.IsLifepodHull(me.HullId)) over = "the ship is lost";
            else if (me.ParentId >= 0) over = "in a turret";
            else if (DockedWhereSent(bot, cs)) over = "docked where it was sent";
            else if (!StillThere(world, bot, command, out short sector))
            {
                if (double.IsNaN(orders.GoneSince)) orders.GoneSince = now;
                if (now - orders.GoneSince >= PilotOrders.TargetGone) over = "nothing left to do there";
            }
            else
            {
                orders.GoneSince = double.NaN;
                if (command is { CommandId: OrderChange.CidGoto, TargetType: not IgcObjectType.Station } && me.SectorId == sector && me.Latest is { } pose
                    && TargetPlace(world, command) is { } place && (place - pose.Position).Length() < GotoWarpHoldBrake)
                { if (double.IsNaN(orders.ThereSince)) orders.ThereSince = now; }
                else orders.ThereSince = double.NaN;
                if (now - orders.ThereSince >= PilotOrders.HoldPlace) over = "it was there long enough";
                // A siege may take long; everything else is not for ever.
                if (command is not { CommandId: OrderChange.CidAttack, TargetType: IgcObjectType.Station } && now - orders.Since >= PilotOrders.LongestDuty) over = "long enough";
            }
        }
        if (over is null) return true;
        EndPilotOrder(bot, cs, over);
        return false;
    }

    /// <summary>Asked in every pass: the pilot launches again in the pass in which it finds itself in a hangar, so the ship may be there for a tenth of a second only.</summary>
    private static bool DockedWhereSent(ActiveBot bot, ConnectionSession cs)
    {
        if (bot.Orders is not { Flown: true, Open.Command: { CommandId: OrderChange.CidGoto, TargetType: IgcObjectType.Station } command }) return false;
        lock (cs.Gate) return cs.World.Ships.TryGetValue(bot.ShipId, out var me) && me.StationId == command.TargetId;
    }

    private static Vector3? TargetPlace(ClientWorld world, QueuedCommandState order) => order.TargetType switch
    {
        IgcObjectType.Ship when world.Ships.TryGetValue(order.TargetId, out var ship) => ship.Latest?.Position,
        IgcObjectType.Asteroid when world.Asteroids.TryGetValue(order.TargetId, out var rock) => Vec3(rock.Position),
        IgcObjectType.Warp when world.Warps.TryGetValue(order.TargetId, out var warp) => Vec3(warp.Position),
        IgcObjectType.Buoy when world.TryCommandBuoy(order, out var buoy) => Vec3(buoy.Position),
        _ => null,
    };

    /// <summary>True when a person's order has the controls this tick.</summary>
    private bool TryDrivePilotOrder(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (bot.Orders is not { Open: { } order } orders) return false;
        var command = order.Command;
        short sector = CsSector(cs);
        if (command.CommandId == OrderChange.CidPickup)
        {
            if (sector < 0 || !TryCsPose(cs, bot.ShipId, out var at, out var facing)) return true;
            short there;
            lock (cs.Gate) there = cs.World.Ships.TryGetValue(command.TargetId, out var pod) ? pod.SectorId : (short)-1;
            if (there != sector) return FlyToSector(bot, cs, sector, there);
            return FetchPod(bot, cs, command.TargetId, at, facing, now, now - orders.Since, PilotOrders.LongestDuty) || Finished();
        }
        if (command.TargetType == IgcObjectType.Buoy)   // a point on the map; the bots' own order code does not know it
        {
            short there = -1;
            Vector3? place;
            lock (cs.Gate) { place = TargetPlace(cs.World, command); if (cs.World.TryCommandBuoy(command, out var buoy)) there = buoy.ClusterId; }
            if (place is not { } point || sector < 0) return true;   // gone: KeepPilotOrder ends it in a moment
            if (there != sector) return FlyToSector(bot, cs, sector, there);
            bot.TargetId = null;
            CombatFlyTo(bot, point, GotoObjectHoldArrival, GotoObjectHoldBrake, 0);
            bot.LastCluster = sector;
            return true;
        }
        if (bot.OrderedCommand is null) (bot.OrderedCommand, bot.OrderedWarpOrigin) = (command, null);
        bool flew = DriveCommanderOrder(bot, now);
        return bot.OrderedCommand is null ? Finished() : flew || Finished();   // done, or it cannot be done any more

        bool Finished() { EndPilotOrder(bot, cs, "done"); return false; }
    }

    private bool FlyToSector(ActiveBot bot, ConnectionSession cs, short sector, short goal)
    {
        List<short>? path;
        lock (cs.Gate) path = goal < 0 ? null : cs.World.Graph?.FindShortestPath(sector, goal);
        bot.TargetId = null;
        if (path is not { Count: >= 2 } || !TransitWarp(cs, bot, sector, path[1])) return true;   // no way now: KeepPilotOrder's clock runs
        bot.LastCluster = sector;
        return true;
    }

    /// <summary>For the player's screen, and for the moment the player takes over.</summary>
    private static PilotOrder? ShownOrder(ActiveBot bot, ConnectionSession cs)
    {
        if ((bot.Orders?.Open ?? bot.Orders?.Next) is not { } order) return null;
        string target;
        lock (cs.Gate) if (!cs.World.TryCommandTarget(order.Command, out _, out target) || string.IsNullOrWhiteSpace(target)) target = order.Command.TargetType.ToString().ToLowerInvariant();
        return new(order.Command, order.Giver, OrderChange.AcceptedCommandText(order.Command.CommandId, target));
    }

    /// <summary>A bomber that is handed over in flight goes on to the base it was flying to, and with it the wing that follows it: the nearest one
    /// behind the aleph ahead. The caller holds the gate.</summary>
    private static short BaseAhead(ConnectionSession cs, ShipEntity me, short side)
    {
        if (me.StationId >= 0 || me.SectorId < 0 || !FliesBomber(me.HullId) || me.Latest is not { } pose) return -1;
        var world = cs.World;
        short next = -1;
        float best = 0.8f;   // about 35 degrees
        if (pose.Velocity.Length() > 20f && TryBuildWarpDestMap(cs, out var exits))
            foreach (short to in exits.Values.Distinct())
                if (TryFindWarpTo(cs, me.SectorId, to, exits, out var mouth, out _) && (mouth - pose.Position) is var way && way.Length() > 1f
                    && way * pose.Velocity / (way.Length() * pose.Velocity.Length()) is var along && along > best) (best, next) = (along, to);
        short found = -1;
        int hops = int.MaxValue;
        foreach (var s in world.Stations.Values)
        {
            if (s.SideId < 0 || s.SideId == side || world.AreAllied(side, s.SideId)) continue;
            if (s.ClusterId == me.SectorId) return s.StationId;
            if (next < 0) continue;
            int far = next == s.ClusterId ? 1 : world.Graph?.FindShortestPath(next, s.ClusterId) is { Count: >= 2 } path && !path.Contains(me.SectorId) ? path.Count : int.MaxValue;
            if (far < hops || far == hops && far < int.MaxValue && s.StationId < found) (hops, found) = (far, s.StationId);
        }
        return found;
    }

    /// <summary>AP1D — the clock that all programs and all computers of a game share: the server's. Before it is measured, the computer's own.</summary>
    internal static double SharedClock(ConnectionSession cs) => cs.World.ServerClock is { Measured: true } clock
        ? clock.ServerTimeMs(Environment.TickCount64) / 1000.0 : (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
}
