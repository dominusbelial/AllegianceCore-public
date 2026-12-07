#!/usr/bin/env python3
"""Extract every host SimDt and selected FM24 from an actual H05b recording.

Public output contains only logical tick/ship indexes, controls and clock samples.
Names, endpoints, packets, positions and all private game data stay in scratch.
Both stage engines use synthetic ships: this is live-sourced ordered-stage proof,
not full authoritative-world or collision replay.
"""
import argparse
import fcntl
import json
import struct
import check
import corpus


def records(blob):
    assert blob[:4]==b'ALJ1' and struct.unpack_from('<H',blob,4)[0]==3
    at=9+blob[8];n=struct.unpack_from('<I',blob,at)[0];at+=4+n
    while at<len(blob):
        size,kind=struct.unpack_from('<IH',blob,at);at+=6
        assert at+size<=len(blob)
        yield kind,blob[at:at+size];at+=size
    assert at==len(blob)


def extract(tape):
    blob=tape.read_bytes();packets={};drains={};dts={};frames=[]
    for kind,payload in records(blob):
        if kind==4:
            tick,peer,ordinal,reservation,charge,body_kind,size=struct.unpack_from('<QIQBIBI',payload)
            body=payload[30:];assert len(body)==size
            if reservation!=0:continue
            at=0;selected=[]
            while at+4<=len(body)-4:
                cb,fmid=struct.unpack_from('<HH',body,at);assert cb>=4 and at+cb<=len(body)-4
                if fmid==24:
                    assert cb==48
                    selected.append(len(frames));frames.append(body[at:at+cb].hex())
                at+=cb
            assert at==len(body)-4
            packets[ordinal]=selected
        elif kind==0x31:
            tick,n=struct.unpack_from('<QI',payload)
            drains[tick]=[struct.unpack_from('<BIQ',payload,12+k*13) for k in range(n)]
        elif kind==0x100:
            tick,source,site,bits=struct.unpack('<QBHq',payload)
            if site==31:
                assert tick not in dts
                dts[tick]=struct.unpack('<d',struct.pack('<q',bits))[0]
    assert frames and len(dts)>=1000
    path=check.SCRATCH/'live-frames-private.json';path.write_text(json.dumps(frames)+'\n')
    decoded=json.loads(check.run('dotnet',check.CS,'controls',path))
    peers={};held={};events=[];selected=0
    for tick in sorted(dts):
        controls=[]
        for kind,peer,ordinal in drains.get(tick,[]):
            if kind!=0:continue
            for index in packets.get(ordinal,[]):
                peers.setdefault(peer,len(peers)+1)
                held[peer]=decoded[index];selected+=1
                controls.append(dict(id=peers[peer],values=held[peer]['controls'],state=held[peer]['state']))
        # Every taped tick is used, including ticks without controls.
        events.append(dict(dt=corpus.time(dts[tick]),cost=corpus.time(.02),wall=corpus.time(.05),controls=controls))
    assert selected==len(frames),'captured controls absent from selected drain'
    script=corpus.base(sectors=2,ticks=0,native=True,queue=True)
    script['models']=[corpus.ship(k,k%2) for k in peers.values()]
    script['ticks']=events
    sidecar=json.loads(tape.with_suffix('.json').read_text())
    provenance=dict(schema='rs-h36-live-stage-input/1',tapeSha256=check.sha(blob),tapeBytes=len(blob),
        config='tools/rs-oracle/runner/v1/combat.json',configSha256=sidecar['configSha256'],seed=sidecar['seed'],script=sidecar['script'],
        oracleBuild=sidecar['build'],recordedTicks=sidecar['ticks'],replayedTicks=len(events),selectedControlFrames=selected,ships=len(peers),
        scope='Real H05b config-boot TCP controls and all SimDt samples; synthetic hulls/initial poses, stubbed out-of-scope bodies; no world/collision equivalence claim')
    return script,provenance


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('tape',type=check.Path);p.add_argument('--no-build',action='store_true');args=p.parse_args()
    check.SCRATCH.mkdir(parents=True,exist_ok=True);check.FIXTURES.mkdir(parents=True,exist_ok=True)
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        started=check.clock()
        if not args.no_build:check.build()
        script,receipt=extract(args.tape)
        data=check.compare(script,'live')
        receipt.update(startedUtc=started,endedUtc=check.clock(),traceSha256=check.sha(data),motionRows=sum(b'|state|' in row for row in data.splitlines()))
        (check.FIXTURES/'live.script.json').write_text(json.dumps(script,separators=(',',':'))+'\n')
        (check.FIXTURES/'live.provenance.json').write_text(json.dumps(receipt,indent=2)+'\n')
        print(json.dumps(receipt,indent=2))

if __name__=='__main__':main()
