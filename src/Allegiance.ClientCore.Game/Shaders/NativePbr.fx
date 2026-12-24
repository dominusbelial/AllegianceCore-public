// HD-2: optional modern material on unchanged native geometry/UVs.
// Sector key + blue back light; P530 readability floor for HD albedo only.
//
// HD-6: tuned experimental PBR so it KEEPS the native colour mood while adding
// believable reflections/highlights (docs/reports/HD6_PBR_TUNING.md).
//
// Architecture (changed from HD-2/HD-5 after diagnosing the pale/grey/silver
// report): the BASE lighting is computed bit-for-bit like the native classic
// path — sRGB-encoded albedo * (bidirectional ambient 0.25 + key colour*ndotl +
// blue back/alt colour*ndotl) — in GAMMA space, exactly the equation native's
// fixed-function lighting produces (device3d.cpp:792 bidirectional branch;
// clusterIGC.h:331 GetBidirectionalAmbientLevel / :321-324 GetLightColorAlt).
// This guarantees the PBR hull keeps the native colour mood (warm diffuse, strong
// blue rim) on every surface.
//
// On TOP of that gamma base we add a GGX specular with a WHITE dielectric
// clearcoat f0 (0.04) — real painted hull plating reads as warm coloured diffuse
// + white clearcoat glints — intensified by the (tuned) metallic map and shaped
// by the (tuned) roughness map. This is the intended modern addition; native has
// no specular at all (device3d.cpp:758 SPECULARENABLE FALSE).
//
// Working in gamma space (not linear HDR) is deliberate: it is what the classic
// path does, and it avoids the linear->gamma re-encode amplifying the coloured
// back light and washing warm hulls toward silver (the HD-6 diagnostic).
#if OPENGL
#define VS_SHADERMODEL vs_3_0
#define PS_SHADERMODEL ps_3_0
#endif
float4x4 World, WorldViewProj, NormalMatrix;
float3 CameraPosition, KeyDirection, KeyColor, AltDirection, AltColor, Ambient;
float Opacity, CompressedMaps;
// HD-6 material/scene tuning uniforms (fed from HdMaterialRenderer.MaterialTuning).
float RoughnessScale, RoughnessBias, RoughnessMin, RoughnessMax;
float MetallicGain, MetallicDeadband, MetallicMin, MetallicMax;
float AmbientMetalFloor, Exposure, TonemapThreshold, TonemapSlope, EnvSheen;
float4 FlashPositions[4], FlashColors[4];
texture BaseMap, NormalMap, MetalMap, RoughMap, EmissionMap;
sampler BaseSampler = sampler_state { Texture=<BaseMap>; MinFilter=Linear; MagFilter=Linear; MipFilter=Linear; AddressU=Clamp; AddressV=Clamp; };
sampler NormalSampler = sampler_state { Texture=<NormalMap>; MinFilter=Linear; MagFilter=Linear; MipFilter=Linear; AddressU=Clamp; AddressV=Clamp; };
sampler MetalSampler = sampler_state { Texture=<MetalMap>; MinFilter=Linear; MagFilter=Linear; MipFilter=Linear; AddressU=Clamp; AddressV=Clamp; };
sampler RoughSampler = sampler_state { Texture=<RoughMap>; MinFilter=Linear; MagFilter=Linear; MipFilter=Linear; AddressU=Clamp; AddressV=Clamp; };
sampler EmissionSampler = sampler_state { Texture=<EmissionMap>; MinFilter=Linear; MagFilter=Linear; MipFilter=Linear; AddressU=Clamp; AddressV=Clamp; };
struct VIN { float4 Position:POSITION0; float3 Normal:NORMAL0; float2 UV:TEXCOORD0; float4 Tangent:TANGENT0; };
struct VOUT { float4 Position:POSITION0; float3 WorldPosition:TEXCOORD0; float3 Normal:TEXCOORD1; float2 UV:TEXCOORD2; float4 Tangent:TEXCOORD3; };
VOUT VS(VIN i) {
    VOUT o; o.Position=mul(i.Position,WorldViewProj); o.WorldPosition=mul(i.Position,World).xyz;
    o.Normal=mul(float4(i.Normal,0),NormalMatrix).xyz;
    o.Tangent=float4(mul(float4(i.Tangent.xyz,0),World).xyz,i.Tangent.w);
    o.UV=i.UV; return o;
}
// White clearcoat GGX highlight (gamma space, 0.04 dielectric f0). `metal` raises
// the glint strength on plating; roughness shapes its tightness. Colour follows
// the incident light (warm key → warm glint, blue back → cool glint), so the
// highlight reinforces rather than fights the native mood.
float3 Highlight(float3 n,float3 v,float3 l,float3 color,float metal,float rough) {
    float3 h=normalize(v+l+float3(0.000001,0,0));
    float nl=saturate(dot(n,l)), nv=max(0.004,saturate(dot(n,v)));
    float nh=saturate(dot(n,h)), vh=saturate(dot(v,h));
    float a=rough*rough, a2=a*a, d=nh*nh*(a2-1)+1;
    float distribution=a2/max(0.000001,3.14159265*d*d);
    float k=(rough+1)*(rough+1)/8;
    float geometry=nv/(nv*(1-k)+k)*nl/(nl*(1-k)+k);
    float3 fresnel=.042+(1-.042)*pow(1-vh,5);
    float3 spec=distribution*geometry*fresnel/max(.006,4*nv*nl);
    return spec*color*nl*(1+metal*1.8);
}
// HD-6 hue-preserving tone map + exposure. Only the PEAK channel is compressed
// and every channel is scaled by the same factor, so highlights roll off toward
// white without desaturating the hull (the legacy raw clip desaturated). Below
// TonemapThreshold the curve is identity: native's saturated midtones survive.
float3 ToneMap(float3 c) {
    float3 lc = c * Exposure;
    float peak = max(lc.r, max(lc.g, lc.b));
    if (peak <= TonemapThreshold) return lc;
    float mapped = TonemapThreshold + (peak-TonemapThreshold)/(1+max(peak-TonemapThreshold,0)/TonemapSlope);
    return lc * (mapped/max(peak,.00001));
}
// Shared lighting. Returns lit albedo (gamma space, ready for ToneMap) and the
// vectors/vals the flash loop needs.
float3 AlbedoColor(VOUT i, out float3 n, out float3 v, out float3 albedoG, out float metal, out float rough)
{
    n=normalize(i.Normal);
    float3 t=normalize(i.Tangent.xyz-n*dot(n,i.Tangent.xyz));
    float3 b=cross(n,t)*i.Tangent.w;
    float3 map=tex2D(NormalSampler,i.UV).xyz*2-1;
    if (CompressedMaps > .5) map.z=sqrt(saturate(1-dot(map.xy,map.xy)));
    n=normalize(t*map.x+b*map.y+n*map.z);
    v=normalize(CameraPosition-i.WorldPosition);
    float3 albedoS=tex2D(BaseSampler,i.UV).rgb;
    // sRGB-encoded albedo in EVERY path: PNG samples are already encoded; the
    // compressed BC7 sRGB sampler decodes to linear, so re-encode. The base
    // lighting runs in this gamma space (== classic/native) to preserve colour.
    albedoG = CompressedMaps > .5 ? pow(max(albedoS,0),1/2.2) : albedoS;
    // ── HD-6 material tuning (HD-2's estimated maps were too rough / not
    //    metallic enough, making the hull grey and matte). Applied here, per
    //    material, from the pack manifest; no texture regeneration needed. ──
    float metalMap=tex2D(MetalSampler,i.UV).r;
    float roughMap=tex2D(RoughSampler,i.UV).r;
    metal=metalMap>=MetallicDeadband ? (metalMap-MetallicDeadband)*MetallicGain+MetallicDeadband : metalMap;
    metal=clamp(metal,MetallicMin,MetallicMax);
    rough=clamp(roughMap*RoughnessScale+RoughnessBias,RoughnessMin,RoughnessMax);
    // ── Scene lighting — EXACT native classic equation in gamma space ─────────
    // albedo * (bidirectional ambient 0.25 + key*nl + blue alt*nl2), flat on every
    // surface (AmbientMetalFloor=1). Coloured key = sector m_color; alt = constant
    // blue (0,.5,1) (WinTrek.cpp:3635; clusterIGC.h:321-324, :331). No headlight.
    float3 color=albedoG*Ambient*lerp(1,AmbientMetalFloor,metal);
    color+=albedoG*KeyColor*saturate(dot(n,-KeyDirection));
    color+=albedoG*AltColor*saturate(dot(n,-AltDirection));
    // HD-6: white clearcoat highlights (modern addition; native has none).
    color+=Highlight(n,v,-KeyDirection,KeyColor,metal,rough);
    color+=Highlight(n,v,-AltDirection,AltColor,metal,rough);
    // Subtle neutral-cool fresnel sheen on metal so plating reads reflective at
    // grazing without tinting the warm hull. EnvSheen=0 disables.
    if (EnvSheen > 0.001) {
        float fres=pow(1-saturate(dot(n,v)),3);
        float3 refl=reflect(-v,n);
        float hem=saturate(refl.y*0.5+0.5);
        color+=fres*lerp(float3(.05,.06,.08),AltColor*.4,hem)*metal*EnvSheen;
    }
    return color;
}

