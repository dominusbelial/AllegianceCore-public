using System.Collections;
using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.MonoGame.Vr;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

/// <summary>A headset looking slightly down, with the uneven fields of view a real one has.</summary>
sealed partial class FakeHeadset(Point eye) : IVrFrameSink
{
    public bool Failed { get; set; }
    /// <summary>Runs once, inside the game's frame, when it next reads the controllers.</summary>
    public Action? DuringFrame { get; set; }
    private VrControllerState _controllers;
    public VrControllerState Controllers
    {
        get { var act = DuringFrame; DuringFrame = null; act?.Invoke(); return _controllers; }
        set => _controllers = value;
    }
    /// <summary>Degrees each display is turned outwards.</summary>
    public float Cant { get; set; }
    public bool ThrowOnSubmit { get; set; }
    public bool Disposed { get; private set; }
    public int Stereo;
    public VrStereoFrame? BeginFrame()
    {
        var look = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathHelper.ToRadians(-6f));
        var left = Cant == 0 ? look : look * Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathHelper.ToRadians(Cant));
        var right = Cant == 0 ? look : look * Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathHelper.ToRadians(-Cant));
        return new VrStereoFrame(
            new VrEyeView(left, new Vector3(-0.032f, 0f, 0f), -0.86f, 0.8f, 0.82f, -0.86f),
            new VrEyeView(right, new Vector3(0.032f, 0f, 0f), -0.8f, 0.86f, 0.82f, -0.86f), eye.X, eye.Y);
    }
    public void SubmitFrame(int backBufferWidth, int backBufferHeight, VrEyeImages eyes)
    {
        if (ThrowOnSubmit) throw new InvalidOperationException("the session is gone");
        if (eyes.Present) Stereo++;
    }
    public void Dispose() => Disposed = true;
}

