"""Add P1110c split preparation/call/residency evidence to the P1110b window.

Usage: glimpse-summary.py GENERATION SAMPLE_JSON OUTPUT_JSON
"""
import json
from pathlib import Path
import subprocess
import sys

root, sample, output = map(Path, sys.argv[1:])
subprocess.run([sys.executable, str(Path(__file__).with_name('summarize.py')), str(root), str(sample), str(output)],
               check=True, stdout=subprocess.DEVNULL)
row = json.loads(output.read_text())
data = json.loads(sample.read_text())
frames = data['flight']['frames']
paintings = [f for f in frames if any(any(label in m['message'] for label in ('] galaxy ', '] distant ', '] distant-upload '))
                                    for m in f.get('layers', []))]
start = min(f['at'] for f in paintings) - 2000
end = max(f['at'] + f['tick'] for f in paintings) + 2000
first = paintings[0]['at']
keys = ('texImage2D', 'texSubImage2D', 'bindFramebuffer', 'readPixels')


def timings(frame):
    return [(m['message'].rsplit(' ', 1)[0].removeprefix('[p1110-layer] '), float(m['message'].rsplit(' ', 1)[1]))
            for m in frame.get('layers', []) if m['message'].startswith('[p1110-layer] c-')]


glimpses = []
for i, frame in enumerate(frames):
    times = timings(frame)
    if not any('glimpse-total:' in name for name, _ in times):
        continue
    dest = sum(t for name, t in times if name.startswith('c-destination-glimpse-total:'))
    restore = sum(t for name, t in times if name.startswith('c-restore-set-cluster:'))
    glimpses.append(dict(relativeToPaintingMs=frame['at']-first, inWindow=start <= frame['at'] <= end,
                         tickMs=frame['tick'], followingIntervalMs=frames[i+1]['gap'],
                         destinationPreparationMs=dest, restoreMs=restore, preparationMs=dest+restore,
                         otherTickMs=frame['tick']-dest-restore,
                         calls={k: frame.get(k, 0) for k in keys}, timings=times))
row['glimpseFrames'] = glimpses
row['glimpse'] = dict(frames=len(glimpses), maxPreparationMs=max(f['preparationMs'] for f in glimpses),
                      worstTickMs=max(f['tickMs'] for f in glimpses), ticksOver50Ms=sum(f['tickMs']>50 for f in glimpses),
                      aggregateCalls={k:sum(f['calls'][k] for f in glimpses) for k in keys},
                      restoreMoonReadbacks=sum('c-restore-moon-readback' == name for f in glimpses for name, _ in f['timings']))
window = [f for f in glimpses if f['inWindow']]
row['windowGlimpse'] = dict(frames=len(window), maxPreparationMs=max((f['preparationMs'] for f in window), default=0),
                           aggregateCalls={k:sum(f['calls'][k] for f in window) for k in keys})
row['moonSwitches'] = [dict(phase=r['phase'], result=r['result'], calls={k:r['calls'].get(k,0) for k in keys})
                      for r in data.get('moonSwitches', [])]
row['planetSurfaces'] = [r for r in data['settled']['after']['flight']['textures']['surfaces']
                         if r['source'].startswith('nebplnt')]
row['neighbourPlanet'] = data.get('neighbourPlanet')
row['routeSlowTicks'] = [dict(relativeToPaintingMs=f['at']-first, tickMs=f['tick'], calls={k:f.get(k,0) for k in keys},
    methods=sorted({line.strip() for _, stack in f.get('traces',[]) for line in stack.splitlines() if 'Allegiance.ClientCore.MonoGame.' in line}))
    for f in frames if f['tick']>50]
row['maximumPumpMs'] = data['settled']['after']['flight']['textures']['maximumPumpMs']
output.write_text(json.dumps(row, indent=2) + '\n')
print(json.dumps({k:row[k] for k in ['style','window','glimpse','windowGlimpse','planetSurfaces','maximumPumpMs','pageErrors']}, indent=2))
