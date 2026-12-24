using Allegiance.ClientCore.State;
using Allegiance.Core.Collision;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// MP1 — the client half: an <c>FM_S_EXPORT(26)</c>/<c>OT_mine</c> or
/// <c>OT_probe</c> whose <c>time0</c> is the object's creation instant in
/// server simulation milliseconds (<c>mineigc.cpp:167</c>,
/// <c>probeigc.cpp:542</c>) converts to the right local creation time and its
/// age is right within 0.2 s — the native read
/// <c>m_time0 = ClientTimeFromServerTime(time0)</c> (<c>mineigc.cpp:44</c>,
/// <c>probeigc.cpp:51</c>). Before MP1 the server sent a tick index here, so the
/// age was nonsense as soon as the two clocks had shifted.
/// </summary>
public sealed class MineProbeCreationTimeClientTests
{
    // Same session epoch the P935 conversion tests use: server 100 s, local 1000 s.
    private static ClientWorld World()
    {
        var world = new ClientWorld { NowSeconds = () => 1000 };
        world.ObserveServerTime(100_000, 1_000_000);
        return world;
    }

    private static ExportProbe Probe(uint time0Ms) => ExportProbe.Decode(new ExportProbe
    {
        Probe = new(Vector3.Zero, time0Ms, 2, true, 1, 0, 1, 3, -1, -1, false),
    }.Encode());

    private static ExportMine Mine(uint time0Ms) => ExportMine.Decode(new ExportMine
    {
        Mine = new(Vector3.Zero, time0Ms, 4, true, 1, 1, 3, 0, 240, false),
    }.Encode());

    [Fact]
    public void A_mine_and_probe_laid_sixty_seconds_ago_read_an_age_of_sixty_seconds()
    {
        var world = World();
        // Laid at server 40 s; the session epoch puts the client clock at 1000 s
        // (server 100 s), so the creation instant is client 940 s.
        world.Apply(Probe(40_000));
        world.Apply(Mine(40_000));

        Assert.Equal(940.0, world.Probes[2].Time0ClientSeconds, 6);
        Assert.Equal(940.0, world.Mines[4].Time0ClientSeconds, 6);

        double now = world.ClientSimulationTimeSeconds;      // 1000 s on this epoch
        double probeAge = now - world.Probes[2].Time0ClientSeconds;
        double mineAge = now - world.Mines[4].Time0ClientSeconds;
        Assert.True(Math.Abs(probeAge - 60.0) <= 0.2, $"probe age {probeAge} != 60 s within 0.2 s");
        Assert.True(Math.Abs(mineAge - 60.0) <= 0.2, $"mine age {mineAge} != 60 s within 0.2 s");
    }

    [Fact]
    public void An_export_received_before_the_first_ping_is_rebound_to_the_session_epoch()
    {
        // Exports may arrive before the first PING (ClientWorld.ObserveServerTime's
        // first-sample pass); the wire instant must then be rebased once, not
        // treated as a local creation (createNow) or as a tick index.
        var world = new ClientWorld { NowSeconds = () => 1000 };
        world.Apply(Mine(40_000));
        Assert.Equal(40.0, world.Mines[4].Time0ServerSeconds, 6);
        world.ObserveServerTime(100_000, 1_000_000);
        Assert.Equal(940.0, world.Mines[4].Time0ClientSeconds, 6);
    }
}
