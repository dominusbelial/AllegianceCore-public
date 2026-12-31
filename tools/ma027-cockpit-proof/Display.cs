using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

/// <summary>MA028 — the display on the console: its values beside the HUD's, what makes it go dark, the device state
/// it leaves behind, how much of it can be seen, and its cost.</summary>
sealed partial class CockpitProof
{
    private CockpitDisplay? Panel => Get<CockpitDisplay?>("_cockpitDisplay");

    private static FieldInfo PanelField(string name) => typeof(CockpitDisplay).GetField(name, Hidden)!;

    /// <summary>The checks stop the clock, and the display does not draw twice at one time.</summary>
    private void AllowDisplayUpdate()
    {
        if (Panel is { } panel) PanelField("_lastSlot").SetValue(panel, long.MinValue);
    }

    private Vector2[]? DisplayCorners()
    {
        var (view, proj, _) = Get<(Matrix, Matrix, Vector3)>("_frameCamera");
        var own = Get<Dictionary<short, PredictedPose>>("_poses")[Own.ShipId];
        var corners = new Vector2[4];
        return CockpitDisplayPanel.TryProject(PoseConverter.ToXnaRotation(own.Orientation), view, proj, Size.X, Size.Y, corners) ? corners : null;
    }

    /// <summary>Change the telemetry of the prepared frame, which the HUD and the display both read.</summary>
    private void SetTelemetry(params (string Name, object? Value)[] values)
    {
        object hud = Get<object>("_frameHud");
        var property = hud.GetType().GetProperty("Telemetry")!;
        object own = property.GetValue(hud)!;
        foreach (var (name, value) in values) own.GetType().GetProperty(name)!.SetValue(own, value);
        property.SetValue(hud, own);
        Set("_frameHud", hud);
    }

    private Color[] ScreenPixels(Texture2D screen)
    {
        var pixels = new Color[screen.Width * screen.Height];
        screen.GetData(pixels);
        return pixels;
    }

