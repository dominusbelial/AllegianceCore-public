using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Replay;
using Microsoft.Xna.Framework;

/// <summary>The volumes page and the recording player in the real window, with real X keys and a real X mouse.</summary>
internal static class Screens
{
    public static int Run(string recording, string output, string style, string size)
    {
        output = Path.GetFullPath(output);
        Directory.CreateDirectory(Path.Combine(output, "config"));
        Directory.CreateDirectory(Path.Combine(output, "recordings"));
        File.Copy(recording, Path.Combine(output, "recordings", "2026-12-24_10-00-00_battle.alrec"), true);
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string content = Path.GetFullPath($"src/Allegiance.ClientCore.MonoGame/bin/{configuration}/net10.0/Content");
        string local = Path.Combine(AppContext.BaseDirectory, "Content");
        if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine(output, "config"));
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(output, "player.json"));
        Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", Path.Combine(output, "hud.json"));
        Environment.SetEnvironmentVariable("ALLEGIANCE_GRAPHICS_SETTINGS", Path.Combine(output, "graphics.json"));
        new HudSettings { Style = Enum.Parse<HudStyle>(style), ControlHintSeen = true }.Save(Path.Combine(output, "hud.json"));
        new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = "Pilot", Lobby = "http://127.0.0.1:1" }.Save();
        KeyBindingStore.Instance.Map.ResetToDefaults();
        var at = size.Split('x').Select(int.Parse).ToArray();
        using var game = new Game1(new Game1.LaunchOptions { PlayerName = "Pilot", LobbyUrl = "http://127.0.0.1:1", LobbyUrlExplicit = true, WindowWidth = at[0], WindowHeight = at[1] });
        game.Content.RootDirectory = content;
        using var x = new XInput(Environment.GetEnvironmentVariable("DISPLAY")!);
        var walk = new Walk(game, x, output);
        game.Components.Add(walk);
        game.Run();
        Console.WriteLine(walk.Failures == 0 ? "SD1_PASS" : $"SD1_FAIL {walk.Failures}");
        return walk.Failures == 0 ? 0 : 1;
    }

    private sealed class Walk(Game1 game, XInput x, string output) : DrawableGameComponent(game)
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private const byte Enter = 36, Escape = 9, Space = 65, M = 58, R = 27, V = 55, XKey = 53, Left = 113, Down = 116, Alt = 64;
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private IEnumerator? _script;
        private double _until;
        private long gameFrames;
        public int Failures { get; private set; }

        private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
        private T Get<T>(string name) => (T)Field(name).GetValue(game)!;
        private void Set(string name, object? value) => Field(name).SetValue(game, value);
        private object? Call(string name, params object?[] values) => typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, values);
        private SoundManager Sound => Get<SoundManager>("_sound");
        private double At => Get<double>("_rewatchMicroseconds") / 1e6;
        private void Check(bool good, string what) { Console.WriteLine((good ? "SD1 ok   " : "SD1 FAIL ") + what); if (!good) Failures++; }

        public override void Update(GameTime gameTime)
        {
            gameFrames++;
            double now = _watch.Elapsed.TotalSeconds;
            if (now > 150) { Check(false, "timeout"); game.Exit(); return; }
            // A bare X server has no window manager to give the window the focus.
            var platform = typeof(Game).GetField("Platform", Hidden)!.GetValue(game)!;
            platform.GetType().GetProperty("IsActive", Hidden)!.SetValue(platform, true);
            if (now < _until) return;
            _script ??= Script();
            if (!_script.MoveNext()) { game.Exit(); return; }
            _until = _watch.Elapsed.TotalSeconds + Convert.ToDouble(_script.Current, CultureInfo.InvariantCulture);
        }
        private IEnumerable Press(byte key) { x.Key(key, true); yield return .2; x.Key(key, false); yield return .2; }
        private IEnumerable Shot(string name)
        {
            Set("_autoshotDir", output); Set("_autoShotName", name); Set("_autoShotScheduled", true);
            while (Get<bool>("_autoShotScheduled")) yield return 0;
        }

        private IEnumerator Script()
        {
            yield return 3;
            Set("_state", Enum.Parse(Field("_state").FieldType, "Intro"));
            // Found by its command: the row's place depends on what the menu offers.
            var entries = (IntroEntry[])(typeof(Game1).GetProperty("IntroEntries", Hidden)?.GetValue(game) ?? Get<IntroEntry[]>("IntroEntries"));
            Set("_introIndex", Array.FindIndex(entries, e => e.Label.Contains("Options"))); Call("ActivateIntroMain");
            var menu = Get<OptionsMenuModel>("_optionsMenu");
            yield return .5;
            float w = game.GraphicsDevice.Viewport.Width, h = game.GraphicsDevice.Viewport.Height;
            foreach (var s in Press(Down)) yield return s;
            foreach (var s in Press(Enter)) yield return s;
            Check(menu.Current == OptionsMenuModel.Page.Sound, "Sound Options");
            foreach (var s in Shot("1-sound")) yield return s;
            foreach (var s in Press(V)) yield return s;
            Check(menu.Current == OptionsMenuModel.Page.Volumes, "V opens the volumes");
            foreach (var s in Press(Down)) yield return s;
            foreach (var s in Press(Left)) yield return s;
            foreach (var s in Press(Left)) yield return s;
            Check(Sound.Volumes.Effects == 80, "keys: effects " + Sound.Volumes.Effects);
            var (first, step) = OptionsMenuModel.LayoutRows(h, 5);
            var bar = OptionsMenuModel.Slider(w);
            x.Move(bar.CenterX, first + 2 * step + 8); yield return .2;
            x.Button(1, true); yield return .2;
            Check(Sound.Volumes.OwnShip == 50, "mouse: own ship " + Sound.Volumes.OwnShip);
            x.Move(bar.X + bar.Width * .3f, first + 2 * step + 60); yield return .2;
            x.Button(1, false); yield return .2;
            Check(Sound.Volumes is { OwnShip: 30, Voices: 100 }, "dragging stays on its bar: own ship " + Sound.Volumes.OwnShip);
            x.Move(bar.CenterX, first + 4 * step + 8); yield return .2;
            x.Button(5, true); x.Button(5, false); yield return .3;
            Check(Sound.Volumes.Music == 90, "wheel: music " + Sound.Volumes.Music);
            Check(IntroPreferences.Load().Volumes == Sound.Volumes, "saved");
            foreach (var s in Shot("2-volumes")) yield return s;
            foreach (var s in Press(Escape)) yield return s;
            Check(menu.Current == OptionsMenuModel.Page.Sound, "ESC goes back one page");
            foreach (var s in Press(XKey)) yield return s;
            Check(Sound.NewMix && IntroPreferences.Load().NewSoundMix, "X switches to the new mix, saved");
            foreach (var s in Shot("3-sound-new")) yield return s;
            foreach (var s in Press(XKey)) yield return s;
            Check(!Sound.NewMix, "and back");

            Call("EnterRecordings");
            while (Get<RecordingsScreenModel>("_recordings").Entries.Count == 0) yield return .1;
            foreach (byte digit in new byte[] { 10, 13, 11 }) foreach (var s in Press(digit)) yield return s;
            foreach (var s in Shot("4-start-second")) yield return s;
            foreach (var s in Press(Enter)) yield return s;
            while (Get<MatchReplay?>("_rewatch") is null) yield return .1;
            int drawn = (int)gameFrames; while ((int)gameFrames < drawn + 60) yield return .05;   // the first frames load the sector and are slow
            yield return 2;
            Check(At is > 142 and < 160, $"started at second 142, now {At:0.0}");
            foreach (var s in Shot("5-today")) yield return s;
            foreach (var s in Press(M)) yield return s;
            Check(Sound.NewMix, "M: new mix");
            foreach (var s in Shot("6-new")) yield return s;
            double before = At;
            foreach (var s in Press(R)) yield return s;
            Check(At < before - 13 && At > before - 16, $"R: {before:0.0} -> {At:0.0}");
            x.Key(Alt, true); yield return .1;
            foreach (var s in Press(M)) yield return s;
            x.Key(Alt, false); yield return .1;
            Check(!Sound.NewMix, "Alt+M switches once");
            foreach (var s in Press(Space)) yield return s;
            Check(Sound.MasterVolume == 0 && Sound.Volumes.OwnShip == 30, "a pause mutes and leaves the volumes alone");
            foreach (var s in Press(Space)) yield return s;
            Check(Sound.MasterVolume == 1 && Sound.Volumes.OwnShip == 30, "and comes back");
            for (int i = 0; i < 3; i++)
            {
                Call("JumpRewatch", 360e6); yield return .3;
                foreach (var s in Press(R)) yield return s;
                Check(At is > 344 and < 347, $"minute 6 and back: {At:0.0}");
            }
        }
    }
}
