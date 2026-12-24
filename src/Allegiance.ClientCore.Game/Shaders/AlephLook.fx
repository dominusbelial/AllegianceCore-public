// AL1 — the three aleph looks behind visuals.aleph.look. Each is one camera-facing quad per aleph; the pixel shader
// follows the view ray through the aleph's own space:
//   +z is the warp's backward axis, z = 0 the disc a ship crosses, 1 unit = the drawn rim (2.5 x the warp radius).
//   The real entrance is therefore the circle of radius 0.4 at z = 0 (AlephLookShape.Entrance).
//
// Well (A)   native's funnel (alephgeo.cpp:83-108) as a gravity well: two thin sheets of matter, a dark eye, a bright rim.
// Spiral (B) a volume of gas and dust whose arms bend into the throat.
// Bent (C)   the sector's own sky, bent around a dark centre, a thin ring of light and a few falling streams.
//
// Output is premultiplied (ONE, INVSRCALPHA): rgb is light, a is how much of the scene behind is hidden.
// Matter moves by adding Flow to texture coordinates that wrap, so the motion is endless and never jumps.
//
// AlephLook.ogl.mgfxo was not compiled from this file: tools/al1-aleph-shader/derive.py translates it (docs/SHADERS.md).
// Keep to the subset of HLSL that script knows: write 2.0 for a float, no swizzled assignments, no matrices in the PS.

#define VS_SHADERMODEL vs_3_0
#define PS_SHADERMODEL ps_3_0

float4x4 ViewProj;
float4 Eye;        // the eye in aleph space; w = opacity of matter (falls while the camera is inside)
float4 AxisX;      // aleph axes in the world, divided by the drawn rim radius; w = eye offset x (VR)
float4 AxisY;      // w = eye offset y
float4 AxisZ;      // w = eye offset z
float4 Core;       // light near the star; w = light gain
float4 Mid;        // the aleph type's own colour; w = destabilised (0..1)
float4 Edge;       // the outer light; w = detail (1 near, 0 far)
float4 Flow;       // four texture offsets, each wraps at 1
float4 Turn;       // x = arm angle, y = 1 when SkyTexture holds this sector's sky, z = near fade length, w = share of the look that is left at this distance

texture NoiseTexture;
sampler NoiseSampler = sampler_state
{
    Texture = <NoiseTexture>;
    MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = NONE;
    AddressU = Wrap; AddressV = Wrap;
};

textureCUBE SkyTexture;
samplerCUBE SkySampler = sampler_state
{
    Texture = <SkyTexture>;
    MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = NONE;
    AddressU = Clamp; AddressV = Clamp;
};

struct VS_OUT { float4 Position : POSITION0; float4 Ray : TEXCOORD0; };

VS_OUT VS(float4 position : POSITION0)
{
    VS_OUT o;
    o.Position = mul(float4(position.xyz, 1.0), ViewProj);
    o.Ray = float4(position.xyz, 1.0);
    return o;
}

float4 Noise(float2 uv) { return tex2D(NoiseSampler, uv); }

// The type's colour, and nearly white only where the light is strong: a dim white would look grey.
float3 Hot(float3 light)
{
    float peak = max(light.r, max(light.g, light.b));
    float white = smoothstep(0.55, 1.45, peak);
    return lerp(light, Core.rgb * peak, white * 0.65);
}

float3 LocalRay(float4 ray)
{
    float3 w = ray.xyz - float3(AxisX.w, AxisY.w, AxisZ.w);
    return normalize(float3(dot(w, AxisX.xyz), dot(w, AxisY.xyz), dot(w, AxisZ.xyz)));
}

// Where the ray is inside the ball that holds the look: x = enter, y = leave (x > y: never).
float2 Ball(float3 ro, float3 rd, float3 centre, float radius)
{
    float3 q = ro - centre;
    float b = dot(q, rd);
    float h = b * b - dot(q, q) + radius * radius;
    if (h <= 0.0) return float2(1.0, -1.0);
    h = sqrt(h);
    return float2(max(-b - h, 0.0), -b + h);
}

float4 Finish(float3 light, float hidden)
{
    // A bombed aleph burns red (aleph.bombPulse), like the classic funnel.
    float peak = max(light.r, max(light.g, light.b));
    light = lerp(light, float3(peak * 1.25 + 0.04 * hidden, peak * 0.22, peak * 0.12), Mid.w);
    return float4(light * Core.w, hidden) * Turn.w;
}

