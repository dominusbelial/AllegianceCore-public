using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace RsProcessOracle;

// The same live Mission.Update graph as the simulation proof. Production
// broadcast methods decide every packet, key and guarantee. No frame feed.
internal sealed partial class LiveWorldProbe
{
    bool composePeriodic;
    readonly JsonArray periodicFrames=[];
    void SetupPeriodic(JsonNode root)
    {
        composePeriodic=root["periodic"]?.GetValue<bool>() ?? false;
        if(!composePeriodic)return;
        Program.Set(rules,"_nativeShipUpdates",true);
        Program.Set(rules,"_broadcastShipStatusChangeGate",true);
        Program.Set(rules,"_minUpdateHz",2.0);
        Program.Call(rules,"TestSetClusterInfoBytes",ClusterInfo.FromSectors(mission.Sectors).Encode());
        Program.Set(rules,"TestPublicationCapture",(Action<ConnectionId,byte[],int,bool>)((peer,bytes,key,guaranteed)=>
            periodicFrames.Add(new JsonObject { ["peer"]=peer.Value,["key"]=key,["guaranteed"]=guaranteed,["hex"]=Program.Hex(bytes) })));
    }
    JsonArray PeriodicSnapshot(uint tick)
    {
        periodicFrames.Clear();
        Program.Set(rules,"_loopIterations",(long)tick);
        Program.Set(rules,"TestUpdateCadenceClock",(Func<double>)(()=>mission.LastUpdate));
        // Server.Broadcast.cs:405-550, native FedSrv.CPP:4237-4254.
        foreach(string step in new[]{"SweepCrossSideExports","SweepCrossSideMineExports","SweepCrossSideDiscoveryExports","SweepCrossSideShipStatuses","SweepShipDetection"})Program.Call(rules,step);
        Program.Call(rules,"BroadcastShipStates",tick);
        foreach(string step in new[]{"BroadcastStationsUpdate","BroadcastAsteroidsUpdate","BroadcastProbesUpdate"})Program.Call(rules,step);
        ((ISet<short>)Program.Get(rules,"_objectSyncDirtySides")!).Clear();
        Program.Call(rules,"BroadcastShipsUpdate",tick);
        foreach(string step in new[]{"BroadcastSectorThreats","BroadcastShipWarnings","BroadcastMissileLock","BroadcastMissilesUpdate","BroadcastOwnShipMining","BroadcastOwnShipCloak","BroadcastMissileTrackWarning"})Program.Call(rules,step);
        return new JsonArray(periodicFrames.OrderBy(n=>n!["peer"]!.GetValue<uint>()).Select(n=>n!.DeepClone()).ToArray());
    }
}
