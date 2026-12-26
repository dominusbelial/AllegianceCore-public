using System.Collections.Frozen;
using Allegiance.Core.Identity;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.State;

/// <summary>AP1D — what the server says about the AI pilot (<see cref="AiPilots"/>): whether it allows it, whether our own ship counts as
/// flown by the AI, and which other ships are. Those pilots are shown with <c>_bot</c> at the end of their name for as long. Programs
/// that drive bots keep the plain names: for them the player stays a person.</summary>
public sealed partial class ClientWorld
{
    public bool AiPilotAllowed { get; private set; }
    public bool AiPilotGranted { get; private set; }
    /// <summary>The number of our last request the server has seen.</summary>
    public ushort AiPilotAnswer { get; private set; }
    public IReadOnlySet<short> AiPilotShips { get; private set; } = FrozenSet<short>.Empty;

    private void Apply(AiPilots message)
    {
        (AiPilotAllowed, AiPilotGranted, AiPilotAnswer) = (message.Allowed, message.Flying, message.Number);
        var before = AiPilotShips;
        AiPilotShips = message.ShipIds.Count == 0 ? FrozenSet<short>.Empty : message.ShipIds.ToFrozenSet();
        if (!ShowBotPilotNames) return;
        foreach (short id in before) if (!AiPilotShips.Contains(id)) Rename(id, name => name.EndsWith(BotPilotNames.Ending, StringComparison.Ordinal) ? name[..^BotPilotNames.Ending.Length] : name);
        foreach (short id in AiPilotShips) if (!before.Contains(id)) Rename(id, name => name + BotPilotNames.Ending);
    }

    private void Rename(short id, Func<string, string> change)
    {
        if (id == OwnPlayerShip || !_ships.TryGetValue(id, out var ship)) return;
        if (!string.IsNullOrEmpty(ship.CharacterName)) ship.CharacterName = change(ship.CharacterName);
        if (ship.Player is { } player && !string.IsNullOrEmpty(player.CharacterName)) player.CharacterName = change(player.CharacterName);
        _scoreRosterDirty = true;
        MarkSnapshotDirty();
    }

    private short? OwnPlayerShip => MyShipId ?? JoinedShipId;

    private string ShownName(string name, short shipId) => ShownName(name) is var shown && ShowBotPilotNames && !string.IsNullOrEmpty(name)
        && shipId != OwnPlayerShip && AiPilotShips.Contains(shipId) ? shown + BotPilotNames.Ending : shown;

    private void ForgetAiPilots(bool permission)
    {
        AiPilotShips = FrozenSet<short>.Empty;
        AiPilotGranted = false;
        if (permission) (AiPilotAllowed, AiPilotAnswer) = (false, 0);
    }
}
