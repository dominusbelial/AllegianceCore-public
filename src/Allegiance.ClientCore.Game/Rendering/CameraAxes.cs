using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// BB1 — the camera's own axes in the world, read from a view matrix. <c>Matrix.CreateLookAt</c> keeps them in the
/// COLUMNS; the rows (also what the matrix's own Right, Up and Forward properties return) are the world's axes seen from
/// the camera. The two agree only while the camera looks down world -Z, so a quad built on the
/// rows turns edge-on at 45° and a sound pans to the wrong ear. Native works in eye space, where the question cannot
/// arise: <c>Decal::GetVertices</c> (engine/context.cpp:211-224) offsets the corners along the eye's own X and Y.
/// </summary>
public readonly record struct CameraAxes(Vector3 Right, Vector3 Up, Vector3 Backward)
{
    public Vector3 Forward => -Backward;

    public static CameraAxes From(in Matrix view) => new(
        new Vector3(view.M11, view.M21, view.M31),
        new Vector3(view.M12, view.M22, view.M32),
        new Vector3(view.M13, view.M23, view.M33));
}
