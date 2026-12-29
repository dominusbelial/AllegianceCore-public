using Allegiance.ClientCore.MonoGame.StartWindow;
using Allegiance.Core.Sim;
using Allegiance.SinglePlayer;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>HO1 — the Host page of the start window: the choices of the two hosting entries in the game's menu, and a game that runs with
/// nobody playing on this computer. Nothing listens on the network before one of its two buttons is pressed.</summary>
public sealed partial class Game1
{
    private HostedGame? _hosted;
    private string? _hostError;
    private bool _hostChoicesRead, _exitWhenHostEnds;
    /// <summary>What "Host and play" starts once the game's window is there.</summary>
    private SkirmishOptions? _hostThenPlay;

    private HostSetup HostChoices => _hostLanScreen.Setup;
    private bool Hosting => _hosted is not null;

    // ── the choices ─────────────────────────────────────────────────────────

    /// <summary>The last ones, once in a run of the game.</summary>
    private void RememberHostChoices()
    {
        if (_hostChoicesRead) return;
        _hostChoicesRead = true;
        if (IntroPreferences.Load(_playerPrefsPath).Host is { } saved) HostChoices.Apply(saved);
    }

    private void KeepHostChoices() => ChangeSoundPreferences(p => p.Host = HostChoices.Remember());

    private void OpenHostPage()
    {
        RememberHostChoices();
        // The built-in value points at this computer itself: no lobby was set.
        if (HostChoices.Lobby.Length == 0 && _lobbyUrl.Length > 0 && _lobbyUrl != ServerListing.LobbyUrlDefault) HostChoices.UseLobby(_lobbyUrl);
        _hostError = null;
        _start.Show(StartPage.Host);
    }

    private const string LobbyRow = "Lobby address";

    private LauncherContent HostContent()
    {
        if (_hosted is { } hosted) return HostedContent(hosted);
        var setup = HostChoices;
        var o = setup.Options;
        StartRow Text(string label, HostField field, string detail) => new(label, field == HostField.Password ? new string('*', o.Password.Length) : setup.Text(field), detail,
            _ => _start.Editing = $"{ItemKind.Entry}:{label}", Entry: true);
        StartRow Step(string label, string value, string? detail, Action<int> step) => new(label, value, detail, d => { _hostError = null; step(d == 0 ? 1 : d); }, Choice: true);
        StartRow Place(string label, bool internet, string detail) => new(label, null, detail, _ => { setup.Internet = internet; _hostError = null; }, Button: true);

        var game = new List<StartRow>
        {
            Text("Game name", HostField.Name, "what your friends see in the list of games"),
            Text("Password", HostField.Password, "up to 15 characters; without one everybody who finds the game can join; it is not saved"),
        };
        if (setup.Internet) game.Add(Text(LobbyRow, HostField.Lobby, "the lobby that lists your game, https://...; your friends open Play Online with the same one"));
        string? advice = HostAdvice.For(o.Size, HostAdvice.ThisComputer);
        StartRow[] battle =
        [
            Step("Size", $"{o.Size}, {o.TeamSize} v {o.TeamSize}", advice ?? "bots on each side; your friends join beside them", setup.StepSize),
            Step("Bots", o.Difficulty.ToString(), "how well the bots fly and fight", setup.StepDifficulty),
            Step("Your side", HostSetup.RaceName(o.PlayerCiv), "the race of the first side, yours when you play", d => setup.StepRace(false, d)),
            Step("Other side", HostSetup.RaceName(o.EnemyCiv), "the race of the second side", d => setup.StepRace(true, d)),
            Step("Commander", o.Commander == SkirmishCommander.AI ? "AI" : "You", "who commands your side when you play; when you only host, the AI commands both sides", _ => setup.StepCommander()),
        ];
        StartRow[] more =
        [
            Text("Port", HostField.Port, "TCP and UDP; friends find the game with the next number on UDP; let both through your firewall"),
            Step("After a match", setup.StopAfterMatch ? "Stop" : "Next match", "Next match: it starts by itself. Stop: one match only, then nothing more starts", _ => setup.StopAfterMatch = !setup.StopAfterMatch),
        ];
        return new([Place("Home network", false, "for friends in the same house: they find the game with Find Server"),
                Place("Internet", true, "for friends elsewhere: a lobby lists the game and helps your friends to reach this computer")], setup.Internet ? 1 : 0, null,
            new("Back", null, "to the first page", _ => { KeepHostChoices(); _startSummary = null; _start.Show(StartPage.First); }, Button: true),
            [
                new("Host and play", null, "opens the game to others and starts it here, with you in it", _ => HostFromStart(play: true), Button: true, Main: true),
                new("Only host", null, "this computer runs the game and the bots for your friends; this window shows how it goes", _ => HostFromStart(play: false), Button: true),
            ],
            [new("The game", game), new("The battle", battle), new("More", more)], [], 0);
    }

