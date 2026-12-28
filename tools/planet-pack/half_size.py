#!/usr/bin/env python3
"""half_size.py <planets folder> <new folder>: the same planets at half the width and height. Only drops the largest level of each picture,
so nothing is compressed a second time. Adds the project's LICENSE, which the packer asks for."""
import shutil, struct, sys
from pathlib import Path

src, out = map(Path, sys.argv[1:3])
if out.exists(): sys.exit(f"{out} exists already")
total = 0
for path in sorted(src.glob("*/*.dds")):
    data = path.read_bytes()
    height, width = struct.unpack_from("<II", data, 12)
    levels, kind, cube = struct.unpack_from("<I", data, 28)[0], struct.unpack_from("<I", data, 128)[0], struct.unpack_from("<I", data, 136)[0] & 4
    size = lambda w, h: w * h * 2 if kind == 56 else (w + 3) // 4 * ((h + 3) // 4) * (8 if kind == 80 else 16)
    sizes = [size(max(1, width >> i), max(1, height >> i)) for i in range(levels)]
    faces = 6 if cube else 1
    assert len(data) == 148 + faces * sum(sizes), path
    head = bytearray(data[:148])
    struct.pack_into("<IIi", head, 12, height // 2, width // 2, sizes[1])
    struct.pack_into("<I", head, 28, levels - 1)
    body = b"".join(data[148 + f * sum(sizes) + sizes[0]:148 + (f + 1) * sum(sizes)] for f in range(faces))
    to = out / path.parent.name / path.name
    to.parent.mkdir(parents=True, exist_ok=True)
    to.write_bytes(head + body)
    total += len(head) + len(body)
shutil.copyfile(Path(__file__).resolve().parents[2] / "LICENSE", out / "LICENSE")
print(f"{total / 1048576:.0f} MiB in {out}")
