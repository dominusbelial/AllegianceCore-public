using System.Buffers.Binary;
using System.Text;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using World = Allegiance.Core.Tests.P1166InfectionMeterTests.World;

namespace Allegiance.Core.Tests;

/// <summary>MA-018B — the logon answer says how long the server holds a lost ship: the block itself, and who gets it.</summary>
[Collection("LiveNetwork")]
public sealed class MA018BReconnectOfferTests
{
    private static byte[] Ack(uint? grace, string? name = "PILOT") => new LogonAck
    { CharNameOrFailureReason = name, FValidated = true, ShipID = 7, TimeServer = 2, ReconnectGraceMs = grace }.Encode();

    private static LogonRequest Logon(string name, uint token, string? password = null) => new()
    { CharacterName = name, FedsrvVer = LogonRequest.MsgVer, DwCookie = uint.MaxValue, CrcFileList = -1, ResumeToken = token, MissionPassword = password };

    [Theory]
    [InlineData("PILOT")]
    [InlineData("")]
    [InlineData(null)]
    public void The_number_goes_behind_everything_and_nothing_before_it_moves(string? name)
    {
        byte[] plain = Ack(null, name), with = Ack(5000, name);
        Assert.Equal(plain.Length + 12, with.Length);
        Assert.Equal(plain[2..], with[2..plain.Length]);   // only the message length differs
        Assert.Equal("4D413138" + "04000000" + "88130000", Convert.ToHexString(with[plain.Length..]));
        Assert.Null(LogonAck.Decode(plain).ReconnectGraceMs);
        var back = LogonAck.Decode(with);
        Assert.Equal((name, 5000u, (short)7, null), (back.CharNameOrFailureReason, back.ReconnectGraceMs, back.ShipID, back.Terms));
        Assert.Contains(FedMessageDumper.DumpPacket(FedPacket.Pack([with])), l => l.Contains("reconnectGraceMs=5000"));
    }

    /// <summary>Native reads the name at its offset and the fixed fields (<c>clintlib/appmsg.cpp:34-67</c>); a client from
    /// before this block also walks the tagged blocks for the one it knows.</summary>
    [Fact]
    public void Older_clients_read_the_same_answer()
    {
        byte[] with = Ack(20_000);
        int ib = BinaryPrimitives.ReadUInt16LittleEndian(with.AsSpan(4));
        Assert.Equal("PILOT", Encoding.Latin1.GetString(with, ib, Array.IndexOf(with, (byte)0, ib) - ib));
        Assert.Equal((2u, (short)7, (byte)1), (BinaryPrimitives.ReadUInt32LittleEndian(with.AsSpan(8)), BinaryPrimitives.ReadInt16LittleEndian(with.AsSpan(12)), with[14]));
        Assert.Equal(with.Length, BinaryPrimitives.ReadUInt16LittleEndian(with));   // so the next message in the packet is found
        Assert.Null(GameTerms.Find(with, ib + BinaryPrimitives.ReadUInt16LittleEndian(with.AsSpan(6))));
    }

