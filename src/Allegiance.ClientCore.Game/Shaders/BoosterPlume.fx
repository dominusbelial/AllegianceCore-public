// BP1 — looks A and B of a booster's exhaust, behind visuals.booster.look: the flame in each nozzle, and the smoke behind it.
//
// Flame: a six-sided tube around the flame; the pixel shader walks along the view ray through it, in the nozzle's own space:
//   +z is backwards, away from the ship, z = 0 is the opening, one unit is the nozzle's radius. So a flame has the right shape
//   from every side, also from straight behind, and it bends with Bend in a turn.
// Puff: a card that faces the eye, stretched along the stream; x runs along the stream, y across it, both -1..1.
//
// Output is premultiplied (ONE, INVSRCALPHA): rgb is light, a is how much of the scene behind is hidden.
// BoosterPlume.ogl.mgfxo was not compiled from this file: tools/bp1-booster-shader/derive.py translates it (docs/SHADERS.md).
// Keep to the subset of HLSL that script knows: write 2.0 for a float, no swizzled assignments, no matrices in the PS.

#define VS_SHADERMODEL vs_3_0
#define PS_SHADERMODEL ps_3_0

float4x4 ViewProj;

texture NoiseTexture;
sampler NoiseSampler = sampler_state
{
    Texture = <NoiseTexture>;
    MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = NONE;
    AddressU = Wrap; AddressV = Wrap;
};

struct VS_OUT
{
    float4 Position : POSITION0;
    float4 Local : TEXCOORD0;    // flame: the point in the nozzle's space, w = clock in seconds.   puff: xy = the card, z = age 0..1, w = clock
    float4 Eye : TEXCOORD1;      // flame: the eye there, w = length.                               puff: xyz = towards the light (x, y on the card, z to the eye), w = heat
    float4 Shape : TEXCOORD2;    // flame: x = kick, y = detail 0..1, z = light, w = seed.          puff: x = stretch, y = detail, z = density, w = seed
    float4 Bend : TEXCOORD3;     // flame: xy = where the tip is beside the axis.                   puff: rgb = colour of the side in shadow
    float4 Main : COLOR0;        // flame: r = 1 for B's colours (simple flame).                      puff: rgb = colour of the lit side
};

// position.w is the depth to test with: that of the flame's axis, or a flame would stop where its tube enters the hull.
VS_OUT VS(float4 position : POSITION0, float4 local : TEXCOORD0, float4 eye : TEXCOORD1, float4 shape : TEXCOORD2,
    float4 bend : TEXCOORD3, float4 main : COLOR0)
{
    VS_OUT o;
    o.Position = mul(float4(position.xyz, 1.0), ViewProj);
    o.Position.z = position.w * o.Position.w;
    o.Local = local; o.Eye = eye; o.Shape = shape; o.Bend = bend; o.Main = main;
    return o;
}

float4 Noise(float2 uv) { return tex2D(NoiseSampler, uv); }
float Soft(float a, float b, float x) { float t = saturate((x - a) / (b - a)); return t * t * (3.0 - 2.0 * t); }

// ---- flame -----------------------------------------------------------------------------------------------------------
// Where the ray comes closest to the axis: x = place on it, y = distance.
float2 Closest(float3 ro, float3 rd, float len)
{
    float d = dot(ro, rd);
    float z = clamp((ro.z - rd.z * d) / max(1.0 - rd.z * rd.z, 0.0001), 0.0, len);
    float3 v = ro + rd * (rd.z * z - d) - float3(0.0, 0.0, z);
    return float2(z, length(v));
}

// The eye moved so that the bent flame is straight where the ray meets it.
float3 Straight(float3 ro, float3 rd, float len, float2 bend)
{
    float h = Closest(ro, rd, len).x / len;
    float3 a = ro - float3(bend * h * h, 0.0);
    h = 0.5 * (h + Closest(a, rd, len).x / len);
    return ro - float3(bend * h * h, 0.0);
}

