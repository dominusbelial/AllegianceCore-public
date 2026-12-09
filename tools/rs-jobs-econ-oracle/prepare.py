"""Relocate read-only H44 instrumentation; add a returned-result observation only."""
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h46a'
s=(ROOT/'tools/rs-transit-oracle/prepare.py').read_text().replace("import rust_adapters\nrust_adapters.sync()", "").replace(".scratch/rs-h44", ".scratch/rs-h46a")
exec(compile(s,'transit-prepare-read-only','exec'),{'__file__':str(HERE/'prepare.py')})
s=(ROOT/'src/Allegiance.Core/Sim/NativeGotoPlan.cs').read_text()
needle='return new(controls, buttons, done, wantBoost, step);'
assert s.count(needle)==1
s=s.replace(needle,'var result = new Result(controls, buttons, done, wantBoost, step);\n        Allegiance.Core.OrdersProbe.Result?.Invoke(result);\n        return result;')
(SCRATCH/'core/NativeGotoPlan.cs').write_text(s)
# A batched class-default fixture contains many ships sharing one immutable
# hull record. Boot one copy of each byte-identical row through StaticCore.Load;
# conflicting rows with the same ID still fail. This is fixture construction,
# not a production loader/rule change, and is shared by both C# arms.
p=SCRATCH/'chain/DockWorld.cs';s=p.read_text()
needle='void Add(IgcObjectType kind,byte[] b){records.Add(new(kind,b.Length,bytes.Count));bytes.AddRange(b);}'
assert s.count(needle)==1
s=s.replace(needle,'''var fixtureHulls=new Dictionary<short,byte[]>();
  void Add(IgcObjectType kind,byte[] b){
   if(kind==IgcObjectType.HullType){short id=DataHullTypeIGC.Decode(b).HullId;if(fixtureHulls.TryGetValue(id,out var prior)){if(!prior.AsSpan().SequenceEqual(b))throw new InvalidDataException("conflicting fixture hull ID");return;}fixtureHulls.Add(id,b);}
   records.Add(new(kind,b.Length,bytes.Count));bytes.AddRange(b);
  }''')
p.write_text(s)

# Fixture plumbing only: mine type rows for original layer deployment.
p=SCRATCH/'chain/DockWorld.cs';s=p.read_text();needle='var raw=bytes.ToArray();'
assert s.count(needle)==1
s=s.replace(needle,'if(root.TryGetProperty("econMines",out var econMines))foreach(var row in econMines.EnumerateArray())Add(IgcObjectType.MineType,Convert.FromHexString(row.GetString()!));\n  var raw=bytes.ToArray();')
# Give this proof a synchronous layer-death observation instead of pod expiry.
needle='Trace.Add("pod-expire",((Ship)ship).Id,Trace.D(now));'
s=s.replace(needle,'if(EconKill(now,ship))return;'+needle)
p.write_text(s)

# A third controlled sector extends the original combat recording without
# changing its two original sectors' model update or input stream.
p=SCRATCH/'chain/CombatWorld.cs';s=p.read_text();needle='MissionMap.FromLists([cluster, cluster with {ClusterId=1,Name="Synthetic remote"}],[],[],rocks)'
assert s.count(needle)==1
s=s.replace(needle,'MissionMap.FromLists([cluster, cluster with {ClusterId=1,Name="Synthetic remote"},cluster with{ClusterId=2,Name="Synthetic economy"}],[],[],rocks)')
p.write_text(s)

# The original H43 dump had a static fixture-only station dictionary. Newly
# built station runtime values come from the same live production registry.
p=SCRATCH/'chain/DockWorld.cs';source=p.read_text();cut=source.index(' public void Dump(){');s=source[cut:].replace('Stations[st.StationId]','(Stations.GetValueOrDefault(st.StationId) ?? Mission.Sectors.SelectMany(sec=>sec.StationRuntimes).Single(runtime=>runtime.StationId==st.StationId))');p.write_text(source[:cut]+s)
