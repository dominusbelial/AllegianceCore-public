using Allegiance.ClientCore.MonoGame.Flight;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class P651WeaponReadinessTests
{
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void Unready_part_shows_not_ready_even_with_full_ammo(bool consumesAmmo)
    {
        var tracker = new WeaponReloadTracker();
        var slot = new WeaponSlotDescriptor(0, "weapon", consumesAmmo, 10, IsReady: false);
        Assert.Equal(WeaponStatus.NotReady, Assert.Single(tracker.Update(0, 1, false, [slot])).Status);
        Assert.Equal(WeaponStatus.Ready, Assert.Single(tracker.Update(10, 1, false, [slot with { IsReady = true }])).Status);
    }

    /// <summary>A mounted gun arrives as 240, not 255, and must not read "NOT READY".</summary>
    [Theory]
    [InlineData(0, false)] [InlineData(239, false)] [InlineData(240, true)] [InlineData(255, true)]
    public void A_part_is_mounted_from_natives_full_value(byte fraction, bool mounted) =>
        Assert.Equal(mounted, new Allegiance.Core.Wire.ExpandedPartData(1, 1, 0, fraction).IsFullyMounted);
}
