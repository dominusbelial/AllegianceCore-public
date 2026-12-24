// SK3D — Shatter in the procedural sky: a world without air, and its ring of rubble. Everything is worked out in planet space (radius 1,
// north +Y; the ground lies between 1 and 1 + relief). Ported from the approved reference shaders of SK3C (planet.osl, ring.osl).
//   - Ground is drawn on a globe of triangles that follows the height map and lies a little above it (ShatterMesh). From there each pixel
//     walks the last bit down to the exact ground, so the basin and the cracks show in the outline, which is smoothed here.
//   - There is no air, so nothing softens a shadow: each lit pixel walks through the height map toward the sun.
//   - Ring is a flat band around the equator, drawn in two parts: what is farther away than the middle of the planet before the ground,
//     the rest after it. So no depth is needed between them and the edge of the planet stays smooth in front of the ring.
//
// Output is premultiplied (ONE, INVSRCALPHA), as in Planet.fx.
//
// PlanetShatter.ogl.mgfxo was not compiled from this file: tools/planet-shader/derive.py translates it (docs/SHADERS.md).
// Keep to the subset of HLSL that script knows (see Planet.fx).

#define VS_SHADERMODEL vs_3_0
#define PS_SHADERMODEL ps_3_0

float4x4 ViewProj;  // from planet space to the screen
float4 Eye;         // the viewer in planet space; w = angle of one pixel
float4 Sun;         // toward the sun in planet space; w = strength
float4 SunColour;   // w = strength of the glint
float4 Rock;        // height of the relief, half a face in texels, light where the sun never comes, steps of the shadow
float4 Band;        // inner and outer edge of the ring, strength of its shadow, light it throws on the ground
float4 Rubble;      // colour of the ring; w = how far it has turned, 0..1
float4 Show;        // brightness of the whole planet, 1 when it is faded in, 1 = the far part of the ring and -1 = the near part

textureCUBE ColourTexture;
samplerCUBE ColourSampler = sampler_state { Texture = <ColourTexture>; MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = LINEAR; AddressU = Clamp; AddressV = Clamp; };
textureCUBE HeightTexture;
samplerCUBE HeightSampler = sampler_state { Texture = <HeightTexture>; MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = LINEAR; AddressU = Clamp; AddressV = Clamp; };
textureCUBE RoughTexture;
samplerCUBE RoughSampler = sampler_state { Texture = <RoughTexture>; MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = LINEAR; AddressU = Clamp; AddressV = Clamp; };
texture2D RingTexture;
sampler2D RingSampler = sampler_state { Texture = <RingTexture>; MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = LINEAR; AddressU = Wrap; AddressV = Clamp; };

struct VS_OUT { float4 Position : POSITION0; float4 Ray : TEXCOORD0; };

VS_OUT VS(float4 position : POSITION0)
{
    VS_OUT o;
    o.Position = mul(float4(position.xyz, 1.0), ViewProj);
    o.Ray = float4(position.xyz, 1.0);
    return o;
}

float Square(float x) { return x * x; }

#include "PlanetShown.fxh"

float Height(float3 d, float level) { return texCUBElod(HeightSampler, float4(d, level)).r; }

// A place in the plane of the ring: how much it covers and how bright its rock is. width = size there in planet radii.
float2 RingAt(float3 x, float width)
{
    float across = (length(x.xz) - Band.x) / (Band.y - Band.x);
    if (across <= 0.0 || across >= 1.0) return float2(0.0, 0.0);
    float around = atan2(x.z, x.x) / 6.283185 + Rubble.w;
    float2 texels = width * float2(8192.0 / (6.283185 * Band.x), 256.0 / (Band.y - Band.x));
    return tex2Dlod(RingSampler, float4(float2(around, across), 0.0, max(log2(max(max(texels.x, texels.y), 0.001)), 0.0))).rg;
}

// How much a ring that is this dense hides when it is looked through at a slant.
float Slanted(float cover, float power) { return 1.0 - pow(1.0 - min(cover, 0.985), power); }

