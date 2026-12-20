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

// Lighting of "OTT Labs/Standard LV" (and everything that has to light exactly like it, e.g. "OTT Labs/Wet Metal"):
// Unity Standard (metallic), Bakery MonoSH when lightmapped, VRC Light Volumes for the diffuse ambient when a volume is
// active and _LightVolumes is on.

#ifndef WORLD_STANDARD_LV_LIGHTING_INCLUDED
#define WORLD_STANDARD_LV_LIGHTING_INCLUDED

#include "UnityPBSLighting.cginc"
#include "MonoSH.cginc"
#include "Packages/red.sim.lightvolumes/Shaders/LightVolumes.cginc"

half _LightVolumes;
// metres along the world normal that the volume sample moves off the surface (the Light Volumes package's
// _LightVolumesBias): a prop flush with a wall otherwise blends the wall's black interior voxels into its face. 0 = off.
half _LightVolumesBias;

struct SurfaceOutputStandardLV
{
    fixed3 Albedo;
    float3 Normal;
    half3 Emission;
    half Metallic;
    half Smoothness;
    half Occlusion;
    fixed Alpha;
};

inline SurfaceOutputStandard ToStandard(SurfaceOutputStandardLV s)
{
    SurfaceOutputStandard o;
    o.Albedo = s.Albedo; o.Normal = s.Normal; o.Emission = s.Emission; o.Metallic = s.Metallic;
    o.Smoothness = s.Smoothness; o.Occlusion = s.Occlusion; o.Alpha = s.Alpha;
    return o;
}

inline half4 LightingStandardLV(SurfaceOutputStandardLV s, float3 viewDir, UnityGI gi)
{
    return LightingStandard(ToStandard(s), viewDir, gi);
}

// LightVolumeSH (red.sim.lightvolumes) without its point-light pass: that code (light types, an indexed array) costs
// registers in every variant even where no point light volume exists and it returns at once. Point light volumes are
// not read; a scene that has some needs LV_PointLightVolumeSH called here
void LightVolumeSHOffset(float3 worldPos, out float3 L0, out float3 L1r, out float3 L1g, out float3 L1b, float3 worldPosOffset)
{
    L0 = 0; L1r = 0; L1g = 0; L1b = 0;
    if (_UdonLightVolumeEnabled == 0) {
        LV_SampleLightProbeDering(L0, L1r, L1g, L1b);
    } else {
        float4 occlusion = 1;
        LV_LightVolumeSH(worldPos + worldPosOffset, L0, L1r, L1g, L1b, occlusion);
    }
}

inline void LightingStandardLV_GI(SurfaceOutputStandardLV s, UnityGIInput data, inout UnityGI gi)
{
    SurfaceOutputStandard so = ToStandard(s);
    LightingStandard_GI(so, data, gi);
    MonoSHApply(data, s.Normal, s.Occlusion, gi);       // lightmapped: Bakery MonoSH decode
    #if !defined(LIGHTMAP_ON)
    if (_LightVolumes > 0.5 && LightVolumesEnabled() > 0.5)
    {
        float3 L0, L1r, L1g, L1b;
        LightVolumeSHOffset(data.worldPos, L0, L1r, L1g, L1b, s.Normal * _LightVolumesBias);
        gi.indirect.diffuse = max(LightVolumeEvaluate(s.Normal, L0, L1r, L1g, L1b), 0.0) * s.Occlusion;
    }
    #endif
}

#endif
