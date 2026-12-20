using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.Core.Collision;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// Pure-logic tests for <see cref="ProbeSoundPlanner"/> — the P260 deploy →
/// spawn / own-side ambient start/update / destroy-or-depart → stop transition
/// contract, keyed by the probe's real <c>ProbeId</c>. No audio device involved:
/// the planner only emits <see cref="ProbeSoundCommand"/>s;
/// <see cref="SoundManager"/> performs them. These are the P260 brief's explicit
/// "sound-triggering logic is pure enough to test" unit tests (the play/stop side
/// is the SoundManager wiring the live proof exercises).
/// </summary>
public class ProbeSoundPlannerTests
{
    private const float Far = ProbeAmbientSoundCurve.AudibleRadius + 500f;   // clearly out of range

    private static ProbeSoundSample Ps(short id, float distance, bool ownSide = true, bool ownDeploy = false,
        Vector3? pos = null) =>
        new(id, pos ?? new Vector3(id, 0f, 0f), distance, ownSide, ownDeploy);

    [Fact]
    public void NewOwnDeployProbe_EmitsDeploy_ThenAmbientStart()
    {
        var planner = new ProbeSoundPlanner();

        var cmds = planner.Plan(new[] { Ps(1, 10f, ownSide: true, ownDeploy: true) });

        Assert.Collection(cmds,
            c => { Assert.Equal(ProbeSoundAction.Deploy, c.Action); Assert.Equal((short)1, c.ProbeId); },
            c =>
            {
                Assert.Equal(ProbeSoundAction.AmbientStart, c.Action);
                Assert.Equal(ProbeAmbientSoundCurve.VolumeForDistance(10f), c.Volume, 5);
            });
    }

    [Fact]
    public void NewOwnSideButNotOwnDeployProbe_EmitsAmbientStart_ButNoDeploy()
    {
        var planner = new ProbeSoundPlanner();

        // A teammate's probe (own side, but someone else dropped it) gets the
        // ambient but no deploy one-shot (native only plays deployProbeSound when
        // pShip == m_ship, clintlib.cpp:3245-3257).
        var cmds = planner.Plan(new[] { Ps(1, 10f, ownSide: true, ownDeploy: false) });

        var start = Assert.Single(cmds);
        Assert.Equal(ProbeSoundAction.AmbientStart, start.Action);
    }

    [Fact]
    public void EnemyProbe_EmitsNoDeployAndNoAmbient()
    {
        var planner = new ProbeSoundPlanner();

        // An enemy probe is watched (so it can be cleaned up) but plays nothing:
        // the ambient is scoped to the player's own side.
        var cmds = planner.Plan(new[] { Ps(1, 10f, ownSide: false, ownDeploy: false) });

        Assert.Empty(cmds);
    }

    [Fact]
    public void ContinuedOwnSideProbe_EmitsAmbientUpdate_NotAnotherStartOrDeploy()
    {
        var planner = new ProbeSoundPlanner();
        planner.Plan(new[] { Ps(1, 10f, ownSide: true, ownDeploy: true) });

        var cmds = planner.Plan(new[] { Ps(1, 555f, ownSide: true, ownDeploy: true) });

        var update = Assert.Single(cmds);
        Assert.Equal(ProbeSoundAction.AmbientUpdate, update.Action);
        Assert.Equal(ProbeAmbientSoundCurve.VolumeForDistance(555f), update.Volume, 5);
    }

    [Fact]
    public void ProbeGoingOutOfRange_EmitsAmbientStop()
    {
        var planner = new ProbeSoundPlanner();
        planner.Plan(new[] { Ps(1, 10f, ownSide: true) });

        var cmds = planner.Plan(new[] { Ps(1, Far, ownSide: true) });

        var stop = Assert.Single(cmds);
        Assert.Equal(ProbeSoundAction.AmbientStop, stop.Action);
    }

    [Fact]
    public void DisappearedProbe_EmitsAmbientStop()
    {
        var planner = new ProbeSoundPlanner();
        planner.Plan(new[] { Ps(7, 250f, ownSide: true) });

        // The probe vanished (destroyed / expired / left the sector): stop its loop.
        var cmds = planner.Plan(Array.Empty<ProbeSoundSample>());

        var stop = Assert.Single(cmds);
        Assert.Equal(ProbeSoundAction.AmbientStop, stop.Action);
        Assert.Equal((short)7, stop.ProbeId);
    }

    [Fact]
    public void AlreadyStoppedProbe_EmitsNothingOnRepeat()
    {
        var planner = new ProbeSoundPlanner();
        planner.Plan(new[] { Ps(3, 10f, ownSide: true) });
        planner.Plan(new[] { Ps(3, Far, ownSide: true) });   // → stop

        // Now gone entirely: no lingering stop, no phantom commands.
        var cmds = planner.Plan(Array.Empty<ProbeSoundSample>());

        Assert.Empty(cmds);
    }

    // ── P1155 — ambient voice budget (native ds3dengine desired voices) ──

