using System.Security.Cryptography;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Srv = Allegiance.Server.Server;
using World = Allegiance.Core.Tests.P1166InfectionMeterTests.World;

namespace Allegiance.Core.Tests;

/// <summary>P1168b — without zombie mode, dropping, resuming, quitting, rejoining and two match changes send the
/// bytes and give the seats they did before it. This file uses nothing P1168b added, so it also runs on the commit
/// before it, where the pins were taken.</summary>
[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class P1168bReturnPinTests
{
    private const string Key = "p1168b-bot-key-for-tests";

    [SkippableTheory]
    [InlineData("plain", "BEN:0 mcp-x:1 mcp-y:1 ANN:0 | BEN:0 mcp-x:1 mcp-y:1 ANN:0 | mcp-x:1 mcp-y:1 ANN:0 BEN:0 | :0 :0 :1 :1 | :0 :1 :1 | :0 :1 :1 BEN:0 | 550856 3294782F96A983AA")]
    [InlineData("grace", "ANN:0 BEN:0 mcp-x:1 mcp-y:1 | BEN:0 mcp-x:1 mcp-y:1 ANN:0 | mcp-x:1 mcp-y:1 ANN:0 BEN:0 | :0 :0 :1 :1 | :0 :1 :1 | :0 :1 :1 BEN:0 | 567123 B615EE045C781CE9")]
    [InlineData("no defections", "ANN:0 BEN:0 mcp-x:1 mcp-y:1 | BEN:0 mcp-x:1 mcp-y:1 ANN:0 | mcp-x:1 mcp-y:1 ANN:0 BEN:0 | :0 :0 :1 :1 | :0 :1 :1 | :0 :1 :1 BEN:0 | 481592 090DD475BE71F854")]
    [InlineData("humans vs ai", "ANN:0 BEN:0 mcp-x:1 mcp-y:1 | BEN:0 mcp-x:1 mcp-y:1 ANN:0 | mcp-x:1 mcp-y:1 ANN:0 BEN:0 | :0 :0 :1 :1 | :0 :1 :1 | :0 :1 :1 BEN:0 | 481684 1A1724605CC3578A")]
    public void Zombie_mode_off_is_byte_identical(string game, string expected)
    {
        string got = Run(game);
        Assert.Equal(got, Run(game));                             // the pin itself is repeatable
        Assert.True(expected == got, got);                       // Assert.Equal shortens the text
    }

    private static string Run(string game)
    {
        using var w = new World(null, configure: c =>
        {
            c.Reconnect = new() { Enabled = game != "plain", GraceSeconds = 2 };
            c.Games[0].AllowDefections = game != "no defections";
            if (game != "humans vs ai") return;
            c.BotAuthenticationSecret = Key;
            c.Games[0].HumansVsAi = new() { HumanSide = 0, AiSide = 1 };
        });
        string seats = "";
        void Logon(int conn, string name, string key = "", uint token = 0)
        {
            w.Send(conn, new LogonRequest
            {
                CharacterName = name, CDKey = key, FedsrvVer = LogonRequest.MsgVer, CrcFileList = -1, DwCookie = uint.MaxValue,
                SteamAuthTicket = new byte[16], ResumeToken = token,
            });
            w.Tick();
        }
        void Ask(int conn, short side) { w.Send(conn, new PositionReq { SideId = side }); w.Tick(3); }
        void Drop(int conn) { w.Server.TestHandleTransportEvent(2, new ConnectionId((uint)conn), null); w.Tick(3); }
        void Seats() => seats += string.Join(' ', w.Server.Ships.OrderBy(s => s.Ship.Id).Select(s => $"{s.Ship.Name}:{s.Ship.SideId}")) + " | ";
        Ship Of(string name) => w.Server.Ships.First(s => s.Ship.Name == name).Ship;

        Logon(1, "ANN", token: 11); Ask(1, 0);
        Logon(2, "BEN", token: 12); Ask(2, 0);
        Logon(3, "mcp-x", Key); Ask(3, 1);
        Logon(4, "mcp-y", Key); Ask(4, 1);
        w.Mission.Stage = MissionStage.Started;
        int n = 0;
        foreach (string name in new[] { "ANN", "BEN", "mcp-x" })
            w.Launch(Of(name), Of("ANN").Sector!, new Vector3(4000 + 600 * n++, 3000, 3000));
        w.Tick(3);
        w.Hit(Of("ANN"), Of("mcp-x"), 0.3f);
        w.Tick(3);
        Drop(1); w.Tick(10);
        Logon(11, "ANN", token: 11); Ask(11, 1); Ask(11, 0);      // back inside the window
        Seats();
        Drop(11); w.Tick(60);
        Logon(12, "ANN", token: 11); Ask(12, -1);                 // and after it
        Seats();
        w.Send(2, new Logoff()); w.Tick(3);
        Logon(21, "BEN", token: 13); Ask(21, 1); Ask(21, 0);
        w.Send(12, new QuitSide { ShipId = Of("ANN").Id, Reason = QuitSideReason.Quit }); w.Tick(3);
        Ask(12, 1); Ask(12, 0);
        Seats();
        for (int match = 0; match < 2; match++)
        {
            w.Mission.Stage = MissionStage.Started;
            if (match == 1) Drop(21);                             // the window ends in the next match
            typeof(Srv).GetMethod("DeclareGameOver", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(w.Server, [w.Mission, (short)1, "pin"]);
            w.Tick(50);
            Seats();
        }
        Logon(22, "BEN", token: 13); Ask(22, -1);
        Seats();
        var bytes = new List<byte>();
        foreach (var p in w.Wire.OrderBy(p => p.Conn))
        {
            byte[] packet = Convert.FromHexString(p.Hex);
            // P1156b came after the pins: its list goes to logged-in bots only, in a packet of its own. All the rest must stay.
            if (packet.Length >= 4 && BitConverter.ToUInt16(packet, 2) == 224)
            {
                Assert.Equal(packet.Length - FedPacket.CrcWidth, BitConverter.ToUInt16(packet, 0));
                Assert.True(p.Conn is 3 or 4);
                Assert.Equal("humans vs ai", game);
                continue;
            }
            // GH1 came after them too: "this ship entered your sector", one guaranteed message in a packet of its own.
            if (packet.Length >= 6 && BitConverter.ToUInt16(packet, 2) == SingleShipUpdate.Fmid
                && BitConverter.ToInt16(packet, 4) == SingleShipUpdate.ArrivalTarget)
            {
                Assert.Equal(packet.Length - FedPacket.CrcWidth, BitConverter.ToUInt16(packet, 0));
                continue;
            }
            bytes.AddRange(packet);
        }
        return $"{seats}{bytes.Count} {Convert.ToHexString(SHA256.HashData(bytes.ToArray()))[..16]}";
    }
}
