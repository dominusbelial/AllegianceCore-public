using Allegiance.Core.Model;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>How large native draws a model that flies or drifts: a missile, a 3D round, a pickup. The file's own size does not count.
/// Every thing gets the radius of its type (<c>Igc/missileigc.cpp:72</c>, <c>projectileIGC.cpp:55</c>, <c>treasureIGC.cpp:193</c>), and
/// its model is scaled until its farthest corner lies there (<c>effect/thinggeo.cpp:1053,1185-1187,1485</c>).</summary>
public static class NativeModelSize
{
    /// <summary>The radius of every pickup.</summary>
    public const float Pickup = 5f;

    /// <summary>A type whose radius stands for something else: the drone's round has 3,000. No weapon fires it.</summary>
    private const float Largest = 1000f;

    public static float Scale(float radius, float meshRadius) => radius > 0f && radius < Largest && meshRadius > 0f ? radius / meshRadius : 1f;

    public static float MeshRadius(MdlFile file) => NativeShipResolver.MaxVertexRadius(file.Meshes, file.LodLevels);
}
