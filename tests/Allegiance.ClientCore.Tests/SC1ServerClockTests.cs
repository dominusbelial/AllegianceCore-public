using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Tests;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.State;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Tests;

/// <summary>SC1 — other ships are drawn from the moment the server took their pose, by one clock for the whole session
/// that measures the way like native (<c>clintlib/appmsg.cpp:393-441</c>, <c>Igc/shipIGC.cpp:3104-3137, 3214-3237</c>).</summary>
[Collection(AllocationMeasurementCollection.Name)]
public sealed class SC1ServerClockTests
{
    private const short Remote = 5;
    private const float Speed = 100;

    // ---- the clock -------------------------------------------------------------------------------------------------

    /// <summary>Native's own lines, for the comparison.</summary>
    private sealed class NativeClock
    {
        private bool _valid;
        private double _lag;
        public double Offset;
        public void Echo(double server, double now, double trip)
        {
            double lag = trip / 2;
            if (lag >= 1000) return;
            double offset = server + lag - now;
            if (!_valid) { _valid = true; _lag = lag; Offset = offset; }
            else if (lag > _lag) { Offset += (offset - Offset) / 8; _lag = (7 * _lag + lag) / 8; }
            else { Offset += (offset - Offset) / 2; _lag = (_lag + lag) / 2; }
        }
    }

    [Fact]
    public void The_clock_follows_natives_formula_for_every_echo()
    {
        var random = new Random(1);
        var clock = new OwnShipServerClock();
        var native = new NativeClock();
        const long epoch = 5_000_000;
        for (int i = 0; i < 200; i++)
        {
            long now = epoch + i * 6000;
            int up = random.Next(20, 90), down = random.Next(20, 90);
            uint stamp = (uint)(now - epoch + 70_000 - down);
            clock.AddEcho(stamp, now, up + down);
            native.Echo(stamp, now, up + down);
            Assert.Equal(native.Offset, clock.ServerTimeFromClientTime(now / 1000d) * 1000 - now, 3);
            Assert.InRange(clock.ServerTimeMs(now) - (now - epoch + 70_000d), -36, 36);      // half of what up and down differ
        }
        Assert.True(clock.Measured);
        // Native ignores an answer that took two seconds.
        double before = clock.ServerTimeFromClientTime(0);
        clock.AddEcho((uint)(300 * 6000), epoch + 300 * 6000, 2000);
        Assert.Equal(before, clock.ServerTimeFromClientTime(0));
    }

    [Fact]
    public void A_stamp_without_a_round_trip_counts_only_until_the_first_echo()
    {
        var clock = new OwnShipServerClock();
        clock.AddSample(10_000, 1_000);
        Assert.True(clock.Ready);
        Assert.False(clock.Measured);
        Assert.Equal(10_000u, clock.ServerTimeMs(1_000));
        clock.AddEcho(11_000, 2_100, 200);
        Assert.True(clock.Measured);
        Assert.Equal(11_100u, clock.ServerTimeMs(2_100));
        clock.AddSample(12_000, 3_200);                       // the countdown's broadcast, 100 ms under way
        Assert.Equal(12_200u, clock.ServerTimeMs(3_200));
        clock.Reset();
        Assert.False(clock.Ready || clock.Measured);
        clock.AddEcho(40, 9_000, 60);                         // another server, much younger
        Assert.Equal(70u, clock.ServerTimeMs(9_000));
    }

    [Fact]
    public void A_server_that_fell_behind_is_followed_at_the_next_echo()
    {
        var clock = new OwnShipServerClock();
        clock.AddEcho(100_000, 1_000, 100);
        clock.AddEcho(102_000, 7_000, 110);                   // four seconds lost; native's one eighth would keep 3.5 of them
        Assert.InRange(clock.ServerTimeMs(7_000), 102_000u, 102_160u);
    }

    [Theory]
    [InlineData(20, 1.0)]
    [InlineData(60, 1.0)]
    [InlineData(20, 0.5)]
    public void The_tick_clock_finds_rate_and_offset(int rate, double scale)
    {
        var ticks = new ServerTickClock();
        ticks.SetTimeScale(scale);
        double period = 1.0 / rate;
        double Sim(uint tick) => 33.3 + tick * period * scale;
        for (uint tick = 1000; tick < 1000 + rate * 30; tick++)
        {
            double local = tick * period + 0.08;
            if (tick % (rate * 6) == 40) ticks.Echo(Sim(tick - 1), local, 0.16);
            ticks.Tick(tick, local);
        }
        Assert.True(ticks.Ready && ticks.Confirmed);
        Assert.Equal(period, ticks.Period, 9);
        Assert.Equal(Sim(2000), ticks.Seconds(2000), 6);
        // The rate changes, and later ticks count with the new one.
        uint last = (uint)(1000 + rate * 30 - 1);
        ticks.SetTimeScale(0);
        Assert.Equal(Sim(last), ticks.Seconds(last + 500), 6);
    }

