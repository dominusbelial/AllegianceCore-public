// SW1 — the real client window in a real skirmish: a frozen worker (nothing shown), a recovery, silent bots, a killed worker.
// ALLEGIANCE_PLAYER_SETTINGS=<scratch>/player.json xvfb-run -a -s '-screen 0 1920x1080x24 -nolisten tcp' \
//   dotnet run --project tools/sw1-message-proof --no-build -- --out <directory> --width 1920 --height 1080
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

string Arg(string flag, string fallback) => Array.IndexOf(args, flag) is >= 0 and var i ? args[i + 1] : fallback;
if (Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS") is not { Length: > 0 } profile || !profile.EndsWith("player.json"))
    throw new InvalidOperationException("Set ALLEGIANCE_PLAYER_SETTINGS to a scratch player.json: this tool must not touch a real profile.");
Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = "SW1Pilot" }.Save();
string output = Path.GetFullPath(Arg("--out", ".scratch/sw1"));
Directory.CreateDirectory(output);
int width = int.Parse(Arg("--width", "1920")), height = int.Parse(Arg("--height", "1080"));
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
using var game = new Game1(new Game1.LaunchOptions { Intro = true, PlayerName = "SW1Pilot", WindowWidth = width, WindowHeight = height });
game.Content.RootDirectory = content;
var proof = new Proof(game, output, $"{width}x{height}");
game.Components.Add(proof);
game.Run();
return proof.Finished ? 0 : 1;

// Drawn last: the game's own screenshot hook runs before the skirmish bar is drawn.
sealed class Proof(Game1 game, string output, string size) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IEnumerator<Func<bool>>? _script;
    private double _since;
    private string? _forced, _shot;
    public bool Finished { get; private set; }

    private T Get<T>(string field) => (T)typeof(Game1).GetField(field, Hidden)!.GetValue(game)!;
    private void Set(string field, object? value) => typeof(Game1).GetField(field, Hidden)!.SetValue(game, value);
    private SkirmishHost? Host => Get<SkirmishHost?>("_skirmish");

    public override void Update(GameTime gameTime)
    {
        // Skirmish never recovers by itself (its driver runs with recovery off), so this state is put in by hand,
        // each frame, over the true heartbeats.
        if (_forced is { } state && Host is { } host)
            typeof(SkirmishHost).GetMethod("ReadHealth", Hidden, [typeof(JsonElement)])!
                .Invoke(host, [JsonSerializer.SerializeToElement(new { healthy = false, state, stats = host.Stats })]);
        _script ??= Script().GetEnumerator();
        if (_watch.Elapsed.TotalSeconds - _since > 90) throw new TimeoutException($"SW1 proof stuck in {Get<object>("_state")}: {Get<string>("_skirmishError")}");
        if (_script.Current is { } ready && !ready()) return;
        _since = _watch.Elapsed.TotalSeconds;
        if (!_script.MoveNext()) { Finished = true; game.Exit(); }
    }

    public override void Draw(GameTime gameTime)
    {
        if (_shot is null) return;
        var device = game.GraphicsDevice;
        int w = device.PresentationParameters.BackBufferWidth, h = device.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h];
        device.GetBackBufferData(pixels);
        using var picture = new Texture2D(device, w, h);
        picture.SetData(pixels);
        using var jpeg = File.Create(_shot);
        picture.SaveAsJpeg(jpeg, w, h);
        _shot = null;
    }

    private Func<bool> After(double seconds)
    {
        double until = _watch.Elapsed.TotalSeconds + seconds;
        return () => _watch.Elapsed.TotalSeconds >= until;
    }

    private IEnumerable<Func<bool>> Shots(string name)
    {
        foreach (string skin in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
        {
            Get<HudSettings>("_hudSettings").Style = skin == HudSkinIds.Modern ? HudStyle.Modern : HudStyle.Classic;
            Get<ScreenSkinRegistry>("_screenSkins").Publish(skin, false);
            yield return After(0.6);
            _shot = Path.Combine(output, $"{name}_{skin}_{size}.jpg");
            yield return () => _shot is null;
            Console.WriteLine($"[sw1-proof] {name} {skin} health={Host!.BotsHealth} failure='{Host.Failure}' notice='{Host.Notice}'");
        }
    }

    private IEnumerable<Func<bool>> Script()
    {
        yield return () => Get<object>("_state").ToString() == "Intro" && _watch.Elapsed.TotalSeconds > 2;
        typeof(Game1).GetMethod("BeginSkirmish", Hidden)!.Invoke(game, [new SkirmishOptions { Sizing = new() { BotWorkers = 2 } }, "SW1Pilot"]);
        yield return () => Host?.Stats.ValueKind == JsonValueKind.Object && Get<object>("_state").ToString() == "Flying";
        yield return After(1);
        foreach (var w in Shots("hangar")) yield return w;
        // Into flight, with the ordinary purchase message once the match runs.
        double next = 0;
        yield return () =>
        {
            var session = Get<ConnectionSession>("_session");
            lock (session.Gate)
            {
                if (session.World.MyShipId is not { } id || !session.World.Ships.TryGetValue(id, out var ship)) return false;
                if (ship.StationId < 0) return true;
                if (_watch.Elapsed.TotalSeconds > next) { next = _watch.Elapsed.TotalSeconds + 2; session.SendBuyLoadout(ship.HullId, true, ship.Loadout); }
                return false;
            }
        };
        yield return After(4);
        int worker = Host!.BotProcessIds[1];
        Signal("STOP", worker);
        yield return () => Host!.BotsHealth.ToString() == "Slow";
        foreach (var w in Shots("late")) yield return w;
        Signal("CONT", worker);
        yield return () => Host!.BotsHealth.ToString() == "Running";
        foreach (string state in new[] { "Recovering", "NotAnswering" })
        {
            _forced = state;
            foreach (var w in Shots(state.ToLowerInvariant())) yield return w;
            _forced = null;
        }
        yield return () => Host!.BotsHealth.ToString() == "Running";
        Signal("KILL", worker);
        yield return () => Host!.Failure is not null;
        foreach (var w in Shots("killed")) yield return w;
    }

    private static void Signal(string name, int pid) { using var kill = Process.Start("kill", [$"-{name}", pid.ToString()]); kill.WaitForExit(); }
}
