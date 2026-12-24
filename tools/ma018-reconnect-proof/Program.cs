// MA018 — the real client window losing its connection to a real server in this process, in every HUD style.
// MA018B — the client is told nothing: it takes the 20 seconds from the server's logon answer.
// ALLEGIANCE_PLAYER_SETTINGS=<scratch>/player.json xvfb-run -a -s '-screen 0 1920x1080x24 -nolisten tcp' \
//   dotnet run --project tools/ma018-reconnect-proof --no-build -- --out <directory> --width 1920 --height 1080
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Server;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

string Arg(string flag, string fallback) => Array.IndexOf(args, flag) is >= 0 and var i ? args[i + 1] : fallback;
if (Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS") is not { Length: > 0 } profile || !profile.EndsWith("player.json"))
    throw new InvalidOperationException("Set ALLEGIANCE_PLAYER_SETTINGS to a scratch player.json: this tool must not touch a real profile.");
Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = "MA018Pilot" }.Save();
Environment.SetEnvironmentVariable("ALLEGIANCE_RECONNECT_GRACE_SECONDS", null);
string output = Path.GetFullPath(Arg("--out", "docs/reports/MA018_assets"));
Directory.CreateDirectory(output);
int width = int.Parse(Arg("--width", "1920")), height = int.Parse(Arg("--height", "1080"));
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
var lobby = new Lobby();
using var game = new Game1(new Game1.LaunchOptions
{
    Intro = true, PlayerName = "MA018Pilot", WindowWidth = width, WindowHeight = height,
    LobbyUrl = "http://127.0.0.1:5000", LobbyUrlExplicit = true,
});
game.Content.RootDirectory = content;
var proof = new Proof(game, lobby, output, $"{width}x{height}", Arg("--styles", "classic,modern,jet").Split(','));
game.Components.Add(proof);
game.Run();
return proof.Finished ? 0 : 1;

