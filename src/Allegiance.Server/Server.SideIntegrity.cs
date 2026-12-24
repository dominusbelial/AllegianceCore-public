using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Core.Transport;

namespace Allegiance.Server;

public sealed partial class Server
{
    // Native CheckPositionRequest: FedSrv/fsmission.cpp:4575-4649.
    // The P854 invitation gate (fsmission.cpp:4605) and squads match are the parts
    // that consult player identity (callsign + active squads), so those thread
    // name/squads into the core check. P1026 also consults the player's last side,
    // including old-player memory before a reconnect has an assigned ship.
    private DelPositionReqReason? CheckPositionRequest(Mission mission, short sideId, Ship? ship)
        => CheckPositionRequestCore(mission, sideId, ship,
            ship is not null && ConnOf(ship) is { } conn && HarnessGrantFor(conn) is not null,
            ship is not null ? ConnOf(ship) : null, null);

    private DelPositionReqReason? CheckInitialPositionRequest(ConnectionId from, string? name, Mission mission, short sideId)
        => CheckPositionRequestCore(mission, sideId, null, IsHarnessPeer(from, name), from, name);

    /// <summary>P854 — a player's callsign for the invitation match (native
    /// <c>pfsPlayer-&gt;GetName()</c>, fsside.cpp:55): the logon name when given,
    /// else the peer's recorded name. Unknown → empty string, which no callsign
    /// entry matches (native: a name-less player matches no invitation).</summary>
    private string PlayerInvitationName(ConnectionId? peer, string? name)
        => name ?? (peer is { } c && _peerNames.TryGetValue(c, out var n) ? n ?? "" : "");

    /// <summary>P854 — a player's active squad names for the squad-game invitation
    /// match (native iterates <c>pfsPlayer-&gt;GetSquadMembershipList()</c>,
    /// fsside.cpp:40-51). Anonymous/bots have none → empty (no squad entry matches).</summary>
    private IReadOnlyList<string> PlayerInvitationSquads(ConnectionId? conn)
        => conn is { } c && PeerSquads(c) is { } sq
            ? sq.Select(s => s.Name ?? "").ToArray()
            : Array.Empty<string>();

