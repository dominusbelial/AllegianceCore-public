using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;

namespace RsProcessOracle;
internal sealed partial class LiveWorldProbe
{
    readonly List<(uint Peer,Ship Ship)> sessionPeers=[];
    bool composeHostDeath;
    TcpTransport? deathTransport;
    sealed class QuietSite:ITransportSite {
        public void OnPeerJoined(ConnectionId id,string name) {}
        public void OnPeerLeft(ConnectionId id) {}
        public void OnReceive(ConnectionId id,ReadOnlySpan<byte> bytes) {}
        public void OnSessionLost() {}
    }
    // The ordinary host wires this delegate at Server.Lifecycle.cs:962.
    public bool LandOnCarrierEvent(IShipIgc carrier,IShipIgc lander,float collision)
        => (bool)Program.Call(host,"LandOnCarrierEvent",carrier,lander,collision)!;
    readonly JsonArray deathPackets=[];
    readonly JsonArray hitRelay=[];
    bool composeRelay;
    public void ProjectileHitEvent(Projectile p,Vector3 impact,Vector3 normal,float radius,short target,short cluster,bool shield) {
        if(composeRelay) Program.Call(rules,"BroadcastProjectileHullHit",p,impact,normal,radius,target,cluster,shield);
    }
    public void VictimDamagedEvent(short attacker,short victim,float damage) {
        if(composeRelay) Program.Call(rules,"BroadcastVictimDamaged",attacker,victim,damage);
    }
    readonly JsonArray teamPackets=[];
    bool composeTeams;
    bool startedTeams;
    readonly JsonArray sidePackets=[];
    public void TreasureGeneratedEvent(Treasure treasure) {
        if(startedTeams) Program.Call(host,"TreasureGeneratedEvent",treasure);
    }
    void SetupTeams(JsonNode root) {
        startedTeams=root["startedTeams"]?.GetValue<bool>() ?? false;
        composeTeams=root["teams"]?.GetValue<bool>() ?? false;
        if(!composeTeams)return;
        if(startedTeams) Program.Set(host,"TreasureGenerated",(Action<Treasure>)(t=>Program.Call(rules,"BroadcastGeneratedTreasure",t)));
        if(startedTeams) Program.Set(rules,"_config",new Allegiance.Server.ServerConfig { Games=[new Allegiance.Server.GameConfig { Teams=2, MaxPlayersPerTeam=100 }] });
        if(startedTeams) Program.Set(rules,"_broadcastShipStatusChangeGate",root["statusGate"]?.GetValue<bool>() ?? false);
        if(startedTeams) Program.Set(rules,"_testSendCapture",(Action<ConnectionId,byte[]>)((peer,bytes)=> {
            sidePackets.Add(new JsonObject {["peer"]=peer.Value,["hex"]=Program.Hex(bytes)});
            foreach(var message in FedPacket.Unpack(bytes))
                if(FedMessageHeader.Read(message).Fmid is 40 or 42 or 52 or 121 or 123 or 124 or 125 or 126 or 191)
                    teamPackets.Add(new JsonObject {["peer"]=peer.Value,["hex"]=Program.Hex(message)});
            if(FedPacket.Unpack(bytes).Any(m=>FedMessageHeader.Read(m).Fmid is 5 or 7 or 28 or 30 or 60 or 61 or 94 or 114 or 156 or 162 or 164))
                economyPackets.Add(new JsonObject {["peer"]=peer.Value,["hex"]=Program.Hex(bytes)});
        }));
        mission.MissionOwnerSideId=0;
        foreach(var side in mission.Sides) side.LeaderShipId=sessionPeers.FirstOrDefault(p=>p.Ship.SideId==side.Id).Ship?.Id;
    }
    void TeamsSnapshot(JsonObject snapshot) {
        if(startedTeams) snapshot["sidePackets"]=sidePackets.DeepClone();
        snapshot["teams"]=new JsonObject { ["liveSides"]=new JsonArray(ships.Where(s=>mission.Sectors.Any(sec=>sec.Models.Contains(s))).Select(s=>(JsonNode)new JsonObject {["id"]=s.Id,["side"]=s.SideId}).ToArray()), ["owner"]=mission.MissionOwnerSideId,["resumeOwner"]=mission.MissionOwnerSideId,
            ["resumeLeaders"]=new JsonArray(mission.Sides.Select(s=>(JsonNode)new JsonObject {["side"]=s.Id,["leader"]=s.LeaderShipId}).ToArray()),
            ["leaders"]=new JsonArray(mission.Sides.Select(s=>(JsonNode)new JsonObject {["side"]=s.Id,["leader"]=s.LeaderShipId}).ToArray()),
            ["ships"]=new JsonArray(sessionPeers.Select(p=>(JsonNode)new JsonObject {["peer"]=p.Peer,["ship"]=p.Ship.Id,["side"]=p.Ship.SideId}).ToArray()),
            ["packets"]=teamPackets.DeepClone() };
    }
    void SetupDeath(JsonNode root) {
        composeRelay=root["relay"]?.GetValue<bool>() ?? false;
        if(composeRelay) Program.Set(rules,"_broadcastGunfireBatch",false);
        composeHostDeath=root["hostDeath"]?.GetValue<bool>() ?? false;
        if(!composeHostDeath) return;
        if(root["lives"] is {} lives) mission.Lives=lives.GetValue<short>();
        deathTransport=new TcpTransport(new QuietSite());
        deathTransport.Host(0,System.Net.IPAddress.Loopback);
        host.GetType().GetProperty("Transport")!.SetValue(host,deathTransport);
        Program.Set(rules,"_rand",new Random(root["serverSeed"]?.GetValue<int>() ?? 20261207));
        Program.Set(rules,"_testSendCapture",(Action<ConnectionId,byte[]>)((peer,bytes)=> {
            foreach(var message in FedPacket.Unpack(bytes)) {
                if(composeRelay && FedMessageHeader.Read(message).Fmid is 213 or 217)
                    hitRelay.Add(new JsonObject {["peer"]=peer.Value,["hex"]=Program.Hex(message)});
                if(FedMessageHeader.Read(message).Fmid is 40 or 42 or 121 or 123 or 124 or 125 or 126 or 191)
                    teamPackets.Add(new JsonObject {["peer"]=peer.Value,["hex"]=Program.Hex(message)});
            }
            if(FedPacket.Unpack(bytes).Any(m=>FedMessageHeader.Read(m).Fmid is 16 or 20 or 23 or 58 or 59 or 68 or 77 or 102 or 105 or 166 or 207))
                deathPackets.Add(new JsonObject {["peer"]=peer.Value,["hex"]=Program.Hex(bytes)});
        }));
    }
    void DeathSnapshot(JsonObject snapshot) {
        snapshot["aftermath"]=deathPackets.DeepClone();
        snapshot["killBonus"]=new JsonArray(ships.Where(s=>mission.Sectors.Any(sec=>sec.Models.Contains(s))).Select(s=>(JsonNode)new JsonObject {["ship"]=s.Id,["value"]=F(s.KillBonus)}).ToArray());
        snapshot["sideScores"]=new JsonArray(mission.Sides.Select(s=>(JsonNode)new JsonObject { ["side"]=s.Id,["active"]=s.Active,["kills"]=s.Kills,["deaths"]=s.Deaths,["ejections"]=s.Ejections }).ToArray());
        snapshot["killingHit"]=new JsonArray(ships.Where(s=>mission.Sectors.Any(sec=>sec.Models.Contains(s)) && s.KillingHit.Kind!=HitKind.None).Select(s=>(JsonNode)new JsonObject {["ship"]=s.Id,["kind"]=(byte)s.KillingHit.Kind,["type"]=s.KillingHit.DamageType,["time"]=D(s.KillingHit.Time),["source"]=s.KillingHit.SourceId,["weaponKind"]=(byte)s.KillingHit.WeaponKind}).ToArray());
        var peers=(System.Collections.IDictionary)Program.Get(rules,"_peerShips")!;
        snapshot["scores"]=new JsonArray(sessionPeers.Select(p=> {
            var live=peers[new ConnectionId(p.Peer)]!;
            var score=(Allegiance.Server.PlayerScore)live.GetType().GetProperty("PlayerScore")!.GetValue(live)!;
            return (JsonNode)new JsonObject {["peer"]=p.Peer,["kills"]=score.Kills,["deaths"]=score.Deaths,["ejections"]=score.Ejections,["assists"]=score.Assists,["rescues"]=score.Rescues,["playerKills"]=F(score.PlayerKills),["minerKills"]=F(score.MinerKills),["builderKills"]=F(score.BuilderKills),["layerKills"]=F(score.LayerKills),["carrierKills"]=F(score.CarrierKills),["baseKills"]=F(score.BaseKills),["baseCaptures"]=F(score.BaseCaptures),["combatRating"]=F(score.CombatRating)};
        }).ToArray());
    }
    void SetupWeaponInputs(JsonNode root,string directory) {
        if(root["weaponArt"] is {} art) {
            string path=Path.Combine(directory,art.GetValue<string>());
            var cache=new Allegiance.Core.Collision.WeaponMuzzleCache(name=> {
                string file=Path.Combine(path,name+".cvh");
                return File.Exists(file) ? Allegiance.Core.Collision.CvhReader.Parse(File.ReadAllText(file)) : null;
            });
            typeof(Mission).GetProperty("WeaponMuzzles")!.SetValue(mission,cache);
        }
        if(root["landingArt"] is {} landingArt) {
            string path=Path.Combine(directory,landingArt.GetValue<string>());
            var cache=new HullLandingBayCache(name=> {
                string file=Path.Combine(path,name+".cvh");
                return File.Exists(file) ? CvhReader.Parse(File.ReadAllText(file)) : null;
            });
            foreach(var sector in mission.Sectors) sector.LandingBays=cache;
        }
        foreach(var row in root["weaponTargets"]?.AsArray() ?? []) ships.Single(s=>s.Id==row!["ship"]!.GetValue<short>()).CommandTarget=ships.Single(s=>s.Id==row!["target"]!.GetValue<short>());
        foreach(var row in root["gunners"]?.AsArray() ?? []) {
            var carrier=ships.Single(s=>s.Id==row!["carrier"]!.GetValue<short>());
            var gunner=ships.Single(s=>s.Id==row!["gunner"]!.GetValue<short>());
            gunner.ParentShip=carrier;gunner.TurretId=0;gunner.Orientation.Set(ReadV(row!["forward"]!));
            carrier.Weapons.Single(w=>w.MountId==0).SetGunner(gunner);
        }
    }
    void AttachSessions(JsonNode input)
    {
        foreach(var node in input["attach"]?.AsArray() ?? [])
        {
            uint peer=node!["peer"]!.GetValue<uint>();
            var ship=ships.Last(s=>s.Id==node["ship"]!.GetValue<short>());
            sessionPeers.Add((peer,ship));
            if(composeTeams && ship.SideId is {} side) mission.Sides.Single(s=>s.Id==side).LeaderShipId ??= ship.Id;
        }
        if(sessionPeers.Count==0) return;
        var retained=new Dictionary<Ship,PlayerWallet>();
        if(composePeerEconomy)
            foreach(var live in ((System.Collections.IDictionary)Program.Get(rules,"_peerShips")!).Values)
                retained[(Ship)live!.GetType().GetProperty("Ship")!.GetValue(live)!]=(PlayerWallet)live.GetType().GetProperty("Wallet")!.GetValue(live)!;
        Program.Call(rules,"TestSeedPeers",sessionPeers.Select(p=>(new ConnectionId(p.Peer),p.Ship,p.Ship.Sector!)).ToList());
        if(composePeerEconomy)
            foreach(var (peer,ship) in sessionPeers)
            {
                var live=((System.Collections.IDictionary)Program.Get(rules,"_peerShips")!)[new ConnectionId(peer)]!;
                if(retained.TryGetValue(ship,out var wallet))live.GetType().GetProperty("Wallet")!.SetValue(live,wallet);
                wallets[ship.Id]=(PlayerWallet)live.GetType().GetProperty("Wallet")!.GetValue(live)!;
            }
        foreach(var (peer,_) in sessionPeers)
        {
            var receipt=Program.Call(rules,"EnsurePeerUpdate",new ConnectionId(peer))!;
            Program.Set(receipt,"Cookie",(byte)1);
        }
    }
    void SessionStep(JsonNode tick)
    {
        foreach(var peer in tick["detach"]?.AsArray() ?? []) sessionPeers.RemoveAll(p=>p.Peer==peer!.GetValue<uint>());
        foreach(var id in tick["retire"]?.AsArray() ?? [])
        {
            var ship=ships.Last(s=>s.Id==id!.GetValue<short>());
            ship.Sector!.Terminate(ship);
        }
        if(tick["objectCounter"] is {} counter) Program.Set(mission,"_nextObjectId",counter.GetValue<int>());
    }
    void SessionPackets(JsonNode tick)
    {
        if(tick["attach"] is not null || tick["detach"] is not null) AttachSessions(tick);


        foreach(var row in tick["placeTreasures"]?.AsArray() ?? []) {
            var sector=mission.Sectors.Single(s=>s.Id==0);
            var data=new DataTreasureIGC(row!["position"]!.AsArray().Select(v=>v!.GetValue<float>()).ToArray(),new float[3],row["lifespan"]!.GetValue<float>(),0,mission.NextObjectId(),row["payload"]?.GetValue<short>() ?? 500,0,row["amount"]?.GetValue<short>() ?? 1,(TreasureCode)(row["code"]?.GetValue<byte>() ?? 4),true);
            var treasure=new Treasure(data.ObjectId,sector,data,mission.LastUpdate,mission);sector.Add(treasure);sector.RefreshTreasureVisibility(treasure);
        }
        foreach(var row in tick["placeMines"]?.AsArray() ?? []) {
            var sector=mission.Sectors.Single(s=>s.Id==0);
            var mine=new Mine(mission.NextObjectId(),sector,mission.Core.MineTypes[row!["type"]!.GetValue<short>()],new(2000,0,0),mission.LastUpdate,ships.Last(s=>s.Id==901));sector.Add(mine);
        }
        Program.Set(rules,"_simNow",mission.LastUpdate);
        foreach(var packet in tick["packets"]?.AsArray() ?? []) {
            var peer=new ConnectionId(packet!["peer"]!.GetValue<uint>());
            var bytes=Convert.FromHexString(packet["hex"]!.GetValue<string>());
            bool team=composeTeams && FedPacket.Unpack(bytes).Any(m=>FedMessageHeader.Read(m).Fmid is 39 or 41 or 52 or 123);
            if(team && !startedTeams) mission.Stage=MissionStage.NotStarted; // explicit preflight fixture transition
            if(packet["bot"]?.GetValue<bool>() ?? false) ((HashSet<ConnectionId>)Program.Get(rules,"_botAuthenticated")!).Add(peer);
            Program.Call(rules,"TestProcessDatagram",peer,bytes);
            if(team && !startedTeams) mission.Stage=MissionStage.Started;
        }
    }
    JsonArray RegistrySnapshot() {
        var rows=new List<JsonObject>();
        foreach(var sector in mission.Sectors) {
            foreach(var model in sector.Models) {
                byte? kind=model switch {Ship=>0,Projectile=>2,Mine=>6,Treasure=>8,_=>null};
                if(kind is null)continue;
                uint? peer=model is Ship ship ? sessionPeers.Where(p=>ReferenceEquals(p.Ship,ship)).Select(p=>(uint?)p.Peer).FirstOrDefault() : null;
                rows.Add(new JsonObject {["kind"]=(int)kind.Value,["wire"]=model.Id,["sector"]=sector.Id,["peer"]=peer});
            }
            foreach(var station in sector.StationRuntimes)rows.Add(new JsonObject {["kind"]=1,["wire"]=station.StationId,["sector"]=sector.Id,["peer"]=null});
            foreach(var rock in sector.Asteroids)rows.Add(new JsonObject {["kind"]=5,["wire"]=rock.AsteroidId,["sector"]=sector.Id,["peer"]=null});
            foreach(var warp in sector.Warps)rows.Add(new JsonObject {["kind"]=7,["wire"]=warp.Warp.WarpId,["sector"]=sector.Id,["peer"]=null});
        }
        return new JsonArray(rows.OrderBy(r=>r["kind"]!.GetValue<int>()).ThenBy(r=>r["wire"]!.GetValue<short>()).Select(r=>(JsonNode)r).ToArray());
    }
    JsonArray SessionWire(uint tick) => new(ships.Where(s=>mission.Sectors.Any(sec=>sec.Models.Contains(s)))
        .Select(s=>(JsonNode)JsonValue.Create(Program.Hex(new SetCluster { Ship=ServerShipUpdate.FromModel(s.Id,s,tick) }.Encode().AsSpan(6,47).ToArray()))!).ToArray());
    JsonArray SessionBindings() => new(sessionPeers.Select(p=>(JsonNode)new JsonObject {
        ["peer"]=p.Peer,["ship"]=mission.Sectors.Any(s=>s.Models.Contains(p.Ship)) ? p.Ship.Id : (short?)null
    }).ToArray());
}
