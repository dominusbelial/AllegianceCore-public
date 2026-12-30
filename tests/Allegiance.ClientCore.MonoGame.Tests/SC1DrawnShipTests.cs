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
}
