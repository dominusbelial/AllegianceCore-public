// FX2 — the raymarched explosion for the ejecta look (visuals.explosions.ejecta). Same volumes, noise, colours,
// parameters and technique names as Volumetric.fx, which stays the shader when the flag is off. Differences:
//
//   1. Light and extinction follow the PATH LENGTH through the ball, not the step count. Volumetric.fx spends a fixed
//      extinction per step, so any ray that touches the ball is opaque after a few steps, however short its path. That
//      draws a flat disc, flattest against a hull, where the path is shortest (VX1). It also makes a blast dimmer the
//      more steps it gets. Here the step count changes only how finely the ball is sampled.
//   2. Radius is the outermost distance at which the ball is dense enough to show: EDGE x its CURRENT radius. The CPU
//      applies the growth curve (VolumetricTiming.RadiusFrac) and sizes the quad to match, so the steps are spent inside
//      the ball instead of in the empty space around it.
//   3. Heat follows depth and noise: white-hot folds inside, cooler crust outside. Volumetric.fx takes the heat from
//      the density, which hardly varies inside the ball. The noise also bites deeper, so the outline is ragged.
//   4. The ball thins out over its smoke tail instead of disappearing whole when the tail ends. Its timing is the same.
//   5. The output is premultiplied, drawn (ONE, INVSRCALPHA): near folds partly hide far ones instead of all adding up
//      to white.
//
// NearLook in State/VolumetricNearQuality.cs mirrors the constants. tools/fx2-near-shader/derive.py can derive the
// compiled file from Volumetric.ogl.mgfxo where no shader compiler is installed; scripts/build-shaders.sh compiles
// this source like any other.

#if OPENGL
#define VS_SHADERMODEL vs_3_0
#if __GLES__
#define PS_SHADERMODEL ps_4_0
#else
#define PS_SHADERMODEL ps_3_0
#endif
#endif

float4x4 WorldViewProj;
float4x4 WorldView;
float2 InvViewportSize;    // 0.5/VPx, 0.5/VPy
float Near;
float InvRange;
float3 EyePos;             // camera eye (world)
float3 ViewForward;        // P834b — camera forward axis (unit, world); the
                           // view-axis cosine of a ray is dot(rd, ViewForward)
float3 LightDir;           // world unit dir for the cheap self-shadow bias
float Time;                // global seconds (drives churn/flow)
float Brightness;          // P579 — additive-brightness scale (set from code)

texture DepthTexture;
sampler DepthSampler = sampler_state
{
    Texture = <DepthTexture>;
    MinFilter = POINT; MagFilter = POINT; MipFilter = NONE;
    AddressU = Clamp; AddressV = Clamp;
};
float4 DecodeFloatRGBA(float4 rgba)
{ return dot(rgba, float4(1.0, 1.0/255.0, 1.0/65025.0, 1.0/16581375.0)); }

#if __GLES__
// ---------------------------------------------------------------------------
// ALU 3D value noise (GLES2-safe: no texture fetches, works everywhere).
// ---------------------------------------------------------------------------
float Hash3(float3 p)
{
    p = frac(p * 0.3183099 + 0.1);
    p *= 17.0;
    return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
}
float Noise(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float n000 = Hash3(i), n100 = Hash3(i + float3(1,0,0));
    float n010 = Hash3(i + float3(0,1,0)), n110 = Hash3(i + float3(1,1,0));
    float n001 = Hash3(i + float3(0,0,1)), n101 = Hash3(i + float3(1,0,1));
    float n011 = Hash3(i + float3(0,1,1)), n111 = Hash3(i + float3(1,1,1));
    return lerp(
        lerp(lerp(n000,n100,f.x), lerp(n010,n110,f.x), f.y),
        lerp(lerp(n001,n101,f.x), lerp(n011,n111,f.x), f.y),
        f.z);
}
// 4-octave fBm (feasibility-measured body ~120 ps_3_0 instructions/iteration).
float Fbm(float3 p)
{
    float sum = 0.0;
    float amp = 0.5;
    float freq = 1.618;
    float n1 = Noise(p*freq)*amp;            sum += n1; amp *= 0.5; freq *= 2.061;
    float n2 = Noise(p*freq)*amp;            sum += n2; amp *= 0.5; freq *= 2.067;
    float n3 = Noise(p*freq)*amp;            sum += n3; amp *= 0.5; freq *= 2.053;
    float n4 = Noise(p*freq)*amp;            sum += n4;
    return sum / (0.5+0.25+0.125+0.0625);
}

