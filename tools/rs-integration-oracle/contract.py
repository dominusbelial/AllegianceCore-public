"""Exact ordered transcript and explicit RNG-count comparison.

Clock origins and ephemeral listener ports are the only variable fields.
No packet, message, repeated event, stream or RNG operation is discarded.
"""
import copy
import itertools
import re
import struct

CLOCKS = {
    7: (14, 18, 'SET_CLUSTER.Ship.Time'),
    35: (8, 12, 'PING.TimeServer'),
    78: (16, 20, 'SINGLE_SHIP_UPDATE.Ship.Time'),
    90: (20, 24, 'SHIP_STATUS.StateTime'),
    176: (12, 16, 'HEAVY_SHIPS_UPDATE.Time'),
}


def crc(data):
    value = 0xffffffff
    for byte in data:
        value ^= byte
        for _ in range(8):
            value = (value >> 1) ^ (0xedb88320 if value & 1 else 0)
    return value or 1


def messages(packet):
    if len(packet) < 8 or struct.unpack_from('<I', packet, len(packet) - 4)[0] != crc(packet[:-4]):
        raise ValueError('outgoing packet CRC invalid')
    offset = 0
    while offset < len(packet) - 4:
        if offset + 4 > len(packet) - 4:
            raise ValueError('truncated message header')
        size, fmid = struct.unpack_from('<HH', packet, offset)
        if size < 4 or offset + size > len(packet) - 4:
            raise ValueError('invalid message envelope')
        yield offset, size, fmid
        offset += size
    if offset != len(packet) - 4:
        raise ValueError('packet tail not accounted for')


def normalize_packet(raw):
    packet = bytearray.fromhex(raw)
    for offset, size, fmid in messages(packet):
        if fmid in CLOCKS:
            begin, end, _ = CLOCKS[fmid]
            if end > size:
                raise ValueError('truncated named clock field')
            packet[offset + begin:offset + end] = bytes(end - begin)
        if fmid == 63:
            begin, length = struct.unpack_from('<HH', packet, offset + 4)
            if begin < 8 or length % 60 or begin + length > size:
                raise ValueError('GAME_OVER_PLAYERS roster envelope')
            for row in range(offset + begin, offset + begin + length, 60):
                packet[row + 56:row + 60] = bytes(4)  # PlayerScore.timePlayed
    struct.pack_into('<I', packet, len(packet) - 4, crc(packet[:-4]))
    return packet.hex()


def normalize(value):
    result = copy.deepcopy(value)
    for connection in result['connections']:
        connection['packets'] = [normalize_packet(packet) for packet in connection['packets']]
    for request in result['requests']:
        if isinstance(request.get('body'), dict):
            for key in ('port', 'udpPort'):
                if key in request['body']:
                    request['body'][key] = '<bound-port>'
    result['console'] = [re.sub(r'\d+ ticks, \d+ overruns', '<ticks> ticks, <overruns> overruns', line)
        for line in result['console']]
    return result


def difference(expected, actual, path='family'):
    if type(expected) is not type(actual):
        result = dict(field=path, expected=expected, actual=actual)
        if '.packets[' in path and (expected is None or actual is None):
            raw = expected if actual is None else actual
            if isinstance(raw, str):
                result.update(fmid=next(messages(bytes.fromhex(raw)))[2], missing='actual' if actual is None else 'expected')
        return result
    if isinstance(expected, dict):
        for key in sorted(expected.keys() | actual.keys()):
            if key not in expected or key not in actual:
                return dict(field=path + '.' + key, expected=expected.get(key), actual=actual.get(key))
            found = difference(expected[key], actual[key], path + '.' + key)
            if found:
                return found
    elif isinstance(expected, list):
        for index, (left, right) in enumerate(itertools.zip_longest(expected, actual)):
            found = difference(left, right, path + '[' + str(index) + ']')
            if found:
                return found
    elif expected != actual:
        result = dict(field=path, expected=expected, actual=actual)
        if '.packets[' in path and isinstance(expected, str) and isinstance(actual, str):
            left, right = bytes.fromhex(expected), bytes.fromhex(actual)
            byte = next((i for i, (a, b) in enumerate(itertools.zip_longest(left, right)) if a != b), 0)
            result['byte'] = byte
            for offset, size, fmid in messages(left):
                if offset <= byte < offset + size:
                    result.update(fmid=fmid, messageByte=byte - offset)
                    if offset + 4 <= len(right) - 4:
                        result['actualFmid'] = struct.unpack_from('<H', right, offset + 2)[0]
                    break
        return result
    return None


def first_divergence(expected, actual):
    found = difference(expected.get('ready'), actual.get('ready'), 'process.ready')
    if found:
        return found
    # Draw positions are a separate contract. Test these first so an extra
    # draw is diagnosed as such even when its resulting values happen to match.
    # Sites differ between languages; operations, arguments, returned bits and
    # per-stream order do not. Ordinals are implicit in the complete arrays.
    def streams(value):
        result = {name: [] for name in value['rng']['total']}
        for draw in value['rng']['draws']:
            result[draw['stream']].append({key: draw[key] for key in ('operation', 'argumentA', 'argumentB', 'bits')})
        if any(len(result[name]) != count for name, count in value['rng']['total'].items()):
            raise ValueError('RNG counts do not account for every draw')
        return result
    left_streams, right_streams = streams(expected), streams(actual)
    found = difference(expected['rng']['total'], actual['rng']['total'], 'rng.total')
    if found:
        return found
    found = difference(left_streams, right_streams, 'rng.draws')
    if found:
        return found
    for index, (left, right) in enumerate(zip(expected['connections'], actual['connections'])):
        found = difference(left['packets'], right['packets'], f'family.connections[{index}].packets')
        if found:
            return found
    left, right = copy.deepcopy(expected), copy.deepcopy(actual)
    left.pop('rng'); right.pop('rng')
    return difference(left, right)
