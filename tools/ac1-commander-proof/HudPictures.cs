using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.SinglePlayer;
using Allegiance.SinglePlayer.Benchmark;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

/// <summary><c>--hud</c>: the line over the recorded benchmark battle in both HUD styles, alone and with the AI pilot's.
/// No server and no bots; the battle's object is put in by hand just before the picture is drawn.</summary>
static class HudPictures
{
    public static void Run(string output, string content)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var command = BenchmarkCommand.Parse(["--benchmark", $"replay:{Path.GetFullPath("data/benchmarks/battle.alr")}"]);
        using var game = new Game1(new Game1.LaunchOptions { Intro = true, WindowWidth = 1280, WindowHeight = 720, Benchmark = command });
        game.Content.RootDirectory = content;
        for (int i = 0; i < 4; i++) game.RunOneFrame();
        FieldInfo Info(string name) => typeof(Game1).GetField(name, hidden) ?? throw new MissingFieldException(name);
        var session = (ConnectionSession)Info("_session").GetValue(game)!;
        var replay = (BattleReplay)Info("_benchReplay").GetValue(game)!;
        var skins = (HudSkinSwitcher)Info("_hudSkins").GetValue(game)!;
        while (replay.Frame < 6500) replay.Advance(session);
        var battle = (SkirmishHost)RuntimeHelpers.GetUninitializedObject(typeof(SkirmishHost));
        GC.SuppressFinalize(battle);
        void Put(string name, object value) => typeof(SkirmishHost).GetField(name, hidden)!.SetValue(battle, value);
        Put("<Options>k__BackingField", new SkirmishOptions());
        Put("_commandGate", new object());
        Put("_ready", new TaskCompletionSource());
        Put("_server", RuntimeHelpers.GetUninitializedObject(typeof(Allegiance.Server.Server)));
        object? benchmark = Info("_benchmark").GetValue(game);
        foreach (string skin in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
            foreach (var (name, player, pilot) in new[] { ("ai", false, false), ("you", true, false), ("you_and_pilot", true, true) })
            {
                skins.Request(skin);
                skins.ApplyPending();
                for (int i = 0; i < 4; i++) game.RunOneFrame();
                Put("_playerCommands", player);
                Info("_benchmark").SetValue(game, null);
                Info("_skirmish").SetValue(game, battle);
                if (pilot) Info("_aiPilot").SetValue(game, session.LendToPilot());
                var time = new GameTime(TimeSpan.FromSeconds(replay.Frame / 60d), TimeSpan.FromSeconds(1d / 60));
                for (int i = 0; i < 2; i++) typeof(Game1).GetMethod("Draw", hidden)!.Invoke(game, [time]);   // the second knows where the lines are
                var device = game.GraphicsDevice;
                int w = device.PresentationParameters.BackBufferWidth, h = device.PresentationParameters.BackBufferHeight;
                var pixels = new Color[w * h];
                device.GetBackBufferData(pixels);
                using var picture = new Texture2D(device, w, h);
                picture.SetData(pixels);
                string file = Path.Combine(output, $"hud_{name}_{skin}.jpg");
                using (var jpeg = File.Create(file)) picture.SaveAsJpeg(jpeg, w, h);
                Console.WriteLine($"[ac1] {Path.GetFileName(file)}");
                Info("_aiPilot").SetValue(game, null);
                Info("_skirmish").SetValue(game, null);
                Info("_benchmark").SetValue(game, benchmark);
            }
    }
}
