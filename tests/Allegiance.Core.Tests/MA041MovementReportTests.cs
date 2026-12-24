using System.Reflection;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame.Tests;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Determinism;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Server;
using Allegiance.TestInfra;
using MA041MovementProof;
using RsOracle.State;

namespace Allegiance.Core.Tests;

/// <summary>MA041 — corrections per player and match, what surrounded them, and the one line per unusual
/// player. The pilots are the production own-ship simulator behind a simulated link, against the real
/// server and its real accept or correct step, in simulated time. The last tests prove it only watches.</summary>
[Collection("LiveNetwork")]
public sealed class MA041MovementReportTests
{
    private static readonly Vector3 Open = new(0f, 0f, 3000f);

    private static MovementReport.Player Record(MovementLab lab, LabPilot pilot) =>
        lab.Server.TestMovementReport!.Players(lab.Mission).Single(p => p.Name == pilot.Name);

    private static int Count(MovementReport.Player p, CorrectionCause cause) => p.Causes[(int)cause];

    private static MovementLab Lab(bool report = true) => new(report);

    // ── pilots that fly honestly ─────────────────────────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData("good line", 0.03, 0.0, 0.0)]
    [InlineData("600 ms", 0.30, 0.05, 0.0)]
    [InlineData("5% loss", 0.05, 0.02, 0.05)]
    [InlineData("30% loss", 0.10, 0.05, 0.30)]
    public void Honest_flight_is_not_unusual(string name, double oneWay, double jitter, double loss)
    {
        Require.Artwork();
        using var lab = Lab();
        var pilot = lab.Add(name, Open);
        pilot.Controls = t => MovementLab.Weave(t);
        (pilot.Up, pilot.Down) = (new(oneWay, jitter, loss, 11), new(oneWay, jitter, loss, 12));
        lab.Seat();
        lab.Run(60);
        var record = Record(lab, pilot);
        Assert.True(record.Judged > 100, $"judged {record.Judged}");
        Assert.False(record.Unusual);
        Assert.Equal(0, Count(record, CorrectionCause.None));
        Assert.InRange(record.DelaySum / record.Judged, 2 * oneWay - 0.05, 2 * oneWay + 0.3 + 3 * loss);   // a round trip
        if (loss is 0 or >= 0.3) Assert.Equal(loss > 0, record.Gaps > 0);        // heavy loss shows as silences
        Assert.Equal(["[movement] match 1: 1 players watched, 0 unusual"], lab.EndMatch());
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_warp_is_not_unusual()
    {
        Require.Artwork();
        using var lab = Lab();
        var warp = lab.Mission.Warps.First(w => w.Destination is not null && w.Partner() is not null);
        var sector = lab.Mission.Sectors.First(s => s.Warps.Contains(warp));
        var at = new Vector3(warp.Warp.Position![0], warp.Warp.Position[1], warp.Warp.Position[2]);
        var f = warp.Warp.Forward is { Length: 3 } v && v.Any(x => x != 0) ? new Vector3(v[0], v[1], v[2]) : new Vector3(1, 0, 0);
        var forward = f * (1f / f.Length());
        var pilot = lab.Add("Warper", at + forward * 500f, -forward, sector: sector);
        (pilot.Up, pilot.Down) = (new(0.15, seed: 3), new(0.15, seed: 4));       // still sends old poses after the jump
        lab.Seat();
        lab.Run(25);
        Assert.NotSame(sector, pilot.Ship.Sector);
        Assert.True(pilot.Clusters >= 1);
        var record = Record(lab, pilot);
        Assert.True(record.Judged > 100);
        Assert.False(record.Unusual);
        Assert.Equal(0, Count(record, CorrectionCause.None));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_collision_is_named_as_the_cause_and_is_not_unusual()
    {
        Require.Artwork();
        using var lab = Lab();
        var pilot = lab.Add("Bumper", Open, speed: 40f);
        var rock = Open + pilot.Ship.Orientation.GetForward() * 350f;
        lab.Mission.PlaceAsteroid(new(DataAsteroidIGC.Decode(new byte[DataAsteroidIGC.Size]) with
        {
            AsteroidId = 300, ClusterId = lab.Sector.Id, Radius = 150, HitPoints = 30000, Position = [rock.X, rock.Y, rock.Z],
        }), lab.Sector);
        // The own ship does not know about rocks (nor does the native client's report): it keeps pushing.
        pilot.Controls = MovementLab.FullThrottle;
        lab.Seat();
        lab.Run(20);
        var record = Record(lab, pilot);
        string line = MovementReport.Line(1, "x", record);
        Assert.True(record.Corrections > 0, line);
        Assert.Equal(record.Corrections, pilot.ResetsSent);
        Assert.True(Count(record, CorrectionCause.Collision) == record.Corrections, line);
        Assert.False(record.Unusual, line);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Docking_and_launching_is_not_unusual()
    {
        Require.Artwork();
        using var lab = Lab();
        var home = P550TestDockHome.CapLandHome(lab.Mission, 0);
        var sector = lab.Mission.Sectors[0];
        var at = new Vector3(home.Position[0], home.Position[1], home.Position[2]);
        var pilot = lab.Add("Docker", at + new Vector3(0, 900, 0), new Vector3(0, -1, 0), sector: sector);
        (pilot.Up, pilot.Down) = (new(0.15, seed: 5), new(0.15, seed: 6));
        lab.Seat();
        for (int trip = 0; trip < 3; trip++)
        {
            for (int i = 0; i < 1200 && pilot.Ship.StationId is null; i++) lab.Step();
            Assert.Equal(home.StationId, pilot.Ship.StationId);
            lab.Run(8);                                                          // a stay in the hangar is not a silence
            lab.Undock(pilot);
            lab.Run(4);
            Assert.Null(pilot.Ship.StationId);
            pilot.Sim.Seed(pilot.Ship.Position, new(0, 0, 0), Facing(at - pilot.Ship.Position), new float[3]);
        }
        var record = Record(lab, pilot);
        Assert.True(record.Judged > 60);
        Assert.False(record.Unusual, MovementReport.Line(1, "x", record));
        Assert.Equal((0, 0), (record.Gaps, Count(record, CorrectionCause.None)));
    }

    private static Orientation Facing(Vector3 to)
    {
        var o = Orientation.Identity;
        var f = to * (1f / to.Length());
        o.Set(f, MathF.Abs(f.Y) > 0.9f ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0));
        return o;
    }

    // ── pilots that do not ───────────────────────────────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(Cheat.FasterThanTheHull)]
    [InlineData(Cheat.HiddenExtraDistance)]
    [InlineData(Cheat.Jumps)]
    public void False_movement_on_a_good_line_is_unusual_with_no_known_cause(Cheat cheat)
    {
        Require.Artwork();
        using var lab = Lab();
        var honest = lab.Add("Honest", Open + new Vector3(0, 2000, 0), speed: 90f);
        var pilot = lab.Add("Pilot", Open, speed: 90f);
        honest.Controls = pilot.Controls = MovementLab.FullThrottle;
        pilot.Cheat = cheat;
        lab.Seat();
        lab.Run(60);
        var record = Record(lab, pilot);
        Assert.True(record.Unusual, MovementReport.Line(1, "x", record));
        Assert.Equal(record.Corrections, Count(record, CorrectionCause.None));
        Assert.Equal(pilot.ResetsSent, record.Corrections);                        // the count is the resets the pilot got
        Assert.False(Record(lab, honest).Unusual);
        switch (cheat)
        {
            case Cheat.FasterThanTheHull: Assert.True(record.Speed == record.Corrections && record.SpeedRatioMax > 1.2); break;
            case Cheat.HiddenExtraDistance: Assert.True(record.Travel == record.Corrections && record.Speed == 0); break;
            default: Assert.InRange(record.SizeMax, 1400, 1600); Assert.Equal(1, record.LargestBurst); break;
        }
        var lines = lab.EndMatch();
        Assert.Equal(2, lines.Length);
        Assert.Contains("player 'Pilot': unusual movement, mostly with no known cause", lines[0]);
        Assert.Contains($"corrections={record.Corrections} of {record.Judged} updates", lines[0]);
        Assert.DoesNotContain("cheat", string.Join(' ', lines), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("[movement] match 1: 2 players watched, 1 unusual", lines[1]);
        Assert.Equal(0, lab.Server.TestMovementReport!.MatchCount);              // nothing kept after the match
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_same_flight_gives_the_same_line()
    {
        Require.Artwork();
        string Fly()
        {
            using var lab = Lab();
            var pilot = lab.Add("Pilot", Open, speed: 90f);
            (pilot.Controls, pilot.Cheat) = (MovementLab.FullThrottle, Cheat.HiddenExtraDistance);
            lab.Seat();
            lab.Run(40);
            return MovementReport.Line(1, "Pilot", Record(lab, pilot));
        }
        Assert.Equal(Fly(), Fly());
    }

    // ── the pattern, call by call ────────────────────────────────────────────

    private static MovementReport.Player Fresh() => new("Someone", null!);

    private static CorrectionCause Correct(MovementReport.Player p, double now, float delay = 0.06f, float size = 40f,
        double launched = double.NegativeInfinity, PeerLink? link = null) =>
        MovementReport.Corrected(p, now, delay, size, 1f, false, true, false, launched, link);

    [Fact]
    public void A_bad_connection_can_be_unusual_and_the_line_says_so()
    {
        var p = Fresh();
        for (int i = 0; i < 12; i++)
        {
            double now = i * 10;
            MovementReport.Heard(p, now, true);
            MovementReport.Accepted(p, now, 0.1f);
            MovementReport.Heard(p, now + 1.8, true);                            // 1.8 s of silence, then a late pose
            Assert.Equal(CorrectionCause.Connection, Correct(p, now + 1.8, delay: 0.9f, link: new(400, 0.2)));
        }
        Assert.True(p.Unusual);
        string line = MovementReport.Line(4, "Someone", p);
        Assert.Contains("match 4 player 'Someone': unusual movement, mostly while the connection was bad", line);
        Assert.Contains("bad connection=12 no known cause=0", line);
        Assert.Contains("delay mean=500ms at corrections=900ms max=900ms", line);
        Assert.Contains("loss at corrections mean=20.0% max=20.0%", line);
        Assert.Contains("longest=8.2s", line);
    }

    [Fact]
    public void Each_cause_has_its_window_and_the_first_that_fits_wins()
    {
        var p = Fresh();
        Assert.Equal(CorrectionCause.None, Correct(p, 100));
        MovementReport.Repositioned(p, 110);
        Assert.Equal(CorrectionCause.Launch, Correct(p, 111, launched: 110));
        Assert.Equal(CorrectionCause.Warp, Correct(p, 111));
        Assert.Equal(CorrectionCause.None, Correct(p, 112.1));
        p.CollidedAt = 120;
        Assert.Equal(CorrectionCause.Collision, Correct(p, 121.4));
        Assert.Equal(CorrectionCause.None, Correct(p, 121.6));
        Assert.Equal(CorrectionCause.Connection, Correct(p, 130, delay: 0.5f));
        Assert.Equal(CorrectionCause.None, Correct(p, 131.1));
    }

    [Fact]
    public void Bursts_and_answers_are_measured()
    {
        var p = Fresh();
        for (int i = 0; i < 6; i++)
        {
            double now = 50 + i * 0.5;
            MovementReport.Heard(p, now, true);
            Correct(p, now);
            MovementReport.Heard(p, now + 0.15, false);                          // still the old cookie: not an answer
            MovementReport.Heard(p, now + 0.3, true);
        }
        Correct(p, 90);
        for (int i = 0; i < 30; i++) { p.CollidedAt = 100 + i * 0.3; Correct(p, 100 + i * 0.3); }      // pinned to a rock
        Assert.Equal((2, 6), (p.Bursts, p.LargestBurst));
        Assert.Equal(2.5, p.LargestBurstSeconds, 6);
        Assert.Equal(6, p.Answers);
        Assert.Equal(0.3, p.AnswerMax, 6);
        Assert.False(p.Unusual);                                                 // seven is too few to name anybody
    }

    [Fact]
    public void A_broken_pose_does_not_break_the_numbers()
    {
        var p = Fresh();
        MovementReport.Corrected(p, 10, 0.1f, float.NaN, float.PositiveInfinity, true, true, true, double.NegativeInfinity, null);
        Correct(p, 20, size: 30);
        string line = MovementReport.Line(1, "x", p);
        Assert.Contains("size mean=30m max=30m", line);
        Assert.DoesNotContain("NaN", line);
        Assert.DoesNotContain("∞", line);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_player_who_reconnects_continues_the_same_record()
    {
        Require.Artwork();
        using var lab = Lab();
        var report = new MovementReport();
        var ship = lab.Add("x", Open).Ship;
        var first = report.For(null, lab.Mission, ship, "Vela");
        MovementReport.Heard(first, 10, true);
        var again = report.For(null, lab.Mission, ship, "vela");
        Assert.Same(first, again);
        MovementReport.Heard(again, 60, true);
        Assert.Equal(0, again.Gaps);                                             // the time away is not a silence
        Assert.Same(again, report.For(again, lab.Mission, ship, "vela"));
        report.End(lab.Mission, 1, name => name);
        Assert.NotSame(again, report.For(again, lab.Mission, ship, "vela"));     // a closed record is never written to
    }

    // ── option and transport ─────────────────────────────────────────────────

    [Fact]
    public void The_option_is_off_by_default_and_reads_from_server_json()
    {
        Assert.False(new ServerConfig().MovementReport);
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{\"movementReport\":true}");
            Assert.True(ServerConfigLoader.Load(path, []).MovementReport);
        }
        finally { File.Delete(path); }
    }

    private sealed class Site : ITransportSite
    {
        public readonly TaskCompletionSource<ConnectionId> Joined = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void OnPeerJoined(ConnectionId id, string name) => Joined.TrySetResult(id);
        public void OnPeerLeft(ConnectionId id) { }
        public void OnSessionLost() { }
        public void OnReceive(ConnectionId from, ReadOnlySpan<byte> data) { }
    }

    [Fact]
    public async Task Udp_measures_the_link_of_one_peer_and_tcp_says_it_cannot()
    {
        var site = new Site();
        using var host = new UdpTransport(site);
        host.Host(0);
        using var client = new UdpTransport(new Site());
        client.Join("127.0.0.1", host.BoundPort, "link");
        var peer = await site.Joined.Task.WaitAsync(TimeSpan.FromSeconds(10));
        for (int i = 0; i < 20; i++) { host.Send(peer, new byte[64], true); await Task.Delay(5); }
        IServerTransport server = host;
        var link = server.PeerLink(peer);
        Assert.NotNull(link);
        Assert.True(link.Value.RoundTripMs > 0 && link.Value.Loss is >= 0 and <= 1);
        Assert.Null(server.PeerLink(new ConnectionId(987654)));
        var tcp = new TcpTransport(new Site());
        Assert.Null(((IServerTransport)tcp).PeerLink(peer));
    }

    // ── nothing changes ──────────────────────────────────────────────────────

    private static (string World, string Packets, long Count) Fly(bool report)
    {
        using var lab = Lab(report);
        using var packets = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var world = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var frames = new List<string>();
        lab.Published = (peer, bytes, key, guaranteed) =>
        { lock (frames) frames.Add($"{peer} {key} {guaranteed} {Convert.ToHexString(SHA256.HashData(bytes))}"); };
        Cheat[] cheats = [Cheat.None, Cheat.FasterThanTheHull, Cheat.HiddenExtraDistance, Cheat.Jumps];
        for (int i = 0; i < 12; i++)
        {
            int slot = i;
            var p = lab.Add($"P{i}", Open + new Vector3(0, i * 40, 0), side: (short)(i % 2), speed: 100f);   // close: they bump too
            p.Controls = i % 2 == 0 ? MovementLab.FullThrottle : t => MovementLab.Weave(t, slot);
            p.Cheat = cheats[i % 4];
            p.CheatFrom = 2;
            (p.Up, p.Down) = (new(0.05, 0.03, 0.05, i), new(0.05, 0.03, 0.05, 50 + i));
        }
        lab.Seat();
        long count = 0;
        for (int tick = 0; tick < 400; tick++)
        {
            lab.Step();
            lab.Server.FlushBroadcastSnapshots();
            var canon = new CanonicalBytes();
            StateCanon.WriteWorld(canon, StateCanon.OrderMissions([lab.Mission]), HashFamilies.Whole, null);
            var (a, b, c, d) = StateCanon.Digest(canon);
            world.AppendData(System.Text.Encoding.ASCII.GetBytes($"{a:x}{b:x}{c:x}{d:x}"));
            foreach (string frame in frames) packets.AppendData(System.Text.Encoding.ASCII.GetBytes(frame));   // in sent order
            count += frames.Count;
            frames.Clear();
        }
        if (report) Assert.True(lab.Server.TestMovementReport!.Players(lab.Mission).Sum(p => p.Corrections) > 20);
        else Assert.Null(lab.Server.TestMovementReport);
        return (Convert.ToHexString(world.GetHashAndReset()), Convert.ToHexString(packets.GetHashAndReset()), count);
    }

    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Live")]
    [SkippableFact]
    public void State_of_every_tick_and_every_packet_in_order_are_the_same_with_the_report_on()
    {
        Require.Artwork();
        var off = Fly(false);
        var on = Fly(true);
        Assert.True(off.Count > 1000);
        Assert.Equal(off, on);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Tick_hashes_are_the_same_with_the_report_on()
    {
        Require.Artwork();
        string dir = Path.Combine(Path.GetTempPath(), $"ma041-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var off = StateHashScenario.Run(new() { DrainPerTick = true }, Path.Combine(dir, "off.alj"));
            var on = StateHashScenario.Run(new() { MovementReport = true, DrainPerTick = true }, Path.Combine(dir, "on.alj"));
            Assert.True(off.StateRecords > 0 && off.OfferRecords > 0);
            Assert.Equal(off.HashRecords, on.HashRecords);
            Assert.Equal((off.CaptureDigest, off.WorldDigest), (on.CaptureDigest, on.WorldDigest));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Watching_a_normal_update_allocates_nothing()
    {
        Require.Artwork();
        using var lab = Lab();
        var ship = lab.Add("x", Open).Ship;
        var report = new MovementReport();
        var p = report.For(null, lab.Mission, ship, "x");
        long Measure()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                p = report.For(p, lab.Mission, ship, "x");
                MovementReport.Heard(p, i, true);
                MovementReport.Accepted(p, i, 0.1f);
                MovementReport.Corrected(p, i, 0.1f, 30f, 1f, false, true, false, 0, new PeerLink(50, 0.01));
                report.Collided(ship, i);
            }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Measure();
        long allocated;
        using (new NoGcAllocationWindow()) allocated = Measure();
        Assert.Equal(0, allocated);
    }
}
