using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.SinglePlayer;
using Allegiance.SinglePlayer.Benchmark;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

/// <summary><c>--hud</c>: the popup over the recorded benchmark battle in both HUD styles: alone, under the lines of the AI pilot, opened by
/// hand with a long list, and with the HUD hidden. No server and no bots; the pilots are made up.</summary>
static class HudPictures
{
    public static void Run(string output, string content, int width, int height)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var command = BenchmarkCommand.Parse(["--benchmark", $"replay:{Path.GetFullPath("data/benchmarks/battle.alr")}"]);
        using var game = new Game1(new Game1.LaunchOptions { Intro = true, WindowWidth = width, WindowHeight = height, Benchmark = command });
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
        Put("_playerCommands", true);
        object? benchmark = Info("_benchmark").GetValue(game);
        BombRunPilot[] few = [new(1, "me", "flying", false), new(2, "Lone Nomad", "docked", true), new(3, "Iron Cricket", "in a fight", false), new(4, "Mad Wolf_bot", "docked in a bomber", true), new(5, "Silver Rider_bot", "docked", true, 450)];
        var many = few.Concat(Enumerable.Range(6, 20).Select(i => new BombRunPilot((short)i, $"Golden Shark {i}_bot", "docked", true, 500))).ToArray();
        foreach (string skin in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
            foreach (string name in new[] { "popup", "with_pilot", "by_hand", "hud_hidden" })
            {
                skins.Request(skin);
                skins.ApplyPending();
                for (int i = 0; i < 4; i++) game.RunOneFrame();
                var time = new GameTime(TimeSpan.FromSeconds(replay.Frame / 60d), TimeSpan.FromSeconds(1d / 60));
                double now = (double)Info("_nowSeconds").GetValue(game)!;
                Info("_benchmark").SetValue(game, null);
                Info("_skirmish").SetValue(game, battle);
                if (name == "with_pilot") Info("_aiPilot").SetValue(game, session.LendToPilot());
                Info("_hudHidden").SetValue(game, name == "hud_hidden");
                var popup = new BombRunPopup();
                bool hand = name == "by_hand";
                popup.Open(7, hand ? "Technoflux Expansion Complex" : "Garrison", hand ? many : few, 4, now - 3.2, hand);
                if (hand) for (int i = 0; i < 9; i++) popup.Next(now);
                Info("_bombPopup").SetValue(game, popup);
                for (int i = 0; i < 2; i++) typeof(Game1).GetMethod("Draw", hidden)!.Invoke(game, [time]);   // the second knows where the lines are
                var device = game.GraphicsDevice;
                int w = device.PresentationParameters.BackBufferWidth, h = device.PresentationParameters.BackBufferHeight;
                var pixels = new Color[w * h];
                device.GetBackBufferData(pixels);
                using var picture = new Texture2D(device, w, h);
                picture.SetData(pixels);
                string file = Path.Combine(output, $"{name}_{skin}_{w}x{h}.jpg");
                using (var jpeg = File.Create(file)) picture.SaveAsJpeg(jpeg, w, h);
                Console.WriteLine($"[bm1] {Path.GetFileName(file)} popup at {Info("_bombBox").GetValue(game)}");
                Info("_bombPopup").SetValue(game, null);
                Info("_aiPilot").SetValue(game, null);
                Info("_hudHidden").SetValue(game, false);
                Info("_skirmish").SetValue(game, null);
                Info("_benchmark").SetValue(game, benchmark);
            }
    }
}
