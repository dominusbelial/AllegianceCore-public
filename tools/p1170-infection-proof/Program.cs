// P1170 — the infection gauge in the real game: Game1 in a real window against a loopback zombie server.
// The hits are real hull damage from a stock gun named as the infecting part, so every reading comes over the
// wire. Only the last step is faked: a JOIN_SIDE put in where the server's would arrive, because the
// conversion itself is P1168.
//
//   p1170-infection-proof <output dir> [--sizes 1920x1080,800x480] [--returning infected|converted | --cure]
//
// --returning (P1168b): the pilot was infected or converted, quit, and now starts the game again.
//
// --cure (P1189): a real conversion, the cure gauge, the way home, and the two Lances' beams side by side; see Cure.cs.
// It needs the crystal core: tools/build-crystal-core.sh --overlay, then ALLEGIANCE_ARTWORK_PATH=<that folder>.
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
bool cure = args.Contains("--cure");
string coreFile = cure ? "PCrys001.igc" : "PCore001.igc";
var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, coreFile)));
short gun = cure ? (short)1010 : core.PartTypes.Values.OrderBy(p => p.PartId).First(p => p.Type is DataPartTypeIGC.Weapon).PartId;
using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = art, StaticCore = coreFile, Port = 0,
    Games = [new Allegiance.Server.GameConfig { Name = "P1170 infection", Map = "m2scatter.igc", Teams = 2,
        CivIds = cure ? [1, 150] : [1, 3], SideNames = ["Humans", "Hive"], GameLengthSeconds = 1800, MaxTeamImbalance = 0x7fff,
        ZombieMode = new() { Enabled = true, InfectingPartIds = [gun], FadeDelaySeconds = 60 } }]
});
server.Missions[0].Stage = MissionStage.Started;
int returningAt = Array.IndexOf(args, "--returning");
string? returning = returningAt >= 0 ? args[returningAt + 1] : null;
var others = cure ? CureScenes.EnterOthers(server, core) : [];
if (returning is not null) FirstVisit(server, core, gun, returning == "converted" ? 0.6f : 0.35f);
using var stop = new CancellationTokenSource();
var onServer = new ConcurrentQueue<Action>();
var ticker = new Thread(() =>
{
    var clock = Stopwatch.StartNew();
    for (long tick = 1; !stop.IsCancellationRequested; tick++)
    {
        while (onServer.TryDequeue(out var act)) act();
        CureScenes.EveryTick?.Invoke();
        server.TickSim();
        // Beams need real speed; everything else only has to move on.
        Thread.Sleep(cure ? (int)Math.Max(0, tick * 50 - clock.ElapsedMilliseconds) : 20);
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
    var proof = new InfectionScenes(game, plan, server, onServer, gun, output, sizes, returning, cure);
    game.Components.Add(proof);
    game.Run();
    failures = proof.Failures + (proof.Finished ? 0 : 1);
}
finally
{
    stop.Cancel();
    ticker.Join();
    foreach (var other in others) other.Dispose();
    Directory.Delete(profile, true);
}
Console.WriteLine(failures == 0 ? "P1170_PASS" : $"P1170_FAIL {failures}");
return failures == 0 ? 0 : 1;

// The same pilot name on an earlier connection: seated, hit in flight, and gone. One pilot stays on each side, or it would end the match.
static void FirstVisit(Srv server, StaticCore core, short gun, float share)
{
    Ship? Pilot(string name) => server.Missions[0].Sectors.SelectMany(s => s.Models.OfType<Ship>()).FirstOrDefault(s => s.Name == name);
    ConnectionSession Enter(string name, short side)
    {
        var client = new ConnectionSession();
        client.World.MissionCoreResolver = _ => core;
        client.Connect(server.BoundPort, name);
        client.SendLogonRequest(new LogonRequest { CharacterName = name, FedsrvVer = LogonRequest.MsgVer, CrcFileList = -1,
            DwCookie = uint.MaxValue, SteamAuthTicket = new byte[16] });
        Wait(() => client.Ack is not null);
        client.SendPositionReq(side);
        Wait(() => client.World.MyShipId is not null && Pilot(name) is not null);
        return client;
    }
    void Wait(Func<bool> done)
    {
        for (int i = 0; i < 5000 && !done(); i++) { server.TickSim(); Thread.Sleep(1); }
        if (!done()) throw new TimeoutException("the first visit did not finish");
    }
    _ = Enter("Mate", 0);
    _ = Enter("Hive one", 1);
    using (var first = Enter("P1170 pilot", 0))
    {
        var ship = Pilot("P1170 pilot")!;
        ship.ChangeHull(core.HullTypes.Values.OrderBy(h => h.HullId).First(h => h.HasCapability(DataHullTypeIGC.HabmFighter)
            && !h.HasCapability(DataHullTypeIGC.HabmLifepod) && !h.HasCapability(DataHullTypeIGC.HabmMiner)
            && !h.HasCapability(DataHullTypeIGC.HabmBuilder) && h is { DefenseType: 1, HitPoints: >= 200 }));
        ship.StationId = null;
        ship.SetFraction(1f);
        for (int i = 0; i < 3; i++) server.TickSim();
        var attacker = new Ship(31000, ship.HullType, default, default, Orientation.Identity) { SideId = 1 };
        float probe = core.Constants.DamageConstants[1][ship.HullType.DefenseType];
        ship.SetShieldFraction(0f);
        ship.PendingHit = new(HitKind.Gun, null, 1, server.SimNow, gun);
        ship.ReceiveDamage(1, share * ship.EffectiveMaxHitPoints() / probe / attacker.ExperienceMultiplier,
            server.SimNow, ship.Position, ship.Position, attacker);
        for (int i = 0; i < 3; i++) server.TickSim();
    }
    Wait(() => Pilot("P1170 pilot") is null);
}

sealed partial class InfectionScenes(Game1 game, AutoProofPlan plan, Srv server, ConcurrentQueue<Action> onServer, short gun,
    string output, Point[] sizes, string? returning, bool cure) : DrawableGameComponent(game)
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
        .Where(t => t.StartsWith("Infect", StringComparison.Ordinal) || t.StartsWith("Cure", StringComparison.Ordinal));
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
        if (_watch.Elapsed.TotalSeconds > (cure ? 420 : 170)) throw new TimeoutException("the P1170 proof did not finish");
        if (_shot is not null || !_drawn || returning != "converted" && Get<object>("_state").ToString() != "Flying") return;
        _drawn = false;      // one step for every frame that was really drawn
        _script ??= cure ? CureScript() : returning switch { "infected" => ReturnInfected(), "converted" => ReturnConverted(), _ => Script() };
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
        .First(s => s.Name == "P1170 pilot");

    /// <summary>One gun hit by a hive ship that takes this share of the hull; twice that goes on the meter.</summary>
    private void Hit(float share) => Hit(share, gun, 1);
    private void Hit(float share, short part, short attackerSide) => onServer.Enqueue(() =>
    {
        var victim = Mine();
        var attacker = new Ship(31000, victim.HullType, default, default, Orientation.Identity) { SideId = attackerSide };
        float probe = server.Missions[0].Core.Constants.DamageConstants[1][victim.HullType.DefenseType];
        victim.SetShieldFraction(0f);
        victim.PendingHit = new(HitKind.Gun, null, 1, server.SimNow, part);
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

    /// <summary>P1168b: flying again, still infected; the dock does not help.</summary>
    private IEnumerator ReturnInfected()
    {
        Call("DismissBriefing");
        while (!Get<bool>("_dockedActive") || !Get<bool>("_nativeHangarScreen")) yield return null;
        Check(Percent == 0, "in the hangar: no reading");
        foreach (var step in Launch()) yield return step;
        foreach (var step in Until(() => Percent is 69 or 70 && World(w => w.Infection.Carried), "still infected after quitting")) yield return step;
        yield return null;
        foreach (var step in Pictures("returned", true)) yield return step;
        onServer.Enqueue(Dock);
        foreach (var step in Until(() => Get<bool>("_nativeHangarScreen"), "docked")) yield return step;
        for (int i = 0; i < 30; i++) yield return null;
        Check(Notice is null && Percent == 0, "docking does not say cured");
        foreach (var step in Launch()) yield return step;
        foreach (var step in Until(() => Percent is 69 or 70, "and it is still there after the dock")) yield return step;
    }

    /// <summary>P1168b: a converted pilot asks for the human side, is refused, and gets the hive.</summary>
    private IEnumerator ReturnConverted()
    {
        IEnumerable Shots(string state)
        {
            foreach (var size in sizes)
            {
                Resize(size);
                for (int i = 0; i < 10; i++) yield return null;
                _shot = $"{state}-{size.X}x{size.Y}";
                yield return null;
            }
        }
        foreach (var step in Until(() => World(w => w.MyPositionRequestResult?.Reason) == DelPositionReqReason.NoDefections,
            "the human side refuses them", 60)) yield return step;
        foreach (var step in Shots("converted-refused")) yield return step;
        plan.AutoSide = 1;
        Field("_autoSideDone").SetValue(game, false);
        foreach (var step in Until(() => World(w => w.MySideId) == 1 && Get<bool>("_nativeHangarScreen"), "the hive takes them", 60)) yield return step;
        Call("DismissBriefing");
        foreach (var step in Shots("converted-in-hive")) yield return step;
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
        var home = ship.Mission!.Sectors.SelectMany(s => s.Stations).First(s => s.SideId == ship.SideId);
        ship.Mission.Site.DockWithStationEvent(ship, new DockStation(home));
    }
}
