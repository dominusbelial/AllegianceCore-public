using Allegiance.Tools.McpSpawner;

namespace Allegiance.SinglePlayer;

/// <summary>BM1 — what the game needs to order bomb runs while the player commands.</summary>
public sealed partial class SkirmishHost
{
    /// <summary>The bots of this battle fly bomb missions: every skirmish but a challenge, whose rules stay as they are.</summary>
    public bool HasBombRuns => Options.Challenge is null && Options.StartSeed is null;

    /// <summary>For so long after the start the bots leave the bases alone.</summary>
    public double TruceSeconds => Options.EarlyBotStrikes ? 0 : SkirmishBotsHost.SkirmishTruceMinutes * 60;

    /// <summary>The seats of a side that never fly: its bot commander and the bot programs' first connections. As <see cref="BotCommanderShip(short)"/>
    /// it never waits: null while the simulation is at work.</summary>
    public IReadOnlySet<short>? SeatsThatNeverFly(short side)
    {
        if (DeskSource is { } source) return source(side);
        if (!Monitor.TryEnter(_simGate)) return null;
        try { return _server.Ships.Where(l => l.Ship.SideId == side && BombMissions.IsDesk(l.Ship.Name)).Select(l => l.Ship.Id).ToHashSet(); }
        finally { Monitor.Exit(_simGate); }
    }
    /// <summary>For tests without a server.</summary>
    internal Func<short, IReadOnlySet<short>?>? DeskSource { private get; set; }
}
