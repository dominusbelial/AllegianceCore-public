// MA-037 — the real client window on the weekly challenge screens, in Classic, Modern and once in Jet: menu, page, list,
// a refused file, the line during a real local match, and both results. Keys, one mouse click; nothing outside loopback.
// ALLEGIANCE_PLAYER_SETTINGS=<scratch>/player.json xvfb-run -a -s '-screen 0 1920x1080x24 -nolisten tcp' \
//   dotnet run --project tools/ma037-challenge-proof --no-build -- --out <directory> --width 1920 --height 1080
using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.SinglePlayer;
using Allegiance.SinglePlayer.Challenges;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

string Arg(string flag, string fallback) => Array.IndexOf(args, flag) is >= 0 and var i ? args[i + 1] : fallback;
if (Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS") is not { Length: > 0 } profile || !profile.EndsWith("player.json"))
    throw new InvalidOperationException("Set ALLEGIANCE_PLAYER_SETTINGS to a scratch player.json: this tool must not touch a real profile.");
string folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(profile))!, "challenges");
Directory.CreateDirectory(folder);
new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = "MA037Pilot", Skirmish = SkirmishPrefs.From(new SkirmishOptions()) }.Save();
// A challenge that is reached without flying and one that is missed soon, so that both results can be shown.
string Quick(string name, string goal) => $$"""
    { "version": 1, "name": "{{name}}", "story": "Made by the proof tool.", "map": { "type": "Brawl", "seed": 7 },
      "you": { "race": "Iron Coalition", "pilots": 2 }, "enemy": { "race": "Bios", "pilots": 1 }, {{goal}} }
    """;
File.WriteAllText(Path.Combine(folder, "a-reached.json"), Quick("Proof: reached", "\"goal\": { \"type\": \"hold-base\", \"minutes\": 1 }"));
File.WriteAllText(Path.Combine(folder, "b-missed.json"), Quick("Proof: missed", "\"goal\": { \"type\": \"win\" }, \"timeLimitMinutes\": 1"));
File.WriteAllText(Path.Combine(folder, "c-refused.json"), Quick("Proof: refused", "\"goal\": { \"type\": \"flags\" }, \"script\": \"x\""));

string output = Path.GetFullPath(Arg("--out", "docs/reports/MA037_assets"));
Directory.CreateDirectory(output);
int width = int.Parse(Arg("--width", "1920")), height = int.Parse(Arg("--height", "1080"));
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
using var game = new Game1(new Game1.LaunchOptions { Intro = true, PlayerName = "MA037Pilot", WindowWidth = width, WindowHeight = height });
game.Content.RootDirectory = content;
var proof = new Proof(game, output, $"{width}x{height}");
game.Components.Add(proof);
game.Run();
return proof.Finished ? 0 : 1;

