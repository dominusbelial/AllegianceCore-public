// NL1 — the two looks of the lights on ships, probes and stations behind visuals.modelLights.look. Every lamp is one quad that
// faces the camera; one unit is the half extent of native's decal at its largest (half a model unit, effect/efapp.cpp:210-222).
//
// LampReal (A)   a small hot lamp in a soft halo.
// LampCinema (B) a larger halo, and a short level glint for the moment of the flash.
// LampSimple     Low effects: the lamp and a small halo; no scene depth is read.
// Pool           the light that falls on the hull around the lamp. It multiplies what is drawn there, so paint and panel
//                lines stay visible and a black shadow stays black.
//
// The lamps are drawn with ONE, INVSRCCOLOR: light on light never passes white. The pool is drawn with DESTCOLOR, ONE.
//
// ModelLamp.ogl.mgfxo was not compiled from this file: tools/nl1-lamp-shader/derive.py translates it (docs/SHADERS.md).
// Keep to the subset of HLSL that script knows: write 2.0 for a float, no swizzled assignments, no matrices in the PS.

#define VS_SHADERMODEL vs_3_0
#define PS_SHADERMODEL ps_3_0

float4x4 ViewProj;
float4 Screen;     // pixel to depth picture: xy = scale, zw = offset
float4 Depth;      // x = near, y = far - near, z = 1 where the depth picture is the scene's true depth, else 0
float4 Texel;      // xy = one pixel in the depth picture, zw = one pixel as a slope of the view

// The scene's depth as LinearDepth.fx packs it. White (everything far away) where there is no true depth.
texture DepthTexture;
sampler DepthSampler = sampler_state
{
    Texture = <DepthTexture>;
    MinFilter = POINT; MagFilter = POINT; MipFilter = NONE;
    AddressU = Clamp; AddressV = Clamp;
};

struct VS_OUT
{
    float4 Position : POSITION0;
    float4 Local : TEXCOORD0;    // xy = the point from the lamp, in units; z = one pixel, in units; w = the lamp's distance along the view
    float4 Place : TEXCOORD1;    // xy = the lamp in the depth picture; z = the unit in world units; w = the pool's radius in units
    float4 Point : TEXCOORD2;    // xy = the point as a slope of the view, zw = the lamp as a slope of the view
    float4 Light : TEXCOORD3;    // x = light, y = flash (0 outside native's own pulse), z = fine structure 0..1, w = pool; for a lamp, what crowding leaves of its halo
    float4 Main : COLOR0;        // the light's colour
};

// position.w is the depth to test with: a little nearer than the lamp, which lies on the hull or just under it.
VS_OUT VS(float4 position : POSITION0, float4 local : TEXCOORD0, float4 place : TEXCOORD1, float4 slope : TEXCOORD2,
    float4 light : TEXCOORD3, float4 main : COLOR0)
{
    VS_OUT o;
    o.Position = mul(float4(position.xyz, 1.0), ViewProj);
    o.Position.z = position.w * o.Position.w;
    o.Local = local; o.Place = place; o.Point = slope; o.Light = light; o.Main = main;
    return o;
}

float Away(float2 at)
{
    return Depth.x + dot(tex2D(DepthSampler, at), float4(1.0, 1.0 / 255.0, 1.0 / 65025.0, 1.0 / 16581375.0)) * Depth.y;
}

// 1 where the lamp itself is seen, falling to 0 as the hull passes in front of it. Five looks around the lamp, or it would snap.
float Seen(float4 L, float4 P)
{
    float2 r = Texel.xy * clamp(0.16 / L.z, 1.3, 12.0);
    float near = L.w - 0.55 * P.z, soft = 1.0 / (0.30 * P.z);
    float s = saturate((Away(P.xy) - near) * soft)
        + saturate((Away(P.xy + r * float2(1.0, 0.45)) - near) * soft) + saturate((Away(P.xy + r * float2(-0.45, 1.0)) - near) * soft)
        + saturate((Away(P.xy + r * float2(-1.0, -0.45)) - near) * soft) + saturate((Away(P.xy + r * float2(0.45, -1.0)) - near) * soft);
    return lerp(1.0, s / 5.0, Depth.z);
}

// The halo stands in the air around the lamp: it fades on what is nearer than the lamp, instead of ending on a sharp line.
float Open(float2 at, float4 L, float4 P)
{
    return lerp(1.0, smoothstep(0.0, 1.0, (Away(at) - L.w + 1.4 * P.z) / (1.1 * P.z)), Depth.z);
}

float Bell(float d, float w) { return exp(-(d * d) / (w * w)); }

// A disc of half width w that is never narrower than a pixel; its light stays the same as it is widened.
float Dot(float d, float w, float pixel) { float v = max(w, 0.62 * pixel); return Bell(d, v) * (w * w) / (v * v); }

// Falls quickly near the lamp and reaches zero at 1.
float Glow(float d, float k) { float q = saturate(1.0 - d); return q * q * (1.0 / (1.0 + k * d * d)); }

