// AP1D — one real match on a server on this machine with two people: the real client window, whose ship the AI flies, and Ann, a second
// client that gives it orders. Nothing offline about it: the window joins by address and knows no skirmish. A time line says what the AI
// does with a turret bomber and its wing, what Ann orders and what comes back.
// DOTNET_SYSTEM_IO_DISABLEFILELOCKING=1 (the bots' log is read while it is written) ALLEGIANCE_PLAYER_SETTINGS=<scratch>/player.json xvfb-run -a -s '-screen 0 1280x720x24 -nolisten tcp' \
//   dotnet run --project tools/ap1d-online-proof --no-build -- --out <directory> [--side 30] [--wing 4] [--alone 200]   [--cost: what it costs with 400 ships, no match]
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.Tools.McpSpawner;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

string Arg(string flag, string fallback) => Array.IndexOf(args, flag) is >= 0 and var i ? args[i + 1] : fallback;
if (Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS") is not { Length: > 0 } profile || !profile.EndsWith("player.json"))
    throw new InvalidOperationException("Set ALLEGIANCE_PLAYER_SETTINGS to a scratch player.json: this tool must not touch a real profile.");
Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = Proof.Me }.Save();
if (args.Contains("--cost")) return CostAt400.Run();
string output = Path.GetFullPath(Arg("--out", ".scratch/ap1d"));
Directory.CreateDirectory(output);
int team = int.Parse(Arg("--side", "30"));
Environment.SetEnvironmentVariable("ALLEGIANCE_BOMBER_TEAMS", "1");
Environment.SetEnvironmentVariable("ALLEGIANCE_BOMBER_WING", Arg("--wing", "4"));
// Two places on side 0 are for the people.
using var host = await SkirmishHost.StartAsync(new SkirmishOptions
    { Size = SkirmishSize.Large, TechMode = "unlocked", Speed = SkirmishSpeed.Showcase, Start = SkirmishStart.Hangar, StartCountdownSeconds = 5, BotCounts = [team - 2, team],
      EarlyBotStrikes = true, MapGen = new() { Type = "SingleRing", MapSize = 1, Seed = int.Parse(Arg("--seed", "923")) } });   // small, so that a bomb run fits into the time
bool allowed = host.OnSimulation(server => server.Config.AllowAiPilot = true);   // what an operator writes into the server's file; nobody has joined yet
Console.WriteLine($"[ap1d] server on port {host.Port}, bots {host.DriverCountsText()}, allowAiPilot={allowed}");

string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
using var game = new Game1(new Game1.LaunchOptions
{
    DirectHost = "127.0.0.1", DirectPort = host.Port, PlayerName = Proof.Me, WindowWidth = 1280, WindowHeight = 720,
    AutoProof = new AutoProofPlan { AutoSide = 0, AutoReady = true, AutoLaunchRequested = true, LaunchHull = "", AutoLaunchAfterSeconds = 35 },
});
game.Content.RootDirectory = content;
var proof = new Proof(game, host, double.Parse(Arg("--alone", "200"), System.Globalization.CultureInfo.InvariantCulture));
game.Components.Add(proof);
try { game.Run(); } catch (Exception ex) { Console.WriteLine("[ap1d] STOPPED: " + ex); }
proof.Summary();
bool good = proof.Finished && proof.Failures == 0;
Console.WriteLine($"[ap1d] {(good ? "PASSED" : "FAILED")}: {proof.Failures} failures");
return good ? 0 : 1;

static class Text
{
    public static string DriverCountsText(this SkirmishHost host) => string.Join(" against ", host.Options.BotCounts!);
}

sealed partial class Proof(Game1 game, SkirmishHost host, double alone) : DrawableGameComponent(game)
{
    public const string Me = "AP1DPilot";
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly ConnectionSession _ann = new() { World = { ShowBotPilotNames = true } };
    private IEnumerator<Func<bool>>? _script;
    private double _since, _patience = 120, _began;
    public bool Finished { get; private set; }
    public int Failures { get; private set; }

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Info(name).GetValue(game)!;
    private ConnectionSession Session => Get<ConnectionSession>("_session");
    private PilotLease? Lease => Get<PilotLease?>("_aiPilot");
    private bool AiFlies => Lease is not null;
    private string State => Get<object>("_state").ToString()!;
    private double Now => _watch.Elapsed.TotalSeconds;
    private double T => Now - _began;
    private void Say(string text) => Console.WriteLine(FormattableString.Invariant($"[ap1d] {T,6:F1} s  {text}"));
    private void Check(bool ok, string what) { if (!ok) Failures++; Say((ok ? "ok    " : "FAIL  ") + what); }
    private Func<bool> After(double seconds) { double until = Now + seconds; return () => Now >= until; }
    private Func<bool> Or(Func<bool> done, double seconds) { double until = Now + seconds; return () => done() || Now >= until; }

