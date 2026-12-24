// FX4 — the two shot looks behind visuals.shots.look. Every shot is one quad; the pixel shader follows the view ray through
// the shot's own space, so a shot has the right shape from every side, also when it flies straight at the camera.
//
//   +z is the flight direction (a ring's axis). One unit is the shot's drawn radius (ShotStyle.Radius).
//   Streak: a line from z = -Length to z = +Length.   Ring: the circle of radius 1 around z.   Ball: the sphere of radius 1.
//
// A, "arc":    a white core with small lightning that jumps to a new path 12 times a second and fades between the paths.
// B, "plasma": the same shapes as smooth, flowing matter; the lightning is replaced by two strands that wind around.
// Both fade into the same plain shape (the *Plain functions) as a shot gets small. Low effects draw only that shape.
//
// Output is premultiplied (ONE, INVSRCALPHA): rgb is light, a is how much of the scene behind is hidden.
// ShotLook.ogl.mgfxo was not compiled from this file: tools/fx4-shot-shader/derive.py translates it (docs/SHADERS.md).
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
    float4 Local : TEXCOORD0;    // the quad's point in the shot's space; w = the shot's own clock in seconds
    float4 Eye : TEXCOORD1;      // the eye in the shot's space; w = half length of a streak
    float4 Shape : TEXCOORD2;    // x = smallest half width of a line (about a pixel), y = detail 0..1, z = light, w = seed 0..1
    float4 Main : COLOR0;        // the weapon's colour; a = how bright a ring's heart or a streak's core is
    float4 Accent : COLOR1;      // its second colour; a = 1 for a repair gun
};

// position.w is the depth to test with: a streak's quad faces the camera, but its depth is that of the line itself.
VS_OUT VS(float4 position : POSITION0, float4 local : TEXCOORD0, float4 eye : TEXCOORD1, float4 shape : TEXCOORD2,
    float4 main : COLOR0, float4 accent : COLOR1)
{
    VS_OUT o;
    o.Position = mul(float4(position.xyz, 1.0), ViewProj);
    o.Position.z = position.w * o.Position.w;
    o.Local = local; o.Eye = eye; o.Shape = shape; o.Main = main; o.Accent = accent;
    return o;
}

float4 Noise(float2 uv) { return tex2D(NoiseSampler, uv); }
float Tri(float x) { return abs(frac(x) - 0.5) * 4.0 - 1.0; }
// Every n is a multiple of 1/256; the rounding takes out what the interpolation of the seed leaves in the last digits.
float Rand(float n) { return frac(sin(floor(n * 256.0 + 0.5) * 0.050741) * 43758.5453); }
float Soft(float a, float b, float x) { float t = saturate((x - a) / (b - a)); return t * t * (3.0 - 2.0 * t); }

// A thin bright line: 1 on it, half at 0.64 w, nothing far away.
float Thread(float d, float w) { float q = w * w / (d * d + w * w); return q * q; }

// The path of a small lightning: straight pieces of three lengths, -1..1. k picks the path.
float Jag(float x, float k) { return 0.55 * Tri(x + k) + 0.30 * Tri(x * 2.3 + k * 1.7 + 0.31) + 0.15 * Tri(x * 5.7 + k * 3.1 + 0.77); }
// The same around a circle: a runs from 0 to 1 once around, and the path closes.
float JagRound(float a, float k) { return 0.55 * Tri(a * 5.0 + k) + 0.30 * Tri(a * 11.0 + k * 1.7 + 0.31) + 0.15 * Tri(a * 23.0 + k * 3.1 + 0.77); }

// The white of a core. It replaces the glow under it: added to it, the output curve of the HDR scene, which keeps the hue,
// would turn the sum into a pale tint of the weapon's colour.
float3 Hot(float3 glow, float3 main, float core) { return lerp(glow, lerp(main, float3(1.0, 1.0, 1.0), 0.93) * 1.25, saturate(core)); }
float3 Spark(float3 main) { return lerp(main, float3(1.0, 1.0, 1.0), 0.55) * 1.5; }

