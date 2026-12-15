// COPY of Wet Metal.shader of Cyrus Appartment, made by Docs/Scene/port_wet.py, with this world's edits of the wet layer
// (SHADER_EDITS in that tool: what the rain reaches). Do not edit here.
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

Shader "OTT Labs/Wet Metal"
{
    // Outdoor metal in the rain (stairs, railings, trays, the drone pad, the roof kit): OTT Labs/Standard LV plus a wet
    // layer - film, beads, rivulets, rain rings, puddles on flat tops - that stays out of the rooms (dry boxes) and out
    // of the bake (META = dry). Lightmapped or probe-lit / light volumes like Standard LV, door leaves keep their vertex
    // motion (DoorAnim.cginc). Code in WetMetal.cginc; materials "<name> Wet" by WetMetal.cs (Assets/Cyrus/Editor).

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
        _VertexAO ("Vertex AO (vertex colour alpha, VertexAO.cs)", Range(0, 1)) = 1.0
        _OcclusionMap ("Occlusion", 2D) = "white" {}
        [HDR] _EmissionColor ("Emission Color", Color) = (0, 0, 0)
        _EmissionMap ("Emission", 2D) = "white" {}
        [Toggle] _LightVolumes ("Use VRC Light Volumes", Float) = 1
        _LightVolumesBias ("Light Volumes bias (m along the normal)", Float) = 0

        [Header(Wet Layer)]
        _WetNoise ("Detail Noise (the facade's, R clumps G patches B streaks A grain)", 2D) = "gray" {}
        _Wetness ("Wetness", Range(0, 1)) = 1
        _WetDarken ("Wet Albedo", Range(0, 1)) = 0.6
        _WetGloss ("Wet Smoothness", Range(0, 1)) = 0.88
        _UndersideWet ("Underside Wetness", Range(0, 1)) = 0.25
        _FilmFlow ("Film Flow Speed", Range(0, 3)) = 1

        [Header(Beads)]
        _BeadDensity ("Density", Range(0, 1)) = 0.55
        _BeadSize ("Size (m)", Range(0.001, 0.02)) = 0.0045
        _BeadStrength ("Normal Strength", Range(0, 2)) = 1.1
        _BeadGloss ("Smoothness", Range(0, 1)) = 0.97

        [Header(Running drops (RainRunners.cginc))]
        _RivDensity ("Density (share of the drops that run)", Range(0, 1)) = 0.35
        _RivWidth ("Column Width (m)", Range(0.005, 0.2)) = 0.04
        _RivDrop ("Drop Radius (m)", Range(0.0005, 0.01)) = 0.002
        _RivSpeed ("Slide Speed (m per s)", Range(0, 0.5)) = 0.1
        _RivStrength ("Normal Strength", Range(0, 2)) = 0.6
        _RivGloss ("Smoothness", Range(0, 1)) = 0.96
        _RivStick ("Stick-Slip (0 creep like glass, 1 hops)", Range(0, 1)) = 0.3
        _RivDry ("Trail Stays Wet (share of the period)", Range(0.05, 1)) = 0.3
        _RivPorous ("Porous (1 soaked band, 0 beaded trail)", Range(0, 1)) = 0

        [Header(Puddles and Rain Rings)]
        _PuddleAmount ("Puddles (flat tops)", Range(0, 1)) = 0
        _PuddleDark ("Water Albedo", Range(0, 1)) = 0.55
        _PuddleGloss ("Water Smoothness", Range(0, 1)) = 0.97
        _RippleStrength ("Ripple Strength", Range(0, 1)) = 0.35
        // rain rings follow Rain Splash Rings.mat: keep these four equal to its _Cell/_Rate/_Life/_RingSize
        _RingCell ("Ring Cell (m, = Splash Rings)", Range(0.05, 1.0)) = 0.28
        _RingRate ("Impact Rate (= Splash Rings)", Range(0.2, 3.0)) = 1.0
        _RingLife ("Ring Life (s, = Splash Rings)", Range(0.1, 1.5)) = 0.5
        _RingSize ("Ring Radius (cells, = Splash Rings)", Range(0.1, 0.6)) = 0.42

        [Header(Dry Indoors . world boxes . min w 1 is on)]
        _Dry0Min ("Ground floor min", Vector) = (-10.965, -0.6, -2.0, 1)
        _Dry0Max ("Ground floor max", Vector) = (10.965, 3.25, 18.963, 0)
        _Dry1Min ("Vault min", Vector) = (-3.1, 3.0, 7.9, 1)
        _Dry1Max ("Vault max", Vector) = (3.2, 6.2, 18.1, 0)
        _Dry2Min ("Upper floor min", Vector) = (-10.965, 3.3, -2.003, 1)
        _Dry2Max ("Upper floor max", Vector) = (10.965, 7.4, 5.789, 0)
        _Dry3Min ("Spare min", Vector) = (0, 0, 0, 0)
        _Dry3Max ("Spare max", Vector) = (0, 0, 0, 0)
        _Dry4Min ("Dry box 4 min (OTT City Streets)", Vector) = (0, 0, 0, 0)
        _Dry4Max ("Dry box 4 max", Vector) = (0, 0, 0, 0)
        _Dry5Min ("Dry box 5 min (OTT City Streets)", Vector) = (0, 0, 0, 0)
        _Dry5Max ("Dry box 5 max", Vector) = (0, 0, 0, 0)
        _Dry6Min ("Dry box 6 min (OTT City Streets)", Vector) = (0, 0, 0, 0)
        _Dry6Max ("Dry box 6 max", Vector) = (0, 0, 0, 0)
        _Dry7Min ("Dry box 7 min (OTT City Streets)", Vector) = (0, 0, 0, 0)
        _Dry7Max ("Dry box 7 max", Vector) = (0, 0, 0, 0)
        _Dry8Min ("Dry box 8 min (OTT City Streets)", Vector) = (0, 0, 0, 0)
        _Dry8Max ("Dry box 8 max", Vector) = (0, 0, 0, 0)
        _Dry9Min ("Dry box 9 min (OTT City Streets)", Vector) = (0, 0, 0, 0)
        _Dry9Max ("Dry box 9 max", Vector) = (0, 0, 0, 0)
        _Dry10Min ("Dry box 10 min (OTT City Streets)", Vector) = (0, 0, 0, 0)
        _Dry10Max ("Dry box 10 max", Vector) = (0, 0, 0, 0)
        _DryVaultA ("Vault barrel: axis x, axis y, radius, springing y (radius 0 = off)", Vector) = (0, 0, 0, 0)
        _DryVaultB ("Vault barrel: gable z, gable z, springing angle, facets", Vector) = (0, 0, 0, 0)

        [Header(Wear (off at 0))]
        _MetalWear ("Wear Amount", Range(0, 2)) = 0
        _MetalRust ("Rust", Range(0, 1.5)) = 0.8
        _PaintChips ("Paint Chips (painted parts)", Range(0, 1.5)) = 0
        _MetalGrime ("Grime on the Tops", Range(0, 1.5)) = 0.6
        _Galvanized ("Galvanized (white zinc rust)", Range(0, 1)) = 0
        _ZincSpread ("Zinc Bloom on the Open Face", Range(0, 1)) = 0.35
        _BareColor ("Bare Steel (linear albedo, raw)", Vector) = (0.42, 0.42, 0.41, 0)
        _BareSmoothness ("Bare Steel Smoothness", Range(0, 1)) = 0.5
        _RustSmoothness ("Rust Smoothness", Range(0, 1)) = 0.16
        _MetalRustTint ("Rust Albedo (linear, raw)", Vector) = (0.075, 0.032, 0.013, 0)

        [Header(Debug)]
        _WetTimeOverride ("Time Override (screenshots, 0 = live)", Float) = 0
        [ToggleUI] _WetDebug ("Debug View (R film, G puddle, B outside)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        LOD 300

        CGPROGRAM
        #pragma surface surf StandardLV fullforwardshadows addshadow vertex:WetMetalVert exclude_path:deferred exclude_path:prepass
        #pragma target 4.0
        #pragma shader_feature _NORMALMAP
        #pragma shader_feature _METALLICGLOSSMAP
        #pragma shader_feature _EMISSION
        #include "WetMetal.cginc"
        ENDCG
    }
    FallBack "OTT Labs/Standard LV"
}
