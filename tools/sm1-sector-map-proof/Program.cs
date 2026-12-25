// SM1 — the marks on the sector map: ships per team, ripcord targets, orders and build sites.
//
//   sm1-sector-map-proof maps
//       The maps of the artwork with the most sectors.
//   sm1-sector-map-proof sheet OUT_DIR
//       Today, classic and a beside each other: small and expanded map, a large battle and a ripcord.
//   sm1-sector-map-proof shot OUT_DIR WIDTHxHEIGHT TEAMS MAP battle|ripcord|orders today|classic|a [colorblind]
//       Both maps as they stand on such a screen.
//   sm1-sector-map-proof clip OUT_FILE.mp4
//       Six seconds of look a at 1280x720 (needs ffmpeg).
//   sm1-sector-map-proof check
//       400 ships: time and allocations of the count and of both looks. Prints SM1_CHECK_PASS.
//   sm1-sector-map-proof live OUT_DIR WIDTHxHEIGHT classic|modern
//       The real client in flight at a real server, with both looks and both maps.
//
// Reads ALLEGIANCE_ARTWORK_PATH. Run from the repository root, on a display: xvfb-run -a -s "-screen 0 5120x2160x24",
// ALSOFT_DRIVERS=null.
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Capture;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

internal static partial class Program
{
    private const string BattleMap = "m2xspiderw.igc";

    private static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string work = Path.Combine(Path.GetTempPath(), "sm1-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
        Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
        try
        {
            switch (args)
            {
                case ["maps"]: Maps(); return 0;
                case ["sheet", var output]: using (var s = new Stage(1920, 1080)) Sheet(s, output); return 0;
                case ["shot", var output, var size, var teams, var map, var scene, var look, .. var rest]:
                {
                    int[] wh = [.. size.Split('x').Select(int.Parse)];
                    using var s = new Stage(wh[0], wh[1]);
                    Shot(s, output, int.Parse(teams), map, scene, look, rest.Contains("colorblind"));
                    return 0;
                }
                case ["clip", var file]: using (var s = new Stage(1280, 720)) Clip(s, file); return 0;
                case ["check"]: using (var s = new Stage(1920, 1080)) return Check(s) ? 0 : 1;
                case ["live", var output, var size, var hud]: Live(work, output, size, hud); return 0;
                default: Console.Error.WriteLine("Use: maps | sheet OUT_DIR | shot OUT_DIR WxH TEAMS MAP battle|ripcord|orders today|classic|a [colorblind] | clip FILE.mp4 | check | live OUT_DIR WxH classic|modern"); return 2;
            }
        }
        finally { try { Directory.Delete(work, true); } catch (IOException) { } }
    }

    private static void Maps()
    {
        foreach (var (name, sectors) in Directory.EnumerateFiles(SectorMapScene.Art, "*.igc").Select(f =>
        {
            try { return (Path.GetFileName(f), MissionMap.Load(IgcReader.ParseFile(f)).Clusters.Count); }
            catch (Exception) { return (Path.GetFileName(f), 0); }   // a core, not a map
        }).OrderByDescending(m => m.Item2).Take(6)) Console.WriteLine($"{sectors} {name}");
    }

    /// <summary>A window of which only the device is used; pictures are drawn into a target of any size.</summary>
    internal sealed class Stage : Game
    {
        public readonly int Width, Height;
        public SpriteBatch Batch = null!;
        public Texture2D White = null!;
        public SpriteFont Font = null!;
        public StarmapRenderer Map = null!;
        public RenderTarget2D Target = null!;

        public Stage(int width, int height)
        {
            (Width, Height) = (width, height);
            _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 640, PreferredBackBufferHeight = 360 };
            Content.RootDirectory = Path.Combine(AppContext.BaseDirectory, "Content");
            RunOneFrame();
            Batch = new(GraphicsDevice);
            White = new(GraphicsDevice, 1, 1); White.SetData([Color.White]);
            Font = Content.Load<SpriteFont>("HUD");
            Map = new(Batch, White, Font, GraphicsDevice, new DirectoryAssetSource(SectorMapScene.Art));
            Target = new(GraphicsDevice, width, height, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        }

        public static SectorMapMarkFrame? Marks(SectorMapScene scene, string look, bool colorBlind) =>
            look == "today" ? null : new(scene.Inputs.Marks, look == "classic" ? SectorMapLook.Classic : SectorMapLook.Plates, colorBlind);

