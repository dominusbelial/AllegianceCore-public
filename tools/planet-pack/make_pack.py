#!/usr/bin/env python3
"""SK3B, SK3D: make the planet pack (`planets/` in a remodel pack) from the painted maps of the five worlds.

    make_pack.py MAPS_ROOT REMODEL_PACK_ROOT [--size 1024] [--worlds ember tempest haven rust shatter] [--height bc4|r16]

MAPS_ROOT holds <world>/maps/{color,height,mask,cloud,flow}_{px,nx,py,ny,pz,nz}.{png,jpg} and shatter/maps/ring.png. Written, per world:

    planets/<world>/color.dds    BC7, sRGB        surface colour without clouds
    planets/<world>/height.dds   BC4 or R16       height. Without --height each world gets what it needs (HEIGHT)
    planets/<world>/mask.dds     BC5              R night glow, G water (Haven) or lightning phase (Tempest, Rust); not Shatter
    planets/<world>/cloud.dds    BC5              R cover, G height; not Shatter
    planets/<world>/thin.dds     BC4, half size   high thin cloud, where the world has any
    planets/<world>/flow.dds     BC5              R east, G north, where the world has a flow map
    planets/<world>/rough.dds    BC4              roughness, for the salt of Rust and the glass of Shatter
    planets/shatter/ring.dds     BC5, 8192 x 256  once round, outer edge on top: R covering, G brightness of the rock

Each file but the ring is one cube map: six faces in the order px nx py ny pz nz, each with all mip levels.

The art is private: REMODEL_PACK_ROOT must be outside the repository. Needs numpy and OpenImageIO (pip has both; so does
Blender's Python).
"""
import argparse
import concurrent.futures
import math
import pathlib
import struct

import numpy as np

FACES = ["px", "nx", "py", "ny", "pz", "nz"]
WORLDS = ["ember", "tempest", "haven", "rust", "shatter"]
# Hard light on ground without air shows the steps of 8 bits (PLANETS_SK3D.md).
HEIGHT = {"shatter": "r16"}
DXGI = {"bc7": 99, "bc5": 83, "bc4": 80, "r16": 56}
WEIGHTS = np.array([0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64], np.float32) / 64


def read(folder, name):
    """Six faces, 0..1."""
    import OpenImageIO as oiio
    out = []
    for face in FACES:
        path = next((p for p in (folder / f"{name}_{face}.png", folder / f"{name}_{face}.jpg") if p.exists()), None)
        if path is None:
            return None
        image = oiio.ImageBuf(str(path))
        if image.has_error or image.spec().width != image.spec().height:
            raise SystemExit(f"make_pack: cannot use {path.name}: {image.geterror()}")
        out.append(image.get_pixels(oiio.FLOAT)[:, :, :3])
    return np.stack(out)


def read_ring(path):
    import OpenImageIO as oiio
    image = oiio.ImageBuf(str(path))
    if image.has_error or (image.spec().width, image.spec().height) != (8192, 256):
        raise SystemExit(f"make_pack: cannot use {path.name}: {image.geterror() or 'it is not 8192 x 256'}")
    return image.get_pixels(oiio.FLOAT)[:, :, :2]


def decode(c): return np.where(c <= .04045, c / 12.92, ((c + .055) / 1.055) ** 2.4)
def encode(c): return np.where(c <= .0031308, c * 12.92, 1.055 * np.maximum(c, 0) ** (1 / 2.4) - .055)


def half(a):
    n = a.shape[0] // 2
    return a.reshape(n, 2, n, 2, -1).mean((1, 3))


