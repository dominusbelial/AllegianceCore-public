// MA-047 — the "game" mode: the real client and a real server, packs switched through the panel while the match runs.
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.LookPacks;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;

internal static class GameProof
{
    /// <summary>The player's ship stays in front of its station: the server holds it there on every tick.</summary>
    private static void Hold(Allegiance.Server.Server server)
    {
        foreach (var ship in server.Missions[0].Sectors.SelectMany(s => s.Models).OfType<Allegiance.Core.Sim.Ship>())
        {
            if (ship.Sector?.StationRuntimes.FirstOrDefault() is not { } station) continue;
            var away = new SimVec(.35f, .25f, 1).Normalize();
            var facing = new Orientation(); facing.Set(away * -1);
            ship.Position = station.Center + away * (station.Radius * 4); ship.Velocity = SimVec.Zero;
            ship.Orientation.Set(facing.GetForward(), facing.GetUp());
        }
    }

    public static int Run(string work, string output, string sizes)
    {
        Directory.CreateDirectory(output);
        GamePacks.Write(Path.Combine(work, "look-packs"));
        new IntroPreferences().Save(Path.Combine(work, "player.json"));
        File.WriteAllText(Path.Combine(work, "hud.json"), "{\"ControlHintSeen\":true}");
        KeyBindingStore.Instance.Map.ResetToDefaults();
        var windows = sizes.Split(',').Select(s => s.Split('x')).Select(p => new Point(int.Parse(p[0]), int.Parse(p[1]))).ToArray();
        string local = Path.Combine(AppContext.BaseDirectory, "Content");
        // The project copies two content folders; sounds are looked up beside the program, as in the real client.
        foreach (string folder in Directory.GetDirectories(ClientContent.Path))
            if (!Directory.Exists(Path.Combine(local, Path.GetFileName(folder)))) Directory.CreateSymbolicLink(Path.Combine(local, Path.GetFileName(folder)), folder);

        using var server = new Allegiance.Server.Server { SpawnInitialMinersAtBoot = false };
        server.Boot(new Allegiance.Server.ServerConfig
        {
            ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
            Games = [new() { Name = "MA047 packs", Map = "m2scatter.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], GameLengthSeconds = 1800 }],
        });
        server.Missions[0].Stage = MissionStage.Started;
        using var stop = new CancellationTokenSource();
        var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { Hold(server); server.TickSim(); Thread.Sleep(20); } });
        ticker.Start();
        int failures;
        try
        {
            using var game = new Game1(new Game1.LaunchOptions
            {
                DirectHost = "127.0.0.1", DirectPort = server.BoundPort, PlayerName = "Pilot", LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true,
                WindowWidth = windows[0].X, WindowHeight = windows[0].Y,
                AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true, LaunchHull = "" },
            });
            game.Content.RootDirectory = ClientContent.Path;
            var scenes = new PackScenes(game, output, windows);
            game.Components.Add(scenes);
            game.Run();
            failures = scenes.Failures;
        }
        finally { stop.Cancel(); ticker.Join(); }
        Console.WriteLine(failures == 0 ? "MA047_GAME_PASS" : $"MA047_GAME_FAIL {failures}");
        return failures == 0 ? 0 : 1;
    }
}

