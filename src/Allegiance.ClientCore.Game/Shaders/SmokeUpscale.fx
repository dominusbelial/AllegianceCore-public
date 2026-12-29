// HX1 — brings the large smoke puffs of a hybrid explosion, drawn at a quarter of the resolution, back to the full picture. Of the
// four low pixels around a point only those count whose scene depth is the point's own, so smoke behind a hull does not bleed over
// its edge and none is missing beside it. Pixel shader only; SpriteBatch brings the rectangle.
//
// Compile: scripts/build-shaders.sh. Every parameter is set from code each draw.

#if OPENGL
#if __GLES__
#define PS_SHADERMODEL ps_4_0
#else
#define PS_SHADERMODEL ps_3_0
#endif
#endif

float2 LowSize;      // of the small picture, in pixels
float SoftnessInv;   // as in SoftParticle.fx: 1 / the depth over which smoke fades at a surface

texture Texture;
sampler LowSampler : register(s0) = sampler_state
{
    Texture = <Texture>;
    MinFilter = POINT; MagFilter = POINT; MipFilter = NONE;
    AddressU = Clamp; AddressV = Clamp;
};
texture DepthTexture;
sampler DepthSampler : register(s1) = sampler_state
{
    Texture = <DepthTexture>;
    MinFilter = POINT; MagFilter = POINT; MipFilter = NONE;
    AddressU = Clamp; AddressV = Clamp;
};

float Depth(float2 uv) { return dot(tex2D(DepthSampler, uv), float4(1.0, 1.0/255.0, 1.0/65025.0, 1.0/16581375.0)); }

float4 PS(float4 position : SV_POSITION, float4 color : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 at = uv * LowSize - 0.5, part = frac(at), step = 1.0 / LowSize;
    float2 a = (floor(at) + 0.5) * step, b = a + step;
    float own = Depth(uv);
    float4 near = float4(Depth(a), Depth(float2(b.x, a.y)), Depth(float2(a.x, b.y)), Depth(b));
    float4 weight = float4((1.0 - part.x) * (1.0 - part.y), part.x * (1.0 - part.y), (1.0 - part.x) * part.y, part.x * part.y);
    weight = (weight + 0.0001) * (0.001 + saturate(1.0 - abs(near - own) * SoftnessInv));
    float4 sum = tex2D(LowSampler, a) * weight.x + tex2D(LowSampler, float2(b.x, a.y)) * weight.y
        + tex2D(LowSampler, float2(a.x, b.y)) * weight.z + tex2D(LowSampler, b) * weight.w;
    return sum / dot(weight, 1.0);
}

technique SmokeUpscale { pass Pass0 { PixelShader = compile PS_SHADERMODEL PS(); } }
