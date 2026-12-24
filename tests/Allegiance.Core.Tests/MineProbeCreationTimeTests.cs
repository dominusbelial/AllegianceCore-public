using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

/// <summary>
/// MP1 — a mine and a probe export their <b>creation instant</b> in server
/// simulation milliseconds, not the send tick:
/// <c>pdme-&gt;time0 = m_time0</c> (<c>src/Igc/mineigc.cpp:167</c>,
/// <c>src/Igc/probeigc.cpp:542</c>), the value a receiver reads back through
/// <c>ClientTimeFromServerTime</c> (<c>mineigc.cpp:44</c>,
/// <c>probeigc.cpp:51</c>). One clock: the same <c>m_time0</c> the expiry test
/// uses (<c>m_timeExpire = m_time0 + lifespan</c>, <c>mineigc.cpp:113</c> /
/// <c>probeigc.cpp:133</c>) — <see cref="Mine.DeployTime"/> /
/// <see cref="Probe.DeployTime"/>.
/// <para>Before MP1 every sender stamped <c>(uint)TickIndex</c>, so the field
/// changed on every send and a player who met the object later read a wrong
/// age (the mine/probe radar fill and the strength/expiry readout).</para>
/// </summary>
public class MineProbeCreationTimeTests
{
    private static readonly Lazy<StaticCore> Core = new(() =>
    {
        foreach (var path in Corpus.Files)
        {
            if (!System.IO.Path.GetFileName(path).Equals("PCore001.igc", System.StringComparison.OrdinalIgnoreCase))
                continue;
            var file = IgcReader.ParseFile(path);
            if (file.Wrapper != IgcWrapper.VersionAndDataSize) continue;
            return StaticCore.Load(file);
        }
        throw new InvalidOperationException("PCore001 not found in corpus");
    });

    private static readonly Lazy<MissionMap> Map = new(() =>
    {
        foreach (var path in Corpus.Files)
        {
            if (!System.IO.Path.GetFileName(path).Equals("XXV_simple.igc", System.StringComparison.OrdinalIgnoreCase))
                continue;
            var file = IgcReader.ParseFile(path);
            if (file.Wrapper != IgcWrapper.DataSize) continue;
            var map = MissionMap.Load(file);
            if (map.Clusters.Count == 0) continue;
            return map;
        }
        throw new InvalidOperationException("XXV_simple.igc not found in corpus");
    });

    private static Mission NewMission(out SideSpec sideA)
    {
        var civ = Core.Value.Civilizations.Values.OrderBy(c => c.CivilizationId).First();
        sideA = new SideSpec(0, "Team A", civ.CivilizationId);
        var sideB = new SideSpec(1, "Team B", civ.CivilizationId);
        var m = Mission.Assemble(Core.Value, Map.Value, [sideA, sideB], new NullIgcSite());
        m.Stage = MissionStage.Started;
        foreach (var s in m.Sides) s.GlobalAttributes = GlobalAttributeSet.Identity;
        return m;
    }

    private static Ship Layer(Mission m, short id, short sideId)
        => new(id, Core.Value.HullTypes.Values.First(h => h.HitPoints > 0f),
               Vector3.Zero, Vector3.Zero, Orientation.Identity)
        { Mission = m, Sector = m.Sectors[0], SideId = sideId };

    /// <summary>A real mine type whose lifespan outlives the 60 s replay.</summary>
    private static DataMineTypeIGC LongMine() => Core.Value.MineTypes.Values
        .Where(t => t.Lifespan >= 90f).OrderBy(t => t.ExpendableTypeId).First();

    /// <summary>A real probe type whose lifespan outlives the 60 s replay.</summary>
    private static DataProbeTypeIGC LongProbe() => Core.Value.ProbeTypes.Values
        .Where(t => t.Lifespan >= 90f).OrderBy(t => t.ExpendableTypeId).First();

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_new_mine_and_probe_carry_their_creation_time_in_milliseconds()
    {
        Require.Artwork();
        var m = NewMission(out var sideA);
        var layer = Layer(m, 9100, sideA.Id);
        double now = 1234.5;                                   // mission seconds
        var mine = layer.DeployMine(LongMine(), now);
        var probe = layer.DeployProbe(LongProbe(), now)!;

        // One clock: the wire stamp is the model's own m_time0 in ms
        // (mineigc.cpp:167 / probeigc.cpp:542), rounded like native Time
        // (zlib/ztime.h:144-159 through IgcTime).
        Assert.Equal(IgcTime.ToMilliseconds(now), mine.CreationTimeMilliseconds);
        Assert.Equal(IgcTime.ToMilliseconds(now), probe.CreationTimeMilliseconds);

        var mineExport = ExportMine.FromMine(mine, layer.Id, sideA.Id).Mine;
        var probeExport = ExportProbe.FromProbe(probe, layer.Id, sideA.Id).Probe;
        Assert.Equal(1_234_500u, mineExport.Time0);            // 1234.5 s -> 1234500 ms
        Assert.Equal(1_234_500u, probeExport.Time0);
        // createNow = false: a live deploy has m_bCreateNow false (mineigc.cpp:23,
        // probeigc.cpp:26; only SetCreateNow, the map-instance load, sets it).
        Assert.False(mineExport.CreateNow, "a live-laid mine exports createNow=false");
        Assert.False(probeExport.CreateNow, "a live-deployed probe exports createNow=false");
        Assert.True(mineExport.ExportF && probeExport.ExportF);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_same_creation_time_is_sent_sixty_seconds_later_and_the_age_is_right()
    {
        Require.Artwork();
        var m = NewMission(out var sideA);
        var layer = Layer(m, 9101, sideA.Id);
        double deploy = 100.0;
        var mine = layer.DeployMine(LongMine(), deploy);
        var probe = layer.DeployProbe(LongProbe(), deploy)!;

        // The first viewers' copy, at deploy time.
        uint mineFirst = ExportMine.FromMine(mine, layer.Id, sideA.Id).Mine.Time0;
        uint probeFirst = ExportProbe.FromProbe(probe, layer.Id, sideA.Id).Probe.Time0;

        // 60 s of simulation later the object is still alive (lifespan >= 90 s),
        // and a peer that joins or discovers it now receives the SAME instant —
        // the send arrives 60 s after the lay, not the lay tick re-stamped.
        double later = deploy + 60.0;
        mine.Update(later);
        probe.Update(later);
        var mineLate = ExportMine.FromMine(mine, layer.Id, sideA.Id).Mine;
        var probeLate = ExportProbe.FromProbe(probe, layer.Id, sideA.Id).Probe;
        Assert.Equal(mineFirst, mineLate.Time0);
        Assert.Equal(probeFirst, probeLate.Time0);
        Assert.Equal(100_000u, mineLate.Time0);                // the lay instant, in ms

        // The age a receiver computes from the wire value and the current server
        // clock is 60 s within 0.2 s (the mine's radar lifetime fill reads it the
        // same way: ProbeMineTimeFraction(Time0Client..., lifespan, now)).
        double age = later - mineLate.Time0 / 1000.0;
        Assert.True(Math.Abs(age - 60.0) <= 0.2, $"the client-side age must be 60 s within 0.2 s, got {age}");
    }
}
