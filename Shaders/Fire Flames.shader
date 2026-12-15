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

// Gas flames of the roof lounge's fire table and the lanterns' candles (Docs/RoofLounge): additive, unlit, no textures.
// Every flame is three vertical quads fixed in world space, 60 degrees apart (user 2026-10-22: the camera-facing
// billboards "should be fixed in world space"); a quad seen edge-on fades out, so from any side one or two of them carry
// the flame and none shows as a bright line. uv = (across 0..1, up 0..1), uv1 = (seed, mode): mode 0 = a flame from rising
// value noise (_Time only, no script), mode 1 = the glowing bed (flickering embers in the fire glass, a flat quad).
Shader "OTT Labs/Fire Flames"
{
    Properties
    {
        _Deep ("Tip colour", Color) = (0.55, 0.12, 0.02, 1)
        _Mid ("Body colour", Color) = (1.0, 0.45, 0.08, 1)
        _Core ("Core colour", Color) = (1.0, 0.86, 0.55, 1)
        _Base ("Gas base colour", Color) = (0.15, 0.25, 0.9, 1)
        _Intensity ("Intensity", Float) = 2.4
        _Detail ("Noise scale across", Float) = 2.2
        _Speed ("Rise speed", Float) = 1.1
        _Narrow ("Narrowing to the tip", Range(0, 1)) = 0.7
        _BedGlow ("Bed glow", Float) = 0.6
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Blend One One
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float4 _Deep, _Mid, _Core, _Base;
            float _Intensity, _Detail, _Speed, _Narrow, _BedGlow;

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; float2 uv1 : TEXCOORD1; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 sm : TEXCOORD1; UNITY_FOG_COORDS(2) UNITY_VERTEX_OUTPUT_STEREO };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 wp = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz;
                o.pos = UnityWorldToClipPos(wp);
                o.uv = v.uv;
                // a quad seen edge-on fades out; the bed quad (mode 1) never fades
                float3 n = UnityObjectToWorldNormal(v.normal);
                float face = v.uv1.y > 0.5 ? 1.0 : saturate(abs(dot(n, normalize(_WorldSpaceCameraPos - wp))) * 2.2 - 0.15);
                o.sm = float3(v.uv1, face);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = hash21(i), b = hash21(i + float2(1, 0)), c = hash21(i + float2(0, 1)), d = hash21(i + float2(1, 1));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float fbm(float2 p)
            {
                return vnoise(p) * 0.55 + vnoise(p * 2.07 + 17.3) * 0.3 + vnoise(p * 4.11 + 41.7) * 0.15;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float t = _Time.y * _Speed;
                float seed = i.sm.x;
                float3 col;
                if (i.sm.y < 0.5)
                {
                    float y = i.uv.y, u = i.uv.x * 2.0 - 1.0;
                    // the body narrows upward and sways with the rising turbulence
                    float sway = (fbm(float2(seed * 11.0, y * 1.3 - t * 0.7)) - 0.5) * 0.8 * y;
                    float w = lerp(1.0, 1.0 - _Narrow, y);
                    float body = saturate(1.0 - abs(u - sway) / max(w, 0.05));
                    float n = fbm(float2(i.uv.x * _Detail + seed * 5.3, y * 2.4 - t * 1.8));
                    float n2 = fbm(float2(i.uv.x * _Detail * 2.3 + seed * 9.1, y * 4.2 - t * 2.7));
                    float f = saturate((body * (n * 0.75 + n2 * 0.55) - y * 0.78) * 2.6);
                    col = _Deep.rgb * f;
                    col = lerp(col, _Mid.rgb, saturate(f * 1.8 - 0.2));
                    col = lerp(col, _Core.rgb, saturate(f * 2.4 - 1.4));
                    col *= f * _Intensity;
                    col += _Base.rgb * saturate(1.0 - y * 10.0) * body * 0.3 * (0.5 + 0.5 * n);
                    col *= smoothstep(0.0, 0.04, y) * i.sm.z;              // a soft foot in the fire glass, edge-on quads gone
                }
                else
                {
                    // the bed: glinting embers between the fire glass, a slow flicker
                    float ends = smoothstep(0.0, 0.05, i.uv.x) * smoothstep(1.0, 0.95, i.uv.x);
                    float2 p = i.uv * float2(26.0, 8.0);
                    float n = fbm(p + float2(seed * 9.0, t * 0.35));
                    float e = smoothstep(0.52, 0.86, n) * (0.65 + 0.35 * sin(t * 3.1 + n * 9.0));
                    float edge = ends * smoothstep(0.0, 0.15, i.uv.y) * smoothstep(1.0, 0.85, i.uv.y);
                    col = (_Mid.rgb * e + _Deep.rgb * 0.35) * edge * _BedGlow * _Intensity;
                }
                UNITY_APPLY_FOG_COLOR(i.fogCoord, col, fixed4(0, 0, 0, 0));
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
}
