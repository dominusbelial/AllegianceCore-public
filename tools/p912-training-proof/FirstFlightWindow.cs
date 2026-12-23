using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.Training;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

/// <summary>
/// MA-008 — one real window from the main menu through First Flight to the hand-off and past it:
/// <c>first-flight &lt;content&gt; &lt;output&gt; &lt;Classic|Modern&gt; &lt;skirmish|back&gt; [WxH] [option...]</c>.
/// Options: <c>mouse</c> clicks the hand-off instead of using keys, <c>manual</c> flies the docking by
/// hand, <c>lost</c> destroys the player's ship once during the Turn step, <c>rebound</c> plays with
/// other keys, <c>shots</c> photographs every screen. Everything the player does is a key or a click.
/// </summary>
internal static class FirstFlightWindow
{
    public static void Run(string[] args)
    {
        if (args.Length < 4) throw new ArgumentException("first-flight expects content, output, style, skirmish|back, optional WxH and options");
        string output = Path.GetFullPath(args[1]);
        var style = Enum.Parse<HudStyle>(args[2]);
        bool skirmish = args[3] == "skirmish";
        var options = args[4..].ToHashSet();
        int[] size = (args.Skip(4).FirstOrDefault(a => a.Length > 0 && char.IsDigit(a[0])) ?? "800x480").Split('x').Select(int.Parse).ToArray();
        Directory.CreateDirectory(output);
        Environment.SetEnvironmentVariable("ALLEGIANCE_TRAIN_PROOF", "1");
        if (options.Contains("rebound"))
        {
            var map = new ActionMap(InputActionCatalog.Definitions);
            foreach (var (action, key) in new[] { ("ShopLaunch", Keys.NumPad1), ("ThrottleFull", Keys.NumPad2),
                ("ThrottleZero", Keys.NumPad3), ("FireWeapon", Keys.NumPad5), ("ToggleAutopilot", Keys.NumPad7),
                ("PitchUp", Keys.F13), ("PitchDown", Keys.F14), ("YawLeft", Keys.F15), ("YawRight", Keys.F16) })
                map.SetBinding(action, new KeyBinding(key, InputModifiers.None), force: true);
            string path = Path.Combine(output, "keymap.json");
            File.WriteAllText(path, map.ToJson());
            Environment.SetEnvironmentVariable("ALLEGIANCE_KEYMAP", path);
        }
        // The player's own remembered skirmish, which the hand-off must leave alone.
        var preferences = IntroPreferences.Load();
        preferences.ShowStartupTrainingSuggestion = false;
        preferences.Skirmish = SkirmishPrefs.From(new SkirmishOptions { Size = SkirmishSize.Medium, Difficulty = SkirmishDifficulty.Hard });
        preferences.Save();
        using var game = new Game1(new Game1.LaunchOptions
        {
            Intro = true, PlayerName = "Training Pilot", WindowWidth = size[0], WindowHeight = size[1],
            EffectsRequested = Allegiance.ClientCore.State.EffectsQuality.Native,
        });
        game.Content.RootDirectory = Path.GetFullPath(args[0]);
        var proof = new FirstFlightObserver(game, output, style, skirmish, options);
        game.Components.Add(proof);
        game.Run();
        if (!proof.Completed) throw new InvalidOperationException("The window closed before First Flight and its hand-off were complete.");
        Console.WriteLine($"MA008_WINDOW_PASS {style} {args[3]} {string.Join(',', options.Order())}");
    }
}

