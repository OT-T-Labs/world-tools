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

Shader "OTT Labs/Standard LV Transparent"
{
    // "OTT Labs/Standard LV" in Standard's Transparent mode (premultiplied: only the diffuse fades with alpha, the
    // reflection stays), for glass on moving parts such as a fridge door's window: it carries the door vertex motion
    // that Bakery/Standard cannot. No shadow caster (like a glass pane, it neither casts nor writes depth).
    // _DIFFUSE_NOT_PREMULTIPLIED: the diffuse is added whole at any alpha and the alpha goes out as the material's,
    // with the same blend (One, OneMinusSrcAlpha): the glass reads milkier, and alpha 0 still shows the diffuse.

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
        _VertexAO ("Vertex AO (vertex colour alpha)", Range(0, 1)) = 1.0
        _OcclusionMap ("Occlusion", 2D) = "white" {}
        [HDR] _EmissionColor ("Emission Color", Color) = (0, 0, 0)
        _EmissionMap ("Emission", 2D) = "white" {}
        [Toggle] _LightVolumes ("Use VRC Light Volumes", Float) = 1
        _LightVolumesBias ("Light Volumes bias (m along the normal)", Float) = 0
        [Toggle(_DIFFUSE_NOT_PREMULTIPLIED)] _DiffuseNotPremultiplied ("Diffuse not premultiplied (added whole at any alpha)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "IgnoreProjector" = "True" }
        LOD 300
        ZWrite Off

        CGPROGRAM
        #pragma surface surf StandardLVTransparent fullforwardshadows alpha:premul vertex:DoorVert exclude_path:deferred exclude_path:prepass
        #pragma target 4.0
        #pragma shader_feature _NORMALMAP
        #pragma shader_feature _METALLICGLOSSMAP
        #pragma shader_feature _EMISSION
        #pragma shader_feature _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
        // premultiplied: "alpha:premul" fades the diffuse only where _ALPHAPREMULTIPLY_ON is defined ahead of Unity's
        // PBS code (PreMultiplyAlpha, UnityStandardUtils.cginc). The surface compiler includes that file ahead of this
        // code and defines the keyword for its own Standard lighting only, not for a lighting function of another name:
        // without it the glass adds its whole diffuse whatever its alpha (alpha 0 looks as alpha 0.16, milky; red at
        // 0.5 is solid red). A keyword a pragma declares is defined ahead of every include, and one keyword alone in a
        // multi_compile is always on (one variant, nothing for a material to switch)
        #pragma multi_compile_local _ALPHAPREMULTIPLY_ON
        #pragma shader_feature_local _DIFFUSE_NOT_PREMULTIPLIED
        #include "StandardLV.cginc"

        // the lighting of OTT Labs/Standard LV; with _DIFFUSE_NOT_PREMULTIPLIED it is LightingStandard as it runs without
        // _ALPHAPREMULTIPLY_ON: the diffuse not faded by alpha, the alpha passed on as it is
        inline half4 LightingStandardLVTransparent(SurfaceOutputStandardLV s, float3 viewDir, UnityGI gi)
        {
        #if defined(_DIFFUSE_NOT_PREMULTIPLIED)
            s.Normal = normalize(s.Normal);
            half oneMinusReflectivity;
            half3 specColor;
            s.Albedo = DiffuseAndSpecularFromMetallic(s.Albedo, s.Metallic, specColor, oneMinusReflectivity);
            half4 c = UNITY_BRDF_PBS(s.Albedo, specColor, oneMinusReflectivity, s.Smoothness, s.Normal, viewDir, gi.light, gi.indirect);
            c.a = s.Alpha;
            return c;
        #else
            return LightingStandardLV(s, viewDir, gi);
        #endif
        }

        inline void LightingStandardLVTransparent_GI(SurfaceOutputStandardLV s, UnityGIInput data, inout UnityGI gi)
        {
            LightingStandardLV_GI(s, data, gi);
        }
        ENDCG
    }
    FallBack Off
}
