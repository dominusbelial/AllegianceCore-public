using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

internal sealed partial class BotManager
{
    // P1156b2 — the commander beside the humans (HumanSideCommand). Runs on the research thread, which is also the one
    // that spends, so a pass never spends on an older answer than its own.
    private readonly HumanSideCommand? _humanSideCommand;
    private readonly Dictionary<ConnectionSession, (long Generation, short Human)> _handedOver = new();
    private bool _humanCommandLogged;
    private double _nextHandOver;
    private (long Generation, short Ship) _toldHowToCommand = (-1, -1);

    /// <summary>A human commands the human side, or left it a moment ago.</summary>
    internal bool HumanSideCommanded => _humanSideCommand is { HumanCommands: true };

    /// <summary>False only for the humans' side with <c>--ai-commander off</c>.</summary>
    private bool HasBotCommander(short side) => _humanSideCommand is not { Option: AiCommander.Off } || side != _humansVsAi!.HumanSide;

    /// <summary>Straight from the commander's own world, for the moment before it spends.</summary>
    private bool HumanTookCommand(ClientWorld world, short side) => _humanSideCommand is not null && side == _humansVsAi!.HumanSide
        && ViewHumanSide(world, side, null) is { Delegated: false, Leader: { } leader } view && view.Humans.ContainsKey(leader);

    private static HumanSideCommand.View ViewHumanSide(ClientWorld world, short side, short? commander)
    {
        var humans = new Dictionary<short, string>();
        if (world.BotLoginShips is not { } bots) return new(null, humans, commander, false);
        foreach (var ship in world.Ships.Values)
            if (ship.Player is { IsHuman: true } player && player.ISide == side && !bots.Contains(ship.ShipId))
                humans[ship.ShipId] = player.CharacterName;
        short? leader = world.TeamLeaderShipIdFor(side);
        // A leader who is neither a known bot nor a known human is one whose PLAYERINFO is still on its way.
        if (leader is { } id && !bots.Contains(id) && !humans.ContainsKey(id)) leader = null;
        bool delegated = leader is { } human && humans.ContainsKey(human)
            && world.AutoDonateTargetByShipId.TryGetValue(human, out short target) && bots.Contains(target);
        return new(leader, humans, commander, delegated);
    }

    private void TickHumanSideCommand()
    {
        if (_humanSideCommand is not { } command || _humansVsAi is not { } mode) return;
        short side = mode.HumanSide;
        ConnectionSession? commander;
        lock (_commanders) _commanders.TryGetValue(side, out commander);
        if (commander is { IsDisposed: true } or { Lost: true } or { Reconnecting: true }) commander = null;
        ConnectionSession[] team;
        lock (_gate) team = [.. _bots.Where(b => IsParticipating(b) && b.Side == side && b.Cs is not null).Select(b => b.Cs!)];
        if (commander is not null) team = [commander, .. team];
        foreach (var left in _handedOver.Keys.Where(p => !team.Contains(p)).ToArray()) _handedOver.Remove(left);
        if (team.Length == 0) return;

        HumanSideCommand.View view;
        long generation;
        lock (team[0].Gate)
        {
            var world = team[0].World;
            if (!world.WorldReady) return;
            generation = world.MissionGeneration;
            view = ViewHumanSide(world, side, commander?.World.MyShipId);
        }
        double now = Now();
        short? next = command.Update(view, now);
        if (commander is not null && command.HumanCommands)
        {
            // The research loop leaves this side alone now, so its two chores are done here.
            ReadyResearchPeer(commander);
            commander.SendPing();
        }
        if (command.HumanCommands != _humanCommandLogged) SwitchHumanSideCommand(command, view, side, commander);
        if (command.HumanCommands && view.Leader is { } leader && view.Humans.ContainsKey(leader))
            foreach (var peer in team) DonateToHumanLeader(peer, peer == commander, leader, generation);
        if (next is { } to && now >= _nextHandOver && view.Leader is { } from)
        {
            _nextHandOver = now + 2;    // until the server's answer is seen
            foreach (var peer in team) GiveCommand(peer, side, from, to, view.Humans.ContainsKey(to));
        }
        foreach (var peer in team) VoteOnMutiny(peer, command, view);
        if (commander is not null && command.Option == AiCommander.Auto && !command.HumanCommands && view.Humans.Count > 0
            && view.Leader is { } bot && !view.Humans.ContainsKey(bot))
            TellHowToCommand(commander, view.Humans.Keys.Max(), generation);
    }

