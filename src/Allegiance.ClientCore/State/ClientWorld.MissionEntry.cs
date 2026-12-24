using Allegiance.Core;
using Allegiance.Core.Content;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.State;

public sealed partial class ClientWorld : IDisposable
{
    /// <summary>Configured before connect; resolve shareable static data.
    /// All access/mutation follows ConnectionSession.Gate, like Apply.</summary>
    public Func<string, StaticCore?> MissionCoreResolver { get; set; } = ClientMissionCoreCache.Resolve;
    public StaticCore? MissionCore { get; private set; }
    private StaticCoreCache.Lease? _missionCoreLease;
    public void Dispose() => ReleaseBotView();
    private void ReleaseMissionCore()
    {
        _missionCoreLease?.Dispose();
        _missionCoreLease = null;
        MissionCore = null;
    }
    /// <summary>JOINED_MISSION's player identity, available before SET_CLUSTER.
    /// MyShipId retains its launch-assignment contract for pose consumers.</summary>
    public short? JoinedShipId { get; private set; }
    public uint? JoinedMissionCookie { get; private set; }
    public string? JoinError { get; private set; }

    /// <summary>MA-042 — what the server said it needs; empty for an ordinary one.</summary>
    internal IReadOnlyList<ContentPack> RequiredContent { get; set; } = [];