// The ground seen past this place on the globe of triangles, times how much of the pixel it covers.
float4 Ground(float3 from)
{
    float3 o = Eye.xyz;
    float3 d = from - o;
    float t = length(d);
    d /= t;
    float3 sun = Sun.xyz;
    float relief = Rock.x;
    float along = -dot(o, d);
    float texel = 0.9 / Rock.y;

    // Down to the ground, until what is left is a small part of a pixel. A step is as long as no slope of 45 degrees could be missed;
    // steeper walls are a texel or two wide. Along the edge of the globe a ray skims the ground for a long way: there the steps grow.
    float last = t;
    float over = 1.0;
    float near = 1000.0;
    float at = t;
    float hit = 0.0;
    for (int i = 0; i < 72; i++)
    {
        float3 x = o + d * t;
        float r = length(x);
        float down = max(-dot(x, d) / r, 0.0);
        float gap = r - 1.0 - relief * Height(x / r, 0.0);
        if (gap < t * Eye.w * 0.3 * down)
        {
            at = gap < 0.0 ? lerp(last, t, over / max(over - gap, 0.000001)) : t;
            hit = 1.0;
            break;
        }
        // Nearest miss so far, in pixels.
        float miss = gap / (t * Eye.w);
        if (miss < near) { near = miss; at = t; }
        if (t > along && r > 1.0 + relief) break;
        last = t;
        over = gap;
        t += max(gap / (down + sqrt(max(1.0 - down * down, 0.0))), max(texel, t * Eye.w) * (0.8 + 0.05 * float(i)));
    }
    float cover = max(hit, saturate(1.0 - near));
    if (cover <= 0.0) return float4(0.0, 0.0, 0.0, 0.0);

    float3 p = normalize(o + d * at);
    float pixel = at * Eye.w;
    float slant = max(dot(p, -d), 0.08);
    float level = max(log2(pixel * (0.3 + 0.7 / slant) * Rock.y) - 0.45, 0.0);
    float foot = max(texel, pixel);
    float fine = max(log2(foot * Rock.y) - 0.3, 0.0);
    float3 side = normalize(cross(float3(0.31, 0.87, 0.13), p));
    float3 other = cross(p, side);
    float h0 = Height(p, fine);
    float hx = Height(normalize(p + side * foot), fine);
    float hy = Height(normalize(p + other * foot), fine);
    float3 n = normalize(p - (side * (hx - h0) + other * (hy - h0)) * (relief / foot));
    float day = max(dot(n, sun), 0.0);

    // The shadow of the relief, over the whole lit side.
    float open = 1.0;
    if (day > 0.0)
    {
        float3 x0 = p * (1.0 + relief * h0) + n * (foot * 0.6);
        float s = foot * 1.2;
        for (int i = 0; i < 34; i++)
        {
            if (float(i) >= Rock.w) break;
            float3 x = x0 + sun * s;
            float r = length(x);
            if (r > 1.0 + relief) break;
            float gap = r - 1.0 - relief * Height(x / r, fine);
            open = min(open, 0.5 + gap / (s * 0.012 + foot * 0.8));
            if (open <= 0.0) break;
            s = max(s * (1.0 + 5.8 / Rock.w), s + gap * 0.5);
        }
        open = saturate(open);
    }

    // The ring's shadow: where does the way to the sun cross the plane of the ring?
    float shade = 1.0;
    if (sun.y * p.y < 0.0)
    {
        float3 x = p - sun * (p.y / sun.y);
        float ring = RingAt(x, max(pixel, 0.004)).r;
        shade = 1.0 - Band.z * Slanted(ring, 2.2 / max(abs(sun.y), 0.15));
    }

    float3 ground = texCUBElod(ColourSampler, float4(p, level)).rgb;
    float3 lit = ground * (SunColour.rgb * (Sun.w * day * open * shade) + Sun.w * Rock.z * (0.4 + 0.6 * shade));
    // The glass floor of the basin mirrors the sun.
    float wide = Square(Square(texCUBElod(RoughSampler, float4(p, level)).r));
    float3 middle = normalize(sun - d);
    float facing = max(dot(n, middle), 0.0);
    float edge = 0.04 + 0.96 * pow(1.0 - max(dot(middle, -d), 0.0), 5.0);
    lit += SunColour.rgb * (SunColour.w * Sun.w * day * open * shade * edge * wide * 0.25 / Square(facing * facing * (wide - 1.0) + 1.0));
    // Sunlight that the ring throws back on the ground.
    lit += ground * SunColour.rgb * (Band.w * Sun.w * (1.0 - p.y * p.y) * smoothstep(-0.9, 0.4, dot(p, sun) + 0.3 * dot(n, sun)));
    return float4(Shown(lit) * Show.x, 1.0) * (cover * Show.y);
}

