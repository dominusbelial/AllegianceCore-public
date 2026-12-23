namespace Allegiance.Tools.MdlToGlb;

/// <summary>
/// P1181a — applies edits made in the GLB to the records its sidecar carries. The sidecar holds what glTF cannot
/// (native frame names, up vectors, light colours), written when the model was exported. Without this step a
/// hardpoint moved in the editor was silently put back where the old hull had it, and lights deleted in the
/// editor came back. Anything not edited keeps the sidecar's exact values, so an untouched export still round-trips.
/// </summary>
internal static class SidecarEdits
{
    /// <summary>Model units. Editors re-save float32 positions with rounding noise well below this.</summary>
    private const float Moved = 1e-4f;

    /// <summary>Name the GLB's hardpoints after their native frames and carry moved ones into both frame lists.
    /// The <c>.cvh</c> list is mirrored in z (see <see cref="MountPoint"/>). A hardpoint missing from the GLB keeps its
    /// old frame, with a warning: dropping it could disarm a ship.</summary>
    public static (List<MountPoint>, CollisionSidecar?, List<MdlFrameRecord>?) FollowMounts(
        List<MountPoint> nodes, List<MountPoint> old, CollisionSidecar? collision, List<MdlFrameRecord>? mdlFrames,
        Action<string> warn)
    {
        var mounts = new List<MountPoint>(nodes);
        var cvhFrames = collision?.Frames.ToList();
        var frames = mdlFrames?.ToList();
        foreach (var was in old)
        {
            int i = mounts.FindIndex(m => m.NodeName == was.NodeName);
            if (i < 0)
            {
                warn($"warning: hardpoint {was.NodeName} ({was.NativeName}) is not in the GLB; its old frame is kept");
                continue;
            }
            var now = mounts[i] = mounts[i] with { NativeName = was.NativeName, Sources = was.Sources };
            bool position = Differs(now.Position, was.Position), forward = Turned(now.Forward, was.Forward);
            if (!position && !forward) continue;

            // Match on the old position too: native files may use one name twice.
            int c = cvhFrames?.FindIndex(f => f.Name == was.NativeName && !Differs(MirrorZ(f.Position), was.Position)) ?? -1;
            if (c >= 0)
                cvhFrames![c] = new SidecarFrame(was.NativeName,
                    position ? MirrorZ(now.Position) : cvhFrames[c].Position,
                    forward ? MirrorZ(now.Forward) : cvhFrames[c].Forward);
            int m = frames?.FindIndex(f => f.Name == was.NativeName && !Differs(f.Position, was.MdlPosition ?? was.Position)) ?? -1;
            if (m >= 0)
                frames![m] = frames[m] with
                {
                    Position = position ? now.Position : frames[m].Position,
                    Forward = forward ? now.Forward : frames[m].Forward,
                    Up = forward ? MdlWriter.UpFor(now.Forward) : frames[m].Up,
                };
        }
        return (mounts, collision is null ? null : collision with { Frames = cvhFrames! }, frames);
    }

    /// <summary>Keep the sidecar's colour and timing for each light still in the GLB, at the GLB's position.</summary>
    public static List<GlbLight> FollowLights(List<GlbLight> nodes, List<GlbLight> old, Action<string> warn)
    {
        var lights = new List<GlbLight>();
        foreach (var was in old)
            if (nodes.Find(n => n.Name == was.Name) is { } now)
                lights.Add(Differs(now.Position, was.Position) ? was with { Position = now.Position } : was);
        if (lights.Count < old.Count)
            warn($"warning: {old.Count - lights.Count} of {old.Count} sidecar lights are not in the GLB and were dropped");
        return lights;
    }

    private static float[] MirrorZ(float[] v) => [v[0], v[1], -v[2]];

    /// <summary>Over about 0.8 degrees. The exporter snaps nearly straight forwards to the axis
    /// (<see cref="GlbWriter.QuaternionFromZ"/>) and a node cannot hold a zero or unnormalized one; neither is an edit.</summary>
    private static bool Turned(float[] now, float[] was)
    {
        var unit = MdlWriter.Normalize(was);
        return unit.Any(x => x != 0f) && now[0] * unit[0] + now[1] * unit[1] + now[2] * unit[2] < 0.9999f;
    }

    private static bool Differs(float[] a, float[] b)
    {
        for (int i = 0; i < 3; i++)
            if (MathF.Abs(a[i] - b[i]) > Moved) return true;
        return false;
    }
}