    // ── a key as the window system delivers it ──
    [StructLayout(LayoutKind.Explicit, Size = 56)]
    private struct KeyEvent { [FieldOffset(0)] public uint Type; [FieldOffset(12)] public byte State; [FieldOffset(16)] public int Scancode; [FieldOffset(20)] public int Sym; }
    [DllImport("libSDL2-2.0.so.0")] private static extern int SDL_PushEvent(ref KeyEvent e);
    private static readonly (int Scan, int Sym) Alt = (226, 0x400000E2), P = (19, 112), Left = (80, 0x40000050);
    private static void Key((int Scan, int Sym) key, bool down)
    {
        var e = new KeyEvent { Type = down ? 0x300u : 0x301u, State = down ? (byte)1 : (byte)0, Scancode = key.Scan, Sym = key.Sym };
        if (SDL_PushEvent(ref e) != 1) throw new InvalidOperationException("SDL took no key");
    }
    private IEnumerable<Func<bool>> PressAiKey()
    {
        Key(Alt, true); Key(P, true); yield return () => Keyboard.GetState().IsKeyDown(Keys.P);
        yield return After(0.1);
        Key(Alt, false); Key(P, false); yield return After(0.1);
    }

    public override void Update(GameTime gameTime)
    {
        _script ??= Script().GetEnumerator();
        if (_began > 0) Look();
        if (Now - _since > _patience) throw new TimeoutException($"stuck in {State}");
        if (_script.Current is { } ready && !ready()) return;
        _since = Now;
        if (!_script.MoveNext()) { Finished = true; game.Exit(); }
    }

    // ── what is to be seen ──
    private string _where = "", _moment = "\0", _seenName = "", _wing = "";
    private short _sector = -2;
    private double _nextWing, _momentAt;
    private long _chats;
    private readonly Dictionary<string, int> _answers = [];
    private readonly SortedDictionary<string, (int Times, double Seconds)> _moments = new(StringComparer.Ordinal);
    private readonly Dictionary<short, float> _hulls = [];
    private long _log;
    private bool _baseGone;

    private void Look()
    {
        var world = Session.World;
        string where = ""; short me = -1, sector = -1; string hullName = "", sectorName = "";
        var bases = new List<(short Id, string Name, float Hull)>();
        lock (Session.Gate)
        {
            if (world.MyShipId is not { } id || !world.Ships.TryGetValue(id, out var ship)) return;
            (me, sector) = (id, ship.SectorId);
            DataHullTypeIGC hull = default;
            bool known = world.MissionCore?.HullTypes.TryGetValue(ship.HullId, out hull) == true;
            hullName = known ? hull.Name : "";
            bool pod = known && (hull.HabmCapabilities & DataHullTypeIGC.HabmLifepod) != 0;
            where = ship.StationId >= 0 ? "hangar" : ship.ParentId >= 0 ? "turret" : pod ? "pod" : "ship";
            if (world.Clusters.TryGetValue(sector, out var cluster)) sectorName = cluster.Name;
            foreach (var s in world.Stations.Values) if (s.SideId == 1) bases.Add((s.StationId, s.Name, world.StationLive.TryGetValue(s.StationId, out var state) ? state.HullFraction : 1f));
        }
        if (where != _where) { _where = where; Say($">> {(where == "ship" ? "in space: " + hullName : where)}"); _sector = -2; }
        if (where is "ship" or "pod" && sector != _sector && sector >= 0) { _sector = sector; Say($">> sector {sector} {sectorName}"); }
        foreach (var (id, name, hull) in bases)
            if (!_hulls.TryGetValue(id, out float before) || before - hull >= 0.1f) { _hulls[id] = hull; if (hull < 0.95f) Say(FormattableString.Invariant($"   enemy base {name} #{id}: hull {hull:P0}")); }
        foreach (short id in _hulls.Keys.Where(k => bases.All(b => b.Id != k)).ToArray()) { _hulls.Remove(id); _baseGone = true; Say($">> enemy base #{id} is gone"); }

        string moment = Lease is { } lease ? lease.Moment.Doing : "(the player flies)";
        if (moment != _moment)
        {
            CloseMoment();
            _moment = moment;
            Say(Lease is { } l ? $"== {(l.Moment.Name == "" ? "" : l.Moment.Name + ": ")}{(moment == "" ? "no moment" : moment)}" : "== the player flies");
        }
        // What Ann sees and hears.
        lock (_ann.Gate)
        {
            string name = _ann.World.Ships.TryGetValue(me, out var seen) ? seen.CharacterName ?? "" : "";
            if (name != _seenName) { _seenName = name; Say($"   Ann reads the name: {name}"); }
            foreach (var chat in _ann.World.Events.ChatsAfter(_chats))
            {
                if (chat.SidSender != me) continue;
                Say($"   Ann hears: \"{chat.Message}\" (voice {chat.VoiceOver})");
                _answers[chat.Message] = _answers.GetValueOrDefault(chat.Message) + 1;
            }
            _chats = _ann.World.Events.ChatSequence;
        }
        Tail();
        if (Now < _nextWing) return;
        _nextWing = Now + 1;
        Wing(me, sector, where);
    }

