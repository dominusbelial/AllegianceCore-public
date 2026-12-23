// P1170 — the infection gauge in the real game: Game1 in a real window against a loopback zombie server.
// The hits are real hull damage from a stock gun named as the infecting part, so every reading comes over the
// wire. Only the last step is faked: a JOIN_SIDE put in where the server's would arrive, because the
// conversion itself is P1168.
//
//   p1170-infection-proof <output dir> [--sizes 1920x1080,800x480]
//
// Writes one picture per state, style and size, and checks what each one shows.
// Run it from the repository root, with a display (Xvfb is enough).
using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Srv = Allegiance.Server.Server;

string output = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith('-')) ?? ".scratch/p1170");
int sizesAt = Array.IndexOf(args, "--sizes");
var sizes = (sizesAt >= 0 ? args[sizesAt + 1] : "1920x1080,800x480")
    .Split(',').Select(s => s.Split('x')).Select(p => new Point(int.Parse(p[0]), int.Parse(p[1]))).ToArray();
Directory.CreateDirectory(output);
string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
string content = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content");
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
// Never the real profile.
string profile = Directory.CreateTempSubdirectory("p1170-").FullName;
string player = Path.Combine(profile, "player.json"), hud = Path.Combine(profile, "hud.json");
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", player);
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", hud);
new HudSettings { Skin = HudSkinIds.Classic, ControlHintSeen = true }.Save(hud);
new IntroPreferences().Save(player);
KeyBindingStore.Instance.Map.ResetToDefaults();

string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
short gun = core.PartTypes.Values.OrderBy(p => p.PartId).First(p => p.Type is DataPartTypeIGC.Weapon).PartId;
using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = art, StaticCore = "PCore001.igc", Port = 0,
    Games = [new Allegiance.Server.GameConfig { Name = "P1170 infection", Map = "m2scatter.igc", Teams = 2,
        CivIds = [1, 3], SideNames = ["Humans", "Hive"], GameLengthSeconds = 1800,
        ZombieMode = new() { Enabled = true, InfectingPartIds = [gun], FadeDelaySeconds = 60 } }]
});
server.Missions[0].Stage = MissionStage.Started;
using var stop = new CancellationTokenSource();
var onServer = new ConcurrentQueue<Action>();
var ticker = new Thread(() =>
{
    while (!stop.IsCancellationRequested)
    {
        while (onServer.TryDequeue(out var act)) act();
        server.TickSim();
        Thread.Sleep(20);
    }
});
ticker.Start();
int failures;
try
{
    var plan = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = false, LaunchHull = "" };
    using var game = new Game1(new Game1.LaunchOptions
    {
        DirectHost = "127.0.0.1", DirectPort = server.BoundPort, PlayerName = "P1170 pilot",
        LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true,
        WindowWidth = sizes[0].X, WindowHeight = sizes[0].Y, AutoProof = plan
    });
    game.Content.RootDirectory = content;
    var proof = new InfectionScenes(game, plan, server, onServer, gun, output, sizes);
    game.Components.Add(proof);
    game.Run();
    failures = proof.Failures + (proof.Finished ? 0 : 1);
}
finally
{
    stop.Cancel();
    ticker.Join();
    Directory.Delete(profile, true);
}
Console.WriteLine(failures == 0 ? "P1170_PASS" : $"P1170_FAIL {failures}");
return failures == 0 ? 0 : 1;

