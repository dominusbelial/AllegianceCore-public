#!/usr/bin/env python3
"""RS-H42B focused live differential; references live under the public oracle."""
import argparse,fcntl,gzip,json
from harness import CRATE,CS,FIXTURES,HERE,ROOT,run
from check import difference,mutant
WORK=ROOT/'.scratch/rs-h42b/live'
CASES=('live-launcher-mount-reload','live-launcher-auto-topup','live-launcher-auto-prefer','live-launcher-auto-swap','live-launcher-depleted','live-missile-held-impact','live-missile-guidance','live-missile-lock-friendly','live-missile-lock-hidden','live-missile-client-dud','live-probe-held-sight','live-mine-launcher','live-chaff-decoy','live-probe-armed','live-missile-warp-bomb','live-missile-warp-impact','live-launcher-load-boundary','live-missile-request-lock-cap','live-dispenser-request-debounce','live-missile-native-phases','live-missile-sideless-refused','live-missile-station-capture','live-chaff-emission','live-probe-emission','live-missile-expiry-blast','live-missile-chain-blast','live-chaff-wire-reuse','live-missile-carrier-velocity','live-probe-moving-drop','live-probe-station-displace','live-probe-center-preserved','live-probe-warp-displace')
def controls():
    for name,old,new,file,case,field in (
        ('launcher-no-missile','if !self.eligible_launcher(id) || ripcord {\n            return false;\n        }','if true {return false}', 'server/live/launchers.rs','live-missile-held-impact','armament'),
        ('launcher-no-target-refusal','if kind.max_lock != 0.0 {\n                return false;\n            }\n            None','None', 'server/live/launchers.rs','live-missile-lock-friendly','armament'),
        ('launcher-no-probe-sight','scanner_range: p.kind.scanner','scanner_range: 0.0','server/live/sight.rs','live-probe-held-sight','eye'),
        ('launcher-no-chaff-decoy','ex::spoof(&mut missile, id, chaff, self);','// deliberate lost chaff spoof','server/live/launchers.rs','live-chaff-decoy','forward'),
        ('launcher-stale-capture-armor','health.max_armor = ty.max_armor_hit_points.value() * new_ga[4];','// deliberate old-owner armor pool through the rest of the combat chunk','server/live/launchers.rs','live-missile-station-capture','stations'),
        ('launcher-gun-labeled-missile-blast','self.resolve_explosion(e, 2)','self.resolve_explosion(e, 1)','server/live/launchers.rs','live-missile-expiry-blast','weaponKind'),
    ):
        binary=mutant(name,old,new,file_name=file,live_example=True)
        actual=json.loads(run([binary,FIXTURES/(case+'.json')],timeout=30))
        expected=json.loads(gzip.decompress((HERE/'goldens'/(case+'.json.gz')).read_bytes()))
        diff=difference(expected,actual,'world')
        assert diff and field in diff and not diff.endswith('missing'),f'{name}: wrong control divergence {diff}'
        if name=='launcher-no-chaff-decoy':
            assert any(a['target']!=e['target'] for ar,er in zip(actual,expected) for a,e in zip(ar['missiles'],er['missiles'])), 'chaff control did not change target identity'
        print(f'NEGATIVE_CONTROL {name} caught scenario={case} first_divergence={diff}',flush=True)

def activity(case,rows):
    if case in ('live-missile-held-impact','live-missile-guidance','live-missile-warp-impact','live-missile-native-phases','live-missile-carrier-velocity'):
        assert any(r['missiles'] for r in rows),f'{case}: no missile launched'
    if case=='live-chaff-decoy':
        assert any(m['target'] not in (None,901) for r in rows for m in r['missiles']),'no decoy acquired'
        assert any(m['target'] is None for r in rows[62:] for m in r['missiles']),'expired decoy not released'
    if case=='live-probe-held-sight':
        assert any(r['probes'] for r in rows),'no deployed probe'
        assert any(s['id']==901 and s['seen'][0] for r in rows for s in r['ships']),'probe did not reveal enemy'
    if case=='live-probe-armed':assert sum(len(r['shots']) for r in rows)==3,'armed probe never exhausted its three rounds'
    if case=='live-missile-station-capture':assert any(s['id']==101 and s['side']==0 for s in rows[-1]['stations']),'station not captured'
    if case in ('live-missile-expiry-blast','live-missile-chain-blast','live-missile-warp-bomb'):
        assert sum(len(r['damage']) for r in rows)>0 or len(rows[-1]['ships'])<len(rows[0]['ships']),f'{case}: no blast damage or lethal removal'
    if case in ('live-missile-carrier-velocity','live-missile-expiry-blast'):
        sources=[s for r in rows for s in r['killingSources']]
        required=(2,0) if case=='live-missile-carrier-velocity' else (4,2)
        assert any((s['kind'],s['weaponKind'])==required for s in sources), f'{case}: missile source metadata absent'
    if case in ('live-missile-lock-friendly','live-missile-lock-hidden','live-missile-sideless-refused'):
        assert not any(r['missiles'] for r in rows),f'{case}: refused shot fired'

def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--write',action='store_true');parser.add_argument('--skip-controls',action='store_true');parser.add_argument('--case',action='append');args=parser.parse_args()
    WORK.mkdir(parents=True,exist_ok=True)
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--example','process_live_world'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    count=0
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for case in args.case or CASES:
            fixture=FIXTURES/(case+'.json')
            rust=json.loads(run([CRATE/'target/debug/examples/process_live_world',fixture],timeout=30))
            cs=json.loads(run(['dotnet',CS,'live-world',fixture],timeout=30))
            for backend,data in [('rust',rust),('csharp',cs)]: (WORK/(case+'.'+backend+'.json')).write_text(json.dumps(data,indent=2)+'\n')
            activity(case,cs)
            diff=difference(cs,rust,'world');assert not diff,f'{case} first_divergence={diff}'
            expected=HERE/'goldens'/(case+'.json.gz');encoded=(json.dumps(cs,sort_keys=True,separators=(',',':'))+'\n').encode()
            if args.write:expected.write_bytes(gzip.compress(encoded,mtime=0))
            else:assert gzip.decompress(expected.read_bytes())==encoded,f'{case} persistent C# reference differs'
            count+=len(cs);print(f'{case}: snapshots={len(cs)} raw state exact',flush=True)
    if not args.skip_controls:controls()
    print(f'PROCESS_LAUNCHERS_PASS scenarios={len(args.case or CASES)} snapshots={count}',flush=True)
if __name__=='__main__':main()
