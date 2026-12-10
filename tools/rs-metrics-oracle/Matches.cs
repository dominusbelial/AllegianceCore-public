namespace MetricsOracle;
internal static partial class Program {
 static void Matches(){BuildWorld();var server=new Server{_cap=D(Root["cap"])};foreach(var step in A(Root["steps"])){var s=step!;switch(S(s["op"])){
  case "match":server._matchups[World]=new(L(s["match"]),I(s["seed"]),S(s["goals"]),S(s["homes"]),S(s["map"]));OwnerLines.Matchup(0,server.MatchDetails(World));break;
  case "over":OwnerLines.Over(0,s["winner"] is null?(short)-1:(short)I(s["winner"]),I(s["peers"]),I(s["packetBytes"]),server.MatchDetails(World));break;
  case "armed":OwnerLines.Armed(S(s["epoch"]),(short)I(s["side"]),D(s["deadline"]),I(s["timeout"]));break;
  case "deadline":OwnerLines.Deadline((short)I(s["winner"]),S(s["criterion"]),S(s["values"]),S(s["epoch"]),(short)I(s["side"]));break;
  case "cap":OwnerLines.Cap((short)I(s["winner"]),S(s["criterion"]),S(s["values"]),D(s["elapsed"]));break;
 }} }
}
