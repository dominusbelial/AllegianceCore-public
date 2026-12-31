using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;
using Srv = Allegiance.Server.Server;

// AL1 — the aleph looks in the real Game1 flight window, on a frozen skirmish server (the bb3-volumetric-ring-proof harness).
//
//   al1-aleph-proof <out-dir> [WxH] [key=value ...]
//     looks=classic,a,b,c     which looks, in this order
//     shots=front:900,...     camera angle : distance, or a named scene (see Aim)
//     sheet=name              also put the pictures on one sheet, one row per look (or per shot with rows=shot)
//     tile=480x270            size of a picture on the sheet
//     sky=black|native|hd|procedural     type=aleph|homealeph|neutralaleph     hud=off|classic|modern     detail=Low|Medium|High
//     visuals=aleph.glimpse=on+...   more visual flags, joined with +
//     clip=tour|chase|cockpit        tour: an animated GIF of 8 seconds (rest, round to the side, fly in, arrive);
//                                    chase, cockpit: a strip of 8 pictures of the way in and the arrival
//     switch=on               press the look key (Alt+L) between two looks: looks=a,classic shows new and original
//     swell=on                the star at the height of a passing ship's flash (needs visuals=aleph.transitSwell=on)
//     flash=on                the flash of a ship that comes out, at its height (needs visuals=aleph.glimpse=on)
//     still=on                stop every clock and print a hash of each picture, to compare two builds
//     measure=on              print the drawn outline, its light, and what a still ship behind or in front loses
//     perf=on                 frame times of every look in turn, interleaved, with one aleph filling the screen and six in view
//
//   al1-aleph-proof check   the looks alone on a graphics device (AL1AlephLookTests runs it): see Check.cs
//   al1-aleph-proof join    saved pictures side by side on one sheet: see Join.cs
//
// Run from the repository root under xvfb-run. ALLEGIANCE_PLAYER_SETTINGS and XDG_CONFIG_HOME point into a temporary folder.
string Option(string key, string otherwise) =>
    args.FirstOrDefault(a => a.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..] ?? otherwise;
if (args[0] == "check") return Check.RunAll();
if (args[0] == "join") return Join.Run(args);
string output = Path.GetFullPath(args[0]);
var size = (args.FirstOrDefault(a => a.Length > 2 && char.IsDigit(a[0]) && a.Contains('x')) ?? "1920x1080").Split('x').Select(int.Parse).ToArray();
Directory.CreateDirectory(output);
string work = Directory.CreateTempSubdirectory("al1-").FullName;
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
if (Option("switch", "off") == "on") File.WriteAllText(Path.Combine(work, "player.json"), """{"ShipLook":"remodelled"}""");   // so the first press goes to the original
Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
string content = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0/Content"));
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new() { Name = "AL1 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
});
server.Missions[0].Stage = MissionStage.Started;
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "AL1 proof",
    WindowWidth = size[0], WindowHeight = size[1], OwnShipPrediction = false, SkyTier = Option("sky", "black"), SkyTierGiven = true,
    EffectsDetail = Enum.Parse<EffectsDetail>(Option("detail", "Medium"), true),
    VisualsOverride = Option("visuals", "").Replace('+', ','),
    AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true },
});
game.Content.RootDirectory = content;
if (Option("still", "off") == "on")
{
    // Every picture is one step of 1/60 s, however long it took.
    game.IsFixedTimeStep = true;
    game.TargetElapsedTime = TimeSpan.FromSeconds(1 / 60.0);
    game.MaxElapsedTime = game.TargetElapsedTime;
}
using var stop = new CancellationTokenSource();
var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(50); } });
ticker.Start();
var proof = new Proof(game, server.Missions[0].Core, output, Option, () => { stop.Cancel(); ticker.Join(); });
game.Components.Add(proof);
try { game.Run(); } finally { stop.Cancel(); ticker.Join(); Directory.Delete(work, true); }
return proof.Done ? 0 : 1;

