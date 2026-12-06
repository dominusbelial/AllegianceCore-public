// RS-H23: the existing offline IGC oracle, unchanged production methods.
// Complete static generation, mission population, then H21 debug/miner boot.
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Determinism;
using Allegiance.Core.Model;
using Allegiance.Server;
internal static class H23
{
    internal sealed class Options : H21.Options {
        public int? MissionSeed { get; set; }
        public int? RotationSeed { get; set; }
    }
    internal sealed record Draw(string Operation,int Arg0,int Arg1,ulong Value);
    internal sealed class MissionRecorder(int seed, bool record) : Random(seed) {
        private readonly Random _inner = new(seed);
        internal List<Draw> Draws {get;} = [];
        public override int Next() {int v=_inner.Next();if(record)Draws.Add(new("Next",0,0,(uint)v));return v;}
        public override int Next(int min,int max) {int v=_inner.Next(min,max);if(record)Draws.Add(new("NextRange",min,max,(uint)v));return v;}
        public override int Next(int max) {int v=_inner.Next(max);if(record)Draws.Add(new("NextMax",max,0,(uint)v));return v;}
        public override double NextDouble() {double v=_inner.NextDouble();if(record)Draws.Add(new("NextDouble",0,0,BitConverter.DoubleToUInt64Bits(v)));return v;}
    }
    internal sealed class Context : ISimTape {
        internal MissionRecorder MissionRandom {get;}
        internal int Seed {get;}
        internal List<Draw> MapDraws {get;} = [];
        private readonly bool _record;
        internal Context(Options o,bool record=true) {
            _record=record;MissionRandom=new(o.MissionSeed ?? o.CivSeed,record);
            Seed=o.RotationSeed ?? (o.Generated ? o.Game.MapGen?.Seed : null) ?? MissionRandom.Next();
        }
        public void Rng(ushort stream,ushort site,long ordinal,uint operation,long a,long b,ulong value) {
            if(!_record)return;
            string op=operation switch { RngOperations.Next=>"Next",RngOperations.NextRange=>"NextRange",RngOperations.NextDouble=>"NextDouble",_=>throw new InvalidOperationException("unexpected map operation") };
            MapDraws.Add(new(op,(int)a,(int)b,value));
        }
        public void Time(byte source,ushort site,long bits)=>throw new InvalidOperationException("population must not read a clock");
    }
    private static readonly JsonSerializerOptions Pretty = new() {WriteIndented=true};
    internal static Options FromOptions(H21.Options o)=>JsonSerializer.Deserialize<Options>(JsonSerializer.Serialize(o,H21.Json),H21.Json)!;
    internal static Options Read(string path)=>JsonSerializer.Deserialize<Options>(File.ReadAllText(path),H21.Json)!;
    internal static JsonNode Outcome(StaticCore core,MissionMap map,Options o,Func<object?,JsonNode?> canon) {
        var context=new Context(o);
        try {
            var built=H21.Build(core,map,o,context);var m=built.Mission!;
            var projected=canon(H21.Project(built,o))!.AsObject();
            projected.Remove("PopulationDeferred");projected["Kind"]=o.Generated ? "generated map" : "authored file map";
            projected["Treasures"]=canon(m.GetTreasures().Select(t=>new {t.Data}).ToArray());
            var sectors=projected["Sectors"]!.AsArray();
            for(int i=0;i<m.Sectors.Count;i++) sectors[i]!["Treasures"]=canon(m.Sectors[i].Models.OfType<Allegiance.Core.Sim.Treasure>().Select(t=>t.Id).ToArray());
            projected["Rankings"]=canon(new {Conquest=m.Sides.Select(s=>s.ConquestPercent).ToArray(),Territory=m.Sides.Select(s=>s.TerritoryCount).ToArray()});
            const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
            projected["NextObjectId"]=(int)typeof(Mission).GetField("_nextObjectId",flags)!.GetValue(m)!;
            projected["NextStationId"]=(int)typeof(Mission).GetField("_nextStationId",flags)!.GetValue(m)!;
            return Envelope(projected,null,context,canon);
        } catch(Exception e) {return Envelope(null,e,context,canon);}
    }
    private static JsonNode Envelope(JsonNode? outcome,Exception? error,Context? context,Func<object?,JsonNode?> canon) {
        var result=new JsonObject {
            ["Schema"]="rs-decoded-tables/1",["BootVersion"]="rs-populated-boot/1",["Seed"]=context?.Seed,
            ["Outcome"]=outcome,["Error"]=error is null ? null : canon(new {Class=error.GetType().FullName,error.Message}),
            ["MapDraws"]=canon(context?.MapDraws ?? []),["MissionDraws"]=canon(context?.MissionRandom.Draws ?? []),
        };
        return Sort(result);
    }
    private static JsonNode Sort(JsonNode node) {
        if(node is JsonObject o) {var sorted=new JsonObject();foreach(var kv in o.OrderBy(kv=>kv.Key,StringComparer.Ordinal))sorted[kv.Key]=kv.Value is null ? null : Sort(kv.Value);return sorted;}
        if(node is JsonArray a)return new JsonArray(a.Select(v=>v is null ? null : Sort(v)).ToArray());return node.DeepClone();
    }
    private static byte[] Bytes(JsonNode n)=>Encoding.UTF8.GetBytes(n.ToJsonString(Pretty)+"\n");
    private static string Hash(byte[] b)=>Convert.ToHexStringLower(SHA256.HashData(b));
    internal static void Run(string[] args,Func<object?,JsonNode?> canon) {
        if(args[0]=="export-h23") {Export(args[1],canon);return;}
        var core=StaticCore.Load(IgcReader.ParseFile(args[1]));
        if(args[0]=="population-stream") {
            var map=MissionMap.Load(IgcReader.ParseFile(args[2]));
            using var writer=new BinaryWriter(Console.OpenStandardOutput());
            foreach(var row in JsonNode.Parse(File.ReadAllText(args[3]))!.AsArray()) {
                var o=row!["options"]!.Deserialize<Options>(H21.Json)!;
                var entryCore=row["coreFile"]?.GetValue<string>() is { } cf && cf!="core.bin" ? StaticCore.Load(IgcReader.ParseFile(Path.Combine(Path.GetDirectoryName(args[3])!,cf))) : core;
                var entryMap=row["mapFile"]?.GetValue<string>() is { } mf && mf!="map.bin" ? MissionMap.Load(IgcReader.ParseFile(Path.Combine(Path.GetDirectoryName(args[3])!,mf))) : map;
                byte[] bytes=Bytes(Outcome(entryCore,entryMap,o,canon));writer.Write(bytes.Length);writer.Write(bytes);
            }return;
        }
        var options=Read(args[3]);
        if(!options.Generated && !File.Exists(args[2])) {Console.Write(Encoding.UTF8.GetString(Bytes(Envelope(null,new InvalidDataException($"map '{args[2]}' not found under artPath"),null,canon))));return;}
        var input=options.Generated ? MissionMap.FromLists([],[],[],[]) : MissionMap.Load(IgcReader.ParseFile(args[2]));
        if(args[0]=="population-phase-bench") { H23Benchmark.Run(core,input,options,int.Parse(args[4]));return; }
        if(args[0]=="population-bench") {
            int count=int.Parse(args[4]);
            for(int i=0;i<100;i++)GC.KeepAlive(H21.Build(core,input,options,new Context(options,false)));
            long allocated=GC.GetAllocatedBytesForCurrentThread(),start=System.Diagnostics.Stopwatch.GetTimestamp();
            for(int i=0;i<count;i++)GC.KeepAlive(H21.Build(core,input,options,new Context(options,false)));
            double ns=System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalNanoseconds/Math.Max(count,1);
            Console.WriteLine(JsonSerializer.Serialize(new {iterations=count,nsPerBoot=ns,managedBytesPerBoot=(GC.GetAllocatedBytesForCurrentThread()-allocated)/Math.Max(count,1)}));return;
        }
        Console.Write(Encoding.UTF8.GetString(Bytes(Outcome(core,input,options,canon))));
    }
    private static JsonNode Compact(Options options) {
        var node=JsonSerializer.SerializeToNode(options,H21.Json)!.AsObject();
        var defaults=JsonSerializer.SerializeToNode(new Options(),H21.Json)!.AsObject();
        void Prune(JsonObject value,JsonObject baseline,bool game=false) {
            foreach(string key in value.Select(k=>k.Key).ToArray()) {
                if(game && key is "name" or "teams" or "civIds" or "sideNames")continue;
                if(value[key] is JsonObject child && baseline[key] is JsonObject original) {Prune(child,original);if(child.Count==0)value.Remove(key);}
                else if(JsonNode.DeepEquals(value[key],baseline[key]))value.Remove(key);
            }
        }
        var game=node["game"]!.AsObject();var baseGame=defaults["game"]!.AsObject();
        Prune(game,baseGame,true);node.Remove("game");defaults.Remove("game");Prune(node,defaults);node["game"]=game;
        return node;
    }
    private static void Export(string output,Func<object?,JsonNode?> canon) {
        Directory.CreateDirectory(output);if(Directory.EnumerateFileSystemEntries(output).Any())throw new ArgumentException("output must be empty");
        // H21's independently authored public core/map, adjusted to valid
        // resource geometry and a final pedestal. No private source bytes.
        byte[] coreRaw=File.ReadAllBytes("tests/Allegiance.Server.Rust.Tests/fixtures/file_map/arena-2-False-core.bin");
        var parsed=IgcReader.Parse(coreRaw);var body=parsed.Body.ToArray();
        foreach(var record in parsed.Records) {
            var b=body.AsSpan(record.PayloadOffset,record.Size);
            if((short)record.Type==34) {System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(b,0.2f);System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(b[4..],10000f);System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(b[36..],1200f);}
            if((short)record.Type==31) {short id=System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(b[446..]);System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(b[452..],(short)(id==16 ? 0x400 : 6));}
        }
        // Radius belongs at byte 392 in station types, not the station ID tail.
        foreach(var r in parsed.Records.Where(r=>(short)r.Type==31))System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(body.AsSpan(r.PayloadOffset+392),200f);
        using(var stream=new MemoryStream()) {using var w=new BinaryWriter(stream);w.Write(parsed.Version!.Value);w.Write(body.Length);w.Write(body);coreRaw=stream.ToArray();}
        // Public weighted sets cover every admitted code, both part amount
        // branches, zero/absent sets and the missing-part refusal-after-draws.
        using(var extra=new MemoryStream()) {
            extra.Write(body);using var writer=new BinaryWriter(extra);
            void Row(short kind,byte[] bytes) {writer.Write(kind);writer.Write(bytes.Length);writer.Write(bytes);}
            void I16(byte[] b,int at,short v)=>System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(at),v);
            byte[] Part(short id,short equipment,int length,short amount) {var b=new byte[length];I16(b,372,id);I16(b,374,-1);I16(b,376,equipment);I16(b,398,amount);return b;}
            Row(30,Part(100,6,400,20));Row(30,Part(102,1,424,0));
            var launcher=new byte[24];I16(launcher,0,4);I16(launcher,2,101);I16(launcher,4,-1);Row(30,launcher);
            void Set(short id,params (ushort Id,byte Code,byte Chance)[] entries) {var b=new byte[32+entries.Length*4];I16(b,26,id);I16(b,28,(short)entries.Length);int at=32;foreach(var e in entries){I16(b,at,(short)e.Id);b[at+2]=e.Code;b[at+3]=e.Chance;at+=4;}Row(28,b);}
            Set(1,(100,1,3),(101,1,3),(102,1,2),(900,4,4),(7,2,2),(0,3,2),(65000,99,1));
            Set(2);Set(3,(999,1,1));Set(4,(0,5,1));Set(5,(900,4,1));Set(6,(100,1,0));Set(7,(101,1,1));Set(8,(100,1,1));
            body=extra.ToArray();
        }
        using(var stream=new MemoryStream()) {using var w=new BinaryWriter(stream);w.Write(parsed.Version!.Value);w.Write(body.Length);w.Write(body);coreRaw=stream.ToArray();}
        File.WriteAllBytes(Path.Combine(output,"core.bin"),coreRaw);
        byte[] mapRaw=File.ReadAllBytes("tests/Allegiance.Server.Rust.Tests/fixtures/file_map/arena-2-False-map.bin");File.WriteAllBytes(Path.Combine(output,"map.bin"),mapRaw);
        var core=StaticCore.Load(IgcReader.Parse(coreRaw));var map=MissionMap.Load(IgcReader.Parse(mapRaw));var cases=new List<object>();
        void Capture(string name,Options options,byte[]? changedCore=null,byte[]? changedMap=null) {
            string coreFile=changedCore is null ? "core.bin" : name+"-core.bin",mapFile=changedMap is null ? "map.bin" : name+"-map.bin";
            if(changedCore is not null)File.WriteAllBytes(Path.Combine(output,coreFile),changedCore);
            if(changedMap is not null)File.WriteAllBytes(Path.Combine(output,mapFile),changedMap);
            byte[] bytes=Bytes(Outcome(changedCore is null ? core : StaticCore.Load(IgcReader.Parse(changedCore)),changedMap is null ? map : MissionMap.Load(IgcReader.Parse(changedMap)),options,canon));var value=JsonNode.Parse(bytes)!;
            cases.Add(new {name,coreFile,mapFile,options=Compact(options),sha256=Hash(bytes),worldSha256=Hash(Bytes(value["Outcome"] ?? JsonValue.Create("null")!)),mapDrawSha256=Hash(Bytes(value["MapDraws"]!)),missionDrawSha256=Hash(Bytes(value["MissionDraws"]!))});
        }
        int[] seeds=[int.MinValue,int.MinValue+1,-42,-1,0,1,42,int.MaxValue];
        foreach(int seed in seeds)foreach(var type in Enum.GetValues<Allegiance.Core.MapGen.MapGenType>())foreach(int teams in new[]{2,3})foreach(int size in new[]{0,1})foreach(bool swap in new[]{false,true}) {
            var o=new Options {Generated=true,MissionSeed=seed,Game=new() {Name="population",Teams=teams,CivIds=Enumerable.Range(0,teams).ToArray(),SideNames=new[]{"Gold","Blue","Purple"}.Take(teams).ToArray(),HomeSwap=swap ? "on" : "off",MapGen=new() {Type=type.ToString(),MapSize=size,Seed=seed,PlayerSectorTreasures=1,NeutralSectorTreasures=2},Goals=new() {ConquestPercentage=100,TerritoryPercentage=70,Flags=10,Artifacts=10}}};
            Capture($"{type}-{teams}-{size}-{seed}-{swap}",o);
        }
        foreach(bool debug in new[]{false,true})foreach(bool swap in new[]{false,true}) {var o=new Options {DebugMode=debug,MissionSeed=42,RotationSeed=42,Game=new() {Name="authored",Teams=2,CivIds=[0,1],SideNames=["Gold","Blue"],HomeSwap=swap ? "on" : "off",Goals=new() {Flags=10,Artifacts=10,ConquestPercentage=100,TerritoryPercentage=70}}};Capture($"authored-{debug}-{swap}",o);}
        foreach(bool debug in new[]{false,true}) {
            var o=new Options {DebugMode=debug,MissionSeed=42,RotationSeed=42,Game=new() {Name="authored",Teams=3,CivIds=[0,1,2],SideNames=["Gold","Blue","Purple"],Goals=new() {Flags=10,Artifacts=10,ConquestPercentage=100,TerritoryPercentage=70}}};Capture($"authored-three-{debug}",o);
        }
        Options Generated(string type="SingleRing")=>new() {Generated=true,MissionSeed=42,Game=new() {Name="edge",Teams=2,CivIds=[0,1],SideNames=["Gold","Blue"],MapGen=new() {Type=type,Seed=42,PlayerSectorTreasures=4,NeutralSectorTreasures=8}}};
        foreach(var type in Enum.GetValues<Allegiance.Core.MapGen.MapGenType>())for(int paths=0;paths<8;paths++) {
            var o=Generated(type.ToString());if(type==Allegiance.Core.MapGen.MapGenType.DiamondRing){o.Game.Teams=3;o.Game.CivIds=[0,1,2];o.Game.SideNames=["Gold","Blue","Purple"];}
            o.Game.AllowExpansionPath=(paths&1)!=0;o.Game.AllowTacticalPath=(paths&2)!=0;o.Game.AllowSupremacyPath=(paths&4)!=0;
            o.Game.MapGen!.PlayerSectorSpecialAsteroids=o.Game.MapGen.NeutralSectorSpecialAsteroids=0;
            Capture($"zero-special-{type}-paths-{paths}",o);
        }
        for(short set=-3;set<=8;set++)foreach(bool allow in new[]{false,true}) {
            var o=Generated("Brawl");o.Game.MapGen!.NeutralSectorTreasures=12;o.Game.Treasure.PlayerStartSet=o.Game.Treasure.NeutralStartSet=set;o.Game.Treasure.AllowDevelopments=allow;
            Capture($"treasure-set-{set}-allow-{allow}",o);
        }
        foreach(string label in new[]{"no-seed","rotation-seed","debug-generated","map-artifacts","allow-developments-off","no-asteroids","negative-counts","zero-he3","negative-he3","short-civs","unknown-civ","missing-pedestal","invalid-treasure-rate"}) {
            var o=Generated();switch(label) {
                case "no-seed":o.Game.MapGen!.Seed=null;break;
                case "rotation-seed":o.RotationSeed=-42;break;
                case "debug-generated":o.DebugMode=true;o.Game.HomeSwap="on";break;
                case "map-artifacts":o.Game.MapGen!.ArtifactsGame=true;break;
                case "allow-developments-off":o.Game.AllowDevelopments=false;break;
                case "no-asteroids":o.Game.MapGen!.PlayerSectorMineableAsteroids=o.Game.MapGen.PlayerSectorSpecialAsteroids=o.Game.MapGen.PlayerSectorAsteroids=o.Game.MapGen.NeutralSectorMineableAsteroids=o.Game.MapGen.NeutralSectorSpecialAsteroids=o.Game.MapGen.NeutralSectorAsteroids=0;break;
                case "negative-counts":o.Game.MapGen!.PlayerSectorMineableAsteroids=o.Game.MapGen.PlayerSectorSpecialAsteroids=o.Game.MapGen.PlayerSectorAsteroids=o.Game.MapGen.NeutralSectorMineableAsteroids=o.Game.MapGen.NeutralSectorSpecialAsteroids=o.Game.MapGen.NeutralSectorAsteroids=-1;break;
                case "zero-he3":o.Game.MapGen!.He3Density=0;break;
                case "negative-he3":o.Game.MapGen!.He3Density=-1;break;
                case "short-civs":o.Game.CivIds=[0];break;
                case "unknown-civ":o.Game.CivIds=[99,0];break;
                case "missing-pedestal":o.Game.Goals=new() {Flags=10};break;
                case "invalid-treasure-rate":o.Game.Treasure.PlayerSectorTreasureRate=-1;break;
            }
            byte[]? c=null;if(label=="missing-pedestal") {c=(byte[])coreRaw.Clone();var f=IgcReader.Parse(c);var r=f.Records.Last(r=>(short)r.Type==31);System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(c.AsSpan(8+r.PayloadOffset+452),0);}
            Capture(label,o,c);
        }
        foreach(var (label,bits,offset) in new (string,uint,int)[]{("zero-radius",0,4),("negative-radius",0xbf800000,4),("nan-radius",0x7fc01234,4),("nan-lens",0x7fc01234,0),("negative-zero-lens",0x80000000,0)}) {
            var c=(byte[])coreRaw.Clone();var r=IgcReader.Parse(c).Records.First(r=>(short)r.Type==34);System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(c.AsSpan(8+r.PayloadOffset+offset),bits);Capture(label,Generated(),c);
        }
        foreach(string label in new[]{"authored-wrap-ids","authored-static-missing-type","authored-nan-station-radius"}) {
            var o=new Options {MissionSeed=42,RotationSeed=42,Game=new() {Name="authored",Teams=2,CivIds=[0,1],SideNames=["Gold","Blue"],Goals=new() {Flags=10}}};
            var m=(byte[])mapRaw.Clone();byte[]? c=null;
            if(label=="authored-wrap-ids") {var rocks=IgcReader.Parse(m).Records.Where(r=>(short)r.Type==5).ToArray();System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(m.AsSpan(4+rocks[0].PayloadOffset+66),short.MaxValue);System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(m.AsSpan(4+rocks[1].PayloadOffset+66),short.MinValue);}
            if(label=="authored-static-missing-type") {var r=IgcReader.Parse(m).Records.Last(r=>(short)r.Type==1);System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(m.AsSpan(4+r.PayloadOffset+58),999);}
            if(label=="authored-nan-station-radius") {c=(byte[])coreRaw.Clone();foreach(var r in IgcReader.Parse(c).Records.Where(r=>(short)r.Type==31))System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(c.AsSpan(8+r.PayloadOffset+392),0x7fc01234);}
            Capture(label,o,c,m);
        }
        foreach(var (label,amount,launcher) in new (string,short,bool)[]{("negative-launcher-amount",-1,true),("negative-pack-amount",-3,false),("zero-launcher-amount",0,true),("negative-pack-equal-bounds",-1,false)}) {
            var c=(byte[])coreRaw.Clone();var r=IgcReader.Parse(c).Records.First(r=>(short)r.Type==30 && (launcher ? r.Size==24 : r.Size==400));
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(c.AsSpan(8+r.PayloadOffset+(launcher ? 0 : 398)),amount);
            var o=Generated("Brawl");o.Game.Treasure.NeutralStartSet=(short)(launcher ? 7 : 8);Capture(label,o,c);
        }
        foreach(var (label,type) in new (string,string)[]{("type-whitespace"," \tsInGlErInG\r\n"),("type-numeric","+01"),("type-combined","SingleRing, DoubleRing"),("type-combined-bits","HiLo, DoubleRing"),("type-unknown","unknown"),("type-numeric-unknown","999"),("type-trailing-comma","SingleRing,"),("type-overflow","2147483648"),("type-empty","")}) {
            var o=Generated();o.Game.MapGen!.Type=type;Capture(label,o);
        }
        File.WriteAllText(Path.Combine(output,"cases.json"),JsonSerializer.Serialize(cases)+"\n");
        Console.WriteLine($"H23 oracle: {cases.Count} full population cases");
    }
}
