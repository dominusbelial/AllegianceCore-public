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

// FX3 — the looks of shield hits and of the mining beam in the real Game1 flight window, on a frozen skirmish server (the
// al1-aleph-proof harness). ng2-shield-flares-proof and mining-bolt-proof both compile this file:
//
//   ng2-shield-flares-proof looks <out-dir> [WxH] [key=value ...]
//   mining-bolt-proof       looks <out-dir> [WxH] [key=value ...]
//     looks=classic,a,b       which looks, in this order
//     shots=d=60:hits=1,...   the scenes, see Shot
//     sheet=name              also put the pictures on one sheet, one row per shot, one column per look
//     tile=640x360            size of a picture on the sheet      crop=640x360   cut this from the picture's middle first
//     sky=red|blue|purple|black     hud=off|classic|modern     detail=Low|Medium|High     single=on
//     visuals=ships.x=on+...  more visual flags, joined with +
//     clip=on                 4 seconds of each shot and look as <look>-<n>.mp4 (needs ffmpeg)
//     perf=on                 the time of each look's own drawing, and what it allocates
//     remodel=on              ships in the remodelled look (needs ALLEGIANCE_REMODEL_PACK_PATH); visuals=asteroids.remodel=on for the rocks
//     hash=on                 print a hash of each picture, to compare two builds (every clock steps by 1/60 s)
//
// Run from the repository root under xvfb-run. ALLEGIANCE_PLAYER_SETTINGS and XDG_CONFIG_HOME point into a temporary folder.
static class LookStage
{
    public static int Run(string effect, string[] args)
    {
        string Option(string key, string otherwise) =>
            args.FirstOrDefault(a => a.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..] ?? otherwise;
        string output = Path.GetFullPath(args[0]);
        var size = (args.FirstOrDefault(a => a.Length > 2 && char.IsDigit(a[0]) && a.Contains('x')) ?? "1920x1080").Split('x').Select(int.Parse).ToArray();
        Directory.CreateDirectory(output);
        string work = Directory.CreateTempSubdirectory("fx3-").FullName;
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
        Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
        string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
        string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
        if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
        using var server = new Srv { SpawnInitialMinersAtBoot = false };
        server.Boot(new Allegiance.Server.ServerConfig
        {
            ArtPath = ExternalPaths.Require(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
            Games = [new() { Name = "FX3 proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
        });
        server.Missions[0].Stage = MissionStage.Started;
        string sky = Option("sky", "red");
        using var game = new Game1(new Game1.LaunchOptions
        {
            DirectHost = System.Net.IPAddress.Loopback.ToString(), DirectPort = server.BoundPort, PlayerName = "FX3 proof",
            WindowWidth = size[0], WindowHeight = size[1], OwnShipPrediction = false, SkyTier = sky == "black" ? "black" : "procedural", SkyTierGiven = true, SkyLowRes = true,   // a quarter of the pictures' work, the same clouds
            EffectsDetail = Enum.Parse<EffectsDetail>(Option("detail", "High"), true),
            BloomOverride = Option("bloom", "") switch { "on" => true, "off" => false, _ => null },
            EffectsRequested = Option("fx", "") is { Length: > 0 } fx ? Enum.Parse<EffectsQuality>(fx, true) : null,
            VisualsOverride = Option("visuals", "").Replace('+', ','),
            AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true },
        });
        game.Content.RootDirectory = content;
        // Every picture is one step of 1/60 s, however long it took.
        game.IsFixedTimeStep = true;
        game.TargetElapsedTime = TimeSpan.FromSeconds(1 / 60.0 / double.Parse(Option("slow", "1"), CultureInfo.InvariantCulture));
        game.MaxElapsedTime = game.TargetElapsedTime;
        using var stop = new CancellationTokenSource();
        var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(50); } });
        ticker.Start();
        var stage = new Stage(game, server.Missions[0].Core, effect, output, Option, () => { stop.Cancel(); ticker.Join(); });
        game.Components.Add(stage);
        try { game.Run(); } finally { stop.Cancel(); ticker.Join(); Directory.Delete(work, true); }
        return stage.Done ? 0 : 1;
    }

    /// <summary>One scene, as key=value joined with ':'. The subject is a ship whose shield is hit, or a miner at a rock.
    ///   d=60          the camera's distance from the subject        side=35  height=15   degrees round it and above it
    ///   ship=28       a hull of about this length, or ship=fig05 by model, or miner=2 the third of the miners in the hull list
    ///   hits=1..4     hits, 0.1 s apart    age=0.15  seconds from the last one to the picture    from=20  degrees of the hit from the camera
    ///   ships=10      that many subjects in a loose group (40 hits are ships=10:hits=4)       own=chase|cockpit  the pilot's own ship is hit
    ///   rock=110      radius of the rock    gap=15  units from the ship's reach to it    miss=on  the beam goes past the rock
    ///   run=1.2       seconds of mining before the picture    fight=on  both effects, more ships and shots</summary>
    private sealed class Shot(string text)
    {
        private readonly Dictionary<string, string> _parts = text.Split(':').Select(p => p.Split('=')).ToDictionary(p => p[0], p => p.Length > 1 ? p[1] : "on");
        public string Text => text;
        public string Word(string key, string otherwise = "") => _parts.GetValueOrDefault(key, otherwise);
        public float Value(string key, float otherwise) => _parts.TryGetValue(key, out var v) ? float.Parse(v, CultureInfo.InvariantCulture) : otherwise;
        public int Count(string key, int otherwise) => (int)Value(key, otherwise);
        public bool On(string key) => _parts.ContainsKey(key);
    }

    private sealed class Stage(Game1 game, StaticCore core, string effect, string output, Func<string, string, string> option, Action freeze) : DrawableGameComponent(game)
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const int Settle = 3;
        private const short FirstShip = 900, FirstRock = 20000;
        private static readonly string[] Names = ["classic", "a", "b"];
        private static readonly Vector3 Centre = new(0f, 9000f, 0f);
        private readonly Stopwatch _watch = Stopwatch.StartNew(), _frame = new();
        private readonly string[] _looks = option("looks", "classic,a,b").Split(',');
        private readonly Shot[] _shots = [.. option("shots", effect == "shield" ? "d=60" : "d=120").Split(',').Select(s => new Shot(s))];
        private readonly bool _clip = option("clip", "off") == "on", _perf = option("perf", "off") == "on";
        private readonly string _hud = option("hud", "off");
        private readonly double _limit = double.Parse(option("limit", "300"), CultureInfo.InvariantCulture);
        private readonly List<(string Look, string Shot, int W, int H, Color[] Pixels)> _tiles = [];
        private readonly List<short> _extras = [];
        private readonly HashSet<(int, int, short, int)> _fired = [];
        private bool _frozen;
        private int _look, _shot, _tick, _warm, _debug, _pictures;
        private DataAsteroidIGC _rock;
        private Process? _film;
        public bool Done { get; private set; }

        private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
        private T Get<T>(string name) => (T)Info(name).GetValue(game)!;
        private void Set(string name, object? value) => Info(name).SetValue(game, value);
        private static SimVec S(Vector3 v) => new(v.X, v.Y, v.Z);
        private static float[] Arr(Vector3 v) => [v.X, v.Y, v.Z];

        // Seconds of this shot. Before a still picture of a beam the clock runs at over seven times the speed, to save frames.
        private float Time => _tick / (Beam && !_clip ? 8f : 60f * (_clip ? Slow : 1f));
        /// <summary>slow=4: a clip at a quarter of the speed.</summary>
        private readonly float Slow = float.Parse(option("slow", "1"), CultureInfo.InvariantCulture);
        private bool Beam => effect == "beam";

        public override void Update(GameTime time)
        {
            if (_watch.Elapsed.TotalSeconds > _limit) throw new TimeoutException($"FX3 proof timed out at look {_look} shot {_shot} tick {_tick}");
            if (Get<object>("_state").ToString() != "Flying" || Done) return;
            var session = Get<ConnectionSession>("_session");
            lock (session.Gate)
            {
                var world = session.World;
                if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is null || own.StationId >= 0) return;
                if (!_frozen)
                {
                    freeze(); _frozen = true;
                    // The map is drawn anew each time; the rock and the light are not.
                    _rock = world.Asteroids.Values.First(r => r.ClusterId == own.SectorId) with { ModelName = option("rock", "bgrnd55"), Up = [0f, 1f, 0f], Forward = [0f, 0f, 1f], Rotation = [0f, 1f, 0f, 0f] };
                    Console.WriteLine($"[fx3] rock {_rock.ModelName}|{_rock.TextureName} hull {core.HullTypes[own.HullId].Name}, miners: {string.Join(", ", Miners.Select(h => h.ModelName.Trim() + " " + h.Length.ToString("0")))}");
                    ((Dictionary<short, DataWarpIGC>)world.Warps).Clear();
                    ((Dictionary<short, DataStationIGC>)world.Stations).Clear();
                    var clusters = (Dictionary<short, DataClusterIGC>)world.Clusters;
                    string dome = option("sky", "red") switch { "red" => "globe5", "blue" => "globe6", "purple" => "globe2", _ => clusters[own.SectorId].PosterName };
                    clusters[own.SectorId] = clusters[own.SectorId] with { PosterName = dome, PlanetName = "", StarSeed = 7, LightDirection = [0.75f, -0.35f, -0.55f], LightColor = 0xFFFFFFFF };
                }
                Aim(world, own, _shots[_shot]);
            }
        }

        // ── the scene ──────────────────────────────────────────────────

        private static Vector3 Turned(float side, float height)
        {
            float a = MathHelper.ToRadians(side), b = MathHelper.ToRadians(height);
            return new(MathF.Sin(a) * MathF.Cos(b), MathF.Sin(b), MathF.Cos(a) * MathF.Cos(b));
        }

        private DataHullTypeIGC[] Miners => [.. core.HullTypes.Values.Where(h => h.HasCapability(DataHullTypeIGC.HabmMiner)).DistinctBy(h => h.ModelName.Trim().ToLowerInvariant()).OrderBy(h => h.HullId)];

        private DataHullTypeIGC Hull(Shot shot)
        {
            if (Beam || shot.On("miner") || shot.On("fight")) return Miners[shot.Count("miner", 0) % Miners.Length];
            string want = shot.Word("ship", "28");
            return float.TryParse(want, CultureInfo.InvariantCulture, out float length)
                ? core.HullTypes.Values.OrderBy(h => h.HullId).MinBy(h => MathF.Abs(h.Length - length))!
                : core.HullTypes.Values.First(h => h.ModelName.Trim().Equals(want, StringComparison.OrdinalIgnoreCase));
        }

        private void Aim(ClientWorld world, ShipEntity own, Shot shot)
        {
            // The server stands still, so the client would show "connection lost" after 20 seconds.
            Set("_disconnectTransitioned", true); Set("_briefingDismissed", true); Set("_hideHud", _hud == "off");
            if (_hud == "off") typeof(ClientWorld).GetProperty("Graph")!.SetValue(world, null);
            else Get<HudSettings>("_hudSettings").Style = _hud == "modern" ? HudStyle.Modern : HudStyle.Classic;
            // The ships' lights blink by a clock of their own, which depends on how long the start took.
            if (option("hash", "off") == "on") ((System.Collections.IDictionary)Get<object>("_navStrobeEmitters")).Clear();
            if (option("remodel", "off") == "on") Get<NativeShipRenderer>("_nativeShipRenderer").Look = Allegiance.ClientCore.MonoGame.Assets.ShipLook.Remodelled;
            if (_tick == 0)
            {
                // Each picture starts from the same moment, whatever look came before.
                Get<FlightEffectPools>("_flightEffects").Shields.Reset();
                Get<FlightEffectPools>("_flightEffects").MiningBeams.Reset();
                if (typeof(MiningBoltRenderer).GetFields(Hidden).FirstOrDefault(f => f.FieldType == typeof(Random)) is { } chance)
                    chance.SetValue(Get<MiningBoltRenderer>("_miningBoltRenderer"), new Random(7));
            }
            Set("_gameSeconds", 40.0 + 20.0 * _pictures + Time);   // never backwards: the chase camera waits for it
            var visuals = Get<VisualOptions>("_visuals");
            int look = Array.IndexOf(Names, _looks[_look]);
            foreach (string key in new[] { "shieldHits.look", "miningBeam.look" })
                if (VisualFlags.Find(key) is not null) visuals.SetChoice(key, look);   // absent in a build from before FX3
            visuals.SetToggle(VisualFlags.SubtleDustKey, false);
            var ships = (Dictionary<short, ShipEntity>)world.Ships;
            foreach (var id in ships.Keys.Where(k => k != own.ShipId && !_extras.Contains(k)).ToArray()) ships.Remove(id);
            var rocks = (Dictionary<short, DataAsteroidIGC>)world.Asteroids;
            rocks.Clear();

            var hull = Hull(shot);
            bool fight = shot.On("fight");
            int subjects = shot.Count("ships", shot.On("own") ? 0 : 1);
            // The subject's nose points to the right of the picture and a little away from it.
            var heading = Vector3.Normalize(new Vector3(1f, 0.05f, -0.25f));
            string mine = shot.Word("own");
            int extra = 0;
            for (int i = 0; i < subjects; i++)
            {
                var at = Centre + Place(i, subjects, Beam ? 330f : hull.Length * 1.8f);
                if (Beam || fight) Mine(world, own, rocks, shot, FirstShip + extra++, hull, at, heading, i);
                else if (mine == "") Struck(world, own, shot, FirstShip + extra++, hull, at, heading, i);
            }
            if (fight)
            {
                var fighter = core.HullTypes.Values.OrderBy(h => h.HullId).MinBy(h => MathF.Abs(h.Length - 28f))!;
                for (int i = 0; i < 6; i++)
                    Struck(world, own, shot, FirstShip + extra++, fighter, Centre + new Vector3(-95f + 34f * i, 26f * MathF.Sin(i * 2.4f) + 30f, 70f - 16f * (i % 3)),
                        Vector3.Normalize(new Vector3(MathF.Cos(i * 1.9f), 0.1f * (i % 3), MathF.Sin(i * 1.9f))), i);
            }
            foreach (var id in _extras.Where(id => id >= FirstShip + extra).ToArray()) { ships.Remove(id); _extras.Remove(id); }

            var toCamera = Turned(shot.Value("side", 0f), shot.Value("height", 12f));
            var eye = Centre + toCamera * shot.Value("d", 60f);
            var ahead = Vector3.Normalize(Centre - eye);
            if (mine != "")
            {
                Pose(own, S(Centre), new Vector3(0f, 0f, -1f), false);
                if (shot.On("mining")) Mine(world, own, rocks, shot, own.ShipId, core.HullTypes[own.HullId], Centre, new Vector3(0f, 0f, -1f), 0);
                Hits(world, shot, own.ShipId, core.HullTypes[own.HullId], 0, Turned(25f, 25f));
                Set("_freeCamActive", false); Set("_cameraMode", mine == "cockpit" ? CameraMode.Cockpit : CameraMode.Chase);
                return;
            }
            Pose(own, S(Centre + new Vector3(0f, 6000f, 0f)), -ahead, false);
            var camera = Get<FreeCam>("_freeCam");
            camera.Position = eye;
            camera.Yaw = MathF.Atan2(ahead.X, ahead.Z); camera.Pitch = MathF.Asin(ahead.Y);
            camera.ResetVelocity();
            Set("_freeCamActive", true); Set("_cameraMode", CameraMode.FreeCam);
        }

        /// <summary>One stands in the middle; more stand in a loose grid.</summary>
        private static Vector3 Place(int i, int all, float apart)
        {
            if (all == 1) return Vector3.Zero;
            int wide = (int)MathF.Ceiling(MathF.Sqrt(all * 1.6f));
            return new Vector3((i % wide - (wide - 1) / 2f) * apart, (i / wide - (all - 1) / wide / 2f) * apart * 0.62f, -(i * 7 % 5) * apart * 0.2f);
        }

        private void Struck(ClientWorld world, ShipEntity own, Shot shot, int id, DataHullTypeIGC hull, Vector3 at, Vector3 heading, int number)
        {
            // The hull turns and drifts a little, so a hit that stayed behind would show.
            var turn = Matrix.CreateRotationY(0.5f * (_clip ? Time * 0.4f : 0f) + number * 0.7f);
            Extra(world, own, (short)id, hull, at, Vector3.TransformNormal(heading, turn), false);
            Hits(world, shot, (short)id, hull, number, Turned(shot.Value("side", 0f) + shot.Value("from", 20f), shot.Value("height", 12f) + 10f));
        }

        /// <summary>A still picture gets its hits just before it; a film gets a salvo a second.</summary>
        private void Hits(ClientWorld world, Shot shot, short id, DataHullTypeIGC hull, int number, Vector3 from)
        {
            int hits = shot.Count("hits", Beam ? 0 : 1);
            int last = Shutter(shot) - (int)MathF.Round(shot.Value("age", 0.15f) * 60f);
            for (int h = 0; h < hits; h++)
            {
                int at = last - (hits - 1 - h) * 6;
                bool now = _clip ? _tick >= Settle && (_tick + number * 11) % (int)(66 * Slow) == (int)((6 + h * 8) * Slow) : _tick == at;
                // The first frames can have two updates for one picture.
                if (!now || !_fired.Add((_pictures, _tick, id, h))) continue;
                int side = h + (_clip ? _tick / 66 * 3 : 0);
                var way = Vector3.Normalize(from + new Vector3(0.75f * MathF.Sin(side * 2.4f), 0.5f * MathF.Cos(side * 1.7f) - 0.5f, 0.2f * MathF.Sin(side * 4.1f)) * (side == 0 ? 0f : 1f));
                world.Apply(new ShieldFlare { ShipId = id, ClusterId = world.Ships[id].SectorId, Offset = S(way * hull.Length * 0.5f) });
            }
        }

        private void Mine(ClientWorld world, ShipEntity own, Dictionary<short, DataAsteroidIGC> rocks, Shot shot, int id, DataHullTypeIGC hull, Vector3 at, Vector3 heading, int number)
        {
            float radius = shot.Value("rock", 90f);
            var side = Vector3.Normalize(Vector3.Cross(Vector3.Up, heading));
            var rockAt = at + heading * (radius + 0.5f * hull.Length + shot.Value("gap", 15f)) + (shot.On("miss") ? Vector3.Up * radius * 1.6f : Vector3.Up * radius * 0.12f + side * radius * 0.05f);
            rocks[(short)(FirstRock + number)] = _rock with { AsteroidId = (short)(FirstRock + number), ClusterId = own.SectorId, Radius = (short)radius, Position = Arr(rockAt) };
            // A film also shows the beam start and stop.
            bool on = !_clip || (Time > 0.7f / Slow && Time < 3.4f / Slow);
            if (id == own.ShipId) { Pose(own, S(at), heading, on); return; }
            Extra(world, own, (short)id, hull, at, heading, on);
        }

        private void Pose(ShipEntity ship, SimVec at, Vector3 heading, bool mining)
        {
            var facing = new Orientation(); facing.Set(S(heading));
            typeof(ShipEntity).GetProperty("Latest")!.SetValue(ship, ServerShipUpdate.FromValues(ship.ShipId, mining ? ShipControlState.MiningMask : 0, default,
                ship.Latest!.Time, at, facing, SimVec.Zero, [0f, 0f, 0f], 1f, 1f, 1f, 1f, 1f, 0f, 1f));
        }

        private void Extra(ClientWorld world, ShipEntity own, short id, DataHullTypeIGC hull, Vector3 at, Vector3 heading, bool mining)
        {
            if (world.Ships.TryGetValue(id, out var there) && there.HullId != hull.HullId) { ((Dictionary<short, ShipEntity>)world.Ships).Remove(id); _extras.Remove(id); }
            if (!world.Ships.ContainsKey(id))
            {
                world.Apply(new ExportShip { ShipId = id, HullId = hull.HullId, SideId = own.SideId, CharacterName = mining ? "Miner" : "Wing" });
                void With(string property, object value) => typeof(ShipEntity).GetProperty(property)!.SetValue(world.Ships[id], value);
                With("SectorId", own.SectorId); With("PoseSectorId", own.SectorId); With("StationId", (short)-1);
                With("State", ShipStatusMessage.StateFlying); With("IsGone", false); With("Unknown", false); With("Latest", own.Latest!);
                _extras.Add(id);
            }
            Pose(world.Ships[id], S(at), heading, mining);
        }

        // ── pictures ───────────────────────────────────────────────────

        /// <summary>The tick at which a still picture is taken.</summary>
        private int Shutter(Shot shot) => Settle + (Beam ? (int)(shot.Value("run", 1.2f) * 8f)
            : (int)MathF.Ceiling((shot.Value("age", 0.15f) + 0.1f * shot.Count("hits", 1)) * 60f) + (shot.On("fight") ? 40 : 0));

        public override void Draw(GameTime gameTime)
        {
            if (option("debug", "") != "" && _debug++ % 60 == 0) Console.WriteLine($"[fx3] frozen={_frozen} warm={_warm} tick={_tick} look={_look} state={Get<object>("_state")} camera={Get<object>("_cameraMode")} {_watch.Elapsed.TotalSeconds:0.0} s");
            if (!_frozen || Done) return;
            _warm++;
            if (_warm < 40 || !(option("sky", "red") == "black" || Get<Allegiance.ClientCore.MonoGame.Rendering.Sky.ProceduralSkyRenderer>("_proceduralSky").Settled)) return;
            if (_perf) { Measure(); return; }
            if (_clip) { Film(); return; }
            if (_tick++ < Shutter(_shots[_shot])) return;
            var (w, h, pixels) = Read();
            string name = $"{_looks[_look]}-{_shots[_shot].Text.Replace(':', '_').Replace("=", "")}";
            if (option("hash", "off") == "on")
                Console.WriteLine($"[fx3] hash {name} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan())))[..16]}");
            if (option("single", "off") == "on") Save(name, w, h, pixels);
            if (option("crop", "") is { Length: > 0 } crop)
            {
                var c = crop.Split('x').Select(int.Parse).ToArray();
                var cut = new Color[c[0] * c[1]];
                for (int y = 0; y < c[1]; y++) Array.Copy(pixels, ((h - c[1]) / 2 + y) * w + (w - c[0]) / 2, cut, y * c[0], c[0]);
                (w, h, pixels) = (c[0], c[1], cut);
            }
            _tiles.Add((_looks[_look], _shots[_shot].Text, w, h, pixels));
            Next();
        }

        private void Next()
        {
            _tick = 0; _pictures++;
            if (++_look < _looks.Length) return;
            _look = 0;
            if (++_shot < _shots.Length) return;
            _shot--;
            if (option("sheet", "") is { Length: > 0 } sheet) Sheet(sheet);
            Finish();
        }

        private void Finish()
        {
            Done = true;
            Console.WriteLine($"FX3_LOOKS_DONE {_watch.Elapsed.TotalSeconds:0} s");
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

        private void Sheet(string name)
        {
            var tile = option("tile", "640x360").Split('x').Select(int.Parse).ToArray();
            int tw = tile[0], th = tile[1], perRow = int.Parse(option("columns", _looks.Length.ToString()));
            int rows = (_tiles.Count + perRow - 1) / perRow, w = tw * perRow, h = th * rows;
            var gd = game.GraphicsDevice;
            using var target = new RenderTarget2D(gd, w, h);
            using var batch = new SpriteBatch(gd);
            var font = Get<SpriteFont>("_hudSmall");
            var drawn = new List<Texture2D>();
            gd.SetRenderTarget(target); gd.Clear(Color.Black);
            batch.Begin();
            for (int i = 0; i < _tiles.Count; i++)
            {
                var t = _tiles[i];
                var small = new Texture2D(gd, tw, th); small.SetData(Shrink(t.W, t.H, t.Pixels, tw, th)); drawn.Add(small);
                var at = new Vector2(i % perRow * tw, i / perRow * th);
                batch.Draw(small, at, Color.White);
                batch.DrawString(font, t.Look + "  " + t.Shot.Replace(':', ' '), at + new Vector2(8, 5), Color.White, 0f, Vector2.Zero, 0.6f, SpriteEffects.None, 0f);
            }
            batch.End(); gd.SetRenderTarget(null);
            var pixels = new Color[w * h]; target.GetData(pixels);
            for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
            Save(name, w, h, pixels, jpeg: true);
            foreach (var t in drawn) t.Dispose();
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

        private void Film()
        {
            _tick++;
            if (_tick <= Settle || _tick % 2 != 0) return;
            var (w, h, pixels) = Read();
            if (_film is null)
            {
                var start = new ProcessStartInfo("ffmpeg") { RedirectStandardInput = true };
                foreach (string a in new[] { "-loglevel", "error", "-y", "-f", "rawvideo", "-pix_fmt", "rgba", "-s", $"{w}x{h}", "-r", "30", "-i", "-",
                    "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "18", "-movflags", "+faststart", Path.Combine(output, $"{effect}-{_looks[_look]}-{_shot}.mp4") }) start.ArgumentList.Add(a);
                _film = Process.Start(start)!;
            }
            _film.StandardInput.BaseStream.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()));
            if (_tick < Settle + 240) return;
            _film.StandardInput.Close(); _film.WaitForExit(); _film.Dispose(); _film = null;
            Next();
        }

        // ── cost ───────────────────────────────────────────────────────

        /// <summary>Draws the effect alone, again and again, over the finished frame: its processor time, its whole time with the
        /// software rasteriser (nothing in front of it, so this is the most it can be), and what it allocates.</summary>
        private void Measure()
        {
            if (_tick++ < Shutter(_shots[_shot])) return;
            var (view, projection, eye) = Get<(Matrix, Matrix, Vector3)>("_frameCamera");
            var beam = typeof(Game1).GetMethod("DrawMiningBeamLook", Hidden)!.CreateDelegate<Func<Vector3, Matrix, Matrix, bool>>(game);
            var hit = typeof(Game1).GetMethod("DrawShieldHitLook", Hidden)!.CreateDelegate<Func<short, Vector3, Matrix, Matrix, bool>>(game);
            var bolts = Get<List<MiningBoltView>>("_drawMiningBolts"); var flares = Get<List<ShieldFlareView>>("_drawShieldFlares");
            var bolt = Get<MiningBoltRenderer>("_miningBoltRenderer"); var flare = Get<ShieldFlareRenderer>("_shieldFlareRenderer");
            void Once()
            {
                if (Beam) { if (!beam(eye, view, projection)) bolt.Draw(bolts, eye, view, projection); }
                else if (!hit(-1, eye, view, projection)) flare.Draw(flares, eye, view, projection);
            }
            // Reading one pixel back waits until everything has really been drawn.
            var one = new Color[1];
            void Wait() => game.GraphicsDevice.GetBackBufferData(new Rectangle(0, 0, 1, 1), one, 0, 1);
            for (int i = 0; i < 20; i++) Once();
            Wait();
            const int Draws = 20, Rounds = 25;
            var processor = new List<double>(); var whole = new List<double>();
            long bytes = 0;
            for (int r = 0; r < Rounds; r++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                _frame.Restart();
                for (int i = 0; i < Draws; i++) Once();
                processor.Add(_frame.Elapsed.TotalMilliseconds / Draws);
                bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                Wait();
                whole.Add(_frame.Elapsed.TotalMilliseconds / Draws);
            }
            processor.Sort(); whole.Sort();
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[fx3] cost {option("detail", "High")} | {_shots[_shot].Text} | {_looks[_look]} | {(Beam ? bolts.Count : flares.Count)} drawn | processor {processor[Rounds / 2]:0.000} ms | whole {whole[Rounds / 2]:0.00} ms (least {whole[0]:0.00}) | {bytes / (Rounds * Draws)} bytes a draw"));
            Next();
        }
    }
}
