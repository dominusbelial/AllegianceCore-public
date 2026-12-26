// AP1 — the AI pilot in the real client window and one real offline skirmish: the key as the window system delivers it, a time line of
// what the bot does with the player's ship and which key moments it flies, one press from every panel, pictures of the HUD line, the cost of a frame, random hand-overs in the real flight frame,
// and the end of the battle. One bot match per run.
// ALLEGIANCE_PLAYER_SETTINGS=<scratch>/player.json ALLEGIANCE_SKIRMISH_SIDE=0 xvfb-run -a -s '-screen 0 1280x720x24 -nolisten tcp' \
//   dotnet run --project tools/ap1-pilot-proof --no-build -- --out <directory> [--lives 2] [--minutes 14] [--swaps 1000]
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

string Arg(string flag, string fallback) => Array.IndexOf(args, flag) is >= 0 and var i ? args[i + 1] : fallback;
if (Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS") is not { Length: > 0 } profile || !profile.EndsWith("player.json"))
    throw new InvalidOperationException("Set ALLEGIANCE_PLAYER_SETTINGS to a scratch player.json: this tool must not touch a real profile.");
Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = "AP1Pilot" }.Save();
string output = Path.GetFullPath(Arg("--out", ".scratch/ap1"));
Directory.CreateDirectory(output);
string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
string local = Path.Combine(AppContext.BaseDirectory, "Content");
if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
if (args.Contains("--hud")) { HudPictures.Run(output, content); return 0; }
using var game = new Game1(new Game1.LaunchOptions { Intro = true, PlayerName = "AP1Pilot", WindowWidth = 1280, WindowHeight = 720 });
game.Content.RootDirectory = content;
var proof = new Proof(game, output, int.Parse(Arg("--lives", "2")), double.Parse(Arg("--minutes", "14"), CultureInfo.InvariantCulture), int.Parse(Arg("--swaps", "1000")));
game.Components.Add(proof);
game.Run();
Console.WriteLine($"[ap1] {(proof.Failures == 0 && proof.Finished ? "PASSED" : "FAILED")}: {proof.Failures} failures");
return proof.Finished && proof.Failures == 0 ? 0 : 1;

/// <summary>Counts what the client sends, by message number.</summary>
sealed class Counting(ITransport inner) : ITransport
{
    public readonly long[] Sent = new long[512];
    /// <summary>Ship updates without a pose: a bot's plain controls. Same number as the player's poses, but the time is always 0.</summary>
    public long Plain;
    public string ProtocolName => inner.ProtocolName;
    public bool IsConnected => inner.IsConnected;
    public ConnectionId LocalId => inner.LocalId;
    public ushort BoundPort => inner.BoundPort;
    public void Host(ushort port = 0) => inner.Host(port);
    public void Join(string address, ushort port, string playerName) => inner.Join(address, port, playerName);
    public void Shutdown() => inner.Shutdown();
    private void Note(ReadOnlySpan<byte> packet)
    {
        for (int at = 0; at + 4 <= packet.Length - 4;)   // messages, then the checksum
        {
            int size = BitConverter.ToUInt16(packet[at..]), id = BitConverter.ToUInt16(packet[(at + 2)..]);
            if (id < Sent.Length) Interlocked.Increment(ref Sent[id]);
            if (id == ShipUpdate.Fmid && BitConverter.ToUInt32(packet[(at + 4)..]) == 0) Interlocked.Increment(ref Plain);
            if (size <= 0) break;
            at += size;
        }
    }
    public void Send(ConnectionId to, ReadOnlySpan<byte> data, bool guaranteed) { Note(data); inner.Send(to, data, guaranteed); }
    public void SendCoalescing(ConnectionId to, ReadOnlySpan<byte> data, int key) { Note(data); inner.SendCoalescing(to, data, key); }
    public void SendGuaranteedCoalescing(ConnectionId to, ReadOnlySpan<byte> data, int key) { Note(data); inner.SendGuaranteedCoalescing(to, data, key); }
}

