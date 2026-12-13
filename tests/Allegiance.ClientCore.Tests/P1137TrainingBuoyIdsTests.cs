using Allegiance.ClientCore.Training;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// P1137 item 4 — a training script declares the waypoint buoy ids it will use while
/// it builds its goal tree, so the host can claim them in the mission's single buoy
/// counter at <see cref="TrainingMission.Start"/>. Native draws those ids FROM that
/// counter as the script runs (<c>training/mission4.cpp:317,874</c>,
/// <c>training/mission2.cpp:212</c>, <c>training/mission6.cpp:494-495</c>,
/// <c>training/mission10.cpp:490-491</c>); the port's fixed ids need the reservation
/// to stay collision-free with a goto buoy (<c>Igc/missionigc.h:852-855</c>).
/// </summary>
public sealed class P1137TrainingBuoyIdsTests
{
    [Fact]
    public void Mission4_declares_its_two_fixed_waypoint_ids()
    {
        var mission = new Mission4(new FakeTrainingSite());
        mission.Start();
        Assert.Equal([700, 701], mission.BuoyIds);
    }

    [Fact]
    public void Mission2_declares_its_fixed_waypoint_id()
    {
        var mission = new Mission2(new FakeTrainingSite());
        mission.Start();
        Assert.Equal([950], mission.BuoyIds);
    }

    [Fact]
    public void Mission8_declares_its_aleph_waypoint_ids()
    {
        var mission = new Mission8(new FakeTrainingSite());
        mission.Start();
        Assert.Contains(8801, mission.BuoyIds);
        Assert.Contains(8802, mission.BuoyIds);
    }
}