// ---- streak ----------------------------------------------------------------------------------------------------------
// Where the ray passes the line: x = place on the line, y = distance, z = distance to the side with its sign,
// w = 1 seen from the side, 0 seen end on.
float4 Pass(float3 ro, float3 rd, float len)
{
    float d = dot(ro, rd);
    float k = max(1.0 - rd.z * rd.z, 0.0001);
    float t = clamp((ro.z - rd.z * d) / k, -len, len);
    float3 v = ro + rd * (rd.z * t - d) - float3(0.0, 0.0, t);
    float s = sqrt(k);
    return float4(t, length(v), (ro.x * rd.y - ro.y * rd.x) / s, s);
}

// h runs from 0 at the tail to 1 at the head.
float Along(float h) { return Soft(0.0, 0.45, h) * (0.45 + 0.55 * h); }
float Taper(float h) { return 0.22 + 0.78 * Soft(0.0, 0.80, h); }

float4 StreakPlain(float4 g, float h, float4 S, float4 C)
{
    // Without a core (C.a = 0) this is the glow around a 3D model, which is as wide and as bright from end to end.
    float taper = lerp(1.0, Taper(h), C.a);
    float w = 0.125 * taper;
    float line_ = max(w, S.x);
    float core = exp(-g.y * g.y / (line_ * line_)) * sqrt(w / line_) * C.a;
    float edge = saturate(1.0 - g.y);
    float halo = exp(-g.y * 4.2 / taper) * edge * 0.95;
    float lit = lerp(Soft(0.0, 0.02, h), Along(h), C.a);
    // A line that is only as wide as a pixel, and one that is dim, shows the weapon's colour: a dim white is grey.
    float3 white = Hot(C.rgb * halo, C.rgb, core * 1.3), tint = C.rgb * (halo + core * 1.2);
    return float4(lerp(tint, white, Soft(0.25, 0.95, w / line_) * saturate(lit * S.z * 1.7)) * lit, core * lit * 0.6);
}

float4 StreakFar(float4 P, float4 E, float4 S, float4 C, float4 A)
{
    float4 g = Pass(E.xyz, normalize(P.xyz - E.xyz), E.w);
    return StreakPlain(g, saturate((g.x + E.w) / (2.0 * E.w)), S, C) * S.z;
}

float StreakBolt(float4 g, float h, float k, float w)
{
    float room = Taper(h) * Soft(0.0, 0.12, h) * Soft(1.0, 0.90, h);
    return Thread(g.z - 0.62 * room * Jag(g.x * 0.50, k), w) * room;
}

float4 StreakArc(float4 P, float4 E, float4 S, float4 C, float4 A)
{
    float3 rd = normalize(P.xyz - E.xyz);
    float4 g = Pass(E.xyz, rd, E.w);
    float h = saturate((g.x + E.w) / (2.0 * E.w));
    float4 o = StreakPlain(g, h, S, C);
    float f = P.w * 12.0 + S.w * 7.0, k = floor(f), m = Soft(0.35, 1.0, frac(f));
    float w = max(0.034, S.x * 0.7);
    float a = StreakBolt(g, h, Rand(k + S.w) * 9.0, w) * (1.0 - m) + StreakBolt(g, h, Rand(k + 1.0 + S.w) * 9.0, w) * m;
    float b = StreakBolt(g, h, Rand(k + 41.0 + S.w) * 9.0, w) * (1.0 - m) + StreakBolt(g, h, Rand(k + 42.0 + S.w) * 9.0, w) * m;
    float turned = Soft(0.05, 0.24, g.w), side = turned * Soft(1.0, 0.75, g.y);
    // End on there is no side to see the lightning from: it stands around the core as short rays.
    float3 v = E.xyz + rd * (rd.z * g.x - dot(E.xyz, rd)) - float3(0.0, 0.0, g.x);
    float turn = atan2(v.y, v.x) * 0.159155;
    float rays = Thread(JagRound(turn + 0.09 * g.y, Rand(k + S.w) * 9.0), 0.20) * exp(-g.y * 3.0) * saturate(1.0 - g.y) * (1.0 - turned) * h * h;
    o.rgb += Spark(C.rgb) * ((a + 0.75 * b) * side * (0.35 + 0.65 * h) + rays * 0.8) * S.y;
    return o * S.z;
}