    [Fact]
    public void An_echo_that_was_sent_again_does_not_move_the_tick_clock()
    {
        var ticks = new ServerTickClock();
        double Sim(uint tick) => tick * 0.05;
        for (uint tick = 100; tick < 1300; tick++)
        {
            double local = tick * 0.05 + 0.06;
            if (tick % 120 == 0)
            {
                bool late = tick is 600 or 720 or 960;        // the poses of twelve more ticks came first
                ticks.Echo(Sim(tick - (late ? 13u : 1u)), local, late ? 0.72 : 0.12);
            }
            ticks.Tick(tick, local);
            if (tick >= 120) Assert.Equal(Sim(tick), ticks.Seconds(tick), 6);
        }
    }

    [Fact]
    public void A_slow_first_echo_is_replaced_by_the_next_quick_one()
    {
        var ticks = new ServerTickClock();
        ticks.Echo(5.0, 6.0, 1.0);
        ticks.Tick(120, 6.0);
        Assert.Equal(5.05, ticks.Seconds(120), 6);            // really 6.0
        ticks.Echo(239 * 0.05, 12.0, 0.1);
        ticks.Tick(240, 12.0);
        Assert.Equal(12.0, ticks.Seconds(240), 6);
    }

    // ---- the ships -------------------------------------------------------------------------------------------------

    /// <summary>A server and a player with a line between them. Server time and local time differ by a constant.</summary>
    private sealed class Line
    {
        public double Now = 1000, Delay;
        public double ServerAhead = -400;
        public uint TickAhead = 7;                            // ticks do not start with the clock
        public readonly ClientWorld World;
        private double _rate = 20;

        public Line(double delay, bool echo = true)
        {
            Delay = delay;
            World = new ClientWorld
            {
                NowSeconds = () => Now,
                RemoteShipHullResolver = (_, _) => (ShipDeadReckoner.HullStats.FromHull(P985RemoteTimelineTests.Hull), 0f),
            };
            World.Apply(new SetCluster { SectorId = 1, Ship = Pose(9, Tick - 3, default) });
            if (echo) { Echo(); Arrives(Tick, id: 77); Now += 6; Echo(); Arrives(Tick, id: 77); }
        }

        /// <summary>The server's clock at this moment.</summary>
        public double Server => Now + ServerAhead;
        /// <summary>Its newest tick whose poses can have arrived.</summary>
        public uint Tick => (uint)Math.Round((Server - Delay) * _rate) + TickAhead;
        public double Taken(uint tick) => (tick - (double)TickAhead) / _rate - ServerAhead;

        public void Echo() => World.Apply(new Ping
        {
            TimeClient = (uint)Math.Round((Now - 2 * Delay - 0.5 / _rate) * 1000),      // it waits half a tick for its answer on average
            TimeServer = (uint)Math.Round((Server - Delay - 1 / _rate) * 1000),
        });

        public static ServerShipUpdate Pose(short id, uint tick, Vector3 position)
            => ServerShipUpdate.FromModel(id, new Ship(id, P985RemoteTimelineTests.Hull, position, new(Speed, 0, 0), Orientation.Identity)
                { Controls = new ControlData(0, 0, 0, 1) }, tick);

        public void Arrives(uint tick, float x = 0, short id = Remote)
            => World.Apply(new SingleShipUpdate { OidTarget = id, Ship = Pose(id, tick, new(x, 0, 0)) });

        /// <summary>How far the drawn ship is from the pose it was last placed at: the time it has flown.</summary>
        public float X(short id = Remote)
        {
            Assert.True(World.TryGetRenderPose(id, Now, out var at, out _));
            return at.X;
        }
    }

    private static float Flown(double seconds)
    {
        var reckoner = new ShipDeadReckoner();
        reckoner.Seed(Line.Pose(Remote, 1, default), ShipDeadReckoner.HullStats.FromHull(P985RemoteTimelineTests.Hull), 0, 0);
        reckoner.PoseAt(seconds, out var at, out _);
        return at.X;
    }

    public static TheoryData<string> Messages => ["single", "batch", "arrival", "sector", "reset"];

