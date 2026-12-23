using System.Collections;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.MonoGame.Vr;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;

sealed partial class ComfortProof
{
    private delegate void DrawVignette(in VrStereoFrame frame, in VrEyeView eye, Matrix projection);
    private static readonly string[] Skins = [HudSkinIds.Classic, HudSkinIds.Modern];
    private readonly List<VrStop> _stops = [];
    private Point _eye = new(480, 534);

    private VrVignetteMotion Motion => Get<VrVignetteMotion>("_vrVignetteMotion");
    private VrSnapTurn Snap => Get<VrSnapTurn>("_vrSnap");
    private OwnShipSimulator Sim => Get<OwnShipSimulator>("_ownSim");
    private VrFrameSinkHost Host => Get<VrFrameSinkHost>("_vrHost");
    private bool Stereo => Get<bool>("_vrEyesDrawn");
    private string? Notice => Get<string?>("_vrNotice");
    private void Comfort(VrVignetteLevel vignette, bool snap) => Call("ApplyVrComfort", vignette, snap);
    private void Darken(float amount) => typeof(VrVignetteMotion).GetProperty("Amount")!.SetValue(Motion, amount);

    private IEnumerator Checks()
    {
        foreach (int frames in StopWorld()) yield return frames;
        game.VrSinkAgain = () => _sink = new FakeHeadset(_eye);
        var told = Host.Stopped;
        Host.Stopped = why => { _stops.Add(why); told!(why); };

        foreach (string skin in Skins)
        {
            Get<HudSkinSwitcher>("_hudSkins").Request(skin);
            yield return 6;
            Prepare();
            VignetteStaysBehindTheHud(skin, 0f);
            VignetteStaysBehindTheHud(skin, 6f);
            SnapTurnMovesTheViewOnly(skin);
        }
        VignetteFollowsTheShip();
        TheCommandIsTheSame();
        NothingIsAllocated();
        foreach (int frames in SnapTurnByController()) yield return frames;
        foreach (int frames in Failures_()) yield return frames;

        // The match went on all along.
        WorldStopped = false;
        object? before = Own.Latest;
        yield return 60;
        Check(Session.Connected && Get<object>("_state").ToString() == "Flying" && Own.Latest is { } now && !now.Equals(before),
            "the session is still connected and the server still moves the ship");
    }

    /// <summary>Compares each eye with the HUD alone: what the HUD draws keeps its colour, and
    /// the scene behind it is exactly as dark as the angle from the head's centre says.</summary>
    private void VignetteStaysBehindTheHud(string skin, float cant)
    {
        _sink.Cant = cant;
        Comfort(VrVignetteLevel.Off, false);
        var black = DrawEyes(Color.Black);
        var grey = DrawEyes(new Color(128, 128, 128));
        Comfort(VrVignetteLevel.High, false);
        Darken(1f);
        var dark = DrawEyes(new Color(128, 128, 128));
        Darken(1f);
        var darkBlack = DrawEyes(Color.Black);
        var frame = _sink.BeginFrame()!.Value;
        var look = VrVignette.For(VrVignetteLevel.High);
        var centre = Vector3.Transform(Vector3.Forward, VrVignette.Centre(frame));
        int width = Get<RenderTarget2D>("_vrLeftEye").Width, height = Get<RenderTarget2D>("_vrLeftEye").Height;
        for (int side = 0; side < 2; side++)
        {
            var eye = side == 0 ? frame.Left : frame.Right;
            var (b, g, d, db) = side == 0 ? (black.Left, grey.Left, dark.Left, darkBlack.Left) : (black.Right, grey.Right, dark.Right, darkBlack.Right);
            float l = MathF.Tan(eye.AngleLeft), r = MathF.Tan(eye.AngleRight), u = MathF.Tan(eye.AngleUp), w = MathF.Tan(eye.AngleDown);
            int worst = 0, hudInTheDark = 0, corner = 255, touched = 0;
            for (int i = 0; i < b.Length; i++)
            {
                float x = (i % width + 0.5f) / width, y = (i / width + 0.5f) / height;
                var direction = Vector3.Transform(Vector3.Normalize(new Vector3(l + (r - l) * x, u + (w - u) * y, -1f)), eye.Orientation);
                float angle = MathHelper.ToDegrees(MathF.Acos(Math.Clamp(Vector3.Dot(direction, centre), -1f, 1f)));
                float darkness = VrVignette.DarknessAt(look, angle);
                int Off(int hud, int over, int got) => Math.Abs((int)MathF.Round(hud + (over - hud) * (1f - darkness)) - got);
                worst = Math.Max(worst, Math.Max(Off(b[i].R, g[i].R, d[i].R), Math.Max(Off(b[i].G, g[i].G, d[i].G), Off(b[i].B, g[i].B, d[i].B))));
                if (darkness > 0.5f && b[i] != Color.Black) hudInTheDark++;
                if (b[i] != db[i]) touched++;
                corner = Math.Min(corner, d[i].R);
            }
            string which = $"{skin} {(side == 0 ? "left" : "right")} eye{(cant == 0 ? "" : " (angled displays)")}";
            Check(worst <= 3, $"vignette, {which}: every pixel is the HUD over the scene darkened by its angle (worst difference {worst} of 255)");
            Check(touched == 0, $"vignette, {which}: the HUD's own light is unchanged");
            Check(hudInTheDark > 50 && corner < 16, $"vignette, {which}: there is HUD where it is dark ({hudInTheDark} pixels), and it is dark ({corner})");
        }
        _sink.Cant = 0f;
        Comfort(VrVignetteLevel.Off, false);
    }

