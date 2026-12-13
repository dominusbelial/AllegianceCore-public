using System.Collections;
using System.Text.Json.Nodes;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace RsProcessOracle;

// Inputs and reflection only: production owns every admission/ready/budget,
// countdown, auto-next-match selection and TiDi calculation.
internal static class ConfiguredPolicy
{
    private static IEnumerable<DictionaryEntry> Entries(IDictionary map)
    {
        foreach(DictionaryEntry row in map) yield return row;
    }
    internal static int Run(string script)
    {
        var root=JsonNode.Parse(File.ReadAllText(script))!;
        Program.Configured=true;
        Program.ConfigPath=root["config"]!.GetValue<string>();
        var stdout=Console.Out;Console.SetOut(TextWriter.Null);
        try
        {
            using var server=Program.Boot(Program.ConfigPath);
            var packets=new JsonArray();
            Program.Set(server,"_testSendCapture",new Action<ConnectionId,byte[]>((peer,bytes)=>
            {
                // Complete H55/TiDi frames only. The independent admission and
                // periodic-world proofs retain their own complete families.
                if(FedPacket.Unpack(bytes).All(m=>FedMessageHeader.Read(m).Fmid is 23 or 35 or 37 or 14 or 45 or 46 or 47 or 128 or 991))
                    packets.Add(new JsonObject {["peer"]=peer.Value,["hex"]=Program.Hex(bytes)});
            }));
            var rows=new JsonArray();
            var mission=server.Missions.Single();
            var next=((Allegiance.Server.ServerConfig)Program.Get(server,"_config")!).LiveSettings?.AutoNextMatch ?? new Allegiance.Server.AutoNextMatchConfig();
            int step=0;
            void Dispatch(uint peer,IFedMessage message)=>Program.Call(server,"TestProcessDatagram",new ConnectionId(peer),FedPacket.Pack([message.Encode()]));
            foreach(var action in root["steps"]!.AsArray())
            {
                packets.Clear();var op=action!["op"]!.GetValue<string>();uint peer=action["peer"]?.GetValue<uint>()??1;
                double now=(action["nowMs"]?.GetValue<double>()??0)/1000.0;Program.Set(server,"_simNow",now);
                switch(op)
                {
                    case "admit":
                        var since=(Dictionary<ConnectionId,long>)Program.Get(server,"_preLogonSinceMs")!;since[new ConnectionId(peer)]=Environment.TickCount64;
                        Dispatch(peer,new LogonRequest{CharacterName=action["name"]!.GetValue<string>(),FedsrvVer=LogonRequest.MsgVer,DwCookie=uint.MaxValue,CrcFileList=-1});
                        Dispatch(peer,new PositionReq{SideId=(short)action["side"]!.GetValue<int>()});
                        Program.Call(server,"AdvanceSideSelection",now);
                        packets.Clear();break;
                    case "ready":Dispatch(peer,new PlayerReady{ShipId=-1,FReady=action["value"]!.GetValue<bool>()});break;
                    case "force":Dispatch(peer,new ForceTeamReady{SideId=(short)action["side"]!.GetValue<int>(),FForceReady=action["value"]!.GetValue<bool>()});break;
                    case "start":Dispatch(peer,new StartGame());break;
                    case "chat":Dispatch(peer,new ChatMessage{Message=action["text"]!.GetValue<string>(),Cd=new ChatData{SidSender=-1,ChatTarget=action["target"]?.GetValue<int>()??0,OidRecipient=-1,VoiceOver=-1,CommandID=-1},OidTarget=-1,OtTarget=-1});break;
                    case "tick":
                        Program.Set(server,"_loopIterations",action["tickIndex"]?.GetValue<long>()??1L);
                        Program.Set(server,"_simNow",now-(double)Program.Get(server,"_period")!*(double)Program.Get(server,"_timeScale")!);
                        server.TickSim();Program.Call(server,"FlushBroadcastSnapshots");break;
                    case "cost":Program.Call(server,"ObserveTimeDilation",action["cost"]!.GetValue<double>(),action["wall"]!.GetValue<double>());break;
                    case "manual":Program.Call(server,"SetTimeScale",action["scale"]!.GetValue<double>());break;
                    default:throw new InvalidDataException(op);
                }
                var budgets=new JsonArray();
                foreach(DictionaryEntry row in Entries((IDictionary)Program.Get(server,"_chatBudgets")!).OrderBy(e=>((ConnectionId)e.Key).Value))
                    budgets.Add(new JsonObject{["peer"]=((ConnectionId)row.Key).Value,["value"]=(int)row.Value!.GetType().GetField("Item1")!.GetValue(row.Value)!});
                var ready=(Dictionary<ConnectionId,bool>)Program.Get(server,"_playerReady")!;
                var seats=new JsonArray();
                foreach(DictionaryEntry row in Entries((IDictionary)Program.Get(server,"_peerShips")!).OrderBy(e=>((ConnectionId)e.Key).Value))
                    seats.Add(new JsonObject{["peer"]=((ConnectionId)row.Key).Value,["ready"]=ready.GetValueOrDefault((ConnectionId)row.Key)});
                var sides=new JsonArray(mission.Sides.Select(s=>(JsonNode)new JsonObject{["id"]=s.Id,["ready"]=s.Ready,["force"]=s.ForceReady,["leader"]=s.LeaderShipId}).ToArray());
                var ctrl=(TimeDilationController?)Program.Get(server,"_tidiController");
                rows.Add(new JsonObject{["step"]=step++,["stage"]=(int)mission.Stage,["nextMatch"]=new JsonObject{["enabled"]=next.Enabled,["intermissionBits"]=unchecked((ulong)BitConverter.DoubleToInt64Bits(next.IntermissionSeconds))},["budgets"]=budgets,["seats"]=seats,["sides"]=sides,["scaleBits"]=unchecked((ulong)BitConverter.DoubleToInt64Bits((double)Program.Get(server,"_timeScale")!)),["controller"]=ctrl is null?null:new JsonObject{["costBits"]=unchecked((ulong)BitConverter.DoubleToInt64Bits(ctrl.SmoothedCost)),["engaged"]=ctrl.Engaged,["manual"]=ctrl.ManualOverride},["packets"]=packets.DeepClone()});
                if(root["observeCountdown"]?.GetValue<bool>()==true)rows.Last()!["countdownStartBits"]=unchecked((ulong)BitConverter.DoubleToInt64Bits(mission.CountdownStart));
            }
            stdout.Write(Program.Print(rows));return 0;
        }
        finally{Console.SetOut(stdout);}
    }
}
