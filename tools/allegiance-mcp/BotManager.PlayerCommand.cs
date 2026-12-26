using System.Text.Json.Serialization;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>AC1 — who commands the player's side from now on. <paramref name="Orders"/>: what the player told miners and builders that still
/// holds when the bot commander takes over.</summary>
internal sealed record PlayerCommand(bool Player, DroneOrder[]? Orders = null);
/// <summary>AC1 — an order of the player to a miner or builder; the target is -1 for a place in space.</summary>
public readonly record struct DroneOrder(short Ship, short Command, short TargetType, short TargetId);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PlayerCommand))]
internal sealed partial class PlayerCommandJson : JsonSerializerContext;

/// <summary>
/// AC1 — the player takes the command of a skirmish and hands it back during the battle. Each side has one commander seat: while the player
/// has it, the side's bot commander is parked and spends and orders nothing; handing back resumes that same commander. The money and the
/// server's team leader follow with the ordinary messages (FedSrv/FedSrv.CPP:5516-5658 donations, :7624-7687 leader).
/// </summary>
internal sealed partial class BotManager
{
    /// <summary>How a bot commander is named; the game finds it by this to give it the command.</summary>
    internal static string CommanderName(short side) => $"research-cmd{side}-";

    private readonly string? _localPilotName = DriverEnvironment.Get("ALLEGIANCE_LOCAL_PILOT");
    /// <summary>0 until the seat moved for the first time; until then every match runs exactly as before AC1.</summary>
    private volatile int _commandMoves;
    private double _nextCommandSettle;
    // Under _researchGate:
    private readonly Dictionary<short, ResearchCommander> _parkedCommanders = [];
    private readonly Dictionary<short, DroneOrder[]> _playerRan = [];
    // By peer: when it last asked the server for its part of the change. Under its own lock.
    private readonly Dictionary<ConnectionSession, long> _settleAsked = [];

    /// <summary>When this returns with the player in command, no purchase and no order of the bot commander can follow.</summary>
    internal void SetPlayerCommands(PlayerCommand command)
    {
        lock (_researchGate)
        {
            if (command.Player == !string.IsNullOrEmpty(_humanCommanderName) || string.IsNullOrEmpty(_localPilotName)) return;
            _humanCommanderName = command.Player ? _localPilotName : "";
            _commandMoves++;
            if (_humanCommandSide is >= 0 and var side)
            {
                if (command.Player) ParkCommander((short)side);
                else _playerRan[(short)side] = command.Orders ?? [];
            }
        }
        Console.WriteLine($"[human-commander] side={_humanCommandSide} {(command.Player ? "the player commands" : "the bot commander commands")}");
    }

    /// <summary>Under <see cref="_researchGate"/>, which every purchase and order of the commander is made under.</summary>
    private void ParkCommander(short side)
    {
        if (_research.Remove(side, out var stopped)) { stopped.ReleaseReservations(); _parkedCommanders[side] = stopped; }
        RemoveResearchTactics(side);
    }

    /// <summary>The parked commander goes on where it stopped; the research loop still checks that it belongs to this match.</summary>
    private void UnparkCommander(short side)
    {
        if (_parkedCommanders.Remove(side, out var parked)) _research.TryAdd(side, parked);
    }

    private void ResumeAfterPlayer(short side, ResearchCommander commander, ResearchCommander.Snapshot world, int initialMiners)
    {
        if (world.Started && _playerRan.Remove(side, out var orders)) commander.Resume(world, orders, initialMiners);
    }

    /// <summary>The player's order to this bot still holds. It does so while the player commands and after handing back, until it is done.</summary>
    private bool ObeysPlayer(ActiveBot bot) => bot.OrderedCommand is { } order && (HumanCommands(bot.Side) || bot.PlayerOrder == order);

    /// <summary>For the bot commander: this pilot is still busy with what the player ordered.</summary>
    private static bool BusyForPlayer(ActiveBot bot)
    {
        if (bot.PlayerOrder is not { } order) return false;
        if (bot.OrderedCommand == order && bot.Cs is { } cs)
            lock (cs.Gate)
                if (order.TargetType switch
                {
                    IgcObjectType.Ship => cs.World.Ships.TryGetValue(order.TargetId, out var ship) && !ship.IsDead,
                    IgcObjectType.Station => cs.World.Stations.ContainsKey(order.TargetId),
                    IgcObjectType.Asteroid => cs.World.Asteroids.ContainsKey(order.TargetId),
                    _ => true,
                }) return true;
        bot.PlayerOrder = null;
        return false;
    }

