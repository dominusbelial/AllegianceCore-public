"""Public deterministic, injected-clock policy inputs; no expected outputs."""
def case(name, steps, **kw):
    return dict(name=name, sides=3, showcase=dict(techMode='research', matchCapSeconds=0,
                incomeMultiplier=8, researchTimeScale=4, finaleTimeoutSeconds=2, loopResearchPlans=True), steps=steps, **kw)
def tick(dt=1): return dict(op='tick', dt=dt)
def scripted():
    a=case('research-finale-three-sides', [dict(op='snapshot'),dict(op='briefing',side=0),
        dict(op='complete',side=0),dict(op='briefing',side=0),dict(op='kill',side=2,kills=3),
        dict(op='arm',epoch='ffffffffffffffffffffffffffffffff'),dict(op='arm',peer=1,winner=0),
        dict(op='active',side=0,value=False),dict(op='arm'),dict(op='active',side=0,value=True),
        dict(op='arm'),tick(.75),dict(op='arm'),tick(.25),tick(.5),tick(.5),tick(),dict(op='arm')])
    b=case('pause-resume-coincident-cap', [dict(op='arm'),tick(59),dict(op='pause',value=True),
        tick(100),dict(op='arm'),tick(100),dict(op='pause',value=False),tick(),tick(.001),tick()])
    b['showcase'].update(matchCapSeconds=60,finaleTimeoutSeconds=300)
    c=case('authored-shorter-countdown', [dict(op='arm'),tick(29),tick(),tick(.001)],duration=30)
    c['showcase'].update(matchCapSeconds=60,finaleTimeoutSeconds=300)
    d=case('unlocked-objectives', [tick(0),dict(op='arm'),dict(op='remove',station=0),tick(),tick(),dict(op='briefing',side=1)])
    d['showcase'].update(techMode='unlocked')
    e=case('lan-end', [dict(op='arm'),tick(),dict(op='lanEnd'),dict(op='lanEnd')],lan=True)
    f=case('debug-mode', [dict(op='snapshot'),tick(),dict(op='arm'),tick(),tick()],liveSettings=dict(debugMode=True))
    g=case('cap-without-finale', [tick(60),tick(.5)],skirmish=True)
    g['showcase'].update(techMode='unlocked',matchCapSeconds=60)
    h=case('paused-slow-clock', [tick(2),dict(op='arm'),dict(op='pause',value=True),tick(100),
          dict(op='pause',value=False),tick(2),tick(2)],timeScale=.5)
    i=case('explicit-debug-oxygen', [dict(op='snapshot')],liveSettings=dict(debugMode=True,lifepodEnduranceSeconds=7))
    j=case("long-authored-side-names",[dict(op="arm"),tick(2)],sideNames=["Public "*300,"Side 1","Side 2"])
    return dict(cases=[a,b,c,d,e,f,g,h,i,j])
def live():
    # 0.5 s accelerated production policy ticks; a real finale and a long pause
    # then publication. Every active tick is retained for the H52 composition.
    a=case('live-showcase-to-receipt', [dict(op='snapshot'),dict(op='briefing',side=0)])
    a['showcase'].update(finaleTimeoutSeconds=5)
    for t in range(24):
        if t==4: a['steps'] += [dict(op='complete',side=0),dict(op='briefing',side=0),dict(op='kill',side=2,kills=4),dict(op='arm')]
        if t==8: a['steps'] += [dict(op='pause',value=True),tick(500),tick(500),dict(op='pause',value=False)]
        a['steps'].append(tick(.5))
    return dict(cases=[a])

def auxiliary():
    validations=[dict(showcase=dict(techMode='research')),dict(showcase=dict(techMode='unlocked',researchTimeScale=8))]
    for field,value in [('techMode','invalid'),('incomeMultiplier',0),('finaleTimeoutSeconds',0),('matchCapSeconds',59),('researchTimeScale',65)]:
        validations.append(dict(showcase={field:value}))
    for section,field in [('testUnlock','enabled'),('testUnlock','allTech'),('testHarness','enabled'),('testHarness','ignoreTechGate')]:
        validations.append(dict(showcase=dict(techMode='research'),liveSettings={section:{field:True}}))
    validations.append(dict(showcase=dict(techMode='research'),allowDevelopments=False))
    presets=[]
    for size in ['Small','Medium','Large','Epic','Grand','Duo','Squad']:
        for speed in ['Normal','Fast','Showcase']:
            for mode in ['research','unlocked']:
                presets.append(dict(size=size,speed=speed,techMode=mode,lives=3))
    presets += [dict(size='Small',speed='Normal',techMode='research',lan=True,lives=1),dict(size='Medium',speed='Normal',techMode='research',researchSpeed=2,lives=32767)]
    return dict(validations=validations,presets=presets,debug=["threeSector","missingWarp","unrelated","generated"],maps=[dict(masks=[8,8,16,32,64]),dict(masks=[0,1,8,7]),dict(masks=[16],missingHome=True)],drawMasks=[0,8,1,16,32,64,7,0,8,1])
