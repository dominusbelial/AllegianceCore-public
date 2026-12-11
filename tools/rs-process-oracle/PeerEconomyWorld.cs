using System.Collections;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using DockStation = Allegiance.Core.Model.DockStation;

namespace RsProcessOracle;

/// <summary>Observations only: all purchases, wallet credits and acknowledgements
/// run through the production server's dispatch and Mission.Update callbacks.</summary>
internal sealed partial class LiveWorldProbe
{
    bool composePeerEconomy;
    readonly JsonArray economyPackets=[];
    readonly Dictionary<Ship,PlayerWallet> retainedWallets=[];
    readonly Dictionary<uint,object> parkedEconomy=[];
    int StoredWallet(Ship ship)
    {
        if(Program.Call(rules,"LiveOf",ship) is {} live)
            retainedWallets[ship]=(PlayerWallet)live.GetType().GetProperty("Wallet")!.GetValue(live)!;
        return retainedWallets.TryGetValue(ship,out var wallet) ? wallet.Money : 0;
    }
    // Server.Lifecycle.cs:953 wires this same production payout callback.
    public void PaydayEvent(ISideIgc side,float income)
    {
        if(sessionPeers.Count>0)Program.Call(rules,"OnPayday",side,income);
    }
    void SetupPeerEconomy(JsonNode root)
    {
        composePeerEconomy=root["peerEconomy"]?.GetValue<bool>() ?? false;
        if(!composePeerEconomy)return;
        var peers=(IDictionary)Program.Get(rules,"_peerShips")!;
        foreach(var (peer,ship) in sessionPeers)
        {
            var live=peers[new ConnectionId(peer)]!;
            var wallet=(PlayerWallet)live.GetType().GetProperty("Wallet")!.GetValue(live)!;
            wallets[ship.Id]=wallet;
            lives[ship.Id]=live;
            var row=root["ships"]!.AsArray().Single(r=>r!["id"]!.GetValue<short>()==ship.Id)!;
            wallet.Money=row["wallet"]?.GetValue<int>() ?? 0;
            retainedWallets[ship]=wallet;
            if(row["freeSpawn"]?.GetValue<bool>() ?? false)ship.MarkSpawnLoadoutFree();
        }
        foreach(var pair in root["autoDonate"]?.AsArray() ?? [])
            wallets[pair![0]!.GetValue<short>()].AutoDonateTarget=ships.Single(s=>s.Id==pair[1]!.GetValue<short>());
        Program.Set(rules,"_testSendCapture",(Action<ConnectionId,byte[]>)((peer,bytes)=> {
            if(composeAutomation && FedPacket.Unpack(bytes).Any(m=>FedMessageHeader.Read(m).Fmid==23))
                automationPackets.Add(new JsonObject {["peer"]=peer.Value,["hex"]=Program.Hex(bytes)});
            if(observeProduction && FedPacket.Unpack(bytes).Any(m=>FedMessageHeader.Read(m).Fmid is 8 or 10 or 23 or 65 or 75 or 76 or 993))
                productionPackets.Add(new JsonObject {["peer"]=peer.Value,["hex"]=Program.Hex(bytes)});
            if(FedPacket.Unpack(bytes).Any(m=>FedMessageHeader.Read(m).Fmid is 5 or 7 or 28 or 30 or 60 or 61 or 94 or 114 or 156 or 162 or 164))
                economyPackets.Add(new JsonObject {["peer"]=peer.Value,["hex"]=Program.Hex(bytes)});
        }));
    }
    void RecognizeFixtureTreasures(JsonNode tick)
    {
        foreach(var row in tick["hitTreasures"]?.AsArray() ?? [])
        {
            var ship=ships.Single(s=>s.Id==row!["ship"]!.GetValue<short>());
            var treasure=mission.Sectors.SelectMany(s=>s.Models.OfType<Treasure>()).ElementAt(row!["index"]!.GetValue<int>());
            if(!HitTreasureEvent(mission.LastUpdate,ship,treasure))throw new InvalidDataException("site pickup refused");
            Program.Call(rules,"PerformTreasurePickup",ship,treasure);
        }
    }
    void FixturePeerConnections(JsonNode tick)
    {
        var peers=(IDictionary)Program.Get(rules,"_peerShips")!;
        foreach(var row in tick["peerConnected"]?.AsArray() ?? [])
        {
            uint peer=row![0]!.GetValue<uint>();var connection=new ConnectionId(peer);
            if(row[1]!.GetValue<bool>())
            {
                if(parkedEconomy.Remove(peer,out var live))peers[connection]=live;
            }
            else if(peers[connection] is {} live)
            {
                parkedEconomy[peer]=live;peers.Remove(connection);
            }
        }
    }
    void EconomyHostActions(JsonNode tick)
    {
        foreach(var row in tick["hostActions"]?.AsArray() ?? [])
        {
            var ship=ships.Single(s=>s.Id==row!["ship"]!.GetValue<short>());
            switch(row!["kind"]!.GetValue<string>())
            {
                case "killStation":
                    var victim=mission.GetStations().Single(s=>s.StationId==row["station"]!.GetValue<short>());
                    if(victim.ReceiveDamage(0,1000000,mission.LastUpdate,default,default,null)!=DamageResult.Killed)throw new InvalidDataException("station kill refused");
                    mission.Sectors.Single(s=>s.Id==victim.ClusterId).RemoveStation(victim);
                    break;
                case "dock":
                    var station=new DockStation(mission.GetStations().Single(s=>s.StationId==row["station"]!.GetValue<short>()).Data);
                    if(!(bool)Program.Call(host,"DockWithStationEvent",ship,station)!)throw new InvalidDataException("dock refused");
                    break;
                case "board":
                    if(!(bool)Program.Call(rules,"PerformBoard",ship,ships.Single(s=>s.Id==row["carrier"]!.GetValue<short>()))!)throw new InvalidDataException("board refused");
                    break;
                case "removePart":
                    if(!ship.TryRemovePart((EquipmentType)row["et"]!.GetValue<int>(),row["mount"]!.GetValue<byte>(),out _))throw new InvalidDataException("remove refused");
                    break;
                default:throw new InvalidDataException("host action");
            }
        }
    }
    void PeerEconomySnapshot(JsonObject snapshot)
    {
        snapshot["economyPackets"]=economyPackets.DeepClone();
        snapshot["paidHull"]=new JsonArray(ships.Where(s=>mission.Sectors.Any(sec=>sec.Models.Contains(s))).Select(s=>(JsonNode)new JsonObject {["ship"]=s.Id,["value"]=s.RefundableHullValue}).ToArray());
        snapshot["desired"]=new JsonArray(sessionPeers.Select(p=>(JsonNode)new JsonObject {["peer"]=p.Peer,["parts"]=new JsonArray((wallets[p.Ship.Id].DesiredLoadout ?? []).Select(t=>(JsonNode)JsonValue.Create(t.PartId)!).ToArray())}).ToArray());
    }
}
