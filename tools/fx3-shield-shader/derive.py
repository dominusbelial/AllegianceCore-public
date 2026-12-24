#!/usr/bin/env python3
"""FX3: build ShieldHit.ogl.mgfxo from ShieldHit.fx without a shader compiler, the way tools/al1-aleph-shader/derive.py does.

    tools/fx3-shield-shader/derive.py            write the .mgfxo and its .fx.sha256
    tools/fx3-shield-shader/derive.py --check    fail if the committed files are not what this would write

The vertex shader is written out here; a change of VS in the .fx must be made in both places.
Where mgfxc is installed, scripts/build-shaders.sh compiles ShieldHit.fx instead. --check then no longer applies.
"""
import hashlib
import importlib.util
import pathlib
import re
import struct
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
SOURCE = ROOT / "src/Allegiance.ClientCore.Game/Shaders/ShieldHit.fx"
CONTENT = ROOT / "src/Allegiance.ClientCore.MonoGame/Content/Shaders"
_spec = importlib.util.spec_from_file_location("al1", ROOT / "tools/al1-aleph-shader/derive.py")
al1 = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(al1)
name = al1.name
VECTORS = ["Eye", "Wave", "Tint", "Screen", "Depth"]
GLES = ["#ifdef GL_ES", "precision highp float;", "precision mediump int;", "#endif", ""]


def compile_effect():
    fx = SOURCE.read_text(encoding="utf-8")
    if re.findall(r"^float4 (\w+);", fx, re.M) != VECTORS:
        raise SystemExit("derive: the parameters of ShieldHit.fx have changed")
    body = fx[fx.index("float Open("):fx.index("float4 PSCells(")]
    entries = re.findall(r"^float4 (PS\w+)\(VS_OUT i, float2 pixel : VPOS\) : COLOR0 \{ return (.*?); \}", fx, re.M)
    techniques = re.findall(r"^technique (\w+) .*?PS_SHADERMODEL (PS\w+)\(\)", fx, re.M)
    head = "\n".join(GLES + [f"uniform vec4 ps_uniforms_vec4[{len(VECTORS)}];"]
                     + [f"#define {v} ps_uniforms_vec4[{i}]" for i, v in enumerate(VECTORS)]
                     + ["uniform sampler2D ps_s0;", "#define NoiseSampler ps_s0", "uniform sampler2D ps_s1;", "#define DepthSampler ps_s1", "varying vec4 vTexCoord0;", ""])
    vertex = "\n".join(GLES + ["uniform vec4 vs_uniforms_vec4[5];", "uniform vec4 posFixup;", "attribute vec4 vs_v0;",
                               "varying vec4 vTexCoord0;", "void main()", "{", "\tfloat angle = vs_v0.z * vs_uniforms_vec4[4].z;",
                               "\tvec4 p = vec4(vs_v0.xy * sin(angle), cos(angle), 1.0);"]
                       + [f"\tgl_Position.{c} = dot(p, vs_uniforms_vec4[{i}]);" for i, c in enumerate("xyzw")]
                       + ["\tvTexCoord0 = vec4(p.xyz, gl_Position.w);", "\tgl_Position.y = gl_Position.y * posFixup.y;",
                          "\tgl_Position.xy += posFixup.zw * gl_Position.ww;",
                          "\tgl_Position.z = gl_Position.z * 2.0 - gl_Position.w;", "}", ""])

    def numeric(label, kind, rows):
        return bytes([kind, 3]) + name(label) + b"\0" + struct.pack("<iBBii", 0, rows, 4, 0, 0) + bytes(rows * 16)

    parameters = [numeric("World", 2, 4)] + [numeric(v, 1, 1) for v in VECTORS] \
        + [bytes([3, 7]) + name(t) + b"\0" + struct.pack("<iBBii", 0, 0, 0, 0, 0) for t in ("NoiseTexture", "DepthTexture")]
    noise, wave = 1 + len(VECTORS), 1 + VECTORS.index("Wave")
    buffers = [name("vs_uniforms_vec4") + struct.pack("<Hi", 80, 2) + struct.pack("<iH", 0, 0) + struct.pack("<iH", wave, 64),
               name("ps_uniforms_vec4") + struct.pack("<Hi", 16 * len(VECTORS), len(VECTORS))
               + b"".join(struct.pack("<iH", 1 + i, 16 * i) for i in range(len(VECTORS)))]
    # Two 2D samplers: wrapped and linear, clamped and nearest (the fields are explained in al1-aleph-shader/derive.py).
    samplers = bytes([2]) + b"".join(
        bytes([0, slot, slot, 1, address, address, address, 255, 255, 255, 255, kind]) + struct.pack("<iif", 4, 0, 0.0)
        + name(f"ps_s{slot}") + bytes([noise + slot]) for slot, address, kind in ((0, 0, 3), (1, 1, 1)))

    def shader(is_vertex, entry, code, tail):
        code = code.encode("ascii")
        return bytes([is_vertex]) + name("ShieldHit.fx") + name(entry) + struct.pack("<i", len(code)) + code + tail

    shaders = [shader(1, "VS", vertex, b"\0" + bytes([1, 0]) + bytes([1]) + name("vs_v0") + b"\0\0\0\0")]
    index = {}
    for entry, call in entries:
        code = head + al1.translate(al1.needed(body, call)) + "\nvoid main()\n{\n\tgl_FragColor = " \
            + al1.translate(call).replace("i.At", "vTexCoord0").replace("pixel", "gl_FragCoord.xy") + ";\n}\n"
        index[entry] = len(shaders)
        shaders.append(shader(0, entry, code, samplers + bytes([1, 1]) + b"\0"))
    passes = [name(t) + struct.pack("<ii", 0, 1) + name("P0") + struct.pack("<iii", 0, 0, index[e]) + bytes(3) for t, e in techniques]

    out = bytearray(b"MGFX\x0b\x00" + bytes(4))
    for section in (buffers, shaders, parameters, passes):
        out += struct.pack("<i", len(section)) + b"".join(section)
    out += b"MGFX"
    out[6:10] = hashlib.sha256(bytes(out[10:])).digest()[:4]   # MonoGame caches effects by this key
    al1.dw1.load(bytes(out))
    return bytes(out)


def main():
    files = {CONTENT / "ShieldHit.ogl.mgfxo": compile_effect(),
             CONTENT / "ShieldHit.fx.sha256": (hashlib.sha256(SOURCE.read_bytes()).hexdigest() + "\n").encode()}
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
