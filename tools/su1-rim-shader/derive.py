#!/usr/bin/env python3
"""SU1: build NativePbrSun.ogl.mgfxo (hulls with a bright edge against the sun) without a shader compiler.

NativePbrSun.fx includes NativePbr.fx, so the result is NativePbr.ogl.mgfxo plus four pixel shaders, one constant buffer,
two parameters and four techniques. The translation and the file format come from tools/dw1-worn-shader/derive.py.

    tools/su1-rim-shader/derive.py            write the .mgfxo and its .fx.sha256
    tools/su1-rim-shader/derive.py --check    fail if the committed files are not what this would write

Run it again after any change to NativePbr.fx. Where mgfxc is installed, scripts/build-shaders.sh compiles
NativePbrSun.fx instead. After that --check no longer applies.
"""
import hashlib
import importlib.util
import pathlib
import re
import struct
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
_spec = importlib.util.spec_from_file_location("dw1", ROOT / "tools/dw1-worn-shader/derive.py")
dw1 = importlib.util.module_from_spec(_spec)
sys.dont_write_bytecode = True
_spec.loader.exec_module(dw1)

SOURCE = dw1.SOURCE.with_name("NativePbrSun.fx")
SHADER = "NativePbrSun"   # tools/sk2-sky-shader/derive.py builds NativePbrSky the same way
# (technique, its stock technique, pixel shader, hdr, flashes)
TECHNIQUES = [("NativePbrSun", "NativePbr", "PSSun", False, False),
              ("EffectLitPbrSun", "EffectLitPbr", "PSFlashSun", False, True),
              ("NativePbrHdrSun", "NativePbrHdr", "PSHdrSun", True, False),
              ("EffectLitPbrHdrSun", "EffectLitPbrHdr", "PSFlashHdrSun", True, True)]
ADDED = ["SunRimToward", "SunRimColour"]


def layout():
    """DW1's registers, with the two new ones before the flash arrays."""
    slots, defines = [], {}
    old, _ = dw1_layout()
    for p in old[:old.index("FlashPositions")] + ADDED:
        swizzle = ".xyz" if p in dw1.FLOAT3 else ".x" if p in dw1.FLOAT1 else ""
        defines[p] = f"{dw1.BUFFER}[{len(slots)}]{swizzle}"
        slots.append(p)
    for p in ("FlashPositions", "FlashColors"):
        slots += [p, None, None, None]
    return slots, defines


dw1_layout, dw1.layout = dw1.layout, layout


def glsl(base, sun, hdr, flashes):
    code = dw1.glsl(base, hdr, flashes)
    extra = re.findall(r"^#define \w+ [\d.]+$", sun, re.M)
    extra += [dw1.translate(dw1.function(sun, s)) for s in ("float3 SunEdge(", "float4 WithEdge(")]
    call = f"WornPixel(i, {str(hdr).lower()}, {str(flashes).lower()})"
    if code.count(call) != 1:
        raise SystemExit("derive: unexpected main")
    return code.replace("void main()", "\n".join(extra) + "\nvoid main()").replace(call, f"WithEdge({call}, i)")


def derive(data):
    base, sun = dw1.SOURCE.read_text(encoding="utf-8"), SOURCE.read_text(encoding="utf-8")
    buffers, shaders, parameters, techniques = dw1.load(data)
    slots, _ = layout()
    index = {label: i for i, (label, _) in enumerate(parameters)}
    for p in ADDED:
        index[p] = len(index)
    used = [struct.pack("<iH", index[p], register * 16) for register, p in enumerate(slots) if p]
    new_buffer = dw1.name(dw1.BUFFER) + struct.pack("<Hi", len(slots) * 16, len(used)) + b"".join(used)
    stock = {t[0]: t for t, _ in techniques}
    new_shaders, new_techniques = [], []
    for i, (technique, like, entry, hdr, flashes) in enumerate(TECHNIQUES):
        _, vs, ps = stock[like]
        code = glsl(base, sun, hdr, flashes).encode("ascii")
        new_shaders.append(b"\0" + dw1.name(SHADER + ".fx") + dw1.name(entry) + struct.pack("<i", len(code)) + code
                           + shaders[ps][0][1] + bytes([1, len(buffers), 0]))
        new_techniques.append(dw1.name(technique) + struct.pack("<ii", 0, 1) + dw1.name("Pass0")
                              + struct.pack("<iii", 0, vs, len(shaders) + i) + bytes(3))
    # Vector, float, no semantic, 1x4, no elements or members, zero by default.
    new_parameters = [b"\x01\x03" + dw1.name(p) + b"\0" + struct.pack("<iBBii", 0, 1, 4, 0, 0) + bytes(16) for p in ADDED]
    out = bytearray(data[:10])
    for old, new in ((buffers, [new_buffer]), (shaders, new_shaders), (parameters, new_parameters), (techniques, new_techniques)):
        out += struct.pack("<i", len(old) + len(new)) + b"".join(raw for _, raw in old) + b"".join(new)
    out += b"MGFX"
    # MonoGame caches effects by the key at byte 6, so a copy with the old key would load the old shader.
    out[6:10] = hashlib.sha256(bytes(out[10:])).digest()[:4]
    dw1.load(bytes(out))
    return bytes(out)


def main():
    files = {
        dw1.CONTENT / (SHADER + ".ogl.mgfxo"): derive((dw1.CONTENT / "NativePbr.ogl.mgfxo").read_bytes()),
        dw1.CONTENT / (SHADER + ".fx.sha256"): (hashlib.sha256(dw1.SOURCE.with_name(SHADER + ".fx").read_bytes()).hexdigest() + "\n").encode(),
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
