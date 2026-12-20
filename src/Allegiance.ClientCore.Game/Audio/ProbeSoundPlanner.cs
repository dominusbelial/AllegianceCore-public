using Allegiance.Core.Collision;

namespace Allegiance.ClientCore.MonoGame.Audio;

/// <summary>Action a <see cref="ProbeSoundPlanner"/> wants taken on one probe's
/// sound this frame.</summary>
public enum ProbeSoundAction
{
    /// <summary>A probe was just observed deployed by the LOCAL ship → play the
    /// deploy one-shot (native <c>if (pShip == m_ship) PlaySoundEffect(deployProbeSound,
    /// pShip)</c>, <c>clintlib.cpp:3245-3257</c>).</summary>
    Deploy,

    /// <summary>An own-side probe came into range → begin its continuous scanning
    /// ambient loop.</summary>
    AmbientStart,

    /// <summary>An own-side probe is still in range → refresh its ambient volume
    /// to the current listener distance.</summary>
    AmbientUpdate,

    /// <summary>An own-side probe's ambient loop should stop (it left audible
    /// range, left the local sector, was destroyed/expired, or lost its voice to
    /// a nearer probe under the P1155 ambient-voice budget).</summary>
    AmbientStop,
}

/// <summary>A per-frame snapshot of one live probe fed to
/// <see cref="ProbeSoundPlanner.Plan"/>: identity, its (fixed) world position,
/// its distance to the local listener, whether it belongs to the player's OWN
/// side (gates the ambient loop), and whether it was the LOCAL ship's own deploy
/// (gates the deploy one-shot).</summary>
/// <param name="ProbeId">The probe's ObjectID (short, the planner's key).</param>
/// <param name="Position">The probe's fixed world position.</param>
/// <param name="DistanceToListener">Distance in world units to the local ship.</param>
/// <param name="IsOwnSide">Whether the probe is owned by the player's own side
/// (<c>ProbeEntity.SideId == ClientWorld.MySideId</c>) — only own-side probes get
/// the scanning ambient loop.</param>
/// <param name="IsOwnDeploy">Whether this probe was deployed by the LOCAL ship
/// (<c>ProbeEntity.LauncherShipId == MyShipId</c>) — only that deploys the one-shot
/// (native's <c>pShip == m_ship</c> gate).</param>
public readonly record struct ProbeSoundSample(
    short ProbeId,
    Vector3 Position,
    float DistanceToListener,
    bool IsOwnSide,
    bool IsOwnDeploy);

/// <summary>A per-frame directive for one probe's sound, emitted by
/// <see cref="ProbeSoundPlanner.Plan"/>.</summary>
/// <param name="ProbeId">The probe the directive concerns.</param>
/// <param name="Action"><see cref="ProbeSoundAction"/>.</param>
/// <param name="Volume">Desired volume (0..1) for AmbientStart/Update; 0 for
/// Deploy/AmbientStop.</param>
/// <param name="Position">The probe's position at the time of the directive
/// (meaningful for Deploy).</param>
public readonly record struct ProbeSoundCommand(
    short ProbeId,
    ProbeSoundAction Action,
    float Volume,
    Vector3 Position);