    private IEnumerable<int> Display(string at, string skin)
    {
        bool modern = skin == HudSkinIds.Modern;
        AddShips(1);
        yield return 2;
        Set("_headLookYaw", 0f);
        Place([new Vector3(0, 0, -3000)]);
        Capture();
        Interior(true);
        Redraw(); Redraw();
        var corners = DisplayCorners();
        Check(corners is not null, $"{at} display: on the screen");
        if (corners is null) yield break;
        bool readable = Get<bool>("_cockpitDisplayReadable");
        float glyph = CockpitDisplayPanel.GlyphPixels(corners);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"MA028 {at}: face {corners[0].X:0},{corners[0].Y:0} to {corners[2].X:0},{corners[2].Y:0}, digits {glyph:0.0} px, {(readable ? "text" : "plain panel")}"));
        Check(readable == (Size.Y >= 1080), $"{at} display: readable {readable}");
        if (!readable)
        {
            Check(Panel?.Screen is null, $"{at} display: no image is kept for a plain panel");
            var dark = DrawOn();
            SetTelemetry(("HullFraction", 0.11f));
            var darkToo = DrawOn();
            // The same cabin: the HUD's own gauge may differ, the panel may not.
            int moved = 0;
            for (int y = (int)corners[0].Y; y < corners[2].Y; y++)
                for (int x = (int)corners[0].X; x < corners[2].X; x++)
                    if (dark[y * Size.X + x] != darkToo[y * Size.X + x]) moved++;
            Check(moved == 0, $"{at} display: a plain panel shows nothing ({moved} pixels)");
            yield break;
        }

        // Values: the same as in the HUD model that this very frame's HUD was drawn from.
        var gun = new WeaponStatusRow(0, "Gatling", true, 40, 200, WeaponStatus.Ready);
        var second = new WeaponStatusRow(1, "Mini-gun with a very long name", true, 0, 200, WeaponStatus.Depleted);
        Color[]? previous = null;
        var cases = new (string What, (string, object?)[] Values)[]
        {
            ("full", [("HullFraction", 1f), ("ShieldFraction", 1f), ("AmmoFraction", 1f), ("FuelFraction", 1f), ("EnergyFraction", 1f), ("Throttle", 1f),
                ("GroupFire", true), ("WeaponSystems", new[] { gun })]),
            ("empty", [("HullFraction", 0f), ("ShieldFraction", 0f), ("AmmoFraction", 0f), ("FuelFraction", 0f), ("EnergyFraction", 0f), ("Throttle", -1f),
                ("ControlState", 0), ("Power", 0f), ("AfterburnerActive", false), ("GroupFire", false), ("SelectedMount", 1), ("WeaponSystems", new[] { gun, second })]),
            ("halves", [("HullFraction", 0.125f), ("ShieldFraction", 0.375f), ("AmmoFraction", 0.625f), ("FuelFraction", 0.005f), ("EnergyFraction", 0.995f),
                ("Throttle", 0f), ("SelectedMount", 0)]),
            ("taking damage", [("HullFraction", 0.43f), ("Flashing", true)]),
            ("unknown", [("WeaponSystems", Array.Empty<WeaponStatusRow>()), ("SelectedMount", 3), ("HullFraction", 0.8f), ("Flashing", false)]),
        };
        foreach (var (what, values) in cases)
        {
            SetTelemetry(values);
            AllowDisplayUpdate();
            Redraw();
            SameAsHud($"{at} display {what}", modern);
            var image = ScreenPixels(Panel!.Screen!);
            Check(previous is null || Count(Differs(image, previous)) > 50, $"{at} display {what}: the image changed");
            previous = image;
            if (Has("--shots")) Save($"{at}-display-{what}".Replace(' ', '-'), DrawOn());
            Interior(true);
        }
        // A sweep, as in play: every step shows.
        for (int step = 0; step <= 40; step++)
        {
            float share = step / 40f;
            SetTelemetry(("HullFraction", share), ("ShieldFraction", 1f - share), ("FuelFraction", share * share), ("EnergyFraction", share * 0.5f));
            AllowDisplayUpdate();
            Redraw();
            SameAsHud($"{at} display sweep {step}", modern);
        }

        // Nothing changed: nothing is drawn. Changed within a fifteenth of a second: not yet.
        AllowDisplayUpdate();
        int before = Panel!.Updates;
        for (int i = 0; i < 5; i++) Redraw();
        Check(Panel.Updates == before, $"{at} display: {Panel.Updates - before} updates without a change");
        double now = Get<double>("_nowSeconds");
        for (int i = 0; i < 60; i++)
        {
            Set("_nowSeconds", now + 1 + i / 60.0);
            SetTelemetry(("HullFraction", i / 60f));
            Redraw();
        }
        int updates = Panel.Updates - before;
        Check(updates is >= 15 and <= 16, $"{at} display: {updates} updates in a second of 60 changes");
        Set("_nowSeconds", now);
        Console.WriteLine($"MA028 {at}: values equal the HUD's in {cases.Length} states and a sweep of 41; {updates} updates in one second of 60 changes");

        // The HUD told to hide its gauges: the display does not know them either.
        var settings = Get<HudSettings>("_hudSettings");
        settings.ShowCenterHud = false;
        AllowDisplayUpdate();
        Redraw();
        Check(Drawn().Rows.ToArray().All(r => r.Value == CockpitDisplayContent.Unknown), $"{at} display: gauges hidden on the HUD are hidden here");
        settings.ShowCenterHud = true;

        KeepsDeviceState(at);
        foreach (var step in GoesDark(at)) yield return step;
        Interior(false);
    }

    private CockpitDisplayContent Drawn() => (CockpitDisplayContent)PanelField("_drawn").GetValue(Panel)!;

    private void SameAsHud(string what, bool modern)
    {
        Check(Panel?.Screen is not null, what + ": an image");
        Device.SetRenderTarget(Target());
        var model = (HudModel)Call("DrawHud")!;
        Device.SetRenderTarget(null);
        var rows = Drawn().Rows;
        foreach (var gauge in model.Gauges)
        {
            string hud = modern ? HudStringCache.Percent(gauge.Fraction) : HudFormat.FormatPercent(gauge.Fraction) + "%";
            bool found = false;
            foreach (ref readonly var row in rows)
            {
                if (row.Label != gauge.Label) continue;
                found = true;
                Check(row.Value == hud, $"{what}: {row.Label} {row.Value}, HUD {hud}");
                Check(row.Color == new Color(gauge.Color.R, gauge.Color.G, gauge.Color.B), $"{what}: {row.Label} colour");
            }
            Check(found, $"{what}: {gauge.Label} is there");
        }
        var own = model.Telemetry!.Value;
        var mounted = own.WeaponSystems.Where(w => w.MountId == own.SelectedMount).Select(w => w.Name).FirstOrDefault();
        string weapon = own.GroupFire ? "WEAPONS: ALL" : mounted ?? $"MOUNT {own.SelectedMount}";
        Check(Drawn().Weapon == weapon, $"{what}: weapon {Drawn().Weapon}, HUD {weapon}");
    }

    /// <summary>An update in the middle of anything leaves target, viewport, scissor, state and pixels alone.</summary>
    private void KeepsDeviceState(string at)
    {
        using var other = new RenderTarget2D(Device, 300, 200, false, SurfaceFormat.Color, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
        using var texture = new Texture2D(Device, 2, 2);
        using var odd = new BlendState { ColorSourceBlend = Blend.InverseSourceColor, ColorDestinationBlend = Blend.One };
        using var clip = new RasterizerState { ScissorTestEnable = true, CullMode = CullMode.CullClockwiseFace };
        var content = new CockpitDisplayContent();
        for (int round = 0; round < 2; round++)
        {
            // The second time with the target gone, so that it is made anew in there.
            if (round == 1) ((RenderTarget2D)PanelField("_target").GetValue(Panel)!).Dispose();
            foreach (var target in new[] { other, null })
            {
                Device.SetRenderTarget(target);
                Device.Clear(new Color(12, 34, 56));
                Device.Viewport = new Viewport(11, 13, 97, 71, 0.1f, 0.9f);
                Device.ScissorRectangle = new Rectangle(5, 6, 70, 80);
                Device.BlendState = odd;
                Device.BlendFactor = new Color(1, 2, 3, 4);
                Device.DepthStencilState = DepthStencilState.DepthRead;
                Device.RasterizerState = clip;
                Device.SamplerStates[0] = SamplerState.AnisotropicWrap;
                Device.Textures[0] = texture;
                AllowDisplayUpdate();
                Panel!.Forget();
                int before = Panel.Updates;
                Panel.Update(content, 0);
                var bound = Device.GetRenderTargets();
                Check(Panel.Updates == before + 1, $"{at} display state: it did draw");
                Check(target is null ? bound.Length == 0 : bound.Length == 1 && bound[0].RenderTarget == target, $"{at} display state: target");
                var view = Device.Viewport;
                Check(view.Bounds == new Rectangle(11, 13, 97, 71) && view.MinDepth == 0.1f && view.MaxDepth == 0.9f, $"{at} display state: viewport {view}");
                Check(Device.ScissorRectangle == new Rectangle(5, 6, 70, 80), $"{at} display state: scissor {Device.ScissorRectangle}");
                Check(Device.BlendState == odd && Device.BlendFactor == new Color(1, 2, 3, 4) && Device.DepthStencilState == DepthStencilState.DepthRead
                    && Device.RasterizerState == clip && Device.SamplerStates[0] == SamplerState.AnisotropicWrap && Device.Textures[0] == texture,
                    $"{at} display state: blend, depth, raster, sampler or texture");
                Device.SetRenderTarget(null);
                if (target is null) continue;
                var pixels = new Color[target.Width * target.Height];
                target.GetData(pixels);
                Check(pixels.All(p => p == new Color(12, 34, 56)), $"{at} display state: pixels of the bound target");
            }
        }
        // The window was bound last; binding it again would not reset this.
        Device.Viewport = new Viewport(0, 0, Size.X, Size.Y);
        Device.Textures[0] = null;
        Device.BlendState = BlendState.Opaque;
        Device.RasterizerState = RasterizerState.CullCounterClockwise;
        Device.SamplerStates[0] = SamplerState.LinearClamp;
        Console.WriteLine($"MA028 {at}: target, viewport, scissor, state and pixels are the same after an update");
    }

    /// <summary>What ends a flight, or the image, leaves no old values behind.</summary>
    private IEnumerable<int> GoesDark(string at)
    {
        void Fly(string after)
        {
            AllowDisplayUpdate();
            Redraw(); Redraw(); Redraw();
            Check(State == CockpitInteriorState.Drawn && Panel!.Screen is not null, $"{at} display after {after}: back ({State})");
        }
        void Dark(string what, CockpitInteriorState expected)
        {
            Check(State == expected && Panel!.Screen is null, $"{at} display, {what}: {State}, image {(Panel!.Screen is null ? "gone" : "kept")}");
        }
        Capture();
        Fly("a new frame");
        int targets = Panel!.TargetsMade;
        var frame = Get<FlightRenderSnapshot>("_frame");
        short me = Own.ShipId;

        var ship = frame.Ships[me];
        short otherHull = Get<Dictionary<short, Allegiance.Core.DataHullTypeIGC>>("_hullById").Values
            .First(h => h.HullId != ship.HullId && !h.HasCapability(Allegiance.Core.DataHullTypeIGC.HabmLifepod)).HullId;
        frame.Ships[me] = ship with { HullId = otherHull };
        Redraw(); Dark("ship change", CockpitInteriorState.SceneChanged);
        Fly("a ship change");
        frame.Ships[me] = ship;
        Redraw(); Fly("the old ship");

        var identity = frame.Identity;
        frame.Identity = identity with { Sector = (short)(identity.Sector!.Value + 1) };
        Redraw(); Dark("sector change", CockpitInteriorState.SceneChanged);
        Fly("a sector change");
        frame.Identity = identity;
        Redraw();

        foreach (string end in new[] { "Dead", "Docked" })
        {
            var kept = Get<object>("_frameHud");
            object changed = Get<object>("_frameHud");
            changed.GetType().GetProperty(end)!.SetValue(changed, true);
            Set("_frameHud", changed);
            Redraw(); Dark(end, CockpitInteriorState.NoFlight);
            Redraw(); Dark(end + ", next frame", CockpitInteriorState.NoFlight);
            Set("_frameHud", kept);
            Fly(end);
        }
        // No telemetry at all.
        var whole = Get<object>("_frameHud");
        object none = Get<object>("_frameHud");
        none.GetType().GetProperty("Telemetry")!.SetValue(none, null);
        Set("_frameHud", none);
        Redraw(); Dark("no telemetry", CockpitInteriorState.NoFlight);
        Set("_frameHud", whole);
        Fly("no telemetry");
        Check(Panel.TargetsMade == targets, $"{at} display: {Panel.TargetsMade - targets} new targets for ship, sector, death and docking");

        // The window changes and changes back; the image is the same one.
        var size = Size;
        Resize(new Point(1280, 720));
        yield return 6;
        Interior(true);
        Capture(); Redraw(); Redraw(); Redraw();
        Check(State == CockpitInteriorState.Drawn && !Get<bool>("_cockpitDisplayReadable") && Panel.Screen is null, $"{at} display at 1280x720: plain ({State})");
        Resize(size);
        yield return 6;
        Interior(true);
        Capture();
        Fly("a resize");
        Check(Panel.TargetsMade == targets, $"{at} display: {Panel.TargetsMade - targets} new targets for a resize");

        // The target is lost: dark in that frame, and there again with the next update.
        var corners = DisplayCorners()!;
        var good = DrawOn();
        Interior(true);
        ((RenderTarget2D)PanelField("_target").GetValue(Panel)!).Dispose();
        PanelField("_lastSlot").SetValue(Panel, (long)Math.Floor(Get<double>("_nowSeconds") * CockpitDisplay.UpdatesPerSecond));
        Check(Panel.Screen is null, $"{at} display: a lost target is not shown");
        Redraw();
        var lost = Pixels();
        Check(State == CockpitInteriorState.Drawn, $"{at} display: a lost target leaves the cabin ({State})");
        Check(Flat(lost, corners, $"{at} without a target"), $"{at} display: a plain dark panel without a target");
        Check(!Flat(good, corners), $"{at} display: text with one");
        Fly("a lost target");
        Check(Panel.TargetsMade == targets + 1, $"{at} display: one new target after a loss, not {Panel.TargetsMade - targets}");

        // Drawing fails: dark for good, and the game goes on.
        ((IDisposable)PanelField("_batch").GetValue(Panel)!).Dispose();
        PanelField("_batch").SetValue(Panel, null);
        var font = PanelField("_font");
        var kept2 = font.GetValue(Panel);
        font.SetValue(Panel, null);
        SetTelemetry(("HullFraction", 0.37f));
        AllowDisplayUpdate();
        Redraw();
        var failed = Pixels();
        Check(State == CockpitInteriorState.Drawn && Panel.Screen is null && Flat(failed, corners, $"{at} after an error"), $"{at} display: a plain dark panel after an error ({State})");
        font.SetValue(Panel, kept2);
        // A working one for the checks that follow.
        Panel.Dispose();
        Set("_cockpitDisplay", null);
        Redraw(); Redraw();
        Check(Panel?.Screen is not null, $"{at} display: a new one after that");
        Console.WriteLine($"MA028 {at}: ship change, sector change, death, docking, no telemetry, resize, lost target and an error in drawing: no old value stays");
    }

    /// <summary>One colour, but for the soft edge of a hole: nothing brighter than the dark panel.</summary>
    private bool Flat(Color[] pixels, Vector2[] corners, string? wanted = null)
    {
        for (int y = (int)corners[0].Y + 3; y < corners[2].Y - 3; y++)
            for (int x = (int)corners[0].X + 3; x < corners[2].X - 3; x++)
            {
                var p = pixels[y * Size.X + x];
                if (p.R <= 14 && p.G <= 20 && p.B <= 24) continue;
                if (wanted is not null)   // what is there instead, for whoever reads the failure
                {
                    Console.WriteLine($"MA028 {wanted}: {p} at {x},{y}");
                    Save("bright-" + wanted.Replace(' ', '-'), pixels);
                }
                return false;
            }
        return true;
    }

    /// <summary>How often the display can be seen: many places and headings in the sector, looking ahead.</summary>
    private IEnumerator Visibility()
    {
        Set("_instantCameraTransitions", true);
        Set("_cameraMode", CameraMode.Cockpit);
        yield return 40;
        WorldStopped = true;
        const int views = 200;
        foreach (string skin in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
        {
            if (Has("--skin") && !Has(skin)) continue;
            Skin(skin);
            foreach (int ships in new[] { 0, 20 })
            {
                // One kind to a run: the connection does not outlive a world that stands still for long.
                if (Has("--fight") != ships > 0) continue;
                AddShips(Math.Max(ships, 1));
                yield return 6;
                var random = new Random(28);
                float Any(float from, float to) => from + random.NextSingle() * (to - from);
                int drawn = 0, whole = 0, most = 0;
                double clear = 0;
                // The other place on the console that the HUD leaves, for comparison: left of the target pane.
                int leftWhole = 0; double leftClear = 0;
                var shares = new List<double>();
                Interior(true);
                Capture();
                for (int i = 0; i < views; i++)
                {
                    var heading = new Orientation();
                    heading.Yaw(Any(-MathF.PI, MathF.PI));
                    heading.Pitch(Any(-1.2f, 1.2f));
                    heading.Roll(Any(-MathF.PI, MathF.PI));
                    var berth = Berth();
                    var place = new SimVec(berth.X + Any(-1500, 1500), berth.Y + Any(-1500, 1500), berth.Z + Any(-600, 600));
                    Get<Dictionary<short, PredictedPose>>("_poses")[Own.ShipId] = new PredictedPose(place, heading);
                    lock (Session.Gate) Call("CaptureRenderSnapshot", new GameTime(TimeSpan.FromSeconds(100), TimeSpan.Zero));
                    // A furball: twenty ships within 2,500 m, in front of the ship or not.
                    Place(Enumerable.Range(0, Math.Max(ships, 1)).Select(_ => ships == 0 ? new Vector3(0, 0, -3000)
                        : new Vector3(Any(-1500, 1500), Any(-900, 900), Any(-1000, 2500))).ToArray());
                    AllowDisplayUpdate();
                    Redraw(); Redraw();
                    if (Has("--shots") && i < 6)
                    {
                        // At full strength: no time passes here for the cabin to fade in.
                        Save($"visibility-{skin}-{ships}-{i}", DrawOn());
                        Interior(true);
                        Redraw();
                    }
                    if (State != CockpitInteriorState.Drawn) { shares.Add(0); continue; }
                    drawn++;
                    var footprints = Get<CockpitFootprints>("_cockpitFootprints");
                    var c = DisplayCorners()!;
                    double share = Clear(footprints, c[0], c[2]);
                    shares.Add(share);
                    clear += share;
                    if (share >= 0.999) whole++;
                    if (share >= 0.8) most++;
                    double left = Clear(footprints, new Vector2(Size.X * 0.5f - 390f * Size.Y / 1080f, Size.Y * 0.5f + 448f * Size.Y / 1080f),
                        new Vector2(Size.X * 0.5f - 750f * Size.Y / 1080f, Size.Y * 0.5f + 536f * Size.Y / 1080f));
                    leftClear += left;
                    if (left >= 0.999) leftWhole++;
                }
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"MA028 visibility {Size.X}x{Size.Y} {skin}, {ships} ships, {views} views: cabin in {100.0 * drawn / views:0}%; display whole in {100.0 * whole / views:0}%, at least four fifths in {100.0 * most / views:0}%, clear on average {100.0 * clear / views:0}%; left of the target pane instead: whole in {100.0 * leftWhole / views:0}%, clear {100.0 * leftClear / views:0}%"));
            }
        }
        Interior(false);
        var (_, scene, _) = Get<(Matrix, Matrix, Vector3)>("_frameCamera");
        foreach (var (w, h) in new[] { (800, 480), (1280, 720), (1366, 768), (1600, 900), (1920, 1080), (1920, 1200), (2560, 1080), (2560, 1440), (3440, 1440), (3840, 2160) })
        {
            // The scene's own field of view, at another window.
            var proj = scene;
            proj.M11 = scene.M22 * h / w;
            var zones = new CockpitFootprints();
            zones.Begin(w, h, Matrix.Identity, proj);
            CockpitHudZones.Protect(zones, w, h);
            var c = new Vector2[4];
            bool seen = CockpitDisplayPanel.TryProject(Matrix.Identity, Matrix.Identity, proj, w, h, c);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"MA028 window {w}x{h}: digits {(seen ? CockpitDisplayPanel.GlyphPixels(c) : 0):0.0} px, {(seen ? 100 * Clear(zones, c[0], c[2]) : 0):0}% outside the HUD's permanent places, {(seen && CockpitDisplayPanel.Readable(c, zones, 0, zones.Count) ? "text" : "plain panel")}"));
        }
    }

    private static double Clear(CockpitFootprints footprints, Vector2 a, Vector2 b)
    {
        int good = 0;
        for (int y = 0; y < 24; y++)
            for (int x = 0; x < 24; x++)
            {
                var at = new Vector2(MathHelper.Lerp(a.X, b.X, (x + 0.5f) / 24f), MathHelper.Lerp(a.Y, b.Y, (y + 0.5f) / 24f));
                if (footprints.CoverageAt(at.X, at.Y) < 0.05f) good++;
            }
        return good / 576.0;
    }

    /// <summary>The cabin alone, with the display idle, and with a new value in every frame, one after the other in
    /// each round so that a busy machine disturbs all three alike.</summary>
    private void DisplayCost(string at, Interiors call, short me, PredictedPose pose, Matrix view, Matrix proj, Vector3 eye)
    {
        var prepare = typeof(Game1).GetMethod("PrepareCockpitDisplay", Hidden)!.CreateDelegate<Action>(game);
        // Telemetry with every percent of hull, made before anything is counted.
        object hud = Get<object>("_frameHud");
        var property = hud.GetType().GetProperty("Telemetry")!;
        var frames = new object[101];
        for (int i = 0; i < frames.Length; i++)
        {
            object own = property.GetValue(hud)!;
            own.GetType().GetProperty("HullFraction")!.SetValue(own, i / 100f);
            object copy = Get<object>("_frameHud");
            property.SetValue(copy, own);
            frames[i] = copy;
        }
        var names = new[] { "cabin alone", "cabin with display, idle", "cabin with display, updated every frame" };
        var times = new double[3][];
        var bytes = new long[3];
        double clock = Get<double>("_nowSeconds");
        for (int kind = 0; kind < 3; kind++) times[kind] = new double[600];
        Device.SetRenderTarget(Target());
        for (int kind = 0; kind < 3; kind++) Run(kind, 40, false);
        for (int round = 0; round < 6; round++)
            for (int kind = 0; kind < 3; kind++) Run(kind, 100, true, round * 100);
        Device.SetRenderTarget(null);
        Set("_nowSeconds", clock);
        for (int kind = 0; kind < 3; kind++)
        {
            Array.Sort(times[kind]);
            Check(bytes[kind] == 0, $"{at} {names[kind]}: {bytes[kind]} bytes in 600 frames");
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"MA028 cost {at}, {names[kind]}: median {times[kind][300]:0.0000} ms, 95th {times[kind][570]:0.0000} ms, {bytes[kind]} bytes in 600 frames"));
        }
        Interior(true);

        void Run(int kind, int count, bool keep, int from = 0)
        {
            Visuals.SetToggle(VisualFlags.CockpitInteriorKey, true);
            Visuals.SetToggle(VisualFlags.CockpitDisplaysKey, kind > 0);
            GC.Collect();
            bool quiet = GC.TryStartNoGCRegion(200L << 20);
            int before = Panel?.Updates ?? 0;
            for (int i = -10; i < count; i++)
            {
                // Setting a field by reflection allocates; that is outside what is counted.
                Set("_hudFrame", unchecked(Get<uint>("_hudFrame") + 1));
                clock += 1;
                Set("_nowSeconds", clock);
                if (kind == 2) Set("_frameHud", frames[(i + 10) % 101]);
                long allocated = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                prepare();
                call(me, pose, view, proj, eye);
                double taken = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
                if (i >= 0 && keep) { times[kind][from + i] = taken; bytes[kind] += allocated; }
                Catch();
            }
            quiet &= System.Runtime.GCSettings.LatencyMode == System.Runtime.GCLatencyMode.NoGCRegion;
            if (quiet) GC.EndNoGCRegion();
            Check(quiet, $"{at} {names[kind]}: no collection while counting bytes");
            int updates = (Panel?.Updates ?? 0) - before;
            if (keep && Get<bool>("_cockpitDisplayReadable"))
                Check(kind == 2 ? updates >= count : updates <= 1, $"{at} {names[kind]}: {updates} updates in {count} frames");
        }
    }
}
