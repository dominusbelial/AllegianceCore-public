// MA-042 proof — the real client window in one HUD style and size: the server browser, its details panel, Find Server
// and the Join link page for a game with a ruleset and an expansion core, then every refusal. The refusals are real: the
// client joins an in-process server over loopback and shows what that server answered. The listings are injected as the
// lobby would hand them over.
//
//   xvfb-run -a -s "-screen 0 1920x1080x24" dotnet run --project tools/ma042-terms-proof -- \
//       --style classic|modern --width 1920 --height 1080 --out <folder> [--expansion-art <folder made by tools/build-crystal-core.sh --overlay>]
//
// P1191: --pack <folder> [--broken-pack <folder>] instead takes the core from a crystal pack over the stock artwork, joins
// without it, with a broken one, and shows the Skirmish screen with each.
//
// Without --expansion-art or --pack the two content refusals are left out. Set ALLEGIANCE_PLAYER_SETTINGS to a scratch player.json.
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Discovery;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Content;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Microsoft.Xna.Framework;

string? Arg(string name) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();
string output = Path.GetFullPath(Arg("--out") ?? "screenshots");
Directory.CreateDirectory(output);
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string link = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(link) && Directory.Exists(content)) Directory.CreateSymbolicLink(link, content);

var style = Arg("--style") == "modern" ? HudStyle.Modern : HudStyle.Classic;
int width = int.Parse(Arg("--width") ?? "1920", System.Globalization.CultureInfo.InvariantCulture);
int height = int.Parse(Arg("--height") ?? "1080", System.Globalization.CultureInfo.InvariantCulture);

using var zombies = new Host(ExternalPaths.Require(ExternalResourceKind.Artwork), ExpansionCore.StockFile, zombie: true);
string? pack = Arg("--pack");
Environment.SetEnvironmentVariable(ExternalPaths.CrystalPackEnvVar, pack ?? "none");
using var crystal = pack is not null ? new Host(ExternalPaths.Require(ExternalResourceKind.Artwork), "PCrys001.igc", zombie: false)
    : Arg("--expansion-art") is { } art ? new Host(art, "PCrys001.igc", zombie: false) : null;
using var game = new Game1(new Game1.LaunchOptions { Intro = true, PlayerName = "Pilot", WindowWidth = width, WindowHeight = height });
game.Content.RootDirectory = content;
game.Components.Add(new Proof(game, style, $"{(style == HudStyle.Modern ? "modern" : "classic")}_{width}x{height}", output, zombies, crystal, pack, Arg("--broken-pack")));
game.Run();

/// <summary>A real server on loopback, ticked by its own thread.</summary>
sealed class Host : IDisposable
{
    private readonly Allegiance.Server.Server _server = new() { SpawnInitialMinersAtBoot = false };
    private readonly Thread _loop;
    private volatile bool _stop;
    public ushort Port => _server.BoundPort;

    public Host(string art, string core, bool zombie)
    {
        _server.Boot(new ServerConfig
        {
            ArtPath = art, StaticCore = core, Port = 0, UpdatesPerSecond = 20,
            Games = [new GameConfig { Name = "Proof", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"],
                AutoStart = false, ZombieMode = zombie ? new ZombieModeConfig { Enabled = true } : null }],
        });
        _loop = new Thread(() => { while (!_stop) { _server.TickSim(); Thread.Sleep(10); } }) { IsBackground = true };
        _loop.Start();
    }

    public void Dispose() { _stop = true; _loop.Join(2000); _server.Dispose(); }
}

