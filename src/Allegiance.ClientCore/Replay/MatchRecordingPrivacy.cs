using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Replay;

/// <summary>
/// MA-039 — what may enter a match recording. Only server messages the client itself plays are kept, by name, so a
/// message added later stays out until somebody decides about it (<c>MatchRecordingPrivacyTests</c> compares this list
/// with the session's receive switch).
/// <list type="bullet">
/// <item>Chat stays out: CHATMESSAGE and CHATBUOY carry what players typed, whispers included.</item>
/// <item>The game password: native keeps it inside <c>MissionParams</c> (<c>strGamePassword</c>,
/// <c>Allegiance/src/Igc/igc.h:1120</c>), which every MISSIONDEF carries. It is blanked.</item>
/// <item>The server name and address: MISSIONDEF has fields for both
/// (<c>Allegiance/src/Inc/Messages.h:302-304</c>). This port's server leaves them empty; they are blanked anyway.</item>
/// <item>The account ticket, the CD key and the resume token only ever travel from the client to the server, and
/// nothing the client sends is recorded.</item>
/// <item>Text a server or host wrote is searched for the secrets this client knows (the password it typed, the host
/// it connected to) and for anything that looks like an IP or e-mail address.</item>
/// </list>
/// </summary>
public sealed partial class MatchRecordingPrivacy
{
    /// <summary>Every fmid the client consumes that a recording keeps.</summary>
    public static readonly IReadOnlySet<ushort> Recorded = new HashSet<ushort>
    {
        LogonAck.Fmid, RankInfo.Fmid, Ping.Fmid, TimescaleUpdate.Fmid, SetCluster.Fmid, SingleShipUpdate.Fmid,
        HeavyShipsUpdate.Fmid, LightShipsUpdate.Fmid, ShipStatusMessage.Fmid, ExportShip.Fmid, AsteroidsUpdate.Fmid,
        StationsUpdate.Fmid, QueuedCommandUpdate.Fmid, AcquireTreasure.Fmid, WarpBomb.Fmid, PlayerInfo.Fmid,
        ClusterInfo.Fmid, DockedNotify.Fmid, BuyLoadoutAck.Fmid, Reload.Fmid, ChangeAlliances.Fmid, SwapPart.Fmid,
        DropPart.Fmid, Ballot.Fmid, CancelBallot.Fmid, PositionReqBroadcast.Fmid, DelPositionReq.Fmid,
        LockLobby.Fmid, LockSides.Fmid, AutoAccept.Fmid, AsteroidDestroyed.Fmid, LastBaseNotice.Fmid,
        ResearchProduction.Fmid, ResearchBriefing.Fmid, MissionBriefingInfo.Fmid, Payday.Fmid, SetMoney.Fmid,
        MoneyChange.Fmid, RequestMoney.Fmid, GainFlag.Fmid, AddPart.Fmid, FireExpendable.Fmid, RelaunchShip.Fmid,
        PingData.Fmid, AutoDonateUpdate.Fmid, KillShip.Fmid, ShipDelete.Fmid, PlayerReady.Fmid, JoinedMission.Fmid,
        ObjectSpotted.Fmid, ChangeTeamCiv.Fmid, ProbesUpdate.Fmid, QuitSide.Fmid, EnterGame.Fmid, GameState.Fmid,
        QuitMission.Fmid, SetWingId.Fmid, OrderChange.Fmid, MissionDef.Fmid, MissionStageMessage.Fmid,
        SetStartTime.Fmid, SetBriefingText.Fmid, GameOver.Fmid, GameOverPlayers.Fmid, SideInactive.Fmid,
        MissileLockUpdate.Fmid, ProjectileInstance.Fmid, GunfireBatch.Fmid, FireMissile.Fmid, MissileUpdate.Fmid,
        MissileDestroyed.Fmid, ProbeDestroyed.Fmid, MineDestroyed.Fmid, MineStrength.Fmid,
        BuildingEffectDestroyed.Fmid, CreateChaff.Fmid, TreasureSpawn.Fmid, DestroyTreasure.Fmid,
        ExplosionEvent.Fmid, ProjectileHullHit.Fmid, ShieldFlare.Fmid, VictimDamaged.Fmid, OwnShipMiningUpdate.Fmid,
        MissileTrackWarningUpdate.Fmid, StationDestroyed.Fmid, StationCapture.Fmid, DevCompleted.Fmid,
        SideRoster.Fmid, SetTeamInfo.Fmid, StaticMapInfo.Fmid, SetMissionOwner.Fmid, TeamReady.Fmid,
        ForceTeamReady.Fmid, SetTeamLeader.Fmid, JoinSide.Fmid, ClusterWarningUpdate.Fmid, ShipWarningUpdate.Fmid,
        CreateBuckets.Fmid, BucketStatus.Fmid, SideTechChange.Fmid, SideAttributeChange.Fmid, RipcordActivate.Fmid,
        RipcordDenied.Fmid, RipcordAborted.Fmid, ShipReset.Fmid, Eject.Fmid, PlayerRescued.Fmid,
        OwnShipCloakUpdate.Fmid, TeleportAck.Fmid, Promote.Fmid, HighlightCluster.Fmid, ViewClusterReply.Fmid,
        BoardNack.Fmid, MissileSpoofed.Fmid, EndSpoofing.Fmid, EnterLifepod.Fmid, LeaveShip.Fmid, AsteroidMined.Fmid,
        CollisionEvent.Fmid, LoadoutChange.Fmid, InfectionUpdate.Fmid, PartDamageUpdate.Fmid, FinalEvent.Fmid,
    };

