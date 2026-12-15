// OTT City Streets - "OTT Labs/Standard LV Cutout" for cloth that moves in the wind: the baths' flag hanging from its
// pole (round 104, the user: "please add an animated vertex shader to BathsFlag"). The surface and the light are the
// cut-out's (../City/StandardLV.cginc, the Appartment's, copied by Docs/Scene/port_wet.py), so the cloth takes the same
// light as the stickers' sheet it is printed on; the vertex moves as ClothWave.cginc says. The cut-out's properties, so
// a material keeps its values (PropLibrary: mode "cloth"). No batching: the motion is reckoned in the model's own
// space, which a batch gives up.
Shader "OTT Labs/Standard LV Cloth"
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
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        _ClothHoist ("Hoist: a point of its line (the model's space)", Vector) = (0, 0, 0, 0)
        _ClothAlong ("Hoist: its line's direction (the model's space)", Vector) = (0, 0, 1, 0)
        _ClothHang ("Hang: the fly end under the hoist (m)", Float) = 1
        _ClothMotion ("Push, swing (rad), ripple (m) in a gusty wind", Vector) = (0.12, 0.14, 0.02, 0)
        _ClothRate ("Swing, ripple (rad a second), ripple length (m)", Vector) = (3.9, 5.6, 0.55, 0)
        _WindDir ("Wind Direction (world xz)", Vector) = (0.35, 0, 0.15, 0)
        _TimeOverride ("Clock For A Picture (0 = the engine's)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" "IgnoreProjector" = "True" "DisableBatching" = "True" }
        LOD 300
        Cull [_Cull]

        CGPROGRAM
        #pragma surface surf StandardLV fullforwardshadows addshadow alphatest:_Cutoff vertex:ClothVert exclude_path:deferred exclude_path:prepass
        #pragma target 4.0
        #pragma shader_feature _NORMALMAP
        #pragma shader_feature _METALLICGLOSSMAP
        #pragma shader_feature _EMISSION
        #include "StandardLV.cginc"
        #include "ClothWave.cginc"

        void ClothVert(inout appdata_full v)
        {
            ClothWave(v.vertex, v.normal);
        }
        ENDCG
    }
    FallBack "Legacy Shaders/Transparent/Cutout/Diffuse"
}
