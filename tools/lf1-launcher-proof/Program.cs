// LF1: the real client window in the hangar of a server that runs an edited text core.
//   ALLEGIANCE_PLAYER_SETTINGS=<scratch>/player.json xvfb-run -a -s '-screen 0 1920x1080x24 -nolisten tcp' \
//     dotnet run --project tools/lf1-launcher-proof -- --out <directory> --width 1920 --height 1080
// It makes PCore001 as tables, gives "MRM Seeker 1" (a launcher in the middle of Expendables.csv) another name and price, and
// shows the loadout screen in both HUD styles.
using System.Diagnostics;
using System.Text;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.StaticCoreText;
using Allegiance.Server;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

string Arg(string flag, string fallback) => Array.IndexOf(args, flag) is >= 0 and var i ? args[i + 1] : fallback;
if (Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS") is not { Length: > 0 } profile || !profile.EndsWith("player.json"))
    throw new InvalidOperationException("Set ALLEGIANCE_PLAYER_SETTINGS to a scratch player.json: this tool must not touch a real profile.");
Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = "LF1Pilot" }.Save();
string output = Path.GetFullPath(Arg("--out", "docs/reports/LF1_assets"));
Directory.CreateDirectory(output);
int width = int.Parse(Arg("--width", "1920")), height = int.Parse(Arg("--height", "1080"));
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);

string art = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(profile))!, "art-" + Guid.NewGuid().ToString("N"));
EditedCore.Make(ExternalPaths.Require(ExternalResourceKind.Artwork), art);
Environment.SetEnvironmentVariable(ExternalPaths.ArtworkEnvVar, art);   // the client finds the text core the same way as the server
var server = new LoopbackServer(art);
using var game = new Game1(new Game1.LaunchOptions
{
    PlayerName = "LF1Pilot", DirectHost = "127.0.0.1", DirectPort = (ushort)server.Port, WindowWidth = width, WindowHeight = height,
});
game.Content.RootDirectory = content;
var proof = new Proof(game, output, $"{width}x{height}");
game.Components.Add(proof);
game.Run();
server.Dispose();
Directory.Delete(art, true);   // links and the tables; not what the links point to
return proof.Finished ? 0 : 1;

