#!/usr/bin/env python3
"""DW1: add the worn techniques to NativePbr.ogl.mgfxo without a shader compiler.

An OpenGL .mgfxo holds each pixel shader as GLSL text. This keeps every compiled part of the file as it is, translates
the DW1 section of NativePbr.fx (plus the helpers it calls) to GLSL, and appends four pixel shaders, one constant
buffer, the WearLook parameter and four techniques. The stock techniques keep the bytes mgfxc wrote.

    tools/dw1-worn-shader/derive.py            write the .mgfxo and its .fx.sha256
    tools/dw1-worn-shader/derive.py --check    fail if the committed files are not what this would write

Where mgfxc is installed, scripts/build-shaders.sh compiles NativePbr.fx instead. After that --check no longer applies.
"""
import hashlib
import pathlib
import re
import struct
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
SOURCE = ROOT / "src/Allegiance.ClientCore.Game/Shaders/NativePbr.fx"
CONTENT = ROOT / "src/Allegiance.ClientCore.MonoGame/Content/Shaders"
# (technique, its stock technique, pixel shader, hdr, flashes)
WORN = [("NativePbrWorn", "NativePbr", "PSWorn", False, False),
        ("EffectLitPbrWorn", "EffectLitPbr", "PSFlashWorn", False, True),
        ("NativePbrHdrWorn", "NativePbrHdr", "PSHdrWorn", True, False),
        ("EffectLitPbrHdrWorn", "EffectLitPbrHdr", "PSFlashHdrWorn", True, True)]
FLOAT3 = ["CameraPosition", "KeyDirection", "KeyColor", "AltDirection", "AltColor", "Ambient"]
FLOAT1 = ["Opacity", "CompressedMaps", "RoughnessScale", "RoughnessBias", "RoughnessMin", "RoughnessMax",
          "MetallicGain", "MetallicDeadband", "MetallicMin", "MetallicMax", "AmbientMetalFloor", "Exposure",
          "TonemapThreshold", "TonemapSlope", "EnvSheen"]
SAMPLERS = ["BaseSampler", "NormalSampler", "MetalSampler", "RoughSampler", "EmissionSampler"]
BUFFER = "ps_uniforms_vec4"
SKY_LIGHT = False   # tools/sk2-sky-shader/derive.py keeps the #ifdef SKY_LIGHT lines


class Reader:
    def __init__(self, data):
        self.data, self.at = data, 0

    def take(self, n):
        self.at += n
        return self.data[self.at - n:self.at]

    def u8(self): return self.take(1)[0]
    def u16(self): return struct.unpack("<H", self.take(2))[0]
    def i32(self): return struct.unpack("<i", self.take(4))[0]
    def text(self): return self.take(self.u8()).decode("ascii")   # every name here is under 128 bytes

    def items(self, read):
        """A counted section, as (parsed, raw bytes) pairs."""
        out = []
        for _ in range(self.i32()):
            start = self.at
            parsed = read(self)
            out.append((parsed, self.data[start:self.at]))
        return out


def read_buffer(r):
    r.text(); r.u16()
    for _ in range(r.i32()):
        r.i32(); r.u16()


def read_shader(r):
    """(entry point, sampler section)"""
    r.u8(); r.text()
    entry = r.text()
    r.take(r.i32())
    start = r.at
    for _ in range(r.u8()):
        r.take(3)
        if r.u8():                              # an explicit sampler state
            r.take(20)
        r.text(); r.u8()
    samplers = r.data[start:r.at]
    r.take(r.u8())                              # constant buffers
    for _ in range(r.u8()):                     # vertex attributes
        r.text(); r.take(4)
    return entry, samplers


def read_parameter(r):
    """Only a leaf numeric parameter carries a default value."""
    kind = r.take(2)[1]
    label = r.text()
    r.text()
    no_annotations(r)
    size = r.u8() * r.u8() * 4
    children = r.items(read_parameter) + r.items(read_parameter)
    if not children and kind in (1, 2, 3):
        r.take(size)
    return label


