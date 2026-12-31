// CH1 — every HUD part and pop-up of the real client in one skin after the other, in a fixed scene.
//
//   ch1-classic-hud-proof <output dir> [--size 1920x1080] [--skins classic,modern] [--scenes flight,map,...] [--raw] [--switch] [--bar] [--overlaps]
//
// One run is one window size (SDL's offscreen driver keeps its first). It uses only names that exist before CH1 too, so the
// same tool makes the pictures "before". --raw also writes the pixels, to compare two builds. --switch presses the look key in flight,
// in the hangar and over open pop-ups and checks the frame after it. --bar shows every scene with the
// skirmish line and the AI lines, as in an offline battle; --overlaps looks what they and the panes cover. Run it from the repository root.
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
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

string Option(string name, string otherwise) => Array.IndexOf(args, "--" + name) is var at and >= 0 ? args[at + 1] : otherwise;
string output = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith('-')) ?? ".scratch/ch1");
Directory.CreateDirectory(output);
int[] size = [.. Option("size", "1920x1080").Split('x').Select(int.Parse)];
string[] skins = Option("skins", "classic,modern").Split(',');
string[] scenes = Option("scenes", string.Join(',', Proof.All)).Split(',');
string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
string content = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content");
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
string profile = Directory.CreateTempSubdirectory("ch1-").FullName;   // never the player's
foreach (string name in new[] { "PLAYER", "HUD", "GRAPHICS" }) Environment.SetEnvironmentVariable($"ALLEGIANCE_{name}_SETTINGS", Path.Combine(profile, name + ".json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_KEYMAP", Path.Combine(profile, "keymap.json"));
new IntroPreferences().Save(Path.Combine(profile, "PLAYER.json"));
File.WriteAllText(Path.Combine(profile, "HUD.json"), "{\"Skin\":\"modern\",\"ControlHintSeen\":true}");
int failures;
try
{
    var server = new Allegiance.Server.Server { SpawnInitialMinersAtBoot = false };
    server.Boot(new Allegiance.Server.ServerConfig
    {
        ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0, SideSelectAutoSeatSeconds = 30,
        Games = [new() { Name = "CH1", MapSeed = 1, Map = "m2scatter.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], MaxTeamImbalance = 0x7fff }],
    });
    server.Missions[0].Stage = MissionStage.Started;
    var plan = new AutoProofPlan { AutoSide = 0, AutoReady = true };
    using var game = new Game1(new Game1.LaunchOptions
    {
        PlayerName = "Pilot", DirectHost = "127.0.0.1", DirectPort = server.BoundPort, LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true,
        WindowWidth = size[0], WindowHeight = size[1], AutoProof = plan,
    });
    game.Content.RootDirectory = content;
    var proof = new Proof(game, server, plan, output, args.Contains("--raw"), args.Contains("--bar") || args.Contains("--overlaps"));
    if (args.Contains("--switch")) proof.Switches(); else if (args.Contains("--overlaps")) proof.Overlaps(skins, scenes); else proof.Pictures(skins, scenes);
    failures = proof.Failures;
}
finally { Directory.Delete(profile, true); }
Console.WriteLine(failures == 0 ? "CH1_PASS" : $"CH1_FAIL {failures}");
Environment.Exit(failures == 0 ? 0 : 1);

sealed partial class Proof(Game1 game, Allegiance.Server.Server server, AutoProofPlan plan, string output, bool raw, bool bar)
{
    public static readonly string[] All =
    [
        "hangar", "hangar-quit", "loadout", "invest-docked", "teleport",
        "flight", "weapons", "ship-target", "chase", "skirmish", "map", "chat", "quickchat", "panes", "score", "pilot", "team", "team-small", "gamestate", "pings", "help", "keys", "credits",
        "menu", "settings", "ready", "briefing", "invest", "command", "lod", "pod", "death", "gameover", "gameover-single",
    ];
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const short Contact = 9000;
    private static readonly GameTime Now = new(TimeSpan.FromSeconds(100), TimeSpan.Zero);
    public int Failures { get; private set; }
    private bool _stopped;
    private RenderTarget2D? _target;

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Info(name).GetValue(game)!;
    private void Set(string name, object? value) => Info(name).SetValue(game, value);
    private object? Call(string name, params object?[] values) => typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, values);
    private ConnectionSession Session => Get<ConnectionSession>("_session");
    private HudSkinSwitcher Skins => Get<HudSkinSwitcher>("_hudSkins");
    private ShipEntity Own => Session.World.Ships[Session.World.MyShipId!.Value];

    private void Check(bool good, string what)
    {
        Console.WriteLine($"CH1 {(good ? "ok" : "CHECK_FAILED")} {what}");
        if (!good) Failures++;
    }

    private void Frame()
    {
        if (_stopped) Hold(); else server.TickSim();
        game.RunOneFrame();
        if (!_stopped) Thread.Sleep(5);
    }

    private void Frames(int count) { for (int i = 0; i < count; i++) Frame(); }

    private void Until(Func<bool> done, double seconds, string what)
    {
        for (var clock = Stopwatch.StartNew(); !done(); Frame())
            if (clock.Elapsed.TotalSeconds > seconds) throw new TimeoutException("CH1: " + what);
    }

    // ── one picture ─────────────────────────────────────────────────────────

    /// <summary>The frame as the player sees it, with a clock that stands still.</summary>
    private Color[] Draw()
    {
        typeof(Game1).GetMethod("Draw", Hidden)!.Invoke(game, [Now]);   // the next one knows where this one put its boxes
        return OneFrame();
    }

    private Color[] OneFrame()
    {
        // SDL's offscreen driver shows at most 800x480, so the frame goes to the game's own capture target.
        var device = game.GraphicsDevice;
        var pp = device.PresentationParameters;
        if (_target is null) Set("_capTarget", _target = new(device, pp.BackBufferWidth, pp.BackBufferHeight, false, SurfaceFormat.Color,
            DepthFormat.Depth24Stencil8, 0, RenderTargetUsage.PreserveContents));
        device.SetRenderTarget(_target);
        device.Clear(Color.Black);
        Get<IList>("_drawRadarContacts").Clear();
        Get<IList>("_drawShipTags").Clear();
        Call("DrawPreparedFrame", Now, Call("CaptureRenderSnapshot", Now), true);
        // Drawn after the components, in EndDraw.
        if (Get<bool>("_graphicsSettingsVisible")) { device.SetRenderTarget(_target); Call("DrawGpuBudgetOverlay"); }
        device.SetRenderTarget(null);
        var pixels = new Color[pp.BackBufferWidth * pp.BackBufferHeight];
        _target.GetData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        return pixels;
    }

    private void Save(string name, Color[] pixels)
    {
        var pp = game.GraphicsDevice.PresentationParameters;
        string stem = Path.Combine(output, $"{name}-{pp.BackBufferWidth}x{pp.BackBufferHeight}");
        using var picture = new Texture2D(game.GraphicsDevice, pp.BackBufferWidth, pp.BackBufferHeight);
        picture.SetData(pixels);
        using (var file = File.Create(stem + ".png")) picture.SaveAsPng(file, picture.Width, picture.Height);
        if (!raw) return;
        using var packed = new System.IO.Compression.GZipStream(File.Create(stem + ".raw.gz"), System.IO.Compression.CompressionLevel.Fastest);
        packed.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()));
    }

    private void Skin(string id)
    {
        Skins.Request(id);
        Call("CommitHudSkinChange");
        Frames(3);
        Set("_hudSkinNoticeUntil", 0d);
    }

    // ── the scenes ──────────────────────────────────────────────────────────

    public void Pictures(string[] skins, string[] scenes)
    {
        Until(() => Get<bool>("_dockedActive") && Get<object?>("_shopModel") is not null, 60, "docked");
        Quiet();
        Frames(30);
        foreach (string scene in scenes.Where(Docked)) Shoot(scene, skins);
        if (!scenes.Any(s => !Docked(s))) return;
        Launch();
        foreach (string scene in scenes.Where(s => !Docked(s))) Shoot(scene, skins);
    }

    private static bool Docked(string scene) => scene is "hangar" or "hangar-quit" or "loadout" or "loadout-parts" or "loadout-menu" or "loadout-ships" or "invest-docked" or "teleport";

    private void Shoot(string scene, string[] skins)
    {
        foreach (string skin in skins)
        {
            Skin(skin);
            var line = bar ? Battlefield() : () => { };
            var undo = Open(scene);
            // A frame of the game itself, so that everything it prepares in Update is there; then the still one.
            Frames(2);
            Set("_hudSkinNoticeUntil", 0d);
            Settle(scene);
            Save($"{(bar ? "bar-" : "")}{scene}-{skin}", bar ? WithPilot(Draw) : Draw());
            undo();
            line();
            Frames(1);
        }
        Console.WriteLine($"CH1 scene {scene}");
    }

    private void Quiet()
    {
        Call("DismissBriefing");
        Set("_briefingDismissed", true);
        Set("_instantCameraTransitions", true);
    }

    private void Launch()
    {
        plan.AutoLaunchRequested = true;
        Until(() => !Get<bool>("_dockedActive") && Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim").HaveHull, 60, "launch");
        plan.AutoLaunchRequested = false;
        Frames(60);
        Quiet();
        Set("_disconnectTransitioned", true);   // the server stands still
        var world = Session.World;
        lock (Session.Gate)
        {
            ((IDictionary)world.Asteroids).Clear();   // scattered anew each time
            var own = Own;
            var station = world.Stations.Values.First(s => s.ClusterId == own.SectorId);
            var forward = Orientation.Identity.GetForward();
            _place = new Allegiance.Core.Collision.Vector3(station.Position[0], station.Position[1], station.Position[2]) - forward * 1500 - Orientation.Identity.GetRight() * 350;
            Hold();
            var hull = Get<Dictionary<short, DataHullTypeIGC>>("_hullById")[own.HullId];
            for (short i = 0; i < 4; i++)
            {
                world.Apply(new ExportShip { ShipId = (short)(Contact + i), HullId = own.HullId, SideId = (short)(1 - own.SideId), CharacterName = "Contact " + i });
                var ship = world.Ships[(short)(Contact + i)];
                Put(ship, "SectorId", own.SectorId); Put(ship, "PoseSectorId", own.SectorId); Put(ship, "StationId", (short)-1);
                Put(ship, "State", ShipStatusMessage.StateFlying); Put(ship, "IsGone", false); Put(ship, "Unknown", false);
                var at = _place + forward * 800 + Orientation.Identity.GetRight() * (200 + 60 * i) + Orientation.Identity.GetUp() * (60 * i - 60);
                Put(ship, "Latest", ServerShipUpdate.FromModel(ship.ShipId, new Ship(ship.ShipId, hull, at, Allegiance.Core.Collision.Vector3.Zero, Orientation.Identity), (uint)(Environment.TickCount & 0xffff)));
            }
        }
        Target("Station", world.Stations.Values.First(s => s.ClusterId == Own.SectorId).StationId);
        _stopped = true;
        Frames(1500);   // the camera comes to rest
    }

    private Allegiance.Core.Collision.Vector3 _place;

    /// <summary>The own ship at rest before the station, the same in every run.</summary>
    private void Hold()
    {
        var sim = Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim");
        sim.Seed(_place, Allegiance.Core.Collision.Vector3.Zero, Orientation.Identity, new float[3]);
        sim.Freeze();
        var hull = Get<Dictionary<short, DataHullTypeIGC>>("_hullById")[Own.HullId];
        var ship = new Ship(Own.ShipId, hull, _place, Allegiance.Core.Collision.Vector3.Zero, Orientation.Identity);
        typeof(Ship).GetField("_shieldFraction", Hidden)!.SetValue(ship, 1f);   // an empty shield blinks
        Put(Own, "Latest", ServerShipUpdate.FromModel(Own.ShipId, ship, (uint)(Environment.TickCount & 0xffff)));
    }

    private static void Put(ShipEntity ship, string property, object? value) => typeof(ShipEntity).GetProperty(property)!.SetValue(ship, value);

    private void Target(string kind, short id)
    {
        var type = typeof(Game1).GetNestedType("AutopilotTarget", BindingFlags.NonPublic)!;
        var kinds = typeof(Game1).GetNestedType("TargetKind", BindingFlags.NonPublic)!;
        string name = kind == "Station" ? Session.World.Stations[id].Name : "Contact 0";
        Set("_autoTarget", Activator.CreateInstance(type, Enum.Parse(kinds, kind), id, name, (short)-1, true, (short)-1));
    }

    /// <summary>What moves or is random and would differ between two runs.</summary>
    private void Settle(string scene)
    {
        Set("_nowSeconds", 500d);
        if (Docked(scene)) { Set("_hullPreviewSpin", .8f); return; }
        Hold();
        if (scene == "briefing") Set("_state", Enum.Parse(Info("_state").FieldType, "Flying"));   // over the flight view, not in the ready check
        Set("_subtleDust", new SubtleDust());
        var effects = Get<FlightEffectPools>("_flightEffects");
        effects.BeginView(effects.Generation, effects.SectorId, reset: true);
    }

    private Action Flag(string name) { Set(name, true); return () => Set(name, false); }

    private void Press(int x, int y)
    {
        Frames(2);
        Draw();
        var pp = game.GraphicsDevice.PresentationParameters;
        var at = HangarScreen.ScreenTransform.For(pp.BackBufferWidth, pp.BackBufferHeight);
        Check((bool)Call("ClickNativePane", new Point((int)(at.OffsetX + x * at.Scale), (int)(at.OffsetY + y * at.Scale)))!, $"a click at {x},{y}");
    }

    private void Talk()
    {
        lock (Session.Gate)
            foreach (string line in new[] { "Bravo is going to build a refinery.", "Contact 2 (all): is anyone at the aleph?", "You have been given 5000 credits." })
                Session.World.PostSystemLine(line);
    }

    private object Mission => typeof(ClientWorld).GetField("_mission", Hidden)!.GetValue(Session.World)!;

    /// <summary>One value of the world's mission, until undone.</summary>
    private Action With(string property, object value)
    {
        var mission = Mission;
        var info = mission.GetType().GetProperty(property, Hidden)!;
        object? had = info.GetValue(mission);
        info.SetValue(mission, value);
        return () => info.SetValue(mission, had);
    }

    private Action Open(string scene)
    {
        switch (scene)
        {
            case "hangar": Set("_hangarOnly", true); return () => { };
            case "hangar-quit": Set("_hangarOnly", true); return Flag("_hangarQuitConfirm");
            case "loadout": Set("_hangarOnly", false); return () => Set("_hangarOnly", true);
            // Only after CH1 and only in Classic, so not among the usual ones: a mouse on the original's screen, at places of loadoutpane.mdl.
            case "loadout-parts": case "loadout-menu": case "loadout-ships":
                Set("_hangarOnly", false);
                Press(520, 335);   // default loadout
                Press(scene == "loadout-ships" ? 400 : 60, scene == "loadout-ships" ? 95 : 45);
                if (scene == "loadout-parts") Press(400, 250);   // beside the menu: it closes, the slot stays chosen
                return () => Set("_hangarOnly", true);
            case "invest-docked": case "invest": return Flag("_investActive");
            case "teleport": Set("_hangarOnly", false); return Flag("_teleportActive");
            case "flight": return () => { };
            case "weapons":   // four guns with short names and little ammunition: their texts end before the ROLL gauge begins
                var mounted = Own.Loadout;
                var gun = mounted!.First(p => Get<ShopCatalog>("_shopCatalog").Parts.Any(t => t.PartId == p.PartId && t.Type is DataPartTypeIGC.Weapon));
                Put(Own, "Loadout", Enumerable.Range(0, 4).Select(i => gun with { MountId = (byte)i, Amount = 20 }).ToArray());
                return () => Put(Own, "Loadout", mounted);
            case "ship-target":
                var before = Info("_autoTarget").GetValue(game);
                Target("Ship", Contact); Talk(); return () => Set("_autoTarget", before);
            case "chase": Set("_cameraMode", CameraMode.Chase); return () => Set("_cameraMode", CameraMode.Cockpit);
            case "command": Set("_cameraMode", CameraMode.Command); return () => Set("_cameraMode", CameraMode.Cockpit);
            case "skirmish": Talk(); Set("_skirmish", Battle()); return () => Set("_skirmish", null);
            case "map": return Flag("_minimapExpanded");
            case "chat":
                object all = Info("_chatFilterChatsToAll").GetValue(game)!;
                Set("_chatFilterChatsToAll", false);
                Set("_nowSeconds", 400d);   // the pane slides up in this time
                Talk();
                var compose = Info("_composeState").FieldType;
                Call("SetComposeState", Enum.Parse(compose, "Chat"));
                Get<System.Text.StringBuilder>("_chatBuffer").Append("on my way");
                return () => { Call("SetComposeState", Enum.Parse(compose, "NotComposing")); Set("_chatFilterChatsToAll", all); };
            case "quickchat": Call("OpenQuickChat"); return () => Set("_qcMenuOpen", false);
            case "panes": Set("_consolePanes", new ConsolePaneState(true, true, true, TeamConsoleSize.Mini)); Set("_teamPaneVisible", true);
                Frames(60);   // the inventory pane slides in for half a second
                return () => { Set("_consolePanes", default(ConsolePaneState)); Set("_teamPaneVisible", false); };
            case "score": return Flag("_scoreboardVisible");
            case "pilot": return Flag("_pilotInfoVisible");
            case "team": return Flag("_teamPaneVisible");
            case "team-small": Set("_consolePanes", new ConsolePaneState(false, false, false, TeamConsoleSize.Mini)); Set("_teamPaneVisible", true);
                return () => { Set("_consolePanes", default(ConsolePaneState)); Set("_teamPaneVisible", false); };
            case "gamestate": Set("_consolePanes", new ConsolePaneState(true, false, false, TeamConsoleSize.Hidden));
                return () => Set("_consolePanes", default(ConsolePaneState));
            case "pings":
                typeof(ClientWorld).GetProperty("PlayerPingLines", Hidden)!.SetValue(Session.World, Enumerable.Range(0, 20)
                    .Select(i => $"Ping: {40 + 3 * i:000}ms  Packet Loss: 00%  Name: Contact {i}").ToArray());
                return Flag("_playerPingsVisible");
            case "help": return Flag("_helpVisible");
            case "keys": return Flag("_keyBindVisible");
            case "credits": return Flag("_creditsVisible");
            case "menu": return Flag("_mainMenuVisible");
            case "settings": return Flag("_graphicsSettingsVisible");
            case "ready": case "briefing":
                typeof(ClientWorld).GetField("_briefingText", Hidden)!.SetValue(Session.World, "Destroy every enemy base. Keep the miners alive.");
                var stage = With("Stage", (int)MissionStage.Starting);
                Set("_briefingDismissed", false); return () => { stage(); Set("_briefingDismissed", true); };
            case "lod": Lod(true); return () => Lod(false);
            case "pod":
                short hull = Own.HullId;
                Put(Own, "HullId", Get<ShopCatalog>("_shopCatalog").Hulls.First(h => h.HullId != 0 && h.HasCapability(DataHullTypeIGC.HabmLifepod)).HullId);
                return () => Put(Own, "HullId", hull);
            case "death":
                return With("ILives", (short)-1);
            case "gameover": case "gameover-single":
                if (scene == "gameover-single") lock (Session.Gate) Session.World.PostSystemLine(SingleMatchNotice.Text);
                var world = Session.World;
                var over = typeof(ClientWorld).GetField("_gameOver", Hidden)!;
                over.SetValue(world, GameOver.ForMission(server.Missions[0], 0, "Alpha has destroyed every enemy base."));
                Set("_finalShotAsked", true);   // no replay before it
                return () => over.SetValue(world, null);
            default: throw new ArgumentException("no scene " + scene);
        }
    }

    private void Lod(bool on)
    {
        var lod = Get<LodControl>("_lodControl");
        if (lod.Visible != on) typeof(LodControl).GetProperty("Visible")!.SetValue(lod, on);
    }

    /// <summary>The own battle with its lines: the skirmish line, the AI pilot's and the AI commander's.</summary>
    private Action Battlefield()
    {
        object all = Info("_chatFilterChatsToAll").GetValue(game)!;
        Set("_chatFilterChatsToAll", false);
        for (int i = 0; i < 4; i++) Talk();   // the pane is full up to its first line
        Set("_skirmish", Battle());
        return () => { Set("_skirmish", null); Set("_chatFilterChatsToAll", all); };
    }

    /// <summary>One picture while a bot has the ship; Update would end that at once.</summary>
    private Color[] WithPilot(Func<Color[]> draw)
    {
        Set("_aiPilot", Activator.CreateInstance(Info("_aiPilot").FieldType, Hidden, null, [Session], null));
        try { return draw(); } finally { Set("_aiPilot", null); }
    }

    private static SkirmishHost Battle()
    {
        var battle = (SkirmishHost)RuntimeHelpers.GetUninitializedObject(typeof(SkirmishHost));
        GC.SuppressFinalize(battle);
        void Put(string name, object value) => typeof(SkirmishHost).GetField(name, Hidden)!.SetValue(battle, value);
        Put("<Options>k__BackingField", new SkirmishOptions());
        Put("_commandGate", new object());
        Put("_ready", new TaskCompletionSource());
        Put("_benchmarkTicks", new List<double>());
        Put("_server", RuntimeHelpers.GetUninitializedObject(typeof(Allegiance.Server.Server)));
        return battle;
    }
}

sealed partial class Proof
{
    private static readonly string[] SwitchScenes =
        ["hangar", "loadout", "invest-docked", "flight", "ship-target", "map", "chat", "quickchat", "panes", "score", "pilot", "help", "menu", "settings",
        "team", "team-small", "gamestate", "pings", "keys", "credits", "invest", "briefing", "gameover"];

    /// <summary>The frame after the key is the whole other skin: it equals a frame of a client that had this skin all the time. Three times
    /// there and back in every scene, over whatever is open.</summary>
    public void Switches()
    {
        Until(() => Get<bool>("_dockedActive") && Get<object?>("_shopModel") is not null, 60, "docked");
        Quiet();
        Frames(30);
        foreach (string scene in SwitchScenes)
        {
            if (!Docked(scene) && !_stopped) Launch();
            Skin("classic");
            var undo = Open(scene);
            Frames(2);
            Color[] Steady(string skin)
            {
                Skin(skin);
                Settle(scene);
                Draw();
                return Draw();
            }
            var steady = new Dictionary<string, Color[]> { ["modern"] = Steady("modern"), ["classic"] = Steady("classic") };
            int worst = 0, between = Differs(steady["modern"], steady["classic"]);
            for (int press = 0; press < 6; press++)
            {
                string to = press % 2 == 0 ? "modern" : "classic";
                Skins.Request(to);
                Call("CommitHudSkinChange");   // where Update does it
                Set("_hudSkinNoticeUntil", 0d);
                Settle(scene);
                var first = OneFrame();
                int off = Differs(first, steady[to]);
                if (off > worst && off > 0) { Save($"switch-{scene}-{to}-first", first); Save($"switch-{scene}-{to}-steady", steady[to]); }
                worst = Math.Max(worst, off);
            }
            Check(worst == 0, $"switch {scene}: {worst} pixels off in the first frame, {between} between the skins");
            undo();
            Frames(1);
        }
        // The look key itself: ships, sky and HUD.
        for (int press = 0; press < 4; press++)
        {
            string before = Skins.Active.Definition.Id;
            Call("ShowSide", before != "classic");
            Call("CommitHudSkinChange");
            Check(Skins.Active.Definition.Id == (before == "classic" ? "modern" : "classic"), $"look key: {before} -> {Skins.Active.Definition.Id}");
            Frames(1);
        }
    }

    private static int Differs(Color[] a, Color[] b)
    {
        int count = 0;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) count++;
        return count;
    }
}

