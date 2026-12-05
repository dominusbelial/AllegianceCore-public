#!/usr/bin/env python3
"""RS-H03 — inspect and compare journal tapes (`RngDraw`/`TimeSample` aware).

    python3 tools/rs-oracle/tapes/check_tape.py dump <tape>
    python3 tools/rs-oracle/tapes/check_tape.py compare <a> <b>

`compare` asserts the two tapes are byte-identical **except** for the
argument/result bytes of a cookie-stream GUID (`Guid.NewGuid()` is OS entropy by
design; a replay serves it from the tape instead of regenerating it). It prints
the GUID-record count and the four masked-exclusion bytes count.
"""
import struct
import sys

MAGIC = b"ALJ1"
OP_GUID = 8
STREAM_NAMES = {1: "mission", 2: "warp", 3: "map", 4: "civ", 5: "goals", 6: "cadence",
                7: "timescale", 8: "cookie", 9: "rotation"}
TIME_NAMES = {0: "monotonic_ticks", 1: "utc_ticks", 2: "sim_seconds", 3: "time_scale",
              4: "monotonic_ms"}


def header_end(data):
    assert data[:4] == MAGIC, "not an ALJ1 tape"
    version, flags = struct.unpack_from("<HH", data, 4)
    pos = 8
    sha_len = data[pos]
    pos += 1
    sha = data[pos:pos + sha_len].decode("ascii", "replace")
    pos += sha_len
    (digest_len,) = struct.unpack_from("<I", data, pos)
    pos += 4
    digest = data[pos:pos + digest_len]
    return pos + digest_len, version, flags, sha, digest


def records(data):
    pos, version, flags, sha, digest = header_end(data)
    while pos + 6 <= len(data):
        (length,) = struct.unpack_from("<I", data, pos)
        (kind,) = struct.unpack_from("<H", data, pos + 4)
        payload = data[pos + 6:pos + 6 + length]
        yield kind, payload, pos
        pos += 6 + length
        if kind == 0x00FF:
            break
    return


def dump(path):
    data = open(path, "rb").read()
    _pos, version, flags, sha, digest = header_end(data)
    kinds = {}
    draws = {}
    times = {}
    for kind, payload, _ in records(data):
        kinds[kind] = kinds.get(kind, 0) + 1
        if kind == 0x0101 and version >= 2:
            tick, stream, site, _ordinal, op, a, b, bits = struct.unpack("<QHHqIqqQ", payload)
            draws[(stream, site, op)] = draws.get((stream, site, op), 0) + 1
        elif kind == 0x0100 and version >= 2:
            tick, source, site, bits = struct.unpack("<QBHq", payload)
            times[(source, site)] = times.get((source, site), 0) + 1
    print(f"file={path} bytes={len(data)} version={version} flags={flags} oracle={sha}")
    print("records=" + ", ".join(f"0x{k:04x}:{v}" for k, v in sorted(kinds.items())))
    for (stream, site, op), count in sorted(draws.items()):
        print(f"  draw stream={stream}({STREAM_NAMES.get(stream, '?')}) site={site} op={op}: {count}")
    for (source, site), count in sorted(times.items()):
        print(f"  time source={source}({TIME_NAMES.get(source, '?')}) site={site}: {count}")


def mask_guids(data):
    copy = bytearray(data)
    masked = 0
    for kind, payload, pos in records(copy):
        if kind == 0x0101 and len(payload) >= 48:
            op = struct.unpack_from("<I", payload, 20)[0]
            if op == OP_GUID:
                start = pos + 6 + 24
                copy[start:start + 24] = bytes(24)
                masked += 1
    return bytes(copy), masked


def compare(a, b):
    left = open(a, "rb").read()
    right = open(b, "rb").read()
    masked_left, guids_left = mask_guids(left)
    masked_right, guids_right = mask_guids(right)
    if len(left) != len(right):
        print(f"DIFFER: length {len(left)} != {len(right)}")
        return 1
    if masked_left != masked_right:
        for i, (x, y) in enumerate(zip(masked_left, masked_right)):
            if x != y:
                print(f"DIFFER: first masked difference at byte {i} (0x{x:02x} != 0x{y:02x})")
                return 1
        print("DIFFER")
        return 1
    print(f"IDENTICAL: {len(left)} bytes, {guids_left} and {guids_right} GUID records masked "
          f"(24 argument/result bytes each)")
    return 0


def main(argv):
    if len(argv) >= 2 and argv[0] == "dump":
        dump(argv[1])
        return 0
    if len(argv) >= 3 and argv[0] == "compare":
        return compare(argv[1], argv[2])
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
