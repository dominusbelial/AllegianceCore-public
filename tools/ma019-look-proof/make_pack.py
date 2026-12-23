#!/usr/bin/env python3
"""MA-019 test input: a remodel pack made from local remodel bakes. It is a test pack, not a release.

    make_pack.py BAKED_DIR ARTWORK_DIR OUT_DIR [--hd fig05:1024 cap401:2048] [--models fig05 cap401 ...]

Writes OUT_DIR/<model>.mdl and OUT_DIR/<model>bmp.mdl for every bake that has a classic model (stations and pickups
excluded; --models limits the list), and OUT_DIR/hd (a schema-3 HD pack) for the --hd models. Never point OUT_DIR
into the repository. Needs numpy and OpenImageIO: Blender's bundled Python has both. The encoders come from
tools/dw1-wear-proof/make_pack.py, so the panel seams are the same stand-in grid.
"""
import argparse
import concurrent.futures
import hashlib
import importlib.util
import json
import pathlib
import struct

import numpy as np

spec = importlib.util.spec_from_file_location("dw1", pathlib.Path(__file__).parent.parent / "dw1-wear-proof/make_pack.py")
dw1 = importlib.util.module_from_spec(spec)
spec.loader.exec_module(dw1)
SKIP = ("ss", "acs", "bgrnd", "mis", "wep", "proxexpl", "heavyexp")


def write_texture(path, image):
    """A native RGB565 texture file; row 0 of the image is V = 0."""
    size = image.shape[0]
    c = np.rint(np.clip(image[:, :, :3], 0, 1) * (31, 63, 31)).astype("<u2")
    u = lambda *v: struct.pack(f"<{len(v)}I", *v)
    path.write_bytes(u(0xDEBADF00, 0x10000, 0, 0, 0, 1) + u(0, 9, 0, 7)
                     + u(size, size, size * 2, 16, 0xF800, 0x07E0, 0x001F, 0, 0)
                     + (c[:, :, 0] << 11 | c[:, :, 1] << 5 | c[:, :, 2]).astype("<u2").tobytes())


def convert(job):
    baked, out, model, hd_size = job
    stem, scratch = model + "bmp", out / f".{model}.png"
    meshes, picture = dw1.read_glb(baked / f"{model}.glb", scratch)
    if hd_size:
        seams = dw1.seam_mask(meshes, hd_size)[:, :, None]
    # One atlas, so one mesh: a bake has up to a hundred parts, and each would be a draw call.
    first = np.cumsum([0] + [len(m[0]) for m in meshes])
    meshes = [(*(np.concatenate([m[i] for m in meshes]) for i in range(3)), np.concatenate([m[3] + f for m, f in zip(meshes, first)]))]
    dw1.write_mdl(out / f"{model}.mdl", meshes, stem)
    colour = dw1.oiio.ImageBuf(str(picture)).get_pixels(dw1.oiio.FLOAT)[:, :, :3]
    scratch.unlink()
    write_texture(out / f"{stem}.mdl", colour)
    line = f"{model} triangles {sum(len(m[3]) for m in meshes)} texture {colour.shape[0]}"
    if not hd_size:
        return line, None
    maps = {n: dw1.read_image(baked / f"{model}_{f}.png", hd_size) for n, f in
            (("wear", "wear"), ("normal", "normal"), ("metallic", "metal"), ("roughness", "rough"), ("emission", "emis"))}
    masks = {"basecolor": maps.pop("wear")[:, :, :1], "emission": seams}
    maps["basecolor"] = dw1.box(colour, hd_size)
    folder = out / "hd/textures" / stem
    folder.mkdir(parents=True)
    for n, image in maps.items():
        if n in masks:
            image = np.concatenate([dw1.decode(image), masks[n]], 2)
        dw1.write_dds(folder / f"{n}.dds", image[::-1], n)      # rows are flipped in every pack map
    native = hashlib.sha256((out / f"{stem}.mdl").read_bytes()).hexdigest()
    return line + f" hd {hd_size}", {stem: {"native": {"TextureSha256": native}, "damageAlpha": True}}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("baked", type=pathlib.Path); ap.add_argument("artwork", type=pathlib.Path); ap.add_argument("out", type=pathlib.Path)
    ap.add_argument("--hd", nargs="*", default=[]); ap.add_argument("--models", nargs="*")
    a = ap.parse_args()
    hd = {k: int(v) for k, v in (x.split(":") for x in a.hd)}
    classic = {p.stem.lower() for p in a.artwork.glob("*.mdl")}
    models = a.models or sorted(p.stem for p in a.baked.glob("*.glb") if p.stem.lower() in classic and not p.stem.startswith(SKIP))
    a.out.mkdir(parents=True)
    textures = {}
    with concurrent.futures.ProcessPoolExecutor(4) as pool:
        for line, entry in pool.map(convert, [(a.baked, a.out, m, hd.get(m)) for m in models]):
            print(line, flush=True)
            textures.update(entry or {})
    if textures:
        (a.out / "hd/manifest.json").write_text(json.dumps({"schema": 3, "textures": textures}, indent=1))


if __name__ == "__main__":
    main()
