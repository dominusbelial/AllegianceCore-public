// SK1 — Tonemap.fx plus fine grain, the one place in the frame that adds any (SU1 uses it and adds none).
//
// A dark sky changes by less than one 8-bit step over many pixels and would show bands, on the screen and again
// after video compression. The scene target is a float target, so the exact value is still known here; half a step
// of noise before the final rounding turns each band edge into a mix of both values with the right average.
// The pattern depends on the screen position only: it stands still, and black stays exactly black.
//
// Everything else is Tonemap.fx, which stays untouched for the other sky tiers.
#if OPENGL
#define VS_SHADERMODEL vs_3_0
#define PS_SHADERMODEL ps_3_0
#else
#define VS_SHADERMODEL vs_3_0
#define PS_SHADERMODEL ps_3_0
#endif

float Exposure = 1.0f;    // unity: no auto-exposure in this slice
float Threshold = 0.8f;   // neutral shoulder onset (HD-6's TonemapThreshold)
float Slope = 0.5f;       // neutral shoulder roll-off (HD-6's TonemapSlope)
float Saturation = 1.0f;  // P989 world saturation applied by the filmic pass

texture SceneTexture;
sampler SceneSampler = sampler_state
{
    Texture = <SceneTexture>;
    MinFilter = LINEAR; MagFilter = LINEAR; MipFilter = LINEAR;
    AddressU = Clamp; AddressV = Clamp;
};

struct VS_OUT
{
    float4 Pos : POSITION0;
    float2 UV : TEXCOORD0;
};

VS_OUT VS(in float4 pos : POSITION0, in float2 uv : TEXCOORD0)
{
    VS_OUT o;
    o.Pos = float4(pos.xy, 0, 1);   // fullscreen quad (NDC)
    o.UV = uv;
    return o;
}

// Exact sRGB transfer functions (IEC 61966-2-1), the transfer the ACES path
// works through; the neutral path needs neither.
float3 SrgbDecode(float3 c)
{
    float3 lo = c / 12.92;
    float3 hi = pow((c + 0.055) / 1.055, 2.4);
    return lerp(hi, lo, step(c, 0.04045));
}

float3 SrgbEncode(float3 c)
{
    c = saturate(c);
    float3 lo = c * 12.92;
    float3 hi = 1.055 * pow(c, 1.0 / 2.4) - 0.055;
    return lerp(hi, lo, step(c, 0.0031308));
}

float3 Aces(float3 x)
{
    x = max(x, 0.0);
    return saturate((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14));
}

// P989 — Rec.709 luma-preserving saturation on LINEAR light (1 = unchanged).
// This is the "world" half of the sim palette: the scene is desaturated a
// touch while the HUD, drawn after this pass, keeps its exact colours.
float3 ApplySaturation(float3 c, float s)
{
    float luma = dot(c, float3(0.2126, 0.7152, 0.0722));
    return lerp(float3(luma, luma, luma), c, s);
}

// Jimenez' interleaved gradient noise, -0.5..0.5 of an 8-bit step: neighbours differ as much as possible, so the
// eye averages it over a very small area.
float3 Grain(float2 pixel)
{
    return (frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715)))) - 0.5) / 255.0;
}

// Neutral: identity below Threshold, hue-preserving shoulder above it (same
// equation as NativePbr.fx's old ToneMap), then the display clamp.
float4 PS_Neutral(in VS_OUT i, in float2 pixel : VPOS) : COLOR0
{
    float3 c = tex2D(SceneSampler, i.UV).rgb * Exposure;
    float peak = max(c.r, max(c.g, c.b));
    if (peak > Threshold)
    {
        float excess = max(peak - Threshold, 0.0);
        float mapped = Threshold + excess / (1.0 + excess / Slope);
        c *= mapped / max(peak, 1e-5);
    }
    return float4(saturate(c) + Grain(pixel), 1);
}

// Aces: decode -> filmic fit -> encode (one transfer pair, linear domain in
// between). Exposure and the optional world saturation are applied in linear
// space, where they belong. Saturation 1 and Exposure 1 are exact no-ops, so
// this pass is still exactly P984's comparison curve.
// (P989 fix: exposure used to multiply the STORED display-encoded value before
// the decode, i.e. in the wrong domain; with exposure at unity the two are the
// same, which is why it never showed. The C# mirror in HdrOutput.Output always
// multiplied after the decode, and now the shader does too.)
float4 PS_Aces(in VS_OUT i, in float2 pixel : VPOS) : COLOR0
{
    float3 lin = SrgbDecode(max(tex2D(SceneSampler, i.UV).rgb, 0.0)) * Exposure;
    if (Saturation != 1.0) lin = ApplySaturation(lin, Saturation);
    return float4(SrgbEncode(Aces(lin)) + Grain(pixel), 1);
}

technique Output
{
    pass Neutral
    {
        VertexShader = compile VS_SHADERMODEL VS();
        PixelShader = compile PS_SHADERMODEL PS_Neutral();
    }
    pass Aces
    {
        VertexShader = compile VS_SHADERMODEL VS();
        PixelShader = compile PS_SHADERMODEL PS_Aces();
    }
}
