using System.Collections;
using System.Text.Json.Nodes;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Server;
namespace RsProcessOracle;

// Explicit test setup only. Actual admission precedes the existing launch
// owner. No control, damage, score or outbound frame is scripted by this hook.
internal sealed class SessionProcess(Server server,bool normal=false,bool freeze=false)
{
    readonly Mission initialMission=server.Missions[0];
    readonly HashSet<Ship> launched=[];
    internal bool FreezeAfterRotation=>freeze && normal && !ReferenceEquals(initialMission,server.Missions[0]);
    internal static SessionProcess? Create(Server server,string configPath)
    {
        var path=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configPath))!,"fixture.json");
        if(!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path))?["sessionFlight"]?.GetValue<bool>()!=true) return null;
        Program.Set(server,"_rand",new Random(20261207));
        var input=JsonNode.Parse(File.ReadAllText(path));
        return new SessionProcess(server,input?["normalGameScenario"]?.GetValue<bool>()==true,input?["freezeAfterRotation"]?.GetValue<bool>()==true);
    }
    internal void AfterTick()
    {
        var peers=(IDictionary)Program.Get(server,"_peerShips")!;
        foreach(DictionaryEntry peer in peers)
        {
            var live=peer.Value!;
            var ship=(Ship)live.GetType().GetProperty("Ship")!.GetValue(live)!;
            if(ship.Mission?.Stage==MissionStage.Started && launched.Add(ship) && ship.StationId is not null) Program.Call(server,"PerformUndock",(ConnectionId)peer.Key,live);
        }
    }
    internal void Receipt()
    {
        var missions=(List<Mission>)Program.Get(server,"_missions")!;
        Console.WriteLine($"[session-fixture] ticks={Program.Get(server,"_loopIterations")} entities={missions.Sum(m=>m.Sectors.Sum(s=>s.Models.Count))} ships={missions.Sum(m=>m.Sectors.Sum(s=>s.Models.OfType<Ship>().Count()))}");
        if(normal)Console.WriteLine($"[normal-fixture] rotations={(ReferenceEquals(initialMission,missions[0]) ? 0 : 1)} stage={missions[0].Stage}");
    }
}
