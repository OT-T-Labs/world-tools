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

Shader "OTT Labs/Sign Panel"
{
    // The billboard behind every neon sign: a dark matte panel with a metal rim, lit by the glow of
    // its own sign. The panel's front face carries the sign's atlas cell uvs, so the shader samples the
    // atlas at a coarse mip (a blur) and adds it as light bleeding onto the panel; the panel's other
    // faces and the brackets carry a constant uv at the cell centre and only get the average tint.
    // Rim = cell-local uv near the cell edge. Lightning and the City Tower haze (skybox sample) on top.

    Properties
    {
        [NoScaleOffset] _MainTex ("Sign Atlas (RGBA)", 2D) = "black" {}
        _Cells      ("Atlas Cells (columns, rows)", Vector) = (4, 8, 0, 0)
        _Base       ("Panel Colour",     Color) = (0.030, 0.032, 0.040, 1)
        _RimColor   ("Rim Colour",       Color) = (0.13, 0.13, 0.15, 1)
        _RimWidth   ("Rim Width (cell fraction)", Range(0, 0.1)) = 0.025
        _Bleed      ("Neon Bleed",       Range(0, 2)) = 0.55
        _BleedLod   ("Bleed Blur (mip)", Range(0, 8)) = 4.5
        [Header(Haze)]
        _HazeRange  ("Haze Range (m)",   Range(100, 3000)) = 650
        _HazeNear   ("Haze Near Range (m, linear term)", Range(100, 20000)) = 20000
        _SkyBlur    ("Sky Sample Blur (mip)", Range(0, 6)) = 1.5
        _HazeColor  ("Haze Colour (mixed with the sky sample)", Color) = (0.33, 0.33, 0.39, 1)
        _SkyHaze    ("Haze from Skybox (0 colour, 1 sky sample)", Range(0, 1)) = 1
    }

    SubShader
    {
        Tags { "Queue" = "Geometry+5" "RenderType" = "Opaque" }
        Cull Back

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _Cells;
            fixed4 _Base, _RimColor;
            float _RimWidth, _Bleed, _BleedLod, _HazeRange, _HazeNear, _SkyBlur, _SkyHaze;
            fixed4 _HazeColor;
            uniform float _UdonLightningFlash;
            uniform float _UdonLightningAzimuth;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv     : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv  : TEXCOORD0;
                float3 wp  : TEXCOORD1;
                float3 wn  : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.wn = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 f = frac(i.uv * _Cells.xy);
                float edge = min(min(f.x, 1.0 - f.x), min(f.y, 1.0 - f.y));
                float rim = 1.0 - smoothstep(_RimWidth * 0.7, _RimWidth, edge);
                float3 bleed = tex2Dlod(_MainTex, float4(i.uv, 0.0, _BleedLod)).rgb * _Bleed * (1.0 - rim);
                float3 n = normalize(i.wn);
                float3 col = _Base.rgb * (0.7 + 0.5 * saturate(n.y * 0.5 + 0.5)) + _RimColor.rgb * rim + bleed;
                float2 bdir = float2(sin(_UdonLightningAzimuth), cos(_UdonLightningAzimuth));
                float litSide = saturate(dot(normalize(n.xz + 1e-4), bdir) * 0.5 + 0.5);
                col += float3(0.8, 0.86, 1.0) * saturate(_UdonLightningFlash) * litSide * 0.3;
                float3 toFrag = i.wp - _WorldSpaceCameraPos;
                float dist = length(toFrag);
                float3 skyBehind = DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, toFrag / max(dist, 1e-3), _SkyBlur), unity_SpecCube0_HDR);
                float hz = 1.0 - exp(-dist / _HazeNear - pow(dist / _HazeRange, 2.0) * 3.0);
                float hzLight = 1.0 - exp(-dist / (_HazeNear * 1.3) - pow(dist / (_HazeRange * 1.3), 2.0) * 3.0);
                float3 hazeCol = lerp(_HazeColor.rgb, skyBehind, _SkyHaze);          // as City Tower: the air is darker than the sky
                col = lerp(col - bleed, hazeCol, hz) + bleed * (1.0 - hzLight);
                return fixed4(col, 1.0);
            }
            ENDCG
        }

        // depth only (2026-10-06): the camera depth texture is rendered with the ShadowCaster pass; without one these
        // renderers were invisible to every depth-reading shader (fog volumes, rain bands, Rooftop Fog soft cuts) and
        // the fog drew over them. No vertex displacement in this shader, so the plain caster matches the geometry.
        Pass
        {
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            CGPROGRAM
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #pragma multi_compile_shadowcaster
            #include "UnityCG.cginc"
            struct v2fShadow { V2F_SHADOW_CASTER; UNITY_VERTEX_OUTPUT_STEREO };
            v2fShadow vertShadow(appdata_base v)
            {
                v2fShadow o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
                return o;
            }
            float4 fragShadow(v2fShadow i) : SV_Target { SHADOW_CASTER_FRAGMENT(i) }
            ENDCG
        }
    }
    Fallback Off
}
