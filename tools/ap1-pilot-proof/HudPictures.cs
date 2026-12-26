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
            // The recording looks at the battle in another sector: put its own ship there.
            var own = session.World.Ships[session.World.MyShipId!.Value];
            typeof(Allegiance.ClientCore.State.ShipEntity).GetProperty("SectorId")!.SetValue(own, replay.ViewedSector ?? own.SectorId);
            for (int i = 0; i < 4; i++) game.RunOneFrame();
            var lease = session.LendToPilot();
            lease.Beat(null, new("ManTurret", "manning a bomber's turret", -1, -1));   // the longest text there is
            Info("_aiPilot").SetValue(game, lease);
            Info("_aiSince").SetValue(game, double.NegativeInfinity);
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

            // The director, chosen from the cockpit: the own ship must be in its picture.
            var (view, director) = (Info("_cameraMode"), Info("_directorActive"));
            var before = view.GetValue(game);
            view.SetValue(game, Enum.Parse(view.FieldType, "Cockpit"));
            director.SetValue(game, true);
            Info("_benchMeasuring").SetValue(game, false);   // a measured run has its own camera
            for (int i = 0; i < 2; i++) typeof(Game1).GetMethod("Draw", hidden)!.Invoke(game, [time]);
            device.GetBackBufferData(pixels);
            picture.SetData(pixels);
            using (var jpeg = File.Create(Path.Combine(output, $"director_{skin}.jpg"))) picture.SaveAsJpeg(jpeg, w, h);
            director.SetValue(game, false);
            view.SetValue(game, before);
            Info("_aiPilot").SetValue(game, null);
        }
    }
}
