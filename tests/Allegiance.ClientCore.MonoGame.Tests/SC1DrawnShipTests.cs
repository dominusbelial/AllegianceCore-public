using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>SC1 — what aims or looks at a ship uses the ship on the screen, and the drawing options live through a new
/// session. The lead point and the camera are shared by the Classic and the Modern HUD.</summary>
public sealed class SC1DrawnShipTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Set(object target, string name, object? value) => target.GetType().GetField(name, Private)!.SetValue(target, value);

    private static Game1 Headless()
    {
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        GC.SuppressFinalize(game);
        return game;
    }

    private static void Pose(ClientWorld world, short id, float x) => world.Apply(new SingleShipUpdate
    {
        OidTarget = id,
        Ship = ServerShipUpdate.FromValues(id, 1, default, 0, new Vector3(x, 0, 0), Orientation.Identity, new Vector3(50, 0, 0), [0, 0, 0], 1, 1, 1, 1, 1, 0, 1),
    });

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void A_new_session_keeps_the_drawing_options(bool timeline, bool hermite)
    {
        var game = Headless();
        var visuals = new VisualOptions();
        visuals.SetToggle(VisualFlags.RemoteTimelineKey, timeline);
        Set(game, "_visuals", visuals);
        Set(game, "_remoteShipHermite", hermite);
        for (int i = 0; i < 2; i++)                           // quick play, its cancel, a recording: each makes a session
        {
            using var session = new ConnectionSession();
            typeof(Game1).GetMethod("WireSession", Private)!.Invoke(game, [session]);
            Assert.Equal(timeline, session.World.RemoteTimelineRemotes);
            Assert.Equal(hermite, session.World.HermiteRemotes);
            Assert.Equal(hermite, session.World.RenderNowSeconds is not null);
        }
    }

    [Fact]
    public void The_lead_point_takes_place_and_velocity_of_the_drawn_ship()
    {
        using var session = new ConnectionSession();
        var world = session.World;
        Pose(world, 11, 200);
        var poses = new Dictionary<short, PredictedPose>();
        var game = Headless();
        Set(game, "_session", session);
        Set(game, "_poses", poses);
        var method = typeof(Game1).GetMethod("TryDrawnTargetPose", Private)!;
        Vector3 Position()
        {
            object?[] args = [world, IgcObjectType.Ship, (short)11, null, null];
            Assert.True((bool)method.Invoke(game, args)!);
            return (Vector3)args[3]!;
        }
        Assert.Equal(200, Position().X);                      // not drawn yet
        poses[11] = new(new Vector3(212, 0, 0), Orientation.Identity);
        Assert.Equal(212, Position().X);
    }

    [Fact]
    public void The_missile_camera_looks_at_the_drawn_target()
    {
        var world = new ClientWorld();
        world.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromValues(10, 1, default, 0, default, Orientation.Identity, default, [0, 0, 0], 1, 1, 1, 1, 1, 0, 1) });
        Pose(world, 11, 200);
        world.Apply(new ShipStatusMessage { ShipId = 11, SectorId = 1, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying });
        world.Apply(new FireMissile
        {
            LauncherId = 10, TargetId = 11, TargetType = (int)IgcObjectType.Ship, ClusterId = 1,
            Entries = [new MissileLaunchData(new Vector3(1, 0, 0), new Vector3(0, 0, 1), Vector3.Zero, 1)],
        });
        var poses = new Dictionary<short, PredictedPose> { [11] = new(new Vector3(212, 0, 0), Orientation.Identity) };
        Assert.True(Game1.MissileCameraFrame(world, 10, out _, out var focus, poses));
        Assert.Equal(212, focus.X);
        Assert.True(Game1.MissileCameraFrame(world, 10, out _, out focus));
        Assert.Equal(200, focus.X);
    }

    /// <summary>F2 without the AI pilot: the camera rides along with what it films, so the places it gets must be those of the picture, and each
    /// fight must keep its own key, or the camera leaps from one to the other.</summary>
    [Fact]
    public void The_director_films_ships_where_they_are_drawn()
    {
        using var session = new ConnectionSession();
        var world = session.World;
        world.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromValues(10, 1, default, 0, default, Orientation.Identity, default, [0, 0, 0], 1, 1, 1, 1, 1, 0, 1) });
        typeof(ClientWorld).GetProperty("MySideId")!.SetValue(world, (short?)0);
        foreach (var (id, side, x) in new[] { ((short)11, (short)0, 200f), ((short)12, (short)1, 400f), ((short)13, (short)1, 600f) })
        {
            world.Apply(new ExportShip { ShipId = id, SideId = side, HullId = 15, CharacterName = $"p{id}" });
            Pose(world, id, x);
            world.Apply(new ShipStatusMessage { ShipId = id, HullId = 15, SectorId = 1, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying });
        }
        var poses = new Dictionary<short, PredictedPose>();
        var game = Headless();
        Set(game, "_session", session);
        Set(game, "_poses", poses);
        Set(game, "_sceneExplosions", new List<ExplosionEntity>());
        Set(game, "_director", new Director(1));
        IReadOnlyList<DirectorSubject> Subjects() =>
            ((DirectorSnapshot)typeof(Game1).GetMethod("BuildDirectorSnapshot", Private)!.Invoke(game, [Microsoft.Xna.Framework.Vector3.Zero])!).Subjects;
        float X(string name) => Subjects().Single(s => s.Label == name).Position.X;
        Assert.Equal(200, X("p11"));                          // not drawn yet
        for (float ahead = 0; ahead < 50; ahead += 5)         // between two updates of the server the picture goes on, and the camera with it
        {
            foreach (var (id, x) in new[] { ((short)11, 200f), ((short)12, 400f), ((short)13, 600f) }) poses[id] = new(new Vector3(x + ahead, 0, 0), Orientation.Identity);
            Assert.Equal(200 + ahead, X("p11"));
            Assert.Contains(Subjects(), s => s.Category == SubjectCategory.Engagement && s.Position.X == 300 + ahead);
        }
        var keys = Subjects().Select(s => s.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    /// <summary>The shaky bomber of 2026-12-30: the server tells a ship's place 20 times a second, the picture has 60 frames. In every shot of it the
    /// ship must glide over the screen; with the reported places it leapt back and forth 20 times a second.</summary>
    [Fact]
    public void A_filmed_ship_does_not_shake_on_the_screen()
    {
        using var session = new ConnectionSession();
        var world = session.World;
        world.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromValues(10, 1, default, 0, default, Orientation.Identity, default, [0, 0, 0], 1, 1, 1, 1, 1, 0, 1) });
        typeof(ClientWorld).GetProperty("MySideId")!.SetValue(world, (short?)0);
        world.Apply(new ExportShip { ShipId = 11, SideId = 0, HullId = 15, CharacterName = "p11" });
        Pose(world, 11, 0);
        world.Apply(new ShipStatusMessage { ShipId = 11, HullId = 15, SectorId = 1, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying });
        var poses = new Dictionary<short, PredictedPose>();
        var game = Headless();
        var director = new Director(1);
        Set(game, "_session", session);
        Set(game, "_poses", poses);
        Set(game, "_sceneExplosions", new List<ExplosionEntity>());
        Set(game, "_director", director);
        var build = typeof(Game1).GetMethod("BuildDirectorSnapshot", Private)!;
        var seen = new HashSet<ShotKind>();
        var last = new List<Microsoft.Xna.Framework.Vector2>();
        double worst = 0;
        ShotKind kind = director.Kind;
        for (int frame = 0; frame < 60 * 60; frame++)
        {
            float x = frame * 100f / 60f;                                    // 100 a second
            if (frame % 3 == 0) Pose(world, 11, x);
            poses[11] = new(new Vector3(x, 0, 0), Orientation.Identity);
            var snap = (DirectorSnapshot)build.Invoke(game, [new Microsoft.Xna.Framework.Vector3(-300, 40, 200)])!;
            var (view, proj, eye, changed) = director.Update(1 / 60.0, snap, Microsoft.Xna.Framework.Vector3.Backward, 10, 20, 21f / 9f);
            var clip = Microsoft.Xna.Framework.Vector4.Transform(new Microsoft.Xna.Framework.Vector4(x - eye.X, -eye.Y, -eye.Z, 1), view * proj);
            bool filmed = director.Kind is ShotKind.Target or ShotKind.Pass && clip.W > 0 && Math.Abs(clip.X) < clip.W && Math.Abs(clip.Y) < clip.W;
            if (changed || kind != director.Kind || !filmed) last.Clear();
            kind = director.Kind;
            if (!filmed || director.TimeInShot < 1) continue;                // another shot, or the camera is still on its way
            last.Add(new(clip.X / clip.W * 2560, clip.Y / clip.W * 1080));   // pixels of a 5120x2160 picture
            if (last.Count < 3) continue;
            seen.Add(kind);
            worst = Math.Max(worst, (last[^1] - 2 * last[^2] + last[^3]).Length());
        }
        Assert.Contains(ShotKind.Target, seen);
        Assert.True(worst < 2, $"the ship leaps by {worst:F1} pixels from one frame to the next");
    }
}
