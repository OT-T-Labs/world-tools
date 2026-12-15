// COPY of Rain Streaks.shader of Cyrus Appartment, made by Docs/Scene/port_weather.py: a streak shows the light at its drop (VRC Light Volumes)
// and adds it to the picture; it is as long as its drop is fast
// (SHADER_EDITS in that tool). Do not edit here.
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

Shader "OTT Labs/Rain Streaks"
{
    // Stateless GPU rain. The mesh (RainMeshGenerator) holds one quad per drop:
    //   vertex   = column home (x, 0, z) in object space
    //   uv0      = quad corner (0/1, 0/1)
    //   uv1.x    = fall phase 0..1, uv1.y = column bottom height (world y where the drop dies)
    //   uv2.x    = the bottom for the STORM wind (2026-10-01): the terminal's STORM setting raises _WindX to 1.8 and
    //              _Speed to 13 (TerminalApplication.sbn _u_ApplyRain), and the drops drift ~4x as far sideways, so the
    //              calm bottoms let them fly on through the upper floor's west windows (user: "some rain drops go
    //              through the windows upstairs"). From _StormFrom wind on, the storm bottoms apply.
    //   uv2.y    = the bottom for RAIN STORM's high winds (2026-10-01: _WindX 5 / _Speed 16, _GaleWindX / _GaleSpeed
    //              mirror them for rain_columns.py), from _GaleFrom wind on. RAIN STORM also draws a second renderer
    //              with the same mesh and _PhaseShift 0.5 (every drop half a cycle later): twice the drops.
    // The vertex shader moves the drop from _Top down to its bottom at constant velocity
    // (gravity + wind), wraps, and stretches a camera-facing streak along the velocity.
    // The CPU-side vertices never move, so the mesh bounds must cover the whole fall volume;
    // the generator writes them explicitly (see GPUEffectBoundsPostprocessor for imported FBX).
    // Docs/Rain/rain_columns.py reads _Top/_Speed/_WindX/_WindZ from the material and marches the
    // same slanted path, so drops die on roofs, on the vault glass and at walls the wind would push
    // them through. The 'dry' volumes below (apartment interior box, w of the max vector enables it;
    // the barrel under the Skyroof vault: axis point + z range, radius / half width / enable) are a
    // per-fragment safety net: nothing inside them is ever drawn, even if the wind is changed
    // without regenerating the mesh. B (the upper floor, up to the roof) and C (the roof stair bulkhead on the deck)
    // came with the storm fix 2026-10-01; A alone stopped at the ground floor's ceiling.
    // LDR, no texture, target 3.0, SPS-I stereo macros, fog aware.
    //
    // FOLLOW mode (_FOLLOW_ON, 2026-10-02, user: "have the rain follow the player but still honor the house exclusion
    // zones ... would this also allow the drone to have its own rain?"): the tile mesh (RainFollow.BuildMesh) holds each
    // drop's column in TILE coordinates (vertex xz in [-T/2, T/2)), uv1 = (fall phase, set); the sets' tile size T, window
    // height H and fade-in band are _RainSet0..2 (written by BuildMesh). The drops form a world-anchored lattice - every column a slanted line along the
    // wind, every drop on it at its phase, periodic in T and H - and the camera only picks the copy around itself: the
    // window is centred on the RENDERING camera (both eyes' midpoint in VR, so the eyes agree; the VRChat camera, its
    // drone, mirrors and the flyby camera each get their own), nothing slides with the head. Where a drop dies comes
    // from the baked stop maps (RainFollow.BakeStopMaps): the height of the first surface along its path, looked up at
    // its key = xz + (wind xz / speed) * y, R calm / G STORM / B RAIN STORM by the same thresholds as the bottoms; the
    // house map at 6 cm, the city map at 2 m, nothing stops outside both. A dead or out-of-window drop is a degenerate
    // quad. The dry volumes below still apply. Bounds: the whole world (the renderer is never culled).

    Properties
    {
        _Color    ("Streak Colour (a = opacity)", Color) = (0.72, 0.78, 0.88, 0.35)
        _Width    ("Streak Width (m)",   Range(0.005, 0.1)) = 0.022
        _Length   ("Streak Length (m)",  Range(0.05, 2.0)) = 0.5
        _Speed    ("Fall Speed (m/s)",   Range(1, 30)) = 10
        _Top      ("Spawn Height (world y)", Float) = 18
        _WindX    ("Wind X (m/s)",       Range(-5, 5)) = 0.35
        _WindZ    ("Wind Z (m/s)",       Range(-5, 5)) = 0.15
        _NearFade ("Near Fade (m)",      Range(0.1, 3)) = 0.6
        _FarFade  ("Far Fade (m)",       Range(5, 300)) = 70
        _Sparkle  ("Highlight Variation",Range(0, 1)) = 0.5
        [Header(Light   OTT City Streets)]
        _Ambient  ("Light From All Round (x the light volumes' average at the drop)", Range(0, 20)) = 5
        _Forward  ("Light From Behind the Drop (x what shines toward the eye)", Range(0, 20)) = 8
        _Veil     ("Veil (how much a streak hides of what lies behind it)", Range(0, 1)) = 0.12
        _Full     ("Strength At Which Every Drop Falls (the colour's a; under it fewer fall)", Range(0.05, 1)) = 0.32
        _LightTop ("Light Taken Up To (world y, the light volumes' top; a higher drop takes the light there)", Float) = 100000
        [Header(Storm (the terminal sets _WindX and _Speed per renderer))]
        _StormFrom   ("Storm Bottoms From Wind X (m/s)", Float) = 1.0
        _StormWindX  ("Storm Wind X (mirror of the terminal, read by rain_columns.py)", Float) = 1.8
        _StormSpeed  ("Storm Fall Speed (mirror of the terminal, read by rain_columns.py)", Float) = 13
        _GaleFrom    ("Gale Bottoms From Wind X (m/s)", Float) = 3.0
        _GaleWindX   ("Gale Wind X (RAIN STORM, mirror of the terminal, read by rain_columns.py)", Float) = 5
        _GaleSpeed   ("Gale Fall Speed (RAIN STORM, mirror of the terminal, read by rain_columns.py)", Float) = 16
        _PhaseShift  ("Fall Phase Shift (the storm layer sets 0.5)", Range(0, 1)) = 0
        [Header(Follow the camera (RainFollow))]
        [Toggle(_FOLLOW_ON)] _Follow ("Follow the Camera (tile mesh + stop maps)", Float) = 0
        [NoScaleOffset] _StopHouse ("Stop Map House (R calm, G storm, B gale; world y)", 2D) = "black" {}
        _StopHouseRect ("Stop Map House Rect (key x0, z0, 1/w, 1/h)", Vector) = (0, 0, 0, 0)
        [NoScaleOffset] _StopCity ("Stop Map City", 2D) = "black" {}
        _StopCityRect  ("Stop Map City Rect (key x0, z0, 1/w, 1/h)", Vector) = (0, 0, 0, 0)
        _StopFade      ("Fade Above the Stop (m)", Range(0.05, 3)) = 0.8
        _RainSet0      ("Drop Set 0 (tile T, window H, fade-in from, to; RainFollow.BuildMesh)", Vector) = (24, 16, 0, 0)
        _RainSet1      ("Drop Set 1", Vector) = (60, 32, 0, 0)
        _RainSet2      ("Drop Set 2", Vector) = (104, 32, 24, 30)
        [Header(Dry volumes world space)]
        _ClipA0    ("Dry Box A Min (ground floor)", Vector) = (-11.0, -0.5, -2.05, 0)
        _ClipA1    ("Dry Box A Max (w enables)", Vector) = (11.0, 3.25, 19.0, 1)
        _ClipB0    ("Dry Box B Min (upper floor)", Vector) = (-10.965, 3.2, -2.003, 0)
        _ClipB1    ("Dry Box B Max (w enables)", Vector) = (10.965, 11.8, 5.789, 1)
        _ClipC0    ("Dry Box C Min (roof stair bulkhead)", Vector) = (3.32, 3.3, 5.8, 0)
        _ClipC1    ("Dry Box C Max (w enables)", Vector) = (5.72, 6.18, 8.18, 1)
        _VaultAxis ("Vault Axis (x, y, zMin, zMax)", Vector) = (0.075, 2.905, 7.9, 18.0)
        _VaultR    ("Vault (radius, half width, unused, enable)", Vector) = (3.15, 3.0, 0, 1)
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "DisableBatching" = "True"
        }
        Blend One OneMinusSrcAlpha          // OTT City Streets: a streak adds the light it catches
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fog
            #pragma shader_feature_local _FOLLOW_ON
            #include "UnityCG.cginc"
            #include "Packages/red.sim.lightvolumes/Shaders/LightVolumes.cginc"

            fixed4 _Color;
            float _Width, _Length, _Speed, _Top, _WindX, _WindZ, _NearFade, _FarFade, _Sparkle, _StormFrom, _GaleFrom, _PhaseShift;
            float4 _ClipA0, _ClipA1, _ClipB0, _ClipB1, _ClipC0, _ClipC1, _VaultAxis, _VaultR;
            sampler2D _StopHouse, _StopCity;
            float4 _StopHouseRect, _StopCityRect;
            float _StopFade;
            float _Ambient, _Forward, _Veil, _LightTop, _Full;
            float4 _RainSet0, _RainSet1, _RainSet2;
            uniform float _RainTime;        // global, > 0 replaces _Time.y (CityShot.Freeze: averaged renders); 0 = live
            float RainClock() { return _RainTime > 0.0 ? _RainTime : _Time.y; }

            // the window's centre: the rendering camera; in VR both eyes' midpoint, so the two eyes wrap the same drops
            float3 RainAnchor()
            {
            #if defined(USING_STEREO_MATRICES)
                return (unity_StereoWorldSpaceCameraPos[0] + unity_StereoWorldSpaceCameraPos[1]) * 0.5;
            #else
                return _WorldSpaceCameraPos;
            #endif
            }

            // where a drop on the path through key dies (world y): the house map, else the city map, else nowhere
            float StopAt(float2 key, float state)
            {
                float4 s = float4(-1e4, -1e4, -1e4, 0.0);
                float2 u = (key - _StopHouseRect.xy) * _StopHouseRect.zw;
                if (all(u > 0.0) && all(u < 1.0)) s = tex2Dlod(_StopHouse, float4(u, 0.0, 0.0));
                else
                {
                    u = (key - _StopCityRect.xy) * _StopCityRect.zw;
                    if (all(u > 0.0) && all(u < 1.0)) s = tex2Dlod(_StopCity, float4(u, 0.0, 0.0));
                }
                return state > 1.5 ? s.b : (state > 0.5 ? s.g : s.r);
            }

            float InBox(float3 p, float4 mn, float4 mx) { return (all(p > mn.xyz) && all(p < mx.xyz)) ? mx.w : 0.0; }

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv     : TEXCOORD0;
                float2 uv1    : TEXCOORD1;
                float2 uv2    : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 uv  : TEXCOORD0;     // OTT City Streets: z = the drop's own number, 0..1
                half4 col  : TEXCOORD1;     // rgb the light the streak shows, a how much of a streak it is
                UNITY_FOG_COORDS(2)
                float3 wpos : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 vel = float3(_WindX, -_Speed, _WindZ);
                float3 dirv = normalize(vel);
            #if defined(_FOLLOW_ON)
                // the lattice copy around the camera: height on the world-anchored fall (fmod keeps the phase exact over
                // long sessions), then the column - the slanted line through the tile home at y 0 - wrapped into the tile
                float3 A = RainAnchor();
                float2 tileHome = v.vertex.xz;
                float4 rs = v.uv1.y < 0.5 ? _RainSet0 : (v.uv1.y < 1.5 ? _RainSet1 : _RainSet2);   // the drop's set
                float T = rs.x, H = rs.y;
                float2 k = float2(_WindX, _WindZ) / _Speed;
                float period = H / _Speed;
                float fy = frac(v.uv1.x + _PhaseShift - fmod(RainClock(), period) / period - A.y / H + 0.5) - 0.5;
                float y = A.y + fy * H;
                float2 xz = A.xz + T * (frac((tileHome - k * y - A.xz) / T + 0.5) - 0.5);
                float3 head = float3(xz.x, y, xz.y);
                float state = _WindX >= _GaleFrom ? 2.0 : (_WindX >= _StormFrom ? 1.0 : 0.0);
                float above = y - StopAt(xz + k * y, state);
                float cheb = max(abs(xz.x - A.x), abs(xz.y - A.z));
                float life = smoothstep(0.0, _StopFade, above)                          // dies at its stop
                           * (1.0 - smoothstep(0.8, 1.0, abs(fy) * 2.0))                  // window top and bottom
                           * (1.0 - smoothstep(0.4 * T, 0.5 * T, cheb))                   // tile edge (out at 80-100 %)
                           * (rs.w > 0.0 ? smoothstep(rs.z, rs.w, cheb) : 1.0);          // the sparse ring fades in
                if (life <= 0.0)
                {
                    o.pos = float4(0.0, 0.0, 0.0, 1.0);    // dead or outside the window: a degenerate quad, no pixels
                    return o;
                }
                float hv = hash21(tileHome * 0.731 + v.uv1.y * 17.0);
            #else
                float3 home = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz;
                float bottom = _WindX >= _GaleFrom ? v.uv2.y : (_WindX >= _StormFrom ? v.uv2.x : v.uv1.y);
                float h = max(_Top - bottom, 0.1);
                float cycle = h / _Speed;
                float fall = frac(v.uv1.x + _PhaseShift + RainClock() / cycle);
                float3 head = float3(home.x, _Top, home.z) + vel * (fall * cycle);
                float life = smoothstep(0.0, 0.05, fall) * (1.0 - smoothstep(0.95, 1.0, fall));
                life *= step(0.5, _Top - bottom);              // a drop that would die at its spawn height never shows
                float hv = hash21(home.xz * 0.731);
            #endif

                // OTT City Streets: lighter rain is fewer drops before it is fainter ones: under _Full only a part of
                // the drops fall (the root of the strength's share; each is fainter by the same)
                float share = sqrt(saturate(_Color.a / _Full));
                if (frac(hv * 57.31 + 0.137) > share)
                {
                    o.pos = float4(0.0, 0.0, 0.0, 1.0);
                    return o;
                }
                float3 toCam = head - _WorldSpaceCameraPos;
                float dist = length(toCam);
                float3 view = toCam / max(dist, 1e-4);
                float3 right = normalize(cross(dirv, view));

                // never thinner than ~1.5 px: a 2 cm quad is sub-pixel beyond a few metres and flickers in and out of
                // the raster (the aliasing probe showed every streak as a hairline); widen it and dim it to keep the energy
                float pxm = 2.0 * dist / (unity_CameraProjection._m11 * _ScreenParams.y);
                float w = max(_Width, pxm * 1.5);
                // OTT City Streets: the streak is the drop's way while the eye holds it: as long as the drop is fast
                float3 wp = head + right * ((v.uv.x - 0.5) * w) - dirv * (v.uv.y * _Length * _Speed * 0.1);

                float fade = life;
                fade *= smoothstep(_NearFade * 0.5, _NearFade, dist) * (1.0 - smoothstep(_FarFade * 0.5, _FarFade, dist));
                fade *= _Width / w;
                // OTT City Streets: a streak shows the light at its drop (VRC Light Volumes; a world without them gives
                // the renderer's light probe): what comes from all round, and what comes from behind the drop toward the
                // eye. view runs from the eye to the drop, so L1 . view is the light from beyond it.
                float3 L0, L1r, L1g, L1b;
                LightVolumeSH(float3(head.x, min(head.y, _LightTop), head.z), L0, L1r, L1g, L1b);
                float3 behind = float3(dot(L1r, view), dot(L1g, view), dot(L1b, view));
                float3 lit = max(L0, 0.0) * _Ambient + max(behind, 0.0) * _Forward;
                o.col = half4(_Color.rgb * lit * (1.0 - _Sparkle * 0.5 + _Sparkle * hv), _Color.a / max(share, 0.05) * fade * lerp(0.6, 1.0, hv));
                o.uv = float3(v.uv, hv);
                o.wpos = wp;
                o.pos = UnityWorldToClipPos(wp);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float x = 1.0 - abs(i.uv.x * 2.0 - 1.0);
                float a = x * x;
                a *= smoothstep(0.0, 0.12, i.uv.y) * (1.0 - smoothstep(0.55, 1.0, i.uv.y));
                // dry volumes: no streak fragment inside the building interior or under the vault glass
                float inA = max(InBox(i.wpos, _ClipA0, _ClipA1), max(InBox(i.wpos, _ClipB0, _ClipB1), InBox(i.wpos, _ClipC0, _ClipC1)));
                float2 d = i.wpos.xy - _VaultAxis.xy;
                bool underVault = dot(d, d) < _VaultR.x * _VaultR.x && abs(d.x) < _VaultR.y && d.y > 0.0
                               && i.wpos.z > _VaultAxis.z && i.wpos.z < _VaultAxis.w;
                float inB = underVault ? _VaultR.w : 0.0;
                a *= 1.0 - saturate(inA + inB);
                // OTT City Streets: a falling drop wobbles, its streak is a row of beads; then premultiplied: the streak
                // adds its light and hides _Veil of what lies behind it, and fog takes both away with the distance
                // (toward nothing, not toward the fog's colour: the air behind the streak is drawn already)
                a *= 0.78 + 0.22 * sin(i.uv.y * (16.0 + 12.0 * i.uv.z) + i.uv.z * 40.0);
                float s = i.col.a * a;
                half4 col = half4(i.col.rgb * s, s * _Veil);
                half4 through = half4(1, 1, 1, 1);          // what the fog lets through from here: light and veil alike
                UNITY_APPLY_FOG_COLOR(i.fogCoord, through, half4(0, 0, 0, 0));
                return col * through.r;
            }
            ENDCG
        }
    }
    Fallback Off
}