sealed class Proof(Game1 game, StaticCore core, string output, Func<string, string, string> option, Action freeze) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly string[] Names = ["classic", "a", "b", "c"];
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly string[] _looks = option("looks", "classic,a,b,c").Split(',');
    private readonly string[] _shots = option("shots", "front:900,45:900,side:900,behind:900").Split(',');
    private readonly string _clip = option("clip", ""), _type = option("type", "aleph"), _hud = option("hud", "off");
    private readonly bool _measure = option("measure", "off") == "on", _perf = option("perf", "off") == "on";
    private readonly float _fps = float.Parse(option("fps", "12.5"), CultureInfo.InvariantCulture), _seconds = float.Parse(option("seconds", "8"), CultureInfo.InvariantCulture);
    private readonly double _limit = double.Parse(option("limit", "75"));
    private readonly List<(string Look, string Shot, int W, int H, Color[] Pixels)> _tiles = [];
    private bool _frozen;
    private int _look, _shot, _frames, _switched;
    private DataWarpIGC _warp;
    private readonly List<Color[]> _film = [];
    public bool Done { get; private set; }

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Info(name).GetValue(game)!;
    private void Set(string name, object? value) => Info(name).SetValue(game, value);
    private static SimVec S(Vector3 v) => new(v.X, v.Y, v.Z);
    private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

    public override void Update(GameTime time)
    {
        if (_watch.Elapsed.TotalSeconds > _limit) throw new TimeoutException($"AL1 proof timed out at look {_look} shot {_shot} frame {_frames}");
        if (Get<object>("_state").ToString() != "Flying" || Done) return;
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            var world = session.World;
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is null || own.StationId >= 0) return;
            var warps = (Dictionary<short, DataWarpIGC>)world.Warps;
            if (!_frozen)
            {
                freeze(); _frozen = true;
                // The radius of every generated aleph (MissionMapGenerator.cs:513). Its partner stands in another known sector.
                _warp = new DataWarpIGC(2999, 2998, 100, _type, "aleph", "Proof", [0f, 9000f, 0f], [0f, 0f, 1f], [0f, 0f, 1f, 0f], 1f, own.SectorId);
                short beyond = world.Clusters.Keys.FirstOrDefault(k => k != own.SectorId, own.SectorId);
                warps[2998] = _warp with { WarpId = 2998, DestinationId = 2999, ClusterId = beyond };
                Console.WriteLine($"[al1] sector {own.SectorId}, partner in {beyond}, {world.Clusters.Count} sectors known");
            }
            Aim(world, warps, own);
        }
    }

    private float Clock => _clip != "" ? 40f + _frames / _fps
        : F(_shots[_shot].Split(':').FirstOrDefault(p => p.StartsWith("t=", StringComparison.Ordinal))?[2..] ?? option("time", "40"));

    /// <summary>Puts the aleph, the camera and the props in place. A shot is angle:distance[:prop...], where angle is front, 45,
    /// side, behind, back45 or above; props are ship (a fighter flying out), beyond (a fighter 260 u behind the aleph),
    /// squad=count_near_far (ships flying to it, between two distances from the eye), station and rock (behind it), rockfront (before it), cover=radius_sideways_share of the way
    /// (a rock before the aleph), bomb=share of the countdown, six (six alephs), t=clock in seconds.</summary>
    private void Aim(ClientWorld world, Dictionary<short, DataWarpIGC> warps, ShipEntity own)
    {
        // The server stands still, so the client would show "connection lost" after 20 seconds.
        Set("_disconnectTransitioned", true);
        Set("_briefingDismissed", true); Set("_hideHud", _hud == "off");
        // Without the cluster graph the corner map stays away too.
        if (_hud == "off") typeof(ClientWorld).GetProperty("Graph")!.SetValue(world, null);
        if (_hud != "off") Get<HudSettings>("_hudSettings").Style = _hud == "modern" ? HudStyle.Modern : HudStyle.Classic;
        Set("_gameSeconds", (double)Clock);
        // The classic funnel's own clock runs on; still=on holds it, so that two builds can be compared.
        if (option("still", "off") == "on") typeof(WarpRenderer).GetField("_time", Hidden)!.SetValue(Get<WarpRenderer>("_warpRenderer"), Clock);
        // swell=on: a ship passes at this moment and the star is at its height (aleph.transitSwell).
        if (option("swell", "off") == "on")
        {
            var renderer = Get<WarpRenderer>("_warpRenderer");
            float now = (float)typeof(WarpRenderer).GetField("_time", Hidden)!.GetValue(renderer)!;
            ((Dictionary<short, float>)typeof(WarpRenderer).GetField("_swellTrigger", Hidden)!.GetValue(renderer)!)[_warp.WarpId] = now - WarpRenderer.TransitSwellDurationSeconds + 0.02f;
        }
        var visuals = Get<VisualOptions>("_visuals");
        // switch=on — WL1, the look key pressed before every look but the first; the look's name is only a label then.
        if (option("switch", "off") != "on") visuals.SetChoice(VisualFlags.AlephLookKey, Array.IndexOf(Names, _looks[_look]));
        else if (_look != _switched) { typeof(Game1).GetMethod("SwitchWholeLook", Hidden)!.Invoke(game, null); _switched = _look; }
        visuals.SetToggle(VisualFlags.SubtleDustKey, false);
        string[] parts = _shots[_shot].Split(':');
        string angle = parts[0];
        float distance = parts.Length > 1 ? F(parts[1]) : 900f;
        foreach (var id in warps.Where(p => p.Value.ClusterId == own.SectorId).Select(p => p.Key).ToArray()) warps.Remove(id);
        var forward = Vector3.Normalize(new Vector3(0.35f, 0.12f, 0.93f));
        var facing = _warp with { Forward = [forward.X, forward.Y, forward.Z] };
        // A measured shot is drawn twice: first without the aleph, then with it.
        if (!_measure || _clip != "" || _empty is not null) warps[_warp.WarpId] = facing;
        var centre = new Vector3(_warp.Position[0], _warp.Position[1], _warp.Position[2]);
        var right = Vector3.Normalize(Vector3.Cross(Vector3.Up, forward));
        var up = Vector3.Cross(forward, right);
        float run = _clip == "" ? 0f : _frames / (_fps * _seconds);
        var target = centre;
        // The way in at cruise speed, to the crossing (the raw radius in chase view, where the ship flies ahead of the camera).
        // Then the arrival: out of the partner, which has the same shape, looking ahead.
        float swing = 0f, dive = 0f, arrive = 0f;
        if (_clip == "tour") { swing = Ease((run - 0.20f) / 0.25f) - Ease((run - 0.45f) / 0.20f); dive = MathHelper.Clamp((run - 0.65f) / 0.25f, 0f, 1f); arrive = (run - 0.90f) / 0.10f; }
        else if (_clip != "") { dive = MathHelper.Clamp(run / 0.70f, 0f, 1f); arrive = (run - 0.72f) / 0.28f; }
        bool cockpit = _clip == "cockpit", flying = dive > 0f || _clip is "chase" or "cockpit";
        if (_clip != "")
        {
            distance = MathHelper.Lerp(_clip == "tour" ? 700f : 1000f, cockpit ? 4f : 100f, dive);
            angle = flying ? "dive" : "tour";
        }
        float turn = angle switch { "front" or "dive" => 0.10f, "45" => MathHelper.PiOver4, "side" => MathHelper.PiOver2, "back45" => MathHelper.Pi * 0.75f,
            "behind" => MathHelper.Pi - 0.10f, "tour" => 0.10f + 1.47f * swing, "above" => 1.1f, _ => MathHelper.ToRadians(F(angle)) };
        if (angle == "dive") turn = 0f;
        var out_ = forward * MathF.Cos(turn) + right * MathF.Sin(turn) + up * (angle == "tour" ? 0.02f + 0.16f * swing : angle is "side" or "45" or "back45" ? 0.18f : angle == "above" ? 0.8f : 0.02f);
        var eye = centre + Vector3.Normalize(out_) * distance;
        var look = Vector3.Normalize(target - eye);
        if (arrive > 0f) { look = forward; eye = centre + forward * MathHelper.Lerp(cockpit ? 5f : -85f, cockpit ? 260f : 170f, arrive); }

        var rocks = (Dictionary<short, DataAsteroidIGC>)world.Asteroids; var stations = (Dictionary<short, DataStationIGC>)world.Stations;
        _rock ??= rocks.Values.First(r => r.ClusterId == own.SectorId); _station ??= stations.Values.First();
        rocks.Clear(); stations.Clear();
        var ships = (Dictionary<short, ShipEntity>)world.Ships;
        foreach (var id in world.Ships.Keys.Where(k => k != own.ShipId && k is < 901 or > 1200).ToArray()) ships.Remove(id);
        foreach (var (prop, id) in new[] { ("ship", (short)901), ("beyond", (short)902), ("mid", (short)903) }) if (!parts.Contains(prop)) ships.Remove(id);
        var ownAt = flying && !cockpit ? eye + look * 48f - up * 8f : centre + up * 5000f;
        Pose(own, ownAt, look);
        if (parts.Contains("ship")) Extra(world, own, 901, centre + forward * 60f - up * 42f + right * 30f, forward);
        if (parts.Contains("beyond")) Extra(world, own, 902, centre + look * 300f + right * 20f, right);
        if (parts.Contains("mid")) Extra(world, own, 903, centre + look * 300f + Vector3.Cross(look, up) * 150f, right);
        // squad=count_near_far: a loose stream of ships on their way to the aleph, between two distances from the eye.
        if (parts.FirstOrDefault(p => p.StartsWith("squad=", StringComparison.Ordinal)) is { } squad)
        {
            float[] c = [.. squad[6..].Split('_').Select(F)];
            var across = Vector3.Normalize(Vector3.Cross(look, up));
            for (int i = 0; i < Math.Min((int)c[0], 290); i++)
            {
                float d = MathHelper.Lerp(c[1], c[2], i / MathF.Max(1f, c[0] - 1f)), round = i * 2.4f, wide = 95f * (0.25f + 0.75f * (i * 7 % 11) / 10f) * d / distance;
                Extra(world, own, (short)(910 + i), eye + look * d + across * MathF.Cos(round) * wide + up * MathF.Sin(round) * wide, look + across * 0.3f * MathF.Sin(i));
            }
        }
        if (parts.Contains("station"))
        {
            if (_station is { } st) stations[st.StationId] = st with { ClusterId = own.SectorId, Position = Arr(centre + look * 700f + Vector3.Cross(look, up) * 260f) };
        }
        if (parts.Contains("rock") || parts.Contains("rockfront"))
            if (_rock is { } rk) rocks[rk.AsteroidId] = rk with { ClusterId = own.SectorId, Radius = 110,
                Position = Arr(centre + look * (parts.Contains("rock") ? 500f : -230f) - Vector3.Cross(look, up) * 170f) };
        // cover=radius_sideways_way: a rock between the eye and the aleph, at this share of the way.
        if (parts.FirstOrDefault(p => p.StartsWith("cover=", StringComparison.Ordinal)) is { } cover && _rock is { } front)
        {
            float[] c = [.. cover[6..].Split('_').Select(F)];
            rocks[front.AsteroidId] = front with { ClusterId = own.SectorId, Radius = (short)c[0],
                Position = Arr(eye + look * distance * c[2] + Vector3.Normalize(Vector3.Cross(look, up)) * c[1]) };
        }
        // flash=on: a ship came out at this moment and the flash is at its height (needs visuals=aleph.glimpse=on).
        if (option("flash", "off") == "on")
        {
            var pulses = (WarpPulseController)typeof(Game1).GetProperty("_warpPulses", Hidden)!.GetValue(game)!;
            pulses.Reset(); pulses.Trigger(_warp.WarpId, Get<double>("_nowSeconds") - WarpPulseController.AttackSeconds);
        }
        if (parts.Contains("six"))
            for (int i = 0; i < 5; i++)
                warps[(short)(30000 + i)] = facing with { WarpId = (short)(30000 + i), Position = Arr(centre + right * ((i - 2) * 520f + (i >= 2 ? 520f : 0f) - 260f) + up * (i % 2 * 330f - 165f)) };
        Countdown(world, parts.FirstOrDefault(p => p.StartsWith("bomb=", StringComparison.Ordinal)));

        var camera = Get<FreeCam>("_freeCam");
        camera.Position = eye;
        camera.Yaw = MathF.Atan2(look.X, look.Z); camera.Pitch = MathF.Asin(look.Y);
        camera.ResetVelocity();
        Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
    }

    private static float Ease(float t) { t = MathHelper.Clamp(t, 0f, 1f); return t * t * (3f - 2f * t); }
    private static float[] Arr(Vector3 v) => [v.X, v.Y, v.Z];
    private DataStationIGC? _station;
    private DataAsteroidIGC? _rock;

    private void Countdown(ClientWorld world, string? bomb)
    {
        var bombs = (System.Collections.IDictionary)typeof(ClientWorld).GetField("_warpBombs", Hidden)!.GetValue(world)!;
        bombs.Clear();
        if (bomb is null) return;
        float share = F(bomb[5..]);   // 0 = just hit, 1 = the blast, above 1 = the collapse
        var state = new ClientWorld.WarpBombState(world.ServerClockSeconds + 15 * (1 - share), 5, 0, 15, 1);
        bombs[_warp.WarpId] = state;
    }

    private void Pose(ShipEntity ship, Vector3 at, Vector3 heading)
    {
        var facing = new Orientation(); facing.Set(S(heading));
        var model = new Ship(ship.ShipId, core.HullTypes[ship.HullId], S(at), SimVec.Zero, facing);
        typeof(ShipEntity).GetProperty("Latest")!.SetValue(ship, ServerShipUpdate.FromModel(ship.ShipId, model, ship.Latest!.Time));
    }

    // A ship of about the asked length in units (hull=28), or the pilot's own type.
    private short Hull(short own)
    {
        float want = F(option("hull", "0"));
        // model=wc_gtfig: the first hull with this shape.
        if (option("model", "") is { Length: > 0 } model) return core.HullTypes.First(h => string.Equals(h.Value.ModelName, model, StringComparison.OrdinalIgnoreCase)).Key;
        return want <= 0f ? own : Get<Dictionary<short, float>>("_hullLengthById").MinBy(h => MathF.Abs(h.Value - want)).Key;
    }

    private void Extra(ClientWorld world, ShipEntity own, short id, Vector3 at, Vector3 heading)
    {
        if (!world.Ships.ContainsKey(id))
        {
            world.Apply(new ExportShip { ShipId = id, HullId = Hull(own.HullId), SideId = (short)(1 - own.SideId), CharacterName = "Bandit" });
            void With(string property, object value) => typeof(ShipEntity).GetProperty(property)!.SetValue(world.Ships[id], value);
            With("SectorId", own.SectorId); With("PoseSectorId", own.SectorId); With("StationId", (short)-1);
            With("State", ShipStatusMessage.StateFlying); With("IsGone", false); With("Unknown", false); With("Latest", own.Latest!);
        }
        var ship = world.Ships[id];
        Pose(ship, at, heading);
    }

    public override void Draw(GameTime gameTime)
    {
        if (!_frozen || Done) return;
        _frames++;
        if (_perf) { Time(); return; }
        if (_clip != "") { Film(); return; }
        // The sky cube of look c needs six frames, and late art a few more.
        if (_frames < int.Parse(option("settle", "10"))) return;
        var (w, h, pixels) = Read();
        if (_measure && _empty is null) { _empty = pixels; _frames = 0; return; }
        string look = _looks[_look], shot = _shots[_shot];
        string name = $"{look}-{shot.Replace(':', '-').Replace("=", "")}";
        if (option("debug", "") != "") Debug();
        if (option("still", "off") == "on")
            Console.WriteLine($"[al1] hash {name} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan())))[..16]}");
        if (option("single", "on") == "on") Save(name, w, h, pixels);
        if (_measure) Measure(name, w, h, pixels);
        _tiles.Add((look, shot, w, h, pixels));
        _empty = null;
        Next();
    }
    private Color[]? _empty;

    private void Debug()
    {
        var world = Get<ConnectionSession>("_session").World;
        foreach (var (id, ship) in world.Ships)
            Console.WriteLine($"[al1] ship {id} hull={ship.HullId} sector={ship.SectorId}/{ship.PoseSectorId} parent={ship.ParentId} draw={ship.CanDrawInSector(ship.SectorId)} dead={ship.IsDead} gone={ship.IsGone} at={ship.Latest?.Position} posed={((System.Collections.IDictionary)Get<object>("_poses")).Contains(id)} art={((System.Collections.IDictionary)Get<object>("_shipArt")).Contains(id)}");
    }

    private void Next()
    {
        _frames = 0;
        if (++_shot < _shots.Length) return;
        _shot = 0;
        if (++_look < _looks.Length) return;
        _look--; _shot = _shots.Length - 1;
        if (option("sheet", "") is { Length: > 0 } sheet) Sheet(sheet);
        Done = true;
        Console.WriteLine($"AL1_PROOF_DONE {_watch.Elapsed.TotalSeconds:0} s");
        game.Exit();
    }

    private (int, int, Color[]) Read()
    {
        var gd = game.GraphicsDevice;
        int w = gd.PresentationParameters.BackBufferWidth, h = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h]; gd.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        return (w, h, pixels);
    }

    private void Save(string name, int w, int h, Color[] pixels, bool jpeg = false)
    {
        using var texture = new Texture2D(game.GraphicsDevice, w, h); texture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, name + (jpeg ? ".jpg" : ".png")));
        if (jpeg) texture.SaveAsJpeg(file, w, h); else texture.SaveAsPng(file, w, h);
    }

    private static Color[] Shrink(int w, int h, Color[] p, int tw, int th)
    {
        var o = new Color[tw * th];
        for (int y = 0; y < th; y++)
            for (int x = 0; x < tw; x++)
            {
                int x0 = x * w / tw, x1 = Math.Max(x0 + 1, (x + 1) * w / tw), y0 = y * h / th, y1 = Math.Max(y0 + 1, (y + 1) * h / th);
                int r = 0, g = 0, b = 0, n = 0;
                for (int j = y0; j < y1; j++) for (int i = x0; i < x1; i++) { var c = p[j * w + i]; r += c.R; g += c.G; b += c.B; n++; }
                o[y * tw + x] = new Color(r / n, g / n, b / n);
            }
        return o;
    }

    private void Sheet(string name)
    {
        var tile = option("tile", "480x270").Split('x').Select(int.Parse).ToArray();
        int tw = tile[0], th = tile[1], perRow = _clip != "" ? 8 : option("rows", "look") == "look" ? _shots.Length : _looks.Length;
        if (option("columns", "") is { Length: > 0 } c) perRow = int.Parse(c);
        bool byLook = option("rows", "look") == "look";
        var order = byLook ? _tiles : _tiles.OrderBy(t => Array.IndexOf(_shots, t.Shot)).ToList();
        int rows = (order.Count + perRow - 1) / perRow, w = tw * perRow, h = th * rows;
        var gd = game.GraphicsDevice;
        using var target = new RenderTarget2D(gd, w, h);
        var font = Get<SpriteFont>("_hudSmall");
        using var batch = new SpriteBatch(gd);
        var drawn = new List<Texture2D>();
        gd.SetRenderTarget(target); gd.Clear(Color.Black);
        batch.Begin(blendState: BlendState.AlphaBlend);
        for (int i = 0; i < order.Count; i++)
        {
            var t = order[i];
            var small = new Texture2D(gd, tw, th); small.SetData(Shrink(t.W, t.H, t.Pixels, tw, th)); drawn.Add(small);
            var at = new Vector2(i % perRow * tw, i / perRow * th);
            batch.Draw(small, at, Color.White);
            string text = (_looks.Length > 1 ? t.Look + "  " : "") + t.Shot.Replace(':', ' ');
            batch.DrawString(font, text, at + new Vector2(8, 5), Color.White, 0f, Vector2.Zero, 0.7f, SpriteEffects.None, 0f);
        }
        batch.End(); gd.SetRenderTarget(null);
        var pixels = new Color[w * h]; target.GetData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        Save(name, w, h, pixels, jpeg: true);
        foreach (var t in drawn) t.Dispose();
    }

    private void Film()
    {
        // The first frames only let the sky and the textures arrive.
        if (_warmup < 16) { _warmup++; _frames = 0; return; }
        var tile = option("tile", "480x270").Split('x').Select(int.Parse).ToArray();
        var (w, h, pixels) = Read();
        double light = pixels.Average(p => (p.R + p.G + p.B) / 3.0);
        if (_measure) Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[al1] film {_looks[_look]} {_frames} mean={light:0.0}"));
        if (_clip == "tour") _film.Add(Shrink(w, h, pixels, tile[0], tile[1]));
        else if (_frames % (int)(_fps * _seconds / 8) == 0) _tiles.Add((_looks[_look], $"{_clip} {_frames / _fps:0.0} s", w, h, pixels));
        if (_frames < _fps * _seconds) return;
        if (_clip == "tour") Gif.Write(Path.Combine(output, $"{_looks[_look]}-tour.gif"), tile[0], tile[1], _film, (int)MathF.Round(100f / _fps));
        _film.Clear(); _warmup = 0;
        Next();
    }
    private int _warmup;

    private void Measure(string name, int w, int h, Color[] p)
    {
        // What the aleph changes in the same picture without it, around the picture's middle (the aleph's centre).
        double sum = 0; int lit = 0, peak = 0;
        const int Bins = 72;
        var reach = new double[Bins];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = p[y * w + x]; var o = _empty![y * w + x];
                int v = Math.Max(Math.Abs(c.R - o.R), Math.Max(Math.Abs(c.G - o.G), Math.Abs(c.B - o.B)));
                sum += (c.R + c.G + c.B - o.R - o.G - o.B) / 3.0; peak = Math.Max(peak, v);
                if (v < 14) continue;
                lit++;
                double dx = x + 0.5 - w / 2.0, dy = y + 0.5 - h / 2.0;
                int bin = (int)((Math.Atan2(dy, dx) / Math.Tau + 0.5) * Bins) % Bins;
                reach[bin] = Math.Max(reach[bin], Math.Sqrt(dx * dx + dy * dy));
            }
        Array.Sort(reach);
        string[] parts = _shots[_shot].Split(':');
        float unit = 2.5f * _warp.Radius / F(parts[1]) * h / 2f / MathF.Tan(MathHelper.ToRadians(Get<float>("_flightFovDeg")) / 2f);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[al1] measure {name}: rim={unit:0.0}px outline median={reach[Bins / 2] / unit:0.00} p90={reach[Bins * 9 / 10] / unit:0.00} max={reach[^1] / unit:0.00} lit={lit} peak={peak} light={sum / (unit * unit):0.00}"));
    }

    private readonly Dictionary<(int Look, int Shot), List<double>> _times = [];
    private readonly Stopwatch _frame = new();
    private int _round;

    private void Time()
    {
        // Reading one pixel back makes the frame wait until it has really been drawn.
        game.GraphicsDevice.GetBackBufferData(new Rectangle(0, 0, 1, 1), new Color[1], 0, 1);
        double ms = _frame.Elapsed.TotalMilliseconds;
        _frame.Restart();
        if (_frames > 9)
        {
            if (!_times.TryGetValue((_look, _shot), out var list)) _times[(_look, _shot)] = list = [];
            list.Add(ms);
        }
        if (_frames < 15) return;
        _frames = 0;
        if (++_look < _looks.Length) return;
        _look = 0;
        if (++_shot < _shots.Length) return;
        _shot = 0;
        if (++_round < int.Parse(option("rounds", "4"))) return;
        for (int s = 0; s < _shots.Length; s++)
            for (int l = 0; l < _looks.Length; l++)
            {
                var list = _times[(l, s)]; list.Sort();
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[al1] perf {_shots[s]} {_looks[l]}: median={list[list.Count / 2]:0.0} ms p10={list[list.Count / 10]:0.0} n={list.Count}"));
            }
        Done = true; game.Exit();
    }
}
