namespace Allegiance.Server;

/// <summary>P1156 — Humans vs AI (<c>games[].humansVsAi</c>). Port-only, absent by default: humans may ask only
/// for one side, and the other side takes only bots that logged in with
/// <see cref="ServerConfig.BotAuthenticationSecret"/>.</summary>
public sealed class HumansVsAiConfig
{
    public short HumanSide { get; set; }
    public short AiSide { get; set; } = 1;

    /// <summary>P1156b2 — what the game list says about the bots: <c>easy</c>, <c>normal</c> or <c>hard</c>. Only a
    /// label: the bot driver's <c>--difficulty</c> decides how they fly. Absent: the list names no level.</summary>
    public string? Difficulty { get; set; }

    internal static readonly string[] Levels = ["easy", "normal", "hard"];

    internal const string ListingLabel = "Humans vs AI";

    /// <summary>A wrong bot secret is not counted as a guess (see <c>Server.AuthenticatePrivileges</c>), so a short one
    /// could be found by trying.</summary>
    internal const int MinimumSecretLength = 16;

    internal void Validate(GameConfig game, string? botSecret)
    {
        if (game.Teams != 2)
            throw new InvalidDataException($"games[].humansVsAi needs exactly 2 teams; game '{game.Name}' has {game.Teams}");
        if (HumanSide is < 0 or > 1 || AiSide is < 0 or > 1 || HumanSide == AiSide)
            throw new InvalidDataException($"games[].humansVsAi.humanSide and aiSide must be 0 and 1, or 1 and 0; got {HumanSide} and {AiSide}");
        if (Difficulty is not null && !Levels.Contains(Difficulty))
            throw new InvalidDataException($"games[].humansVsAi.difficulty must be {string.Join(", ", Levels)}; got '{Difficulty}'");
        if (botSecret is null || botSecret.Trim().Length < MinimumSecretLength || botSecret.Contains('<'))
            throw new InvalidDataException("games[].humansVsAi needs botAuthenticationSecret: a random value of at least "
                + $"{MinimumSecretLength} characters. Without it no bot can prove it is one, and the AI side would stay empty");
    }
}
