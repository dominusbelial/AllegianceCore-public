using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.StartWindow;
using Allegiance.Core.Sim;
using Allegiance.Server;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework.Input;
using static Check;

/// <summary>HO1 — the Host page: its pictures, and its rows by keys and pointer. A real game is hosted once, on this computer.</summary>
internal static class Host
{
    private static HostSetup Setup(Client client) => client.Get<HostLanScreenModel>("_hostLanScreen").Setup;

    private static void Type(Client client, string text) { foreach (char c in text) client.Call("TypeInStartWindow", c); client.Frames(2); }

    public static void Page(Client client)
    {
        client.Model.Show(StartPage.First); client.Choose("Play:Play");
        client.Press(Keys.Down); client.Press(Keys.Enter);
        Is(client.Model.Page == StartPage.Host, "DOWN and ENTER open the Host page");
        Is(client.Content.Tab == 0 && client.Row("Password").Entry && client.Content.Groups[0].Rows.All(r => r.Label != "Lobby address"), "the home network comes first, without a lobby");
        client.Click("Entry:Password"); Type(client, "topsecret");
        Is(client.Row("Password").Value == "*********" && Setup(client).Options.Password == "topsecret", "a password is not shown");
        client.Press(Keys.Escape);
        Is(client.Model.Page == StartPage.Host && client.Model.Editing is null, "ESC ends the typing first");
        client.Choose("Entry:Game name"); client.Press(Keys.Down); client.Press(Keys.Up);
        client.Choose("Entry:Game name"); Type(client, "!");
        Is(client.Row("Game name").Value == "LAN game!", "with the keys, typing needs no ENTER: " + client.Row("Game name").Value);
        client.Press(Keys.Enter);
        client.Choose("Stepper:Size"); client.Press(Keys.Right);
        Is(client.Row("Size").Value!.StartsWith("Medium"), "RIGHT changes the size");
        client.Click("Tab:Internet");
        client.Click("Button:Only host");
        Is(client.Get<string?>("_hostError")?.Contains("needs a lobby") == true && client.Get<HostedGame?>("_hosted") is null, "the internet without a lobby starts nothing and says why");
        client.Click("Tab:Home network");
        client.Click("Button:Back");
        Is(client.Model.Page == StartPage.First && Saved.Host is { Size: SkirmishSize.Medium, GameName: "LAN game!" }, "Back keeps the choices");
        Is(!File.ReadAllText(IntroPreferences.FilePath).Contains("topsecret"), "never the password");
    }

