// MA-016 — voice captions in the real game: Game1 in a real window against a
// loopback server, with the shipped recordings played by the real sound manager.
// Chat lines go in where the server's do (ClientWorld.ReceiveChat).
//
//   ma016-caption-proof <output dir> [--sizes 1920x1080,800x480]
//
// Writes one picture per scene, style and size, and checks what each one shows.
// Run it from the repository root, with a display (Xvfb is enough).
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Audio;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Srv = Allegiance.Server.Server;

string output = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith('-')) ?? ".scratch/ma016");
int sizesAt = Array.IndexOf(args, "--sizes");
var sizes = (sizesAt >= 0 ? args[sizesAt + 1] : "1920x1080,800x480")
    .Split(',').Select(s => s.Split('x')).Select(p => new Point(int.Parse(p[0]), int.Parse(p[1]))).ToArray();
Directory.CreateDirectory(output);
string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
string content = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content");
string localContent = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(localContent)) Directory.CreateSymbolicLink(localContent, content);
// Never the real profile.
string profile = Directory.CreateTempSubdirectory("ma016-").FullName;
string player = Path.Combine(profile, "player.json"), hud = Path.Combine(profile, "hud.json");
Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", player);
Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", hud);
new HudSettings { Skin = HudSkinIds.Classic, ControlHintSeen = true }.Save(hud);
new IntroPreferences { VoiceCaptions = true, FilterChatsToAll = true }.Save(player);
KeyBindingStore.Instance.Map.ResetToDefaults();

using var server = new Srv { SpawnInitialMinersAtBoot = false };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0,
    Games = [new Allegiance.Server.GameConfig { Name = "MA016 captions", Map = "m2scatter.igc", Teams = 2,
        CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], GameLengthSeconds = 1800 }]
});
server.Missions[0].Stage = MissionStage.Started;
using var stop = new CancellationTokenSource();
var ticker = new Thread(() => { while (!stop.IsCancellationRequested) { server.TickSim(); Thread.Sleep(20); } });
ticker.Start();
int failures;
try
{
    var plan = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = false, LaunchHull = "" };
    using var game = new Game1(new Game1.LaunchOptions
    {
        DirectHost = "127.0.0.1", DirectPort = server.BoundPort, PlayerName = "MA016 pilot",
        LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true,
        WindowWidth = sizes[0].X, WindowHeight = sizes[0].Y, AutoProof = plan
    });
    game.Content.RootDirectory = content;
    var proof = new CaptionScenes(game, plan, output, sizes);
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
Console.WriteLine(failures == 0 ? "MA016_PASS" : $"MA016_FAIL {failures}");
return failures == 0 ? 0 : 1;