    /// <summary>Consumed by the client and left out on purpose. BOT_LOGINS only ever reaches bots.</summary>
    public static readonly IReadOnlySet<ushort> LeftOut = new HashSet<ushort> { ChatMessage.Fmid, ChatBuoy.Fmid, BotLogins.Fmid, AiPilots.Fmid, FinalTapePart.Fmid };

    /// <summary>Messages with plain text a person may have written.</summary>
    private static readonly HashSet<ushort> Texts =
    [
        LogonAck.Fmid, MissionDef.Fmid, SetBriefingText.Fmid, GameOver.Fmid, QuitMission.Fmid, QuitSide.Fmid,
        SetTeamInfo.Fmid, SideRoster.Fmid, Ballot.Fmid,
    ];

    // Absolute offsets in MISSIONDEF; MissionParams starts at 4 in both messages (MissionDef.Encode).
    private const int PasswordOffset = MissionParamsMsg.StrGamePasswordOffset, PasswordBytes = 17;
    private const int ServerNameOffset = 472, ServerNameAndAddressBytes = 25 + 64;

    private readonly byte[][] _secrets;

    public MatchRecordingPrivacy(IEnumerable<string?>? secrets = null)
        => _secrets = (secrets ?? []).Where(s => s is { Length: >= 3 }).Distinct()
            .Select(s => Encoding.Latin1.GetBytes(s!)).ToArray();

    /// <summary>Whether this message is kept; if so it is cleaned in place first.</summary>
    public bool Clean(ushort fmid, Span<byte> message)
    {
        if (!Recorded.Contains(fmid)) return false;
        if (fmid == MissionDef.Fmid && message.Length == MissionDef.FixedSize)
        {
            message.Slice(PasswordOffset, PasswordBytes).Clear();
            message.Slice(ServerNameOffset, ServerNameAndAddressBytes).Clear();
        }
        if (Texts.Contains(fmid) && message.Length > FedMessageHeader.HeaderSize)
            Mask(message[FedMessageHeader.HeaderSize..]);
        return true;
    }

    /// <summary>The same rule for a name that goes into the file's head or its file name.</summary>
    public string Clean(string text)
    {
        var bytes = Encoding.Latin1.GetBytes(text);
        Mask(bytes);
        return Encoding.Latin1.GetString(bytes);
    }

    private void Mask(Span<byte> bytes)
    {
        foreach (var secret in _secrets)
            for (int at = 0; bytes[at..].IndexOf(secret) is >= 0 and int hit; at += hit + secret.Length)
                bytes.Slice(at + hit, secret.Length).Fill((byte)'*');
        // Latin-1 maps bytes and characters one to one, so a match's index is its offset.
        string text = Encoding.Latin1.GetString(bytes);
        foreach (var match in Address().EnumerateMatches(text))
            bytes.Slice(match.Index, match.Length).Fill((byte)'*');
    }

    [GeneratedRegex(@"\d{1,3}(\.\d{1,3}){3}(:\d{1,5})?|\[?[0-9A-Fa-f]{1,4}(:[0-9A-Fa-f]{0,4}){3,7}\]?|[\w.+-]+@[\w-]+(\.[\w-]+)+")]
    private static partial Regex Address();
}
