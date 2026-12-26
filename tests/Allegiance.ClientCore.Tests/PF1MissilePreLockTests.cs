using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.Tests;

/// <summary>PF1 — when the neutral flower is up.</summary>
public sealed class PF1MissilePreLockTests
{
    private static readonly DataMissileTypeIGC Type = default(DataMissileTypeIGC) with
        { ExpendableTypeId = 5, InitialSpeed = 100, Acceleration = 20, Lifespan = 10, TurnRate = 1, Radius = 1, ReadyTime = 0.2f, ModelName = "" };
    private static readonly float Resting = MissileReach.RestingRange(Type);   // 2000; about 2600 from a ship at 60

    private static PreLockScene Scene(float distance, IgcObjectType kind = IgcObjectType.Station, short id = 1, float speed = 60, float off = 0,
        bool locked = false, DataMissileTypeIGC? type = null) =>
        new(new(type ?? Type, 1f, Vector3.Zero, new(0, 0, -speed), new(MathF.Sin(off), 0, -MathF.Cos(off)), new(0, 0, -distance), Vector3.Zero, 10), kind, id, locked);

    [Fact]
    public void Three_states_on_the_way_in_nothing_then_the_pre_lock_then_the_server_s_lock()
    {
        var pre = new MissilePreLock();
        double now = 0;
        bool At(float distance, bool locked = false) => pre.Update(now += .1, Scene(distance, locked: locked));
        Assert.False(At(2900));
        Assert.True(At(2400));
        Assert.True(At(2050));
        Assert.True(At(Resting - 5));              // inside the lock's range, the server's first lock is still on its way
        Assert.False(At(Resting - 10, locked: true));
        Assert.False(At(Resting - 15, locked: true));
    }

    [Fact]
    public void At_rest_there_is_no_pre_lock_before_a_ship_since_the_lock_s_range_is_already_the_furthest()
    {
        var pre = new MissilePreLock();
        for (int i = 0; i < 60; i++) Assert.False(pre.Update(i * .1, Scene(2300 - i * 5, IgcObjectType.Ship, speed: 0)));
    }

    [Fact]
    public void Nothing_targeted_shows_nothing_and_takes_it_down_at_once()
    {
        var pre = new MissilePreLock();
        Assert.False(pre.Update(0, null));
        Assert.True(pre.Update(1, Scene(2300)));
        Assert.False(pre.Update(1.01, null));
        Assert.False(pre.Shown);
    }

    [Fact]
    public void Another_target_or_missile_is_judged_anew()
    {
        var pre = new MissilePreLock();
        Assert.True(pre.Update(0, Scene(2300)));
        Assert.False(pre.Update(.01, Scene(4000, id: 2)));
        Assert.True(pre.Update(.02, Scene(2300)));
        Assert.False(pre.Update(.03, Scene(2300, type: Type with { ExpendableTypeId = 6, Lifespan = 5 })));
    }

    [Fact]
    public void A_missile_that_needs_the_nose_for_its_lock_needs_it_here_too()
    {
        var seeker = Type with { MaxLock = 1, LockAngle = .2f };
        Assert.True(new MissilePreLock().Update(0, Scene(2100, off: .15f, type: seeker)));
        Assert.False(new MissilePreLock().Update(0, Scene(2100, off: .25f, type: seeker)));
        Assert.True(new MissilePreLock().Update(0, Scene(2100, off: .25f)));   // MaxLock 0: the lock does not ask for it either
    }

    [Theory]
    [InlineData(IgcObjectType.Station)]
    [InlineData(IgcObjectType.Ship)]
    public void It_does_not_flicker_at_its_edge(IgcObjectType kind)
    {
        var probe = new MissilePreLock();
        float edge = 3500;
        while (!probe.Update(0, Scene(edge, kind)) ) { edge -= 1; probe.Update(0, null); }
        var pre = new MissilePreLock();
        var random = new Random(3);
        int changes = 0;
        bool was = false;
        for (int i = 0; i < 2000; i++)   // 20 s at 100 pictures a second, trembling around the edge by 15 m and 3 m/s
        {
            bool now = pre.Update(i * .01, Scene(edge + 30 * (random.NextSingle() - .5f), kind, speed: 60 + 6 * (random.NextSingle() - .5f)));
            if (now != was) changes++;
            was = now;
        }
        Assert.Equal(1, changes);
    }

    [Fact]
    public void One_tone_for_a_base_none_for_a_ship()
    {
        var pre = new MissilePreLock();
        pre.Update(0, Scene(2300));
        Assert.True(pre.TakeTone());
        Assert.False(pre.TakeTone());
        pre.Update(.1, Scene(2300));
        Assert.False(pre.TakeTone());
        // Out and back in within three seconds is quiet; later it sounds again.
        for (int i = 0; i < 10; i++) pre.Update(.2 + i * .1, Scene(4000));
        Assert.True(pre.Update(1.5, Scene(2300)));
        Assert.False(pre.TakeTone());
        for (int i = 0; i < 50; i++) pre.Update(1.6 + i * .1, Scene(4000));
        Assert.True(pre.Update(7, Scene(2300)));
        Assert.True(pre.TakeTone());

        var ship = new MissilePreLock();
        Assert.True(ship.Update(0, Scene(2150, IgcObjectType.Ship)));
        Assert.False(ship.TakeTone());
    }
}
