#!/usr/bin/env python3
"""FX2: derive VolumetricNear.ogl.mgfxo from the committed Volumetric.ogl.mgfxo, without a shader compiler.

An OpenGL .mgfxo holds each shader as GLSL text with a length in front. VolumetricNear.fx differs from Volumetric.fx in
a few expressions of the march, so this rewrites those and leaves everything else as mgfxc compiled it. The
constants come from VolumetricNear.fx. Every rewrite must match exactly once, or the script stops.

    tools/fx2-near-shader/derive.py            write the .mgfxo and its .fx.sha256
    tools/fx2-near-shader/derive.py --check    fail if the committed files are not what this would write

Where mgfxc is installed, scripts/build-shaders.sh compiles VolumetricNear.fx instead. --check then no longer applies.
"""
import hashlib
import pathlib
import re
import struct
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
SOURCE = ROOT / "src/Allegiance.ClientCore.Game/Shaders/VolumetricNear.fx"
CONTENT = ROOT / "src/Allegiance.ClientCore.MonoGame/Content/Shaders"
MARKER = b"#ifdef GL_ES"
LOOK = ("EXTINCTION", "EMISSION", "OCCLUSION", "EROSION", "EDGE", "CRUST", "FOLDS", "CORE", "COOLING", "TAIL_SECONDS")


def rewrite(glsl: str, steps: int, look: dict) -> str:
    def once(pattern: str, replacement: str) -> None:
        nonlocal glsl
        glsl, count = re.subn(pattern, replacement, glsl)
        if count != 1:
            raise SystemExit(f"derive: {count} matches for {pattern!r} in the {steps}-step shader")

    # span -> also keep this step's share of a full diameter
    once(r"(\tps_r1\.w = max\(ps_r0\.x, ps_c9\.x\);\n)",
         rf"\1\tfloat thin = clamp(1.0 - (ps_v4.x - ps_v5.x) / {look['TAIL_SECONDS']}, 0.0, 1.0);\n"
         rf"\tfloat stepShare = thin * thin * ps_r1.w * {look['EDGE']} / (2.0 * ps_v2.x) / {steps:.1f};\n")
    # radCur = r * (0.18 + 0.82 * grow) -> the given radius / EDGE
    once(r"\tps_r0\.y = \(ps_r0\.y \* ps_c11\.z\) \+ ps_c11\.w;\n", f"\tps_r0.y = 1.0 / {look['EDGE']};\n")
    # rad, before the shader reuses its register
    once(r"(\t\tps_r4\.yz = ps_r4\.yy \+ ps_c13\.zw;\n)", r"\t\tfloat rad = ps_r4.y;\n\1")
    # base - (1 - n) * 0.42; ps_r4.w holds 1 - n
    once(r"ps_r4\.y = \(ps_r4\.w \* -ps_c19\.w\) \+ ps_r4\.y;",
         f"float cold = ps_r4.w;\n\t\tps_r4.y = (cold * -{look['EROSION']}) + ps_r4.y;")
    # Ramp(saturate(dens), ...); FOLDS * (0.5 - n) = FOLDS * (cold - 0.5)
    once(r"ps_r4\.z = clamp\(ps_r4\.y, 0\.0, 1\.0\);",
         f"ps_r4.z = clamp({look['CRUST']} * rad + {look['FOLDS']} * (cold - 0.5) + {look['CORE']}, 0.0, 1.0);")
    # acc += col * (...) * dt; ps_r0.x holds cool * 0.85
    once(r"ps_r5\.xyz = \(ps_r5\.xyz \* ps_c13\.yyy\) \+ ps_r2\.yzw;",
         f"ps_r5.xyz = (ps_r5.xyz * ({look['EMISSION']} * (1.0 - {look['COOLING']} * ps_r0.x / 0.85) * stepShare)) + ps_r2.yzw;")
    # trans *= exp(-dens * 3.2 * extScale), as exp2: 1.442695 = log2(e)
    once(r"ps_r4\.y = ps_r4\.y \* ps_c22\.z;",
         f"ps_r4.y = ps_r4.y * (-1.442695 * {look['EXTINCTION']} * stepShare);")
    # alpha = 1 - trans
    once(r"(\tps_r1\.w = -ps_r3\.w \+ ps_c27\.y;\n)", rf"\1\tps_r1.w = ps_r1.w * {look['OCCLUSION']};\n")
    return glsl


def derive() -> bytes:
    data = (CONTENT / "Volumetric.ogl.mgfxo").read_bytes()
    fx = SOURCE.read_text(encoding="utf-8")
    look = {k: re.search(rf"#define {k} ([\d.]+)", fx).group(1) for k in LOOK}
    if data[:4] != b"MGFX":
        raise SystemExit("derive: not an .mgfxo")
    # (offset, length) of each shader text: Minimal, the vertex shader, Low, Med, High, Ultra.
    texts = [(m.start(), struct.unpack("<I", data[m.start() - 4:m.start()])[0]) for m in re.finditer(MARKER, data)]
    if len(texts) != 6:
        raise SystemExit(f"derive: expected 6 shaders, found {len(texts)}")
    def text(i): return data[texts[i][0]:sum(texts[i])].decode("ascii")
    med = rewrite(text(3), 128, look)
    new = {0: rewrite(text(0), 48, look), 2: rewrite(text(2), 64, look), 3: med, 4: med, 5: med}
    out, at = bytearray(), 0
    for i, (start, length) in enumerate(texts):
        glsl = new.get(i, text(i)).encode("ascii")
        out += data[at:start - 4] + struct.pack("<I", len(glsl)) + glsl
        at = start + length
    out += data[at:]
    # MonoGame caches effects by the key at byte 6, so a copy with the old key would load the old shader.
    out[6:10] = hashlib.sha256(bytes(out[10:])).digest()[:4]
    return bytes(out)


def main() -> None:
    files = {
        CONTENT / "VolumetricNear.ogl.mgfxo": derive(),
        CONTENT / "VolumetricNear.fx.sha256": (hashlib.sha256(SOURCE.read_bytes()).hexdigest() + "\n").encode(),
    }
    if "--check" in sys.argv[1:]:
        stale = [p.name for p, want in files.items() if not p.exists() or p.read_bytes() != want]
        if stale:
            raise SystemExit("derive: stale: " + ", ".join(stale))
        print("derive: up to date")
        return
    for path, content in files.items():
        path.write_bytes(content)
        print(f"derive: {path.name} ({len(content)} bytes)")


if __name__ == "__main__":
    main()
