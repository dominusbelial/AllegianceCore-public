#!/usr/bin/env python3
"""AL1: build AlephLook.ogl.mgfxo from AlephLook.fx without a shader compiler.

An OpenGL .mgfxo is a small container around GLSL text (the format is read in tools/dw1-worn-shader/derive.py). This
translates the HLSL functions of AlephLook.fx to GLSL and writes the whole container.

    tools/al1-aleph-shader/derive.py            write the .mgfxo and its .fx.sha256
    tools/al1-aleph-shader/derive.py --check    fail if the committed files are not what this would write

Where mgfxc is installed, scripts/build-shaders.sh compiles AlephLook.fx instead. --check then no longer applies.
"""
import hashlib
import importlib.util
import pathlib
import re
import struct
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
SOURCE = ROOT / "src/Allegiance.ClientCore.Game/Shaders/AlephLook.fx"
CONTENT = ROOT / "src/Allegiance.ClientCore.MonoGame/Content/Shaders"
_spec = importlib.util.spec_from_file_location("dw1", ROOT / "tools/dw1-worn-shader/derive.py")
dw1 = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(dw1)
name = dw1.name

WORDS = {"float2": "vec2", "float3": "vec3", "float4": "vec4", "lerp": "mix", "tex2D": "texture2D", "texCUBE": "textureCube",
         "atan2": "atan", "saturate": "sat", "frac": "fract", "near": "nearby", "flat": "flat_", "far": "farther"}


def translate(hlsl):
    text = re.sub(r"//[^\n]*", "", hlsl)
    for a, b in WORDS.items():
        text = re.sub(rf"\b{a}\b", b, text)
    return text


def compile_effect():
    fx = SOURCE.read_text(encoding="utf-8")
    vectors = re.findall(r"^float4 (\w+);", fx, re.M)
    body = fx[fx.index("float4 Noise("):fx.index("float4 PSWell(")]
    entries = re.findall(r"^float4 (PS\w+)\(VS_OUT i\) : COLOR0 \{ return (.*?); \}", fx, re.M)
    techniques = re.findall(r"^technique (\w+) .*?PS_SHADERMODEL (PS\w+)\(\)", fx, re.M)
    head = "\n".join(["#ifdef GL_ES", "precision highp float;", "precision mediump int;", "#endif", "",
                      f"uniform vec4 ps_uniforms_vec4[{len(vectors)}];"]
                     + [f"#define {v} ps_uniforms_vec4[{i}]" for i, v in enumerate(vectors)]
                     + ["uniform sampler2D ps_s0;", "#define NoiseSampler ps_s0", "uniform samplerCube ps_s1;",
                        "#define SkySampler ps_s1", "varying vec4 vTexCoord0;",
                        "float sat(float x) { return clamp(x, 0.0, 1.0); }", ""])
    vertex = "\n".join(["#ifdef GL_ES", "precision highp float;", "precision mediump int;", "#endif", "",
                        "uniform vec4 vs_uniforms_vec4[4];", "uniform vec4 posFixup;", "attribute vec4 vs_v0;",
                        "varying vec4 vTexCoord0;", "void main()", "{", "\tvec4 p = vec4(vs_v0.xyz, 1.0);"]
                       + [f"\tgl_Position.{c} = dot(p, vs_uniforms_vec4[{i}]);" for i, c in enumerate("xyzw")]
                       + ["\tvTexCoord0 = p;", "\tgl_Position.y = gl_Position.y * posFixup.y;",
                          "\tgl_Position.xy += posFixup.zw * gl_Position.ww;",
                          "\tgl_Position.z = gl_Position.z * 2.0 - gl_Position.w;", "}", ""])

    # Parameters: ViewProj, the vectors, the two textures.
    def numeric(label, kind, rows):
        return bytes([kind, 3]) + name(label) + b"\0" + struct.pack("<iBBii", 0, rows, 4, 0, 0) + bytes(rows * 16)

    def texture(label, kind):
        return bytes([3, kind]) + name(label) + b"\0" + struct.pack("<iBBii", 0, 0, 0, 0, 0)

    parameters = [numeric("ViewProj", 2, 4)] + [numeric(v, 1, 1) for v in vectors] + [texture("NoiseTexture", 7), texture("SkyTexture", 9)]
    noise, sky = 1 + len(vectors), 2 + len(vectors)
    buffers = [name("vs_uniforms_vec4") + struct.pack("<Hi", 64, 1) + struct.pack("<iH", 0, 0),
               name("ps_uniforms_vec4") + struct.pack("<Hi", 16 * len(vectors), len(vectors))
               + b"".join(struct.pack("<iH", 1 + i, 16 * i) for i in range(len(vectors)))]

    # Sampler state: address modes (wrap 0, clamp 1), white border, filter 3 = linear with one level, then the anisotropy
    # and level limits mgfxc writes.
    def sampler(kind, slot, address, uniform, parameter):
        return (bytes([kind, slot, slot, 1, address, address, address, 255, 255, 255, 255, 3]) + struct.pack("<iif", 4, 0, 0.0)
                + name(uniform) + bytes([parameter]))

    samplers = bytes([2]) + sampler(0, 0, 0, "ps_s0", noise) + sampler(1, 1, 1, "ps_s1", sky)

    def shader(is_vertex, entry, code, tail):
        code = code.encode("ascii")
        return bytes([is_vertex]) + name("AlephLook.fx") + name(entry) + struct.pack("<i", len(code)) + code + tail

    shaders = [shader(1, "VS", vertex, b"\0" + bytes([1, 0]) + bytes([1]) + name("vs_v0") + b"\0\0\0\0")]
    index = {}
    for entry, call in entries:
        # Only the functions this entry needs: every shader is compiled by the player's driver at start-up.
        code = head + translate(needed(body, call)) + "\nvoid main()\n{\n\tgl_FragColor = " \
            + translate(call).replace("i.Ray", "vTexCoord0") + ";\n}\n"
        index[entry] = len(shaders)
        shaders.append(shader(0, entry, code, samplers + bytes([1, 1]) + b"\0"))
    passes = [name(t) + struct.pack("<ii", 0, 1) + name("P0") + struct.pack("<iii", 0, 0, index[e]) + bytes(3) for t, e in techniques]

    out = bytearray(b"MGFX\x0b\x00" + bytes(4))
    for section in (buffers, shaders, parameters, passes):
        out += struct.pack("<i", len(section)) + b"".join(section)
    out += b"MGFX"
    # MonoGame caches effects by the key at byte 6.
    out[6:10] = hashlib.sha256(bytes(out[10:])).digest()[:4]
    dw1.load(bytes(out))
    return bytes(out)


def needed(body, call):
    """The functions of body that call reaches, in source order."""
    found = {}
    for m in re.finditer(r"^float[234]? (\w+)\([^)]*\)\s*\{", body, re.M):
        depth, at = 1, m.end()
        while depth:
            depth += (body[at] == "{") - (body[at] == "}")
            at += 1
        found[m.group(1)] = body[m.start():at]
    want, queue = set(), [call]
    while queue:
        text = queue.pop()
        for f in found:
            if f not in want and re.search(rf"\b{f}\(", text):
                want.add(f)
                queue.append(found[f])
    return "\n".join(code for f, code in found.items() if f in want)


def main():
    files = {CONTENT / "AlephLook.ogl.mgfxo": compile_effect(),
             CONTENT / "AlephLook.fx.sha256": (hashlib.sha256(SOURCE.read_bytes()).hexdigest() + "\n").encode()}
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
