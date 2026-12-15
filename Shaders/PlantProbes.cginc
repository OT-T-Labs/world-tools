// MIT License
//
// Copyright (c) 2026 Cyrie
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

// Per-plant light probes and the wind for the greenery shaders (OTT Labs/Foliage, OTT Labs/Plant Solid).
//
// All plants render through ONE renderer (Greenery Combined, built by GreeneryBuilder), and Unity gives a renderer a
// single light probe, which would light a tree in the warm bar like a vine on the dark facade. The builder samples the
// scene's probes at an anchor per plant (per 1.5 m cell along the long vine and ivy runs) into _ProbeAtlas: 8 x N
// RGBAFloat, row = anchor, texels 0-6 = unity_SHAr, SHAg, SHAb, SHBr, SHBg, SHBb, SHC, texel 7 = the anchor position.
// uv1.z holds anchor + 1; 0 (the separate source pieces while they are edited) keeps Unity's own probes.
// Reflections: Unity would pick one reflection probe for the whole renderer, so the builder picks two itself, the probe
// that wins (Unity's rule: importance, then the smaller box) for most indoor plants and for most outdoor plants, and
// passes their cubemaps and boxes: _IndoorReflection / _OutdoorReflection, box-projected while the pixel is inside
// that probe's box. The renderer's own probe usage is Off.
// Both cubemaps go through DecodeHDR with their _HDR values, like unity_SpecCube0: BC6H on PC (1, 1, 0, 0, a no-op),
// RGBM-encoded ASTC on Android (HDR cubemap encoding Normal, see the Quest copy's Docs/Quest/plan.md), which read raw
// is ~16x too bright (2026-10-15: pale, silvery leaves and glassy pots on Quest).

#ifndef OTT_PLANT_PROBES_INCLUDED
#define OTT_PLANT_PROBES_INCLUDED

#include "UnityPBSLighting.cginc"
#include "MonoSH.cginc"
#include "WeatherState.cginc"     // the world's wind for the outdoor sway (2026-10-01)
// VRC Light Volumes (red.sim.lightvolumes): per-pixel probe light when the world has volumes
#include "Packages/red.sim.lightvolumes/Shaders/LightVolumes.cginc"

sampler2D _ProbeAtlas;
float4 _ProbeAtlas_TexelSize;
UNITY_DECLARE_TEXCUBE(_IndoorReflection);    // baked probe cubemaps: BC6H on PC, RGBM-encoded ASTC on Android
UNITY_DECLARE_TEXCUBE(_OutdoorReflection);
half4 _IndoorReflection_HDR, _OutdoorReflection_HDR;   // Unity's per-texture decode values (as _Tex_HDR in Bakery/ftSkybox.shader)
float4 _IndoorProbePos, _OutdoorProbePos;    // capture points, w = 1: box-project inside the box below
float4 _IndoorBoxMin, _IndoorBoxMax, _OutdoorBoxMin, _OutdoorBoxMax;
float _WindStrength, _WindSpeed;
float4 _WindDir, _InsideMin, _InsideMax;

float PlantOutdoor(float3 wp)
{
    float3 a = step(_InsideMin.xyz, wp) * step(wp, _InsideMax.xyz);
    return 1.0 - a.x * a.y * a.z;
}

// exterior sky compensation (SkyCompensation.cs): outdoor albedo x _AlbedoGain, except inside _GainSkipMin/Max - the
// vault, which is indoors but above the interior box (its vines dim with the rest of the vault interior)
half _AlbedoGain;
float4 _GainSkipMin, _GainSkipMax;

half PlantAlbedoGain(float3 wp, float outdoor)
{
    float3 a = step(_GainSkipMin.xyz, wp) * step(wp, _GainSkipMax.xyz);
    return lerp(1.0, _AlbedoGain, outdoor * (1.0 - a.x * a.y * a.z));
}

// wind sway outside the interior box: uv1.x = amplitude weight in metres, uv1.y = phase (Docs/Plants generator).
// The weather's wind (WeatherState.cginc, 2026-10-01: RAIN STORM brings high winds) scales the sway: 0.75 x in a calm,
// 1 x gusty (the default), 1.6 x in a gale; the sway runs on half real time, half the wind clock, so it quickens in a
// gale without jumping
void PlantWind(inout float4 vertex, float2 sway)
{
    float3 wp = mul(unity_ObjectToWorld, vertex).xyz;
    float windW = UdonWeather().y;
    float windGain = windW < 1.0 ? lerp(0.75, 1.0, saturate((windW - 0.6) / 0.4)) : 1.0 + 0.5 * (windW - 1.0);
    float amp = sway.x * _WindStrength * PlantOutdoor(wp) * windGain;
    float ph = sway.y * 6.2832;
    float t = (_Time.y + UdonWindClock()) * 0.5 * _WindSpeed;
    float gust = 0.55 + 0.45 * sin(t * 0.31 + wp.x * 0.07 + wp.z * 0.05);
    float s = sin(t + ph + wp.x * 0.35) * gust + 0.35 * sin(t * 2.3 + ph * 1.7 + wp.z * 0.5);
    float flutter = sin(t * 7.1 + ph * 13.0 + (wp.x + wp.y) * 9.0) * 0.12;
    float2 d = normalize(_WindDir.xz + 1e-4);
    wp.xz += d * (s + flutter) * amp;
    wp.y -= abs(s) * amp * 0.15;
    vertex.xyz = mul(unity_WorldToObject, float4(wp, 1.0)).xyz;
}

float4 PlantAtlasTexel(float row, float col)
{
    return tex2Dlod(_ProbeAtlas, float4((col + 0.5) * _ProbeAtlas_TexelSize.x, (row + 0.5) * _ProbeAtlas_TexelSize.y, 0, 0));
}

