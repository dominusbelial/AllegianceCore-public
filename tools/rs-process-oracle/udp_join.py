"""Packet-preserving ADU2 idle join contracts across independent stream lanes.

Keep every packet in its lane, including duplicate keyed offers. Validate all
CRCs, envelopes, named clocks, per-lane order and multiplicities before
encoding the timer-boundary multiplicity as the C#-observed alternative set.
The raw receive order and actual counts remain in each client observation.
"""
import json
import struct
from pathlib import Path
from periodic_compare import KEYS, CLOCKS


def connection(packets):
    from check import crc
    lanes = {}
    clocks = {}
    for raw in packets:
        packet = bytearray.fromhex(raw)
        assert int.from_bytes(packet[-4:],'little') == crc(packet[:-4]), 'outgoing CRC'
        offset = 0
        keys = set()
        while offset < len(packet)-4:
            length, fmid = struct.unpack_from('<HH',packet,offset)
            assert length >= 4 and offset+length <= len(packet)-4, 'message envelope'
            key = KEYS.get(fmid,0)
            keys.add(key)
            if fmid in CLOCKS:
                begin,end = CLOCKS[fmid]
                assert length >= end, 'clock field truncated'
                stamp = int.from_bytes(packet[offset+begin:offset+end],'little')
                if fmid in (78,176):
                    assert stamp >= clocks.get(key,0), 'UDP lane clock regressed'
                    clocks[key] = stamp
                packet[offset+begin:offset+end] = bytes(end-begin)
            offset += length
        assert offset == len(packet)-4 and len(keys) == 1, 'packet crosses stream lanes'
        struct.pack_into('<I',packet,len(packet)-4,crc(packet[:-4]))
        lanes.setdefault(keys.pop(),[]).append(packet.hex())
    assert sum(map(len,lanes.values())) == len(packets), 'packet accounting'
    saved = json.loads((Path(__file__).parent/'goldens/periodic-variance.json').read_text())
    result = {'ordered':lanes.pop(0,[]),'streams':{}}
    for key, values in sorted(lanes.items()):
        assert key in saved['keys'], f'uncalibrated UDP lane {key}'
        column = saved['keys'].index(key)
        counts = sorted({row[column] for row in saved['counts']})
        assert len(values) in counts, f'UDP lane {key} multiplicity {len(values)} outside C# {counts}'
        assert all(value == values[0] for value in values), f'idle UDP lane {key} changed payload'
        # A counted sequence contract, not a packet filter: every repetition
        # above must carry precisely these complete bytes and CRC.
        result['streams'][str(key)] = {'packet':values[0],'multiplicity':counts}
    return result
