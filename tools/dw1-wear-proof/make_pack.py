#!/usr/bin/env python3
"""DW1 proof input: a small schema-3 HD pack with damage masks, and an artwork overlay with the remodel meshes.

    make_pack.py BAKED_DIR ARTWORK_DIR OUT_DIR fig05=fig05bmp:1024 ss24a=ss24abmp:2048

BAKED_DIR holds the remodel bakes (<model>.glb with its colour map, <model>_wear/_normal/_metal/_rough/_emis.png).
Writes OUT_DIR/pack, OUT_DIR/pack-opaque (the same colours with alpha 1 and no damageAlpha) and OUT_DIR/art.

The bakes have no panel-seam map, so the seam mask is a STAND-IN: thin lines on a regular grid in model space. The
encoders are simple (BC7 mode 5, BC5, BC4). This is test input, not a release pack; tools/hd-pack builds those.
Needs numpy and OpenImageIO; Blender's bundled Python has both.
"""
import hashlib
import json
import math
import pathlib
import struct
import sys

import numpy as np
import OpenImageIO as oiio

TOKEN_END, TOKEN_LIST, TOKEN_APPLY, TOKEN_BINARY, TOKEN_IMPORT = 0, 5, 6, 7, 9
DXGI = {7: 99, 5: 83, 4: 80}


def read_image(path, size):
    pixels = oiio.ImageBuf(str(path)).get_pixels(oiio.FLOAT)[:, :, :3]
    return box(pixels, size)


def box(a, size):
    k = a.shape[0] // size
    return a if k <= 1 else a.reshape(size, k, size, k, -1).mean((1, 3))


def read_glb(path, scratch):
    data = path.read_bytes()
    length = struct.unpack("<I", data[12:16])[0]
    doc, binary = json.loads(data[20:20 + length]), 28 + length

    def view(i):
        v = doc["bufferViews"][i]
        at = binary + v.get("byteOffset", 0)
        return data[at:at + v["byteLength"]]

    def accessor(i, width):
        a = doc["accessors"][i]
        kind = {5126: "<f4", 5125: "<u4", 5123: "<u2"}[a["componentType"]]
        out = np.frombuffer(view(a["bufferView"]), kind, a["count"] * width, a.get("byteOffset", 0))
        return out.reshape(-1, width) if width > 1 else out
    meshes = [(accessor(p["attributes"]["POSITION"], 3), accessor(p["attributes"]["NORMAL"], 3),
               accessor(p["attributes"]["TEXCOORD_0"], 2), accessor(p["indices"], 1).reshape(-1, 3).astype(np.int64))
              for m in doc["meshes"] for p in m["primitives"]]
    scratch.write_bytes(view(doc["images"][0]["bufferView"]))
    return meshes, scratch


def orient_winding(position, normal, tris):
    """Return (tris, flipped, unclear) with native clockwise-seen-from-outside winding.

    The input order is the glb's: glTF defines the front as counter-clockwise, and nothing in this
    script mirrors positions, so the input winding is never mirrored here. Native wants the opposite,
    clockwise seen from outside, so a triangle is flipped when its geometric normal (cross product of
    two edges) agrees with the outward side. The old rule looked at the first corner's normal only,
    which misjudges triangles on sharp edges where that one normal points the wrong way; now the sum
    of the three corner normals decides. When the sum is close to zero (or the triangle degenerate)
    the input's own front counts, so that triangle is turned as well: left alone it would be a hole.
    """
    cross = np.cross(position[tris[:, 1]] - position[tris[:, 0]], position[tris[:, 2]] - position[tris[:, 0]])
    total = normal[tris[:, 0]] + normal[tris[:, 1]] + normal[tris[:, 2]]
    dot = (cross * total).sum(1)
    scale = np.linalg.norm(cross, axis=1) * np.linalg.norm(total, axis=1)
    unclear = (scale <= 0.0) | (np.abs(dot) <= 1e-6 * scale)
    flip = unclear | (dot > 0)
    return np.where(flip[:, None], tris[:, ::-1], tris), int(flip.sum()), int(unclear.sum())


