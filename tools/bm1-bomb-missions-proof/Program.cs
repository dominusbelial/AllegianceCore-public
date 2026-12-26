// BM1 — one real local match in the real client window: the player commands one side and touches nothing (with --hands: chooses
// another leader at the second proposal), the AI commands the other. A time line from the server itself: bombers launched, who flew with them, how close they came to
// an enemy base, what they hit, kills. The same program runs on the tree before BM1, where there are no proposals.
// ALLEGIANCE_PLAYER_SETTINGS=<scratch>/player.json xvfb-run -a -s '-screen 0 1280x720x24 -nolisten tcp' \
//   dotnet run --project tools/bm1-bomb-missions-proof --no-build -- --out <directory> [--minutes 14] [--size Epic] [--hands]
//   --prices: what each race's bombers cost     --hud: pictures of the popup, no match     --hangar: the same in the hangar and on the map of a small battle
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework;

string Arg(string flag, string fallback) => Array.IndexOf(args, flag) is >= 0 and var i ? args[i + 1] : fallback;
if (Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS") is not { Length: > 0 } profile || !profile.EndsWith("player.json"))
    throw new InvalidOperationException("Set ALLEGIANCE_PLAYER_SETTINGS to a scratch player.json: this tool must not touch a real profile.");
Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = Proof.Me }.Save();
string output = Path.GetFullPath(Arg("--out", ".scratch/bm1"));
Directory.CreateDirectory(output);
if (args.Contains("--prices")) { Prices.Print(); return 0; }
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
if (args.Contains("--hud")) { HudPictures.Run(output, content, int.Parse(Arg("--width", "1280")), int.Parse(Arg("--height", "720"))); return 0; }
Environment.SetEnvironmentVariable(SkirmishOptions.SideEnvVar, "0");
var log = new Log(Path.Combine(output, "match.log"));
using var game = new Game1(new Game1.LaunchOptions { Intro = true, PlayerName = Proof.Me, WindowWidth = 1280, WindowHeight = 720 });
game.Content.RootDirectory = content;
var proof = new Proof(game, log, double.Parse(Arg("--minutes", "14"), System.Globalization.CultureInfo.InvariantCulture), Enum.Parse<SkirmishSize>(Arg("--size", "Epic")), args.Contains("--hands")) { Pictures = args.Contains("--hangar") ? output : null };
game.Components.Add(proof);
try { game.Run(); } catch (Exception ex) { log.Say("STOPPED: " + ex); }
proof.Summary();
return proof.Finished ? 0 : 1;

static class Prices
{
    public static void Print()
    {
        var core = Allegiance.Tools.McpSpawner.Catalog.RepresentativeCore();
        foreach (var hull in core.HullTypes.Values.Where(h => h.Name.Contains("Bomb", StringComparison.OrdinalIgnoreCase)).OrderBy(h => h.HullId))
            Console.WriteLine($"{hull.HullId,4} {hull.Name,-24} price {hull.Price}");
    }
}

/// <summary>Everything the game prints goes to the file; what a time line needs is also said here.</summary>
sealed class Log : TextWriter
{
    private readonly TextWriter _out = Console.Out;
    private readonly StreamWriter _file;
    private readonly StringBuilder _line = new();
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    public readonly ConcurrentQueue<string> Lines = new();
    public double Zero;
    public Log(string path) { _file = new StreamWriter(path) { AutoFlush = true }; Console.SetOut(this); }
    public double Now => _watch.Elapsed.TotalSeconds;
    public double T => Now - Zero;
    public override Encoding Encoding => Encoding.UTF8;
    public void Say(string text) { lock (_line) { string s = FormattableString.Invariant($"[bm1] {T,6:F1} s  {text}"); _out.WriteLine(s); _file.WriteLine(s); } }
    public override void Write(char value) { lock (_line) { if (value == '\n') Flushed(); else if (value != '\r') _line.Append(value); } }
    public override void Write(string? value) { lock (_line) foreach (char c in value ?? "") Write(c); }
    public override void WriteLine(string? value) { lock (_line) { _line.Append(value); Flushed(); } }
    private void Flushed()
    {
        string s = _line.ToString(); _line.Clear();
        _file.WriteLine(s);
        if (s.Contains("[bomb-run]") || s.Contains("Bomb run on") || s.Contains("[queuedcmd]") && s.Contains("Station")) Lines.Enqueue(s);
    }
}

sealed partial class Proof(Game1 game, Log log, double minutes, SkirmishSize size, bool hands) : DrawableGameComponent(game)
{
    public const string Me = "BM1Pilot";
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const float Near = 3000f;
    private IEnumerator<Func<bool>>? _script;
    private double _nextLook, _stage;
    public bool Finished { get; private set; }

