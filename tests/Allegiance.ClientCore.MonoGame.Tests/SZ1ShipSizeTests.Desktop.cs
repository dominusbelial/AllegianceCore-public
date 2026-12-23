using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed partial class SZ1ShipSizeTests
{
    private static partial float ClientScale(DataHullTypeIGC hull, NativeShipRenderer renderer)
    {
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        SetField(game, "_hullById", new Dictionary<short, DataHullTypeIGC> { [hull.HullId] = hull });
        SetField(game, "_nativeShipRenderer", renderer);
        object ship = typeof(Game1).GetMethod("ResolveNativeShip", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(game, [hull.HullId, Assets.ShipLook.Classic])!;
        return (float)ship.GetType().GetProperty("NativeScale")!.GetValue(ship)!;
    }

    /// <summary>The inspector's renderers subtract the eye themselves. With its view they must put a point where the orbit
    /// camera sees it, not at twice the distance.</summary>
    [Fact]
    public void Inspector_view_counts_the_eye_once()
    {
        var orbit = new InspectorOrbitCamera();
        orbit.FrameRadius(5.7f, DockedHullPreviewFraming.FovRadians);
        orbit.Yaw = .75f; orbit.Pitch = .3f;
        foreach (var point in new[] { Vector3.Zero, new Vector3(3, -2, 5) })
        {
            var seen = Vector3.Transform(point - orbit.Eye, Game1.CameraRelative(orbit.View()));
            Assert.True((seen - Vector3.Transform(point, orbit.View())).Length() < 1e-4f);
        }
        Assert.Equal(-orbit.Distance, Vector3.Transform(-orbit.Eye, Game1.CameraRelative(orbit.View())).Z, 3);
    }
}
