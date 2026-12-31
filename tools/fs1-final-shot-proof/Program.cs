// FS1/FS2 — film the final shot: from a recording, or of a skirmish that is made to end in one of the ways that have one.
//
//   SDL_VIDEODRIVER=offscreen fs1-final-shot-proof <output dir> <recording.alrec | live> [--size 800x480] [--visuals key=on,...]
//
// live: a real skirmish; the player's ship destroys the base it left, and the game does all the rest by itself.
// live --elsewhere on: a comrade destroys the enemy's base in another sector while the player stays at home.
// live --elsewhere leaves: the player goes through an aleph four seconds before a comrade destroys the base they were at.
// live --elsewhere on --remote on: the same, but the game does not know the server as its own and asks it for the tape over the network.
// live --kind kill|death|lastlife|capture|built|flag|artifact: another event ends the match (Staged.cs); --elsewhere and --remote as above.
// live --kind clock: the time runs out; FS1_PASS then means that no replay came and says how long the result waited.
// live --interrupt next|end|key: a new match begins, the replay is ended, or Escape is pressed for a tenth of a second, one second into it.
// live --tape off: the skirmish keeps no tape, so that only the player's own recording is shown.
// --wait on: also wait-NN.png, five a second, from just before the result until the replay is on, and result.png two seconds after it.
// --film off: no film and no sheet, for sizes that cannot be filmed in time; --wait then takes one picture a second.
// --hud classic: the other HUD style. --hide on: as after Ctrl+F1.
// All write moment.png, the picture two seconds after the base fell.
// Writes sheet.png (twelve moments of the replay) and final-shot.mp4, or final-shot.avi where there is no ffmpeg. The offscreen surface is always 800x480; a larger size needs a real display. The recording is only read; settings live in the output directory.
// Run it from the repository root.
using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

string output = Directory.CreateDirectory(Path.GetFullPath(args[0])).FullName, recording = args[1] == "live" ? "" : Path.GetFullPath(args[1]);
string Option(string name, string fallback) => Array.IndexOf(args, name) is >= 0 and var i ? args[i + 1] : fallback;
var size = Option("--size", "800x480").Split('x').Select(int.Parse).ToArray();
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Release/net10.0/Content"), local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine(output, "config"));
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(output, "player.json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", Path.Combine(output, "hud.json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_GRAPHICS_SETTINGS", Path.Combine(output, "graphics.json"));
new HudSettings { ControlHintSeen = true, Style = Option("--hud", "modern") == "classic" ? HudStyle.Classic : HudStyle.Modern }.Save(Path.Combine(output, "hud.json"));
new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = "Pilot", Lobby = "http://127.0.0.1:1" }.Save();

var plan = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true, LaunchHull = "" };
using var game = new Game1(new Game1.LaunchOptions
{
    PlayerName = "Pilot", LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true, WindowWidth = size[0], WindowHeight = size[1],
    AutoProof = recording.Length == 0 ? plan : null,
    SkyTier = "procedural", SkyTierGiven = true,
    VisualsOverride = Option("--visuals", "remoteTimeline=on"),   // the final shot is on for a new player
});
game.Content.RootDirectory = content;
var film = new Film(game, recording, output, Option("--elsewhere", "") == "on", Option("--elsewhere", "") == "leaves", Option("--remote", "") == "on",
    Option("--kind", "base"), Option("--tape", "on") == "on", Option("--hide", "") == "on", Option("--interrupt", ""), Option("--wait", "") == "on", Option("--film", "on") == "on");
game.Components.Add(film);
game.Run();
return film.Good ? 0 : 1;

