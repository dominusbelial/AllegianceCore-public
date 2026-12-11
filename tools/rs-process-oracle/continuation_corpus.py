"""RS-H69I public continuation inputs, with no expected simulation results."""
import copy
import json
import struct
from harness import FIXTURES


def write():
    base = json.loads((FIXTURES / 'live-carrier-relaunch.json').read_text())
    rows = []
    raw = (FIXTURES / 'live/wallet.igc').read_bytes()
    offset = 8
    while offset < len(raw):
        kind, size = struct.unpack_from('<hi', raw, offset)
        offset += 6
        row = bytearray(raw[offset:offset + size])
        offset += size
        if kind == 29:
            identity = struct.unpack_from('<h', row, 446)[0]
            if identity == 0:
                struct.pack_into('<h', row, 494, 0x90)
            if identity == 6:
                row[8:22] = b'publicbay\0' + bytes(4)
        rows.append((kind, row))
    body = b''.join(struct.pack('<hi', kind, len(row)) + row for kind, row in rows)
    (FIXTURES / 'live/continuation.igc').write_bytes(struct.pack('<ii', 1, len(body)) + body)
    art = FIXTURES / 'live/continuation-art'
    art.mkdir(exist_ok=True)
    # A 20-unit hull scales the radius-10 model by one. A single inward
    # garage plane admits a radius-5 lander just above z=-6; all data is public.
    (art / 'publicbay.cvh').write_text('10 1 1 1 1\n0\ngarage1A\n0 0 -6\n0 0 -1\n')
    base.update(core='live/continuation.igc', landingArt='live/continuation-art')
    base.pop('actions', None)
    for name in ('inside', 'outside', 'enemy', 'missing', 'reverse', 'far', 'launch', 'twocarriers'):
        value = copy.deepcopy(base)
        if name == 'outside': value['ships'][0]['position'] = [0, 0, -2]
        if name == 'enemy': value['ships'][0]['side'] = 1
        if name == 'missing': value.pop('landingArt')
        if name == 'reverse': value['ships'].reverse()
        if name == 'launch':
            launch_art = FIXTURES / 'live/continuation-launch-art'
            launch_art.mkdir(exist_ok=True)
            (launch_art / 'publicbay.cvh').write_text('10 1 1 1 1\n0\nlaunch1\n0 0 2\n1 0 0\ngarage1A\n0 0 -6\n0 0 -1\n')
            value['landingArt'] = 'live/continuation-launch-art'
        if name == 'twocarriers':
            other = copy.deepcopy(value['ships'][1])
            other['id'] = 902
            other['position'] = [0, 0, -12]
            value['ships'].append(other)
        if name == 'far': value['ships'][0]['position'] = [100, 0, 0]
        (FIXTURES / ('live-carrier-bay-' + name + '.json')).write_text(json.dumps(value, separators=(',', ':')) + '\n')

    travel = json.loads((FIXTURES / 'live-auto-goto.json').read_text())
    travel['ticks'] = [dict(nowBits=struct.pack('>d', (i+1)*.05).hex(), controls=[]) for i in range(400)]
    (FIXTURES / 'live-auto-long-travel.json').write_text(json.dumps(travel, separators=(',', ':')) + '\n')

    pedestal_rows = copy.deepcopy(rows)
    for kind, row in pedestal_rows:
        if kind == 31:
            caps = struct.unpack_from('<h', row, 452)[0]
            struct.pack_into('<h', row, 452, caps | 0x400)
    body = b''.join(struct.pack('<hi', kind, len(row)) + row for kind, row in pedestal_rows)
    (FIXTURES / 'live/side-pedestal.igc').write_bytes(struct.pack('<ii', 1, len(body)) + body)

    side = json.loads((FIXTURES / 'live-session-teams.json').read_text())
    side.update(startedTeams=True, peerEconomy=True)
    side['ships'][1]['side'] = 0
    side['ticks'] = side['ticks'][:10]
    side['attach'].append(dict(peer=43, ship=902))
    for tick in side['ticks']:
        tick['packets'] = []
        tick.pop('attach', None)
    for ship in side['ships']:
        ship['parts'] = [101, 102]
        ship['wallet'] = 100
    from economy_corpus import packet
    side['ticks'][0]['packets'] = [dict(peer=41, hex=packet(struct.pack('<HHhxx', 8, 39, 1)))]
    (FIXTURES / 'live-side-started.json').write_text(json.dumps(side, separators=(',', ':')) + '\n')
    for suffix in ('prices', 'status', 'return', 'nonleader', 'decline', 'flag', 'donors', 'pending', 'pending-decline', 'crew', 'starting', 'outside-flag', 'outside-artifact'):
        value = copy.deepcopy(side)
        if suffix.startswith('outside-'):
            value['ships'][0].update(position=[20000000, 0, 0], flag=-2 if suffix.endswith('-artifact') else 1)
            value['core'] = 'live/side-pedestal.igc'
        if suffix == 'starting': value['missionStage'] = 1
        if suffix == 'donors': value['autoDonate'] = [[901, 900]]
        if suffix == 'crew':
            value['core'] = 'live/wallet.igc'
            value['ships'][0].update(hull=6, station=100, peer=True)
            value['ships'][1].update(station=100, peer=True)
            value['actions'] = [dict(kind='board', ship=901, carrier=900, now=0)]
        if suffix.startswith('pending'):
            value['ticks'][0]['packets'] = [dict(peer=43, hex=packet(struct.pack('<HHh?x', 8, 52, 1, False)))]
            value['ticks'][1]['packets'] = [dict(peer=41, hex=packet(struct.pack('<HHhxx', 8, 39, 1)))]
            value['ticks'][3]['packets'] = [dict(peer=43, hex=packet(struct.pack('<HHhh?xxx', 12, 41, 900, 1, suffix == 'pending')))]
        if suffix == 'flag': value['ships'][0]['flag'] = 1
        if suffix == 'prices': value['core'] = 'live/wallet.igc'
        if suffix == 'status': value['statusGate'] = True
        if suffix == 'return':
            value['ticks'][3]['packets'] = [dict(peer=41, hex=packet(struct.pack('<HHhxx', 8, 39, 0)))]
        if suffix == 'nonleader':
            value['ticks'][0]['packets'] = [dict(peer=42, hex=packet(struct.pack('<HHhxx', 8, 39, 1)))]
        if suffix == 'decline':
            value['ticks'][0]['packets'] = [dict(peer=41, hex=packet(struct.pack('<HHhxx', 8, 39, 5)))]
        (FIXTURES / ('live-side-started-' + suffix + '.json')).write_text(json.dumps(value, separators=(',', ':')) + '\n')


if __name__ == '__main__':
    write()
