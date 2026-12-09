"""Warm predicate batches only, both Release; no boot/JIT/trace in the timer."""
import json
import statistics
import check as oracle
import corpus

def check():
    setup={'stage':2,'goals':{'ConquestPercentage':100,'TerritoryPercentage':70,'TeamMoney':corpus.f(1),'Artifacts':10,'Flags':10,'TeamKills':20,'GameLengthSeconds':corpus.f(60)}}
    tape={'cases':[corpus.case('predicate-bench',[],setup,unlist=False)]}
    path=oracle.SCRATCH/'bench.json';path.write_text(json.dumps(tape,separators=(',',':')))
    results={}
    for name,command in [('csharp',['dotnet',oracle.CS]),('rust',[oracle.RS])]:
        runs=[json.loads(oracle.run(*command,'bench',path)) for _ in range(5)]
        results[name]={'medianNsPerBatch':statistics.median(r['elapsedNs']/r['batches']for r in runs),'runs':runs}
    print('predicate benchmark (4 predicates/batch, Release, 10000 warmup): '+json.dumps(results),flush=True)
    return results
