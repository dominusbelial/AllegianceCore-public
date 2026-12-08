"""Relocate read-only H44 instrumentation; add a returned-result observation only."""
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h45'
s=(ROOT/'tools/rs-transit-oracle/prepare.py').read_text().replace("import rust_adapters\nrust_adapters.sync()", "").replace(".scratch/rs-h44", ".scratch/rs-h45")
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
