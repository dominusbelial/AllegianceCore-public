namespace Allegiance.SinglePlayer;

/// <summary>Shared Classic/Modern LAN setup. Secrets live only for this launch.</summary>
public sealed class HostLanScreenModel
{
    /// <summary>HO1 — the choices themselves; the start window shows the same ones.</summary>
    public HostSetup Setup { get; } = new();
    public SkirmishOptions Options => Setup.Options with { HostInternet = Setup.Internet, InternetLobbyUrl = Setup.Internet ? Setup.Lobby : "" };
    public string PortText => Setup.PortText;
    public int Selected { get; private set; }
    public void UseInternetLobby(string? lobbyUrl)
    {
        Setup.Internet = lobbyUrl is not null;
        if (lobbyUrl is not null) Setup.UseLobby(lobbyUrl);
    }
    public const int StartRow = 7, BackRow = 8, RowCount = 9;
    public const string NetworkHelp = "Firewall blocked? Friends see no LAN listing or connection times out. Allow the game on your private network.";
    public const string InternetHelp = "Internet friends: forward TCP/UDP game port, or use a Tailscale address in Direct Connect. Host quitting ends the game.";
    public void Move(int delta) => Selected = (Selected + delta + RowCount) % RowCount;
    private HostField? Field => Selected switch { 0 => HostField.Name, 1 => HostField.Port, 2 => HostField.Password, _ => null };
    public void Type(char c) { if (Field is { } field) Setup.Type(field, c); }
    public void Backspace() { if (Field is { } field) Setup.Backspace(field); }
    public void Change(int delta)
    {
        switch (Selected)
        {
            case 3: Setup.StepSize(delta); break;
            case 4: Setup.StepDifficulty(delta); break;
            case 5: Setup.StepRace(enemy: false, delta); break;
            case 6: Setup.StepRace(enemy: true, delta); break;
        }
    }
    public SkirmishOptions CreateOptions() => Setup.Create();
    public string[] Rows =>
    [
        "Game name: " + Options.GameName,
        "Game port (TCP + UDP): " + PortText,
        "Password (optional): " + new string('*', Options.Password.Length),
        $"Bots + host: {Options.Size} {Options.TeamSize}v{Options.TeamSize}; friends join beside bots",
        "Bot difficulty: " + Options.Difficulty,
        "Your race: " + HostSetup.RaceName(Options.PlayerCiv),
        "Enemy race: " + HostSetup.RaceName(Options.EnemyCiv),
        Options.HostInternet ? "Host internet game (research tech, normal speed)" : "Host LAN game (research tech, normal speed)", "Back"
    ];
}
