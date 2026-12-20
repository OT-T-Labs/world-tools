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

Shader "OTT Labs/Bath Steam"
{
    // Steam over a pool and in showers, or smoke over a fire (the pool shape). A mesh, like the fog (a script builds
    // it): world-fixed sheets in three families - vertical sheets facing x, vertical sheets facing z and horizontal
    // slices - over the steam's box, all sampling one 3D density field. Each sheet adds the optical depth of the slab
    // it stands for, scaled by how squarely the view meets it and normalised over the three families (sum of f_k
    // cos^2 = 1), so the steam integrates to the same thickness from every angle and a family seen edge-on fades out
    // instead of showing its lines. Nothing turns with the viewer.
    //   mesh: normal = the sheet's axis, uv0.x = the thickness of the slab the sheet stands for (m)
    // Shapes (_SHAPE_SHOWER off / on):
    //   pool    a thin mist on the water and wisps lifting off it, inside the tub outline and spreading as they rise;
    //           always there at _Base, the slow lag of the jets switch brings it up to full
    //   shower  wisps rising round the falling water and off the floor where it lands (the fast lag), the shower zone
    //           filling from the ceiling down and a haze spreading under the ceiling (the slow lag); off = cleared
    // The levels come from SharedSwitch's lag record (SwitchState.cginc); with the steam gone the vertex shader collapses
    // every sheet, so a cleared steam draws nothing. Lit per vertex: the average light (isotropic scatter) of the VRC
    // Light Volumes at the vertex (the light probes where no volume is; with _LightVolumes off the renderer's light
    // probe), plus the reflection probe behind the steam (forward scatter, the window and the downlights glow through
    // it). With _SOFT_CONTACT a soft contact with the depth texture (it needs one; _UdonDepthOff switches it off),
    // without it the steam meets nothing. Fades near the camera. Premultiplied alpha, ZWrite off, after the water and
    // the bubbles.

    Properties
    {
        _Color      ("Steam Colour", Color) = (0.93, 0.95, 0.97, 1)
        [NoScaleOffset] _NoiseTex ("Noise 3D (RGB fbm, A cells)", 3D) = "gray" {}
        _Density    ("Density (1 per m)", Range(0, 40)) = 6
        _NoiseScale ("Noise Tile (m)", Range(0.1, 4)) = 0.8
        _Stretch    ("Vertical Stretch", Range(1, 4)) = 1.8
        _Rise       ("Rise Speed (m/s)", Range(0, 1)) = 0.14
        _Swirl      ("Swirl", Range(0, 2)) = 0.6
        _Warp       ("Turbulence", Range(0, 2)) = 0.7
        _Wisp       ("Wisps (0 billows, 1 thin wisps)", Range(0, 1)) = 0.6
        _WispWidth  ("Wisp Width", Range(0.05, 0.8)) = 0.35
        _Coverage   ("Billow Coverage", Range(0, 1)) = 0.5
        _Ambient    ("Ambient Light", Range(0, 4)) = 1.1
        _Forward    ("Back Light (forward scatter)", Range(0, 4)) = 0.6
        _Desaturate ("Desaturate the Room Light", Range(0, 1)) = 0.3
        [ToggleUI] _LightVolumes ("Use VRC Light Volumes (off = the renderer's light probe)", Float) = 1
        _SoftDepth  ("Soft Contact (m)", Range(0.01, 0.5)) = 0.1
        [Toggle(_SOFT_CONTACT)] _SoftContact ("Soft Contact With the Depth Texture (needs one)", Float) = 0
        _NearFade   ("Camera Near Fade (m)", Range(0.05, 1.5)) = 0.35
        _EdgeFade   ("Box Edge Fade (m)", Range(0.01, 0.5)) = 0.12
        _SheetStep  ("Sheet Spacing x, y, z (m) for the view weighting, 0 = cos squared", Vector) = (0, 0, 0, 0)
        [Header(Shape)]
        [Toggle(_SHAPE_SHOWER)] _ShapeShower ("Shower (off = pool)", Float) = 0
        _BoxMin     ("Volume Min (xyz)", Vector) = (0, 0, 0, 0)
        _BoxMax     ("Volume Max (xyz)", Vector) = (1, 1, 1, 0)
        _Source     ("Pool: water level y / Shower: head xyz", Vector) = (0, 0, 0, 0)
        _Levels     ("Floor y, ceiling y", Vector) = (0, 3, 0, 0)
        _Rect       ("Pool tub / shower zone: x0 z0 x1 z1", Vector) = (0, 0, 1, 1)
        _Radius     ("Pool corner radius", Float) = 0.28
        [Header(Pool)]
        _Base       ("Steam with the jets off", Range(0, 1)) = 0.55
        _MistHeight ("Mist Layer (m)", Range(0.005, 0.3)) = 0.05
        _WispHeight ("Wisp Fade Height (m)", Range(0.05, 1.5)) = 0.3
        _Spread     ("Spread as it rises", Range(0, 1)) = 0.3
        _EdgeSoft   ("Pool: how soft the column ends at its outline (m)", Range(0.02, 1)) = 0.07
        _EdgeOffset ("Pool: the column's edge moved outward from its outline (m)", Range(-0.1, 0.1)) = 0
        _MistAmount ("Mist on the Water", Range(0, 3)) = 1
        [HDR] _BelowColor ("Light from the Water", Color) = (0.2, 0.75, 0.7, 1)
        _BelowHeight ("Light from the Water: fade height (m)", Range(0.02, 1)) = 0.3
        [Header(Shower)]
        _Column     ("Column Radius (m)", Range(0.05, 0.6)) = 0.22
        _ColumnAmount ("Column Wisps", Range(0, 3)) = 1
        _FillAmount ("Zone Fill", Range(0, 3)) = 0.5
        _HazeAmount ("Ceiling Haze", Range(0, 3)) = 1
        _HazeSpread ("Haze Spread out of the Zone (m)", Range(0, 3)) = 1.2
        _PreviewOn  ("Preview without a record (0 off, 1 on)", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "Queue" = "Transparent+2" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" }
        Blend One OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Tags { "LightMode" = "ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fog
            #pragma shader_feature_local _SHAPE_SHOWER
            #pragma shader_feature_local _SOFT_CONTACT
            #include "UnityCG.cginc"
            #include "SwitchState.cginc"
            #include "SpaCommon.cginc"
            #include "Packages/red.sim.lightvolumes/Shaders/LightVolumes.cginc"

            half4 _Color;
            sampler3D _NoiseTex;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            #include "DepthGate.cginc"        // _UdonDepthOff can switch the depth texture off
            float _Density, _NoiseScale, _Stretch, _Rise, _Swirl, _Warp, _Wisp, _WispWidth, _Coverage;
            float _Ambient, _Forward, _Desaturate, _SoftDepth, _NearFade, _EdgeFade;
            float4 _BoxMin, _BoxMax, _Source, _Levels, _Rect, _SheetStep;
            float _Radius, _Base, _MistHeight, _WispHeight, _Spread, _MistAmount, _BelowHeight, _EdgeSoft;
            float _EdgeOffset, _LightVolumes;
            half4 _BelowColor;
            float _Column, _ColumnAmount, _FillAmount, _HazeAmount, _HazeSpread;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv     : TEXCOORD0;      // x slab thickness (m)
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos   : SV_POSITION;
                float3 wp    : TEXCOORD0;
                float4 nk    : TEXCOORD1;       // xyz sheet axis (world), w slab thickness
                half3 light  : TEXCOORD2;       // steam radiance
                float4 spos  : TEXCOORD3;       // screen position, w = eye depth
                float2 lv    : TEXCOORD4;       // pool: level, agitation / shower: fast, slow
                UNITY_FOG_COORDS(5)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // noise space of a point: centred on the volume, rising, twisting slowly round the vertical (more higher up)
            float3 NoiseSpace(float3 p, float t)
            {
                float3 c = (_BoxMin.xyz + _BoxMax.xyz) * 0.5;
                float3 q = (p - c) / _NoiseScale;
                q.y -= t * _Rise / _NoiseScale;
                float ang = (p.y - _BoxMin.y) * _Swirl * 1.3 + sin(t * 0.07) * _Swirl;
                float2 cs = float2(cos(ang), sin(ang));
                q.xz = float2(q.x * cs.x - q.z * cs.y, q.x * cs.y + q.z * cs.x);
                return q;
            }

            float2 Levels()
            {
                float2 lag = SwitchLagAt(_Time.y);
                #if defined(_SHAPE_SHOWER)
                    return lag;
                #else
                    return float2(lerp(_Base, 1.0, lag.y), lag.x);
                #endif
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float2 lv = Levels();
                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.wp = wp;
                o.nk = float4(normalize(mul((float3x3)unity_ObjectToWorld, v.normal)), v.uv.x);
                o.lv = lv;
                float3 V = normalize(_WorldSpaceCameraPos - wp);
                // isotropic scatter = the average radiance (the SH's constant term), forward scatter = what lies behind;
                // the average from the VRC Light Volumes, or with _LightVolumes off from the renderer's light probe
                float3 L0, L1r, L1g, L1b;
                LightVolumeSH(wp, L0, L1r, L1g, L1b);
                half3 avg = max(L0, 0.0);
                if (_LightVolumes < 0.5) avg = ShadeSH9(half4(0, 0, 0, 1));
                half4 back = UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, -V, 5.0);
                half3 lit = avg * _Ambient + min(DecodeHDR(back, unity_SpecCube0_HDR), 4.0) * _Forward;
                o.light = _Color.rgb * lerp(lit, dot(lit, half3(0.2126, 0.7152, 0.0722)), _Desaturate);
                #if !defined(_SHAPE_SHOWER)
                    // the water and its LED ring light the steam from below, more so when the jets churn it up
                    o.light += _BelowColor.rgb * exp(-max(wp.y - _Source.y, 0.0) / _BelowHeight) * (0.6 + 0.4 * lv.y);
                #endif
                o.pos = UnityWorldToClipPos(wp);
                o.spos = ComputeScreenPos(o.pos);
                #if defined(_SHAPE_SHOWER)
                    float vis = max(lv.x, lv.y);
                #else
                    float vis = lv.x;
                #endif
                if (vis < 0.002) o.pos = float4(0, 0, 0, 1);     // cleared: every sheet collapses, nothing is drawn
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            // the rising, swirling pattern: x billows, y wisps (both 0..1). The coarse octave warps it (turbulence), per
            // pixel: interpolated over the mesh cells it would bend the wisps along the triangle edges
            float2 Pattern(float3 p)
            {
                float3 q = NoiseSpace(p, _Time.y);
                q += (tex3Dlod(_NoiseTex, float4(q * 0.41 + float3(0.13, -_Time.y * 0.013, 0.57), 0)).rgb - 0.5) * _Warp;
                q.y /= _Stretch;
                // one lookup: R the base octave, B the texture's own finer octave as the detail,
                // G breaks the billows up, A (cells) the wisps
                float4 n = tex3D(_NoiseTex, q);
                float base = n.r * 0.72 + n.b * 0.28;
                float billow = smoothstep(0.62 - _Coverage * 0.5, 0.86 - _Coverage * 0.5, base) * (0.55 + 0.45 * n.g);
                float ridge = 1.0 - abs(base - 0.5) * 2.0;
                float wisp = smoothstep(1.0 - _WispWidth, 1.0, ridge) * smoothstep(0.2, 0.65, n.a);
                return float2(billow, wisp);
            }

            // the mean of exp(-h / H) over the stretch of the view ray a vertical sheet stands for: from the sheet away from
            // the eye, len long, falling vy per metre (vy > 0 looking down), nothing below the water (h = 0)
            float RayMeanExp(float h, float vy, float len, float H)
            {
                float u = vy > 1e-4 ? min(len, h / vy) : len;
                float a = vy * u / H;
                float e0 = exp(-h / H);
                float m = abs(a) > 1e-3 ? (exp(a - h / H) - e0) / a : e0 * (1.0 + 0.5 * a);
                return m * u / max(len, 1e-4);
            }

            float BoxFade(float3 p)
            {
                float3 d = min(p - _BoxMin.xyz, _BoxMax.xyz - p);
                float3 f = saturate(d / _EdgeFade);
                return f.x * f.y * f.z;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 p = i.wp;
                float3 Vv = _WorldSpaceCameraPos - p;
                float dist = length(Vv);
                float3 V = Vv / dist;
                // this sheet's share of the optical depth: its slab's path (thickness / |cos|) times its family's share
                float3 av = abs(V);
                float ck = abs(dot(V, i.nk.xyz));
                float w;
                bool rayMean = _SheetStep.y > 0.0 && abs(i.nk.y) < 0.5;
                [branch] if (_SheetStep.y > 0.0)
                {
                    // shares by how densely the ray crosses each family, (|cos| / spacing)^w, so the sheets show no grid:
                    // the families a ray crosses sparsely, whose single sheets would show, give way to the ones it crosses
                    // densely
                    float pw = _SheetStep.w > 0.0 ? _SheetStep.w : 4.0;
                    float3 q = pow(av / _SheetStep.xyz, pw);
                    float qk = pow(ck / dot(abs(i.nk.xyz), _SheetStep.xyz), pw);
                    w = qk / max(dot(q, 1.0), 1e-6) / max(ck, 1e-3) * i.nk.w;
                }
                else
                {
                    // |cos| with the view, faded edge-on, normalised over the families (sum of f_k cos^2 = 1)
                    float3 f = smoothstep(0.08, 0.3, av);
                    float F = max(dot(f, av * av), 1e-3);
                    w = ck * smoothstep(0.08, 0.3, ck) / F * i.nk.w;
                }
                // fade near the camera (a sheet at the eye covers the screen) and at the box: leave early
                w *= saturate((dist - _NearFade * 0.25) / _NearFade) * BoxFade(p);
                if (w < 1e-4) discard;

                // the shape first (cheap), the noise only where the shape leaves anything to draw
                #if defined(_SHAPE_SHOWER)
                    float fast = i.lv.x, slow = i.lv.y;
                    float fy = p.y - _Levels.x;                         // above the floor
                    float cy = _Levels.y - p.y;                         // below the ceiling
                    float headH = _Source.y - _Levels.x;
                    float r2 = dot(p.xz - _Source.xz, p.xz - _Source.xz);
                    // the column: steam round the falling water, and off the floor where it lands
                    float column = exp(-r2 / (_Column * _Column)) * smoothstep(0.0, 0.25, fy) * (1.0 - smoothstep(headH * 0.8, headH + 0.4, fy));
                    float splash = exp(-fy / 0.3) * exp(-r2 / (_Column * _Column));
                    float nearK = fast * _ColumnAmount;
                    // the zone fills from the ceiling down as the slow level rises, a haze spreads under the ceiling
                    float2 zc = (_Rect.xy + _Rect.zw) * 0.5, zh = (_Rect.zw - _Rect.xy) * 0.5;
                    float2 zq = abs(p.xz - zc) - zh;
                    float zsd = length(max(zq, 0.0)) + min(max(zq.x, zq.y), 0.0);
                    float zone = 1.0 - smoothstep(-0.15, 0.2, zsd);
                    float front = lerp(_Levels.y, _Levels.x + 0.5, slow);
                    float fill = zone * smoothstep(front - 0.5, front + 0.4, p.y) * _FillAmount * slow;
                    float hazeT = lerp(0.06, 0.4, slow);
                    float haze = exp(-max(cy, 0.0) / hazeT) * (1.0 - smoothstep(0.0, 0.15 + slow * _HazeSpread, zsd)) * _HazeAmount * slow;
                    float bound = _Density * (nearK * (column + splash * 0.8) + fill + haze);
                    if (bound * w < 2e-3) discard;                     // under 0.2 % opacity: nothing to draw
                // soft contact with the scene through the depth texture (_SOFT_CONTACT; after the shape: empty space
                // never fetches the depth); without it the steam meets nothing
                float sceneZ = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(i.spos)));
                #if defined(_SOFT_CONTACT)
                if (DEPTH_OFF) sceneZ = 1e9;
                #else
                sceneZ = 1e9;
                #endif
                w *= saturate((sceneZ - i.spos.w) / _SoftDepth);
                    float2 pat = Pattern(p);
                    float wisps = lerp(pat.x, pat.y, _Wisp);
                    float density = _Density * (nearK * (column * wisps + splash * pat.x * 0.8) + fill * pat.x + haze * lerp(0.4, 1.0, pat.x));
                #else
                    float level = i.lv.x, agit = i.lv.y;
                    float h = p.y - _Source.y;                          // above the water
                    float H = _BoxMax.y - _Source.y;
                    float sd = SpaRoundRect(p.xz, _Rect, _Radius) - h * _Spread;
                    float env = _Density * level * (1.0 - smoothstep(-_EdgeSoft * 1.15, _EdgeSoft * 0.85, sd - _EdgeOffset)) * (1.0 - smoothstep(H * 0.5, H * 0.97, h));
                    float mist, lift;
                    [branch] if (rayMean)
                    {
                        // a vertical sheet takes the mean of the height profiles over its stretch of the ray, ended by the
                        // water: its share goes to nothing where its foot meets the water instead of drawing a line there
                        float len = i.nk.w / max(ck, 1e-3);
                        mist = RayMeanExp(h, V.y, len, _MistHeight);
                        lift = RayMeanExp(h, V.y, len, _WispHeight);
                    }
                    else
                    {
                        mist = exp(-max(h, 0.0) / _MistHeight);
                        lift = exp(-max(h, 0.0) / _WispHeight);
                    }
                    mist *= _MistAmount;
                    lift *= smoothstep(0.0, 0.03, h) * (1.0 + agit * 0.6);
                    if (env * (mist + lift) * w < 2e-3) discard;
                // soft contact with the scene through the depth texture (_SOFT_CONTACT; after the shape: empty space
                // never fetches the depth); without it the steam meets nothing
                float sceneZ = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(i.spos)));
                #if defined(_SOFT_CONTACT)
                if (DEPTH_OFF) sceneZ = 1e9;
                #else
                sceneZ = 1e9;
                #endif
                w *= saturate((sceneZ - i.spos.w) / _SoftDepth);
                    float2 pat = Pattern(p);
                    float density = env * (mist * lerp(0.45, 1.0, pat.x) + lift * lerp(pat.x, pat.y, _Wisp));
                #endif
                float a = 1.0 - exp(-density * w);
                if (a < 0.0005) discard;
                fixed4 c = fixed4(i.light * a, a);
                UNITY_APPLY_FOG_COLOR(i.fogCoord, c, fixed4(unity_FogColor.rgb * a, a));
                return c;
            }
            ENDCG
        }
    }
    Fallback Off
}
