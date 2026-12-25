using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using Xunit.Abstractions;
using SimOrientation = Allegiance.Core.Sim.Orientation;
using SimVec = Allegiance.Core.Collision.Vector3;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>LV1 — the view from outside after a launch (<c>visuals.launchView</c>): the camera, what ends it, who does not get it, and
/// that it goes through no wall. No test touches a player profile.</summary>
public sealed class LV1LaunchViewTests(ITestOutputHelper output)
{
    private const float Dt = 1f / 60f;
    private static readonly LaunchViewLook[] Looks = [LaunchViewLook.Classic, LaunchViewLook.Orbit, LaunchViewLook.FlyBy];

    // ---- a ship at full throttle ----
    private sealed class Flight
    {
        public Vector3 At, Velocity, Forward, Up;
        public float Radius = 8f, Top = 120f, Push = 60f, YawRate, Seat;
        public LaunchViewStart Start(Vector3 left) => new(At, Rotation, Velocity, Radius, left, Top, Push);
        public Matrix Rotation => Matrix.CreateWorld(Vector3.Zero, Forward, Up);
        public void Fly(float dt)
        {
            Forward = Vector3.Normalize(Vector3.Transform(Forward, Matrix.CreateFromAxisAngle(Up, YawRate * dt)));
            Velocity += (Forward * Push - Velocity * (Push / Top)) * dt;
            At += Velocity * dt;
        }
        public CameraPose Cockpit => new(At + Up * (Radius * 0.1f) + Forward * Seat, Quaternion.CreateFromRotationMatrix(Rotation), 50f);
        public CameraPose Chase => new(At - Forward * (Radius * 4f) + Up * Radius, Quaternion.CreateFromRotationMatrix(Rotation), 50f);
    }

    private static Flight Leaving(float radius = 8f) => new() { At = new(0f, 0f, -200f), Velocity = new(0f, 0f, -50f), Forward = Vector3.Forward, Up = Vector3.Up, Radius = radius };

    private sealed record Picture(float T, CameraPose Pose, Vector3 Ship, LaunchView.Part Part, float Hull);

    private static List<Picture> Film(LaunchViewLook look, Flight ship, Vector3 left, ILaunchViewWalls? walls = null, bool chase = false,
        float skipAt = float.MaxValue, float dt = Dt)
    {
        var view = new LaunchView(); var film = new List<Picture>();
        view.Begin(look, ship.Start(left), chase, walls);
        for (int i = 0; i < 6f / dt; i++)
        {
            if (i > 0) ship.Fly(dt);
            if (view.Seconds >= skipAt) view.GoHome(true); else if (view.Seconds >= LaunchView.ShotSeconds - 1e-4f) view.GoHome(false);
            view.Step(i == 0 ? 0f : dt, ship.At, ship.Rotation, chase ? ship.Chase : ship.Cockpit, walls);
            film.Add(new(view.Seconds, view.Pose, ship.At, view.Now, view.HullOpacity));
            if (!view.Running) break;
        }
        return film;
    }

    // ---- the option ----
    [Fact]
    public void The_choice_is_a_unless_set_and_an_unknown_value_is_refused()
    {
        var options = new VisualOptions();
        Assert.Equal(LaunchViewLook.Orbit, LaunchView.Of(null)); Assert.Equal(LaunchViewLook.Orbit, LaunchView.Of(options));
        string[] names = ["off", "classic", "a", "b"];
        for (int i = 0; i < names.Length; i++)
        {
            var warnings = new List<string>();
            options.ApplySpec($"{VisualFlags.LaunchViewKey}={names[i]}", warnings);
            Assert.Empty(warnings); Assert.Equal((LaunchViewLook)i, LaunchView.Of(options));
        }
        var refused = new List<string>();
        options.ApplySpec($"{VisualFlags.LaunchViewKey}=cinema", refused);
        Assert.Single(refused);
        Assert.Equal(LaunchViewLook.FlyBy, LaunchView.Of(options));
    }