def write_mdl(path, meshes, stem):
    """GroupGeo([TextureGeo(stem, MeshGeo) ...]), the shape native hull files use. Indices are 16-bit."""
    text = lambda s: (s.encode() + b"\0").ljust((len(s) + 4) & ~3, b"\0")
    u = lambda *v: struct.pack(f"<{len(v)}I", *v)
    imports = [(0, "MeshGeo"), (0, "TextureGeo"), (1, stem), (0, "GroupGeo")]
    out = [u(0xDEBADF00, 0x10000, 2, len(imports), 1, 0), text("model"), text(stem)]
    out += [u(ns) + text(label) for ns, label in imports]
    out += [text("object"), u(0)]
    chunks = []
    flipped = unclear = total_tris = 0
    for position, normal, uv, tris in meshes:
        tris, n_flip, n_unclear = orient_winding(position, normal, tris)
        flipped += n_flip
        unclear += n_unclear
        total_tris += len(tris)
        vertices = np.concatenate([position, uv, normal], 1).astype("<f4")
        for start in range(0, len(tris), 21000):
            used, index = np.unique(tris[start:start + 21000], return_inverse=True)
            chunks.append((vertices[used], index.reshape(-1).astype("<u2")))
    out += [u(TOKEN_LIST, len(chunks))]
    for vertices, index in chunks:
        out += [u(TOKEN_IMPORT, 2, TOKEN_IMPORT, 0, TOKEN_BINARY, len(vertices), len(index)), vertices.tobytes(), index.tobytes(),
                u(TOKEN_IMPORT, 1, TOKEN_APPLY, TOKEN_END)]
    out += [u(TOKEN_IMPORT, 3, TOKEN_APPLY, TOKEN_END)]
    print(f"{stem}: {total_tris} triangles, flipped {flipped} to clockwise, {unclear} of them on the input's word (no clear normal)", flush=True)
    path.write_bytes(b"".join(out))


def seam_mask(meshes, size):
    """1 on the lines of a model-space grid, falling to 0 over a few texels."""
    mask = np.zeros((size, size), np.float32)
    everything = np.concatenate([m[0] for m in meshes])
    pitch = (everything.max(0) - everything.min(0)).max() / 14
    for position, normal, uv, tris in meshes:
        for tri in tris:
            p, t, facing = position[tri], uv[tri] * size - 0.5, np.abs(normal[tri[0]])
            lo, hi = np.floor(t.min(0)).astype(int) - 1, np.ceil(t.max(0)).astype(int) + 2
            lo, hi = np.maximum(lo, 0), np.minimum(hi, size)
            area = (t[1, 0] - t[0, 0]) * (t[2, 1] - t[0, 1]) - (t[1, 1] - t[0, 1]) * (t[2, 0] - t[0, 0])
            if abs(area) < 1e-6 or (hi <= lo).any():
                continue
            x, y = np.meshgrid(np.arange(lo[0], hi[0]), np.arange(lo[1], hi[1]))
            b1 = ((x - t[0, 0]) * (t[2, 1] - t[0, 1]) - (y - t[0, 1]) * (t[2, 0] - t[0, 0])) / area
            b2 = ((t[1, 0] - t[0, 0]) * (y - t[0, 1]) - (t[1, 1] - t[0, 1]) * (x - t[0, 0])) / area
            inside = (b1 >= -.02) & (b2 >= -.02) & (b1 + b2 <= 1.02)
            if not inside.any():
                continue
            points = p[0] + b1[..., None] * (p[1] - p[0]) + b2[..., None] * (p[2] - p[0])
            away = np.abs((points / pitch + 0.5) % 1 - 0.5) * pitch
            away[..., facing > 0.75] = np.inf   # a plane parallel to the face is not a line on it
            line = np.clip(1.6 - away.min(-1) / (pitch * 0.03), 0, 1)
            part = mask[lo[1]:hi[1], lo[0]:hi[0]]
            part[inside] = np.maximum(part[inside], line[inside])
    return mask


