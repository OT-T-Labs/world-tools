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

Shader "OTT Labs/Room Panel"
{
    // The screen of a room panel (2026-10-03, user: "Redesign all buttons to be small smart home screens using ott ui
    // builder"). OTT UI Builder bakes every page into one atlas; the RoomPanelController picks the page per panel with
    // _MainTex_ST (MaterialPropertyBlock, like the Penthouse OS screens) and shows the state without any live UI: up to
    // eight rects in quad UV (_Sel0.._Sel7 = xMin, yMin, xMax, yMax) mark the chosen keys. Style per slot (_SelStyleA =
    // slots 0-3, _SelStyleB = 4-7): 0 none, 1 chip (the key lights up: its dark fill turns _SelColor, its light label and
    // icon turn _SelInk - a remap by luminance between the baked background, fill and label lumas, so the rounded corners
    // and anti-aliased edges stay), 2 ring (a _SelColor outline, for the colour swatches), +2 = pulsing (a run in
    // progress), 5 disabled (the key greyed out: a feature this platform lacks, 2026-11-05 the vault's AUDIO on Quest). _InvertRect flashes a pressed key (as the VR Phone / Penthouse OS shaders do). A faint Fresnel reflection
    // of the reflection probe makes the screen read as glass. Opaque, unlit, one draw per panel.

    Properties
    {
        _MainTex ("Atlas", 2D) = "black" {}
        [HDR] _Tint ("Tint (brightness)", Color) = (1, 1, 1, 1)

        [Header(Selection)]
        [HDR] _SelColor ("Chosen key fill", Color) = (1, 0.62, 0.22, 1)
        _SelInk ("Chosen key label", Color) = (0.03, 0.022, 0.015, 1)
        _LumaBg ("Baked background luma (linear)", Float) = 0.004
        _LumaFill ("Baked key fill luma (linear)", Float) = 0.016
        _LumaInk ("Baked key label luma (linear)", Float) = 0.73
        _FramePx ("Page size in atlas pixels", Vector) = (512, 320, 0, 0)
        _KeyRadiusPx ("Key corner radius (atlas px)", Float) = 9
        _InkGain ("Label ramp gain (dim hints ink too)", Float) = 2.6
        _RingPx ("Ring width (atlas px)", Float) = 3
        _Sel0 ("Sel 0", Vector) = (0, 0, 0, 0)
        _Sel1 ("Sel 1", Vector) = (0, 0, 0, 0)
        _Sel2 ("Sel 2", Vector) = (0, 0, 0, 0)
        _Sel3 ("Sel 3", Vector) = (0, 0, 0, 0)
        _Sel4 ("Sel 4", Vector) = (0, 0, 0, 0)
        _Sel5 ("Sel 5", Vector) = (0, 0, 0, 0)
        _Sel6 ("Sel 6", Vector) = (0, 0, 0, 0)
        _Sel7 ("Sel 7", Vector) = (0, 0, 0, 0)
        _SelStyleA ("Styles 0-3 (0 none, 1 chip, 2 ring, +2 pulse, 5 disabled)", Vector) = (0, 0, 0, 0)
        _SelStyleB ("Styles 4-7", Vector) = (0, 0, 0, 0)

        [Header(Press flash)]
        _InvertEnable ("Invert Enable", Float) = 0
        _InvertRect ("Invert Rect (xMin yMin xMax yMax UV)", Vector) = (0, 0, 1, 1)

        [Header(Glass)]
        _Gloss ("Reflection at normal incidence", Range(0, 0.2)) = 0.025
        _GlossRim ("Reflection at grazing angles", Range(0, 1)) = 0.35
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "IgnoreProjector" = "True" }
        Cull Back
        ZWrite On
        ZTest LEqual

        Pass
        {
            Tags { "LightMode" = "ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_instancing
            #pragma skip_variants DYNAMICLIGHTMAP_ON LIGHTMAP_ON LIGHTMAP_SHADOW_MIXING DIRLIGHTMAP_COMBINED SHADOWS_SHADOWMASK SHADOWS_SCREEN VERTEXLIGHT_ON
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            half4 _Tint, _SelColor, _SelInk;
            float _LumaBg, _LumaFill, _LumaInk, _RingPx, _KeyRadiusPx, _InkGain;
            float4 _FramePx;
            float4 _Sel0, _Sel1, _Sel2, _Sel3, _Sel4, _Sel5, _Sel6, _Sel7;
            float4 _SelStyleA, _SelStyleB;
            float _InvertEnable;
            float4 _InvertRect;
            half _Gloss, _GlossRim;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 wpos : TEXCOORD1;
                float3 wnrm : TEXCOORD2;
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
                o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.wnrm = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            float Luma(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }

            // a span that keeps its sign (a light style has labels darker than the key fill) but never reaches 0
            float SafeSpan(float d) { return abs(d) < 1e-4 ? (d < 0.0 ? -1e-4 : 1e-4) : d; }

            // one selection slot: chip (remap by luma), ring (outline), pulsing variants, disabled (greyed)
            float3 Select(float3 col, float2 uv, float4 r, float style, float pulse)
            {
                UNITY_BRANCH
                if (style < 0.5 || r.z <= r.x) return col;
                if (uv.x < r.x || uv.x > r.z || uv.y < r.y || uv.y > r.w) return col;
                if (style > 4.5)
                {
                    float2 pd = (uv - r.xy) * _FramePx.xy, sized = (r.zw - r.xy) * _FramePx.xy;
                    float2 qd = abs(pd - sized * 0.5) - (sized * 0.5 - _KeyRadiusPx);
                    float key = saturate(0.5 - (length(max(qd, 0.0)) + min(max(qd.x, qd.y), 0.0) - _KeyRadiusPx));
                    float g = Luma(col);
                    return lerp(col, lerp(float3(g, g, g), col, 0.1) * 0.26, key);
                }
                float k = style > 2.5 ? pulse : 1.0;
                float base = style > 2.5 ? style - 2.0 : style;
                if (base < 1.5)
                {
                    // the key's own shape: the rect with the keys' rounded corners (anti-aliased over one atlas pixel)
                    float2 px0 = (uv - r.xy) * _FramePx.xy, size0 = (r.zw - r.xy) * _FramePx.xy;
                    float2 q = abs(px0 - size0 * 0.5) - (size0 * 0.5 - _KeyRadiusPx);
                    float sd = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - _KeyRadiusPx;
                    float chip = saturate(0.5 - sd);
                    // label and icon pixels by luma between the baked fill and label, in gamma space: the baker composited the
                    // anti-aliased labels in sRGB, so a half-covered pixel is half way there in gamma (a linear ramp left thin
                    // strokes half lit). The span keeps its sign: a light style has labels darker than the fill.
                    float L = pow(Luma(col), 1.0 / 2.2);
                    float lf = pow(_LumaFill, 1.0 / 2.2), li = pow(_LumaInk, 1.0 / 2.2);
                    float ink = saturate((L - lf) / SafeSpan(li - lf) * _InkGain);          // the dim hints ink too
                    float3 lit = lerp(_SelColor.rgb, _SelInk.rgb, ink);
                    return lerp(col, lerp(col, lit, chip), k);
                }
                // ring: _RingPx wide just inside the key's rounded outline
                float2 px = (uv - r.xy) * _FramePx.xy, size = (r.zw - r.xy) * _FramePx.xy;
                float2 qr = abs(px - size * 0.5) - (size * 0.5 - _KeyRadiusPx);
                float sdr = length(max(qr, 0.0)) + min(max(qr.x, qr.y), 0.0) - _KeyRadiusPx;
                float ring = saturate(0.5 - (abs(sdr + _RingPx * 0.5) - _RingPx * 0.5));
                return lerp(col, _SelColor.rgb, ring * k);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 uv = saturate(i.uv);
                float2 auv = uv * _MainTex_ST.xy + _MainTex_ST.zw;
                float3 col = tex2D(_MainTex, auv).rgb;

                float pulse = 0.55 + 0.45 * sin(_Time.y * 6.2832 * 1.1);
                col = Select(col, uv, _Sel0, _SelStyleA.x, pulse);
                col = Select(col, uv, _Sel1, _SelStyleA.y, pulse);
                col = Select(col, uv, _Sel2, _SelStyleA.z, pulse);
                col = Select(col, uv, _Sel3, _SelStyleA.w, pulse);
                col = Select(col, uv, _Sel4, _SelStyleB.x, pulse);
                col = Select(col, uv, _Sel5, _SelStyleB.y, pulse);
                col = Select(col, uv, _Sel6, _SelStyleB.z, pulse);
                col = Select(col, uv, _Sel7, _SelStyleB.w, pulse);

                UNITY_BRANCH
                if (_InvertEnable > 0.5)
                {
                    bool inRect = uv.x >= _InvertRect.x && uv.x <= _InvertRect.z && uv.y >= _InvertRect.y && uv.y <= _InvertRect.w;
                    if (inRect) col = saturate(1.0 - col) * 0.85;
                }

                col *= _Tint.rgb;

                // the cover glass: Schlick Fresnel over the reflection probe
                float3 v = normalize(_WorldSpaceCameraPos - i.wpos);
                float3 n = normalize(i.wnrm);
                float nv = saturate(dot(n, v));
                float f = _Gloss + (_GlossRim - _Gloss) * pow(1.0 - nv, 5.0);
                float3 refl = reflect(-v, n);
                half4 probe = UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, refl, 1.0);
                col = col * (1.0 - f) + DecodeHDR(probe, unity_SpecCube0_HDR) * f;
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
