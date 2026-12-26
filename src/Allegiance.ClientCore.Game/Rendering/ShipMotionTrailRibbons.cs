using System;
using System.Collections.Generic;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>A single per-ship ribbon strip as the pool enumerates it for
/// rendering — the port's view of native <c>TrailGeo</c>'s rolling vertex
/// history (efgeo.cpp:492-639). <see cref="Centres"/>/<see cref="Rights"/>
/// are the <c>(Sections+1)</c> strip anchors oldest-last: index 0 is the
/// current head (at the ship), index <see cref="Sections"/> the tail. Each
/// section is drawn as a quad between consecutive anchors; its <b>half</b>-width
/// is <c>Rights[k]</c> on each side (left = <c>Centres[k]-Rights[k]</c>,
/// right = <c>Centres[k]+Rights[k]</c>), mirroring native's per-section
/// left/right vertex pair. <see cref="R"/>/<see cref="G"/>/<see cref="B"/> is
/// the ship's real side colour (full intensity; the renderer applies the
/// native's half-intensity and the per-section brightness taper).</summary>
public readonly record struct ShipTrailStrip(
    short ShipId,
    Vector3[] Centres,
    Vector3[] Rights,
    int Sections,
    float R, float G, float B,
    float DTime);

/// <summary>
/// The pure, MonoGame-free per-ship <b>ribbon</b> trail pool for P363 — a
/// faithful port of native <c>TrailGeo</c> (<c>effect/efgeo.cpp:492-661</c>,
/// created by <c>CreateTrailGeo</c>, efgeo.cpp:630-638, which the ship site
/// builds in <c>SetTrailColor</c>, thinggeo.cpp:921-954). Unlike the two
/// particle-puff systems this port already has (P297 damage-vent smoke,
/// P358 engine exhaust), this is genuine continuous <b>strip geometry</b>:
/// a rolling history of recent anchor positions, laid down every
/// <c>TimeDelta</c> (0.5 s), that stretches behind the ship along its path
/// and fades to the tail.
/// </summary>
/// <remarks>
/// <para><b>Native ribbon algorithm (efgeo.cpp:492-661).</b> The ribbon is a
/// strip of up to <c>maxSections = 16</c> quads built from <c>(maxSections+1)·2</c>
/// vertices (each section is a left/right endpoint pair). Every
/// <c>timeDelta = 0.5 s</c> (<c>Evaluate</c>, efgeo.cpp:609-636) the whole
/// history shifts one section back (newest head → older slot) and a new head
/// is placed at the current anchor. The head is always the current anchor
/// <c>± m_vecRightLast</c>; the right vector is refreshed from the ship's
/// orientation only while it is <b>moving</b> (<c>SetPosition</c> sets
/// <c>m_pbooleanMoving = (m_vecPosition != vec)</c> and
/// <c>SetOrientation</c> sets the right to <c>orient.GetRight() · m_radius ·
/// 0.25</c>, thinggeo.cpp:1149-1183) — so a stopped ship keeps its last width
/// while its old sections continue to age out. Colour tapers along the strip:
/// <c>UpdateColors</c> (efgeo.cpp:570-592) makes each section
/// <c>bright = 1 − dtime − k/maxSections</c> (head bright → tail transparent),
/// where <c>dtime = (time − m_timeLast)/(timeDelta·maxSections)</c> — so when
/// the ship stops, the new sections pile at the stationary anchor while the
/// older laid-down ones keep fading, collapsing the trail back into the ship
/// instead of extending (native fades ~8 s = 16·0.5 s).</para>
/// <para><b>Anchor (P1154 — the port substitution is gone).</b> The ribbon head is
/// native's <c>m_vecTrailOffset</c>: the model-local position of the FIRST frame named
/// exactly <c>"trail"</c> (<c>SetTrailColor</c>, thinggeo.cpp:929-950; case-sensitive
/// <c>m_strName == "trail"</c>, :934), transformed like every other authored frame —
/// RY(π) flip, native uniform scale, ship orientation (<see cref="NativeFrameAnchors.WorldOffset"/>,
/// the one port of thinggeo.cpp:1064-1076, shared with the P566 nozzle anchor). The old
/// centre anchor existed only because Meshy hulls' frames did not match the native
/// <c>.mdl</c>; native <c>.mdl</c> hulls render now, so the authored frame is used.
/// <b>No "trail" frame</b>: native never creates the <c>TrailGeo</c> at all
/// (thinggeo.cpp:929-950 create it only inside the match, :1601 gates the draw on
/// <c>m_pgeoTrail != nullptr</c>), so such a hull draws <b>no ribbon</b> and its pool
/// entry is dropped. The one remaining port-only case is a hull with <b>no native model
/// resident</b> (a Meshy/placeholder stand-in, no <c>FrameData</c> at all): native has no
/// analogue, so it keeps the documented centre anchor (<see cref="SetShip"/> with
/// <c>frames: null</c>) rather than losing its trail.</para>
/// <para><b>trail.perEngine (P1154 — modern visual, flag OFF).</b> With
/// <see cref="VisualFlags.TrailPerEngineKey"/> on and a native model, the pool draws one
/// ribbon per distinct engine instead of the single native ribbon: one per frame whose
/// name contains <c>"thrust"</c> — the frames native's own <c>RenderGlow</c> puts a nozzle
/// decal at (thinggeo.cpp:1426-1443) — after collapsing frames closer than
/// <see cref="EngineDedupeFraction"/> of the hull radius (one welded engine). Each ribbon
/// keeps native colour, taper, 0.5 s timing and the moving-only width refresh, and its
/// half-width is <c>min(0.25·R/n, 0.45·d_min)</c> where <c>d_min</c> is the smallest
/// lateral (perpendicular to the ship's forward axis) separation between two thrust frames
/// — so the set is never wider than the native ribbon and neighbouring ribbons never
/// overlap. Fewer than 2 or more than <see cref="MaxRibbonsPerShip"/> distinct thrust
/// frames fall back to the single native ribbon (a cost cap: capitals are bounded).</para>
/// <para><b>Other port substitutions (all documented).</b> (1) <c>UpdateColors</c>'s global
/// <c>dtime</c> term is reproduced via the pool clock (<see cref="Advance"/>), so the head
/// dims slightly just before the next section break exactly as native does. (2) Native's
/// traffic light is driven by the real per-ship <c>m_vecPosition != vec</c>; here motion is
/// inferred the same way from the anchor differing from the previous frame's head (with
/// per-engine ribbons each anchor moves with the ship, so the rule is unchanged).</para>
/// </remarks>
public sealed class ShipMotionTrailRibbons
{
    /// <summary>Native <c>maxSections = 16</c> (efgeo.cpp:489).</summary>
    public const int MaxSections = 16;