// The colour turns to white only where the lamp is hot.
float4 Finish(float3 main, float glow, float hot)
{
    float3 light = main * glow + lerp(main, float3(1.0, 1.0, 1.0), 0.82) * hot;
    return float4(1.0 - exp(-light), 0.0);
}

float4 Real(float4 L, float4 P, float4 E, float4 C, float2 at)
{
    float d = length(L.xy);
    float hot = Dot(d, 0.135, L.z) * 3.4;
    float body = Dot(d, 0.30, L.z) * 0.75;
    float halo = Glow(d / 1.25, 16.0) * 0.36;
    return Finish(C.rgb, (body + halo * E.w * Open(at, L, P)) * E.x, hot * E.x * E.x) * Seen(L, P);
}

float4 Cinema(float4 L, float4 P, float4 E, float4 C, float2 at)
{
    float d = length(L.xy);
    float hot = Dot(d, 0.16, L.z) * 4.2;
    float body = Dot(d, 0.36, L.z) * 0.9;
    float halo = Glow(d / 1.9, 22.0) * 0.50;
    // The glint: level on the screen, thin, brightest at the lamp, gone at its ends.
    float x = abs(L.x) / 2.7, thin = 0.040 * (1.0 - 0.7 * x), wide = max(thin, 0.6 * L.z);
    float along = saturate(1.0 - x);
    float glint = Bell(L.y, wide) * (thin / wide) * along * along * along * 1.35 * E.y * E.y * E.z;
    return Finish(C.rgb, (body + halo * E.w * Open(at, L, P)) * E.x + glint, hot * E.x * E.x + glint * 0.35 * along) * Seen(L, P);
}

float4 Simple(float4 L, float4 E, float4 C)
{
    float d = length(L.xy);
    return Finish(C.rgb, (Dot(d, 0.30, L.z) * 0.75 + Glow(d / 0.95, 12.0) * 0.30) * E.x, Dot(d, 0.135, L.z) * 3.0 * E.x * E.x);
}

// The hull under a pixel, seen from the lamp.
float3 Hull(float2 at, float2 slope, float4 V, float lamp)
{
    float away = Away(at);
    return float3(slope * away - V.zw * lamp, away - lamp);
}

float4 Fall(float4 L, float4 P, float4 V, float4 E, float4 C, float2 at)
{
    float3 h = Hull(at, V.xy, V, L.w);
    float reach = P.z * P.w;
    float q = saturate(1.0 - dot(h, h) / (reach * reach));
    // The way the hull faces, from the two neighbours that lie on the same surface.
    float3 r = Hull(at + float2(Texel.x, 0.0), V.xy + float2(Texel.z, 0.0), V, L.w) - h;
    float3 l = h - Hull(at - float2(Texel.x, 0.0), V.xy - float2(Texel.z, 0.0), V, L.w);
    float3 u = Hull(at - float2(0.0, Texel.y), V.xy + float2(0.0, Texel.w), V, L.w) - h;
    float3 d = h - Hull(at + float2(0.0, Texel.y), V.xy - float2(0.0, Texel.w), V, L.w);
    float3 across = lerp(l, r, step(abs(r.z), abs(l.z)));
    float3 upward = lerp(d, u, step(abs(u.z), abs(d.z)));
    float3 n = normalize(cross(across, upward) + float3(0.0, 0.0, -0.0000001));
    n = n * lerp(1.0, -1.0, step(0.0, n.z));
    // How far the lamp stands over that piece of hull. A lamp lies on the skin, so a little under it still counts;
    // the other side of a wing gets nothing.
    float over = dot(n, -h) / P.z;
    float side = smoothstep(-0.75, -0.15, over);
    float turned = 0.45 + 0.55 * saturate(dot(n, -h) / (length(h) + 0.0001) + 0.35);
    float light = q * q / (1.0 + 7.0 * (1.0 - q)) * side * turned * E.w * Depth.z;
    return float4(C.rgb * light, 0.0);
}

float4 PSReal(VS_OUT i, float2 pixel : VPOS) : COLOR0 { return Real(i.Local, i.Place, i.Light, i.Main, pixel * Screen.xy + Screen.zw); }
float4 PSCinema(VS_OUT i, float2 pixel : VPOS) : COLOR0 { return Cinema(i.Local, i.Place, i.Light, i.Main, pixel * Screen.xy + Screen.zw); }
float4 PSSimple(VS_OUT i, float2 pixel : VPOS) : COLOR0 { return Simple(i.Local, i.Light, i.Main); }
float4 PSPool(VS_OUT i, float2 pixel : VPOS) : COLOR0 { return Fall(i.Local, i.Place, i.Point, i.Light, i.Main, pixel * Screen.xy + Screen.zw); }

technique LampReal { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSReal(); } }
technique LampCinema { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSCinema(); } }
technique LampSimple { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSSimple(); } }
technique Pool { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSPool(); } }