        public void Mini(SectorMapScene scene, string look, bool colorBlind = false)
        {
            var i = scene.Inputs;
            Map.DrawMini(i.Sites, i.Edges, i.Current, i.WarningFor, i.FlashOn, new Viewport(0, 0, Width, Height), i.Owners, i.ColorFor,
                i.KnownEnemySectors, i.Highlights, i.ChatCluster, marks: Marks(scene, look, colorBlind));
        }

        public Rectangle ExpandedPanel => new((int)(Width - MathF.Min(Width * .8f, 1040)) / 2, (int)(Height - MathF.Min(Height * .66f, 640)) / 2,
            (int)MathF.Min(Width * .8f, 1040), (int)MathF.Min(Height * .66f, 640));

        public void Expanded(SectorMapScene scene, string look, bool colorBlind = false)
        {
            var i = scene.Inputs;
            Map.Draw(i.Sites, i.Edges, i.Current, null, i.WarningFor, i.FlashOn, new Viewport(0, 0, Width, Height),
                MathF.Min(Width * .8f, 1040), MathF.Min(Height * .66f, 640), i.Owners, i.ColorFor, i.KnownEnemySectors, i.Highlights, i.ChatCluster,
                Marks(scene, look, colorBlind));
        }

        public void Begin() { GraphicsDevice.SetRenderTarget(Target); GraphicsDevice.Clear(new Color(6, 9, 16)); }

        public Color[] Read(RenderTarget2D target)
        {
            GraphicsDevice.SetRenderTarget(null);
            var pixels = new Color[target.Width * target.Height];
            target.GetData(pixels);
            for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
            return pixels;
        }

        public void Save(RenderTarget2D target, string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            File.WriteAllBytes(file, CapturePngSaver.Encode(Read(target), target.Width, target.Height));
            Console.WriteLine(file);
        }
    }

    internal static SectorMapScene Scene(string kind, string map, int teams)
    {
        var scene = new SectorMapScene(map, teams);
        scene.Battle(teams, 160);
        var at = scene.Sectors;
        switch (kind)
        {
            case "ripcord":
                short carrier = scene.Ship(0, at[^1], scene.RipcordHull);
                scene.Ship(0, at[at.Length / 2], scene.RipcordHull);
                scene.Rip(IgcObjectType.Ship, carrier, at[^1]);
                break;
            case "orders":
                short there = scene.Station((short)(teams - 1), at[at.Length / 2], DataStationTypeIGC.SabmRestart), next = scene.Station(0, at[^1], DataStationTypeIGC.SabmRestart);
                scene.World.Apply(new OrderChange { ShipID = SectorMapScene.Me, Command = 1, CommandId = OrderChange.CidGoto, ObjectType = IgcObjectType.Station, ObjectID = there });
                scene.World.Apply(new QueuedCommandUpdate { CommandId = OrderChange.CidDefend, TargetType = IgcObjectType.Station, TargetId = next });
                break;
        }
        scene.World.Apply(ClusterWarningUpdate.From(at[at.Length / 3], ClusterWarnings.CombatInCluster));
        // Past the first pulse, with native's blink on.
        scene.Update(10_000);
        return scene;
    }

    private static void Shot(Stage s, string output, int teams, string map, string kind, string look, bool colorBlind)
    {
        var scene = Scene(kind, map, teams);
        s.Begin(); s.Expanded(scene, look, colorBlind); s.Mini(scene, look, colorBlind);
        s.Save(s.Target, Path.Combine(output, $"shot-{s.Width}x{s.Height}-{teams}-{Path.GetFileNameWithoutExtension(map)}-{kind}-{look}{(colorBlind ? "-colorblind" : "")}.png"));
    }