def read_technique(r):
    """(name, vertex shader, pixel shader)"""
    label = r.text()
    no_annotations(r)
    if r.i32() != 1:
        raise SystemExit("derive: expected one pass")
    r.text()
    no_annotations(r)
    vs, ps = r.i32(), r.i32()
    if r.take(3) != b"\0\0\0":
        raise SystemExit("derive: pass states are not supported")
    return label, vs, ps


def no_annotations(r):
    if r.i32() != 0:
        raise SystemExit("derive: annotations are not supported")


def load(data):
    r = Reader(data)
    if r.take(6) != b"MGFX\x0b\x00":
        raise SystemExit("derive: expected an OpenGL .mgfxo, version 11")
    r.take(4)
    sections = [r.items(read) for read in (read_buffer, read_shader, read_parameter, read_technique)]
    if data[r.at:] != b"MGFX":
        raise SystemExit("derive: unexpected data at the end")
    return sections


def name(text):
    return bytes([len(text)]) + text.encode("ascii")


def function(fx, signature):
    """The text of one HLSL function, found by brace matching."""
    start = fx.index(signature)
    if fx.find(signature, start + 1) >= 0:
        raise SystemExit("derive: ambiguous " + signature)
    depth, at = 0, fx.index("{", start)
    while True:
        depth += (fx[at] == "{") - (fx[at] == "}")
        at += 1
        if depth == 0:
            return fx[start:at]


def translate(hlsl):
    """The subset of HLSL these functions use."""
    text = re.sub(r"^#ifdef SKY_LIGHT\n(.*?)^#endif\n", r"\1" if SKY_LIGHT else "", hlsl, flags=re.M | re.S)
    text = re.sub(r"//[^\n]*", "", text)
    for a, b in (("float2", "vec2"), ("float3", "vec3"), ("float4", "vec4"), ("lerp", "mix"), ("saturate", "sat"), ("tex2D", "texture2D")):
        text = re.sub(rf"\b{a}\b", b, text)
    # GLSL 1.10 has no implicit int to float, except where an int is meant (the light loop).
    loops = re.findall(r"for \(int j=0; j<4; j\+\+\)", text)
    text = re.sub(r"(?<![\w.])(\d+)(?![\w.])", r"\1.0", text)
    text = re.sub(r"(?<![\w.])(\d+)\.(?![\w])", r"\1.0", text)
    for loop in loops:
        text = text.replace("for (int j=0.0; j<4.0; j++)", loop)
    # Scalars where GLSL wants vectors.
    text = text.replace("vec3 fresnel=.042+", "vec3 fresnel=vec3(.042)+").replace("c=max(c,0.0);", "c=max(c,vec3(0.0));")
    return text


def layout():
    """The registers of the one constant buffer all four shaders share."""
    slots, defines = [], {}
    for p in FLOAT3 + FLOAT1 + ["WearLook"]:
        swizzle = ".xyz" if p in FLOAT3 else ".x" if p in FLOAT1 else ""
        defines[p] = f"{BUFFER}[{len(slots)}]{swizzle}"
        slots.append(p)
    for p in ("FlashPositions", "FlashColors"):
        slots += [p, None, None, None]
    return slots, defines


