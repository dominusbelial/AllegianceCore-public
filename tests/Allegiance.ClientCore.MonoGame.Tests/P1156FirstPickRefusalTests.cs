using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>P1156 - a player who has no seat yet knows its ship id only from LOGONACK. The refusal
/// of a first side pick must still be shown. Classic and Modern both draw these shared lines.</summary>
public sealed class P1156FirstPickRefusalTests
{
    private const string BotsOnly = "Only bots are allowed on this team.";

    private static void Feed(ConnectionSession session, params IFedMessage[] messages) =>
        ((ITransportSite)session).OnReceive(ConnectionId.Server, FedPacket.Pack(messages.Select(m => m.Encode()).ToArray()));

    private static DelPositionReq Refusal(short ship, DelPositionReqReason reason) => new() { ShipId = ship, SideId = 1, Reason = reason };

    [Fact]
    public void A_refused_first_pick_says_why_until_the_player_is_seated()
    {
        using var session = new ConnectionSession();
        Feed(session, new LogonAck { ShipID = 7, FValidated = true, CharNameOrFailureReason = "Pilot" });
        Feed(session, Refusal(7, DelPositionReqReason.BotsOnTeam0Only));
        Assert.Contains(BotsOnly, LobbyStatusLayout.Build(session.World));
        Feed(session, new JoinSide { ShipId = 7, SideId = 0 });
        Assert.DoesNotContain(BotsOnly, LobbyStatusLayout.Build(session.World));
    }

    [Fact]
    public void Another_players_refusal_stays_quiet_before_and_after_the_logon()
    {
        using var session = new ConnectionSession();
        Feed(session, Refusal(8, DelPositionReqReason.Rejected));
        Assert.Single(LobbyStatusLayout.Build(session.World));
        Feed(session, new LogonAck { ShipID = 7, FValidated = true, CharNameOrFailureReason = "Pilot" });
        Feed(session, Refusal(8, DelPositionReqReason.Rejected), Refusal(7, DelPositionReqReason.Canceled));
        Assert.Single(LobbyStatusLayout.Build(session.World));
    }
}
