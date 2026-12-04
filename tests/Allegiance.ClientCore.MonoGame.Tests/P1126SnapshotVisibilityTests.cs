using Allegiance.Core.Wire;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

[Collection("P1125")]
public sealed class P1126SnapshotVisibilityTests
{
    [Theory]
    [InlineData("visible", true)]
    [InlineData("dead", false)]
    [InlineData("gone", false)]
    [InlineData("unknown", false)]
    [InlineData("parent", false)]
    [InlineData("sector", false)]
    [InlineData("no-pose", false)]
    public void Desktop_draw_snapshot_keeps_the_original_outer_visibility_gate(string state, bool expected)
    {
        using var f = new P1125TargetFixture();
        if (state == "no-pose")
            f.World.Apply(new ExportShip { ShipId = 910, HullId = 1, SideId = 1, CharacterName = "Ship 910" });
        else
            f.AddShip(910, 1, 1, new(0, 0, -200), default);

        if (state is "dead" or "gone")
            f.World.Apply(new ShipDelete { ShipId = 910,
                Sdr = state == "dead" ? ShipDelete.SdrKilled : ShipDelete.SdrLeftSector });
        if (state is "unknown" or "parent" or "sector")
            f.World.Apply(new ShipStatusMessage { ShipId = 910, HullId = 1,
                SectorId = state == "sector" ? (short)2 : (short)1, StationId = -1,
                ParentId = state == "parent" ? (short)10 : (short)-1, Unknown = state == "unknown",
                State = state == "parent" ? ShipStatusMessage.StateTurret : ShipStatusMessage.StateFlying });

        var roster = new P1126RadarFixture(f);
        roster.Capture();
        f.Head.Call("CaptureDrawShips", f.World, (short)1, null);
        var frame = f.Head.Get("_frame")!;
        var drawn = (HashSet<short>)frame.GetType().GetField("DrawShips", P1124HudInfoFixture.Hidden)!.GetValue(frame)!;
        Assert.Equal(expected, drawn.Contains(910));
        Assert.Contains((short)10, drawn);
    }
}
