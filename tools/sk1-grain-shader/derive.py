#!/usr/bin/env python3
"""SK1: derive TonemapGrain.ogl.mgfxo from the committed Tonemap.ogl.mgfxo, without a shader compiler.

An OpenGL .mgfxo holds each shader as GLSL text with a length in front. TonemapGrain.fx is Tonemap.fx plus grain at the
end of both pixel shaders, so this adds that line and leaves everything else as mgfxc compiled it.

    tools/sk1-grain-shader/derive.py            write the .mgfxo and its .fx.sha256
    tools/sk1-grain-shader/derive.py --check    fail if the committed files are not what this would write

Where mgfxc is installed, scripts/build-shaders.sh compiles TonemapGrain.fx instead. --check then no longer applies.
"""
import hashlib
import pathlib
import re
import struct
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
SOURCE = ROOT / "src/Allegiance.ClientCore.Game/Shaders/TonemapGrain.fx"
CONTENT = ROOT / "src/Allegiance.ClientCore.MonoGame/Content/Shaders"
GRAIN = ("\tps_oC0.xyz += vec3((fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715)))) - 0.5) / 255.0);\n")


def derive() -> bytes:
    data = (CONTENT / "Tonemap.ogl.mgfxo").read_bytes()
    fx = SOURCE.read_text(encoding="utf-8")
    for constant in ("52.9829189", "0.06711056", "0.00583715"):
        if constant not in fx:
            raise SystemExit(f"derive: TonemapGrain.fx no longer uses {constant}")
    if data[:4] != b"MGFX":
        raise SystemExit("derive: not an .mgfxo")
    out, at, changed = bytearray(), 0, 0
    for match in re.finditer(rb"#ifdef GL_ES", data):
        start = match.start()
        length = struct.unpack("<I", data[start - 4:start])[0]
        glsl = data[start:start + length].decode("ascii")
        if "gl_FragColor" in glsl:
            # Phones: 16-bit floats cannot hold a pixel position precisely enough.
            glsl, precise = re.subn(r"precision mediump float;", "precision highp float;", glsl)
            glsl, grained = re.subn(r"\n}\s*$", lambda end: "\n" + GRAIN + end.group(0)[1:], glsl)
            if (precise, grained) != (1, 1):
                raise SystemExit("derive: a pixel shader does not look as expected")
            changed += 1
        encoded = glsl.encode("ascii")
        out += data[at:start - 4] + struct.pack("<I", len(encoded)) + encoded
        at = start + length
    if changed != 2:
        raise SystemExit(f"derive: expected 2 pixel shaders, found {changed}")
    out += data[at:]
    # MonoGame caches effects by the key at byte 6, so a copy with the old key would load the old shader.
    out[6:10] = hashlib.sha256(bytes(out[10:])).digest()[:4]
    return bytes(out)


def main() -> None:
    files = {
        CONTENT / "TonemapGrain.ogl.mgfxo": derive(),
        CONTENT / "TonemapGrain.fx.sha256": (hashlib.sha256(SOURCE.read_bytes()).hexdigest() + "\n").encode(),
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
