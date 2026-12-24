// SK2 — NativePbrSun.fx plus the light of the sector's sky (visuals.space.skyLight): a soft light from its brightest side, and a
// blurred reflection of it on metal in place of EnvSheen. The ambient and second light come in the sky's colour through the
// uniforms they always had (Rendering/Sky/HullLight.cs). BasicEffect models get the same light as a third directional light, so
// this one is a plain Lambert light too.
//
// Where mgfxc is not installed, tools/sk2-sky-shader/derive.py translates this file to GLSL. Keep SkyOnHull to plain float code
// with explicit vector constructors.
#define SKY_LIGHT
#include "NativePbrSun.fx"
// xyz unit vector toward the brightest side, w strength of the reflection. Colour of the light as displayed; w unused.
float4 SkyToward;
float4 SkyColour;
float3 SkyOnHull(float3 n,float3 v,float3 albedo,float metal,float rough,bool hdr)
{
    float3 light=SkyColour.rgb;
    if (hdr) { light=SrgbToLinear3(SkyColour.rgb); }
    // The sky as metal sees it: one soft patch of light, wider the rougher the metal. Never the sun, which has its own highlight.
    float seen=saturate(dot(reflect(-v,n),SkyToward.xyz)*0.5+0.5);
    float cloud=pow(seen,lerp(14.0,3.0,rough));
    float facing=1.0-saturate(dot(n,v));
    float mirror=metal*SkyToward.w*cloud*(0.35+0.65*facing*facing);
    return albedo*light*saturate(dot(n,SkyToward.xyz))+light*mirror*lerp(albedo,float3(1.0,1.0,1.0),0.35);
}
float4 PSSky(VOUT i):COLOR0 { return WithEdge(WornPixel(i,false,false),i); }
float4 PSFlashSky(VOUT i):COLOR0 { return WithEdge(WornPixel(i,false,true),i); }
float4 PSHdrSky(VOUT i):COLOR0 { return WithEdge(WornPixel(i,true,false),i); }
float4 PSFlashHdrSky(VOUT i):COLOR0 { return WithEdge(WornPixel(i,true,true),i); }
technique NativePbrSky { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PSSky(); } }

technique EffectLitPbrSky { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PSFlashSky(); } }

technique NativePbrHdrSky { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PSHdrSky(); } }

technique EffectLitPbrHdrSky { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PSFlashHdrSky(); } }
