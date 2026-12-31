using System.Diagnostics;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Capture;
using Allegiance.ClientCore.MonoGame.Discovery;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.StartWindow;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

/// <summary>What comes between Play and the flight, in the real client.</summary>
internal static class Menus
{
    public static readonly string[] Pages = ["1-main", "2-options", "3-visuals", "4-find-server", "5-skirmish", "6-credits", "7-career", "8-escape-menu", "9-controls"];

    public static void Pictures(string output, string sizes, bool pages, bool sides)
    {
        foreach (string size in sizes.Split(','))
            foreach (bool classic in new[] { false, true })
            {
                int[] at = size.Split('x').Select(int.Parse).ToArray();
                string kind = classic ? "classic" : "modern";
                void Save(Client client, string name) => File.WriteAllBytes(Path.Combine(output, $"{name}-{kind}-{size}.png"), CapturePngSaver.Encode(client.Frame(), at[0], at[1]));
                Client.FreshProfile();
                if (pages) using (var client = At(at[0], at[1], classic))
                {
                    foreach (string page in Pages) { Open(client, page); Sky(client); Save(client, page); Close(client); }
                }
                if (!sides) continue;
                using var lobby = new Lobby();
                using (var client = new Client(new() { DirectHost = "127.0.0.1", DirectPort = (ushort)lobby.Port, PlayerName = "Pilot" }))
                {
                    client.Resize(new(at[0], at[1]));
                    if (classic) client.Call("ApplyLook", WholeLooks.Of(WholeLook.Original), (Action<IntroPreferences>)(_ => { }));
                    client.UntilState("SideSelect");
                    client.Frames(2);
                    if (client.Get<ISkyRenderer?>("_menuSky") is not null) throw new InvalidOperationException("the menu's sky is still there after the menus");
                    client.Frames(120);
                    Save(client, "a-side-select");
                    client.Call("RequestSideSelectSide", (short)0);
                    client.UntilState("ReadyCheck");
                    var world = client.Get<ConnectionSession>("_session").World;
                    foreach (string line in new[] { "all pilots: form up", "ready when you are" })
                        world.Apply(new ChatMessage { Message = line, ChatTarget = (int)ChatTarget.Admin, SidSender = world.MyShipId ?? 0 });
                    client.Frames(120);
                    Save(client, "b-ready-check");
                }
            }
    }

    /// <summary>The game's picture in New and Best looking, the sky in the original's look, changed while the menu is open.</summary>
    public static void LookSwitch(Client client, Action<bool, string> check)
    {
        foreach (var look in new[] { WholeLook.New, WholeLook.Original, WholeLook.Best, WholeLook.Original, WholeLook.New })
        {
            client.Call("ApplyLook", WholeLooks.Of(look), (Action<IntroPreferences>)(_ => { }));
            client.Frames(2);
            bool picture = client.Get<Texture2D?>("_shippedMenuPicture") is not null, sky = client.Get<ISkyRenderer?>("_menuSky") is not null;
            check(picture == (look != WholeLook.Original) && sky != picture, $"{look} in the menu: picture {picture}, sky {sky}");
        }
    }

    public static Client At(int width, int height, bool classic)
    {
        var client = new Client(new() { Intro = true, PlayerName = "Pilot" });
        client.Resize(new(width, height));
        if (classic) client.Call("ApplyLook", WholeLooks.Of(WholeLook.Original), (Action<IntroPreferences>)(_ => { }));
        client.Frames(5);
        return client;
    }

