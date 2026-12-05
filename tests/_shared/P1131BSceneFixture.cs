using System.Collections;
using System.Reflection;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;

namespace Allegiance.TestInfra;

// Compiled against both real heads; no window, artwork or GPU is needed.
public static class P1131BSceneFixture
{
    public static string Export(bool ghost, string style, int width, short sector)
    {
        using var f = new P1131CommandViewFixture(style, width);
        var head = f.Head; var world = f.Commands.World;
        world.Apply(new ShipStatusMessage { ShipId = 10, HullId = ghost ? (short)-1 : (short)1,
            SectorId = 1, StationId = 20, ParentId = -1, State = ShipStatusMessage.StateDocked });
        if (typeof(Game1).GetField("_dockedActive", P1124HudInfoFixture.Hidden) is not null)
            head.Set("_dockedActive", true);
        f.Commands.Target.AddShip(200, 1, 0, new(500, 0, 0), default, 2);
        f.Commands.Target.AddShip(201, 1, 0, new(-500, 0, 0), default, 2);
        f.Commands.Target.AddShip(202, 1, 0, new(500, 0, 0), default, 1);
        f.Commands.Target.AddShip(203, 1, 0, new(-500, 0, 0), default, 1);
        for (short s = 1; s <= 2; s++)
        {
            for (short i = 0; i < 3; i++)
                world.Apply(new ExportAsteroid { Asteroid = new(1, [i * 600 - 600, 0, 0], [0, 1, 0], [0, 0, 1], [0, 0, 0],
                    1, 1, 0, (short)(s * 10 + i), 100, 100, "bgrnd03", "", "", s, "Rock", 255) });
            // Inside the 80 km projection at both aspect ratios, but outside an
            // 80 km radial sphere: command clipping must match desktop's frustum.
            world.Apply(new ExportAsteroid { Asteroid = new(1, [53000, 0, -50000], [0, 1, 0], [0, 0, 1], [0, 0, 0],
                1, 1, 0, (short)(s * 10 + 3), 100, 100, "bgrnd03", "", "", s, "Corner", 255) });
        }
        f.Key("ViewCommand");
        typeof(Allegiance.ClientCore.State.ClientWorld).GetProperty("ViewedClusterId")!.SetValue(world, (short?)sector);
        // Ordinary docked preview uses a fresh same-side pose after flying
        // status and confirmed view; a strategic status alone cannot draw a ship.
        foreach (short id in new short[] { 200, 201, 202, 203 })
            world.Apply(new SingleShipUpdate { OidTarget = id, Ship = world.Ships[id].Latest! });
        f.Camera.TopDown = true; f.Camera.Center(Vector3.Zero, 0); f.Camera.ZoomWheel(-100);
        var camera = f.Compute();
        short rendered = (short)head.Call("RenderSector", (short)1)!;
        Assert.Equal(sector, rendered);
        Assert.True((bool)head.Call("get_CommandViewerDocked")!);
        short[] ships, rocks;
        if (typeof(Game1).GetMethod("CollectSceneModels", P1124HudInfoFixture.Hidden) is not null)
        {
            InitializeBrowser(head);
            var sceneType = typeof(Game1).Assembly.GetType("Allegiance.ClientCore.MonoGame.BattleShipScene")!;
            var scene = Activator.CreateInstance(sceneType, new Dictionary<short, DataHullTypeIGC> { [1] = P1124HudInfoFixture.Hull })!;
            head.Set("_battleScene", scene);
            head.Set("_rockFrustum", new BoundingFrustum(camera.View * camera.Projection));
            head.Call("CollectSceneModels", world, head.Own, camera.Eye);
            ships = ((IEnumerable<Allegiance.ClientCore.State.ShipEntity>)sceneType.GetProperty("Ships")!.GetValue(scene)!).Select(s => s.ShipId).Order().ToArray();
            rocks = ((IEnumerable<DataAsteroidIGC>)head.Get("_sceneRocks")!).Select(r => r.AsteroidId).Order().ToArray();
        }
        else
        {
            // The desktop's actual snapshot and ship-art collection gates.
            var type = typeof(Game1).Assembly.GetType("Allegiance.ClientCore.MonoGame.Rendering.FlightRenderSnapshot")!;
            var snapshot = Activator.CreateInstance(type, true)!;
            head.Set("_frame", snapshot);
            var viewType = type.GetNestedType("View", BindingFlags.NonPublic)!;
            var view = viewType.GetMethod("Read", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [world, (short?)10, (short?)sector]);
            type.GetMethod("CaptureHeader", P1124HudInfoFixture.Hidden)!.Invoke(snapshot, [view]);
            type.GetMethod("CaptureSector", P1124HudInfoFixture.Hidden)!.Invoke(snapshot, [false]);
            head.Call("CaptureRadarShips", snapshot, (short)10, sector);
            var artField = typeof(Game1).GetField("_shipArt", P1124HudInfoFixture.Hidden)!;
            var art = (IDictionary)Activator.CreateInstance(artField.FieldType)!; head.Set("_shipArt", art);
            var artType = artField.FieldType.GenericTypeArguments[1];
            foreach (var ship in world.Ships.Values.Where(s => s.CanDrawInSector(sector) && s.StationId < 0))
            {
                art.Add(ship.ShipId, Activator.CreateInstance(artType, ship.SideId, ship.HullId, null));
            }
            head.Call("CaptureDrawShips", world, sector, null);
            ships = ((IEnumerable<short>)type.GetField("DrawShips", P1124HudInfoFixture.Hidden)!.GetValue(snapshot)!).Order().ToArray();
            rocks = ((IDictionary)type.GetField("Asteroids", P1124HudInfoFixture.Hidden)!.GetValue(snapshot)!).Keys.Cast<short>().Order().ToArray();
        }
        Assert.Equal(4, rocks.Length);
        Assert.Equal(sector == 2 ? new short[] { 200, 201 } : new short[] { 202, 203 }, ships);
        Assert.DoesNotContain((short)10, ships);
        return JsonSerializer.Serialize(new { sector, ships, rocks });
    }

    public static void InitializeBrowser(P1124HudInfoFixture head)
    {
        foreach (string name in new[] { "_sceneRocks", "_sectorRocks", "_browserSpins" })
        {
            var field = typeof(Game1).GetField(name, P1124HudInfoFixture.Hidden)!;
            field.SetValue(head.Game, Activator.CreateInstance(field.FieldType));
        }
        head.Set("_rockMissionGeneration", -1L); head.Set("_rockCount", -1);
    }
}