internal sealed class FirstFlightObserver(Game1 game, string output, HudStyle style, bool skirmish, HashSet<string> options)
    : GameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly List<string> _steps = [];
    private readonly Queue<string> _shots = new();
    private string _screen = "", _stepShown = "", _playerFile = "";
    private double _since, _exitAt = -1;
    private int _firstScreenPresses;
    private bool _seeded, _lost, _restored, _chosen;

    public bool Completed { get; private set; }

    private T Get<T>(string field) => (T)typeof(Game1).GetField(field, Hidden)!.GetValue(game)!;
    private void Set(string field, object? value) => typeof(Game1).GetField(field, Hidden)!.SetValue(game, value);
    private static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException("First Flight: " + message); }
    private double Now => _watch.Elapsed.TotalSeconds;
    private double InScreen => Now - _since;
    private void Keys(params Keys[] keys) => Set("_introProofKeys", keys);

    /// <summary>Press a key for a moment, once per second, until the screen changes.</summary>
    private void Press(Keys key) { if (InScreen is var t && t > .6 && t % 1 < .25) Keys(key); }

    private void Shot(string name)
    {
        if (!options.Contains("shots") && !name.EndsWith("handoff", StringComparison.Ordinal)) return;
        _shots.Enqueue(name);
    }

    public override void Update(GameTime gameTime)
    {
        if (Now > 420) throw new TimeoutException($"First Flight stalled at {_screen} {string.Join('|', _steps)}");
        if (!_seeded) { Get<HudSettings>("_hudSettings").Style = style; _seeded = true; _playerFile = SkirmishJson(); return; }
        Keys();
        if (_shots.Count > 0 && !Get<bool>("_autoShotScheduled"))
        {
            Set("_autoshotDir", output);
            Set("_autoShotName", _shots.Dequeue());
            Set("_autoShotScheduled", true);
        }
        if (_exitAt > 0)
        {
            if (Now > _exitAt && _shots.Count == 0 && !Get<bool>("_autoShotScheduled")) { Completed = true; _exitAt = double.MaxValue; game.Exit(); }
            return;
        }
        var host = Get<TrainingHost?>("_embeddedHost");
        // The training host is gone before a skirmish host may exist.
        Check(host is null || Get<object?>("_skirmishStart") is null && Get<SkirmishHost?>("_skirmish") is null,
            "a skirmish started while the training host was alive");
        var session = Get<TrainingSession?>("_trainingSession");
        string screen = session is { Started: true } ? "Lesson" : host is not null ? "Joining"
            : Get<object>("_state").ToString() == "Intro" ? Get<object>("_introView").ToString()! : "Match";
        if (screen != _screen)
        {
            _screen = screen; _since = Now;
            Console.WriteLine($"[ma008] {Now:F1}s screen {screen}");
        }
        switch (screen)
        {
            case "Main": Press(Microsoft.Xna.Framework.Input.Keys.Enter); break; // Single Player is the first entry
            case "SinglePlayer": Press(Microsoft.Xna.Framework.Input.Keys.Enter); break;
            case "Training": TrainingList(); break;
            case "Lesson": Lesson((FirstFlight)session!.Mission, session.Site, host!); break;
            case "TrainingHandoff": Handoff(); break;
            case "Match": Match(); break;
        }
    }

    private void TrainingList()
    {
        var list = Get<TrainingScreenModel>("_trainingScreen");
        if (_chosen)
        {
            Check(!skirmish, "the skirmish choice returned to the training list");
            Check(list.Selected.MissionId == TrainingMissionIds.Tm1Introduction, "First Flight changed the recommended lesson");
            Finish("back");
            return;
        }
        if (_firstScreenPresses == 0)
        {
            _firstScreenPresses = 1;
            Check(list.Selected.MissionId == TrainingMissionIds.PortFirstFlight, "a new player's list did not open on First Flight");
            Shot("training-list");
        }
        if (InScreen > 1.5) Press(Microsoft.Xna.Framework.Input.Keys.Enter);
    }

    private void Lesson(FirstFlight lesson, ClientTrainingSite site, TrainingHost host)
    {
        string step = lesson.Step.ToString();
        if (_steps.LastOrDefault() != step)
        {
            _steps.Add(step);
            _stepShown = "";
            _since = Now;
            Console.WriteLine($"[ma008] {Now:F1}s step {step}: {lesson.CurrentPrompt}");
        }
        if (_stepShown.Length == 0)
        {
            // Read the instruction first, then act: the pilot waits as a person would.
            Set("_proofFirstFlightHold", true);
            if (InScreen < 2.5) return;
            Check(site.Messages.LastOrDefault() == lesson.CurrentPrompt, "the instruction on screen is not the current one");
            _stepShown = step;
            Shot($"{(int)lesson.Step}-{step.ToLowerInvariant()}");
            return;
        }
        if (_shots.Count > 0 || Get<bool>("_autoShotScheduled")) return;
        if (options.Contains("lost") && lesson.Step == FirstFlightStep.Turn && !_restored)
        {
            if (!_lost)
            {
                _lost = true;
                var ship = host.PlayerShip;
                host.RunTrainingFrame(() => { ship.ReceiveDamage(0, 1e10f, host.Mission.LastUpdate, ship.Position, ship.Position, null); return false; });
                Console.WriteLine($"[ma008] {Now:F1}s the player's ship was destroyed");
            }
            else if (host.PlayerShip.Sector is not null)
            {
                _restored = true;
                Check(lesson.Step == FirstFlightStep.Turn, "a lost ship did not keep the step");
                Console.WriteLine($"[ma008] {Now:F1}s ship restored, step {lesson.Step}");
            }
            return;
        }
        Set("_proofFirstFlightManual", options.Contains("manual"));
        Set("_proofFirstFlightHold", false);
    }

    private void Handoff()
    {
        if (!_chosen && _steps.Count > 0 && _stepShown != "handoff")
        {
            Check(_steps.SequenceEqual(["Launch", "Throttle", "Turn", "Shoot", "Dock"]), "wrong steps: " + string.Join(',', _steps));
            Check(!options.Contains("lost") || _restored, "the lost ship was never restored");
            Check(!TrainingController.IsTraining, "training is still active at the hand-off");
            _stepShown = "handoff";
            Set("_proofMouse", null);
            Shot("6-handoff");
        }
        if (_shots.Count > 0 || Get<bool>("_autoShotScheduled") || InScreen < 1.5) return;
        if (Get<string>("_skirmishError") is { Length: > 0 } error) throw new InvalidOperationException(error);
        if (Get<object?>("_skirmishStart") is not null) { _chosen = true; return; }
        _chosen = true;
        int row = skirmish ? TrainingHandoffModel.SkirmishRow : TrainingHandoffModel.BackRow;
        if (options.Contains("mouse"))
        {
            var viewport = game.GraphicsDevice.Viewport;
            var rect = IntroLayout.Compute(viewport.Width, viewport.Height, TrainingHandoffModel.RowCount).Rows[row];
            var pressed = InScreen % 1 is > .4 and < .7 ? ButtonState.Pressed : ButtonState.Released;
            Set("_proofMouse", (MouseState?)new MouseState((int)(rect.X + rect.Width / 2), (int)(rect.Y + rect.Height / 2), 0,
                pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
        }
        else if (Get<TrainingHandoffModel>("_handoff").Selected != row) Press(Microsoft.Xna.Framework.Input.Keys.Down);
        else Press(Microsoft.Xna.Framework.Input.Keys.Enter);
    }

    private void Match()
    {
        var match = Get<SkirmishHost?>("_skirmish");
        if (match is null) return;
        Check(skirmish, "Back started a skirmish");
        Check(match.Options is { Size: SkirmishSize.Small, Difficulty: SkirmishDifficulty.Easy, HostLan: false }, "wrong skirmish options");
        var world = Get<ConnectionSession>("_session").World;
        // A real seat in the running match, not only a started host.
        if (world.MyShipId is null || Get<object>("_state").ToString() != "Flying" || InScreen < 3) return;
        Check(match.Failure is null, "skirmish host failed: " + match.Failure);
        Finish("skirmish");
    }

    private void Finish(string name)
    {
        Check(SkirmishJson() == _playerFile, "the remembered skirmish settings changed");
        Console.WriteLine($"[ma008] {Now:F1}s end: {name}; remembered skirmish unchanged");
        Shot($"7-{name}");
        _exitAt = Now + 1.5;
    }

    private static string SkirmishJson() => System.Text.Json.JsonSerializer.Serialize(IntroPreferences.Load().Skirmish);
}
