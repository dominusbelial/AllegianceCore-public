"""Public synthetic stage scripts, raw IEEE inputs; no private world data."""
import struct


def bits(v): return struct.unpack('<I', struct.pack('<f', v))[0]
def time(v): return struct.pack('>d', v).hex()

def ship(id, sector=0, **kw):
    # Same native record layout consumed by the actual Core and H19 decoders.
    h = bytearray(540)
    for off, v in zip([400,372,364,404,408,376,380,384,388,392,396],
                      [52800,120,535,4,4,4.666,4.444,5.022,5100,4900,4700]):
        struct.pack_into('<f',h,off,v)
    struct.pack_into('<f',h,428,123.25)
    struct.pack_into('<f',h,456,515)
    struct.pack_into('<h',h,446,509)
    v = [120,-40,370,9.5,-2.5,-31,1,0,0,0,1,0,0,0,1,.7712,-.4921,.6011]
    return dict(id=id,sector=sector,hull=h.hex(),initial=list(map(bits,v)),**kw)


def base(sectors=2, ticks=32, native=False, queue=False):
    return dict(schema='rs-h36-stages/1', sectors=sectors, sides=[0,1],
                native=native,queue=queue,models=[ship(1),ship(2),dict(id=3,sector=0)],
                ticks=[dict(dt=time(.05),cost=time(.02),wall=time(.05)) for _ in range(ticks)],hooks=[],timers=[])


def scripts():
    out={}
    for native in [False,True]:
        for queue in [False,True]:
            key=f'order-{int(native)}-{int(queue)}'
            s=base(native=native,queue=queue)
            s['timers']=[dict(sector=0,time=time(.1),token=k) for k in [51,52,53]]
            s['hooks']=[dict(tick=0,stage='model',sector=0,object=1,op='remove',target=2),
                dict(tick=0,stage='model',sector=0,object=1,op='spawn',model=ship(4)),
                dict(tick=1,stage='model',sector=0,object=3,op='move',target=4,to=1),
                dict(tick=1,stage='timer',sector=0,object=51,op='schedule',token=54,time=time(.1)),
                dict(tick=3,stage='model',sector=0,object=1,op='remove',target=1)]
            # At tick 0 native snapshots differ for each phase: preplot-created
            # ship enters plot, execute and model, but not this preplot walk.
            if native:
                s['hooks'] += [dict(tick=0,stage='preplot',sector=0,object=1,op='spawn',model=ship(5)),
                    dict(tick=0,stage='plot',sector=0,object=1,op='stop',target=5)]
            out[key]=s
    s=base(ticks=160)
    for k,t in enumerate(s['ticks']):
        if 5<=k<9:t['pause']=True
        if 10<=k<65:t['cost']=time(.2)
        if k==30:t['manual']=time(.4)
        if k==40:t['manual']=time(4)
        if k==45:t['manual']=time(-2)
        if k==50:t['clear']=True
        if k==60:t['tidi']=False
        if k==70:t['tidi']=True
        if k in [72,73]:t['wall']=time(-1);t['cost']=time(-.5)
        if k==80:t['dt']=time(.75)
        if k==82:t['native']=True
        if k==86:t['queue']=True
        if k==90:t['stage']='starting'
        if k==94:t['stage']='over'
        if k==96:t['stage']='started'
    out['clock-pause-tidi-toggle']=s
    s=base(ticks=4);s['ticks']=[dict(dt=time(v)) for v in [0,.25,.5,0]];out['chunks']=s
    s=base(ticks=8);s['models']=[];s['sectors']=0;out['empty-mission']=s
    s=base(sectors=40,ticks=12);s['models']=[];out['empty-sectors']=s
    s=base(sectors=40,ticks=6,native=True,queue=True);s['models']=[ship(k+1,k%40) for k in range(400)];out['many-sectors']=s
    s=base(ticks=6);s['hooks']=[dict(tick=0,stage='prepare',sector=0,object=-1,op='stage',value='starting'),
        dict(tick=1,stage='prepare',sector=0,object=-1,op='stage',value='started'),
        dict(tick=2,stage='model',sector=0,object=1,op='active',value=False),
        dict(tick=4,stage='prepare',sector=0,object=-1,op='active',value=True)]
    out['callback-stage-change']=s
    s=base(ticks=8,native=True,queue=True)
    s['hooks']=[dict(tick=0,stage='model',sector=0,object=1,op='add',target=2),
        dict(tick=0,stage='model',sector=0,object=1,op='remove',target=2),
        dict(tick=1,stage='preplot',sector=0,object=1,op='remove',target=2),
        dict(tick=2,stage='model',sector=0,object=1,op='spawn',model=dict(id=2,sector=0)),
        dict(tick=3,stage='model',sector=0,object=1,op='nest',time=time(.225))]
    out['duplicate-reuse-nested']=s
    s=base(ticks=4);s['ticks']=[dict(dt=time(v)) for v in [.05,-.1,601,0]];out['clock-refusals']=s
    s=base(sectors=1,ticks=4);s['models']=[];s['ticks']=[dict(dt=time(v)) for v in [.05,60,60,60]];out['payday']=s
    for native in [False,True]:
        s=base(ticks=8,native=native,queue=native)
        pod=ship(6,oxygen=time(.1));h=bytearray.fromhex(pod['hull']);struct.pack_into('<H',h,494,4);pod['hull']=h.hex()
        s['models'] += [ship(4,docked=True),ship(5,parent=1),pod,ship(7,dead=True),ship(8,parent=4)]
        s['models'][0]['clock']=time(.05) # CanPlot/Model.Update equality guard
        out[f'ship-gates-oxygen-{int(native)}']=s
    s=base(sectors=0,ticks=0);s['models']=[];s['countdown']=time(60);s['nextPayday']=time(60)
    s['ticks']=[dict(dt=time(60)),dict(dt=time(60)),dict(dt=time(.001),countdown=time(0)),dict(dt=time(0),countdown=time(-1))]
    out['countdown-payday-deadline']=s
    s=base(ticks=3)
    s['hooks']=[dict(tick=0,stage='model',sector=0,object=1,op='clock',target=1,time=time(.025))]
    s['models'][-1]['clock']=time(float('nan')) # Model.Update uses <=; NaN still enters a marker body
    out['callback-clock-recheck']=s
    for native in [False,True]:
        for queue in [False,True]:
            s=base(ticks=3,native=native,queue=queue)
            s['hooks']=[dict(tick=0,stage='model',sector=0,object=1,op='move',target=1,to=1)]
            out[f'self-transfer-{int(native)}-{int(queue)}']=s
    s=base(ticks=3,native=True,queue=True)
    s['hooks']=[dict(tick=0,stage='plot',sector=0,object=1,op='stop',target=1),
                dict(tick=0,stage='model',sector=0,object=1,op='unstop',target=1)]
    out['native-stop-latched']=s
    s=base(ticks=2,native=True,queue=True);s['models'][0]['clock']=time(float('nan'))
    out['native-nan-movement-start']=s
    return out