sealed partial class ComfortProof(Game1 game, FakeHeadset sink, string output, string[] args) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
    private const short FirstShip = 9000;
    public static volatile bool WorldStopped;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IEnumerator? _script;
    private int _wait;
    private bool _inside;
    private Action? _beforeFrame;
    private FakeHeadset _sink = sink;
    public int Failures { get; private set; }
    private bool Has(string option) => args.Contains(option);

    private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Field(name).GetValue(game)!;
    private void Set(string name, object? value) => Field(name).SetValue(game, value);
    private object? Call(string name, params object?[] values) => typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, values);

    private ConnectionSession Session => Get<ConnectionSession>("_session");
    private ShipEntity Own => Session.World.Ships[Session.World.MyShipId!.Value];
    private GraphicsDevice Device => game.GraphicsDevice;

    private void Check(bool good, string what)
    {
        Console.WriteLine((good ? "MA031 ok: " : "MA031_CHECK_FAILED ") + what);
        if (!good) Failures++;
    }

    public override void Update(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalSeconds > 200) throw new TimeoutException("the MA031 proof did not finish");
        if (Get<object>("_state").ToString() == "Flying") Call("DismissBriefing");
        var act = _beforeFrame;
        _beforeFrame = null;
        act?.Invoke();
    }

    // The checks run inside the game's own frame, on its thread and device.
    public override void Draw(GameTime gameTime)
    {
        if (_inside || Get<object>("_state").ToString() != "Flying") return;
        if (_script is null && (Get<bool>("_dockedActive") || !Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim").HaveHull)) return;
        if (_wait > 0) { _wait--; return; }
        _script ??= Has("--still") ? Stills() : Has("--shots") ? Shots() : Checks();
        _inside = true;
        try
        {
            if (!_script.MoveNext()) { game.Exit(); return; }
        }
        finally { _inside = false; }
        _wait = _script.Current is int frames ? frames : 0;
    }

    private static void Put(ShipEntity ship, string property, object? value) => typeof(ShipEntity).GetProperty(property)!.SetValue(ship, value);

    /// <summary>Stops the world in an empty sector with six contacts ahead, one of them selected.</summary>
    private IEnumerable<int> StopWorld()
    {
        Set("_instantCameraTransitions", true);
        Set("_cameraMode", CameraMode.Cockpit);
        yield return 30;
        WorldStopped = true;
        yield return 3;
        var world = Session.World;
        lock (Session.Gate)
        {
            // The server scatters the rocks anew each time.
            ((IDictionary)world.Asteroids).Clear();
            for (short i = 0; i < 6; i++)
            {
                short id = (short)(FirstShip + i);
                world.Apply(new ExportShip { ShipId = id, HullId = Own.HullId, SideId = (short)(1 - Own.SideId), CharacterName = "Contact " + i });
                var ship = world.Ships[id];
                Put(ship, "SectorId", Own.SectorId);
                Put(ship, "PoseSectorId", Own.SectorId);
                Put(ship, "StationId", (short)-1);
                Put(ship, "State", ShipStatusMessage.StateFlying);
                Put(ship, "IsGone", false);
                Put(ship, "Unknown", false);
                Move(ship, Orientation.Identity, new SimVec(0, 0, 4000 + 50 * i));
            }
        }
        yield return 6;
    }

    private void Move(ShipEntity ship, Orientation facing, SimVec at) =>
        Put(ship, "Latest", ServerShipUpdate.FromModel(ship.ShipId, new Ship(ship.ShipId,
            Get<Dictionary<short, DataHullTypeIGC>>("_hullById")[Own.HullId], at, SimVec.Zero, facing), (uint)(Environment.TickCount & 0xffff)));

    private void Prepare()
    {
        var poses = Get<Dictionary<short, PredictedPose>>("_poses");
        Set("_headLookYaw", 0f);
        poses[Own.ShipId] = new PredictedPose(new SimVec(900, 900, 500), Orientation.Identity);
        // The ship itself, where the readouts measure ranges from.
        Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim").Seed(new SimVec(900, 900, 500), SimVec.Zero, Orientation.Identity, new float[3]);
        Move(Own, Orientation.Identity, new SimVec(900, 900, 500));
        Snapshot();
        var (view, _, eye) = Get<(Matrix, Matrix, Vector3)>("_frameCamera");
        var toWorld = Matrix.Transpose(view);
        lock (Session.Gate)
            for (short i = 0; i < 6; i++)
            {
                // From well inside the view to near its edge, none under the reticle.
                var at = eye + Vector3.TransformNormal(new Vector3((i - 2.5f) * 85f, (i % 3 - 1) * 70f + 25f, -260f), toWorld);
                poses[(short)(FirstShip + i)] = new PredictedPose(new SimVec(at.X, at.Y, at.Z), Orientation.Identity);
                Move(Session.World.Ships[(short)(FirstShip + i)], Orientation.Identity, new SimVec(at.X, at.Y, at.Z));
            }
        var type = typeof(Game1).GetNestedType("AutopilotTarget", BindingFlags.NonPublic)!;
        var kind = typeof(Game1).GetNestedType("TargetKind", BindingFlags.NonPublic)!;
        Set("_autoTarget", Activator.CreateInstance(type, Enum.Parse(kind, "Ship"), (short)(FirstShip + 1), "Contact 1", (short)-1, true, (short)-1));
        Snapshot();
        // Smoke, trails and dust are random and began at the random launch spot.
        var effects = Get<FlightEffectPools>("_flightEffects");
        effects.BeginView(effects.Generation, effects.SectorId, reset: true);
    }

    private void Snapshot()
    {
        lock (Session.Gate) Call("CaptureRenderSnapshot", new GameTime(TimeSpan.FromSeconds(100), TimeSpan.Zero));
    }

    /// <summary>The prepared frame drawn again into both eyes. No time passes, so nothing moves.
    /// <paramref name="scene"/> replaces the finished scene by one plain colour, under the HUD.</summary>
    private (Color[] Left, Color[] Right) DrawEyes(Color? scene = null, Action? beforeHud = null)
    {
        Set("_subtleDust", new SubtleDust());
        Get<List<HudContact>>("_drawRadarContacts").Clear();
        Get<List<ShipSideTagRenderer.ShipTag>>("_drawShipTags").Clear();
        var still = new GameTime(TimeSpan.FromSeconds(100), TimeSpan.Zero);
        // Everything that blinks or eases by the clock stands still.
        Set("_nowSeconds", 100d);
        Set("_hudSkinNotice", null);
        Get<IDictionary>("_navStrobeEmitters").Clear();
        typeof(ModernHudRenderer).GetField("_previous", Hidden)!.SetValue(Get<ModernHudRenderer>("_modernHudRenderer"), 0L);
        Device.SetRenderTarget(null);
        Call("BeginVrFrame", typeof(Game1).GetMethod("BeginVrFrame", Hidden)!.GetParameters().Length == 0 ? [] : [still]);
        Call("DrawPreparedFrame", still, true, false);
        Device.SetRenderTarget(null);
        var left = Get<RenderTarget2D>("_vrLeftEye");
        var right = Get<RenderTarget2D>("_vrRightEye");
        if (scene is { } colour)
        {
            var fill = new Color[left.Width * left.Height];
            Array.Fill(fill, colour);
            left.SetData(fill);
            right.SetData(fill);
        }
        beforeHud?.Invoke();
        Call("ComposeVrHud");
        return (Pixels(left), Pixels(right));
    }

    private static Color[] Pixels(Texture2D image)
    {
        var pixels = new Color[image.Width * image.Height];
        image.GetData(pixels);
        return pixels;
    }

    private void Save(string name, Color[] pixels, int width)
    {
        using var image = new Texture2D(Device, width, pixels.Length / width);
        image.SetData(pixels);
        using var file = File.Create(Path.Combine(output, name + ".jpg"));
        image.SaveAsJpeg(file, image.Width, image.Height);
    }

    private IEnumerator Stills()
    {
        foreach (int frames in StopWorld()) yield return frames;
        foreach (string skin in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
        {
            Get<HudSkinSwitcher>("_hudSkins").Request(skin);
            yield return 6;
            Prepare();
            // The gauges show the launch's own speed, which no two runs share.
            object hud = Get<object>("_frameHud");
            var telemetry = hud.GetType().GetProperty("Telemetry")!;
            object own = telemetry.GetValue(hud)!;
            own.GetType().GetProperty("Speed")!.SetValue(own, 90f);
            telemetry.SetValue(hud, own);
            Set("_frameHud", hud);
            var (left, right) = DrawEyes();
            foreach (var (name, pixels) in new[] { ("left", left), ("right", right) })
            {
                File.WriteAllBytes(Path.Combine(output, $"{skin}-{name}.raw"),
                    System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()).ToArray());
                Save($"{skin}-{name}", pixels, Get<RenderTarget2D>("_vrLeftEye").Width);
            }
            Console.WriteLine($"MA031 still {skin}: {left.Distinct().Count()} colours, {left.Count(p => p != Color.Black)} lit pixels");
        }
    }
}