sealed class Proof(Game1 game, string output, int lives, double minutes, int swaps) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly Dictionary<string, FieldInfo> _fields = [];
    private IEnumerator<Func<bool>>? _script;
    private double _since, _patience = 180;
    private string? _shot;
    private Counting? _wire;
    private readonly Allegiance.ClientCore.MonoGame.Diagnostics.ClientFrameTelemetry _telemetry = new(null);
    private readonly FieldInfo _updateMs = typeof(Allegiance.ClientCore.MonoGame.Diagnostics.ClientFrameTelemetry).GetField("_update", Hidden)!;
    private long _lastBytes = -1, _lastAll;
    private List<(double Ms, long Bytes, long All)>? _samples;
    public bool Finished { get; private set; }
    public int Failures { get; private set; }

    private FieldInfo Info(string name) => _fields.TryGetValue(name, out var f) ? f : _fields[name] = typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Info(name).GetValue(game)!;
    private ConnectionSession Session => Get<ConnectionSession>("_session");
    private SkirmishHost? Host => Get<SkirmishHost?>("_skirmish");
    private PilotLease? Lease => Get<PilotLease?>("_aiPilot");
    private bool BotFlies => Lease is not null;
    private string State => Get<object>("_state").ToString()!;
    private double Now => _watch.Elapsed.TotalSeconds;
    private void Say(string text) => Console.WriteLine($"[ap1] {Now,6:F1}s {text}");
    private void Check(bool ok, string what) { if (!ok) Failures++; if (!ok || !_quiet) Say((ok ? "ok   " : "FAIL ") + what); }
    private bool _quiet;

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
    private static readonly (int Scan, int Sym, Keys Key) Enter = (40, 13, Keys.Enter), Down = (81, 0x40000051, Keys.Down), Left = (80, 0x40000050, Keys.Left),
        F2 = (59, 0x4000003B, Keys.F2), W = (26, 119, Keys.W), Boost = (225, 0x400000E1, Keys.LeftShift), Alt = (226, 0x400000E2, Keys.LeftAlt), P = (19, 112, Keys.P);
    private static void Key((int Scan, int Sym, Keys) key, bool down)
    {
        var e = new KeyEvent { Type = down ? 0x300u : 0x301u, State = down ? (byte)1 : (byte)0, Scancode = key.Scan, Sym = key.Sym };
        if (SDL_PushEvent(ref e) != 1) throw new InvalidOperationException("SDL took no key");
    }
    private IEnumerable<Func<bool>> Press((int, int, Keys) key)
    {
        Key(key, true); yield return After(0.12);
        Key(key, false); yield return After(0.12);
    }
    private IEnumerable<Func<bool>> PressAiKey()
    {
        Key(Alt, true); Key(P, true); yield return After(0.12);
        Key(Alt, false); yield return After(0.05);          // the modifier first, as hands do
        Key(P, false); yield return After(0.05);
    }

    public override void Update(GameTime gameTime)
    {
        _script ??= Script().GetEnumerator();
        if (State == "Flying") Look();
        if (Now - _since > _patience) throw new TimeoutException($"stuck in {State}: {Get<string>("_skirmishError")}");
        if (_script.Current is { } ready && !ready()) return;
        _since = Now;
        if (!_script.MoveNext()) { Finished = true; game.Exit(); }
    }

    // ── the time line ──
    private string? _moment;
    private readonly List<(double At, string Name, string Where)> _moments = [];

    /// <summary>Every moment with its length, and the longest time in space without one.</summary>
    private void Moments()
    {
        double end = Now - _began, gap = 0;
        Say("MOMENTS (seconds since the hand-over, length)");
        var sums = new SortedDictionary<string, (int Times, double Seconds)>(StringComparer.Ordinal);
        for (int i = 0; i < _moments.Count; i++)
        {
            var (at, name, where) = _moments[i];
            double length = (i + 1 < _moments.Count ? _moments[i + 1].At : end) - at;
            string label = name == "" ? $"(none, {where})" : where == "pod" ? name + " (pod)" : name;
            if (name == "" && where is "ship" or "") gap = Math.Max(gap, length);
            Console.WriteLine(FormattableString.Invariant($"    {at,7:F1}  {length,6:F1}  {label}"));
            var sum = sums.GetValueOrDefault(label);
            sums[label] = (sum.Times + 1, sum.Seconds + length);
        }
        foreach (var (name, sum) in sums) Console.WriteLine(FormattableString.Invariant($"    total {name,-28} {sum.Times,3}x {sum.Seconds,7:F1} s"));
        Say(FormattableString.Invariant($"longest time in space without a moment: {gap:F1} s"));
    }

    // ── one press from everywhere ──
    private IEnumerable<Func<bool>> Tour()
    {
        void Set(string name, object? value) => Info(name).SetValue(game, value);
        void Do(string name, params object?[] with) => typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, with);
        (string Place, Action Open, Func<bool> Closed)[] places =
        [
            ("chat line", () => Do("SetComposeState", NativeComposeState.Chat), () => !Get<bool>("_chatActive")),
            ("quick chat", () => Do("OpenQuickChat"), () => !Get<bool>("_qcMenuOpen")),
            ("Escape menu", () => Do("ToggleMainMenu"), () => !Get<bool>("_mainMenuVisible")),
            ("Options panel", () => Set("_graphicsSettingsVisible", true), () => !Get<bool>("_graphicsSettingsVisible")),
            ("Controls", () => Do("ToggleKeyBindings"), () => !Get<bool>("_keyBindVisible")),
            ("help", () => Set("_helpVisible", true), () => !Get<bool>("_helpVisible")),
            ("credits", () => Set("_creditsVisible", true), () => !Get<bool>("_creditsVisible")),
            ("investment", () => Set("_investActive", true), () => !Get<bool>("_investActive")),
            ("map", () => Set("_minimapExpanded", true), () => true),
            ("score", () => Set("_scoreboardVisible", true), () => true),
            ("paused battle", () => Do("ToggleSkirmishPause"), () => !Host!.Paused),
        ];
        foreach (var (place, open, closed) in places)
        {
            if (BotFlies) foreach (var w in PressAiKey()) yield return w;
            Check(!BotFlies, $"the player flies before: {place}");
            open();
            yield return After(place == "paused battle" ? 1.0 : 0.25);
            if (place == "paused battle") Check(Host!.Paused, "the battle is paused");
            Key(Alt, true); Key(P, true);
            yield return () => Keyboard.GetState().IsKeyDown(Keys.P);
            Check(BotFlies, $"one press hands over from: {place}");
            Key(P, false); Key(Alt, false);
            yield return After(0.6);
            Check(closed() && BotFlies, $"and it does not wait: {place}");
            Set("_minimapExpanded", false); Set("_scoreboardVisible", false);
        }
    }

    private short? _target; private int _sector = int.MinValue, _frames; private bool _firing;
    private double _fireSaid = -99;
    private int _launches, _deaths, _docks, _lifeFire;
    private string _where = "";
    private readonly List<string> _events = [];
    private void Event(string text) { _events.Add($"{Now - _began,6:F1} s  {text}"); Say(">> " + text); }
    private double _began;

    private void Look()
    {
        _frames++;
        var world = Session.World;
        string where; short sector = -1; string? sectorName = null;
        lock (Session.Gate)
        {
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var ship)) return;
            bool pod = ship.HullId == Get<object?>("_shopCatalog").Pod(ship.HullId);
            where = ship.StationId >= 0 ? "hangar" : ship.ParentId >= 0 ? "turret" : pod ? "pod" : "ship";
            sector = ship.SectorId;
            if (world.Clusters.TryGetValue(sector, out var cluster)) sectorName = cluster.Name;
        }
        if (_began == 0) return;
        if (where != _where)
        {
            string from = _where;
            _where = where;
            if (where == "ship" && from != "") { _launches++; _lifeFire = 0; }
            if (where == "pod") _deaths++;
            if (where == "hangar") _docks++;
            Event(where switch
            {
                "hangar" => $"in the hangar (docked {_docks}x), screen docked={Get<bool>("_dockedActive")}",
                "pod" => $"shot down: in the pod ({_deaths}x)",
                "ship" => from == "" ? "flying" : $"LAUNCHED ({_launches}x)",
                _ => where,
            });
        }
        if (where != "hangar" && sector != _sector && sector >= 0) { _sector = sector; Event($"sector {sector} {sectorName}"); }
        if (Lease is not { } lease) return;
        if (lease.Moment.Name != _moment)
        {
            _moments.Add((Now - _began, lease.Moment.Name, where));
            _moment = lease.Moment.Name;
            Event(_moment == "" ? "-- no moment" : $"== {_moment}: {lease.Moment.Doing}");
        }
        if (lease.Target != _target) { _target = lease.Target; if (_target is { } t && where == "ship") Say($"   target {t}"); }
        bool fire = (Get<OwnShipSimulator>("_ownSim").StateM & ShipControlState.WeaponsMask) != 0 && where == "ship";
        if (fire && !_firing) { _lifeFire++; if (Now - _fireSaid > 8) { _fireSaid = Now; Event($"fires at {_target}"); } }
        _firing = fire;
    }

    public override void Draw(GameTime gameTime)
    {
        double ms = (double)_updateMs.GetValue(_telemetry)!;
        long bytes = GC.GetAllocatedBytesForCurrentThread(), all = GC.GetTotalAllocatedBytes(false);
        if (_lastBytes >= 0) _samples?.Add((ms, bytes - _lastBytes, all - _lastAll));
        (_lastBytes, _lastAll) = (bytes, all);   // the telemetry starts its sum again after every picture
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

    private Func<bool> After(double seconds) { double until = Now + seconds; return () => Now >= until; }

    private IEnumerable<Func<bool>> Shots(string name)
    {
        foreach (string skin in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
        {
            Get<HudSettings>("_hudSettings").Style = skin == HudSkinIds.Modern ? HudStyle.Modern : HudStyle.Classic;
            Get<ScreenSkinRegistry>("_screenSkins").Publish(skin, false);
            yield return After(0.4);
            _shot = Path.Combine(output, $"{name}_{skin}.jpg");
            yield return () => _shot is null;
        }
    }

    private bool Airborne => State == "Flying" && Session is var s && s.World.MyShipId is { } me
        && s.World.Ships.TryGetValue(me, out var ship) && ship.StationId < 0 && ship.Latest is not null;

    private IEnumerable<Func<bool>> Script()
    {
        yield return () => State == "Intro" && Now > 2;
        foreach (var w in Press(Down)) yield return w;
        foreach (var w in Press(Enter)) yield return w;
        yield return () => Host is not null && Session.Connected;
        var transport = typeof(ConnectionSession).GetField("_transport", Hidden)!;
        yield return () => State == "Flying" && Airborne;
        lock (Session.Gate) transport.SetValue(Session, _wire = new Counting((ITransport)transport.GetValue(Session)!));
        Info("_briefingDismissed").SetValue(game, true);
        Info("_frameTelemetry").SetValue(game, _telemetry);
        Say($"in space, bots in their own program = {!Host!.InProcessBots}, frame {_frames}");
        Check(!BotFlies, "off at the start of the battle");
        yield return After(2);

        foreach (var w in PressAiKey()) yield return w;
        Check(BotFlies, "Alt+P gives the ship to the bot");
        Check(!Get<bool>("_pilotInfoVisible"), "and letting go of Alt first opens nothing");
        _began = Now;
        yield return After(1.5);
        foreach (var w in Shots("flight")) yield return w;
        foreach (var w in Cost()) yield return w;
        foreach (var w in Tour()) yield return w;
        foreach (var w in Press(F2)) yield return w;
        Check(BotFlies && Get<bool>("_directorActive"), "F2 starts the director and the bot flies on");

        _moments.Clear(); _moment = null;   // from here on nobody touches a key, but for one press off and on in each place
        var tried = new HashSet<string>();
        double pictureAt = Now + 8;
        double end = _began + minutes * 60; bool hangar = false;
        long ours = _wire!.Plain, poses = _wire.Sent[ShipUpdate.Fmid]; double from = Now;
        while (Now < end && _launches < lives)
        {
            _patience = 200;
            if (!hangar && _where == "hangar") { hangar = true; foreach (var w in Shots("hangar")) yield return w; }
            if (tried.Add(_where))
            {
                string place = _where;
                foreach (var w in PressAiKey()) yield return w;
                Check(!BotFlies, $"taken back in: {place}");
                foreach (var w in PressAiKey()) yield return w;
                Check(BotFlies, $"handed over again in: {place}");
                if (place != "hangar") foreach (var w in Press(F2)) yield return w;
                else Info("_aiWatchDirector").SetValue(game, true);   // chosen before it docked
            }
            if (_launches > 0 && _where == "ship" && tried.Add("director again"))
            {
                yield return After(12);
                if (_where == "ship") Check(Get<bool>("_directorActive") && BotFlies, "after the launch the director is back without a key");
            }
            if (Now > pictureAt && _where == "ship" && Lease is { Moment.Name: { Length: > 0 } name } && tried.Add("picture " + name))
            {
                pictureAt = Now + 5;
                foreach (var w in Shots($"moment_{name}")) yield return w;
            }
            yield return After(0.2);
            if (Session.World.GameOverResult is not null) { Say("the battle ended by itself"); break; }
            if (!BotFlies) { Check(false, "the bot still flies"); break; }
        }
        yield return After(20);
        Check(_launches >= Math.Min(lives, 1), $"launched again {_launches} times by itself (deaths {_deaths}, hangar {_docks})");
        Check(_wire.Plain == ours, "not one plain control message beside the poses");
        Say($"sent while the bot flew: poses {_wire.Sent[ShipUpdate.Fmid] - poses} in {Now - from:F0} s, plain controls {_wire.Plain - ours}, missiles {_wire.Sent[70]}, "
            + $"expendables {_wire.Sent[71]}, orders {_wire.Sent[OrderChange.Fmid]}, chat {_wire.Sent[ChatMessage.Fmid]}");
        Passes("over the whole time");
        Moments();
        Say("TIME LINE (seconds since the hand-over)");
        foreach (string e in _events) Console.WriteLine("    " + e);

        if (Session.World.GameOverResult is not null) { Check(!BotFlies, "off at game over"); yield break; }
        foreach (var w in Swap()) yield return w;

        // The end of the battle ends it.
        if (!BotFlies) foreach (var w in PressAiKey()) yield return w;
        Check(BotFlies, "on again before the end");
        var server = typeof(SkirmishHost).GetField("_server", Hidden)!.GetValue(Host)!;
        lock (typeof(SkirmishHost).GetField("_simGate", Hidden)!.GetValue(Host)!)
            server.GetType().GetMethod("DeclareGameOver", Hidden)!.Invoke(server, [((Allegiance.Server.Server)server).Missions[0], (short)0, "AP1 forced conquest"]);
        yield return () => Session.World.GameOverResult is not null;
        yield return After(0.3);
        Check(!BotFlies, "off at game over");
        Check(!File.ReadAllText(Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS")!).Contains("aiPilot", StringComparison.OrdinalIgnoreCase), "the profile knows nothing of it");
        foreach (var w in PressAiKey()) yield return w;
        Check(!BotFlies, "and the key does not start it on the result screen");
    }

    // ── what it costs ──
    private IEnumerable<Func<bool>> Cost()
    {
        List<(double, long, long)> on = [], off = [];
        for (int round = 0; round < 6; round++)
        {
            foreach (bool bot in new[] { true, false })
            {
                if (BotFlies != bot) foreach (var w in PressAiKey()) yield return w;
                yield return After(0.3);
                _samples = bot ? on : off;
                yield return After(3.5);
                _samples = null;
            }
        }
        foreach (var w in PressAiKey()) yield return w;
        Check(BotFlies, "the bot has the ship again");
        foreach (var (name, list) in new[] { ("AI on ", on), ("AI off", off) })
        {
            var ms = list.Select(s => s.Item1).Order().ToArray();
            var own = list.Select(s => s.Item2).Order().ToArray();
            var all = list.Select(s => s.Item3).Order().ToArray();
            Say($"COST {name}: {ms.Length} frames, update median {ms[ms.Length / 2]:F2} ms, 95 % {ms[(int)(ms.Length * .95)]:F2} ms; "
                + $"allocated per frame on the game's thread median {own[own.Length / 2] / 1024.0:F1} KB, 95 % {own[(int)(own.Length * .95)] / 1024.0:F1} KB; all threads median {all[all.Length / 2] / 1024.0:F0} KB");
        }
        Passes("in these rounds");
    }

    private void Passes(string when)
    {
        var passes = Host!.AiPilot!.PassTimes().Order().ToArray();
        if (passes.Length > 0) Say($"BRAIN {when}: {passes.Length} passes on its own thread, median {passes[passes.Length / 2]:F2} ms, 95 % {passes[(int)(passes.Length * .95)]:F2} ms, longest {passes[^1]:F1} ms");
    }

    // ── random hand-overs in the real frame ──
    private IEnumerable<Func<bool>> Swap()
    {
        var random = new Random(1225);
        var order = typeof(PilotLease).GetField("_order", Hidden)!;
        int handed = 0, back = 0, late = 0, both = 0, its = 0, mine = 0;
        var places = new Dictionary<string, int>();
        (int, int, Keys Key)[] hands = [Left, W, Boost];
        _quiet = true;
        _patience = 200;
        yield return () => _where == "ship";   // begin in the ship, not in the pod of the last fight
        _patience = 30;
        double until = Now + 240;
        long plain = _wire!.Plain;
        var recent = new Queue<object?>();
        while (handed < swaps && Now < until)
        {
            if (!BotFlies)
            {
                Key(Alt, true); Key(P, true);
                yield return () => Keyboard.GetState().IsKeyDown(Keys.P);
                Check(BotFlies, "handed over in the frame of the key");
                Key(P, false); Key(Alt, false);
                yield return () => !Keyboard.GetState().IsKeyDown(Keys.P);
                handed++;
                places[_where] = places.GetValueOrDefault(_where) + 1;
            }
            for (int i = random.Next(8); i > 0; i--)
            {
                yield return Next();
                // The ship flies what the bot ordered last or just before that, or holds its course while the bot is silent.
                if (Lease is not { } lease) { recent.Clear(); continue; }
                if (order.GetValue(lease) is { } now && (recent.Count == 0 || !ReferenceEquals(recent.Last(), now))) recent.Enqueue(now);
                if (recent.Count > 3) recent.Dequeue();
                if (_where is not ("ship" or "pod") || recent.Count == 0) continue;
                var sent = Get<ControlData>("_lastSentControls");
                its++;
                bool held = sent.Yaw == 0f && sent.Pitch == 0f && sent.Roll == 0f;
                if (!held && !recent.Any(o => ((ControlData)o!.GetType().GetProperty("Controls")!.GetValue(o)!).Equals(sent)))
                { both++; if (both < 5) Say($"FAIL the ship flies {sent}, the bot ordered something else"); }
            }
            recent.Clear();
            var key = hands[random.Next(hands.Length)];
            Key(key, true);
            yield return () => Keyboard.GetState().IsKeyDown(key.Key);
            back++;
            if (BotFlies) late++;
            if (_where is "ship" or "pod" && !Get<bool>("_dockedActive"))
            {
                mine++;
                var c = Get<ControlData>("_lastSentControls");
                bool pure = key.Key == Keys.Left ? MathF.Abs(c.Yaw) == 1f && c.Pitch == 0f && c.Roll == 0f : c.Yaw == 0f && c.Pitch == 0f && c.Roll == 0f;
                if (!pure) { both++; if (both < 5) Say($"FAIL {key.Key}: {c}"); }
            }
            Key(key, false);
            yield return () => !Keyboard.GetState().IsKeyDown(key.Key);
        }
        _quiet = false;
        Check(handed >= swaps, $"{handed} hand-overs and {back} take-overs in the real frame: {string.Join(", ", places.Select(p => $"{p.Key} {p.Value}"))}");
        Check(late == 0, $"taken back in the very frame of the key ({late} late)");
        Check(both == 0 && its > 0 && mine > 0, $"no frame with the controls of both ({its} frames of the bot, {mine} of the player looked at)");
        Check(_wire.Plain == plain, "no plain control message");
    }

    private Func<bool> Next() { int at = _frames; return () => _frames > at; }
}

static class Pods
{
    /// <summary>The hull itself when it is a lifepod, else no hull.</summary>
    public static short Pod(this object? catalog, short hull) =>
        catalog is ShopCatalog shop && shop.Hulls.Any(h => h.HullId == hull && h.HasCapability(Allegiance.Core.DataHullTypeIGC.HabmLifepod)) ? hull : (short)-2;
}
