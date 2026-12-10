using System.Collections;
using System.Text.Json.Nodes;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Server;
namespace RsProcessOracle;

// Explicit test setup only. Actual admission precedes the existing launch
// owner. No control, damage, score or outbound frame is scripted by this hook.
internal sealed class SessionProcess(Server server)
{
    readonly HashSet<Ship> launched=[];
    internal static SessionProcess? Create(Server server,string configPath)
    {
        var path=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configPath))!,"fixture.json");
        if(!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path))?["sessionFlight"]?.GetValue<bool>()!=true) return null;
        Program.Set(server,"_rand",new Random(20261207));
        return new SessionProcess(server);
    }
    internal void AfterTick()
    {
        var peers=(IDictionary)Program.Get(server,"_peerShips")!;
        foreach(DictionaryEntry peer in peers)
        {
            var live=peer.Value!;
            var ship=(Ship)live.GetType().GetProperty("Ship")!.GetValue(live)!;
            if(launched.Add(ship) && ship.StationId is not null) Program.Call(server,"PerformUndock",(ConnectionId)peer.Key,live);
        }
    }
    internal void Receipt()
    {
        var missions=(List<Mission>)Program.Get(server,"_missions")!;
        Console.WriteLine($"[session-fixture] ticks={Program.Get(server,"_loopIterations")} entities={missions.Sum(m=>m.Sectors.Sum(s=>s.Models.Count))} ships={missions.Sum(m=>m.Sectors.Sum(s=>s.Models.OfType<Ship>().Count()))}");
    }
}
