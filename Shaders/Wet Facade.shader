// COPY of Wet Facade.shader of Cyrus Appartment, made by Docs/Scene/port_wet.py, with this world's edits of the wet layer
// (SHADER_EDITS in that tool: what the rain reaches). Do not edit here.
// OTT Labs/Wet Facade - Bakery/Standard (metallic, MonoSH + non-linear SH, always normal map / metallic-gloss map /
// emission) with a wet layer for the exterior shell: water film, rivulets, moss, puddles with rain ripples and
// lightmap specular on the water. Surface logic in WetFacade.cginc, mask baked by WetFacadeBaker.
// Built 2026-09-27 for Builindg Outside.mat (user: "concrete outside more wet, moss where the vines connect,
// puddling on the balcony floor"). Wear and tear on the dry concrete since 2026-10-02 (FacadeWear.cginc, mask baked by
// WearMaskBaker). Docs/Wet/README.md.
Shader "OTT Labs/Wet Facade"
{
    Properties
    {
        _Color("Color", Color) = (1,1,1,1)
        _MainTex("Albedo", 2D) = "white" {}
        _Glossiness("Smoothness", Range(0.0, 1.0)) = 0.5
        _GlossMapScale("Smoothness Scale", Range(0.0, 1.0)) = 1.0
        [Gamma] _Metallic("Metallic", Range(0.0, 1.0)) = 0.0
        _MetallicGlossMap("Metallic (A = smoothness)", 2D) = "white" {}
        _BumpScale("Normal Scale", Float) = 1.0
        [Normal] _BumpMap("Normal Map", 2D) = "bump" {}
        _OcclusionStrength("Occlusion Strength", Range(0.0, 1.0)) = 1.0
        _OcclusionMap("Occlusion", 2D) = "white" {}
        [HDR] _EmissionColor("Emission Color", Color) = (0,0,0)
        _EmissionMap("Emission", 2D) = "white" {}

        [Header(Wet Layer)]
        [NoScaleOffset] _WetMask("Wet Mask (R moss, G rain exposure, B puddle depth, A corner)", 2D) = "black" {}
        _WetNoise("Detail Noise (R clumps, G patches, B streaks, A grain)", 2D) = "gray" {}
        _Wetness("Wetness", Range(0, 1)) = 1
        _WetDarken("Wet Albedo", Range(0, 1)) = 0.45
        _WetGloss("Wet Smoothness", Range(0, 1)) = 0.86
        _WallWetMin("Sheltered Wall Wetness", Range(0, 1)) = 0.6
        _FloorWetMin("Sheltered Floor Wetness", Range(0, 1)) = 0.1
        _WetFlow("Film Flow Speed", Range(0, 3)) = 1

        [Header(Running drops (RainRunners.cginc))]
        _RivDensity("Density (share of the drops that run)", Range(0, 1)) = 0.35
        _RivWidth("Column Width (m)", Range(0.01, 0.3)) = 0.05
        _RivDrop("Drop Radius (m)", Range(0.0005, 0.01)) = 0.0022
        _RivSpeed("Slide Speed (m per s)", Range(0, 0.5)) = 0.08
        _RivStrength("Normal Strength", Range(0, 2)) = 0.6
        _RivGloss("Smoothness", Range(0, 1)) = 0.96
        _RivStick("Stick-Slip (0 creep like glass, 1 hops)", Range(0, 1)) = 0.75
        _RivDry("Trail Stays Wet (share of the period)", Range(0.05, 1)) = 0.45
        _RivPorous("Porous (1 soaked band, 0 beaded trail)", Range(0, 1)) = 1

        [Header(Moss)]
        _MossColor("Moss Colour", Color) = (0.075, 0.10, 0.035, 1)
        _MossTip("Moss Tip Colour", Color) = (0.13, 0.15, 0.05, 1)
        _MossAmount("Amount", Range(0, 2)) = 0.7
        _MossContrast("Edge Softness", Range(0.02, 0.5)) = 0.25
        _MossScale("Patch Size (m)", Range(0.1, 4)) = 0.9
        _MossGloss("Smoothness (wet)", Range(0, 1)) = 0.42
        _MossBump("Bump Height (m, procedural cushions)", Range(0, 0.02)) = 0.002
        [Toggle] _MossScan("Moss Scan (off = procedural cushions)", Float) = 1
        [NoScaleOffset] _MossTex("Moss Scan Colour (Docs/Wet/prep_moss.py)", 2D) = "gray" {}
        [NoScaleOffset][Normal] _MossNormal("Moss Scan Normal", 2D) = "bump" {}
        [NoScaleOffset] _MossMask("Moss Scan Mask (R height, G AO, B smoothness)", 2D) = "gray" {}
        _MossTile("Scan Tile (m)", Range(0.1, 2)) = 0.42
        _MossCover("Max Cover", Range(0.3, 1)) = 0.92
        _MossNormalScale("Scan Normal Strength", Range(0, 2)) = 1

        [Header(Puddles)]
        _PuddleLevel("Water Level", Range(0, 1)) = 0.5
        _PuddleEdge("Edge Softness", Range(0.005, 0.2)) = 0.03
        _PuddleDark("Water Albedo", Range(0, 1)) = 0.35
        _PuddleGloss("Water Smoothness", Range(0, 1)) = 0.97
        // rain rings follow Rain Splash Rings.mat: keep these four equal to its _Cell/_Rate/_Life/_RingSize
        _RingCell("Ring Cell (m, = Splash Rings)", Range(0.05, 1.0)) = 0.28
        _RingRate("Impact Rate (= Splash Rings)", Range(0.2, 3.0)) = 1.0
        _RingLife("Ring Life (s, = Splash Rings)", Range(0.1, 1.5)) = 0.5
        _RingSize("Ring Radius (cells, = Splash Rings)", Range(0.1, 0.6)) = 0.42
        _RippleStrength("Ripple Strength", Range(0, 1)) = 0.35
        _FilmRipple("Rings outside Puddles", Range(0, 1)) = 0.35
        // OTT City Streets: where a fall of water lands (x, z, radius in metres, strength; radius 0 = off)
        _Splash0("Splash 0", Vector) = (0, 0, 0, 0)
        _Splash1("Splash 1", Vector) = (0, 0, 0, 0)
        _Splash2("Splash 2", Vector) = (0, 0, 0, 0)
        _Splash3("Splash 3", Vector) = (0, 0, 0, 0)
        _Splash4("Splash 4", Vector) = (0, 0, 0, 0)
        _Splash5("Splash 5", Vector) = (0, 0, 0, 0)
        _Splash6("Splash 6", Vector) = (0, 0, 0, 0)
        _Splash7("Splash 7", Vector) = (0, 0, 0, 0)
        _Splash8("Splash 8", Vector) = (0, 0, 0, 0)
        // OTT City Streets: the stencil bit whose marked pixels this material leaves out (0 = none), and how it is compared
        [IntRange] _HoleBit("Hole: stencil bit", Range(0, 255)) = 0
        [Enum(UnityEngine.Rendering.CompareFunction)] _HoleComp("Hole: compare (Always = draw everywhere)", Float) = 8

        [Header(Wear and Tear (FacadeWear.cginc))]
        [NoScaleOffset] _WearMask("Wear Mask (R drip, G convex edge, B rust, A sill ends)", 2D) = "black" {}
        _WearAmount("Amount (all)", Range(0, 2)) = 1
        _StreakAmount("Drip Streaks", Range(0, 1.5)) = 0.8
        _StreakLength("Streak Length (m)", Range(0.3, 4)) = 2.6
        _LimeShare("Lime Runs (share)", Range(0, 0.5)) = 0.15
        _SootAmount("Soot on Sheltered Walls", Range(0, 1)) = 0.5
        _GrimeAmount("Base Grime + Floor Sediment", Range(0, 1.5)) = 0.8
        _ChipAmount("Chipped Edges", Range(0, 1.5)) = 1
        _ChipWidth("Chip Depth (m)", Range(0.005, 0.08)) = 0.03
        _ChipSoft("Edge Wear Softness", Range(0, 1)) = 0.7
        [NoScaleOffset] _CrackMask("Crack Mask (R signed distance, G width, B lime, A damp)", 2D) = "black" {}
        _CrackAmount("Cracks", Range(0, 1.5)) = 1
        [Enum(Off,0,Damp Stains,1,Mould Colonies,2,Lichen,3,Mixed,4)] _SpotStyle("Spots", Float) = 2
        _SpotAmount("Spot Amount", Range(0, 2)) = 1
        [Toggle] _JointsOn("Painted Joints (1 m slabs, 1.5 m panels: design_textures.py)", Float) = 1
        _RustAmount("Rust Runs", Range(0, 1.5)) = 0.8
        _RustTint("Rust Tint (albedo multiplier, raw: no gamma)", Vector) = (2.2, 0.95, 0.45, 0)
        _MottleAmount("Mottling", Range(0, 0.5)) = 0.15
        _TideAmount("Puddle Tide Marks", Range(0, 1)) = 0.6
        _TideRise("Tide Line above the Water", Range(0, 0.3)) = 0.12
        [Enum(Off,0,Mask RGB,1,Streak Chip Crack,2,Rust Soot Grime,3,Dull Albedo,4,Joint Grid,5,Damp Lichen Mould,6)] _WearDebug("Wear Debug View", Float) = 0
        // 2026-11-18 (the wet shader's cost round): what the facade never runs is compiled in only on request, and the
        // wear comes from a bake (WearBake.cs; FacadeWear.cginc WearBaked) - switch the bake off to tune the wear live
        [Toggle(_WEAR_GROWTH)] _WearGrowth("Mould / Lichen compiled in (Spots 2 - 4)", Float) = 0
        [Toggle(_WEAR_BAKED)] _WearBakedOn("Wear from the Bake (WearBake.Bake)", Float) = 0
        [NoScaleOffset] _WearBaked("Baked Wear (RGB albedo factor / 4, A dull)", 2D) = "grey" {}
        [NoScaleOffset] _WearBaked2("Baked Wear 2 (R worn edge, G moss noise, B moss patch)", 2D) = "black" {}

        [Header(Lighting and Debug)]
        _LmSpecWet("Lightmap Specular on Water", Range(0, 2)) = 0.35
        _AlbedoGain("Albedo Gain (exterior sky compensation, SkyCompensation.cs)", Range(0.25, 8)) = 1
        _WetTimeOverride("Time Override (screenshots, 0 = live)", Float) = 0
        [Enum(Off,0,Mask RGB,1,Moss Film Puddle,2,Corner,3)] _WetDebug("Debug View", Float) = 0
        [Toggle(_WET_DEBUG)] _WetDebugOn("Debug Views compiled in (this and the wear's)", Float) = 0

        [Header(Tile pieces and the mask uv set)]
        // 2026-10-12, ShellTiles.Facade: the masks above and the macro map below are read through uv1 (the lightmap uv,
        // unique) when this is 1 and through uv0 when it is 0 (the old one-atlas set); the albedo / normal / metallic /
        // emission maps always tile on uv0
        [Enum(uv0,0,uv1 lightmap,1)] _UVSec("Mask UV Set", Float) = 0
        [HideInInspector] _DetailAlbedoMap("(its tiling feeds the mask uv - keep 1,1,0,0)", 2D) = "grey" {}
        [NoScaleOffset] _MacroMap("Macro (R albedo x2, G smoothness offset x2 around 0.5, B puddle stains; mask uv)", 2D) = "grey" {}

        [Header(One material for the facade pieces)]
        // 2026-10-12, FacadePieces (optimization round): the wall / concrete / edge submeshes are merged into one and each
        // piece's uv0 is moved by 256 x its index in u; FacadePieces.Apply writes the maps and tiling below from F Wall /
        // F Concrete / F Edge (keep _MainTex tiling 1,1,0,0 on such a material)
        [Toggle(_FACADE_PIECES)] _FacadePieces("Facade Pieces (one material for wall / concrete / edge)", Float) = 0
        [NoScaleOffset] _Piece0Tex("Piece 0 Albedo (wall)", 2D) = "white" {}
        [NoScaleOffset] _Piece0Bump("Piece 0 Normal", 2D) = "bump" {}
        [NoScaleOffset] _Piece0MS("Piece 0 Metallic (A smoothness)", 2D) = "white" {}
        _Piece0ST("Piece 0 Tiling (xy) Offset (zw)", Vector) = (1, 1, 0, 0)
        [NoScaleOffset] _Piece1Tex("Piece 1 Albedo (concrete)", 2D) = "white" {}
        [NoScaleOffset] _Piece1Bump("Piece 1 Normal", 2D) = "bump" {}
        [NoScaleOffset] _Piece1MS("Piece 1 Metallic (A smoothness)", 2D) = "white" {}
        _Piece1ST("Piece 1 Tiling (xy) Offset (zw)", Vector) = (1, 1, 0, 0)
        [NoScaleOffset] _Piece2Tex("Piece 2 Albedo (edge)", 2D) = "white" {}
        [NoScaleOffset] _Piece2Bump("Piece 2 Normal", 2D) = "bump" {}
        [NoScaleOffset] _Piece2MS("Piece 2 Metallic (A smoothness)", 2D) = "white" {}
        [NoScaleOffset] _Piece2Emi("Piece 2 Emission", 2D) = "black" {}
        [HDR] _Piece2EmiColor("Piece 2 Emission Color", Color) = (0, 0, 0, 1)
        _Piece2ST("Piece 2 Tiling (xy) Offset (zw)", Vector) = (1, 1, 0, 0)
        // OTT City Streets: a surface's textures from the atlas arrays (AtlasSlice.cginc, CitySurfaces.cs)
        [Toggle(_ATLAS_SLICE)] _AtlasSliceOn("Atlas slices", Float) = 0
        [NoScaleOffset] _SliceAlb("Atlas albedo array", 2DArray) = "" {}
        [NoScaleOffset] _SliceMS("Atlas metal-gloss array", 2DArray) = "" {}
        [NoScaleOffset] _SliceNrm("Atlas normal array", 2DArray) = "" {}
        _AtlasSlice("Atlas slices (albedo, metal-gloss, normal; -1 none)", Vector) = (0, -1, -1, 0)

        // Bakery flags the Bakery tools read off the material (the modes themselves are compiled in)
        [HideInInspector] _BAKERY_MONOSH("MonoSH", Float) = 1
        [HideInInspector] _BAKERY_SHNONLINEAR("Non-linear SH", Float) = 1
    }

    CGINCLUDE
        // the facade's large non-repeating fields (grime, band bottoms, roof puddle stains: facade_macro.py) over the tiles
        #define CYRUS_FACADE_MACRO(diff, smooth, muv) { float4 _mac = tex2D(_MacroMap, muv); diff *= _mac.r * 2.0; smooth = saturate(smooth + (_mac.g - 0.5) * 2.0); }
        #define UNITY_SETUP_BRDF_INPUT MetallicSetup
        #define _NORMALMAP 1
        #define _METALLICGLOSSMAP 1
        #define _EMISSION 1
        #define BAKERY_MONOSH 1
        #define BAKERY_SHNONLINEAR 1
        float _AlbedoGain;
    ENDCG

    SubShader
    {
        Tags { "RenderType"="Opaque" "PerformanceChecks"="False" }
        LOD 300
        Stencil { Ref [_HoleBit] ReadMask [_HoleBit] Comp [_HoleComp] }      // OTT City Streets

        // The depth pre-pass (2026-11-18). The exterior's box holds the camera, so Unity's front-to-back sort put it
        // before the interior shell: from the lounge it was shaded on 32.5 % of the screen and 14 - 18 % stayed visible.
        // Unity draws a shader's first pass at the object's place in the sort and its later passes after every
        // first pass of the queue - so the depth goes down early (the towers behind the exterior are still rejected) and
        // the 4000 instructions run late, on what the interior has not covered: -0.56 ms at lounge_east on the GTX 1070 Ti.
        // The queue alone does not do it: at 2001 the towers were shaded behind the exterior first (+0.23 ms on the roof).
        // ZPRIME-BEGIN
        Pass
        {
            Name "ZPRIME"
            ColorMask 0
            ZWrite On

            CGPROGRAM
            #pragma target 3.5
            #pragma multi_compile_instancing
            #pragma vertex vertZ
            #pragma fragment fragZ
            #include "UnityCG.cginc"
            struct vz_in { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct vz_out { float4 pos : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            vz_out vertZ(vz_in v)
            {
                vz_out o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }
            fixed4 fragZ(vz_out i) : SV_Target { return 0; }
            ENDCG
        }
        // ZPRIME-END

        Pass
        {
            Name "FORWARD"
            Tags { "LightMode" = "ForwardBase" }

            CGPROGRAM
            #pragma target 3.5
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma vertex bakeryVertForwardBase
            #pragma fragment wetFragForwardBase
            #pragma shader_feature_local _ATLAS_SLICE
            #pragma shader_feature_local _FACADE_PIECES
            #pragma shader_feature_local _WEAR_BAKED
            #pragma shader_feature_local _WEAR_GROWTH
            #pragma shader_feature_local _MOSSSCAN_ON
            #pragma shader_feature_local _WET_DEBUG

            #include "UnityStandardCoreForward.cginc"
            #include "Assets/Bakery/shader/Bakery.cginc"
            #include "WetFacade.cginc"
            #include "Packages/red.sim.lightvolumes/Shaders/LightVolumes.cginc"      // OTT City Streets

            #include "AtlasSlice.cginc"      // OTT City Streets
            half4 wetFragForwardBase(BakeryVertexOutputForwardBase i) : SV_Target
            {
            #if defined(_FACADE_PIECES)
                float piece; float2 puv;
                FragmentCommonData s = FacadePieceSetup(i.tex, i.eyeVec.xyz, i.tangentToWorldAndPackedData, IN_WORLDPOS(i), piece, puv);
            #elif defined(_ATLAS_SLICE)
                FragmentCommonData s = AtlasSliceSetup(i.tex, i.eyeVec.xyz, i.tangentToWorldAndPackedData, IN_WORLDPOS(i));   // OTT City Streets
            #else
                FRAGMENT_SETUP(s)
            #endif
                UNITY_SETUP_INSTANCE_ID(i);
                float3 gN = normalize(i.tangentToWorldAndPackedData[2].xyz);
                CYRUS_FACADE_MACRO(s.diffColor, s.smoothness, i.tex.zw)
                float2 bakedMoss = 0;
            #if defined(_WEAR_BAKED)
                WearResult wr = WearBaked(s.posWorld, gN, i.tex.zw, WearPixelMetres(s.posWorld), bakedMoss);
            #else
                WearResult wr = Wear(s.posWorld, gN, i.tex.zw, WearPixelMetres(s.posWorld));
            #endif
                s.diffColor *= wr.albedoMul;
                s.smoothness = saturate(s.smoothness * wr.smoothMul + wr.smoothAdd);
            #if defined(WETV_NOWET)                                     // (WETV_*: cost variants, PerfLayerProbeSetup "wetv")
                WetResult w = (WetResult)0;
            #else
                WetResult w = ApplyWet(s, i.tex.zw, gN, wr.dull, bakedMoss);
            #endif
                s.diffColor *= _AlbedoGain;
                s.specColor *= 1.0 - 0.5 * wr.dull;

                UnityLight mainLight = MainLight();
                UNITY_LIGHT_ATTENUATION(atten, i, s.posWorld);
            #if defined(_FACADE_PIECES)
                half occlusion = 1;                                     // no occlusion map (white) at strength 1
            #else
                half occlusion = Occlusion(i.tex.xy);
            #endif
                UnityGI gi = FragmentGI(s, occlusion, i.ambientOrLightmapUV, atten, mainLight);

            #if !defined(LIGHTMAP_ON)
                // OTT City Streets: no lightmap (a prop's face on a wall's material): the light volumes' light
                if (LightVolumesEnabled() > 0.5)
                {
                    float3 lvL0, lvL1r, lvL1g, lvL1b;
                    LightVolumeSH(s.posWorld, lvL0, lvL1r, lvL1g, lvL1b);
                    gi.indirect.diffuse = max(LightVolumeEvaluate(s.normalWorld, lvL0, lvL1r, lvL1g, lvL1b), 0.0) * occlusion;
                }
            #endif
            #if defined(LIGHTMAP_ON) && defined(DIRLIGHTMAP_COMBINED)
                float3 prevSpec = gi.indirect.specular;
                BakeryMonoSH(gi.indirect.diffuse, gi.indirect.specular, i.ambientOrLightmapUV.xy, s.normalWorld, s.eyeVec, s.smoothness);
                gi.indirect.specular += prevSpec;
              #if !defined(WETV_NOLMSPEC)
                gi.indirect.specular += WetLightmapSpecular(i.ambientOrLightmapUV.xy, s.normalWorld, s.eyeVec, s.smoothness) * (_LmSpecWet * _AlbedoGain * w.wet);
              #endif
            #endif
                // wear: dirt occludes the reflection. A wet wall at dusk is mostly mirrored city glow, so stains that only
                // darkened the albedo barely showed (1-3 / 255); the dirty film mirrors less (FacadeWear.cginc)
                gi.indirect.specular *= 1.0 - 0.65 * wr.dull;

                half4 c = UNITY_BRDF_PBS(s.diffColor, s.specColor, s.oneMinusReflectivity, s.smoothness, s.normalWorld, -s.eyeVec, gi.light, gi.indirect);
                c.rgb += UNITY_BRDF_GI(s.diffColor, s.specColor, s.oneMinusReflectivity, s.smoothness, s.normalWorld, -s.eyeVec, occlusion, gi);
            #if defined(_FACADE_PIECES)
                c.rgb += FacadePieceEmission(piece, puv);
            #else
                c.rgb += Emission(i.tex.xy);
            #endif
            #if defined(_WET_DEBUG)
                if (_WetDebug > 0.5) c.rgb = w.debug;
                if (_WearDebug > 0.5) c.rgb = wr.debug;
            #endif

                UNITY_APPLY_FOG(i.fogCoord, c.rgb);
                return OutputForward(c, s.alpha);
            }
            ENDCG
        }

        Pass
        {
            Name "FORWARD_DELTA"
            Tags { "LightMode" = "ForwardAdd" }
            Blend One One
            Fog { Color (0,0,0,0) }
            ZWrite Off
            ZTest LEqual

            CGPROGRAM
            #pragma target 3.5
            #pragma multi_compile_fwdadd_fullshadows
            #pragma multi_compile_fog
            #pragma vertex bakeryVertForwardAdd
            #pragma fragment wetFragForwardAdd
            #pragma shader_feature_local _ATLAS_SLICE
            #pragma shader_feature_local _FACADE_PIECES
            #pragma shader_feature_local _WEAR_BAKED
            #pragma shader_feature_local _WEAR_GROWTH
            #pragma shader_feature_local _MOSSSCAN_ON
            #pragma shader_feature_local _WET_DEBUG

            #include "UnityStandardCoreForward.cginc"
            #include "Assets/Bakery/shader/Bakery.cginc"
            #include "WetFacade.cginc"

            #include "AtlasSlice.cginc"      // OTT City Streets
            half4 wetFragForwardAdd(BakeryVertexOutputForwardAdd i) : SV_Target
            {
            #if defined(_FACADE_PIECES)
                float piece; float2 puv;
                FragmentCommonData s = FacadePieceSetup(i.tex, i.eyeVec.xyz, i.tangentToWorldAndLightDir, IN_WORLDPOS_FWDADD(i), piece, puv);
            #elif defined(_ATLAS_SLICE)
                FragmentCommonData s = AtlasSliceSetup(i.tex, i.eyeVec.xyz, i.tangentToWorldAndLightDir, IN_WORLDPOS_FWDADD(i));   // OTT City Streets
            #else
                FRAGMENT_SETUP_FWDADD(s)
            #endif
                float3 gN = normalize(i.tangentToWorldAndLightDir[2].xyz);
                CYRUS_FACADE_MACRO(s.diffColor, s.smoothness, i.tex.zw)
                float2 bakedMoss = 0;
            #if defined(_WEAR_BAKED)
                WearResult wr = WearBaked(s.posWorld, gN, i.tex.zw, WearPixelMetres(s.posWorld), bakedMoss);
            #else
                WearResult wr = Wear(s.posWorld, gN, i.tex.zw, WearPixelMetres(s.posWorld));
            #endif
                s.diffColor *= wr.albedoMul;
                s.smoothness = saturate(s.smoothness * wr.smoothMul + wr.smoothAdd);
                ApplyWet(s, i.tex.zw, gN, wr.dull, bakedMoss);
                s.diffColor *= _AlbedoGain;
                s.specColor *= 1.0 - 0.5 * wr.dull;
                UNITY_LIGHT_ATTENUATION(atten, i, s.posWorld)
                UnityLight light = AdditiveLight(IN_LIGHTDIR_FWDADD(i), atten);
                UnityIndirect noIndirect = ZeroIndirect();
                half4 c = UNITY_BRDF_PBS(s.diffColor, s.specColor, s.oneMinusReflectivity, s.smoothness, s.normalWorld, -s.eyeVec, light, noIndirect);
            #if defined(_WET_DEBUG)
                if (_WetDebug > 0.5 || _WearDebug > 0.5) c.rgb = 0;
            #endif
                UNITY_APPLY_FOG_COLOR(i.fogCoord, c.rgb, half4(0,0,0,0));
                return OutputForward(c, s.alpha);
            }
            ENDCG
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual

            CGPROGRAM
            #pragma target 3.0
            #pragma multi_compile_shadowcaster
            #pragma multi_compile_instancing
            #pragma vertex vertShadowCaster
            #pragma fragment fragShadowCaster
            #include "UnityStandardShadow.cginc"
            ENDCG
        }

        // albedo + emission for Bakery: the worn dry facade (Unity's frag_meta plus the wear albedo; the wet layer stays
        // out of the bake, bounce comes from the dry concrete)
        Pass
        {
            Name "META"
            Tags { "LightMode"="Meta" }
            Cull Off

            CGPROGRAM
            #pragma vertex wearVertMeta
            #pragma fragment wearFragMeta
            #pragma shader_feature EDITOR_VISUALIZATION
            #pragma shader_feature_local _WEAR_GROWTH
            #include "UnityStandardMeta.cginc"
            #pragma shader_feature_local _ATLAS_SLICE
            #include "FacadeWear.cginc"
            #include "AtlasSlice.cginc"      // OTT City Streets

            struct v2f_wear_meta
            {
                float4 pos : SV_POSITION;
                float4 uv : TEXCOORD0;
            #ifdef EDITOR_VISUALIZATION
                float2 vizUV : TEXCOORD1;
                float4 lightCoord : TEXCOORD2;
            #endif
                float3 wp : TEXCOORD3;
                float3 wn : TEXCOORD4;
            };

            v2f_wear_meta wearVertMeta(VertexInput v)
            {
                v2f_meta m = vert_meta(v);
                v2f_wear_meta o;
                o.pos = m.pos;
                o.uv = m.uv;
            #ifdef EDITOR_VISUALIZATION
                o.vizUV = m.vizUV;
                o.lightCoord = m.lightCoord;
            #endif
                o.wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.wn = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            float4 wearFragMeta(v2f_wear_meta i) : SV_Target
            {
            #if defined(_ATLAS_SLICE)                                    // OTT City Streets: the albedo from the slices
                FragmentCommonData data = (FragmentCommonData)0;
                {
                    half4 sliceAlb = AtlasSliceAlbedo(i.uv.xy), sliceMg = AtlasSliceMetalGloss(i.uv.xy);
                    half sliceOmr;
                    data.diffColor = DiffuseAndSpecularFromMetallic(_Color.rgb * sliceAlb.rgb, sliceMg.r, data.specColor, sliceOmr);
                    data.oneMinusReflectivity = sliceOmr;
                    data.smoothness = sliceMg.a * _GlossMapScale;
                }
            #else
                FragmentCommonData data = UNITY_SETUP_BRDF_INPUT(i.uv);
            #endif
                CYRUS_FACADE_MACRO(data.diffColor, data.smoothness, i.uv.zw)
                WearResult wr = Wear(i.wp, normalize(i.wn), i.uv.zw, 0.05);   // a lightmap texel: fine lines average out
                data.diffColor *= wr.albedoMul * _AlbedoGain;
                data.smoothness = saturate(data.smoothness * wr.smoothMul + wr.smoothAdd);
                UnityMetaInput o;
                UNITY_INITIALIZE_OUTPUT(UnityMetaInput, o);
            #ifdef EDITOR_VISUALIZATION
                o.Albedo = data.diffColor;
                o.VizUV = i.vizUV;
                o.LightCoord = i.lightCoord;
            #else
                o.Albedo = UnityLightmappingAlbedo(data.diffColor, data.specColor, data.smoothness);
            #endif
                o.SpecularColor = data.specColor;
                o.Emission = Emission(i.uv.xy);
                return UnityMetaFragment(o);
            }
            ENDCG
        }
    }

    FallBack "Bakery/Standard"
}
