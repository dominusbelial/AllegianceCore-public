using System.Diagnostics;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

internal static partial class Program
{
    /// <summary>The least contrast between a text and the lightest point behind it: 4.5 is what WCAG 2 asks for (level AA).</summary>
    private const double Readable = 4.5;

    private static double Linear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    private static double Luminance(double r, double g, double b) => 0.2126 * Linear(Math.Min(1, r)) + 0.7152 * Linear(Math.Min(1, g)) + 0.0722 * Linear(Math.Min(1, b));
    private static double Luminance(Vector3 c) => Luminance(c.X, c.Y, c.Z);
    private static double Contrast(double ink, double behind) => (Math.Max(ink, behind) + 0.05) / (Math.Min(ink, behind) + 0.05);

    /// <summary>One kind of text: its dimmest ink, and the plate under it as the client draws it (colour added to what shows through).</summary>
    private sealed record Words(string Name, Vector3 Ink, Vector3 Plate, float Through)
    {
        public double Worst = double.MaxValue; public string Where = "";
        public void See(Vector3 behind, string where)
        {
            double contrast = Contrast(Luminance(Ink), Luminance(Plate + behind * Through));
            if (contrast < Worst) (Worst, Where) = (contrast, where);
        }
    }

    private sealed class Offscreen(GraphicsDeviceManager? manager) : Game
    {
        public GraphicsDeviceManager? Manager = manager;
    }

