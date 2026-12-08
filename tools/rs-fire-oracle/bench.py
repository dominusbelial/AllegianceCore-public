#!/usr/bin/env python3
"""Report-only real Weapon.Update + projectile collision + damage cost."""
import fcntl,json,re,statistics,subprocess
import check,corpus

def main():
    receipt=dict(startedUtc=check.clock(),samples=[])
    out=check.ROOT/'docs/reports/RS_H41_assets/performance.json'
    script=corpus.base([corpus.ship(0,weapons=[corpus.weapon(energy=1,ammo=1)]),corpus.ship(1,shield=True)])
    path=check.SCRATCH/'benchmark.json';path.write_text(json.dumps(script,separators=(',',':'))+'\n')
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        print('fire benchmark: waiting for managed test lock',flush=True);fcntl.flock(lock,fcntl.LOCK_EX)
        meter=check.SCRATCH/'allocations.so';check.run('cc','-O2','-shared','-fPIC',check.HERE/'allocations.c','-o',meter)
        receipt['toolchains']={x:check.run(*args).decode().strip() for x,args in [('rustc',['rustc','-Vv']),('cargo',['cargo','-V']),('dotnet',['dotnet','--version'])]}
        receipt['binaries']={name:check.sha(p.read_bytes()) for name,p in [('rust',check.RS),('pristineCsharp',check.BASE)]}
        for n in [1,200]:
            for sample in range(5):
                row=dict(shooters=n,targets=n,projectiles=n*2,sample=sample,startedUtc=check.clock())
                for arm in (['rust','csharp'] if sample%2==0 else ['csharp','rust']):
                    e=check.env();iterations=500 if n==200 else 5000
                    cmd=[check.RS,path,'bench',str(n),str(iterations)] if arm=='rust' else ['dotnet',check.BASE,path,'bench',str(n),str(iterations)]
                    if arm=='rust':e['LD_PRELOAD']=str(meter)
                    r=subprocess.run(cmd,cwd=check.ROOT,env=e,capture_output=True,check=True);data=json.loads(r.stdout)
                    if arm=='rust':
                        m=re.search(rb'rs_h41_fire_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr);assert m,r.stderr
                        data['allocationCalls']=int(m[1]);data['allocationBytes']=int(m[2]);assert data['allocationCalls']==data['allocationBytes']==0,data
                    row[arm]=data
                assert row['rust']['stateSha256']==row['csharp']['stateSha256'],row
                assert row['rust']['remainingModels']==row['csharp']['remainingModels']==2*n,row
                row['endedUtc']=check.clock();receipt['samples'].append(row);out.write_text(json.dumps(receipt,indent=2)+'\n');print(json.dumps(row),flush=True)
        e=check.env();e['LD_PRELOAD']=str(meter)
        r=subprocess.run([check.RS,path,'bench','1','1','allocation-control'],cwd=check.ROOT,env=e,capture_output=True,check=True)
        m=re.search(rb'rs_h41_fire_allocations calls=(\d+) requested_bytes=(\d+)',r.stderr);assert m and tuple(map(int,m.groups()))==(1,4096),r.stderr
        receipt['positiveControl']={'calls':int(m[1]),'bytes':int(m[2])};receipt['endedUtc']=check.clock();out.write_text(json.dumps(receipt,indent=2)+'\n')
    print('fire benchmark: paired final states equal; zero warmed Rust allocations',flush=True)
if __name__=='__main__':main()
