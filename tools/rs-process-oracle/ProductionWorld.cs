using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Server;

namespace RsProcessOracle;
internal sealed partial class LiveWorldProbe
{
    bool observeProduction;
    int productionCounter;
    readonly JsonArray productionPackets=[];
    public void BucketChangeEvent(BucketChange change,IBucketIgc bucket)
    {
        if(observeProduction)Program.Call(rules,"OnBucketChanged",change,(Bucket)bucket);
    }
    void SetupProduction(JsonNode root)
    {
        observeProduction=root["observeProduction"]?.GetValue<bool>() ?? false;
        if(!observeProduction)return;
        productionCounter=root["serverCounter"]?.GetValue<int>() ?? 1;
        Program.Set(rules,"_nextShipId",productionCounter);
        foreach(var id in root["inactiveSides"]?.AsArray() ?? [])mission.Sides.Single(s=>s.Id==id!.GetValue<short>()).Active=false;
        if(root["externalShipIds"] is JsonArray external)
        {
            var extra=Mission.Assemble(mission.Core,mission.Map,[new(0,"Other Gold",0),new(1,"Other Blue",1)],this,initialTime:0,research:new ResearchSettings {InitialMinersPerTeam=0},random:new Random(900));
            foreach(var id in external)
            {
                var ship=new Ship(id!.GetValue<short>(),mission.Core.HullTypes.Values.First(),default,default,Orientation.Identity);
                extra.PlaceShip(ship,extra.Sectors.First());
            }
            Program.Set(rules,"_missions",new List<Mission>{mission,extra});
        }
    }
    void ProductionObserved()
    {
        if(!observeProduction)return;
        // AllocateShipId's ordered creations remain ordered through int16 wrap.
        var added=mission.Sectors.SelectMany(s=>s.Models.OfType<Ship>()).Where(s=>!ships.Contains(s)).OrderBy(s=>unchecked((ushort)(s.Id-productionCounter))).ToArray();
        ships.AddRange(added);
        productionCounter=(int)Program.Get(rules,"_nextShipId")!;
    }
    void ProductionSnapshot(JsonObject snapshot)
    {
        snapshot["productionPackets"]=productionPackets.DeepClone();
        snapshot["productionJoin"]=new JsonArray(ships.Where(s=>s.IsNpc && mission.Sectors.Any(sec=>sec.Models.Contains(s))).Select(s=>(JsonNode)new JsonObject {
            ["ship"]=s.Id,["hull"]=s.HullType.HullId,["side"]=s.SideId,["sector"]=s.Sector?.Id,["station"]=s.StationId ?? -1,
            ["info"]=Program.Hex(((Allegiance.Core.Wire.PlayerInfo)Program.Call(rules,"BuildPlayerInfo",s,s.SideId!.Value,null,0,0,0,(short)0)!).Encode())
        }).ToArray());
        snapshot["serverCounter"]=(int)Program.Get(rules,"_nextShipId")!;
        snapshot["production"]=new JsonArray(ships.Where(s=>s.IsNpc && mission.Sectors.Any(sec=>sec.Models.Contains(s))).Select(s=>(JsonNode)new JsonObject {
            ["ship"]=s.Id,["drone"]=s.DroneTypeId,["builder"]=s.BuilderStationType?.StationTypeId,["waits"]=s.WaitsForBuildOrder,["laid"]=s.LayerLaidExpendableTypeId,
            ["pilot"]=s.PilotType,["autopilot"]=s.Autopilot
        }).ToArray());
    }
    void SetupNpcPolicies(JsonNode root)
    {
        composeAutomation=root["automation"]?.GetValue<bool>() ?? false;
        foreach(var row in root["npcPolicies"]?.AsArray() ?? [])
        {
            var ship=ships.Single(s=>s.Id==row!["ship"]!.GetValue<short>());
            ship.StayDocked=row!["stay"]?.GetValue<bool>() ?? false;
            ship.AcceptedCommandId=row["accepted"]?.GetValue<short>() ?? -1;
        }
        foreach(var row in root["wingmanAttacks"]?.AsArray() ?? [])
        {
            var ship=ships.Single(s=>s.Id==row!["ship"]!.GetValue<short>());
            var target=ships.Single(s=>s.Id==row!["target"]!.GetValue<short>());
            Program.Call(ship,"SetWingmanAttackOrder",target);
            ship.WingmanBehaviour=row!["behaviour"]?.GetValue<int>() ?? 0x22;
        }
    }
    bool composeAutomation;
    readonly JsonArray automationPackets=[];
    public void DroneChatEvent(Ship ship,short side,short sound,string text)
    {
        if(composeAutomation || observeProduction) Program.Call(rules,"BroadcastDroneChat",ship,side,sound,text);
    }
    void ApplyProductionFunding(JsonNode input)
    {
        foreach(var funding in input["productionFunding"]?.AsArray() ?? [])
        {
            var side=mission.Sides.Single(s=>s.Id==funding!["side"]!.GetValue<short>());
            int kind=funding!["kind"]!.GetValue<int>();short item=funding["item"]!.GetValue<short>();
            var bucket=side.Buckets.Single(b=>(int)b.ItemType==kind && (b.Development?.DevelopmentId ?? b.DroneType?.DroneTypeId ?? b.StationType?.StationTypeId)==item);
            bucket.AddMoney(funding["money"]!.GetValue<int>());
        }
    }
}
