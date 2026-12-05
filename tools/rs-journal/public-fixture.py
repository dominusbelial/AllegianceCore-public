#!/usr/bin/env python3
"""Replace synthetic PeerJoin sources with reserved documentation addresses."""
import struct
import sys
from pathlib import Path


def sanitize(data):
    sha_len = data[8]
    pos = 9 + sha_len
    digest_len = struct.unpack_from("<I", data, pos)[0]
    pos += 4 + digest_len
    result = bytearray(data[:pos])
    while pos < len(data):
        size, kind = struct.unpack_from("<IH", data, pos)
        pos += 6
        payload = data[pos:pos + size]
        if len(payload) != size:
            raise ValueError("incomplete source record")
        pos += size
        if kind == 1:
            peer = struct.unpack_from("<I", payload, 8)[0]
            old_len = struct.unpack_from("<H", payload, 21)[0]
            source = {1: b"192.0.2.1:6073", 2: b"192.0.2.2:6073", 3: b"2001:db8::3"}[peer]
            payload = payload[:21] + struct.pack("<H", len(source)) + source + payload[23 + old_len:]
        result.extend(struct.pack("<IH", len(payload), kind))
        result.extend(payload)
    return result


if __name__ == "__main__":
    Path(sys.argv[2]).write_bytes(sanitize(Path(sys.argv[1]).read_bytes()))