    /// <summary>Everything that can be measured on the pictures alone, without a server. White as the team's colour is lighter than any
    /// team's, so each number is a lower limit.</summary>
    private static void Check(bool quick)
    {
        using var game = new Offscreen(null);
        game.Manager = new GraphicsDeviceManager(game) { PreferredBackBufferWidth = 640, PreferredBackBufferHeight = 480, GraphicsProfile = GraphicsProfile.HiDef };
        game.RunOneFrame();
        var device = game.GraphicsDevice;
        using var batch = new SpriteBatch(device);
        using var white = new Texture2D(device, 1, 1); white.SetData([Color.White]);
        var assets = new DirectoryAssetSource(ExternalPaths.Resolve(ExternalResourceKind.Artwork));
        Words[] lobby =
        [
            new("team lobby, dimmest line of the panel", new(.50f, .55f, .55f), new(.022f, .034f, .050f), 1 - .952f),
            new("team lobby, chat", new(.48f, .64f, .62f), new(.01f, .02f, .03f), 1 - .90f),
        ];
        Words[] loadout =
        [
            new("loadout, grey text on a panel", new(158 / 255f, 168 / 255f, 179 / 255f), new(.03f, .042f, .058f), 1 - .98f),
            new("loadout, key hints and status under the panels", new(158 / 255f, 168 / 255f, 179 / 255f), default, 1f),
            new("loadout, red status line under the panels", new(1f, .45f, .42f), default, 1f),
            new("loadout, CLASSIC and REMODELLED above the ship", new(224 / 255f, 236 / 255f, 238 / 255f), default, 1f),
            new("loadout, firing arc line below the ship", new(158 / 255f, 168 / 255f, 179 / 255f), default, 1f),
        ];
        // The lightest and the palest pictures, where a mistake shows first.
        string[] icons = quick ? ["lizards", "p1_", "technoflux", "weed_valk"] : Icons;
        FactionArtLook[] looks = [FactionArtLook.Classic, FactionArtLook.Wall, FactionArtLook.Banner];
        (int W, int H)[] sizes = quick ? [(1280, 720)] : [(1920, 1080), (3840, 2160), (5120, 2160)];
        var clock = Stopwatch.StartNew(); double now = 1000; int pictures = 0;
        foreach (var look in looks)
        {
            using var art = new FactionArtRenderer(batch, white, assets);
            foreach (string icon in icons) art.Prepare(look, icon);   // all at once, on all processors
            Until(art, look, FactionArt.NoFaction);
            var faint = new Dictionary<(int, bool), double>();
            foreach (string icon in icons.Prepend(FactionArt.NoFaction))
            {
                Until(art, look, icon);
                foreach (var (w, h) in sizes)
                {
                    using var target = new RenderTarget2D(device, w, h);
                    device.SetRenderTarget(target);
                    var pixels = new Color[w * h];
                    var layout = LoadoutV2Layout.Compute(w, h, ModernHudScale.Core(1f, 1f, h), 12, 10, 0);
                    var pane = layout.ShipPreview; var ship = new Rectangle((int)pane.X, (int)pane.Y, (int)pane.Width, (int)pane.Height);
                    foreach (bool inLobby in new[] { true, false })
                    {
                        void Draw(double at)
                        {
                            device.Clear(Color.Black);
                            if (inLobby) art.DrawLobby(look, device.Viewport, icon, Vector3.One, at);
                            else art.DrawLoadout(look, device.Viewport, ship, icon, Vector3.One, at);
                        }
                        Draw(now += 1); Draw(now += 1);
                        target.GetData(pixels); pictures++;
                        string where = $"{(icon.Length == 0 ? "no faction" : icon)}, {look}, {w}x{h}";
                        var all = Lightest(pixels, w, new(0, 0, w, h));
                        if (inLobby)
                        {
                            lobby[0].See(Lightest(pixels, w, new(w / 4, 0, w / 2, h)), where);
                            lobby[1].See(Lightest(pixels, w, new(16, h - 250, Math.Min(560, w * 45 / 100), 250)), where);
                        }
                        else
                        {
                            loadout[0].See(all, where);
                            var foot = Lightest(pixels, w, new(0, (int)layout.Footer.Y, w, (int)layout.Footer.Height));
                            loadout[1].See(foot, where); loadout[2].See(foot, where);
                            loadout[3].See(Lightest(pixels, w, new(ship.X, ship.Y, ship.Width, (int)(24 * layout.Scale))), where);
                            loadout[4].See(Lightest(pixels, w, new(ship.X, ship.Bottom - (int)(30 * layout.Scale), ship.Width, (int)(30 * layout.Scale))), where);
                        }
                        // An emblem that got lost would leave the picture of "no faction".
                        var at = inLobby ? FactionArtRenderer.LobbyEmblem(look, w, h) : FactionArtRenderer.LoadoutEmblem(look, ship);
                        double light = Mean(pixels, w, h, at);
                        if (icon.Length == 0) faint[(w * 10 + h, inLobby)] = light;
                        else if (look != FactionArtLook.Classic) True(light > faint[(w * 10 + h, inLobby)] * 1.08, $"an emblem is seen: {where} {(inLobby ? "lobby" : "loadout")} {light:F2} over {faint[(w * 10 + h, inLobby)]:F2}");
                        if (look != FactionArtLook.Classic) True(at.X + at.Z * (423f / 305f / 2f + 0.006f) <= w, "the emblem ends inside the window: " + where);
                    }
                    device.SetRenderTarget(null);
                }
            }
        }
        foreach (var words in lobby.Concat(loadout))
        {
            Console.WriteLine($"FA1_CONTRAST {words.Name}: at least {words.Worst:F1} to 1 ({words.Where}); {Contrast(Luminance(words.Ink), Luminance(words.Plate)):F1} on black");
            True(words.Worst >= Readable, words.Name);
        }
        Console.WriteLine($"FA1_PICTURES {pictures} in {clock.Elapsed.TotalSeconds:F0} s");
        Costs(device, batch, white, assets, looks);
        Console.WriteLine("FA1_CHECK_PASS");
    }

