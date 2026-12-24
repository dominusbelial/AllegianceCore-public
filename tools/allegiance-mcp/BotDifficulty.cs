using System.Globalization;

namespace Allegiance.Tools.McpSpawner;

/// <summary>P1156b2 — one bot difficulty level. Skirmish uses the first three knobs, Humans vs AI also the size of the
/// AI side. A level never touches money, damage or what the bots know.</summary>
/// <param name="MinAi">Humans vs AI: the AI side never has fewer seats.</param>
/// <param name="AiRatio">Humans vs AI: AI seats per human.</param>
public sealed record BotLevel(string Name, float Accuracy, double ReactionSeconds, float Aggression, int MinAi, double AiRatio)
{
    public static readonly BotLevel Easy = new("easy", .55f, .4, .75f, 4, 1);
    public static readonly BotLevel Normal = new("normal", 1, 0, 1, 5, 1.5);
    public static readonly BotLevel Hard = new("hard", 1.5f, 0, 1.25f, 8, 2);

    /// <summary>In the order of the skirmish menu (<c>SkirmishDifficulty</c>).</summary>
    public static IReadOnlyList<BotLevel> All { get; } = [Easy, Normal, Hard];

    internal static BotLevel Parse(string name) => All.FirstOrDefault(l => l.Name == name)
        ?? throw new ArgumentException($"--difficulty requires {string.Join(", ", All.Select(l => l.Name))}");
}

/// <summary>Skirmish policy knobs; absent options retain the existing bot behavior.</summary>
internal sealed record BotDifficulty(float Accuracy, double ReactionSeconds, float Aggression)
{
    /// <param name="level">What applies where no variable is set; null is <see cref="BotLevel.Normal"/>.</param>
    internal static BotDifficulty FromEnvironment(BotLevel? level = null)
    {
        level ??= BotLevel.Normal;
        return new(
            Read("ALLEGIANCE_BOT_ACCURACY", level.Accuracy, .1f, 3),
            Read("ALLEGIANCE_BOT_REACTION", (float)level.ReactionSeconds, 0, 3),
            Read("ALLEGIANCE_BOT_AGGRESSION", level.Aggression, .1f, 2));
    }

    private static float Read(string name, float fallback, float min, float max)
    {
        var text = DriverEnvironment.Get(name);
        if (text is null) return fallback;
        if (!float.TryParse(text, CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value) || value < min || value > max)
            throw new ArgumentException($"{name} must be between {min} and {max}");
        return value;
    }
}
