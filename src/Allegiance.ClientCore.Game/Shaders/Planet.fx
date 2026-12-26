// SK3B — a planet in the procedural sky: ground, water, night glow, clouds with their shadow, and light scattered in the air, all
// worked out along the view ray in planet space (radius 1, north +Y). One quad is drawn around the globe; what is on it is a real
// sphere, so the day and night line, the thin crescent and the horizon follow from the sun's direction and the size.
// Ported from the approved reference shader of SK3A. What differs from it:
//   - the maps are cube maps with mip levels, read at a level that fits the pixel;
//   - the outline is smoothed here, the reference took many samples per pixel;
//   - Tempest's bands drift along the flow map in two copies that take turns, so they can run for ever;
//   - lightning swells and fades instead of flickering, and stays away from the day and night line;
//   - the picture is brought to the screen here (Shown), with a formula fitted to the curve the stills were made with.
//
// Output is premultiplied (ONE, INVSRCALPHA): rgb is light as displayed, a is how much of the sky behind is hidden.
//
// Lines between #ifdef RUST and #endif belong to Rust alone (SK3D). PlanetRust.fx is this file with RUST defined, and
// Planet.ogl.mgfxo is built without them, so the three worlds of SK3B keep the very same shader.
//
// Planet.ogl.mgfxo was not compiled from this file: tools/planet-shader/derive.py translates it (docs/SHADERS.md).
// Keep to the subset of HLSL that script knows: write 2.0 for a float, float3(x, x, x) for a vector, texCUBElod only in the
// functions below, no swizzled assignments, no matrices in the PS.

#define VS_SHADERMODEL vs_3_0
#define PS_SHADERMODEL ps_3_0

float4x4 ViewProj;
float4 Eye;         // the viewer in planet space; w = angle of one pixel
float4 Sun;         // toward the sun in planet space; w = strength
float4 SunColour;   // w = strength of the dusk colour
float4 Air;         // scatters evenly; w = height in which the air thins to 1/e
float4 Haze;        // scatters forward; w = how much forward
float4 Soak;        // what dust swallows; w = share of light that scatters more than once
float4 Shape;       // height of the ground relief, height of the clouds, height of the cloud relief, strength of the cloud shadow
float4 CloudLight;  // colour of thick cloud; w = cover
float4 CloudDark;   // colour of thin cloud; w = light on the clouds from the glow below
float4 Dusk;        // w = light where the sun never comes
float4 GlowA;       // dim, middle and strong night glow; w = strength
float4 GlowB;       // w = strength of the glint of the salt (Rust)
float4 GlowC;       // w = clock of the lightning in seconds
float4 Turn;        // cosine and sine of how far the clouds are ahead of the ground, half a face in texels, 1 = shadows of the relief
float4 Drift;       // how far the two copies are shifted along the flow, and the share of the second
float4 Show;        // x = brightness of the whole planet, y = 1 when it is faded in

textureCUBE ColourTexture;
samplerCUBE ColourSampler = sampler_state { Texture = <ColourTexture>; MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = LINEAR; AddressU = Clamp; AddressV = Clamp; };
textureCUBE HeightTexture;
samplerCUBE HeightSampler = sampler_state { Texture = <HeightTexture>; MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = LINEAR; AddressU = Clamp; AddressV = Clamp; };
textureCUBE MaskTexture;
samplerCUBE MaskSampler = sampler_state { Texture = <MaskTexture>; MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = LINEAR; AddressU = Clamp; AddressV = Clamp; };
textureCUBE CloudTexture;
samplerCUBE CloudSampler = sampler_state { Texture = <CloudTexture>; MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = LINEAR; AddressU = Clamp; AddressV = Clamp; };
textureCUBE ThinTexture;
samplerCUBE ThinSampler = sampler_state { Texture = <ThinTexture>; MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = LINEAR; AddressU = Clamp; AddressV = Clamp; };
textureCUBE FlowTexture;
samplerCUBE FlowSampler = sampler_state { Texture = <FlowTexture>; MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = LINEAR; AddressU = Clamp; AddressV = Clamp; };
#ifdef RUST
textureCUBE RoughTexture;
samplerCUBE RoughSampler = sampler_state { Texture = <RoughTexture>; MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = LINEAR; AddressU = Clamp; AddressV = Clamp; };
#endif

struct VS_OUT { float4 Position : POSITION0; float4 Ray : TEXCOORD0; };

VS_OUT VS(float4 position : POSITION0, float3 ray : TEXCOORD0)
{
    VS_OUT o;
    o.Position = mul(float4(position.xyz, 1.0), ViewProj);
    o.Ray = float4(ray, 1.0);
    return o;
}

