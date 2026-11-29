"""Extract the same scene-paintings promotion from complete P1109-route samples.

Usage: summarize.py GENERATION SAMPLE_JSON OUTPUT_JSON
"""
import hashlib
import json
from pathlib import Path
import sys

root, sample, output = map(Path, sys.argv[1:])
data = json.loads(sample.read_text())
manifest = json.loads((root / 'battle-manifest.json').read_text())
pack = next(p for p in manifest['packs'] if p['key'] == 'scene-paintings')
assets = {a['source']: a for a in manifest['assets']}
paths = {'/play/' + assets[n]['path'] for n in pack['sources']}
if 'flight' in data:
    frames = data['flight']['frames']
    resources = data['flight']['resources']
else:
    # Early samples predate the continuous flight collection. Deduplicate the
    # snapshots/windows by their original monotonic frame start timestamp.
    frames = sorted({f['at']: f for k in ('promotion', 'battle', 'settled') for f in data[k]['frames']}.values(), key=lambda f: f['at'])
    resources = data['settled']['resources']
indices = [i for i, f in enumerate(frames) if any(('GalaxyFieldRenderer' in t[1] or 'DistantObjectRenderer' in t[1]) and 'PromoteResidentLayers' in t[1] for t in f.get('traces', [])) or any(any(label in layer['message'] for label in ('galaxy', 'distant')) for layer in f.get('layers', []))]
if not indices:
    raise SystemExit('No traced paintings promotion frame: do not infer it from an unrelated maximum')
i = max(indices, key=lambda i: frames[i]['tick'])
event = frames[i]
# Include the complete promotion tick, the following delayed frame interval,
# and two seconds of ordinary flight on either side.
end = max(frames[j]['at'] + frames[j]['tick'] for j in indices) + 2000
start = min(frames[j]['at'] for j in indices) - 2000
window = [f for f in frames if start <= f['at'] <= end]
requested = [r for r in resources if r['path'] in paths]
row = {
    'browser': data['browser'], 'style': data.get('sky', {}).get('style'),
    'sampleSha256': hashlib.sha256(sample.read_bytes()).hexdigest(),
    'paintingsSourceCount': len(pack['sources']), 'paintingsRequestCount': len(requested),
    'paintingsEncodedBytes': sum(r['encoded'] for r in requested),
    'paintingsDecodedBytes': sum(r['decoded'] for r in requested),
    'promotionTickMs': event['tick'], 'promotionFollowingIntervalMs': frames[i+1]['gap'],
    'promotionLayers': event.get('layers', []),
    'promotionFrames': [dict(tickMs=frames[j]['tick'], followingIntervalMs=frames[j+1]['gap'],
                             layers=frames[j].get('layers', []),
                             calls={k: frames[j].get(k, 0) for k in ('texImage2D', 'bindFramebuffer', 'readPixels')}) for j in indices],
    'promotionTicksOver50Ms': sum(frames[j]['tick'] > 50 for j in indices),
    'distantUploadTimesMs': [float(layer['message'].split()[-1]) for j in indices for layer in frames[j].get('layers', [])
                           if '[p1110-layer] distant-upload ' in layer['message']],
    'promotionCalls': {k: event.get(k, 0) for k in ('texImage2D', 'texSubImage2D', 'bindFramebuffer', 'readPixels')},
    'aggregatePromotionCalls': {k: sum(frames[j].get(k, 0) for j in indices) for k in ('texImage2D', 'texSubImage2D', 'bindFramebuffer', 'readPixels')},
    'window': {'beforeMs': 2000, 'afterEndMs': 2000, 'frames': len(window),
               'worstTickMs': max(f['tick'] for f in window), 'worstIntervalMs': max(f['gap'] for f in window),
               'ticksOver50Ms': sum(f['tick'] > 50 for f in window), 'intervalsOver50Ms': sum(f['gap'] > 50 for f in window)},
    'windowSlowFrames': [dict(relativeMs=f['at'] - frames[indices[0]]['at'], tickMs=f['tick'], intervalMs=f['gap'],
                              calls={k: f.get(k, 0) for k in ('texImage2D', 'bindFramebuffer', 'readPixels')},
                              layers=f.get('layers', []),
                              methods=sorted({line.strip() for _, stack in f.get('traces', []) for line in stack.splitlines()
                                              if 'Allegiance.ClientCore.MonoGame.Rendering.' in line}))
                         for f in window if f['tick'] > 50 or f['gap'] > 50],
    'wholeRoute': {'frames': len(frames), 'worstTickMs': max(f['tick'] for f in frames),
                   'worstIntervalMs': max(f['gap'] for f in frames),
                   'ticksOver50Ms': sum(f['tick'] > 50 for f in frames), 'intervalsOver50Ms': sum(f['gap'] > 50 for f in frames)},
    'tracedMethods': sorted({line.strip() for _, stack in event.get('traces', []) for line in stack.splitlines()
                            if any(word in line for word in ('GalaxyFieldRenderer.', 'DistantObjectRenderer.', 'MoonRenderer.'))}),
    'layerTimings': [line for line in data.get('logs', []) if '[p1110-layer]' in line], 'sky': data.get('sky'), 'pageErrors': data['errors']
}
initial = [float(layer['message'].split()[-1]) for j in indices for layer in frames[j].get('layers', [])
           if '[p1110-layer] distant ' in layer['message']]
uploads = row['distantUploadTimesMs']
row['distantLoaderTotalMs'] = sum(initial) + sum(uploads[1:] if initial else uploads)
row['distantUploadMaxMs'] = max(uploads, default=0)
output.write_text(json.dumps(row, indent=2) + '\n')
print(json.dumps({k: v for k, v in row.items() if k not in ('tracedMethods', 'layerTimings')}, indent=2))
