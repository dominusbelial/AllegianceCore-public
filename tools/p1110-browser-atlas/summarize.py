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
indices = [i for i, f in enumerate(frames) if any(('GalaxyFieldRenderer' in t[1] or 'DistantObjectRenderer' in t[1]) and 'PromoteResidentLayers' in t[1] for t in f.get('traces', [])) or any('galaxy' in layer['message'] for layer in f.get('layers', []))]
if not indices:
    raise SystemExit('No traced galaxy promotion frame: do not infer it from an unrelated maximum')
i = max(indices, key=lambda i: frames[i]['tick'])
event = frames[i]
# Include the complete promotion tick, the following delayed frame interval,
# and two seconds of ordinary flight on either side.
end = event['at'] + event['tick'] + 2000
window = [f for f in frames if event['at'] - 2000 <= f['at'] <= end]
requested = [r for r in resources if r['path'] in paths]
row = {
    'browser': data['browser'], 'style': data.get('sky', {}).get('style'),
    'sampleSha256': hashlib.sha256(sample.read_bytes()).hexdigest(),
    'paintingsSourceCount': len(pack['sources']), 'paintingsRequestCount': len(requested),
    'paintingsEncodedBytes': sum(r['encoded'] for r in requested),
    'paintingsDecodedBytes': sum(r['decoded'] for r in requested),
    'promotionTickMs': event['tick'], 'promotionFollowingIntervalMs': frames[i+1]['gap'],
    'promotionLayers': event.get('layers', []),
    'promotionCalls': {k: event.get(k, 0) for k in ('texImage2D', 'texSubImage2D', 'bindFramebuffer', 'readPixels')},
    'window': {'beforeMs': 2000, 'afterEndMs': 2000, 'frames': len(window),
               'worstTickMs': max(f['tick'] for f in window), 'worstIntervalMs': max(f['gap'] for f in window),
               'ticksOver50Ms': sum(f['tick'] > 50 for f in window), 'intervalsOver50Ms': sum(f['gap'] > 50 for f in window)},
    'wholeRoute': {'frames': len(frames), 'worstTickMs': max(f['tick'] for f in frames),
                   'worstIntervalMs': max(f['gap'] for f in frames),
                   'ticksOver50Ms': sum(f['tick'] > 50 for f in frames), 'intervalsOver50Ms': sum(f['gap'] > 50 for f in frames)},
    'tracedMethods': sorted({line.strip() for _, stack in event.get('traces', []) for line in stack.splitlines()
                            if any(word in line for word in ('GalaxyFieldRenderer.', 'DistantObjectRenderer.', 'MoonRenderer.'))}),
    'layerTimings': [line for line in data.get('logs', []) if '[p1110-layer]' in line][:2], 'sky': data.get('sky'), 'pageErrors': data['errors']
}
output.write_text(json.dumps(row, indent=2) + '\n')
print(json.dumps({k: v for k, v in row.items() if k not in ('tracedMethods', 'layerTimings')}, indent=2))
