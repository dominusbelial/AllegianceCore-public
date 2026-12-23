// MA007 — the real client window playing the desktop's quick play against a server in this
// process. The lobby is an HttpMessageHandler, so nothing outside loopback is contacted.
// ALLEGIANCE_PLAYER_SETTINGS=<scratch>/player.json xvfb-run -a -s '-screen 0 1920x1080x24 -nolisten tcp' \
//   dotnet run --project tools/ma007-quick-play-proof --no-build -- --out <directory> --width 1920 --height 1080 [--bots]
using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Server;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

string Arg(string flag, string fallback) => Array.IndexOf(args, flag) is >= 0 and var i ? args[i + 1] : fallback;
if (Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS") is not { Length: > 0 } profile || !profile.EndsWith("player.json"))
    throw new InvalidOperationException("Set ALLEGIANCE_PLAYER_SETTINGS to a scratch player.json: this tool must not touch a real profile.");
Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = "MA007Pilot" }.Save();
string output = Path.GetFullPath(Arg("--out", "docs/reports/MA007_assets"));
Directory.CreateDirectory(output);
int width = int.Parse(Arg("--width", "1920")), height = int.Parse(Arg("--height", "1080"));
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
var lobby = new Lobby();
using var game = new Game1(new Game1.LaunchOptions
{
    Intro = true, PlayerName = "MA007Pilot", WindowWidth = width, WindowHeight = height,
    LobbyUrl = "http://127.0.0.1:5000", LobbyUrlExplicit = true,
});
game.Content.RootDirectory = content;
var proof = new Proof(game, lobby, output, $"{width}x{height}", args.Contains("--bots"));
game.Components.Add(proof);
game.Run();
return proof.Finished ? 0 : 1;