    /// <summary>Only host, for real: it starts, tells, asks before the window closes, and ends.</summary>
    public static void Run(Client client)
    {
        // The bots' program of a build from source looks for .NET here.
        if (Environment.GetEnvironmentVariable("DOTNET_ROOT") is null) Environment.SetEnvironmentVariable("DOTNET_ROOT", Path.GetFullPath(Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "../../..")));
        client.Model.Show(StartPage.First); client.Click("Button:Host a game");
        Setup(client).Choose(o => o with { Size = SkirmishSize.Small, Password = "word" });
        int port = FreePort();
        Setup(client).Set(HostField.Port, port.ToString());
        client.Click("Button:Only host");
        var hosted = client.Get<HostedGame?>("_hosted") ?? throw new InvalidOperationException("nothing hosted: " + client.Get<string?>("_hostError"));
        for (int i = 0; i < 6000 && hosted.Status.Match is not { Bots: >= 10 } && !hosted.Completion.IsCompleted; i++) { client.Frames(1); Thread.Sleep(20); }
        Is(hosted.Status.Match is { Bots: >= 10, People.Count: 0 }, "the bots are there: " + hosted.Completion.Exception?.GetBaseException().Message);
        Is(client.Row("Bots").Value == hosted.Status.Match!.Bots.ToString() && client.Row("Password").Value == "yes", "the page tells what runs");
        client.Press(Keys.Tab); Is(client.Model.Page == StartPage.Host, "TAB leaves no hosted game");
        Is((bool)client.Call("HostKeepsWindowOpen")! && client.Model.Question == StartQuestion.CloseHost, "closing the window asks");
        client.Press(Keys.Escape);
        Is(client.Model.Question == StartQuestion.None && !hosted.StopAsked, "ESC goes on hosting");
        client.Click("Button:Stop");
        for (int i = 0; i < 2000 && client.Get<HostedGame?>("_hosted") is not null; i++) { client.Frames(1); Thread.Sleep(20); }
        Is(client.Get<HostedGame?>("_hosted") is null && client.Get<string?>("_hostError") is null, "Stop without people ends it at once: " + client.Get<string?>("_hostError"));
        using var again = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Any, port); again.Start();
    }

    /// <summary>Host and play, for real: the window opens, the game starts, and this pilot is in it.</summary>
    public static void Play(Client client)
    {
        client.Click("Button:Host a game");
        Setup(client).Choose(o => o with { Size = SkirmishSize.Small, Password = "word" });
        Setup(client).Set(HostField.Port, FreePort().ToString());
        client.Click("Button:Host and play");
        if (client.Model.Question == StartQuestion.KeepWindow) { client.Press(Keys.Left); client.Press(Keys.Enter); }
        Is(client.View == "HostLan", "the start is shown on the menu's own page, not on " + client.View);
        for (int i = 0; i < 9000 && client.Get<object>("_state").ToString() is "Intro" or "Connecting"; i++) { client.Frames(1); Thread.Sleep(10); }
        Is(client.Get<object>("_state").ToString() is "SideSelect" or "ReadyCheck" or "Flying", $"the host is in the own game, not {client.Get<object>("_state")}: {client.Get<string>("_skirmishError")}");
        Is(client.Get<SkirmishHost?>("_skirmish")?.Options is { HostLan: true, HostOnly: false, Password: "word" }, "it is the game that was chosen");
        client.Call("StopSkirmish"); client.Frames(5);
        Is(client.View == "HostLan" && client.Get<SkirmishHost?>("_skirmish") is null, "after its end the hosting page of the menu is there again");
    }

    private static int FreePort()
    {
        using var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        return Math.Clamp(((System.Net.IPEndPoint)probe.LocalEndpoint).Port, 1024, 65533);
    }

    public static void Pictures(Client client, Action<string> both)
    {
        both("1-first");
        client.Click("Button:Host a game"); client.Hover("Stepper:Size");
        both("2-home");
        client.Click("Tab:Internet"); client.Click("Entry:Lobby address"); Type(client, "https://lobby.example");
        both("3-internet");
        client.Press(Keys.Enter);
        Setup(client).UseLobby("");
        client.Click("Button:Only host");
        both("4-no-lobby");
        client.Click("Tab:Home network");
        // A running game with friends in it, without running one: the numbers are made up.
        var hosted = (HostedGame)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(HostedGame));
        void Put(string field, object? value) => typeof(HostedGame).GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(hosted, value);
        Put("<Options>k__BackingField", new SkirmishOptions { HostLan = true, HostOnly = true, GameName = "Friday night", Password = "x", Size = SkirmishSize.Medium });
        Put("<Completion>k__BackingField", new TaskCompletionSource().Task);
        Put("_status", new HostStatus(HostPhase.Running, ["192.0.2.17:6073", "198.51.100.4:6073"],
            new HostedMatch(MissionStage.Started, 1484, 34, [new("Ann", "Iron Coalition"), new("Bert", "Ga'Taraan"), new("Chris", null)], 1), new HostedResult(1, "Ga'Taraan", 2710), null,
            new HostLoad(.18, 2_100_000_000, 6.2, 19, 61_000, 1), null));
        client.Model.Show(StartPage.Host); client.Set("_hosted", hosted); client.Model.Selected = "Button:Stop";
        both("5-running");
        client.Click("Button:Stop");
        both("6-stop");
        client.Press(Keys.Escape);
        client.Set("_hosted", null);
    }
}