sealed class Proof(Game1 game, string output, string size) : GameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IEnumerator<Func<bool>>? _script;
    private double _since;
    public bool Finished { get; private set; }

    private T Get<T>(string field) => (T)typeof(Game1).GetField(field, Hidden)!.GetValue(game)!;
    private void Set(string field, object? value) => typeof(Game1).GetField(field, Hidden)!.SetValue(game, value);
    private string State => Get<object>("_state").ToString()!;
    private ConnectionSession Session => Get<ConnectionSession>("_session");

    public override void Update(GameTime gameTime)
    {
        _script ??= Script().GetEnumerator();
        if (_watch.Elapsed.TotalSeconds - _since > 60) throw new TimeoutException($"LF1 proof stuck in {State}");
        if (_script.Current is { } ready && !ready()) return;
        _since = _watch.Elapsed.TotalSeconds;
        if (!_script.MoveNext()) { Finished = true; game.Exit(); }
    }

    private Func<bool> After(double seconds)
    {
        double until = _watch.Elapsed.TotalSeconds + seconds;
        return () => _watch.Elapsed.TotalSeconds >= until;
    }

    private void Skin(string id)
    {
        Get<HudSettings>("_hudSettings").Style = id == HudSkinIds.Modern ? HudStyle.Modern : HudStyle.Classic;
        Get<ScreenSkinRegistry>("_screenSkins").Publish(id, false);
    }

    private IEnumerable<Func<bool>> Shot(string name)
    {
        foreach (string style in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
        {
            Skin(style); yield return After(0.4);
            Skin(style); yield return After(0.4);   // a style change republishes the chrome on its own frame
            string file = $"{name}_{style}_{size}";
            Set("_autoshotDir", output);
            Set("_autoShotName", file);
            Set("_autoShotScheduled", true);
            yield return () => !Get<bool>("_autoShotScheduled");
            yield return After(0.3);
            foreach (string png in Directory.GetFiles(output, file + "*.png"))
            {
                using (var picture = Texture2D.FromFile(game.GraphicsDevice, png))
                using (var jpeg = File.Create(Path.ChangeExtension(png, ".jpg")))
                    picture.SaveAsJpeg(jpeg, picture.Width, picture.Height);
                File.Delete(png);
            }
            Console.WriteLine($"[lf1-proof] {file}");
        }
    }

    private IEnumerable<Func<bool>> Script()
    {
        yield return () => { lock (Session.Gate) return Session.World.SideRoster is not null; };
        Session.SendPositionReq(0);
        yield return () => State == "Flying" && Get<ShopModel?>("_shopModel") is not null;
        yield return After(2);
        var shop = Get<ShopModel>("_shopModel");
        for (int i = 0; i < 100 && !shop.ChosenParts.Any(p => p.PartId == EditedCore.Part); i++) shop.CycleHull(true);
        var part = shop.PartById(EditedCore.Part) ?? throw new InvalidOperationException("the hangar does not offer the edited launcher");
        Console.WriteLine($"[lf1-proof] hull {shop.EffectiveHullId} carries '{part.Name}' at {part.Price}, loadout costs {shop.Cost}");
        Set("_hangarOnly", false);   // what the hangar's own Loadout button does (Game1.Hangar.cs)
        yield return After(1);
        var model = Get<LoadoutV2Model>("_loadoutV2Model");
        model.OpenSlotFor(model.SlotRows.Select(r => r.Slot).First(s => model.OffersFor(s).Any(o => o.Part.PartId == EditedCore.Part)));
        yield return After(0.5);
        foreach (var w in Shot("loadout")) yield return w;
    }
}

/// <summary>A folder of links to the artwork, with PCore001 as an edited text core.</summary>
static class EditedCore
{
    public const short Part = 153;
    public static void Make(string stock, string art)
    {
        Directory.CreateDirectory(art);
        foreach (string entry in Directory.EnumerateFileSystemEntries(stock))
            if (Path.GetFileName(entry) != "PCore001.igc") File.CreateSymbolicLink(Path.Combine(art, Path.GetFileName(entry)), entry);
        string text = Path.Combine(art, "PCore001");
        StaticCoreRoundtrip.Export(IgcReader.ParseFile(Path.Combine(stock, "PCore001.igc")), text);
        string table = Path.Combine(text, "Expendables.csv");
        string[] titles = CoreFiles.Expendables.Header.Split('\t');
        File.WriteAllLines(table, File.ReadAllLines(table, Encoding.Latin1).Select(l =>
        {
            var c = l.Split('\t');
            if (c[1] != Part.ToString()) return l;
            c[Array.IndexOf(titles, "NAME")] = "LF1 Edited Seeker";
            c[Array.IndexOf(titles, "PRICE")] = "321";
            return string.Join('\t', c);
        }), Encoding.Latin1);
    }
}

sealed class LoopbackServer : IDisposable
{
    private readonly Server _server = new() { SpawnInitialMinersAtBoot = false };
    private readonly Thread _thread;
    private volatile bool _stop;
    public int Port { get; }
    public LoopbackServer(string art)
    {
        _server.Boot(new ServerConfig
        {
            ArtPath = art, StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
            Games = [new GameConfig { Name = "LF1", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
        });
        Port = _server.BoundPort;
        _server.Missions[0].Stage = MissionStage.Started;
        _thread = new Thread(() => { while (!_stop) { _server.Tick(); } }) { IsBackground = true };
        _thread.Start();
    }
    public void Dispose() { _stop = true; _thread.Join(); _server.Dispose(); }
}
