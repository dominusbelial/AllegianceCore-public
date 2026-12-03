// P1124: a real DesktopGL Game1 on the same authenticated loopback battle as
// the browser. Requests/captures stay in the caller's scratch directory.
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Tools.McpSpawner;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

string host = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
Directory.CreateDirectory(output);
using var state = JsonDocument.Parse(File.ReadAllText(Path.Combine(host, "state.json")));
var listing = state.RootElement.GetProperty("listing");
using var session = new ConnectionSession();
var logon = new LogonRequest { CharacterName = "mcp-P1124-HUD", FedsrvVer = LogonRequest.MsgVer,
    CrcFileList = -1, DwCookie = uint.MaxValue, Time = 1 };
BotLogonIdentity.Apply(logon, logon.CharacterName, Path.Combine(host, "bot-logon.json"));
session.ClientVersion = logon.ClientVersion;
session.JoinAsync(checked((ushort)listing.GetProperty("port").GetInt32()), logon.CharacterName, logon,
    host: listing.GetProperty("address").GetString()!).GetAwaiter().GetResult();
session.SendPositionReq(0);
var until = Stopwatch.StartNew();
while (session.World.MySideId != 0)
{
    if (until.Elapsed.TotalSeconds > 30) throw new TimeoutException("Desktop seating");
    Thread.Sleep(20);
}
session.SendPlayerReady(true, (session.World.MyShipId ?? session.World.JoinedShipId)!.Value);
session.SendDocked();
while (session.World.MyShipId is not { } ownId || !session.World.Ships.TryGetValue(ownId, out var own) || own.StationId >= 0)
{
    if (until.Elapsed.TotalSeconds > 60) throw new TimeoutException("Desktop launch");
    Thread.Sleep(20);
}
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
if (!Directory.Exists(Path.Combine(AppContext.BaseDirectory, "Content")))
    Directory.CreateSymbolicLink(Path.Combine(AppContext.BaseDirectory, "Content"), content);
using var game = new Game1(new Game1.LaunchOptions { PlayerName = logon.CharacterName,
    WindowWidth = 1920, WindowHeight = 1080, EffectsRequested = EffectsQuality.Native });
game.Content.RootDirectory = content;
const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
var old = (ConnectionSession)typeof(Game1).GetField("_session", hidden)!.GetValue(game)!;
old.Dispose();
typeof(Game1).GetField("_session", hidden)!.SetValue(game, session);
var stateField = typeof(Game1).GetField("_state", hidden)!;
stateField.SetValue(game, Enum.Parse(stateField.FieldType, "Flying"));
typeof(Game1).GetField("_briefingDismissed", hidden)!.SetValue(game, true);
typeof(Game1).GetField("_cameraMode", hidden)!.SetValue(game, CameraMode.Chase);
typeof(Game1).GetField("_throttle", hidden)!.SetValue(game, -1f);
var proof = new Proof(game, session, output);
game.Components.Add(proof);
game.Run();

