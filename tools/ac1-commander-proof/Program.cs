// AC1 — the command of one real offline skirmish changes hands in the real client window: the key as the window system delivers it, a
// purchase, a fleet order and #mutiny; a time line of who bought what, from the server; pictures of the HUD line; the end of the battle.
// ALLEGIANCE_PLAYER_SETTINGS=<scratch>/player.json xvfb-run -a -s '-screen 0 1280x720x24 -nolisten tcp' \
//   dotnet run --project tools/ac1-commander-proof --no-build -- --out <directory>   [--hud: only the pictures, without a battle]
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

if (Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS") is not { Length: > 0 } profile || !profile.EndsWith("player.json"))
    throw new InvalidOperationException("Set ALLEGIANCE_PLAYER_SETTINGS to a scratch player.json: this tool must not touch a real profile.");
Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = "AC1Pilot" }.Save();
string output = Path.GetFullPath(Array.IndexOf(args, "--out") is >= 0 and var at ? args[at + 1] : ".scratch/ac1");
Directory.CreateDirectory(output);
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
if (args.Contains("--hud")) { HudPictures.Run(output, content); return 0; }
var view = new ServerView();
using var game = new Game1(new Game1.LaunchOptions { Intro = true, PlayerName = "AC1Pilot", WindowWidth = 1280, WindowHeight = 720 });
game.Content.RootDirectory = content;
var proof = new Proof(game, view, output);
game.Components.Add(proof);
try { game.Run(); } catch (Exception ex) { view.Say("STOPPED: " + ex); }
view.Say($"{(proof.Failures == 0 && proof.Finished ? "PASSED" : "FAILED")}: {proof.Failures} failures");
return proof.Finished && proof.Failures == 0 ? 0 : 1;

