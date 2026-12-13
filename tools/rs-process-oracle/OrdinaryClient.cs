using System.Diagnostics;
using System.Text.Json;
using Allegiance.Core.Wire;
namespace RsProcessOracle;

// Ordinary protocol only: logon/side select, ready/start, undock, controls.
// No server fixture launch, injected stage, damage or outbound packet feed.
internal sealed partial class FlightClient
{
    async Task Until(Func<bool> condition,int seconds=30)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        while(true) {
            lock(gate) {if(failure is {} error)throw error;if(lost)throw new IOException("ordinary transport lost");if(condition())return;}
            await Task.Delay(5,timeout.Token);
        }
    }
    async Task JoinOrdinary(string name,short side,uint missionCookie,string? password)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await transport.JoinAsync(uri.Host,(ushort)uri.Port,name,timeout.Token);
        Send(new LogonRequest {CharacterName=name,ZoneTicket=[],FedsrvVer=LogonRequest.MsgVer,DwCookie=missionCookie,
            MissionPassword=password,CrcFileList=-1,Time=100,ResumeToken=(uint)(0x69b00000+side)});
        await Until(()=>ship>=0);
        Send(new PositionReq {SideId=side});
        await Until(()=>counts.GetValueOrDefault(GameState.Fmid)>0);
    }
    internal static async Task<int> RunOrdinary(string[] args)
    {
        using var tcp=new FlightClient(new Uri(args[0])) {normal=true};
        using var ws=new FlightClient(new Uri(args[1])) {normal=true};
        double seconds=double.Parse(args[3],System.Globalization.CultureInfo.InvariantCulture);
        uint missionCookie=args.Length>4 ? uint.Parse(args[4]) : uint.MaxValue;
        string? password=args.Length>5 ? args[5] : null;
        await tcp.JoinOrdinary("Ordinary TCP",0,missionCookie,password);
        await ws.JoinOrdinary("Ordinary WS",1,missionCookie,password);
        tcp.Send(new PlayerReady {ShipId=tcp.ship,FReady=true});
        ws.Send(new PlayerReady {ShipId=ws.ship,FReady=true});
        tcp.Send(new StartGame());
        await tcp.Until(()=>tcp.stages.Contains(2));await ws.Until(()=>ws.stages.Contains(2));
        tcp.Send(new Docked {StationId=-1});ws.Send(new Docked {StationId=-1});
        await tcp.Until(()=>tcp.cookie>=2 && tcp.pose is not null);await ws.Until(()=>ws.cookie>=2 && ws.pose is not null);
        var watch=Stopwatch.StartNew();
        while(watch.Elapsed.TotalSeconds<seconds) {
            tcp.Fly(tcp.Current(),watch.Elapsed.TotalSeconds,false);
            ws.Fly(ws.Current(),watch.Elapsed.TotalSeconds,false);
            await Task.Delay(50);
        }
        var result=new {seconds=watch.Elapsed.TotalSeconds,configured=true,stages=new[]{tcp.stages.ToArray(),ws.stages.ToArray()},clients=new[]{tcp.Receipt(),ws.Receipt()}};
        File.WriteAllText(args[2],JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true})+"\n");
        bool pass=tcp.distance>1 && ws.distance>1 && tcp.ownShots>0 && ws.ownShots>0;
        Console.WriteLine(pass ? "PROCESS_ORDINARY_CLIENT_PASS" : "PROCESS_ORDINARY_CLIENT_INCOMPLETE");
        return pass ? 0 : 2;
    }
}
