using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
namespace MetricsOracle;
internal static partial class Program {
 static void Receipts() {
  Time(Root);BuildWorld();var server=new Server();server._config.Bots.CivStrategy=B(Root["strategy"]);World.Cookie=(uint)L(Root["cookie"]);var skills=new SkillTelemetry(L(Root["match"],7),A(Root["sides"]).Select(s=>(short)I(s)));World.Skills=skills;
  var pods=new PodTripTelemetry(Console.WriteLine);
  if(Root["home"] is{}h) {
   var type=DataStationTypeIGC.Decode(new byte[DataStationTypeIGC.Size])with{StationTypeId=(short)I(h["type"],1),SabmCapabilities=DataStationTypeIGC.SabmRestart,Radius=(float)D(h["radius"],100),ModelName=S(h["model"],"base")};
   var data=DataStationIGC.Decode(new byte[DataStationIGC.Size])with{StationId=(short)I(h["id"],10),StationTypeId=type.StationTypeId,ClusterId=(short)I(h["sector"]),SideId=0,Position=[0,0,0],Forward=[0,0,1],Up=[0,1,0],Rotation=[0,0,0,1],Name="Home"};
   World.PlaceStation(new Station(data,type),World.Sectors[data.ClusterId]);
  }
  foreach(var step in A(Root["steps"])) {var s=step!;Time(s);switch(S(s["op"])) {
   case "skill":for(int i=0;i<I(s["count"],1);i++)skills.Record(s["side"] is null?null:(short)I(s["side"]),(ShowcaseSkill)I(s["skill"]));break;
   case "damage":for(int i=0;i<I(s["count"],1);i++)skills.Damage(s["side"] is null?null:(short)I(s["side"]),B(s["station"]),(byte)I(s["type"]));break;
   case "skills":skills.Write(Console.Out,B(s["final"]));break;
   case "research":var side=World.Sides[0];var dev=DataDevelopmentIGC.Decode(new byte[DataDevelopmentIGC.Size])with{DevelopmentId=(short)I(s["tech"]),Name=S(s["name"])};server.Research(World,side,dev,D(s["sim"]));break;
   case "researchSummary":server.Summary(World,L(s["match"],7));break;
   case "begin":var ship=Ships[(short)I(s["ship"])];typeof(Ship).GetProperty("LifepodTimeToDie")!.SetValue(ship,s["deadline"] is null?null:D(s["deadline"]));pods.Begin(ship,D(s["sim"]));break;
   case "pod":var p=Ships[(short)I(s["ship"])];if(s["sector"] is{}sector){p.Sector?.Remove(p);World.PlaceShip(p,World.Sectors[I(sector)]);}if(s["pos"] is{}pos)p.Position=V(pos);if(s["vel"] is{}vel)p.Velocity=V(vel);if(s["docked"] is{}docked)p.StationId=B(docked)?(short)10:null;
    if(s["outcome"] is{}outcome)pods.End(p,D(s["sim"]),S(outcome));else pods.Sample(D(s["sim"]));break;
   case "podWindow":pods.Flush(D(s["sim"]));break;
   case "playlog":PlayLog(s);break;
  }}
 }
 static void PlayLog(System.Text.Json.Nodes.JsonNode s) {
  var blocked=B(s["failure"]);if(blocked)File.WriteAllText(Path.Combine(Dir,"blocked"),"synthetic");
  var config=new PlayLogConfig{Path=Path.Combine(Dir,blocked?"blocked/plays.jsonl":"plays.jsonl"),MaxFileBytes=L(s["maxBytes"],4096)};
  // Seed only synthetic monthly files; the production writer prunes old names.
  if(!blocked)File.WriteAllText(Path.Combine(Dir,"plays-2025-01.jsonl"),"old\n");
  Clock.UtcReads=0;Clock.UtcSamples.Clear();foreach(var tick in A(s["clockTicks"]))Clock.UtcSamples.Enqueue(DateTimeOffset.UnixEpoch.AddTicks(L(tick)));
  using var writer=new PlayLogWriter(config);
  foreach(var e in A(s["entries"])) {
   var civs=new[]{new PlayCiv(0,1,"Alpha<&>"),new PlayCiv(1,3,"Beta")};
   var start=DateTimeOffset.UnixEpoch.AddTicks(L(e!["startTicks"]));var end=DateTimeOffset.UnixEpoch.AddTicks(L(e["endTicks"]));
   if(S(e["type"])=="session")writer.TryWrite(new PlaySessionEntry(start,end,D(e["seconds"]),S(e["callsign"]),S(e["kind"],"guest"),S(e["client"],"browser"),S(e["id"]),civs,civs[0],I(e["kills"]),I(e["deaths"]),I(e["ejects"]),B(e["launched"])));
   else writer.TryWrite(new PlayMatchEntry(S(e["id"]),start,end,civs,"synthetic",I(e["humans"],2),I(e["bots"],1),e["winner"] is null?null:(short)I(e["winner"])));
  }
  writer.Dispose();if(s["clockTicks"] is not null)State.AppendLine($"clock-reads|{Clock.UtcReads}");
 }
}
