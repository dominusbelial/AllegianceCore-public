// Population-only observations. Set up topology and mission assembly outside
// each measured region, then time the unchanged production population calls.
using System.Reflection;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.MapGen;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Server;
internal static class H23Benchmark
{
    private const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
    private static readonly Type ContextType=typeof(MissionMapGenerator).Assembly.GetType("Allegiance.Core.MapGen.MapGenContext",true)!;
    private static readonly ConstructorInfo ContextCtor=ContextType.GetConstructors().Single();
    private static readonly ConstructorInfo GeneratorCtor=typeof(MissionMapGenerator).GetConstructors(Private).Single();
    private static readonly MethodInfo Layout=typeof(MissionMapGenerator).GetMethod("GenerateLayout",Private)!;
    private static readonly MethodInfo Warps=typeof(MissionMapGenerator).GetMethod("PlaceWarps",Private)!;
    private static readonly MethodInfo Populate=typeof(MissionMapGenerator).GetMethod("PopulateClusters",Private)!;
    private static MissionMap Map(object gen) {
        List<T> Field<T>(string name)=>(List<T>)typeof(MissionMapGenerator).GetField(name,Private)!.GetValue(gen)!;
        return MissionMap.FromLists(Field<DataClusterIGC>("_clusters"),Field<DataWarpIGC>("_warps"),Field<DataStationIGC>("_stations"),Field<DataAsteroidIGC>("_asteroids"));
    }
    internal static void Run(StaticCore core,MissionMap input,H23.Options options,int count) {
        var g=options.Game;
        bool swapped=(bool)H21.Call(null,H21.Internal("HomeAssignments"),"Swapped",g,options.MatchNumber,options.DebugMode)!;
        int[] civs=(int[])H21.Call(null,H21.Internal("MatchCivilizations"),"Resolve",g,core,options.CivSeed,null)!;
        civs=(int[])H21.Call(null,H21.Internal("MatchCivilizations"),"Rotate",g,civs,options.MatchNumber)!;
        var research=new ResearchSettings {AllowDevelopments=g.AllowDevelopments,AllowShipyardPath=g.AllowShipyardPath,AllowExpansionPath=g.AllowExpansionPath,AllowTacticalPath=g.AllowTacticalPath,AllowSupremacyPath=g.AllowSupremacyPath,InitialMinersPerTeam=g.InitialMinersPerTeam};
        var overrides=(TechBitOverrides)H21.Call(g,typeof(GameConfig),"ResolveTechBitOverrides")!;
        long staticTicks=0,runtimeTicks=0,staticBytes=0,runtimeBytes=0;
        for(int i=-100;i<count;i++) {
            var context=new H23.Context(options,false);MissionMap map=input;
            if(options.Generated) {
                var parameters=(MapGenParams)H21.Call(null,typeof(Server),"ToCoreParams",g.MapGen ?? new MapGenConfig { Type = "SingleRing" },g.Teams,swapped ? civs.Reverse().ToArray() : civs,g.Goals,context.Seed,research,null)!;
                var rng=new SeededMapRandom(context.Seed);var ctx=ContextCtor.Invoke([parameters,0d,rng]);var gen=GeneratorCtor.Invoke([ctx,core,rng]);
                Layout.Invoke(gen,null);Warps.Invoke(gen,null);
                long allocated=GC.GetAllocatedBytesForCurrentThread(),start=System.Diagnostics.Stopwatch.GetTimestamp();
                Populate.Invoke(gen,null);
                long ticks=System.Diagnostics.Stopwatch.GetTimestamp()-start,bytes=GC.GetAllocatedBytesForCurrentThread()-allocated;
                if(i>=0) {staticTicks+=ticks;staticBytes+=bytes;}
                map=Map(gen);
            }
            map=(MissionMap)H21.Call(null,H21.Internal("HomeAssignments"),"Apply",map,swapped)!;
            var mission=Mission.Assemble(core,map,Enumerable.Range(0,g.Teams).Select(n=>new SideSpec((short)n,g.SideNames[n],(short)civs[n])).ToArray(),new NullIgcSite(),research:research,goals:g.Goals,techOverrides:overrides,random:context.MissionRandom);
            long before=GC.GetAllocatedBytesForCurrentThread(),clock=System.Diagnostics.Stopwatch.GetTimestamp();
            g.Treasure.Validate();mission.TreasureParameters=g.Treasure;
            if(options.Generated)mission.PopulateGoalObjects(0);
            else mission.PopulateFileMap(0,MapGenParams.FileMapDefaults(g.Teams,context.Seed));
            if(g.MapGen is { } mg)mission.PopulateTreasures(0,mg.PlayerSectorTreasures ?? 0,mg.NeutralSectorTreasures ?? 0,!mission.Goals.IsArtifactsGame&&(mg.ArtifactsGame ?? false));
            long elapsed=System.Diagnostics.Stopwatch.GetTimestamp()-clock,managed=GC.GetAllocatedBytesForCurrentThread()-before;
            if(i>=0) {runtimeTicks+=elapsed;runtimeBytes+=managed;}
            GC.KeepAlive(mission);
        }
        double scale=1e9/System.Diagnostics.Stopwatch.Frequency/Math.Max(count,1);
        Console.WriteLine(JsonSerializer.Serialize(new {iterations=count,staticNs=staticTicks*scale,runtimeNs=runtimeTicks*scale,nsPerPopulation=(staticTicks+runtimeTicks)*scale,staticManagedBytes=staticBytes/Math.Max(count,1),runtimeManagedBytes=runtimeBytes/Math.Max(count,1),managedBytesPerPopulation=(staticBytes+runtimeBytes)/Math.Max(count,1)}));
    }
}
