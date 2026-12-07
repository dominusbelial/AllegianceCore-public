"""Private corpus comparison in memory; retain counts/digests only."""
import json
import os
from pathlib import Path
import struct
import check
import corpus

def check_private():
    directory=Path(os.environ.get('ALLEGIANCE_ARTWORK_PATH','/srv/corpus/Artwork'))
    if not (directory/'PCore001.igc').is_file():return dict(status='not done',reason='private corpus missing')
    cs=check.ROOT/'tools/rs-cvh-oracle/bin/Debug/net10.0/rs-cvh-oracle.dll'
    if not cs.exists():
        check.run('dotnet','build',check.ROOT/'tools/rs-cvh-oracle/rs-cvh-oracle.csproj','-p:NuGetAudit=false','-v:q')
    blob,_=check.run('dotnet',cs,'resolve',directory);catalog=json.loads(blob)['catalog']
    hulls=[];indices={};sources=[];steps=[];missing=0
    for kind in ['hulls','stations']:
        for t in catalog[kind]:
            model=t['model'];path=directory/(model+'.cvh');kw={}
            radius=struct.unpack('<f',struct.pack('<I',int(t['length' if kind=='hulls' else 'radius'],16)))[0]
            if kind=='hulls':radius=radius*.5 # Python exact power-of-two scale, cast in collider()
            if path.is_file():
                if model not in indices:
                    indices[model]=len(hulls);raw=path.read_bytes();hulls.append(raw.decode('utf-8-sig'));sources.append(check.sha(raw))
                kw['hull']=indices[model]
            else:missing+=1
            # Each actual type scale participates; offsets cover deep, shallow,
            # edge, face, coincident and moving cases without exposing geometry.
            for p,v,dt in [((0,0,0),(0,0,0),0),((radius*.1,0,0),(0,0,0),.05),((radius*1.9,0,0),(-radius*10,0,0),.5),((radius,radius,0),(-radius,-radius,0),.5)]:
                a=corpus.collider(1,position=p,velocity=v,radius=radius,**kw);b=corpus.collider(2,radius=radius,**kw)
                steps.append(corpus.step(a,b,dt=dt))
    script=dict(mode='colliders',hulls=hulls,steps=steps);name='private-types'
    path=check.SCRATCH/(name+'.json')
    try:
        data,coverage=check.compare(script,name)
    except AssertionError:
        # No private values in public exception/log output, including witness bits.
        for p in [check.SCRATCH/'expected.trace',check.SCRATCH/'actual.trace']:p.unlink(missing_ok=True)
        raise AssertionError('private narrowphase differs; inspect with a local debugger') from None
    finally:path.unlink(missing_ok=True)
    row=dict(hullTypes=len(catalog['hulls']),stationTypes=len(catalog['stations']),uniquePresentModels=len(hulls),missingTypes=missing,steps=len(steps),rows=len(data.splitlines()),sha256=check.sha(data),sourceAggregateSha256=check.sha('\n'.join(sources).encode()),coverage=coverage)
    print('private narrowphase: '+json.dumps(row),flush=True);return row