    public static void Open(Client client, string page)
    {
        void View(string name) => client.Set("_introView", Enum.Parse(client.Get<object>("_introView").GetType(), name));
        switch (page[2..])
        {
            case "options": client.Get<OptionsMenuModel>("_optionsMenu").Reset(); View("Settings"); break;
            case "visuals": typeof(OptionsMenuModel).GetProperty("Current")!.SetValue(client.Get<OptionsMenuModel>("_optionsMenu"), OptionsMenuModel.Page.Visuals); View("Settings"); break;
            case "find-server":
                View("FindServer");
                client.Get<List<DiscoveredServer>>("_introFound").AddRange(Enumerable.Range(1, 9).Select(i => new DiscoveredServer($"Server {i}", $"203.0.113.{i}", 6073, default, 20 + i, "Brawl", i, 24, "1.0.0", $"Friday night game {i}")));
                break;
            case "skirmish": View("SkirmishSetup"); break;
            case "credits": View("Credits"); break;
            case "career": View("Career"); break;
            case "escape-menu": client.Set("_mainMenuVisible", true); break;
            case "controls": client.Call("ToggleKeyBindings"); break;
        }
    }

    public static void Close(Client client)
    {
        client.Set("_mainMenuVisible", false);
        if (client.Get<bool>("_keyBindVisible")) client.Call("ToggleKeyBindings");
        client.Set("_introView", Enum.Parse(client.Get<object>("_introView").GetType(), "Main"));
    }

    /// <summary>Until the sky is complete and faded in.</summary>
    public static void Sky(Client client)
    {
        client.Frames(5);
        if (client.Get<Texture2D?>("_shippedMenuPicture") is not null) return;   // no sky is made behind the picture
        var watch = Stopwatch.StartNew();
        while (client.Get<Allegiance.ClientCore.MonoGame.Rendering.Sky.ProceduralSkyRenderer?>("_proceduralSky") is { Settled: false } && watch.Elapsed.TotalSeconds < 30) client.Frames(1);
    }

    /// <summary>Milliseconds for one picture of the main menu, sky off and on by turns, each waited for.</summary>
    public static void Cost(int width, int height)
    {
        Client.FreshProfile();
        using var client = At(width, height, false);
        client.Set("_quickPlayMouse", new Microsoft.Xna.Framework.Input.MouseState());
        var visuals = client.Get<VisualOptions>("_visuals");
        visuals.SetToggle(VisualFlags.MenuPictureKey, false);
        Sky(client);
        var device = client.Game.GraphicsDevice;
        using var target = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8);
        var one = new Color[1];
        double Run(bool sky)
        {
            visuals.SetToggle(VisualFlags.MenuSkyKey, sky);
            var watch = new Stopwatch();
            for (int i = 0; i < 260; i++)
            {
                if (i == 60) { target.GetData(0, new Rectangle(0, 0, 1, 1), one, 0, 1); watch.Start(); }
                device.SetRenderTarget(target);
                device.Clear(Color.Black);
                client.Call("DrawPreparedFrame", new GameTime(), false, false);
                device.SetRenderTarget(null);
            }
            target.GetData(0, new Rectangle(0, 0, 1, 1), one, 0, 1);
            return watch.Elapsed.TotalMilliseconds / 200;
        }
        Run(true); Sky(client);
        var off = new List<double>(); var on = new List<double>();
        for (int i = 0; i < 7; i++) { off.Add(Run(false)); Run(true); on.Add(Run(true)); }
        string Text(List<double> of) { of.Sort(); return FormattableString.Invariant($"{of[3]:F3} ms ({of[0]:F3} to {of[^1]:F3})"); }
        Console.WriteLine($"main menu {width}x{height}: sky off {Text(off)}, sky on {Text(on)}; {device.Adapter.Description}");
    }

    private sealed class Lobby : IDisposable
    {
        private readonly Allegiance.Server.Server _server = new() { SpawnInitialMinersAtBoot = false };
        private readonly CancellationTokenSource _stop = new();
        private readonly Thread _ticker;
        public int Port => _server.BoundPort;

        public Lobby()
        {
            _server.Boot(new Allegiance.Server.ServerConfig
            {
                ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20, SideSelectAutoSeatSeconds = 600,
                Games = [new Allegiance.Server.GameConfig { Name = "Friday night", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
            });
            _ticker = new Thread(() => { while (!_stop.IsCancellationRequested) { _server.TickSim(); Thread.Sleep(5); } });
            _ticker.Start();
        }

        public void Dispose() { _stop.Cancel(); _ticker.Join(); _server.Dispose(); }
    }
}