// ---- maps. Tempest's are read twice, each time at another place along the flow.

float3 Moved(float3 d, float3 flow, float shift) { return normalize(d - flow * shift); }

float3 Colour(float3 d, float level, float3 flow, int world)
{
    if (world != 1) return texCUBElod(ColourSampler, float4(d, level)).rgb;
    return lerp(texCUBElod(ColourSampler, float4(Moved(d, flow, Drift.x), level)).rgb, texCUBElod(ColourSampler, float4(Moved(d, flow, Drift.y), level)).rgb, Drift.z);
}

float Height(float3 d, float level, float3 flow, int world)
{
    if (world != 1) return texCUBElod(HeightSampler, float4(d, level)).r;
    return lerp(texCUBElod(HeightSampler, float4(Moved(d, flow, Drift.x), level)).r, texCUBElod(HeightSampler, float4(Moved(d, flow, Drift.y), level)).r, Drift.z);
}

float2 Mask(float3 d, float level) { return texCUBElod(MaskSampler, float4(d, level)).rg; }

float2 Cloud(float3 d, float level, float3 flow, int world)
{
    if (world != 1) return texCUBElod(CloudSampler, float4(d, level)).rg;
    return lerp(texCUBElod(CloudSampler, float4(Moved(d, flow, Drift.x), level)).rg, texCUBElod(CloudSampler, float4(Moved(d, flow, Drift.y), level)).rg, Drift.z);
}

float Thin(float3 d, float level, float3 flow, int world)
{
    if (world == 0) return 0.0;
#ifdef RUST
    return texCUBElod(ThinSampler, float4(d, level)).r;
#endif
    if (world == 2) return texCUBElod(ThinSampler, float4(d, level)).r;
    return lerp(texCUBElod(ThinSampler, float4(Moved(d, flow, Drift.x), level)).r, texCUBElod(ThinSampler, float4(Moved(d, flow, Drift.y), level)).r, Drift.z);
}

// The wind at a place, as a vector along the ground.
float3 Wind(float3 p)
{
    float2 speed = texCUBElod(FlowSampler, float4(p, 0.0)).rg - 0.5;
    float3 east = normalize(float3(p.z, 0.0, -p.x) + float3(0.00001, 0.0, 0.0));
    return (east * speed.x + cross(p, east) * speed.y) * 4.0;
}

// ---- small things

float Square(float x) { return x * x; }
float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.547); }

float Grid(float3 p) { return frac(sin(dot(p, float3(127.1, 311.7, 74.7))) * 43758.547); }

// Smooth noise around 0, for the wind on the water.
float Ripple(float3 p)
{
    float3 i = floor(p);
    float3 f = p - i;
    f = f * f * (3.0 - 2.0 * f);
    float a = lerp(lerp(Grid(i), Grid(i + float3(1.0, 0.0, 0.0)), f.x), lerp(Grid(i + float3(0.0, 1.0, 0.0)), Grid(i + float3(1.0, 1.0, 0.0)), f.x), f.y);
    float b = lerp(lerp(Grid(i + float3(0.0, 0.0, 1.0)), Grid(i + float3(1.0, 0.0, 1.0)), f.x), lerp(Grid(i + float3(0.0, 1.0, 1.0)), Grid(i + float3(1.0, 1.0, 1.0)), f.x), f.y);
    return lerp(a, b, f.z) * 2.0 - 1.0;
}

float3 AroundNorth(float3 p) { return float3(Turn.x * p.x + Turn.y * p.z, p.y, Turn.x * p.z - Turn.y * p.x); }

// How much air there is from a point at height h (in scale heights) toward a direction whose cosine with the zenith is cz.
float AirToward(float x, float h, float cz)
{
    float c = sqrt(x + h);
    if (cz >= 0.0) return c / (c * cz + 1.0) * exp(-h);
    float x0 = sqrt(max(1.0 - cz * cz, 0.0)) * (x + h);
    return 2.0 * sqrt(x0) * exp(min(x - x0, 40.0)) - c / (1.0 - c * cz) * exp(-h);
}

float3 Glowing(float t) { return t < 0.5 ? lerp(GlowA.rgb, GlowB.rgb, t * 2.0) : lerp(GlowB.rgb, GlowC.rgb, t * 2.0 - 1.0); }

// Lightning: each patch has a number of its own and lights up by itself, for a second or two, about one patch in three.
float Flash(float number)
{
    float id = floor(number * 255.0 + 0.5);
    float clock = GlowC.w * 0.55 + id * 0.618;
    float turn = floor(clock);
    float part = clock - turn;
    float lit = max(Hash(float2(id, turn)) - 0.64, 0.0) / 0.36;
    return sqrt(lit) * Square(sin(3.14159 * part)) * (0.8 + 0.2 * sin(part * 31.0));
}