    private DelPositionReqReason? CheckPositionRequestCore(Mission mission, short sideId, Ship? ship, bool authenticatedBot,
        ConnectionId? peer, string? name)
    {
        var side = mission.Sides.FirstOrDefault(s => s.Id == sideId);
        var game = GameSettingsSafe(mission);
        // P1168b — a converted pilot who comes back has a seat in the hive and nowhere else. It was theirs before,
        // so a full team, a lock or a missing invitation does not close it.
        if (side is not null && ship?.SideId is not >= 0 && HiveSeatOf(mission, peer, name) is { } hive)
            return sideId == hive ? null : DelPositionReqReason.NoDefections;
        // P1156 — before every other rule, as native judges its bots-only team (FedSrv/FedSrv.CPP:6676-6688).
        if (side is not null && BotsOnlySide(game, sideId, peer, mission, name)) return DelPositionReqReason.BotsOnTeam0Only;
        if (side is null || !side.Active) return DelPositionReqReason.SideGone;
        // Native checks remembered last side even after a quit to the lobby,
        // then refuses requests from players still on a real side (:4583-4590).
        short lastSide = ship is not null ? LiveOf(ship)?.LastSideId ?? ship.SideId ?? SideTeamLobby
            : _oldPlayerLastSideIds.GetValueOrDefault((mission, PlayerInvitationName(peer, name)), SideTeamLobby);
        // P1168b — the last side is kept by name. It must not hold a pilot whose hive is gone, nor, in Humans vs AI,
        // another account that now has a converted pilot's name: both sides would refuse them.
        if (_zombieMode && (FindReturn(mission, peer, name) is { HiveSide: not null }
            || game is { ZombieEnabled: true, HumansVsAi: not null } && ship is null && !(peer is { } p && _botAuthenticated.Contains(p))))
            lastSide = SideTeamLobby;
        if (mission.Stage == MissionStage.Started && !game.DefectionsAllowed)
        {
            if (lastSide != SideTeamLobby && lastSide != sideId)
                return DelPositionReqReason.NoDefections;
            if (ship?.SideId is >= 0) return DelPositionReqReason.NoDefections;
        }
        if (mission.LockSides) return DelPositionReqReason.SidesLocked;
        if (mission.Stage == MissionStage.Over) return DelPositionReqReason.ServerPaused;
        // P854 — native per-side invitation gate (fsmission.cpp:4605): in a private
        // mission a player may only join a side that invited them; anything else is
        // refused with DPR_PrivateGame. Runs before the capacity/balance checks, as
        // native does (4605 precedes nNumPlayers). Exact native placement after the
        // banned-side check (4598-4602); the port has no banned mask here.
        if (mission.RequiresInvitation && !mission.IsSideInvited(sideId, PlayerInvitationName(peer, name), PlayerInvitationSquads(peer)))
            return DelPositionReqReason.PrivateGame;
        int Count(short sid) => _peerShips.Values.Count(l => ReferenceEquals(l.Ship.Mission, mission)
            && !ReferenceEquals(l.Ship, ship) && l.Ship.SideId == sid
            // P1142 E-10 — native's capacity gate counts with
            // GetCountOfPlayers(pside, false) (fsmission.cpp:4633): ghosts
            // (deaths > iLives, shipIGC.h:2465-2469) do not occupy a slot.
            // E-08 compatible: the requester's own ship stays excluded above.
            && l.PlayerScore.Deaths <= mission.Lives);
        int count = Count(sideId);
        // Native checks loss of base before capacity (fsmission.cpp:4626-4635).
        if (mission.Stage != MissionStage.NotStarted &&
            !mission.Sectors.Any(s => s.Stations.Any(st => st.SideId == sideId)))
            return DelPositionReqReason.NoBase;
        if (count >= game.MaxPlayersPerTeam) return DelPositionReqReason.TeamFull;
        // P1156 — mode rule, not parity: the sides of a Humans vs AI game are unequal on purpose, so neither
        // their player counts nor their rank sums are compared. Capacity above still applies.
        if (mission.Stage != MissionStage.NotStarted && game.HumansVsAi is null)
        {
            var active = mission.Sides.Where(s => s.Active).ToArray();
            long maxPlayers = game.MaxPlayersPerTeam;
            if (game.MaxTeamImbalance != 0x7fff)
                foreach (var other in active)
                    maxPlayers = Math.Min(maxPlayers, (long)Count(other.Id) + game.MaxTeamImbalance);
            int rank = _peerShips.Values.FirstOrDefault(l => ReferenceEquals(l.Ship, ship))?.PlayerScore.Rank ?? 0;
            // Native allows two extra low-rank players (default MaxNewbRank=4,
            // FedSrv.H:246); authenticated bots bypass this numeric gate only
            // (fsmission.cpp:4637-4642), never capacity or rank balance.
            if (count >= maxPlayers && !(rank <= 4 && count < maxPlayers + 2) && !authenticatedBot)
                return DelPositionReqReason.TeamBalance;
            if (game.MaxTeamImbalance == 0x7ffe)
            {
                // GetSideRankSum floors each player's rank at one, including
                // bots (fsmission.cpp:1352-1369). Rank mode accepts only a side
                // with the lowest current sum (fsmission.cpp:4646-4671).
                //
                // P1142 E-08 RULING (Domingo 2026-12-13) — documented deviation,
                // ruling 2026-12-13: native's rank-balance check (fsmission.cpp:
                // 4646-4671, with CheckPositionRequest's membership walk at
                // 4735-4753) judges the imbalance on the teams AS THEY ARE NOW —
                // the requester is counted on their CURRENT side, so a 2v2 rank-1
                // switch to 1v3 is allowed (the requester leaves a rank-2 stack
                // for a rank-1 one). The port instead excludes the requester from
                // BOTH counts/ranks — balance is judged on the teams as they
                // would be AFTER the move, which prevents switches that unbalance
                // the teams. This is a port design decision, not a port bug; the
                // ruling keeps it. docs/parity SIM-0543/SIM-0544 carry the same
                // note.
                // P1142 E-10 — ghosts (deaths > iLives) are excluded from the
                // rank sum exactly as native's GetSideRankSum(pside, false)
                // (fsmission.cpp:4648,4657) does; the requester stays excluded
                // (E-08 ruling above).
                long RankSum(short sid) => _peerShips.Values
                    .Where(l => ReferenceEquals(l.Ship.Mission, mission) && !ReferenceEquals(l.Ship, ship) && l.Ship.SideId == sid
                        && l.PlayerScore.Deaths <= mission.Lives)
                    .Sum(l => (long)Math.Max(1, (int)l.PlayerScore.Rank));
                if (active.Any(other => RankSum(sideId) > RankSum(other.Id)))
                    return DelPositionReqReason.TeamBalance;
            }
        }
        // P852 — native's squad-game join gates (fsmission.cpp:4708-4721),
        // evaluated after the capacity/balance gates: an OCCUPIED side only
        // accepts members of the side's squad (DPR_WrongSquad; a side with no
        // squad accepts everyone — native GetIsMemberOfSquad(NA) is true,
        // fsship.cpp:1359-1362), and an EMPTY side only accepts a player who
        // can lead a squad (DPR_CantLeadSquad; native
        // GetPreferredSquadToLead() == NA, fsship.cpp:1397-1417 — leader or
        // assistant-leader of some squad; the port collapses ASL to CanLead,
        // P820b's claim shape). Only gated on mission.SquadGame, exactly like
        // every other squad rule (P820c).
        if (mission.SquadGame)
        {
            if (Count(sideId) > 0)
            {
                // Initial selection has a peer but no registered ship yet.
                // Native checks every requester (fsmission.cpp:4712-4714).
                var memberPeer = peer ?? (ship is not null ? ConnOf(ship) : null);
                if (side.SquadId is not null
                    && (memberPeer is not { } member || !PeerIsMemberOfSquad(member, side.SquadId)))
                    return DelPositionReqReason.WrongSquad;
            }
            else if (peer is not { } squadPeer || PeerSquads(squadPeer)?.Any(s => s.CanLead) != true)
                return DelPositionReqReason.CantLeadSquad;
        }
        return null;
    }