float4 PS(VOUT i):COLOR0 {
    float3 n,v,albedo; float metal,rough;
    float3 color=AlbedoColor(i,n,v,albedo,metal,rough);
    float3 emisS=tex2D(EmissionSampler,i.UV).rgb;
    float3 emisG = CompressedMaps > .5 ? pow(max(emisS,0),1/2.2) : emisS;
    color+=emisG;
    return float4(clamp(ToneMap(color),0,1)*Opacity,Opacity);
}

float4 PSFlash(VOUT i):COLOR0 {
    float3 n,v,albedo; float metal,rough;
    float3 color=AlbedoColor(i,n,v,albedo,metal,rough);
    // Unrolled four-light budget (SM3/MojoShader: no dynamic loop bound or
    // branch). Inactive slots carry range 0 / black colour, so their squared
    // falloff contributes ~nothing. Squared finite-range falloff.
    for (int j=0; j<4; j++) {
        float3 delta=FlashPositions[j].xyz-i.WorldPosition;
        float distance2=dot(delta,delta);
        float range=max(FlashPositions[j].w,1e-3);
        float fade=saturate(1-distance2/(range*range));
        float3 ldir=delta/max(sqrt(distance2),.001);
        float3 fcol=FlashColors[j].rgb*fade*fade;
        color+=albedo*fcol*saturate(dot(n,ldir));
        color+=Highlight(n,v,ldir,fcol,metal,rough);
    }
    float3 emisS=tex2D(EmissionSampler,i.UV).rgb;
    float3 emisG = CompressedMaps > .5 ? pow(max(emisS,0),1/2.2) : emisS;
    color+=emisG;
    return float4(clamp(ToneMap(color),0,1)*Opacity,Opacity);
}
// ─────────────────────────────────────────────────────────────────────────────
// P984 — the LINEAR HDR variants (visuals.space.hdrPipeline).
//
// Same geometry, maps and material tuning; the BASE lighting is evaluated in
// LINEAR space instead of gamma space, and the result is written to the float
// scene target with the sRGB transfer applied ONCE on write. There is no tone
// curve and no clamp here: the single end-of-scene output transform
// (Shaders/Tonemap.fx) owns the hue-preserving shoulder, so a highlight reaches
// the float target above 1.0 instead of being compressed inside the shader.
//
// Linear lighting means the sampled albedo/emission and the sector light colours
// are decoded first (`SrgbToLinear3`) and the GGX clearcoat runs on linear
// colours; the shader then encodes its linear radiance with `LinearToSrgb3` so
// the float target stays in the display-encoded domain every other writer uses
// (BasicEffect hulls/sky/particles emit encoded values — see HdrOutput's notes).
// The OFF path above is untouched: it still runs the HD-6 gamma-space curve.
float3 SrgbToLinear3(float3 c) {
    c=max(c,0);
    float3 lo=c/12.92;
    float3 hi=pow((c+0.055)/1.055,float3(2.4,2.4,2.4));
    return lerp(hi,lo,step(c,float3(0.04045,0.04045,0.04045)));
}
float3 LinearToSrgb3(float3 c) {
    c=max(c,0);
    float3 lo=c*12.92;
    float3 hi=1.055*pow(c,float3(1.0/2.4,1.0/2.4,1.0/2.4))-0.055;
    return lerp(hi,lo,step(c,float3(0.0031308,0.0031308,0.0031308)));
}
float3 AlbedoColorLinear(VOUT i, out float3 n, out float3 v, out float3 albedoL, out float metal, out float rough)
{
    n=normalize(i.Normal);
    float3 t=normalize(i.Tangent.xyz-n*dot(n,i.Tangent.xyz));
    float3 b=cross(n,t)*i.Tangent.w;
    float3 map=tex2D(NormalSampler,i.UV).xyz*2-1;
    if (CompressedMaps > .5) map.z=sqrt(saturate(1-dot(map.xy,map.xy)));
    n=normalize(t*map.x+b*map.y+n*map.z);
    v=normalize(CameraPosition-i.WorldPosition);
    float3 albedoS=tex2D(BaseSampler,i.UV).rgb;
    // Compressed BC7 maps are sampled through an sRGB texture (already linear);
    // the uncompressed PNG fallback is sRGB-encoded and is decoded here.
    albedoL = CompressedMaps > .5 ? max(albedoS,0) : SrgbToLinear3(albedoS);
    float metalMap=tex2D(MetalSampler,i.UV).r;
    float roughMap=tex2D(RoughSampler,i.UV).r;
    metal=metalMap>=MetallicDeadband ? (metalMap-MetallicDeadband)*MetallicGain+MetallicDeadband : metalMap;
    metal=clamp(metal,MetallicMin,MetallicMax);
    rough=clamp(roughMap*RoughnessScale+RoughnessBias,RoughnessMin,RoughnessMax);
    // The same native bidirectional equation (ambient + key + blue alt) as the
    // gamma path, with every light colour decoded to linear.
    float3 ambientL=SrgbToLinear3(Ambient);
    float3 keyL=SrgbToLinear3(KeyColor);
    float3 altL=SrgbToLinear3(AltColor);
    float3 color=albedoL*ambientL*lerp(1,AmbientMetalFloor,metal);
    color+=albedoL*keyL*saturate(dot(n,-KeyDirection));
    color+=albedoL*altL*saturate(dot(n,-AltDirection));
    color+=Highlight(n,v,-KeyDirection,keyL,metal,rough);
    color+=Highlight(n,v,-AltDirection,altL,metal,rough);
    if (EnvSheen > 0.001) {
        float fres=pow(1-saturate(dot(n,v)),3);
        float3 refl=reflect(-v,n);
        float hem=saturate(refl.y*0.5+0.5);
        color+=fres*lerp(float3(.05,.06,.08),altL*.4,hem)*metal*EnvSheen;
    }
    return color;
}