    private static FieldInfo Info(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Info(name).GetValue(game)!;
    private object? Call(string name, params object?[] args) => typeof(Game1).GetMethods(Hidden).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(game, args);
    private ConnectionSession Session => Get<ConnectionSession>("_session");
    private SkirmishHost? Host => Get<SkirmishHost?>("_skirmish");
    private string State => Get<object>("_state").ToString()!;

    /// <summary>One bomber from its launch to its end.</summary>
    private sealed class Sortie
    {
        public string Name = "", Hull = "";
        public short Side;
        public double Launched, Ended = -1, Closest = double.MaxValue, ClosestAt, AtBaseWith = -1, AtBaseBombers;
        public double With30 = -1, Bombers30, Gunners30;
        public float BaseDamage;
        public bool Reached;
        public string End = "";
    }
    private readonly Dictionary<short, Sortie> _flying = [];
    private readonly List<Sortie> _sorties = [];
    private readonly Dictionary<short, float> _hulls = [];
    private readonly Dictionary<short, long> _baseDamageBy = [];
    private readonly double[] _damage = new double[2];
    private readonly ConcurrentQueue<(short By, short Side, float Amount)> _hits = new();
    private readonly ConcurrentQueue<string> _killed = new();
    private readonly int[] _launches = new int[2];
    private readonly HashSet<short> _wasFlying = [];
    private readonly int[] _kills = new int[2];
    private bool _hooked, _over;

    public override void Update(GameTime gameTime)
    {
        _script ??= Script().GetEnumerator();
        if (_stage > 0 && log.Now >= _nextLook) { _nextLook = log.Now + .5; Look(); }
        while (log.Lines.TryDequeue(out var line)) log.Say("   " + line);
        if (_stage > 0) { Bots(); if (hands) Hands(); }
        if (_stage == 0 && log.Now > 240) throw new TimeoutException($"stuck in {State}: {Get<string>("_skirmishError")}");
        if (_script.Current is { } ready && !ready()) return;
        if (!_script.MoveNext()) { Finished = true; game.Exit(); }
    }

    private IEnumerable<Func<bool>> Script()
    {
        yield return () => State == "Intro" && log.Now > 2;
        Call("BeginSkirmish", new SkirmishOptions
        {
            Size = size, Commander = SkirmishCommander.You, TechMode = "unlocked", Speed = SkirmishSpeed.Showcase, Start = SkirmishStart.Hangar, StartCountdownSeconds = 5,
            MapGen = new() { Type = "SingleRing", MapSize = 1, Seed = 923 },
        }, Me);
        yield return () => Host is not null && Session.Connected;
        yield return () => State == "Flying" && Session.World.Mission?.Stage == Allegiance.Core.Wire.MissionStageMessage.StageStarted;
        Info("_briefingDismissed").SetValue(game, true);
        log.Zero = log.Now;
        _stage = 1;
        log.Say($"the match runs: {SkirmishOptions.TeamSizeOf(size)} a side; the player commands side 0 from the hangar, the AI commands side 1");
        if (Pictures is not null) { yield return () => log.T >= 4; Photograph(); yield break; }
        yield return () => _over || log.T >= minutes * 60;
    }

    private static bool Bomber(DataHullTypeIGC hull) => Allegiance.Tools.McpSpawner.Showcase.ClassifyHull(hull) == Allegiance.Tools.McpSpawner.Showcase.HullRole.Bomber;

    /// <summary>What a person does with the popup; the tree before BM1 has none.</summary>
    partial void Hands();
    /// <summary>What the bot programs write about the missions.</summary>
    partial void Bots();
    /// <summary>Where pictures of the popup in the hangar go; null: a match.</summary>
    public string? Pictures { get; init; }
    partial void Photograph();

    private void Look()
    {
        if (Host is not { } host) return;
        if (!_hooked)
        {
            _hooked = true;
            host.OnSimulation(s =>
            {
                var damaged = s.Host.StationDamaged;
                s.Host.StationDamaged = (station, by, type, amount) => { if (by is Ship ship) _hits.Enqueue((ship.Id, station.SideId, amount)); damaged?.Invoke(station, by, type, amount); };
                var gone = s.Host.StationKilled;
                s.Host.StationKilled = (station, by) => { _killed.Enqueue($"base {station.Data.Name} of side {station.SideId} destroyed by {(by as Ship)?.Name ?? "?"}"); gone?.Invoke(station, by); };
                return 0;
            });
        }
        host.OnSimulation(s => { See(s); return 0; });
        while (_killed.TryDequeue(out var text)) log.Say(">> " + text);
        lock (Session.Gate) _over |= Session.World.GameOverResult is not null;
        if (_over) log.Say(">> the match is over");
    }

    private void See(Allegiance.Server.Server server)
    {
        double now = log.T;
        var live = server.Ships.Select(l => l.Ship).ToList();
        var byId = live.ToDictionary(s => s.Id);
        var bases = server.Missions[0].Sectors.SelectMany(s => s.StationRuntimes.Select(r => (Sector: s, Station: r))).ToList();
        for (int side = 0; side < 2; side++) _kills[side] = server.Missions[0].Sides[side].Kills;
        while (_hits.TryDequeue(out var hit))
        {
            if (byId.GetValueOrDefault(hit.By) is not { } by) continue;
            by = by.ParentShip as Ship ?? by;
            if (by.SideId is not (0 or 1) || by.SideId == hit.Side) continue;
            _damage[by.SideId.Value] += hit.Amount;
            if (_flying.TryGetValue(by.Id, out var sortie)) sortie.BaseDamage += hit.Amount;
        }
        foreach (var ship in live)
        {
            if (ship.SideId is not (0 or 1) || ship.IsNpc) continue;
            bool flies = ship.StationId is null && ship.Sector is not null && ship.ParentShip is null && !ship.Dead;
            if (flies && _wasFlying.Add(ship.Id)) _launches[ship.SideId.Value]++;
            if (!flies) _wasFlying.Remove(ship.Id);
            bool bomber = flies && Bomber(ship.HullType);
            if (!_flying.TryGetValue(ship.Id, out var run))
            {
                if (!bomber) continue;
                _flying[ship.Id] = run = new() { Name = Allegiance.Core.Identity.BotPilotNames.Shown(ship.Name), Hull = ship.HullType.Name, Side = ship.SideId.Value, Launched = now };
                _sorties.Add(run);
            }
            if (!bomber)
            {
                run.Ended = now;
                run.End = ship.StationId is not null ? "docked" : "lost";
                _flying.Remove(ship.Id);
                if (run.Reached) log.Say(FormattableString.Invariant($"   {run.Name} (side {run.Side}) {run.End} after {now - run.Launched:F0} s, {run.BaseDamage:F0} damage to bases"));
                continue;
            }
            int Friends(bool bombers) => live.Count(o => o.Id != ship.Id && o.SideId == ship.SideId && o.Sector == ship.Sector && o.StationId is null && o.ParentShip is null && !o.Dead
                && Bomber(o.HullType) == bombers && (o.Position - ship.Position).Length() < Near);
            if (run.With30 < 0 && now - run.Launched >= 30) (run.With30, run.Bombers30, run.Gunners30) = (Friends(false), Friends(true), live.Count(o => o.ParentShip == ship));
            foreach (var (sector, station) in bases)
            {
                if (sector != ship.Sector || station.SideId == ship.SideId) continue;
                double far = (station.Center - ship.Position).Length();
                if (far < run.Closest) (run.Closest, run.ClosestAt) = (far, now);
                if (run.Reached || far > 6000) continue;
                run.Reached = true;
                (run.AtBaseWith, run.AtBaseBombers) = (Friends(false), Friends(true));
                log.Say(FormattableString.Invariant($"   {run.Name} (side {run.Side}, {run.Hull}) is {far:F0} m from {station.Data.Name}, {now - run.Launched:F0} s after its launch, with {run.AtBaseWith} others and {run.AtBaseBombers} bombers near"));
            }
        }
        foreach (short id in _flying.Keys.Where(k => !byId.ContainsKey(k)).ToArray()) { _flying[id].Ended = now; _flying[id].End = "lost"; _flying.Remove(id); }
        foreach (var (_, station) in bases)
        {
            float hull = station.ArmorFraction;
            if (!_hulls.TryGetValue(station.StationId, out float before) || MathF.Abs(before - hull) >= .1f)
            {
                _hulls[station.StationId] = hull;
                if (hull < .95f) log.Say(FormattableString.Invariant($"   base {station.Data.Name} of side {station.SideId}: hull {hull:P0}"));
            }
        }
    }

    public void Summary()
    {
        log.Say("SUMMARY");
        for (short side = 0; side < 2; side++)
        {
            var mine = _sorties.Where(s => s.Side == side).ToList();
            var there = mine.Where(s => s.Reached).ToList();
            double Mean(IEnumerable<double> of) => of.Where(v => v >= 0).DefaultIfEmpty(0).Average();
            log.Say(FormattableString.Invariant($"side {side}: {_kills[side]} kills, {_launches[side]} launches, {mine.Count} bomber sorties, {there.Count} came within 6000 m of an enemy base, {_damage[side]:F0} damage to enemy bases; 30 s after launch on average {Mean(mine.Select(s => s.With30)):F1} others, {Mean(mine.Select(s => s.Bombers30)):F1} bombers, {Mean(mine.Select(s => s.Gunners30)):F1} gunners; at the base {Mean(there.Select(s => s.AtBaseWith)):F1} others, {Mean(there.Select(s => s.AtBaseBombers)):F1} bombers"));
        }
        foreach (var s in _sorties.OrderBy(s => s.Launched))
            log.Say(FormattableString.Invariant($"  sortie side {s.Side} {s.Name,-22} {s.Hull,-18} launched {s.Launched,5:F0} {(s.Ended < 0 ? "still flying" : $"{s.End} {s.Ended,5:F0}"),-14} closest {(s.Closest > 1e6 ? "-" : s.Closest.ToString("F0")),6} m, damage {s.BaseDamage,6:F0}, with {s.With30:F0}/{s.Bombers30:F0}/{s.Gunners30:F0}"));
    }
}
