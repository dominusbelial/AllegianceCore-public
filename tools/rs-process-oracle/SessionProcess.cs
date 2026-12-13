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
    double? liveVictoryAfter;
    bool liveVictoryArmed;
    readonly Mission initialMission=server.Missions[0];
    readonly HashSet<Ship> launched=[];
    internal bool FreezeAfterRotation=>freeze && normal && !ReferenceEquals(initialMission,server.Missions[0]);
    internal static SessionProcess? Create(Server server,string configPath)
    {
        var path=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configPath))!,"fixture.json");
        if(!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path))?["sessionFlight"]?.GetValue<bool>()!=true) return null;
        Program.Set(server,"_rand",new Random(20261207));
        var input=JsonNode.Parse(File.ReadAllText(path));
        return new SessionProcess(server,input?["normalGameScenario"]?.GetValue<bool>()==true,input?["freezeAfterRotation"]?.GetValue<bool>()==true) {liveVictoryAfter=input?["liveVictoryAfterSeconds"]?.GetValue<double>()};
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
        double now=(double)Program.Get(server,"_simNow")!;
        if(!liveVictoryArmed&&liveVictoryAfter is {} at&&now>=at&&peers.Count>=3)
        {
            var mission=server.Missions.Single();var core=mission.Core;
            var shooter=new Ship(900,core.HullTypes[0],new Allegiance.Core.Collision.Vector3(20000,0,0),Allegiance.Core.Collision.Vector3.Zero,Allegiance.Core.Sim.Orientation.Identity){SideId=0};
            var victim=new Ship(901,core.HullTypes[0],new Allegiance.Core.Collision.Vector3(20000,0,-65),Allegiance.Core.Collision.Vector3.Zero,Allegiance.Core.Sim.Orientation.Identity){SideId=1};
            mission.PlaceShip(shooter,mission.Sectors[0].Id);mission.PlaceShip(victim,mission.Sectors[0].Id);
            shooter.InitClock(now);victim.InitClock(now);shooter.MountPart(core.PartTypes[101],1,0,240);
            victim.SetFraction(0.01f);shooter.StateM=32768;
            liveVictoryArmed=true;
            Console.WriteLine("[live-finale-fixture] combat ships admitted; victory belongs to the simulation");
        }
    }
    internal void Receipt()
    {
        var missions=(List<Mission>)Program.Get(server,"_missions")!;
        Console.WriteLine($"[session-fixture] ticks={Program.Get(server,"_loopIterations")} entities={missions.Sum(m=>m.Sectors.Sum(s=>s.Models.Count))} ships={missions.Sum(m=>m.Sectors.Sum(s=>s.Models.OfType<Ship>().Count()))}");
        if(normal)Console.WriteLine($"[normal-fixture] rotations={(ReferenceEquals(initialMission,missions[0]) ? 0 : 1)} stage={missions[0].Stage}");
    }
}