// ── A: the deep well ────────────────────────────────────────────────────────

// The wall: through z = 0 at the entrance (0.4), forward to -0.22 at the rim, down into a long throat.
float WellZ(float r) { return 0.19 / (r + 0.08) - 0.3958; }

float WellField(float3 p) { return p.z - WellZ(length(p.xy)); }

// Light (rgb) and opacity (a) of a sheet of matter where the ray crosses it. depth: 0 = the wall, 1 = the mist above it.
float4 WellSheet(float3 p, float3 rd, float mist)
{
    float r = length(p.xy);
    float lr = log(r + 0.05);
    float a = atan2(p.y, p.x) * 0.1591549;
    // Streamlines wind tighter towards the middle, so matter that moves in also turns faster there.
    float w = a + 0.42 * lr - 0.045 / (r + 0.11);
    float4 broad = Noise(float2(w * 2.0 + mist * 0.37, lr * 0.20 + lerp(Flow.x, Flow.y, mist)));
    float4 fine = Noise(float2(w * 5.0 + mist * 0.61, lr * 0.55 + lerp(Flow.z, Flow.w, mist)));
    float strand = smoothstep(0.36, 0.74, broad.r);
    float thread = lerp(0.45, fine.b, Edge.w);
    float matter = strand * (0.35 + 1.15 * thread);

    float slope = -0.19 / ((r + 0.08) * (r + 0.08));
    float3 n = normalize(float3(-slope * p.x / max(r, 0.001), -slope * p.y / max(r, 0.001), 1.0));
    float facing = abs(dot(n, rd));
    float graze = 1.0 / max(facing, 0.22);

    // Native's band 2r(1-r): dark in the middle, bright between (alephgeo.cpp:82). The edge breaks up instead of ending.
    float rag = r + (broad.g - 0.5) * 0.20;
    float outer = 1.0 - smoothstep(0.52, 0.80, rag);
    float band = outer * smoothstep(0.05, 0.34, r) * (1.0 - 0.45 * smoothstep(0.40, 0.75, r));
    float glow = exp(-r * r * 9.0) * smoothstep(0.03, 0.16, r);

    float3 tint = lerp(Mid.rgb, Edge.rgb, smoothstep(0.25, 0.95, r));
    tint = lerp(tint, Mid.rgb, glow);
    float3 light = tint * band * matter * lerp(0.78, 0.50, mist);
    light += Mid.rgb * glow * (0.16 + 0.75 * matter) * (1.0 - 0.6 * mist);

    // The entrance: a thin broken line of light where the wall turns down into the throat.
    float lip = (r - 0.4 - (fine.g - 0.5) * 0.03) / 0.016;
    light += lerp(Mid.rgb, Core.rgb, 0.3) * exp(-lip * lip) * (0.12 + 0.75 * strand) * (1.0 - mist);
    // The rim, seen from the side as one bright thread.
    float rim = (rag - 0.68) / 0.018;
    light += lerp(Edge.rgb, Mid.rgb, 0.7) * exp(-rim * rim) * (0.12 + 0.75 * strand * thread) * (1.0 - mist);

    float body = lerp(outer * (0.16 + 0.55 * strand) + 0.75 * (1.0 - smoothstep(0.10, 0.42, r)), 0.30 * band * strand, mist);
    float hidden = 1.0 - exp(-body * min(graze, 2.6) * lerp(1.2, 0.8, mist));
    // The tail thins out behind the throat.
    float tail = (1.0 - smoothstep(0.50, 0.92, p.z)) * smoothstep(0.0, 0.10, facing);
    return float4(Hot(light * lerp(0.62, 0.82, min(graze, 2.6) * 0.5)) * tail, hidden * tail);
}