    // ---- the camera ----
    [Fact]
    public void Classic_is_natives_track_camera_for_three_seconds()
    {
        var left = new Vector3(30f, 15f, 0f); var ship = Leaving(); ship.YawRate = 0.4f;
        // Before the first picture: forward (1,0,0), up (0,0,1) (WinTrek.cpp:6494-6496). The port keeps native's axes.
        Vector3 up = Vector3.Backward; Vector3? right = null;
        foreach (var p in Film(LaunchViewLook.Classic, ship, left).Where(p => p.Part == LaunchView.Part.Shot))
        {
            // WinTrek.cpp:6848-6883 with fLength = 3 radii, written out once more.
            var axis = Vector3.Normalize(left - p.Ship);
            if ((MathF.Abs(Vector3.Dot(up, axis)) > 0.95f ? right : up) is { } u)
                Assert.True((p.Ship - axis * 48f + Vector3.Cross(axis, u) * 6f - p.Pose.Eye).Length() < 0.05f, $"{p.T}: {p.Pose.Eye}");
            Assert.True(Vector3.Dot(p.Pose.Forward, axis) > 0.9999f);
            Assert.Equal(50f, p.Pose.FovDeg);
            up = Vector3.Transform(Vector3.Up, p.Pose.Orient); right = Vector3.Transform(Vector3.Right, p.Pose.Orient);
        }
    }

    [Theory]
    [InlineData(false, 4f)]
    [InlineData(true, 5f)]
    public void Every_look_has_natives_length_and_ends_in_the_players_own_view(bool chase, float end)
    {
        foreach (var look in Looks)
        {
            var ship = Leaving(); ship.YawRate = 0.3f;
            var film = Film(look, ship, Vector3.Zero, chase: chase);
            Assert.InRange(film.First(p => p.Part == LaunchView.Part.Home).T, 3f, 3f + 2 * Dt);
            Assert.Equal(LaunchView.Part.None, film[^1].Part);
            Assert.InRange(film[^1].T, end, end + 2 * Dt);
            var home = chase ? ship.Chase : ship.Cockpit;
            Assert.Equal(home, film[^1].Pose);
            // The last picture of the glide is already there: no jump.
            Assert.True((film[^2].Pose.Eye - film[^2].Ship - (home.Eye - ship.At)).Length() < 1.5f, $"{look}");
            Assert.True(Vector3.Dot(film[^2].Pose.Forward, home.Forward) > 0.9995f, $"{look}");
        }
    }

    [Fact]
    public void Looks_a_and_b_move_without_a_jump_and_keep_the_ship_in_the_picture()
    {
        foreach (var look in new[] { LaunchViewLook.Orbit, LaunchViewLook.FlyBy })
            foreach (float radius in new[] { 4f, 8f, 60f })
                foreach (float yaw in new[] { 0f, 0.8f })
                {
                    var ship = Leaving(radius); ship.YawRate = yaw;
                    var film = Film(look, ship, Vector3.Zero);
                    float turn = 0f;
                    for (int i = 1; i < film.Count; i++)
                    {
                        turn = MathF.Max(turn, Angle(film[i - 1].Pose.Forward, film[i].Pose.Forward) / Dt);
                        var step = (film[i].Pose.Eye - film[i].Ship) - (film[i - 1].Pose.Eye - film[i - 1].Ship);
                        Assert.True(step.Length() < (radius * 12f + 150f) * Dt, $"{look} r{radius} {film[i].T}: {step.Length() / Dt} units a second");
                    }
                    Assert.True(turn < (look == LaunchViewLook.FlyBy || yaw > 0f ? 280f : 130f), $"{look} r{radius} yaw{yaw}: {turn} degrees a second");
                    foreach (var p in film.Where(p => p.Part == LaunchView.Part.Shot && p.T < 2.6f))
                        Assert.True(Angle(p.Pose.Forward, Vector3.Normalize(p.Ship - p.Pose.Eye)) < p.Pose.FovDeg * 0.5f, $"{look} r{radius} {p.T}: out of the picture");
                    output.WriteLine($"{look} radius {radius} yaw {yaw}: turns at most {turn:0} degrees a second");
                }
    }