/// <summary>
/// P260 — pure, MonoGame-free transition tracker for the two probe sound cues.
/// Fed each frame the full live set of in-sector probes (with positions,
/// listener distances, own-side and own-deploy attribution), it decides: which
/// probe is a <i>new</i> local deploy (→ the deploy one-shot), which own-side
/// probes have a scanning ambient to start/continue/stop, and which
/// <i>disappeared</i> (destroyed or expired → stop the ambient). Mirroring
/// <see cref="MissileSoundPlanner"/>'s shape (minus the missile explosion cue —
/// a destroyed probe has no detonation sound, it just stops scanning), this class
/// owns only the <i>decision</i>; the actual audio calls live in
/// <see cref="SoundManager"/>. Being pure, the deploy→spawn /
/// ambient-active-while-own-side / disappear→stop contracts are directly
/// unit-testable — the P260 brief's explicit verification target.
/// </summary>
/// <remarks>
/// <para><b>Keying.</b> Like a missile, a probe carries a real <c>ProbeId</c> on
/// the wire (P224), so the planner keys by that short id.</para>
/// <para><b>Feeding ALL in-sector probes, not just in-range.</b> To distinguish
/// "the probe went out of earshot / the player left the sector" (→ just stop its
/// ambient) from "the probe was destroyed/expired" (→ also stop, no further cue),
/// the caller must feed the <i>complete</i> live probe set in the listener's
/// sector, not a distance-filtered subset: only a probe absent from the full set
/// has genuinely gone. The planner applies the audible-radius gate itself, so an
/// out-of-range own-side probe merely fades its ambient and an out-of-range
/// deploy is not heard.</para>
/// <para><b>Ambient is own-side only.</b> The ambient scanning loop plays while a
/// deployed probe <i>owned by the player's own side</i> is active in the current
/// sector (the brief's scope). An enemy probe's loop is not started here, though
/// it still occupies a planner key so it can be watched and cleaned up.</para>
/// <para><b>P1155 — ambient voice budget.</b> Native gives every in-sector probe
/// an <c>AmbientSoundSite</c> (<c>WinTrek/trekigc.cpp:1443-1446</c>) and then lets
/// the 3D engine decide which of those virtual buffers actually own a hardware
/// voice: each update ranks every active sound by dynamic priority (<c>gain(dB) +
/// static priority + 0.1 dB while playing + young-sound boost</c>,
/// <c>soundengine/ds3dvirtualbuffer.cpp:384-389</c>) and starts only the
/// <c>m_nNumBuffersDesired</c> most important audible ones, stopping the rest
/// (<c>soundengine/ds3dengine.cpp:404-424</c>). At the default mid quality that
/// budget is 16 desired / 24 max <i>for the whole mix</i>
/// (<c>soundengine/ds3dengine.cpp:517-530</c>) — hundreds of probe hums can never
/// all sound. The port therefore keeps at most <see cref="MaxAmbientVoices"/>
/// probe ambients, <b>the nearest ones</b> (distance gain in dB is part of native's
/// priority), with native's 0.1 dB playing boost so a sounding probe is not
/// displaced by an equal-distance rival every frame. <see cref="MaxAmbientVoices"/>
/// is a quarter of that 16-voice mid-quality budget, leaving the rest for weapons,
/// engines, explosions and the warp/station world ambients; the planner's
/// <see cref="SoundCategory.WorldAmbient"/> share in <see cref="SoundCategories.GroupCap"/>
/// is 8, shared with warp and station loops, so a probe flood could otherwise
/// crowd those out too.</para>
/// </remarks>
public sealed class ProbeSoundPlanner
{
    /// <summary>P1155 — the most probe ambient loops that may sound at once.
    /// Derived from native's engine budget rather than probe-specific code:
    /// the mid-quality DS3D engine keeps <c>m_nNumBuffersDesired = 16</c>
    /// simultaneous voices (24 max, <c>soundengine/ds3dengine.cpp:517-530</c>)
    /// ranked by dynamic priority including distance gain
    /// (<c>ds3dvirtualbuffer.cpp:384-389</c>, <c>ds3dengine.cpp:404-424</c>), and
    /// native creates one <c>AmbientSoundSite</c> per probe
    /// (<c>trekigc.cpp:1443-1446</c>). A quarter of that budget is the probe
    /// family's share: the nearest four hums keep the scanning cue the native
    /// engine would admit, while twelve voices stay available for weapons, own-ship
    /// beds, explosions and the warp/station ambients that share the pool.</summary>
    public const int MaxAmbientVoices = 4;