float4 Well(float3 ro, float3 rd, int steps)
{
    float2 span = Ball(ro, rd, float3(0.0, 0.0, 0.30), 1.18);
    if (span.x > span.y) return float4(0.0, 0.0, 0.0, 0.0);
    float dt = (span.y - span.x) / float(steps);
    float t0 = span.x;
    float f0 = WellField(ro + rd * t0);
    float3 light = float3(0.0, 0.0, 0.0);
    float clear = 1.0;
    for (int i = 0; i < 40; i++)
    {
        if (i >= steps || clear < 0.02) break;
        float t1 = t0 + dt;
        float3 p1 = ro + rd * t1;
        float f1 = WellField(p1);
        // Two sheets: the wall (0) and a thinner mist over it that moves faster.
        for (int s = 0; s < 2; s++)
        {
            // Front to back: which sheet comes first depends on the side we look from.
            float mist = f1 > f0 ? 1.0 - float(s) : float(s);
            float level = -0.085 * mist;
            if ((f0 - level) * (f1 - level) < 0.0)
            {
                float k = (level - f0) / (f1 - f0);
                float t = t0 + dt * k;
                float3 p = ro + rd * t;
                // Two more secant steps: the wall is steep in the throat.
                float g = WellField(p) - level;
                float slope = (f1 - f0) / dt;
                t = clamp(t - g / slope, t0, t1);
                p = ro + rd * t;
                float4 sheet = WellSheet(p, rd, mist);
                float near = smoothstep(0.0, Turn.z, t);
                light += clear * sheet.rgb * near;
                clear *= 1.0 - sheet.a * near * Eye.w;
            }
        }
        // The eye: no light comes back out of the throat.
        float3 q = p1 - float3(0.0, 0.0, 0.40);
        float eye = exp(-dot(q, q) * 26.0) * step(f1, 0.0);
        clear *= exp(-eye * dt * 14.0 * Eye.w * smoothstep(0.0, Turn.z, t1));
        t0 = t1;
        f0 = f1;
    }
    return Finish(light, 1.0 - clear);
}

// ── B: the spiral ───────────────────────────────────────────────────────────

float SpiralZ(float r) { return 0.12 / (r + 0.09) - 0.2449; }

float4 Spiral(float3 ro, float3 rd, int steps)
{
    float2 span = Ball(ro, rd, float3(0.0, 0.0, 0.18), 1.08);
    if (span.x > span.y) return float4(0.0, 0.0, 0.0, 0.0);
    // Only the slab that holds matter, so the steps stay short.
    float flat = abs(rd.z) < 0.0001 ? 0.0001 : rd.z;
    float s0 = (-0.34 - ro.z) / flat;
    float s1 = (0.80 - ro.z) / flat;
    span = float2(max(span.x, min(s0, s1)), min(span.y, max(s0, s1)));
    if (span.x > span.y) return float4(0.0, 0.0, 0.0, 0.0);
    // Long steps through empty space, short ones near the wall. Their length differs from pixel to pixel, so what is left
    // of the stepping is fine grain instead of bands.
    float shortest = 0.68 / float(steps);
    float grain = frac(Noise(float2(rd.x * 37.0 + rd.z * 23.0, rd.y * 41.0 - rd.z * 17.0)).a * 11.0);
    float t = span.x + shortest * 1.6 * grain;
    float dt = shortest;
    float3 light = float3(0.0, 0.0, 0.0);
    float clear = 1.0;
    for (int i = 0; i < 48; i++)
    {
        if (i >= steps || clear < 0.02 || t > span.y) break;
        float3 p = ro + rd * t;
        float r = length(p.xy);
        float h = 0.028 + 0.060 * smoothstep(0.05, 0.40, r) * (1.0 - 0.5 * smoothstep(0.45, 0.85, r));
        // Measured square to the wall, not straight up: the throat is steep, and a thin wall there would slip between steps.
        float steep = 0.12 / ((r + 0.09) * (r + 0.09));
        float away = (p.z - SpiralZ(r)) / sqrt(1.0 + min(steep * steep, 60.0));
        float d = away / h;
        // The short step grows on the way, so a ray along the wall (the side view) also gets through.
        dt = max(clamp((abs(away) - 2.0 * h) * 0.7, shortest, 0.16), min(shortest * (1.0 + 3.2 * float(i) / float(steps)), h * 0.85));
        dt *= 0.72 + 0.56 * grain;
        if (r < 0.92 && abs(d) < 2.4)
        {
            float lr = log(r + 0.05);
            float a = atan2(p.y, p.x) * 0.1591549;
            // Looser than the well: two arms you can follow with the eye from the rim to the throat.
            float w = a + 0.27 * lr - 0.030 / (r + 0.12);
            float4 broad = Noise(float2(w * 2.0 + p.z * 0.35, lr * 0.45 + Flow.x));
            float4 fine = Noise(float2(w * 4.0 - p.z * 0.9, lr * 1.25 + Flow.z + p.z * 0.8));
            float puff = lerp(0.5, fine.r, Edge.w);
            float phase = 6.2831853 * 2.0 * w - Turn.x + (broad.r - 0.5) * 2.2;
            float arm = 0.5 + 0.5 * cos(phase);
            arm = arm * arm * (0.4 + 0.6 * arm);
            // The dust runs along the inner edge of each arm, as in a galaxy.
            float lane = 0.5 + 0.5 * cos(phase + 1.15);
            lane = lane * lane * lane * lane;
            float rag = r + (broad.g - 0.5) * 0.30;
            float outer = 1.0 - smoothstep(0.50, 0.82, rag);
            float throat = smoothstep(0.045, 0.17, r);
            // Clouds break the arm up in height too, so the side is a ragged bank and not a lens.
            float top = d + (fine.g - 0.5) * 1.3;
            float gas = (arm * (0.12 + 1.7 * puff * puff) + 0.05) * exp(-top * top) * outer * throat;
            float high = d * 0.8 + 0.3 + (fine.r - 0.5) * 1.2;
            float dust = lane * exp(-high * high) * smoothstep(0.26, 0.60, broad.b * 0.4 + fine.b * 0.6) * outer * throat;
            float inner = exp(-r * r * 13.0);
            float3 tint = lerp(Edge.rgb, Mid.rgb, 1.0 - smoothstep(0.18, 0.62, r));
            tint = lerp(tint, Core.rgb, saturate(inner * gas * 0.8));
            float near = smoothstep(0.0, Turn.z, t) * dt;
            light += clear * near * (tint * gas * (7.0 + 8.0 * inner) + Mid.rgb * dust * 0.10);
            clear *= exp(-near * Eye.w * (gas * 3.0 + dust * 14.0));
        }
        // The eye of the storm.
        float3 q = p - float3(0.0, 0.0, 0.30);
        clear *= exp(-dt * Eye.w * smoothstep(0.0, Turn.z, t) * 11.0 * exp(-dot(q, q) * 42.0));
        t += dt;
    }
    return Finish(light, 1.0 - clear);
}

