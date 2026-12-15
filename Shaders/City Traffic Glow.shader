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

Shader "OTT Labs/City Traffic Glow"
{
    // Lights of the flying traffic (submesh 1 of City Traffic.asset), additive. Sprites (kinds 0-5, 8) are camera-facing
    // quads around the light, expanded in view space: never smaller than _MinPixels (their energy spread so far traffic
    // reads as fine light streams, not as blobs), stretched into a short trail along the direction of motion, head
    // lights brighter when the car points at the viewer and tail lights when it points away. Kinds: 0 head, 1 tail,
    // 2 steady (taxi sign, markers, underglow halo), 3 navigation blink, 4 strobe, 5 police red / blue, 8 thruster.
    // Beams (6 head light cones, 7 the blimp's sweeping searchlights) are crossed quads in the vehicle's space, soft
    // across and along, with rain streaks in them; head light beams only near the viewer.
    //
    // Two draws around the fog sheets (2026-10-02, user: "the traffic lights and lanes are drawn behind the fog"): an
    // alpha sheet drawn after a light blends over it even from behind, and the Fog Sea slab (y -14..-3) lies right under
    // the eye-level lanes (it took 20-23 % of the cars' light there). The City Traffic renderer carries this shader twice
    // on its glow submesh (a third material renders the last submesh again): City Traffic Glow (_SeaSplit.x -1, queue
    // 2983, before the sea) draws the share of each car's light that the slab hides from the camera, City Traffic Glow
    // Above (_SeaSplit.x 1, queue 2988, after the City Fog and the wisps) the rest. The share is the part of the slab
    // between the camera and the car: 0 on the camera's side, 1 beyond it, linear through it, one value per car (fr.p),
    // so a car is drawn whole by one draw (a degenerate quad in the other) except while it crosses the slab. Cars below
    // the sea (climbs, loops) keep the sea sheet over them exactly as before.
    // Each vehicle's lane data lives in _VDData (the build binds the mesh asset's lane texture; uv1.x = the vehicle's index).

    Properties
    {
        [NoScaleOffset] _VDData ("Lane Data (bound by the Vertex Drive build)", 2D) = "black" {}
        _Gain       ("Brightness", Range(0, 8)) = 2.2
        _MinPixels  ("Minimum Size (pixels)", Range(0.5, 6)) = 1.8
        _Floor      ("Far Brightness Floor", Range(0, 1)) = 0.16
        _Trail      ("Motion Trail (s)", Range(0, 0.3)) = 0.06
        _BeamGain   ("Beam Brightness", Range(0, 4)) = 1.0
        _BeamRange  ("Head Light Beam Range (m)", Float) = 260
        _TimeOffset ("Time Offset (s, preview)", Float) = 0
        _TimeOverride ("Time Override (s, > 0 freezes the traffic, preview)", Float) = 0
        _TrafficDensity ("Traffic Density (share of vehicles shown; Apartment OS overrides)", Range(0, 1)) = 0.7
        _SeaSplit   ("Sea Split (x: 0 one draw, -1 the share behind the Fog Sea, 1 the rest; y slab top, z bottom)", Vector) = (0, -3, -14, 0)
        [Header(Haze and fog deck as the City Tower)]
        _HazeRange  ("Haze Range (m)", Float) = 850
        _HazeNear   ("Haze Near Range (m)", Float) = 1400
        _LightReach ("Light Reach (x range)", Range(1, 4)) = 1.4
        _SeaLevel   ("Fog Sea Level", Float) = -6
        _SeaDepth   ("Fog Sea Depth (m)", Float) = 90
        [NoScaleOffset] _BreakTex ("Noise (RainCloudNoise): fog breaks and rain in the beams", 2D) = "gray" {}
        _Break      ("Breaks (tile m, threshold, softness, drift m/s)", Vector) = (300, 0.55, 0.06, 1.2)
        _BreakWind  ("Break Wind (xz)", Vector) = (0.35, 0, 0.15, 0)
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
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-17" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"
            #include "CityDepths.cginc"
            #include "CityTraffic.cginc"

            float _Gain, _MinPixels, _Floor, _Trail, _BeamGain, _BeamRange, _TimeOffset, _TimeOverride;
            float _HazeRange, _HazeNear, _LightReach, _SeaLevel, _SeaDepth;
            float4 _SeaSplit;
            #define RB_VERTEX
            #include "RainBands.cginc"      // band transmittance along the ray (drawn after the rings)

            // this draw's share of a light at height y: the part of the Fog Sea slab between the camera and the light is
            // drawn before the sheet (veiled by it), the rest after the fog sheets
            float seaShare(float y)
            {
                if (abs(_SeaSplit.x) < 0.5) return 1.0;
                float h = max(_SeaSplit.y - _SeaSplit.z, 1e-3);
                float behind = abs(saturate((_SeaSplit.y - _WorldSpaceCameraPos.y) / h) - saturate((_SeaSplit.y - y) / h));
                return _SeaSplit.x < 0.0 ? behind : 1.0 - behind;
            }

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;       // the light's anchor (beams)
                float4 color  : COLOR;
                float4 uv0    : TEXCOORD0;    // kind, corner / side, corner / along, size
                float vid     : TEXCOORD1;    // the vehicle's index into _VDData (lane A, B, C, S)
                float4 uv4    : TEXCOORD4;    // facing, blink phase, beam length
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos  : SV_POSITION;
                float4 uv   : TEXCOORD0;      // xy corner or (side, along), z kind, w beam flag
                float3 col  : TEXCOORD1;      // colour x intensity (haze, blink and lane fade applied)
                float3 wp   : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float fade(float3 wp, float dist)
            {
                float hzL = 1.0 - exp(-dist / (_HazeNear * _LightReach) - pow(dist / (_HazeRange * _LightReach), 2.0) * 3.0);
                float depth = saturate((_SeaLevel - wp.y) / _SeaDepth);
                float seaL = (1.0 - exp(-pow(depth * 0.7, 2.0) * 4.0)) * (1.0 - fogBreakOnRay(wp, _SeaLevel));
                return (1.0 - hzL) * (1.0 - seaL) * rbTransmittance(_WorldSpaceCameraPos, wp);   // veiled only by rings in front
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float t = trafficTime(_TimeOverride, _TimeOffset);
                [branch] if (trafficOn(v.uv4.w) < 0.5)                  // thinned out: before the lane and frame maths (2026-10-31)
                {
                    o.pos = float4(0.0, 0.0, 0.0, 1.0);
                    return o;
                }
                float4 A, B, C, S;
                vdLane(v.vid, A, B, C, S);
                CarFrame fr = carFrame(A, B, C, S, t);
                float share = seaShare(fr.p.y);
                if (share < 1e-3)
                {
                    o.pos = float4(0.0, 0.0, 0.0, 1.0);    // thinned out by the density or the other draw's: a degenerate quad
                    return o;
                }
                float kind = v.uv0.x;
                float seed = C.w;
                float inten = v.color.a * fr.fade * share;
                if (kind < 0.5 || (kind > 5.5 && kind < 6.5) || kind > 7.5) inten *= 1.0 - fr.park;   // parked (lane type 4): head
                else if (kind > 0.5 && kind < 1.5) inten *= lerp(1.0, 0.3, fr.park);                   // lights, beams, thrust off, tail dim

                if (kind > 5.5 && kind < 7.5)
                {
                    // beams: geometry in the vehicle's space; the searchlights sweep around their anchor
                    float3 lp = v.vertex.xyz;
                    if (kind > 6.5)
                    {
                        float a = 0.6 * sin(t * trafficOmega(0.21) + v.uv4.y * 6.2831853 + seed * 10.0);
                        float3 d = lp - v.normal;
                        lp = v.normal + float3(d.x * cos(a) + d.z * sin(a), d.y, -d.x * sin(a) + d.z * cos(a));
                    }
                    float3 wp = carPoint(fr, lp);
                    float dist = distance(wp, _WorldSpaceCameraPos);
                    float near = kind < 6.5 ? 1.0 - smoothstep(_BeamRange * 0.6, _BeamRange, dist) : 1.0;
                    o.pos = UnityWorldToClipPos(wp);
                    o.uv = float4(v.uv0.yz, kind, 1.0);
                    o.col = v.color.rgb * inten * _BeamGain * near * fade(wp, dist);
                    o.wp = wp;
                    return o;
                }

                float3 c = carPoint(fr, v.vertex.xyz);
                float3 cv = mul(UNITY_MATRIX_V, float4(c, 1.0)).xyz;
                float dist = max(-cv.z, 0.01);
                float pxm = 2.0 * dist / (unity_CameraProjection._m11 * _ScreenParams.y);
                float size = v.uv0.w;
                float sz = max(size, _MinPixels * pxm);
                float kE = max(size * size / (sz * sz), _Floor);
                // motion trail along the screen direction of travel, the light at its front
                float3 fv = mul((float3x3)UNITY_MATRIX_V, fr.f);
                float ml = length(fv.xy);
                float2 md = ml > 1e-4 ? fv.xy / ml : float2(1, 0);
                float2 mp = float2(-md.y, md.x);
                float stretch = min(1.0 + fr.spd * _Trail * ml / sz, 5.0);
                float2 off = (v.uv0.y * md * stretch + v.uv0.z * mp) * sz - md * (stretch - 1.0) * sz;
                cv.xy += off;
                o.pos = mul(UNITY_MATRIX_P, float4(cv, 1.0));
                // facing: head lights toward the viewer, tail lights away
                float3 toCam = normalize(_WorldSpaceCameraPos - c);
                float facing = v.uv4.x;
                float dirK = facing > 0.5 ? pow(saturate(dot(fr.f, toCam)), 2.0) : (facing < -0.5 ? pow(saturate(dot(-fr.f, toCam)), 2.0) : 1.0);
                float dirMul = abs(facing) > 0.5 ? 0.3 + 1.2 * dirK : 1.0;
                if (kind > 0.5 && kind < 1.5) dirMul *= 1.0 + 1.6 * fr.brake;   // brake lights while braking / standing
                // blinking
                float ph = v.uv4.y + seed;
                float on = 1.0;
                if (kind > 2.5 && kind < 3.5) on = 0.06 + 0.94 * step(frac(t * 0.9 + ph), 0.14);
                else if (kind > 3.5 && kind < 4.5) { float s = frac(t / 1.6 + ph); on = step(s, 0.04) + step(0.12, s) * step(s, 0.16); }
                else if (kind > 4.5 && kind < 5.5) on = 0.05 + 0.95 * step(frac(t * 2.2 + ph), 0.5);
                else if (kind > 7.5) on = 0.8 + 0.2 * sin(t * trafficOmega(31.0) + seed * 40.0);
                o.uv = float4(v.uv0.yz, kind, 0.0);
                o.col = v.color.rgb * inten * kE * dirMul * on * _Gain * fade(c, dist);
                o.wp = c;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                if (i.uv.w > 0.5)
                {
                    float side = abs(i.uv.x), along = i.uv.y;
                    float a = pow(saturate(1.0 - side), 2.0) * pow(saturate(1.0 - along), 1.3) * smoothstep(0.0, 0.04, along);
                    float rain = tex2D(_BreakTex, float2(i.wp.x * 0.07 + i.wp.z * 0.05, i.wp.y * 0.02 + _Time.y * 0.9)).a;
                    return fixed4(i.col * a * (0.55 + 0.9 * rain), 1.0);
                }
                float d2 = dot(i.uv.xy, i.uv.xy);
                float a = (exp(-d2 * 7.0) + 0.08 * exp(-d2 * 1.6)) * saturate(1.0 - d2);
                return fixed4(i.col * a, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