    /// <summary>Native's continuity boost for a voice that already owns an
    /// audible buffer — "+0.1 dB priority boost for physically playing sounds"
    /// (<c>soundengine/ds3dvirtualbuffer.cpp:384-389</c>) — kept in dB so the
    /// ranking holds a slot until a rival is more than 0.1 dB louder, exactly as
    /// native's priority heap does (<c>ds3dengine.cpp:404-420</c>).</summary>
    private const float PlayingPriorityDb = 0.1f;

    /// <summary>Native's audibility floor <c>c_fMinAudible = -60</c> dB
    /// (<c>soundengine/ds3dbuffer.h:12</c>) — the floor of the distance gain used
    /// for ranking.</summary>
    private const float MinAudibleDb = -60f;

    private readonly HashSet<short> _known = new();
    private readonly HashSet<short> _ambientActive = new();
    private readonly Dictionary<short, ProbeSoundSample> _last = new();
    // Per-frame scratch, reused: the observed-id set and the disappeared-id list
    // (allocated once, cleared each call — no per-frame allocation in the planner).
    private readonly HashSet<short> _seen = new();
    private readonly List<short> _gone = new();
    // Fixed-size nearest-N ranking (no per-frame allocation): ids and their
    // dynamic priority, kept in descending priority order.
    private readonly short[] _selIds = new short[MaxAmbientVoices];
    private readonly float[] _selPriority = new float[MaxAmbientVoices];
    private readonly short[] _stopScratch = new short[MaxAmbientVoices];

    /// <summary>Probe ids currently playing a scanning ambient. Read-mostly for
    /// diagnostics.</summary>
    public IReadOnlyCollection<short> ActiveAmbients => _ambientActive;

    /// <summary>Probe ids ever seen by the planner (those currently live plus
    /// those awaiting a disappearance pass).</summary>
    public IReadOnlyCollection<short> Known => _known;

    /// <summary>
    /// Compute the per-frame sound directives for the given live, in-sector
    /// probe list (one entry per probe in the listener's sector, paired with its
    /// listener distance and attribution). Returns a fresh command list each call;
    /// the caller replays it against the audio backend. Empty input stops every
    /// tracked ambient. <paramref name="audibleRadiusOverride"/> (P893) widens
    /// the ambient start/stop gate while 3D is on: native admits every in-sector
    /// sound and lets the positional engine + voice budget decide (the −60 dB
    /// range for the probe's ThreeDSound(200) template is 200,000 units), so the
    /// 3D path passes that range instead of the hand-tuned curve radius. Either
    /// way at most <see cref="MaxAmbientVoices"/> own-side ambients sound — the
    /// nearest ones (P1155).
    /// </summary>
    public List<ProbeSoundCommand> Plan(IReadOnlyCollection<ProbeSoundSample> live,
        float? audibleRadiusOverride = null)
    {
        float range = audibleRadiusOverride ?? ProbeAmbientSoundCurve.AudibleRadius;
        var commands = new List<ProbeSoundCommand>(live.Count + 2);
        _seen.Clear();
        int chosen = 0;

        // Pass 1 — observe every probe, emit the local deploy one-shot, and rank
        // the audible own-side ambients into the nearest-N selection.
        foreach (var s in live)
        {
            _seen.Add(s.ProbeId);
            if (_known.Add(s.ProbeId) && s.IsOwnDeploy)
            {
                // Newly observed probe deployed by the LOCAL ship → deploy cue
                // (native plays deployProbeSound only for pShip == m_ship,
                // clintlib.cpp:3245-3257). One-shot: never budgeted.
                commands.Add(new ProbeSoundCommand(
                    s.ProbeId, ProbeSoundAction.Deploy, Volume: 0f, s.Position));
            }
            _last[s.ProbeId] = s;

            if (!s.IsOwnSide || s.DistanceToListener > range) continue;
            float priority = AmbientPriority(s.DistanceToListener, range,
                _ambientActive.Contains(s.ProbeId));
            if (chosen == MaxAmbientVoices && !RanksAbove(priority, s.ProbeId, chosen - 1)) continue;
            InsertCandidate(priority, s.ProbeId, ref chosen);
        }

        // Pass 2 — direct the selected probes: start a silent one, refresh the
        // volume of one already sounding (its distance may have changed).
        for (int i = 0; i < chosen; i++)
        {
            short id = _selIds[i];
            var sample = _last[id];
            bool start = _ambientActive.Add(id);
            commands.Add(new ProbeSoundCommand(id,
                start ? ProbeSoundAction.AmbientStart : ProbeSoundAction.AmbientUpdate,
                ProbeAmbientSoundCurve.VolumeForDistance(sample.DistanceToListener),
                sample.Position));
        }

        // Pass 3 — stop every sounding probe that lost its voice: it left
        // audible range / left the sector, or a nearer probe took the slot
        // (native stops the buffers outside the desired set, ds3dengine.cpp:436-445).
        int stops = 0;
        foreach (short id in _ambientActive)
        {
            if (IsSelected(id, chosen)) continue;
            if (stops < _stopScratch.Length) _stopScratch[stops++] = id;
        }
        for (int i = 0; i < stops; i++)
        {
            short id = _stopScratch[i];
            _ambientActive.Remove(id);
            Vector3 position = _last.TryGetValue(id, out var gone) ? gone.Position : default;
            commands.Add(new ProbeSoundCommand(id, ProbeSoundAction.AmbientStop, Volume: 0f, position));
        }

        // Probes that disappeared since the last pass (destroyed / expired /
        // left the local sector): stop their ambient (if any). No explosion cue —
        // a probe just stops scanning.
        _gone.Clear();
        foreach (short id in _known)
            if (!_seen.Contains(id)) _gone.Add(id);
        foreach (short id in _gone)
        {
            _known.Remove(id);
            _last.Remove(id);
            if (_ambientActive.Remove(id))
            {
                commands.Add(new ProbeSoundCommand(
                    id, ProbeSoundAction.AmbientStop, Volume: 0f, default));
            }
        }

        return commands;
    }