    private static void Sheet(Stage s, string output)
    {
        var panel = MinimapGeometry.CornerPanel(s.Width, s.Height);
        var mini = new Rectangle((int)panel.X - 6, (int)panel.Y - 6, (int)panel.Width + 12, (int)panel.Height + 12);
        var large = s.ExpandedPanel;
        string[] looks = ["today", "classic", "a"], kinds = ["battle", "ripcord"];
        int bigW = large.Width, bigH = large.Height, column = bigW + 16, row = bigH + mini.Height + 60;
        using var sheet = new RenderTarget2D(s.GraphicsDevice, 16 + looks.Length * column, 16 + kinds.Length * row, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        s.GraphicsDevice.SetRenderTarget(sheet); s.GraphicsDevice.Clear(new Color(22, 26, 32));
        for (int k = 0; k < kinds.Length; k++)
        {
            var scene = Scene(kinds[k], BattleMap, 2);
            for (int l = 0; l < looks.Length; l++)
            {
                int x = 16 + l * column, y = 16 + k * row;
                foreach (bool small in new[] { false, true })
                {
                    s.Begin();
                    if (small) s.Mini(scene, looks[l]); else s.Expanded(scene, looks[l]);
                    s.GraphicsDevice.SetRenderTarget(sheet);
                    s.Batch.Begin(samplerState: SamplerState.LinearClamp);
                    if (small) s.Batch.Draw(s.Target, new Rectangle(x, y + 30 + bigH + 8, mini.Width, mini.Height), mini, Color.White);
                    else
                    {
                        s.Batch.DrawString(s.Font, $"{looks[l]}: {(kinds[k] == "battle" ? "large battle, 160 ships" : "ripcording to a ship")}", new Vector2(x, y), Color.White);
                        s.Batch.Draw(s.Target, new Rectangle(x, y + 30, bigW, bigH), new Rectangle(large.Center.X - bigW / 2, large.Center.Y - bigH / 2, bigW, bigH), Color.White);
                    }
                    s.Batch.End();
                }
            }
        }
        s.Save(sheet, Path.Combine(output, "sheet.png"));
    }

    private static void Clip(Stage s, string file)
    {
        const int fps = 30;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var scene = new SectorMapScene(BattleMap, 2);
        scene.Battle(2, 90);
        var at = scene.Sectors;
        short carrier = scene.Ship(0, at[^1], scene.RipcordHull), other = scene.Ship(0, at[at.Length / 2], scene.RipcordHull);
        var random = new Random(4);
        using var ffmpeg = Process.Start(new ProcessStartInfo("ffmpeg", $"-y -loglevel error -f rawvideo -pix_fmt rgba -s 1280x720 -r {fps} -i - -c:v libx264 -pix_fmt yuv420p -crf 17 -movflags +faststart \"{file}\"")
            { RedirectStandardInput = true })!;
        for (int frame = 0; frame < 6 * fps; frame++)
        {
            long ms = 10_000 + frame * 1000 / fps;
            if (frame % 12 == 6)
                for (int n = 0; n < 2; n++)
                {
                    short id = (short)(random.Next(2, 88) + 100 + 4);
                    if (scene.World.Ships.TryGetValue(id, out var ship) && id != carrier && id != other) scene.Status(id, ship.HullId, at[random.Next(at.Length)]);
                }
            if (frame == 2 * fps) scene.Rip(IgcObjectType.Ship, other, at[at.Length / 2]);
            if (frame == 4 * fps) scene.Rip(IgcObjectType.Ship, carrier, at[^1]);
            scene.Update(ms);
            s.Begin(); s.Expanded(scene, "a"); s.Mini(scene, "a");
            ffmpeg.StandardInput.BaseStream.Write(MemoryMarshal.AsBytes(s.Read(s.Target).AsSpan()));
        }
        ffmpeg.StandardInput.Close(); ffmpeg.WaitForExit();
        Console.WriteLine($"{file} {new FileInfo(file).Length / 1024} KB");
    }

    private static bool Check(Stage s)
    {
        bool pass = true;
        foreach (int teams in new[] { 2, 6 })
        {
            var scene = new SectorMapScene(BattleMap, teams);
            scene.Battle(teams, 400);
            scene.Rip(IgcObjectType.Ship, scene.Ship(0, scene.Sectors[^1], scene.RipcordHull), scene.Sectors[^1]);
            long now = 10_000;
            Report($"{teams} teams, count, every time", 400, () => scene.Inputs.Marks.Update(scene.World, scene.Core, default, now += 200), 1.0);
            Report($"{teams} teams, count, one frame in twelve", 400, () => scene.Inputs.Marks.Update(scene.World, scene.Core, default, now += 17), 0.2);
            scene.Update(now);
            var painter = new SectorMapMarkPainter(s.Batch, s.White, new MdlTexture2D(s.GraphicsDevice, new DirectoryAssetSource(SectorMapScene.Art)), s.GraphicsDevice);
            foreach (bool mini in new[] { true, false })
            {
                var panel = MinimapGeometry.CornerPanel(1920, 1080);
                var bounds = mini ? new MinimapLayout.Bounds(panel.X, panel.Y, panel.Width, panel.Height) : new(440, 220, 1040, 640);
                var layout = StarmapLayout.Fit(scene.Inputs.Sites, bounds.X, bounds.Y, bounds.Width, bounds.Height, mini ? 8 : 26);
                var map = new SectorMapMarkPainter.Map(scene.Inputs.Sites, layout, mini, true, bounds, null, 1080);
                foreach (var look in new[] { SectorMapLook.Classic, SectorMapLook.Plates })
                {
                    s.Begin();
                    var frame = new SectorMapMarkFrame(scene.Inputs.Marks, look);
                    Report($"{teams} teams, {(mini ? "small" : "expanded")} map, {look}", 400, () => painter.Draw(frame, map), 1.0);
                }
            }
            painter.Dispose();
        }
        Console.WriteLine(pass ? "SM1_CHECK_PASS" : "SM1_CHECK_FAIL");
        return pass;

        void Report(string what, int times, Action act, double limitMs)
        {
            for (int i = 0; i < 100; i++) act();   // compile, load and make the shapes
            var ms = new double[times];
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < times; i++) { long t = Stopwatch.GetTimestamp(); act(); ms[i] = Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Array.Sort(ms);
            bool good = bytes == 0 && ms[times / 2] < limitMs;
            pass &= good;
            Console.WriteLine($"{(good ? "ok  " : "FAIL")} {what}: median {ms[times / 2]:F3} ms, 95% {ms[times * 95 / 100]:F3} ms, {bytes} bytes in {times} calls");
        }
    }

    internal static void CopyContent(string to)
    {
        string config = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string from = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", config, "net10.0/Content"));
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.CreateSymbolicLink(target, file);
        }
    }

