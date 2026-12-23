using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed partial class SZ1ShipSizeTests
{
    private static partial float ClientScale(DataHullTypeIGC hull, NativeShipRenderer renderer)
    {
        var uploads = new BrowserHullUploads(_ => true, _ => true);
        uploads.Observe(hull.HullId, 0);
        uploads.Step(0);
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        SetField(game, "_hullUploads", uploads);
        SetField(game, "_flightShips", renderer);
        var frames = (ITuple)typeof(Game1).GetMethod("EngineFrames", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(game, [hull.HullId, hull])!;
        return (float)frames[1]!;
    }
}
