using System.Collections;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Srv = Allegiance.Server.Server;

namespace RsSocialOracle;

/// <summary>
/// Cost note (report only): the chat fan-out, a whisper and one ballot
/// create+resolve per iteration, at the script's player count, measured in the
/// oracle's Debug build against the unchanged production dispatch.
/// </summary>
internal static class Bench
{
    public static int Run(string scriptPath, TextWriter stdout)
    {
        JsonNode root = Program.Parse(scriptPath);
        JsonNode config = root["config"]!;
        uint players = root["players"]?.GetValue<uint>() ?? 1;
        using var server = Program.Boot(config);
        var capture = new Program.Capture();
        capture.Attach(server);
        for (uint index = 0; index < players; index++)
        {
            uint peer = 100 + index;
            var since = (Dictionary<ConnectionId, long>)Program.Get(server, "_preLogonSinceMs")!;
            since[new ConnectionId(peer)] = Environment.TickCount64;
            Program.Dispatch(server, peer, new LogonRequest
            {
                CharacterName = $"Pilot{peer}",
                FedsrvVer = LogonRequest.MsgVer,
                Time = 100,
                DwCookie = uint.MaxValue,
                CrcFileList = -1,
            }.Encode());
            Program.Dispatch(server, peer,
                new PositionReq { SideId = (short)(index % 2) }.Encode());
        }
        Program.Call(server, "AdvanceSideSelection", 0.0);
        var mission = server.Missions[0];
        var chatAll = Chat(server, 100, 0, -1, "hello team");
        var whisperTarget = players > 1 ? ShipIdOf(server, 101) : ShipIdOf(server, 100);
        var whisper = Chat(server, 100, 6, whisperTarget, "psst");
        var resign = Chat(server, 100, 5, -1, "#resign");
        const int iterations = 500;

        capture.Packets.Clear();
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
        {
            capture.Packets.Clear();
            Program.Dispatch(server, 100, chatAll);
        }
        double fanUs = clock.Elapsed.TotalMilliseconds * 1000 / iterations;
        int fanPackets = capture.Packets.Count;
        clock.Restart();
        for (int i = 0; i < iterations; i++)
        {
            capture.Packets.Clear();
            Program.Dispatch(server, 100, whisper);
        }
        double whisperUs = clock.Elapsed.TotalMilliseconds * 1000 / iterations;
        int whisperPackets = capture.Packets.Count;
        // Ballot: a consume-then-tick pair (the ballot resolves on the expiry
        // pass with a far-future clock).
        clock.Restart();
        for (int i = 0; i < iterations; i++)
        {
            capture.Packets.Clear();
            Program.Dispatch(server, 100, resign);
            if (players > 1)
                Program.Dispatch(server, 101, new Vote
                {
                    BallotId = (short)i,
                    Agree = false,
                }.Encode());
            double expiry = 1e6 + i;
            Program.Call(server, "ResolveBallots", mission, expiry);
        }
        double ballotUs = clock.Elapsed.TotalMilliseconds * 1000 / iterations;
        int ballotPackets = capture.Packets.Count;
        // The dropped chat steady state: exhaust the budget, then time it.
        int cost = (int)(Program.Get(server, "_chatBudgetCost")!);
        int max = (int)(Program.Get(server, "_chatBudgetMax")!);
        int exhaust = max / Math.Max(1, cost) + 2;
        for (int i = 0; i < exhaust; i++)
        {
            capture.Packets.Clear();
            Program.Dispatch(server, 100, chatAll);
        }
        clock.Restart();
        for (int i = 0; i < iterations; i++)
        {
            capture.Packets.Clear();
            Program.Dispatch(server, 100, chatAll);
        }
        double droppedUs = clock.Elapsed.TotalMilliseconds * 1000 / iterations;
        int droppedPackets = capture.Packets.Count;
        stdout.Write(Program.Print(new JsonObject
        {
            ["players"] = players,
            ["iterations"] = iterations,
            ["fanOutPackets"] = fanPackets,
            ["fanOutMicroseconds"] = fanUs,
            ["whisperPackets"] = whisperPackets,
            ["whisperMicroseconds"] = whisperUs,
            ["ballotPackets"] = ballotPackets,
            ["ballotMicroseconds"] = ballotUs,
            ["droppedPackets"] = droppedPackets,
            ["droppedMicroseconds"] = droppedUs,
        }));
        stdout.Flush();
        return 0;
    }

    private static byte[] Chat(Srv server, uint peer, int target, int recipient, string text) =>
        new ChatMessage
        {
            Message = text,
            Cd = new ChatData
            {
                SidSender = ShipIdOf(server, peer),
                ChatTarget = target,
                OidRecipient = (short)recipient,
                VoiceOver = -1,
                CommandID = -1,
            },
        }.Encode();

    private static short ShipIdOf(Srv server, uint peer)
    {
        var ships = (IDictionary)Program.Get(server, "_peerShips")!;
        object live = ships[new ConnectionId(peer)]!;
        object ship = live.GetType().GetProperty("Ship", Program.F)!.GetValue(live)!;
        return (short)ship.GetType().GetProperty("Id", Program.F)!.GetValue(ship)!;
    }
}