float4 PSHdr(VOUT i):COLOR0 {
    float3 n,v,albedo; float metal,rough;
    float3 color=AlbedoColorLinear(i,n,v,albedo,metal,rough);
    float3 emisS=tex2D(EmissionSampler,i.UV).rgb;
    float3 emisL = CompressedMaps > .5 ? max(emisS,0) : SrgbToLinear3(emisS);
    color+=emisL;
    // Exposure is the material tuning's (1.0 by default), applied in linear
    // space; no curve, no clamp — the scene target is floating point.
    return float4(LinearToSrgb3(color*Exposure)*Opacity,Opacity);
}

float4 PSFlashHdr(VOUT i):COLOR0 {
    float3 n,v,albedo; float metal,rough;
    float3 color=AlbedoColorLinear(i,n,v,albedo,metal,rough);
    for (int j=0; j<4; j++) {
        float3 delta=FlashPositions[j].xyz-i.WorldPosition;
        float distance2=dot(delta,delta);
        float range=max(FlashPositions[j].w,1e-3);
        float fade=saturate(1-distance2/(range*range));
        float3 ldir=delta/max(sqrt(distance2),.001);
        float3 fcol=SrgbToLinear3(FlashColors[j].rgb)*fade*fade;
        color+=albedo*fcol*saturate(dot(n,ldir));
        color+=Highlight(n,v,ldir,fcol,metal,rough);
    }
    float3 emisS=tex2D(EmissionSampler,i.UV).rgb;
    float3 emisL = CompressedMaps > .5 ? max(emisS,0) : SrgbToLinear3(emisS);
    color+=emisL;
    return float4(LinearToSrgb3(color*Exposure)*Opacity,Opacity);
}
technique NativePbr { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PS(); } }

