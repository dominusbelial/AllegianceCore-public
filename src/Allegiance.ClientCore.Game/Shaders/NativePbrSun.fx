// SU1 — NativePbr.fx plus a bright edge on hulls that stand against the sun (visuals.space.sun). A file of its own, so that
// NativePbr itself stays byte for byte what it was with the flag off.
//
// WornPixel (DW1) repeats the stock lighting exactly when WearLook is 0, so one function serves damaged and undamaged hulls.
// The edge is added to the finished colour as displayed: the same strength with and without HDR.
//
// Where mgfxc is not installed, tools/su1-rim-shader/derive.py translates this file to GLSL. Keep SunEdge to plain float
// code with explicit vector constructors.
#include "NativePbr.fx"
// Unit vector toward the sun; w unused. Colour of the edge where it is strongest; w unused. (Rendering/Sky/SunRim.cs)
float4 SunRimToward;
float4 SunRimColour;
#define RIM_GONE 0.707
#define RIM_FULL 0.966
float3 SunEdge(float3 normal, float3 world)
{
    float3 n=normalize(normal);
    float3 v=normalize(CameraPosition-world);
    float edge=1.0-saturate(dot(n,v));
    float lit=saturate(1.0+2.0*dot(n,SunRimToward.xyz));
    float close=smoothstep(RIM_GONE,RIM_FULL,-dot(v,SunRimToward.xyz));
    return SunRimColour.rgb*(edge*edge*lit*close);
}
float4 WithEdge(float4 color, VOUT i) { return float4(color.rgb+SunEdge(i.Normal,i.WorldPosition)*color.a,color.a); }
float4 PSSun(VOUT i):COLOR0 { return WithEdge(WornPixel(i,false,false),i); }
float4 PSFlashSun(VOUT i):COLOR0 { return WithEdge(WornPixel(i,false,true),i); }
float4 PSHdrSun(VOUT i):COLOR0 { return WithEdge(WornPixel(i,true,false),i); }
float4 PSFlashHdrSun(VOUT i):COLOR0 { return WithEdge(WornPixel(i,true,true),i); }
technique NativePbrSun { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PSSun(); } }

technique EffectLitPbrSun { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PSFlashSun(); } }

technique NativePbrHdrSun { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PSHdrSun(); } }

technique EffectLitPbrHdrSun { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PSFlashHdrSun(); } }
