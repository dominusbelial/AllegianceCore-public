using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed partial class NG2BFlareShapeTests
{
    private static partial (SimVec Ellipse, float MeshRadius) ClientShape(DataHullTypeIGC hull, NativeShipRenderer renderer, float radius)
    {
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        SetField(game, "_hullById", new Dictionary<short, DataHullTypeIGC> { [hull.HullId] = hull });
        SetField(game, "_nativeShipRenderer", renderer);
        SetField(game, "_shieldEllipseById", new Dictionary<short, (SimVec, float)>());
        return ((SimVec, float))typeof(Game1).GetMethod("ResolveShieldEllipse", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(game, [hull.HullId, radius])!;
    }
}
