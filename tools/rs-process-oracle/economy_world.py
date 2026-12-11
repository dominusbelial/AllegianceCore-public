#!/usr/bin/env python3
"""H69H production-C# host economy composition, exact snapshots and bytes."""
import argparse
import fcntl
import gzip
import json
import struct
from harness import ROOT,HERE,FIXTURES,CRATE,CS,run
from check import difference,mutant

CASES=('live-peer-cash','live-peer-cash-donate','live-peer-cash-clamp','live-peer-cash-npc','live-peer-cash-retired-target','live-peer-cash-parked',
       'live-peer-part-accept','live-peer-part-decline','live-peer-part-invalid','live-peer-part-pending','live-peer-part-parked-audience',
       'live-purchase-hull','live-purchase-funds','live-purchase-free-kit','live-purchase-unknown','live-purchase-flying','live-purchase-launch',
       'live-purchase-wide','live-purchase-successor','live-purchase-salvage','live-purchase-negative','live-purchase-occupied',
       'live-peer-launcher-accept','live-peer-launcher-merge','live-peer-launcher-decline','live-peer-powerup','live-purchase-building-tech',
       'live-purchase-desired-restock','live-purchase-launcher-refill','live-purchase-desired-funds','live-purchase-desired-paid',
       'live-purchase-passenger-hull','live-purchase-passenger-empty','live-purchase-passenger-kept',
       'live-peer-wide','live-peer-wide-donate','live-peer-wide-retired','live-peer-wide-transition','live-purchase-mixed','live-purchase-launch-repair')
WORK=ROOT/'.scratch/rs-h69h/economy-world'

def reachable(case,trace):
    ids=[]
    for tick in trace:
        for packet in tick['economyPackets']:
            raw=bytes.fromhex(packet['hex']);offset=0
            while offset<len(raw)-4:
                length,fmid=struct.unpack_from('<HH',raw,offset);ids.append(fmid);offset+=length
    if case.startswith('live-peer-cash'):
        assert (114 if case.endswith('-npc') else 60) in ids,(case,'cash credit not exercised')
        assert not trace[0]['treasures'],(case,'cash pickup not exercised')
    if case.startswith('live-peer-part') or case.startswith('live-peer-launcher') or case=='live-peer-powerup':
        assert 162 in ids and 30 in ids,(case,'pickup/offer not exercised')
        if case.endswith(('-accept','-merge','-pending')):assert 164 in ids,(case,'acknowledgement not exercised')
        if case.endswith('-decline'):assert 28 in ids,(case,'declined drop not exercised')
    if case=='live-purchase-wide':
        raw=bytes.fromhex(trace[0]['loadouts'][0]);assert (len(raw)-11)//6==11,(case,'eleven-part inventory absent')
    if case=='live-purchase-launch':assert 7 in ids and trace[0]['ships'][0]['station'] is None
    if case=='live-purchase-free-kit':assert 5 in ids and trace[0]['ships'][0]['wallet']==0
    if case=='live-peer-cash-parked':
        assert trace[4]['ships'][0]['wallet']==100
        assert trace[-1]['ships'][0]['wallet']>100
        assert not any(p['peer']==41 for t in trace[2:25] for p in t['economyPackets'])
    if case=='live-peer-part-parked-audience':
        assert 164 in ids and not any(p['peer']==42 for p in trace[1]['economyPackets'])
    if case=='live-purchase-building-tech':
        assert trace[0]['ships'][0]['wallet']==9000 and (len(bytes.fromhex(trace[0]['loadouts'][0]))-11)//6==1
    if case.startswith('live-purchase-passenger'):
        assert trace[0]['ships'][0]['parent']==901 and trace[0]['ships'][0]['wallet']==0
        assert (trace[1]['ships'][0]['parent']==901)==case.endswith('-kept')
        if not case.endswith('-kept'):assert 94 in ids
    if case=='live-purchase-desired-restock':
        assert not trace[1]['armament'][0]['parts'] and trace[165]['armament'][0]['parts'][0]['amount']==4
    if case=='live-purchase-desired-paid':assert trace[-1]['armament'][0]['parts'][0]['part']==294
    if case=='live-purchase-desired-funds':assert not trace[-1]['armament'][0]['parts']
    if case.startswith('live-peer-wide'):
        assert len(trace[0]['bindings'])==67 and 114 in ids
        assert not trace[0]['treasures'] and sum(struct.unpack_from('<H',bytes.fromhex(p['hex']),2)[0]==114 for p in trace[0]['economyPackets'])==65
        if case.endswith('-donate'):assert trace[0]['ships'][1]['wallet']==2147483647
    if case=='live-purchase-mixed':assert ids.count(5)==2 and 7 in ids and trace[0]['ships'][0]['state']==0
    if case=='live-purchase-launch-repair':assert trace[0]['ships'][0]['energy']!=0 and trace[0]['ships'][0]['fuel']==0