#include "PlanetShown.fxh"

// ---- the planet

float4 Planet(float3 ray, int world)
{
    float3 d = normalize(ray);
    float3 o = Eye.xyz;
    float3 sun = Sun.xyz;
    float thin = Air.w;
    float top = 1.0 + max(thin * 9.0, Shape.y * 1.5);
    // The place where the ray passes nearest to the middle, and how far from it.
    float along = -dot(o, d);
    float nearest = dot(o, o) - along * along;
    float q = top * top - nearest;
    if (q <= 0.0 || along <= 0.0) return float4(0.0, 0.0, 0.0, 0.0);
    q = sqrt(q);
    float t0 = max(along - q, 0.0);
    float t1 = along + q;
    // The outline is one pixel wide.
    float hit = saturate((1.0 - sqrt(max(nearest, 0.0))) / (along * Eye.w) + 0.5);
    float g0 = along - sqrt(max(1.0 - nearest, 0.0));
    float x = 1.0 / thin;
    float3 extinction = Air.rgb + Haze.rgb + Soak.rgb;
    float3 colour = float3(0.0, 0.0, 0.0);
    float alpha = 0.0;
    float3 flow = float3(0.0, 0.0, 0.0);
    float sunlight = Sun.w;

    if (hit > 0.0)
    {
        float3 p = normalize(o + d * g0);
        float mu = dot(p, sun);
        float slant = max(dot(p, -d), 0.08);
        float foot = g0 * Eye.w * 0.5 * (1.0 + 1.0 / slant);
        float level = max(log2(g0 * Eye.w * (0.3 + 0.7 / slant) * Turn.z) - 0.45, 0.0);
        foot = max(foot, 0.9 / Turn.z);
        if (world == 1) flow = Wind(p);

        float3 ground = Colour(p, level, flow, world);
        float2 mask = Mask(p, level);
        float water = world == 2 ? mask.g : 0.0;
        float3 side = normalize(cross(float3(0.31, 0.87, 0.13), p));
        float3 other = cross(p, side);
        float h0 = Height(p, level, flow, world);
        float hx = Height(normalize(p + side * foot), level, flow, world);
        float hy = Height(normalize(p + other * foot), level, flow, world);
        float3 n = normalize(p - (side * (hx - h0) + other * (hy - h0)) * (Shape.x / foot) * (1.0 - water));

        // Long shadows near the day and night line.
        float open = 1.0;
        if (Turn.w > 0.5 && mu > -0.12 && mu < 0.6)
        {
            float3 toward = normalize(sun - p * mu);
            float s = foot * 2.0;
            for (int i = 0; i < 9; i++)
            {
                float line_ = h0 * Shape.x + s * mu + s * s * 0.5;
                float rise = Height(normalize(p + toward * s), level, flow, world) * Shape.x;
                open = min(open, 1.0 + (line_ - rise) / (s * 0.06 + 0.0002));
                s *= 1.62;
            }
            open = saturate(open);
        }

        float3 sunAir = exp(-extinction * (thin * AirToward(x, h0 * Shape.x / thin, mu)));
        float day = max(dot(n, sun), 0.0) * smoothstep(-0.03, 0.05, mu + 0.5 * Shape.x * h0);
        if (world == 1) day = lerp(day, saturate((dot(n, sun) + 0.12) / 1.12), 0.8) * smoothstep(-0.14, 0.10, mu);
        float shade = 1.0;
        if (mu > -0.05) shade = 1.0 - Shape.w * CloudLight.w * Cloud(AroundNorth(normalize(p + sun * (Shape.y / max(mu, 0.12)))), level, flow, world).r;
        float3 sky = (Air.rgb + Haze.rgb * 0.5) * (thin * 3.0 * smoothstep(-0.18, 0.5, mu)) + Dusk.w;
        float3 lit = ground * (SunColour.rgb * sunAir * (sunlight * day * open * shade) + sky * (sunlight * (0.4 + 0.6 * shade)));
        lit += ground * Dusk.rgb * (SunColour.w * exp(-Square((mu - 0.035) / 0.085)) * (0.35 + 0.65 * shade) * (0.4 + 0.6 * open));
        if (world == 1) lit *= lerp(0.72, 1.05, h0);
        if (world == 2 && water > 0.0)
        {
            float3 half_ = normalize(sun - d);
            float glint = 1.0 - max(dot(p, half_), 0.0);
            float fresnel = 0.02 + 0.98 * pow(1.0 - max(dot(half_, -d), 0.0), 5.0);
            float wind = 0.62 + 0.36 * Ripple(p * float3(10.0, 38.0, 10.0)) + 0.24 * Ripple(p * float3(40.0, 150.0, 40.0));
            lit += SunColour.rgb * float3(1.0, 0.97, 0.90) * sunAir * (water * 1.35 * sunlight * shade * (fresnel / 0.02) * wind
                * (0.62 * exp(-glint * 420.0) + 0.17 * exp(-glint * 60.0) + 0.05 * exp(-glint * 14.0)) * smoothstep(-0.02, 0.1, mu));
            lit += Air.rgb * (water * sunlight * thin * 5.0 * smoothstep(-0.1, 0.5, mu) * pow(1.0 - max(dot(p, -d), 0.0), 4.0));
        }

#ifdef RUST
        // The salt shines where the sun is mirrored in it, dust and rock hardly do.
        float rough = texCUBElod(RoughSampler, float4(p, level)).r;
        float wide = Square(Square(rough));
        float3 middle = normalize(sun - d);
        float facing = max(dot(n, middle), 0.0);
        float edge = 0.04 + 0.96 * pow(1.0 - max(dot(middle, -d), 0.0), 5.0);
        lit += SunColour.rgb * sunAir * (GlowB.w * sunlight * day * open * shade * edge * wide * 0.25 / Square(facing * facing * (wide - 1.0) + 1.0));
        // The storm drifts over the ground and takes its lightning along.
        mask = Mask(AroundNorth(p), level);
#endif
        float night = 1.0 - smoothstep(-0.10, 0.16, mu);
        float glow = mask.r;
        if (world == 0) lit += Glowing(glow) * (GlowA.w * glow * glow * lerp(0.007, 1.0, night));
#ifndef RUST
        if (world != 1) lit += GlowA.rgb * ground * (CloudDark.w * 0.8 * night * Mask(p, 5.6 + log2(Turn.z / 512.0)).r);
#endif
        if (world == 2) lit += lerp(GlowA.rgb, GlowC.rgb, saturate(glow * 1.3)) * (GlowA.w * glow * (1.0 - smoothstep(-0.10, 0.02, mu)));
        if (world == 1 && mu < -0.10 && glow > 0.0) lit += lerp(GlowA.rgb, GlowC.rgb, glow) * (GlowA.w * glow * Flash(mask.g) * (1.0 - smoothstep(-0.34, -0.12, mu)));
#ifdef RUST
        lit += lerp(GlowA.rgb, GlowC.rgb, glow) * (GlowA.w * glow * Flash(mask.g) * (1.0 - smoothstep(-0.24, -0.10, mu)));
#endif
        colour = lit * hit;
        alpha = hit;
    }

    // Clouds: one shell with a relief of its own.
    float shell = 1.0 + Shape.y;
    float c = shell * shell - nearest;
    float c0 = along - sqrt(max(c, 0.0));
    if (c > 0.0 && c0 > 0.0)
    {
        float3 p = normalize(o + d * c0);
        float mu = dot(p, sun);
        float slant = max(dot(p, -d), 0.08);
        float foot = c0 * Eye.w * 0.5 * (1.0 + 1.0 / slant);
        float level = max(log2(c0 * Eye.w * (0.3 + 0.7 / slant) * Turn.z) - 0.45, 0.0);
        foot = max(foot, 0.9 / Turn.z);
        float3 at = AroundNorth(p);
        float3 sunAt = AroundNorth(sun);
        float2 cover = Cloud(at, level, flow, world);
        float veil = Thin(at, max(level - 1.0, 0.0), flow, world);
        float a = cover.r * CloudLight.w;
        if (a + veil > 0.002)
        {
            float3 side = normalize(cross(float3(0.31, 0.87, 0.13), at));
            float3 other = cross(at, side);
            float hx = Cloud(normalize(at + side * foot), level, flow, world).g;
            float hy = Cloud(normalize(at + other * foot), level, flow, world).g;
            float3 n = normalize(at - (side * (hx - cover.g) + other * (hy - cover.g)) * (Shape.z / foot));
            float open = 1.0;
            if (Turn.w > 0.5 && mu > -0.12)
            {
                float3 toward = normalize(sunAt - at * mu);
                float s = foot * 2.0;
                for (int i = 0; i < 6; i++)
                {
                    float line_ = cover.g * Shape.z + s * max(mu, 0.02) + s * s * 0.5;
                    float2 there = Cloud(normalize(at + toward * s), level, flow, world);
                    open = min(open, 1.0 + (line_ - there.g * Shape.z * smoothstep(0.1, 0.6, there.r)) / (s * 0.25 + 0.0006));
                    s *= 1.8;
                }
                open = saturate(open);
            }
            float3 sunAir = exp(-extinction * (thin * AirToward(x, Shape.y / thin, mu)));
            float day = saturate((dot(n, sunAt) + 0.16) / 1.16) * smoothstep(-0.09, 0.06, mu);
#ifdef RUST
            // The storm stands high and keeps the sun longer.
            day = saturate((dot(n, sunAt) + 0.16) / 1.16) * smoothstep(-0.14, 0.02, mu);
#endif
            float3 sky = (Air.rgb + Haze.rgb * 0.5) * (thin * 3.5 * smoothstep(-0.18, 0.5, mu)) + Dusk.w;
            float3 white = lerp(CloudDark.rgb, CloudLight.rgb, saturate(a * 0.55 + cover.g * 0.55));
            float3 lit = white * (SunColour.rgb * sunAir * (sunlight * day * lerp(0.30, 1.0, open)) + sky * sunlight);
            lit += white * Dusk.rgb * (SunColour.w * 1.25 * exp(-Square((mu - 0.02) / 0.085)) * lerp(0.45, 1.0, open));
#ifdef RUST
            // Lightning inside the storm lights the cloud around it.
            lit += GlowA.rgb * (CloudDark.w * (1.0 - smoothstep(-0.24, -0.10, mu)) * Flash(Mask(at, 0.0).g) * Mask(at, 3.0 + log2(Turn.z / 512.0)).r * a * (0.5 + 0.9 * cover.g));
#endif
#ifndef RUST
            if (world != 1) lit += GlowA.rgb * (CloudDark.w * (1.0 - smoothstep(-0.1, 0.12, mu)) * Mask(p, 5.2 + log2(Turn.z / 512.0)).r * a * (0.5 + 0.9 * cover.g));
#endif
            float cloth = saturate(a + veil * 0.5 * CloudLight.w);
            cloth = 1.0 - pow(1.0 - cloth * 0.985, 0.6 / max(dot(p, -d), 0.25) + 0.4);
            cloth *= lerp(0.22, 1.0, hit) * saturate((shell - sqrt(max(nearest, 0.0))) / (along * Eye.w));
            colour = lerp(colour, lit, cloth);
            alpha = alpha + (1.0 - alpha) * cloth;
        }
    }

    // Air along the view ray.
    float step_ = (lerp(t1, g0, hit) - t0) / 14.0;
    float3 through = float3(1.0, 1.0, 1.0);
    float3 scattered = float3(0.0, 0.0, 0.0);
    float toSun = dot(d, sun);
    float even = 0.0597 * (1.0 + toSun * toSun);
    float ahead = 0.0796 * (1.0 - Haze.w * Haze.w) / pow(1.0 + Haze.w * Haze.w - 2.0 * Haze.w * toSun, 1.5);
    for (int i = 0; i < 14; i++)
    {
        float3 p = o + d * (t0 + step_ * (float(i) + 0.5));
        float r = length(p);
        float h = max(r - 1.0, 0.0) / thin;
        float mu = dot(p, sun) / r;
        float amount = exp(-h) * step_;
        float3 passed = exp(-extinction * amount);
        float3 sunAir = exp(-extinction * (thin * AirToward(x, h, mu)));
        float3 more = (Air.rgb * even + Haze.rgb * ahead) * sunAir + (Air.rgb + Haze.rgb) * sqrt(sunAir) * (0.0796 * Soak.w * smoothstep(-0.22, 0.35, mu));
        scattered += through * sqrt(passed) * more * amount;
        through *= passed;
    }
    colour = colour * through + scattered * SunColour.rgb * (sunlight * 2.2);
    float hidden = 1.0 - (1.0 - alpha) * dot(through, float3(0.3333, 0.3334, 0.3333));
    return float4(Shown(colour) * Show.x, hidden) * Show.y;
}

#ifdef RUST
float4 PSRust(VS_OUT i) : COLOR0 { return Planet(i.Ray.xyz, 3); }
technique Rust { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSRust(); } }
#else
float4 PSEmber(VS_OUT i) : COLOR0 { return Planet(i.Ray.xyz, 0); }
float4 PSTempest(VS_OUT i) : COLOR0 { return Planet(i.Ray.xyz, 1); }
float4 PSHaven(VS_OUT i) : COLOR0 { return Planet(i.Ray.xyz, 2); }

technique Ember { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSEmber(); } }
technique Tempest { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSTempest(); } }
technique Haven { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSHaven(); } }
#endif