    private static int Different(Color[] a, Color[] b) => a.Zip(b).Count(p => p.First != p.Second);

    private void SnapTurnMovesTheViewOnly(string skin)
    {
        Comfort(VrVignetteLevel.Off, false);
        var plain = DrawEyes();
        object camera = Get<(Matrix, Matrix, Vector3)>("_frameCamera");
        var nose = Nose();
        var ship = (Sim.Position, Sim.Velocity, Sim.Orientation.GetForward());
        Comfort(VrVignetteLevel.High, true);
        var rest = DrawEyes();
        Check(Different(plain.Left, rest.Left) + Different(plain.Right, rest.Right) == 0,
            $"{skin}: both options on but idle, both eyes are the same bytes as with them off");
        Snap.Turn(1, _sink.BeginFrame()!.Value);
        var turned = DrawEyes();
        var turnedNose = Nose();
        int left = Different(plain.Left, turned.Left), right = Different(plain.Right, turned.Right);
        Check(left > plain.Left.Length / 20 && right > plain.Right.Length / 20, $"{skin}: a step turns the view in both eyes ({left} and {right} pixels)");
        Check(Vector3.Distance(nose, turnedNose) < 1e-4f, $"{skin}: the reticle still marks the ship's nose");
        Check(camera.Equals(Get<(Matrix, Matrix, Vector3)>("_frameCamera")) && ship.Equals((Sim.Position, Sim.Velocity, Sim.Orientation.GetForward())),
            $"{skin}: the game's own camera and the ship are the same with the view turned");
        Snap.Turn(-1, _sink.BeginFrame()!.Value);
        var back = DrawEyes();
        Check(Different(plain.Left, back.Left) + Different(plain.Right, back.Right) == 0, $"{skin}: a step back gives the same bytes again");
        Comfort(VrVignetteLevel.Off, false);
    }

    private Vector3 Nose()
    {
        var frame = Get<VrStereoFrame?>("_vrFrame")!.Value;
        return (Vector3)Call("VrNoseInWorld", frame.Left)!;
    }

