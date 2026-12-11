using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
using Allegiance.Core.Sim;

namespace RsProcessOracle;
internal sealed partial class LiveWorldProbe
{
    bool composeCommands;
    readonly JsonArray commandPackets=[];
    void SetupCommands(JsonNode root) {
        composeCommands=root["commands"]?.GetValue<bool>() ?? false;
        if(!composeCommands)return;
        foreach(var row in root["pickupGoto"]?.AsArray() ?? [])
            ships.Single(s=>s.Id==row!["ship"]!.GetValue<short>()).GotoWaypoint=new(GotoKind.Waypoint,row!["cluster"]!.GetValue<short>(),ReadV(row["position"]!));
        Program.Set(rules,"_testSendCapture",(Action<ConnectionId,byte[]>)((peer,bytes)=>
            commandPackets.Add(new JsonObject {["peer"]=peer.Value,["hex"]=Program.Hex(bytes)})));
    }
}
