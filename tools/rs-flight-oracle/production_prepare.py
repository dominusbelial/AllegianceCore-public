"""Generate fixture-only plumbing in scratch. Checked-in C# stays unchanged.
All commands call TestProcessDatagram; labels observe diagnostics and sends.
"""
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h56/chain'

def replace_once(s,old,new):
 assert s.count(old)==1,(old,s.count(old))
 return s.replace(old,new,1)

def prepare():
 p=SCRATCH/'DockWorld.cs';s=p.read_text()
 needle='  var raw=bytes.ToArray();'
 s=replace_once(s,needle,'''  if(root.TryGetProperty("productionHulls",out var ph))foreach(var row in ph.EnumerateArray())Add(IgcObjectType.HullType,Convert.FromHexString(row.GetString()!));
  if(root.TryGetProperty("productionParts",out var pp))foreach(var row in pp.EnumerateArray())Add(IgcObjectType.PartType,Convert.FromHexString(row.GetString()!));
'''+needle)
 p.write_text(s)
 s=(HERE/'Flight.cs').read_text()
 s=replace_once(s,' bool flightNpcState;',' bool flightNpcState;\n bool flightProduction;')
 s=replace_once(s,'  Trace.Enabled=false;','''  flightProduction=root.TryGetProperty("production",out var production)&&production.GetBoolean();
  if(flightProduction)foreach(var row in root.GetProperty("ships").EnumerateArray()){
   var live=Server.Ships.FirstOrDefault(l=>l.Ship.Id==row.GetProperty("id").GetInt16());
   if(live is not null){live.Wallet.Money=row.TryGetProperty("wallet",out var money)?money.GetInt32():10000;
    live.Ship.RefundableHullValue=row.TryGetProperty("refundableHull",out var refund)?refund.GetInt32():0;
   }
  }
  Trace.Enabled=false;''')
 a=s.index('  if(mode=="route"){');b=s.index('   if(mode=="echo"){',a)
 s=s[:a]+'  if(mode=="wire"||mode=="echo"||mode=="route"){\n'+s[b:]
 s=replace_once(s,'   // Production framing/CRC;', '''   var routed=flightProduction&&FedMessageHeader.Read(bytes).Fmid is 4 or 33 or 34;
   var routeShip=Server.Ships.FirstOrDefault(l=>l.Ship.Id==peer)?.Ship;
   // Production framing/CRC;''')
 needle='   foreach(var line in log.ToString().Split(\'\\n\')){'
 s=replace_once(s,needle,'''   if(routed){
    var fmid=FedMessageHeader.Read(bytes).Fmid;
    var text=log.ToString();
    var budgets=(Dictionary<ConnectionId,(int Budget,long Tick)>)Field(Server,"_chatBudgets")!;
    bool budgetRefused=budgets.TryGetValue(new(peer),out var budget)&&budget.Budget<0;
    var outcome=routeShip is null?"no-ship":fmid==4
     ?routeShip.Mission is null?"not-started":text.Contains("unknown hull")?"noack":text.Contains("REFUSED")?"refuse":"ack"
     :routeShip.Mission is null||routeShip.Mission.Stage!=MissionStage.Started?"not-started"
     :routeShip.StationId is not null||routeShip.Sector is null||routeShip.Dead||routeShip.SideId is not >=0?"not-flying"
     :routeShip.ParentShip is not null?"boarded"
     :fmid==34?budgetRefused?"refused":text.Contains("-> SWAP_PART(34)")?"swapped":"noop"
     :text.Contains("-> DROP_PART(33)")?"dropped":text.Contains("silent no-op")?"noop":"badreq";
    // Label after trap diagnostics, as in the Rust observation callback.
    flightRouteOutcome=(peer,outcome);
   }
'''+needle)
 needle='  }else if(mode=="state"){'
 s=replace_once(s,needle,'''   if(flightRouteOutcome is {} result){Trace.Add("routing-result",result.Peer,result.Outcome);flightRouteOutcome=null;}
  }else if(mode=="production-state"){
   var live=Server.Ships.First(l=>l.Ship.Id==c.GetProperty("id").GetInt16());
   if(c.TryGetProperty("wallet",out var wallet))live.Wallet.Money=wallet.GetInt32();
   if(c.TryGetProperty("cargoAmount",out var amount))live.Ship.SetCargoPartAmount(0,amount.GetInt32());
  }else if(mode=="state"){''')
 s=replace_once(s,' bool flightProduction;',' bool flightProduction;\n (uint Peer,string Outcome)? flightRouteOutcome;')
 # Keep inventory/money observations after the unchanged world dump.
 needle=' public void DumpFlight(){'
 s=replace_once(s,needle,needle)
 # Dump money at the very end, matching Rust's owner projection.
 pos=s.rfind('\n }\n}')
 s=s[:pos]+'''\n  if(flightProduction)foreach(var live in Server.Ships){
   Trace.Add("route",live.Ship.Id,"money",live.Wallet.Money,live.Ship.RefundableHullValue,Trace.F(live.Ship.Fraction),Trace.F(live.Ship.ShieldFraction));
  }'''+s[pos:]
 (SCRATCH/'Flight.cs').write_text(s)

if __name__=='__main__':prepare()
