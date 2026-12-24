#!/usr/bin/env python3
"""SK3B: build Planet.ogl.mgfxo from Planet.fx without a shader compiler.

An OpenGL .mgfxo is a small container around GLSL text (the format is read in tools/dw1-worn-shader/derive.py). This
translates the HLSL functions of Planet.fx to GLSL and writes the whole container, as tools/al1-aleph-shader/derive.py does.

    tools/planet-shader/derive.py            write the .mgfxo and its .fx.sha256
    tools/planet-shader/derive.py --check    fail if the committed files are not what this would write

Planet.fx has not been through mgfxc yet: it needs reads at a chosen mip level (GL_ARB_shader_texture_lod here). Where mgfxc is
installed, scripts/build-shaders.sh compiles Planet.fx instead. --check then no longer applies.
"""
import hashlib
import importlib.util
import pathlib
import re
import struct
import sys

sys.dont_write_bytecode = True
ROOT = pathlib.Path(__file__).resolve().parents[2]
SOURCE = ROOT / "src/Allegiance.ClientCore.Game/Shaders/Planet.fx"
CONTENT = ROOT / "src/Allegiance.ClientCore.MonoGame/Content/Shaders"
_spec = importlib.util.spec_from_file_location("dw1", ROOT / "tools/dw1-worn-shader/derive.py")
dw1 = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(dw1)
name = dw1.name

WORDS = {"float2": "vec2", "float3": "vec3", "float4": "vec4", "lerp": "mix", "saturate": "sat", "frac": "fract"}
PRECISION = ["#ifdef GL_ES", "precision highp float;", "precision mediump int;", "#endif", ""]
LOD = ["#ifdef GL_ES", "#extension GL_EXT_shader_texture_lod : enable", "#define ReadCube textureCubeLodEXT", "#else",
       "#extension GL_ARB_shader_texture_lod : enable", "#define ReadCube textureCubeLod", "#endif"]


def translate(hlsl):
    text = re.sub(r"//[^\n]*", "", hlsl)
    for a, b in WORDS.items():
        text = re.sub(rf"\b{a}\b", b, text)
    return re.sub(r"\n\s*\n+", "\n", cube_reads(text))


def cube_reads(text):
    """texCUBElod(S, vec4(direction, level)) -> ReadCube(S, direction, level)"""
    word = "texCUBElod("
    while (start := text.find(word)) >= 0:
        depth, at = 1, start + len(word)
        while depth:
            depth += (text[at] == "(") - (text[at] == ")")
            at += 1
        sampler, place = text[start + len(word):at - 1].split(", ", 1)
        if not (place.startswith("vec4(") and place.endswith(")")):
            raise SystemExit("derive: unexpected texCUBElod")
        text = text[:start] + f"ReadCube({sampler}, {place[5:-1]})" + text[at:]
    return text


