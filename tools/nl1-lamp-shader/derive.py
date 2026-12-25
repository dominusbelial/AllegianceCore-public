#!/usr/bin/env python3
"""NL1: build ModelLamp.ogl.mgfxo from ModelLamp.fx without a shader compiler.

The same way as tools/al1-aleph-shader/derive.py, whose HLSL to GLSL translation this uses. As in tools/fx4-shot-shader, a lamp
carries all its values in its vertices, so that all lamps are one draw call; the scene's depth is read as in
tools/fx3-shield-shader.

    tools/nl1-lamp-shader/derive.py            write the .mgfxo and its .fx.sha256
    tools/nl1-lamp-shader/derive.py --check    fail if the committed files are not what this would write

The vertex shader is written out here; a change of VS in the .fx must be made in both places.
Where mgfxc is installed, scripts/build-shaders.sh compiles ModelLamp.fx instead. --check then no longer applies.
"""
import hashlib
import importlib.util
import pathlib
import re
import struct
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
SOURCE = ROOT / "src/Allegiance.ClientCore.Game/Shaders/ModelLamp.fx"
CONTENT = ROOT / "src/Allegiance.ClientCore.MonoGame/Content/Shaders"
_spec = importlib.util.spec_from_file_location("al1", ROOT / "tools/al1-aleph-shader/derive.py")
al1 = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(al1)
name = al1.name

PRECISION = ["#ifdef GL_ES", "precision highp float;", "precision mediump int;", "#endif", ""]
# (field of VS_OUT, varying, vertex usage (1 colour, 2 texture coordinate), index)
FIELDS = [("Local", "vTexCoord0", 2, 0), ("Place", "vTexCoord1", 2, 1), ("Point", "vTexCoord2", 2, 2),
          ("Light", "vTexCoord3", 2, 3), ("Main", "vFrontColor", 1, 0)]
VECTORS = ["Screen", "Depth", "Texel"]


def compile_effect():
    fx = SOURCE.read_text(encoding="utf-8")
    if re.findall(r"^float4 (\w+);", fx, re.M) != VECTORS:
        raise SystemExit("derive: the parameters of ModelLamp.fx have changed")
    body = fx[fx.index("float Away("):fx.index("float4 PSReal(")]
    entries = re.findall(r"^float4 (PS\w+)\(VS_OUT i, float2 pixel : VPOS\) : COLOR0 \{ return (.*?); \}", fx, re.M)
    techniques = re.findall(r"^technique (\w+) .*?PS_SHADERMODEL (PS\w+)\(\)", fx, re.M)
    varyings = [f"varying vec4 {v};" for _, v, _, _ in FIELDS]
    head = "\n".join(PRECISION + [f"uniform vec4 ps_uniforms_vec4[{len(VECTORS)}];"]
                     + [f"#define {v} ps_uniforms_vec4[{i}]" for i, v in enumerate(VECTORS)]
                     + ["uniform sampler2D ps_s0;", "#define DepthSampler ps_s0"] + varyings
                     + ["float sat(float x) { return clamp(x, 0.0, 1.0); }", ""])
    vertex = "\n".join(PRECISION + ["uniform vec4 vs_uniforms_vec4[4];", "uniform vec4 posFixup;", "attribute vec4 vs_v0;"]
                       + [f"attribute vec4 vs_v{i + 1};" for i in range(len(FIELDS))] + varyings
                       + ["void main()", "{", "\tvec4 p = vec4(vs_v0.xyz, 1.0);"]
                       + [f"\tgl_Position.{c} = dot(p, vs_uniforms_vec4[{i}]);" for i, c in enumerate("xyzw")]
                       + ["\tgl_Position.z = vs_v0.w * gl_Position.w;"]
                       + [f"\t{v} = vs_v{i + 1};" for i, (_, v, _, _) in enumerate(FIELDS)]
                       + ["\tgl_Position.y = gl_Position.y * posFixup.y;",
                          "\tgl_Position.xy += posFixup.zw * gl_Position.ww;",
                          "\tgl_Position.z = gl_Position.z * 2.0 - gl_Position.w;", "}", ""])

    def numeric(label, kind, rows):
        return bytes([kind, 3]) + name(label) + b"\0" + struct.pack("<iBBii", 0, rows, 4, 0, 0) + bytes(rows * 16)

    parameters = [numeric("ViewProj", 2, 4)] + [numeric(v, 1, 1) for v in VECTORS] \
        + [bytes([3, 7]) + name("DepthTexture") + b"\0" + struct.pack("<iBBii", 0, 0, 0, 0, 0)]
    buffers = [name("vs_uniforms_vec4") + struct.pack("<Hi", 64, 1) + struct.pack("<iH", 0, 0),
               name("ps_uniforms_vec4") + struct.pack("<Hi", 16 * len(VECTORS), len(VECTORS))
               + b"".join(struct.pack("<iH", 1 + i, 16 * i) for i in range(len(VECTORS)))]
    # Clamped and nearest (the fields are explained in al1-aleph-shader/derive.py).
    depth = (bytes([0, 0, 0, 1, 1, 1, 1, 255, 255, 255, 255, 1]) + struct.pack("<iif", 4, 0, 0.0) + name("ps_s0")
             + bytes([1 + len(VECTORS)]))

    def shader(is_vertex, entry, code, tail):
        code = code.encode("ascii")
        return bytes([is_vertex]) + name("ModelLamp.fx") + name(entry) + struct.pack("<i", len(code)) + code + tail

    attributes = bytes([1 + len(FIELDS)]) + name("vs_v0") + b"\0\0\0\0" \
        + b"".join(name(f"vs_v{i + 1}") + bytes([usage, index, 0, 0]) for i, (_, _, usage, index) in enumerate(FIELDS))
    shaders = [shader(1, "VS", vertex, b"\0" + bytes([1, 0]) + attributes)]
    index = {}
    for entry, call in entries:
        # Only the functions this entry needs, and the uniforms only where they are read: what the driver removes has no place.
        code = al1.needed(body, call)
        deep = "Away(" in code
        text = head + al1.translate(code) + "\nvoid main()\n{\n\tgl_FragColor = " + al1.translate(call).replace("pixel", "gl_FragCoord.xy") + ";\n}\n"
        for field, varying, _, _ in FIELDS:
            text = text.replace(f"i.{field}", varying)
        index[entry] = len(shaders)
        shaders.append(shader(0, entry, text, (bytes([1]) + depth + bytes([1, 1]) if deep else b"\0\0") + b"\0"))
    passes = [name(t) + struct.pack("<ii", 0, 1) + name("P0") + struct.pack("<iii", 0, 0, index[e]) + bytes(3) for t, e in techniques]

    out = bytearray(b"MGFX\x0b\x00" + bytes(4))
    for section in (buffers, shaders, parameters, passes):
        out += struct.pack("<i", len(section)) + b"".join(section)
    out += b"MGFX"
    # MonoGame caches effects by the key at byte 6.
    out[6:10] = hashlib.sha256(bytes(out[10:])).digest()[:4]
    al1.dw1.load(bytes(out))
    return bytes(out)


def main():
    files = {CONTENT / "ModelLamp.ogl.mgfxo": compile_effect(),
             CONTENT / "ModelLamp.fx.sha256": (hashlib.sha256(SOURCE.read_bytes()).hexdigest() + "\n").encode()}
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
