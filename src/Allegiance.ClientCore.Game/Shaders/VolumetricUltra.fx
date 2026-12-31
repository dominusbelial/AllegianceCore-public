// UL2 — the fire of the Ultra look. Volumes, times, sizes, vertex data and technique names are those of VolumetricNear.fx,
// which stays the shader of the hybrid. Differences:
//   1. Folds of a fixed size in the world: a base gets finer ones than a fighter, not the same ones larger.
//   2. The noise bends itself and billows, so the outline is cauliflower, and it rolls outwards as the ball grows.
//   3. Smoke shades itself: a second look at the density towards the light.
//   4. The first sample is shifted per pixel, and the steps are small only where the fire begins.
// Every parameter is set by VolumetricRenderer.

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

// ExplosionNoise.cs: two octaves of value noise; the four channels are the same noise at four places.
texture NoiseTexture;
sampler3D NoiseSampler = sampler_state
{
    Texture = <NoiseTexture>;
    MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = NONE;
    AddressU = Wrap; AddressV = Wrap; AddressW = Wrap;
};
#define NOISE_CELLS 16.0
#define NOISE(p) tex3Dlod(NoiseSampler, float4(p, 0.0))
float Billow(float n) { return 1.0 - abs(2.0 * n - 1.0); }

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

#define EXTINCTION 70.0
// Scales Brightness (30 by default) so that the hottest folds are a little over white and bloom.
#define BRIGHT 0.036
#define OCCLUSION 0.92
#define EROSION 0.86
#define EDGE 0.85
#define COOLING 0.90
#define TAIL_SECONDS 2.4
// Radius (world units, EDGE of the ball) from which the folds stop growing with the ball.
#define FOLD_RADIUS 30.0
// How far towards the light the second look goes, in ball radii.
#define SHADE_STEP 0.13

// Shape: the ball without noise at rad. n: coarse noise, its bend in bend.
float Coarse(float3 p, out float3 bend)
{
    float4 n = NOISE(p * (1.618 / NOISE_CELLS));
    bend = n.yzw - 0.5;
    return n.x;
}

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
    // Steps are small where the fire begins, larger in empty space and deep inside, where little can be seen.
    float stride = span / (steps * 0.7);
    float fine = lerp(1.0, 0.35, thin * thin);
    float share = thin * thin * EDGE / (2.0 * i.Radius);

    float tn = saturate(i.Age / max(0.045, i.Life));
    float coolT = saturate((tn - 0.18) / 0.82);
    float cool = coolT * coolT * (3.0 - 2.0 * coolT);
    float churn = lerp(3.2, 0.8, tn) * Time;
    float3 seed = float3(i.Seed, i.Seed * 0.871, i.Seed * 1.643);

    // Folds by metre: how much finer than the hybrid's, and how strong the extra octave is.
    float finer = max(1.0, sqrt(i.Radius / FOLD_RADIUS));
    float extra = saturate(finer - 0.8);
    // An octave smaller than two pixels only flickers. One pixel is about this much of a ball.
    float pixelInBall = 2.0 * InvViewportSize.y * length(i.Center - EyePos) / i.Radius;
    extra *= saturate(1.6 - pixelInBall * 85.0 * finer);

    float shift = 0.2 * frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
    float3 acc = 0.0;
    float trans = seen ? 1.0 : 0.0;
    #if __GLES__
    [loop]
    #endif
    float tt = t0 + shift * stride * fine, walked = stride;
    for (int idx = 0; idx < steps; idx++)
    {
        float3 lp = (EyePos + rd * tt - i.Center) * EDGE / max(i.Radius, 1e-4);
        float rad = length(lp);
        float base = 1.0 - smoothstep(0.30, 1.0, rad);
        walked = stride;
        // The noise never fills the outermost shell, so nothing is read there.
        [branch]
        if (base > 0.10)
        {
            // Rolling: the noise moves outwards more slowly than the ball grows.
            float3 p = lp * (2.2 * (1.0 + 0.35 * (1.0 - tn))) + seed + churn * float3(0.031, 0.019, 0.025);
            float3 bend;
            float n1 = Coarse(p * lerp(1.0, finer, 0.35), bend);
            float3 q = p * finer + bend * 0.9;
            float n2 = Billow(NOISE(q * (4.26 * 1.618 / NOISE_CELLS)).x);
            float n3 = Billow(NOISE((q + bend * 0.4) * (17.3 * 1.618 / NOISE_CELLS)).y);
            float n = 0.66 * n1 + 0.27 * (n2 - 0.24) + 0.16 * extra * (n3 - 0.74) + 0.03;
            float dens = max(0.0, base - (1.0 - n) * EROSION);
            dens *= smoothstep(1.04, 0.99, rad);
            if (dens > 0.004)
            {
                walked *= lerp(1.0, fine, trans);
                // Towards the light: less there means this side is lit.
                float3 ls = lp + LightDir * SHADE_STEP;
                float n1l = NOISE((p + LightDir * SHADE_STEP * 2.2) * lerp(1.0, finer, 0.35) * (1.618 / NOISE_CELLS)).x;
                float densL = max(0.0, 1.0 - smoothstep(0.30, 1.0, length(ls)) - (1.0 - (0.66 * n1l + 0.17)) * EROSION);
                float lit = exp(-densL * 5.0);

                // Heat sits deep and in the creases; the crust cools first.
                float crust = saturate(0.95 * rad + 2.6 * (0.50 - n) + 0.04 + 0.62 * cool);
                float heat = saturate(1.0 - crust);
                float heat2 = heat * heat;
                float3 fire = float3(1.0, 0.25, 0.035) * heat * 2.6 + float3(1.0, 0.50, 0.12) * heat2 * 5.0 + float3(1.0, 0.78, 0.45) * heat2 * heat2 * 9.0;
                fire = lerp(fire, fire * i.Tint, 0.45) * (1.0 - COOLING * cool);
                float3 smoke = lerp(float3(0.045, 0.036, 0.034), float3(0.46, 0.37, 0.31), lit * lit) + float3(1.0, 0.36, 0.10) * (0.9 * (1.0 - cool) * (1.0 - rad) * lit);
                float hot = saturate(heat * 2.2);
                float3 col = lerp(smoke, 0.0, hot) + fire;
                float a = 1.0 - exp(-dens * EXTINCTION * share * walked);
                acc += col * (trans * a);
                trans *= 1.0 - a;
            }
        }
        tt += walked;
        if (trans < 0.016 || tt > t1) break;
    }
    return float4(acc * (Brightness * BRIGHT), (1.0 - trans) * OCCLUSION) * DepthFadeScene(i, scene);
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
