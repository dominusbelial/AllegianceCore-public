// SS2 — the real client window: the main menu's Quick Skirmish row, one key press, and the seconds until a scout flies.
// ALLEGIANCE_PLAYER_SETTINGS=<scratch>/player.json ALLEGIANCE_SKIRMISH_SIDE=1 xvfb-run -a -s '-screen 0 1920x1080x24 -nolisten tcp' \
//   dotnet run --project tools/ss2-start-proof --no-build -- --out <directory> [--mode menu|match] [--minutes 3] [--commander] [--next] [--setup] [--old-profile]
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Srv = Allegiance.Server.Server;

string Arg(string flag, string fallback) => Array.IndexOf(args, flag) is >= 0 and var i ? args[i + 1] : fallback;
if (Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS") is not { Length: > 0 } profile || !profile.EndsWith("player.json"))
    throw new InvalidOperationException("Set ALLEGIANCE_PLAYER_SETTINGS to a scratch player.json: this tool must not touch a real profile.");
Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
new IntroPreferences
{
    ShowStartupTrainingSuggestion = false, Pilot = "SS2Pilot",
    Skirmish = new SkirmishPrefs(Commander: args.Contains("--commander") ? SkirmishCommander.You : SkirmishCommander.AI),
}.Save();
// A file as the game wrote it before SS2: the spectator view was on by itself for Large.
if (args.Contains("--old-profile"))
{
    var file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(profile))!;
    var skirmish = file.AsObject().First(p => p.Key.Equals("skirmish", StringComparison.OrdinalIgnoreCase)).Value!.AsObject();
    skirmish.Remove("Start"); skirmish.Remove("start");
    skirmish["Size"] = System.Text.Json.JsonSerializer.SerializeToNode(SkirmishSize.Large);
    skirmish["StartAsSpectator"] = true;
    File.WriteAllText(profile, file.ToJsonString());
    Console.WriteLine("[ss2-proof] old profile: " + skirmish.ToJsonString());
}
string output = Path.GetFullPath(Arg("--out", ".scratch/ss2"));
Directory.CreateDirectory(output);
int width = int.Parse(Arg("--width", "1920")), height = int.Parse(Arg("--height", "1080"));
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
using var game = new Game1(new Game1.LaunchOptions { Intro = true, PlayerName = "SS2Pilot", WindowWidth = width, WindowHeight = height });
game.Content.RootDirectory = content;
var proof = new Proof(game, output, $"{width}x{height}", args, double.Parse(Arg("--minutes", "3"), System.Globalization.CultureInfo.InvariantCulture));
game.Components.Add(proof);
game.Run();
return proof.Finished ? 0 : 1;

