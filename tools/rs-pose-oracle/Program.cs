using System.Collections;
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Profiling;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Srv=Allegiance.Server.Server;

// Production C# methods only. Reflection accesses existing seams; no copied
// ranking/encoding implementation and no production source modifications.
internal static class Program {
 const BindingFlags F=BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
 static readonly Type ST=typeof(Srv);
 static readonly StringBuilder Output=new();
 static Srv Server=null!;
 static Mission Mission=null!;
 static readonly List<Ship> Ships=new();
 static readonly List<(ConnectionId Conn,Ship Ship,Sector Sector)> Peers=new();
 static readonly List<(uint Peer,int Key,bool Guaranteed,byte[] Bytes)> Frames=new();
 static object Field(string n)=>ST.GetField(n,F)!.GetValue(Server)!;
 static void Set(string n,object? v)=>ST.GetField(n,F)!.SetValue(Server,v);
 static object? Call(string n,params object?[] a)=>ST.GetMethod(n,F)!.Invoke(Server,a);
 static int Int(JsonNode? n,int d=0)=>n?.GetValue<int>()??d;
 static bool Bool(JsonNode? n,bool d=false)=>n?.GetValue<bool>()??d;
 static float Float(JsonNode? n,float d=0)=>n?.GetValue<float>()??d;
 static Vector3 Vec(JsonNode? n)=>n is null?Vector3.Zero:new(Float(n[0]),Float(n[1]),Float(n[2]));
 static string D(double v)=>BitConverter.DoubleToUInt64Bits(v).ToString("x16");
 static string S(float v)=>BitConverter.SingleToUInt32Bits(v).ToString("x8");
 static void Main(string[] args){
  if(args[0]=="client"){Client(args);return;}
  var console=Console.Out;Console.SetOut(TextWriter.Null);
  var root=JsonNode.Parse(File.ReadAllText(args[0]))!;Build(root);
  bool bench=args.Length>1&&args[1]=="bench";Measuring=bench;int iterations=bench?Int(root["iterations"],1000):0;
  if(bench){for(int i=0;i<1000;i++){root["steps"]![0]!["tick"]=i;Step(root["steps"]![0]!,false);}GC.Collect();long b=GC.GetTotalAllocatedBytes(true);var sw=System.Diagnostics.Stopwatch.StartNew();for(int i=0;i<iterations;i++){root["steps"]![0]!["tick"]=i+1000;Step(root["steps"]![0]!,false);}sw.Stop();console.WriteLine($"ns_per_tick={sw.Elapsed.TotalNanoseconds/iterations:F2} bytes_per_tick={(GC.GetTotalAllocatedBytes(true)-b)/(double)iterations:F2}");}
  else {foreach(var step in root["steps"]!.AsArray())Step(step!,true);console.Write(Output);}
  ((IDisposable)Field("_broadcastPublisher")).Dispose();TickProfiler.Configure(false,3600,null);
 }
 static void Build(JsonNode root){
  var elements=new List<byte>();var records=new List<IgcRecord>();
  void Add(IgcObjectType t,byte[] p){records.Add(new IgcRecord(t,p.Length,elements.Count));elements.AddRange(p);}
  Add(IgcObjectType.Constants,new byte[1760]);var sides=new List<SideSpec>();
  for(short i=0;i<Int(root["sides"],2);i++){var b=new byte[268];for(int j=0;j<25;j++)BitConverter.TryWriteBytes(b.AsSpan(160+4*j),1f);BitConverter.TryWriteBytes(b.AsSpan(262),i);Add(IgcObjectType.Civilization,b);sides.Add(new(i,$"Team{i}",i));}
  var core=StaticCore.Load(new IgcFile{Wrapper=IgcWrapper.VersionAndDataSize,Version=1,Body=elements.ToArray(),BodyLength=elements.Count,BytesConsumed=elements.Count,Records=[..records]});
  var sectors=Enumerable.Range(0,Int(root["sectors"],2)).Select(i=>{var b=new byte[DataClusterIGC.Size];BitConverter.TryWriteBytes(b.AsSpan(28),(short)i);return DataClusterIGC.Decode(b);}).ToArray();
  Mission=Mission.Assemble(core,MissionMap.FromLists(sectors,[],[],[]),sides,new NullIgcSite(),initialTime:1000.0);Mission.Stage=MissionStage.Started;
  if(root["alliances"] is {} alliances)for(int j=0;j<Mission.Sides.Count;j++)Mission.Sides[j].AllyGroup=(sbyte)Int(alliances[j]);
  foreach(var node in root["ships"]!.AsArray()){
   var el=node!;var hull=DataHullTypeIGC.Decode(new byte[DataHullTypeIGC.Size]) with{HullId=(short)Int(el["id"]),MaxAmmo=100,MaxEnergy=el["energy"] is null?0:100};
   var ship=new Ship((short)Int(el["id"]),hull,Vec(el["pos"]),Vec(el["vel"]),Orientation.Identity){SideId=(short)Int(el["side"]),IsNpc=Bool(el["npc"])};
   Mission.PlaceShip(ship,Mission.Sectors[Int(el["sector"])]);Ships.Add(ship);ship.MineCapacityOverrideUnits=100;Update(el,ship);
  }
  for(int i=0;i<Ships.Count;i++) {var n=root["ships"]![i]!;Relations(n,Ships[i]);}
  foreach(var p in root["peers"]!.AsArray()){int i=Int(p!["ship"]);Peers.Add((new((uint)Int(p["id"])),Ships[i],Mission.Sectors[Int(p["sector"],Ships[i].Sector!.Id)]));}
  Server=new Srv();Set("_host",Activator.CreateInstance(ST.Assembly.GetType("Allegiance.Server.ServerHost")!,true));Set("_missions",new List<Mission>{Mission});Set("_config",new ServerConfig{UpdatesPerSecond=Int(root["tick_hz"],20)});
  Set("_nativeShipUpdates",Bool(root["native"],true));Set("_broadcastInterestTiersEnabled",Bool(root["tiers"]));Set("_broadcastShipStatusChangeGate",Bool(root["gate"],true));
  Set("_minUpdateHz",root["min_hz"]?.GetValue<double>()??2.0);Set("_tier1Hz",root["tier1_hz"]?.GetValue<double>()??5.0);Set("_tier2Hz",root["tier2_hz"]?.GetValue<double>()??2.0);
  Set("_engagementRange",Float(root["engagement"],1500));Set("_midDistanceRange",Float(root["mid_distance"],6000));float epsilon=Float(root["promotion_epsilon"],200);Set("_promotionEpsilonSq",epsilon*epsilon);
  Set("_broadcastSnapshotEnabled",true);Set("_broadcastEncodeOnceEnabled",Bool(root["reuse"],true));Set("_broadcastParallelBuild",true);Set("_broadcastMaxParallelism",1);
  Call("TestSeedPeers",Peers);Set("_broadcastPublisher",Publisher());
  if(Bool(root["sample"],true))TickProfiler.Configure(true,3600,null);
 }
 static void Update(JsonNode el,Ship s){
  if(el["pos"] is {} p)s.Position=Vec(p);if(el["vel"] is {} v)s.Velocity=Vec(v);
  if(el["side"] is {} si)s.SideId=(short)Int(si);
  if(el["hull_frac"] is {} hull)s.SetFraction(Float(hull));
  if(el["shield"] is {} shield)s.SetShieldFraction(Float(shield));
  if(el["energy"] is {} energy)s.Energy=Float(energy)*100;
  if(el["power"] is {} power)typeof(Ship).GetField("_afterburnerPower",F)!.SetValue(s,Float(power));
  if(el["turn_rates"] is {} turn){var rates=(float[])typeof(Ship).GetField("_turnRates",F)!.GetValue(s)!;for(int j=0;j<3;j++)rates[j]=Float(turn[j]);}
  if(el["mining"] is {} mining)s.MiningAsteroid=Bool(mining)?new Asteroid(DataAsteroidIGC.Decode(new byte[DataAsteroidIGC.Size])):null;
  if(el["weapon_range"] is {} range){var weapons=(IList)typeof(Ship).GetField("_weapons",F)!.GetValue(s)!;weapons.Clear();weapons.Add(new Weapon(s,new DataPartTypeIGC.Weapon(0,0,0,0,0,0,0,0,0),DataProjectileTypeIGC.Decode(new byte[DataProjectileTypeIGC.Size]) with{Speed=Float(range),Lifespan=1},0));}

  if(el["state"] is {} st)s.StateM=Int(st);
  if(el["controls"] is {} c)s.Controls=new(Float(c[0]),Float(c[1]),Float(c[2]),Float(c[3]));
  if(el["ore"] is {} ore)s.Ore=Float(ore)*100;
  if(el["ammo"] is {} ammo)s.Ammo=(short)(Float(ammo)*100);
  if(el["deviation"] is {} dev)s.Deviation=Float(dev);
  if(el["docked"] is {} dock)s.StationId=Bool(dock)?(short)1:null;
  if(el["cloak"] is {} cloak){typeof(Ship).GetField("<Cloaking>k__BackingField",F)!.SetValue(s,Float(cloak));typeof(Ship).GetField("_cloakEmitterActive",F)!.SetValue(s,Float(cloak)!=0);}
  if(el["orientation"] is {} o){var m=o.AsArray().Select(x=>Float(x)).ToArray();for(int a=0;a<3;a++)for(int b=0;b<3;b++)typeof(Orientation).GetField($"r{a}{b}",F)!.SetValue(s.Orientation,m[a*3+b]);}
  if(el["ripcord"] is {} rip)s.SetRipcordModel(Bool(rip)?new Ship.RipcordTarget(0,1,0):null);
 }
 static void Relations(JsonNode n,Ship s){if(n["parent"] is {} p){s.ParentShip=Ships[Int(p)];s.TurretId=0;}if(n["target"] is {} t)s.CommandTarget=Ships[Int(t)];}
 static object Publisher(){var a=ST.Assembly;var t=a.GetType("Allegiance.Server.BroadcastPublisher")!;var d=a.GetType("Allegiance.Server.BroadcastDelivery")!;var sink=typeof(Action<,>).MakeGenericType(d,typeof(ReadOnlyMemory<byte>));var dp=Expression.Parameter(d);var bp=Expression.Parameter(typeof(ReadOnlyMemory<byte>));var cb=Expression.Lambda(sink,Expression.Call(typeof(Program).GetMethod(nameof(Offer),F)!,Expression.Convert(dp,typeof(object)),bp),dp,bp).Compile();return t.GetConstructors(F).First(c=>c.GetParameters().Length==4).Invoke([cb,1,true,false]);}
 public static void Offer(object d,ReadOnlyMemory<byte> bytes){if(Measuring)return;int key=(int)d.GetType().GetProperty("Key",F)!.GetValue(d)!;if(key==0)return;var p=d.GetType().GetProperty("Peer",F)!.GetValue(d)!;uint peer=(uint)p.GetType().GetProperty("Value")!.GetValue(p)!;bool g=(bool)d.GetType().GetProperty("Guaranteed",F)!.GetValue(d)!;lock(Frames)Frames.Add((peer,key,g,bytes.ToArray()));}
 static uint Tick;static double Now;
 static bool Measuring;
 static void Step(JsonNode step,bool trace){
  if(Measuring)foreach(var s in Ships)s.Position+=new Vector3(1,2,3);
  Tick=(uint)Int(step["tick"]);Now=step["now"]?.GetValue<double>()??Tick/20.0;typeof(Mission).GetProperty("LastUpdate",F)!.SetValue(Mission,step["mission_time"]?.GetValue<double>()??1000.0+Now);
  Set("TestUpdateCadenceClock",(Func<double>)(()=>Now));Set("_loopIterations",(long)Tick);
  if(step["changes"] is {} ch)foreach(var e in ch.AsArray()){var n=e!;int i=Int(n["ship"]);Update(n,Ships[i]);Relations(n,Ships[i]);if(n["sector"] is {} se){Ships[i].Sector!.Remove(Ships[i]);Mission.PlaceShip(Ships[i],Mission.Sectors[Int(se)]);for(int j=0;j<Peers.Count;j++)if(Peers[j].Ship==Ships[i])Peers[j]=(Peers[j].Conn,Ships[i],Ships[i].Sector!);var dict=(IDictionary)Field("_peerShips");foreach(var p in Peers.Where(p=>p.Ship==Ships[i])){var live=dict[p.Conn]!;live.GetType().GetProperty("Sector",F)!.SetValue(live,p.Sector);}}}
  if(step["leave"] is {} leave){var id=new ConnectionId((uint)Int(leave));Call("BeginBroadcastSnapshot");try{Call("ReleasePeerOnRequest",id);}finally{Call("CompleteBroadcastSnapshot");Call("FlushBroadcastSnapshots");}Peers.RemoveAll(p=>p.Conn==id);}
  if(step["join"] is {} join){int i=Int(join["ship"]);var id=new ConnectionId((uint)Int(join["id"]));Peers.Add((id,Ships[i],Ships[i].Sector!));((IDictionary)Field("_peerShips"))[id]=NewLive(Ships[i],Ships[i].Sector!);((IDictionary)Field("_peerNames"))[id]="fixture";}
  foreach(var s in Mission.Sectors)typeof(Sector).GetMethod("InvalidateShipUpdateCandidates",F)!.Invoke(s,null);
  if(step["relay"] is {} relay){int i=Int(relay["ship"]);uint time=(uint)Int(relay["time_ms"]);var r=ClientActiveTurretUpdate.From(time,new(.25f,-.5f,.125f,.75f),Orientation.Identity);((IDictionary)Field("_lastTurretUpdates"))[Ships[i].Id]=(r.Time,r.Controls,r.Orientation);Field("_pendingTurretRelays").GetType().GetMethod("Add")!.Invoke(Field("_pendingTurretRelays"),[Ships[i]]);}
  Frames.Clear();Call("BeginBroadcastSnapshot");
  if(Bool(step["fail"])){
   var bad=Peers.ToArray();bad[0].Sector=null!;var dict=(IDictionary)Field("_peerShips");var old=dict[bad[0].Conn];dict[bad[0].Conn]=NewLive(bad[0].Ship,null!);
   try{Call("BroadcastShipStates",Tick);throw new Exception("failure not detected");}catch(TargetInvocationException e)when(e.InnerException is AggregateException){}finally{dict[bad[0].Conn]=old;}
   if(trace)Output.Append($"{Tick}|failure|atomic\n");
  }
  Call("BroadcastShipStates",Tick);Call("BroadcastShipsUpdate",Tick);Call("CompleteBroadcastSnapshot");Call("FlushBroadcastSnapshots");
  if(!trace)return;
  foreach(var f in Frames)Output.Append($"{Tick}|frame|{f.Peer}|{f.Key}|{(f.Guaranteed?1:0)}|{Convert.ToHexString(f.Bytes).ToLowerInvariant()}\n");
  foreach(var p in Peers){var cadence=((IDictionary)Field("_viewerPoseCadence"))[p.Conn];var live=((IDictionary)Field("_peerShips"))[p.Conn]!;var last=live.GetType().GetProperty("LastBroadcast",F)!.GetValue(live)!;bool ever=(bool)last.GetType().GetProperty("EverBroadcast")!.GetValue(last)!;Output.Append($"{Tick}|own|{p.Conn.Value}|{(ever?1:0)}\n");
   foreach(var ship in Ships)if(((HashSet<(ConnectionId,short)>)Field("_teammatePositionSent")).Contains((p.Conn,ship.Id)))Output.Append($"{Tick}|mate|{p.Conn.Value}|{ship.Id}|1\n");
   if(cadence is null)continue;var ct=cadence.GetType();var stamps=(IDictionary)ct.GetField("_stamps",F)!.GetValue(cadence)!;
   foreach(var s in Ships){var stamp=stamps[s.Id];if(stamp is null)continue;var t=stamp.GetType();Output.Append($"{Tick}|stamp|{p.Conn.Value}|{s.Id}|{D((double)t.GetField("LastPose",F)!.GetValue(stamp)!)}|{((bool)t.GetField("HasPose",F)!.GetValue(stamp)!?1:0)}|{t.GetField("Tier",F)!.GetValue(stamp)}\n");}
   Window(ct.GetField("Window",F)!.GetValue(cadence)!,p.Conn.Value,"age",4);
   Window(ct.GetField("TierWindow",F)!.GetValue(cadence)!,p.Conn.Value,"tier-age",3);
  }
  foreach(var s in Ships)Output.Append($"{Tick}|deviation|{s.Id}|{S(s.Deviation)}\n");
 }
 static void Window(object w,uint peer,string kind,int bands){for(int b=0;b<bands;b++){var band=w.GetType().GetMethod("Band",F)!.Invoke(w,[b])!;var bt=band.GetType();Output.Append($"{Tick}|{kind}|{peer}|{b}|{bt.GetField("Item1")!.GetValue(band)}|{D((double)bt.GetField("Item2")!.GetValue(band)!)}|{D((double)bt.GetField("Item3")!.GetValue(band)!)}|{D((double)bt.GetField("Item4")!.GetValue(band)!)}\n");}}
 static object NewLive(Ship s,Sector sector){var t=ST.GetNestedType("LiveShip",F)!;return Activator.CreateInstance(t,F,null,[s,sector,new PlayerScore(),new PlayerWallet(),0.0,(uint)0],null)!;}