def compile_effect():
    fx = SOURCE.read_text(encoding="utf-8")
    vectors = re.findall(r"^float4 (\w+);", fx, re.M)
    cubes = re.findall(r"^samplerCUBE (\w+) = sampler_state \{ Texture = <(\w+)>", fx, re.M)
    body = fx[fx.index("float3 Moved("):fx.index("float4 PSEmber(")]
    entries = re.findall(r"^float4 (PS\w+)\(VS_OUT i\) : COLOR0 \{ return (.*?); \}", fx, re.M)
    techniques = re.findall(r"^technique (\w+) .*?PS_SHADERMODEL (PS\w+)\(\)", fx, re.M)
    head = "\n".join(LOD + PRECISION + [f"uniform vec4 ps_uniforms_vec4[{len(vectors)}];"]
                     + [f"#define {v} ps_uniforms_vec4[{i}]" for i, v in enumerate(vectors)]
                     + [line for i, (s, _) in enumerate(cubes) for line in (f"uniform samplerCube ps_s{i};", f"#define {s} ps_s{i}")]
                     + ["varying vec4 vTexCoord0;", "float sat(float x) { return clamp(x, 0.0, 1.0); }", ""])
    vertex = "\n".join(PRECISION + ["uniform vec4 vs_uniforms_vec4[4];", "uniform vec4 posFixup;", "attribute vec4 vs_v0;",
                                    "attribute vec4 vs_v1;", "varying vec4 vTexCoord0;", "void main()", "{", "\tvec4 p = vec4(vs_v0.xyz, 1.0);"]
                       + [f"\tgl_Position.{c} = dot(p, vs_uniforms_vec4[{i}]);" for i, c in enumerate("xyzw")]
                       + ["\tvTexCoord0 = vec4(vs_v1.xyz, 1.0);", "\tgl_Position.y = gl_Position.y * posFixup.y;",
                          "\tgl_Position.xy += posFixup.zw * gl_Position.ww;",
                          "\tgl_Position.z = gl_Position.z * 2.0 - gl_Position.w;", "}", ""])

    # Parameters: ViewProj, the vectors, the cube maps.
    def numeric(label, kind, rows):
        return bytes([kind, 3]) + name(label) + b"\0" + struct.pack("<iBBii", 0, rows, 4, 0, 0) + bytes(rows * 16)

    def texture(label):
        return bytes([3, 9]) + name(label) + b"\0" + struct.pack("<iBBii", 0, 0, 0, 0, 0)

    parameters = [numeric("ViewProj", 2, 4)] + [numeric(v, 1, 1) for v in vectors] + [texture(t) for _, t in cubes]
    buffers = [name("vs_uniforms_vec4") + struct.pack("<Hi", 64, 1) + struct.pack("<iH", 0, 0),
               name("ps_uniforms_vec4") + struct.pack("<Hi", 16 * len(vectors), len(vectors))
               + b"".join(struct.pack("<iH", 1 + i, 16 * i) for i in range(len(vectors)))]
    # Sampler state: a cube map, clamped, linear in and between the mip levels.
    samplers = bytes([len(cubes)]) + b"".join(
        bytes([1, i, i, 1, 1, 1, 1, 255, 255, 255, 255, 0]) + struct.pack("<iif", 4, 0, 0.0) + name(f"ps_s{i}") + bytes([1 + len(vectors) + i])
        for i in range(len(cubes)))

    def shader(is_vertex, entry, code, tail):
        code = code.encode("ascii")
        return bytes([is_vertex]) + name("Planet.fx") + name(entry) + struct.pack("<i", len(code)) + code + tail

    # Vertex attributes: name, usage (0 position, 2 texture coordinate), index, location.
    attributes = bytes([2]) + name("vs_v0") + b"\0\0\0\0" + name("vs_v1") + b"\x02\0\0\0"
    shaders = [shader(1, "VS", vertex, b"\0" + bytes([1, 0]) + attributes)]
    index, code = {}, head + translate(body)
    for entry, call in entries:
        main = "\nvoid main()\n{\n\tgl_FragColor = " + translate(call).replace("i.Ray", "vTexCoord0") + ";\n}\n"
        index[entry] = len(shaders)
        shaders.append(shader(0, entry, code + main, samplers + bytes([1, 1]) + b"\0"))
    passes = [name(t) + struct.pack("<ii", 0, 1) + name("P0") + struct.pack("<iii", 0, 0, index[e]) + bytes(3) for t, e in techniques]

    out = bytearray(b"MGFX\x0b\x00" + bytes(4))
    for section in (buffers, shaders, parameters, passes):
        out += struct.pack("<i", len(section)) + b"".join(section)
    out += b"MGFX"
    # MonoGame caches effects by the key at byte 6.
    out[6:10] = hashlib.sha256(bytes(out[10:])).digest()[:4]
    dw1.load(bytes(out))
    return bytes(out)


def main():
    files = {CONTENT / "Planet.ogl.mgfxo": compile_effect(),
             CONTENT / "Planet.fx.sha256": (hashlib.sha256(SOURCE.read_bytes()).hexdigest() + "\n").encode()}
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