    // ---- money and the server's team leader ----

    /// <summary>Decision thread: the probe and the pilots.</summary>
    private void SettleCommand(ActiveBot[] bots, double now)
    {
        if (now < _nextCommandSettle) return;
        _nextCommandSettle = now + .2;
        SettlePeer(Probe, commander: false);
        foreach (var bot in bots) if (bot.Cs is { } cs) SettlePeer(cs, commander: false, bot);
    }

    /// <summary>Research thread: the commander itself. While the player commands, the research loop leaves this side alone, so the
    /// commander's two chores are done here.</summary>
    private void TickParkedCommander()
    {
        if (_commandMoves == 0 || _humanCommandSide is not (>= 0 and var side) || !HumanCommands((short)side)) return;
        ConnectionSession? commander;
        lock (_commanders) _commanders.TryGetValue((short)side, out commander);
        if (commander is null or { IsDisposed: true } or { Lost: true } or { Reconnecting: true }) return;
        ReadyResearchPeer(commander);
        commander.SendPing();
        SettlePeer(commander, commander: true);
    }

    private void SettlePeer(ConnectionSession peer, bool commander, ActiveBot? bot = null)
    {
        lock (peer.Gate)
        {
            var world = peer.World;
            if (world.Mission?.Stage != MissionStageMessage.StageStarted || world.MySideId is not { } side || side != _humanCommandSide
                || world.MyShipId is not { } me) return;
            short player = -1;
            foreach (var ship in world.Ships.Values)
                if (ship.SideId == side && ship.CharacterName == _localPilotName) { player = ship.ShipId; break; }
            if (player < 0 || world.TeamLeaderShipIdFor(side) is not { } leader) return;
            // The order with which the player took the command can be here before the news of it.
            if (bot?.OrderedCommand is { } order && order.SenderId == player && HumanCommands(side)) bot.PlayerOrder = order;
            short? pays = world.AutoDonateTargetByShipId.TryGetValue(me, out short target) ? target : null;
            var step = SettleStep(HumanCommands(side), me, player, leader, pays, world.AutoDonateTargetByShipId.ContainsKey(player), commander);
            if (step is not { } to) return;
            lock (_settleAsked)
            {
                if (Environment.TickCount64 - _settleAsked.GetValueOrDefault(peer, long.MinValue / 2) < 700) return;   // the answer is on its way
                _settleAsked[peer] = Environment.TickCount64;
            }
            if (to == player && leader == me) peer.SendSetTeamLeader(side, player);
            // Who held the side's money gives it along, as a deposed commander does (FedSrv/fsmission.cpp:6121-6136).
            int purse = to == player && (leader == me || commander) ? Math.Max(0, world.MyMoney ?? 0) : 0;
            peer.SendAutoDonate(to, purse);
            if (purse == 0) return;
            world.ZeroOwnWallet();   // the server's echo does not debit the giver
            Console.WriteLine($"[human-commander] side={side} ship {me} gives {purse} to the player");
        }
    }

    /// <summary>To whom this bot should turn its pay now; -1: keep it; null: nothing to do. Pure.</summary>
    internal static short? SettleStep(bool playerCommands, short me, short player, short leader, short? pays, bool playerPays, bool commander)
    {
        if (playerCommands)
        {
            // Until the player's own pay has stopped, the server would send ours on to where it goes (FedSrv/fsship.cpp:1313-1326).
            if (playerPays) return null;
            if (leader == me) return player;
            if (pays == player) return null;
            return pays is not null || commander ? player : null;   // who keeps its own pay was told so by somebody
        }
        if (pays != player || leader == player) return null;
        return leader == me ? (short)-1 : leader;
    }

    private sealed partial class ActiveBot
    {
        /// <summary>AC1 — an order accepted while the player commanded.</summary>
        public QueuedCommandState? PlayerOrder;
    }
}
