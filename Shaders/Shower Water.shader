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

Shader "OTT Labs/Shower Water"
{
    // Falling water: the water of a rain shower, or with _Gravity a pour from a lip. All in the vertex shader like the
    // rain (a script builds the mesh, SharedSwitch switches it). Per quad (all four corners at the same origin, uv0 =
    // corner -1/+1 across, 0/1 along):
    //   uv1 = (kind, seed, speed factor, size factor)   kind 0 streak from the head, 1 ripple ring, 2 bouncing droplet
    //   uv2 = (fall height, spread x, spread z, unused)
    // Streaks leave the head at _Speed and fall the fall height, drifting outward by the spread; ripples and droplets
    // play on the floor where the water lands. On / off comes from one record in the property block - _SwitchAnim =
    // from, to, start (_Time.y), rate - written by SharedSwitch on a change: a drop exists only if the switch was on
    // when it LEFT the head, so the column starts at the head and falls when turned on and runs out the same way when
    // turned off. Nothing runs per frame. Lit by the VRC Light Volumes at the pixel (the light probes where no volume
    // is; with _LightVolumes off by the renderer's light probe) and the reflection probe; premultiplied alpha. The mesh
    // bounds cover the whole column (the vertex-shader bounds rule). The record helpers live in SwitchState.cginc,
    // shared with the steam (OTT Labs/Bath Steam) the same switch drives.
    // A pour (_Gravity > 0) leaves its lip slowly and falls freely: one stream near the lip that draws together
    // (_Neck), wanders (_Sway), runs unevenly (_Surge) and breaks into drops further down (_Scatter), drawn as water
    // is seen: the light it catches (_Glint), the light from beyond it (_Forward), hiding little of what lies behind it
    // (_Cover). _Spray throws the floor's droplets outward as fine streaks. All of them at their defaults draw the
    // shower.

    Properties
    {
        _Tint ("Water Tint", Color) = (0.8, 0.88, 0.9, 1)
        _Speed ("Fall Speed (m/s)", Range(1, 10)) = 4.2
        _StreakLength ("Streak Length (m)", Range(0.02, 0.6)) = 0.22
        _StreakWidth ("Streak Width (m)", Range(0.001, 0.02)) = 0.0035
        _Spread ("Outward Drift per m of fall", Range(0, 0.4)) = 0.07
        _Alpha ("Streak Opacity", Range(0, 1)) = 0.32
        _Sheen ("Reflection", Range(0, 3)) = 1.2
        _RingSize ("Ripple Ring Radius (m)", Range(0.01, 0.2)) = 0.07
        _RingAlpha ("Ripple Opacity", Range(0, 1)) = 0.35
        _BounceHeight ("Droplet Bounce (m)", Range(0, 0.3)) = 0.09
        _Spray ("Droplets as streaks thrown outward (0 = dots on the spot)", Range(0, 1)) = 0
        _Gravity ("A pour: it falls freely from its lip (m/s2; 0 = at one speed)", Range(0, 12)) = 0
        _Blur ("a pour: a drop is drawn as long as it travels in this time (s)", Range(0, 0.08)) = 0.03
        _Neck ("a pour: the stream draws together as it gathers way (0 = as wide as its lip)", Range(0, 1)) = 0
        _Scatter ("a pour: how its drops stray sideways (m/s)", Range(0, 0.5)) = 0
        _Sway ("a pour: how the stream wanders (m/s)", Range(0, 0.3)) = 0
        _Surge ("a pour: how unevenly it runs (0 = steady)", Range(0, 1)) = 0
        _Glint ("a pour: a streak is the light it catches, a thin line, and drops in a row lower down (0 = the soft streak)", Range(0, 1)) = 0
        _Cover ("a pour: how much a streak hides what is behind it (1 = as much as it shows)", Range(0, 1)) = 1
        _Forward ("a pour: light from beyond the water, bent to the eye (as the rain takes it)", Range(0, 12)) = 0
        _TailDrift ("Streak tail along the drift (-1 = back where the drop came from, 1 = on along it)", Range(-1, 1)) = -1
        [ToggleUI] _LightVolumes ("Use VRC Light Volumes (off = the renderer's light probe)", Float) = 1
        _PreviewOn ("Preview without a record (0 off, 1 on)", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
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
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "SwitchState.cginc"
            #include "Packages/red.sim.lightvolumes/Shaders/LightVolumes.cginc"

            half4 _Tint;
            float _Speed, _StreakLength, _StreakWidth, _Spread, _Alpha, _Sheen, _RingSize, _RingAlpha, _BounceHeight;
            float _Spray;
            float _Gravity, _Blur, _Neck, _Scatter, _Sway, _Surge, _Glint, _Cover, _Forward;
            float _TailDrift, _LightVolumes;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv0 : TEXCOORD0;
                float4 uv1 : TEXCOORD1;
                float4 uv2 : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 data : TEXCOORD1;     // x kind, y fade, z ring phase (a ring) or seed (a streak), w a pour's break-up
                float3 wp : TEXCOORD2;
                UNITY_FOG_COORDS(3)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float hash11(float p) { p = frac(p * 0.1031); p *= p + 33.33; p *= p + p; return frac(p); }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float kind = v.uv1.x, seed = v.uv1.y, speedK = v.uv1.z, sizeK = v.uv1.w;
                float H = v.uv2.x;
                float2 spreadDir = v.uv2.yz;
                float3 origin = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz;
                float3 camPos = _WorldSpaceCameraPos;
                float t = _Time.y;
                float speed = _Speed * speedK;
                float fallTime = H / speed;
                // a pour: it leaves its lip at `speed` and falls freely
                if (_Gravity > 0.001) fallTime = (sqrt(speed * speed + 2.0 * _Gravity * H) - speed) / _Gravity;
                float3 wp;
                float fade = 1.0;
                o.data = float4(kind, 0, 0, 0);

                if (kind < 0.5)
                {
                    // a streak: its drop is a fraction ph down the fall, it left the head fallTime * ph ago
                    float ph = frac(t / fallTime + seed);
                    float on = step(0.5, SwitchAt(t - ph * fallTime));
                    float tau = ph * fallTime;                                   // how long this drop has fallen
                    float fallen = _Gravity > 0.001 ? speed * tau + 0.5 * _Gravity * tau * tau : ph * H;
                    float vNow = speed + _Gravity * tau;
                    float y = -fallen;
                    float3 drop = origin + float3(spreadDir.x, 0, spreadDir.y) * (fallen * _Spread) + float3(0, y, 0);
                    // a pour: three sideways speeds the water has when it leaves the lip, so each grows with
                    // the time fallen: a drop's own stray (_Scatter), the wandering of the lip's flow, which all the water that
                    // left at one moment shares (_Sway: the stream snakes and the snake travels down with it), and the drawing
                    // together of a stream that gathers way (_Neck: it thins by the root of its speed)
                    float3 lipC = mul(unity_ObjectToWorld, float4(0.0, v.vertex.y, 0.0, 1.0)).xyz;
                    float te = t - tau;                                          // when this drop left the lip
                    float ps = lipC.x * 0.37 + lipC.z * 0.61;                    // every pour wanders its own way
                    float3 latVel = float3(0.0, 0.0, 0.0);
                    float wK = 1.0, broken = 0.0;
                    if (_Gravity > 0.001)
                    {
                        float n0 = floor(t / fallTime + seed);
                        float2 stray = (float2(hash11(n0 * 7.1 + seed * 53.0), hash11(n0 * 3.3 + seed * 17.0)) - 0.5) * 2.0 * _Scatter;
                        float2 sway = float2(sin(te * 1.9 + ps) + 0.5 * sin(te * 4.3 + 1.7 * ps), sin(te * 1.3 + 2.1 + ps) + 0.5 * sin(te * 3.7 + 0.6 * ps)) * _Sway;
                        float neck = lerp(1.0, sqrt(speed / max(vNow, 1e-3)), _Neck);
                        drop.xz = lipC.xz + (origin.xz - lipC.xz) * neck + (stray + sway) * tau + spreadDir * (fallen * _Spread);
                        latVel = float3(stray.x + sway.x, 0.0, stray.y + sway.y);
                        broken = smoothstep(0.08, 0.45, fallen / max(H, 1e-3));   // near the lip one stream, further down drops
                        wK = (0.45 + 0.75 * sizeK) * lerp(1.0, 0.6, ph);
                    }
                    float len = min(_StreakLength * sizeK, ph * H);             // the tail never reaches above the head
                    // a pour: a drop is as long as it travels while the eye holds it; near the lip the
                    // water is still one stream, drawn in longer pieces that run into each other
                    if (_Gravity > 0.001) len = min(clamp(max(vNow * _Blur, 0.14 * (1.0 - broken)), 0.012, _StreakLength) * (0.6 + 0.8 * sizeK), fallen);
                    // the tail lies back along the drift, where the drop came from (_TailDrift -1), or on along it (1)
                    float3 tail = drop + float3(_TailDrift * spreadDir.x * _Spread, 1.0, _TailDrift * spreadDir.y * _Spread) * len;
                    // a pour: the streak lies along the drop's way
                    if (_Gravity > 0.001) tail = drop - normalize(float3(spreadDir.x * _Spread * vNow + latVel.x, -vNow, spreadDir.y * _Spread * vNow + latVel.z)) * len;
                    float3 along = drop - tail;
                    float3 mid = (drop + tail) * 0.5;
                    float3 side = normalize(cross(along + float3(0, -1e-4, 0), camPos - mid));
                    wp = lerp(drop, tail, v.uv0.y) + side * (v.uv0.x * _StreakWidth * 0.5 * lerp(1.0, 0.5, v.uv0.y) * wK);
                    fade = on * smoothstep(0.0, 0.06, ph) * (1.0 - smoothstep(0.96, 1.0, ph));   // fade in at the head, out at the floor
                    // a pour: it runs unevenly, and what left the lip in a lull stays thin all the way down
                    fade *= lerp(1.0, saturate(0.5 + 0.32 * sin(te * 2.3 + ps) + 0.28 * sin(te * 5.1 + 1.3 * ps)), _Surge * step(0.001, _Gravity));
                    o.data.z = seed;
                    o.data.w = broken;
                    wp = lerp(origin, wp, on);                                   // off: the quad collapses to a point
                }
                else
                {
                    // on the floor: the water that lands now left the head fallTime ago
                    float land = step(0.5, SwitchAt(t - fallTime));
                    float cycle = kind < 1.5 ? 0.55 : 0.42;
                    float ph = frac(t / (cycle * speedK) + seed);
                    // a new random spot per cycle within the landing patch
                    float n = floor(t / (cycle * speedK) + seed);
                    float2 jitter = (float2(hash11(n * 7.13 + seed * 91.0), hash11(n * 3.71 + seed * 47.0)) - 0.5) * 0.10;
                    float3 base = origin + float3(jitter.x, 0.002, jitter.y);
                    if (kind < 1.5)
                    {
                        // a ripple ring lying on the floor, growing and fading
                        float r = _RingSize * sizeK * (0.3 + ph);
                        wp = base + float3(v.uv0.x, 0, v.uv0.y * 2.0 - 1.0) * r;
                        o.data.z = ph;
                        fade = land * (1.0 - ph);
                    }
                    else
                    {
                        // a droplet thrown up and falling back (a parabola), a small camera-facing quad
                        float2 dir = normalize(float2(hash11(n + seed * 13.0) - 0.5, hash11(n * 1.7 + seed * 5.0) - 0.5) + 1e-4);
                        float up = 4.0 * ph * (1.0 - ph) * _BounceHeight * sizeK;
                        float reach = lerp(0.06, 0.14 * sizeK * (0.4 + hash11(n * 2.3 + seed * 29.0)), _Spray);
                        float3 dp = base + float3(dir.x, 0, dir.y) * ph * reach + float3(0, up, 0);
                        float3 toCam = normalize(camPos - dp);
                        float3 right = normalize(cross(float3(0, 1, 0), toCam) + 1e-4);
                        float3 upv = cross(toCam, right);
                        float s = 0.004 * sizeK;
                        wp = dp + (right * v.uv0.x + upv * (v.uv0.y * 2.0 - 1.0)) * s;
                        // _Spray: the streak. Its way in one cycle of the phase: outward, and up or down the parabola
                        float3 vel = float3(dir.x * reach, 4.0 * (1.0 - 2.0 * ph) * _BounceHeight * sizeK, dir.y * reach);
                        float3 alongV = normalize(vel + 1e-5);
                        float3 sideV = normalize(cross(alongV, toCam) + 1e-5);
                        float lenV = clamp(length(vel) * 0.028, 0.004, 0.03);
                        float3 streakP = dp + sideV * (v.uv0.x * (0.0012 + 0.0008 * sizeK)) + alongV * ((v.uv0.y * 2.0 - 1.0) * lenV);
                        wp = lerp(wp, streakP, _Spray);
                        fade = land * smoothstep(0.0, 0.1, ph) * (1.0 - smoothstep(0.85, 1.0, ph));
                    }
                    wp = lerp(origin, wp, land);
                }
                o.data.y = fade;
                o.wp = wp;
                o.uv = v.uv0;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float kind = i.data.x;
                float a;
                float spark = 0.0;                                              // how much of this place is a pour's glint
                if (kind < 0.5)
                {
                    float across = 1.0 - i.uv.x * i.uv.x;                       // round cross-section
                    float head = lerp(1.0, 0.35, i.uv.y);                       // the drop end brighter than its tail
                    a = _Alpha * across * head;
                    if (_Gravity > 0.001)
                    {
                        float hl = saturate(1.0 - abs(i.uv.x - 0.32) / 0.2);
                        float thin = saturate(1.0 - abs(i.uv.x + 0.55) / 0.12);
                        float glint = hl * hl + 0.35 * thin * thin;
                        float beads = 0.5 + 0.5 * cos((i.uv.y * (2.0 + 3.0 * frac(i.data.z * 7.31)) + i.data.z * 5.0) * 6.2832);
                        float row = lerp(1.0, 0.55 + 0.45 * beads, i.data.w * _Glint);
                        float ends = smoothstep(0.0, 0.08, i.uv.y) * (1.0 - smoothstep(0.3, 1.0, i.uv.y));   // a drop's round head, its tail thinning out
                        spark = glint * row * _Glint;
                        a = _Alpha * lerp(across, 0.25 * across + glint, _Glint) * row * ends;
                    }
                }
                else if (kind < 1.5)
                {
                    float r = length(float2(i.uv.x, i.uv.y * 2.0 - 1.0));
                    a = _RingAlpha * saturate(1.0 - abs(r - 0.8) / 0.12) * step(r, 1.0);
                }
                else
                {
                    float r = length(float2(i.uv.x, i.uv.y * 2.0 - 1.0));
                    a = _Alpha * 1.6 * saturate(1.0 - r) * lerp(1.0, 0.7, _Spray);   // a streak is fainter than a dot
                }
                a *= i.data.y;
                if (a < 0.002) discard;
                float3 view = normalize(_WorldSpaceCameraPos - i.wp);
                // the light from above: the VRC Light Volumes at the pixel, or with _LightVolumes off the renderer's light probe
                float3 L0, L1r, L1g, L1b;
                LightVolumeSH(i.wp, L0, L1r, L1g, L1b);
                float3 amb = max(LightVolumeEvaluate(float3(0, 1, 0), L0, L1r, L1g, L1b), 0.0);
                if (_LightVolumes < 0.5) amb = ShadeSH9(float4(0, 1, 0, 1));
                float3 nrm = float3(0, 1, 0);
                if (kind < 0.5 && _Glint > 0.001)
                {
                    float3 sideW = normalize(cross(float3(0, 1, 0), view) + 1e-4);
                    nrm = normalize(lerp(nrm, sideW * i.uv.x + view * sqrt(saturate(1.0 - i.uv.x * i.uv.x)), _Glint));
                }
                half4 rgbm = UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, reflect(-view, nrm), 3.0);
                float3 env = DecodeHDR(rgbm, unity_SpecCube0_HDR);
                float3 col = _Tint.rgb * (amb * 0.7 + env * _Sheen * 0.5);
                col += _Tint.rgb * max(float3(dot(L1r, -view), dot(L1g, -view), dot(L1b, -view)), 0.0) * _Forward;
                col *= 1.0 + 5.0 * spark;                                       // a glint is a lamp's own image, far brighter than the water's body
                // a pour beside a red lantern is not a shower of sparks: water has no colour of its own and gathers light from
                // all round, so it keeps only a part of the colour of the light next to it
                if (kind < 0.5 && _Gravity > 0.001) col = lerp(col, dot(col, float3(0.3, 0.59, 0.11)) * _Tint.rgb * 1.15, 0.6);
                fixed4 c = fixed4(col * a, a * lerp(1.0, _Cover, step(kind, 0.5)));
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
    }
    Fallback Off
}
