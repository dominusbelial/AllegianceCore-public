#!/usr/bin/env python3
"""Report-only paired contact cost; pristine C# baseline, external Rust meter."""
import fcntl,json,os,re,statistics,subprocess
import check,corpus

def main():
    out=check.ROOT/'docs/reports/RS_H39_assets/performance.json';out.parent.mkdir(exist_ok=True)
    receipt=dict(startedUtc=check.clock(),samples=[],toolchains={})
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('contacts benchmark: waiting for shared .NET test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        check.build()
        meter=check.SCRATCH/'allocations.so';check.run('cc','-O2','-shared','-fPIC',check.HERE/'allocations.c','-o',meter)
        receipt['toolchains']={x:check.run(*args)[0].decode().strip() for x,args in [('rustc',['rustc','-Vv']),('cargo',['cargo','-V']),('dotnet',['dotnet','--version'])]}
        receipt['binaries']={x:check.sha(p.read_bytes()) for x,p in [('rust',check.RS),('csharp',check.BASELINE)]}
        for n in [2,40]:
            for native in [False,True]:
                bodies=[corpus.body(i+1,p=((i//2)*10+(-3 if i%2==0 else 0),0,0),v=(4 if i%2==0 else 0,0,0),lifepod=True) for i in range(n)]
                script=dict(mode='contacts',hulls=[],steps=[corpus.scene('performance',*bodies,dt=.5,native=native)])
                name=f'bench-{n}-{native}';path=check.SCRATCH/(name+'.json');path.write_text(json.dumps(script,separators=(',',':'))+'\n')
                # Full ordered event transcript and all final states are equal before measuring.
                transcript,_=check.compare(script,name);iterations=1000 if n==40 else 10000
                for sample in range(5):
                    row=dict(colliders=n,native=native,sample=sample,iterations=iterations,transcriptSha256=check.sha(transcript),startedUtc=check.clock())
                    for arm in (['rust','csharp'] if sample%2==0 else ['csharp','rust']):
                        cmd=[str(check.RS),str(path),'bench',str(iterations)] if arm=='rust' else ['dotnet',str(check.BASELINE),str(path),'bench',str(iterations)]
                        env=check.env()
                        if arm=='rust':env['LD_PRELOAD']=str(meter)
                        r=subprocess.run(cmd,cwd=check.ROOT,env=env,capture_output=True,check=True);data=json.loads(r.stdout)
                        if arm=='rust':
                            m=re.search(rb'rs_h39_contacts_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr);assert m,r.stderr;data['allocationCalls']=int(m[1]);data['allocationBytes']=int(m[2]);assert data['allocationCalls']==data['allocationBytes']==0
                        row[arm]=data
                    assert row['rust']['positionsSha256']==row['csharp']['positionsSha256'],row
                    row['endedUtc']=check.clock();receipt['samples'].append(row);out.write_text(json.dumps(receipt,indent=2)+'\n');print(json.dumps(row),flush=True)
        env=check.env();env['LD_PRELOAD']=str(meter)
        r=subprocess.run([check.RS,path,'bench','1','allocation-control'],cwd=check.ROOT,env=env,capture_output=True,check=True)
        m=re.search(rb'rs_h39_contacts_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr);assert m and tuple(map(int,m.groups()))==(1,4096)
        receipt['positiveControl']=dict(calls=int(m[1]),bytes=int(m[2]));receipt['endedUtc']=check.clock();out.write_text(json.dumps(receipt,indent=2)+'\n')
    print('contacts benchmark: complete; paired final-state hashes equal; zero Rust allocations',flush=True)
if __name__=='__main__':main()