// ── C: the bent space ───────────────────────────────────────────────────────

// The streams fall along a shallow funnel that ends in the dark centre.
float StreamZ(float r) { return 0.12 / (r + 0.10) - 0.24; }

float StreamField(float3 p) { return p.z - StreamZ(length(p.xy)); }

float4 Stream(float3 p, float3 rd)
{
    float r = length(p.xy);
    float lr = log(r + 0.05);
    float a = atan2(p.y, p.x) * 0.1591549;
    float w = a + 0.46 * lr - 0.045 / (r + 0.10);
    float4 broad = Noise(float2(w * 3.0, lr * 0.16 + Flow.x));
    float4 fine = Noise(float2(w * 8.0, lr * 0.40 + Flow.y));
    float strand = smoothstep(0.40, 0.78, broad.r) * (0.25 + 1.2 * lerp(0.45, fine.b, Edge.w));
    float outer = 1.0 - smoothstep(0.50, 0.84, r + (broad.g - 0.5) * 0.24);
    float inner = smoothstep(0.13, 0.30, r);
    float slope = -0.12 / ((r + 0.10) * (r + 0.10));
    float3 n = normalize(float3(-slope * p.x / max(r, 0.001), -slope * p.y / max(r, 0.001), 1.0));
    float facing = abs(dot(n, rd));
    float graze = min(1.0 / max(facing, 0.30), 2.4) * smoothstep(0.0, 0.10, facing);
    float3 tint = lerp(Mid.rgb, Edge.rgb, smoothstep(0.50, 0.85, r));
    float lit = strand * outer * inner * lerp(1.0, 0.5, smoothstep(0.35, 0.8, r)) * graze;
    return float4(Hot(tint * lit * 0.85), saturate(lit * 0.42));
}

