using System.Diagnostics;
using System.Text.Json;
using Allegiance.Core.Wire;

namespace RsProcessOracle;

// Authored flight/fire inputs use the shipped transports and codecs. The
// server's configured countdown and production game-over/rotation own the end.
internal sealed partial class FlightClient
{
    bool normal;
    readonly List<string> results=[];
    readonly List<string> resultPackets=[];
    readonly List<string> migrationPackets=[];
    bool capturingMigration,migrationDone;
    object? flightAtResult;
    readonly List<short> joinedShips=[];
    readonly List<int> stages=[];
    void ObserveNormalPacket(ReadOnlySpan<byte> bytes,byte[][] messages)
    {
        if(normal && messages.Any(m=>FedMessageHeader.Read(m).Fmid is GameOver.Fmid or GameOverPlayers.Fmid))
            resultPackets.Add(Program.Hex(bytes.ToArray()));
        if(normal && results.Count!=0 && !migrationDone)
        {
            capturingMigration|=messages.Any(m=>FedMessageHeader.Read(m).Fmid==MissionDef.Fmid);
            if(capturingMigration)
            {
                migrationPackets.Add(Program.Hex(bytes.ToArray()));
            }
        }
    }
    void ObserveNormal(byte[] message)
    {
        if(!normal)return;
        switch(FedMessageHeader.Read(message).Fmid)
        {
            case JoinedMission.Fmid:
                ship=JoinedMission.Decode(message).ShipId;
                joinedShips.Add(ship);
                break;
            case GameOver.Fmid:
                flightAtResult??=Receipt();
                results.Add(Program.Hex(message));
                break;
            case GameOverPlayers.Fmid:
                results.Add(Program.Hex(message));
                break;
            case MissionStageMessage.Fmid:
                stages.Add(MissionStageMessage.Decode(message).Stage);
                break;
        }
    }
    bool Rotated()
    {
        lock(gate) return results.Count>=2 && joinedShips.Count>=2 && stages.LastOrDefault(-1)==0;
    }
    object NormalReceipt()
    {
        lock(gate)return new {flight=flightAtResult??Receipt(),results,resultPackets,migrationPackets,joinedShips,stages,rotated=Rotated()};
    }
    internal static async Task<int> RunNormal(string[] args)
    {
        using var tcp=new FlightClient(new Uri(args[0])) {normal=true};
        using var ws=new FlightClient(new Uri(args[1])) {normal=true};
        using var udp=new FlightClient(new Uri(args[2])) {normal=true};
        var clients=new[]{tcp,ws,udp};
        double timeout=double.Parse(args[4],System.Globalization.CultureInfo.InvariantCulture);
        await tcp.Join("Normal TCP",0);await ws.Join("Normal WS",1);await udp.Join("Normal UDP",0);
        var watch=Stopwatch.StartNew();
        while(watch.Elapsed.TotalSeconds<timeout && !clients.All(c=>c.Rotated()))
        {
            foreach(var client in clients)
            {
                lock(client.gate)if(client.results.Count!=0)continue;
                // An initial translation clears the station, then near idle thrust while firing away
                // from the other home. This sends controls, never state output.
                client.Fly(client.Current(),watch.Elapsed.TotalSeconds,false);
            }
            await Task.Delay(50);
        }
        // The explicit fixture freezes only after the complete rotation tick.
        // Drain that tick's independent UDP lanes, including packets delivered
        // after the reliable NotStarted marker. No periodic packet is filtered.
        await Task.Delay(200);
        foreach(var client in clients)lock(client.gate)client.migrationDone=true;
        var value=new {seconds=watch.Elapsed.TotalSeconds,clients=clients.Select(c=>c.NormalReceipt()).ToArray()};
        File.WriteAllText(args[3],JsonSerializer.Serialize(value,new JsonSerializerOptions{WriteIndented=true})+"\n");
        bool pass=clients.All(c=>c.Rotated() && c.distance>1 && c.ownShots>0);
        Console.WriteLine(pass ? "PROCESS_NORMAL_CLIENT_PASS" : "PROCESS_NORMAL_CLIENT_INCOMPLETE");
        return pass ? 0 : 2;
    }
}