    /// <summary>What a station does to a hull as long as itself: the way in from astern is shut.</summary>
    private sealed class ShutAstern(float radius) : ILaunchViewWalls
    {
        public float Clear(Vector3 ship, Vector3 eye, float room)
        {
            var from = eye - ship;
            return from.Z > 1.3f * radius && new Vector2(from.X, from.Y).Length() < 0.9f * radius ? 0.5f : 1f;
        }
    }

    /// <summary>The game puts the eye 14 units ahead of the ship's middle, so the camera flies past that point on its way in.</summary>
    [Fact]
    public void The_camera_does_not_twitch_when_it_passes_the_ships_middle()
    {
        foreach (var look in new[] { LaunchViewLook.Orbit, LaunchViewLook.FlyBy })
            foreach (float radius in new[] { 4f, 7f, 25f, 200f })
            {
                var ship = Leaving(radius); ship.Seat = 14f;
                var film = Film(look, ship, new(0f, 0f, 200f), radius > 100f ? new ShutAstern(radius) : null, dt: 1f / 120f);
                float most = 0f, at = 0f;
                for (int i = 1; i < film.Count; i++)
                    if (film[i].T > 3.2f && Angle(film[i - 1].Pose.Forward, film[i].Pose.Forward) * 120f is var turn && turn > most) (most, at) = (turn, film[i].T);
                output.WriteLine($"{look} radius {radius}: at most {most:0} degrees a second on the way in, at {at:0.00} s");
                Assert.True(most < 260f, $"{look} r{radius}: {most} degrees a second at {at}");
            }
    }

    [Theory]
    [InlineData(LaunchViewLook.Orbit)]
    [InlineData(LaunchViewLook.FlyBy)]
    public void A_huge_hull_stays_in_the_picture_when_the_camera_comes_from_above(LaunchViewLook look)
    {
        var film = Film(look, Leaving(200f), new(0f, 0f, 200f), new ShutAstern(200f));
        Assert.Contains(film, p => (p.Pose.Eye - p.Ship).Y is > 200f or < -200f);
        foreach (var p in film.Where(p => p.Hull > 0.5f))
            Assert.True(Angle(p.Pose.Forward, Vector3.Normalize(p.Ship - p.Pose.Eye)) < p.Pose.FovDeg * 0.5f, $"{look} {p.T}: out of the picture");
    }

    [Fact]
    public void Only_looks_a_and_b_can_be_cut_short()
    {
        foreach (var look in new[] { LaunchViewLook.Orbit, LaunchViewLook.FlyBy })
            foreach (float at in new[] { 0f, 0.5f, 1.6f, 2.8f })
            {
                var film = Film(look, Leaving(), Vector3.Zero, skipAt: at);
                Assert.InRange(film[^1].T, at + LaunchView.SkipSeconds - 0.001f, at + LaunchView.SkipSeconds + 3 * Dt);
            }
        Assert.InRange(Film(LaunchViewLook.Classic, Leaving(), Vector3.Zero, skipAt: 1f)[^1].T, 2f, 2f + 3 * Dt);   // its own glide
    }

    [Fact]
    public void The_hull_is_drawn_in_the_shot_and_gone_when_the_camera_is_inside()
    {
        foreach (var look in Looks)
        {
            var film = Film(look, Leaving(), Vector3.Zero);
            Assert.All(film.Where(p => p.Part == LaunchView.Part.Shot), p => Assert.Equal(1f, p.Hull));
            Assert.Equal(look == LaunchViewLook.Classic ? 1f : 0f, film[^2].Hull);   // native keeps it to the end
            Assert.Equal(0f, film[^1].Hull);
        }
    }

