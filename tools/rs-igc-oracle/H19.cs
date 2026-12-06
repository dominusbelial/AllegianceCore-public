// Additional RS-H19 cases in the existing H18 oracle, calling production C#.
using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;
using Allegiance.Server;

internal static class H19
{
    internal static void Export(string output, Func<int,int,byte[]> pattern,
        Func<(short Kind,byte[] Data)[],byte[]> container, Func<object?,JsonNode?> canon)
    {
        string temp=Path.Combine(Path.GetTempPath(),"rsh19-"+Guid.NewGuid().ToString("N"));
        var cases = new List<object>();
        void Capture(string name,string api,byte[] raw,Func<object?> decode,bool encrypted=false,bool jsonMessage=false)
        {
            File.WriteAllBytes(Path.Combine(output,name+".bin"),raw);
            try { cases.Add(new {name,api,encrypted,jsonMessage,outcome=canon(decode()),error=(object?)null}); }
            catch (Exception ex)
            {
                Exception e = ex is TargetInvocationException {InnerException: not null} ? ex.InnerException : ex;
                cases.Add(new {name,api,encrypted,jsonMessage,outcome=(object?)null,error=(object)new {@class=e.GetType().FullName,message=e.Message.Replace(temp,"$TEMP",StringComparison.Ordinal)}});
            }
        }
        object Core(byte[] b,bool encrypted=false) => Project(StaticCore.Load(IgcReader.Parse(b,encrypted)));
        object Map(byte[] b) => MapProject(MissionMap.Load(IgcReader.Parse(b)));
        object Decode(string api,byte[] b) => api switch {
            "projectile"=>DataProjectileTypeIGC.Decode(b),"missile"=>DataMissileTypeIGC.Decode(b),
            "mine"=>DataMineTypeIGC.Decode(b),"probe"=>DataProbeTypeIGC.Decode(b),"chaff"=>DataChaffTypeIGC.Decode(b),
            "civilization"=>DataCivilizationIGC.Decode(b),"station-type"=>DataStationTypeIGC.Decode(b),
            "development"=>DataDevelopmentIGC.Decode(b),"drone"=>DataDroneTypeIGC.Decode(b),"treasure-set"=>DataTreasureSetIGC.Decode(b),
            "cluster"=>DataClusterIGC.Decode(b),"warp"=>DataWarpIGC.Decode(b),"station"=>DataStationIGC.Decode(b),"asteroid"=>DataAsteroidIGC.Decode(b),
            "treasure"=>DataTreasureIGC.Decode(b),"buoy"=>DataBuoyIGC.Decode(b),_=>throw new ArgumentException(api),
        };
        var spec = new (string Api,short Kind,int Size,int IdOffset)[] {
            ("projectile",22,88,72),("missile",23,524,446),("mine",24,480,446),("probe",25,492,446),("chaff",26,468,446),
            ("civilization",27,268,262),("station-type",31,524,446),("development",32,468,464),("drone",33,384,380),("treasure-set",28,44,26),
            ("cluster",13,92,28),("warp",7,108,0),("station",1,88,56),("asteroid",5,144,66),("treasure",8,44,32),("buoy",9,20,16),
        };
        var staticRows = new List<(short,byte[])> { (34,pattern(1760,34)) };
        var mapRows = new List<(short,byte[])>();
        foreach (var (api,kind,size,idOffset) in spec)
        {
            var b=pattern(size,kind);
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(idOffset),(short)-kind);
            // Independent raw IEEE controls, ASCII controls, noncanonical bools.
            if (api=="projectile") { uint[] bits=[0x80000000,1,0x7fc01234,0x7f801234,0x7f800000,0xff800000]; for (int i=0;i<bits.Length;i++) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(i*4),bits[i]); }
            Capture(api+"-pattern",api,b,()=>Decode(api,b));
            foreach(int length in new[]{0,size-1,size+1}) {var bad=new byte[length];Capture(api+"-length-"+length,api,bad,()=>Decode(api,bad));}
            if(kind>=22)
            {
                staticRows.Add((kind,b));
                var duplicate=container([(34,new byte[1760]),(kind,b),(kind,b)]);
                Capture("duplicate-"+api,"core",duplicate,()=>Core(duplicate));
            }
            else if(api is "cluster" or "warp" or "station" or "asteroid") {mapRows.Add((kind,b));mapRows.Add((kind,b));}
            if(api=="buoy") {var extended=b.Concat(new byte[]{1,2,3}).ToArray();Capture("buoy-extended","buoy",extended,()=>Decode("buoy",extended));}
        }
        var core=container(staticRows.ToArray());
        Capture("core-all-pattern","core",core,()=>Core(core));
        var encryptedCore=Encrypt(core);Capture("core-all-encrypted","core",encryptedCore,()=>Core(encryptedCore,true),true);
        var map=container(mapRows.ToArray())[4..];
        Capture("map-pattern-duplicates","map",map,()=>Map(map));
        Capture("crossref-pattern","crossref",core,()=>CrossRefValidator.Validate(StaticCore.Load(IgcReader.Parse(core)),MissionMap.Load(IgcReader.Parse(map))));
        foreach (short kind in new short[]{8,9,22,-32768}) {var raw=container([(kind,Array.Empty<byte>())])[4..];Capture("map-refused-"+kind,"map",raw,()=>Map(raw));}
        Capture("map-wrong-wrapper","map",core,()=>Map(core));
        var mixed=container([(34,new byte[1760]),(23,new byte[1]),(34,new byte[1760])]);Capture("first-error-order","core",mixed,()=>Core(mixed));
        foreach(int n in new[]{32,33,35,36,40}) {var b=pattern(n,28);if(n>=30)BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(28),-32768);Capture("treasure-count-"+n,"treasure-set",b,()=>Decode("treasure-set",b));}
        var empty=container([(34,new byte[1760])]);Capture("empty-core","core",empty,()=>Core(empty));

        // Same expendable ID in all four independent namespaces; missile wins.
        var collisions = spec.Where(s=>s.Api is "missile" or "mine" or "chaff" or "probe").Select(s=>(s.Kind,new byte[s.Size])).ToArray();
        var launcher=new byte[24];
        var collisionCore=container(new[]{((short)34,new byte[1760]),((short)30,launcher)}.Concat(collisions).ToArray());
        Capture("launcher-priority","launcher-resolution",collisionCore,()=>Launchers(StaticCore.Load(IgcReader.Parse(collisionCore))));
        foreach(var (label,offset) in new[]{("missing",999),("sentinel",-1)}) {var l=(byte[])launcher.Clone();BinaryPrimitives.WriteInt16LittleEndian(l.AsSpan(8),(short)offset);var c=container([(34,new byte[1760]),(30,l)]);Capture("launcher-"+label,"launcher-resolution",c,()=>Launchers(StaticCore.Load(IgcReader.Parse(c))));}

        // Call the real private maps loader and resolver without booting a host.
        var textCases=new (string Name,string? Text)[] {
            ("missing",null),("empty",""),("comments","# comment\n2,Arena,arena\n"),("negative","-1\n"),("huge","2147483647\n"),("over-map-cap","1490\n2,A,a\n"),
            ("mixed","10\n2,Arena,arena\n#comment\n\nnot,a,map\n6,Six,arena6\n2,Comma,name,tail\n2,Long,../bad\n2,Back,a\\b\n2,Case,a.IGC\n-3,,\nignored\n"),
            ("short","5\n +2 , Name , file \n"),("duplicates","3\n2,A,a\n2,A,b\n2,A,a\n2,Ignored,c\n"),
            ("rank-width","4\n32768,wrap\n-32769,negative\n2147483647,max\n2147483648,invalid\n"),
            ("newlines","4\r1,A\r\n2,B\n3,C\r4,D"),("unicode-space","\u20032\u2003\n\u00a02,A,a\n2,B,b\n"),
            ("nul-integer","4\n2\0,A,a\n2 \0,B,b\n2\0 ,C,c\n2\0\0,D,d\n"),
            ("unicode-width","3\n2,"+new string('é',24)+",éééééééééééé\n2,"+string.Concat(Enumerable.Repeat("😀",13))+",a\n2,Ok,a\n"),
        };
        Directory.CreateDirectory(temp);
        try
        {
            foreach(var (name,text) in textCases)
            {
                string path=Path.Combine(temp,"maps.txt");if(text is null)File.Delete(path);else File.WriteAllText(path,text);
                byte[] raw=Encoding.UTF8.GetBytes(text??"");
                Capture("maps-"+name,"maps",raw,()=>Maps(temp),jsonMessage:text is null);
                path=Path.Combine(temp,"ranks.txt");if(text is null)File.Delete(path);else File.WriteAllText(path,text);
                Capture("ranks-"+name,"ranks",raw,()=>RankInfo.FromRanksFile(path).Ranks,jsonMessage:text is null);
            }
            {
                const string text="6\n2,Arena,arena\n2,Same,first\n2,Same,second\n3,Arena,arena3\n2,Upper,Upper.IGC\n2,Empty,\n";
                File.WriteAllText(Path.Combine(temp,"maps.txt"),text);
                foreach(var (selection,teams) in new[]{("Arena",2),("Arena",3),("arena.igc",2),("arena",6),("Same",2),("Upper",2),("Empty",2),("../bad",2),("",2)})
                {
                    var server=new Server();typeof(Server).GetField("_config",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(server,new ServerConfig{ArtPath=temp});typeof(Server).GetMethod("LoadStaticMapCatalog",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(server,null);
                    var game=new GameConfig{Map=selection,Teams=teams};object?[] claimArgs=[game,null];
                    Capture("maps-resolve-"+cases.Count,"maps-resolve",JsonSerializer.SerializeToUtf8Bytes(new{text,selection,teams}),()=>{
                        var regular=typeof(Server).GetMethod("ResolveCatalogMap",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(server,[game]);
                        var claimed=typeof(Server).GetMethod("TryResolveClaimedCatalogMap",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(server,claimArgs);
                        return new{regular,claimed,catalogFile=claimArgs[1]};
                    });
                }
            }
            foreach(var (name,encoding) in new[]{("utf8-bom",(Encoding)new UTF8Encoding(true)),("utf16-le",Encoding.Unicode),("utf16-be",Encoding.BigEndianUnicode),("utf32-le",Encoding.UTF32)})
            {
                string path=Path.Combine(temp,"ranks.txt");File.WriteAllText(path,"2\r1,One\r2,Two",encoding);var raw=File.ReadAllBytes(path);Capture("ranks-"+name,"ranks-bytes",raw,()=>RankInfo.FromRanksFile(path).Ranks);
            }
            // Synthetic prerequisite graph: one tech development, home station,
            // constructor, miner, buildable station and a gated hull.
            var graph=Graph(container); File.WriteAllBytes(Path.Combine(output,"research-core.bin"),graph);
            var g=StaticCore.Load(IgcReader.Parse(graph));
            var planSpecs=new (string Name,string Text)[] {
                ("defaults","{}"),("null","null"),("empty",""),("comment","{/*x*/}"),("trailing-comma","{\"name\":\"a\",}"),
                ("unknown","{\"extra\":1}"),("wrong-case","{\"Name\":\"A\"}"),("numeric-string","{\"civId\":\"0\"}"),("fraction-id","{\"civId\":0.0}"),
                ("overflow-id","{\"civId\":32768}"),("duplicate-valid","{\"name\":\"first\",\"name\":\"last\"}"),("duplicate-invalid","{\"civId\":\"bad\",\"civId\":0}"),
                ("null-fields","{\"core\":null,\"name\":null,\"steps\":null}"),("bad-mask","{\"steps\":[{\"requiredTechs\":\"!\"}]}"),
                ("array-mask","{\"steps\":[{\"requiredTechs\":[0]}]}"),("mask-whitespace","{\"steps\":[{\"requiredTechs\":\"A A\\nA=\"}]}"),
                ("step-unknown","{\"steps\":[{\"extra\":1}]}"),("identity-defaults","{\"steps\":[{\"expectedUnlocks\":[{}]}]}"),
                ("identity-unknown","{\"steps\":[{\"expectedUnlocks\":[{\"extra\":1}]}]}"),
                ("double-overflow","{\"steps\":[{\"waitSeconds\":1e400}]}"),
                ("double-underflow","{\"steps\":[{\"waitSeconds\":1e-400}]}"),
                ("double-rounding","{\"steps\":[{\"waitSeconds\":1.00000000000000011102230246251565404236316680908203125}]}"),
                ("negative-zero","{\"steps\":[{\"waitSeconds\":-0}]}"),
                ("big-integer","{\"civId\":18446744073709551616}"),
                ("named-double","{\"steps\":[{\"waitSeconds\":\"NaN\"}]}"),
                ("null-identity","{\"steps\":[{\"expectedUnlocks\":[null]}]}"),
                ("unpaired-surrogate","{\"name\":\"\\uD800\"}"),

            };
            foreach(var (name,text) in planSpecs)
            {
                string path=Path.Combine(temp,"plan.json");File.WriteAllText(path,text);var b=Encoding.UTF8.GetBytes(text);
                Capture("plan-read-"+name,"plan-read",b,()=>ResearchPlanCatalog.Read(path),jsonMessage:true);
            }
            Capture("plan-file-missing","plan-file-missing",Array.Empty<byte>(),()=>ResearchPlanCatalog.Read(Path.Combine(temp,"absent.json")));
            Capture("plan-directory-missing","plan-parent-missing",Array.Empty<byte>(),()=>ResearchPlanCatalog.Read(Path.Combine(temp,"absent","plan.json")));
            foreach(var (name,step) in new (string,ResearchStep?)[] {
                ("wait",new(){Action="wait"}),("negative-wait",new(){Action="wait",WaitSeconds=-1}),
                ("wait-missing-tech",new(){Action="wait",RequiredTechs=new byte[50].Select((b,i)=>(byte)(i==49?1:0)).ToArray()}),
                ("wait-short-mask",new(){Action="wait",RequiredTechs=[0]}),("wait-null-mask",new(){Action="wait",RequiredTechs=null!}),
                ("unknown",new(){Action="bogus",Id=2}),("bad-name",new(){Action="develop",Id=2,Name="stale"}),
                ("develop",new(){Action="develop",Id=2,Name="Research"}),("station-before-tech",new(){Action="station",Id=2,Name="Expansion",AsteroidClass=8}),
                ("builder-drone",new(){Action="drone",Id=6,Name="Constructor"}),
                ("missing-unlock",new(){Action="develop",Id=2,Name="Research",ExpectedUnlocks=[new("hull",999,"missing","")]}),
                ("null-expected",new(){Action="develop",Id=2,Name="Research",ExpectedUnlocks=null!}),
                ("null-action",new(){Action=null!,Id=2}),("null-step",null),
            })
            {
                var p=new ResearchPlan{Core="Synthetic",CoreVersion=123,CivId=0,Name="test",Steps=[step!]};
                string json=JsonSerializer.Serialize(p,ResearchPlanCatalog.Json);Capture("plan-validate-"+name,"plan-validate",Encoding.UTF8.GetBytes(json),()=>{ResearchPlanCatalog.Validate(new(g,0),"Synthetic",p);return p;});
            }
            foreach(string number in new[]{"1e400","-1e400","-0","1e-400"})
            {
                string text="{\"core\":\"Synthetic\",\"coreVersion\":123,\"name\":\"test\",\"steps\":[{\"action\":\"wait\",\"waitSeconds\":"+number+"}]}";
                string path=Path.Combine(temp,"plan.json");File.WriteAllText(path,text);
                Capture("plan-validate-number-"+number,"plan-validate",Encoding.UTF8.GetBytes(text),()=>{var p=ResearchPlanCatalog.Read(path);ResearchPlanCatalog.Validate(new(g,0),"Synthetic",p);return p;});
            }
            var generated=new ResearchTree(g,0).Generate("Synthetic");Capture("plan-generated","plan-generate",graph,()=>generated);
            foreach(var (label,bits) in new[]{("overflow",0x40000000u),("nan",0x7fc01234u),("positive-infinity",0x7f800000u),("negative-infinity",0xff800000u),("negative-zero",0x80000000u)})
            {
                var f=IgcReader.Parse(graph);var rows=f.Records.Select(r=>((short)r.Type,f.Body.Span.Slice(r.PayloadOffset,r.Size).ToArray())).ToList();
                var civ=rows.Single(r=>r.Item1==27).Item2;BinaryPrimitives.WriteUInt32LittleEndian(civ.AsSpan(160+23*4),bits);
                var dev=rows.Single(r=>r.Item1==32).Item2;BinaryPrimitives.WriteInt32LittleEndian(dev,int.MaxValue);
                var other=new byte[468];Name(other,35,"Other");BinaryPrimitives.WriteInt16LittleEndian(other.AsSpan(464),3);BinaryPrimitives.WriteInt32LittleEndian(other,10);rows.Add((32,other));
                var cheap=new byte[384];Name(cheap,35,"Cheap drone");cheap[376]=5;BinaryPrimitives.WriteInt16LittleEndian(cheap.AsSpan(380),8);BinaryPrimitives.WriteInt32LittleEndian(cheap,-1);rows.Add((33,cheap));
                var modified=container(rows.ToArray());Capture("plan-generated-cost-"+label,"plan-generate",modified,()=>new ResearchTree(StaticCore.Load(IgcReader.Parse(modified)),0).Generate("Synthetic"));
            }
            var complete=new ResearchPlan {Core="Synthetic",CoreVersion=123,Name="complete",Steps=[new(){Action="develop",Id=2,Name="Research"},new(){Action="station",Id=2,Name="Expansion",AsteroidClass=8},new(){Action="drone",Id=7,Name="Miner"}]};
            Capture("plan-validate-complete","plan-validate",JsonSerializer.SerializeToUtf8Bytes(complete,ResearchPlanCatalog.Json),()=>{ResearchPlanCatalog.Validate(new(g,0),"Synthetic",complete);return complete;});
            foreach(var (name,p) in new[]{("schema",new ResearchPlan{SchemaVersion=2}), ("unknown-civ",new ResearchPlan{CivId=99}), ("null-steps",new ResearchPlan{Steps=null!})})
            {p.Core="Synthetic";p.CoreVersion=123;p.Name="test";Capture("plan-validate-"+name,"plan-validate",JsonSerializer.SerializeToUtf8Bytes(p,ResearchPlanCatalog.Json),()=>{ResearchPlanCatalog.Validate(new(g,p.CivId),"Synthetic",p);return p;});}
            // ValidateDirectory/Select: directory order, all-civ validation,
            // duplicates, named/auto/generated, and whole-directory override.
            var valid=new ResearchPlan {Core="Synthetic",CoreVersion=123,Name="alpha",Steps=[]};
            var beta=new ResearchPlan {Core="Synthetic",CoreVersion=123,Name="beta",Steps=[]};
            var foreign=new ResearchPlan {Core="Synthetic",CoreVersion=123,CivId=99,Name="foreign",Steps=[]};
            string PlanJson(ResearchPlan p)=>JsonSerializer.Serialize(p,ResearchPlanCatalog.Json);
            foreach(var (name,files,operation,selection,disable) in new (string,Dictionary<string,string>,string,string,bool)[] {
                ("missing",new(),"directory","auto",false),
                ("file-order",new(){["b.json"]=PlanJson(beta),["a.json"]=PlanJson(valid)},"directory","auto",false),
                ("case-file-order",new(){["B.json"]=PlanJson(beta),["a.json"]=PlanJson(valid)},"directory","auto",false),
                ("auto",new(){["a.json"]=PlanJson(beta),["b.json"]=PlanJson(valid)},"select","auto",false),
                ("named",new(){["a.json"]=PlanJson(beta),["b.json"]=PlanJson(valid)},"select","beta",false),
                ("named-missing",new(){["a.json"]=PlanJson(valid)},"select","absent",false),
                ("duplicate",new(){["a.json"]=PlanJson(valid),["b.json"]=PlanJson(valid)},"directory","auto",false),
                ("other-civ-invalid",new(){["a.json"]=PlanJson(valid),["b.json"]=PlanJson(foreign)},"select","auto",false),
                ("generated-validates-all",new(){["a.json"]=PlanJson(foreign)},"select","generated",false),
                ("generated",new(){["a.json"]=PlanJson(valid)},"select","generated",false),
                ("fallback",new(),"select","auto",false),
                ("disabled",new(){["a.json"]=PlanJson(complete)},"select","auto",true),
                ("override-empty",new(),"override","auto",false),
                ("override-plan",new(){["a.json"]=PlanJson(beta)},"override","auto",false),
                ("ignore-non-json",new(){["ignored.JSON"]="invalid",["readme.txt"]="invalid",["a.json"]=PlanJson(valid)},"directory","auto",false),
            })
            {
                string directory=Path.Combine(temp,"plans");if(Directory.Exists(directory))Directory.Delete(directory,true);
                if(files.Count>0){Directory.CreateDirectory(Path.Combine(directory,"Synthetic"));foreach(var f in files)File.WriteAllText(Path.Combine(directory,"Synthetic",f.Key),f.Value);}
                byte[] descriptor=JsonSerializer.SerializeToUtf8Bytes(new{files,fileOrder=files.Keys.ToArray(),operation,selection,disable});
                Capture("plans-"+name,"plan-directory",descriptor,()=> {
                    if(operation=="directory")return ResearchPlanCatalog.ValidateDirectory(g,"Synthetic",directory);
                    if(operation=="override") {
                        // Server.Lifecycle.cs:1363-1365 selects the entire root.
                        string bundled=Path.Combine(temp,"showcase-plans","Synthetic");Directory.CreateDirectory(bundled);File.WriteAllText(Path.Combine(bundled,"bundled.json"),PlanJson(valid));
                    }
                    var selected=ResearchPlanCatalog.Select(g,"Synthetic",0,directory,selection,new(){AllowDevelopments=!disable});
                    return new {selected.Plan,selected.Message};
                });
            }
            foreach(string operation in new[]{"directory","select"})
            {
                string directory=Path.Combine(temp,"plans");if(Directory.Exists(directory))Directory.Delete(directory,true);Directory.CreateDirectory(Path.Combine(directory,"Synthetic"));
                var files=new Dictionary<string,string>();
                foreach(string name in new[]{"_plan","plan-2","Plan 10","é","e\u0301","Z","z","alpha"})
                {var p=new ResearchPlan{Core="Synthetic",CoreVersion=123,Name=name};string file=name+".json";files[file]=PlanJson(p);File.WriteAllText(Path.Combine(directory,"Synthetic",file),files[file]);}
                Capture("plans-collation-"+operation,"plan-directory",JsonSerializer.SerializeToUtf8Bytes(new{files,fileOrder=files.Keys.ToArray(),operation,selection="auto",disable=false}),()=>operation=="directory"?(object)ResearchPlanCatalog.ValidateDirectory(g,"Synthetic",directory):ResearchPlanCatalog.Select(g,"Synthetic",0,directory));
            }
            Cache(temp,graph,canon,cases);
            foreach(var (name,alias) in new[]{("core","CORE"),("é","É"),("σ","ς"),("ı","I"),("ſ","S"),("k","K"),("ß","ẞ"),("Straße","STRAßE")})
            {
                var cache=new StaticCoreCache();using var lease=cache.Load(name,Path.Combine(temp,"core.igc"));
                bool same;try{using var second=cache.Load(alias,Path.Combine(temp,"missing.igc"));same=ReferenceEquals(lease.Core,second.Core);}catch(FileNotFoundException){same=false;}
                Capture("cache-name-"+Convert.ToHexStringLower(Encoding.UTF8.GetBytes(name)),"cache-name",JsonSerializer.SerializeToUtf8Bytes(new{name,alias}),()=>same);
            }

        }
        finally {Directory.Delete(temp,true);}
        File.WriteAllText(Path.Combine(output,"cases.json"),JsonSerializer.Serialize(new {schema="rs-h19-oracle/1",oracleSha="85ec8623",cases},new JsonSerializerOptions {WriteIndented=true})+"\n");
        Console.WriteLine($"H19 oracle: {cases.Count} independent C# outcomes");
    }
    internal static void Benchmark(string[] args)
    {
        string? Option(string name) {int i=Array.IndexOf(args,name);return i<0?null:args[i+1];}
        byte[] raw=File.ReadAllBytes(args[1]);var file=IgcReader.Parse(raw);int count=int.Parse(args[2],System.Globalization.CultureInfo.InvariantCulture);
        string? art=Option("--catalogs"),plans=Option("--plans");string coreName=Option("--core-name")??"PCore001";
        var server=new Server();typeof(Server).GetField("_config",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(server,new ServerConfig {ArtPath=art??""});
        var mapsMethod=typeof(Server).GetMethod("LoadStaticMapCatalog",BindingFlags.NonPublic|BindingFlags.Instance)!;
        void Load()
        {
            var core=StaticCore.Load(file);
            if(art is not null) {mapsMethod.Invoke(server,null);GC.KeepAlive(RankInfo.FromRanksFile(Path.Combine(art,"ranks.txt")));GC.KeepAlive(ResearchPlanCatalog.ValidateDirectory(core,coreName,plans??""));}
            GC.KeepAlive(core);
        }
        for(int i=0;i<100;i++)Load();long before=GC.GetAllocatedBytesForCurrentThread();long start=System.Diagnostics.Stopwatch.GetTimestamp();
        for(int i=0;i<count;i++)Load();double ns=System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalNanoseconds/Math.Max(1,count);
        long allocated=(GC.GetAllocatedBytesForCurrentThread()-before)/Math.Max(1,count);
        Console.WriteLine(JsonSerializer.Serialize(new{operation=art is null?"StaticCore.Load (14 tables, preparsed)":"StaticCore.Load + maps/ranks/plans (catalog IO included)",iterations=count,nsPerLoad=ns,allocatedBytesPerLoad=allocated}));
    }
    internal static object CatalogDump(string art,string plans,string coreName,string corePath)
    {
        var core=StaticCore.Load(IgcReader.ParseFile(corePath));
        return new SortedDictionary<string,object> { ["Maps"]=Maps(art),["Ranks"]=RankInfo.FromRanksFile(Path.Combine(art,"ranks.txt")).Ranks,["Plans"]=ResearchPlanCatalog.ValidateDirectory(core,coreName,plans) };
    }
    private static object Project(StaticCore core) => core.GetType().GetProperties().Where(p=>p.Name!="Version").ToDictionary(p=>p.Name,p=>p.GetValue(core) is System.Collections.IDictionary d ? d.Values.Cast<object>().ToArray() : p.GetValue(core) is System.Collections.IEnumerable e ? e.Cast<object>().Select(x=>x.GetType().GetProperty("Value")!.GetValue(x)).ToArray() : new[]{p.GetValue(core)});
    private static object MapProject(MissionMap m)=>new SortedDictionary<string,object> {["Clusters"]=m.Clusters,["Warps"]=m.Warps,["Stations"]=m.Stations,["Asteroids"]=m.Asteroids};
    private static byte[] Encrypt(byte[] plain)
    {var b=(byte[])plain.Clone();uint previous=0;for(int o=8;o<b.Length;o+=4){uint current=0;for(int j=0;j<Math.Min(4,b.Length-o);j++){current|=(uint)plain[o+j]<<(8*j);b[o+j]^=(byte)(previous>>(8*j));}previous=current;}return b;}
    private static object Launchers(StaticCore c)=>c.Launchers.Keys.Select(id=>new {id,part=c.TryBuildExpendableLauncher(id,out var p)?new {p.EquipmentType,expendable=p.Type switch {DataPartTypeIGC.MissileLauncher x=>x.ExpendableTypeId,DataPartTypeIGC.MineLauncher x=>x.ExpendableTypeId,DataPartTypeIGC.ChaffLauncher x=>x.ExpendableTypeId,DataPartTypeIGC.ProbeLauncher x=>x.ExpendableTypeId,_=>(short)-999}}:null}).ToArray();
    private static object Maps(string folder)
    {
        var server=new Server();var config=new ServerConfig {ArtPath=folder};
        typeof(Server).GetField("_config",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(server,config);
        typeof(Server).GetMethod("LoadStaticMapCatalog",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(server,null);
        var maps=(StaticMapRecord[])typeof(Server).GetField("_staticMaps",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(server)!;
        return maps;
    }
    internal static byte[] Graph(Func<(short Kind,byte[] Data)[],byte[]> container)
    {
        byte[] civ=new byte[268];Name(civ,8,"Civilization");for(int i=0;i<25;i++)BinaryPrimitives.WriteSingleLittleEndian(civ.AsSpan(160+i*4),1);BinaryPrimitives.WriteInt16LittleEndian(civ.AsSpan(264),1);
        byte[] home=new byte[524];Name(home,35,"Home");BinaryPrimitives.WriteInt16LittleEndian(home.AsSpan(446),1);BinaryPrimitives.WriteInt16LittleEndian(home.AsSpan(448),-1);
        byte[] station=(byte[])home.Clone();Name(station,35,"Expansion");BinaryPrimitives.WriteInt16LittleEndian(station.AsSpan(446),2);station[262]=0x80;station[396]=1;BinaryPrimitives.WriteInt16LittleEndian(station.AsSpan(454),8);BinaryPrimitives.WriteInt16LittleEndian(station.AsSpan(458),6);
        byte[] dev=new byte[468];Name(dev,35,"Research");BinaryPrimitives.WriteInt16LittleEndian(dev.AsSpan(464),2);dev[312]=0x80;for(int i=0;i<25;i++)BinaryPrimitives.WriteSingleLittleEndian(dev.AsSpan(364+i*4),1);
        byte[] builder=new byte[384];Name(builder,35,"Constructor");builder[376]=6;BinaryPrimitives.WriteInt16LittleEndian(builder.AsSpan(380),6);
        byte[] miner=(byte[])builder.Clone();Name(miner,35,"Miner");miner[262]=1;miner[376]=5;BinaryPrimitives.WriteInt16LittleEndian(miner.AsSpan(380),7);
        byte[] hull=new byte[540];Name(hull,35,"Ship");hull[262]=1;BinaryPrimitives.WriteInt16LittleEndian(hull.AsSpan(446),3);
        return container([(34,new byte[1760]),(27,civ),(31,home),(31,station),(32,dev),(33,builder),(33,miner),(29,hull)]);
    }
    private static void Name(byte[] b,int offset,string name) {Array.Clear(b,offset,25);Encoding.ASCII.GetBytes(name).CopyTo(b,offset);}
    private static void Cache(string folder,byte[] graph,Func<object?,JsonNode?> canon,List<object> cases)
    {
        string path=Path.Combine(folder,"core.igc");File.WriteAllBytes(path,graph);var cache=new StaticCoreCache();var a=cache.Load("Synthetic",path);var old=a.Core;
        var b=cache.Load("SYNTHETIC","missing");bool shared=ReferenceEquals(old,b.Core);File.WriteAllBytes(path,graph.Select((b,i)=>i==0?(byte)124:b).ToArray());
        int cached=cache.ReadVersion("synthetic","missing");a.Dispose();a.Dispose();bool retained;
        using(var r=cache.Retain(old)){retained=r is not null;}b.Dispose();bool retired=cache.Retain(old)is null;
        int changed=cache.ReadVersion("Synthetic",path);using var next=cache.Load("Synthetic",path);bool reloaded=!ReferenceEquals(old,next.Core);
        cases.Add(new {name="cache-lifecycle",api="cache",encrypted=false,jsonMessage=false,outcome=canon(new {shared,cached,retained,retired,changed,reloaded,oldVersion=old.Version,newVersion=next.Core.Version}),error=(object?)null});
        File.WriteAllBytes(Path.Combine(folder,"header.igc"),BitConverter.GetBytes(456));int header=cache.ReadVersion("other",Path.Combine(folder,"header"));
        Directory.CreateDirectory(Path.Combine(folder,"text"));File.WriteAllText(Path.Combine(folder,"text","Constants.csv"),"not parsed");int text=cache.ReadVersion("text",Path.Combine(folder,"text"));int missing=cache.ReadVersion("missing",Path.Combine(folder,"missing"));
        cases.Add(new {name="cache-version-only",api="cache-version",encrypted=false,jsonMessage=false,outcome=canon(new {header,text,missing}),error=(object?)null});
    }
}