def controls():
    cases=(
        ('peer-cash-lost','self.wallets.insert(receiver, t::credit_wallet(old, amount));','self.wallets.insert(receiver, old);','peer_economy.rs','live-peer-cash','wallet'),
        ('peer-ack-lost','if !matches!(fmid, 24 | 104 | 163) {','if !matches!(fmid, 24 | 104) {','session.rs','live-peer-part-accept',''),
        ('peer-decline-lost','self.place_treasure(si, treasure);','let _ = treasure; return;','treasure.rs','live-peer-part-decline',''),
        ('purchase-free-lost','.position(|(i, h)| !used[i] && h.0 == p.part_id && p.amount <= h.1)','.position(|(_, _)| false)','purchases.rs','live-purchase-free-kit',''),
        ('purchase-wallet-lost','state.wallets.insert(id, (i64::from(money) - cost) as i32);','state.wallets.insert(id,money);','purchases.rs','live-purchase-hull','wallet'),
        ('purchase-passenger-lost','self.boot_purchase_passengers(id, old_fixed, hull_changed);','let _ = (id,old_fixed,hull_changed);','purchases.rs','live-purchase-passenger-hull',''),
        ('purchase-desired-lost','for id in rebuys {','for id in rebuys.into_iter().take(0) {','docking.rs','live-purchase-desired-restock',''),
        ('purchase-free-refund','let value = ship_value(world, self.core, ship, &free);','let value = ship_value(world, self.core, ship, &[]);','docking.rs','live-purchase-passenger-hull',''),
        ('peer-wide-share','let share = balance / count as i64;','let share = balance / (count as i64 + 1);','peer_economy.rs','live-peer-wide',''),
        ('peer-wide-credit','economy.payout(side);','let _ = side;','peer_economy.rs','live-peer-wide-donate',''),
        ('peer-reactivate-order','if let Some(slot) = self.free_slots.pop() {','if let Some(slot) = (!self.free_slots.is_empty()).then(|| self.free_slots.remove(0)) {','peer_economy.rs','live-peer-wide-transition','economyPackets'),
    )
    for name,old,new,file,case,field in cases:
        binary=mutant(name,old,new,file_name='server/live/'+file,live_example=True)
        actual=json.loads(run([binary,FIXTURES/(case+'.json')],timeout=30))
        expected=json.loads(gzip.decompress((HERE/'goldens'/(case+'.json.gz')).read_bytes()))
        diff=difference(expected,actual,'world')
        assert diff and field in diff and not diff.endswith('missing'),(name,diff)
        if name=='purchase-free-refund':assert actual[0]['ships'][0]['wallet']!=expected[0]['ships'][0]['wallet']
        print(f'NEGATIVE_CONTROL {name} caught scenario={case} first_divergence={diff}',flush=True)

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write',action='store_true')
    parser.add_argument('--skip-controls',action='store_true',help='development only')
    args=parser.parse_args()
    if args.write:
        import economy_corpus
        economy_corpus.write()
    WORK.mkdir(parents=True,exist_ok=True)
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--example','process_live_world'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    count=0
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for case in CASES:
            fixture=FIXTURES/(case+'.json')
            rust=json.loads(run([CRATE/'target/debug/examples/process_live_world',fixture],timeout=30))
            csharp=json.loads(run(['dotnet',CS,'live-world',fixture],timeout=30))
            for name,value in (('rust',rust),('csharp',csharp)):
                (WORK/(case+'.'+name+'.json')).write_text(json.dumps(value,indent=2)+'\n')
            diff=difference(csharp,rust,'world')
            assert diff is None,f'scenario={case} first_divergence={diff}'
            reachable(case,csharp)
            encoded=(json.dumps(csharp,sort_keys=True,separators=(',',':'))+'\n').encode()
            golden=HERE/'goldens'/(case+'.json.gz')
            if args.write:golden.write_bytes(gzip.compress(encoded,mtime=0))
            else:assert gzip.decompress(golden.read_bytes())==encoded,f'{case}: persistent C# reference differs'
            count+=len(csharp)
            print(f'{case}: snapshots={len(csharp)} production-C# raw bits and packet bytes exact',flush=True)
    if not args.skip_controls:controls()
    print(f'PROCESS_ECONOMY_WORLD_PASS scenarios={len(CASES)} snapshots={count}',flush=True)

if __name__=='__main__':main()