    /// <summary>The bots' bombers of our side, as the server has them: how many are in the ship's sector, how far, and which way they fly.</summary>
    private void Wing(short me, short sector, string where)
    {
        if (where != "ship") return;
        host.OnSimulation(server =>
        {
            var live = server.Ships.ToList();
            var own = live.FirstOrDefault(l => l.Ship.Id == me);
            if (own is null) return 0;
            var wing = live.Where(l => l.Ship.Id != me && l.Ship.SideId == 0 && l.Ship.StationId is null && l.Ship.Sector is not null && TurretBomber(l.Ship.HullType)).ToList();
            var here = wing.Where(l => l.Ship.Sector == own.Ship.Sector).ToList();
            int crew = live.Count(l => l.Ship.ParentShip == own.Ship);
            float far = here.Count == 0 ? 0 : here.Select(l => (l.Ship.Position - own.Ship.Position).Length()).Order().ElementAt(here.Count / 2);
            int along = here.Count(l => l.Ship.Velocity * own.Ship.Velocity > 0);
            string text = FormattableString.Invariant($"{here.Count} of {wing.Count} bombers of the wing in the sector, {along} on the same course, {crew} gunners aboard");
            if (text != _wing) { _wing = text; Say(FormattableString.Invariant($"   wing: {text}, half of them within {far:F0} m; own speed {own.Ship.Velocity.Length():F0}")); }
            return 0;
        });
    }

    [GeneratedRegex(@"\[hero\]|\[strike\] side=0 finale gather")] private static partial Regex OfInterest();
    private void Tail()
    {
        string path = Path.Combine(host.DirectoryPath, "err.worker-1.log");
        if (!File.Exists(path)) return;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (file.Length <= _log) return;
        file.Seek(_log, SeekOrigin.Begin);
        var bytes = new byte[file.Length - _log];
        file.ReadExactly(bytes);
        int end = Array.LastIndexOf(bytes, (byte)'\n') + 1;
        _log += end;
        foreach (string line in System.Text.Encoding.UTF8.GetString(bytes, 0, end).Split('\n'))
            if (OfInterest().IsMatch(line) && !line.Contains("side=1")) Say("   bots: " + line.Trim());
    }

    private void CloseMoment()
    {
        if (_moment == "\0") { _momentAt = T; return; }
        string name = _moment == "" ? "(no moment)" : _moment;
        var sum = _moments.GetValueOrDefault(name);
        _moments[name] = (sum.Times + 1, sum.Seconds + T - _momentAt);
        _momentAt = T;
    }

    public void Summary()
    {
        CloseMoment();
        Say("WHAT IT DID");
        foreach (var (name, sum) in _moments.OrderByDescending(m => m.Value.Seconds)) Console.WriteLine(FormattableString.Invariant($"    {sum.Times,3}x {sum.Seconds,7:F1} s  {name}"));
    }

