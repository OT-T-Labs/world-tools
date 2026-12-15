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

Shader "OTT Labs/Foliage"
{
    // Leaves and vines of the apartment greenery (Docs/Plants): two-sided alpha-tested Standard lighting (light
    // probes), the tangent normal flipped on back faces of the open leaf sheets, light coming through the blade
    // from behind (the probe light on the far side), and OUTSIDE the apartment's interior box: wind sway driven by
    // the mesh's second uv set (x = amplitude weight in metres, y = phase) plus a wet, darker, glossier look in the
    // rain. The generator bakes the weights (height above the soil, depth below a vine's anchor); the FBX is named
    // *_GPUFX with padded bounds because vertices move here. On the combined renderer (GreeneryBuilder) the probe
    // light comes per plant from _ProbeAtlas (uv1.z, see PlantProbes.cginc).
    // Solid parts (2026-10-02, one draw slot per area): vertices with uv1.w = 1 are pots, soil and trunks from the
    // Greenery atlas (Docs/Plants/gen_plant_atlas.py: the planter tiles sit in the same texture set with full coverage,
    // so Bakery's alpha test keeps them solid) and render as OTT Labs/Plant Solid did: no cutout, full coverage, no
    // outdoor tint, wetness or light through the blade, back faces discarded (Plant Solid culls them).

    Properties
    {
        _Color        ("Tint", Color) = (1, 1, 1, 1)
        _MainTex      ("Albedo (RGB) Coverage (A)", 2D) = "white" {}
        [Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _MSMap        ("Metallic (R) Smoothness (A)", 2D) = "black" {}
        _Smoothness   ("Smoothness Scale", Range(0, 1.5)) = 1
        _Cutoff       ("Alpha Cutoff", Range(0, 1)) = 0.45
        _Translucency ("Light Through the Leaves", Range(0, 1)) = 0.35
        _IndoorGain   ("Leaf Albedo Gain indoors (1 = as textured)", Range(0.5, 4)) = 1
        [Header(Outdoors)]
        _WindStrength ("Wind Strength", Range(0, 3)) = 1
        _WindSpeed    ("Wind Speed", Range(0, 5)) = 1.3
        _WindDir      ("Wind Direction (xz)", Vector) = (1, 0, 0.35, 0)
        _Wet          ("Wetness Outdoors", Range(0, 1)) = 0.6
        _OutdoorTint  ("Outdoor Tint (the dark city around it)", Color) = (0.6, 0.66, 0.62, 1)
        _AlbedoGain   ("Albedo Gain outdoors (exterior sky compensation, SkyCompensation.cs)", Range(0.25, 8)) = 1
        _GainSkipMin  ("No Gain Box Min (the vault)", Vector) = (-3.2, 3.0, 7.9, 0)
        _GainSkipMax  ("No Gain Box Max", Vector) = (3.2, 6.6, 18.2, 0)
        [Header(Solid parts (pots and bark))]
        _SolidBumpScale  ("Normal Scale (pots, bark)", Float) = 1
        _SolidGlossScale ("Smoothness Scale (pots, bark)", Range(0, 1)) = 1
        _Debug        ("Debug (0 off, 1 probe light, 2 outdoor / volume / atlas, 3 back light)", Range(0, 3)) = 0
        _FarBinary    ("Binary Coverage When Minified (0 = old soft ramp)", Range(0, 1)) = 1
        // the box ends at the walls' INNER faces (north glass z -2.0, outer faces x +-11 / z 19): ivy hugging the
        // outer face used to fall inside it below y 3.2 and lost tint, wetness and wind there (2026-09-28)
        _InsideMin    ("Interior Box Min (no wind, dry)", Vector) = (-10.95, -0.6, -1.98, 0)
        _InsideMax    ("Interior Box Max", Vector) = (10.95, 3.2, 18.95, 0)
        [Header(Combined Renderer (set by GreeneryBuilder))]
        [NoScaleOffset] _ProbeAtlas ("Probe Atlas", 2D) = "black" {}
        [NoScaleOffset] _IndoorReflection ("Indoor Reflection (room probe)", Cube) = "black" {}
        [HideInInspector] _IndoorProbePos ("Indoor Probe Position (w: box projection)", Vector) = (0, 0, 0, 0)
        [HideInInspector] _IndoorBoxMin ("Indoor Probe Box Min", Vector) = (0, 0, 0, 0)
        [HideInInspector] _IndoorBoxMax ("Indoor Probe Box Max", Vector) = (0, 0, 0, 0)
        [NoScaleOffset] _OutdoorReflection ("Outdoor Reflection (exterior probe)", Cube) = "black" {}
        [HideInInspector] _OutdoorProbePos ("Outdoor Probe Position (w: box projection)", Vector) = (0, 0, 0, 0)
        [HideInInspector] _OutdoorBoxMin ("Outdoor Probe Box Min", Vector) = (0, 0, 0, 0)
        [HideInInspector] _OutdoorBoxMax ("Outdoor Probe Box Max", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" "IgnoreProjector" = "True" }
        Cull Off
        AlphaToMask On      // with MSAA the leaf edges get coverage anti-aliasing (the surf writes a sharpened coverage alpha)

        CGPROGRAM
        #pragma surface surf Plant fullforwardshadows vertex:vert addshadow keepalpha exclude_path:deferred exclude_path:prepass
        #pragma target 4.0
        #include "PlantProbes.cginc"

        sampler2D _MainTex, _BumpMap, _MSMap;
        float4 _MainTex_TexelSize;
        fixed4 _Color, _OutdoorTint;
        float _Debug, _FarBinary;
        half _Smoothness, _Translucency, _Wet, _Cutoff, _SolidBumpScale, _SolidGlossScale, _IndoorGain;

        struct Input
        {
            float2 uv_MainTex;
            float3 worldPos;
            float3 worldNormal;
            float facing : VFACE;
            float solid;            // uv1.w: 1 = pot, soil or trunk
            float4 shR;
            float4 shG;
            float4 shB;
            float4 shL2;
            INTERNAL_DATA
        };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.solid = v.texcoord1.w;
            PlantProbeVertex(v.texcoord1.z, UnityObjectToWorldNormal(v.normal), o.shR, o.shG, o.shB, o.shL2);
            PlantWind(v.vertex, v.texcoord1.xy);
        }

        void surf(Input IN, inout SurfaceOutputPlant o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            bool solid = IN.solid > 0.5;
            // the cutout itself (was alphatest:_Cutoff); solid parts lose only their back faces
            clip(solid ? (IN.facing > 0 ? 1.0 : -1.0) : c.a - _Cutoff);
            float3 n = UnpackScaleNormal(tex2D(_BumpMap, IN.uv_MainTex), solid ? _SolidBumpScale : 1.0);
            n.z *= IN.facing > 0 ? 1.0 : -1.0;               // back faces of the open leaf sheets
            o.Normal = n;
            fixed4 ms = tex2D(_MSMap, IN.uv_MainTex);
            float out01 = PlantOutdoor(IN.worldPos);
            float wet = solid ? 0.0 : out01 * _Wet;
            // outside the leaves sit against the dark city: tinted down, less sky sheen and back-light; inside they stand
            // against lit concrete, and the atlas' leaf tint (target 0.21 sRGB) is 2.3 x darker than what the outdoor
            // leaves end up with after _AlbedoGain: _IndoorGain lifts the indoor leaves alone (2026-11-10)
            float3 alb = solid ? c.rgb : c.rgb * lerp(float3(1, 1, 1) * _IndoorGain, _OutdoorTint.rgb, out01);
            o.Albedo = alb * (1.0 - 0.25 * wet) * PlantAlbedoGain(IN.worldPos, out01);
            o.Metallic = ms.r;
            o.Smoothness = solid ? ms.a * _SolidGlossScale : saturate(lerp(ms.a * _Smoothness, 0.72, wet * 0.6));
            o.Occlusion = 1.0;
            // coverage for AlphaToMask: the alpha ramp sharpened to one pixel around the cutoff, so the edge stays crisp
            // at every distance and MSAA resolves it (plain alpha would make the leaves translucent)
            float aa = saturate((c.a - _Cutoff) / max(fwidth(c.a), 1e-4) + 0.5);
            // once a leaf is only a few pixels wide (texel footprint per pixel), the ramp above degenerates to ~half
            // coverage everywhere and distant foliage turns half-transparent, taking on the wall and sky behind it
            // (leaves read brighter and bluer from afar, 2026-09-28): fall back to binary coverage there, MSAA keeps
            // the geometric edges
            // in texels of _MainTex, so the atlas (4096 x 2048, GreeneryBuilder) and the 1024 source sets agree
            float tpp = max(fwidth(IN.uv_MainTex.x) * _MainTex_TexelSize.z, fwidth(IN.uv_MainTex.y) * _MainTex_TexelSize.w);
            o.Alpha = solid ? 1.0 : lerp(aa, step(_Cutoff, c.a), saturate((tpp - 3.0) / 6.0) * _FarBinary);
            float3 wn = WorldNormalVector(IN, o.Normal);
            o.Atlas = IN.shL2.w;
            o.Outdoor = out01;
            half3 back, front;
            o.Volume = PlantVolumeLight(IN.worldPos, wn, front, back);     // VRC Light Volumes first, when the world has them
            if (o.Volume > 0.5) o.ProbeLight = front;
            else if (o.Atlas > 0.5)
            {
                o.ProbeLight = PlantProbeLight(IN.shR, IN.shG, IN.shB, IN.shL2, wn);
                back = PlantProbeLight(IN.shR, IN.shG, IN.shB, IN.shL2, -wn);
            }
            else
            {
                o.ProbeLight = 0;
                back = ShadeSH9(float4(-wn, 1.0));
            }
            o.Emission = solid ? half3(0, 0, 0) : alb * back * _Translucency * (1.0 - 0.5 * out01);   // light through the blade
            if (_Debug > 0.5)
            {
                o.Albedo = 0; o.Metallic = 0; o.Smoothness = 0;
                o.Emission = _Debug < 1.5 ? o.ProbeLight : (_Debug < 2.5 ? half3(out01, o.Volume, o.Atlas) : back);
            }
        }
        ENDCG
    }
    Fallback "Legacy Shaders/Transparent/Cutout/VertexLit"
}
