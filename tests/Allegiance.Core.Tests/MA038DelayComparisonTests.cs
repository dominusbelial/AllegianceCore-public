using Allegiance.Core.Collision;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using MA038DelayComparison;

namespace Allegiance.Core.Tests;

using Carrier = MA038DelayComparison.Transport;      // Allegiance.Core.Transport is a namespace

/// <summary>MA038 — the comparison itself: both ways of drawing get the same flight over the same line, the lines do what
/// they are said to do, and the measures say what is known without them.</summary>
[Collection("LiveNetwork")]
public sealed class MA038DelayComparisonTests
{
    private static readonly Lazy<FlightTape> Flight = new(() => FlightTape.Record(38, 12, 2));
    private static Setting Line(double delay, double loss, Carrier transport) => new(delay, loss, 0.02, transport);

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_same_seed_gives_the_same_flight_and_the_same_numbers()
    {
        Require.Artwork();
        var again = FlightTape.Record(38, 12, 2);
        for (int ship = 0; ship < 2; ship++) Assert.Equal(Flight.Value.Position[ship], again.Position[ship]);
        var line = Line(0.06, 0.05, Carrier.Tcp);
        foreach (var method in Enum.GetValues<Method>())
        {
            var first = Comparison.Measure(Flight.Value, Comparison.Draw(Flight.Value, line, method, 7).Frames);
            Assert.Equal(first, Comparison.Measure(again, Comparison.Draw(again, line, method, 7).Frames));
        }
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Tcp_delivers_everything_in_order_and_udp_drops_lost_and_overtaken_poses()
    {
        Require.Artwork();
        var tape = Flight.Value;
        var tcp = Link.Deliver(tape, Line(0.06, 0.05, Carrier.Tcp), 7);
        static bool Echo(TapePacket p) => BitConverter.ToUInt16(FedPacket.Unpack(p.Bytes).First(), 2) == Ping.Fmid
            && Ping.Decode(FedPacket.Unpack(p.Bytes).First()).TimeClient != 0;
        Assert.Equal(tape.Packets, tcp.Select(a => a.Packet).Where(p => !Echo(p)));
        Assert.InRange(tcp.Count(a => Echo(a.Packet)), 2, 4);          // 18 s, one ping every 6
        Assert.Equal(tcp.Select(a => a.At).Order(), tcp.Select(a => a.At));
        Assert.All(tcp.Where(a => a.Packet.Sent >= tape.Start), a => Assert.True(a.At >= a.Packet.Sent + 0.06));
        Assert.Contains(tcp, a => a.Packet.Sent >= tape.Start && a.At > a.Packet.Sent + 0.06 + 0.02 + 0.1);      // one was sent again

        // More jitter than the time between two ticks, so packets do overtake each other.
        var udp = Link.Deliver(tape, new(0.06, 0.05, 0.12, Carrier.Udp), 7);
        Assert.InRange(udp.Count, 1, tape.Packets.Count - 1);
        foreach (var key in udp.Where(a => a.Packet.Key != 0).GroupBy(a => a.Packet.Key))
            Assert.Equal(key.Select(a => a.Packet.Sent).Order(), key.Select(a => a.Packet.Sent));
        int Reliable(IEnumerable<TapePacket> packets) => packets.Count(p => p.Key == 0 || p.Guaranteed);
        Assert.Equal(Reliable(tape.Packets), Reliable(udp.Select(a => a.Packet).Where(p => !Echo(p))));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_perfect_line_shows_the_ship_where_it_is_and_the_timeline_shows_it_late()
    {
        Require.Artwork();
        var tape = Flight.Value;
        var perfect = new Setting(0, 0, 0, Carrier.Tcp);
        Result Of(Method method, Setting line, int[]? ships = null) => Comparison.Measure(tape, Comparison.Draw(tape, line, method, 7).Frames, ships);
        var off = Of(Method.Off, perfect);
        Assert.InRange(off.ErrorMedian, 0, 1);
        Assert.Equal(0, off.TimelinePercent);
        Assert.True(off.TurnsSeen > 0);
        // The target comes every tick, so nearly every frame is the timeline's, and it is drawn at least MinDelay late.
        var on = Of(Method.On, perfect, [0]);
        Assert.True(on.TimelinePercent > 90, $"{on.TimelinePercent}");
        Assert.InRange(on.BehindMs, 50, 150);
        // The line's delay shows in the old way only (SC1).
        var slow = new Setting(0.2, 0, 0, Carrier.Tcp);
        Assert.InRange(Of(Method.Arrival, slow).BehindMs - Of(Method.Arrival, perfect).BehindMs, 180, 220);
        Assert.InRange(Of(Method.Off, slow).BehindMs, -40, 40);
        // Half of what the two ways differ stays (native's "assume lag evenly split").
        Assert.InRange(Of(Method.Off, new(0.2, 0, 0, Carrier.Tcp, Up: 0.04)).BehindMs, 40, 120);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_measures_find_a_known_delay_and_a_known_jump()
    {
        Require.Artwork();
        var tape = Flight.Value;
        const double late = 0.1;
        Drawn[][] Frames(int jumpAt) => [.. tape.Ids.Select((_, ship) => Enumerable.Range(0, 17 * 60).Select(f =>
        {
            double now = tape.Start + f / 60d;
            var at = tape.PositionAt(ship, now - late);
            if (ship == 0 && f == jumpAt) at += new Vector3(0, 0, 40);
            return new Drawn(now, at, tape.NoseAt(ship, now - late), false, true);
        }).ToArray())];
        var smooth = Comparison.Measure(tape, Frames(-1));
        Assert.Equal(late * 1000, smooth.BehindMs, 6);
        Assert.InRange(smooth.OffPathP95, 0, 0.01);
        Assert.InRange(smooth.LargestStep, 0.5, 4);             // 120 m/s is 2 m a frame
        Assert.Equal(0, smooth.JumpsPerMinute);
        Assert.InRange(smooth.TurnLateMedian, late * 1000 - 20, late * 1000 + 20);
        var jumped = Comparison.Measure(tape, Frames(10 * 60));
        Assert.InRange(jumped.LargestStep, 38, 44);
        Assert.True(jumped.JumpsPerMinute > 0);
        // Out of sight is not a jump and not an error.
        var hidden = Frames(10 * 60);
        hidden[0][10 * 60] = hidden[0][10 * 60] with { Seen = false };
        Assert.Equal(smooth.LargestStep, Comparison.Measure(tape, hidden).LargestStep, 1);
    }
}