    // ── Ann ──
    private void Join()
    {
        _ann.Connect(host.Port, "Ann");
        _ann.SendLogonRequest(new()
        {
            CharacterName = "Ann", FedsrvVer = LogonRequest.MsgVer, ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL",
            MissionPassword = "pw", Time = 1, DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16], SteamID = 72711,
        });
        _ann.WaitForAck(15000);
        _ann.SendPositionReq(0);
    }

    /// <summary>What Ann's map or quick chat sends: a chat to one pilot, with a command and its target.</summary>
    private void Order(string words, short command, IgcObjectType type, short target)
    {
        short to; lock (Session.Gate) to = Session.World.MyShipId!.Value;
        Say($"** Ann orders: {words}");
        _ann.SendChat("", ChatTarget.Individual, to, -1, command, false, target, (short)type, absentMessage: true);
    }
    private PilotOrder? Open => Lease?.OpenOrder;
    private int Answers(string word) => _answers.GetValueOrDefault(word);

    private static bool TurretBomber(DataHullTypeIGC hull) => Showcase.ClassifyHull(hull) == Showcase.HullRole.Bomber && GunnerPolicy.TurretCapacity(hull) > 0;
    private bool InSpace => _where == "ship";

    private IEnumerable<Func<bool>> Script()
    {
        Join();
        yield return () => _ann.World.MyShipId is not null;
        lock (_ann.Gate) _ann.SendPlayerReady(true, _ann.World.MyShipId!.Value);
        yield return () => State == "Flying" && Session.World.Mission?.Stage == MissionStageMessage.StageStarted && Get<bool>("_dockedActive");
        Info("_briefingDismissed").SetValue(game, true);
        _began = Now;
        Check(Get<SkirmishHost?>("_skirmish") is null, "the window knows no skirmish: it is a guest on a server");
        Check(!AiFlies, "off at the start of the battle");

        // The person buys a turret bomber and launches it, then lets go.
        // The window's own shop does it, 35 s after the start: until then gunners can come aboard in the hangar.
        yield return After(8);
        short bomber = host.OnSimulation(server => server.Ships.Where(l => l.Ship.SideId == 0 && TurretBomber(l.Ship.HullType))
            .GroupBy(l => l.Ship.HullType.HullId).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault((short)-1));
        Check(bomber >= 0, $"the hull the bots fly as turret bombers: {bomber}");
        Get<AutoProofPlan>("_autoPlan").LaunchHull = bomber.ToString(System.Globalization.CultureInfo.InvariantCulture);
        yield return Or(() => InSpace, 60);
        Check(InSpace, "bought and launched by the person");
        yield return After(4);
        foreach (var w in PressAiKey()) yield return w;
        Check(AiFlies, "Alt+P gives the ship to the AI, on a server");
        yield return Or(() => _seenName.EndsWith("_bot"), 3);
        Check(_seenName == Me + "_bot", "Ann reads " + _seenName);
        Say($"--- nobody gives an order for {alone:F0} s ---");
        double until = Now + alone;
        _patience = alone + 320;
        // An order now would break off the attack that this part is about: it may finish, for five minutes more.
        yield return () => _baseGone || Now >= until && !(Lease?.Moment.Name is "BombRun" or "BaseKill") || Now >= until + 300;
        yield return After(15);
        Check(AiFlies, "the AI still flies");

        // Orders.
        yield return Or(() => InSpace, 90);
        Say($"brain so far: {Passes()}");
        // To a ship: the server drops "repair" and "capture" for a base before they reach a person (Server.ShipCommands.cs:1655-1658).
        short annShip; lock (_ann.Gate) annShip = _ann.World.MyShipId!.Value;
        Order("repair my ship (without nanites)", OrderChange.CidRepair, IgcObjectType.Ship, annShip);
        yield return Or(() => Answers("Negative.") > 0, 5);
        Check(Answers("Negative.") == 1 && Open?.Command.CommandId != OrderChange.CidRepair, "refused");

        yield return Or(() => Base(1) >= 0, 120);
        short home = Base(0), foe = Base(1);
        Check(foe >= 0, "the side has found the enemy base");
        Order($"go to our base #{home}", OrderChange.CidGoto, IgcObjectType.Station, home);
        yield return Or(() => Open is not null, 5);
        Check(Open is { } a && a.Command.TargetId == home && a.Giver == "Ann", $"taken: {Open?.Text} by {Open?.Giver}");
        yield return Or(() => Answers("Affirmative.") > 0, 3);
        Check(Answers("Affirmative.") == 1, "one spoken answer");
        yield return Or(() => Open is null, 100);
        Say(Open is null ? "the order is done; the AI goes on by itself" : "the order is still open");
        yield return Or(() => InSpace, 60);
        yield return After(5);

        yield return Or(() => InSpace, 60);
        Order($"attack the enemy base #{foe}", OrderChange.CidAttack, IgcObjectType.Station, foe);
        yield return Or(() => Open?.Command.TargetId == foe, 40);
        Check(Open?.Command.TargetId == foe, $"taken: {Open?.Text}");
        yield return After(45);

        Say("** Ann gives 40 orders in 10 seconds, home and away by turns");
        int changes = 0; short last = Open?.Command.TargetId ?? -1;
        for (int i = 0; i < 40; i++)
        {
            short to; lock (Session.Gate) to = Session.World.MyShipId!.Value;
            _ann.SendChat("", ChatTarget.Individual, to, -1, i % 2 == 0 ? OrderChange.CidGoto : OrderChange.CidAttack, false, i % 2 == 0 ? home : foe, (short)IgcObjectType.Station, absentMessage: true);
            yield return After(0.25);
            if (Open is { } now && now.Command.TargetId != last) { last = now.Command.TargetId; changes++; }
        }
        Check(changes <= 3, $"it changed its order {changes} times");
        yield return After(8);

        // Take over with an order open. Holding a key back: the ship is the player's in that frame.
        yield return Or(() => InSpace, 60);
        if (Open is null) { Order($"attack the enemy base #{foe}", OrderChange.CidAttack, IgcObjectType.Station, foe); yield return Or(() => Open is not null, 35); }
        bool had = Open is not null;
        Key(Left, true);
        yield return () => Keyboard.GetState().IsKeyDown(Keys.Left);
        Check(!AiFlies, "one flight key takes the ship back in that frame");
        Key(Left, false);
        bool told; lock (Session.Gate) told = Session.World.Events.Chats.Any(c => c.Message.StartsWith("Open order from Ann"));
        Check(!had || told, "the open order is told: " + (told ? Session.World.Events.Chats.Last(c => c.Message.StartsWith("Open order")).Message : "none"));
        yield return Or(() => _seenName == Me, 3);
        Check(_seenName == Me, "Ann reads " + _seenName);
        yield return After(4);
        Check(!Get<bool>("_autoPilotEngaged"), "nothing of the order is carried out");
        foreach (var w in PressAiKey()) yield return w;
        Check(AiFlies && Open is null, "handed over again, without the old order");
        yield return After(20);
        foreach (var w in Cost()) yield return w;
        Say($"brain: {Passes()}");
        _ann.Dispose();
    }

    /// <summary>The update of a frame in this match, the AI on and off in turns.</summary>
    private IEnumerable<Func<bool>> Cost()
    {
        Info("_frameTelemetry").SetValue(game, _telemetry);
        List<double> on = [], off = [];
        for (int round = 0; round < 4; round++)
            foreach (bool ai in new[] { true, false })
            {
                if (AiFlies != ai) foreach (var w in PressAiKey()) yield return w;
                yield return After(0.4);
                _samples = ai ? on : off;
                yield return After(4);
                _samples = null;
            }
        foreach (var (name, list) in new[] { ("AI on ", on), ("AI off", off) })
        {
            var ms = list.Order().ToArray();
            Say(FormattableString.Invariant($"COST {name}: {ms.Length} frames, update median {ms[ms.Length / 2]:F2} ms, 95 % {ms[(int)(ms.Length * .95)]:F2} ms"));
        }
    }

    private readonly Allegiance.ClientCore.MonoGame.Diagnostics.ClientFrameTelemetry _telemetry = new(null);
    private static readonly FieldInfo UpdateMs = typeof(Allegiance.ClientCore.MonoGame.Diagnostics.ClientFrameTelemetry).GetField("_update", Hidden)!;
    private List<double>? _samples;
    public override void Draw(GameTime gameTime) => _samples?.Add((double)UpdateMs.GetValue(_telemetry)!);

    private string Passes()
    {
        var pilot = Get<Allegiance.Tools.McpSpawner.AiPilot?>("_onlinePilot");
        var ms = pilot?.PassTimes().Order().ToArray() ?? [];
        return ms.Length == 0 ? "no passes" : FormattableString.Invariant($"{ms.Length} passes, median {ms[ms.Length / 2]:F2} ms, 95 % {ms[(int)(ms.Length * .95)]:F2} ms");
    }

    private short Base(short side) { lock (Session.Gate) return Session.World.Stations.Values.Where(s => s.SideId == side).Select(s => s.StationId).DefaultIfEmpty((short)-1).Min(); }
}