// The part of the ray inside the tube of radius w: x = from, y = until.
float2 Inside(float3 ro, float3 rd, float w, float len)
{
    float a = max(dot(rd.xy, rd.xy), 0.00001), b = dot(ro.xy, rd.xy), c = dot(ro.xy, ro.xy) - w * w;
    float q = b * b - a * c;
    float s = sqrt(max(q, 0.0));
    float down = abs(rd.z) < 0.0001 ? 0.0001 : rd.z;
    float z0 = -ro.z / down, z1 = (len - ro.z) / down;
    float from = max(max((-b - s) / a, min(z0, z1)), 0.0), until = min((-b + s) / a, max(z0, z1));
    return q <= 0.0 ? float2(0.0, 0.0) : float2(from, max(until, from));
}

// How wide the jet is over its length: it swells just behind the nozzle and runs out in a point.
float Wide(float h) { return (0.80 + 0.55 * Soft(0.0, 0.16, h)) * (1.0 - 0.72 * Soft(0.18, 1.0, h)); }

float3 JetHot() { return float3(1.0, 0.95, 0.86); }
float3 JetWarm() { return float3(1.0, 0.56, 0.17); }
float3 BlazeHot() { return float3(1.0, 0.86, 0.58); }
float3 BlazeWarm() { return float3(1.0, 0.40, 0.08); }
float3 JetEdge() { return float3(0.30, 0.42, 1.0); }

// Seen from behind a ray runs along the flame and comes closest to its axis at the tip, where there is no light left. There the
// simple flame looks at the cross-section near the nozzle: x = glow, y = core.
float2 EndOn(float3 ro, float3 rd, float len)
{
    float down = abs(rd.z) < 0.0001 ? 0.0001 : rd.z;
    float t = (0.12 * len - ro.z) / down;
    float3 p = ro + rd * t;
    float r2 = dot(p.xy, p.xy), w = Wide(0.12);
    return float2(exp(-r2 / (w * w * 0.75)) * 0.87, exp(-r2 / (w * w * 0.20)) * 0.75) * Soft(0.70, 1.0, abs(rd.z)) * (t > 0.0 ? 1.0 : 0.0);
}

// The simple flame: what Low effects draw, and what every flame becomes far away. Light through the middle of a soft tube.
float4 Plain(float3 ro, float3 rd, float len, float4 S, float3 hot, float3 warm)
{
    float2 g = Closest(ro, rd, len);
    float h = g.x / len, w = Wide(h);
    float glow = exp(-g.y * g.y / (w * w * 0.75)) * pow(1.0 - h, 1.1), core = exp(-g.y * g.y / (w * w * 0.16)) * exp(-h * 3.6) * Soft(1.0, 0.60, h);
    float2 end = EndOn(ro, rd, len);
    glow = max(glow, end.x); core = max(core, end.y);
    return float4(lerp(warm * glow * 0.95, hot * 1.25, saturate(core)), core * 0.45);
}

float4 FlamePlain(float4 P, float4 E, float4 S, float4 B, float4 C)
{
    float3 rd = normalize(P.xyz - E.xyz);
    float3 ro = Straight(E.xyz, rd, E.w, B.xy);
    float2 g = Inside(ro, rd, 2.6, E.w);
    return Plain(ro, rd, E.w, S, lerp(JetHot(), BlazeHot(), C.r), lerp(JetWarm(), BlazeWarm(), C.r)) * (g.y > g.x ? S.z : 0.0);
}