// vertex stage: the anchor's L0/L1 coefficients for the per-pixel part, the L2 band evaluated for the vertex normal
// (L2 is even, so it serves the back of a leaf as well); shL2.w = 1 when the atlas applies
void PlantProbeVertex(float anchor1, float3 worldNormal, out float4 shR, out float4 shG, out float4 shB, out float4 shL2)
{
    shR = 0; shG = 0; shB = 0; shL2 = 0;
    if (anchor1 < 0.5) return;
    float row = anchor1 - 1.0;
    shR = PlantAtlasTexel(row, 0);
    shG = PlantAtlasTexel(row, 1);
    shB = PlantAtlasTexel(row, 2);
    float4 br = PlantAtlasTexel(row, 3), bg = PlantAtlasTexel(row, 4), bb = PlantAtlasTexel(row, 5), c = PlantAtlasTexel(row, 6);
    float4 vB = worldNormal.xyzz * worldNormal.yzzx;
    float vC = worldNormal.x * worldNormal.x - worldNormal.y * worldNormal.y;
    shL2 = float4(dot(br, vB), dot(bg, vB), dot(bb, vB), 1.0);
    shL2.rgb += c.rgb * vC;
}

// fragment stage: irradiance for world normal n (ShadeSH9 with the anchor's coefficients)
half3 PlantProbeLight(float4 shR, float4 shG, float4 shB, float4 shL2, float3 n)
{
    float4 n1 = float4(n, 1.0);
    half3 c = max(0, float3(dot(shR, n1), dot(shG, n1), dot(shB, n1)) + shL2.rgb);
    #ifdef UNITY_COLORSPACE_GAMMA
        c = LinearToGammaSpace(c);
    #endif
    return c;
}

// Standard lighting with the atlas probe in place of the renderer's
struct SurfaceOutputPlant
{
    fixed3 Albedo;
    float3 Normal;
    half3 Emission;
    half Metallic;
    half Smoothness;
    half Occlusion;
    fixed Alpha;
    half3 ProbeLight;   // irradiance from the atlas (or the light volumes) for the final world normal
    half Atlas;         // 1 = the atlas applies (combined renderer: its reflection probes too), 0 = Unity's probes
    half Volume;        // 1 = ProbeLight came from VRC Light Volumes (diffuse only; reflections as per Atlas)
    half Outdoor;       // 1 = reflect _OutdoorReflection
};

// VRC Light Volumes: per-pixel probe light at the world position for both sides of a leaf. Returns 1 when the world
// has volumes (front / back filled), 0 otherwise (the caller keeps its atlas or probe path). Volumes are position
// exact, so the combined renderer's per-plant atlas is not needed while they are on.
half PlantVolumeLight(float3 wp, float3 n, out half3 front, out half3 back)
{
    front = 0; back = 0;
    if (LightVolumesEnabled() < 0.5) return 0;
    float3 L0, L1r, L1g, L1b;
    LightVolumeSH(wp, L0, L1r, L1g, L1b);
    front = max(LightVolumeEvaluate(n, L0, L1r, L1g, L1b), 0.0);
    back = max(LightVolumeEvaluate(-n, L0, L1r, L1g, L1b), 0.0);
    return 1;
}

inline SurfaceOutputStandard PlantToStandard(SurfaceOutputPlant s)
{
    SurfaceOutputStandard o;
    o.Albedo = s.Albedo; o.Normal = s.Normal; o.Emission = s.Emission; o.Metallic = s.Metallic;
    o.Smoothness = s.Smoothness; o.Occlusion = s.Occlusion; o.Alpha = s.Alpha;
    return o;
}

inline half4 LightingPlant(SurfaceOutputPlant s, float3 viewDir, UnityGI gi)
{
    return LightingStandard(PlantToStandard(s), viewDir, gi);
}

inline void LightingPlant_GI(SurfaceOutputPlant s, UnityGIInput data, inout UnityGI gi)
{
    SurfaceOutputStandard so = PlantToStandard(s);
    LightingStandard_GI(so, data, gi);
    CyrusApplyMonoSH(data, s.Normal, s.Occlusion, gi);   // if a plant is ever lightmapped: Bakery MonoSH decode
    if (s.Atlas > 0.5 || s.Volume > 0.5) gi.indirect.diffuse = s.ProbeLight * s.Occlusion;
    if (s.Atlas > 0.5)
    {
        half perceptualRoughness = SmoothnessToPerceptualRoughness(s.Smoothness);
        perceptualRoughness = perceptualRoughness * (1.7 - 0.7 * perceptualRoughness);
        half mip = perceptualRoughnessToMipmapLevel(perceptualRoughness);
        half3 r = reflect(-data.worldViewDir, s.Normal);
        float3 p = data.worldPos;
        bool outdoor = s.Outdoor > 0.5;
        float4 probe = outdoor ? _OutdoorProbePos : _IndoorProbePos;
        float4 bmin = outdoor ? _OutdoorBoxMin : _IndoorBoxMin;
        float4 bmax = outdoor ? _OutdoorBoxMax : _IndoorBoxMax;
        if (probe.w > 0.5 && all(p >= bmin.xyz) && all(p <= bmax.xyz))
            r = BoxProjectedCubemapDirection(r, p, float4(probe.xyz, 1.0), bmin, bmax);
        half4 envRaw = outdoor ? UNITY_SAMPLE_TEXCUBE_LOD(_OutdoorReflection, r, mip)
                               : UNITY_SAMPLE_TEXCUBE_LOD(_IndoorReflection, r, mip);
        half3 env = DecodeHDR(envRaw, outdoor ? _OutdoorReflection_HDR : _IndoorReflection_HDR);
        gi.indirect.specular = env * s.Occlusion;
    }
}

#endif