internal sealed class Film(Game1 game, string recording, string output, bool elsewhere, bool leaves, bool remote, string kind, bool tape, bool hide, string interrupt, bool wait, bool filmed) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly List<double> _frames = [];
    private Process? _ffmpeg;
    private JpegFilm? _jpegs;
    private Sheet? _sheet;
    private readonly Staged _staged = new(kind, elsewhere);
    private byte[] _pixels = [];
    private bool _interrupted;
    private double _over = -1, _free = -1;
    private double _ended = -1, _began = -1, _asked = -1;
    private long _written;
    private int _shown = -1;
    private string _state = "", _stateBefore = "";
    private object? _live;
    public bool Good { get; private set; }

    private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private object? Get(string name) => Field(name).GetValue(game);

    public override void Update(GameTime gameTime)
    {
        double now = _watch.Elapsed.TotalSeconds;
        bool playing = Get("_finalShot") is not null;
        if (hide) Field("_hudHidden").SetValue(game, true);
        _state = Get("_state")!.ToString()!;
        if (recording.Length == 0 && _asked < 0) { if (now > 3) Live(now); }
        else if (now > 3 && _asked < 0)
        {
            // As if the match on screen had just been won.
            _asked = now;
            _stateBefore = _state;
            _live = Get("_session");
            var world = ((ConnectionSession)_live!).World;
            typeof(ClientWorld).GetField("_gameOver", Hidden)!.SetValue(world, new GameOver());
            Field("_finalShotAsked").SetValue(game, true);
            Field("_finalShotUntil").SetValue(game, 1e9);
            Field("_finalShotOpening").SetValue(game, Task.Run(() => (MatchReplay?)new MatchReplay(recording, "proof")));
        }
        if (!playing && _began < 0 && _asked >= 0) _stateBefore = _state;
        if (!playing && _began > 0 && _ended < 0) { _ended = now; Console.WriteLine($"FS1 back in {_state}, the result waits: {typeof(Game1).GetProperty("ResultWaitsForFinalShot", Hidden)!.GetValue(game)}"); }
        if (playing && _began < 0) { _began = now; Console.WriteLine($"FS1 ready {now - _asked:0.0} s after the end"); }
        if (_over < 0 && _asked >= 0 && ((ConnectionSession)Get("_session")!).World.GameOverResult is not null) _over = now;
        if (_over >= 0 && _free < 0 && now > _over && !(bool)typeof(Game1).GetProperty("ResultWaitsForFinalShot", Hidden)!.GetValue(game)!) { _free = now; Console.WriteLine($"FS1 the result was free {now - _over:0.00} s after the end"); }
        if (interrupt.Length > 0 && !_interrupted && playing && now > _began + 1)
        {
            _interrupted = true;
            if (interrupt == "end") typeof(Game1).GetMethod("EndFinalShot", Hidden)!.Invoke(game, null);
            else if (interrupt == "key") Press(true);
            else typeof(ClientWorld).GetField("_gameOver", Hidden)!.SetValue(((ConnectionSession)_live!).World, null);
        }
        if (_interrupted && interrupt == "key" && now > _began + 1.1) Press(false);
        bool waiting = Get("_finalShotOpening") is not null || Get("_finalShotWinding") is not null;
        if (_asked >= 0 && now > _asked + (recording.Length == 0 ? 25 : 1) && !playing && !waiting && (_began < 0 || now > _ended + 3) || now > 150)
        {
            _jpegs?.Dispose();
            _sheet?.Save(GraphicsDevice, Path.Combine(output, "sheet.png"));
            _ffmpeg?.StandardInput.Close();
            _ffmpeg?.WaitForExit();
            if (kind == "clock") Good = _began < 0 && _free >= 0;
            else Good = _began > 0 && (interrupt.Length == 0 || _ended < _began + 1.5) && ReferenceEquals(Get("_session"), _live) && Get("_rewatch") is null && (_state == _stateBefore || recording.Length == 0);   // after a real match the server calls everybody to the ready screen
            _frames.Sort();
            if (_frames.Count > 10) Console.WriteLine($"FS1 {_written} pictures, a frame takes {_frames[_frames.Count / 2]:0.0} ms, worst {_frames[^1]:0.0}");
            Console.WriteLine(Good ? "FS1_PASS" : $"FS1_FAIL began={_began} state={_state} {Get("_skirmishError")}");
            (_host as IDisposable)?.Dispose();
            game.Exit();
        }
    }

    /// <summary>In the list the game's keyboard is read from.</summary>
    private static void Press(bool down)
    {
        var keys = (List<Keys>)typeof(Keyboard).GetField("_keys", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        keys.Remove(Keys.Escape);
        if (down) keys.Add(Keys.Escape);
    }

    private bool _pictured;
    private int _waits;
    private double _nextWait;
    private bool _result;
    private void Picture(string name = "moment.png")
    {
        var pp = GraphicsDevice.PresentationParameters;
        var pixels = new Color[pp.BackBufferWidth * pp.BackBufferHeight];
        GraphicsDevice.GetBackBufferData(pixels);
        using var texture = new Texture2D(GraphicsDevice, pp.BackBufferWidth, pp.BackBufferHeight);
        texture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, name));
        texture.SaveAsPng(file, texture.Width, texture.Height);
        if (_pictured) return;
        _pictured = true;
        Console.WriteLine($"FS1 notice: {typeof(Game1).GetProperty("LastBaseNotice", Hidden)!.GetValue(game) ?? "none"}");
    }

    private bool _begun;
    private double _launched = -1;
    private bool _left;
    private object? _host;
    private void Live(double now)
    {
        if (!_begun)
        {
            _begun = true;
            typeof(Game1).GetMethod("BeginSkirmish", Hidden)!.Invoke(game, [new SkirmishOptions { Size = SkirmishSize.Small, Seed = 39, StartCountdownSeconds = 5 }, "Pilot"]);
        }
        if (_state != "Flying" || (bool)Get("_dockedActive")!) return;
        if (_launched < 0) _launched = now;
        if (leaves && !_left && now > _launched + 8)
        {
            _left = true;
            short pilot = ((ConnectionSession)Get("_session")!).World.MyShipId!.Value;
            ((SkirmishHost)Get("_skirmish")!).OnSimulation(server =>
            {
                var ship = server.Ships.First(s => s.Ship.Id == pilot).Ship;
                ship.Mission!.Site.HitWarpEvent(ship, ship.Sector!.Warps.First());
                return 0;
            });
        }
        if (remote) ((SkirmishHost)Get("_skirmish")!).OnSimulation(server => server.Config.FinalTape = true);
        if (!tape) ((SkirmishHost)Get("_skirmish")!).KeepFinalTape(false);
        if (kind != "base")
        {
            if (now < _launched + 6) return;
            short pilot = ((ConnectionSession)Get("_session")!).World.MyShipId!.Value;
            if (!((SkirmishHost)Get("_skirmish")!).OnSimulation(server => _staged.Step(server, pilot))) return;
            _asked = now;
            _stateBefore = _state;
            _live = Get("_session");
            Console.WriteLine($"FS2 decided {now - _launched:0.0} s after the launch");
            GoRemote();
            return;
        }
        if (now < _launched + 16) return;
        _asked = now;
        _stateBefore = _state;
        _live = Get("_session");
        short me = ((ConnectionSession)_live!).World.MyShipId!.Value;
        Console.WriteLine("FS1 " + ((SkirmishHost)Get("_skirmish")!).OnSimulation(server =>
        {
            // The same three steps as Sector's own, when a shot takes the last of a base (Sector.cs, "Death bookkeeping").
            var ship = server.Ships.First(s => s.Ship.Id == me).Ship;
            var mission = ship.Mission!;
            var bases = mission.Sectors.SelectMany(s => s.StationRuntimes).Where(s => s.SideId == ship.SideId != elsewhere).OrderBy(s => s.ClusterId == ship.Sector!.Id).ToList();
            if (elsewhere || leaves) ship = server.Ships.Select(s => s.Ship).FirstOrDefault(s => s.Id != me && s.SideId == ship.SideId && s.StationId is null) ?? ship;
            foreach (var station in bases)
            {
                mission.Sectors.First(s => s.Id == station.ClusterId).RemoveStation(station);
                mission.Site.KillStationEvent(station, ship, 1f);
                mission.NotifyStationVictory(station, ship);
                mission.Site.SideLostRestartStation(mission, station.SideId);
            }
            return $"{bases.Count} base(s) destroyed by {ship.Name}";
        }));
        GoRemote();
    }

    private void GoRemote()
    {
        if (!remote) return;
        _host = Get("_skirmish");   // the server runs on
        Field("_skirmish").SetValue(game, null);
    }

    public override void Draw(GameTime gameTime)
    {
        object? shot = Get("_finalShot");
        if (!_pictured && _asked > 0 && _watch.Elapsed.TotalSeconds > _asked + 2) Picture();
        if (wait && _pictured && _watch.Elapsed.TotalSeconds is var at)
        {
            if (at > _asked + 4.5 && (_began < 0 || at < _began + 1.2) && at >= _nextWait && _waits < 60) { Picture($"wait-{_waits++:00}.png"); _nextWait = at + (filmed ? 0.2 : 1); }
            if (_ended > 0 && !_result && at > _ended + 2) { _result = true; Picture("result.png"); }
        }
        if (_began < 0 || !filmed) return;   // the film goes on for three seconds after it, to show the result
        double now = _watch.Elapsed.TotalSeconds;
        _frames.Add(gameTime.ElapsedGameTime.TotalMilliseconds);
        long due = (long)((now - _began) * 30) + 1;
        if (due <= _written) return;
        var pp = GraphicsDevice.PresentationParameters;
        int w = pp.BackBufferWidth, h = pp.BackBufferHeight;
        if (_pixels.Length == 0)
        {
            _pixels = new byte[w * h * 4];
            _sheet = new(w, h);
            try
            {
                _ffmpeg = Process.Start(new ProcessStartInfo("ffmpeg", $"-y -loglevel error -f rawvideo -pix_fmt rgba -s {w}x{h} -r 30 -i - -pix_fmt yuv420p -crf 20 \"{Path.Combine(output, "final-shot.mp4")}\"")
                    { RedirectStandardInput = true });
            }
            catch (System.ComponentModel.Win32Exception) { _jpegs = new(Path.Combine(output, "final-shot.avi"), w, h, 30); }
        }
        GraphicsDevice.GetBackBufferData(_pixels);
        if (_jpegs is not null)
        {
            using var texture = new Texture2D(GraphicsDevice, w, h);
            texture.SetData(_pixels);
            using var jpeg = new MemoryStream();
            texture.SaveAsJpeg(jpeg, w, h);
            _jpegs.Add(jpeg.ToArray(), (int)(due - _written));
            _written = due;
        }
        for (; _written < due; _written++) _ffmpeg!.StandardInput.BaseStream.Write(_pixels);
        if (shot is not null) _sheet!.See((double)shot.GetType().GetProperty("Time", Hidden)!.GetValue(shot)!, _pixels);
        if (shot is null) return;
        var type = shot.GetType();
        double time = (double)type.GetProperty("Time", Hidden)!.GetValue(shot)!;
        if ((int)Math.Floor(time * 2) is var half && half != _shown)
        {
            _shown = half;
            var camera = type.GetField("Camera", Hidden)!.GetValue(shot)!;
            Console.WriteLine($"FS1 {time,5:0.0} s  {camera.GetType().GetProperty("Now")!.GetValue(camera)}");
        }
    }
}