sealed class CaptionScenes(Game1 game, AutoProofPlan plan, string output, Point[] sizes) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const short Wingmate = 900;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IEnumerator? _script;
    private string? _shot;
    public int Failures { get; private set; }

    private T Get<T>(string name) => (T)(typeof(Game1).GetProperty(name, Hidden) is { } property
        ? property.GetValue(game) : Field(name).GetValue(game))!;
    private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private object? Call(string name, params object?[] values) => typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, values);
    private VoiceCaptions Captions => Get<VoiceCaptions>("_voiceCaptions");

    private void Check(bool good, string what)
    {
        Console.WriteLine($"MA016 {(good ? "ok" : "CHECK_FAILED")} {what}");
        if (!good) Failures++;
    }

    public override void Update(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalSeconds > 170) throw new TimeoutException("the MA016 proof did not finish");
        if (_shot is not null || Get<object>("_state").ToString() != "Flying") return;
        _script ??= Script();
        if (!_script.MoveNext()) game.Exit();
    }

    public override void Draw(GameTime gameTime)
    {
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

    // A teammate's quick chat, as the server relays it.
    private void Say(string stem, ChatTarget to)
    {
        var session = Get<ConnectionSession>("_session");
        short index = NativeVoiceCatalog.SonicChats.First(s => s.Value.Cue.Stem == stem).Key;
        lock (session.Gate)
        {
            var world = session.World;
            if (!world.Ships.ContainsKey(Wingmate))
                world.Apply(new ExportShip { ShipId = Wingmate, SideId = world.MySideId ?? 0, CharacterName = "Longflight" });
            world.ReceiveChat(new ChatMessage { SidSender = Wingmate, ChatTarget = (int)to, VoiceOver = index, CommandID = -1, MessageIsAbsent = true });
        }
    }

    private IEnumerable Quiet()
    {
        var clock = Stopwatch.StartNew();
        while (Captions.Busy && clock.Elapsed.TotalSeconds < 15) yield return null;
        Check(!Captions.Busy, "captions leave by themselves");
    }

    private IEnumerable Shown(int count, string what)
    {
        var clock = Stopwatch.StartNew();
        while (Captions.Visible.Count < count && clock.Elapsed.TotalSeconds < 6) yield return null;
        yield return null;
        yield return null;
        Check(Captions.Visible.Count == count, $"{what}: {string.Join(" | ", Captions.Visible.Select(c => $"{c.Speaker ?? "-"}: {c.Text}"))}");
        int placed = (Get<HudRenderer>(Get<HudSettings>("_hudSettings").Style == HudStyle.Modern ? "_modernHudRenderer" : "_hudRenderer")).CaptionBoxes.Count();
        Check(placed == count, $"{what}: {placed} drawn");
    }

    private IEnumerator Script()
    {
        Call("DismissBriefing");
        while (!Get<bool>("_dockedActive") || !Get<bool>("_nativeHangarScreen")) yield return null;
        foreach (var size in sizes)
        {
            Resize(size);
            for (int i = 0; i < 5; i++) yield return null;
            Say("vo_player_needhelp", ChatTarget.Team);
            foreach (var step in Shown(1, $"hangar {size}")) yield return step;
            _shot = $"hangar-{size.X}x{size.Y}";
            yield return null;
            foreach (var step in Quiet()) yield return step;
        }
        plan.AutoLaunchRequested = true;
        while (Get<bool>("_dockedActive") || !Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim").HaveHull) yield return null;
        SelectStation();
        for (int i = 0; i < 60; i++) yield return null;
        foreach (string style in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
        {
            var settings = Get<HudSettings>("_hudSettings");
            object skins = Field("_hudSkins").GetValue(game)!;
            skins.GetType().GetMethod("Request", [typeof(string)])!.Invoke(skins, [style]);
            settings.Skin = style;
            foreach (var size in sizes)
            {
                Resize(size);
                Call("DismissBriefing");
                for (int i = 0; i < 6; i++) yield return null;
                string at = $"{style} {size.X}x{size.Y}";
                // Shown in the chat list: no caption.
                Say("vo_player_affirmative", ChatTarget.Team);
                for (int i = 0; i < 12; i++) yield return null;
                Check(Captions.Visible.Count == 0, $"{at}: a line the chat list shows gets no caption");
                foreach (var step in Quiet()) yield return step;
                while (Speaking) yield return null;
                // "Filter Chats Sent To All" hides the text but not the voice.
                Say("vo_player_baseunderattack", ChatTarget.Everyone);
                foreach (var step in Shown(1, at)) yield return step;
                _shot = $"flight-{style}-{size.X}x{size.Y}";
                yield return null;
                foreach (var step in Quiet()) yield return step;
            }
        }
        // Off again: nothing listens, nothing shows.
        Call("ToggleOptionsVoiceCaptions");
        Check(!IntroPreferences.Load().VoiceCaptions, "the switch is saved");
        Say("vo_player_needhelp", ChatTarget.Everyone);
        for (int i = 0; i < 20; i++) yield return null;
        Check(!Captions.Busy && Get<SoundManager>("_sound").LineListener is null, "off shows nothing");
    }

    private bool Speaking => ((ICollection)typeof(SoundManager).GetField("_serializedActive", Hidden)!
        .GetValue(Get<SoundManager>("_sound"))!).Count > 0;

    private void SelectStation()
    {
        var session = Get<ConnectionSession>("_session");
        lock (session.Gate)
        {
            var station = session.World.Stations.Values.First();
            var type = typeof(Game1).GetNestedType("AutopilotTarget", BindingFlags.NonPublic)!;
            var kind = typeof(Game1).GetNestedType("TargetKind", BindingFlags.NonPublic)!;
            Field("_autoTarget").SetValue(game, Activator.CreateInstance(type, Enum.Parse(kind, "Station"), station.StationId, station.Name, (short)-1, true, (short)-1));
        }
    }
}