    /// <summary>400 own-side probes in audible range: only the nearest
    /// <see cref="ProbeSoundPlanner.MaxAmbientVoices"/> get a voice. Native
    /// creates one AmbientSoundSite per probe (trekigc.cpp:1443-1446) but the
    /// engine starts at most <c>m_nNumBuffersDesired</c> by dynamic priority
    /// (ds3dengine.cpp:404-424; distance gain is part of the priority,
    /// ds3dvirtualbuffer.cpp:807), so the planner's cap is the port of that
    /// budget.</summary>
    [Fact]
    public void Four_hundred_probes_in_range_start_only_the_nearest_four()
    {
        var planner = new ProbeSoundPlanner();
        var live = new List<ProbeSoundSample>(400);
        for (short id = 1; id <= 400; id++) live.Add(Ps(id, 5f * id));   // 5..2000 u, inside 4000 u

        var cmds = planner.Plan(live);

        var starts = cmds.Where(c => c.Action == ProbeSoundAction.AmbientStart).ToList();
        Assert.Equal(ProbeSoundPlanner.MaxAmbientVoices, starts.Count);
        Assert.Equal(new short[] { 1, 2, 3, 4 }, starts.Select(c => c.ProbeId).ToArray());
        Assert.Equal(ProbeSoundPlanner.MaxAmbientVoices, planner.ActiveAmbients.Count);
        Assert.Equal(ProbeAmbientSoundCurve.VolumeForDistance(5f), starts[0].Volume, 5);
    }

    /// <summary>Moving changes which probes sound: the four that lost the
    /// nearest-four ranking stop, the newcomers start, and the survivors just
    /// refresh their volume.</summary>
    [Fact]
    public void Moving_the_listener_moves_the_ambient_voice_set()
    {
        var planner = new ProbeSoundPlanner();
        planner.Plan(new[] { Ps(1, 10f), Ps(2, 20f), Ps(3, 30f), Ps(4, 40f), Ps(5, 3000f), Ps(6, 3100f) });
        Assert.Equal(new short[] { 1, 2, 3, 4 }, planner.ActiveAmbients.OrderBy(id => id).ToArray());

        // The player crosses the sector: probes 5 and 6 are now nearest, probes
        // 1 and 2 survive (2900/3000 u), probes 3 and 4 lose their voices.
        var cmds = planner.Plan(new[] { Ps(1, 3000f), Ps(2, 2900f), Ps(3, 3100f), Ps(4, 3050f), Ps(5, 10f), Ps(6, 20f) });

        Assert.Equal(new short[] { 3, 4 }, cmds.Where(c => c.Action == ProbeSoundAction.AmbientStop)
            .Select(c => c.ProbeId).OrderBy(id => id).ToArray());
        Assert.Equal(new short[] { 5, 6 }, cmds.Where(c => c.Action == ProbeSoundAction.AmbientStart)
            .Select(c => c.ProbeId).OrderBy(id => id).ToArray());
        Assert.Equal(new short[] { 1, 2, 5, 6 }, planner.ActiveAmbients.OrderBy(id => id).ToArray());
    }

    /// <summary>Native's 0.1 dB "physically playing" boost
    /// (ds3dvirtualbuffer.cpp:384-389) keeps a sounding probe in its slot
    /// against a rival that is only a hair closer — no per-frame start/stop
    /// churn when two probes are nearly equidistant.</summary>
    [Fact]
    public void A_sounding_ambient_keeps_its_voice_against_a_barely_nearer_rival()
    {
        var planner = new ProbeSoundPlanner();
        var first = new[] { Ps(1, 100f), Ps(2, 200f), Ps(3, 300f), Ps(4, 300.5f) };
        planner.Plan(first);

        var cmds = planner.Plan(first.Append(Ps(5, 300.05f)).ToArray());

        Assert.DoesNotContain(cmds, c => c.Action is ProbeSoundAction.AmbientStart or ProbeSoundAction.AmbientStop);
        Assert.Equal(4, planner.ActiveAmbients.Count);
    }

    /// <summary>The local deploy one-shot is not an ambient: it plays even when
    /// its probe is far outside the nearest-four (native plays
    /// deployProbeSound for pShip == m_ship, clintlib.cpp:3245-3257).</summary>
    [Fact]
    public void Local_deploy_one_shot_is_never_budgeted()
    {
        var planner = new ProbeSoundPlanner();

        var cmds = planner.Plan(new[]
        {
            Ps(1, 10f), Ps(2, 11f), Ps(3, 12f), Ps(4, 13f),
            Ps(5, 3000f, ownSide: true, ownDeploy: true),
        });

        var deploy = cmds.Single(c => c.Action == ProbeSoundAction.Deploy);
        Assert.Equal((short)5, deploy.ProbeId);
        Assert.Equal(ProbeSoundPlanner.MaxAmbientVoices,
            cmds.Count(c => c.Action == ProbeSoundAction.AmbientStart));
    }
}
