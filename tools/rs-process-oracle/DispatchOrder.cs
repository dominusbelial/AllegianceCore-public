using System.Collections;
using System.Text.Json.Nodes;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace RsProcessOracle;

// Deterministic dispatch-only tape. Inputs enter the production packet router;
// boundary steps freeze/drain output without introducing periodic sim output.
// Full real-tick/transport replays remain dispatch.py's independent scenarios.
internal static class DispatchOrder
{
    internal static int Run(string path)
    {
        var script=JsonNode.Parse(File.ReadAllText(path))!;
        var stdout=Console.Out; using var trace=new StringWriter(); Console.SetOut(trace);
        try
        {
            using var server=Program.Boot(script["config"]!.GetValue<string>());
            var mission=server.Missions.Single(); mission.Stage=MissionStage.Started;
            var host=Program.Get(server,"_host")!;
            host.GetType().GetProperty("Transport")!.SetValue(host,new NullTransport());
            Program.Set(server,"_rand",new Random(20261207));
            var packets=new JsonArray(); var rows=new JsonArray();
            Program.Set(server,"_testSendCapture",new Action<ConnectionId,byte[]>((peer,bytes)=>
                packets.Add(new JsonObject{["peer"]=peer.Value,["hex"]=Program.Hex(bytes)})));
            void Dispatch(uint peer,byte[][] messages)=>Program.Call(server,"TestProcessDatagram",new ConnectionId(peer),FedPacket.Pack(messages));
            foreach(var action in script["steps"]!.AsArray())
            {
                uint peer=action!["peer"]?.GetValue<uint>()??41;
                double now=(action["ms"]?.GetValue<double>()??1000)/1000;
                Program.Set(server,"_simNow",now);
                Program.Set(server,"_loopIterations",action["tick"]?.GetValue<long>()??20L);
                switch(action["op"]!.GetValue<string>())
                {
                    case "admit": case "resume":
                        ((IDictionary)Program.Get(server,"_preLogonSinceMs")!)[new ConnectionId(peer)]=Environment.TickCount64;
                        Dispatch(peer,[new LogonRequest{CharacterName=action["name"]?.GetValue<string>()??"Order Pilot",ZoneTicket=[],
                            FedsrvVer=LogonRequest.MsgVer,DwCookie=uint.MaxValue,CrcFileList=-1,Time=100,ResumeToken=0xF1100001}.Encode()]);
                        if(action["op"]!.GetValue<string>()=="admit")
                        {
                            Dispatch(peer,[new PositionReq{SideId=(short)(action["side"]?.GetValue<int>()??0)}.Encode()]);
                            Program.Call(server,"AdvanceSideSelection",now);
                        }
                        break;
                    case "packet":Dispatch(peer,action["messages"]!.AsArray().Select(m=>Convert.FromHexString(m!.GetValue<string>())).ToArray());break;
                    case "disconnect":Program.Call(server,"ReleasePeer",new ConnectionId(peer));break;
                    case "advance":Program.Call(server,"AdvanceReconnectGrace");break;
                    case "clear":packets.Clear();break;
                    case "publish":Program.Call(server,"BroadcastShipStates",(uint)(action["tick"]?.GetValue<uint>()??20));break;
                    case "freeze":Program.Call(server,"FlushBroadcastSnapshots");break;
                    case "capture":
                        Program.Call(server,"FlushBroadcastSnapshots");
                        var peers=(IDictionary)Program.Get(server,"_peerShips")!;
                        var seats=new JsonArray(peers.Keys.Cast<ConnectionId>().Select(p=>p.Value).Order().Select(p=>(JsonNode)JsonValue.Create(p)!).ToArray());
                        var leaders=new JsonArray(mission.Sides.Select(s=>(JsonNode)new JsonArray(JsonValue.Create(s.Id),JsonValue.Create(s.LeaderShipId))).ToArray());
                        var cookies=peers.Keys.Cast<ConnectionId>().Select(p=> {
                            var live=peers[p]!;var ship=(Ship)live.GetType().GetProperty("Ship")!.GetValue(live)!;
                            return (ship.Id,Cookie:(byte)Program.Get(Program.Call(server,"EnsurePeerUpdate",p)!,"Cookie")!);
                        }).OrderBy(p=>p.Id).Select(p=>(JsonNode)new JsonArray(JsonValue.Create(p.Id),JsonValue.Create(p.Cookie))).ToArray();
                        rows.Add(new JsonObject{["packets"]=packets.DeepClone(),["seats"]=seats,["leaders"]=leaders,["owner"]=mission.MissionOwnerSideId,["parked"]=((IDictionary)Program.Get(server,"_parkedShips")!).Count,["cookies"]=new JsonArray(cookies)});packets.Clear();break;
                    default:throw new InvalidDataException("unknown dispatch action");
                }
            }
            stdout.Write(Program.Print(rows));return 0;
        }
        finally{Console.SetOut(stdout);File.WriteAllText(path+".trace.log",trace.ToString());}
    }
}
