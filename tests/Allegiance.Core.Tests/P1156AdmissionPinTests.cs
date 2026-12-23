using System.Security.Cryptography;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using World = Allegiance.Core.Tests.P1166InfectionMeterTests.World;

namespace Allegiance.Core.Tests;

/// <summary>P1156 — without <c>humansVsAi</c>, side admission answers with the bytes it sent before the option
/// existed. This file uses nothing P1156 added, so it also runs on the commit before it, where the pins were taken.</summary>
[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class P1156AdmissionPinTests
{
    private static readonly ushort[] Admission =
        [DelPositionReq.Fmid, JoinSide.Fmid, QuitSide.Fmid, PositionReqBroadcast.Fmid, SetTeamLeader.Fmid, SetMissionOwner.Fmid];

    [SkippableTheory]
    [InlineData(false, 1, "ANN:1 mcp-one:1 BEN:0 CAT:1 DAN:1 LATE6:0 LATE7:0 LATE8:0 LATE9:0 LATE10:1 | 1501 98785DF12FA669C0")]
    [InlineData(false, 0x7ffe, "ANN:1 mcp-one:1 BEN:0 CAT:1 DAN:1 LATE6:0 LATE7:0 LATE8:0 LATE9:0 LATE10:1 | 1150 A0ACCBA0D5008189")]
    [InlineData(true, 1, "ANN:1 mcp-one:1 BEN:1 CAT:0 DAN:1 LATE6:0 LATE7:0 LATE8:0 LATE9:0 LATE10:1 | 1501 F9EEBA211B518E64")]
    public void Option_off_admission_is_byte_identical(bool quickPlay, int imbalance, string expected)
    {
        using var w = new World(null, configure: c =>
        {
            c.QuickPlayBalance = quickPlay;
            c.SideSelectAutoSeatSeconds = 1;
            c.Games[0].MaxTeamImbalance = imbalance;
            c.Games[0].MaxPlayersPerTeam = 5;
        });
        void Logon(int conn, string name) => w.Send(conn, new LogonRequest
        {
            CharacterName = name, FedsrvVer = LogonRequest.MsgVer, CrcFileList = -1, DwCookie = uint.MaxValue, SteamAuthTicket = new byte[16],
        });
        void Ask(int conn, short side) { w.Send(conn, new PositionReq { SideId = side }); w.Tick(2); }

        Logon(1, "ANN"); Ask(1, 0);                    // explicit pick
        Logon(2, "mcp-one"); Ask(2, 1);                // a bot name
        Logon(3, "BEN"); Ask(3, -1);                   // server picks
        Logon(4, "CAT"); w.Tick(30);                   // never picks: the timer seats
        Logon(5, "DAN"); Ask(5, 7);                    // no such side
        Ask(5, 1);
        Ask(1, 1);                                     // asks a led side: pending
        var led = w.Mission.Sides[1].LeaderShipId!.Value;
        w.Send(2, new PositionAck { ShipId = w.Server.Ships.First(s => s.Ship.Name == "ANN").Ship.Id, SideId = 1, FAccepted = true });
        w.Tick(2);
        Assert.Equal("mcp-one", w.Server.Ships.First(s => s.Ship.Id == led).Ship.Name);
        w.Mission.Stage = MissionStage.Started;
        for (int i = 6; i < 12; i++) { Logon(i, "LATE" + i); Ask(i, 1); Ask(i, 0); }   // balance and capacity
        w.Mission.LockSides = true;
        Ask(3, 1);
        w.Mission.LockSides = false;
        w.Config.Games[0].AllowDefections = false;
        Ask(4, 0); Ask(4, 1);

        var bytes = new List<byte>();
        for (int conn = 1; conn < 12; conn++)
            foreach (ushort fmid in Admission)
                foreach (var m in w.SentTo(conn, fmid)) bytes.AddRange(m);
        string seats = string.Join(' ', w.Server.Ships.OrderBy(s => s.Ship.Id).Select(s => $"{s.Ship.Name}:{s.Ship.SideId}"));
        string got = $"{seats} | {bytes.Count} {Convert.ToHexString(SHA256.HashData(bytes.ToArray()))[..16]}";
        Assert.Equal(expected, got);
    }
}
