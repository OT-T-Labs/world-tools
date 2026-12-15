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

Shader "OTT Labs/City Hologram"
{
    // The city's commercial holograms (CityHologramGenerator.cs builds the meshes, one object per advert under
    // City/Holograms). Additive light, no depth write: every part is a projection, so back faces add to the glow.
    // The meshes are stored in their rest pose; the vertex shader animates them in object space (the object can be
    // moved, turned and scaled freely):
    //   uv1.x anim  0 static
    //               1 turn around an axis through (0, uv2.w, 0): uv2.xyz axis, uv1.y rad/s, uv1.z phase
    //               2 koi: position.x = metres along the fish (uv2.y = its length); it swims a circle of radius uv1.z
    //                 at height uv1.w, body bending along the circle, tail wave (the cross-sections turn with the wave's
    //                 slope); paired fins (uv2.x = stroke in rad > 0) swing about their root line (uv2.zw = root y, z),
    //                 so the root stays in the body; soft fin edges (uv2.x < 0 = -amplitude m, uv2.z = phase) ripple
    //                 sideways; uv1.y = phase
    //               3 lotus petal: turns around its hinge (uv2.xyz = pivot, uv2.w = the azimuth of the petal: the axis
    //                 is horizontal, across it) between closed and open (uv1.w = closing angle, uv1.z = delay in bloom
    //                 periods: 0.5 = a bud that opens while the flower sleeps; uv1.y = curl: the tip, uv0.y = 1, turns
    //                 that share further than the base), breathes a little while open, dims to 60 % as a bud (all
    //                 its petals lie over each other), then the whole plant turns
    //                 about the y axis at LOTUS_SPIN (anim 1 parts with that rate turn with it: pads, stalks)
    //               4 equaliser bar: top vertices (uv2.x = 1) rise with a beat-driven level of bar uv1.y; with the vault
    //                 lights' AUDIO on (the global _UdonHoloSpectrum, CyrusStringLights.StringLights) and AudioLink
    //                 running, the real spectrum of the video wall instead (2026-11-05, the user's easter egg: "make the
    //                 static FM holo logo show a real spectrogram instead of the animated one"): bar i = ten DFT bins
    //                 (5/12 octave) from 39 Hz, bar 19 ends at 12.5 kHz
    //   uv0 = (u, v, part, aux); parts (fragment):
    //     0 shell   rim-lit volume (fish, strands, petals, bars), pattern by uv and aux: 1 the old koi patches, 2 bar
    //               segments, 3.x koi skin (uv = scale coordinates along / around, KOI_ROWS around the body: a net of
    //               scale edges with a glint running over it; the fraction = scale strength, 0 on the head), 4.x the
    //               same as a kohaku (white skin, the vertex colour in patches on the back), 5 fin membrane (u = ray
    //               coordinate, v = root -> tip: glowing rays, a bright outer edge; also the lotus stamens);
    //               Docs/City/koi_gen.py; 6 lotus petal (u = -1 .. 1 across, v = base -> tip: a thin membrane, veins
    //               fanning from the base, the margin as a bright line, a pulse of light running to the tip), 7 lily pad
    //               (u = vein coordinate around, v = centre -> rim: radial veins, a bright rim); Docs/City/lotus_gen.py.
    //               A triangle never mixes two aux classes (the value is interpolated).
    //     1 sheet   texture _Logo (alpha = coverage), e.g. the OT&T logo slices
    //     2 beam    projector light cone from the emitter: soft across (facing), fading upwards, rising motes
    //     3 band    brand ticker ring: sign atlas cell _Brand repeated around (u), scrolling
    //     4 grid    wire globe (latitude / longitude lines from uv)
    //     5 emitter glowing ring with running dashes
    //     6 disc    record: grooves, label, a fixed glint
    //     7 screen  holo advert: cycles through the sign atlas brands with glitch cuts
    //     8 water   pond surface (uv = metres from the centre, aux = its radius): ripple rings running outward
    // Look: _Tint x vertex colour; world-height scanlines, a rising sweep, flicker with rare dropouts, glitch tears
    // (vertex bands jump sideways for a frame), the city's haze and fog deck like the traffic lights.
    // _MERGED (2026-10-02, draw calls): every hologram in ONE mesh (CityHologramGenerator.Merge): positions stay in each
    // hologram's object space, uv3..uv5 = the rows of its localToWorld matrix, uv6 = (_Tint as the shader sees it
    // (linear), _Gain), uv7 = (_Brand, _Seed, _Fill, _Rim); _ScreenCycle.y = _Seed x 16 (as Build sets it). Additive and
    // ZWrite Off, so one draw in any order equals the nine.

    Properties
    {
        _Tint       ("Tint", Color) = (1, 1, 1, 1)
        _Gain       ("Brightness", Range(0, 8)) = 1.5
        _Fill       ("Volume Fill", Range(0, 1)) = 0.22
        _Rim        ("Rim", Range(0, 4)) = 1.4
        _RimPower   ("Rim Power", Range(0.5, 6)) = 2.2
        _Scan       ("Scanlines (lines/m, speed, strength, sweep period s)", Vector) = (1.6, 2.0, 0.35, 7)
        _Flicker    ("Flicker", Range(0, 1)) = 0.3
        _Glitch     ("Glitch", Range(0, 1)) = 0.35
        _BeamGain   ("Projector Beam", Range(0, 1)) = 0.16
        _AnimSpeed  ("Animation Speed", Range(0, 3)) = 1
        _KoiSpeed   ("Koi Swim Speed (m/s)", Float) = 2.6
        _Bloom      ("Lotus Bloom (period s, open share)", Vector) = (26, 0.55, 0, 0)
        _Beat       ("Equaliser (bpm, level, spread)", Vector) = (118, 0.8, 0.6, 0)
        _Spectrum   ("Real Spectrum (gain, floor)", Vector) = (2.2, 0.06, 0, 0)
        [NoScaleOffset] _Atlas ("Sign Atlas (NeonSigns)", 2D) = "black" {}
        _Cells      ("Atlas Cells (columns, rows, brand cells)", Vector) = (4, 8, 32, 0)
        _Brand      ("Brand Cell (ticker ring)", Float) = 0
        _BandRepeat ("Ticker Repeats", Float) = 6
        _ScreenCycle ("Screen Cycle (s per brand, offset)", Vector) = (7, 0, 0, 0)
        [NoScaleOffset] _Logo ("Logo (sheet parts)", 2D) = "black" {}
        _Seed       ("Seed", Float) = 0
        _TimeOverride ("Time Override (s, > 0 freezes)", Float) = 0
        [Header(Haze and fog deck as the traffic)]
        _HazeRange  ("Haze Range (m)", Float) = 850
        _HazeNear   ("Haze Near Range (m)", Float) = 1400
        _LightReach ("Light Reach (x range)", Range(1, 4)) = 1.4
        _SeaLevel   ("Fog Sea Level", Float) = -6
        _SeaDepth   ("Fog Sea Depth (m)", Float) = 90
        [NoScaleOffset] _BreakTex ("Break Noise (RainCloudNoise)", 2D) = "gray" {}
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
        Tags { "Queue" = "Transparent-12" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma shader_feature_local _MERGED
            #include "UnityCG.cginc"
            #include "CityDepths.cginc"
            #include "AudioLinkLite.cginc"

            fixed4 _Tint;
            float _BeamGain;
            float _Gain, _Fill, _Rim, _RimPower, _Flicker, _Glitch, _AnimSpeed, _KoiSpeed, _Brand, _BandRepeat, _Seed, _TimeOverride;
            float _UdonHoloSpectrum;
            float4 _Scan, _Bloom, _Beat, _Cells, _ScreenCycle, _Spectrum;
            sampler2D _Atlas, _Logo;
            float _HazeRange, _HazeNear, _LightReach, _SeaLevel, _SeaDepth;
            #define RB_VERTEX
            #include "RainBands.cginc"      // band transmittance along the ray (drawn after the rings)

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 color  : COLOR;
                float4 uv0    : TEXCOORD0;
                float4 uv1    : TEXCOORD1;
                float4 uv2    : TEXCOORD2;
            #ifdef _MERGED
                float4 m0     : TEXCOORD3;    // localToWorld rows of the vertex's hologram
                float4 m1     : TEXCOORD4;
                float4 m2     : TEXCOORD5;
                float4 hp0    : TEXCOORD6;    // tint (linear rgb), gain
                float4 hp1    : TEXCOORD7;    // brand cell, seed, fill, rim
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos  : SV_POSITION;
                float4 uv   : TEXCOORD0;      // u, v, part, aux
                float4 col  : TEXCOORD1;      // rgb, a = haze fade x flicker
                float3 wp   : TEXCOORD2;
                float3 wn   : TEXCOORD3;
                float4 loc  : TEXCOORD4;      // object-space rest position, time
                nointerpolation float4 hp0 : TEXCOORD5;   // tint (linear rgb), gain
                nointerpolation float4 hp1 : TEXCOORD6;   // brand cell, seed, fill, rim (flat: the brand cell is floored)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            #define KOI_ROWS 24.0           // scale rows around the koi (ROWS in Docs/City/koi_gen.py)
            #define LOTUS_SPIN 0.05         // rad/s of the lotus and its pond (SPIN in Docs/City/lotus_gen.py)

            float h11(float x) { return frac(sin(x * 12.9898) * 43758.5453); }

            float3 rotAxis(float3 p, float3 ax, float a)
            {
                float c = cos(a), s = sin(a);
                return p * c + cross(ax, p) * s + ax * dot(ax, p) * (1.0 - c);
            }

            float fadeHaze(float3 wp, float dist)
            {
                float hzL = 1.0 - exp(-dist / (_HazeNear * _LightReach) - pow(dist / (_HazeRange * _LightReach), 2.0) * 3.0);
                float depth = saturate((_SeaLevel - wp.y) / _SeaDepth);
                float seaL = (1.0 - exp(-pow(depth * 0.7, 2.0) * 4.0)) * (1.0 - fogBreakOnRay(wp, _SeaLevel));
                return (1.0 - hzL) * (1.0 - seaL) * rbTransmittance(_WorldSpaceCameraPos, wp);   // veiled only by rings in front
            }

            // equaliser level of bar i at time t: a kick on the beat for the low bars, busy highs, slow swells
            float eqLevel(float i, float t)
            {
                float beat = frac(t * _Beat.x / 60.0);
                float kick = exp(-beat * 7.0) * saturate(1.2 - i * 0.08);
                float mids = 0.5 + 0.5 * sin(t * (2.3 + i * 0.37) + i * 1.7) * sin(t * (0.7 + i * 0.11));
                float hats = step(0.5, frac(t * _Beat.x / 30.0 + i * 0.13)) * saturate(i * 0.07) * 0.5;
                return saturate(0.15 + _Beat.y * (0.55 * kick + 0.35 * mids + hats) * (1.0 - _Beat.z * 0.3 * sin(i + t * 0.2)));
            }

            // the bar's level: the real spectrum while the global flag is on and AudioLink runs, the made-up one otherwise
            float barLevel(float i, float t)
            {
                if (_UdonHoloSpectrum < 0.5 || !alAvailable()) return eqLevel(i, t);
                float b0 = 36.0 + i * 10.0, m = 0.0;
                for (int k = 0; k < 5; k++) m += alDft(b0 + k * 2.0 + 0.5);
                return saturate(_Spectrum.y + 1.0 - exp(-m * 0.2 * _Spectrum.x));
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            #ifdef _MERGED
                float4 hp0 = v.hp0, hp1 = v.hp1;
            #else
                float4 hp0 = float4(_Tint.rgb, _Gain), hp1 = float4(_Brand, _Seed, _Fill, _Rim);
            #endif
                float seed = hp1.y;
                float tr = _TimeOverride > 0.0 ? _TimeOverride : _Time.y;
                float t = tr * _AnimSpeed + seed * 17.0;
                float3 p = v.vertex.xyz, n = v.normal;
                float anim = v.uv1.x, dimK = 1.0;
                if (anim > 0.5 && anim < 1.5)
                {
                    float3 ax = normalize(v.uv2.xyz);
                    float3 piv = float3(0.0, v.uv2.w, 0.0);
                    float a = t * v.uv1.y + v.uv1.z;
                    p = piv + rotAxis(p - piv, ax, a);
                    n = rotAxis(n, ax, a);
                }
                else if (anim > 1.5 && anim < 2.5)
                {
                    // koi: along-coordinate a = p.x (0 at the nose); the head leads along the circle
                    float along = p.x, R = v.uv1.z;
                    float th = t * _KoiSpeed / R + v.uv1.y - along / R;
                    float3 T = float3(-sin(th), 0.0, cos(th)), N = float3(cos(th), 0.0, sin(th));
                    float L = max(v.uv2.y, 1.0);                                      // body length
                    float kw = 6.2831853 / (0.95 * L), wph = kw * along - t * 2.4 + v.uv1.y;
                    float env = 0.16 * L * pow(saturate(along / L), 1.6);
                    float wave = env * sin(wph);
                    float slope = env * kw * cos(wph) + 0.256 * pow(saturate(along / L), 0.6) * step(along, L) * sin(wph);
                    if (v.uv2.x > 0.0)
                    {
                        // a paired fin strokes about its root line (uv2.zw = root y, z; uv2.x = amplitude in rad): the root
                        // stays in the body, only the blade swings; the two sides mirror each other (2026-10-14)
                        float sw = v.uv2.x * sin(t * 1.4 + v.uv1.y * 3.0) * sign(v.uv2.w);
                        float cs = cos(sw), sn = sin(sw);
                        float2 d = p.yz - v.uv2.zw;
                        p.yz = v.uv2.zw + float2(cs * d.x - sn * d.y, sn * d.x + cs * d.y);
                        n.yz = float2(cs * n.y - sn * n.z, sn * n.y + cs * n.z);
                    }
                    else if (v.uv2.x < 0.0) p.z -= v.uv2.x * sin(v.uv2.z - t * 3.2 + v.uv1.y);   // soft fin edge
                    float bob = 0.9 * sin(t * 0.31 + v.uv1.y * 2.0 - along * 0.04);
                    float3 c = float3(R * cos(th), v.uv1.w + bob, R * sin(th));
                    // the cross-section stands across the waving centreline, not across the circle (2026-11-16)
                    float3 nb = normalize(N + T * slope), tb = normalize(N * slope - T);
                    p = c + N * wave + nb * p.z + float3(0.0, p.y, 0.0);
                    n = normalize(tb * n.x + float3(0, 1, 0) * n.y + nb * n.z);   // x runs nose -> tail
                }
                else if (anim > 2.5 && anim < 3.5)
                {
                    // lotus petal: open / close around its hinge, then the whole plant turns
                    float3 piv = v.uv2.xyz;
                    float3 ax = float3(-sin(v.uv2.w), 0.0, cos(v.uv2.w));
                    float ph = frac(t / _Bloom.x - v.uv1.z);
                    float open = smoothstep(0.0, 0.3, ph) * (1.0 - smoothstep(_Bloom.y, _Bloom.y + 0.3, ph));
                    float a = (1.0 - open) * v.uv1.w * (1.0 + v.uv1.y * (2.0 * v.uv0.y - 1.0));   // rest = open, + closes
                    a += open * 0.03 * sin(t * 0.8 + v.uv2.w * 3.0 + v.uv1.z * 40.0) * step(0.001, v.uv1.w);
                    dimK = lerp(1.0, lerp(0.6, 1.0, open), step(0.001, v.uv1.w));     // the bud: every petal over the others
                    p = piv + rotAxis(p - piv, ax, a);
                    n = rotAxis(n, ax, a);
                    float sp = t * LOTUS_SPIN;
                    p = rotAxis(p, float3(0, 1, 0), sp);
                    n = rotAxis(n, float3(0, 1, 0), sp);
                }
                else if (anim > 3.5 && anim < 4.5)
                {
                    if (v.uv2.x > 0.5) p.y += v.uv2.y * barLevel(v.uv1.y, t);
                }
                // glitch tears: rare horizontal bands jump sideways for a moment
                float gt = floor(tr * 9.0);
                float band = floor(p.y * 0.35 + h11(gt) * 7.0);
                float tear = step(1.0 - 0.06 * _Glitch, h11(band * 3.1 + gt * 0.71 + seed));
                p.x += tear * (h11(band + gt) - 0.5) * 3.0 * _Glitch;

            #ifdef _MERGED
                float3 wp = float3(dot(v.m0, float4(p, 1.0)), dot(v.m1, float4(p, 1.0)), dot(v.m2, float4(p, 1.0)));
                float3 wn = float3(dot(v.m0.xyz, n), dot(v.m1.xyz, n), dot(v.m2.xyz, n));
            #else
                float3 wp = mul(unity_ObjectToWorld, float4(p, 1.0)).xyz;
                float3 wn = mul((float3x3)unity_ObjectToWorld, n);
            #endif
                o.pos = UnityWorldToClipPos(wp);
                o.wp = wp;
                o.wn = normalize(wn);
                o.uv = v.uv0;
                // flicker: a slight shimmer, rare dropouts
                float fl = 1.0 - _Flicker * (0.15 * h11(floor(tr * 24.0) + seed) + 0.75 * step(0.985, h11(floor(tr * 6.0) * 1.3 + seed)));
                float dist = distance(wp, _WorldSpaceCameraPos);
                o.col = float4(v.color.rgb * (v.color.a * dimK) * hp0.rgb * hp0.a, fadeHaze(wp, dist) * fl);
                o.loc = float4(v.vertex.xyz, tr);
                o.hp0 = hp0;
                o.hp1 = hp1;
                return o;
            }

            float3 atlasCell(float cell, float2 uv, float lod)
            {
                float cx = fmod(cell, _Cells.x), cy = floor(cell / _Cells.x);
                float2 a = float2((cx + uv.x) / _Cells.x, 1.0 - (cy + 1.0 - uv.y) / _Cells.y);
                return tex2Dlod(_Atlas, float4(a, 0, lod)).rgb;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 tint = i.hp0.rgb;
                float gain = i.hp0.a, brand = i.hp1.x, seed = i.hp1.y, fill = i.hp1.z, rimGain = i.hp1.w;
            #ifdef _MERGED
                float screenOffset = seed * 16.0;
            #else
                float screenOffset = _ScreenCycle.y;
            #endif
                float t = i.loc.w;
                float part = i.uv.z;
                float3 v = normalize(_WorldSpaceCameraPos - i.wp);
                float nv = dot(normalize(i.wn), v);
                float ndv = abs(nv);
                float front = nv > 0.0 ? 1.0 : 0.0;                                     // the side the normal points to
                float dist = distance(i.wp, _WorldSpaceCameraPos);
                float pxm = 2.0 * dist / (unity_CameraProjection._m11 * _ScreenParams.y);
                float lod = clamp(log2(pxm * 60.0), 0.0, 6.0);
                // world scanlines and a rising sweep through the object
                float scan = 1.0 - _Scan.z * (0.5 + 0.5 * sin((i.wp.y * _Scan.x - t * _Scan.y) * 6.2831853));
                scan = lerp(scan, 1.0 - _Scan.z * 0.5, saturate(pxm * _Scan.x * 2.0 - 0.5));      // far: the mean, no moire
                float sweep = 1.0 + 0.8 * exp(-pow((frac(i.loc.y * 0.04 - t / _Scan.w) - 0.5) * 12.0, 2.0));
                float3 c = i.col.rgb;
                float a = 0.0;

                if (part < 0.5)
                {
                    // shell: rim + fill; koi patches (aux 1) and bar segments (aux 2) from uv
                    float rim = pow(1.0 - ndv, _RimPower);
                    a = fill + rimGain * rim;
                    if (i.uv.w > 0.5 && i.uv.w < 1.5)
                    {
                        float pat = h11(floor(i.uv.x * 7.0) * 3.7 + floor(i.uv.y * 3.0) * 1.3 + seed);
                        float spots = smoothstep(0.35, 0.65, sin(i.uv.x * 9.0 + sin(i.uv.y * 5.0 + seed) * 2.0) * 0.5 + 0.5 + pat * 0.3);
                        c = lerp(c, float3(1.0, 0.97, 0.92) * length(c) * 0.75, spots);
                        a *= 0.9 + 0.3 * spots;
                    }
                    else if (i.uv.w > 1.5 && i.uv.w < 2.5)
                    {
                        a *= 0.35 + 0.65 * step(0.22, frac(i.uv.y * 14.0));                    // LED segments
                        c *= lerp(float3(1, 1, 1), float3(1.3, 0.6, 1.2), i.uv.y);
                    }
                    else if (i.uv.w > 2.5 && i.uv.w < 4.95)
                    {
                        // koi skin: scale edges as arcs on two staggered grids, open toward the tail
                        float kind = floor(i.uv.w + 0.02), sc = saturate((i.uv.w - kind) / 0.9);
                        float2 g = i.uv.xy, fg = fwidth(g);
                        float fgm = max(fg.x, fg.y);
                        float nearK = saturate(1.7 - 3.2 * fgm);                               // gone before it aliases
                        float2 ca = frac(g) - 0.5, cb = frac(g + 0.5) - 0.5;
                        float wl = 0.05 + fgm;
                        float ea = (1.0 - smoothstep(0.0, wl, abs(length(ca) - 0.5))) * step(0.0, ca.x);
                        float eb = (1.0 - smoothstep(0.0, wl, abs(length(cb) - 0.5))) * step(0.0, cb.x);
                        float net = max(ea, eb) * sc * nearK;
                        float sheen = 0.5 + 0.5 * sin(g.x * 0.55 - t * 1.6 + g.y * 0.35);      // a glint over the scales
                        if (kind > 3.5)
                        {
                            float back = sin(g.y * (6.2831853 / KOI_ROWS));                    // 1 on the back, -1 belly
                            float blot = sin(g.x * 0.42 + 1.9 * sin(g.y * 0.33 + seed * 40.0)) + 0.6 * sin(g.x * 0.19 - g.y * 0.52 + seed * 17.0);
                            float hi = smoothstep(-0.05, 0.25, blot * 0.5 + 0.3 * back - 0.05) * smoothstep(-0.35, 0.15, back);
                            c = lerp(float3(1.0, 0.96, 0.9) * length(c) * 0.62, c, hi);
                        }
                        a = a * (1.0 - 0.28 * sc * nearK) + net * (0.30 + 0.55 * sheen);
                    }
                    else if (i.uv.w > 4.95 && i.uv.w < 5.5)
                    {
                        // fin membrane: rays, the web thinner toward the tip, a bright outer edge
                        float fr = fwidth(i.uv.x);
                        float ray = 1.0 - smoothstep(0.06, 0.2 + fr, abs(frac(i.uv.x) - 0.5));
                        ray = lerp(0.3, ray, saturate(1.7 - 3.2 * fr));
                        float edge = smoothstep(0.86, 1.0, i.uv.y);
                        a = a * (0.8 - 0.35 * i.uv.y) + ray * (0.42 - 0.2 * i.uv.y) + edge * 0.45;
                    }
                    else if (i.uv.w > 5.5 && i.uv.w < 6.5)
                    {
                        // lotus petal: dozens overlap, so the membrane stays thin and the lines carry the shape
                        float x = abs(i.uv.x), fx = fwidth(i.uv.x);
                        float fv = fx * 4.0;
                        float vein = 1.0 - smoothstep(0.04, 0.1 + fv, abs(frac(x * 4.0 + 0.5) - 0.5));
                        vein *= saturate(1.7 - 3.2 * fv) * smoothstep(0.03, 0.25, i.uv.y);
                        float wm = clamp(0.05 + fx * 1.5, 0.05, 0.4);
                        float margin = smoothstep(1.0 - wm, 1.0 - wm * 0.4, x);
                        float pulse = 0.5 + 0.5 * sin(i.uv.y * 5.0 - t * 1.3);
                        a = fill * 0.5 + rimGain * rim * 0.18 + vein * (0.12 + 0.18 * pulse) + margin * 0.55;
                    }
                    else if (i.uv.w > 6.5)
                    {
                        // lily pad: radial veins, a bright rim
                        float fu = fwidth(i.uv.x), fy = fwidth(i.uv.y);
                        float vein = 1.0 - smoothstep(0.05, 0.12 + fu, abs(frac(i.uv.x) - 0.5));
                        vein *= saturate(1.7 - 3.2 * fu) * smoothstep(0.08, 0.3, i.uv.y);
                        float wr = clamp(0.05 + fy * 1.5, 0.05, 0.4);
                        a = a * 0.4 + vein * 0.3 + smoothstep(1.0 - wr, 1.0 - wr * 0.4, i.uv.y) * 0.7;
                    }
                }
                else if (part < 1.5)
                {
                    float4 tx = tex2Dlod(_Logo, float4(i.uv.xy, 0, lod));
                    c *= tx.rgb * 1.6 + 0.1;
                    a = tx.a * (0.85 + 0.15 * i.uv.w);
                }
                else if (part < 2.5)
                {
                    // beam: bright where it faces the viewer (the core), soft at its silhouette, fading upwards
                    float up = saturate(i.uv.y);
                    float motes = step(0.93, h11(floor(i.uv.x * 40.0) * 7.0 + floor(i.uv.y * 30.0 - t * 1.5)));
                    a = pow(ndv, 2.0) * (1.0 - up) * (1.0 - up) * (0.3 + 0.3 * motes) * _BeamGain;
                    sweep = 1.0;
                }
                else if (part < 3.5)
                {
                    // ticker band: the brand cell repeated around the ring, scrolling; back side dimmed
                    float u = frac(i.uv.x * _BandRepeat + t * 0.02);
                    float3 img = atlasCell(brand, float2(u, i.uv.y), lod);
                    c = img * 1.8 * (0.35 + 0.65 * tint) * gain + c * 0.06;
                    float edge = smoothstep(0.0, 0.04, i.uv.y) * smoothstep(0.0, 0.04, 1.0 - i.uv.y);
                    a = (0.25 + 0.75 * edge) * lerp(0.3, 1.0, front);
                    a *= 1.0 + 0.3 * (1.0 - edge);
                }
                else if (part < 4.5)
                {
                    // wire globe: latitude / longitude lines, soft fill toward the rim
                    float2 gu = i.uv.xy * float2(24.0, 12.0);
                    float2 dl = 0.5 - abs(frac(gu) - 0.5);                               // cells to the nearest line
                    float2 fw = clamp(fwidth(gu), 0.02, 0.25);                              // at least a pixel, clamped
                    float2 ln = 1.0 - smoothstep(fw * 0.5, fw * 1.5, dl);
                    a = max(ln.x, ln.y) * 0.9 + fill * 0.6 + pow(1.0 - ndv, 3.0) * rimGain;
                }
                else if (part < 5.5)
                {
                    float ang = i.uv.x;
                    float dash = step(0.45, frac(ang * 24.0 - t * 0.6));
                    a = (0.5 + 0.8 * dash) * (1.0 - abs(i.uv.y * 2.0 - 1.0));
                    sweep = 1.0;
                }
                else if (part < 6.5)
                {
                    // record: grooves by radius, a label with the brand colour, a glint that stays put
                    float r = length(i.uv.xy - 0.5) * 2.0;
                    float grooves = 0.6 + 0.4 * sin(r * 180.0);
                    grooves = lerp(grooves, 0.8, saturate(pxm * 40.0));
                    float label = 1.0 - smoothstep(0.3, 0.32, r);
                    float hole = smoothstep(0.03, 0.05, r);
                    float rimd = 1.0 - smoothstep(0.96, 1.0, r);
                    float glint = pow(saturate(1.0 - abs(dot(normalize(i.uv.xy - 0.5 + 1e-4), normalize(float2(0.7, 0.7))))), 30.0) * step(0.34, r);
                    a = (0.25 * grooves * (1.0 - label) + 0.8 * label + glint * 1.5) * hole * rimd;
                    c = lerp(c, c.gbr * 1.2 + 0.1, label);
                }
                else if (part < 7.5)
                {
                    // holo advert screen: brand cells with glitch cuts, a frame, scanlines
                    float period = _ScreenCycle.x;
                    float k = floor(t / period + screenOffset);
                    float ph = frac(t / period + screenOffset);
                    float cell = fmod(floor(h11(k * 1.37 + seed) * _Cells.z) + k, _Cells.z);
                    float2 uv = i.uv.xy;
                    float cut = step(ph, 0.04) + step(0.97, ph);
                    uv.x += cut * (h11(floor(uv.y * 20.0) + k) - 0.5) * 0.2;
                    float3 img = atlasCell(cell, saturate(uv), lod);
                    float frame = 1.0 - smoothstep(0.0, 0.015, min(min(i.uv.x, 1.0 - i.uv.x), min(i.uv.y, 1.0 - i.uv.y)));
                    c = img * 2.0 * gain * (1.0 - 0.6 * cut) + tint * gain * (frame * 0.8 + 0.03);
                    a = lerp(0.25, 1.0, front);
                }
                else
                {
                    // water: ripple rings run outward from the flower and fade toward the rim
                    float r = length(i.uv.xy), R = max(i.uv.w, 1.0);
                    float ring = pow(0.5 + 0.5 * sin(r * 1.7 - t * 1.4), 8.0);
                    ring = lerp(ring, 0.2, saturate(fwidth(r) * 0.85 - 0.25));                // far: the mean
                    a = (0.04 + 0.8 * ring) * smoothstep(0.0, 0.2, r / R) * pow(1.0 - saturate(r / R), 1.2);
                    sweep = 1.0;
                }
                return fixed4(c * a * scan * sweep * i.col.a, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
