using System.Globalization;

namespace Allegiance.SinglePlayer;

public enum HostField { Name, Port, Password, Lobby }

/// <summary>HO1 — the choices for a game others can join, and how each of them is changed. The one place for the game's menu, the start
/// window and <c>--serve</c>; what is allowed is said by <see cref="SkirmishOptions.CreateConfig"/> alone.</summary>
public sealed class HostSetup
{
    public SkirmishOptions Options { get; private set; } = new() { HostLan = true, StartAsSpectator = false };
    public string PortText { get; private set; } = SkirmishOptions.DefaultHostPort.ToString(CultureInfo.InvariantCulture);
    /// <summary>The lobby friends look in. Empty: none was set, and there is no built-in one.</summary>
    public string Lobby { get; private set; } = "";
    public bool Internet { get; set; }
    /// <summary>One match instead of one after the other. Without a player here the host ends after it; with one, everybody stays in the lobby.</summary>
    public bool StopAfterMatch { get; set; }

    public void UseLobby(string? url) => Lobby = url?.Trim() ?? "";

    public string Text(HostField field) => field switch
    {
        HostField.Name => Options.GameName, HostField.Port => PortText, HostField.Password => Options.Password, _ => Lobby,
    };

    public void Type(HostField field, char c)
    {
        if (c is < ' ' or > '~') return;
        string text = Text(field) + c;
        bool fits = field switch
        {
            HostField.Name => text.Length <= 63,
            HostField.Port => char.IsAsciiDigit(c) && text.Length <= 5,
            HostField.Password => text.Length <= 15,
            _ => c != ' ' && text.Length <= 200,
        };
        if (fits) Set(field, text);
    }

    public void Backspace(HostField field) { if (Text(field) is { Length: > 0 } text) Set(field, text[..^1]); }

    public void Set(HostField field, string text)
    {
        switch (field)
        {
            case HostField.Name: Options = Options with { GameName = text }; break;
            case HostField.Port: PortText = text; break;
            case HostField.Password: Options = Options with { Password = text }; break;
            default: Lobby = text; break;
        }
    }

    public void StepSize(int by)
    {
        var sizes = SkirmishOptions.HostSizes;
        Options = Options with { Size = sizes[(Array.IndexOf(sizes, Options.Size) + by + sizes.Length) % sizes.Length] };
    }
    public void StepDifficulty(int by) => Options = Options with { Difficulty = (SkirmishDifficulty)(((int)Options.Difficulty + by + 3) % 3) };
    public void StepCommander() => Options = Options with { Commander = Options.Commander == SkirmishCommander.AI ? SkirmishCommander.You : SkirmishCommander.AI };
    public void StepRace(bool enemy, int by)
    {
        var all = SkirmishOptions.Civilizations;
        int race = all[(Array.FindIndex(all, c => c.Id == (enemy ? Options.EnemyCiv : Options.PlayerCiv)) + by + all.Length) % all.Length].Id;
        Options = enemy ? Options with { EnemyCiv = race } : Options with { PlayerCiv = race };
    }
    public static string RaceName(int id) => SkirmishOptions.Civilizations.First(c => c.Id == id).Name;

    /// <summary>For tools that set a choice at once.</summary>
    public void Choose(Func<SkirmishOptions, SkirmishOptions> change) => Options = change(Options);

    /// <summary>The checked options. An <see cref="ArgumentException"/> says in one sentence what does not fit.</summary>
    /// <param name="hostOnly">Nobody plays on this computer.</param>
    public SkirmishOptions Create(bool hostOnly = false)
    {
        if (!int.TryParse(PortText, NumberStyles.None, CultureInfo.InvariantCulture, out int port)) throw new ArgumentException("Enter a game port of 1024..65534.");
        if (Internet && Lobby.Length == 0) throw new ArgumentException("Hosting over the internet needs a lobby. Enter the address of your community's lobby.");
        var options = Options with { HostPort = port, HostInternet = Internet, InternetLobbyUrl = Internet ? Lobby : "", SingleMatch = StopAfterMatch };
        if (hostOnly) options = options with { HostOnly = true, Commander = SkirmishCommander.AI };
        _ = options.CreateConfig();
        return options;
    }

    public void Apply(HostPrefs prefs)
    {
        Options = Options with
        {
            Size = SkirmishOptions.HostSizes.Contains(prefs.Size) ? prefs.Size : SkirmishSize.Small,
            Difficulty = Enum.IsDefined(prefs.Difficulty) ? prefs.Difficulty : SkirmishDifficulty.Normal,
            Commander = Enum.IsDefined(prefs.Commander) ? prefs.Commander : SkirmishCommander.AI,
            PlayerCiv = Known(prefs.PlayerCiv, Options.PlayerCiv), EnemyCiv = Known(prefs.EnemyCiv, Options.EnemyCiv),
            GameName = prefs.GameName is { Length: > 0 and <= 63 } name ? name : Options.GameName,
        };
        if (prefs.Port is >= 1024 and <= 65534) PortText = prefs.Port.ToString(CultureInfo.InvariantCulture);
        (Internet, StopAfterMatch) = (prefs.Internet, prefs.StopAfterMatch);
        static int Known(int race, int otherwise) => SkirmishOptions.Civilizations.Any(c => c.Id == race) ? race : otherwise;
    }

    public HostPrefs Remember() => new(Options.GameName, int.TryParse(PortText, NumberStyles.None, CultureInfo.InvariantCulture, out int port) ? port : SkirmishOptions.DefaultHostPort,
        Options.Size, Options.Difficulty, Options.Commander, Options.PlayerCiv, Options.EnemyCiv, Internet, StopAfterMatch);
}

/// <summary>HO1 — the last choices of somebody who hosted, in <c>player.json</c>. The password is never kept.</summary>
public sealed record HostPrefs(string GameName = "LAN game", int Port = SkirmishOptions.DefaultHostPort, SkirmishSize Size = SkirmishSize.Small,
    SkirmishDifficulty Difficulty = SkirmishDifficulty.Normal, SkirmishCommander Commander = SkirmishCommander.AI, int PlayerCiv = 25, int EnemyCiv = 3,
    bool Internet = false, bool StopAfterMatch = false);