// The ray falls towards the centre as light does past a black hole (a = -1.5 rs h2 q / |q|^5), so the far side of the
// streams rises over the dark by itself. Drawn in two parts: skyOnly 1 is the bent sky, drawn with the background, so that
// everything in the sector stays visible in front of it; skyOnly 0 is the streams, the ring and the dark. The pull ends smoothly at the drawn rim: outside it the sky is untouched.
float4 Bent(float3 ro, float3 rd, int skyOnly)
{
    float3 centre = float3(0.0, 0.0, 0.19);
    float2 span = Ball(ro, rd, centre, 1.02);
    if (span.x > span.y) return float4(0.0, 0.0, 0.0, 0.0);
    // The dark opens for a camera that dives in, so it never blackens the whole screen.
    float open = smoothstep(0.30, 1.30, length(ro - centre));
    float mass = 0.142 * open;
    float3 q = ro + rd * span.x - centre;
    float3 v = rd;
    float3 off = q - rd * dot(q, rd);
    float b = length(off);
    float3 h = cross(q, rd);
    float h2 = dot(h, h);
    float far = span.x;
    float f0 = StreamField(q + centre);
    float3 light = float3(0.0, 0.0, 0.0);
    float clear = 1.0;
    float caught = 0.0;
    for (int i = 0; i < 44; i++)
    {
        float r2 = dot(q, q);
        if (far > span.x && r2 > 1.06 && dot(q, v) > 0.0) break;
        if (r2 < mass * mass) { caught = 1.0; break; }
        float rr = sqrt(r2);
        float dt = clamp(rr * 0.15, 0.018, 0.11);
        float pull = saturate(1.0 - r2);
        v = normalize(v - q * (1.5 * mass * h2 * pull * pull / (r2 * r2 * rr)) * dt);
        float3 q1 = q + v * dt;
        float f1 = StreamField(q1 + centre);
        if (skyOnly < 1 && f0 * f1 < 0.0)
        {
            float3 p = lerp(q, q1, f0 / (f0 - f1)) + centre;
            float4 s = Stream(p, v);
            // Light that has been turned right round fades: those images are thinner than a pixel and would only sparkle.
            float soft = smoothstep(0.0, Turn.z, far + dt * 0.5) * smoothstep(-0.2, 0.55, dot(v, rd))
                * smoothstep(mass, mass * 1.7, rr);
            light += clear * s.rgb * soft;
            clear *= 1.0 - s.a * soft * Eye.w;
        }
        q = q1; f0 = f1; far += dt;
    }
    caught = max(caught, 1.0 - smoothstep(-0.75, 0.3, dot(v, rd)));
    float ahead = smoothstep(-0.3, 0.25, dot(centre - ro, rd));

    if (skyOnly > 0)
    {
        // The sky behind, seen along the bent ray.
        float glass = Turn.y * (1.0 - smoothstep(0.62, 0.98, b)) * ahead * Eye.w;
        float3 world = normalize(v.x * AxisX.xyz + v.y * AxisY.xyz + v.z * AxisZ.xyz);
        return float4(texCUBE(SkySampler, world).rgb * (1.0 - caught) * glass, glass) * Turn.w;
    }

    // The thin ring around the dark, where light circles the centre. Broken and uneven: a glint, not a hoop.
    float3 side = normalize(abs(rd.z) > 0.9 ? cross(rd, float3(1.0, 0.0, 0.0)) : cross(rd, float3(0.0, 0.0, 1.0)));
    float3 upward = cross(side, rd);
    float angle = atan2(dot(off, upward), dot(off, side)) * 0.1591549;
    float4 flicker = Noise(float2(angle * 2.0 + Flow.y, Flow.x));
    float ring = (b - 0.385) / 0.010;
    float halo = (b - 0.40) / 0.055;
    float shine = exp(-ring * ring) * (0.05 + 0.85 * smoothstep(0.40, 0.85, flicker.r)) + exp(-halo * halo) * 0.10 * flicker.g;
    light += clear * lerp(Mid.rgb, Core.rgb, 0.6) * shine * ahead * open;

    clear *= 1.0 - caught * Eye.w;
    return Finish(light, 1.0 - clear);
}

float4 PSWell(VS_OUT i) : COLOR0 { return Well(Eye.xyz, LocalRay(i.Ray), 34); }
float4 PSWellFar(VS_OUT i) : COLOR0 { return Well(Eye.xyz, LocalRay(i.Ray), 20); }
float4 PSSpiral(VS_OUT i) : COLOR0 { return Spiral(Eye.xyz, LocalRay(i.Ray), 44); }
float4 PSSpiralFar(VS_OUT i) : COLOR0 { return Spiral(Eye.xyz, LocalRay(i.Ray), 24); }
float4 PSBent(VS_OUT i) : COLOR0 { return Bent(Eye.xyz, LocalRay(i.Ray), 0); }
float4 PSBentSky(VS_OUT i) : COLOR0 { return Bent(Eye.xyz, LocalRay(i.Ray), 1); }

technique Well { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSWell(); } }
technique WellFar { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSWellFar(); } }
technique Spiral { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSSpiral(); } }
technique SpiralFar { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSSpiralFar(); } }
technique Bent { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSBent(); } }
technique BentSky { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PSBentSky(); } }