    // Native RequestPosition replies to the requester only with the reason
    // from CheckPositionRequest (FedSrv/fsmission.cpp:4734-4747).
    private void RefuseSideSelection(ConnectionId peer, short shipId, short sideId, DelPositionReqReason reason, string? name = null)
    {
        SendPeer(peer, FedPacket.Pack([new DelPositionReq { ShipId = shipId, SideId = sideId, Reason = reason }.Encode()]));
        Console.WriteLine($"[sideselect] refused peer {peer} '{Allegiance.Core.ConsoleLog.Sanitize(name ?? _peerNames.GetValueOrDefault(peer))}' ship {shipId} side {sideId}: {reason}");
    }

    /// <summary>P1142 E-11 — native's out-of-lives rejoin gate
    /// (<c>FedSrv/FedSrv.CPP:686-696</c>): a player whose CACHED old-player
    /// score (the mission's OldPlayerLink — <c>SaveAsOldPlayer</c>,
    /// fsmission.cpp:2624) died more times than the mission's <c>iLives</c>
    /// budget is refused with <c>DPR_OutOfLives</c> (iSide = NA) before any
    /// side logic runs — an out-of-lives ghost cannot take a side. The port
    /// previously restored such a score silently (TryTakeOldPlayerScore) and
    /// never sent the reason the wire enum already defined
    /// (DelPositionReqReason.OutOfLives).</summary>
    private bool OldPlayerOutOfLives(Mission mission, string? name)
        => name is { Length: > 0 }
           && _oldPlayerScores.TryGetValue((mission, name), out var cached)
           && cached.Deaths > mission.Lives;
}