sealed class Proof(Game1 game, Lobby lobby, string output, string size, string[] styles) : GameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IEnumerator<Func<bool>>? _script;
    private double _since;
    private LoopbackServer? _server;
    private string _skin = HudSkinIds.Classic;
    public bool Finished { get; private set; }

    private T Get<T>(string field) => (T)typeof(Game1).GetField(field, Hidden)!.GetValue(game)!;
    private void Set(string field, object? value) => typeof(Game1).GetField(field, Hidden)!.SetValue(game, value);
    private string State => Get<object>("_state").ToString()!;
    private ConnectionSession Session => Get<ConnectionSession>("_session");
    private ReconnectNotice? Notice => Get<ReconnectNotice?>("_reconnectNotice");

    public override void Update(GameTime gameTime)
    {
        _script ??= Script().GetEnumerator();
        if (_watch.Elapsed.TotalSeconds - _since > 40)
            throw new TimeoutException($"MA018 proof stuck in {State}: notice='{Notice?.Title}' ending={Session.Ending} {Get<QuickPlayRun?>("_quickPlay")?.StepText}");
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
        Set("_introProofKeys", new[] { key }); yield return After(0.15);
        Set("_introProofKeys", Array.Empty<Keys>()); yield return After(0.15);
    }

    private IEnumerable<Func<bool>> Shot(string name)
    {
        Set("_autoshotDir", output);
        Set("_autoShotName", $"{name}_{_skin}_{size}");
        Set("_autoShotScheduled", true);
        yield return () => !Get<bool>("_autoShotScheduled");
        foreach (string png in Directory.GetFiles(output, $"{name}_{_skin}_{size}*.png"))
        {
            using (var picture = Texture2D.FromFile(game.GraphicsDevice, png))
            using (var jpeg = File.Create(Path.ChangeExtension(png, ".jpg")))
                picture.SaveAsJpeg(jpeg, picture.Width, picture.Height);
            File.Delete(png);
        }
        Console.WriteLine($"[ma018-proof] {name} {_skin} state={State} ending={Session.Ending} title='{Notice?.Title}' toast='{Get<string?>("_reconnectToast")}'");
    }

    /// <summary>Stages of one style on one picture, two in a row.</summary>
    private void Sheet(string name, params string[] stages)
    {
        var device = game.GraphicsDevice;
        var pictures = stages
            .Select(n => Texture2D.FromFile(device, Path.Combine(output, $"{n}_{_skin}_{size}.jpg"))).ToArray();
        int w = Math.Min(960, pictures[0].Width), h = w * pictures[0].Height / pictures[0].Width;
        var old = device.GetRenderTargets();
        using var target = new RenderTarget2D(device, w * 2, h * (stages.Length / 2));
        using var batch = new SpriteBatch(device);
        device.SetRenderTarget(target);
        batch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.LinearClamp);
        for (int i = 0; i < pictures.Length; i++) batch.Draw(pictures[i], new Rectangle(i % 2 * w, i / 2 * h, w, h), Color.White);
        batch.End();
        device.SetRenderTargets(old);
        using (var jpeg = File.Create(Path.Combine(output, $"{name}_{_skin}_{size}.jpg"))) target.SaveAsJpeg(jpeg, target.Width, target.Height);
        foreach (var picture in pictures) picture.Dispose();
    }

    private void Skin(string id)
    {
        _skin = id;
        var settings = Get<HudSettings>("_hudSettings");
        settings.Style = id == HudSkinIds.Modern ? HudStyle.Modern : HudStyle.Classic;
        if (id == HudSkinIds.Jet) settings.Skin = id;
        Get<ScreenSkinRegistry>("_screenSkins").Publish(id, id == HudSkinIds.Jet);
    }

    private IEnumerable<Func<bool>> Fly()
    {
        _server?.Dispose();
        _server = new LoopbackServer();
        lobby.Rows = [Lobby.Open("Loopback match", _server.Port)];
        Set("_state", Enum.Parse(typeof(Game1).GetField("_state", Hidden)!.FieldType, "Intro"));
        Set("_introView", Enum.Parse(typeof(Game1).GetField("_introView", Hidden)!.FieldType, "Main"));
        yield return After(0.3);
        Set("_quickPlayFocused", true);
        foreach (var w in Press(Keys.Enter)) yield return w;
        yield return () => State == "Flying" && Get<QuickPlayRun?>("_quickPlay") is null;
        yield return After(3);
    }

    private IEnumerable<Func<bool>> Script()
    {
        yield return () => State == "Intro" && _watch.Elapsed.TotalSeconds > 2;
        Get<HttpClient>("_http").Dispose();
        Set("_http", new HttpClient(lobby) { BaseAddress = new Uri("http://127.0.0.1:5000/") });
        foreach (string style in styles)
        {
            Skin(style);
            foreach (var w in Fly()) yield return w;
            Skin(style);
            yield return After(0.5);
            short ship = Session.World.MyShipId!.Value;

            _server!.Line.Swallow = true;
            _server.Line.Cut();
            yield return () => Notice is not null;
            yield return After(1);
            foreach (var w in Shot("waiting")) yield return w;
            _server.Line.Swallow = false;
            yield return () => Get<string?>("_reconnectToast") is not null;
            yield return After(0.5);
            if (Session.World.MyShipId != ship) throw new InvalidOperationException("another ship came back");
            foreach (var w in Shot("same-ship")) yield return w;
            yield return After(3);

            _server.Line.Swallow = true;
            _server.Line.Cut();
            yield return () => _server.LoseHeldShip(ship);
            _server.Line.Swallow = false;
            yield return () => Notice?.Actions.Contains(ReconnectAction.Continue) == true;
            yield return After(0.4);
            foreach (var w in Shot("ship-lost")) yield return w;
            foreach (var w in Press(Keys.Enter)) yield return w;
            yield return () => State == "SideSelect" && Notice is null;
            yield return After(0.3);
            foreach (var w in Shot("choose-side")) yield return w;
            Get<ConnectionSession>("_session").Dispose();

            foreach (var w in Fly()) yield return w;
            _server!.Line.Close();
            yield return () => Session.Ending is not null && Notice?.Failed == true;
            yield return After(0.4);
            foreach (var w in Shot("server-gone")) yield return w;
            foreach (var w in Press(Keys.Escape)) yield return w;
            yield return () => State == "Lobby";
            yield return After(0.3);
            Sheet("sheet", "waiting", "same-ship", "ship-lost", "server-gone");

            // The line goes silent for longer than the server holds the ship, and only then closes.
            foreach (var w in Fly()) yield return w;
            _server!.Line.Mute = true;
            yield return After(LoopbackServer.GraceSeconds + 1);
            _server.Line.Swallow = true;
            _server.Line.Cut();
            yield return () => Notice is not null;
            yield return After(0.5);
            foreach (var w in Shot("time-up")) yield return w;
            foreach (var w in Press(Keys.Escape)) yield return w;
            yield return () => State == "Lobby";
            yield return After(0.3);
            Sheet("offer", "waiting", "time-up");
        }
    }
}