sealed partial class Proof
{
    /// <summary>With the skirmish line at the top: under it there is only the view, it leaves the chat free, no page that fills the window has
    /// the AI lines on it, and SYSTEMS and ROLL are apart.</summary>
    public void Overlaps(string[] skins, string[] scenes)
    {
        Until(() => Get<bool>("_dockedActive") && Get<object?>("_shopModel") is not null, 60, "docked");
        Quiet();
        Frames(30);
        foreach (string scene in scenes.Where(Docked)) foreach (string skin in skins) Overlaps(scene, skin);
        if (scenes.All(Docked)) return;
        Launch();
        // Another camera, or another state of the client: there is no picture of the view alone.
        foreach (string scene in scenes.Where(s => !Docked(s) && s is not ("chase" or "command" or "ready"))) foreach (string skin in skins) Overlaps(scene, skin);
    }

    private void Bare(bool on) => typeof(Game1).GetProperty("SkirmishBarBare", Hidden)!.SetValue(game, on);

    private void Overlaps(string scene, string skin)
    {
        Skin(skin);
        var line = Battlefield();
        Bare(true);
        Set("_hudHidden", true);
        if (Docked(scene)) Set("_hangarOnly", true);
        Frames(2);
        Settle(scene);
        var view = Draw();
        Set("_hudHidden", false);
        Settle(scene);
        var flight = Draw();   // what is under a page that fills the window
        var undo = Open(scene);
        Frames(2);
        Set("_hudSkinNoticeUntil", 0d);
        Settle(scene);
        var page = WithPilot(Draw);
        string at = $"{scene} {skin} {game.GraphicsDevice.PresentationParameters.BackBufferWidth}x{game.GraphicsDevice.PresentationParameters.BackBufferHeight}";
        object? shown = Info("_skirmishBar").GetValue(game);
        Check(shown is not null, $"{at}: the skirmish line is there");
        if (shown is not null)
        {
            var box = (Rectangle)shown.GetType().GetProperty("Box")!.GetValue(shown)!;
            bool across = (bool)shown.GetType().GetProperty("Across")!.GetValue(shown)!;
            // The chat goes on under a page; the line over a page is opaque.
            var chat = new Rectangle((int)ChatPaneLayout.Left(game.GraphicsDevice.PresentationParameters.BackBufferWidth), 0, ChatPaneLayout.Width, ChatPaneLayout.BottomFromTop);
            int width = game.GraphicsDevice.PresentationParameters.BackBufferWidth, covered = 0;
            for (int y = 0; y < box.Bottom; y++)
                for (int x = 0; x < box.Right; x++) if (page[y * width + x] is var there && there != Color.Black && there != view[y * width + x] && !(across && (chat.Contains(x, y) || there == flight[y * width + x]))) covered++;
            Check(covered == 0, $"{at}: {covered} pixels under the skirmish line {box}");
            Check(across || !box.Intersects(chat), $"{at}: the chat {chat} beside the skirmish line {box}");
            foreach (var pane in Get<List<Rectangle>>("_paneAreas")) Check(!pane.Intersects(box), $"{at}: a pane {pane} beside the skirmish line {box}");
            foreach (string name in new[] { "_aiPilotBox", "_aiCommanderBox" })
            {
                var ai = Get<Rectangle>(name);
                Check(across ? ai.IsEmpty : !ai.IsEmpty && !ai.Intersects(box), $"{at}: {name} {ai}");
            }
        }
        var hud = Get<HudRenderer>(skin == "modern" ? "_modernHudRenderer" : "_hudRenderer");
        if (scene is "flight" or "weapons" && skin == "modern")
        {
            Rectangle Area(string name) => typeof(HudRenderer).GetProperty(name, Hidden)!.GetValue(hud) as Rectangle? ?? default;
            Rectangle roll = Area("RollArea"), systems = Area("SystemsArea");
            Check(!roll.IsEmpty && !roll.Intersects(systems), $"{at}: ROLL {roll}, SYSTEMS {systems}");
        }
        if (scene == "loadout" && skin == "modern")
        {
            // A button is where it is drawn, also below the line.
            var button = Get<LoadoutV2Layout>("_loadoutV2Layout").Elements.First(e => e.Kind == LoadoutV2Layout.Kind.Back).Bounds;
            Set("_hangarScriptMouse", new Microsoft.Xna.Framework.Input.MouseState((int)(button.X + button.Width / 2), (int)(button.Y + 2 + Get<int>("_pageTop")), 0,
                default, default, default, default, default));
            Frames(2);
            var over = Get<LoadoutV2Input>("_loadoutV2InputState").HoverIn(Get<LoadoutV2Layout>("_loadoutV2Layout"));
            Check(over?.Kind == LoadoutV2Layout.Kind.Back, $"{at}: the mouse at the top of Back finds {over?.Kind}");
            Set("_hangarScriptMouse", null);
        }
        undo();
        line();
        Bare(false);
        Frames(1);
    }
}