// Drawn last: the game's own screenshot hook runs before the skirmish bar is drawn.
sealed class Proof(Game1 game, string output, string size, string[] args, double minutes) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly string _side = Environment.GetEnvironmentVariable("ALLEGIANCE_SKIRMISH_SIDE") ?? "random";
    private readonly Dictionary<short, double> _launched = [];
    private IEnumerator<Func<bool>>? _script;
    private readonly Dictionary<short, Allegiance.Core.Collision.Vector3> _from = [];
    private double _since, _pressed, _patience = 120, _nextLook;
    private string _seen = "";
    private string? _shot;
    private Mission? _mission;
    public bool Finished { get; private set; }

    private T Get<T>(string field) => (T)typeof(Game1).GetField(field, Hidden)!.GetValue(game)!;
    private SkirmishHost? Host => Get<SkirmishHost?>("_skirmish");
    private string State => Get<object>("_state").ToString()!;
    private double Now => _watch.Elapsed.TotalSeconds;
    private void Say(string text) => Console.WriteLine($"[ss2-proof] {Now - _pressed,6:F1}s {text}");

    private T OnServer<T>(Func<Srv, T> read)
    {
        var host = Host!;
        lock (typeof(SkirmishHost).GetField("_simGate", Hidden)!.GetValue(host)!)
            return read((Srv)typeof(SkirmishHost).GetField("_server", Hidden)!.GetValue(host)!);
    }

    private static IEnumerable<Ship> Out(Srv s) => s.Missions[0].Sectors.SelectMany(c => c.Models.OfType<Ship>()).Where(x => x.StationId is null);

    // ── a key as the window system delivers it: through SDL's own event queue ──
    [StructLayout(LayoutKind.Explicit, Size = 56)]
    private struct KeyEvent
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(12)] public byte State;
        [FieldOffset(16)] public int Scancode;
        [FieldOffset(20)] public int Sym;
    }
    [DllImport("libSDL2-2.0.so.0")] private static extern int SDL_PushEvent(ref KeyEvent e);
    private static readonly (int Scan, int Sym) Enter = (40, 13), Right = (79, 0x4000004F), Down = (81, 0x40000051), Up = (82, 0x40000052), Boost = (225, 0x400000E1);
    private static void Key((int Scan, int Sym) key, bool down)
    {
        var e = new KeyEvent { Type = down ? 0x300u : 0x301u, State = down ? (byte)1 : (byte)0, Scancode = key.Scan, Sym = key.Sym };
        if (SDL_PushEvent(ref e) != 1) throw new InvalidOperationException("SDL took no key");
    }
    private IEnumerable<Func<bool>> Press((int, int) key)
    {
        Key(key, true); yield return After(0.12);
        Key(key, false); yield return After(0.12);
    }

    public override void Update(GameTime gameTime)
    {
        _script ??= Script().GetEnumerator();
        if (Host is not null && Now > _nextLook) { _nextLook = Now + 0.1; Look(); }
        if (Now - _since > _patience) throw new TimeoutException($"stuck in {State}: {Get<string>("_skirmishError")}");
        if (_script.Current is { } ready && !ready()) return;
        _since = Now;
        if (!_script.MoveNext()) { Finished = true; game.Exit(); }
    }

    /// <summary>Client state changes, and the first launch of every ship of the running match.</summary>
    private void Look()
    {
        string now = $"{State}/{Get<object>("_introView")}";
        if (now != _seen) { _seen = now; Say("client " + now); }
        foreach (var (id, side, name, stage) in OnServer(s =>
        {
            var m = s.Missions[0];
            if (!ReferenceEquals(m, _mission)) { _mission = m; _launched.Clear(); _from.Clear(); }
            foreach (var x in Out(s)) _from.TryAdd(x.Id, x.Position);
            return Out(s).Where(x => x.SideId is >= 0 && !_launched.ContainsKey(x.Id))
                .Select(x => (x.Id, x.SideId, x.HullType.Name, m.Stage)).ToArray();
        }))
        {
            _launched[id] = Now;
            Say($"ship {id} side {side} '{name}' is out ({stage}){(id == Get<ConnectionSession>("_session").World.MyShipId ? "  <== the player" : "")}");
        }
    }

    public override void Draw(GameTime gameTime)
    {
        if (_shot is null) return;
        var device = game.GraphicsDevice;
        int w = device.PresentationParameters.BackBufferWidth, h = device.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h];
        device.GetBackBufferData(pixels);
        using var picture = new Texture2D(device, w, h);
        picture.SetData(pixels);
        using var jpeg = File.Create(_shot);
        picture.SaveAsJpeg(jpeg, w, h);
        _shot = null;
    }

    private Func<bool> After(double seconds)
    {
        double until = Now + seconds;
        return () => Now >= until;
    }

    private IEnumerable<Func<bool>> Shots(string name, double settle)
    {
        foreach (string skin in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
        {
            Get<HudSettings>("_hudSettings").Style = skin == HudSkinIds.Modern ? HudStyle.Modern : HudStyle.Classic;
            Get<ScreenSkinRegistry>("_screenSkins").Publish(skin, false);
            yield return After(settle);
            _shot = Path.Combine(output, $"{name}_{skin}_{size}.jpg");
            yield return () => _shot is null;
        }
    }

    private bool Airborne => State == "Flying" && Get<ConnectionSession>("_session") is var s && s.World.MyShipId is { } me
        && s.World.Ships.TryGetValue(me, out var ship) && ship.StationId < 0 && ship.Latest is not null;

    private IEnumerable<Func<bool>> Script()
    {
        yield return () => State == "Intro" && Now > 2;
        if (args.Contains("menu"))
        {
            foreach (var w in Press(Down)) yield return w;
            foreach (var w in Shots("menu", 0.6)) yield return w;
            for (int i = 0; i < 4; i++) foreach (var w in Press(Right)) yield return w;   // Grand, the longest name
            foreach (var w in Shots("menu_stepped", 0.6)) yield return w;
            if (args.Contains("--setup"))
            {
                var view = typeof(Game1).GetField("_introView", Hidden)!;
                view.SetValue(game, Enum.Parse(view.FieldType, "SkirmishSetup"));
                foreach (var w in Shots("setup", 0.6)) yield return w;
            }
            yield break;
        }

        // The cursor rests on the row, as after a move of the mouse; the start itself is one press of ENTER.
        if (args.Contains("--old-profile"))
        {
            // Single Player, Skirmish, and up from the first row over Back to Start Skirmish.
            foreach (var key in new[] { Enter, Down, Enter, Up, Up }) foreach (var w in Press(key)) yield return w;
            Say($"in {Get<object>("_introView")}: {string.Join(" | ", Get<SkirmishScreenModel>("_skirmishScreen").Rows)}");
        }
        else foreach (var w in Press(Down)) yield return w;
        _pressed = Now;
        if (!args.Contains("--old-profile")) Say("ENTER on '" + ((IntroEntry[])typeof(Game1).GetProperty("IntroEntries", Hidden)!.GetValue(game)!)[Get<int>("_introIndex")].Label + "'");
        // Hold the boost key from the loading screen into the flight.
        foreach (var w in Press(Enter)) yield return w;
        Key(Boost, true);
        yield return () => State != "Intro" || Host is not null;
        if (args.Contains("--waiting"))
        {
            yield return () => State == "ReadyCheck";
            yield return After(2);
            foreach (var w in Shots($"waiting_side{_side}", 0.4)) yield return w;
        }
        yield return () => Airborne;
        var world = Get<ConnectionSession>("_session").World;
        Say($"FLYING side {world.MySideId} '{world.Ships[world.MyShipId!.Value].HullId}' throttle {Get<float>("_throttle"):F2} held boost gate {Get<bool>("_scoutBoostHeld")}");
        Say("bots have moved " + OnServer(s => string.Join(", ", Out(s).Where(x => x.Id != world.MyShipId && _from.ContainsKey(x.Id))
            .Select(x => $"{x.Id}:{(x.Position - _from[x.Id]).Length():F0}m"))) + " since they came out");
        foreach (var w in Shots($"flight_side{_side}", 0.25)) yield return w;
        bool burning = OnServer(s => Out(s).Single(x => x.Id == world.MyShipId).AfterburnerPower > 0);
        Say($"boost still held: server afterburner active = {burning}");
        Key(Boost, false);
        double end = Now + minutes * 60, order = Now + 20;
        bool ordered = false;
        _patience = minutes * 60 + 60;
        yield return () =>
        {
            if (args.Contains("--commander") && !ordered && Now > order) ordered = Command(world);
            return Now >= end;
        };
        Say($"after {minutes} min: state {State}, bots {Host!.BotsHealth}, failure '{Host.Failure}', deaths/launches seen {_launched.Count}, sim faults {OnServer(s => s.SimPassStageFailures)}");
        if (!args.Contains("--next")) yield break;
        var old = _mission;
        _pressed = Now;
        OnServer(s => typeof(Srv).GetMethod("DeclareGameOver", Hidden)!.Invoke(s, [s.Missions[0], (short)0, "SS2 forced conquest"]));
        Say("match ended by the tool");
        yield return () => !ReferenceEquals(old, _mission) && State != "Flying";
        yield return () => Airborne;
        Say($"FLYING again in the next match, side {Get<ConnectionSession>("_session").World.MySideId}");
    }

    private short _recipient = -1, _target;
    private double _askedAt;
    private bool Command(ClientWorld world)
    {
        var session = Get<ConnectionSession>("_session");
        short side = world.MySideId!.Value;
        if (_recipient < 0)
        {
            (_recipient, _target) = OnServer(s => (
                Out(s).First(x => x.SideId == side && x.PilotType >= Ship.PilotTypePlayer && x.Id != world.MyShipId).Id,
                Out(s).First(x => x.SideId == 1 - side).Id));
            Say($"commander: leader of side {side} = {OnServer(s => s.Missions[0].Sides[side].LeaderShipId)} (player is {world.MyShipId}); order bot {_recipient} to attack {_target}");
        }
        if (OnServer(s => Out(s).FirstOrDefault(x => x.Id == _recipient)?.AcceptedShipTarget?.Id) == _target)
        {
            Say($"commander: bot {_recipient} accepted the order");
            return true;
        }
        if (Now - _askedAt > 2)
        {
            _askedAt = Now;
            session.SendChat("", ChatTarget.Individual, _recipient, commandId: OrderChange.CidAttack, otTarget: (short)IgcObjectType.Ship, oidTarget: _target);
        }
        return false;
    }
}
