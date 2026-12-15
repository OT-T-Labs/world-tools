// OTT City Streets - "OTT Labs/Standard LV" with a cut-out, for what stands in the light volumes with holes in its
// texture: chain-link fence, a stove's grate, a crate's sides, a lamp's guard.
// User, 2026-12-03: "be sure to check that we baked vrc light volumes and all used shaders in the world have support
// for it".
// Cyrus Appartment has the opaque shader and a transparent one (Standard LV Transparent) and leaves its few cut-out
// materials on Unity's Standard, which reads no light volume. Here the fences alone are some 500 renderers. This file
// holds the pragmas only: the surface code and the lighting are the Appartment's (../City/StandardLV.cginc, copied by
// Docs/Scene/port_wet.py), so a cut-out prop and an opaque one beside it take the same light. Same properties as
// Standard, so a material keeps its values. The albedo's alpha is the cut-out, so it cannot also be the smoothness.
Shader "OTT Labs/Standard LV Cutout"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Albedo (A = cut-out)", 2D) = "white" {}
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
        _Glossiness ("Smoothness", Range(0, 1)) = 0.5
        _GlossMapScale ("Smoothness Scale", Range(0, 1)) = 1.0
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
        _DecalPull ("Decal pull (a layer's metres nearer the eye, a metre of distance squared; 0 = off)", Float) = 0
        // round 64 (the user of the street lamps' heads: "they need backface culling off"): a model of open sheets
        // (a lamp's shade and guard) is drawn from both sides. 2 = back faces culled, 0 = none (PropLibrary sets it)
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" "IgnoreProjector" = "True" }
        LOD 300
        Cull [_Cull]

        CGPROGRAM
        #pragma surface surf StandardLV fullforwardshadows addshadow alphatest:_Cutoff vertex:CutoutVert exclude_path:deferred exclude_path:prepass
        #pragma target 4.0
        #pragma shader_feature _NORMALMAP
        #pragma shader_feature _METALLICGLOSSMAP
        #pragma shader_feature _EMISSION
        #include "StandardLV.cginc"

        // A picture that lies on a surface (a poster on a wall: Docs/Blender/props/meshkit.py, Part.lies) is drawn
        // nearer to the eye than it lies, along the ray of sight: where it stands on the screen does not change,
        // only its depth. By its layer (the second uv's y: 1 on the surface, 2 pasted over a 1 ...) times
        // _DecalPull times the distance squared, which is how a depth buffer's step grows: so a sheet a third of
        // a millimetre off its wall flickers against the wall and its neighbours at no distance. Round 47, the user:
        // "near the surface or on it without any clipping or z fighting". 0 (every other material): nothing moves.
        float _DecalPull;

        void CutoutVert(inout appdata_full v)
        {
            DoorVert(v);
            float layer = v.texcoord1.y;
            if (_DecalPull > 0.0 && layer > 0.5)
            {
                float3 world = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz;
                float3 toEye = _WorldSpaceCameraPos - world;
                world += toEye * min(0.5, _DecalPull * layer * length(toEye));
                v.vertex.xyz = mul(unity_WorldToObject, float4(world, 1.0)).xyz;
            }
        }
        ENDCG
    }
    FallBack "Legacy Shaders/Transparent/Cutout/Diffuse"
}
