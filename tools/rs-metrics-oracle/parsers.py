#!/usr/bin/env python3
"""Run unchanged consumer entry points; extract parser-only blocks of launchers.

No rigs, A/B load generators or client runs. Source code is loaded from the
existing consumer on each invocation; no copies of its parsing rules live here.
"""
import ast,dataclasses,fcntl,importlib.util,json,os,subprocess,sys
from pathlib import Path
from types import SimpleNamespace
from check import ROOT,WORK

def module(path):
 sys.path.insert(0,str(path.parent))
 name='rs_h66_'+path.stem.replace('-','_')
 spec=importlib.util.spec_from_file_location(name,path);m=importlib.util.module_from_spec(spec);sys.modules[name]=m;spec.loader.exec_module(m);return m

def functions(path):
 """Load imports/definitions from a script whose top level launches work."""
 tree=ast.parse(path.read_text());tree.body=[node for node in tree.body if isinstance(node,(ast.Import,ast.ImportFrom,ast.FunctionDef))]
 scope={'__file__':str(path),'__name__':'metrics_parser'};exec(compile(tree,str(path),'exec'),scope);return SimpleNamespace(**scope)

def normalize(value):
 # Only serialization, not removal/rewriting of parsed fields.
 return json.loads(json.dumps(value,default=lambda v:dataclasses.asdict(v) if dataclasses.is_dataclass(v) else str(v),sort_keys=True))

def shell(code,**values):
 result=subprocess.run(['bash','-c',code],cwd=ROOT,env=dict(os.environ,**{k:str(v) for k,v in values.items()}),capture_output=True,check=True)
 return result.stdout.decode()

def p907(log,work,protocol="udp"):
 # Existing launcher consumes host-metrics.json, then checks scheduling tags.
 # Exercise that exact ingestion block without launching its 200-client loop.
 path=ROOT/'tools/p907-scheduling-proof/run-cost.py';tree=ast.parse(path.read_text());body=None
 for node in ast.walk(tree):
  if isinstance(node,ast.For):
   for j,statement in enumerate(node.body):
    if isinstance(statement,ast.Assign) and any(isinstance(t,ast.Name) and t.id=='metrics' for t in statement.targets):body=node.body[j:j+7]
 assert body and len(body)==7
 function=ast.parse('def consume(state,arm,protocol,repeat,load,args,rows):\n pass\n').body[0];function.body=body
 wrapper=ast.fix_missing_locations(ast.Module(body=[function],type_ignores=[]));scope={'json':json};exec(compile(wrapper,str(path),'exec'),scope)
 state=work/'p907';state.mkdir(exist_ok=True);(state/'host.log').write_text(log.read_text())
 metrics=dict(Connected=200,Profiler=True,SchedulingMetrics=True,TickMeanMs=17.5,TickP50Ms=10,TickP95Ms=25,AllocatedBytesPerSecond=1000,CpuCores=.5)
 (state/'host-metrics.json').write_text(json.dumps(metrics));rows=[]
 scope['consume'](state,'on',protocol,0,(0,0,0),SimpleNamespace(warmup_ms=0),rows);assert rows;return rows