    /// <summary>Native <c>timeDelta = 0.5 f</c> — seconds between section
    /// advances (efgeo.cpp:490).</summary>
    public const float TimeDelta = 0.5f;

    /// <summary>1/16 — the per-section brightness decrement native applies in
    /// <c>UpdateColors</c> (efgeo.cpp:574-589).</summary>
    public const float PerSectionBrightnessStep = 1f / MaxSections;

    /// <summary>The ribbon's half-width per side as a fraction of the hull radius:
    /// native <c>SetOrientation</c> stores <c>GetRight() · m_radius · 0.25</c>
    /// (effect/thinggeo.cpp:1149-1183). <see cref="NativeScene.TrailWidthFraction"/> is this
    /// same constant (one source of truth).</summary>
    public const float TrailWidthFraction = 0.25f;

    /// <summary>P1154 — the most per-engine ribbons a ship may draw; a hull with more
    /// distinct thrust frames than this keeps the single native ribbon (cost cap).</summary>
    public const int MaxRibbonsPerShip = 4;

    /// <summary>P1154 — two <c>"thrust"</c> frames closer than this fraction of the hull
    /// radius are one physical engine (dedupe).</summary>
    public const float EngineDedupeFraction = 0.01f;

    /// <summary>P1154 — a per-engine ribbon's half-width is also capped at this fraction of
    /// the smallest lateral engine separation, so neighbouring ribbons never overlap.</summary>
    public const float EngineGapFraction = 0.45f;

    /// <summary>P1154 — how many distinct thrust frames the engine scan may report. The scan
    /// buffer is sized well past <see cref="MaxRibbonsPerShip"/> so a hull with 5+ engines is
    /// counted (and then falls back), not silently truncated to four.</summary>
    public const int MaxEngineScan = 16;