    [Fact]
    public void Off_starts_nothing_and_a_picture_allocates_nothing()
    {
        var view = new LaunchView(); var ship = Leaving();
        view.Begin(LaunchViewLook.Off, ship.Start(Vector3.Zero), false, null);
        Assert.False(view.Running);
        foreach (var look in Looks) NoGarbage(look, ship, new Walls());
    }

    private static void NoGarbage(LaunchViewLook look, Flight ship, Walls walls)
    {
        Play();   // the whole view once: what the runtime sets up on first use is not garbage of a picture
        Assert.Equal(0, Play());

        long Play()
        {
            var view = new LaunchView();
            view.Begin(look, ship.Start(Vector3.Zero), false, walls);
            var (at, rotation, home) = (ship.At, ship.Rotation, ship.Cockpit);
            for (int i = 0; i < 20; i++) view.Step(Dt, at, rotation, home, walls);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) { walls.Of.TurnTo(i); view.Step(Dt, at, rotation, home, walls); }
            view.GoHome(false);
            for (int i = 0; i < 30; i++) view.Step(Dt, at, rotation, home, walls);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    // ---- walls ----
    private sealed class Walls : ILaunchViewWalls
    {
        public readonly CameraWalls Of = new();
        public float Clear(Vector3 from, Vector3 to, float radius) => Of.Clear(new(from.X, from.Y, from.Z), new(to.X, to.Y, to.Z), radius);
        /// <summary>Not a line of sight: is this one place free?</summary>
        public bool Free(Vector3 at, float radius) => Clear(at, at + new Vector3(0.002f, 0f, 0f), radius) > 0f;
    }

    private static StaticCore Core() => StaticCore.Load(IgcReader.ParseFile(Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), "PCore001.igc")));

    /// <summary>One launch as the server places it (<c>Station.Launch</c>), from each opening of the model.</summary>
    private static IEnumerable<(Flight Ship, string Opening)> Launches(HullLandingBayGeometry? bays, float bodyRadius, SimOrientation facing, DataHullTypeIGC hull, float speed)
    {
        float r = 0.5f * hull.Length;
        Flight Of(SimVec at, SimVec forward, SimVec up) { var o = new SimOrientation(); o.Set(forward, up); var u = o.GetUp(); return new()
            { At = new(at.X, at.Y, at.Z), Forward = new(forward.X, forward.Y, forward.Z), Up = new(u.X, u.Y, u.Z), Velocity = new Vector3(forward.X, forward.Y, forward.Z) * speed,
              Radius = r, Top = hull.Speed, Push = hull.Thrust / hull.Mass }; }
        if (bays is { LaunchSlots.Count: > 0 })
            for (int i = 0; i < bays.LaunchSlots.Count; i++)
            {
                var forward = bays.LaunchSlots[i].Direction * facing;
                yield return (Of(bays.LaunchSlots[i].Position * facing + forward * (r + speed * .5f + 5f), forward, facing.GetForward()), $"launch{i + 1}");
            }
        else
            foreach (var (forward, name) in new[] { (facing.GetRight(), "right"), (facing.GetUp(), "up"), (-facing.GetRight(), "left"), (-facing.GetUp(), "down") })
                yield return (Of(forward * (bodyRadius + r + speed * .5f + 5f), forward, facing.GetForward()), name);
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void No_look_goes_through_a_station_with_small_or_huge_hulls()
    {
        Require.Artwork();
        var core = Core(); float speed = core.Constants.FloatConstants[4];
        var hulls = core.HullTypes.Values.Where(h => h.Length > 0f && h.Mass > 0f && h.Thrust > 0f).OrderBy(h => h.Length).ToArray();
        DataHullTypeIGC[] sizes = [hulls[0], hulls[hulls.Length / 2], hulls[^1]];
        var facing = new SimOrientation(); facing.Set(new SimVec(0.3f, 0.9f, 0.1f), new(0f, 0f, 1f));
        int launches = 0, pulled = 0, bays = 0; var bad = new List<string>();
        foreach (var type in core.StationTypes.Values.GroupBy(t => (t.ModelName, t.Radius)).Select(g => g.First()).OrderBy(t => t.ModelName, StringComparer.Ordinal))
        {
            if (Models(type.ModelName) is not { } model) { output.WriteLine($"{type.ModelName}: no shape"); continue; }
            var geometry = HullLandingBay.ReconstructStation(model, type.Radius);
            if (geometry.LaunchSlots.Count > 0) bays++;
            var walls = new Walls(); walls.Of.Add(new(0f, 0f, 0f), facing, type.Radius, model);
            var line = $"{type.ModelName,-8} {type.Name,-28} radius {type.Radius,4:0} openings {geometry.LaunchSlots.Count}:";
            foreach (var hull in sizes)
                foreach (var look in Looks)
                {
                    float nearest = 1f; int inside = 0, startsIn = 0;
                    foreach (var (ship, opening) in Launches(geometry, type.Radius, facing, hull, speed))
                    {
                        launches++;
                        if (!walls.Free(ship.At, 1f)) { startsIn++; continue; }
                        var free = Film(look, Copy(ship), Vector3.Zero);
                        foreach (var (p, i) in Film(look, ship, Vector3.Zero, walls).Select((p, i) => (p, i)))
                        {
                            if (!walls.Free(p.Ship, 0.5f)) continue;        // a launch through the frame of the opening: not the camera's fault
                            if (!walls.Free(p.Pose.Eye, 1f)) inside++;
                            nearest = MathF.Min(nearest, (p.Pose.Eye - p.Ship).Length() / MathF.Max((free[Math.Min(i, free.Count - 1)].Pose.Eye - p.Ship).Length(), 0.1f));
                        }
                    }
                    if (inside > 0) bad.Add($"{type.ModelName} {hull.Name} {look}: {inside} pictures in the station");
                    if (nearest < 0.95f) pulled++;
                    line += $" {(nearest < 0.95f ? $"{nearest:0.0#}" : "-")}{(startsIn > 0 ? "!" + startsIn : "")}";
                }
            output.WriteLine(line);
        }
        output.WriteLine($"{launches} launches, {bays} types with openings, hulls {string.Join(", ", sizes.Select(h => $"{h.Name} {h.Length:0}"))}; camera pulled in for {pulled} type/hull/look sets");
        Assert.True(bad.Count == 0, string.Join('\n', bad));
        Assert.True(bays >= 20);
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void Rocks_beside_the_way_out_turn_the_camera_to_the_free_side_or_hold_it_off()
    {
        Require.Artwork();
        var rock = Models("ss106")!;                                    // any closed body will do
        Vector3[] sides = [new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0)];
        for (int blocked = 1; blocked < 16; blocked++)
            foreach (float radius in new[] { 7f, 40f })
                foreach (var look in Looks)
                {
                    var walls = new Walls(); var ship = Leaving(radius);
                    for (int i = 0; i < 4; i++)
                        if ((blocked & 1 << i) != 0)
                            for (float along = -250f; along > -560f; along -= 100f)
                            {
                                var at = new Vector3(0, 0, along) + sides[i] * (60f + radius + 12f);
                                walls.Of.Add(new(at.X, at.Y, at.Z), new(), 60f, rock);
                            }
                    foreach (var p in Film(look, ship, Vector3.Zero, walls))
                        Assert.True(!walls.Free(p.Ship, 0.5f) || walls.Free(p.Pose.Eye, 1f), $"{look} r{radius} blocked {blocked}: in a rock at {p.T}");
                }
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void No_look_goes_through_the_carrier_that_flies_on()
    {
        Require.Artwork();
        var core = Core(); float speed = core.Constants.FloatConstants[4]; int launches = 0;
        var fighter = core.HullTypes[123];
        var facing = new SimOrientation(); facing.Set(new SimVec(0f, 0f, -1f), new(0f, 1f, 0f));
        foreach (var carrier in core.HullTypes.Values.GroupBy(h => (h.ModelName, h.Length)).Select(g => g.First()))
        {
            if (Models(carrier.ModelName) is not { } model) continue;
            var bays = HullLandingBay.Reconstruct(model, carrier.Length);
            if (bays.LaunchSlots.Count == 0) continue;
            foreach (var look in Looks)
                foreach (var (ship, opening) in Launches(bays, 0f, facing, fighter, speed))
                {
                    launches++;
                    var walls = new Walls(); walls.Of.SetShip(model, 0.5f * carrier.Length); walls.Of.MoveShip(default, facing);
                    Assert.Equal(1, walls.Of.Count);
                    var view = new LaunchView(); view.Begin(look, ship.Start(Vector3.Zero), false, walls);
                    for (float t = 0f; view.Running; t += Dt)
                    {
                        if (view.Seconds >= 3f) view.GoHome(false);
                        walls.Of.MoveShip(new(0f, 0f, -carrier.Speed * t), facing); ship.Fly(Dt);
                        view.Step(Dt, ship.At, ship.Rotation, ship.Cockpit, walls);
                        Assert.True(!walls.Free(ship.At, 0.5f) || walls.Free(view.Pose.Eye, 1f), $"{carrier.Name} {opening} {look}: in the carrier at {t}");
                    }
                }
        }
        output.WriteLine($"{launches} launches from carriers");
        Assert.True(launches > 0);
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void Choosing_the_way_is_cheap_and_a_picture_beside_a_station_allocates_nothing()
    {
        Require.Artwork();
        var walls = new Walls(); walls.Of.Add(new(0f, 0f, 0f), new(), 400f, Models("ss401"));
        for (int i = 0; i < 40; i++) walls.Of.Add(new(600f * MathF.Cos(i), 600f * MathF.Sin(i), -i * 20f), new(), 60f, Models("ss106"), new(0f, 0f, 1f), 0.1f);
        // One flight first: the contact test makes its working lists once.
        foreach (var look in Looks) Film(look, Leaving(200f), Vector3.Zero, walls);
        foreach (var look in Looks) NoGarbage(look, Leaving(200f), walls);
        var view = new LaunchView(); var start = Leaving(200f).Start(Vector3.Zero);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 20; i++) view.Begin(LaunchViewLook.Orbit, start, false, walls);
        output.WriteLine($"beginning takes {clock.Elapsed.TotalMilliseconds / 20:0.00} ms beside a station and 40 rocks");
        clock.Restart();
        for (int i = 0; i < 1000; i++) { walls.Of.TurnTo(i); view.Step(0.001f, start.Position, start.Rotation, Leaving().Cockpit, walls); }
        output.WriteLine($"a picture takes {clock.Elapsed.TotalMilliseconds:0} us");
    }

    private static Flight Copy(Flight f) => new() { At = f.At, Velocity = f.Velocity, Forward = f.Forward, Up = f.Up, Radius = f.Radius, Top = f.Top, Push = f.Push, YawRate = f.YawRate };

    private static readonly Dictionary<string, CvhFile?> Read = [];
    private static CvhFile? Models(string name)
    {
        lock (Read)
        {
            if (Read.TryGetValue(name, out var known)) return known;
            string path = Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), name + ".cvh");
            return Read[name] = File.Exists(path) ? CvhReader.Parse(File.ReadAllText(path)) : null;
        }
    }
    private static float Angle(Vector3 a, Vector3 b) => MathHelper.ToDegrees(MathF.Acos(MathHelper.Clamp(Vector3.Dot(a, b), -1f, 1f)));
}
