using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

sealed partial class CockpitProof
{
    private VisualOptions Visuals => Get<VisualOptions>("_visuals");
    private CockpitInteriorState State => Get<CockpitInteriorState>("_cockpitState");

    private CockpitInteriorState _stateOn;

    /// <summary>With --displays every cabin these checks draw has the MA028 display in it.</summary>
    private bool WithDisplay => Has("--displays") || Has("--only-display");

    private void Interior(bool on)
    {
        Visuals.SetToggle(VisualFlags.CockpitInteriorKey, on);
        Visuals.SetToggle(VisualFlags.CockpitDisplaysKey, on && WithDisplay);
    }

    /// <summary>The frame with the interior, at full strength and with no mask left from an older frame.</summary>
    private Color[] DrawOn(bool keepLayout = false)
    {
        Interior(true);
        AllowDisplayUpdate();
        if (!keepLayout) { Redraw(); Redraw(); AllowDisplayUpdate(); }
        if (Get<CockpitInteriorRenderer?>("_cockpitInterior") is { } renderer)
        {
            renderer.Reset();
            typeof(CockpitInteriorRenderer).GetField("_presence", Hidden)!.SetValue(renderer, 1f);
        }
        var pixels = DrawFrame();
        _stateOn = State;
        Interior(false);
        return pixels;
    }

    /// <summary>Where the interior is when nothing holds it back.</summary>
    private bool[] BareInterior()
    {
        Interior(true); Redraw(); Redraw(); Interior(false);
        if (Get<object?>("_cockpitInterior") is null) throw new InvalidOperationException("no interior was drawn: " + State);
        var clean = DrawFrame(contacts: false);
        var renderer = Get<CockpitInteriorRenderer>("_cockpitInterior");
        var (view, proj, _) = Get<(Matrix, Matrix, Vector3)>("_frameCamera");
        var none = new CockpitFootprints();
        none.Begin(Size.X, Size.Y, view, proj);
        var own = Get<Dictionary<short, PredictedPose>>("_poses")[Own.ShipId];
        renderer.Reset();
        typeof(CockpitInteriorRenderer).GetField("_presence", Hidden)!.SetValue(renderer, 1f);
        Device.SetRenderTarget(Target());
        renderer.Draw(none, PoseConverter.ToXnaRotation(own.Orientation), view, proj, null, 0f, WithDisplay);
        renderer.Reset();
        return Differs(clean, Pixels());
    }

    private IEnumerator Script() => Has("--frame") ? Stills() : Has("--window") ? Window() : Has("--visibility") ? Visibility() : Checks();