    /// <summary>
    /// Native <c>UpdateColors</c> brightness for a section <paramref name="k"/>
    /// (0 = head): <c>bright = 1 − dtime − k/maxSections</c>, clamped ≥ 0
    /// (efgeo.cpp:572-589). <paramref name="dTime"/> is native's
    /// <c>(time − m_timeLast)/(timeDelta·maxSections)</c>. Exposed so the
    /// head-bright → tail-transparent taper is unit-testable; the renderer
    /// (<see cref="ShipMotionTrailRenderer"/>) uses it verbatim.</summary>
    public static float BrightnessFor(float dTime, int k)
    {
        float b = 1f - dTime - k * PerSectionBrightnessStep;
        return b < 0f ? 0f : b;
    }

    /// <summary>TS1 (<c>trail.softEnd</c>) — the brightness of anchor <paramref name="k"/> of a ribbon that has
    /// <paramref name="sections"/> sections: native's head, and from there a straight fall to zero at the ribbon's real end.
    /// An anchor's age in sections is <c>k − 1 + phase</c>, so nothing jumps when a section is added, and from 16 sections on
    /// this is <see cref="BrightnessFor"/> itself.</summary>
    public static float SoftBrightnessFor(float dTime, int k, int sections)
    {
        float native = BrightnessFor(dTime, k);
        if (k == 0 || sections >= MaxSections) return native;
        float phase = Math.Clamp(dTime * MaxSections, 0f, 1f);
        float end = sections - 1 + phase, age = k - 1 + phase;
        if (k >= sections || end <= 0f) return 0f;
        return Math.Min(native, (1f - PerSectionBrightnessStep) * (1f - age / end));
    }

    /// <summary>TS1 — closer to the camera than this many half-widths a trail is not drawn at all.</summary>
    public const float NearGoneHalfWidths = 2f;

    /// <summary>TS1 — from this many half-widths on a trail has its full light.</summary>
    public const float NearFullHalfWidths = 8f;

