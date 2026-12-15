// COPY of Standard LV.shader of Cyrus Appartment, made by Docs/Scene/port_wet.py, with two edits: a switch
// to draw both sides, Back by default, and a surface's textures from the atlas arrays (SHADER_EDITS in
// that tool, with the reasons). Do not edit here.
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

Shader "OTT Labs/Standard LV"
{
    // Unity Standard (metallic) for the PROBE-LIT objects of the apartment (door leaves, elevator doors, the roof
    // stairs, glass frames): the same properties and keywords as Standard / Bakery Standard, so a material copy keeps
    // its look, but the diffuse ambient comes from VRC Light Volumes at the pixel's world position when a volume is
    // active (a 20 m stair is no longer lit by one probe sample); without volumes the light probes apply as before.
    // Reflections stay the reflection probes. Lightmapped use decodes Bakery MonoSH like the other Cyrus shaders.
    // LightingAudit.ProbeLit lists the renderers, LightVolumeMaterials.Convert makes the "<name> LV" copies.
    // The door leaves swing in the vertex shader (DoorAnim.cginc, driven by ApartmentDoor's property block); on every
    // other renderer that code is a no-op. The surface code is shared with "Standard LV Transparent" (StandardLV.cginc).

    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Glossiness ("Smoothness", Range(0, 1)) = 0.5
        _GlossMapScale ("Smoothness Scale", Range(0, 1)) = 1.0
        [Enum(Metallic Alpha, 0, Albedo Alpha, 1)] _SmoothnessTextureChannel ("Smoothness texture channel", Float) = 0
        [Gamma] _Metallic ("Metallic", Range(0, 1)) = 0.0
        _MetallicGlossMap ("Metallic (A = smoothness)", 2D) = "white" {}
        _BumpScale ("Normal Scale", Float) = 1.0
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _OcclusionStrength ("Occlusion Strength", Range(0, 1)) = 1.0
        _VertexAO ("Vertex AO (vertex colour alpha, VertexAO.cs)", Range(0, 1)) = 1.0
        // OTT City Streets: a surface's textures from the atlas arrays (AtlasSlice.cginc, CitySurfaces.cs)
        [Toggle(_ATLAS_SLICE)] _AtlasSliceOn ("Atlas slices", Float) = 0
        [NoScaleOffset] _SliceAlb ("Atlas albedo array", 2DArray) = "" {}
        [NoScaleOffset] _SliceMS ("Atlas metal-gloss array", 2DArray) = "" {}
        [NoScaleOffset] _SliceNrm ("Atlas normal array", 2DArray) = "" {}
        _AtlasSlice ("Atlas slices (albedo, metal-gloss, normal; -1 none)", Vector) = (0, -1, -1, 0)
        _OcclusionMap ("Occlusion", 2D) = "white" {}
        [HDR] _EmissionColor ("Emission Color", Color) = (0, 0, 0)
        _EmissionMap ("Emission", 2D) = "white" {}
        [Toggle] _LightVolumes ("Use VRC Light Volumes", Float) = 1
        _LightVolumesBias ("Light Volumes bias (m along the normal)", Float) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull (OTT City Streets: Off for a thin shell seen from both sides)", Float) = 2
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        LOD 300
        Cull [_Cull]

        CGPROGRAM
        #pragma surface surf StandardLV fullforwardshadows addshadow vertex:DoorVert exclude_path:deferred exclude_path:prepass
        #pragma target 4.0
        #pragma shader_feature _NORMALMAP
        #pragma shader_feature _METALLICGLOSSMAP
        #pragma shader_feature _EMISSION
        #pragma shader_feature _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
        #pragma shader_feature_local _ATLAS_SLICE
        #include "StandardLV.cginc"          // surface code + door vertex motion (DoorAnim.cginc)
        ENDCG
    }
    FallBack "Standard"
}
