using System.Text.RegularExpressions;

namespace Allegiance.Core.Identity;

/// <summary>Port addition. The bots join under technical names ("mcp-w1-b005-6283"), which servers, statistics and tests rely on. The
/// game shows each of them as a pilot who is clearly a bot: "Viper_bot". The same bot has the same pilot name on every computer.</summary>
public static partial class BotPilotNames
{
    public const string Ending = "_bot";
    private const int Programs = 8, SingleRounds = 12;

    // One word each for the first bots; the others get a colour or a quality in front of one of the first 45.
    private static readonly string[] Words =
    [
        "Viper", "Falcon", "Comet", "Raven", "Cobra", "Wolf", "Tiger", "Hawk", "Phantom", "Rocket", "Badger", "Dragon", "Saber", "Hornet",
        "Jester", "Bandit", "Nomad", "Ghost", "Titan", "Blaze", "Storm", "Rebel", "Joker", "Spider", "Raptor", "Scorpion", "Bishop", "Hunter",
        "Rider", "Duke", "Fox", "Bear", "Shark", "Lynx", "Panther", "Eagle", "Jackal", "Mustang", "Otter", "Crow", "Python", "Rhino", "Bull",
        "Cricket", "Moose",
        "Mad_Dog", "Nova", "Orbit", "Zenith", "Quasar", "Pulsar", "Eclipse", "Meteor", "Cosmo", "Photon", "Vector", "Turbo", "Piston",
        "Diesel", "Gearbox", "Sparky", "Wrench", "Torch", "Anvil", "Hammer", "Dagger", "Lancer", "Archer", "Ranger", "Trooper", "Gambler",
        "Lucky", "Ace", "Domino", "Snake_Eyes", "Boxcar", "Whiskey", "Tango", "Zulu", "Echo", "Bravo", "Sierra", "Cowboy", "Sheriff",
        "Preacher", "Doc", "Professor", "Rookie", "Gramps", "Tex", "Dusty", "Rusty", "Smokey", "Tank", "Pickle", "Waffles", "Noodle",
    ];
    private const int Nouns = 45;
    private static readonly string[] First =
    [
        "Red", "Blue", "Black", "Silver", "Golden", "Iron", "Mad", "Lone", "Wild", "Night", "Ice", "Fire", "Steel", "Swift", "Silent", "Old",
        "Big", "Crazy", "Dark", "Star",
    ];
    private static readonly string[] Leaders = ["Admiral", "Commander", "General", "Marshal", "Commodore", "Captain"];

    [GeneratedRegex(@"^(?:mcp-cmd|research-cmd)(\d+)", RegexOptions.IgnoreCase)] private static partial Regex LeaderName();
    [GeneratedRegex(@"^mcp-(?:w(\d+)-)?b(\d+)(?:-|$)", RegexOptions.IgnoreCase)] private static partial Regex PilotName();
    [GeneratedRegex(@"\b(?:mcp|research)-[A-Za-z0-9-]*[A-Za-z0-9]", RegexOptions.IgnoreCase)] private static partial Regex InText();

    /// <summary>The name to show. A person's name comes back unchanged.</summary>
    public static string Shown(string name)
    {
        if (string.IsNullOrEmpty(name) || !BotNameRules.IsBot(Rules, name)) return name;
        if (LeaderName().Match(name) is { Success: true } leader && int.TryParse(leader.Groups[1].Value, out int side))
            return Leaders[side % Leaders.Length] + Ending;
        int number;
        if (PilotName().Match(name) is { Success: true } pilot && int.TryParse(pilot.Groups[2].Value, out int count) && count > 0)
        {
            int program = pilot.Groups[1].Success && int.TryParse(pilot.Groups[1].Value, out int p) && p > 0 ? p - 1 : 0;
            if (count <= SingleRounds && program < Programs) return Words[(count - 1) * Programs + program] + Ending;
            number = (count - 1) * Programs + program;
        }
        else
        {
            uint hash = 2166136261;
            foreach (char c in name) hash = (hash ^ c) * 16777619;
            number = (int)(hash % 900);
        }
        number = number * 7 % (Nouns * First.Length);   // neighbours do not share a word
        return $"{First[number / Nouns]}_{Words[number % Nouns]}{Ending}";
    }

    /// <summary>The same for the bot names inside a sentence of the server.</summary>
    public static string ShownIn(string text) => text is null || !text.Contains("mcp-", StringComparison.OrdinalIgnoreCase)
        && !text.Contains("research-cmd", StringComparison.OrdinalIgnoreCase) ? text! : InText().Replace(text, m => Shown(m.Value));

    /// <summary>A technical bot name or a shown one.</summary>
    public static bool IsBot(string name) => BotNameRules.IsBot(Rules, name) || name.EndsWith(Ending, StringComparison.Ordinal);

    private static readonly string[] Rules = BotNameRules.Defaults();
}
