using Allegiance.Core;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>LB1 — says why the match is over for your side: its last base was destroyed, and by whom. Native only has the line in the
/// chat list that a base was destroyed (<c>WinTrek/trekigc.cpp:4339-4345</c>) and then the result.</summary>
public sealed partial class Game1
{
    private const double LastBaseNoticeSeconds = 15;
    private short _ownLastBase = -1;
    private string? _lastBaseNotice;
    private double _lastBaseNoticeUntil;

    private string? LastBaseNotice => _nowSeconds < _lastBaseNoticeUntil ? _lastBaseNotice : null;

    private void UpdateLastBaseNotice()
    {
        lock (_session.Gate)
        {
            var world = _session.World;
            if (world.Mission?.Stage != MissionStageMessage.StageStarted || world.MySideId is not { } side || _shopCatalog?.StationTypes is not { } types)
            {
                _ownLastBase = -1;
                return;
            }
            short standing = -1;
            foreach (var station in world.Stations.Values)
                if (station.SideId == side && types.TryGetValue(station.StationTypeId, out var type) && type.HasCapability(DataStationTypeIGC.SabmRestart))
                {
                    standing = station.StationId;
                    break;
                }
            if (standing >= 0) _lastBaseNotice = null;
            else if (_ownLastBase >= 0 && world.StationWasDestroyed(_ownLastBase))   // not captured, and not a world that was cleared
            {
                string? by = world.StationDestroyer(_ownLastBase) is { } ship && world.Ships.TryGetValue(ship, out var pilot) ? pilot.CharacterName : null;
                _lastBaseNotice = LastBaseText(by);
                _lastBaseNoticeUntil = _nowSeconds + LastBaseNoticeSeconds;
                Console.WriteLine($"[last-base] {_lastBaseNotice}");
            }
            _ownLastBase = standing;
        }
    }

    internal static string LastBaseText(string? destroyer)
        => string.IsNullOrWhiteSpace(destroyer) ? "Your last base was destroyed" : $"Your last base was destroyed by {destroyer}";
}
