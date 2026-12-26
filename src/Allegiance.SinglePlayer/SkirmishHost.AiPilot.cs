using Allegiance.Tools.McpSpawner;

namespace Allegiance.SinglePlayer;

public sealed partial class SkirmishHost
{
    private string _botArtwork = "", _botPilot = "";
    private readonly object _aiPilotGate = new();
    private AiPilot? _aiPilot;

    /// <summary>AP1 — a battle of this computer alone, without a result that counts for others: no LAN or internet game, no challenge.</summary>
    public bool AllowsAiPilot => !Options.HostLan && Options.Challenge is null && Options.Seed is null;

    /// <summary>AP1D — there is a bot for the player's ship: here without asking, in a LAN game when its server allows it.</summary>
    public bool HasAiPilot => Options.Challenge is null && Options.Seed is null;

    /// <summary>AP1 — the bot that can fly the player's ship. One for the battle; it ends with <see cref="StopAsync"/>. It thinks in
    /// this process, whether the other bots run here or in their own program. Null when this battle has none.</summary>
    public AiPilot? AiPilot
    {
        get
        {
            if (!HasAiPilot) return null;
            lock (_aiPilotGate)
                return Volatile.Read(ref _disposed) != 0 ? null : _aiPilot ??= new(() => InProcessBots ? null
                    : DriverEnvironment.Activate(ToDriverOptions(_botArtwork, _botPilot).Settings!.Overlay()));
        }
    }

    private void EndAiPilot()
    {
        AiPilot? pilot;
        lock (_aiPilotGate) (pilot, _aiPilot) = (_aiPilot, null);
        pilot?.Dispose();
    }
}