def check(work=WORK):
 dest=ROOT/'.scratch/rs-h66/parsers';dest.mkdir(parents=True,exist_ok=True)
 ws=module(ROOT/'tools/ws-load-report.py');audit=module(ROOT/'tools/p819-side-bias-proof/audit.py');transits=module(ROOT/'tools/p819-side-bias-proof/transits.py');matchups=module(ROOT/'tools/p819-side-bias-proof/matchups.py');summary=module(ROOT/'tools/p819-side-bias-proof/summarize.py');alloc=functions(ROOT/'tools/p928-allocation-proof/summarize.py');index=module(ROOT/'scripts/allegiance-index.py');play=module(ROOT/'tools/play-report.py')
 results={}
 # Same logical input path for both runs: source-path metadata is then identical.
 log=dest.relative_to(ROOT)/'server.log';csv=dest.relative_to(ROOT)/'profile.csv';worker=dest.relative_to(ROOT)/'worker.log';worker.write_text('')
 receipt=dest.relative_to(ROOT)/'receipt.json';receipt.write_text(json.dumps(dict(Label='server',Civs=[0,0],Stage='Over',Wall=10,Sim=10,Sides=[],Finale=[],Failures=[])))
 for arm in ('cs','rs'):
  source=work/arm
  log.write_bytes(b''.join((source/case/'stdout.log').read_bytes() for case in ('matches','profiler-consumers','cadence','windows','scheduling','receipts','console','suppression')))
  csv.write_bytes((source/'profiler-consumers/profile.csv').read_bytes()+(source/'broadcast/profile.csv').read_bytes().split(b'\n',2)[2])
  rows={}
  rows['tools/ws-load-report.py']=ws.report(log.read_text().splitlines());assert rows['tools/ws-load-report.py']['serverRecords']==3;assert rows['tools/ws-load-report.py']['tickSamples']>0
  rows['p819/audit.py:audit']=audit.audit(log,[worker]);rows['p819/audit.py:position_audit']=audit.position_audit(log,[worker]);rows['p819/transits.py']=transits.analyze(log,[worker]);rows['p819/matchups.py']=matchups.tally(log.read_text().splitlines());rows['p819/summarize.py']=summary.summarize(receipt)
  assert rows['p819/matchups.py']['completedMatches']==2
  tcp=dest.relative_to(ROOT)/'server-tcp.log';tcp.write_bytes((source/'scheduling-tcp/stdout.log').read_bytes())
  rows['p907/run-cost.py ingestion']={'udp':p907(log,dest),'tcp':p907(tcp,dest,'tcp')}
  local={}
  with open('/tmp/allegiance-test-tiers.lock','w') as lock:
   fcntl.flock(lock,fcntl.LOCK_EX)
   for mode,input_path in [('lan',log),('skirmish',tcp)]:
    output=dest.relative_to(ROOT)/('local-'+mode);output.mkdir(exist_ok=True)
    subprocess.run(['dotnet',str(ROOT/'tools/rs-metrics-oracle/bin/Release/net10.0/rs-metrics-oracle.dll'),'parse-local-host',str(input_path),str(output),mode],cwd=ROOT,check=True,capture_output=True)
    local[mode]=(output/'metrics.log').read_text()
  rows['p907/LocalHostProof.cs filter']=local
  rows['p928/summarize.py:showcase']=alloc.showcase(log)
  rows['scripts/allegiance-index.py:read_servers']=index.read_servers([log])
  paths=sorted((source/'receipts').glob('plays-*.jsonl'));records=[]
  for path in paths:records.extend(json.loads(line) for line in path.read_text().splitlines())
  rows['tools/play-report.py:aggregate']=play.aggregate(records)
  text=(ROOT/'scripts/p605-ab.sh').read_text();block=text[text.index('TW=$(grep'):text.index('\nprintf ',text.index('TW=$(grep'))]
  rows['scripts/p605-ab.sh parser']=shell(block+'\nprintf "%s,%s,%s,%s\\n" "$tick_mean" "$tick_p95" "$tick_max" "$simthr"\n',SROUT=log)
  text=(ROOT/'scripts/p604b-repro.sh').read_text();block='\n'.join(line for line in text.splitlines() if line.startswith("grep '\\[tickprof\\]' ") or line.startswith('awk -F,'))
  assert block;rows['scripts/p604b-repro.sh parser']=shell(block,SROUT=log,CSV=csv)
  text=(ROOT/'scripts/p619c-ab.sh').read_text();block=text.split("<<'PY'",1)[1].split('\nPY',1)[0]
  p=subprocess.run([sys.executable,'-c',block,str(log),'unused',str(worker),'1','synthetic','5'],capture_output=True,check=True,cwd=ROOT);rows['scripts/p619c-ab.sh parser']=p.stdout.decode()
  results[arm]=normalize(rows)
 if results['cs']!=results['rs']:
  for key in results['cs']:
   if results['cs'][key]!=results['rs'][key]:raise AssertionError('consumer mismatch '+key)
 (dest/'parsed-results.json').write_text(json.dumps(results['rs'],indent=2,sort_keys=True)+'\n')
 for name in results['rs']:print(f'parser unchanged: {name}: C# == Rust',flush=True)
 print(f'PASS {len(results["rs"])} unchanged parser entry points; nonzero WS ticks/transport records, pod/skill records and completed matchups')
if __name__=='__main__':check()