float4 StreakPlasma(float4 P, float4 E, float4 S, float4 C, float4 A)
{
    float4 g = Pass(E.xyz, normalize(P.xyz - E.xyz), E.w);
    float h = saturate((g.x + E.w) / (2.0 * E.w));
    float4 o = StreakPlain(g, h, S, C);
    float room = Taper(h) * Soft(1.0, 0.86, h);
    // Matter streams back from the head.
    float flow = Noise(float2(g.z * 0.22 + S.w, g.x * 0.045 + P.w * 0.9)).r;
    float body = exp(-g.y * g.y / (0.16 * room * room + 0.002)) * Along(h) * (0.25 + 1.1 * flow * flow);
    float turn = g.x * 0.62 + P.w * 15.0 + S.w * 6.2832;
    float w = max(0.055, S.x * 0.7);
    float one = Thread(g.z - 0.50 * room * sin(turn), w) * (0.60 + 0.40 * cos(turn));
    float two = Thread(g.z + 0.50 * room * sin(turn), w) * (0.60 - 0.40 * cos(turn));
    float side = Soft(0.10, 0.45, g.w) * Soft(1.0, 0.75, g.y);
    float3 strand = lerp(C.rgb, float3(1.0, 1.0, 1.0), 0.30) * 1.4;
    o.rgb += (C.rgb * body * 0.75 + strand * (one + two) * side * Along(h) * Soft(1.0, 0.92, h) * 0.85) * S.y;
    return o * S.z;
}

// ---- ring ------------------------------------------------------------------------------------------------------------
// One step towards the place on the ray that is closest to the circle.
float ToRing(float3 ro, float3 rd, float s)
{
    float3 p = ro + rd * s;
    float2 q = p.xy / max(length(p.xy), 0.001);
    return dot(float3(q, 0.0) - ro, rd);
}

// The near (side -1) or the far (side +1) half of the circle: x = turn 0..1, y = distance, z = distance with a sign.
float4 RingAt(float3 ro, float3 rd, float half_)
{
    // Start a little before and a little behind the place where the ray goes through the ring's plane. The ring is never
    // seen from its edge (ShotLookRenderer.RingAxis), so that place is near and the steps get there quickly.
    float down = abs(rd.z) < 0.15 ? (rd.z < 0.0 ? -0.15 : 0.15) : rd.z;
    float s = half_ * 0.35 - ro.z / down;
    s = ToRing(ro, rd, s); s = ToRing(ro, rd, s); s = ToRing(ro, rd, s); s = ToRing(ro, rd, s);
    float3 p = ro + rd * s;
    float2 q = p.xy / max(length(p.xy), 0.001);
    float3 off = p - float3(q, 0.0);
    float3 across = cross(rd, float3(-q.y, q.x, 0.0));
    return float4(atan2(q.y, q.x) * 0.159155 + 0.5, length(off), dot(off, across) / max(length(across), 0.05), s);
}

// How much of the ring is there at this turn. A repair gun has three turning pieces, a weapon a whole ring.
float Pieces(float a, float time, float repair)
{
    float three = Soft(-0.55, 0.15, cos((a * 3.0 - time * 0.45) * 6.2832));
    return lerp(1.0, 0.12 + 0.88 * three, repair);
}

// The light in the middle: rgb is its glow, a its white core.
float4 Heart(float3 ro, float3 rd, float4 S, float4 C, float4 A)
{
    float d = length(ro - rd * dot(ro, rd));
    float w = max(0.12, S.x);
    return float4(A.rgb * exp(-d * 4.6) * saturate(1.5 - d) * 1.1, exp(-d * d / (w * w)) * (0.12 / w) * 1.3) * C.a;
}