    /// <summary>TS1 — how much of its light a trail keeps at this distance from the camera (0..1, smooth).</summary>
    public static float NearFade(float distance, float halfWidth)
    {
        if (!(halfWidth > 0f)) return 1f;
        float t = Math.Clamp((distance / halfWidth - NearGoneHalfWidths) / (NearFullHalfWidths - NearGoneHalfWidths), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>TS1 — the most pieces one section is cut into where it passes the camera.</summary>
    public const int MaxNearPieces = 24;

    /// <summary>TS1 — how many pieces a section needs so that <see cref="NearFade"/> can act inside it: 1 unless it comes
    /// near the camera. The two ends are given as seen from the camera.</summary>
    public static int NearPieces(Vector3 from, Vector3 to, float halfWidth)
    {
        var along = to - from;
        float length = along.Length();
        if (!(length > 0f) || !(halfWidth > 0f)) return 1;
        float t = Math.Clamp(-(from.X * along.X + from.Y * along.Y + from.Z * along.Z) / (length * length), 0f, 1f);
        if ((from + along * t).Length() >= NearFullHalfWidths * halfWidth) return 1;
        // Written so that a very long section cannot overflow the integer.
        return (int)Math.Clamp(MathF.Ceiling(length / (1.5f * halfWidth)), 1f, MaxNearPieces);
    }

    private sealed class Ribbon
    {
        public readonly Vector3[] Centres = new Vector3[MaxSections + 1];
        public readonly Vector3[] Rights = new Vector3[MaxSections + 1];
        public float R = 0.5f, G = 0.5f, B = 0.5f;
        public int Section;
        public float LastAdvance;
        public bool HasPosition;
        public Vector3 LastRight;

        /// <summary>Forget the history of an engine ribbon that is no longer drawn (a live
        /// flag toggle), so re-enabling it never replays stale sections.</summary>
        public void Clear()
        {
            Section = 0;
            HasPosition = false;
            LastRight = default;
        }
    }

    /// <summary>One ship's ribbons (native has exactly one; P1154 may hold up to
    /// <see cref="MaxRibbonsPerShip"/>). The four ribbon histories are allocated once, when
    /// the ship first appears — never per frame.</summary>
    private sealed class ShipRibbons
    {
        public readonly Ribbon[] Ribbons = new Ribbon[MaxRibbonsPerShip];
        public int Count = 1;

        public ShipRibbons()
        {
            for (int i = 0; i < Ribbons.Length; i++) Ribbons[i] = new Ribbon();
        }
    }

    private readonly Dictionary<short, ShipRibbons> _byShip = new();
    private readonly HashSet<short> _touched = new();
    private float _elapsed;

    /// <summary>The pool's monotonic clock in seconds (advanced by <see cref="Advance"/>);
    /// the anchor of the native ribbon's per-frame timing.</summary>
    public float Elapsed => _elapsed;

    /// <summary>Number of ships currently holding at least one ribbon.</summary>
    public int RibbonCount => _byShip.Count;

    /// <summary>Number of individual ribbons the pool currently holds (a native-flag ship
    /// contributes one; a trail.perEngine ship contributes one per distinct engine).</summary>
    public int StripCount
    {
        get
        {
            int count = 0;
            foreach (var ship in _byShip.Values) count += ship.Count;
            return count;
        }
    }

    /// <summary>Advance the pool clock by <paramref name="dtSec"/> seconds — the
    /// per-frame counterpart of native's mission <c>Time</c> flowing into
    /// <c>Evaluate</c>.</summary>
    public void Advance(float dtSec) => _elapsed += dtSec;

    /// <summary>
    /// Feed one ship's single ribbon directly: anchor, right (orientation right × radius ×
    /// 0.25 — the ribbon's half-width per side) and real side colour. Reproduces native
    /// <c>ThingSite::SetPosition</c> / <c>SetOrientation</c> / <c>SetTrailColor</c>: motion
    /// is detected from the anchor differing from the previous head, and the ribbon right is
    /// refreshed only while moving. Marks the ship touched for <see cref="PruneUntouched"/>.
    /// </summary>
    public void SetAnchor(short shipId, Vector3 anchor, Vector3 right, float r, float g, float b)
    {
        var ship = GetOrAdd(shipId);
        if (ship.Count != 1) ResetInactive(ship, 1);
        Feed(ship.Ribbons[0], anchor, right, r, g, b);
        _touched.Add(shipId);
    }

    /// <summary>
    /// P1154 — feed one visible ship's trail from its <b>native model frames</b>: the
    /// <c>"trail"</c> hardpoint (native's single ribbon anchor) or, with
    /// <paramref name="perEngine"/>, one ribbon per distinct <c>"thrust"</c> frame with the
    /// capped per-ribbon half-width. <paramref name="frames"/> null means the hull draws a
    /// stand-in (no native model resident): the documented port-only centre anchor is kept.
    /// A model with frames but <b>no</b> <c>"trail"</c> frame drops the ribbon entirely — the
    /// native behaviour (no <c>TrailGeo</c> is built, thinggeo.cpp:938-950,1601).
    /// </summary>
    public void SetShip(short shipId, Vector3 position, Orientation orientation, float radius,
        IReadOnlyList<MdlFrame>? frames, float nativeScale, bool perEngine, float r, float g, float b)
    {
        Span<Vector3> heads = stackalloc Vector3[MaxRibbonsPerShip];
        int count = ResolveRibbonHeads(position, orientation, radius, frames, nativeScale, perEngine,
            heads, out Vector3 right);
        if (count == 0)
        {
            // Native builds no TrailGeo for a model without a "trail" frame → nothing drawn.
            _byShip.Remove(shipId);
            return;
        }
        FeedAll(shipId, heads[..count], right, r, g, b);
    }

    /// <summary>
    /// P1154 — the world-space head anchor of each ribbon this ship draws, plus the shared
    /// right vector (native <c>GetRight()·halfWidth</c>), exactly as
    /// <see cref="SetShip"/> places them: <c>0</c> when the native model has no
    /// <c>"trail"</c> frame (native draws no ribbon), <c>1</c> at the authored
    /// <c>"trail"</c> frame — or the ship centre for a stand-in with no frames — and
    /// <c>2..<see cref="MaxRibbonsPerShip"/></c> at the distinct <c>"thrust"</c> frames when
    /// <paramref name="perEngine"/> is on. Exposed so a still/proof view can place the same
    /// ribbons without the 0.5 s cadence, and so tests can assert the native anchors.
    /// </summary>
    public static int ResolveRibbonHeads(Vector3 position, Orientation orientation, float radius,
        IReadOnlyList<MdlFrame>? frames, float nativeScale, bool perEngine, Span<Vector3> heads,
        out Vector3 right)
    {
        Vector3? trail = NativeFrameAnchors.TrailLocalOffset(frames);
        if (frames is not null && trail is null)
        {
            right = default;
            return 0;   // native: no "trail" frame → no TrailGeo → no ribbon
        }

        if (perEngine && frames is not null)
        {
            Span<Vector3> local = stackalloc Vector3[MaxEngineScan];
            int engines = NativeFrameAnchors.DistinctThrustLocalOffsets(
                frames, radius, EngineDedupeFraction, local);
            if (engines >= 2 && engines <= MaxRibbonsPerShip && engines <= heads.Length)
            {
                for (int i = 0; i < engines; i++)
                    heads[i] = position + NativeFrameAnchors.WorldOffset(local[i], nativeScale, orientation);
                float half = PerEngineHalfWidth(heads, orientation, radius, engines);
                right = orientation.GetRight() * half;
                return engines;
            }
        }

        // Single native ribbon: the authored "trail" frame, or the centre for a stand-in.
        heads[0] = trail is { } authored
            ? position + NativeFrameAnchors.WorldOffset(authored, nativeScale, orientation)
            : position;
        right = orientation.GetRight() * (radius * TrailWidthFraction);
        return 1;
    }

    /// <summary>P1154 — how many ribbons <see cref="SetShip"/> draws for these inputs
    /// (0 = the model has no "trail" frame and native draws nothing, 1 = the native single
    /// ribbon, 2..<see cref="MaxRibbonsPerShip"/> = one per distinct engine).</summary>
    public static int RibbonCountFor(IReadOnlyList<MdlFrame>? frames, float radius, bool perEngine)
    {
        Span<Vector3> heads = stackalloc Vector3[MaxRibbonsPerShip];
        return ResolveRibbonHeads(default, IdentityOrientation, radius, frames, 1f, perEngine, heads, out _);
    }

    /// <summary>The identity attitude reused by the count-only query (one instance: a
    /// per-call <see cref="Orientation.Identity"/> would allocate on every probe).</summary>
    private static readonly Orientation IdentityOrientation = Orientation.Identity;

    /// <summary>P1154 — the per-ribbon half-width <c>min(0.25·R/n, 0.45·d_min)</c>: never
    /// wider than the native single ribbon's <c>0.25·R</c> in total, and at most 45 % of the
    /// closest lateral engine gap so neighbours cannot overlap. <paramref name="world"/> are
    /// the transformed engine anchors; the gap is measured perpendicular to the ship's
    /// forward axis.</summary>
    public static float PerEngineHalfWidth(ReadOnlySpan<Vector3> world, Orientation orientation, float radius, int engines)
    {
        if (engines < 2) return radius * TrailWidthFraction;
        Vector3 forward = orientation.GetForward();
        float closest = float.MaxValue;
        for (int i = 0; i < engines; i++)
        {
            for (int j = i + 1; j < engines; j++)
            {
                Vector3 delta = world[j] - world[i];
                float along = delta.X * forward.X + delta.Y * forward.Y + delta.Z * forward.Z;
                var lateral = new Vector3(delta.X - along * forward.X, delta.Y - along * forward.Y, delta.Z - along * forward.Z);
                float distance = lateral.Length();
                if (distance < closest) closest = distance;
            }
        }
        if (closest == float.MaxValue) closest = 0f;   // all engines coincide → no width
        float cap = radius * TrailWidthFraction / engines;
        float neighbour = closest * EngineGapFraction;
        return cap < neighbour ? cap : neighbour;
    }

    /// <summary>
    /// P1154 — lay one ribbon's <b>whole history</b> at once: <paramref name="centresYoungestFirst"/>
    /// slot 0 is the current head, slots 1.. are the older anchors toward the tail. This is the
    /// hull inspector's still proof only: its demo hull never moves, so a live trail would
    /// collapse at the nozzle — production paths feed <see cref="SetShip"/> each frame and let
    /// native's 0.5 s cadence build the history. Marks the ship touched like a normal feed.
    /// </summary>
    public void SeedRibbon(short shipId, int ribbon, ReadOnlySpan<Vector3> centresYoungestFirst,
        Vector3 right, float r, float g, float b)
    {
        if (ribbon < 0 || ribbon >= MaxRibbonsPerShip) return;
        var ship = GetOrAdd(shipId);
        int count = Math.Min(centresYoungestFirst.Length, MaxSections + 1);
        if (ribbon == 0) ResetInactive(ship, 1);
        var rib = ship.Ribbons[ribbon];
        for (int k = 0; k < count; k++)
        {
            rib.Centres[k] = centresYoungestFirst[k];
            rib.Rights[k] = right;
        }
        rib.Section = count == 0 ? 0 : count - 1;
        rib.HasPosition = count > 0;
        rib.LastAdvance = _elapsed;
        rib.LastRight = right;
        rib.R = r; rib.G = g; rib.B = b;
        ship.Count = Math.Max(ship.Count, ribbon + 1);
        _touched.Add(shipId);
    }

    private ShipRibbons GetOrAdd(short shipId)
    {
        if (_byShip.TryGetValue(shipId, out var ship)) return ship;
        ship = new ShipRibbons();
        _byShip[shipId] = ship;
        return ship;
    }

    private void FeedAll(short shipId, ReadOnlySpan<Vector3> anchors, Vector3 right, float r, float g, float b)
    {
        var ship = GetOrAdd(shipId);
        int count = anchors.Length;
        if (count == 0) { _byShip.Remove(shipId); return; }
        if (ship.Count != count) ResetInactive(ship, count);
        for (int i = 0; i < count; i++) Feed(ship.Ribbons[i], anchors[i], right, r, g, b);
        ship.Count = count;
        _touched.Add(shipId);
    }

    /// <summary>Clear the history of ribbons that are no longer drawn (flag toggled from n to
    /// fewer engines, or back to the single native ribbon).</summary>
    private static void ResetInactive(ShipRibbons ship, int count)
    {
        for (int i = count; i < ship.Ribbons.Length; i++) ship.Ribbons[i].Clear();
    }

    /// <summary>One frame of native <c>TrailGeo</c> input for one ribbon.</summary>
    private void Feed(Ribbon rib, Vector3 anchor, Vector3 right, float r, float g, float b)
    {
        rib.R = r; rib.G = g; rib.B = b;
        bool moving = !rib.HasPosition || anchor != rib.Centres[0];

        if (!rib.HasPosition)
        {
            rib.HasPosition = true;
            rib.LastAdvance = _elapsed;
        }
        else if (_elapsed - rib.LastAdvance > TimeDelta)
        {
            rib.LastAdvance = _elapsed;
            if (rib.Section < MaxSections) rib.Section++;
            // Shift the whole history one slot toward the tail (native's
            // `for(index = m_section*2+1; index > 1; index--) vertices[index] = vertices[index-2]`,
            // efgeo.cpp:621-626) — new head occupies slot 0, old head slot 1, ... .
            for (int i = rib.Section; i > 0; i--)
            {
                rib.Centres[i] = rib.Centres[i - 1];
                rib.Rights[i] = rib.Rights[i - 1];
            }
        }

        if (moving) rib.LastRight = right;
        rib.Centres[0] = anchor;
        rib.Rights[0] = rib.LastRight;
    }

    /// <summary>
    /// Drop ribbons for ships that were not fed this frame (dead / left the
    /// visible set), then reset the touched tracking for the next frame. Call
    /// once after the frame's anchor gather — native tears a destroyed ship's
    /// ThingSite down, so its trail vanishes at once too.
    /// </summary>
    public void PruneUntouched()
    {
        if (_touched.Count == _byShip.Count)
        {
            _touched.Clear();
            return;
        }
        foreach (var id in _byShip.Keys.ToList())
        {
            if (!_touched.Contains(id))
                _byShip.Remove(id);
        }
        _touched.Clear();
    }

    /// <summary>
    /// Enumerate every live ribbon strip — one per drawn ribbon (a single ribbon per ship on
    /// the native path, one per engine with <c>trail.perEngine</c>; all share the ship's id).
    /// Skips ribbons that have never advanced a section (<c>Sections == 0</c> — a single head
    /// point, nothing to draw; native's <c>RenderCallback</c> guards <c>m_section != 0</c>,
    /// efgeo.cpp:654). <see cref="ShipTrailStrip.DTime"/> is native's
    /// <c>(time − m_timeLast)/(timeDelta·maxSections)</c> (efgeo.cpp:572) for the renderer's
    /// brightness ramp.
    /// </summary>
    public IEnumerable<ShipTrailStrip> Enumerate()
    {
        foreach (var (id, ship) in _byShip)
        {
            for (int i = 0; i < ship.Count; i++)
            {
                var rib = ship.Ribbons[i];
                if (!rib.HasPosition || rib.Section == 0) continue;
                float dtime = (_elapsed - rib.LastAdvance) / (TimeDelta * MaxSections);
                yield return new ShipTrailStrip(id, rib.Centres, rib.Rights, rib.Section,
                    rib.R, rib.G, rib.B, dtime);
            }
        }
    }

    /// <summary>Drop every ribbon and reset the clock (tests / disconnect).</summary>
    public void Reset()
    {
        _byShip.Clear();
        _touched.Clear();
        _elapsed = 0f;
    }
}