    private void HostFromStart(bool play)
    {
        _hostError = null;
        SkirmishOptions options;
        try { options = HostChoices.Create(hostOnly: !play); }
        catch (ArgumentException e) { _hostError = e.Message; return; }
        KeepHostChoices();
        _start.Editing = null;
        if (play) { _hostThenPlay = options; PlayFromStart(); return; }
        _hosted = HostedGame.Start(options, HostChoices.StopAfterMatch, _serverArtworkPath);
        _start.Selected = "Button:Stop";
        Console.WriteLine($"[host] hosting without a pilot here: {options.Size}, port {options.HostPort}, {(options.HostInternet ? "internet" : "home network")}");
    }

    /// <summary>After "Host and play", once the start window is gone. The menu's own page shows how the start goes and what went wrong.</summary>
    private void PlayHostedGame()
    {
        if (_hostThenPlay is not { } options) return;
        _hostThenPlay = null;
        _introView = IntroView.HostLan;
        _skirmishError = "";
        BeginSkirmish(options, _pilotBuf.Length > 0 ? _pilotBuf.ToString() : _playerName);
    }

    // ── typing ──────────────────────────────────────────────────────────────

    private static HostField? FieldOf(string? id) => id switch
    {
        "Entry:Game name" => HostField.Name, "Entry:Password" => HostField.Password, "Entry:" + LobbyRow => HostField.Lobby, "Entry:Port" => HostField.Port, _ => null,
    };

    private void TypeOnHostPage(char typed)
    {
        if (_start.Question != StartQuestion.None || Hosting) return;
        // With the keys, typing on a chosen text needs no ENTER first. The pointer passes over texts all the time.
        if (_start.Editing is null && _start.ByKeys && FieldOf(_start.Selected) is not null && typed >= ' ') _start.Editing = _start.Selected;
        if (FieldOf(_start.Editing) is not { } field) return;
        _hostError = null;
        if (typed == '\b') HostChoices.Backspace(field); else HostChoices.Type(field, typed);
    }

    /// <summary>True: the key only ended the typing.</summary>
    private bool StopTyping(bool enter, bool away, bool escape)
    {
        if (_start.Editing is not { } text || !(enter || away || escape)) return false;
        (_start.Selected, _start.Editing) = (text, null);
        return !away;
    }

    // ── while it runs ───────────────────────────────────────────────────────

    private LauncherContent HostedContent(HostedGame hosted)
    {
        var status = hosted.Status;
        var o = hosted.Options;
        StartRow Line(string label, string value, string? detail = null) => new(label, value, detail, _ => { }, Fixed: true);
        var friends = new List<StartRow>();
        var addresses = status.Addresses.Take(3).ToArray();
        for (int i = 0; i < addresses.Length; i++) friends.Add(Line(i == 0 ? "Address" : $"or ({i + 1})", addresses[i], "for Direct Connect; in the same network Find Server lists the game by itself"));
        if (addresses.Length == 0) friends.Add(Line("Address", status.Phase == HostPhase.Starting ? "..." : "no network found"));
        friends.Add(Line("Password", o.Password.Length > 0 ? "yes" : "none"));
        friends.Add(Line("Internet", o.HostInternet ? status.Listing ?? "..." : "not listed, home network only", o.HostInternet ? status.Listing : null));

        var match = status.Match;
        string stage = match switch
        {
            null => status.Phase == HostPhase.Stopping ? "stopping..." : "starting...",
            { Stage: MissionStage.Started } => HostTeller.Clock(match.Seconds),
            _ => status.LastResult is null ? "about to start" : "the next one is about to start",
        };
        var battle = new List<StartRow> { Line("Match time", stage), Line("Bots", (match?.Bots ?? 0).ToString()), Line("People", (match?.People.Count ?? 0).ToString()) };
        if (status.LastResult is { } last) battle.Add(Line("Last match", $"{(last.Winner is { } winner ? winner + " won" : "a draw")}, {HostTeller.Clock(last.Seconds)}"));

        var people = new List<StartRow>();
        const int most = 6;
        var there = match?.People ?? [];
        // Two people may have the same name: a row needs one of its own.
        for (int i = 0; i < Math.Min(there.Count, there.Count > most ? most - 1 : most); i++) people.Add(Line($"{i + 1}. {there[i].Name}", there[i].Side ?? "choosing a side"));
        if (there.Count > most) people.Add(Line("and", $"{there.Count - most + 1} more"));
        if (there.Count == 0) people.Add(Line("Nobody yet", ""));

        List<StartRow> computer = [];
        if (status.Load is { } load)
        {
            computer.Add(Line("Load", load.Slowed ? $"too much: the game runs at {load.Speed * 100:F0} % speed" : load.Word, load.Slowed ? "a smaller size, or closing other programs, helps" : null));
            computer.Add(Line("Processor", $"{load.Cpu * 100:F0} %", "the server and the bots together"));
            computer.Add(Line("Memory", $"{load.MemoryBytes / 1073741824.0:F1} GB", "the server and the bots together"));
            computer.Add(Line("Upload", $"{load.UploadPerSecond / 1024:F0} KB/s", "what goes to your friends; the bots here do not count"));
        }
        else computer.Add(Line("Load", "..."));
        bool stopping = hosted.StopAsked;
        return new([], 0, null, null, [new(stopping ? "Stopping..." : "Stop", null, "ends the game for everybody", _ => AskToStopHost(), Button: true, Main: true)],
            [new("For your friends", friends), new("The match", battle), new("Players", people), new("This computer", computer)], [], 0);
    }

