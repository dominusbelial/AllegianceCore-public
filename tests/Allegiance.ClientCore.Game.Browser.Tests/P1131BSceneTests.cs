using Allegiance.ClientCore.MonoGame.Tests;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.State;
using Allegiance.TestInfra;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.Browser.Tests;

[Collection("P1125")]
public sealed class P1131BSceneTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Docked_and_ghost_collect_models_at_twenty_km(bool ghost)
        => P1131BSceneFixture.Export(ghost, "Classic", 1920, 2);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Command_only_reference_uploads_new_hulls_and_warm_collection_allocates_zero(bool ghost)
    {
        using var f = new P1131CommandViewFixture();
        var head = f.Head; var world = head.World;
        world.Apply(new ShipStatusMessage { ShipId = 10, HullId = ghost ? (short)-1 : (short)1,
            SectorId = 1, StationId = 20, State = ShipStatusMessage.StateDocked });
        f.Key("ViewCommand");
        Assert.False(head.Game.Flying);
        P1131BSceneFixture.InitializeBrowser(head);
        world.Apply(new ExportAsteroid { Asteroid = new(1, [0, 0, 0], [0, 1, 0], [0, 0, 1], [0, 0, 0],
            1, 1, 0, 77, 100, 100, "bgrnd03", "", "", 1, "Rock", 255) });
        var scene = new BattleShipScene(new Dictionary<short, Allegiance.Core.DataHullTypeIGC> { [1] = P1124HudInfoFixture.Hull });
        head.Set("_battleScene", scene);
        int uploads = 0;
        var queue = new BrowserHullUploads(_ => true, _ => { uploads++; return true; });
        head.Set("_hullUploads", queue);
        queue.Observe(1, 0); queue.Observe(2, 0);
        var update = head.Bind<Action<ClientWorld, ShipEntity>>("UpdateSceneModels");
        update(world, head.Own);
        Assert.Equal(1, uploads); Assert.True(queue.Uploaded(1)); Assert.False(queue.Uploaded(2));
        update(world, head.Own);
        Assert.Equal(2, uploads); Assert.True(queue.Uploaded(2));
        f.Camera.TopDown = true; f.Camera.ZoomWheel(-100);
        var camera = f.Compute(); head.Set("_rockFrustum", new BoundingFrustum(camera.View * camera.Projection));
        var collect = head.Bind<Action<ClientWorld, ShipEntity, Vector3>>("CollectSceneModels");
        for (int i = 0; i < 100; i++) { update(world, head.Own); collect(world, head.Own, camera.Eye); }
        long allocated;
        using (new NoGcAllocationWindow())
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) { update(world, head.Own); collect(world, head.Own, camera.Eye); }
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0, allocated);
        Assert.Equal(2, uploads);
    }
}