#else
// HX1 — the same four octaves of value noise from a texture (ExplosionNoise.cs): it holds two of them, and is read at two
// scales. Computed, they took 32 hashes a step and most of the time of a blast.
texture NoiseTexture;
sampler3D NoiseSampler = sampler_state
{
    Texture = <NoiseTexture>;
    MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = NONE;
    AddressU = Wrap; AddressV = Wrap; AddressW = Wrap;
};
#define NOISE_CELLS 16.0
float Fbm(float3 p)
{
    p *= 1.618 / NOISE_CELLS;
    return 0.8 * tex3Dlod(NoiseSampler, float4(p, 0.0)).x + 0.2 * tex3Dlod(NoiseSampler, float4(p * 4.26, 0.0)).x;
}
#endif

// Per-sub-volume vertex attributes (repeated across the quad's 4 verts).
struct VS_IN
{
    float4 Pos   : POSITION0;   // world corner position
    float3 Center: TEXCOORD0;   // sub-volume centre (world)
    float  Radius: TEXCOORD1;   // current radius (world)
    float3 Tint  : TEXCOORD2;   // native type tint (rgb)
    float  Age   : TEXCOORD3;   // seconds since this sub-volume's birth
    float  Life  : TEXCOORD4;   // total life seconds
    float  Seed  : TEXCOORD5;   // per-volume seed
};
struct VS_OUT
{
    float4 Pos      : POSITION0;
    float3 WorldPos : TEXCOORD0;
    float3 Center   : TEXCOORD1;
    float  Radius   : TEXCOORD2;
    float3 Tint     : TEXCOORD3;
    float  Age      : TEXCOORD4;
    float  Life     : TEXCOORD5;
    float  Seed     : TEXCOORD6;
    float  ViewDepth: TEXCOORD7; // positive view distance (for depth fade)
};
#if __GLES__
// Reflection cannot accept POSITION and VPOS as two system positions.
struct PS_IN
{
    float3 WorldPos : TEXCOORD0;
    float3 Center   : TEXCOORD1;
    float  Radius   : TEXCOORD2;
    float3 Tint     : TEXCOORD3;
    float  Age      : TEXCOORD4;
    float  Life     : TEXCOORD5;
    float  Seed     : TEXCOORD6;
    float  ViewDepth: TEXCOORD7; // positive view distance (for depth fade)
};
#define PIXEL_INPUT PS_IN
#define PIXEL_POSITION float4
#define PIXEL_XY(v) v.xy
#else
#define PIXEL_INPUT VS_OUT
#define PIXEL_POSITION float2
#define PIXEL_XY(v) v
#endif
VS_OUT VS(in VS_IN i)
{
    VS_OUT o;
    o.Pos = mul(i.Pos, WorldViewProj);
    float4 vp = mul(i.Pos, WorldView);
    o.ViewDepth = -vp.z;
    o.WorldPos = i.Pos.xyz;
    o.Center = i.Center; o.Radius = i.Radius; o.Tint = i.Tint;
    o.Age = i.Age; o.Life = i.Life; o.Seed = i.Seed;
    return o;
}