    private void DrawHostTitle(LauncherPainter paint, LauncherPalette ink, LauncherLayout layout)
        => paint.Write(paint.Title, _hosted is { } hosted ? hosted.Options.GameName : "Host a game",
            Hosting ? new(LauncherLayout.Edge, 19, 600, 36) : new(LauncherLayout.Edge + 150, 19, 260, 36), ink.Text);

    private string HostNote() => _hosted is { } hosted ? hosted.Status.Notice ?? "Friends join with Play LAN or Direct Connect" + (hosted.Options.HostInternet ? ", or with Play Online on the same lobby." : ".")
        : HostChoices.Internet && HostChoices.Lobby.Length == 0 ? "The internet needs a lobby, and none is set. Enter the address of your community's lobby." : "Others can join only after you press one of the two buttons.";

    private void FollowHostedGame()
    {
        if (_hosted is not { Completion.IsCompleted: true } hosted) return;
        _hosted = null;
        if (hosted.Completion.Exception?.GetBaseException() is { } wrong) { _hostError = wrong.Message; Console.WriteLine($"[host] ended: {wrong}"); }
        else Console.WriteLine("[host] ended");
        if (_start.Question is StartQuestion.StopHost or StartQuestion.CloseHost) _start.Answered();
        if (_exitWhenHostEnds) { Exit(); return; }
        _start.Selected = "Button:Only host";
    }

    private void AskToStopHost()
    {
        if (_hosted is not { StopAsked: false } hosted) return;
        if (hosted.Status.Match?.People.Count > 0) _start.Ask(StartQuestion.StopHost, _nowSeconds);
        else hosted.Stop();
    }

    /// <summary>The window's cross while a game is hosted: the first time a question, the second time it is an answer.</summary>
    private bool HostKeepsWindowOpen()
    {
        if (_hosted is not { Completion.IsCompleted: false } hosted || _exitWhenHostEnds) return false;
        if (_start.Question == StartQuestion.CloseHost) { AnswerAboutHost(StartQuestion.CloseHost, true); _start.Answered(); }
        else if (hosted.StopAsked) _exitWhenHostEnds = true;
        else _start.Ask(StartQuestion.CloseHost, _nowSeconds);
        return true;
    }

    private bool AnswerAboutHost(StartQuestion question, bool yes)
    {
        if (question is not (StartQuestion.StopHost or StartQuestion.CloseHost)) return false;
        if (!yes) return true;
        _exitWhenHostEnds = question == StartQuestion.CloseHost;
        _hosted?.Stop();
        return true;
    }

    private (string, string, string, string, string) HostQuestion()
    {
        int people = _hosted?.Status.Match?.People.Count ?? 0;
        string who = people switch { 0 => "Nobody has joined.", 1 => "One person is in the match.", _ => $"{people} people are in the match." };
        return (_start.Question == StartQuestion.CloseHost ? "Stop hosting and close?" : "Stop hosting?", who, "The game ends for everybody.", _start.Question == StartQuestion.CloseHost ? "Stop and close" : "Stop", "Go on hosting");
    }

    /// <summary>The program ends: friends get their goodbye, the bots' programs are closed.</summary>
    private void EndHostedGame()
    {
        if (_hosted is not { } hosted) return;
        _hosted = null;
        hosted.Stop();
        try { hosted.Completion.Wait(TimeSpan.FromSeconds(20)); }
        catch (AggregateException e) { Console.WriteLine($"[host] ended: {e.GetBaseException().Message}"); }
    }
}