float4 RingLine(float4 g, float4 P, float4 S, float4 C, float4 A)
{
    float w = max(0.036, S.x);
    float piece = Pieces(g.x, P.w, A.a);
    float core = exp(-g.y * g.y / (w * w)) * sqrt(0.036 / w);
    float halo = exp(-g.y * 9.0) * saturate(1.5 - g.y * 3.0) * 0.85;
    return float4(lerp(Hot(C.rgb * halo, C.rgb, core), C.rgb * (halo + core * 0.9) + core * 0.35, max(A.a, Soft(0.95, 0.25, 0.036 / w))) * piece, core * piece * 0.5);
}

float4 RingFar(float4 P, float4 E, float4 S, float4 C, float4 A)
{
    float3 rd = normalize(P.xyz - E.xyz);
    float4 a = RingLine(RingAt(E.xyz, rd, -1.0), P, S, C, A), b = RingLine(RingAt(E.xyz, rd, 1.0), P, S, C, A);
    float4 heart = Heart(E.xyz, rd, S, C, A);
    return float4(Hot(max(a.rgb, b.rgb) + heart.rgb, A.rgb, heart.a), max(a.a, b.a)) * S.z;
}

float3 RingBolts(float4 g, float4 P, float4 S, float4 C, float4 A)
{
    float f = P.w * 12.0 + S.w * 7.0, k = floor(f), m = Soft(0.35, 1.0, frac(f));
    float w = max(0.022, S.x * 0.7);
    float one = Thread(g.z - 0.17 * JagRound(g.x, Rand(k + S.w) * 9.0), w) * (1.0 - m) + Thread(g.z - 0.17 * JagRound(g.x, Rand(k + 1.0 + S.w) * 9.0), w) * m;
    // Energy that runs around, faster than the ring turns.
    float run = pow(0.5 + 0.5 * cos((g.x * 2.0 - P.w * 1.6 + S.w) * 6.2832), 5.0);
    float near_ = exp(-g.y * 6.0) * saturate(1.5 - g.y * 3.0);
    return (Spark(C.rgb) * one * 0.95 * Soft(0.36, 0.22, g.y) * (1.0 - A.a) + lerp(A.rgb, float3(1.0, 1.0, 1.0), 0.45) * run * near_ * 1.5);
}

float4 RingArc(float4 P, float4 E, float4 S, float4 C, float4 A)
{
    float3 ro = E.xyz, rd = normalize(P.xyz - E.xyz);
    float4 g = RingAt(ro, rd, -1.0), b = RingAt(ro, rd, 1.0);
    float4 lg = RingLine(g, P, S, C, A), lb = RingLine(b, P, S, C, A);
    // The far half is dimmer: that is what gives the ring its depth.
    float3 o = max(lg.rgb + RingBolts(g, P, S, C, A) * S.y, (lb.rgb + RingBolts(b, P, S, C, A) * S.y) * lerp(1.0, 0.62, S.y));
    // A spark from the heart to the ring, in the ring's own plane.
    float open = saturate(abs(rd.z) * 1.4 - 0.2);
    float down = abs(rd.z) < 0.02 ? 0.02 : rd.z;
    float2 q = ro.xy - rd.xy * (ro.z / down);
    float f = P.w * 9.0 + S.w * 5.0, k = floor(f), r = length(q);
    float at = Rand(k + S.w * 3.0) * 6.2832;
    float along = q.x * cos(at) + q.y * sin(at), beside = q.y * cos(at) - q.x * sin(at);
    float spark = Thread(beside - 0.13 * Jag(along * 1.7, Rand(k + 5.0) * 9.0) * saturate(along * 4.0) * saturate(4.0 - along * 4.0), max(0.022, S.x * 0.7))
        * Soft(0.02, 0.12, along) * Soft(1.02, 0.95, r) * sin(3.1416 * frac(f));
    o += Spark(C.rgb) * spark * open * saturate(C.a * 1.5) * S.y;
    float4 heart = Heart(ro, rd, S, C, A);
    return float4(Hot(o + heart.rgb, A.rgb, heart.a), max(lg.a, lb.a)) * S.z;
}