sealed class LoopbackServer : IDisposable
{
    public const double GraceSeconds = 20;
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Server _server = new();
    private readonly Thread _thread;
    private volatile bool _stop;
    private volatile Action? _work;
    private volatile bool _done;
    public Line Line { get; }
    public int Port => Line.Port;

    public LoopbackServer()
    {
        _server.Boot(new ServerConfig
        {
            ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
            Reconnect = new() { Enabled = true, GraceSeconds = GraceSeconds },
            Games = [new GameConfig { Name = "Loopback match", Map = "XXV_simple.igc", Teams = 2, CivIds = [25, 3],
                SideNames = ["Alpha", "Bravo"], AutoStart = false }],
        });
        _server.Missions[0].Stage = MissionStage.Started;
        Line = new Line(_server.BoundPort);
        _thread = new Thread(() =>
        {
            while (!_stop)
            {
                _server.TickSim();
                if (_work is { } work) { _work = null; work(); }
                Thread.Sleep(50);
            }
        }) { IsBackground = true };
        _thread.Start();
    }

    /// <summary>Destroy the ship the server holds, on the server's own thread. True once it is gone.</summary>
    public bool LoseHeldShip(short id)
    {
        _work = () =>
        {
            var held = (System.Collections.IDictionary)typeof(Server).GetField("_parkedShips", Hidden)!.GetValue(_server)!;
            if (_done || held.Count == 0) return;
            var ship = _server.Missions[0].Sectors.SelectMany(s => s.Models).OfType<Ship>().Single(s => s.Id == id);
            ship.Sector!.Terminate(ship);
            ship.Sector = null;
            _done = true;
        };
        return _done;
    }

    public void Dispose() { _stop = true; _thread.Join(); Line.Close(); _server.Dispose(); }
}

/// <summary>A loopback line that can be cut, or left open without passing anything on.</summary>
sealed class Line
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly List<Socket> _open = [];
    private volatile bool _closed;
    public volatile bool Swallow, Mute;
    public int Port { get; }

    public Line(int target)
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Accept(target);
    }

    private async Task Accept(int target)
    {
        while (true)
        {
            Socket client;
            try { client = await _listener.AcceptSocketAsync(); }
            catch (Exception) { return; }
            if (_closed) { client.Dispose(); continue; }
            Socket? server = null;
            if (!Swallow)
            {
                server = new(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await server.ConnectAsync(IPAddress.Loopback, target);
            }
            client.NoDelay = true;
            lock (_open) { _open.Add(client); if (server is not null) _open.Add(server); }
            _ = Copy(client, server);
            if (server is not null) _ = Copy(server, client);
        }
    }

    private async Task Copy(Socket from, Socket? to)
    {
        var buffer = new byte[65536];
        try { while (await from.ReceiveAsync(buffer) is > 0 and var n) if (to is not null && !Mute) await to.SendAsync(buffer.AsMemory(0, n)); }
        catch (Exception) { }   // cut
    }

    public void Cut() { lock (_open) { foreach (var socket in _open) socket.Dispose(); _open.Clear(); } }
    public void Close() { _closed = true; _listener.Stop(); Cut(); }
}

sealed class Lobby : HttpMessageHandler
{
    public volatile ServerListing[] Rows = [];
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        bool list = request.RequestUri!.AbsolutePath == "/api/servers";
        return Task.FromResult(new HttpResponseMessage(list ? HttpStatusCode.OK : HttpStatusCode.NotFound)
        { Content = new StringContent(list ? JsonSerializer.Serialize(Rows) : "", Encoding.UTF8, "application/json") });
    }
    public static ServerListing Open(string name, int port) => new(name, name, "127.0.0.1", port, 3, 200, name,
        "PCore001.igc", "1.0.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
        Game: new(true, 0x7fff, true, true, true, true, false, false, false, false, false, false, -1, 1000,
            MaxPlayersPerGame: 200, AnySlotsAvailable: true, GuaranteedSlotsAvailable: true), AcceptsGuests: true);
}
