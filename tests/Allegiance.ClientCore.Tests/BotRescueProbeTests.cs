using Allegiance.Core.Collision;
using Allegiance.Tools.McpSpawner;
using Xunit;

namespace Allegiance.ClientCore.Tests;

public sealed class BotRescueProbeTests
{
    private const short Mine = 0, Ally = 2, Enemy = 1, Any = 0x4000, Own = 0x2000, Teleport = 0x98;

    private static short? Pick((short, short, Vector3, short)[] probes, short current = 0, short full = 0, short tried = 0) =>
        BotManager.PickRescueProbe(probes, Vector3.Zero, current, side => side is Mine or Ally,
            id => id == full ? BotManager.RescueProbeShooters : 0, id => id == tried);

    private static (short, short, Vector3, short) Probe(short id, short side, float z, short abilities) => (id, side, new Vector3(0, 0, z), abilities);

    [Fact]
    public void The_nearest_enemy_rescue_probe_is_attacked()
    {
        Assert.Equal((short)-2, Pick([Probe(-1, Enemy, 1500, Any), Probe(-2, Enemy, 900, Own)]));
        Assert.Null(Pick([Probe(-1, Mine, 500, Any), Probe(-2, Ally, 500, Own)]));
        Assert.Null(Pick([Probe(-1, Enemy, 500, Teleport), Probe(-2, Enemy, 500, 0)]));
        Assert.Null(Pick([Probe(-1, Enemy, 2500, Any)]));
    }

    [Fact]
    public void Pilots_share_the_probes_and_do_not_try_one_forever()
    {
        (short, short, Vector3, short)[] two = [Probe(-1, Enemy, 500, Any), Probe(-2, Enemy, 900, Any)];
        Assert.Equal((short)-2, Pick(two, full: -1));
        Assert.Equal((short)-2, Pick(two, tried: -1));
        Assert.Equal((short)-2, Pick(two, current: -2));   // stays with its own
    }
}
