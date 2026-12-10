using Allegiance.Core.Transport;
namespace MetricsOracle;
internal static partial class Program {
 static void Cadence(){var server=new Server{_minUpdateHz=D(Root["minHz"],2),_broadcastInterestTiersEnabled=B(Root["tiers"]),_updateAgeWindowStart=D(Root["now"])};
 foreach(var step in A(Root["steps"])){var s=step!;var id=new ConnectionId((uint)L(s["peer"]));switch(S(s["op"])){
  case "observe":if(!server._viewerPoseCadence.TryGetValue(id,out var v))server._viewerPoseCadence[id]=v=new();
   foreach(var row in A(s["ages"]))v.Window.RecordBand(I(row![0]),D(row[1]),B(row[2]));foreach(var row in A(s["tierAges"]))v.TierWindow.RecordBand(I(row![0]),D(row[1]),B(row[2]));v.Tracked.Clear();v.Tracked.AddRange(Enumerable.Range(0,I(s["pairs"])).Select(n=>(short)n));v.Older1=I(s["older1"]);v.Older3=I(s["older3"]);v.PacketBytes+=L(s["packetBytes"]);v.ExtraBytes+=L(s["extraBytes"]);v.Promotions+=L(s["promotions"]);for(int j=0;j<3;j++)v.MessagesByTier[j]+=L(s["messages"]?[j]);break;
  case "retire":server.RetireAge(id);break;
  case "report":Console.WriteLine(server.TakeUpdateAgeReport(D(s["now"])));break;
 }} }
}