    [Theory]
    [MemberData(nameof(Messages))]
    public void Every_message_with_a_pose_counts_from_the_servers_time(string kind)
    {
        foreach (double delay in new[] { 0.0, 0.1, 0.3 })
        {
            var line = new Line(delay);
            uint tick = line.Tick;
            var pose = Line.Pose(Remote, tick, default);
            short id = Remote;
            switch (kind)
            {
                case "single": line.Arrives(tick); break;
                case "batch":
                    line.World.Apply(HeavyShipsUpdate.Decode(HeavyShipsUpdate.FromShips(tick, default,
                        [new Ship(Remote, P985RemoteTimelineTests.Hull, default, new(Speed, 0, 0), Orientation.Identity)
                            { Controls = new ControlData(0, 0, 0, 1) }]).Encode()));
                    break;
                case "arrival": line.World.Apply(new SingleShipUpdate { OidTarget = Remote, OtTarget = SingleShipUpdate.ArrivalTarget, Ship = pose }); break;
                case "sector":                                 // SET_CLUSTER is only ever our own: it must feed the clock and leave no reckoner
                    line.World.Apply(new SetCluster { SectorId = 1, Ship = Line.Pose(9, tick, default) });
                    Assert.False(line.World.TryGetRenderPose(9, line.Now, out _, out _));
                    continue;
                case "reset": line.World.Apply(new ShipReset { Ship = pose }); break;
            }
            line.Now += 0.02;
            Assert.InRange(line.X(id) - Flown(line.Now - line.Taken(tick)), -0.2f, 0.2f);
            Assert.True(delay == 0 || line.X(id) > Speed * delay * 0.5f);
            Assert.Equal(line.Now - 0.02, line.World.Ships[Remote].LatestArrivalTime);       // arrival stays arrival
        }
    }

    [Fact]
    public void A_pod_has_no_time_and_counts_from_its_arrival()
    {
        var line = new Line(0.2);
        line.Arrives(line.Tick, 50);
        line.World.Apply(Eject.ForSurvivor(Remote, new(500, 0, 0), new(Speed, 0, 0), new(1, 0, 0)));
        Assert.Equal(500, line.X(), 1);
    }

    [Fact]
    public void Before_the_first_echo_and_from_an_old_recording_ships_count_from_their_arrival()
    {
        var line = new Line(0.2, echo: false);
        line.World.Apply(new Ping { TimeServer = (uint)(line.Server * 1000) });        // old recordings hold no client time
        line.Arrives(line.Tick);
        Assert.False(line.World.ServerClock.Measured);
        Assert.Equal(0, line.X(), 3);
        line.Now += 0.1;
        Assert.Equal(Flown(0.1), line.X(), 2);
    }

    [Fact]
    public void An_overtaken_update_does_not_pull_the_ship_back()
    {
        var line = new Line(0.1);
        uint tick = line.Tick;
        line.Arrives(tick, 100);
        float drawn = line.X();
        line.Arrives(tick - 2, 90);
        Assert.Equal(drawn, line.X());
        line.Now += 0.05;
        line.Arrives(tick + 1, 105);
        Assert.InRange(line.X() - drawn, 4, 6);               // 100 m/s for 50 ms
    }

    [Fact]
    public void Outside_one_and_a_half_seconds_the_batch_is_ignored_and_a_single_update_is_taken_as_it_is()
    {
        var line = new Line(0.1);
        uint tick = line.Tick;
        line.Arrives(tick, 100);
        line.Now += 0.1;
        float drawn = line.X();
        line.World.Apply(HeavyShipsUpdate.Decode(HeavyShipsUpdate.FromShips(tick + 60, default,
            [new Ship(Remote, P985RemoteTimelineTests.Hull, new(900, 0, 0), new(Speed, 0, 0), Orientation.Identity)]).Encode()));
        Assert.Equal(drawn, line.X());
        line.Arrives(tick + 60, 900);
        Assert.Equal(900, line.X(), 2);
    }

    [Fact]
    public void A_clock_correction_moves_no_ship_until_its_next_update()
    {
        var line = new Line(0.1);
        line.Arrives(line.Tick);
        line.Arrives(line.Tick, id: 6);
        line.Now += 6;
        line.Arrives(line.Tick);
        line.Arrives(line.Tick, id: 6);
        float a = line.X(), b = line.X(6);
        line.Delay = 0.05;                                    // a better sample moves the offset
        line.ServerAhead += 0.03;
        double before = line.World.ServerClock.ServerTimeFromClientTime(line.Now);
        line.Echo();
        Assert.NotEqual(before, line.World.ServerClock.ServerTimeFromClientTime(line.Now), 3);
        Assert.Equal(a, line.X());
        Assert.Equal(b, line.X(6));
    }

    [Fact]
    public void Pause_and_slow_time_stop_and_slow_the_drawn_ship()
    {
        var line = new Line(0);
        line.Arrives(line.Tick);
        line.World.TimeScale = 0.5;                          // what the session does on TimescaleUpdate
        line.Now += 0.2;
        Assert.InRange(line.X(), Flown(0.1) - 0.2f, Flown(0.1) + 0.2f);
        line.World.TimeScale = 0;
        float drawn = line.X();
        line.Now += 5;
        Assert.Equal(drawn, line.X(), 3);
    }