    [Theory]
    [InlineData("4D41313804000000", null)]                    // cut off
    [InlineData("4D41313803000000881300", null)]              // too short
    [InlineData("4D41313800000000", null)]
    [InlineData("4D413138FFFFFFFF88130000", null)]            // a length past the end
    [InlineData("4D4131380400000000000000", null)]            // no time at all
    [InlineData("4D41313804000000E1930400", null)]            // 300,001 ms: no server can be set to that
    [InlineData("4D41313804000000E0930400", 300_000u)]
    [InlineData("4D413138060000008813000001FF", 5000u)]       // a later build says more
    [InlineData("58595A390100000000" + "4D4131380400000088130000", 5000u)]   // behind a block nobody knows
    public void Only_a_sensible_number_counts(string tail, uint? expected)
    {
        byte[] message = [.. Ack(null), .. Convert.FromHexString(tail)];
        BinaryPrimitives.WriteUInt16LittleEndian(message, (ushort)message.Length);
        var ack = LogonAck.Decode(message);
        Assert.Equal(("PILOT", expected), (ack.CharNameOrFailureReason, ack.ReconnectGraceMs));
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(null, 77u, null)]        // the default setting
    [InlineData(5.0, 0u, null)]          // a client that cannot come back
    [InlineData(5.0, 77u, 5000u)]
    [InlineData(20.0, 77u, 20_000u)]
    [InlineData(0.25, 77u, 250u)]
    public void The_server_offers_its_own_time_to_a_player_who_can_use_it(double? grace, uint token, uint? expected)
    {
        using var w = new World(null, configure: c => c.Reconnect = new() { Enabled = grace is not null, GraceSeconds = grace ?? 5 });
        w.Send(1, Logon("PILOT", token));
        byte[] sent = w.SentTo(1, LogonAck.Fmid).Single();
        var ack = LogonAck.Decode(sent);
        Assert.True(ack.FValidated);
        Assert.Equal(expected, ack.ReconnectGraceMs);
        // Without an offer: byte for byte the answer as it was, 20 fixed bytes and the name.
        if (expected is null) Assert.Equal(20 + ack.CharNameOrFailureReason!.Length + 1, sent.Length);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void No_offer_with_a_wrong_password_a_taken_name_or_an_old_version()
    {
        using var w = new World(null, configure: c => { c.Reconnect = new() { Enabled = true }; c.Games[0].Password = "secret"; });
        w.Send(1, Logon("PILOT", 77, "wrong"));
        w.Send(2, Logon("PILOT", 78, "secret"));
        w.Send(3, Logon("PILOT", 79, "secret"));
        var old = Logon("OLD", 80, "secret");
        old.FedsrvVer = 1;
        w.Send(4, old);
        LogonAck Answer(int conn) => LogonAck.Decode(w.SentTo(conn, LogonAck.Fmid).Single());
        Assert.Equal((true, null), (Answer(1).FValidated, Answer(1).ReconnectGraceMs));   // refused by the mission right after
        Assert.Equal(DelPositionReqReason.BadPassword, DelPositionReq.Decode(w.SentTo(1, DelPositionReq.Fmid).Single()).Reason);
        Assert.Equal((true, 5000u), (Answer(2).FValidated, Answer(2).ReconnectGraceMs));
        Assert.Equal((false, null), (Answer(3).FValidated, Answer(3).ReconnectGraceMs));
        Assert.Equal((false, null), (Answer(4).FValidated, Answer(4).ReconnectGraceMs));
    }

    /// <summary>Every online player now sends a token, so a stranger who takes a held name has one too.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void No_token_reaches_the_log_and_a_return_is_offered_the_time_again(bool enabled)
    {
        const uint mine = 0xA1B2C3D4, stranger = 0xE5F60718;
        var before = Console.Out;
        using var log = new StringWriter();
        Console.SetOut(TextWriter.Synchronized(log));
        try
        {
            using var w = new World(null, configure: c => c.Reconnect = new() { Enabled = enabled, GraceSeconds = 30 });
            w.Send(1, Logon("PILOT", mine));
            short id = LogonAck.Decode(w.SentTo(1, LogonAck.Fmid)[^1]).ShipID;
            w.Send(1, new PositionReq { SideId = 0 });
            for (int i = 0; i < 400 && w.Server.Ships.All(s => s.Ship.Id != id); i++) w.Tick();
            w.Server.TestHandleTransportEvent(2, new ConnectionId(1), null);
            w.Tick(3);
            Assert.Equal(enabled ? 1 : 0, w.Server.ReconnectParkedShipCount);
            w.Send(2, Logon("PILOT", stranger));
            w.Server.TestHandleTransportEvent(2, new ConnectionId(2), null);
            w.Tick(3);
            w.Send(3, Logon("PILOT", mine));
            var back = LogonAck.Decode(w.SentTo(3, LogonAck.Fmid)[^1]);
            Assert.Equal(enabled, back.ShipID == id);
            Assert.Equal(enabled ? 30_000u : null, back.ReconnectGraceMs);
        }
        finally { Console.SetOut(before); }
        string text = log.ToString();
        if (enabled) Assert.Contains("(claim tag ", text);
        foreach (uint token in new[] { mine, stranger })
        {
            Assert.DoesNotContain(token.ToString("X8"), text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(token.ToString(), text);
            Assert.DoesNotContain(unchecked((int)token).ToString(), text);
        }
    }
}