technique EffectLitPbr { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PSFlash(); } }

// P984 — the HDR path's techniques (selected when visuals.space.hdrPipeline is on
// and the float scene target exists). No ToneMap call, no clamp.
technique NativePbrHdr { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PSHdr(); } }

technique EffectLitPbrHdr { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PSFlashHdr(); } }

// ─────────────────────────────────────────────────────────────────────────────
// DW1 — the worn variants (visuals.ships.damageWear / visuals.stations.damageWear), used only
// for a damaged hull whose material carries masks: BaseMap alpha = edge wear, EmissionMap
// alpha = panel seams. The functions above are not touched, so an undamaged hull compiles
// and draws exactly as before; WornPixel repeats their lighting for both domains.
//
// Where mgfxc is not installed, tools/dw1-worn-shader/derive.py translates this section to
// GLSL. Keep it to plain float code with explicit vector constructors.
//
// WearLook (Rendering/HullWear.cs): x seams, y edge spread, z heavy wear, w molten glow.
float4 WearLook;
#define SEAM_DARKEN 0.6
#define SEAM_ROUGH 0.12
#define EDGE_FIRST 0.97
#define EDGE_LAST 0.45
#define EDGE_SOFT 0.12
#define MOLTEN_START 0.8
#define MOLTEN_FULL 0.95
#define MOLTEN_HDR 4.0
#define OWN_LIGHT 8.0
#ifdef SKY_LIGHT
// SK2 — Shaders/NativePbrSky.fx only.
float3 SkyOnHull(float3 n,float3 v,float3 albedo,float metal,float rough,bool hdr);
#endif
float4 WornPixel(VOUT i, bool hdr, bool flashes)
{
    float3 n=normalize(i.Normal);
    float3 t=normalize(i.Tangent.xyz-n*dot(n,i.Tangent.xyz));
    float3 b=cross(n,t)*i.Tangent.w;
    float3 map=tex2D(NormalSampler,i.UV).xyz*2.0-1.0;
    if (CompressedMaps > 0.5) { map.z=sqrt(saturate(1.0-dot(map.xy,map.xy))); }
    n=normalize(t*map.x+b*map.y+n*map.z);
    float3 v=normalize(CameraPosition-i.WorldPosition);
    float4 base=tex2D(BaseSampler,i.UV);
    float4 emis=tex2D(EmissionSampler,i.UV);

    // The wear is mixed in display space in both domains, so HDR and LDR hulls match.
    float3 gammaIn=float3(1.0/2.2,1.0/2.2,1.0/2.2);
    float3 paint=base.rgb;
    if (hdr) { if (CompressedMaps > 0.5) { paint=LinearToSrgb3(base.rgb); } }
    else { if (CompressedMaps > 0.5) { paint=pow(max(base.rgb,float3(0.0,0.0,0.0)),gammaIn); } }

    // The hull's own lights keep their full colour: no wear and no glow on them.
    float hull=1.0-saturate(max(emis.r,max(emis.g,emis.b))*OWN_LIGHT);
    float seam=emis.a*WearLook.x*hull;
    // Sharpest edges first. The threshold slides down the mask as the damage grows.
    float start=lerp(EDGE_FIRST,EDGE_LAST,WearLook.y);
    float edge=smoothstep(start,start+EDGE_SOFT,base.a)*saturate(WearLook.y*10.0);
    edge=lerp(edge,max(edge,base.a),WearLook.z)*hull;
    float3 gentle=paint*0.85+0.06;
    float3 bare=paint*0.5+0.30;
    paint=paint*(1.0-SEAM_DARKEN*seam);
    paint=lerp(paint,lerp(gentle,bare,WearLook.z),edge);

    float metalMap=tex2D(MetalSampler,i.UV).r;
    float roughMap=tex2D(RoughSampler,i.UV).r;
    float metal=metalMap;
    if (metalMap >= MetallicDeadband) { metal=(metalMap-MetallicDeadband)*MetallicGain+MetallicDeadband; }
    metal=clamp(metal,MetallicMin,MetallicMax);
    float rough=clamp(roughMap*RoughnessScale+RoughnessBias,RoughnessMin,RoughnessMax);
    rough=min(max(rough,1.0),rough+SEAM_ROUGH*seam+lerp(0.05,0.18,WearLook.z)*edge);
    metal=min(max(metal,1.0),metal+lerp(0.03,0.15,WearLook.z)*edge);

    float3 albedo=paint, ambient=Ambient, key=KeyColor, alt=AltColor;
    if (hdr) { albedo=SrgbToLinear3(paint); ambient=SrgbToLinear3(Ambient); key=SrgbToLinear3(KeyColor); alt=SrgbToLinear3(AltColor); }
    float3 color=albedo*ambient*lerp(1.0,AmbientMetalFloor,metal);
    color+=albedo*key*saturate(dot(n,-KeyDirection));
    color+=albedo*alt*saturate(dot(n,-AltDirection));
    color+=Highlight(n,v,-KeyDirection,key,metal,rough);
    color+=Highlight(n,v,-AltDirection,alt,metal,rough);
    if (EnvSheen > 0.001) {
        float facing=1.0-saturate(dot(n,v));
        float hem=saturate(reflect(-v,n).y*0.5+0.5);
        color+=facing*facing*facing*lerp(float3(0.05,0.06,0.08),alt*0.4,hem)*metal*EnvSheen;
    }
#ifdef SKY_LIGHT
    color+=SkyOnHull(n,v,albedo,metal,rough,hdr);
#endif
    if (flashes) {
        for (int j=0; j<4; j++) {
            float3 delta=FlashPositions[j].xyz-i.WorldPosition;
            float distance2=dot(delta,delta);
            float range=max(FlashPositions[j].w,0.001);
            float fade=saturate(1.0-distance2/(range*range));
            float3 ldir=delta/max(sqrt(distance2),0.001);
            float3 fcol=FlashColors[j].rgb;
            if (hdr) { fcol=SrgbToLinear3(fcol); }
            fcol=fcol*fade*fade;
            color+=albedo*fcol*saturate(dot(n,ldir));
            color+=Highlight(n,v,ldir,fcol,metal,rough);
        }
    }

    float3 light=emis.rgb;
    if (hdr) { if (CompressedMaps > 0.5) { light=max(emis.rgb,float3(0.0,0.0,0.0)); } else { light=SrgbToLinear3(emis.rgb); } }
    else { if (CompressedMaps > 0.5) { light=pow(max(emis.rgb,float3(0.0,0.0,0.0)),gammaIn); } }
    color+=light;

    // Molten cracks: dark red at the rim, yellow-orange in the deepest wear.
    float heat=smoothstep(MOLTEN_START,MOLTEN_FULL,base.a)*hull;
    float3 glow=lerp(float3(0.75,0.10,0.01),float3(1.0,0.58,0.12),heat)*heat*WearLook.w;
    if (hdr) {
        color+=SrgbToLinear3(glow)*MOLTEN_HDR;
        return float4(LinearToSrgb3(color*Exposure)*Opacity,Opacity);
    }
    color+=glow;
    return float4(clamp(ToneMap(color),0.0,1.0)*Opacity,Opacity);
}
float4 PSWorn(VOUT i):COLOR0 { return WornPixel(i,false,false); }
float4 PSFlashWorn(VOUT i):COLOR0 { return WornPixel(i,false,true); }
float4 PSHdrWorn(VOUT i):COLOR0 { return WornPixel(i,true,false); }
float4 PSFlashHdrWorn(VOUT i):COLOR0 { return WornPixel(i,true,true); }
technique NativePbrWorn { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PSWorn(); } }

technique EffectLitPbrWorn { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PSFlashWorn(); } }

technique NativePbrHdrWorn { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PSHdrWorn(); } }

technique EffectLitPbrHdrWorn { pass Pass0 { VertexShader=compile VS_SHADERMODEL VS(); PixelShader=compile PS_SHADERMODEL PSFlashHdrWorn(); } }
