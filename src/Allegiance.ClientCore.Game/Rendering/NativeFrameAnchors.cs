using System;
using System.Collections.Generic;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>P1154 — the authored-hardpoint rules the ship trail and engine effects share.
/// Native <c>ThingGeoImpl</c> reads its model's <c>FrameData</c> list at a few named points:
/// the single <c>"trail"</c> ribbon anchor (<c>effect/thinggeo.cpp:921-954</c>) and every
/// <c>"thrust"</c> frame it draws a nozzle glow at (<c>thinggeo.cpp:1426-1443</c>), and it
/// transforms each model-local point with <c>TransformOffset</c>
/// (<c>thinggeo.cpp:1064-1076</c>). This type is the ONE port of those rules, so the ribbon
/// pool (MonoGame-free) and both client builds share one transform and one frame scan instead
/// of each writing its own.</summary>
public static class NativeFrameAnchors
{
    /// <summary>The native ribbon hardpoint name. Native compares the frame name with
    /// <c>data.m_strName == "trail"</c> (thinggeo.cpp:934) — a <b>case-sensitive</b>
    /// exact match (<c>ZString</c>'s <c>operator ==</c> is <c>strcmp</c>), so
    /// <c>"Trail"</c>/<c>"trail1"</c> never match.</summary>
    public const string TrailFrameName = "trail";

    /// <summary>The native nozzle-glow frame test: <c>m_strName.Find("thrust") != -1</c>
    /// (thinggeo.cpp:1432) — a case-sensitive substring search anywhere in the name
    /// (<c>"lthrust"</c>, <c>"HP_MainEngine_thrust_0"</c>, …).</summary>
    public const string ThrustFrameName = "thrust";

    /// <summary>True when native draws a nozzle glow at <paramref name="frame"/>.</summary>
    public static bool IsThrust(MdlFrame frame) => frame.Name.Contains(ThrustFrameName, StringComparison.Ordinal);

    /// <summary>
    /// Native <c>ThingGeoImpl::TransformOffset</c> (thinggeo.cpp:1064-1076): the
    /// model-local point is RY(π)-flipped (X and Z negated — <c>m_bFlip</c>, the model
    /// writer's handedness flip), scaled by the uniform native scale
    /// (<c>m_scale = radius / m_radiusMesh</c>, thinggeo.cpp:1185-1187) and rotated by the
    /// ship orientation (local→world is <c>v * m_orientation</c>, orientation.h:190).
    /// The port keeps its established scale-then-rotate order (a scalar commutes with the
    /// rotation exactly; only float rounding order differs), which the P1069 extraction
    /// test pins bit-for-bit.
    /// </summary>
    public static Vector3 WorldOffset(Vector3 local, float nativeScale, Orientation orientation)
        => new Vector3(-local.X, local.Y, -local.Z) * nativeScale * orientation;

    /// <summary>
    /// The ribbon hardpoint of a hull's native model: the FIRST frame whose name equals
    /// <c>"trail"</c> exactly (native's <c>SetTrailColor</c> walk, thinggeo.cpp:929-950,
    /// which <c>break</c>s at :949). Null when the model has no such frame.
    /// <para><b>What native does with no "trail" frame.</b> <c>m_vecTrailOffset</c> is reset
    /// to zero at the top of the walk (:929) and the matching branch is the ONLY place that
    /// creates the <c>TrailGeo</c> (:938-946), so <c>m_pgeoTrail</c> stays null: the offset
    /// never even reaches the ribbon position value (<c>UpdateTrailPosition</c> returns early
    /// when <c>m_pvectorPositionTrail</c> is null, :1151-1159) and the render pass skips the
    /// ribbon entirely (<c>if (s_bShowTrails &amp;&amp; m_pgeoTrail != nullptr)</c>,
    /// thinggeo.cpp:1601). A hull with no "trail" frame therefore draws <b>no ribbon at
    /// all</b> — it is not anchored at the centre.</para>
    /// </summary>
    public static Vector3? TrailLocalOffset(IReadOnlyList<MdlFrame>? frames)
    {
        if (frames is null) return null;
        for (int i = 0; i < frames.Count; i++)
        {
            MdlFrame frame = frames[i];
            if (string.Equals(frame.Name, TrailFrameName, StringComparison.Ordinal))
                return new Vector3(frame.Position[0], frame.Position[1], frame.Position[2]);
        }
        return null;
    }

    /// <summary>
    /// The distinct engine-nozzle hardpoints of a native model: every frame whose name
    /// contains <c>"thrust"</c> (native <c>RenderGlow</c> draws one glow decal per such
    /// frame, thinggeo.cpp:1426-1443, in model order), <b>collapsed</b> when two anchors
    /// are closer than <paramref name="dedupeFraction"/> × <paramref name="radius"/> — the
    /// first frame of a welded pair wins, keeping native's list order for the survivors.
    /// Writes at most <paramref name="destination"/>.Length offsets and returns how many
    /// were written (0 when the model has no thrust frame).
    /// </summary>
    public static int DistinctThrustLocalOffsets(IReadOnlyList<MdlFrame>? frames, float radius,
        float dedupeFraction, Span<Vector3> destination)
    {
        if (frames is null || destination.Length == 0) return 0;
        float limit = MathF.Max(radius, 0f) * dedupeFraction;
        int count = 0;
        for (int i = 0; i < frames.Count && count < destination.Length; i++)
        {
            MdlFrame frame = frames[i];
            if (!IsThrust(frame)) continue;
            var candidate = new Vector3(frame.Position[0], frame.Position[1], frame.Position[2]);
            bool duplicate = false;
            for (int j = 0; j < count; j++)
            {
                Vector3 delta = candidate - destination[j];
                if (delta.Length() < limit) { duplicate = true; break; }
            }
            if (duplicate) continue;
            destination[count++] = candidate;
        }
        return count;
    }
}
