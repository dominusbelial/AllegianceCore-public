// FX3 — the two shield-hit looks behind visuals.shieldHits.look. One patch per hit, lying on the shield ellipsoid of the
// struck ship (NG2B). World turns the patch's own space into the world:
//   the unit sphere is the shield, +z points at the hit, an angle of Wave.z radians from there is the patch's edge.
//
// Cells (A)   a net of hexagons that a ring of light runs over; single cells flicker behind it.
// Threads (B) ripples as on water, with threads of energy that run out of the hit.
//
// Output is light only (ONE, INVSRCCOLOR): it brightens what is behind it and never adds up beyond white.
//
// ShieldHit.ogl.mgfxo was not compiled from this file: tools/fx3-shield-shader/derive.py translates it (docs/SHADERS.md).
// Keep to the subset of HLSL that script knows: write 2.0 for a float, no swizzled assignments, no matrices in the PS.

#define VS_SHADERMODEL vs_3_0
#define PS_SHADERMODEL ps_3_0

float4x4 World;    // patch space to clip space
float4 Eye;        // the eye in patch space; w = fine structure (1 near, 0 far)
float4 Wave;       // x = age (0 at the hit, 1 at the end), y = seed, z = half angle of the patch, w = light
float4 Tint;       // colour; w = cells per radian
float4 Screen;     // pixel to depth picture: xy = scale, zw = offset
float4 Depth;      // x = near, y = far - near, z = 1 / the units over which the light fades before a surface

texture NoiseTexture;
sampler NoiseSampler = sampler_state
{
    Texture = <NoiseTexture>;
    MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = NONE;
    AddressU = Wrap; AddressV = Wrap;
};

// The scene's depth as LinearDepth.fx packs it. White (everything far away) where there is no true depth.
texture DepthTexture;
sampler DepthSampler = sampler_state
{
    Texture = <DepthTexture>;
    MinFilter = POINT; MagFilter = POINT; MipFilter = NONE;
    AddressU = Clamp; AddressV = Clamp;
};

struct VS_OUT { float4 Position : POSITION0; float4 At : TEXCOORD0; };

// A corner is (cos, sin, share of the half angle).
VS_OUT VS(float4 position : POSITION0)
{
    VS_OUT o;
    float angle = position.z * Wave.z;
    o.At = float4(position.xy * sin(angle), cos(angle), 1.0);
    o.Position = mul(o.At, World);
    o.At.w = o.Position.w;   // the distance from the camera along its view
    return o;
}

// The light fades where the shield dips into the hull, instead of ending on a sharp line.
float Open(float away, float2 pixel)
{
    float4 bytes = tex2D(DepthSampler, pixel * Screen.xy + Screen.zw);
    float scene = Depth.x + dot(bytes, float4(1.0, 1.0 / 255.0, 1.0 / 65025.0, 1.0 / 16581375.0)) * Depth.y;
    return smoothstep(0.0, 1.0, (scene - away) * Depth.z);
}

// How far the ring has run, in half angles: fast at first, then slower.
float Front() { return 1.05 * (1.0 - pow(1.0 - Wave.x, 1.8)); }

float Bell(float x, float width) { return exp(-(x * x) / (width * width)); }

// The bright point of the hit: a short flash, and a small ember that stays, so that every one of several hits has its own.
float Core(float r)
{
    float left = 1.0 - Wave.x;
    return 1.9 * exp(-r * r * 34.0) * left * sqrt(left) + 1.1 * exp(-r * r * 11.0) * exp(-Wave.x * 8.0);
}

// Brighter towards the outline of the shield but soft on it, and nothing right in front of the camera.
float Seen(float3 p)
{
    float3 to = Eye.xyz - p;
    float away = length(to);
    float facing = abs(dot(to, p)) / max(away, 0.001);
    float edge = 1.0 - facing;
    return (0.8 + 0.8 * edge * edge) * smoothstep(0.0, 0.17, facing) * smoothstep(0.35, 1.2, away);
}

float4 Finish(float light, float3 p, float r, float open)
{
    light = light * Seen(p) * (1.0 - smoothstep(0.70, 1.0, r)) * smoothstep(0.0, 0.25, 1.0 - Wave.x) * Wave.w * open;
    float3 colour = lerp(Tint.rgb, float3(1.0, 1.0, 1.0), smoothstep(0.45, 1.5, light) * 0.85);
    return float4(1.0 - exp(-colour * light * 1.35), 0.0);
}