sealed class Proof(Game1 game, Lobby lobby, string output, string size, bool bots) : GameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IEnumerator<Func<bool>>? _script;
    private double _since;
    private LoopbackServer? _server;
    public bool Finished { get; private set; }

    private T Get<T>(string field) => (T)typeof(Game1).GetField(field, Hidden)!.GetValue(game)!;
    private void Set(string field, object? value) => typeof(Game1).GetField(field, Hidden)!.SetValue(game, value);
    private string State => Get<object>("_state").ToString()!;
    private string View => Get<object>("_introView").ToString()!;
    private QuickPlayRun? Run => Get<QuickPlayRun?>("_quickPlay");

    public override void Update(GameTime gameTime)
    {
        _script ??= Script().GetEnumerator();
        if (_watch.Elapsed.TotalSeconds - _since > 40) throw new TimeoutException($"MA007 proof stuck in {State}/{View}: {Run?.StepText}");
        if (_script.Current is { } ready && !ready()) return;
        _since = _watch.Elapsed.TotalSeconds;
        if (!_script.MoveNext()) { Finished = true; _server?.Dispose(); game.Exit(); }
    }

    private Func<bool> After(double seconds)
    {
        double until = _watch.Elapsed.TotalSeconds + seconds;
        return () => _watch.Elapsed.TotalSeconds >= until;
    }

    private IEnumerable<Func<bool>> Press(Keys key)
    {
        Set("_introProofKeys", new[] { key }); yield return After(0.12);
        Set("_introProofKeys", Array.Empty<Keys>()); yield return After(0.12);
    }

    private IEnumerable<Func<bool>> Shot(string name)
    {
        yield return After(0.3);
        // A style change commits on its own frame and republishes the chrome: ask again after it.
        Skin(_skin);
        yield return After(0.3);
        if (Get<ScreenSkinRegistry>("_screenSkins").Active.Id != _skin) throw new InvalidOperationException($"{name}: the {_skin} chrome is not active");
        Set("_autoshotDir", output);
        Set("_autoShotName", $"{name}_{size}");
        Set("_autoShotScheduled", true);
        yield return () => !Get<bool>("_autoShotScheduled");
        yield return After(0.3);
        foreach (string png in Directory.GetFiles(output, $"{name}_{size}*.png"))
        {
            using (var picture = Texture2D.FromFile(game.GraphicsDevice, png))
            using (var jpeg = File.Create(Path.ChangeExtension(png, ".jpg")))
                picture.SaveAsJpeg(jpeg, picture.Width, picture.Height);
            File.Delete(png);
        }
        Console.WriteLine($"[ma007-proof] {name} state={State} view={View} step='{Run?.StepText}' reason='{Run?.Reason}' notice='{Get<string?>("_quickPlayNotice")}'");
    }

    private string _skin = HudSkinIds.Classic;
    private void Skin(string id)
    {
        _skin = id;
        Get<HudSettings>("_hudSettings").Style = id == HudSkinIds.Modern ? HudStyle.Modern : HudStyle.Classic;
        Get<ScreenSkinRegistry>("_screenSkins").Publish(id, id == HudSkinIds.Jet);
    }

    private void Serve(bool started)
    {
        _server?.Dispose();
        _server = new LoopbackServer(started);
        lobby.Rows = [Lobby.Open("Loopback match", _server.Port, players: 3)];
    }

    private IEnumerable<Func<bool>> Leave()
    {
        // The proof's own way back to the menu between scenes.
        Get<ConnectionSession>("_session").Dispose();
        Set("_session", new ConnectionSession());
        typeof(Game1).GetMethod("WireSession", Hidden)!.Invoke(game, [Get<ConnectionSession>("_session")]);
        Set("_disconnectTransitioned", false);
        Set("_dockedActive", false);
        Set("_state", Enum.Parse(typeof(Game1).GetField("_state", Hidden)!.FieldType, "Intro"));
        Set("_introView", Enum.Parse(typeof(Game1).GetField("_introView", Hidden)!.FieldType, "Main"));
        yield return After(0.3);
    }

    private IEnumerable<Func<bool>> Script()
    {
        yield return () => State == "Intro" && _watch.Elapsed.TotalSeconds > 2;
        Get<HttpClient>("_http").Dispose();
        Set("_http", new HttpClient(lobby) { BaseAddress = new Uri("http://127.0.0.1:5000/") });
        foreach (var w in Shot("menu_idle")) yield return w;
        foreach (var w in Press(Keys.Right)) yield return w;
        foreach (var w in Shot("menu_focused")) yield return w;
        Skin(HudSkinIds.Jet);
        foreach (var w in Shot("menu_jet")) yield return w;
        Skin(HudSkinIds.Classic);

        // A match that has not started holds the run on its last step.
        Serve(started: false);
        foreach (var w in Press(Keys.Enter)) yield return w;
        yield return () => Run?.StepNumber == 5;
        foreach (var w in Shot("progress")) yield return w;
        foreach (var w in Press(Keys.Escape)) yield return w;
        yield return () => State == "Intro" && View == "Main" && _server!.Seats == 0;
        Console.WriteLine($"[ma007-proof] cancelled: seats={_server!.Seats} connected={Get<ConnectionSession>("_session").Connected}");

        lobby.Down = true;
        foreach (var w in Press(Keys.Enter)) yield return w;
        yield return () => Run?.State == QuickPlayRun.Outcome.Failed;
        foreach (var w in Shot("failed")) yield return w;
        Skin(HudSkinIds.Jet);
        foreach (var w in Shot("failed_jet")) yield return w;
        Skin(HudSkinIds.Classic);
        foreach (var w in Press(Keys.Escape)) yield return w;
        lobby.Down = false;

        var open = lobby.Rows;
        lobby.Rows = [open[0] with { AcceptsGuests = false, Verified = true, IdentityServerId = "fixture" }];
        foreach (var w in Press(Keys.Enter)) yield return w;
        yield return () => View == "Main";
        foreach (var w in Shot("sign_in")) yield return w;

        // Nothing the client can offer: the purchase fails, the hangar shows why.
        Serve(started: true);
        var catalogue = Get<ShopCatalog>("_shopCatalog");
        Set("_shopCatalog", ShopCatalog.Empty);
        foreach (var w in Press(Keys.Enter)) yield return w;
        yield return () => State == "Flying";
        Set("_shopCatalog", catalogue);
        yield return After(1);
        foreach (string style in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
        {
            Skin(style);
            foreach (var w in Shot("hangar_" + style)) yield return w;
        }
        foreach (var w in Leave()) yield return w;

        foreach (string style in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
        {
            Serve(started: true);
            Skin(style);
            Set("_quickPlayFocused", true);
            foreach (var w in Press(Keys.Enter)) yield return w;
            yield return () => State == "Flying";
            yield return After(4);
            foreach (var w in Shot("flight_" + style)) yield return w;
            foreach (var w in Leave()) yield return w;
        }

        if (!bots) yield break;
        lobby.Down = true;
        Set("_quickPlayFocused", true);
        foreach (var w in Press(Keys.Enter)) yield return w;
        yield return () => Run?.State == QuickPlayRun.Outcome.Failed;
        foreach (var w in Press(Keys.Up)) yield return w;   // Play against bots
        foreach (var w in Press(Keys.Enter)) yield return w;
        yield return () => State == "Flying";
        var skirmish = Get<Allegiance.SinglePlayer.SkirmishHost>("_skirmish");
        Console.WriteLine($"[ma007-proof] bots match difficulty={skirmish.Options.Difficulty} remembered={IntroPreferences.Load().Skirmish is not null}");
        yield return After(3);
        foreach (var w in Shot("bots")) yield return w;
        typeof(Game1).GetMethod("StopSkirmish", Hidden)!.Invoke(game, null);
        yield return After(1);
    }
}

sealed class LoopbackServer : IDisposable
{
    private readonly Server _server = new();
    private readonly Thread _thread;
    private volatile bool _stop;
    private volatile int _seats;
    public int Port { get; }
    public int Seats => _seats;
    public LoopbackServer(bool started)
    {
        _server.Boot(new ServerConfig
        {
            ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
            Games = [new GameConfig { Name = "Loopback match", Map = "XXV_simple.igc", Teams = 2, CivIds = [25, 3],
                SideNames = ["Alpha", "Bravo"], AutoStart = false }],
        });
        Port = _server.BoundPort;
        if (started) _server.Missions[0].Stage = MissionStage.Started;
        _thread = new Thread(() =>
        {
            while (!_stop)
            {
                _server.TickSim();
                _seats = _server.LivePlayerCount;
                Thread.Sleep(20);
            }
        }) { IsBackground = true };
        _thread.Start();
    }
    public void Dispose() { _stop = true; _thread.Join(); _server.Dispose(); }
}

sealed class Lobby : HttpMessageHandler
{
    public volatile ServerListing[] Rows = [];
    public volatile bool Down;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (Down) throw new HttpRequestException("local fixture");
        bool list = request.RequestUri!.AbsolutePath == "/api/servers";
        return Task.FromResult(new HttpResponseMessage(list ? HttpStatusCode.OK : HttpStatusCode.NotFound)
        { Content = new StringContent(list ? JsonSerializer.Serialize(Rows) : "", Encoding.UTF8, "application/json") });
    }
    public static ServerListing Open(string name, int port, int players) => new(name, name, "127.0.0.1", port, players, 200, name,
        "PCore001.igc", "1.0.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
        Game: new(true, 0x7fff, true, true, true, true, false, false, false, false, false, false, -1, 1000,
            MaxPlayersPerGame: 200, AnySlotsAvailable: true, GuaranteedSlotsAvailable: true), AcceptsGuests: true);
}
