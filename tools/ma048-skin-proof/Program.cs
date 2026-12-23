// MA-048 — a player's own HUD skins in the real game: Game1 in a real window against a loopback server, with a
// skins folder that holds the shipped example, a Classic skin and three bad files, and a saved skin that is gone.
//
//   ma048-skin-proof <output dir> [--sizes 1920x1080,800x480]
//
// Writes one picture per skin and size plus the options screen, and checks what each one shows.
// Run it from the repository root, with a display (Xvfb is enough).
using System.Collections;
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
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Srv = Allegiance.Server.Server;

string output = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith('-')) ?? ".scratch/ma048");
int sizesAt = Array.IndexOf(args, "--sizes");
var sizes = (sizesAt >= 0 ? args[sizesAt + 1] : "1920x1080,800x480")
    .Split(',').Select(s => s.Split('x')).Select(p => new Point(int.Parse(p[0]), int.Parse(p[1]))).ToArray();
Directory.CreateDirectory(output);
string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
string content = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content");
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
// Never the real profile.
string profile = Directory.CreateTempSubdirectory("ma048-").FullName;
string player = Path.Combine(profile, "player.json"), hud = Path.Combine(profile, "hud.json");
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", player);
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", hud);
Environment.SetEnvironmentVariable("ALLEGIANCE_GRAPHICS_SETTINGS", Path.Combine(profile, "graphics.json"));
new IntroPreferences().Save(player);
File.WriteAllText(hud, "{\"Skin\":\"gone\",\"ControlHintSeen\":true}");
string skins = Directory.CreateDirectory(Path.Combine(profile, "skins")).FullName;
string ember = File.ReadAllText("docs/skins/ember.skin.json");
void Skin(string file, string text) => File.WriteAllText(Path.Combine(skins, file), text);
Skin("ember.skin.json", ember);
Skin("frost.skin.json", """
    {"Schema":"hud-skin-1","Id":"frost","Name":"Frost","Version":"1.0.0","Base":"classic","Palette":
    {"Primary":"#FF66FF","Dim":"#B080FF","Hot":"#FFFF00","Plate":"#200030","Keyline":"#FF66FF"}}
    """);
Skin("bad-1.skin.json", "{ \"Schema\": \"hud-skin-1\",\n  oops");
Skin("bad-2.skin.json", ember.Replace("\"ember\"", "\"modern\""));
Skin("bad-3.skin.json", ember.Replace("\"RadarDeclutter\"", "\"SelectionBracket\"").Replace("\"ember\"", "\"box\"").Replace("\"Ember\"", "\"Box\""));
KeyBindingStore.Instance.Map.ResetToDefaults();

using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new Allegiance.Server.GameConfig { Name = "MA048 skins", Map = "m2scatter.igc", Teams = 2,
        CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], GameLengthSeconds = 1800 }]
});
server.Missions[0].Stage = MissionStage.Started;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(20); } });
ticker.Start();
int failures;
try
{
    using var game = new Game1(new Game1.LaunchOptions
    {
        DirectHost = "127.0.0.1", DirectPort = server.BoundPort, PlayerName = "MA048 pilot",
        LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true,
        WindowWidth = sizes[0].X, WindowHeight = sizes[0].Y,
        AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true, LaunchHull = "" }
    });
    game.Content.RootDirectory = content;
    var proof = new SkinScenes(game, output, sizes);
    game.Components.Add(proof);
    game.Run();
    failures = proof.Failures;
}
finally
{
    stop.Cancel();
    ticker.Join();
    Directory.Delete(profile, true);
}
Console.WriteLine(failures == 0 ? "MA048_PASS" : $"MA048_FAIL {failures}");
return failures == 0 ? 0 : 1;

sealed class SkinScenes(Game1 game, string output, Point[] sizes) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IEnumerator? _script;
    private string? _shot;
    public int Failures { get; private set; }

    private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Field(name).GetValue(game)!;
    private object? Call(string name, params object?[] values) => typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, values);
    private HudSkinSwitcher Skins => Get<HudSkinSwitcher>("_hudSkins");

    private void Check(bool good, string what)
    {
        Console.WriteLine($"MA048 {(good ? "ok" : "CHECK_FAILED")} {what}");
        if (!good) Failures++;
    }

    public override void Update(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalSeconds > 170) throw new TimeoutException("the MA048 proof did not finish");
        if (_shot is not null || Get<object>("_state").ToString() != "Flying") return;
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

    private IEnumerator Script()
    {
        while (Get<bool>("_dockedActive") || !Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim").HaveHull) yield return null;
        Call("DismissBriefing");
        SelectStation();
        for (int i = 0; i < 5; i++) yield return null;
        Check(Skins.Active.Definition.Id == HudSkinIds.Modern, "a saved skin that is gone falls back to Modern");
        Check(Get<string>("_hudSkinNotice")?.Contains("'gone' was not found") == true, "and the first flight frames say so");
        _shot = "missing-skin-message";
        yield return null;
        var settings = Get<HudSettings>("_hudSettings");
        Check(settings.Catalog().PlayerSkins.Select(s => s.Name).SequenceEqual(["Ember", "Frost"]), "both good files are offered");
        foreach (string problem in settings.Catalog().Problems) Console.WriteLine("MA048 problem " + problem);
        Check(settings.Catalog().Problems.Count == 4, "three refused files and the missing skin are reported");
        Set("_consolePanes", new ConsolePaneState(false, true, true, TeamConsoleSize.Hidden));
        foreach (string skin in new[] { "classic", "frost", "modern", "ember" })
        {
            Check(Skins.Request(skin), $"{skin} can be chosen");
            foreach (var size in sizes)
            {
                Resize(size);
                Call("DismissBriefing");
                for (int i = 0; i < 40; i++) yield return null;
                Set("_hudSkinNoticeUntil", 0d);
                yield return null;
                Check(Skins.Active.Definition.Id == skin, $"{skin} is active at {size.X}x{size.Y}");
                Check(settings.SelectionBracketOn == (skin == "modern"), $"{skin}: 3-D selection box only in built-in Modern");
                if (skin is "modern" or "ember")
                    Check(Get<ModernHudRenderer>("_modernHudRenderer").DrawnElements.Contains("Target time to intercept"),
                        $"{skin}: time to intercept is shown, as in Modern");
                _shot = $"flight-{skin}-{size.X}x{size.Y}";
                yield return null;
            }
        }
        Set("_graphicsSettingsVisible", true);
        foreach (var size in sizes)
        {
            Resize(size);
            foreach (int row in new[] { 6, 5 })
            {
                Set("_graphicsRow", row);
                for (int i = 0; i < 4; i++) yield return null;
                _shot = $"options-{(row == 6 ? "selected" : "not-selected")}-{size.X}x{size.Y}";
                yield return null;
            }
        }
    }

    private void Set(string name, object? value) => Field(name).SetValue(game, value);

    private void SelectStation()
    {
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            var station = session.World.Stations.Values.First();
            var type = typeof(Game1).GetNestedType("AutopilotTarget", BindingFlags.NonPublic)!;
            var kind = typeof(Game1).GetNestedType("TargetKind", BindingFlags.NonPublic)!;
            Set("_autoTarget", Activator.CreateInstance(type, Enum.Parse(kind, "Station"), station.StationId, station.Name, (short)-1, true, (short)-1));
        }
    }
}

static class HiddenSettings
{
    public static HudSkinCatalog Catalog(this HudSettings settings) => (HudSkinCatalog)typeof(HudSettings)
        .GetProperty("Catalog", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(settings)!;
}