sealed class Proof(Game1 game, ConnectionSession session, string output) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private string? _id;
    private int _waitFrames;
    private string _phase = "battle";
    private short? _routedSector;
    private bool _noticeSent;
    private object? _request;
    private T Get<T>(string name) => (T)typeof(Game1).GetField(name, Hidden)!.GetValue(game)!;
    private void Set(string name, object? value) => typeof(Game1).GetField(name, Hidden)!.SetValue(game, value);
    private object? Call(string name, params object?[] values) => typeof(Game1).GetMethods(Hidden)
        .Single(m => m.Name == name && m.GetParameters().Length == values.Length).Invoke(game, values);

    private static object Target(string kind, short id, string name)
    {
        var type = typeof(Game1).GetNestedType("AutopilotTarget", BindingFlags.NonPublic)!;
        var category = Enum.Parse(typeof(Game1).GetNestedType("TargetKind", BindingFlags.NonPublic)!, kind);
        return Activator.CreateInstance(type, category, id, name, OrderChange.CidNone, true)!;
    }

    public override void Initialize() { DrawOrder = int.MaxValue; base.Initialize(); }
    public override void Update(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalMinutes > 30 || File.Exists(Path.Combine(output, "stop"))) { game.Exit(); return; }
        Set("_briefingDismissed", true);
        Set("_throttle", -1f);
        string requestPath = Path.Combine(output, "request.json");
        if (File.Exists(requestPath))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(requestPath));
            var request = json.RootElement;
            string id = request.GetProperty("id").GetString()!;
            if (_id != id)
            {
                _id = id; _request = request.Clone(); _waitFrames = 20;
                _phase = request.GetProperty("phase").GetString()!;
                Get<HudSettings>("_hudSettings").Style = Enum.Parse<HudStyle>(request.GetProperty("style").GetString()!);
                var graphics = Get<GraphicsDeviceManager>("_graphics");
                graphics.PreferredBackBufferWidth = request.GetProperty("width").GetInt32();
                graphics.PreferredBackBufferHeight = request.GetProperty("height").GetInt32();
                graphics.ApplyChanges();
                Set("_consolePanes", new ConsolePaneState(request.TryGetProperty("clock", out var clock) && clock.GetBoolean(),
                    request.TryGetProperty("inventory", out var inventory) && inventory.GetBoolean(), false, TeamConsoleSize.Hidden));
            }
        }
        lock (session.Gate)
        {
            var world = session.World;
            if (world.MyShipId is not { } id || !world.Ships.TryGetValue(id, out var own)) return;
            short target = _phase == "docked"
                ? world.Stations.Values.First(s => s.SideId == 0).ClusterId
                : world.Clusters.Values.Single(c => c.Name == "Ixion").ClusterId;
            if (_phase == "docked")
            {
                if (own.StationId < 0 && _routedSector != -1)
                {
                    // A cross-sector station target uses the desktop route planner's
                    // fly-through waypoint, then its real station bay approach.
                    var station = world.Stations.Values.First(s => s.SideId == 0);
                    Call("EngageAutopilotToward", Target("Station", station.StationId, station.Name), "P1124 dock");
                    _routedSector = -1;
                }
            }
            else if (own.SectorId != target && (_routedSector != own.SectorId || !Get<bool>("_autoPilotEngaged")))
            {
                string targetName = world.Clusters[target].Name;
                var warp = world.Warps.Values.FirstOrDefault(w => w.ClusterId == own.SectorId && w.Name.TrimStart('*') == targetName);
                if (warp.WarpId != 0)
                {
                    Call("EngageAutopilotToward", Target("Warp", warp.WarpId, warp.Name), "P1124 rendezvous");
                    _routedSector = own.SectorId;
                }
            }
            else if (own.SectorId == target && _routedSector is not null)
            {
                Set("_autoPilotEngaged", false); _routedSector = null;
            }
            if (_phase == "notice" && !_noticeSent)
            {
                var station = world.Stations.Values.First(s => s.SideId == 0);
                foreach (var pilot in world.Ships.Values.Where(s => s.SideId == 0 && s.HasRealIdentity && (s.ShipId == id || s.CharacterName?.StartsWith("Review", StringComparison.Ordinal) == true)))
                    session.SendChat("", ChatTarget.Individual, pilot.ShipId, commandId: OrderChange.CidDefend,
                        objectModel: true, oidTarget: station.StationId, otTarget: (short)IgcObjectType.Station);
                _noticeSent = true;
            }
            File.WriteAllText(Path.Combine(output, "desktop-state.json"), JsonSerializer.Serialize(new
            { own.ShipId, own.SectorId, own.StationId, target, phase = _phase, current = world.Clusters.GetValueOrDefault(own.SectorId).Name }));
        }
    }

    public override void Draw(GameTime gameTime)
    {
        if (_id is null || _waitFrames <= 0) return;
        lock (session.Gate)
        {
            var world = session.World;
            var own = world.Ships[world.MyShipId!.Value];
            bool ready = _phase == "docked" ? own.StationId >= 0
                : world.Clusters.GetValueOrDefault(own.SectorId).Name == "Ixion";
            if (_phase == "notice")
                ready &= Get<string[]>("_ordinaryTips").Any(t => t?.Contains("NEW COMMAND RECEIVED", StringComparison.Ordinal) == true);
            if (!ready || --_waitFrames > 0) return;
            string path = Path.Combine(output, _id + ".png");
            int width = GraphicsDevice.PresentationParameters.BackBufferWidth, height = GraphicsDevice.PresentationParameters.BackBufferHeight;
            var pixels = new Color[width * height]; GraphicsDevice.GetBackBufferData(pixels);
            using var texture = new Texture2D(GraphicsDevice, width, height); texture.SetData(pixels);
            using (var file = File.Create(path)) texture.SaveAsPng(file, width, height);
            object? inventory = Get<ConsolePaneState>("_consolePanes").Inventory && own.StationId < 0 && own.Latest is { } pose
                ? Call("BuildInventoryPane", own, pose) : null;
            object info = Call("CaptureHudInfo", inventory)!;
            File.WriteAllText(Path.Combine(output, _id + ".json"), JsonSerializer.Serialize(new
            {
                utc = DateTimeOffset.UtcNow, request = _request, own.SectorId, own.StationId,
                info = JsonSerializer.SerializeToElement(info, info.GetType()),
                map = Get<FlightMinimapInputs>("_flightMinimap").Sites,
                width, height
            }));
        }
    }
}