sealed class InfectionScenes(Game1 game, AutoProofPlan plan, Srv server, ConcurrentQueue<Action> onServer, short gun,
    string output, Point[] sizes) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IEnumerator? _script;
    private string? _shot;
    private bool _drawn;
    public int Failures { get; private set; }
    public bool Finished { get; private set; }

    private T Get<T>(string name) => (T)(typeof(Game1).GetProperty(name, Hidden) is { } property
        ? property.GetValue(game) : Field(name).GetValue(game))!;
    private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private object? Call(string name, params object?[] values) => typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, values);
    private Rectangle Gauge => Get<HudRenderer>(Get<HudSettings>("_hudSettings").Style == HudStyle.Modern
        ? "_modernHudRenderer" : "_hudRenderer").InfectionBox;
    private IEnumerable<string> Tips => Get<List<(string Text, double SetAt)>>("_criticalTips").Select(t => t.Text)
        .Where(t => t.StartsWith("Infect", StringComparison.Ordinal));
    private string? Notice => (string?)Field("_infectionNotice").GetValue(game);

    private T World<T>(Func<Allegiance.ClientCore.State.ClientWorld, T> read)
    {
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate) return read(session.World);
    }
    private int Percent => World(w => (int)w.Infection.Percent);

    private void Check(bool good, string what)
    {
        Console.WriteLine($"P1170 {(good ? "ok" : "CHECK_FAILED")} {what}");
        if (!good) Failures++;
    }

    public override void Update(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalSeconds > 170) throw new TimeoutException("the P1170 proof did not finish");
        if (_shot is not null || !_drawn || Get<object>("_state").ToString() != "Flying") return;
        _drawn = false;      // one step for every frame that was really drawn
        _script ??= Script();
        if (_script.MoveNext()) return;
        Finished = true;
        game.Exit();
    }

    public override void Draw(GameTime gameTime)
    {
        _drawn = true;
        if (_shot is not { } name) return;
        _shot = null;
        var pp = GraphicsDevice.PresentationParameters;
        var pixels = new Color[pp.BackBufferWidth * pp.BackBufferHeight];
        GraphicsDevice.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        using var picture = new Texture2D(GraphicsDevice, pp.BackBufferWidth, pp.BackBufferHeight);
        picture.SetData(pixels);
        using var file = File.Create(Path.Combine(output, name + ".png"));
        picture.SaveAsPng(file, picture.Width, picture.Height);
    }

    private void Resize(Point size)
    {
        var graphics = Get<GraphicsDeviceManager>("_graphics");
        graphics.PreferredBackBufferWidth = size.X;
        graphics.PreferredBackBufferHeight = size.Y;
        graphics.ApplyChanges();
    }

    private void Style(string skin)
    {
        object skins = Field("_hudSkins").GetValue(game)!;
        skins.GetType().GetMethod("Request", [typeof(string)])!.Invoke(skins, [skin]);
        Get<HudSettings>("_hudSettings").Skin = skin;
    }

    private Ship Mine() => server.Missions[0].Sectors.SelectMany(s => s.Models.OfType<Ship>())
        .First(s => s.SideId == 0 && s.PilotType == Ship.PilotTypePlayer);

    /// <summary>One gun hit by a hive ship that takes this share of the hull; twice that goes on the meter.</summary>
    private void Hit(float share) => onServer.Enqueue(() =>
    {
        var victim = Mine();
        var attacker = new Ship(31000, victim.HullType, default, default, Orientation.Identity) { SideId = 1 };
        float probe = server.Missions[0].Core.Constants.DamageConstants[1][victim.HullType.DefenseType];
        victim.SetShieldFraction(0f);
        victim.PendingHit = new(HitKind.Gun, null, 1, server.SimNow, gun);
        victim.ReceiveDamage(1, share * victim.EffectiveMaxHitPoints() / probe / attacker.ExperienceMultiplier,
            server.SimNow, victim.Position, victim.Position, attacker);
    });

    private IEnumerable Until(Func<bool> done, string what, double seconds = 20)
    {
        var clock = Stopwatch.StartNew();
        while (!done() && clock.Elapsed.TotalSeconds < seconds) yield return null;
        Check(done(), what);
    }

    private IEnumerable Launch()
    {
        Field("_autoLaunchApplied").SetValue(game, false);
        plan.AutoLaunchRequested = true;
        foreach (var step in Until(() => !Get<bool>("_dockedActive")
            && Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim").HaveHull, "launched", 15)) yield return step;
        plan.AutoLaunchRequested = false;
        for (int i = 0; i < 60; i++) yield return null;
        Call("DismissBriefing");
    }

    private IEnumerable Pictures(string state, bool shown)
    {
        foreach (string style in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
        {
            Style(style);
            foreach (var size in sizes)
            {
                Resize(size);
                for (int i = 0; i < 8; i++) yield return null;
                Check(Gauge.IsEmpty != shown, $"{state} {style} {size.X}x{size.Y}: {Percent} %, gauge at {Gauge}");
                _shot = $"{state}-{style}-{size.X}x{size.Y}";
                yield return null;
            }
        }
    }

    private IEnumerator Script()
    {
        Call("DismissBriefing");
        while (!Get<bool>("_dockedActive") || !Get<bool>("_nativeHangarScreen")) yield return null;
        foreach (var step in Launch()) yield return step;
        foreach (var step in Pictures("clean", false)) yield return step;
        Hit(0.15f);
        foreach (var step in Until(() => Percent is > 20 and < 50, "a first hit reads below half")) yield return step;
        foreach (var step in Pictures("rising", true)) yield return step;
        Hit(0.14f);
        foreach (var step in Until(() => Percent is >= 50 and < 80, "a second hit reads past half")) yield return step;
        foreach (var step in Pictures("holding", true)) yield return step;
        Hit(0.14f);
        foreach (var step in Until(() => Percent is >= 80 and < 100, "a third hit reads critical")) yield return step;
        yield return null;
        Check(string.Join('|', Tips) == Allegiance.ClientCore.State.InfectionState.CriticalWarning, $"one warning line: {string.Join('|', Tips)}");
        foreach (var step in Pictures("critical", true)) yield return step;

        // The cure: the server's own dock.
        onServer.Enqueue(Dock);
        foreach (var step in Until(() => Notice == Allegiance.ClientCore.State.InfectionState.CuredNotice, "docking says cured")) yield return step;
        foreach (var step in Until(() => Get<bool>("_nativeHangarScreen"), "in the hangar")) yield return step;
        foreach (var step in Banner("cured")) yield return step;
        foreach (var step in Launch()) yield return step;
        foreach (var step in Pictures("after-cure", false)) yield return step;

        // Conversion, faked: the full meter, then the side change P1168 will send.
        Hit(0.6f);
        foreach (var step in Until(() => Percent == 100, "the meter is full")) yield return step;
        short me = World(w => w.MyShipId!.Value);
        World(w => { w.Apply(new JoinSide { ShipId = me, SideId = 1 }); return 0; });
        foreach (var step in Until(() => Notice == Allegiance.ClientCore.State.InfectionState.HiveNotice, "the hive line shows")) yield return step;
        foreach (var step in Banner("hive")) yield return step;
        Check(Gauge.IsEmpty, "after the side change: no gauge");
        foreach (var step in Until(() => Notice is null, "the hive line leaves", 12)) yield return step;
        for (int i = 0; i < 120; i++) { if (Notice is not null) break; yield return null; }
        Check(Notice is null, "and does not come back");
        World(w => { w.Apply(new JoinSide { ShipId = me, SideId = 0 }); return 0; });
        onServer.Enqueue(Dock);
        foreach (var step in Until(() => Get<bool>("_nativeHangarScreen"), "home again")) yield return step;
        foreach (var step in Launch()) yield return step;

        // Death: the hit that kills also ends the infection.
        Hit(0.3f);
        foreach (var step in Until(() => Percent > 0, "infected again")) yield return step;
        Hit(5f);
        foreach (var step in Until(() => Percent == 0, "death ends it")) yield return step;
        for (int i = 0; i < 30; i++) yield return null;
        Check(Gauge.IsEmpty && Notice is null, "after death: no gauge, no banner");
        _shot = $"after-death-{sizes[^1].X}x{sizes[^1].Y}";
        yield return null;
    }

    private IEnumerable Banner(string state)
    {
        foreach (var size in sizes)
        {
            Resize(size);
            for (int i = 0; i < 6; i++) yield return null;
            Check(Notice is not null, $"{state} banner {size.X}x{size.Y}: {Notice}");
            _shot = $"{state}-banner-{size.X}x{size.Y}";
            yield return null;
        }
    }

    private void Dock()
    {
        var ship = Mine();
        var home = ship.Mission!.Sectors.SelectMany(s => s.Stations).First(s => s.SideId == 0);
        ship.Mission.Site.DockWithStationEvent(ship, new DockStation(home));
    }
}
