// COPY of StandardLV.cginc of Cyrus Appartment, made by Docs/Scene/port_wet.py, with one edit: a surface's
// textures from the atlas arrays under _ATLAS_SLICE (SHADER_EDITS in that tool, with the reason). Do not
// edit here.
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

// Surface code of "OTT Labs/Standard LV" and "OTT Labs/Standard LV Transparent" (the pragmas live in the shader
// files): Unity Standard (metallic) lighting, Bakery MonoSH when lightmapped, VRC Light Volumes for the diffuse
// ambient when a volume is active, and the door vertex motion of DoorAnim.cginc (a no-op without a door block).
// Vertex AO (2026-10-02, VertexAO.cs): the vertex colour's alpha multiplies the occlusion (light-volume diffuse and
// reflections), scaled by _VertexAO; meshes without colours read white.

#ifndef CYRUS_STANDARD_LV_INCLUDED
#define CYRUS_STANDARD_LV_INCLUDED

#include "StandardLVLighting.cginc"         // SurfaceOutputStandardLV + LightingStandardLV (MonoSH, light volumes)
#include "DoorAnim.cginc"

sampler2D _MainTex, _MetallicGlossMap, _BumpMap, _OcclusionMap, _EmissionMap;
#if defined(_ATLAS_SLICE)
#include "AtlasSlice.cginc"      // OTT City Streets: a surface's textures from the atlas arrays
#endif
fixed4 _Color, _EmissionColor;
half _Glossiness, _GlossMapScale, _Metallic, _BumpScale, _OcclusionStrength, _VertexAO;

struct Input
{
    float2 uv_MainTex;
    float4 color : COLOR;              // a = baked vertex AO (VertexAO.cs), white without colours
};

void DoorVert(inout appdata_full v)
{
    CyrusDoorDeform(v.vertex, v.normal, v.tangent);
}

void surf(Input IN, inout SurfaceOutputStandardLV o)
{
#if defined(_ATLAS_SLICE)
    fixed4 c = AtlasSliceAlbedo(IN.uv_MainTex) * _Color;
#else
    fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
#endif
    o.Albedo = c.rgb;
    o.Alpha = c.a;
    #ifdef _METALLICGLOSSMAP
    #if defined(_ATLAS_SLICE)
        fixed4 mg = AtlasSliceMetalGloss(IN.uv_MainTex);
    #else
        fixed4 mg = tex2D(_MetallicGlossMap, IN.uv_MainTex);
    #endif
        o.Metallic = mg.r;
        #ifdef _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
            o.Smoothness = c.a * _GlossMapScale;
        #else
            o.Smoothness = mg.a * _GlossMapScale;
        #endif
    #else
        o.Metallic = _Metallic;
        #ifdef _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
            o.Smoothness = c.a * _GlossMapScale;
        #else
            o.Smoothness = _Glossiness;
        #endif
    #endif
    #ifdef _NORMALMAP
    #if defined(_ATLAS_SLICE)
        o.Normal = UnpackScaleNormal(AtlasSliceNormal(IN.uv_MainTex), _BumpScale);
    #else
        o.Normal = UnpackScaleNormal(tex2D(_BumpMap, IN.uv_MainTex), _BumpScale);
    #endif
    #else
        o.Normal = float3(0, 0, 1);
    #endif
    o.Occlusion = LerpOneTo(tex2D(_OcclusionMap, IN.uv_MainTex).g, _OcclusionStrength) * LerpOneTo(IN.color.a, _VertexAO);
    #ifdef _EMISSION
        o.Emission = tex2D(_EmissionMap, IN.uv_MainTex).rgb * _EmissionColor.rgb;
    #else
        o.Emission = 0;
    #endif
}

#endif
