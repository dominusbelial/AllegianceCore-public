using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Allegiance.Core.MapGen;
using Allegiance.Server;

namespace Allegiance.SinglePlayer.Challenges;

/// <summary>One side of a challenge. For your side <see cref="Pilots"/> counts you.</summary>
public sealed record ChallengeSide(string Race, int RaceId, int Pilots);

/// <summary>The map: always a generated one, so a file needs no path and no download.</summary>
public sealed record ChallengeMap
{
    public MapGenType Type { get; init; } = MapGenType.Brawl;
    /// <summary>Draws the map and every other seeded number of the start.</summary>
    public int Seed { get; init; }
    public int Size { get; init; }
    public int? HomeRocks { get; init; }
    public int? HomeHe3Rocks { get; init; }
    public int? HomeSpecialRocks { get; init; }
    public int? NeutralRocks { get; init; }
    public int? NeutralHe3Rocks { get; init; }
    public int? NeutralSpecialRocks { get; init; }
    public double? He3Density { get; init; }

    internal MapGenConfig ToConfig() => new()
    {
        Type = Type.ToString(), Seed = Seed, MapSize = Size,
        PlayerSectorAsteroids = HomeRocks, PlayerSectorMineableAsteroids = HomeHe3Rocks, PlayerSectorSpecialAsteroids = HomeSpecialRocks,
        NeutralSectorAsteroids = NeutralRocks, NeutralSectorMineableAsteroids = NeutralHe3Rocks, NeutralSectorSpecialAsteroids = NeutralSpecialRocks,
        He3Density = He3Density,
    };
}

/// <summary>Match options a challenge may set. All of them are options the local skirmish already has.</summary>
public sealed record ChallengeOptions
{
    public SkirmishSpeed Speed { get; init; } = SkirmishSpeed.Normal;
    public string Tech { get; init; } = "research";
    public bool BotsStrikeEarly { get; init; }
    public bool BotGunners { get; init; } = true;
    public bool FriendlyFire { get; init; }
    public short Lives { get; init; } = Allegiance.Core.Wire.MissionDef.UnlimitedLives;
    /// <summary>The native kills goal (Igc/igc.h:1521-1523): the first side to destroy this many ships wins. 0: off.</summary>
    public short KillsToWin { get; init; }
}

/// <summary>MA-037 — one challenge, as read and checked by <see cref="ChallengeFile"/>.</summary>
public sealed record Challenge
{
    public required int Version { get; init; }
    public required string Name { get; init; }
    public required string Story { get; init; }
    public required ChallengeMap Map { get; init; }
    public required ChallengeSide You { get; init; }
    public required ChallengeSide Enemy { get; init; }
    public SkirmishDifficulty BotSkill { get; init; } = SkirmishDifficulty.Normal;
    /// <summary>Native <c>fStartingMoney</c>: how many times the usual starting money each side gets.</summary>
    public double StartMoney { get; init; } = 1;
    public ChallengeOptions Options { get; init; } = new();
    public required ChallengeGoal Goal { get; init; }
    public double? TimeLimitMinutes { get; init; }

    /// <summary>The sides differ in size, so the smallest skirmish size that holds the larger one carries both.</summary>
    internal static SkirmishSize SizeFor(int pilots) =>
        new[] { SkirmishSize.Duo, SkirmishSize.Squad, SkirmishSize.Small, SkirmishSize.Medium, SkirmishSize.Large }
            .First(s => SkirmishOptions.TeamSizeOf(s) >= pilots);

    /// <summary>The local match this challenge is played in.</summary>
    public SkirmishOptions ToOptions() => new()
    {
        Challenge = this,
        StartSeed = Map.Seed,
        MapGen = Map.ToConfig(),
        SideSizes = [You.Pilots, Enemy.Pilots],
        Size = SizeFor(Math.Max(You.Pilots, Enemy.Pilots)),
        PlayerCiv = You.RaceId, EnemyCiv = Enemy.RaceId,
        Difficulty = BotSkill, StartingMoney = (float)StartMoney,
        Speed = Options.Speed, TechMode = Options.Tech, EarlyBotStrikes = Options.BotsStrikeEarly, BotGunners = Options.BotGunners,
        AllowFriendlyFire = Options.FriendlyFire, Lives = Options.Lives,
        Goals = new() { TeamKills = Options.KillsToWin },
        StartAsSpectator = false,
    };

    /// <summary>Everything that decides how the challenge plays, in a fixed order. The story is left out: a corrected
    /// sentence does not make another challenge.</summary>
    internal string PlayText => JsonSerializer.Serialize(this with { Story = "" }, PlayJson);
    private static readonly JsonSerializerOptions PlayJson = new() { Converters = { new JsonStringEnumConverter() }, IgnoreReadOnlyProperties = true };

    /// <summary>What the best result is stored under. Change how a challenge plays and it is another challenge.</summary>
    public string Key => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(PlayText)))[..16].ToLowerInvariant();
}
