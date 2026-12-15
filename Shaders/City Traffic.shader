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

Shader "OTT Labs/City Traffic"
{
    // Bodies of the flying traffic (submesh 0 of City Traffic.asset). Vertices are in the vehicle's own space; the vertex
    // shader moves every vehicle along its lane (CityTraffic.cginc). Round parts (shells, the blimp hull) carry smooth
    // vertex normals in the vehicle's space, turned with the vehicle; faces without one (zero normal: the boxes, which
    // share their eight corners) are flat shaded from screen derivatives. Parts (uv0.x): 0 paint (wet clear coat reflecting the sky), 1 glass,
    // 2 head lights, 3 tail lights, 4 underglow, 5 thrusters, 6 taxi sign, 7 police bar (red / blue), 8 amber markers,
    // 9 LED screen (the blimp: the sign atlas, cycling), 10 / 11 / 12 navigation red / green / strobe, 13 lit windows,
    // 14 dark trim, 15 rotors, 16 emergency bar (ambulance / fire tender: blinks by side like the police bar but in the
    // vertex colour; emission 0 = off duty). The city's haze and fog deck apply (the lower lanes climb out of the depths).
    // The renderer must not be static (batching would bake the vertices into world space). Each vehicle's lane data lives
    // in _VDData (the build binds the mesh asset's lane texture; the vertices carry the vehicle's index in uv1.x).
    // Skins (2026-11-14): uv0.yz = texture coordinates, uv0.w = the slice of _Skins (0 = blank; + 64 x n: the car's seed
    // picks one of n + 1 slices). rgb x 2 = detail under the car's own colour where a = 1 (panel lines, dirt), rgb = a
    // marking's own colour where a = 0 (stripes, plates, frames in the glass). CityVehicleSkins bakes the array.

    Properties
    {
        [NoScaleOffset] _VDData ("Lane Data (bound by the Vertex Drive build)", 2D) = "black" {}
        [NoScaleOffset] _SignAtlas ("Sign Atlas (blimp screens)", 2D) = "black" {}
        _SignCells  ("Sign Atlas Cells (columns, rows)", Vector) = (4, 8, 0, 0)
        _Emission   ("Light Brightness", Range(0, 6)) = 1.6
        _Coat       ("Clear Coat", Range(0, 1)) = 0.7
        _UnderLight ("City Light from Below", Color) = (0.25, 0.4, 0.42, 1)
        _TimeOffset ("Time Offset (s, preview)", Float) = 0
        _TimeOverride ("Time Override (s, > 0 freezes the traffic, preview)", Float) = 0
        _TrafficDensity ("Traffic Density (share of vehicles shown; Apartment OS overrides)", Range(0, 1)) = 0.7
        _Debug ("Debug (0 off, 1 kind, 2 part, 3 skin)", Range(0, 3)) = 0
        [Header(Skins)]
        [NoScaleOffset] _Skins ("Vehicle Skins (array: rgb detail x 2 or a marking, a = the paint's share)", 2DArray) = "" {}
        _SkinAmount ("Skins (0 = plain vertex colours)", Range(0, 1)) = 1
        _SkinWear   ("Detail Strength per Car (from, to)", Vector) = (0.75, 1.25, 0, 0)
        [Header(Haze and fog deck as the City Tower)]
        _HazeColor  ("Haze Colour", Color) = (0.145, 0.21, 0.22, 1)
        _SkyHaze    ("Haze from Skybox", Range(0, 1)) = 0.25
        _HazeRange  ("Haze Range (m)", Float) = 850
        _HazeNear   ("Haze Near Range (m)", Float) = 1400
        _LightReach ("Light Reach (x range)", Range(1, 4)) = 1.4
        _SeaLevel   ("Fog Sea Level", Float) = -6
        _SeaDepth   ("Fog Sea Depth (m)", Float) = 90
        _SeaColor   ("Fog Sea Colour", Color) = (0.17, 0.24, 0.25, 1)
        _DeepHaze   ("Haze Under the Deck", Color) = (0.045, 0.07, 0.075, 1)
        _SeaDeepen  ("Under closed fog: sea colour (0) or the deep haze (1)", Range(0, 1)) = 1
        [NoScaleOffset] _BreakTex ("Break Noise (RainCloudNoise)", 2D) = "gray" {}
        _Break      ("Breaks (tile m, threshold, softness, drift m/s)", Vector) = (300, 0.55, 0.06, 1.2)
        _BreakWind  ("Break Wind (xz)", Vector) = (0.35, 0, 0.15, 0)
    }

    SubShader
    {
        Tags { "Queue" = "Geometry+20" "RenderType" = "Opaque" "DisableBatching" = "True" }
        Cull Back

        Pass
        {
            Tags { "LightMode" = "ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"
            #include "CityDepths.cginc"
            #include "CityTraffic.cginc"

            sampler2D _SignAtlas; float4 _SignCells;
            UNITY_DECLARE_TEX2DARRAY(_Skins);
            float _SkinAmount; float4 _SkinWear;
            float _Emission, _Coat, _TimeOffset, _TimeOverride, _Debug;
            fixed4 _UnderLight, _HazeColor, _SeaColor, _DeepHaze;
            float _SeaDeepen;
            float _SkyHaze, _HazeRange, _HazeNear, _LightReach, _SeaLevel, _SeaDepth;
            uniform float _UdonLightningFlash;
            uniform float _UdonLightningAzimuth;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;        // smooth normal in the vehicle's space (zero = flat shaded)
                float4 color  : COLOR;
                float4 uv0    : TEXCOORD0;
                float vid     : TEXCOORD1;     // the vehicle's index into _VDData (lane A, B, C, S)
                float4 uv4    : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos  : SV_POSITION;
                float3 wp   : TEXCOORD0;
                float4 col  : TEXCOORD1;
                float4 part : TEXCOORD2;     // part, u, v, local x
                float4 info : TEXCOORD3;     // seed, kind, flags, brake
                float3 lp   : TEXCOORD4;     // vertex in the vehicle's own space (patterns ride along with the body)
                float3 wn   : TEXCOORD5;     // world-space smooth normal (zero on flat parts)
                float2 park : TEXCOORD6;     // x: 1 while a landing car stands parked (lane type 4); y: the skin slice
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float h11(float x) { return frac(sin(x * 12.9898) * 43758.5453); }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                // thinned out by the density: the body collapses to a point - before the lane and frame maths (2026-10-31)
                [branch] if (trafficOn(v.uv4.w) < 0.5)
                {
                    o.pos = float4(0.0, 0.0, 0.0, 1.0);
                    return o;
                }
                float4 A, B, C, S;
                vdLane(v.vid, A, B, C, S);
                CarFrame fr = carFrame(A, B, C, S, trafficTime(_TimeOverride, _TimeOffset));
                float3 wp = carPoint(fr, v.vertex.xyz);
                o.pos = UnityWorldToClipPos(wp);
                o.wp = wp;
                o.col = v.color;
                o.part = float4(v.uv0.xyz, v.vertex.x);
                o.info = float4(C.w, v.uv4.x, v.uv4.y, fr.brake);
                o.lp = v.vertex.xyz;
                o.wn = dot(v.normal, v.normal) > 0.25 ? fr.r * v.normal.x + fr.u * v.normal.y + fr.f * v.normal.z : float3(0, 0, 0);
                o.park = float2(fr.park, v.uv0.w);
                return o;
            }

            float3 sky(float3 d, float mip) { return DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, d, mip), unity_SpecCube0_HDR); }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 toF = i.wp - _WorldSpaceCameraPos;
                float dist = length(toF);
                float3 viewDir = toF / max(dist, 1e-3);
                float3 n = normalize(cross(ddy(i.wp), ddx(i.wp)));
                if (dot(n, viewDir) > 0.0) n = -n;                                   // flat face normal toward the viewer
                if (dot(i.wn, i.wn) > 0.25) n = normalize(i.wn);                     // round parts: the smooth vertex normal
                float t = trafficTime(_TimeOverride, _TimeOffset);
                float seed = i.info.x;
                int part = (int)(i.part.x + 0.5);
                // the skin: one slice per body (its far body shows the same one), a few bodies with a slice per livery
                float lay = floor(i.park.y + 0.5);
                float more = floor(lay / 64.0);
                lay += -more * 64.0 + floor(frac(seed * 7.31 + 0.137) * (more + 1.0));
                float4 sk = lerp(float4(0.5, 0.5, 0.5, 1.0), UNITY_SAMPLE_TEX2DARRAY(_Skins, float3(i.part.yz, lay)), _SkinAmount);
                float3 det = sk.rgb * 2.0;                                       // detail under the car's colour
                float mark = 1.0 - sk.a;                                         // a marking in its own colour
                if (_Debug > 0.5)
                {
                    if (_Debug > 2.5) return fixed4(lerp(det * 0.5, sk.rgb * 1.6, mark), 1.0);
                    float k = _Debug < 1.5 ? i.info.y : i.part.x;
                    return fixed4(frac(k * 0.37), frac(k * 0.71 + 0.3), frac(k * 0.13 + 0.6), 1.0);
                }
                float3 base = i.col.rgb;
                float em = i.col.a;
                if (part == 2 || part == 5) em *= 1.0 - i.park.x;                // parked: head lights and thrusters off,
                else if (part == 3) em *= lerp(1.0, 0.3, i.park.x);              // tail lights dim
                else if (part == 6 || part == 8 || part == 13) base *= det;      // lit signs, bands and windows: the skin shapes the light
                float3 worn = max(1.0 + (det - 1.0) * lerp(_SkinWear.x, _SkinWear.y, frac(seed * 13.7 + 0.31)), 0.0);   // some cars cleaner than others

                float cosv = saturate(dot(n, -viewDir));
                float fres = min(0.04 + 0.96 * pow(1.0 - cosv, 5.0), 0.5);
                float3 skyN = sky(n, 5.0);
                float3 skyR = sky(reflect(viewDir, n), 1.5);
                float3 surf = 0, light = 0;

                if (part == 0 || part == 14 || part == 15)
                {
                    float coat = (part == 0 ? _Coat : 0.25) * lerp(1.0, saturate(dot(worn, 0.3333)), 0.6 * sk.a);   // dirt and seams are dull
                    base = lerp(base * worn, sk.rgb, mark);
                    surf = base * (skyN * 1.1 + 0.012) + skyR * fres * coat;
                    surf += base * _UnderLight.rgb * saturate(-n.y) * 0.6;          // the city's light from below
                }
                else if (part == 1)
                {
                    surf = base + skyR * lerp(0.1, 0.9, fres) + float3(0.02, 0.05, 0.06) * 0.4;   // dark glass, dim dashboard
                    surf = lerp(surf, sk.rgb * (skyN * 1.1 + 0.012) + skyR * fres * 0.3, mark);   // frames and pillars drawn into the glass
                }
                else if (part == 7 || part == 16)
                {
                    float side = i.part.w < 0.0 ? 0.0 : 1.0;
                    float ph = frac(t * 2.2 + seed * 3.0);
                    float on = side < 0.5 ? step(ph, 0.5) : step(0.5, ph);
                    float3 bar = part == 7 ? lerp(float3(1.0, 0.08, 0.06), float3(0.15, 0.35, 1.0), side) : base;
                    light = bar * em * (0.08 + 0.92 * on) * (part == 16 ? 1.0 - i.park.x : 1.0);   // a landed ambulance stands dark
                    surf = 0.02;
                }
                else if (part == 9)
                {
                    // LED screen: a brand from the sign atlas, doubled across the wide screen and scrolling, as a dot matrix
                    float cellN = _SignCells.x * _SignCells.y;
                    float cell = fmod(floor(t / 9.0 + seed * 5.0), cellN);          // every commercial of the atlas
                    float2 suv = i.part.yz;
                    float u = frac(suv.x * 1.9 - t * 0.03);
                    float col = fmod(cell, _SignCells.x), row = floor(cell / _SignCells.x);
                    float2 auv = float2((col + u) / _SignCells.x, 1.0 - (row + 1.0 - suv.y) / _SignCells.y);
                    float pxm = 2.0 * dist / (unity_CameraProjection._m11 * _ScreenParams.y);
                    float3 img = tex2Dlod(_SignAtlas, float4(auv, 0, clamp(log2(pxm * 30.0), 0.0, 6.0))).rgb;
                    float2 g = frac(suv * float2(260.0, 70.0)) - 0.5;
                    float dots = lerp(0.65, 1.0 - smoothstep(0.3, 0.46, length(g)), 1.0 - smoothstep(0.02, 0.1, pxm));
                    float sweep = 1.0 + 0.25 * (1.0 - smoothstep(0.0, 0.04, abs(frac(t * 0.15) - suv.y)));
                    light = (img * 1.4 + float3(0.01, 0.02, 0.025)) * dots * sweep * em;
                    surf = 0.01;
                }
                else if (part == 10 || part == 11 || part == 12)
                {
                    float on = part == 12 ? step(frac(t / 1.6 + seed), 0.05) : step(frac(t * 0.9 + seed + (part == 11 ? 0.5 : 0.0)), 0.14);
                    light = base * em * (0.06 + 0.94 * on);
                }
                else if (part == 13)
                {
                    // cells along the body in vehicle space (world space made the pattern slide past moving buses).
                    // The seed goes in as a whole number: the interpolated per-vertex constant differs by an ulp between
                    // pixels, and the sin hash amplifies that into a per-pixel speckle that flickers like z-fighting.
                    float w = h11(floor(i.lp.z * 0.7) + step(0.0, i.lp.x) * 7.0 + floor(i.lp.y * 0.7) * 13.0 + floor(seed * 91.0 + 0.5));
                    light = base * em * (0.4 + 0.6 * step(0.25, w));
                    surf = 0.01;
                }
                else
                {
                    float flick = part == 5 ? 0.85 + 0.15 * sin(t * trafficOmega(37.0) + seed * 50.0) * sin(t * trafficOmega(23.0)) : (part == 4 ? 0.85 + 0.15 * sin(t * trafficOmega(2.0) + seed * 10.0) : 1.0);
                    if (part == 3) flick *= 1.0 + 1.4 * i.info.w;                    // brake lights while braking / standing
                    light = base * em * flick;
                    surf = base * 0.05;
                }
                float2 bdir = float2(sin(_UdonLightningAzimuth), cos(_UdonLightningAzimuth));
                surf += float3(0.8, 0.86, 1.0) * saturate(_UdonLightningFlash) * saturate(dot(normalize(n.xz + 1e-4), bdir) * 0.5 + 0.5) * 0.3;

                // the city's haze and fog deck
                float3 hazeCol = lerp(_HazeColor.rgb, sky(viewDir, 1.5), _SkyHaze);
                float hz = 1.0 - exp(-dist / _HazeNear - pow(dist / _HazeRange, 2.0) * 3.0);
                float hzL = 1.0 - exp(-dist / (_HazeNear * _LightReach) - pow(dist / (_HazeRange * _LightReach), 2.0) * 3.0);
                float v = i.wp.y;
                float depth = saturate((_SeaLevel - v) / _SeaDepth);
                float brk = fogBreakOnRay(i.wp, _SeaLevel);
                float sea = (1.0 - exp(-depth * depth * 4.0)) * (1.0 - brk);
                float seaL = (1.0 - exp(-pow(depth * 0.7, 2.0) * 4.0)) * (1.0 - brk);
                float underDeck = saturate((_SeaLevel - 12.0 - v) / 40.0);
                hazeCol = lerp(hazeCol, _DeepHaze.rgb, underDeck);
                float3 seaCol = lerp(_SeaColor.rgb, _DeepHaze.rgb, underDeck * _SeaDeepen);   // closed fog: the dark deck air deep down
                float3 c = lerp(lerp(surf, hazeCol, hz), seaCol, sea) + light * _Emission * (1.0 - hzL) * (1.0 - seaL);
                return fixed4(c, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
