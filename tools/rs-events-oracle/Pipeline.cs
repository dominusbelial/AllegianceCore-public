using System.Collections;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
internal static partial class Program {
 static bool Full;
 static void SetupPipeline(JsonNode root){
  Full=Bool(root["full"]);Set("_nativeBroadcastOrder",Bool(root["native_order"]));Set("_nativeShipUpdates",Bool(root["native_pose"],true));Set("_broadcastShipStatusChangeGate",Bool(root["gate"],true));Set("_broadcastParallelBuild",Bool(root["parallel"]));Set("_broadcastMaxParallelism",4);Set("_minUpdateHz",0.0);Set("_broadcastInterestTiersEnabled",false);Mission.Stage=(MissionStage)Int(root["stage"],2);
  if(Bool(root["cluster_info"]))Call("TestSetClusterInfoBytes",ClusterInfo.FromSectors(Mission.Sectors).Encode());
 }
 static void After(Action project)=>Call("BroadcastAfterMissionUpdate",project);
 static void PipelineBefore(){if(!Full)return;Call("BroadcastBeforeMissionUpdate");}
 static void PipelineAfterPrefix(){if(!Full)return;After(()=>Call("SweepCrossSideExports"));After(()=>Call("SweepCrossSideShipStatuses"));After(()=>Call("SweepShipDetection"));After(()=>Call("BroadcastShipStates",Tick));}
 static void PipelineRanked(){if(Full)After(()=>Call("BroadcastShipsUpdate",Tick));}
}