sealed class Proof(Game1 game, ServerView view, string output) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Me = "AC1Pilot";
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IEnumerator<Func<bool>>? _script;
    private double _since;
    private string? _shot;
    public bool Finished { get; private set; }
    public int Failures { get; private set; }

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Info(name).GetValue(game)!;
    private object? Call(string name, params object?[] args) => typeof(Game1).GetMethods(Hidden).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(game, args);
    private ConnectionSession Session => Get<ConnectionSession>("_session");
    private SkirmishHost Host => Get<SkirmishHost?>("_skirmish")!;
    private string State => Get<object>("_state").ToString()!;
    private double Now => _watch.Elapsed.TotalSeconds;
    private void Check(bool ok, string what) { if (!ok) Failures++; view.Say((ok ? "ok    " : "FAIL  ") + what); }

    // ── a key as the window system delivers it: through SDL's own event queue ──
    [StructLayout(LayoutKind.Explicit, Size = 56)]
    private struct KeyEvent
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(12)] public byte State;
        [FieldOffset(16)] public int Scancode;
        [FieldOffset(20)] public int Sym;
    }
    [DllImport("libSDL2-2.0.so.0")] private static extern int SDL_PushEvent(ref KeyEvent e);
    private static readonly (int Scan, int Sym) Alt = (226, 0x400000E2), P = (19, 112), E = (8, 101);
    private static void Key((int Scan, int Sym) key, bool down)
    {
        var e = new KeyEvent { Type = down ? 0x300u : 0x301u, State = down ? (byte)1 : (byte)0, Scancode = key.Scan, Sym = key.Sym };
        if (SDL_PushEvent(ref e) != 1) throw new InvalidOperationException("SDL took no key");
    }
    private IEnumerable<Func<bool>> PressAlt((int, int) key)
    {
        Key(Alt, true); Key(key, true); yield return After(.1);
        Key(Alt, false); yield return After(.05);          // the modifier first, as hands do
        Key(key, false); yield return After(.05);
    }
    private Func<bool> After(double seconds) { double until = Now + seconds; return () => Now >= until; }
    /// <summary>Waits for it, but not for ever.</summary>
    private Func<bool> Or(Func<bool> done, double seconds) { double until = Now + seconds; return () => done() || Now >= until; }

    public override void Update(GameTime gameTime)
    {
        _script ??= Script().GetEnumerator();
        if (_began && Get<SkirmishHost?>("_skirmish") is { } host) view.Look(host, 0);
        if (Now - _since > 120) throw new TimeoutException($"stuck in {State}: {Get<string>("_skirmishError")}");
        if (_script.Current is { } ready && !ready()) return;
        _since = Now;
        if (!_script.MoveNext()) { Finished = true; game.Exit(); }
    }
    private bool _began;

    public override void Draw(GameTime gameTime)
    {
        if (_shot is null) return;
        var device = game.GraphicsDevice;
        int w = device.PresentationParameters.BackBufferWidth, h = device.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h];
        device.GetBackBufferData(pixels);
        using var picture = new Texture2D(device, w, h);
        picture.SetData(pixels);
        using (var jpeg = File.Create(_shot)) picture.SaveAsJpeg(jpeg, w, h);
        _shot = null;
    }

    private IEnumerable<Func<bool>> Shots(string name)
    {
        foreach (string skin in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
        {
            Get<HudSettings>("_hudSettings").Style = skin == HudSkinIds.Modern ? HudStyle.Modern : HudStyle.Classic;
            Get<ScreenSkinRegistry>("_screenSkins").Publish(skin, false);
            yield return After(.4);
            _shot = Path.Combine(output, $"{name}_{skin}.jpg");
            yield return () => _shot is null;
        }
    }

    // ── the seat ──
    private double _seat;                       // since when the present commander has it
    private int _changes;
    private int Bought(bool ai, double since) => view.Purchases.Count(p => p.At >= since && ai == (p.Who != Me));

    /// <summary>After an act: who commands now, and the server's leader and money have followed.</summary>
    private IEnumerable<Func<bool>> Changed(bool player, string how)
    {
        _changes++;
        _seat = view.Now;
        Check(Host.PlayerCommands == player, $"change {_changes}: {how} -> {(player ? "the player" : "the AI")} commands");
        yield return Or(() => Host.CommandSettled, 10);
        double told = view.Now;
        yield return Or(() => player ? view.Leader == Me : view.LeaderIsBotCommander, 10);
        Check(player ? view.Leader == Me : view.LeaderIsBotCommander, $"the server's leader followed after {(view.Now - _seat) * 1000:F0} ms, the bots knew it after {(told - _seat) * 1000:F0} ms at most");
        yield return After(1);
        view.Money(Host, 0);
        if (player) _quiet = told + .1;
    }
    private double _quiet;
    private void NoAiPurchase() => Check(Bought(ai: true, _quiet) == 0, $"no purchase of the AI in {view.Now - _quiet:F0} s of the player's command");

    /// <summary>The purchase pane's own Invest on the cheapest thing that lacks only money, as the key and the click do it.</summary>
    private string Invest()
    {
        if (Info("_investDefs").GetValue(game) is null) Info("_investDefs").SetValue(game, Call("BuildInvestDefs"));
        var pane = (InvestmentPaneModel)Call("BuildInvestmentModel")!;
        var (item, group) = pane.Groups.SelectMany(g => { pane.SelectGroup(g); return pane.Items.Where(b => pane.LacksOnlyMoney(b) && pane.RemainingMoney(b) > 0).Select(b => (b, g)).ToArray(); })
            .OrderBy(x => pane.RemainingMoney(x.b)).First();
        pane.SelectGroup(group);
        pane.MoveCursor(pane.Items.ToList().IndexOf(item) - pane.Cursor);
        if (pane.TryInvest(out short id, out int amount)) { Call("PlayerBuys"); Session.SendBucketDonate(id, amount); }
        else Call("PlayerWantsToBuy", pane, false);
        return item.Name;
    }

    private IEnumerable<Func<bool>> Script()
    {
        yield return () => State == "Intro" && Now > 2;
        Call("BeginSkirmish", new SkirmishOptions { Size = SkirmishSize.Small, Start = SkirmishStart.Hangar, StartCountdownSeconds = 1 }, Me);
        yield return () => Get<SkirmishHost?>("_skirmish") is not null && Session.Connected;
        yield return () => State == "Flying" && Session.World.Mission?.Stage == Allegiance.Core.Wire.MissionStageMessage.StageStarted && Get<bool>("_dockedActive");
        Info("_briefingDismissed").SetValue(game, true);
        view.Begin(); _began = true;
        view.Say($"the battle runs; menu: Commander {Host.Options.Commander}; the player is in the hangar");
        Check(!Host.PlayerCommands, "the AI commands, as the menu says");
        yield return After(1);
        foreach (var w in Shots("hangar_ai")) yield return w;
        yield return Or(() => Bought(ai: true, 0) > 0, 20);
        view.Money(Host, 0);

        foreach (var w in PressAlt(E)) yield return w;
        foreach (var w in Changed(true, "Alt+E in the hangar")) yield return w;
        string item = Invest();
        yield return Or(() => Bought(ai: false, _seat) > 0, 5);
        Check(Bought(ai: false, _seat) > 0, "the player bought " + item);
        foreach (var w in PressAlt(P)) yield return w;                 // the ship is the bot's: it launches by itself, the command stays the player's
        yield return Or(() => !Get<bool>("_dockedActive"), 20);
        yield return After(2);
        foreach (var w in Shots("flight_you_and_pilot")) yield return w;
        Check(Host.PlayerCommands, "the AI pilot flies and the player still commands");
        NoAiPurchase();

        foreach (var w in PressAlt(E)) yield return w;
        foreach (var w in Changed(false, "Alt+E in space")) yield return w;
        yield return Or(() => Bought(ai: true, _seat) > 0, 25);
        Check(Bought(ai: true, _seat) > 0, "the AI goes on buying");
        foreach (var w in PressAlt(P)) yield return w;
        yield return After(.5);
        foreach (var w in Shots("flight_ai")) yield return w;

        item = Invest();
        foreach (var w in Changed(true, "the player wants to buy " + item)) yield return w;
        yield return Or(() => Bought(ai: false, _seat) > 0, 10);
        Check(Bought(ai: false, _seat) > 0, "and got it with the money that came over");
        yield return After(8);
        NoAiPurchase();

        Info("_mainMenuVisible").SetValue(game, true);
        foreach (var w in PressAlt(E)) yield return w;
        Info("_mainMenuVisible").SetValue(game, false);
        foreach (var w in Changed(false, "Alt+E with the Esc menu open")) yield return w;
        yield return After(3);

        // The order key, with a miner chosen as the recipient and one rock after the other as the target, until one is an order for a miner.
        var target = Info("_commandee").FieldType.GetGenericArguments()[0];
        var kind = typeof(Game1).GetNestedType("TargetKind", Hidden)!;
        object Pick(string what, short id) => Activator.CreateInstance(target, Enum.Parse(kind, what), id, what, Allegiance.Core.Wire.OrderChange.CidNone, true, (short)-1)!;
        short miner = Host.OnSimulation(s => s.Missions[0].Sectors.SelectMany(c => c.Models.OfType<Ship>()).First(x => x.SideId == 0 && x.PilotType == Ship.PilotTypeMiner).Id);
        Info("_commandee").SetValue(game, Pick("Ship", miner));
        short[] rocks;
        lock (Session.Gate) rocks = [.. Session.World.Asteroids.Values.Select(a => a.AsteroidId)];
        foreach (short rock in rocks)
        {
            if (Host.PlayerCommands) break;
            Info("_autoTarget").SetValue(game, Pick("Asteroid", rock));
            Call("TryIssueOrderToSingleCommandee");
        }
        foreach (var w in Changed(true, "an order to a miner")) yield return w;
        yield return After(4);
        NoAiPurchase();

        foreach (var w in PressAlt(E)) yield return w;
        foreach (var w in Changed(false, "Alt+E")) yield return w;
        Get<System.Text.StringBuilder>("_chatBuffer").Append("#mutiny");
        Call("SendChatLine");
        foreach (var w in Changed(true, "#mutiny in the chat")) yield return w;

        // The end of the battle ends it.
        Host.OnSimulation(s => typeof(Allegiance.Server.Server).GetMethod("DeclareGameOver", Hidden)!.Invoke(s, [s.Missions[0], (short)0, "AC1 forced conquest"]));
        yield return () => Session.World.GameOverResult is not null;
        yield return After(.3);
        Check(!Host.PlayerCommands, "after the battle the command is as the menu says");
        foreach (var w in PressAlt(E)) yield return w;
        Check(!Host.PlayerCommands, "and the key does nothing on the result screen");
        Check(IntroPreferences.Load().Skirmish?.Commander == SkirmishCommander.AI, "the profile still says Commander: AI");
        Check(_changes >= 4, $"{_changes} changes");
    }
}