    /// <summary>The own ship turning at a rate, one drawn frame after another.</summary>
    private void VignetteFollowsTheShip()
    {
        var poses = Get<Dictionary<short, PredictedPose>>("_poses");
        var kept = poses[Own.ShipId];
        Comfort(VrVignetteLevel.Medium, false);
        Set("_vrFrameSeconds", 1f / 60f);
        float angle = 0f;
        void Turn(float degreesPerSecond, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                angle += MathHelper.ToRadians(degreesPerSecond / 60f);
                var facing = Orientation.Identity;
                facing.Yaw(angle);
                poses[Own.ShipId] = new PredictedPose(kept.Position, facing);
                Call("StepVrVignette");
            }
        }
        Turn(0f, 30);
        Check(Motion.Amount == 0f, "the vignette is gone while the ship flies straight");
        Turn(10f, 60);
        Check(Motion.Amount == 0f, "a slow turn brings no vignette");
        Turn(60f, 60);
        Check(Motion.Amount > 0.98f, $"a hard turn brings all of it ({Motion.Amount:F3})");
        Turn(0f, 180);
        Check(Motion.Amount == 0f, "it goes again when the turn ends");
        Turn(60f, 60);
        Set("_cameraMode", CameraMode.External);
        Turn(60f, 180);
        Check(Motion.Amount == 0f, "an outside camera has none");
        Set("_cameraMode", CameraMode.Cockpit);
        poses[Own.ShipId] = kept;
        Comfort(VrVignetteLevel.Off, false);
        Set("_vrFrameSeconds", 0f);
    }

    private static VrControllerState Hands(bool left = false, bool right = false) => new(true, 0.7f, 0f, 0.5f, -0.6f, 0f, 0.3f,
        true, false, true, false, false, false, false, false, true, Vector3.Zero, Vector3.Forward, left, right);

    /// <summary>The same sticks and buttons give the same flight command, whatever the options.</summary>
    private void TheCommandIsTheSame()
    {
        var commands = new List<FlightCommand>();
        foreach (var (level, snap, click) in new[] { (VrVignetteLevel.Off, false, false), (VrVignetteLevel.High, true, false), (VrVignetteLevel.High, true, true) })
        {
            Comfort(level, snap);
            Darken(level == VrVignetteLevel.Off ? 0f : 1f);
            if (snap) Snap.Turn(1, _sink.BeginFrame()!.Value);
            _sink.Controllers = Hands(right: click);
            Get<JoystickFlightController>("_vrFlight").Reset();
            FlightCommand command = default;
            for (int i = 0; i < 3; i++) command = (FlightCommand)Call("ApplyVrFlight", default(FlightCommand))!;
            commands.Add(command);
        }
        _sink.Controllers = VrControllerState.None;
        Comfort(VrVignetteLevel.Off, false);
        Check(commands[0].Controls.Yaw != 0 && commands.All(c => c.Equals(commands[0])),
            "the flight command is the same with the options off, on, and on with the view turned");
    }

    private void NothingIsAllocated()
    {
        Comfort(VrVignetteLevel.High, true);
        Snap.Turn(1, _sink.BeginFrame()!.Value);
        DrawEyes();
        T Method<T>(string name) where T : Delegate => typeof(Game1).GetMethod(name, Hidden)!.CreateDelegate<T>(game);
        var turn = Method<Action>("TurnVrFrame");
        var step = Method<Action>("StepVrVignette");
        var keys = Method<Action<KeyboardState, bool>>("UpdateVrSnapTurn");
        var draw = Method<DrawVignette>("DrawVrVignette");
        var frame = _sink.BeginFrame()!.Value;
        var none = new KeyboardState();
        var projection = Matrix.CreatePerspectiveFieldOfView(1.5f, 1f, 0.1f, 100f);
        long Spent(Action work)
        {
            for (int i = 0; i < 100; i++) work();   // compiled and warmed up first
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) work();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        void One()
        {
            turn(); step(); keys(none, false);
            draw(frame, frame.Left, projection);
            draw(frame, frame.Right, projection);
        }
        Darken(1f);
        Set("_vrFrameSeconds", 0f);
        long bytes = Spent(One);
        Device.SetRenderTarget(null);
        Check(bytes == 0, $"a thousand frames of both options allocate nothing ({bytes} bytes)");
        Comfort(VrVignetteLevel.Off, false);
        bytes = Spent(One);
        Check(bytes == 0, $"nor with both off ({bytes} bytes)");
    }

    /// <summary>A thumbstick click through the game's own update, and a recentre.</summary>
    private IEnumerable<int> SnapTurnByController()
    {
        _sink.Controllers = VrControllerState.None with { SnapRight = true };
        yield return 3;
        Check(Snap.Steps == 0, "a thumbstick click does nothing while snap turn is off");
        _sink.Controllers = VrControllerState.None;
        Comfort(VrVignetteLevel.Off, true);
        yield return 3;
        _sink.Controllers = VrControllerState.None with { SnapRight = true };
        yield return 10;
        Check(Snap.Steps == 1, $"a held click is one step to the right ({Snap.Steps})");
        _sink.Controllers = VrControllerState.None;
        yield return 3;
        Call("UpdateVrSnapTurn", new KeyboardState(Keys.LeftControl, Keys.NumPad4), true);
        Check(Snap.Steps == 1, "the key does nothing while the player types a chat line");
        Call("UpdateVrSnapTurn", new KeyboardState(), false);
        Call("UpdateVrSnapTurn", new KeyboardState(Keys.LeftControl, Keys.NumPad4), false);
        Check(Snap.Steps == 0 && !Snap.Active, "the left key turns back");
        yield return 3;
        Call("UpdateVrSnapTurn", new KeyboardState(Keys.LeftControl, Keys.NumPad6), false);
        yield return 3;
        Check(Snap.Steps == 1, "the right key turns right");
        _sink.Controllers = VrControllerState.None with { Recenter = true };
        yield return 3;
        Check(!Snap.Active, "a recentre looks straight ahead again");
        _sink.Controllers = VrControllerState.None;
        Comfort(VrVignetteLevel.Off, false);
    }

    // ── the fallback ─────────────────────────────────────────────────────────

    private bool WindowShowsAPicture()
    {
        var pp = Device.PresentationParameters;
        var pixels = new Color[pp.BackBufferWidth * pp.BackBufferHeight];
        Device.GetBackBufferData(pixels);
        // More than the bare message: the scene and the HUD are there.
        return pixels.Distinct().Count() > 200;
    }

    /// <summary>What must hold in the very frame a headset is dropped in, and after it.</summary>
    private IEnumerable<int> IsFlat(string what, VrStop why, FakeHeadset gone, bool sameFrame = true)
    {
        // This runs inside the frame that failed, before it is shown.
        Check(gone.Disposed && !Host.Attached, $"{what}: the headset is let go");
        if (sameFrame) Check(!Stereo && WindowShowsAPicture(), $"{what}: that frame already shows the game on the flat screen");
        yield return 5;
        Check(_stops.Count == 1 && _stops[0] == why, $"{what}: one message ({string.Join(", ", _stops)})");
        string? notice = Notice;
        Check(notice is not null && notice.StartsWith("VR is off") && notice.Contains("Press "), $"{what}: \"{notice}\"");
        Check(!Stereo && WindowShowsAPicture(), $"{what}: the game goes on flat");
        Check(Get<RenderTarget2D?>("_vrLeftEye") is null && Get<RenderTarget2D?>("_vrRightEye") is null && Get<RenderTarget2D?>("_vrHudImage") is null,
            $"{what}: the headset's images are released");
        Check(Session.Connected && Get<object>("_state").ToString() == "Flying", $"{what}: the session goes on");
        _stops.Clear();
    }

    private IEnumerable<int> TryAgain(string what)
    {
        Call("RetryVr");
        yield return 5;
        Check(Host.Attached && Stereo && _sink.Stereo > 0 && Notice is null, $"{what}: trying again brings the headset back");
        int before = _sink.Stereo;
        yield return 5;
        Check(_sink.Stereo > before && _stops.Count == 0, $"{what}: and it stays");
    }

    private IEnumerable<int> Failures_()
    {
        // Lost between two frames, and lost after the scene, before the HUD goes into the eyes.
        foreach (bool between in new[] { true, false })
            foreach (string image in new[] { "_vrLeftEye", "_vrRightEye", "_vrHudImage" })
            {
                var gone = _sink;
                void Lose() => Get<RenderTarget2D>(image).Dispose();
                if (between) _beforeFrame = Lose; else Lose();
                yield return 0;
                foreach (int frames in IsFlat($"{image[3..]} lost {(between ? "between frames" : "after the scene")}", VrStop.ImagesLost, gone)) yield return frames;
                foreach (int frames in TryAgain("after that")) yield return frames;
            }
        // Lost while the frame is being drawn: snap turn reads the controllers after the images were found good.
        foreach (string image in new[] { "_vrLeftEye", "_vrRightEye", "_vrHudImage" })
        {
            var gone = _sink;
            Comfort(VrVignetteLevel.High, true);
            Snap.Turn(1, _sink.BeginFrame()!.Value);
            void Arm() => gone.DuringFrame = () => { if (InsideDraw()) Get<RenderTarget2D>(image).Dispose(); else Arm(); };
            Arm();
            yield return 0;
            Check(Get<RenderTarget2D?>(image) is null or { IsDisposed: true }, $"{image[3..]} was taken away inside a frame");
            foreach (int frames in IsFlat($"{image[3..]} lost while drawing", VrStop.ImagesLost, gone)) yield return frames;
            Comfort(VrVignetteLevel.Off, false);
            foreach (int frames in TryAgain("after that")) yield return frames;
        }
        // The headset itself.
        {
            var gone = _sink;
            gone.ThrowOnSubmit = true;
            yield return 1;
            foreach (int frames in IsFlat("the headset threw", VrStop.Headset, gone)) yield return frames;
            foreach (int frames in TryAgain("after that")) yield return frames;
            gone = _sink;
            gone.Failed = true;
            yield return 1;
            foreach (int frames in IsFlat("the headset gave up", VrStop.Headset, gone)) yield return frames;
        }
        // Images nothing can make, twice in a row, then a good headset.
        _eye = new Point(100_000, 100_000);
        for (int i = 0; i < 2; i++)
        {
            Call("RetryVr");
            yield return 1;
            foreach (int frames in IsFlat("images too large to create", VrStop.ImagesNotCreated, _sink)) yield return frames;
        }
        // A retry that fails itself.
        var good = game.VrSinkAgain;
        game.VrSinkAgain = () => throw new InvalidOperationException("no runtime");
        Call("RetryVr");
        yield return 1;
        Check(_stops.Count == 0 && !Host.Attached && Notice?.StartsWith("VR is off") == true && Session.Connected, "a retry that cannot start says so, and the game goes on");
        game.VrSinkAgain = good;
        _eye = new Point(480, 534);
        foreach (int frames in TryAgain("after all of it")) yield return frames;
    }

    private static bool InsideDraw() => new System.Diagnostics.StackTrace().GetFrames().Any(f => f.GetMethod()?.Name == "TurnVrFrame");

    // ── captures ─────────────────────────────────────────────────────────────

    private IEnumerator Shots()
    {
        foreach (int frames in StopWorld()) yield return frames;
        int width = Get<RenderTarget2D>("_vrLeftEye").Width;
        var size = new Point(width, Get<RenderTarget2D>("_vrLeftEye").Height);
        game.VrSinkAgain = () => _sink = new FakeHeadset(size);
        foreach (string skin in Skins)
        {
            Get<HudSkinSwitcher>("_hudSkins").Request(skin);
            yield return 6;
            Prepare();
            var plain = DrawEyes();
            Save($"{skin}-plain-left", plain.Left, width);
            foreach (var level in new[] { VrVignetteLevel.Low, VrVignetteLevel.High })
            {
                Comfort(level, false);
                Darken(1f);
                var dark = DrawEyes();
                Save($"{skin}-{level}-left", dark.Left, width);
                Save($"{skin}-{level}-right", dark.Right, width);
            }
            Comfort(VrVignetteLevel.Off, true);
            Snap.Turn(1, _sink.BeginFrame()!.Value);
            var turned = DrawEyes();
            Save($"{skin}-snap-left", turned.Left, width);
            Save($"{skin}-snap-right", turned.Right, width);
            Comfort(VrVignetteLevel.Off, false);
            yield return 2;
            Get<RenderTarget2D>("_vrRightEye").Dispose();
            yield return 12;
            Window($"{skin}-notice");
            Set("_graphicsSettingsVisible", true);
            Set("_graphicsRow", (int)typeof(Game1).GetProperty("PanelRowCount", Hidden)!.GetValue(game)! - 1);
            yield return 3;
            Window($"{skin}-settings");
            Set("_graphicsSettingsVisible", false);
            Call("RetryVr");
            yield return 6;
        }
    }

    /// <summary>The window as the player sees it: the game draws the message and the
    /// settings panel after the components, so they are drawn here first.</summary>
    private void Window(string name)
    {
        Call("DrawVrNotice");
        Call("DrawGpuBudgetOverlay");
        var pp = Device.PresentationParameters;
        var pixels = new Color[pp.BackBufferWidth * pp.BackBufferHeight];
        Device.GetBackBufferData(pixels);
        Save($"{name}-{pp.BackBufferWidth}x{pp.BackBufferHeight}", pixels, pp.BackBufferWidth);
    }
}
