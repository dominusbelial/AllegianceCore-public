#!/usr/bin/env python3
"""Extract selected FM24 controls and taped dt, publishing no poses/names/addresses.

Record using the unchanged RS-H05b config-boot driver first (README). Tick drain
entries, not packet arrival times, select the held input for each synthetic ship.
The result proves the motion kernel on live-sourced inputs; it is not full-world
stage/collision replay. The raw ALJ and decoding scratch stay private/ignored.
"""
import argparse
import fcntl
import json
import struct
from pathlib import Path
import check
import corpus


def records(blob):
    assert blob[:4]==b'ALJ1'
    version=struct.unpack_from('<H',blob,4)[0];assert version==3
    at=9+blob[8]
    digest_len=struct.unpack_from('<I',blob,at)[0];at+=4+digest_len
    while at<len(blob):
        length,kind=struct.unpack_from('<IH',blob,at);at+=6
        assert at+length<=len(blob)
        yield kind,blob[at:at+length];at+=length
    assert at==len(blob)


def extract(tape,e):
    blob=tape.read_bytes();packets={};drains={};dts={};frames=[];control_records=[]
    for kind,payload in records(blob):
        if kind==4:
            tick,peer,ordinal,reservation,charge,body_kind,body_len=struct.unpack_from('<QIQBIBI',payload)
            body=payload[30:];assert len(body)==body_len
            if reservation!=0:continue
            at=0;commands=[]
            while at+4<=len(body)-4:
                cb,fmid=struct.unpack_from('<HH',body,at)
                assert cb>=4 and at+cb<=len(body)-4
                if fmid==24:
                    assert cb==48
                    frames.append(body[at:at+cb].hex());commands.append(len(frames)-1)
                    control_records.append(dict(arrivalTick=tick,peer=peer,ordinal=ordinal))
                at+=cb
            assert at==len(body)-4
            packets[ordinal]=commands
        elif kind==0x31:
            tick,n=struct.unpack_from('<QI',payload)
            drains[tick]=[struct.unpack_from('<BIQ',payload,12+k*13) for k in range(n)]
        elif kind==0x100:
            tick,source,site,bits=struct.unpack('<QBHq',payload)
            if site==31:
                assert tick not in dts
                dts[tick]=struct.unpack('<d',struct.pack('<q',bits))[0]
    assert frames and dts,'recording contains no controls/dt'
    path=check.SCRATCH/'live-frames-private.json';path.write_text(json.dumps(frames)+'\n')
    # The production wire decoder supplies controls; Python only walks ALJ framing.
    decoded=json.loads(check.run('dotnet',check.CS,'controls',path,env=e))
    assert len(decoded)==len(frames)
    held={};peers={};ships=[];steps=[];selected=[]
    for tick in sorted(dts):
        for kind,peer,ordinal in drains.get(tick,[]):
            if kind!=0:continue
            for idx in packets.get(ordinal,[]):
                if peer not in peers:
                    peers[peer]=len(ships);ships.append(corpus.actor('live-controls-synthetic-hull',ab=True))
                held[peer]=decoded[idx]
                selected.append(dict(tick=tick,ship=peers[peer],controls=decoded[idx]['controls'],state=decoded[idx]['state']))
        for peer in peers:
            c=corpus.command(peers[peer],dt=dts[tick]);c['controls']=held[peer]['controls'];c['state']=held[peer]['state'];c['sourceTick']=tick
            steps.append(c)
    assert len(selected)==len(frames),'selected-drain stream did not include every captured control'
    sidecar=json.loads(tape.with_suffix('.json').read_text())
    provenance=dict(schema='rs-h35-live-controls/1',tapeSha256=check.sha(blob),tapeBytes=len(blob),
        config='tools/rs-oracle/runner/v1/combat.json',configSha256=sidecar['configSha256'],seed=sidecar['seed'],script=sidecar['script'],recordedTicks=sidecar['ticks'],
        oracleBuild=sidecar['build'],selectedControlFrames=len(selected),ships=len(ships),steps=len(steps),controls=selected,
        scope='Unchanged config-boot TCP clients; production ShipUpdate.Decode; recorded drain selection and SimDt; synthetic hull and initial pose; no full-world/collision claims')
    return dict(schema='rs-h35-motion-input/1',ships=ships,steps=steps),provenance


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('tape',type=Path);parser.add_argument('--no-build',action='store_true');args=parser.parse_args()
    e=check.env()
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        if not args.no_build:check.build(e)
        start=check.run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip()
        script,provenance=extract(args.tape,e)
        data=check.compare(script,check.SCRATCH/'live.json',e)
        (check.FIXTURES/'live.script.json').write_text(json.dumps(script,separators=(',',':'))+'\n')
        import gzip
        (check.FIXTURES/'live.trace.gz').write_bytes(gzip.compress(data,mtime=0))
        provenance.update(startedUtc=start,endedUtc=check.run('date','-u','+%Y-%m-%dT%H:%M:%SZ').decode().strip(),traceSha256=check.sha(data))
        (check.FIXTURES/'live.provenance.json').write_text(json.dumps(provenance,indent=2)+'\n')
        print(json.dumps({k:v for k,v in provenance.items() if k!='controls'},indent=2))


if __name__=='__main__':main()
