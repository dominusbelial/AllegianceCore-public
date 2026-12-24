#!/usr/bin/env python3
"""SK2: build NativePbrSky.ogl.mgfxo (hulls in the light of their sky) without a shader compiler.

NativePbrSky.fx includes NativePbrSun.fx and switches on the SKY_LIGHT lines of NativePbr.fx. The result is
NativePbr.ogl.mgfxo plus four pixel shaders, one constant buffer, four parameters and four techniques. The translation and
the file format come from tools/dw1-worn-shader/derive.py and tools/su1-rim-shader/derive.py.

    tools/sk2-sky-shader/derive.py            write the .mgfxo and its .fx.sha256
    tools/sk2-sky-shader/derive.py --check    fail if the committed files are not what this would write

Run it again after any change to NativePbr.fx or NativePbrSun.fx. Where mgfxc is installed, scripts/build-shaders.sh compiles
NativePbrSky.fx instead. After that --check no longer applies.
"""
import importlib.util
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
sys.dont_write_bytecode = True
_spec = importlib.util.spec_from_file_location("su1", ROOT / "tools/su1-rim-shader/derive.py")
su1 = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(su1)
dw1 = su1.dw1

SKY = dw1.SOURCE.with_name("NativePbrSky.fx")
su1.ADDED += ["SkyToward", "SkyColour"]
sun_glsl = su1.glsl


def glsl(base, sun, hdr, flashes):
    dw1.SKY_LIGHT = True
    code = sun_glsl(base, sun, hdr, flashes)
    dw1.SKY_LIGHT = False
    hull = dw1.translate(dw1.function(SKY.read_text(encoding="utf-8"), "float3 SkyOnHull("))
    if code.count("vec4 WornPixel(") != 1:
        raise SystemExit("derive: unexpected hull lighting")
    return code.replace("vec4 WornPixel(", hull + "\nvec4 WornPixel(")


su1.glsl = glsl
su1.SHADER = "NativePbrSky"
su1.TECHNIQUES = [(like + "Sky", like, entry.replace("Sun", "Sky"), hdr, flashes) for _, like, entry, hdr, flashes in su1.TECHNIQUES]

if __name__ == "__main__":
    su1.main()