float4 Tube(float4 g, float4 P, float4 S, float4 C, float4 A)
{
    float r = 0.215;
    float x = clamp(g.z / r, -1.0, 1.0), up = sqrt(1.0 - x * x);
    float solid = Soft(1.0, 0.72, g.y / r) * lerp(1.0, Pieces(g.x, P.w, A.a), 0.9);
    // The pattern winds around the tube while it travels along the ring.
    float around = asin(x) * 0.3183;
    float4 n = Noise(float2(g.x * 2.0 - P.w * 0.22 + S.w, around * 0.5 + g.x - P.w * 0.10));
    float4 fine = Noise(float2(g.x * 5.0 + P.w * 0.17, around * 0.8 - g.x * 2.0 + P.w * 0.21));
    float heat = saturate(n.r * 0.95 + fine.b * 0.45 - 0.22) * Pieces(g.x, P.w, A.a);
    // Light from inside: brightest where the eye looks straight through the tube, dark towards its edge.
    float3 col = lerp(C.rgb * 0.24, C.rgb * 0.95, Soft(0.05, 0.75, heat)) + lerp(A.rgb, float3(1.0, 1.0, 1.0), 0.65) * 1.7 * Soft(0.62, 1.12, heat + 0.20 * up);
    col = col * (0.12 + 1.05 * up * up) + C.rgb * 0.30 * pow(1.0 - up, 2.0);
    float halo = exp(-max(g.y - r * 0.8, 0.0) * 9.0) * saturate(1.9 - g.y * 3.6) * 0.42 * Pieces(g.x, P.w, A.a);
    return float4(col * solid + C.rgb * halo * (1.0 - solid * 0.7), solid * 0.85);
}

float4 RingPlasma(float4 P, float4 E, float4 S, float4 C, float4 A)
{
    float3 ro = E.xyz, rd = normalize(P.xyz - E.xyz);
    float4 g = RingAt(ro, rd, -1.0), b = RingAt(ro, rd, 1.0);
    float4 lg = RingLine(g, P, S, C, A), lb = RingLine(b, P, S, C, A);
    float4 plain = float4(max(lg.rgb, lb.rgb), max(lg.a, lb.a));
    float4 tg = Tube(g, P, S, C, A), tb = Tube(b, P, S, C, A);
    // Face on both halves are the same place; from the side the near tube stands in front of the far one.
    float same = Soft(0.30, 0.05, abs(g.w - b.w));
    float4 full = float4(tg.rgb + tb.rgb * (1.0 - tg.a) * 0.7 * (1.0 - same), max(tg.a, tb.a * (1.0 - same)));
    float4 o = lerp(plain, full, S.y);
    float4 heart = Heart(ro, rd, S, C, A);
    return float4(Hot(o.rgb + heart.rgb, A.rgb, heart.a), o.a) * S.z;
}

// ---- ball ------------------------------------------------------------------------------------------------------------
float4 BallPlain(float d, float4 S, float4 C)
{
    float w = max(0.24, S.x);
    float core = exp(-d * d / (w * w)) * (0.24 / w);
    float halo = exp(-d * d * 2.2) * saturate(1.7 - d) * 0.95;
    return float4(Hot(C.rgb * halo, C.rgb, core * 1.3), core * 0.55);
}

float4 BallFar(float4 P, float4 E, float4 S, float4 C, float4 A)
{
    float3 rd = normalize(P.xyz - E.xyz);
    return BallPlain(length(E.xyz - rd * dot(E.xyz, rd)), S, C) * S.z;
}

// One lightning from the heart to a point of the shell that wanders.
float Tendril(float3 v, float3 rd, float3 aim, float k, float w)
{
    float3 flat_ = aim - rd * dot(aim, rd);
    float len = max(length(flat_), 0.05);
    flat_ /= len;
    float x = dot(v, flat_), y = dot(v, cross(rd, flat_)), h = saturate(x / len);
    float path = Thread(y - 0.30 * Jag(x * 1.5, k) * h * (1.35 - h), w * (1.25 - 0.6 * h)) * Soft(0.0, 0.08, x) * Soft(len + 0.03, len - 0.03, x);
    float3 tip = v - flat_ * len;
    return path + 0.35 * exp(-dot(tip, tip) * 140.0);
}

float3 Aim(float n, float t) { return normalize(float3(sin(n * 2.4 + t), cos(n * 4.1 - t * 0.8), sin(n * 7.7 + t * 0.6 + 1.3)) + float3(0.01, 0.0, 0.0)); }

