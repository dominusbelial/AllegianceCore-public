"""Compare unedited RgbPng.Encode sky captures (RGBA8, filter 0).

Usage: compare.py BEFORE_PNG AFTER_PNG OUTPUT_JSON
"""
import hashlib
import json
from pathlib import Path
import struct
import sys
import zlib


def pixels(path):
    file = path.read_bytes()
    if file[:8] != b'\x89PNG\r\n\x1a\n':
        raise ValueError('Not a PNG capture')
    position, compressed, width, height = 8, bytearray(), None, None
    while position < len(file):
        size, kind = struct.unpack_from('>I4s', file, position)
        chunk = file[position+8:position+8+size]
        crc = struct.unpack_from('>I', file, position+8+size)[0]
        if zlib.crc32(kind + chunk) != crc:
            raise ValueError('Corrupt capture chunk')
        if kind == b'IHDR':
            width, height, depth, color, compression, filtering, interlace = struct.unpack('>2I5B', chunk)
            if (depth, color, compression, filtering, interlace) != (8, 6, 0, 0, 0):
                raise ValueError('Unsupported capture format')
        if kind == b'IDAT':
            compressed.extend(chunk)
        position += size + 12
    raw = zlib.decompress(compressed)
    stride = width * 4
    if len(raw) != (stride+1)*height or any(raw[y*(stride+1)] != 0 for y in range(height)):
        raise ValueError('Expected RgbPng.Encode filter-0 capture')
    return width, height, b''.join(raw[y*(stride+1)+1:(y+1)*(stride+1)] for y in range(height)), file


before, after, output = map(Path, sys.argv[1:])
aw, ah, a, af = pixels(before)
bw, bh, b, bf = pixels(after)
if (aw, ah) != (bw, bh):
    raise SystemExit('Capture dimensions differ')
row = dict(width=aw, height=ah, differingPixels=sum(a[i:i+4] != b[i:i+4] for i in range(0, len(a), 4)),
           maxPerChannelDifference=max(abs(x-y) for x, y in zip(a, b)),
           pngByteEqual=af == bf, beforePngSha256=hashlib.sha256(af).hexdigest(),
           afterPngSha256=hashlib.sha256(bf).hexdigest(), rgbaSha256=hashlib.sha256(a).hexdigest())
output.write_text(json.dumps(row, indent=2) + '\n')
print(json.dumps(row))
if row['differingPixels']:
    raise SystemExit(1)
