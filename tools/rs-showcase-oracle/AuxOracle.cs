using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.MapGen;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Server;
using Allegiance.SinglePlayer;
using Srv=Allegiance.Server.Server;

static class Aux
{
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    static string B(float f)=>BitConverter.SingleToUInt32Bits(f).ToString("x8");
    static T Read<T>(JsonNode n)=>n.Deserialize<T>(new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
    public static JsonNode Run(JsonNode root) {
        var validations=new JsonArray();
        foreach(var v in root["validations"]!.AsArray()) {
            var c=new ServerConfig{Showcase=Read<ShowcaseConfig>(v!["showcase"]??new JsonObject()),LiveSettings=Read<LiveSettingsConfig>(v["liveSettings"]??new JsonObject()),Games=[new(){Name="Public",AllowDevelopments=v["allowDevelopments"]?.GetValue<bool>()??true}]};
            try { c.ResolveShowcaseMode(); validations.Add(JsonSerializer.SerializeToNode(new{error=(string?)null,allTech=c.LiveSettings.TestUnlock?.AllTech??true,ignoreTech=c.LiveSettings.TestHarness?.IgnoreTechGate??true,scale=c.Showcase.TechMode=="research"?c.Showcase.ResearchTimeScale:1})); }
            catch(InvalidDataException e){validations.Add(new JsonObject{["error"]=e.Message});}
        }
        var presets=new JsonArray();
        foreach(var v in root["presets"]!.AsArray()) {
            var o=new SkirmishOptions{Size=Enum.Parse<SkirmishSize>(v!["size"]!.GetValue<string>()),Speed=Enum.Parse<SkirmishSpeed>(v["speed"]!.GetValue<string>()),TechMode=v["techMode"]!.GetValue<string>(),ResearchSpeed=v["researchSpeed"]?.GetValue<double>()??1,HostLan=v["lan"]?.GetValue<bool>()??false,Lives=(short)(v["lives"]?.GetValue<int>()??32767),StartAsSpectator=false};
            var c=o.CreateConfig("public-artwork");var g=c.Games[0];
            presets.Add(JsonSerializer.SerializeToNode(new {income=c.Showcase.IncomeMultiplier,research=c.Showcase.ResearchTimeScale,finale=c.Showcase.FinaleTimeoutSeconds,cap=c.Showcase.MatchCapSeconds,
                harness=c.LiveSettings!.TestHarness!.Enabled,unlock=c.LiveSettings.TestUnlock!.Enabled,money=c.LiveSettings.TestUnlock.Money,
                ignoreTech=c.LiveSettings.TestHarness.IgnoreTechGate,preset=g.SkirmishPreset,showMap=g.ShowMap,lives=g.Lives,maxPlayers=g.MaxPlayersPerTeam,imbalance=g.MaxTeamImbalance,resupply=g.NpcWingmanAmmoResupply,autoSeat=c.SideSelectAutoSeatSeconds,minUpdateHz=c.Broadcast!.MinUpdateHz}));
        }
        var core=StaticCore.Load(IgcReader.ParseFile(Path.Combine(Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH")??"/srv/corpus/Artwork","PCore001.igc")));
        var maps=new JsonArray();
        foreach(var v in root["maps"]!.AsArray()) {
            var stations=new List<DataStationIGC>();
            for(short side=0;side<2;side++) if(!(side==1 && v!["missingHome"]?.GetValue<bool>()==true)) stations.Add(DataStationIGC.Decode(new byte[DataStationIGC.Size]) with {StationId=(short)(100+side),SideId=side,ClusterId=0,StationTypeId=core.Civilizations[3].InitialStationTypeId,Position=[side*100,20,30],Name=$"Public {side}"});
            var map=MissionMap.FromLists([DataClusterIGC.Decode(new byte[DataClusterIGC.Size]) with {ClusterId=0}],[],stations,[]);
            var plans=new Dictionary<short,ResearchPlanCatalog.Selection>();
            foreach(short side in new short[]{1,0}) plans[side]=new(new ResearchPlan{CivId=1,Steps=v!["masks"]!.AsArray().Select(n=>new ResearchStep{Action="station",AsteroidClass=(short)n!.GetValue<int>()}).ToList()},"public");
            try {
                var prepared=(MissionMap)typeof(Srv).GetMethod("PrepareResearchMap",F)!.Invoke(null,[core,map,plans,58])!;
                maps.Add(JsonSerializer.SerializeToNode(new {stations=prepared.Stations.Select(s=>new[]{s.StationId,s.SideId,s.StationTypeId}).ToArray(),rocks=prepared.Asteroids.Select(a=>new {id=a.AsteroidId,cluster=a.ClusterId,mask=a.AabmCapabilities,position=a.Position.Select(B).ToArray(),hp=B(a.HitPoints),radius=a.Radius,model=a.ModelName,icon=a.IconName,name=a.Name,ore=B(a.Ore),max=B(a.OreMax),fraction=a.Fraction}).ToArray()}));
            } catch(TargetInvocationException e) { maps.Add(new JsonObject{["error"]=e.InnerException!.Message}); }
        }
        var debug=new JsonArray();
        foreach(var node in root["debug"]!.AsArray()) {
            string kind=node!.GetValue<string>();
            var clusters=kind is "threeSector" or "missingWarp"
                ? new[]{(Id:(short)1053,Name:"Omega"),(Id:(short)1060,Name:"Plato"),(Id:(short)1052,Name:"Alderan")}
                : new[]{(Id:(short)0,Name:"Public")};
            var cs=clusters.Select(c=>DataClusterIGC.Decode(new byte[DataClusterIGC.Size]) with {ClusterId=c.Id,Name=c.Name}).ToArray();
            var warps=new List<DataWarpIGC>();
            if(clusters.Length==3) foreach(var (sector,ids) in new[]{((short)1053,new short[]{2153,2184,2154,2156}),((short)1060,new short[]{2185,2179,2190}),((short)1052,new short[]{2152,2150,2183,2187,2189})}) foreach(var id in ids) {
                if(kind=="missingWarp" && id==2189)continue;
                warps.Add(DataWarpIGC.Decode(new byte[DataWarpIGC.Size]) with {WarpId=id,DestinationId=id,ClusterId=sector});
            }
            var ds=kind=="generated"?new short[]{0,1}.Select(side=>DataStationIGC.Decode(new byte[DataStationIGC.Size]) with {StationId=(short)(50+side),SideId=side,ClusterId=0,StationTypeId=core.Civilizations[1].InitialStationTypeId,Position=[side*100,20,30],Name=$"Public {side}"}).ToArray():Array.Empty<DataStationIGC>();
            var m=Mission.Assemble(core,MissionMap.FromLists(cs,warps,ds,[]),[new SideSpec(0,"A",1),new SideSpec(1,"B",1)],new NullIgcSite());
            var srv=new Srv(); typeof(Srv).GetField("_config",F)!.SetValue(srv,new ServerConfig{LiveSettings=new()});
            try {
                typeof(Srv).GetMethod("ApplyDebugTestTopology",F)!.Invoke(srv,[m,kind=="generated"]);
                var spawns=new JsonArray();
                if(typeof(Srv).GetField("ShipSpawner",F)!.GetValue(srv) is Func<StaticCore,Mission,short,(Ship Ship,Sector Sector)> spawn) for(short i=0;i<8;i++){var (ship,sector)=spawn(core,m,(short)(1000+i));spawns.Add(JsonSerializer.SerializeToNode(new{side=ship.SideId,hull=ship.HullType.HullId,position=new[]{B(ship.Position.X),B(ship.Position.Y),B(ship.Position.Z)}}));}
                debug.Add(JsonSerializer.SerializeToNode(new {kind=kind=="generated"?"Generated":clusters.Length==3?"ThreeSector":"Unchanged",stations=m.Sectors.SelectMany(sec=>sec.StationRuntimes).Select(st=>new{id=st.StationId,side=st.SideId,type=st.Type.StationTypeId,cluster=st.ClusterId,position=new[]{B(st.Center.X),B(st.Center.Y),B(st.Center.Z)},name=st.Data.Name}).ToArray(),warps=m.Sectors.SelectMany(sec=>sec.Warps).Select(w=>w.Warp.WarpId).ToArray(),spawns}));
            } catch(TargetInvocationException e){debug.Add(new JsonObject{["error"]=e.InnerException!.Message});}
        }
        var rng=new MapCounter(58);var selections=new JsonArray();
        foreach(var mask in root["drawMasks"]!.AsArray()) selections.Add(NativeAsteroidTypes.ResolveTypeIndex((short)mask!.GetValue<int>(),rng));
        return new JsonObject{["validations"]=validations,["presets"]=presets,["maps"]=maps,["debug"]=debug,["typeSelections"]=selections,["typeDraws"]=rng.Draws};
    }
    sealed class MapCounter(int seed):IMapRandom {
        readonly Random rng=new(seed); public int Draws;
        public int Next(){Draws++;return rng.Next();}
        public int Next(int a,int b){Draws++;return rng.Next(a,b);}
        public double NextDouble(){Draws++;return rng.NextDouble();}
    }
}
