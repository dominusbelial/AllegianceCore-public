#!/usr/bin/env python3
"""AS2 test input: a remodel pack (MA-019's folder format) made from remodelled asteroids. A test pack, not a release.

    make_pack.py ROCKS_DIR OUT_DIR [--size 2048] [--rocks bgrnd03 bgrnd05 ...]

ROCKS_DIR holds <rock>.glb (close mesh), <rock>_lod.glb (distance mesh, same texture coordinates) and
<rock>_colour/_normal/_rough/_ao.png. Writes, for every rock:

    <rock>.mdl, <rock>_lod.mdl     the two meshes
    <rock>bmp.mdl                  the colour at 1024 pixels, for HD textures off
    hd/textures/<rock>bmp/*.dds    the HD maps at --size, with all mips

The HD material has no slot for ambient occlusion, and rock has no metal, so the metallic map carries the
occlusion: with AmbientMetalFloor 0 the shader multiplies the ambient light by 1 - metallic. The material tuning
in hd/manifest.json sets that up and uses the roughness map as it is.

The art is private: OUT_DIR must be outside the repository. Needs numpy and OpenImageIO (pip has both; so does
Blender's Python). The encoders are the simple ones of tools/dw1-wear-proof/make_pack.py.
"""
import argparse
import concurrent.futures
import hashlib
import importlib.util
import json
import pathlib

import numpy as np

HERE = pathlib.Path(__file__).resolve().parent


def load(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


ma019 = load("ma019", HERE.parent / "ma019-look-proof/make_pack.py")
dw1 = ma019.dw1
TUNING = {"AmbientMetalFloor": 0, "MetallicGain": 1, "MetallicDeadband": 0, "MetallicMin": 0, "MetallicMax": 1, "EnvSheen": 0,
          "RoughnessScale": 1, "RoughnessBias": 0, "RoughnessMin": 0.15, "RoughnessMax": 1}


def convert(job):
    source, out, rock, size = job
    stem, scratch = rock + "bmp", out / f".{rock}.png"
    triangles = []
    for name in (rock, rock + "_lod"):
        meshes, _ = dw1.read_glb(source / f"{name}.glb", scratch)
        dw1.write_mdl(out / f"{name}.mdl", meshes, stem)
        triangles.append(sum(len(m[3]) for m in meshes))
    scratch.unlink()
    linear = dw1.decode(dw1.read_image(source / f"{rock}_colour.png", size))
    ma019.write_texture(out / f"{stem}.mdl", dw1.encode(dw1.box(linear, 1024)))
    solid = lambda n, value: np.full((n, n, 1), value, np.float32)
    maps = {
        "basecolor": np.concatenate([linear, solid(size, 1)], 2),
        "normal": dw1.read_image(source / f"{rock}_normal.png", size),
        "metallic": 1 - dw1.read_image(source / f"{rock}_ao.png", size)[:, :, :1],
        "roughness": dw1.read_image(source / f"{rock}_rough.png", size)[:, :, :1],
        "emission": np.concatenate([solid(4, 0)] * 3 + [solid(4, 1)], 2),
    }
    folder = out / "hd/textures" / stem
    folder.mkdir(parents=True)
    for name, image in maps.items():
        dw1.write_dds(folder / f"{name}.dds", image[::-1], name)      # rows are flipped in every pack map
    digest = hashlib.sha256((out / f"{stem}.mdl").read_bytes()).hexdigest()
    return stem, digest, f"{rock}: {triangles[0]} and {triangles[1]} triangles, mean occlusion {maps['metallic'].mean():.2f}"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("rocks_dir", type=pathlib.Path)
    ap.add_argument("out", type=pathlib.Path)
    ap.add_argument("--size", type=int, default=2048)
    ap.add_argument("--rocks", nargs="*")
    a = ap.parse_args()
    if a.out.resolve().is_relative_to(HERE.parent.parent):
        ap.error("the art is private: choose a folder outside the repository")
    rocks = a.rocks or sorted(p.stem.removesuffix("_lod") for p in a.rocks_dir.glob("bgrnd*_lod.glb"))
    a.out.mkdir(parents=True)
    textures = {}
    with concurrent.futures.ProcessPoolExecutor(3) as pool:
        for stem, digest, line in pool.map(convert, [(a.rocks_dir, a.out, r, a.size) for r in rocks]):
            print(line, flush=True)
            textures[stem] = {"native": {"TextureSha256": digest}}
    manifest = {"schema": 3, "textures": textures, "materialTuning": {stem: TUNING for stem in textures}}
    (a.out / "hd/manifest.json").write_text(json.dumps(manifest, indent=1))


if __name__ == "__main__":
    main()
