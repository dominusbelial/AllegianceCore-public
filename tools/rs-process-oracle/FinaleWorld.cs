using System.Collections;
using System.Text.Json.Nodes;
using Allegiance.Core.Collision;
using Allegiance.Core.Identity;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace RsProcessOracle;

// Authored initial state and observations only. Production owns TickSim,
// collision/docking, victory, scores, publication, assembly and migration.
internal static class FinaleWorld
{
    static IEnumerable<DictionaryEntry> Entries(IDictionary map) { foreach(DictionaryEntry e in map) yield return e; }
    static Ship ShipOf(object live)=>(Ship)live.GetType().GetProperty("Ship")!.GetValue(live)!;
    internal static int Run(string config)
    {
        Program.ConfigPath=config;Program.Configured=false;
        var input=JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(config)!,"fixture.json")))!;
        string kind=input["scenario"]!["kind"]!.GetValue<string>();
        var stdout=Console.Out;using var trace=new StringWriter();Console.SetOut(trace);
        try
        {
            using var server=Program.Boot(config);
            var mission=server.Missions.Single();mission.Stage=MissionStage.Started;
            var host=Program.Get(server,"_host")!;host.GetType().GetProperty("Transport")!.SetValue(host,new NullTransport());
            var peers=(IDictionary)Program.Get(server,"_peerShips")!;
            void Dispatch(uint peer,IFedMessage msg)=>Program.Call(server,"TestProcessDatagram",new ConnectionId(peer),FedPacket.Pack([msg.Encode()]));
            void Admit(uint peer,short side)
            {
                ((Dictionary<ConnectionId,long>)Program.Get(server,"_preLogonSinceMs")!)[new(peer)]=Environment.TickCount64;
                Dispatch(peer,new LogonRequest{CharacterName=$"Finale {peer}",FedsrvVer=LogonRequest.MsgVer,DwCookie=uint.MaxValue,CrcFileList=-1});
                Dispatch(peer,new PositionReq{SideId=side});Program.Call(server,"AdvanceSideSelection",0.0);
                ((Dictionary<ConnectionId,JoinIdentity>)Program.Get(server,"_peerIdentities")!)[new(peer)]=new("iss","aud",$"synthetic-account-{peer}",$"Finale {peer}",0,0,"jti");
            }
            Admit(41,0);Admit(42,1);Admit(43,0);
            if(peers.Count!=3)throw new InvalidDataException($"admission peers={peers.Count} ids={string.Join(",",Entries(peers).Select(e=>((ConnectionId)e.Key).Value))}");
            Program.Call(server,"ReleasePeerWithReason",new ConnectionId(43),QuitSideReason.LinkDead,false,"");
            var frames=new JsonArray();var migrating=new HashSet<uint>();var ending=new HashSet<uint>();
            Program.Set(server,"_testSendCapture",new Action<ConnectionId,byte[]>((peer,bytes)=>
            {
                var ids=FedPacket.Unpack(bytes).Select(m=>FedMessageHeader.Read(m).Fmid).ToArray();
                if(ids.Contains((ushort)62)) ending.Add(peer.Value);
                if(ids.Contains((ushort)38)||ending.Contains(peer.Value)&&ids.Contains((ushort)991)) migrating.Add(peer.Value);
                if(migrating.Contains(peer.Value)||ids[0] is 62 or 155 or 37)
                    frames.Add(new JsonObject{["peer"]=peer.Value,["hex"]=Program.Hex(bytes)});
                if(migrating.Contains(peer.Value)&&ids.Contains((ushort)155)){migrating.Remove(peer.Value);ending.Remove(peer.Value);}
            }));
            int rotations=0;var rows=new JsonArray();
            for(int round=0;round<2;round++)
            {
                mission=server.Missions.Single();mission.Stage=MissionStage.Started;
                if(round!=0)mission.CountdownStart=(double)Program.Get(server,"_simNow")!;
                var ships=Entries(peers).Select(e=>(Peer:((ConnectionId)e.Key).Value,Ship:ShipOf(e.Value!))).ToArray();
                foreach(var (_,ship) in ships)
                {
                    ship.StationId=null;ship.Sector?.Remove(ship);mission.PlaceShip(ship,mission.Sectors[0].Id);
                    ship.Position=new Vector3(0,0,ship==ships.Single(s=>s.Peer==41).Ship?0:-65);
                    ship.Velocity=Vector3.Zero;ship.SetShieldFraction(0);
                }
                var shooter=ships.Single(s=>s.Peer==41).Ship;
                if(kind=="kills")
                {
                    ships.Single(s=>s.Peer==42).Ship.SetFraction(0.01f);
                    shooter.StateM=32768;shooter.Controls=new ControlData(0,0,0,-1);
                }
                else
                {
                    foreach(var (_,carrier) in ships.Where(s=>kind.EndsWith("-tie",StringComparison.Ordinal)||s.Peer==41).OrderByDescending(s=>s.Peer))
                    {
                        var station=mission.Sectors.SelectMany(s=>s.StationRuntimes).First(s=>s.SideId==carrier.SideId);
                        carrier.Sector?.Remove(carrier);mission.PlaceShip(carrier,station.ClusterId);
                        carrier.InitClock((double)Program.Get(server,"_simNow")!);
                        carrier.Position=station.Center+new Vector3(10,0,0);carrier.Velocity=new Vector3(-10,0,0);
                        carrier.Flag=(short)(kind.StartsWith("flags",StringComparison.Ordinal)?1-carrier.SideId!.Value:-2);
                    }

                }
                for(int step=0;step<40;step++)
                {
                    frames.Clear();var previous=server.Missions.Single();
                    server.TickSim();Program.Call(server,"FlushBroadcastSnapshots");
                    if(!ReferenceEquals(previous,server.Missions.Single()))rotations++;
                    mission=server.Missions.Single();
                    var roster=new JsonArray();var accounts=new JsonArray();
                    foreach(var e in Entries(peers).OrderBy(e=>((ConnectionId)e.Key).Value))
                    {
                        uint peer=((ConnectionId)e.Key).Value;var ship=ShipOf(e.Value!);
                        roster.Add(new JsonObject{["peer"]=peer,["ship"]=ship.Id,["side"]=ship.SideId,["hull"]=ship.HullType.HullId,["station"]=ship.StationId,["fraction"]=BitConverter.SingleToUInt32Bits(ship.Fraction),["position"]=new JsonArray(BitConverter.SingleToUInt32Bits(ship.Position.X),BitConverter.SingleToUInt32Bits(ship.Position.Y),BitConverter.SingleToUInt32Bits(ship.Position.Z))});
                        accounts.Add(new JsonObject{["peer"]=peer,["account"]=server.AccountId(new(peer))});
                    }
                    rows.Add(new JsonObject{["round"]=round,["step"]=step,["stage"]=(int)mission.Stage,["rotations"]=rotations,["players"]=peers.Count,["directoryPlayers"]=peers.Count,["lives"]=mission.Lives,["accounts"]=accounts,["ships"]=roster,["packets"]=frames.DeepClone()});
                }
            }
            if(rotations!=2)throw new InvalidDataException($"simulation wins: {rotations}");
            Dispatch(41,new Logoff());Dispatch(42,new Logoff());
            if(peers.Count!=0)throw new InvalidDataException("migration peer leak");
            stdout.Write(Program.Print(rows));return 0;
        }
        finally {Console.SetOut(stdout);File.WriteAllText(config+".trace.log",trace.ToString());}
    }
}