    private sealed class LiveClient : ITransportSite
    {
        private readonly TcpTransport _transport;
        private readonly ConcurrentQueue<(ushort Fmid, string Hex)> _frames = new();

        internal LiveClient() => _transport = new TcpTransport(this);

        internal void Connect(ushort port, string name)
            => _transport.Join("127.0.0.1", port, name);

        internal void Send(byte[] message)
            => _transport.Send(ConnectionId.Server, FedPacket.Pack(new[] { message }), guaranteed: true);

        internal JsonArray Dump()
        {
            var array = new JsonArray();
            foreach (var (fmid, hex) in _frames)
                array.Add(new JsonObject { ["fmid"] = (int)fmid, ["hex"] = hex });
            return array;
        }

        public void OnPeerJoined(ConnectionId id, string name) { }
        public void OnPeerLeft(ConnectionId id) { }
        public void OnSessionLost() { }

        public void OnReceive(ConnectionId from, ReadOnlySpan<byte> data)
        {
            byte[][] messages;
            try { messages = FedPacket.Unpack(data); }
            catch (FedCrcException) { return; }
            foreach (var message in messages)
            {
                ushort fmid;
                try { fmid = FedMessageHeader.Read(message).Fmid; }
                catch (ArgumentException) { continue; }
                _frames.Enqueue((fmid, Convert.ToHexString(message).ToLowerInvariant()));
            }
        }