def blocks(a):
    """4x4 blocks as (count, 16, channels); the smallest levels repeat their edge."""
    h, w = (max(4, n) for n in a.shape[:2])
    a = np.pad(a, ((0, h - a.shape[0]), (0, w - a.shape[1]), (0, 0)), mode="edge")
    return a.reshape(h // 4, 4, w // 4, 4, -1).transpose(0, 2, 1, 3, 4).reshape(-1, 16, a.shape[2]).astype(np.float32)


def bc7(a):
    """Mode 6: one line through the block's colours, 16 steps, 7 bits and a shared last bit per end."""
    points = blocks(np.clip(a, 0, 1) * 255)
    mean = points.mean(1, keepdims=True)
    centred = points - mean
    axis = centred[np.arange(len(points)), np.abs(centred).sum(2).argmax(1)]
    for _ in range(4):
        axis = np.einsum("nij,ni->nj", centred, np.einsum("nij,nj->ni", centred, axis))
        axis /= np.linalg.norm(axis, axis=1, keepdims=True) + 1e-9
    along = np.einsum("nij,nj->ni", centred, axis)
    ends = [mean[:, 0] + axis * along.min(1)[:, None], mean[:, 0] + axis * along.max(1)[:, None]]

    def quantise(ends):
        result = []
        for e in ends:
            tries = []
            for p in (0, 1):
                q = np.clip(np.rint((np.clip(e, 0, 255) - p) / 2), 0, 127)
                tries.append((q, ((q * 2 + p - e) ** 2).sum(1)))
            p = (tries[1][1] < tries[0][1]).astype(np.int64)
            result.append((np.where(p[:, None] == 1, tries[1][0], tries[0][0]).astype(np.int64), p))
        full = [q * 2 + p[:, None] for q, p in result]
        table = np.floor(full[0][:, None] * (1 - WEIGHTS[None, :, None]) + full[1][:, None] * WEIGHTS[None, :, None] + .5)
        miss = ((points[:, :, None] - table[:, None]) ** 2).sum(3)
        index = miss.argmin(2)
        return result, index, np.take_along_axis(miss, index[:, :, None], 2).sum((1, 2))

    best = quantise(ends)
    # One least-squares pass: the best ends for these steps.
    w = WEIGHTS[best[1]]
    aa, bb, ab = ((1 - w) ** 2).sum(1), (w ** 2).sum(1), ((1 - w) * w).sum(1)
    det = aa * bb - ab * ab
    left, right = np.einsum("ni,nij->nj", 1 - w, points), np.einsum("ni,nij->nj", w, points)
    safe = np.where(np.abs(det) < 1e-4, 1, det)[:, None]
    again = quantise([(left * bb[:, None] - right * ab[:, None]) / safe, (right * aa[:, None] - left * ab[:, None]) / safe])
    better = (again[2] < best[2]) & (np.abs(det) >= 1e-4)
    ends = [(np.where(better[:, None], n[0], o[0]), np.where(better, n[1], o[1])) for o, n in zip(best[0], again[0])]
    index = np.where(better[:, None], again[1], best[1])
    swap = index[:, 0] >= 8                       # the first step has an implicit zero top bit
    index[swap] = 15 - index[swap]
    ends = [(np.where(swap[:, None], b[0], a[0]), np.where(swap, b[1], a[1])) for a, b in (ends, ends[::-1])]
    low, high = np.full(len(points), 64, np.uint64), np.zeros(len(points), np.uint64)
    at = 7

    def put(values, width):
        nonlocal at, low, high
        values = values.astype(np.uint64)
        if at < 64:
            low |= values << np.uint64(at)
            if at + width > 64:
                high |= values >> np.uint64(64 - at)
        else:
            high |= values << np.uint64(at - 64)
        at += width
    for c in range(3):
        for e, _ in ends:
            put(e[:, c], 7)
    for _ in ends:
        put(np.full(len(points), 127), 7)        # alpha: not used
    for _, p in ends:
        put(p, 1)
    for i in range(16):
        put(index[:, i], 3 if i == 0 else 4)
    assert at == 128
    return np.stack([low, high], 1).astype("<u8").tobytes()


def bc4_words(channel):
    b = blocks(np.clip(channel, 0, 1)[:, :, None] * 255)[:, :, 0]
    # Ends round outward, so the eight steps between them always hold the block's real range.
    high, low = np.ceil(b.max(1) - 1e-3).astype(np.int64), np.floor(b.min(1) + 1e-3).astype(np.int64)
    step = np.rint((high[:, None] - b) / np.maximum(high - low, 1)[:, None] * 7).astype(np.int64)
    step[high == low] = 0
    index = np.where(step == 0, 0, np.where(step == 7, 1, step + 1)).astype(np.uint64)
    word = high.astype(np.uint64) | low.astype(np.uint64) << np.uint64(8)
    for i in range(16):
        word |= index[:, i] << np.uint64(16 + 3 * i)
    return word.astype("<u8")


def level_bytes(a, form):
    if form == "bc7":
        return bc7(encode(a))
    if form == "r16":
        return np.rint(np.clip(a[:, :, 0], 0, 1) * 65535).astype("<u2").tobytes()
    words = [bc4_words(a[:, :, c]) for c in range(2 if form == "bc5" else 1)]
    return np.stack(words, 1).tobytes()


def half_ring(a):
    """The same for the ring: any shape, and the brightness counts where there is rock."""
    a = np.concatenate([a[:, :, :1], a[:, :, :1] * a[:, :, 1:]], 2)
    for axis in (0, 1):
        if a.shape[axis] > 1:
            a = (a.take(range(0, a.shape[axis], 2), axis) + a.take(range(1, a.shape[axis], 2), axis)) / 2
    return np.concatenate([a[:, :, :1], a[:, :, 1:] / np.maximum(a[:, :, :1], 1e-6)], 2)


def write_dds(path, faces, form):
    """Six faces make a cube map, one makes a plain picture."""
    size, width = faces.shape[1:3]
    levels = int(math.log2(max(size, width))) + 1
    if any(1 << int(math.log2(n)) != n for n in (size, width)):
        raise SystemExit("make_pack: the size must be a power of two")
    cube = len(faces) == 6
    first = len(level_bytes(faces[0], form))
    header = [124, 0xA1007, size, width, first, 0, levels] + [0] * 11
    header += [32, 4, int.from_bytes(b"DX10", "little"), 0, 0, 0, 0, 0, 0x401008, 0xFE00 if cube else 0, 0, 0, 0]
    with open(path, "wb") as out:
        out.write(b"DDS " + struct.pack("<31I", *header) + struct.pack("<5I", DXGI[form], 3, 4 if cube else 0, 1, 0))
        for face in faces:
            for _ in range(levels):
                out.write(level_bytes(face, form))
                if max(face.shape[:2]) > 1:
                    face = half(face) if cube else half_ring(face)
    return path.stat().st_size


def spread(phase, glow):
    """Carry each patch's number outward over the dark around it. The card blends neighbouring texels, and a number blended
    with 0 would belong to another patch."""
    out = phase.copy()
    known = glow > 0
    for _ in range(24):
        for axis, step in ((0, 1), (0, -1), (1, 1), (1, -1)):
            near, near_known = np.roll(out, step, axis), np.roll(known, step, axis)
            edge = [slice(None)] * 2
            edge[axis] = 0 if step == 1 else -1
            near_known[tuple(edge)] = False
            take = near_known & ~known
            out[take] = near[take]
            known = known | take
    return out


def fit(faces, size):
    if faces.shape[1] < size:
        raise SystemExit(f"make_pack: the maps have {faces.shape[1]} texels per face, fewer than {size}")
    while faces.shape[1] > size:
        faces = np.stack([half(f) for f in faces])
    return faces


def world(job):
    source, out, name, size, height_form = job
    maps = source / name / "maps"
    folder = out / "planets" / name
    folder.mkdir(parents=True, exist_ok=True)
    sizes = {}

    def write(label, faces, form):
        sizes[label] = write_dds(folder / f"{label}.dds", faces, form)
    got = {m: read(maps, m) for m in ("color", "height", "mask", "cloud", "flow")}
    airless = name == "shatter"
    for needed in ("color", "height", "mask") if airless else ("color", "height", "mask", "cloud"):
        if got[needed] is None:
            raise SystemExit(f"make_pack: {name} has no complete {needed} map")
    write("color", fit(decode(got["color"]), size), "bc7")
    write("height", fit(got["height"][..., :1], size), height_form or HEIGHT.get(name, "bc4"))
    if name in ("rust", "shatter"):
        write("rough", fit(got["mask"][..., :1], size), "bc4")
    if airless:
        write("ring", read_ring(maps / "ring.png")[None], "bc5")
        return name, sizes
    mask = got["mask"][..., 1:]
    if name in ("tempest", "rust"):
        phase = np.stack([spread(f[:, :, 1], f[:, :, 0]) for f in mask])
        glow = fit(mask[..., :1], size)
        step = phase.shape[1] // size
        mask = np.concatenate([glow, phase[:, ::step, ::step, None]], 3)      # numbers are picked, never averaged
    write("mask", fit(mask, size), "bc5")
    write("cloud", fit(got["cloud"][..., :2], size), "bc5")
    if got["cloud"][..., 2].max() > 0:
        write("thin", fit(got["cloud"][..., 2:], size // 2), "bc4")
    if got["flow"] is not None:
        write("flow", got["flow"][..., :2], "bc5")
    return name, sizes


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("maps_root", type=pathlib.Path)
    ap.add_argument("out", type=pathlib.Path)
    ap.add_argument("--size", type=int, default=1024)
    ap.add_argument("--worlds", nargs="*", default=WORLDS)
    ap.add_argument("--height", choices=["bc4", "r16"])
    a = ap.parse_args()
    if a.out.resolve().is_relative_to(pathlib.Path(__file__).resolve().parents[2]):
        ap.error("the art is private: choose a folder outside the repository")
    jobs = [(a.maps_root, a.out, w, a.size, a.height) for w in a.worlds]
    total = 0
    with concurrent.futures.ProcessPoolExecutor(min(3, len(jobs))) as pool:
        for name, sizes in pool.map(world, jobs):
            total += sum(sizes.values())
            print(f"{name}: " + ", ".join(f"{k} {v / 1048576:.1f}" for k, v in sizes.items()) + f" = {sum(sizes.values()) / 1048576:.1f} MiB")
    print(f"planet pack: {total / 1048576:.1f} MiB in {a.out / 'planets'}")


if __name__ == "__main__":
    main()