// The hexagon a point lies in: xy = the point from its middle, zw = its number.
float4 Hexagon(float2 p)
{
    float2 s = float2(1.0, 1.7320508);
    float4 c = floor(float4(p / s, (p - float2(0.5, 0.8660254)) / s)) + 0.5;
    float2 a = p - c.xy * s;
    float2 b = p - (c.zw + 0.5) * s;
    return dot(a, a) < dot(b, b) ? float4(a, c.xy) : float4(b, c.zw + 0.5);
}

float4 Cells(float3 p, float open)
{
    float angle = acos(clamp(p.z, -1.0, 1.0));
    float r = angle / Wave.z;
    float left = 1.0 - Wave.x;
    float2 at = p.xy / max(length(p.xy), 0.0001) * angle * Tint.w;
    float4 cell = Hexagon(at);
    float2 q = abs(cell.xy);
    float side = max(dot(q, float2(0.5, 0.8660254)), q.x);
    float net = smoothstep(lerp(0.20, 0.42, Eye.w), 0.49, side);
    // Cells light up as a whole: by the distance of their middle, not of the pixel.
    float middle = length(at - cell.xy) / (Tint.w * Wave.z);
    float front = Front();
    float ring = Bell(middle - front, 0.15);
    float behind = 1.0 - smoothstep(front - 0.10, front + 0.04, middle);
    float dice = frac(sin(dot(cell.zw, float2(127.1, 311.7)) + Wave.y * 6.0) * 43758.5);
    float glitter = lerp(0.6, smoothstep(0.35, 1.0, dice) * (0.7 + 0.5 * sin(dice * 40.0 + Wave.x * 26.0)), Eye.w);
    float light = net * (1.05 * ring * (0.35 + left) + 0.50 * behind * left * left)
        + 0.42 * ring * (0.35 + 0.8 * dice) * left + 0.30 * behind * glitter * left * left;
    return Finish(light + Core(r), p, r, open);
}

float4 Threads(float3 p, float open)
{
    float angle = acos(clamp(p.z, -1.0, 1.0));
    float r = angle / Wave.z;
    float left = 1.0 - Wave.x;
    float2 at = p.xy / max(length(p.xy), 0.0001) * angle;
    float4 soft = tex2D(NoiseSampler, at * 0.55 + float2(Wave.y, Wave.y * 0.37));
    float bent = r + (soft.r - 0.5) * 0.16 * r * Eye.w;
    float front = Front();
    float rings = Bell(bent - front, 0.055 + 0.05 * Wave.x)
        + 0.62 * Bell(bent - front + 0.24, 0.05) * smoothstep(0.24, 0.34, front)
        + 0.36 * Bell(bent - front + 0.46, 0.05) * smoothstep(0.46, 0.56, front);
    float behind = 1.0 - smoothstep(front - 0.06, front + 0.03, bent);
    // Long, thin ridges that run outwards. Three rounds of the noise fit the circle, so there is no seam.
    float turn = atan2(p.y, p.x) * 0.1591549;
    float ridge = tex2D(NoiseSampler, float2(turn * 2.0 + (soft.g - 0.5) * 0.12, r * 0.16 - Wave.x * 0.10 + Wave.y)).b;
    float thread = smoothstep(0.50, 0.86, ridge) * smoothstep(0.06, 0.42, r) * (1.15 - r);
    float light = rings * (0.25 + 0.85 * left) * smoothstep(-0.02, 0.22, Wave.x) + (1.25 * thread * lerp(0.4, 1.0, Eye.w) + 0.16) * behind * left * sqrt(left);
    return Finish(light + Core(r), p, r, open);
}

float4 PSCells(VS_OUT i, float2 pixel : VPOS) : COLOR0 { return Cells(normalize(i.At.xyz), Open(i.At.w, pixel)); }
float4 PSThreads(VS_OUT i, float2 pixel : VPOS) : COLOR0 { return Threads(normalize(i.At.xyz), Open(i.At.w, pixel)); }

technique Cells { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSCells(); } }
technique Threads { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSThreads(); } }