    /// <summary>The game running by itself in its own window, which is then read back: no prepared frame, no
    /// capture target.</summary>
    private IEnumerator Window()
    {
        Set("_instantCameraTransitions", true);
        Set("_cameraMode", CameraMode.Cockpit);
        yield return 40;
        WorldStopped = true;
        foreach (string skin in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
        {
            Skin(skin);
            foreach (bool on in new[] { false, true })
            {
                Interior(on);
                int drawn = 0;
                int updates = Get<CockpitDisplay?>("_cockpitDisplay")?.Updates ?? 0;
                double since = Get<double>("_nowSeconds");
                for (int i = 0; i < 90; i++)
                {
                    yield return 0;
                    if (State == CockpitInteriorState.Drawn) drawn++;
                }
                var size = Size;
                var pixels = new Color[size.X * size.Y];
                Device.GetBackBufferData(pixels);
                Save($"window-{size.X}-{skin}-{(on ? "on" : "off")}", pixels);
                Console.WriteLine($"MA027 window {size.X}x{size.Y} {skin} flag {(on ? "on" : "off")}: interior on {drawn} of 90 frames, last {State}");
                Check(on ? drawn > 0 : drawn == 0, $"window {skin} {on}: {drawn} frames, {State}");
                if (!on || !WithDisplay) continue;
                updates = (Get<CockpitDisplay?>("_cockpitDisplay")?.Updates ?? 0) - updates;
                double seconds = Get<double>("_nowSeconds") - since;
                Console.WriteLine($"MA028 window {size.X}x{size.Y} {skin}: display {(Get<bool>("_cockpitDisplayReadable") ? "readable" : "plain")}, {updates} updates in {seconds:0.0} s");
                Check(updates <= seconds * CockpitDisplay.UpdatesPerSecond + 1, $"window {skin}: {updates} updates in {seconds:0.0} s");
            }
        }
        Interior(false);
    }

    private IEnumerator Checks()
    {
        // The settings the player's own frame may have; the cheapest are enough and the fastest here.
        Set("_chatFilterChatsToAll", false);
        Set("_instantCameraTransitions", true);
        Set("_cameraMode", CameraMode.Cockpit);
        lock (Session.Gate)
            foreach (var line in new[] { "Miner reports: helium in sector 4", "Enemy scouts at the aleph", "All ships: defend the garrison" })
                Session.World.PostSystemLine(line);
        yield return 40;
        WorldStopped = true;
        foreach (var size in sizes)
        {
            Resize(size);
            yield return 6;
            foreach (string skin in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
            {
                if (Has("--skin") && !Has(skin) || Has("--only-cost")) continue;
                Skin(skin);
                AddShips(1);
                yield return 6;
                string at = $"{size.X}x{size.Y} {skin}";
                foreach (var step in SkyComplete(at)) yield return step;
                if (Has("--only-display"))
                {
                    foreach (var step in Display(at, skin)) yield return step;
                    continue;
                }
                foreach (var step in Still(at)) yield return step;
                foreach (var step in Moving(at)) yield return step;
                Things(at);
                if (skin == HudSkinIds.Classic) foreach (var step in States(at)) yield return step;
            }
            if (Has("--cost") || Has("--only-cost")) foreach (var step in Cost($"{size.X}x{size.Y}")) yield return step;
        }
    }

    private float Focal => Size.Y * 0.5f * Get<(Matrix, Matrix, Vector3)>("_frameCamera").Item2.M22;

    /// <summary>A place that is drawn at a pixel, this far ahead.</summary>
    private Vector3 At(float x, float y, float ahead) =>
        new((x - Size.X * 0.5f) / Focal * ahead, (Size.Y * 0.5f - y) / Focal * ahead, ahead);

    /// <summary>One contact behind every part of the interior that shows, spread over a grid, and one in each
    /// corner of the view.</summary>
    private List<Vector2> Spots(bool[] interior)
    {
        const int columns = 8, rows = 6;
        var spots = new List<Vector2>();
        var size = Size;
        for (int row = 0; row < rows; row++)
            for (int column = 0; column < columns; column++)
            {
                var inside = new List<int>();
                for (int y = row * size.Y / rows; y < (row + 1) * size.Y / rows; y++)
                    for (int x = column * size.X / columns; x < (column + 1) * size.X / columns; x++)
                        if (interior[y * size.X + x]) inside.Add(y * size.X + x);
                if (inside.Count < 40) continue;
                int pick = inside[inside.Count / 2];
                spots.Add(new Vector2(pick % size.X, pick / size.X));
            }
        foreach (float x in new[] { 6f, size.X - 7f })
            foreach (float y in new[] { 6f, size.Y - 7f })
                spots.Add(new Vector2(x, y));
        // The display, whole: its middle and its corners.
        if (WithDisplay && DisplayCorners() is { } face)
        {
            spots.Add((face[0] + face[2]) * 0.5f);
            foreach (var corner in face) spots.Add(Vector2.Lerp(corner, (face[0] + face[2]) * 0.5f, 0.15f));
        }
        return spots;
    }

    /// <summary>Pixels that belong to a contact or the HUD must be the same with and without the interior.</summary>
    private (int Protected, int Wrong, int Shown) Compare(string what, Color[] on, Color[] off, bool[] bare)
    {
        // The contact itself in a view without a HUD, and then all the HUD draws, its marks and labels included.
        // Missile smoke is random from frame to frame: a pixel that two frames without an interior do not
        // agree on says nothing about the interior. Drawn first, right after the frame it is compared with.
        var again = DrawFrame();
        var noHud = DrawFrame(hud: false);
        var contact = Differs(noHud, DrawFrame(contacts: false, hud: false));
        var hud = Differs(off, noHud);
        var changed = Differs(on, off);
        int restless = 0;
        for (int i = 0; i < changed.Length; i++)
            if (again[i] != off[i]) { restless++; changed[i] = false; }
        int guarded = 0, wrong = 0, wrongHud = 0, behind = 0, shown = Count(changed);
        for (int i = 0; i < changed.Length; i++)
        {
            if (contact[i]) { guarded++; if (bare[i]) behind++; if (changed[i]) wrong++; }
            if (hud[i] && changed[i]) wrongHud++;
        }
        Console.WriteLine($"MA027 {what}: state {_stateOn}, {guarded} contact pixels ({behind} behind the interior), {wrong} changed; "
            + $"{Count(hud)} HUD pixels, {wrongHud} changed; {restless} pixels differ without an interior too; interior on {100.0 * shown / changed.Length:0.0}% of the view of {100.0 * Count(bare) / bare.Length:0.0}%");
        Check(wrong == 0, $"{what}: {wrong} contact pixels changed");
        Check(wrongHud == 0, $"{what}: {wrongHud} HUD pixels changed");
        if (wrong > 0 || wrongHud > 0)
        {
            foreach (int i in Enumerable.Range(0, changed.Length).Where(i => changed[i] && (contact[i] || hud[i])).Take(4))
                Console.WriteLine($"MA027   at {i % Size.X},{i / Size.X}: off {off[i]}, on {on[i]}, no HUD {noHud[i]}, contact {contact[i]}, HUD {hud[i]}");
            var map = new Color[changed.Length];
            for (int i = 0; i < map.Length; i++)
                map[i] = changed[i] && contact[i] ? Color.Red : changed[i] && hud[i] ? Color.Yellow : new Color(on[i].R / 2, on[i].G / 2, on[i].B / 2);
            Save("wrong-" + what.Replace(' ', '-').Replace('/', '-'), map);
        }
        return (guarded, wrong, shown);
    }

    private IEnumerable<int> Still(string at)
    {
        foreach (var (look, yaw) in new[] { ("ahead", 0f), ("left", HeadLook.Left), ("front right", HeadLook.FrontRight), ("rear", HeadLook.Rear) })
        {
            AddShips(1);
            yield return 2;
            Set("_headLookYaw", yaw);
            Place([new Vector3(0, 0, -3000)]);
            Check(Capture(), $"{at} {look}: a frame to draw");
            var bare = BareInterior();
            Check(Count(bare) > bare.Length / 100, $"{at} {look}: an interior to hide things behind");
            // A quiet view: what the player normally has.
            var off = DrawFrame();
            Check(Count(Differs(off, DrawFrame())) == 0, $"{at} {look}: the still frame is still");
            var on = DrawOn();
            Check(_stateOn == CockpitInteriorState.Drawn, $"{at} {look}: the interior is drawn ({_stateOn})");
            var (_, _, shown) = Compare($"{at} {look} quiet", on, off, bare);
            Check(shown > bare.Length / 500, $"{at} {look}: some of the interior shows");
            if (Has("--shots"))
            {
                Save($"{at}-{look}-on".Replace(' ', '-'), on);
                if (yaw == 0f) Save($"{at}-{look}-off".Replace(' ', '-'), off);
            }
            var spots = Spots(bare);
            AddShips(spots.Count);
            yield return 2;
            foreach (float ahead in new[] { 150f, 900f, 5000f })
            {
                Set("_headLookYaw", yaw);
                Capture();
                Place(spots.Select(s => At(s.X, s.Y, ahead)).ToArray());
                Capture();
                off = DrawFrame();
                on = DrawOn();
                Compare($"{at} {look} {spots.Count} contacts at {ahead:0}", on, off, bare);
                if (Has("--shots") && ahead == 900f) Save($"{at}-{look}-contacts".Replace(' ', '-'), on);
            }
        }
        Set("_headLookYaw", 0f);
        // A target, its pane and lead, an open chat line and the inventory, all at once.
        AddShips(3);
        SelectTarget(true);
        Call("SetComposeState", NativeComposeState.Chat);
        Get<System.Text.StringBuilder>("_chatBuffer").Append("regroup at the garrison and wait for the bomber");
        var panes = Get<ConsolePaneState>("_consolePanes");
        Set("_consolePanes", panes with { Inventory = true });
        for (int i = 0; i < 40; i++) { SelectTarget(true); yield return 0; }
        foreach (var where in new[] { new Vector2(0.06f, 0.3f), new Vector2(0.55f, 0.45f), new Vector2(0.9f, 0.62f) })
        {
            Capture();
            Place([At(Size.X * where.X, Size.Y * where.Y, 400f), At(40f, Size.Y - 40f, 500f), At(Size.X * 0.3f, Size.Y - 30f, 500f)]);
            SelectTarget(true);
            Capture();
            var bare = BareInterior();
            var off = DrawFrame();
            var on = DrawOn();
            Compare($"{at} busy HUD, target at {where.X:0.00} {where.Y:0.00}", on, off, bare);
            if (Has("--shots")) Save($"{at}-busy-{where.X * 100:0}".Replace(' ', '-'), on);
        }
        // The same panes on their way up: they cross the console.
        double now = Get<double>("_nowSeconds");
        var slides = Get<PaneSlideTracker>("_paneSlides");
        foreach (float share in new[] { 0.2f, 0.5f, 0.8f })
        {
            slides.Reset();
            foreach (var pane in new[] { SlidingPane.ChatComposition, SlidingPane.CommandPane, SlidingPane.TargetPane, SlidingPane.Inventory })
                slides.SetTarget(pane, now - share * PaneSlideTracker.NativeSlideSeconds, 1f);
            Capture();
            var bare = BareInterior();
            var off = DrawFrame();
            var on = DrawOn();
            Compare($"{at} panes {share * 100:0}% up", on, off, bare);
            if (Has("--shots") && share == 0.5f) Save($"{at}-panes-half-up".Replace(' ', '-'), on);
        }
        // Without the chat line the frame is another one, so the line was there to be compared.
        slides.Reset();
        slides.SetTarget(SlidingPane.ChatComposition, now - 2, 1f);
        Capture();
        var with = DrawFrame();
        Set("_consolePanes", panes);
        Call("SetComposeState", NativeComposeState.NotComposing);
        slides.Reset();
        Capture();
        int line = Count(Differs(with, DrawFrame()));
        Check(line > 300, $"{at} busy HUD: only {line} pixels of chat line and panes");
        SelectTarget(false);
    }

    private void SelectTarget(bool on)
    {
        var type = typeof(Game1).GetNestedType("AutopilotTarget", BindingFlags.NonPublic)!;
        var kind = typeof(Game1).GetNestedType("TargetKind", BindingFlags.NonPublic)!;
        Set("_autoTarget", !on ? null : Activator.CreateInstance(type, Enum.Parse(kind, "Ship"), FirstShip, "Contact 0", (short)-1, false, (short)-1));
    }

    /// <summary>Contacts that cross the view at 60 pixels a frame. Each frame has the HUD text boxes of the frame
    /// before, as in play.</summary>
    private IEnumerable<int> Moving(string at)
    {
        AddShips(6);
        yield return 2;
        Set("_headLookYaw", 0f);
        Capture();
        var bare = BareInterior();
        int late = 0, wrong = 0;
        for (int step = 0; step < 10; step++)
        {
            Place(Enumerable.Range(0, 6).Select(i =>
            {
                float along = step * 60f + i * 31f;
                return i % 2 == 0 ? At(along, Size.Y * (0.12f + 0.15f * i), 700f) : At(Size.X - along, Size.Y * (0.95f - 0.13f * i), 400f);
            }).ToArray());
            Capture();
            var on = DrawOn(keepLayout: step > 0);
            var off = DrawFrame();
            var changed = Differs(on, off);
            // The brackets and the ships must be clean; a label that jumped may lag by one frame.
            var noHud = DrawFrame(hud: false);
            var bareScene = DrawFrame(contacts: false, hud: false);
            for (int i = 0; i < changed.Length; i++)
            {
                if (!changed[i]) continue;
                if (noHud[i] != bareScene[i]) wrong++;
                if (off[i] != noHud[i]) late++;
            }
            if (step == 5 && Has("--shots")) Save($"{at}-moving".Replace(' ', '-'), on);
            DrawFrame();   // leaves this frame's text boxes for the next step
        }
        Console.WriteLine($"MA027 {at} moving 60 px a frame, 10 frames: {wrong} ship pixels changed, {late} mark or label pixels changed");
        Check(wrong == 0 && late == 0, $"{at} moving: {wrong} ship and {late} label pixels changed");
        Check(Count(bare) > 0, $"{at} moving: an interior");
    }

    /// <summary>Things without a bracket: rounds, missiles, mines and probes.</summary>
    private void Things(string at)
    {
        AddShips(1);
        Place([new Vector3(0, 0, -3000)]);
        Capture();
        var bare = BareInterior();
        var spots = Spots(bare);
        var frame = Get<FlightRenderSnapshot>("_frame");
        var (view, _, eye) = Get<(Matrix, Matrix, Vector3)>("_frameCamera");
        var toWorld = Matrix.Transpose(view);
        SimVec World(Vector3 p)
        {
            var w = eye + Vector3.TransformNormal(new Vector3(p.X, p.Y, -p.Z), toWorld);
            return new SimVec(w.X, w.Y, w.Z);
        }
        var rounds = (IList)Field("_frameProjectiles").GetValue(game)!;
        var roundType = Field("_frameProjectiles").FieldType.GetGenericArguments()[0];
        short side = Own.SideId;
        foreach (string kind in new[] { "rounds", "missiles", "mines", "probes" })
        {
            Capture();
            for (short i = 0; i < spots.Count; i++)
            {
                var where = World(At(spots[i].X, spots[i].Y, kind == "mines" ? 700f : 160f));
                switch (kind)
                {
                    case "rounds":
                        var flight = i % 2 == 0 ? new SimVec(500, 0, 0) : new SimVec(0, 300, 400);
                        rounds.Add(Activator.CreateInstance(roundType, where, flight, flight.Normalize(), (short)(i % 5 + 1), Environment.TickCount64,
                            where, (short)-1, 2f)!);   // spawn point, no launching ship, two seconds to fly
                        break;
                    case "missiles":
                        frame.Missiles.Add(new((short)(21000 + i), 34, where, new SimVec(1, 0, 0), (short)(1 - side), false, 1.0));
                        break;
                    case "mines":
                        frame.Mines.Add(new((short)(23000 + i), (short)(1 - side), 1, where, 1f, 0));
                        break;
                    case "probes":
                        frame.Probes.Add(new((short)(24000 + i), new(side, 1, where, 1f, 0)));
                        break;
                }
            }
            var off = DrawFrame();
            var none = DrawFrame(contacts: false);
            Check(Count(Differs(off, none)) > 20, $"{at} {kind}: something is drawn");
            var on = DrawOn();
            Compare($"{at} {spots.Count} {kind}", on, off, bare);
            rounds.Clear();
        }
    }

    /// <summary>Everything that is not the pilot's own flight in the cockpit: no interior, and the same frame.</summary>
    private IEnumerable<int> States(string at)
    {
        AddShips(1);
        yield return 2;
        void Expect(string what, params CockpitInteriorState[] allowed)
        {
            Capture();
            var off = DrawFrame();
            Interior(true);
            var on = DrawFrame();
            Interior(false);
            int changed = Count(Differs(on, off));
            Console.WriteLine($"MA027 {at} {what}: {State}, {changed} pixels changed");
            Check(allowed.Contains(State) && changed == 0, $"{at} {what}: {State}, {changed} pixels changed");
        }
        foreach (var mode in new[] { CameraMode.Chase, CameraMode.External, CameraMode.ExternalOrbit, CameraMode.Command })
        {
            Set("_cameraMode", mode);
            Expect(mode.ToString(), CockpitInteriorState.OtherCamera);
        }
        Set("_cameraMode", CameraMode.Cockpit);
        foreach (var (field, reason) in new[] { ("_minimapExpanded", CockpitInteriorState.ModalScreen), ("_mainMenuVisible", CockpitInteriorState.ModalScreen),
            ("_hudHidden", CockpitInteriorState.HudHidden), ("_dockedActive", CockpitInteriorState.NoFlight) })
        {
            Set(field, true);
            Expect(field, reason);
            Set(field, false);
        }
        Set("_turretCarrierId", FirstShip);
        Expect("turret", CockpitInteriorState.Turret);
        Set("_turretCarrierId", (short)-1);

        var hud = Get<object>("_frameHud");
        foreach (string flag in new[] { "Dead", "Ghost", "Docked", "Turret" })
        {
            Capture();
            object changed = Get<object>("_frameHud");
            changed.GetType().GetProperty(flag)!.SetValue(changed, true);
            Set("_frameHud", changed);
            var off = DrawFrame();
            Interior(true);
            var on = DrawFrame();
            Interior(false);
            int different = Count(Differs(on, off));
            Console.WriteLine($"MA027 {at} {flag}: {State}, {different} pixels changed");
            Check(State is CockpitInteriorState.NoFlight or CockpitInteriorState.Turret && different == 0, $"{at} {flag}: {State}, {different} changed");
        }
        Set("_frameHud", hud);

        // The hull becomes a lifepod, then the ship jumps back and forth between sectors.
        Interior(true);
        Capture(); Redraw(); Redraw();
        Check(State == CockpitInteriorState.Drawn, $"{at}: drawn before the changes ({State})");
        var frame = Get<FlightRenderSnapshot>("_frame");
        short me = Own.ShipId;
        var ship = frame.Ships[me];
        var catalog = Get<object>("_shopCatalog");
        var hulls = Get<Dictionary<short, Allegiance.Core.DataHullTypeIGC>>("_hullById");
        short pod = hulls.Values.First(h => h.HasCapability(Allegiance.Core.DataHullTypeIGC.HabmLifepod)).HullId;
        frame.Ships[me] = ship with { HullId = pod };
        Redraw(); Check(State == CockpitInteriorState.NoFlight, $"{at} ejected: {State}");
        Redraw(); Check(State == CockpitInteriorState.NoFlight, $"{at} in the pod: {State}");
        frame.Ships[me] = ship;
        Redraw(); Check(State == CockpitInteriorState.SceneChanged, $"{at} back in a hull: {State}");
        Redraw(); Check(State == CockpitInteriorState.Drawn, $"{at} second frame in a hull: {State}");
        var identity = frame.Identity;
        for (short i = 0; i < 4; i++)
        {
            frame.Identity = identity with { Sector = (short)(identity.Sector!.Value + i % 2 + 1) };
            Redraw();
            Check(State == CockpitInteriorState.SceneChanged, $"{at} rapid sector change {i}: {State}");
        }
        frame.Identity = identity;
        Redraw(); Redraw();
        var renderer = Get<CockpitInteriorRenderer>("_cockpitInterior");
        Check(State == CockpitInteriorState.Drawn && renderer.Presence < 0.05f, $"{at}: comes back faint ({State}, {renderer.Presence})");
        Interior(false);
        Console.WriteLine($"MA027 {at} eject and four sector changes: no interior on any changed frame");
        yield return 1;
    }

    private IEnumerable<int> Cost(string at)
    {
        var draw = typeof(Game1).GetMethod("DrawCockpitInterior", Hidden)!;
        foreach (int contacts in new[] { 0, 100 })
        {
            AddShips(Math.Max(contacts, 1));
            yield return 4;
            Set("_headLookYaw", 0f);
            Capture();
            Place(contacts == 0 ? [new Vector3(0, 0, -3000)] : Enumerable.Range(0, contacts).Select(i =>
                At(Size.X * ((i % 10) + 0.5f) / 10f, Size.Y * ((i / 10) + 0.5f) / 10f, 300f + 60f * i)).ToArray());
            Capture();
            var (view, proj, eye) = Get<(Matrix, Matrix, Vector3)>("_frameCamera");
            short me = Own.ShipId;
            var pose = Get<Dictionary<short, PredictedPose>>("_poses")[me];
            var call = (Interiors)Delegate.CreateDelegate(typeof(Interiors), game, draw);
            foreach (bool on in new[] { false, true })
            {
                Interior(on);
                Redraw(); Redraw();
                Device.SetRenderTarget(Target());
                // A collection asked for by another thread closes this thread's allocation block and counts what
                // was left of it as used, so none may happen while this counts.
                GC.Collect();
                bool quiet = GC.TryStartNoGCRegion(200L << 20);
                var times = new double[300];
                long bytes = 0, hits = 0, biggest = 0;
                for (int i = -300; i < times.Length; i++)
                {
                    Set("_hudFrame", unchecked(Get<uint>("_hudFrame") + 1));
                    long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                    call(me, pose, view, proj, eye);
                    double taken = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    long after = GC.GetAllocatedBytesForCurrentThread();
                    if (i >= 0) { times[i] = taken; bytes += after - before; if (after > before) { hits++; biggest = Math.Max(biggest, after - before); } }
                    // The software renderer queues; let it catch up outside the measured part.
                    if (on) Catch();
                }
                Device.SetRenderTarget(null);
                quiet &= System.Runtime.GCSettings.LatencyMode == System.Runtime.GCLatencyMode.NoGCRegion;
                if (quiet) GC.EndNoGCRegion();
                Check(quiet, $"{at} cost: no collection while counting bytes");
                Array.Sort(times);
                Check(on == (State == CockpitInteriorState.Drawn), $"{at} cost: {State}");
                Check(bytes == 0, $"{at} cost, {contacts} contacts, flag {on}: {bytes} bytes in {times.Length} frames");
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"MA027 cost {at}, {contacts} contacts, flag {(on ? "on" : "off")}: interior step median {times[150]:0.0000} ms, 95th {times[285]:0.0000} ms, {(double)bytes / times.Length:0.##} bytes a frame ({hits} frames, largest {biggest}), footprints {(on ? Get<CockpitFootprints>("_cockpitFootprints").Count : 0)}"));
            }
            if (WithDisplay) DisplayCost($"{at}, {contacts} contacts", call, me, pose, view, proj, eye);
            // The part that grows with the number of contacts: working out the footprints, without drawing.
            var scene = typeof(Game1).GetMethod("ProtectScene", Hidden)!.CreateDelegate<Gathers>(game);
            var hudPart = typeof(Game1).GetMethod("ProtectHud", Hidden)!.CreateDelegate<Zones>(game);
            var footprints = Get<CockpitFootprints>("_cockpitFootprints");
            var gather = new double[300];
            for (int i = -300; i < gather.Length; i++)
            {
                long start = Stopwatch.GetTimestamp();
                footprints.Begin(Size.X, Size.Y, view, proj);
                scene(footprints, me, eye, view);
                hudPart(footprints, Size.X, Size.Y);
                if (i >= 0) gather[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            Array.Sort(gather);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"MA027 cost {at}, {contacts} contacts, footprints alone: median {gather[150]:0.0000} ms, 95th {gather[285]:0.0000} ms"));
            // The whole frame, off and on in turn.
            // In blocks: a frame after one without an interior has none either.
            var whole = new[] { new List<double>(), new List<double>() };
            for (int block = 0; block < 6; block++)
            {
                Interior(block % 2 != 0);
                for (int i = -4; i < 10; i++)
                {
                    long start = Stopwatch.GetTimestamp();
                    Redraw();
                    double taken = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    Catch();
                    if (i >= 0) whole[block % 2].Add(taken);
                }
                Check(block % 2 == 0 || State == CockpitInteriorState.Drawn, $"{at} whole frame: {State}");
            }
            Device.SetRenderTarget(null);
            Interior(false);
            foreach (var list in whole) list.Sort();
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"MA027 cost {at}, {contacts} contacts, whole frame CPU: off median {whole[0][15]:0.00} ms, 95th {whole[0][28]:0.00} ms; on median {whole[1][15]:0.00} ms, 95th {whole[1][28]:0.00} ms"));
        }
    }

    private readonly Color[] _one = new Color[1];
    private RenderTarget2D? _tick;

    /// <summary>Wait for the software renderer, by reading back a target of one pixel: reading the frame itself
    /// would allocate all of it, and the collections that follow would spoil the byte count.</summary>
    private void Catch()
    {
        _tick ??= new RenderTarget2D(Device, 1, 1);
        Device.SetRenderTarget(_tick);
        Device.Clear(Color.Black);
        Device.SetRenderTarget(null);
        _tick.GetData(_one);
        Device.SetRenderTarget(Target());
    }

    private delegate void Gathers(CockpitFootprints into, short me, Vector3 eye, in Matrix view);
    private delegate void Zones(CockpitFootprints into, int width, int height);
    private delegate void Interiors(short me, PredictedPose pose, in Matrix view, in Matrix proj, Vector3 eye);
}