sealed class Proof(Game1 game, string output, string size) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IEnumerator<Func<bool>>? _script;
    private double _since;
    private string _skin = HudSkinIds.Classic;
    public bool Finished { get; private set; }

    private T Get<T>(string field) => (T)typeof(Game1).GetField(field, Hidden)!.GetValue(game)!;
    private void Set(string field, object? value) => typeof(Game1).GetField(field, Hidden)!.SetValue(game, value);
    private string State => Get<object>("_state").ToString()!;
    private string View => Get<object>("_introView").ToString()!;
    private ChallengeScreenModel Model => Get<ChallengeScreenModel>("_challenges");
    private SkirmishHost? Host => Get<SkirmishHost?>("_skirmish");

    public override void Update(GameTime gameTime)
    {
        _script ??= Script().GetEnumerator();
        if (_watch.Elapsed.TotalSeconds - _since > 240) throw new TimeoutException($"MA037 proof stuck in {State}/{View}/{Model.Current}: {Get<string>("_skirmishError")}");
        if (_script.Current is { } ready && !ready()) return;
        _since = _watch.Elapsed.TotalSeconds;
        if (!_script.MoveNext()) { Finished = true; game.Exit(); }
    }

    private Func<bool> After(double seconds)
    {
        double until = _watch.Elapsed.TotalSeconds + seconds;
        return () => _watch.Elapsed.TotalSeconds >= until;
    }

    private IEnumerable<Func<bool>> Press(params Keys[] keys)
    {
        foreach (var key in keys)
        {
            Set("_introProofKeys", new[] { key }); yield return After(0.12);
            Set("_introProofKeys", Array.Empty<Keys>()); yield return After(0.12);
        }
    }

    private IEnumerable<Func<bool>> Click(IntroRect at)
    {
        MouseState Mouse(ButtonState left) => new((int)at.CenterX, (int)at.CenterY, 0, left, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
        Set("_quickPlayMouse", Mouse(ButtonState.Released)); yield return After(0.12);
        Set("_quickPlayMouse", Mouse(ButtonState.Pressed)); yield return After(0.12);
        Set("_quickPlayMouse", Mouse(ButtonState.Released)); yield return After(0.12);
        Set("_quickPlayMouse", null);
    }

    private void Skin(string id)
    {
        _skin = id;
        Get<HudSettings>("_hudSettings").Style = id == HudSkinIds.Modern ? HudStyle.Modern : HudStyle.Classic;
        Get<ScreenSkinRegistry>("_screenSkins").Publish(id, id == HudSkinIds.Jet);
    }

    private IEnumerable<Func<bool>> Shot(string name)
    {
        yield return After(0.3);
        Skin(_skin);   // a style change republishes the chrome on its own frame: ask again after it
        yield return After(0.3);
        if (Get<ScreenSkinRegistry>("_screenSkins").Active.Id != _skin) throw new InvalidOperationException($"{name}: the {_skin} chrome is not active");
        name = $"{name}_{_skin}";
        _shot = Path.Combine(output, $"{name}_{size}.jpg");
        yield return () => _shot is null;
        Console.WriteLine($"[ma037-proof] {name} state={State} view={View}/{Model.Current} title='{Model.Title}' judge={Host?.ChallengeStatus}");
    }

    private string? _shot;
    /// <summary>Components draw after the game's own last layer, so the picture is the whole finished frame. (The client's
    /// own screenshots are taken before the line at the top is drawn.)</summary>
    public override void Draw(GameTime gameTime)
    {
        if (_shot is not { } path) return;
        _shot = null;
        int w = GraphicsDevice.PresentationParameters.BackBufferWidth, h = GraphicsDevice.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h];
        GraphicsDevice.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        using var picture = new Texture2D(GraphicsDevice, w, h);
        picture.SetData(pixels);
        using var file = File.Create(path);
        picture.SaveAsJpeg(file, w, h);
    }

    private static readonly string[] Styles = [HudSkinIds.Classic, HudSkinIds.Modern];
    private IEnumerable<Func<bool>> Both(string name, bool jet = false)
    {
        foreach (string style in jet ? [.. Styles, HudSkinIds.Jet] : Styles)
        {
            Skin(style);
            foreach (var w in Shot(name)) yield return w;
        }
        Skin(HudSkinIds.Classic);
    }

    private void Check(bool good, string what) { if (!good) throw new InvalidOperationException("MA037 proof: " + what); }

    private IEnumerable<Func<bool>> Script()
    {
        yield return () => State == "Intro" && _watch.Elapsed.TotalSeconds > 2;
        float w = game.GraphicsDevice.Viewport.Width, h = game.GraphicsDevice.Viewport.Height;
        foreach (var x in Press(Keys.Up)) yield return x;   // the last row is the challenge
        foreach (var x in Both("menu")) yield return x;
        var menu = (IntroEntry[])typeof(Game1).GetProperty("IntroEntries", Hidden)!.GetValue(game)!;
        foreach (var x in Click(IntroLayout.Compute(w, h, menu.Length).Rows[^1])) yield return x;
        yield return () => View == "Challenge";
        Check(Model.Current == ChallengeScreenModel.View.Page && Model.Entry!.ThisWeek, "a click on the row opens this week's page");
        foreach (var x in Both("page", jet: true)) yield return x;

        foreach (var x in Press(Keys.Down, Keys.Enter)) yield return x;
        Check(Model.Current == ChallengeScreenModel.View.List, "ENTER opens the list");
        foreach (var x in Both("list")) yield return x;
        foreach (var x in Click(Model.Row(5, w, h))) yield return x;
        Check(Model.Entry!.Source == "c-refused.json" && Model.Challenge is null, "a click opens the refused file's page");
        foreach (var x in Both("refused")) yield return x;

        // This week's challenge: a real match, its line in both styles, then out by the player's own choice.
        foreach (var x in Press(Keys.Enter, Keys.PageUp, Keys.PageUp, Keys.Enter)) yield return x;
        Check(Model.Entry!.ThisWeek, "PAGE UP goes to the top of the list");
        foreach (var x in Press(Keys.Enter)) yield return x;
        yield return () => Host is not null && State == "Flying" && Host.ChallengeStatus!.Facts.Seconds > 5;
        yield return After(4);
        foreach (var x in Both("hangar")) yield return x;
        foreach (var x in Press(Keys.L)) yield return x;
        yield return After(2);
        ShipEntity? Mine() { var world = Get<ConnectionSession>("_session").World; return world.MyShipId is { } me && world.Ships.TryGetValue(me, out var ship) ? ship : null; }
        if (Mine() is { StationId: >= 0 } docked) typeof(Game1).GetMethod("LaunchFromHangar", Hidden)!.Invoke(game, [docked]);
        yield return () => Mine() is { StationId: < 0 };
        yield return After(6);
        foreach (var x in Both("match")) yield return x;
        // Quitting counts for nothing.
        typeof(Game1).GetMethod("StopSkirmish", Hidden)!.Invoke(game, null);
        yield return After(1);
        Check(View == "Challenge" && Model.Current == ChallengeScreenModel.View.Page, "ending a match goes back to the page");
        Check(IntroPreferences.Load().Challenges is null, "a match that was ended by the player keeps no result");

        foreach (var (row, name) in new[] { (3, "reached"), (4, "missed") })
        {
            Model.Open(ChallengeScreenModel.View.List); Model.Select(row);
            foreach (var x in Press(Keys.Enter, Keys.Enter)) yield return x;
            yield return () => View == "Challenge" && Model.Current == ChallengeScreenModel.View.Result && Host is null && State == "Intro";
            Check(Model.Last!.Reached == (name == "reached"), $"the {name} result");
            foreach (var x in Both(name)) yield return x;
            Check(IntroPreferences.Load().Challenges!.ContainsKey(Model.Challenge!.Key), "the result is in player.json");
        }
        Check(IntroPreferences.Load().Skirmish!.ToOptions().PlayerCiv == new SkirmishOptions().PlayerCiv, "the player's own skirmish choices are untouched");
        foreach (var x in Press(Keys.Escape, Keys.Escape)) yield return x;
        Check(View == "Main", "ESC twice leads back to the menu");
        Console.WriteLine("[ma037-proof] all steps done");
    }
}