    private void SwitchHumanSideCommand(HumanSideCommand command, HumanSideCommand.View view, short side, ConnectionSession? commander)
    {
        _humanCommandLogged = command.HumanCommands;
        if (command.HumanCommands)
            lock (_researchGate)
            {
                if (_research.Remove(side, out var stopped)) stopped.ReleaseReservations();
                RemoveResearchTactics(side);
            }
        if (commander is null || view.Leader is not { } leader) return;
        Console.WriteLine($"[ai-commander] side={side} {(command.HumanCommands ? "steps aside for a human" : "runs the economy")}"
            + $" leader={leader} humans={view.Humans.Count}");
        if (!command.HumanCommands)
            commander.SendChat("I run research and building again.", ChatTarget.Team);
        else if (view.Humans.ContainsKey(leader))
            commander.SendChat("You are in command, and I stop building and buying. To give me the economy, donate your money to me automatically.",
                ChatTarget.Individual, oidRecipient: leader);
    }

    /// <summary>Whoever still donates to a bot would count as a vote for that bot as leader
    /// (FedSrv.CPP:5560-5658), and enough of them would take command from the human.</summary>
    private void DonateToHumanLeader(ConnectionSession peer, bool commander, short human, long generation)
    {
        lock (peer.Gate)
        {
            var world = peer.World;
            if (world.MissionGeneration != generation || world.Mission?.Stage != MissionStageMessage.StageStarted
                || world.MyShipId is not { } me || _handedOver.GetValueOrDefault(peer, (-1, (short)-1)) == (generation, human)) return;
            _handedOver[peer] = (generation, human);
            bool donates = world.AutoDonateTargetByShipId.TryGetValue(me, out short target);
            if (donates && target == human || !donates && !commander) return;      // a wingman saving for its ship may go on
            peer.SendAutoDonate(human, commander ? Math.Max(0, world.MyMoney ?? 0) : 0);
        }
    }

    private static void GiveCommand(ConnectionSession peer, short side, short leader, short to, bool toHuman)
    {
        lock (peer.Gate)
        {
            if (peer.World.MyShipId != leader || peer.World.TeamLeaderShipIdFor(side) != leader) return;
            // Command alone leaves the new leader donating to the old one; a leader may end that (FedSrv.CPP:5531-5553).
            if (toHuman && peer.World.AutoDonateTargetByShipId.ContainsKey(to)) peer.SendAutoDonate(to, -1);
            peer.SendSetTeamLeader(side, to);
            Console.WriteLine($"[ai-commander] side={side} ship {leader} gives command to {(toHuman ? "human" : "commander bot")} ship {to}");
        }
    }

    private static void VoteOnMutiny(ConnectionSession peer, HumanSideCommand command, HumanSideCommand.View view)
    {
        lock (peer.Gate)
            if (peer.World.ActiveBallot is { MutinyBy: { } by } ballot && command.AgreesToMutiny(view, by)) peer.SendVote(ballot.BallotId, true);
    }

    private void TellHowToCommand(ConnectionSession commander, short human, long generation)
    {
        lock (commander.Gate)
        {
            if (commander.World.Mission?.Stage != MissionStageMessage.StageStarted || _toldHowToCommand == (generation, human)) return;
            _toldHowToCommand = (generation, human);
            commander.SendChat("I run research and building. To command yourself, type #mutiny in the chat.", ChatTarget.Individual, oidRecipient: human);
        }
    }
}