sealed class Proof(Game1 game, HudStyle style, string tag, string output, Host zombies, Host? crystal, string? pack, string? broken) : GameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();
    private readonly Queue<Action> _steps = new();
    private bool _started, _joining;
    private double _next;

    private T Get<T>(string field) => (T)typeof(Game1).GetField(field, Hidden)!.GetValue(game)!;
    private void Set(string field, object? value) => typeof(Game1).GetField(field, Hidden)!.SetValue(game, value);
    private void EnumField(string field, string value) => Set(field, Enum.Parse(typeof(Game1).GetField(field, Hidden)!.FieldType, value));

    public override void Update(GameTime time)
    {
        game.GraphicsDevice.Textures[0] = null;   // the autoshot uploads a texture behind the font's back
        if (_watch.Elapsed.TotalSeconds > 120) throw new TimeoutException("MA042 proof timeout");
        if (Get<bool>("_autoShotScheduled") || _watch.Elapsed.TotalSeconds < _next) return;
        if (!_started)
        {
            if (Get<object>("_state").ToString() != "Intro") return;
            typeof(Game1).GetMethod("StopIntroScan", Hidden)!.Invoke(game, null);
            Get<HudSettings>("_hudSettings").Style = style;
            _started = true;
            Plan();
        }
        if (_joining)
        {
            string state = Get<object>("_state").ToString()!;
            if (state == "Connecting") return;
            if (state != "ConnectFailed") throw new InvalidOperationException($"expected a refusal, got {state}");
            _joining = false;
        }
        if (_steps.Count == 0) { game.Exit(); return; }
        _steps.Dequeue()();
        _next = _watch.Elapsed.TotalSeconds + 0.6;
    }

    private void Plan()
    {
        void Show(string name, Action setup)
        {
            _steps.Enqueue(setup);
            _steps.Enqueue(() =>
            {
                if (name.StartsWith("refused", StringComparison.Ordinal)) Console.WriteLine($"[ma042-proof] {name}: {Get<string>("_connectFailureReason")}");
                Set("_autoshotDir", output); Set("_autoShotName", $"ma042_{name}_{tag}"); Set("_autoShotScheduled", true);
            });
        }
        Show("browser", () => Browser(details: false));
        Show("details", () => Browser(details: true));
        Show("details_end", () => Set("_detailsScroll", 999));   // GD1: the last page, where the panel has more than one
        Show("connect", () => Connect(details: false));           // BR2: the start screen of Android, with its buttons
        Show("connect_details", () => Connect(details: true));
        Show("connect_many", () => Connect(details: false, servers: 9, selected: 5));   // BR3: a list longer than its place
        Show("connect_many_details", () => Set("_detailsActive", true));
        _steps.Enqueue(() => Set("_connectStore", null));
        Show("findserver", FindServer);
        Show("joinlink", JoinLinkPage);
        if (pack is not null) Show("skirmish_pack", () => Skirmish(pack));
        if (broken is not null)
        {
            Show("skirmish_broken", () => Skirmish(broken));
            Show("refused_broken", () => { Pack(broken); Join(crystal!, InstalledContent.Answer); });
        }
        if (crystal is not null)
        {
            _steps.Enqueue(() => Pack("none"));
            Show("refused_missing", () => Join(crystal, InstalledContent.Answer));
            Show("refused_different", () => Join(crystal, needs => new() { Rulesets = KnownRulesets.All, Content = [.. needs.Content.Select(c => c with { Sha256 = new string('0', 64) })] }));
        }
        Show("refused_unknown", () => Join(zombies, _ => new()));
        Show("refused_older", () => Join(zombies, _ => new() { Rulesets = [new("zombie", 0)] }));
        Show("refused_newer", () => Join(zombies, _ => new() { Rulesets = [new("zombie", 99)] }));
        Show("lost", () =>
        {
            var session = Get<ConnectionSession>("_session");
            typeof(ConnectionSession).GetProperty("LossReason")!.SetValue(session, GameTermsCheck.Refusal(Needs, new() { Rulesets = KnownRulesets.All }));
            EnumField("_state", "Disconnected");
        });
    }

    private static void Pack(string folder) => Environment.SetEnvironmentVariable(ExternalPaths.CrystalPackEnvVar, folder);

    private void Skirmish(string folder)
    {
        Pack(folder);
        Set("_skirmishRememberedApplied", false);
        Set("_skirmishError", "");
        EnumField("_state", "Intro");
        EnumField("_introView", "SkirmishSetup");
    }

    private static readonly ListedContent[] Needed = [new((int)ContentKind.Core, "PCrys001.igc", new string('A', 64)), new((int)ContentKind.Models, "PCrys001", new string('B', 64))];
    private static readonly GameTerms Needs = GameTerms.FromListing(null, Needed)!;

    private static ServerListing Listing(string id, string name, int players, string[]? rules, ListedContent[]? content) => new(
        id, name, "192.0.2.10", 6073, players, 32, name, content is null ? ExpansionCore.StockFile : "PCrys001.igc", "1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
        Game: new(true, 0x7fff, true, true, true, true, false, false, false, false, false, false, -1, 1000, MaxPlayersPerGame: 32, AnySlotsAvailable: true, Rulesets: rules),
        AcceptsGuests: true, Content: content);

    private static List<ServerListing> Listings() =>
    [
        Listing("a", "Crystal Hive", 27, ["zombie-1"], Needed),
        Listing("b", "Infection night", 7, ["zombie-1"], null),
        Listing("c", "Plain war", 21, null, null),
        Listing("d", "Tomorrow's rules", 3, ["other-4"], null),
    ];

    private void Browser(bool details)
    {
        Set("_lobbyFetchInFlight", true);          // no polling: the answer below is the lobby's
        Set("_lobbyUrl", "https://lobby.example.org");
        Set("_lobbyResultData", Listings());
        Set("_lobbyResultPending", true);
        Set("_detailsActive", details);
        Set("_selectedIndex", 0);
        EnumField("_state", "Lobby");
    }

    private void Connect(bool details, int servers = 4, int selected = 0)
    {
        Browser(details);
        Set("_lobbyResultData", Enumerable.Range(0, servers).Select(i => (Listing: Listings()[i % 4], Number: i))
            .Select(x => x.Listing with { PasswordRequired = true, Id = $"{x.Listing.Id}{x.Number}", Port = 6073 + x.Number }).ToList());
        Set("_connectStore", new NoStore());
        Set("_selectedIndex", selected);
    }

    private sealed class NoStore : IConnectStore
    {
        public ConnectProfile Load() => new();
        public void Save(ConnectProfile profile) { }
    }

    private void FindServer()
    {
        var found = Listings().Select(l => new DiscoveredServer(l.Name, l.Address, l.Port, DiscoverySource.Lan, 3, "Map", l.PlayerCount, 32, "1", "", MissionCookie: l.Id[0], Terms: l.Terms)).ToList();
        Set("_introFound", found);
        Set("_introFindWindow", new IntroFindServerWindow());
        EnumField("_state", "Intro");
        EnumField("_introView", "FindServer");
    }

    private void JoinLinkPage()
    {
        if (!JoinLink.TryParse("allegiance://join?lobby=https%3A%2F%2Flobby.example.org&id=a", out var parsed)) throw new InvalidOperationException("link");
        var confirmation = new JoinLinkConfirmation(parsed, "https://lobby.example.org", "Confirm to join this game.");
        var listing = Listings()[0];
        typeof(JoinLinkConfirmation).GetProperty("Listing")!.SetValue(confirmation, listing);
        typeof(JoinLinkConfirmation).GetProperty("ServerName")?.SetValue(confirmation, listing.Name);
        typeof(JoinLinkConfirmation).GetField("_missions", Hidden)!.SetValue(confirmation, (IReadOnlyList<ServerListing>)[listing]);
        Set("_joinLinkConfirmation", confirmation);
        Set("_joinLinkResolution", Task.CompletedTask);
        EnumField("_introView", "JoinLink");
    }

    private void Join(Host server, Func<GameTerms, GameTerms> installed)
    {
        Get<ConnectionSession>("_session").InstalledTerms = installed;
        var connect = typeof(Game1).GetMethod("BeginConnect", Hidden)!;
        connect.Invoke(game, [.. new object[] { "127.0.0.1", server.Port }, .. connect.GetParameters().Skip(2).Select(p => p.DefaultValue is DBNull ? Type.Missing : p.DefaultValue)]);
        _joining = true;
    }
}
