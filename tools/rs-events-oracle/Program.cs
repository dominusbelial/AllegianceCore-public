// Drives unchanged production Server broadcast methods through reflection.
// Synthetic public world. No copied C# selection or serialization logic.
using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Srv=Allegiance.Server.Server;
internal static partial class Program {
 const BindingFlags F=BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
 static readonly Type ST=typeof(Srv);
 static Srv Server=null!;static Mission Mission=null!;
 static readonly List<Ship> Ships=[];static readonly List<Station> Stations=[];static readonly List<Asteroid> Rocks=[];static readonly List<Probe> Probes=[];static readonly List<Missile> Missiles=[];static readonly List<Projectile> Rounds=[];
 static readonly List<(ConnectionId Conn,Ship Ship,Sector Sector)> Peers=[];
 static readonly List<(uint Peer,int Key,bool Guaranteed,byte[] Bytes)> Frames=[];
 static readonly StringBuilder Output=new();static bool Measuring;static uint Tick;static double Now;static bool ObjectiveRequested;
 static object Field(string n)=>ST.GetField(n,F)!.GetValue(Server)!;
 static void Set(string n,object? v)=>ST.GetField(n,F)!.SetValue(Server,v);
 static object? Call(string n,params object?[] a){var m=ST.GetMethods(F).Single(m=>m.Name==n&&m.GetParameters().Length==a.Length&&m.GetParameters().Zip(a).All(p=>p.Second is null||p.First.ParameterType.IsInstanceOfType(p.Second)));return m.Invoke(Server,a);}
 static int Int(JsonNode? n,int d=0)=>n?.GetValue<int>()??d;
 static bool Bool(JsonNode? n,bool d=false)=>n?.GetValue<bool>()??d;
 static float Float(JsonNode? n,float d=0)=>n?.GetValue<float>()??d;
 static Vector3 Vec(JsonNode? n)=>n is null?Vector3.Zero:new(Float(n[0]),Float(n[1]),Float(n[2]));
 static JsonArray Array(JsonNode n,string k)=>n[k]?.AsArray()??new();
 static void Back(object o,string field,object v)=>o.GetType().GetField(field,F)!.SetValue(o,v);
 static DataMissileTypeIGC MissileType=>Mission.Core.MissileTypes[3];
 static void Main(string[] args){if(args[0]=="client"){Environment.Exit(ClientMode(args[1],short.Parse(args[2]),args[3]));return;}
  var console=Console.Out;Console.SetOut(TextWriter.Null);var root=JsonNode.Parse(File.ReadAllText(args[0]))!;Build(root);SetupPipeline(root);
  Measuring=args.Length>1&&args[1]=="bench";
  if(Measuring)Benchmark(root,console);
  else{foreach(var s in root["steps"]!.AsArray())Step(s!,true);console.Write(Output);}
  ((IDisposable)Field("_broadcastPublisher")).Dispose();
 }
 static void Build(JsonNode root){
  var elements=new List<byte>();var records=new List<IgcRecord>();void Add(IgcObjectType t,byte[] p){records.Add(new(t,p.Length,elements.Count));elements.AddRange(p);}
  Add(IgcObjectType.Constants,new byte[1760]);var sides=new List<SideSpec>();for(short i=0;i<Int(root["sides"],2);i++){var b=new byte[268];for(int j=0;j<25;j++)BitConverter.TryWriteBytes(b.AsSpan(160+4*j),1f);BitConverter.TryWriteBytes(b.AsSpan(262),i);Add(IgcObjectType.Civilization,b);sides.Add(new(i,$"Team{i}",i));}
  var core=StaticCore.Load(new IgcFile{Wrapper=IgcWrapper.VersionAndDataSize,Version=1,Body=elements.ToArray(),BodyLength=elements.Count,BytesConsumed=elements.Count,Records=[..records]});
  var mt=DataMissileTypeIGC.Decode(new byte[DataMissileTypeIGC.Size])with{ExpendableTypeId=3,Lifespan=10,ModelName="missile",Radius=2};((IDictionary<short,DataMissileTypeIGC>)core.MissileTypes).Add(3,mt);
  var sectors=Enumerable.Range(0,Int(root["sectors"],2)).Select(i=>{var b=new byte[DataClusterIGC.Size];BitConverter.TryWriteBytes(b.AsSpan(28),(short)i);return DataClusterIGC.Decode(b);}).ToArray();
  Mission=Mission.Assemble(core,MissionMap.FromLists(sectors,[],[],[]),sides,new NullIgcSite(),initialTime:1000);Mission.Stage=MissionStage.Started;
  foreach(var n in Array(root,"ships")){var el=n!;var hull=DataHullTypeIGC.Decode(new byte[DataHullTypeIGC.Size])with{HullId=(short)Int(el["id"]),MaxAmmo=100,MaxEnergy=100,Speed=Float(el["max_speed"]),HabmCapabilities=(short)Int(el["caps"])};var ship=new Ship((short)Int(el["id"]),hull,Vec(el["pos"]),Vec(el["vel"]),Orientation.Identity){SideId=(short)Int(el["side"]),PilotType=(byte)Int(el["pilot"],10)};Mission.PlaceShip(ship,Mission.Sectors[Int(el["sector"])]);ship.MineCapacityOverrideUnits=100;Ships.Add(ship);}
  foreach(var n in Array(root,"stations")){var el=n!;var data=DataStationIGC.Decode(new byte[DataStationIGC.Size])with{StationId=(short)Int(el["id"]),StationTypeId=1,ClusterId=(short)Int(el["sector"]),SideId=(short)Int(el["side"]),Position=[0,0,0],Forward=[0,0,1],Up=[0,1,0],Rotation=[0,0,0,1],Name="Base"};var type=DataStationTypeIGC.Decode(new byte[DataStationTypeIGC.Size])with{StationTypeId=1,SabmCapabilities=DataStationTypeIGC.SabmRestart};var station=new Station(data,type);Mission.PlaceStation(station,Mission.Sectors[Int(el["sector"])]);Stations.Add(station);UpdateStation(el,station);}
  foreach(var n in Array(root,"rocks")){var el=n!;var a=new Asteroid(DataAsteroidIGC.Decode(new byte[DataAsteroidIGC.Size])with{AsteroidId=(short)Int(el["id"]),ClusterId=(short)Int(el["sector"]),Position=[0,0,0],Ore=Float(el["ore"],100),OreMax=100,HitPoints=100,Fraction=240});Mission.PlaceAsteroid(a,Mission.Sectors[Int(el["sector"])]);Rocks.Add(a);UpdateRock(el,a);}
  foreach(var n in Array(root,"probes")){var el=n!;var pt=DataProbeTypeIGC.Decode(new byte[DataProbeTypeIGC.Size])with{ExpendableTypeId=4,Lifespan=100,HitPoints=100};var probe=new Probe((short)Int(el["id"]),Mission.Sectors[Int(el["sector"])],pt,Vec(el["pos"]),1000,(short)Int(el["side"]),Ships[Int(el["launcher"])]);probe.Orientation.Set(new(0,0,1));Mission.Sectors[Int(el["sector"])].Add(probe);Probes.Add(probe);UpdateProbe(el,probe);}
  for(int j=0;j<Stations.Count;j++){var n=root["stations"]![j]!;if(n["consumed"] is{}consumed)typeof(Station).GetProperty("ConsumedAsteroid",F)!.SetValue(Stations[j],Rocks[Int(consumed)]);foreach(var side in Array(n,"stale"))Stations[j].StaleRockSides.Add((short)Int(side));}
  for(int j=0;j<Rocks.Count;j++)if(Bool(root["rocks"]![j]!["removed"]))Mission.Sectors[Rocks[j].Data.ClusterId].RemoveAsteroid(Rocks[j]);
  foreach(var n in Array(root,"ships").Select((n,i)=>(n,i)))Update(n.n!,Ships[n.i]);
  foreach(var n in Array(root,"peers")){var el=n!;var s=Ships[Int(el["ship"])];Peers.Add((new((uint)Int(el["id"])),s,Mission.Sectors[Int(el["sector"],s.Sector!.Id)]));}
  Server=new Srv();Set("_host",Activator.CreateInstance(ST.Assembly.GetType("Allegiance.Server.ServerHost")!,true));Set("_missions",new List<Mission>{Mission});Set("_config",new ServerConfig{UpdatesPerSecond=20});Set("_broadcastSnapshotEnabled",true);Set("_broadcastEncodeOnceEnabled",Bool(root["reuse"],true));Set("_broadcastGunfireBatch",Bool(root["batch"],true));Set("_broadcastFireAudienceCull",Bool(root["cull"]));Call("TestSeedPeers",Peers);Set("_broadcastPublisher",Publisher());
 }
 static void Visibility(SideVisibilityState visibility,JsonNode? seen){if(seen is null)return;for(short i=0;i<Mission.Sides.Count;i++)visibility.SetSideVisibility(i,seen.AsArray().Any(n=>Int(n)==i));}
 static void Update(JsonNode n,Ship s){
  if(n["npc"] is{}npc)typeof(Ship).GetProperty("IsNpc",F)!.SetValue(s,Bool(npc));if(n["version"] is{}ver)Back(s,"_loadoutVersion",(long)Int(ver));
  if(n["state"] is{}state)s.StateM=Int(state);
  if(n["pos"] is{}p)s.Position=Vec(p);if(n["vel"] is{}v)s.Velocity=Vec(v);if(n["side"] is{}side)s.SideId=Int(side)==-99?null:(short)Int(side);
  if(n["cloak"] is{}cloak){Back(s,"<Cloaking>k__BackingField",Float(cloak));Back(s,"_cloakEmitterActive",Float(cloak)<1);}
  Visibility(s.SideVisibility,n["seen"]);if(n["hull_frac"] is{}h)s.SetFraction(Float(h));if(n["ore"] is{}ore)s.Ore=Float(ore);if(n["warning"] is{}w)typeof(Ship).GetProperty("WarningMask",F)!.SetValue(s,(ShipWarningMask)Int(w));
  if(n["mining"] is{}mi)s.MiningAsteroid=Int(mi)<0?null:Rocks[Int(mi)];if(n["parent"] is{}pa){s.ParentShip=Int(pa)<0?null:Ships[Int(pa)];s.TurretId=Int(pa)<0?null:(short)0;}
  if(n["docked"] is{}dock)s.StationId=Bool(dock)?(short)1:null;
  if(n["lock"] is{}l){if(l["target"] is{}target)s.CommandTarget=Ships[Int(target)];Back(s,"<MissileLock>k__BackingField",Float(l["fraction"]));var launcher=DataLauncherTypeIGC.Decode(new byte[DataLauncherTypeIGC.Size])with{ExpendabletypeId=3};var part=DataPartTypeIGC.FromMissileLauncher(50,in launcher,MissileType);var parts=(IList)typeof(Ship).GetField("_parts",F)!.GetValue(s)!;parts.Clear();var mount=new MountedPart{PartId=50,Amount=(short)Int(l["amount"],3),MountId=0,FractionMounted=240,Type=part};typeof(MountedPart).GetProperty("MountedFraction",F)!.SetValue(mount,Float(l["mounted"],1));typeof(MountedPart).GetProperty("TimeLoaded",F)!.SetValue(mount,(double)Float(l["loaded"],999));parts.Add(mount);}
 }
 static void UpdateStation(JsonNode n,Station s){if(n["hull"] is{}h)typeof(Station).GetProperty("ArmorFraction",F)!.SetValue(s,Float(h));if(n["shield"] is{}sh)typeof(Station).GetProperty("ShieldFraction",F)!.SetValue(s,Float(sh));Visibility(s.SideVisibility,n["seen"]);}
 static void UpdateRock(JsonNode n,Asteroid a){if(n["ore"] is{}o)typeof(Asteroid).GetProperty("OreRemaining",F)!.SetValue(a,Float(o));if(n["fraction"] is{}f)Back(a,"_fraction",Float(f));Visibility(a.SideVisibility,n["seen"]);}
 static void UpdateProbe(JsonNode n,Probe p){if(n["fraction"] is{}f)Back(p,"_fraction",Float(f));Visibility(p.SideVisibility,n["seen"]);}
 static Projectile Projectile(JsonNode n){int source=Int(n["source"]);bool probe=Bool(n["probe"]);var sector=probe?Probes[source].OwnerSector:Ships[source].Sector!;var type=DataProjectileTypeIGC.Decode(new byte[DataProjectileTypeIGC.Size])with{ProjectileTypeId=(short)Int(n["type"],2),Lifespan=Float(n["type_life"],2)};var p=new Projectile(900,sector,type,Vec(n["pos"]),Vec(n["vel"]??JsonNode.Parse("[0,0,100]")),Vec(n["forward"]??JsonNode.Parse("[0,0,1]")),Now,probe?null:Ships[source],Float(n["life"],2));if(probe)typeof(Projectile).GetProperty("OriginProbe",F)!.SetValue(p,Probes[source]);return p;}
 static void Action(JsonNode n){string op=n["op"]!.GetValue<string>();switch(op){
  case "prepare_round":Rounds.Add(Projectile(n));break;
  case "emit_round":Call("BroadcastProjectileInstance",Rounds[Int(n["round"])]);break;
  case "impact_round":{var p=Rounds[Int(n["round"])];Call("BroadcastProjectileHullHit",p,Vec(n["pos"]),new Vector3(0,0,1),10f,(short)2,p.OwnerSector.Id,false);break;}
  case "warp_ship":{int index=Int(n["ship"]);var ship=Ships[index];ship.Sector!.Remove(ship);Mission.PlaceShip(ship,Mission.Sectors[Int(n["sector"])]);var dict=(IDictionary)Field("_peerShips");for(int j=0;j<Peers.Count;j++)if(Peers[j].Ship==ship){Peers[j]=(Peers[j].Conn,ship,ship.Sector!);dict[Peers[j].Conn]!.GetType().GetProperty("Sector",F)!.SetValue(dict[Peers[j].Conn],ship.Sector);}break;}
  case "shot":Call("BroadcastProjectileInstance",Projectile(n));break;
  case "hit":Call("BroadcastProjectileHullHit",Projectile(n),Vec(n["pos"]),Vec(n["normal"]??JsonNode.Parse("[0,0,1]")),Float(n["radius"],10),(short)Int(n["target"],2),(short)Int(n["sector"]),Bool(n["shield"]));break;
  case "static_hit":Call("BroadcastHullHit",Rocks[Int(n["rock"])],Vec(n["pos"]),Vec(n["normal"]??JsonNode.Parse("[0,0,1]")));break;
  case "collision":Call("BroadcastCollision",Ships[Int(n["first"])],n["second"] is null?null:Ships[Int(n["second"])],(short)Int(n["sector"]),Vec(n["pos"]),Float(n["jiggle1"],.2f),Float(n["jiggle2"],.4f));break;
  case "damage":Call("BroadcastVictimDamaged",(short)Int(n["attacker"],1),(short)Int(n["victim"],2),Float(n["amount"],3));break;
  case "boundary":Call("SendPeer",new ConnectionId((uint)Int(n["peer"])),FedPacket.Pack(new ShipDelete{ShipId=1,Sdr=0}.Encode()));break;
  case "leave":{var id=new ConnectionId((uint)Int(n["peer"]));((IDictionary)Field("_peerShips")).Remove(id);Peers.RemoveAll(p=>p.Conn==id);break;}
  case "change":Update(n,Ships[Int(n["ship"])]);break;
  case "prune":Call("PruneEmissionPoses");break;
  case "missile":{var m=new Missile((short)Int(n["id"],40),Ships[Int(n["source"])].Sector!,MissileType,Vec(n["pos"]),new(0,0,100),new(0,0,1),Now,Ships[Int(n["source"])],Ships[Int(n["target"],1)],Float(n["lock"],.75f));Missiles.Add(m);m.OwnerSector.Add(m);Call("BroadcastFireMissile",m);break;}
  case "destroy":{var m=Missiles[Int(n["missile"])];Call("BroadcastMissileDestroyed",m);m.OwnerSector.Remove(m);Missiles.Remove(m);break;}
  case "stage":Mission.Stage=(MissionStage)Int(n["stage"],2);break;
  case "dirty":((ISet<short>)Field("_objectSyncDirtySides")).Add((short)Int(n["side"]));break;
  case "station":UpdateStation(n,Stations[Int(n["station"])]);break;
  case "rock":UpdateRock(n,Rocks[Int(n["rock"])]);break;
  case "probe":UpdateProbe(n,Probes[Int(n["probe"])]);break;
  case "objective":ObjectiveRequested=true;break;
  case "station_remove":{var s=Stations[Int(n["station"])];Mission.Sectors[s.ClusterId].RemoveStation(s);break;}
  default:throw new Exception("unknown op "+op);
 }}
 static void Step(JsonNode step,bool trace){ObjectiveRequested=false;Tick=(uint)Int(step["tick"]);Now=Float(step["now"],Tick/20f);Set("_loopIterations",(long)Tick);Set("TestUpdateCadenceClock",(Func<double>)(()=>Now));typeof(Mission).GetProperty("LastUpdate",F)!.SetValue(Mission,(double)Float(step["mission_time"],1000));Frames.Clear();if(Full)Set("_loopIterations",(long)Tick-1);Call("BeginBroadcastSnapshot");PipelineBefore();
  foreach(var n in Array(step,"actions"))Action(n!);
  foreach(var sector in Mission.Sectors)typeof(Allegiance.Core.Model.Sector).GetMethod("InvalidateShipUpdateCandidates",F)!.Invoke(sector,null);
  Call("CompleteGunfireTick");if(ObjectiveRequested)Call("AdvanceLastBaseObjectives",Now);Set("_loopIterations",(long)Tick);PipelineAfterPrefix();
  if(Bool(step["periodic"],true)){Call("BroadcastStationsUpdate");Call("BroadcastAsteroidsUpdate");Call("BroadcastProbesUpdate");((ISet<short>)Field("_objectSyncDirtySides")).Clear();PipelineRanked();Call("BroadcastSectorThreats");Call("BroadcastShipWarnings");Call("BroadcastMissileLock");Call("BroadcastMissilesUpdate");Call("BroadcastOwnShipMining");Call("BroadcastOwnShipCloak");Call("BroadcastMissileTrackWarning");}
  Call("CompleteBroadcastSnapshot");Call("FlushBroadcastSnapshots");if(!trace)return;
  foreach(var peer in Frames.Select(f=>f.Peer).Distinct().Order())foreach(var f in Frames.Where(f=>f.Peer==peer))Output.Append($"{Tick}|frame|{f.Peer}|{f.Key}|{(f.Guaranteed?1:0)}|{Convert.ToHexString(f.Bytes).ToLowerInvariant()}\n");
 }
}