    // clintlib/appmsg.cpp:2150-2214: select static data, establish own player
    // before the player list/launch burst. dtime and cookie are not consumed there.
    private void Apply(JoinedMission message)
    {
        if (_mission is null) return;
        if (_botWorlds?.SideId is not null) DetachBotWorld();
        StaticCore? core;
        StaticCoreCache.Lease? lease = null;
        try
        {
            if (MissionCoreResolver == (Func<string, StaticCore?>)ClientMissionCoreCache.Resolve)
            {
                lease = ClientMissionCoreCache.Acquire(_mission.StaticCoreFile);
                core = lease?.Core;
            }
            else
            {
                core = MissionCoreResolver(_mission.StaticCoreFile);
                if (core is not null) lease = StaticCoreCache.Shared.Retain(core);
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            lease?.Dispose();
            JoinError = $"Unable to load mission core '{_mission.StaticCoreFile}': {e.Message}";
            return;
        }
        if (core is null)
        {
            // MA-042: an older server does not ask, so this is where a missing core shows.
            string file = GameTerms.Printable(Path.GetFileNameWithoutExtension(_mission.StaticCoreFile), GameTerms.MaxName) + ".igc";
            JoinError = $"Install {file} to join: this server uses it and your artwork folder does not have it.";
            JoinError = ExpansionPack.Explain(JoinError, new() { Content = [new(ContentKind.Core, file, "")] });
            return;
        }
        // Native ResetStaticData compares versions before accepting local data
        // (clintlib/clintlib.cpp:4212-4221). Text 1337 is a shared sentinel,
        // not the source binary's timestamp: require matching text on both ends.
        if ((core.Version == StaticCoreCache.TextVersion || _mission.StaticCoreVersion == StaticCoreCache.TextVersion)
            && core.Version != _mission.StaticCoreVersion)
        {
            lease?.Dispose();
            JoinError = $"Mission core '{_mission.StaticCoreFile}' is out of sync: server version {_mission.StaticCoreVersion}, local version {core.Version}. Install matching core text files.";
            return;
        }
        if (MissionCoreResolver == (Func<string, StaticCore?>)ClientMissionCoreCache.Resolve
            && DifferentExpansionCore(core) is { } different)
        {
            lease?.Dispose();
            JoinError = different;
            return;
        }
        _missionCoreLease?.Dispose();
        _missionCoreLease = lease;
        MissionCore = core;
        JoinError = null;
        JoinedMissionCookie = message.DwCookie;
        if (MyShipId is { } old && _ships.TryGetValue(old, out var oldShip)) oldShip.IsMine = false;
        _ships.OwnId = message.ShipId;
        JoinedShipId = message.ShipId;
        MyShipId = null; // the joined player exists; a launch pose has not been assigned yet
        MySideId = null;
        var own = Upsert(message.ShipId);
        own.IsMine = true;
        own.SideId = -1;
        own.CharacterName = "<error>";
        own.Player = new PlayerInfo { ShipId = message.ShipId, ISide = -1, CharacterName = "<error>" };
        _scoreRosterDirty = true;   // P774 — a writer of ShipEntity.Player; the ISide = -1 stub stays out of the roster
        _roster.Clear();
        MyAcceptedCommand = null;
        LastAcknowledgedCommand = -3;
        MyCurrentCommand = null;
        _myQueuedCommand = null;
        _moneyRequest = null;
        MarkSnapshotDirty();
    }

    /// <summary>MA-042 — two builds of one expansion core carry the same name, and prices, hulls and guns would silently
    /// differ. A server that named its core gave its hash; an older server only gives the core's version.</summary>
    private string? DifferentExpansionCore(StaticCore core)
    {
        string file = _mission!.StaticCoreFile, artwork = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        try
        {
            foreach (var pack in RequiredContent)
                if (pack.Kind == ContentKind.Core && string.Equals(Path.GetFileNameWithoutExtension(pack.Name), Path.GetFileNameWithoutExtension(file), StringComparison.OrdinalIgnoreCase))
                {
                    var needs = new GameTerms { Content = [pack] };
                    return GameTermsCheck.Refusal(needs, InstalledContent.Answer(artwork, needs));
                }
            return core.Version != _mission.StaticCoreVersion && InstalledContent.IsExpansion(artwork, file, core)
                ? $"Install this server's copy of {GameTerms.Printable(Path.GetFileNameWithoutExtension(file), GameTerms.MaxName)}.igc to join: yours is different." : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            return $"Unable to check mission core '{GameTerms.Printable(file, GameTerms.MaxName)}': {e.Message}";
        }
    }

    // appmsg.cpp:3223-3318: discovery is text/feedback, not a visibility mutation.
    private void Apply(ObjectSpotted message)
    {
        if (MyShipId is not { } me || MySideId is not { } side || side < 0) return;
        string spotter;
        switch ((IgcObjectType)message.OtSpotter)
        {
            case IgcObjectType.Ship when _ships.TryGetValue(message.OidSpotter, out var ship):
                spotter = ship.ShipId == me ? "You've" : ship.CharacterName + (ship.SideId == side ? " has" : " (Ally) has");
                break;
            case IgcObjectType.Station when _stations.TryGetValue(message.OidSpotter, out var station):
                spotter = (station.SideId == side ? "Your " : "Allied ") + station.Name + " has";
                break;
            case IgcObjectType.Probe when _probes.TryGetValue(message.OidSpotter, out var probe):
                spotter = probe.SideId == side ? "One of your team's probes has" : "One of your ally's probes has";
                break;
            default: return; // tolerate late/deleted objects rather than native's null dereference
        }
        string text;
        bool critical = _ships.TryGetValue(me, out var own) && own.WingId == 0;
        switch ((IgcObjectType)message.OtObject)
        {
            case IgcObjectType.Station when _stations.TryGetValue(message.OidObject, out var station)
                && _clusters.TryGetValue(station.ClusterId, out var sector):
                bool allied = AreAllied(side, station.SideId);
                text = $"{spotter} discovered an {(allied ? "allied" : "enemy")} {station.Name} in sector {sector.Name}";
                critical &= !allied;
                break;
            case IgcObjectType.Asteroid when _asteroids.TryGetValue(message.OidObject, out var asteroid)
                && _clusters.TryGetValue(asteroid.ClusterId, out var sector):
                text = $"{spotter} discovered a {SpottedAsteroidType(asteroid.AabmCapabilities)} asteroid in sector {sector.Name}";
                break;
            case IgcObjectType.Warp when _warps.TryGetValue(message.OidObject, out var warp)
                && _warps.TryGetValue(warp.DestinationId, out var destination)
                && _clusters.TryGetValue(warp.ClusterId, out var from)
                && _clusters.TryGetValue(destination.ClusterId, out var to):
                text = $"{spotter} discovered an aleph from sector {from.Name} to sector {to.Name}";
                break;
            default: return;
        }
        if (_feedbackLines.Count >= MaxFeedbackLines) _feedbackLines.RemoveAt(0);
        _feedbackLines.Add(new FeedbackLine(text, critical, 0));
        PostSystemLine(text);
    }

    // Igc/asteroidigc.cpp:126-166: exact capability row match, generic fallback.
    private static string SpottedAsteroidType(short capabilities) => capabilities switch
    {
        DataAsteroidIGC.AabmMineHe3 => "Helium 3",
        0x10 => "Uranium", 0x20 => "Silicon", 0x40 => "Carbonaceous",
        _ => "asteroid",
    };

    // clintlib/appmsg.cpp:2129-2147 (SET_WINGID).
    private void Apply(SetWingId wing)
    {
        if (wing.WingId is < 0 or >= SetWingId.WidMax ||
            !_ships.TryGetValue(wing.ShipID, out var ship) || ship.SideId != MySideId) return;
        // Unlike native's optimistic self assignment, the port also accepts the
        // uncommanded self echo: SendWingId waits for server confirmation.
        ship.WingId = wing.WingId;
        if (wing.BCommanded && wing.ShipID == (MyShipId ?? JoinedShipId))
        {
            string text = $"You have been assigned to wing {WingNames.For(wing.WingId)}";
            if (_feedbackLines.Count >= MaxFeedbackLines) _feedbackLines.RemoveAt(0);
            _feedbackLines.Add(new FeedbackLine(text, true, 0));
            PostSystemLine(text);
        }
    }
}
