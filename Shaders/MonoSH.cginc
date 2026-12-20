// Bakery MonoSH lightmap decode for the package's shaders. A MonoSH bake stores L0 in unity_Lightmap and the L1
// direction in unity_LightmapInd; Unity's own decode treats that as a dominant direction and comes out 2.5-3x too dark
// on lit sides. Same maths as BakeryMonoSH() with non-linear (Geomerics) evaluation, but self-contained so surface
// shaders can use it.
//
//   MonoSHIrradiance(lightmapUV, worldNormal)            irradiance from the lightmap (0 when not lightmapped)
//   MonoSHApply(data, normal, occlusion, gi)   call at the end of a Lighting*_GI function
//   #pragma surface surf StandardMonoSH ...          drop-in for "surf Standard" (include this file first)

#ifndef WORLD_MONOSH_INCLUDED
#define WORLD_MONOSH_INCLUDED

#include "UnityPBSLighting.cginc"

float MonoSHEvaluateL1Geomerics(float L0, float3 L1, float3 n)
{
    float R0 = L0;
    float3 R1 = 0.5f * L1;
    float lenR1 = length(R1);
    float q = dot(normalize(R1 + 1e-6), n) * 0.5 + 0.5;
    float p = 1.0f + 2.0f * lenR1 / max(R0, 1e-6);
    float a = (1.0f - lenR1 / max(R0, 1e-6)) / (1.0f + lenR1 / max(R0, 1e-6));
    return R0 * (a + (1.0f - a) * (p + 1.0f) * pow(saturate(q), p));
}

half3 MonoSHIrradiance(float2 lmUV, half3 normalWorld)
{
#if defined(LIGHTMAP_ON) && defined(DIRLIGHTMAP_COMBINED)
    float3 dominantDir = UNITY_SAMPLE_TEX2D_SAMPLER(unity_LightmapInd, unity_Lightmap, lmUV).xyz;
    float3 L0 = DecodeLightmap(UNITY_SAMPLE_TEX2D(unity_Lightmap, lmUV));
    float3 d = dominantDir * 2 - 1;
    // closed form (the same values to float rounding): with L1 = 2 L0 d per channel the per-channel SH is L0 k
    // (k = 1 + 2 n.d), the luma's Geomerics evaluation (MonoSHEvaluateL1Geomerics at R0 = Y, |R1| = Y |d|) is Y G, and the
    // rescale L0 k x lerp(1, G / k, s) is L0 x lerp(k, G, s) - no per-channel L1 vectors, two divides fewer than per channel
    float nd = dot(normalWorld, d), r2 = dot(d, d), r = sqrt(r2), k = 1.0 + 2.0 * nd;
    float q = saturate(nd * rsqrt(max(r2, 1e-12)) * 0.5 + 0.5);
    float G = (1.0 - r) / (1.0 + r) + 4.0 * r * pow(q, 1.0 + 2.0 * r);
    return max(L0 * lerp(k, G, saturate(dot(L0, 1) * k * 16.0)), 0.0);
#elif defined(LIGHTMAP_ON)
    return DecodeLightmap(UNITY_SAMPLE_TEX2D(unity_Lightmap, lmUV));
#else
    return 0;
#endif
}

// replace the stock lightmap diffuse (dominant-direction decode) with the MonoSH one; probes are left alone
inline void MonoSHApply(UnityGIInput data, half3 normalWorld, half occlusion, inout UnityGI gi)
{
#if defined(LIGHTMAP_ON) && defined(DIRLIGHTMAP_COMBINED)
    gi.indirect.diffuse = MonoSHIrradiance(data.lightmapUV.xy, normalWorld) * occlusion;
#endif
}

// "surf StandardMonoSH": Unity's Standard lighting with the MonoSH lightmap decode
inline half4 LightingStandardMonoSH(SurfaceOutputStandard s, float3 viewDir, UnityGI gi)
{
    return LightingStandard(s, viewDir, gi);
}

inline void LightingStandardMonoSH_GI(SurfaceOutputStandard s, UnityGIInput data, inout UnityGI gi)
{
    LightingStandard_GI(s, data, gi);
    MonoSHApply(data, s.Normal, s.Occlusion, gi);
}

#endif
