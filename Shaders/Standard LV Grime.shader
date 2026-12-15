// OTT City Streets - "OTT Labs/Standard LV" with dirt that does not repeat with the surface: grime and oil laid in
// the world's space (round 147, the user: "Create or update the shader to support oil / grime"). The surface and the
// light are the Appartment's (../City/StandardLV.cginc, copied by Docs/Scene/port_wet.py and not edited: this file
// calls its surf and then lays the dirt over what it returns), so a wall on this shader takes its baked light and
// the light volumes as before.
// A piece of the atlas holds grain and joints only (Docs/Reference/WorldMaterialRules.md): what one would know
// again must not come round with the piece. So the dirt reads the atlas' grey maps (Textures/Atlas/Street Grey.png:
// R grime patches, G run-off streaks, B pores, A a crack net) by where the face lies in the world, twice at two
// sizes that share no measure, and by how high over the floor:
//   grime   a film that is thickest at the floor (boots, mops, splashes) and lies in patches higher up; it takes the
//           colour toward _GrimeColor and the gloss away
//   runs    what ran down the wall: streaks drawn out along the height, under the patches
//   oil     below _OilHeight, in patches: dark, and glossy where the wall was dull (hands, parts leant on the wall,
//           what a sump throws)
// On a floor or a ceiling the same maps are read from above. _GrimeDebug shows the three as red, green and blue.
// Rows of Docs/Textures/atlas.json with "shader": "dry_grime" get this shader from CitySurfaces.Build; the knobs are
// a row's "floats".
Shader "OTT Labs/Standard LV Grime"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Glossiness ("Smoothness", Range(0, 1)) = 0.5
        _GlossMapScale ("Smoothness Scale", Range(0, 1)) = 1.0
        [Gamma] _Metallic ("Metallic", Range(0, 1)) = 0.0
        _MetallicGlossMap ("Metallic (A = smoothness)", 2D) = "white" {}
        _BumpScale ("Normal Scale", Float) = 1.0
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _OcclusionStrength ("Occlusion Strength", Range(0, 1)) = 1.0
        _VertexAO ("Vertex AO (vertex colour alpha)", Range(0, 1)) = 1.0
        // a surface's textures from the atlas arrays (AtlasSlice.cginc, CitySurfaces.cs; StandardLV.cginc reads them)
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
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        [Header(Grime and oil in world space)]
        [NoScaleOffset] _GrimeTex ("Grey maps (R patches, G streaks, B pores)", 2D) = "black" {}
        _GrimeColor ("Grime colour (what the surface turns to)", Color) = (0.035, 0.03, 0.024, 1)
        _GrimeStrength ("Grime strength", Range(0, 1)) = 0.6
        _GrimeScale ("Grime: metres a repeat of the grey map", Float) = 7.3
        _GrimeFloor ("Floor height (m, world y)", Float) = 0
        _GrimeFoot ("Foot: how high the floor's dirt reaches (m)", Float) = 0.5
        _GrimeFootStrength ("Foot strength", Range(0, 1)) = 0.7
        _GrimeGloss ("Grime's own smoothness", Range(0, 1)) = 0.12
        _RunStrength ("Runs strength", Range(0, 1)) = 0.35
        _OilColor ("Oil colour", Color) = (0.012, 0.01, 0.008, 1)
        _OilStrength ("Oil strength", Range(0, 1)) = 0.6
        _OilHeight ("Oil: how high it reaches (m over the floor)", Float) = 1.3
        _OilGloss ("Oil's own smoothness", Range(0, 1)) = 0.72
        [Toggle] _GrimeDebug ("Show grime red, runs green, oil blue", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 300
        Cull [_Cull]

        CGPROGRAM
        #pragma surface surf StandardLV fullforwardshadows addshadow vertex:GrimeVert exclude_path:deferred exclude_path:prepass
        #pragma target 4.0
        #pragma shader_feature _NORMALMAP
        #pragma shader_feature _METALLICGLOSSMAP
        #pragma shader_feature _EMISSION
        #pragma shader_feature_local _ATLAS_SLICE
        // the Appartment's Input and surf under other names: a surface shader's inputs must be a struct called Input,
        // and this one needs two members more
        #define Input BaseInput
        #define surf BaseSurf
        #include "StandardLV.cginc"
        #undef Input
        #undef surf

        sampler2D _GrimeTex;
        fixed4 _GrimeColor, _OilColor;
        float _GrimeStrength, _GrimeScale, _GrimeFloor, _GrimeFoot, _GrimeFootStrength, _GrimeGloss, _RunStrength;
        float _OilStrength, _OilHeight, _OilGloss, _GrimeDebug;

        struct Input
        {
            float2 uv_MainTex;
            float4 color : COLOR;
            float3 wPos;
            float3 wNormal;
        };

        void GrimeVert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.wNormal = UnityObjectToWorldNormal(v.normal);
            o.wPos = mul(unity_ObjectToWorld, v.vertex).xyz;
        }

        void surf(Input IN, inout SurfaceOutputStandardLV o)
        {
            BaseInput base;
            base.uv_MainTex = IN.uv_MainTex;
            base.color = IN.color;
            BaseSurf(base, o);

            // where the face lies: along a wall and up it, or from above on a floor
            float3 n = abs(normalize(IN.wNormal));
            float up = step(0.7, n.y);
            float along = n.x > n.z ? IN.wPos.z : IN.wPos.x;
            float2 p = lerp(float2(along, IN.wPos.y), IN.wPos.xz, up);
            float h = lerp(IN.wPos.y - _GrimeFloor, 0.0, up);

            // two readings at sizes without a common measure, the second turned: no place looks like another
            float2 q = float2(p.x * 0.8 + p.y * 0.6, p.y * 0.8 - p.x * 0.6);
            fixed4 a = tex2D(_GrimeTex, p / _GrimeScale);
            fixed4 b = tex2D(_GrimeTex, q / (_GrimeScale * 0.4271) + 0.37);
            float patches = saturate(a.r * 1.3 - 0.25) * (0.45 + 0.75 * b.r);
            float pores = lerp(0.75, 1.15, b.b);

            // the floor's dirt: thick at the foot, its upper edge ragged
            float foot = (1.0 - smoothstep(0.0, _GrimeFoot * (0.5 + a.r + 0.6 * b.g), h)) * _GrimeFootStrength * (1.0 - up);
            float grime = saturate((patches * 0.8 + foot) * pores) * _GrimeStrength;

            // runs: the streak map drawn out along the height, where the patches are
            float runs = tex2D(_GrimeTex, float2(p.x / (_GrimeScale * 0.31), p.y / (_GrimeScale * 2.3))).g;
            runs = saturate(runs * 1.6 - 0.55) * saturate(a.r * 1.5) * _RunStrength * (1.0 - up);

            // oil: low on a wall (anywhere on a floor), in patches of the second reading
            float low = lerp(1.0 - smoothstep(_OilHeight * 0.45, _OilHeight * (0.8 + 0.5 * a.g), h), 1.0, up);
            // (on a floor the first reading's patches, not its streaks: with the streaks a spill came out hatched)
            float oil = smoothstep(0.52, 0.74, b.r * 0.6 + lerp(a.g, a.r, up) * 0.4 + 0.12 * b.b) * low * _OilStrength;

            float dirt = saturate(grime + runs);
            o.Albedo = lerp(o.Albedo, _GrimeColor.rgb, dirt);
            o.Smoothness = lerp(o.Smoothness, _GrimeGloss, dirt);
            o.Albedo = lerp(o.Albedo, _OilColor.rgb, oil);
            o.Smoothness = lerp(o.Smoothness, _OilGloss, oil);
            o.Occlusion *= 1.0 - 0.25 * dirt;
            if (_GrimeDebug > 0.5)
            {
                o.Albedo = 0;
                o.Emission = float3(grime, runs, oil);
            }
        }
        ENDCG
    }
    FallBack "Diffuse"
}
