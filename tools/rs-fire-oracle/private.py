"""All decoded private weapon rows execute; public receipts keep counts/hashes only."""
import hashlib,json,struct
from collections import Counter
import check as proof,corpus

def check(core,compare,run):
    started=proof.clock();rows=json.loads(run('dotnet',proof.CS,core,'catalog'));aggregate=hashlib.sha256();events=Counter()
    for i,row in enumerate(rows):
        part=bytes.fromhex(row['part']);burst=struct.unpack_from('<f',part,400)[0];energy=struct.unpack_from('<f',part,404)[0]
        enough=max(120,energy*12+10);shooter=corpus.ship(0,weapons=[row['part']],hp=1000000,energy=corpus.bits(enough),ammo=32767)
        hull=bytearray.fromhex(shooter['hull']);corpus.put(hull,428,enough);corpus.put(hull,444,32767,'h');shooter['hull']=hull.hex()
        s=corpus.base([shooter,corpus.ship(1,position=(2,0,-3),shield=True,hp=1000000)], [row['projectile']])
        now=1000+max(.5,burst+.001)
        s['steps']=[corpus.cmd('fire',now,ship=0,state=32768,target=1),corpus.cmd('collide',now,dt=corpus.bits(.05)),corpus.cmd('flight',now+5),corpus.cmd('flight',now+6)]
        data=compare(s,proof.SCRATCH/'private-weapon.json');aggregate.update(data)
        current=Counter(line.split(b'|')[1].decode() for line in data.splitlines())
        assert current['shot']>0 and current['impact']>0,'private weapon class must actually fire and hit'
        events.update(current)
    receipt=dict(startedUtc=started,endedUtc=proof.clock(),coreSha256=proof.sha(core.read_bytes()),weaponRows=len(rows),classesFiredAndHit=len(rows),transcriptSha256=aggregate.hexdigest(),events=dict(events))
    print('private weapon classes: '+json.dumps(receipt),flush=True);return receipt