    /// <summary>The real client in flight. The other ships are told to its world, as a server would tell it.</summary>
    private static void Live(string work, string output, string size, string hud)
    {
        int[] wh = [.. size.Split('x').Select(int.Parse)];
        using var client = new HangarClient(work, wh, hud);
        client.OpenLoadout();
        var session = client.Field<Allegiance.ClientCore.Session.ConnectionSession>("_session");
        var world = session.World;
        Console.WriteLine($"docked: current {world.Ships[world.MyShipId!.Value].StatusIsCurrent}, sector {world.Ships[world.MyShipId.Value].LastSeenSectorId}, state {world.Ships[world.MyShipId.Value].State}");
        session.SendDocked();   // launch, as the button does
        client.Set("_launchSent", true);
        client.Until(() => !client.Field<bool>("_dockedActive") && world.Ships[world.MyShipId!.Value].StationId < 0, 30);
        for (int i = 0; i < 200; i++) client.Frame();
        short[] sectors = [.. world.Graph!.Clusters.Select(c => c.Id)];
        short hull = world.Ships[world.MyShipId!.Value].HullId;
        var visuals = client.Field<VisualOptions>("_visuals");
        for (short i = 0; i < 60; i++)
        {
            short id = (short)(3000 + i);
            world.Apply(new ExportShip { ShipId = id, HullId = hull, SideId = (short)(i % 2), CharacterName = "S" + id });
            world.Apply(new ShipStatusMessage { ShipId = id, HullId = hull, SectorId = sectors[i * i % 7 % sectors.Length], StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying });
        }
        Console.WriteLine($"in flight: current {world.Ships[world.MyShipId.Value].StatusIsCurrent}, sector {world.Ships[world.MyShipId.Value].LastSeenSectorId}, state {world.Ships[world.MyShipId.Value].State}");
        foreach (int look in new[] { 0, 1 })
            foreach (bool expanded in new[] { false, true })
            {
                visuals.SetChoice(VisualFlags.SectorMapLookKey, look);
                client.Set("_minimapExpanded", expanded);
                for (int i = 0; i < 60; i++) client.Frame();
                var pixels = new Color[wh[0] * wh[1]];
                client.Game.GraphicsDevice.GetBackBufferData(pixels);
                for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
                client.Save(pixels, Path.Combine(output, $"live-{size}-{hud}-{(look == 0 ? "classic" : "a")}-{(expanded ? "expanded" : "small")}"));
            }
    }
}