// A: shock diamonds. The jet narrows and swells in cells; each cell ends in a bright disc. The cells breathe and shiver.
float4 FlameJet(float4 P, float4 E, float4 S, float4 B, float4 C)
{
    float len = E.w, time = P.w;
    float3 rd = normalize(P.xyz - E.xyz);
    float3 ro = Straight(E.xyz, rd, len, B.xy);
    float2 g = Inside(ro, rd, 2.6, len);
    float stride = (g.y - g.x) / 14.0;
    float shiver = Noise(float2(time * 0.9 + S.w, S.w * 3.1)).r - 0.5;
    float cell = len * 0.150 * (1.0 + 0.10 * shiver + 0.5 * S.x);
    // Seen from behind one step passes several cells: there they melt together instead of flickering.
    float sharp = max(0.24, stride * abs(rd.z) / cell);
    float body = 0.0, core = 0.0, edge = 0.0;
    for (int i = 0; i < 14; i++)
    {
        float3 p = ro + rd * (g.x + (float(i) + 0.5) * stride);
        float h = saturate(p.z / len), r2 = dot(p.xy, p.xy);
        float w = Wide(h);
        float x = p.z / cell - 0.10 * sin(time * 23.0 + S.w * 40.0) + 0.35 * shiver;
        float pinch = 0.5 + 0.5 * cos(x * 6.2832);
        float fades = exp(-h * 2.4);
        float in_ = w * (0.66 - 0.16 * pinch * fades);
        body += exp(-r2 / (w * w * 0.62)) * pow(1.0 - h, 1.15);
        core += 1.35 * exp(-r2 / (in_ * in_ * 0.40)) * exp(-h * 3.0) * Soft(1.0, 0.60, h);
        float off = (frac(x) - 0.5) / sharp;
        core += 1.5 * exp(-off * off) * (0.24 / sharp) * exp(-r2 / (w * w * 0.16)) * exp(-h * 2.6) * Soft(0.0, 0.04, h) * Soft(1.0, 0.60, h);
        float skin = sqrt(r2) - w * 1.02;
        edge += exp(-skin * skin * 9.0) * exp(-h * 5.5) * Soft(1.0, 0.60, h);
    }
    // Streaks that rush backwards in the thin outer gas.
    float2 q = Closest(ro, rd, len);
    float rush = 0.70 + 0.60 * Noise(float2(q.x * 0.035 - time * 1.9 + S.w, q.y * 0.16 + S.w * 5.0)).r;
    // The rest of the core's light runs out before the tube ends, or the tip would show its cut.
    float lit = 1.0 - exp(-body * stride * 0.62 * rush), hot = 1.0 - exp(-core * stride * 1.15);
    float3 colour = lerp(JetWarm(), float3(1.0, 0.30, 0.07), Soft(0.30, 0.95, q.x / len)) * lit * 1.05
        + JetEdge() * (1.0 - exp(-edge * stride * 0.30)) * (0.75 + 0.8 * S.x);
    colour = lerp(colour, JetHot() * (1.28 + 0.35 * S.x), hot);
    float4 full = float4(colour, hot * 0.55 + lit * 0.10);
    return lerp(Plain(ro, rd, len, S, JetHot(), JetWarm()), full, S.y) * S.z * (g.y > g.x ? 1.0 : 0.0);
}

// B: a burning tongue. Noise that rushes backwards tears its edge, the more the farther from the nozzle.
float4 FlameBlaze(float4 P, float4 E, float4 S, float4 B, float4 C)
{
    float len = E.w, time = P.w;
    float3 rd = normalize(P.xyz - E.xyz);
    float3 ro = Straight(E.xyz, rd, len, B.xy);
    float2 g = Inside(ro, rd, 3.4, len);
    float stride = (g.y - g.x) / 10.0;
    float fire = 0.0, core = 0.0, soot = 0.0;
    for (int i = 0; i < 10; i++)
    {
        float3 p = ro + rd * (g.x + (float(i) + 0.5) * stride);
        float h = saturate(p.z / len);
        // Long licks: the pattern is stretched along the stream and rushes backwards with it.
        float a = Noise(float2(p.z * 0.020 - time * 0.80 + S.w, p.x * 0.085 + S.w * 7.0)).r;
        float b = Noise(float2(p.z * 0.036 - time * 1.45 + S.w * 3.0, p.y * 0.110 + S.w * 5.0)).g;
        // The tongue whips to the side as well.
        float2 sway = float2(a - 0.5, b - 0.5) * (2.2 * h + 0.6 * h * S.x);
        float r = length(p.xy + sway);
        float w = (0.85 + 0.95 * Soft(0.0, 0.30, h)) * (1.0 - 0.55 * Soft(0.45, 1.0, h));
        float torn = r / w + (a + b - 0.90) * (0.30 + 1.05 * h);
        float dens = Soft(1.35, -0.10, torn) * (1.0 - Soft(0.35, 1.0, h + 0.40 * (b - 0.5))) * Soft(1.0, 0.70, h);
        fire += dens * dens * (1.6 - 0.9 * h);
        core += Soft(0.80, 0.0, torn) * exp(-h * 2.0) * Soft(0.75, 0.25, h);
        soot += dens * Soft(0.35, 0.9, h);
    }
    float2 q = Closest(ro, rd, len);
    float lit = 1.0 - exp(-fire * stride * 0.42), hot = 1.0 - exp(-core * stride * 0.80);
    float3 colour = lerp(BlazeWarm(), float3(0.85, 0.16, 0.04), Soft(0.25, 0.85, q.x / len)) * lit * 1.10;
    colour = lerp(colour, float3(1.0, 0.64, 0.20) * 1.15, saturate(lit * lit * 1.5 * exp(-q.x / len * 2.2)));
    colour = lerp(colour, BlazeHot() * (1.25 + 0.35 * S.x), hot);
    float4 full = float4(colour, saturate(hot * 0.5 + lit * 0.22 + 0.25 * (1.0 - exp(-soot * stride * 0.5))));
    return lerp(Plain(ro, rd, len, S, BlazeHot(), BlazeWarm()), full, S.y) * S.z * (g.y > g.x ? 1.0 : 0.0);
}