internal sealed class PackScenes(Game1 game, string output, Point[] sizes) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew(), _frame = Stopwatch.StartNew();
    private IEnumerator? _script;
    private string? _shot;
    private double _worst;
    public int Failures { get; private set; }

    private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Field(name).GetValue(game)!;
    private void Set(string name, object? value) => Field(name).SetValue(game, value);
    private object? Call(string name, params object?[] values)
        => (typeof(Game1).GetMethods(Hidden).FirstOrDefault(m => m.Name == name && m.GetParameters().Length == values.Length) ?? throw new MissingMethodException(name)).Invoke(game, values);
    private LookPackList Packs => Get<LookPackList>("_lookPacks");
    private LookPackArt Art => Get<LookPackArt>("_lookPackArt");

    private void Check(bool good, string what)
    {
        Console.WriteLine($"MA047 {(good ? "ok" : "CHECK_FAILED")} {what}");
        if (!good) Failures++;
    }

    public override void Update(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalSeconds > 240) throw new TimeoutException("the MA047 proof did not finish");
        if (_shot is not null || Get<object>("_state").ToString() != "Flying") return;
        _worst = Math.Max(_worst, _frame.Elapsed.TotalMilliseconds);
        _frame.Restart();
        _script ??= Script();
        if (!_script.MoveNext()) game.Exit();
    }

    public override void Draw(GameTime gameTime)
    {
        if (_shot is not { } name) return;
        _shot = null;
        // The panel is drawn after the components, in EndDraw: draw it now to have it in the picture.
        if (Get<bool>("_graphicsSettingsVisible")) Call("DrawGpuBudgetOverlay");
        var pp = GraphicsDevice.PresentationParameters;
        var pixels = new Color[pp.BackBufferWidth * pp.BackBufferHeight];
        GraphicsDevice.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        using var picture = new Texture2D(GraphicsDevice, pp.BackBufferWidth, pp.BackBufferHeight);
        picture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, name + ".jpg"));
        picture.SaveAsJpeg(file, picture.Width, picture.Height);
    }

    private void Resize(Point size)
    {
        var graphics = Get<GraphicsDeviceManager>("_graphics");
        graphics.PreferredBackBufferWidth = size.X;
        graphics.PreferredBackBufferHeight = size.Y;
        graphics.ApplyChanges();
    }

    /// <summary>One press of the right arrow on a pack's row, as a player does it.</summary>
    private void Press(string pack)
    {
        int row = Enumerable.Range(0, Packs.Count).First(i => Packs.Row(i).Label.EndsWith(pack));
        bool open = Get<bool>("_graphicsSettingsVisible");
        Set("_graphicsSettingsVisible", true);
        Set("_graphicsRow", (int)typeof(Game1).GetProperty("LookPackFirstRow", Hidden)!.GetValue(game)! + row);
        Set("_graphicsPrevious", new KeyboardState());
        Call("UpdateGraphicsSettings", new KeyboardState(Keys.Right));
        Set("_graphicsPrevious", new KeyboardState());
        Set("_graphicsSettingsVisible", open);
    }

    private IEnumerator Frames(int count) { for (int i = 0; i < count; i++) yield return null; }

    private IEnumerator Picture(string name)
    {
        SetScene();
        yield return null; yield return null;
        _shot = name;
        yield return null;
    }

    /// <summary>Until the choice is on screen.</summary>
    private IEnumerator Settle()
    {
        for (int i = 0, quiet = 0; i < 3000 && quiet < 15; i++)
        {
            bool busy = Enumerable.Range(0, Packs.Count).Any(p => Packs.Row(p).Note.StartsWith("Checking")) || Art.Loading > 0;
            quiet = busy ? 0 : quiet + 1;
            yield return null;
        }
    }

    private IEnumerator Script()
    {
        while (Get<bool>("_dockedActive") || !Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim").HaveHull) yield return null;
        Call("DismissBriefing");
        Set("_throttle", 0f);
        for (var wait = Frames(60); wait.MoveNext();) yield return null;
        Check(Packs.Count == 5 && Packs.Active is null, "five packs found, none on");
        foreach (string hud in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
        {
            Check(Get<HudSkinSwitcher>("_hudSkins").Request(hud), hud);
            foreach (var size in sizes)
            {
                string tail = $"{hud}-{size.X}x{size.Y}";
                Resize(size);
                for (var wait = Frames(40); wait.MoveNext();) yield return null;
                Set("_hudSkinNoticeUntil", 0d);
                for (var wait = Picture($"1-none-{tail}"); wait.MoveNext();) yield return null;
                SetScene();
                _worst = 0;
                for (var wait = Frames(60); wait.MoveNext();) yield return null;
                double usual = _worst;
                _worst = 0;
                Press("Blue spikes");
                for (var wait = Settle(); wait.MoveNext();) yield return null;
                Check(Art.Ready >= 2 && Get<Allegiance.ClientCore.MonoGame.Audio.SoundManager>("_sound").PackSoundStems.Count == 2, $"{tail}: Blue is on, {Art.Ready} models and textures; longest frame while switching {_worst:F0} ms, {usual:F0} ms in 60 frames before");
                for (var wait = Picture($"2-blue-{tail}"); wait.MoveNext();) yield return null;
                Press("Orange stations");
                for (var wait = Settle(); wait.MoveNext();) yield return null;
                for (var wait = Picture($"3-blue-and-orange-{tail}"); wait.MoveNext();) yield return null;
                if (IntroPreferences.Load().LookPacks is not ["blue-spikes", "orange-stations"]) Check(false, "both are saved in order");
                // The panel, with the match behind it: the overlap, then a refused pack.
                Set("_graphicsSettingsVisible", true);
                int first = (int)typeof(Game1).GetProperty("LookPackFirstRow", Hidden)!.GetValue(game)!;
                foreach (var (name, row) in new[] { ("overlap", 0), ("refused", 4) })
                {
                    for (var wait = Settle(); wait.MoveNext();) yield return null;
                    Set("_graphicsRow", first + row);
                    yield return null; yield return null;
                    for (var wait = Picture($"4-panel-{name}-{tail}"); wait.MoveNext();) yield return null;
                }
                Set("_graphicsSettingsVisible", false);
                Press("Orange stations"); Press("Blue spikes"); Press("Green paint");
                for (var wait = Settle(); wait.MoveNext();) yield return null;
                for (var wait = Picture($"5-green-paint-{tail}"); wait.MoveNext();) yield return null;
                Press("Green paint");
                for (var wait = Frames(3); wait.MoveNext();) yield return null;
                Check(Packs.Active is null && Art.Ready == 0 && Art.GraphicsBytes == 0 && Get<HdMaterialRenderer>("_hdMaterials").LookPacks is null, $"{tail}: all off within three frames, memory free");
                Check(IntroPreferences.Load().LookPacks is null, $"{tail}: nothing is saved");
                for (var wait = Picture($"6-off-again-{tail}"); wait.MoveNext();) yield return null;
            }
        }
        for (int i = 0; i < Packs.Count; i++) Console.WriteLine($"MA047 row {Packs.Row(i).Label} | {Packs.Row(i).Note}");
    }

    /// <summary>Six ships in front of the camera, and the home station as target and in the picture.</summary>
    private void SetScene()
    {
        var session = Get<ConnectionSession>("_session");
        var (view, _, eye) = Get<(Matrix, Matrix, Vector3)>("_frameCamera");
        Vector3 forward = new(-view.M13, -view.M23, -view.M33), up = new(view.M12, view.M22, view.M32), right = new(view.M11, view.M21, view.M31);
        lock (session.Gate)
        {
            var world = session.World;
            var launch = typeof(ClientWorld).GetMethod("ApplyLocalTrainingLaunch", Hidden)!;
            var hulls = world.MissionCore!.HullTypes.Values.Where(h => h.ModelName?.Trim().StartsWith("fig", StringComparison.OrdinalIgnoreCase) == true || h.ModelName?.Trim().StartsWith("bom", StringComparison.OrdinalIgnoreCase) == true)
                .DistinctBy(h => h.ModelName).OrderBy(h => h.HullId).Take(6).ToArray();
            var station = world.Stations.Values.First();
            for (int i = 0; i < hulls.Length; i++)
            {
                short id = (short)(900 + i);
                var place = eye + forward * 130 + right * ((i % 3 - 1) * 45) + up * (i / 3 * 56 - 26);
                world.Apply(new ExportShip { ShipId = id, SideId = (short)(i % 2), HullId = hulls[i].HullId, CharacterName = "Ship " + (i + 1) });
                var facing = new Orientation(); facing.Set(new SimVec(.62f, -.2f, .74f));
                launch.Invoke(world, [station.ClusterId, ServerShipUpdate.FromValues(id, 0, default, 0, new SimVec(place.X, place.Y, place.Z), facing, SimVec.Zero, [0, 0, 0], 1, 1, 1, 1, 1, 0, 0)]);
            }
            var type = typeof(Game1).GetNestedType("AutopilotTarget", BindingFlags.NonPublic)!;
            var kind = typeof(Game1).GetNestedType("TargetKind", BindingFlags.NonPublic)!;
            Set("_autoTarget", Activator.CreateInstance(type, Enum.Parse(kind, "Station"), station.StationId, station.Name, (short)-1, true, (short)-1));
        }
    }
}
