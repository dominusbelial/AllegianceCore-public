using System.Collections;
using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

/// <summary>Reaches into the running game: puts ships where a check wants them, and draws a prepared frame
/// again with one thing changed.</summary>
sealed partial class CockpitProof(Game1 game, string output, Point[] sizes, string[] args) : DrawableGameComponent(game)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const short FirstShip = 9000;
    /// <summary>Set once the ship is out: the server must not fly it into a rock while the checks run.</summary>
    public static volatile bool WorldStopped;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IEnumerator? _script;
    private int _wait;
    private bool _inside;
    public int Failures { get; private set; }
    private bool Has(string option) => args.Contains(option);

    private static readonly Dictionary<string, FieldInfo> Fields = [];
    private static FieldInfo Field(string name) => Fields.TryGetValue(name, out var field) ? field
        : Fields[name] = typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name);
    private T Get<T>(string name) => (T)Field(name).GetValue(game)!;
    private void Set(string name, object? value) => Field(name).SetValue(game, value);
    private object? Call(string name, params object?[] values) => typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, values);

    private ConnectionSession Session => Get<ConnectionSession>("_session");
    private ShipEntity Own => Session.World.Ships[Session.World.MyShipId!.Value];
    private GraphicsDevice Device => game.GraphicsDevice;
    private Point Size => new(Device.PresentationParameters.BackBufferWidth, Device.PresentationParameters.BackBufferHeight);

    private void Check(bool good, string what)
    {
        if (good) return;
        Failures++;
        Console.WriteLine("MA027_CHECK_FAILED " + what);
    }

    public override void Update(GameTime gameTime)
    {
        if (_watch.Elapsed.TotalSeconds > 400) throw new TimeoutException("the MA027 proof did not finish");
        if (Get<object>("_state").ToString() != "Flying") return;
        Call("DismissBriefing");
    }

    // The checks run after the game drew its own frame, on the same thread and device.
    public override void Draw(GameTime gameTime)
    {
        // Drawing a prepared frame again comes back here.
        // The world stands still while the checks run; a run that takes far too long loses its connection.
        if (!_inside && _script is not null && Get<object>("_state").ToString() == "Disconnected")
            throw new TimeoutException("the session was lost before the proof was done");
        if (_inside || Get<object>("_state").ToString() != "Flying") return;
        if (_script is null && (Get<bool>("_dockedActive") || !Get<Allegiance.ClientCore.Flight.OwnShipSimulator>("_ownSim").HaveHull)) return;
        if (_wait > 0) { _wait--; return; }
        _script ??= Script();
        _inside = true;
        bool more = _script.MoveNext();
        _inside = false;
        if (!more) { game.Exit(); return; }
        _wait = _script.Current is int frames ? frames : 0;
    }

    private void Resize(Point size)
    {
        var graphics = Get<GraphicsDeviceManager>("_graphics");
        graphics.PreferredBackBufferWidth = size.X;
        graphics.PreferredBackBufferHeight = size.Y;
        graphics.ApplyChanges();
    }

    private static void Put(ShipEntity ship, string property, object? value) => typeof(ShipEntity).GetProperty(property)!.SetValue(ship, value);

    /// <summary>Ships the server does not know, of the other side, known to the client as any contact is.</summary>
    private void AddShips(int count)
    {
        var world = Session.World;
        lock (Session.Gate)
        {
            var own = Own;
            var hull = Get<Dictionary<short, DataHullTypeIGC>>("_hullById")[own.HullId];
            for (short i = 0; i < count; i++)
            {
                short id = (short)(FirstShip + i);
                if (!world.Ships.ContainsKey(id))
                    world.Apply(new ExportShip { ShipId = id, HullId = own.HullId, SideId = (short)(1 - own.SideId), CharacterName = "Contact " + i });
                var ship = world.Ships[id];
                Put(ship, "SectorId", own.SectorId);
                Put(ship, "PoseSectorId", own.SectorId);
                Put(ship, "StationId", (short)-1);
                Put(ship, "State", ShipStatusMessage.StateFlying);
                Put(ship, "IsGone", false);
                Put(ship, "Unknown", false);
                Move(ship, hull, own.Latest!.Position + new SimVec(0, 0, 4000 + 50 * i), Orientation.Identity);
            }
            for (short id = (short)(FirstShip + count); world.Ships.TryGetValue(id, out var spare); id++) Put(spare, "IsGone", true);
        }
    }

    private static void Move(ShipEntity ship, DataHullTypeIGC hull, SimVec at, Orientation facing) =>
        Put(ship, "Latest", ServerShipUpdate.FromModel(ship.ShipId, new Ship(ship.ShipId, hull, at, SimVec.Zero, facing), (uint)(Environment.TickCount & 0xffff)));

    /// <summary>Where the added ships are drawn, relative to the eye, in the axes of the camera:
    /// right, up and ahead.</summary>
    private void Place(IReadOnlyList<Vector3> fromCamera)
    {
        var (view, _, eye) = Get<(Matrix, Matrix, Vector3)>("_frameCamera");
        var toWorld = Matrix.Transpose(view);
        var poses = Get<Dictionary<short, PredictedPose>>("_poses");
        var world = Session.World;
        var hull = Get<Dictionary<short, DataHullTypeIGC>>("_hullById")[Own.HullId];
        for (short i = 0; i < fromCamera.Count; i++)
        {
            var p = fromCamera[i];
            var at = eye + Vector3.TransformNormal(new Vector3(p.X, p.Y, -p.Z), toWorld);
            var sim = new SimVec(at.X, at.Y, at.Z);
            short id = (short)(FirstShip + i);
            if (!poses.ContainsKey(id)) Check(false, $"contact {i} has no pose");
            poses[id] = new PredictedPose(sim, Orientation.Identity);
            Move(world.Ships[id], hull, sim, Orientation.Identity);
        }
    }

    private SimVec? _berth;

    /// <summary>The emptiest place in the sector: beside a station or a rock the view belongs to that.</summary>
    private SimVec Berth()
    {
        if (_berth is { } known) return known;
        var world = Session.World;
        short sector = Own.SectorId;
        var things = world.Asteroids.Values.Where(a => a.ClusterId == sector).Select(a => (Position: At(a.Position), Radius: (float)a.Radius))
            .Concat(world.Stations.Values.Where(s => s.ClusterId == sector).Select(s => (Position: At(s.Position), Radius: 400f))).ToArray();
        static SimVec At(float[] p) => new(p[0], p[1], p[2]);
        SimVec best = default;
        float most = -1f;
        for (int x = -4; x <= 4; x++) for (int y = -4; y <= 4; y++) for (int z = -2; z <= 2; z++)
        {
            var at = new SimVec(x * 900f, y * 900f, z * 500f);
            float room = things.Length == 0 ? 1f : things.Min(t => (t.Position - at).Length() - t.Radius);
            if (room > most) { most = room; best = at; }
        }
        Console.WriteLine($"MA027 the ship waits {most:0} m from the nearest rock or station");
        _berth = best;
        return best;
    }

    private bool Capture()
    {
        Get<Dictionary<short, PredictedPose>>("_poses")[Own.ShipId] = new PredictedPose(Berth(), Orientation.Identity);
        lock (Session.Gate) return (bool)Call("CaptureRenderSnapshot", new GameTime(TimeSpan.FromSeconds(100), TimeSpan.Zero))!;
    }

    /// <summary>Waits for the sky and the planet, which load in the background and fade in by the clock.</summary>
    private IEnumerable<int> SkyComplete(string at)
    {
        bool Complete() => Get<ProceduralSkyRenderer?>("_proceduralSky") is not { Settled: false }
            && (Get<PlanetRenderer?>("_planets") is not { } planet
                || Equals(typeof(PlanetRenderer).GetProperty("Wanted", Hidden)!.GetValue(planet), typeof(PlanetRenderer).GetProperty("Loaded", Hidden)!.GetValue(planet)));
        for (long end = Environment.TickCount64 + 20_000; !Complete() && Environment.TickCount64 < end;) yield return 1;
        Check(Complete(), $"{at}: the sky and the planet are complete");
    }

    /// <summary>The prepared frame, drawn again to the window. No time passes, so nothing in it moves.</summary>
    private Color[] DrawFrame(bool contacts = true, bool hud = true)
    {
        Redraw(contacts, hud);
        return Pixels();
    }

    private void Redraw(bool contacts = true, bool hud = true)
    {
        var frame = Get<FlightRenderSnapshot>("_frame");
        var ships = frame.Ships.ToArray();
        var drawn = frame.DrawShips.ToArray();
        var missiles = frame.Missiles.ToArray();
        var mines = frame.Mines.ToArray();
        var probes = frame.Probes.ToArray();
        var rounds = (IList)Field("_frameProjectiles").GetValue(game)!;
        var roundCopy = rounds.Cast<object>().ToArray();
        if (!contacts)
        {
            foreach (var (id, _) in ships) if (id >= FirstShip) { frame.Ships.Remove(id); frame.DrawShips.Remove(id); }
            frame.Missiles.Clear(); frame.Mines.Clear(); frame.Probes.Clear(); rounds.Clear();
        }
        Set("_hideHud", !hud);
        // The planets turn with the mission, which goes on while the world here is stopped, and fade in by the clock.
        foreach (string planets in new[] { "_planets", "_nextPlanets" })
            if (Get<PlanetRenderer?>(planets) is { } renderer)
            {
                foreach (string clock in new[] { "Turned", "Clock" }) typeof(PlanetRenderer).GetProperty(clock, Hidden)!.SetValue(renderer, 0d);
                typeof(PlanetRenderer).GetMethod("Arrive", Hidden)!.Invoke(renderer, null);
            }
        Get<List<HudContact>>("_drawRadarContacts").Clear();
        Get<List<ShipSideTagRenderer.ShipTag>>("_drawShipTags").Clear();
        Set("_hudFrame", unchecked(Get<uint>("_hudFrame") + 1));
        Device.SetRenderTarget(Target());
        Device.Clear(Color.Black);
        Call("DrawPreparedFrame", new GameTime(TimeSpan.FromSeconds(100), TimeSpan.Zero), true, true);
        Device.SetRenderTarget(null);
        Set("_hideHud", false);
        if (contacts) return;
        foreach (var (id, ship) in ships) frame.Ships[id] = ship;
        foreach (short id in drawn) frame.DrawShips.Add(id);
        frame.Missiles.AddRange(missiles); frame.Mines.AddRange(mines); frame.Probes.AddRange(probes);
        foreach (var round in roundCopy) rounds.Add(round);
    }

    private RenderTarget2D? _target;

    /// <summary>The game's own capture target, at the window's size. SDL's offscreen driver keeps its first
    /// window size, so a resized window cannot be read back there.</summary>
    private RenderTarget2D Target()
    {
        var size = Size;
        if (_target is null || _target.Width != size.X || _target.Height != size.Y)
        {
            _target?.Dispose();
            _target = new RenderTarget2D(Device, size.X, size.Y, false, SurfaceFormat.Color, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
            Set("_capTarget", _target);
        }
        return _target;
    }

    private Color[] Pixels()
    {
        var size = Size;
        var pixels = new Color[size.X * size.Y];
        Device.SetRenderTarget(null);
        Target().GetData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        return pixels;
    }

    private void Save(string name, Color[] pixels)
    {
        var size = Size;
        using var image = new Texture2D(Device, size.X, size.Y);
        image.SetData(pixels);
        // The maps of wrong pixels must stay exact; pictures to look at need not.
        bool exact = name.StartsWith("wrong-", StringComparison.Ordinal);
        using var file = File.Create(Path.Combine(output, name + (exact ? ".png" : ".jpg")));
        if (exact) image.SaveAsPng(file, size.X, size.Y);
        else image.SaveAsJpeg(file, size.X, size.Y);
    }

    private static bool[] Differs(Color[] a, Color[] b)
    {
        var result = new bool[a.Length];
        for (int i = 0; i < a.Length; i++) result[i] = a[i] != b[i];
        return result;
    }

    private static int Count(bool[] mask) => mask.Count(m => m);

    private void Skin(string id) => Get<HudSkinSwitcher>("_hudSkins").Request(id);
}
