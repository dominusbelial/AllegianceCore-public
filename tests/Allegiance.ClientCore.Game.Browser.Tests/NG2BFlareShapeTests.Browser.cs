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
        var uploads = new BrowserHullUploads(_ => true, _ => true);
        uploads.Observe(hull.HullId, 0);
        uploads.Step(0);
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        SetField(game, "_battleScene", new BattleShipScene(new Dictionary<short, DataHullTypeIGC> { [hull.HullId] = hull }));
        SetField(game, "_hullUploads", uploads);
        SetField(game, "_flightShips", renderer);
        return ((SimVec, float))typeof(Game1).GetMethod("CombatShieldEllipse", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(game, [hull.HullId, radius])!;
    }
}
