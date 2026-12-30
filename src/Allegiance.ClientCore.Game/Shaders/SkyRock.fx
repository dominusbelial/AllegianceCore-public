// The large rocks that circle a planet in the sky (PlanetGroup.cs). Their craters and rough ground are a cube map made on the player's
// computer: the direction of the ground in rgb, in the rock's own space, and how light the stone is in a.

float4x4 Place;      // the rock's own space to the screen
float4 Sun;          // toward the sun in the rock's own space; w = light that is everywhere
float4 Light;        // the sun's colour and strength on this rock; w unused
float4 Dark;         // colour of the darkest and of the lightest stone; w unused
float4 Bright;

texture GroundTexture;
samplerCUBE Ground = sampler_state { Texture = <GroundTexture>; MinFilter = Linear; MagFilter = Linear; MipFilter = Linear; AddressU = Clamp; AddressV = Clamp; AddressW = Clamp; };

struct VS_OUT { float4 Position : POSITION0; float3 Out : TEXCOORD0; };

VS_OUT VS(float4 position : POSITION0)
{
    VS_OUT o;
    o.Position = mul(float4(position.xyz, 1.0), Place);
    o.Out = position.xyz;
    return o;
}

float4 PS(float3 from : TEXCOORD0) : COLOR0
{
    float3 d = normalize(from);
    float4 ground = texCUBE(Ground, d);
    float3 n = normalize(ground.rgb * 2.0 - 1.0);
    // Dusty stone is lit more evenly than a smooth ball, up to a hard line where the night begins.
    float lit = pow(max(dot(n, Sun.xyz), 0.0001), 0.80) * saturate(dot(d, Sun.xyz) * 3.0 + 0.75);
    float3 stone = lerp(Dark.rgb, Bright.rgb, saturate((ground.a - 0.20) * 1.25));
    return float4(stone * (Light.rgb * lit + Sun.w), 1.0);
}

technique SkyRock { pass P0 { VertexShader = compile vs_3_0 VS(); PixelShader = compile ps_3_0 PS(); } }
