using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using RsClients;

// Opt-in external snapshot. Reuse Game1's actual receive, gather, capture and draw
// pipeline, as RenderSnapshotProof does; no renderer or shared HUD behavior is copied.
internal static class EndpointHudProof
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    internal static int Run(string[] args)
    {
        if (args.Contains("--endpoint-help"))
        {
            Console.WriteLine(EndpointOptions.Help + " HUD: [--style Classic|Modern] [--client-bin DIR] [--capture PNG]. --logon-only skips rendering.");
            return 0;
        }
        try
        {
            var options = EndpointOptions.Parse(args, "--style", "--client-bin", "--capture");
            string style = EndpointOptions.Value(args, "--style") ?? "Classic";
            if (style is not ("Classic" or "Modern")) throw new ArgumentException("--style must be Classic or Modern");
            if (options.LogonOnly) return EndpointProbe.Run(args, "hud2-proof", "--style", "--client-bin", "--capture").GetAwaiter().GetResult();
            string clientBin = EndpointOptions.Value(args, "--client-bin") ?? "src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0";
            string capture = EndpointOptions.Value(args, "--capture") ?? $".scratch/rs-h70/hud-{style}.png";
            // Freeze the short live join before loading graphics/art. A slow GPU
            // startup must not turn the comparison into a later NPC simulation.
            var deliveries = new List<(long Milliseconds, byte[] Packet)>();
            var clock = Stopwatch.StartNew();
            EndpointObservation observation;
            using (var probe = new EndpointProbe(options, packet =>
            {
                lock (deliveries) deliveries.Add((clock.ElapsedMilliseconds, packet));
            })) observation = probe.Observe(options, "hud2-proof").GetAwaiter().GetResult();
            using var game = new Game1(new Game1.LaunchOptions { Intro = true, WindowWidth = 960, WindowHeight = 540 });
            game.Content.RootDirectory = Path.Combine(Path.GetFullPath(clientBin), "Content");
            for (int i = 0; i < 4; i++) game.RunOneFrame();
            var graphics = (GraphicsDeviceManager)typeof(Game1).GetField("_graphics", Instance)!.GetValue(game)!;
            graphics.PreferredBackBufferWidth = 960; graphics.PreferredBackBufferHeight = 540;
            graphics.ApplyChanges();
            var session = (ConnectionSession)typeof(Game1).GetField("_session", Instance)!.GetValue(game)!;
            lock (deliveries)
                foreach (var delivery in deliveries) session.ReplayPacket(delivery.Packet, delivery.Milliseconds);
            var state = typeof(Game1).GetField("_state", Instance)!;
            state.SetValue(game, Enum.Parse(state.FieldType, "Flying"));
            typeof(Game1).GetField("_mainMenuVisible", Instance)!.SetValue(game, false);
            var skins = (HudSkinSwitcher)typeof(Game1).GetField("_hudSkins", Instance)!.GetValue(game)!;
            skins.Request(style); skins.ApplyPending();
            var observer = new HudObserver(skins.Active.Renderer);
            typeof(HudSkinSwitcher).GetProperty("Active")!.SetValue(skins, skins.Active with { Renderer = observer });
            var time = new GameTime(clock.Elapsed, TimeSpan.FromSeconds(1d / 60));
            object? Call(string name, params object[] values) => typeof(Game1).GetMethod(name, Instance)!.Invoke(game, values);
            Call("GatherRenderPoses", time, 0);
            bool scene = (bool)Call("CaptureRenderSnapshot", time)!;
            if (!scene || session.World.MyShipId != observation.ShipId) throw new InvalidOperationException("No server-assigned HUD scene");
            Call("ResolvePoseArt");
            game.GraphicsDevice.Clear(Color.Black);
            Call("DrawPreparedFrame", time, scene, false);
            if (observer.Draws == 0 || observer.Last is null) throw new InvalidOperationException("The selected HUD renderer did not draw the received scene");
            int width = game.GraphicsDevice.PresentationParameters.BackBufferWidth;
            int height = game.GraphicsDevice.PresentationParameters.BackBufferHeight;
            var pixels = new Color[width * height];
            game.GraphicsDevice.GetBackBufferData(pixels);
            using var texture = new Texture2D(game.GraphicsDevice, width, height);
            texture.SetData(pixels);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(capture))!);
            using (var output = File.Create(capture)) texture.SaveAsPng(output, width, height);
            File.WriteAllText(capture + ".json", System.Text.Json.JsonSerializer.Serialize(new
            { style, width, height, hudDraws = observer.Draws, observer.Last.Visible, observer.Last.FlightVisible,
                observer.Last.InstrumentsVisible, docked = observer.Last.Context.Docked }) + "\n");
            EndpointProbe.Write(observation, options.Output);
            Console.WriteLine($"ENDPOINT_HUD_CAPTURE style={style} ship={observation.ShipId} hudDraws={observer.Draws} pixels={width}x{height}");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("ENDPOINT_HUD_FAIL " + error);
            return 1;
        }
    }

    private sealed class HudObserver(IHudSkinRenderer inner) : IHudSkinRenderer
    {
        internal int Draws;
        internal HudModel? Last;
        public string Id => inner.Id;
        public IReadOnlySet<string>? Coverage => inner.Coverage;
        public void Draw(HudModel model, in HudDrawFrame frame) { Draws++; Last = model; inner.Draw(model, frame); }
        public void DrawConsole(HudModel model) => inner.DrawConsole(model);
        public void DrawCommand(HudModel model) => inner.DrawCommand(model);
        public void SetRadarIcons(RadarIconTextures? icons) => inner.SetRadarIcons(icons);
        public Rectangle DrawOverlayText(string text, Vector2 position, Color color) => inner.DrawOverlayText(text, position, color);
        public void Dispose() => inner.Dispose();
    }
}