// P579 — ray–sphere intersection in camera-relative space. Returns false when
// the ray misses (the caller then clip()s — no square edges, saved fill).
bool RaySphere(float3 ro, float3 rd, float3 center, float radius, out float t0, out float t1)
{
    float3 l = center - ro;
    float tca = dot(l, rd);
    float d2 = dot(l, l) - tca * tca;
    float rr = radius * radius;
    if (d2 > rr) { t0 = t1 = 0.0; return false; }
    float thc = sqrt(max(rr - d2, 0.0));
    float tA = tca - thc;
    float tB = tca + thc;
    if (tB < 0.0) { t0 = t1 = 0.0; return false; }
    t0 = max(tA, 0.0);
    t1 = tB;
    return true;
}

// Temperature ramp: white-hot core -> orange -> red -> smoke, cooled by 'cool'
// (0 hot .. 1 cold) and tinted by the native type tint.
float3 Ramp(float d, float cool, float3 tint)
{
    float3 core = float3(1.0, 0.975, 0.90);
    float3 hot  = float3(1.0, 0.58, 0.10);
    float3 red  = float3(0.62, 0.12, 0.018);
    float3 smoke= float3(0.078, 0.064, 0.056);
    float t = d;
    float3 c;
    if (t < 0.5) c = lerp(core, hot, t * 2.0);
    else if (t < 0.85) c = lerp(hot, red, (t - 0.5) / 0.35);
    else c = lerp(red, smoke, (t - 0.85) / 0.15);
    c = lerp(c, smoke, cool * 0.85);        // cool toward smoke with age
    c = lerp(c, c * tint, 0.55);            // native type tint (strong: mine reads violet)
    return c;
}

// Depth-soft intersection: fade where the opaque scene's linear depth is
// closer than this fragment (melts the volume onto hulls instead of slicing).
// P834 — the scene depth is fetched ONCE per fragment in the pixel shader and
// passed here and to ClampVisible (P579's DepthFade used its own fetch).
float DepthFadeScene(PIXEL_INPUT i, float scene)
{
    float vol = (i.ViewDepth - Near) * InvRange;
    // Same normalized-depth slope as SoftParticle.fx (SoftnessInv = 1/0.004,
    // LinearDepth.SoftnessNormalized); P573's 1/8 faded every volume to ~0.
    float softInv = 250.0;
    return saturate((scene - vol) * softInv);
}

// P834 — clamp a ray-sphere interval to the VISIBLE depth range, in
// camera-relative space: never start before the near plane, never march past the
// opaque scene. `tNear`/`tScene` are ray distances (the depth is measured along
// the view axis, so divide by cos = the ray's view-axis cosine). Returns false
// when nothing survives (the shader clip()s — the volume is entirely inside the
// near plane or behind geometry). Mirrors
// VolumetricGeometry.ClampVisibleRange (P834/P834b tests).
//
// The cosine comes from ViewForward, not the view matrix: see the header of Volumetric.fx (P834b).
bool ClampVisible(float3 rd, float scene, inout float t0, inout float t1)
{
    float cosView = dot(rd, ViewForward);
    float invZ = 1.0 / max(1e-4, cosView);
    float tNear = Near * invZ;
    // scene is (viewDist - Near) * InvRange, so viewDist = scene / InvRange + Near.
    float tScene = (scene / max(1e-6, InvRange) + Near) * invZ;
    t0 = max(t0, tNear);
    t1 = min(t1, tScene);
    return t1 > t0;
}

// Optical depth of a full diameter at density 1, the light that goes with it, and how much a ball hides what is behind.
#define EXTINCTION 30.0
#define EMISSION 0.60
#define OCCLUSION 0.75
// How deep the noise bites into the ball.
#define EROSION 0.80
// Beyond this share of the radius the noise (never above about 0.8) always leaves nothing.
#define EDGE 0.85
// Ramp position (0 white-hot, 1 smoke) = CRUST * distance from the centre + FOLDS * (0.5 - noise) + CORE.
#define CRUST 0.62
#define FOLDS 2.6
#define CORE 0.10
// Share of the light lost once the ball has cooled to smoke.
#define COOLING 0.78
// VolumetricExplosionSampler.SmokeTailSeconds.
#define TAIL_SECONDS 2.4