float4 Ring(float3 x)
{
    float3 o = Eye.xyz;
    float3 d = normalize(x - o);
    float3 sun = Sun.xyz;
    if (dot(x, d) * Show.z <= 0.0) return float4(0.0, 0.0, 0.0, 0.0);
    float far = dot(x - o, d);
    float pixel = far * Eye.w;
    // One pixel covers a long thin piece of the ring. Read it in four parts: small enough to keep the rocks, wide enough not to flicker.
    float lean = max(abs(d.y), 0.02);
    float3 away = normalize(float3(d.x, 0.0, d.z) + float3(0.00001, 0.0, 0.0)) * (min(pixel / lean, 0.05) * 0.25);
    float width = max(pixel, min(pixel / lean, 0.05) * 0.25) * 1.2;
    float2 a = RingAt(x - away * 1.5, width);
    float2 b = RingAt(x - away * 0.5, width);
    float2 c = RingAt(x + away * 0.5, width);
    float2 e = RingAt(x + away * 1.5, width);
    float power = min(1.0 / max(abs(d.y), 0.1), 3.5) * 0.4 + 0.6;
    float4 cover = float4(Slanted(a.r, power), Slanted(b.r, power), Slanted(c.r, power), Slanted(e.r, power));
    float hidden = dot(cover, float4(0.25, 0.25, 0.25, 0.25));
    float rock = dot(cover, float4(a.g, b.g, c.g, e.g)) * 0.25;
    // The planet's shadow: does the way to the sun pass through the planet?
    float m = dot(x, sun);
    float open = 1.0;
    if (m < 0.0) open = smoothstep(-0.006, 0.006, sqrt(max(dot(x, x) - m * m, 0.0)) - 1.03);
    // Seen from the side the sun does not reach, only what leaks through.
    float face = sun.y * d.y < 0.0 ? 1.0 : 0.38;
    float back = 0.75 + 0.25 * Square(dot(d, sun));
    float3 light = Rubble.rgb * SunColour.rgb * (rock * Sun.w * open * face * back);
    // The screen's curve is steep in the dark. In front of the lit ground the light has to be brought to the screen before it is mixed.
    float through = 0.0;
    float along = -dot(o, d);
    float q = 1.07 - dot(o, o) + along * along;
    if (Show.z < 0.0 && q > 0.0) through = smoothstep(0.0, 0.25, dot(normalize(o + d * (along - sqrt(q))), sun));
    float3 shown = lerp(Shown(light), Shown(light / max(hidden, 0.0001)) * hidden, through);
    return float4(shown * Show.x, hidden) * Show.y;
}

float4 PSGround(VS_OUT i) : COLOR0 { return Ground(i.Ray.xyz); }
float4 PSRing(VS_OUT i) : COLOR0 { return Ring(i.Ray.xyz); }
float4 PSDepth(VS_OUT i) : COLOR0 { return float4(0.0, 0.0, 0.0, 0.0); }

technique Shatter { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSGround(); } }
technique ShatterRing { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSRing(); } }
technique ShatterDepth { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSDepth(); } }