        internal void Dispose() => _transport.Shutdown();
    }

    private static int ClientMode(string portText, short side, string name)
    {
        var console = Console.Out;
        var client = new LiveClient();
        try
        {
            client.Connect(ushort.Parse(portText), name);
            client.Send(new LogonRequest
            {
                CharacterName = name,
                FedsrvVer = LogonRequest.MsgVer,
                Time = 100,
                DwCookie = uint.MaxValue,
                CrcFileList = -1,
            }.Encode());
            WaitUntil(() => _clientFrames(client, 2) > 0, 5000);
            client.Send(new PositionReq { SideId = side }.Encode());
            WaitUntil(() => _clientFrames(client, 128) > 0, 5000);
            for(uint tick=900;tick<=901;tick++) {
                bool second=side!=0;
                var pos=second?(tick==900?new Vector3(900,300,600):new Vector3(910,305,620)):(tick==900?new Vector3(10,20,30):new Vector3(11,22,33));
                uint time=1000000+(tick-900)*50;
                client.Send(new ShipUpdate{Time=time,Cookie=0,Payload=ClientShipUpdate.FromPose(time,pos,new Vector3(1,2,3),Orientation.Identity,0,new(0,0,0,-1),new float[3],0)}.Encode());
            }
            Thread.Sleep(2000);          // let the pose feed land
            client.Send(new Logoff().Encode());
            Thread.Sleep(300);
        }
        finally
        {
            client.Dispose();
        }
        console.Write(client.Dump().ToJsonString());
        return 0;
    }

    private static int _clientFrames(object client, int fmid)
    {
        var frames = (ConcurrentQueue<(ushort Fmid, string Hex)>)client.GetType()
            .GetField("_frames", F)!.GetValue(client)!;
        return frames.Count(f => f.Fmid == fmid);
    }

    private static void WaitUntil(Func<bool> condition, int millis)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(millis);
        while (DateTime.UtcNow < deadline && !condition()) Thread.Sleep(5);
    }

    /// <summary>Item 5 — the sweep-cost bench (`bench <sides> <ships> <ticks>`):
    /// a synthetic world where every ship is seen by every other side and each
    /// side has one seated peer, timed over whole begin/sweep/complete/flush
    /// ticks. Report only.</summary>

static void Client(string[] args)=>Environment.Exit(ClientMode(args[1],short.Parse(args[2]),args.Length>3?args[3]:"PosePilot"));
}
