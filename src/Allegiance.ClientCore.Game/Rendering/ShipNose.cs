using System;
using System.Collections.Generic;
using Allegiance.Core;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>FX3 — finds the front end of a ship model on its own axis. Native's beam starts a quarter of the hull length ahead
/// of the middle on every ship ("Hack till we get an emit point", <c>WinTrek/trekigc.cpp:2272-2276</c>).</summary>
public static class ShipNose
{
    /// <summary>The distance from the model's origin along its nose (+z in the file, <c>effect/thinggeo.cpp:1501-1503</c>). A hull with
    /// nothing on the axis (two prongs) gives its foremost point near it.</summary>
    public static float Measure(IReadOnlyList<MdlMesh> meshes)
    {
        float ahead = 0f, wide = 0f;
        foreach (var mesh in meshes)
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                ahead = MathF.Max(ahead, mesh.Positions[3 * i + 2]);
                wide = MathF.Max(wide, new Vector2(mesh.Positions[3 * i], mesh.Positions[3 * i + 1]).Length());
            }
        if (ahead <= 0f) return 0f;
        if (RayMesh.From(meshes).Enter(new Vector3(0f, 0f, ahead * 1.1f), new Vector3(0f, 0f, -1f), ahead * 1.1f, out float gone, out _))
            return ahead * 1.1f - gone;
        float near = 0f;
        foreach (var mesh in meshes)
            for (int i = 0; i < mesh.VertexCount; i++)
                if (new Vector2(mesh.Positions[3 * i], mesh.Positions[3 * i + 1]).Length() < wide * 0.35f)
                    near = MathF.Max(near, mesh.Positions[3 * i + 2]);
        return near > 0f ? near : ahead;
    }
}