def blocks(a):
    h, w = a.shape[:2]
    a = np.pad(a, ((0, -h % 4), (0, -w % 4), (0, 0)), mode="edge")
    h, w = a.shape[:2]
    return a.reshape(h // 4, 4, w // 4, 4, -1).swapaxes(1, 2).reshape(-1, 16, a.shape[2])


def bc7(a):
    """Mode 5: colour and alpha each have their own endpoints and 2-bit indices."""
    b = blocks(np.clip(a, 0, 1) * 255)
    bits = np.zeros((len(b), 128), np.uint8)
    at = 0

    def put(values, width):
        nonlocal at
        for i in range(width):
            bits[:, at] = (values >> i) & 1
            at += 1
    weights = np.array([0, 21, 43, 64])

    def fit(points, width):
        mean = points.mean(1, keepdims=True)
        centred = points - mean
        axis = centred[np.arange(len(points)), np.abs(centred).sum(2).argmax(1)]
        for _ in range(3):
            axis = np.einsum("nij,ni->nj", centred, np.einsum("nij,nj->ni", centred, axis))
            axis /= np.linalg.norm(axis, axis=1, keepdims=True) + 1e-9
        along = np.einsum("nij,nj->ni", centred, axis)
        ends = [np.clip(mean[:, 0] + axis * along.min(1)[:, None], 0, 255), np.clip(mean[:, 0] + axis * along.max(1)[:, None], 0, 255)]
        top = (1 << width) - 1
        ends = [np.rint(e / 255 * top).astype(np.int64) for e in ends]

        def full(e): return (e << 1 | e >> 6) if width == 7 else e
        table = ((64 - weights)[None, :, None] * full(ends[0])[:, None] + weights[None, :, None] * full(ends[1])[:, None] + 32) >> 6
        index = ((points[:, :, None] - table[:, None]) ** 2).sum(3).argmin(2)
        swap = index[:, 0] >= 2                 # the first index has an implicit zero top bit
        index[swap] = 3 - index[swap]
        ends = [np.where(swap[:, None], ends[1], ends[0]), np.where(swap[:, None], ends[0], ends[1])]
        return ends, index
    colour, colour_index = fit(b[:, :, :3], 7)
    alpha, alpha_index = fit(b[:, :, 3:], 8)
    put(np.full(len(b), 32), 6)
    put(np.zeros(len(b), np.int64), 2)
    for c in range(3):
        for e in colour:
            put(e[:, c], 7)
    for e in alpha:
        put(e[:, 0], 8)
    for index in (colour_index, alpha_index):
        for i in range(16):
            put(index[:, i], 1 if i == 0 else 2)
    assert at == 128
    return np.packbits(bits, axis=1, bitorder="little").tobytes()


def bc4_blocks(channel):
    b = blocks(np.clip(channel, 0, 1)[:, :, None] * 255)[:, :, 0]
    high, low = np.rint(b.max(1)).astype(np.int64), np.rint(b.min(1)).astype(np.int64)
    step = np.rint((high[:, None] - b) / np.maximum(high - low, 1)[:, None] * 7).astype(np.int64)
    step[high == low] = 0
    index = np.where(step == 0, 0, np.where(step == 7, 1, step + 1)).astype(np.uint64)
    word = high.astype(np.uint64) | low.astype(np.uint64) << np.uint64(8)
    for i in range(16):
        word |= index[:, i] << np.uint64(16 + 3 * i)
    return word.astype("<u8")


def write_dds(path, image, name):
    """image: linear light for colours, 0..1 data otherwise. Alpha is always plain data."""
    bc = {"basecolor": 7, "emission": 7, "normal": 5}.get(name, 4)
    size = image.shape[0]
    levels = int(math.log2(size)) + 1
    header = [124, 0xA1007, size, size, (size // 4) ** 2 * (8 if bc == 4 else 16), 0, levels] + [0] * 11
    header += [32, 4, int.from_bytes(b"DX10", "little"), 0, 0, 0, 0, 0, 0x401008, 0, 0, 0, 0]
    out = [b"DDS " + struct.pack("<31I", *header) + struct.pack("<5I", DXGI[bc], 3, 0, 1, 0)]
    for level in range(levels):
        if level:
            image = box(image, image.shape[0] // 2)
        if bc == 7:
            out.append(bc7(np.concatenate([encode(image[:, :, :3]), image[:, :, 3:]], 2)))
        elif bc == 5:
            n = image[:, :, :3] * 2 - 1
            n = n / np.maximum(np.linalg.norm(n, axis=2, keepdims=True), 1e-6) * .5 + .5
            out.append(np.stack([bc4_blocks(n[:, :, 0]), bc4_blocks(n[:, :, 1])], 1).tobytes())
        else:
            out.append(bc4_blocks(image[:, :, 0]).tobytes())
    path.write_bytes(b"".join(out))


def decode(c): return np.where(c <= .04045, c / 12.92, ((c + .055) / 1.055) ** 2.4)
def encode(c): return np.where(c <= .0031308, c * 12.92, 1.055 * np.maximum(c, 0) ** (1 / 2.4) - .055)


def main():
    baked, artwork, out = map(pathlib.Path, sys.argv[1:4])
    art = out / "art"
    art.mkdir(parents=True)
    remade = {a.split("=")[0].lower() + ".mdl" for a in sys.argv[4:]}
    for entry in artwork.iterdir():
        if entry.name.lower() not in remade:
            (art / entry.name).symlink_to(entry)
    textures = {}
    for spec in sys.argv[4:]:
        model, rest = spec.split("=")
        stem, size = rest.split(":")
        size = int(size)
        meshes, picture = read_glb(baked / f"{model}.glb", out / "colour.png")
        write_mdl(art / f"{model}.mdl", meshes, stem)
        maps = {n: read_image(baked / f"{model}_{f}.png", size) for n, f in
                (("wear", "wear"), ("normal", "normal"), ("metallic", "metal"), ("roughness", "rough"), ("emission", "emis"))}
        wear, seams = maps.pop("wear")[:, :, :1], seam_mask(meshes, size)[:, :, None]
        maps["basecolor"] = read_image(picture, size)
        for n in ("basecolor", "emission"):
            maps[n] = decode(maps[n])
        for pack, masks in (("pack", {"basecolor": wear, "emission": seams}), ("pack-opaque", {})):
            folder = out / pack / "textures" / stem
            folder.mkdir(parents=True)
            for n, image in maps.items():
                if n in ("basecolor", "emission"):
                    image = np.concatenate([image, masks.get(n, np.ones_like(wear))], 2)
                write_dds(folder / f"{n}.dds", image[::-1], n)      # rows are flipped in every pack map
        native = next(p for p in artwork.iterdir() if p.name.lower() == stem + ".mdl")
        textures[stem] = {"native": {"TextureSha256": hashlib.sha256(native.read_bytes()).hexdigest()}}
        print(model, stem, size, "triangles", sum(len(m[3]) for m in meshes), "seam coverage %.3f" % seams.mean(), flush=True)
    (out / "colour.png").unlink()
    for pack, extra in (("pack", {"damageAlpha": True}), ("pack-opaque", {})):
        manifest = {"schema": 3, "textures": {s: {**v, **extra} for s, v in textures.items()}}
        (out / pack / "manifest.json").write_text(json.dumps(manifest, indent=1))


if __name__ == "__main__":
    main()