// ---- smoke -----------------------------------------------------------------------------------------------------------
float4 PuffPlain(float4 P, float4 E, float4 S, float4 B, float4 C)
{
    float d2 = dot(P.xy, P.xy);
    float body = exp(-d2 * 2.4) * saturate((1.0 - d2) * 2.0);
    float a = body * S.z;
    float3 ember = lerp(float3(0.75, 0.10, 0.02), float3(1.0, 0.45, 0.12), E.w);
    return float4(lerp(B.rgb, C.rgb, 0.6) * a + ember * E.w * a * 1.5, a * (1.0 - 0.5 * E.w));
}

float4 Puff(float4 P, float4 E, float4 S, float4 B, float4 C)
{
    // The pattern keeps its scale when a card is stretched, and churns slowly as the puff ages.
    float2 uv = float2(P.x * S.x, P.y) * 0.13 + float2(S.w * 7.3, S.w * 3.7);
    float4 n = Noise(uv + float2(P.z * 0.05, 0.0)), m = Noise(uv * 2.3 + float2(0.0, P.z * 0.10));
    float lumps = n.r * 0.65 + m.g * 0.35;
    float d = length(P.xy);
    float body = Soft(1.0, 0.05, d + (0.5 - lumps) * 0.75 * S.y) * saturate((1.0 - d) * 4.0);
    float a = body * S.z * lerp(1.0, 0.45 + 1.1 * lumps, S.y);
    float3 up = normalize(float3(P.xy + (float2(n.g, m.r) - 0.5) * 1.3, 0.75));
    float lit = saturate(dot(up, E.xyz) * 0.55 + 0.45);
    float3 ember = lerp(float3(0.75, 0.10, 0.02), float3(1.0, 0.45, 0.12), E.w);
    return float4(lerp(B.rgb, C.rgb, lit * lit) * a + ember * E.w * a * (0.7 + 1.6 * m.b), a * (1.0 - 0.5 * E.w));
}

float4 PSFlamePlain(VS_OUT i) : COLOR0 { return FlamePlain(i.Local, i.Eye, i.Shape, i.Bend, i.Main); }
float4 PSFlameJet(VS_OUT i) : COLOR0 { return FlameJet(i.Local, i.Eye, i.Shape, i.Bend, i.Main); }
float4 PSFlameBlaze(VS_OUT i) : COLOR0 { return FlameBlaze(i.Local, i.Eye, i.Shape, i.Bend, i.Main); }
float4 PSPuffPlain(VS_OUT i) : COLOR0 { return PuffPlain(i.Local, i.Eye, i.Shape, i.Bend, i.Main); }
float4 PSPuff(VS_OUT i) : COLOR0 { return Puff(i.Local, i.Eye, i.Shape, i.Bend, i.Main); }

technique FlamePlain { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSFlamePlain(); } }
technique FlameJet { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSFlameJet(); } }
technique FlameBlaze { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSFlameBlaze(); } }
technique PuffPlain { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSPuffPlain(); } }
technique Puff { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSPuff(); } }