float4 BallArc(float4 P, float4 E, float4 S, float4 C, float4 A)
{
    float3 rd = normalize(P.xyz - E.xyz);
    float3 v = E.xyz - rd * dot(E.xyz, rd);
    float d = length(v);
    float z = sqrt(saturate(1.0 - d * d));
    float f = P.w * 12.0 + S.w * 7.0, k = floor(f), m = Soft(0.35, 1.0, frac(f));
    float w = max(0.030, S.x * 0.7), slow = P.w * 1.7 + S.w * 40.0;
    float bolts = 0.0;
    float k0 = Rand(k + S.w) * 9.0, k1 = Rand(k + 1.0 + S.w) * 9.0, w0 = 1.0 - m;
    bolts += Tendril(v, rd, Aim(1.0, slow), k0, w) * w0 + Tendril(v, rd, Aim(1.0, slow), k1, w) * m;
    bolts += Tendril(v, rd, Aim(2.0, slow), k0 + 2.3, w) * w0 + Tendril(v, rd, Aim(2.0, slow), k1 + 2.3, w) * m;
    bolts += Tendril(v, rd, Aim(3.0, -slow), k0 + 4.1, w) * w0 + Tendril(v, rd, Aim(3.0, -slow), k1 + 4.1, w) * m;
    bolts += Tendril(v, rd, Aim(4.0, -slow), k0 + 6.7, w) * w0 + Tendril(v, rd, Aim(4.0, -slow), k1 + 6.7, w) * m;
    float inside = Soft(1.06, 0.90, d);
    float3 p = v - rd * z;
    // The shell is mist, not glass: clouds that thicken towards the edge and drift.
    float skin = Noise(p.xy * 0.16 + p.z * 0.07 + float2(P.w * 0.06, S.w)).r;
    float veins = Noise(p.zx * 0.23 + p.y * 0.09 + float2(S.w, P.w * 0.08)).b;
    float rim = pow(1.0 - z, 1.6) * inside * (0.10 + 1.1 * skin * skin + 0.8 * veins * veins);
    float heart = exp(-d * d / 0.030);
    float fog = exp(-d * d * 3.0) * (0.55 + 0.5 * skin);
    float outside = exp(-max(d - 0.92, 0.0) * 6.0) * saturate((1.65 - d) * 2.0) * (1.0 - inside) * 0.40;
    float3 col = C.rgb * (fog + outside) + lerp(C.rgb, A.rgb, 0.6) * rim * 0.95 + Spark(C.rgb) * bolts * inside;
    col = Hot(col, C.rgb, heart * 1.4);
    float4 full = float4(col, saturate(heart + 0.20 * inside));
    return lerp(BallPlain(d, S, C), full, S.y) * S.z;
}

float4 BallPlasma(float4 P, float4 E, float4 S, float4 C, float4 A)
{
    float3 rd = normalize(P.xyz - E.xyz);
    float3 v = E.xyz - rd * dot(E.xyz, rd);
    float d = length(v);
    float z = sqrt(saturate(1.0 - d * d));
    float3 p = v - rd * z;
    float inside = Soft(1.08, 0.80, d);
    // Three layers of cells that drift apart: the surface boils instead of sliding past.
    float t = P.w;
    // A slow swirl under them bends every straight line a flat picture would leave on a ball.
    float2 bend = (Noise(p.zx * 0.13 + float2(S.w * 3.0, p.y * 0.10 + t * 0.03)).rg - 0.5) * 0.30;
    float a = Noise(p.xy * 0.17 + bend + float2(p.z * 0.07 + t * 0.09, S.w)).b;
    float b = Noise(p.yz * 0.21 - bend + float2(S.w, p.x * 0.08 - t * 0.11)).r;
    float c = Noise(p.zx * 0.36 + bend.yx * 1.4 + float2(t * 0.13, p.y * 0.12 + S.w)).b;
    // Thin where the eye grazes it, deep and hot in the middle.
    float heat = saturate(a * 0.65 + b * 0.60 + c * 0.45 - 0.62 + 0.42 * z);
    float3 body = lerp(C.rgb * 0.10, C.rgb * 0.95, Soft(0.08, 0.50, heat)) + lerp(A.rgb, float3(1.0, 1.0, 1.0), 0.45) * 0.9 * Soft(0.40, 0.72, heat);
    body = Hot(body, C.rgb, 0.85 * Soft(0.58, 0.95, heat));
    // Flames of the corona stand on the edge and move outwards.
    float3 e = v / max(d, 0.001);
    float tongue = Noise(e.xy * 0.35 + float2(e.z * 0.3 - d * 0.18 + t * 0.32, S.w)).r;
    float corona = exp(-max(d - 0.80, 0.0) * (8.0 - 6.2 * tongue)) * saturate((1.65 - d) * 2.0) * 0.75;
    float4 full = float4(body * inside + C.rgb * corona * (1.0 - inside * 0.8), inside * 0.65);
    return lerp(BallPlain(d, S, C), full, S.y) * S.z;
}

