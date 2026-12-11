"""Idle UDP join equivalence, retaining every message and its multiplicity.

ADU2 sequences key 0 and each keyed stream independently. Compare each lane
in order; cross-lane receive interleaving is not an ordering guarantee. The
Each lane's multiplicity must be one observed from C# at ENTER_GAME; the
independent streams may straddle that receive boundary independently.
Only four named tick fields vary. No FMID, payload or repeated message is
discarded. This comparator is deliberately limited to the idle join fixture;
moving/armed periodic output requires the deterministic world proof.
"""
import hashlib
import itertools
import json
from pathlib import Path
import struct

# Server.Broadcast.cs:60-92. This fixture has one owner and no teammates.
KEYS = {78: 12, 176: 2, 57: 3, 179: 4, 208: 8, 206: 9, 220: 13}
CLOCKS = {7: (14, 18), 90: (20, 24), 78: (16, 20), 176: (12, 16)}


def lanes(observation):
    result = {}
    times = {}
    trace = []
    for ordinal, frame in enumerate(observation['Frames']):
        fmid = frame['Fmid']
        data = bytearray.fromhex(frame['Hex'])
        assert len(data) >= 4 and struct.unpack_from('<HH', data) == (len(data), fmid), 'message envelope'
        key = KEYS.get(fmid, 0)
        if fmid == 176:
            assert len(data) == 36, 'idle comparison requires no remote heavy entries'
        if fmid in CLOCKS:
            start, end = CLOCKS[fmid]
            assert len(data) >= end, 'clock field truncated'
            stamp = int.from_bytes(data[start:end], 'little')
            if fmid in (78, 176):
                assert stamp >= times.get(key, 0), 'stream tick regressed'
                times[key] = stamp
            data[start:end] = bytes(end-start)
        value = (fmid, data.hex())
        result.setdefault(key, []).append(value)
        trace.append((ordinal, key, len(result[key])-1))
    # A bijection from the raw ordered receive trace to the compared lanes.
    assert sum(map(len, result.values())) == len(observation['Frames']) == len(trace)
    return result, trace


def model(samples):
    assert len(samples) >= 2, 'C# variance needs repeated independent runs'
    views = [lanes(sample)[0] for sample in samples]
    expected = views[0]
    keys = sorted(expected)
    assert all(sorted(view) == keys for view in views), 'C# family presence varied; extend the fixture window'
    # The idle fixture's streaming values are constant after the named clocks.
    # Compare every value of every repetition, rather than taking one witness.
    values = {key: expected[key][0] for key in keys if key}
    for view in views:
        assert view[0] == expected[0], 'C# ordered lane differs beyond named clocks'
        for key, value in values.items():
            assert all(item == value for item in view[key]), f'C# idle stream changed: key={key}'
    return dict(ordered=expected[0], values=values,
                counts={tuple(len(view[key]) for key in keys) for view in views}, keys=keys)


def calibrated(samples):
    """Use the saved 24-run C# count experiment, checking fresh C# runs too.

    Payloads and the entire ordered lane always come from fresh C# runs.
    The saved experiment supplies only stream count alternatives: current
    runs need not happen to hit both sides of the same timer boundary.
    """
    reference = model(samples)
    saved = json.loads((Path(__file__).parent/'goldens/periodic-variance.json').read_text())
    assert saved['samples'] == len(saved['sampleHashes']) >= 2
    assert [key for key in reference['keys'] if key] == saved['keys'], 'calibration family set differs'
    choices = [sorted({counts[i] for counts in saved['counts']}) for i in range(len(saved['keys']))]
    alternatives = {(len(reference['ordered']), *counts) for counts in itertools.product(*choices)}
    assert reference['counts'] <= alternatives, 'fresh C# exceeds saved timer-boundary experiment'
    reference['counts'] = alternatives
    return reference


def compare(reference, observation):
    view, trace = lanes(observation)
    assert sorted(view) == reference['keys'], 'periodic family missing or unexpected'
    assert view[0] == reference['ordered'], 'ordered UDP lane differs'
    for key, expected in reference['values'].items():
        for index, actual in enumerate(view[key]):
            assert actual == expected, f'periodic payload differs key={key} message={index}'
    counts = tuple(len(view[key]) for key in reference['keys'])
    assert counts in reference['counts'], f'periodic lane count outside observed C# variance: {counts}'
    return dict(messages=len(trace), counts={str(k):len(v) for k,v in view.items()},
                accounted=len(trace), digest=hashlib.sha256(repr(view).encode()).hexdigest())


def receipt(reference):
    return dict(keys=reference['keys'], counts=sorted(reference['counts']),
                orderedMessages=len(reference['ordered']),
                clocks={str(k):list(v) for k,v in CLOCKS.items()})
