using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.SinglePlayer.Benchmark;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

/// <summary><c>--hud</c>: the AI pilot's line over the recorded benchmark battle, in both HUD styles. No server and no bots; the lease is
/// put in by hand just before the picture is drawn.</summary>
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
        foreach (string skin in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
        {
            skins.Request(skin);
            skins.ApplyPending();
            for (int i = 0; i < 4; i++) game.RunOneFrame();
            Info("_aiPilot").SetValue(game, session.LendToPilot());
            var time = new GameTime(TimeSpan.FromSeconds(replay.Frame / 60d), TimeSpan.FromSeconds(1d / 60));
            for (int i = 0; i < 2; i++) typeof(Game1).GetMethod("Draw", hidden)!.Invoke(game, [time]);   // the second knows where the line is
            var device = game.GraphicsDevice;
            int w = device.PresentationParameters.BackBufferWidth, h = device.PresentationParameters.BackBufferHeight;
            var pixels = new Color[w * h];
            device.GetBackBufferData(pixels);
            using var picture = new Texture2D(device, w, h);
            picture.SetData(pixels);
            string file = Path.Combine(output, $"line_{skin}.jpg");
            using (var jpeg = File.Create(file)) picture.SaveAsJpeg(jpeg, w, h);
            Console.WriteLine($"[ap1] {Path.GetFileName(file)}");
            Info("_aiPilot").SetValue(game, null);
        }
    }
}