// ---- the flash at the gun ----------------------------------------------------------------------------------------------
float4 Flash(float4 P, float4 E, float4 S, float4 C, float4 A)
{
    float3 rd = normalize(P.xyz - E.xyz);
    float3 v = E.xyz - rd * dot(E.xyz, rd);
    float d = length(v);
    float rays = Tendril(v, rd, Aim(1.0, S.w * 40.0), S.w * 9.0, 0.05) + Tendril(v, rd, Aim(2.0, S.w * 40.0), S.w * 7.0, 0.05) + Tendril(v, rd, Aim(3.0, S.w * 40.0), S.w * 5.0, 0.05);
    float window = saturate(1.6 - d);
    // White only while it is strong: a dim white is grey.
    float core = exp(-d * d * 14.0);
    float3 col = C.rgb * (exp(-d * 3.4) * window + core * 0.9 + rays * 0.7) + float3(1.0, 1.0, 1.0) * core * S.z;
    return float4(col * S.z, 0.0);
}

float4 PSStreakFar(VS_OUT i) : COLOR0 { return StreakFar(i.Local, i.Eye, i.Shape, i.Main, i.Accent); }
float4 PSStreakArc(VS_OUT i) : COLOR0 { return StreakArc(i.Local, i.Eye, i.Shape, i.Main, i.Accent); }
float4 PSStreakPlasma(VS_OUT i) : COLOR0 { return StreakPlasma(i.Local, i.Eye, i.Shape, i.Main, i.Accent); }
float4 PSRingFar(VS_OUT i) : COLOR0 { return RingFar(i.Local, i.Eye, i.Shape, i.Main, i.Accent); }
float4 PSRingArc(VS_OUT i) : COLOR0 { return RingArc(i.Local, i.Eye, i.Shape, i.Main, i.Accent); }
float4 PSRingPlasma(VS_OUT i) : COLOR0 { return RingPlasma(i.Local, i.Eye, i.Shape, i.Main, i.Accent); }
float4 PSBallFar(VS_OUT i) : COLOR0 { return BallFar(i.Local, i.Eye, i.Shape, i.Main, i.Accent); }
float4 PSBallArc(VS_OUT i) : COLOR0 { return BallArc(i.Local, i.Eye, i.Shape, i.Main, i.Accent); }
float4 PSBallPlasma(VS_OUT i) : COLOR0 { return BallPlasma(i.Local, i.Eye, i.Shape, i.Main, i.Accent); }
float4 PSFlash(VS_OUT i) : COLOR0 { return Flash(i.Local, i.Eye, i.Shape, i.Main, i.Accent); }

technique StreakFar { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSStreakFar(); } }
technique StreakArc { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSStreakArc(); } }
technique StreakPlasma { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSStreakPlasma(); } }
technique RingFar { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSRingFar(); } }
technique RingArc { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSRingArc(); } }
technique RingPlasma { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSRingPlasma(); } }
technique BallFar { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSBallFar(); } }
technique BallArc { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSBallArc(); } }
technique BallPlasma { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSBallPlasma(); } }
technique Flash { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSFlash(); } }