    [Fact]
    public void A_new_match_keeps_the_clock_and_a_new_connection_does_not()
    {
        var line = new Line(0.1);
        double offset = line.World.ServerClock.ServerTimeFromClientTime(0);
        line.World.BeginNextMission();
        Assert.True(line.World.ServerClock.Measured);
        Assert.Equal(offset, line.World.ServerClock.ServerTimeFromClientTime(0));
        line.Now += 0.05;
        line.Arrives(line.Tick);
        Assert.InRange(line.X(), Flown(0.1) - 0.5f, Flown(0.1) + 0.5f);

        line.World.Reset();
        Assert.False(line.World.ServerClock.Ready);
        line.ServerAhead = -990;                              // another server, ten seconds old
        line.World.Apply(new SetCluster { SectorId = 1, Ship = Line.Pose(9, line.Tick, default) });
        line.Arrives(line.Tick);
        Assert.Equal(0, line.X(), 3);
        line.Echo();
        line.Now += 0.05;
        line.Arrives(line.Tick);
        Assert.InRange(line.X(), Flown(0.1) - 0.5f, Flown(0.1) + 0.5f);
    }

    [Fact]
    public void The_lead_gets_the_velocity_of_the_drawn_ship()
    {
        var line = new Line(0.3);
        var hull = P985RemoteTimelineTests.Hull;
        var turning = new Ship(Remote, hull, default, new(Speed, 0, 0), Orientation.Identity) { Controls = new ControlData(1, 0, 0, 1) };
        turning.SetTurnRate(0, 1);
        line.World.Apply(new SingleShipUpdate { OidTarget = Remote, Ship = ServerShipUpdate.FromModel(Remote, turning, line.Tick) });
        line.X();
        Assert.True(line.World.TryGetRenderVelocity(Remote, out var drawn));
        var last = line.World.Ships[Remote].Latest!.Velocity;
        Assert.True((drawn - last).Length() > 1, $"{drawn} {last}");
        Assert.False(line.World.TryGetRenderVelocity(4242, out _));
        // The autopilot avoids the ship where it is drawn; a bot, which draws nothing, has the last update.
        var ship = line.World.Ships[Remote];
        line.World.CurrentMotion(ship, ship.Latest!, out var at, out var moving);
        Assert.Equal(line.X(), at.X);
        Assert.Equal(drawn, moving);
        line.World.CurrentMotion(line.World.Ships[9], ship.Latest!, out at, out _);
        Assert.Equal(ship.Latest!.Position, at);
    }

    [Fact]
    public void Drawing_and_updating_allocate_nothing_new()
    {
        var line = new Line(0.1);
        line.Arrives(line.Tick);
        var world = line.World;
        for (int i = 0; i < 200; i++) { world.TryGetRenderPose(Remote, line.Now + i * 0.001, out _, out _); world.TryGetRenderVelocity(Remote, out _); }
        long allocated;
        using (new NoGcAllocationWindow())
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10_000; i++) { world.TryGetRenderPose(Remote, line.Now + i * 1e-5, out _, out _); world.TryGetRenderVelocity(Remote, out _); }
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0, allocated);
    }

    // ---- recordings ------------------------------------------------------------------------------------------------

    [Fact]
    public void A_recording_keeps_the_round_trip_and_not_the_computers_own_clock()
    {
        string folder = Path.Combine(Path.GetTempPath(), "sc1-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var recorder = new MatchRecorder(new() { Library = new(folder), LimitBytes = 1 << 30, GameVersion = "1.2.3", Side = () => 0, MapName = "Test" });
            static byte[] Pack(params IFedMessage[] messages) => FedPacket.Pack(messages.Select(m => m.Encode()));
            recorder.Write(Pack(new MissionStageMessage { Stage = MissionStageMessage.StageStarted }));
            Thread.Sleep(120);
            uint sent = (uint)Environment.TickCount64 - 80;
            recorder.Write(Pack(new Ping { TimeClient = sent, TimeServer = 5000 }));
            recorder.Write(Pack(new Ping { TimeServer = 5001 }));
            recorder.Dispose();
            var pings = MA039MatchRecordingTests.Unpack(recorder.LastFile!).Messages
                .Where(m => BitConverter.ToUInt16(m, 2) == Ping.Fmid).Select(m => Ping.Decode(m)).ToArray();
            Assert.Equal([5000u, 5001u], pings.Select(p => p.TimeServer));
            Assert.Equal(0u, pings[1].TimeClient);
            // Around 120 - 80 ms on the recording's clock; it may be just before its start on a slow machine.
            Assert.InRange(unchecked((int)pings[0].TimeClient), 20, 2000);
            Assert.NotEqual(sent, pings[0].TimeClient);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