def glsl(fx, hdr, flashes):
    slots, defines = layout()
    worn = fx[fx.index("float4 WearLook;"):]
    out = ["#ifdef GL_ES", "precision mediump float;", "precision mediump int;", "#endif", "",
           f"uniform vec4 {BUFFER}[{len(slots)}];"]
    out += [f"#define {k} {v}" for k, v in defines.items()]
    out += re.findall(r"^#define \w+ [\d.]+$", worn, re.M)
    for i, sampler in enumerate(SAMPLERS):
        out += [f"uniform sampler2D ps_s{i};", f"#define {sampler} ps_s{i}"]
    out += [f"varying vec4 vTexCoord{i};" for i in range(4)]
    out += ["struct VOUT { vec3 WorldPosition; vec3 Normal; vec2 UV; vec4 Tangent; };",
            "float sat(float x) { return clamp(x,0.0,1.0); }"]
    for signature in ("float3 Highlight(", "float3 ToneMap(", "float3 SrgbToLinear3(", "float3 LinearToSrgb3(", "float4 WornPixel("):
        out.append(translate(function(fx, signature)))
    out += ["void main()", "{",
            "\tVOUT i;", "\ti.WorldPosition = vTexCoord0.xyz;", "\ti.Normal = vTexCoord1.xyz;",
            "\ti.UV = vTexCoord2.xy;", "\ti.Tangent = vTexCoord3;",
            f"\tgl_FragColor = WornPixel(i, {str(hdr).lower()}, {str(flashes).lower()});", "}", ""]
    code = "\n".join(out)
    for p in ("FlashPositions", "FlashColors"):
        code = code.replace(p + "[j]", f"{BUFFER}[{slots.index(p)}+j]")
    return code


def derive(data):
    fx = SOURCE.read_text(encoding="utf-8")
    buffers, shaders, parameters, techniques = load(data)
    if any(t[0] == "NativePbrWorn" for t, _ in techniques):
        # Its own earlier output: drop what it appended.
        if shaders[-1][0][0] != WORN[-1][2] or parameters[-1][0] != "WearLook":
            raise SystemExit("derive: NativePbr was built by mgfxc; there is nothing to derive")
        buffers, shaders, parameters, techniques = buffers[:-1], shaders[:-4], parameters[:-1], techniques[:-4]
    slots, _ = layout()
    index = {label: i for i, (label, _) in enumerate(parameters)}
    index["WearLook"] = len(parameters)
    used = [struct.pack("<iH", index[p], register * 16) for register, p in enumerate(slots) if p]
    new_buffer = name(BUFFER) + struct.pack("<Hi", len(slots) * 16, len(used)) + b"".join(used)
    stock = {t[0]: t for t, _ in techniques}
    new_shaders, new_techniques = [], []
    for i, (technique, base, entry, hdr, flashes) in enumerate(WORN):
        _, vs, ps = stock[base]
        code = glsl(fx, hdr, flashes).encode("ascii")
        new_shaders.append(b"\0" + name("NativePbr.fx") + name(entry) + struct.pack("<i", len(code)) + code
                           + shaders[ps][0][1] + bytes([1, len(buffers), 0]))
        new_techniques.append(name(technique) + struct.pack("<ii", 0, 1) + name("Pass0")
                              + struct.pack("<iii", 0, vs, len(shaders) + i) + bytes(3))
    # Vector, float, no semantic, 1x4, no elements or members, zero by default.
    new_parameter = b"\x01\x03" + name("WearLook") + b"\0" + struct.pack("<iBBii", 0, 1, 4, 0, 0) + bytes(16)
    out = bytearray(data[:10])
    for old, new in ((buffers, [new_buffer]), (shaders, new_shaders), (parameters, [new_parameter]), (techniques, new_techniques)):
        out += struct.pack("<i", len(old) + len(new)) + b"".join(raw for _, raw in old) + b"".join(new)
    out += b"MGFX"
    # MonoGame caches effects by the key at byte 6, so a copy with the old key would load the old shader.
    out[6:10] = hashlib.sha256(bytes(out[10:])).digest()[:4]
    load(bytes(out))
    return bytes(out)


def main():
    compiled = CONTENT / "NativePbr.ogl.mgfxo"
    files = {
        compiled: derive(compiled.read_bytes()),
        CONTENT / "NativePbr.fx.sha256": (hashlib.sha256(SOURCE.read_bytes()).hexdigest() + "\n").encode(),
    }
    if "--check" in sys.argv[1:]:
        stale = [p.name for p, want in files.items() if p.read_bytes() != want]
        if stale:
            raise SystemExit("derive: stale: " + ", ".join(stale))
        print("derive: up to date")
        return
    for path, content in files.items():
        path.write_bytes(content)
        print(f"derive: {path.name} ({len(content)} bytes)")


if __name__ == "__main__":
    main()