float4 March(PIXEL_INPUT i, float2 pixel, int steps)
{
    float3 rd = normalize(i.WorldPos - EyePos);
    float t0, t1;
    bool seen = RaySphere(EyePos, rd, i.Center, i.Radius, t0, t1);
    float scene = DecodeFloatRGBA(tex2D(DepthSampler, pixel * InvViewportSize)).x;
    seen = ClampVisible(rd, scene, t0, t1) && seen;
    clip(seen ? 1.0 : -1.0);
    float span = max(t1 - t0, 1e-4);
    float thin = saturate(1.0 - (i.Age - i.Life) / TAIL_SECONDS);
    float stepShare = thin * thin * span * EDGE / (2.0 * i.Radius) / steps;  // this step's share of a full diameter

    float tn = saturate(i.Age / max(0.045, i.Life));        // film clock (P582b), as in Volumetric.fx
    float coolT = saturate((tn - 0.25) / 0.75);
    float cool = coolT * coolT * (3.0 - 2.0 * coolT);
    float churn = lerp(3.2, 0.8, tn) * Time;

    float3 acc = 0.0;
    // HX1 — a pixel that is discarded still walks the loop, because its neighbours need its texture reads. With nothing left to
    // shine through it leaves after one step; balls hidden behind a hull cost ten times as much without this.
    float trans = seen ? 1.0 : 0.0;
    #if __GLES__
    [loop]
    #endif
    for (int idx = 0; idx < steps; idx++)
    {
        float tt = t0 + (idx + 0.5) / steps * span;
        float3 lp = (EyePos + rd * tt - i.Center) * EDGE / max(i.Radius, 1e-4);
        float rad = length(lp);
        float base = 1.0 - smoothstep(0.35, 1.0, rad);
        float n = Fbm(lp * 2.2 + float3(churn*0.031, churn*0.019, churn*0.025)
                      + float3(i.Seed, i.Seed*0.871, i.Seed*1.643));
        float dens = max(0.0, base - (1.0 - n) * EROSION);
        dens *= smoothstep(1.04, 0.99, rad);
        if (dens > 0.006)
        {
            float3 col = Ramp(saturate(CRUST * rad + FOLDS * (0.5 - n) + CORE), cool, i.Tint);
            float shade = 0.5 + 0.5 * saturate(dot(rd, LightDir) * 0.5 + 0.5);
            acc += col * (dens * trans * shade) * (EMISSION * (1.0 - COOLING * cool) * stepShare);
            trans *= exp(-dens * EXTINCTION * stepShare);
        }
        if (trans < 0.016) break;
    }
    return float4(acc * 4.0 * Brightness, (1.0 - trans) * OCCLUSION) * DepthFadeScene(i, scene);
}

float4 PS_Minimal(PIXEL_INPUT i, in PIXEL_POSITION vpos: VPOS0) : COLOR0 { return March(i, PIXEL_XY(vpos), 48); }
float4 PS_Low(PIXEL_INPUT i, in PIXEL_POSITION vpos: VPOS0) : COLOR0 { return March(i, PIXEL_XY(vpos), 64); }
float4 PS_Med(PIXEL_INPUT i, in PIXEL_POSITION vpos: VPOS0) : COLOR0 { return March(i, PIXEL_XY(vpos), 128); }

technique RaymarchMinimal { pass Pass0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PS_Minimal(); } }
technique RaymarchLow   { pass Pass0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PS_Low(); } }
technique RaymarchMed   { pass Pass0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PS_Med(); } }
// 128 steps already sample the finest noise octave twice; the two higher names exist so both shaders offer the same set.
technique RaymarchHigh  { pass Pass0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PS_Med(); } }
technique RaymarchUltra { pass Pass0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PS_Med(); } }
