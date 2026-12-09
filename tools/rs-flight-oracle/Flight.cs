using System.Collections;
using System.Reflection;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
sealed partial class World {
 long flightNowMs;
 bool flightNpcState;
 public void SetupFlight(JsonElement root){
  Server.LocalTraining=root.TryGetProperty("localTraining",out var training)&&training.GetBoolean();
  flightNpcState=root.TryGetProperty("npcFlightState",out var enabled)&&enabled.GetBoolean();
  Trace.Enabled=false;
  CaptureFlightPackets();
  if(!root.TryGetProperty("chain",out var chain)||!chain.GetBoolean())Set(Mission,"_nextObjectId",1500);
  Set(Server,"_trapHackLimiter",new Allegiance.Server.TrapHackRateLimiter(8,1000,()=>flightNowMs));
#if FLIGHT_PROBE
  Allegiance.Server.FlightProbe.Owner=(peer,sender,target,kind)=>Trace.Add("owner",peer,sender,target,kind);
  Allegiance.Server.FlightProbe.Receipt=(peer,outcome)=>Trace.Add("receipt",peer,outcome);
#endif
  Trace.Enabled=true;
 }
 void CaptureFlightPackets(){Server._testSendCapture=(peer,p)=>Trace.Add("packet",peer.Value,Convert.ToHexString(p).ToLowerInvariant());}
 public void ApplyFlight(JsonElement c){
  string mode=c.GetProperty("mode").GetString()!;
  double now=c.TryGetProperty("now",out var n)?D(n):1000;
  flightNowMs=(long)(now*1000);
  Set(Server,"_simNow",now);Set(Server,"_loopIterations",(long)Trace.Tick);Set(Mission,"<LastUpdate>k__BackingField",now);
  if(mode=="route"){
   uint peer=c.GetProperty("peer").GetUInt32();var bytes=Convert.FromHexString(c.GetProperty("hex").GetString()!);ushort fmid=FedMessageHeader.Read(bytes).Fmid;
   Trace.Add("input",peer,Convert.ToHexString(bytes).ToLowerInvariant());
   if(fmid==34){var u=SwapPart.Decode(bytes);Trace.Add("route",peer,34,(short)u.EtOld,u.MountOld,u.MountNew);}
   else if(fmid==33){var u=DropPart.Decode(bytes);Trace.Add("route",peer,33,(short)u.Et,u.Mount);}
   else if(fmid==4){var u=BuyLoadoutRequest.Decode(bytes);Trace.Add("route",peer,4,u.HullId,u.Parts.Count,u.FLaunch?1:0);}
   else throw new InvalidDataException("production routing fixture");
   Trace.Add("routing-result",peer,"routed to rules::production (RS-H49)");
  }else if(mode=="wire"||mode=="echo"){
   if(mode=="echo"){
    uint owner=c.GetProperty("peer").GetUInt32();var ship=Ship((int)owner);var pu=Call(Server,"EnsurePeerUpdate",new ConnectionId(owner))!;
    uint clock=unchecked((uint)((long)Math.Round(now*1000)+(c.TryGetProperty("deltaMs",out var delta)?delta.GetInt32():0)));
    var offset=c.TryGetProperty("offset",out var off)?off.GetSingle():0;
    var position=ship.Position+new Vector3(offset,0,0);
    var update=new ShipUpdate{Time=clock,Cookie=(byte)Field(pu,"Cookie")!,Payload=ClientShipUpdate.FromPose(clock,position,ship.Velocity,ship.Orientation,ship.StateM,ship.Controls,ship.TurnRates.ToArray(),0)};
    var node=System.Text.Json.Nodes.JsonNode.Parse(c.GetRawText())!;node["mode"]="wire";node["hex"]=Convert.ToHexString(update.Encode()).ToLowerInvariant();
    using var input=JsonDocument.Parse(node.ToJsonString());ApplyFlight(input.RootElement);return;
   }
   uint peer=c.GetProperty("peer").GetUInt32();
   var bytes=Convert.FromHexString(c.GetProperty("hex").GetString()!);
   Trace.Add("input",peer,Convert.ToHexString(bytes).ToLowerInvariant());
   // Production framing/CRC; every command is decoded by ProcessInboundPacket.
   using var log=new StringWriter();var previous=Console.Out;
   try{Console.SetOut(log);Server.TestProcessDatagram(new(peer),c.TryGetProperty("packet",out var packet)&&packet.GetBoolean()?bytes:FedPacket.Pack([bytes]));}finally{Console.SetOut(previous);}
   foreach(var line in log.ToString().Split('\n')){
    if(!line.StartsWith("[traphack] kind=",StringComparison.Ordinal))continue;
    var match=System.Text.RegularExpressions.Regex.Match(line,"kind=([^ ]+) check=\"([^\"]*)\" site=([^ ]+)");
    if(!match.Success)throw new InvalidDataException("trap observation shape");
    Trace.Add("trap",peer,match.Groups[1].Value,match.Groups[2].Value,match.Groups[3].Value);
   }
  }else if(mode=="state"){
   var s=Ship(c.GetProperty("id").GetInt32());
   if(c.TryGetProperty("wing",out var wing))s.WingId=wing.GetInt16();
   if(c.TryGetProperty("offer",out var offer))s.PendingTreasureOffer=(offer[0].GetInt16(),offer[1].GetInt16());
   if(c.TryGetProperty("stage",out var stage))Mission.Stage=(MissionStage)stage.GetInt32();
   if(c.TryGetProperty("clock",out var clock))s.InitClock(D(clock));
   if(c.TryGetProperty("ghost",out var ghost)){
    var live=Server.Ships.First(l=>l.Ship==s);live.PlayerScore.Deaths=ghost.GetBoolean()?2:0;Mission.Lives=1;
   }
   if(c.TryGetProperty("cookie",out var cookie)){var pu=Call(Server,"EnsurePeerUpdate",new ConnectionId((uint)s.Id))!;Set(pu,"Cookie",cookie.GetByte());}
   if(c.TryGetProperty("native",out var native)){var pu=Call(Server,"EnsurePeerUpdate",new ConnectionId((uint)s.Id))!;Set(pu,"NativeClient",native.GetBoolean());}
   if(c.TryGetProperty("sectorNull",out var sectorNull)&&sectorNull.GetBoolean())s.Sector=null;
   if(c.TryGetProperty("leader",out var leader))Mission.Sides.First(x=>x.Id==s.SideId).LeaderShipId=leader.GetBoolean()?s.Id:(short)-1;
   if(c.TryGetProperty("queued",out var queued))Server.QueueCommandForPlayer(s,queued[0].GetInt16(),Ship(queued[1].GetInt32()));
   if(c.TryGetProperty("parent",out var parent)){
    s.ParentShip=parent.ValueKind==JsonValueKind.Null?null:Ship(parent.GetInt32());
    s.TurretId=c.TryGetProperty("turret",out var turret)&&turret.ValueKind!=JsonValueKind.Null?turret.GetInt16():null;
   }
   if(c.TryGetProperty("turn",out var turn))for(int k=0;k<3;k++)s.SetTurnRate(k,F(turn[k]));
  }else {
   bool enabled=Trace.Enabled;Trace.Enabled=false;ApplyTransit(c);Trace.Enabled=enabled;
  }
 }
 public void DumpFlight(){
  Trace.Add("rng",Random.Draws);
  foreach(var s in Ships){
   Trace.Add("state",s.Id,Trace.V(s.Position),Trace.V(s.Velocity),Trace.O(s.Orientation),Trace.F(s.TurnRates[0]),Trace.F(s.TurnRates[1]),Trace.F(s.TurnRates[2]),Trace.F(s.Controls.Yaw),Trace.F(s.Controls.Pitch),Trace.F(s.Controls.Roll),Trace.F(s.Controls.Throttle),Trace.F(s.Energy),Trace.F(s.Fuel),s.Ammo,s.StateM,s.HullType.HullId,s.ParentShip?.Id??-1,s.TurretId??-1,s.StationId??-1,s.Sector?.Id??-1,s.Mission is null?0:1,s.WingId);
   if(flightNpcState)Trace.Add("npc",s.Id,s.StayDocked?1:0,s.AcceptedCommandId,s.AcceptedTarget?.StationId??-1,s.QueuedTarget?.StationId??-1,s.PickupTarget?.Id??-1);
   Trace.Add("offer",s.Id,s.PendingTreasureOffer?.PartTypeId??-1,s.PendingTreasureOffer?.Amount??-1);
   var dict=(IDictionary)Field(Server,"_peerShipUpdate")!;object? pu=dict[new ConnectionId((uint)s.Id)];
   T P<T>(string key,T fallback)=>pu is null?fallback:(T)Field(pu,key)!;
   Trace.Add("authority",s.Id,P<byte>("Cookie",0),P("NativeClient",false)?1:0,P("HasClientTime",false)?1:0,P<uint>("LastClientTime",0),Trace.D(P("LastPoseAt",double.NegativeInfinity)),P("HasMovementAnchor",false)?1:0,Trace.D(P("MovementBudgetAt",0d)),Trace.F(P("MovementCredit",0f)),Trace.V(P("LastPosePosition",Vector3.Zero)),P("Accepted",0L),P("Rejected",0L),(int)s.PlayerWarpState,Trace.D(s.TimeNextWarp));
   var relays=(Dictionary<short,(uint TimeMs,ControlData Controls,Orientation Orientation)>)Field(Server,"_lastTurretUpdates")!;
   if(relays.TryGetValue(s.Id,out var relay))Trace.Add("relay",s.Id,((HashSet<Ship>)Field(Server,"_pendingTurretRelays")!).Contains(s)?1:0,relay.TimeMs,Trace.F(relay.Controls.Yaw),Trace.F(relay.Controls.Pitch),Trace.F(relay.Controls.Roll),Trace.F(relay.Controls.Throttle),Trace.O(relay.Orientation));
   Trace.Add("orders",s.Id,s.QueuedCommandId,s.QueuedShipTarget?.Id??-1,s.AcceptedShipCommandId,s.AcceptedShipTarget?.Id??-1,s.CurrentCommandId,s.CommandTarget?.Id??-1,Trace.F(s.MissileLock));
   foreach(var part in s.Parts)Trace.Add("part",s.Id,part.PartId,part.MountId,part.Amount,Trace.F(part.MountedFraction),Trace.D(part.TimeLoaded));
   for(int k=0;k<s.CargoHold.Count;k++)if(s.CargoHold[k]is {} part)Trace.Add("cargo",s.Id,k,part.PartId,part.Amount,Trace.F(part.MountedFraction),Trace.D(part.TimeLoaded));
  }
  foreach(var t in Mission.Sectors.SelectMany(s=>s.Models).OfType<Treasure>()){
   var data=t.ExportData();Trace.Add("treasure",data.ObjectId,Trace.V(new(data.P0[0],data.P0[1],data.P0[2])),Trace.V(new(data.V0[0],data.V0[1],data.V0[2])),Trace.F(data.Lifespan),data.Time0,data.TreasureId,data.ClusterId,data.Amount,(int)data.TreasureCode,data.CreateNow?1:0);
  }
 }
}
