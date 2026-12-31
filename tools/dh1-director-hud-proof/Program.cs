// DH1 — pictures of the director's small HUD: dotnet run -- OUT CONTENT [BACKGROUND.jpg]. No game, no battle: the same drawing code with made-up values.
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

if (args.Length < 2) { Console.Error.WriteLine("dh1-director-hud-proof OUT CONTENT [BACKGROUND.jpg]"); return 2; }
Directory.CreateDirectory(args[0]);
using var game = new Pictures(args[0], args[1], args.Length > 2 ? args[2] : null);
game.Run();
return 0;

sealed class Pictures : Game
{
    private readonly string _out;
    private readonly string? _behind;

    public Pictures(string output, string content, string? behind)
    {
        (_out, _behind) = (output, behind);
        _ = new GraphicsDeviceManager(this) { GraphicsProfile = GraphicsProfile.HiDef, PreferredBackBufferWidth = 640, PreferredBackBufferHeight = 360 };
        Content.RootDirectory = Path.GetFullPath(content);
    }

    protected override void Draw(GameTime gameTime)
    {
        using var batch = new SpriteBatch(GraphicsDevice);
        using var white = new Texture2D(GraphicsDevice, 1, 1);
        white.SetData([Color.White]);
        using var text = new ModernHudRenderer(batch, white, Content.Load<SpriteFont>("HUD"), Content.Load<SpriteFont>("HUDLarge"), new HudSettings(),
            Content.Load<SpriteFont>("HUDModern"));
        using var view = new DirectorHudView(GraphicsDevice, batch, text);
        Texture2D? behind = null;
        if (_behind is not null) using (var file = File.OpenRead(_behind)) behind = Texture2D.FromStream(GraphicsDevice, file);

        var alderan = new RouteSector(1, "Alderan", new(0, 0), new(225, 232, 240));
        var ganymede = new RouteSector(2, "Ganymede", new(-6, 2), new(130, 235, 90));
        var organia = new RouteSector(3, "Organia", new(1, 5), new(255, 200, 90));
        foreach (var (w, h) in new[] { (1920, 1080), (5120, 2160) })
        {
            Save("locked", w, h, 1f, 0.78f, 0.55f, alderan, ganymede, 1f, 40f, new("Fire_Cobra", "Affirmative.", new(255, 200, 90), 3), 0);
            Save("locking", w, h, 0.45f, 0.21f, 0f, alderan, organia, 0.9f, 24f, new("Iron_Wolf", "I need backup! Enemy fighters on my tail in Ganymede.", new(130, 235, 90), 3), 0);
            Save("after-an-aleph", w, h, 0f, 1f, 1f, alderan, ganymede, 0.62f, 60f, null, 0.18);
            Save("at-rest", w, h, 0f, 1f, 1f, alderan, null, 1f, 0f, null, 20);
        }
        behind?.Dispose();
        Exit();

        void Save(string name, int w, int h, float missile, float hull, float shield, RouteSector here, RouteSector? next, float other, float radius,
            DirectorSubtitle.Line? said, double later)
        {
            var hud = new DirectorHudScene { TargetName = "Hvy Bomber", TargetDistance = DirectorHud.Distance(1240) };
            double now = 100, end = 102.1 + later;
            for (; now < end; now += 1 / 60d)
            {
                bool moved = later is > 0 and < 1 && now > end - later;
                hud.Own.Step(now, 0, hull, shield, 0.9f);
                hud.Target.Step(now, radius > 0 ? 1 : null, other, 0.15f);
                hud.Marks.Step(now, radius > 0 ? 1 : null, now > 101 ? missile : 0f);
                hud.Route.Step(now, moved ? next : here, moved ? new RouteSector(9, "Omega", new(-9, 7), new(225, 232, 240)) : next);
                if (said is not null && now is > 101 and < 101.02) hud.Subtitle.Offer(said, now);
                hud.Subtitle.Step(now);
            }
            using var target = new RenderTarget2D(GraphicsDevice, w, h, false, SurfaceFormat.Color, DepthFormat.None);
            GraphicsDevice.SetRenderTarget(target);
            view.Prepare();
            GraphicsDevice.Clear(new Color(6, 9, 16));
            if (behind is not null)
            {
                batch.Begin(SpriteSortMode.Deferred, BlendState.Opaque);
                batch.Draw(behind, new Rectangle(0, 0, w, h), Color.White);
                batch.End();
            }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            view.Draw(hud, radius > 0 ? (new Vector2(w * 0.516f, h * 0.232f), radius * h / 1080f) : null, true, now);
            double first = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            for (int i = 0; i < 20; i++) view.Draw(hud, null, false, now);
            GraphicsDevice.SetRenderTarget(null);
            using var file = File.Create(Path.Combine(_out, $"{name}-{h}.png"));
            target.SaveAsPng(file, w, h);
            Console.WriteLine($"[dh1] {name}-{h}: first picture {first:0.0} ms");
        }
    }
}