    /// <summary>The native dynamic priority of one audible probe ambient:
    /// distance gain in dB (<c>20·log10(gain)</c>, floored at
    /// <c>c_fMinAudible</c>) plus native's 0.1 dB boost while the voice is
    /// already sounding (<c>ds3dvirtualbuffer.cpp:384-389</c>). Monotone in
    /// distance, so "nearest N" is what the ranking selects. Pure, no allocation.
    /// </summary>
    private static float AmbientPriority(float distance, float range, bool playing)
    {
        float gain = range <= 0f ? 0f : 1f - distance / range;      // 1 at the listener, 0 at the gate
        float db = gain <= 0f ? MinAudibleDb : MathF.Max(MinAudibleDb, 20f * MathF.Log10(gain));
        return db + (playing ? PlayingPriorityDb : 0f);
    }

    /// <summary>Whether a candidate with this priority/id ranks above the entry
    /// stored at <paramref name="index"/> (higher priority wins; equal priority
    /// ties to the lower probe id — native's comparator tie-breaks on pointer
    /// identity, ds3dengine.h:97-110).</summary>
    private bool RanksAbove(float priority, short id, int index) =>
        priority > _selPriority[index]
        || (priority == _selPriority[index] && id < _selIds[index]);

    /// <summary>Insert a candidate into the bounded nearest-N ranking, keeping
    /// descending priority order. Called with a candidate that already ranks
    /// above the current last entry when the ranking is full.</summary>
    private void InsertCandidate(float priority, short id, ref int chosen)
    {
        int at = Math.Min(chosen, MaxAmbientVoices - 1);
        while (at > 0 && RanksAbove(priority, id, at - 1))
        {
            _selIds[at] = _selIds[at - 1];
            _selPriority[at] = _selPriority[at - 1];
            at--;
        }
        _selIds[at] = id;
        _selPriority[at] = priority;
        if (chosen < MaxAmbientVoices) chosen++;
    }

    private bool IsSelected(short id, int chosen)
    {
        for (int i = 0; i < chosen; i++)
            if (_selIds[i] == id) return true;
        return false;
    }
}
