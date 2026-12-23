#!/usr/bin/env python3
"""Contact sheet from the proof's PNGs: sheet.py OUT COLUMNS SHRINK FILE... (row by row; standard library only)."""
import importlib.util
from multiprocessing import Pool
from pathlib import Path
import sys

_spec = importlib.util.spec_from_file_location('aa_images', Path(__file__).parent.parent / 'p1057-aa-images.py')
png = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(png)


def small(job):
    path, n = job
    width, height, rgb = png.read_png(path)
    w, h, stride = width // n, height // n, width * 3
    out = bytearray()
    for y in range(h):
        sums = [0] * (w * 3)
        for row in range(y * n, (y + 1) * n):
            line = rgb[row * stride:row * stride + w * n * 3]
            for channel in range(3):
                for k in range(n):
                    for x, value in enumerate(line[k * 3 + channel::n * 3]):
                        sums[x * 3 + channel] += value
        out.extend(s // (n * n) for s in sums)
    return w, h, out


if __name__ == '__main__':
    out, columns, shrink, files = sys.argv[1], int(sys.argv[2]), int(sys.argv[3]), sys.argv[4:]
    with Pool(8) as pool:
        tiles = pool.map(small, [(f, shrink) for f in files], 1)
    w, h = tiles[0][:2]
    sheet = bytearray()
    for start in range(0, len(tiles), columns):
        row = tiles[start:start + columns]
        for y in range(h):
            for tile in row:
                sheet.extend(tile[2][y * w * 3:(y + 1) * w * 3])
    png.write_png(out, w * columns, h * (len(tiles) // columns), sheet)
