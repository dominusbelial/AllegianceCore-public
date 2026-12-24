using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>OS4 — the client's own frame: the drawn ship glides after a push, the real one is what everything else reads,
/// and docking, a warp or a reset ends the glide in that very frame.</summary>
[Trait("Requires", "Artwork")]
public sealed class OS4DrawnShipTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const short Me = 5;
    private static readonly Vector3 Push = new(24, 0, 0);

    private static void Set(object target, string name, object? value) =>
        (target.GetType().GetField(name, Hidden) ?? throw new MissingFieldException(name)).SetValue(target, value);
    private static object? Call(Game1 game, string name, params object?[] args) =>
        (typeof(Game1).GetMethod(name, Hidden) ?? throw new MissingMethodException(name)).Invoke(game, args);

    private static ServerShipUpdate Pose(Vector3 at) => ServerShipUpdate.FromValues(Me, 0, new ControlData(0, 0, 0, 1f), 1u, at,
        Orientation.Identity, Vector3.Zero, new float[3], 1f, 1f, 1f, 1f, 1f, 0f, 0f);

    private readonly Game1 _game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
    private readonly ConnectionSession _session = new();
    private readonly OwnShipSimulator _sim = new();
    private readonly OwnShipContacts _contacts = new();
    private short _hull;

    private void Status(short sector = 1, short station = -1) => _session.World.Apply(new ShipStatusMessage
        { ShipId = Me, HullId = _hull, SectorId = sector, StationId = station, ParentId = -1, State = ShipStatusMessage.StateFlying });

    private void Fly()
    {
        Require.Artwork();
        GC.SuppressFinalize(_game);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), "PCore001.igc")));
        _hull = core.HullTypes.Values.OrderBy(h => h.HullId).First(h => h.Name.Contains("Scout")).HullId;
        _session.World.Apply(new SetCluster { SectorId = 1, Ship = Pose(new(100, 0, 0)) });
        Status();
        Set(_game, "_session", _session);
        Set(_game, "_shopCatalog", ShopCatalog.FromCore(core));
        Set(_game, "_ownSim", _sim);
        Set(_game, "_ownContacts", _contacts);
        Set(_game, "_contactShapes", new CollisionShapes(_ => null));
        Set(_game, "_flashTracker", new DamageFlashTracker());
        Set(_game, "_ownSimHullId", (short)-1);
        Set(_game, "_ownSimLastSectorId", (short)-1);
        Frame();
        Set(_contacts, "_pushed", Push);                     // as a bounce leaves it
    }

    /// <summary>One frame; returns where the ship is drawn.</summary>
    private Vector3 Frame()
    {
        var mine = _session.World.Ships[Me];
        Call(_game, "UpdateOwnShipSimulation", _session.World, mine, mine.Latest!);
        return (Vector3)Call(_game, "OwnDrawnPosition", 1 / 60.0)!;
    }

    [SkippableFact]
    public void The_drawn_ship_glides_and_the_aim_stays_with_the_real_one()
    {
        Fly();
        var real = _sim.Position;
        var drawn = Frame();
        Assert.Equal(real - Push, drawn);
        Assert.Equal(real, _sim.Position);
        var aim = (PredictedPose)Call(_game, "OwnRealPose", new PredictedPose(drawn, Orientation.Identity))!;
        Assert.Equal(real, aim.Position);
        Assert.InRange((real - Frame()).Length(), 1f, 23f);
        for (int i = 0; i < 12; i++) drawn = Frame();
        Assert.Equal(real, drawn);
    }

    [SkippableTheory]
    [InlineData("dock")]
    [InlineData("warp")]
    [InlineData("reset")]
    public void A_real_jump_is_not_smoothed(string what)
    {
        Fly();
        Assert.NotEqual(_sim.Position, Frame());
        if (what == "dock") Status(station: 7);
        else if (what == "warp") Status(sector: 2);
        else _session.World.Apply(new ShipReset { Cookie = 9, Ship = Pose(new(-900, 0, 0)) });
        Assert.Equal(Frame(), _sim.Position);
        if (what == "reset") Assert.Equal(-900, _sim.Position.X);
    }
}
