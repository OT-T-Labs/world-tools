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

Shader "OTT Labs/Neon Sign"
{
    // Additive neon: an RGBA atlas (or a single logo) whose RGB already carries the tube core and
    // glow; alpha = coverage. Per-sign buzz (tiny fast level ripple), rare short outages, an optional
    // slow "breathing", and the same distance haze as the City Tower shader so far signs sink into
    // the panorama at the same rate as the towers' windows. Two-sided, no ZWrite, unfogged.
    // Sign identity for the flicker hash = the atlas cell (uv * _Cells), so every sign differs.

    Properties
    {
        [NoScaleOffset] _MainTex ("Sign Atlas (RGBA)", 2D) = "black" {}
        _Cells      ("Atlas Cells (columns, rows)", Vector) = (4, 8, 0, 0)
        _Intensity  ("Intensity",               Range(0, 10)) = 3.0
        _Buzz       ("Buzz",                    Range(0, 0.3)) = 0.06
        _Outage     ("Outage Chance",           Range(0, 1)) = 0.25
        _Breathe    ("Slow Breathing",          Range(0, 0.5)) = 0.08
        [Header(Haze)]
        _HazeRange  ("Haze Range (m)",          Range(100, 3000)) = 650
        _HazeNear   ("Haze Near Range (m, linear term)", Range(100, 20000)) = 20000
        _LightReach ("Light Reach (x range)",   Range(1, 4)) = 1.8
        [Header(Blend SrcAlpha One is additive neon SrcAlpha OneMinusSrcAlpha a solid lit panel)]
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 1
        [Header(Rain bands mirrored from City Rain Bands mat by RainBandSync)]
        [NoScaleOffset] _NoiseTex ("Band Noise (RainCloudNoise)", 2D) = "gray" {}
        _WindDir     ("Band Wind Direction (xz)", Vector) = (0.35, 0, 0.15, 0)
        _RainAmount  ("Rain Band Opacity", Range(0, 1)) = 0.32
        _BandSpeed   ("Band Speed (m/s)", Range(0, 40)) = 11
        _BandLength  ("Band Size Along the Wind (m)", Range(50, 2000)) = 240
        _BandWidth   ("Band Size Across the Wind (m)", Range(50, 4000)) = 900
        _RainCoverage("Rain Band Coverage", Range(0, 1)) = 0.42
        _FallSpeed   ("Rain Fall Speed (m/s)", Range(0, 40)) = 16
        _Slant       ("Rain Slant (m per m)", Range(-1, 1)) = 0.14
        _Streaks     ("Streak Contrast", Range(0, 1)) = 0.6
        _StreakBreak ("Streak Lines Broken Into Pieces", Range(0, 1)) = 0
        _FogAmount   ("Fog Opacity", Range(0, 1)) = 0.42
        _FogSpeed    ("Fog Speed (m/s)", Range(0, 20)) = 4.5
        _FogScale    ("Fog Mass Size (m)", Range(50, 2000)) = 300
        _FogCoverage ("Fog Coverage", Range(0, 1)) = 0.5
        _FogHeight   ("Fog Thickness (m above the sea)", Range(5, 300)) = 60
        _CloudAmount ("Mid-height Cloud Layers", Range(0, 1)) = 0.3
        _TopFade     ("Band Top Fade", Range(0.05, 1)) = 0.55
        _SoftDepth   ("Band Soft Intersection (m)", Range(0.1, 100)) = 35
        _NearRing    ("Opacity of the Nearest Ring", Range(0, 1)) = 0.45
        _SeaLevel    ("Fog Sea Level (world y)", Float) = -6
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-11" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend [_SrcBlend] [_DstBlend]
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _Cells;
            float _Intensity, _Buzz, _Outage, _Breathe, _HazeRange, _HazeNear, _LightReach, _SeaLevel;
            #define RB_VERTEX
            #include "RainBands.cginc"      // band transmittance along the ray (drawn after the rings)

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv     : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv  : TEXCOORD0;
                float3 wp  : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                fixed4 tex = tex2D(_MainTex, i.uv);
                float2 cellId = floor(i.uv * _Cells.xy) + floor(i.wp.xz / 40.0) * 0.37;   // per sign instance
                float hs = hash21(cellId + 3.1);
                float t = _Time.y;
                float buzz = 1.0 - _Buzz * (0.5 + 0.5 * sin(t * (57.0 + hs * 30.0)) * step(0.3, frac(t * 1.7 + hs)));
                float breathe = 1.0 - _Breathe * (0.5 + 0.5 * sin(t * (0.4 + hs) + hs * 6.0));
                // rare outages: a cell drops out for a few tenths of a second every so often
                float slot = floor(t * 0.5 + hs * 10.0);
                float outageOn = step(1.0 - _Outage * 0.25, hash21(float2(slot, hs)));
                float outage = 1.0 - outageOn * step(frac(t * 0.5 + hs * 10.0), 0.15 + 0.2 * hash21(float2(slot, hs + 1.0)));
                float level = buzz * breathe * outage;
                float dist = distance(i.wp, _WorldSpaceCameraPos);
                float hzLight = 1.0 - exp(-dist / (_HazeNear * _LightReach) - pow(dist / (_HazeRange * _LightReach), 2.0) * 3.0);
                float3 col = tex.rgb * _Intensity * level * (1.0 - hzLight) * rbTransmittance(_WorldSpaceCameraPos, i.wp);   // veiled by rain bands in front
                return fixed4(col, tex.a * level);
            }
            ENDCG
        }
    }
    Fallback Off
}