    private static void Costs(GraphicsDevice device, SpriteBatch batch, Texture2D white, IAssetSource assets, FactionArtLook[] looks)
    {
        using var target = new RenderTarget2D(device, 480, 270);   // small: only the processor's part is measured
        device.SetRenderTarget(target);
        var ship = new Rectangle(135, 22, 175, 165); var view = device.Viewport;
        foreach (var look in looks)
        {
            using var art = new FactionArtRenderer(batch, white, assets);
            string[] teams = ["gataaran", "ironleague"];
            int most = 0, frames = 0; double longest = 0; var clock = Stopwatch.StartNew();
            while (!teams.All(art.IsReady))
            {
                foreach (string team in teams) art.Prepare(look, team);
                long start = Stopwatch.GetTimestamp(); art.Pump();
                longest = Math.Max(longest, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                most = Math.Max(most, art.Last.Bytes); frames++; Thread.Sleep(4);
            }
            double ready = clock.Elapsed.TotalMilliseconds;
            // One row of a picture may go over the limit.
            True(most <= FactionArtRenderer.UploadBytesPerFrame + 8192, $"no frame hands over more than its share ({most})");
            // Two seconds of frames with a change of team in every half second: the second round must allocate nothing.
            long bytes = 0; var times = new double[480];
            for (int round = 0; round < 2; round++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 240; i++)
                {
                    long start = Stopwatch.GetTimestamp(); double now = 10 + (round * 240 + i) / 60.0; string icon = teams[i / 30 % 2];
                    art.Prepare(look, icon); art.Pump();
                    art.DrawLobby(look, view, icon, Vector3.One, now); art.DrawLoadout(look, view, ship, icon, Vector3.One, now);
                    times[round * 240 + i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }
                bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Array.Sort(times);
            Console.WriteLine($"FA1_COST {look}: two teams ready after {ready:F0} ms and {frames} frames, at most {most / 1024} KiB and {longest:F1} ms in one; both screens drawn in {times[240]:F2} ms (median, processor side), {bytes} bytes allocated in 240 frames");
            True(bytes == 0, "drawing allocates nothing");
        }
        device.SetRenderTarget(null);
    }

    private static Vector3 Lightest(Color[] pixels, int width, Rectangle area)
    {
        double most = -1; Color found = default;
        for (int y = Math.Max(0, area.Top); y < Math.Min(area.Bottom, pixels.Length / width); y++)
            for (int x = area.Left; x < area.Right; x++)
            {
                var p = pixels[y * width + x]; int v = p.R * 3 + p.G * 10 + p.B;
                if (v > most) (most, found) = (v, p);
            }
        return found.ToVector3();
    }

    private static double Mean(Color[] pixels, int width, int height, Vector3 at)
    {
        long sum = 0; int count = 0; int half = (int)(at.Z * 0.42f);
        for (int y = Math.Max(0, (int)at.Y - half); y < Math.Min(height, (int)at.Y + half); y += 2)
            for (int x = Math.Max(0, (int)at.X - half); x < Math.Min(width, (int)at.X + half); x += 2) { var p = pixels[y * width + x]; sum += p.R + p.G + p.B; count++; }
        return sum / (double)count;
    }

    /// <summary>The real client: the picture follows the marked team, a change is soft, and the loadout's buttons, wheel and turning ship
    /// work in front of the picture.</summary>
    private static void Live(string work, string output, string size, string hud)
    {
        using (var client = Boot(work, size, hud, 25))
        {
            var state = client.Field<object>("_state").GetType();
            Choose(client, "a");
            client.Set("_state", Enum.Parse(state, "SideSelect"));
            // The client would leave this screen by itself; only its drawing is asked for.
            void Side(int marked, double now, string name)
            {
                client.Set("_state", Enum.Parse(state, "SideSelect")); client.Set("_sideSelectIndex", marked); client.Set("_nowSeconds", now);
                client.Call("UpdateFactionArt"); client.Game.GraphicsDevice.Clear(Color.Black); client.Call("DrawSideSelect");
                if (name.Length > 0) client.Save(Pixels(client.Game.GraphicsDevice), Path.Combine(output, $"side-{size}-{hud}-{name}"));
            }
            double at = client.Field<double>("_nowSeconds") + 1;
            string Shown() => client.Field<string>("_factionLobbyIcon");
            Side(0, at, ""); string first = Shown(); Side(0, at + 1, "first");
            Side(1, at + 2, ""); string second = Shown(); Side(1, at + 2.35, ""); Side(1, at + 3, "empty-team");
            // Now a player sits in the second team.
            var world = client.Field<object>("_session").GetType().GetProperty("World")!.GetValue(client.Field<object>("_session"))!;
            var ship = ((Allegiance.ClientCore.State.ClientWorld)world).Ships.Values.First();
            typeof(Allegiance.ClientCore.State.ShipEntity).GetProperty("SideId")!.SetValue(ship, (short)1);
            Side(1, at + 4, ""); string third = Shown(); Side(1, at + 4.35, "between"); Side(1, at + 5, "second");
            Console.WriteLine($"FA1_FOLLOWS row 1 '{first}', row 2 without players '{second}', with a player '{third}'");
            True((first, second, third) == ("ironleague", "", "gataaran"), "the picture follows the marked team");
        }
        using (var client = new HangarClient(Path.Combine(work, "b"), [.. size.Split('x').Select(int.Parse)], hud, 3))
        {
            client.OpenLoadout(); Choose(client, "a");
            LoadoutV2Layout Layout() => client.Field<LoadoutV2Layout>("_loadoutV2Layout");
            int wheel = 0;
            void Mouse(float x, float y, bool down = false) => client.Set("_hangarScriptMouse", new Microsoft.Xna.Framework.Input.MouseState((int)x, (int)y, wheel,
                down ? Microsoft.Xna.Framework.Input.ButtonState.Pressed : default, default, default, default, default));
            void Click(LoadoutV2Layout.Element e) { foreach (bool down in new[] { false, true, false }) { Mouse(e.Bounds.CenterX, e.Bounds.CenterY, down); client.Frame(); client.Frame(); } }
            // The ship turns.
            float spin = client.Field<float>("_hullPreviewSpin"); for (int i = 0; i < 20; i++) client.Frame();
            True(client.Field<float>("_hullPreviewSpin") != spin, "the ship turns");
            // A click on another hull chooses it.
            var shop = client.Field<ShopModel>("_shopModel"); short before = shop.EffectiveHullId;
            var hulls = Layout().Elements.Where(e => e.Kind == LoadoutV2Layout.Kind.Hull).ToArray();
            foreach (var hull in hulls) { Click(hull); if (shop.EffectiveHullId != before) break; }
            True(shop.EffectiveHullId != before, "a click chooses a hull");
            // The wheel scrolls the hull list, if it is longer than its box.
            int scroll = Layout().HullScroll; Mouse(hulls[0].Bounds.CenterX, hulls[0].Bounds.CenterY); client.Frame();
            wheel -= 120; Mouse(hulls[0].Bounds.CenterX, hulls[0].Bounds.CenterY); client.Frame(); client.Frame();
            bool longer = client.Field<LoadoutV2Presentation>("_loadoutV2Frame").Hulls.Count > Layout().HullCapacity;
            True(!longer || Layout().HullScroll != scroll, "the wheel scrolls");
            client.Save(Picture(client), Path.Combine(output, $"live-{size}-{hud}"));
            string moved = longer ? $"scrolled {scroll} to {Layout().HullScroll}" : "has nothing to scroll";
            Click(Layout().Elements.First(e => e.Kind == LoadoutV2Layout.Kind.Back));
            True(client.Field<LoadoutV2Layout?>("_loadoutV2Layout") is null, "the Back button closes the loadout");
            Console.WriteLine($"FA1_LIVE {size} {hud}: the ship turns, a click chose hull {shop.EffectiveHullId} instead of {before}, the wheel {moved}, Back closed the screen");
        }
    }
}
