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

Shader "OTT Labs/Rainy City Sky"
{
    // Overcast cyberpunk skybox (sibling of "OTT Labs/Sunset Sky"). Layers, back to front:
    //   * gradient zenith -> horizon with a rain-haze band (match RenderSettings fog to _HazeColor)
    //   * hidden sun glow, azimuthal city light pollution (warm sodium / cool neon quarters)
    //   * cloud deck from one seamless RGBA noise texture on a virtual plane: dark cores, lit rims,
    //     brighter breaks where the deck thins, a faster low scud layer, optional hashed lightning
    //   * OVERLAY CUBEMAP: any RGBA cubemap (rendered skyline, photo, ...) composited on top of the
    //     clouds, alpha = opacity, rotatable, alpha-blended, haze fade toward the horizon
    //   * drifting low fog banks along the horizon (animated), rain veil sheets
    //   * LDR, target 3.0, SPS-I stereo macros, interleaved gradient noise against banding.
    // 2026-10-01 (user: "update the shader for the skybox to show faint far away traffic in the sky and maybe some sort of
    // rainbands that support the rain look in the city"): FAR TRAFFIC - straight sky lanes 0.9-3.4 km out, each an arc
    // across the sky with cars moving along it (head lights coming, tail lights going, a few neon), behind the skyline
    // overlay so the far towers hide them - and RAIN BANDS - rain shafts hanging from the deck to the horizon, drifting
    // slowly round the sky, slanted by the wind and streaked by the falling rain, behind the skyline and (weaker) over it.
    // Then (user: "please start but projected logos might be a bit overkill, try lasers that shoot up or something but dont
    // overdo it"): SEARCHLIGHTS sweeping up from the far city with a lit patch where they meet the cloud base, LASERS (two
    // emitters, three thin beams each, a short show now and then), LIGHTNING BOLTS drawn during the storm's flashes (a new
    // shape per strike), AIRCRAFT over the deck (red beacon, white strobe, seen through the breaks) and a DISTRICT GLOW
    // tinting the cloud undersides by the district below. The global _SkyNoFx (set by SkyBakes during reflection / sky
    // light bakes) switches every moving light off so none freezes into a baked cubemap (and, since the weather pass, the
    // lightning flash too).
    // Weather pass (same day, user: "the rain bands in the sky shader look a bit too repeating ... add another rain level:
    // Storm: High winds, lots of lightning and rain ... make sure all states are represented in the skyshader"): the sky
    // follows the terminal's RAIN / STORM / FOG / TRAFFIC through WeatherState.cginc (rain amount, wind, lightning, far
    // traffic, fog; unset = the default HEAVY + STORM on look). Rain shafts: none when dry, four faint ones in light rain,
    // eight in heavy rain, twelve wider, darker and more slanted in a storm; each has its own streaks (v1 tiled one
    // streak lookup round the whole sky). Wind: the deck, scud, shafts and fog banks drift on the wind clock (calm 0.6 x,
    // gale 2.2 x, without jumps); a storm thickens and darkens the deck, dry weather opens a few breaks. Lightning: no
    // hashed flashes with STORM off, the usual ones with it on, frequent multi-pulse ones in RAIN STORM. Far traffic
    // follows TRAFFIC, the horizon fog banks thin out with FOG off.
    // 2026-10-31 (user: "lets remove features we dont use and optimize the rest (e.g. far lanes are not really needed)":
    // the far traffic lanes, the orbital ring (it was off), the overlay's additive mix and the debug view are gone; the
    // rain shafts skip pixels they cannot reach, the district tint runs on the view direction's cos / sin, the hidden
    // sun's glow term is computed once. A full-screen sky costs ~0.36 ms per eye at 2160 x 2400 on an RTX 5090 before.
    // Then (user: "Remove air craft, ... fewer lasers and rain shafts", picked the leaner set and "remove" for the second
    // cloud layer): the aircraft and the upper cloud layer are gone, _LaserBeams sets the beams per laser emitter (1, was 3),
    // _ShaftsLight / _ShaftsHeavy / _ShaftsStorm the rain shafts per rain level (2 / 4 / 6, were 4 / 8 / 12; at most 6).

    Properties
    {
        _ZenithColor  ("Zenith",          Color) = (0.22, 0.28, 0.42, 1)
        _HorizonColor ("Horizon",         Color) = (0.52, 0.60, 0.70, 1)
        _HazeColor    ("Horizon Haze",    Color) = (0.64, 0.68, 0.74, 1)
        _GroundColor  ("Below Horizon",   Color) = (0.30, 0.33, 0.39, 1)
        _HazeHeight   ("Haze Sharpness",  Range(2, 20)) = 7
        [Header(Hidden Sun)]
        _SunDir    ("Sun Direction",     Vector) = (-0.3, 0.35, -0.9, 0)
        _SunColor  ("Sun Glow Colour",   Color) = (0.95, 0.93, 0.88, 1)
        _SunGlow   ("Sun Glow",          Range(0, 1)) = 0.35
        _SunSpread ("Sun Glow Tightness",Range(2, 64)) = 8
        _GlowThrough ("Glow Through Clouds", Range(0, 1)) = 0
        [Header(City Glow)]
        _CityWarm   ("City Glow Warm",      Color) = (0.82, 0.72, 0.60, 1)
        _CityCool   ("City Glow Cool",      Color) = (0.50, 0.70, 0.82, 1)
        _CityGlow   ("City Glow Strength",  Range(0, 1)) = 0.16
        _CityHeight ("City Glow Height",    Range(0.02, 0.5)) = 0.09
        _CityBands  ("City Glow Variation", Range(0, 1)) = 0.6
        [Header(Clouds)]
        [NoScaleOffset] _CloudTex ("Cloud Noise (RGBA)", 2D) = "gray" {}
        _CloudScale    ("Cloud Scale",     Range(0.2, 8)) = 1.4
        _CloudCoverage ("Cloud Coverage",  Range(0, 1)) = 0.82
        _CloudSoftness ("Cloud Softness",  Range(0.02, 0.6)) = 0.3
        _CloudSpeed    ("Cloud Drift",     Range(0, 0.05)) = 0.014
        _CloudLit      ("Cloud Lit Rim",   Color) = (0.72, 0.75, 0.80, 1)
        _CloudShadow   ("Cloud Core",      Color) = (0.28, 0.31, 0.38, 1)
        _CloudBreak    ("Cloud Break Sky", Color) = (0.70, 0.78, 0.88, 1)
        _CloudDetail   ("Cloud Detail",    Range(0, 1)) = 0.6
        _CloudContrast ("Cloud Contrast",  Range(0.5, 3)) = 1.6
        _ScudAmount    ("Low Scud Amount", Range(0, 1)) = 0.5
        [Header(Cloud Deck v2)]
        _CloudVariation ("Coverage Variation (fronts)",       Range(0, 1)) = 0
        _CloudErosion   ("Edge Erosion (ragged breaks)",      Range(0, 1)) = 0
        _CloudSunSide   ("Sun Side Lighting",                 Range(0, 1)) = 0
        _CloudSilver    ("Silver Lining at the Breaks",       Range(0, 1)) = 0
        _CloudBaseDark  ("Dark Bases Overhead",               Range(0, 1)) = 0
        _CloudThin      ("Thin Cloud Translucency",           Range(0, 1)) = 0
        [Header(Overlay Cubemap)]
        [NoScaleOffset] _OverlayCube ("Overlay Cubemap (RGBA, A = opacity)", Cube) = "" {}
        _OverlayAlpha    ("Overlay Opacity",        Range(0, 1)) = 0
        _OverlayRotation ("Overlay Rotation",       Range(0, 360)) = 0
        _OverlayTint     ("Overlay Tint",           Color) = (1, 1, 1, 1)
        _OverlayHazeFade ("Overlay Haze Fade",      Range(0, 1)) = 0.45
        _OverlayHazeHeight ("Overlay Haze Height",  Range(0.01, 0.5)) = 0.12
        [Header(Moving Fog Banks)]
        _FogBank       ("Fog Bank Strength", Range(0, 1)) = 0.55
        _FogBankHeight ("Fog Bank Height",   Range(0.01, 0.4)) = 0.08
        _FogBankSpeed  ("Fog Bank Speed",    Range(0, 0.2)) = 0.03
        _FogBankColor  ("Fog Bank Colour",   Color) = (0.70, 0.73, 0.78, 1)
        [Header(Rain Veil)]
        _RainVeil      ("Rain Veil Strength", Range(0, 0.5)) = 0.12
        _RainVeilSpeed ("Rain Veil Speed",    Range(0, 2)) = 0.6
        [Header(Rain Bands)]
        _RainBands      ("Rain Band Strength",               Range(0, 1)) = 0.65
        _RainBandColor  ("Rain Band Colour",                 Color) = (0.42, 0.47, 0.50, 1)
        _RainBandWidth  ("Rain Band Width (deg)",            Range(3, 60)) = 16
        _RainBandTop    ("Rain Band Top (tan of elevation)", Range(0.05, 2.5)) = 1.15
        _RainBandDrift  ("Rain Band Drift (deg/s)",          Range(0, 2)) = 0.12
        _RainBandSlant  ("Rain Band Slant (wind)",           Range(-1, 1)) = 0.3
        _RainBandFall   ("Rain Streak Fall Speed",           Range(0, 4)) = 1.4
        _RainBandFront  ("Rain Bands Over the Skyline",      Range(0, 1)) = 0.4
        _ShaftsLight    ("Rain Shafts in Light Rain",        Range(0, 6)) = 2
        _ShaftsHeavy    ("Rain Shafts in Heavy Rain",        Range(0, 6)) = 4
        _ShaftsStorm    ("Rain Shafts in a Storm",           Range(0, 6)) = 6
        [Header(Searchlights)]
        _Searchlights   ("Searchlights",                 Range(0, 2)) = 0.45
        _SearchColor    ("Searchlight Colour",           Color) = (0.78, 0.88, 1.0, 1)
        _SearchSpot     ("Lit Patch on the Clouds",      Range(0, 2)) = 0.3
        _SearchSweep    ("Sweep Speed",                  Range(0, 3)) = 1
        _CloudBaseHeight ("Cloud Base Height (m)",       Range(500, 4000)) = 2200
        [Header(Lasers)]
        _Lasers         ("Lasers",                       Range(0, 2)) = 0.6
        _LaserColorA    ("Laser Colour (red-light district)", Color) = (1.0, 0.22, 0.72, 1)
        _LaserColorB    ("Laser Colour (downtown)",      Color) = (0.30, 1.0, 0.55, 1)
        _LaserDuty      ("Laser Show Share",             Range(0, 1)) = 0.3
        _LaserPeriod    ("Laser Show Period (s)",        Range(20, 600)) = 150
        _LaserBeams     ("Laser Beams per Emitter",      Range(1, 3)) = 1
        [Header(Lightning Bolts)]
        _LightningBolt  ("Bolt Brightness",              Range(0, 4)) = 1.8
        [Header(District Glow)]
        _DistrictGlow   ("District Tint on the Clouds",  Range(0, 1)) = 0.035
        [ToggleUI] _SkyFxPreview ("Preview: lasers on, a test bolt", Float) = 0
        [Header(Lightning)]
        _LightningStrength ("Lightning Strength",  Range(0, 1)) = 0.45
        _LightningPeriod   ("Lightning Period (s)",Range(5, 120)) = 22
        _LightningChance   ("Lightning Chance",    Range(0, 1)) = 0.55
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "WeatherState.cginc"

            fixed4 _ZenithColor, _HorizonColor, _HazeColor, _GroundColor;
            float  _HazeHeight;
            float4 _SunDir;
            fixed4 _SunColor;
            float  _SunGlow, _SunSpread, _GlowThrough;
            fixed4 _CityWarm, _CityCool;
            float  _CityGlow, _CityHeight, _CityBands;
            sampler2D _CloudTex;
            float  _CloudScale, _CloudCoverage, _CloudSoftness, _CloudSpeed, _CloudDetail, _CloudContrast, _ScudAmount;
            float  _CloudVariation, _CloudErosion, _CloudSunSide, _CloudSilver, _CloudBaseDark, _CloudThin;
            fixed4 _CloudLit, _CloudShadow, _CloudBreak;
            samplerCUBE _OverlayCube;
            float  _OverlayAlpha, _OverlayRotation, _OverlayHazeFade, _OverlayHazeHeight;
            fixed4 _OverlayTint;
            float  _FogBank, _FogBankHeight, _FogBankSpeed;
            fixed4 _FogBankColor;
            float  _RainVeil, _RainVeilSpeed;
            float  _LightningStrength, _LightningPeriod, _LightningChance;
            float  _RainBands, _RainBandWidth, _RainBandTop, _RainBandDrift, _RainBandSlant, _RainBandFall, _RainBandFront;
            float  _ShaftsLight, _ShaftsHeavy, _ShaftsStorm;
            fixed4 _RainBandColor;
            float  _Searchlights, _SearchSpot, _SearchSweep, _CloudBaseHeight;
            fixed4 _SearchColor;
            float  _Lasers, _LaserDuty, _LaserPeriod, _LaserBeams;
            fixed4 _LaserColorA, _LaserColorB;
            float  _LightningBolt, _DistrictGlow, _SkyFxPreview;
            uniform float _SkyNoFx;     // 1 while SkyBakes renders reflections / the sky light: no moving lights
            // > 0 while SkyBakes bakes: the sky's clock (clouds, scud, shafts, fog banks), so every bake sees the same sky
            // (the clouds drift with time; two bakes an hour apart gave the sky light's top face 0.31 and 0.20)
            uniform float _SkyBakeTime;
            // Storm driven from Udon (VRCShader.SetGlobalFloat): flash 0..1 and bolt azimuth in radians.
            // Overrides the hashed lightning while active so thunder/interior flashes can be timed to it.
            uniform float _UdonLightningFlash;
            uniform float _UdonLightningAzimuth;

            // Dave Hoskins hash33 - textureless, no sin, mobile-safe
            float3 hash33(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
            }

            float hash11(float p)
            {
                p = frac(p * 0.1031);
                p *= p + 33.33;
                p *= p + p;
                return frac(p);
            }

            float vnoise1(float x)
            {
                float i0 = floor(x), f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(hash11(i0), hash11(i0 + 1.0), f);
            }

            // rain bands: shafts from the cloud base (top) to just below the horizon, drifting round the sky, the wind slants
            // them (the centre shifts with height); 0..1 coverage. The shafts hang from the cloud base well above the mesh city
            // (top up to tan 1.15 = 49 degrees), a short fade under the deck, a little denser toward the horizon.
            // v2 (2026-10-01, user: "the rain bands in the sky shader look a bit too repeating"): v1 streaked them with ONE
            // lookup tiled 44 times round the horizon at one slant; every shaft got its own slant, a ragged edge, curtains
            // and its own streaks (two lookups at an irrational scale ratio, bent by a warp). The weather decides how many
            // rain: four in light rain, eight in heavy rain, twelve in a storm (wider and more slanted).
            // v3 (same night, final pass, user: "the rain bands should be more spread out and little less detailed due to
            // the distance they have"): shaft k sits at k golden angles (137.5 degrees, jittered by up to +-5), so the
            // shafts of every rain level are evenly spread - light rain's four, heavy rain's eight (gaps 32-53 degrees),
            // a storm's twelve - and the ring drifts as one (a single speed plus a slow sway of a few degrees per shaft), so
            // the spacing holds; v2's random centres at different speeds piled up into one dense quarter of the sky. Their
            // texture is that of rain kilometres away: broad, long streaks at half the contrast, one mip blurrier, larger
            // curtains and a gentler edge; the shaft itself carries the density, so it still reads as a curtain.
            // tc = the wind clock, t = time (the streaks fall at the rain's own pace), g = screen derivatives of az (wrapped)
            // and ty for the explicit-gradient lookups (the implicit ones are undefined inside the branch)
            #define RB_SHAFTS 6
            float RainBandMask(float az, float ty, float tc, float t, float rain, float wind, float4 g)
            {
                float m = 0.0;
                float slant = _RainBandSlant * (0.55 + 0.45 * wind);
                float widen = 0.85 + 0.15 * rain;
                float ring = radians(_RainBandDrift) * tc;                    // the whole ring drifts together
                [unroll] for (int k = 0; k < RB_SHAFTS; k++)
                {
                    float3 h = hash33(float3(k * 4.7 + 0.3, 2.1, k * 1.37 + 0.9));
                    float3 q = hash33(float3(k * 2.9 + 5.1, k * 0.73 + 1.3, 8.4));
                    // the first _ShaftsLight come with light rain, up to _ShaftsHeavy with heavy rain, up to _ShaftsStorm in
                    // a storm (2026-10-31: 2 / 4 / 6, were 4 / 8 / 12); the golden-angle placement spreads any count evenly
                    float need = k < _ShaftsLight ? 0.02 : (k < _ShaftsHeavy ? 0.55 : (k < _ShaftsStorm ? 1.08 : 9.0));
                    float on = saturate((rain - need) / 0.3);
                    [branch] if (on <= 0.0) continue;                      // not at this rain level
                    float c =k * 2.3999632 + (h.x - 0.5) * 0.17 + 0.4 + ring + 0.05 * sin(tc * 0.011 + q.x * 6.2831853);
                    float w = radians(_RainBandWidth) * lerp(0.7, 1.25, h.z) * widen;
                    float top = _RainBandTop * lerp(0.55, 1.0, h.y);                // 30-49 degrees: above the skyline
                    float sl = slant * lerp(0.8, 1.2, q.x);
                    float da = az + sl * ty - c;
                    da -= 6.2831853 * floor(da / 6.2831853 + 0.5);
                    // 2026-10-31: a shaft the rain level leaves out (on 0), a pixel beyond its edge (the ragged edge moves x
                    // by at most 0.15, so |da| >= 1.15 w gives across 0) or above / below it (vert 0) adds nothing: skip it
                    [branch] if (abs(da) >= 1.15 * w || ty >= top || ty <= -0.05)
                        continue;
                    float x = abs(da) / w + (vnoise1(ty * 3.0 + q.y * 61.0 + tc * 0.02) - 0.5) * 0.3;
                    float across = 1.0 - smoothstep(0.15, 1.0, x);
                    float vert = smoothstep(top, top * 0.8, ty) * smoothstep(-0.05, 0.0, ty);    // full strength up to 80 %
                    float base = across * vert * on;
                    [branch] if (base > 0.002)
                    {
                        float curtain = 0.6 + 0.7 * vnoise1(ty * 1.5 + q.z * 37.0 + t * 0.015);
                        float su = lerp(2.4, 4.0, q.x), sv = lerp(1.1, 1.8, q.z);
                        float wig = (vnoise1(ty * 1.1 + q.y * 23.0) - 0.5) * 0.25;
                        float fall = t * _RainBandFall * 0.06 * lerp(0.8, 1.25, h.x);
                        float2 uv = float2(da * su + wig + q.y * 17.0, ty * sv + fall + q.x * 13.0);
                        // explicit gradients, doubled: one mip blurrier than the screen footprint (distant rain is soft)
                        float2 gx = float2((g.x + sl * g.z) * su, g.z * sv) * 2.0;
                        float2 gy = float2((g.y + sl * g.w) * su, g.w * sv) * 2.0;
                        // two streak lookups at an irrational scale ratio (1.618 across, 0.77 along), both bent by a
                        // low-frequency warp: their sum repeats nowhere across the shaft
                        float2 warp = (tex2Dgrad(_CloudTex, uv * 0.21 + q.yz * 7.0, gx * 0.21, gy * 0.21).rg - 0.5) * float2(0.5, 0.25);
                        float2 k2 = float2(1.618, 0.77);
                        float st1 = tex2Dgrad(_CloudTex, uv + warp, gx, gy).a;
                        float st2 = tex2Dgrad(_CloudTex, uv * k2 + float2(q.z * 5.3, q.y * 3.1) + warp * 0.7, gx * k2, gy * k2).a;
                        float st = st1 * 0.58 + st2 * 0.42;
                        float streak = saturate(0.55 + 2.2 * (st - 0.5));
                        float mk = base * lerp(0.65, 1.0, h.z) * (0.65 + 0.35 * saturate(1.0 - ty / top)) * curtain * streak;
                        m = 1.0 - (1.0 - m) * (1.0 - saturate(mk));
                    }
                }
                return m;
            }

            // beams (searchlights, lasers): from P (metres, the camera at the origin) along d up to the cloud base. The
            // closest approach between the view ray and the beam's axis gives the distance from the axis: a soft core of
            // radius r0 + spread t and a wide halo, never thinner than 0.7 mrad on screen (thinner ones keep their energy
            // instead of flickering); the beam fades along its length (att), into the deck, and with the viewing distance
            float BeamGlow(float3 v, float3 P, float3 d, float r0, float spread, float att)
            {
                float T = max((_CloudBaseHeight - P.y) / max(d.y, 0.05), 1.0);
                float b = dot(v, d);
                float dv = -dot(v, P), dp = -dot(d, P);
                float t = clamp((dp - b * dv) / max(1.0 - b * b, 1e-5), 0.0, T);
                float3 q = P + d * t;
                float s = dot(q, v);
                float dist = length(v * max(s, 0.0) - q);
                float r = r0 + spread * t;
                float rE = max(r, s * 0.0007);
                float core = exp(-(dist * dist) / (rE * rE)) * (r / rE);
                float halo = exp(-dist / (rE * 6.0)) * 0.12 * (r / rE);
                return (core + halo) * exp(-t / att) * (1.0 - smoothstep(T * 0.8, T, t)) * exp(-max(s, 0.0) / 9000.0) * step(0.0, s);
            }

            // where a beam meets the cloud base: a soft patch on the deck (the true plane at _CloudBaseHeight)
            float BeamSpot(float3 v, float3 P, float3 d, float rSpot)
            {
                float T = max((_CloudBaseHeight - P.y) / max(d.y, 0.05), 1.0);
                float2 dq = (v.xz * (_CloudBaseHeight / max(v.y, 0.02))) - (P.xz + d.xz * T);
                return exp(-dot(dq, dq) / (rSpot * rSpot)) * step(0.02, v.y);
            }

            // three searchlights 1.5-2.6 km out in the far city (their beams reach the deck 40-55 degrees up, over the mesh
            // skyline): each heading swings +-40 degrees round its own direction,
            // the elevation nods between 58 and 78 degrees, slowly
            float3 Searchlights(float3 v, float t, float cover)
            {
                float3 acc = 0.0;
                [unroll] for (int k = 0; k < 3; k++)
                {
                    float3 h = hash33(float3(k * 5.77 + 2.3, 4.4, k * 2.19 + 7.7));
                    float azs = h.x * 6.2831853;
                    float R = lerp(1500.0, 2600.0, h.y);
                    float3 P = float3(R * sin(azs), -20.0, R * cos(azs));
                    float w = t * _SearchSweep * lerp(0.06, 0.11, h.z);
                    float psi = azs + 3.1416 * (h.z - 0.5) + 0.7 * sin(w + h.y * 6.2832);
                    float th = radians(68.0 + 10.0 * sin(w * 0.37 + h.x * 6.2832));
                    float3 d = float3(cos(th) * sin(psi), sin(th), cos(th) * cos(psi));
                    acc += _SearchColor.rgb * (BeamGlow(v, P, d, 4.0, 0.012, 3500.0)
                                             + BeamSpot(v, P, d, 160.0) * (0.35 + 0.65 * cover) * _SearchSpot);
                }
                return acc;
            }

            // two laser emitters - a club in the red-light district (north-east), a tower downtown (north) - with three thin
            // beams each, 120 degrees apart round the emitter, leaning 6-18 degrees off vertical and turning slowly. A show
            // runs _LaserDuty of every _LaserPeriod seconds, the two emitters half a period apart, fading in and out.
            float3 Lasers(float3 v, float t)
            {
                float3 acc = 0.0;
                [unroll] for (int e = 0; e < 2; e++)
                {
                    float azs = e == 0 ? 2.45 : -2.95;
                    float R = e == 0 ? 1700.0 : 2000.0;                     // the beams meet the deck ~50 degrees up
                    float3 P = float3(R * sin(azs), 40.0, R * cos(azs));
                    float ph = frac(t / _LaserPeriod + e * 0.5);
                    float on = smoothstep(0.0, 0.015, ph) * (1.0 - smoothstep(max(_LaserDuty - 0.015, 0.0), _LaserDuty, ph));
                    on = max(on, _SkyFxPreview);
                    float3 lc = e == 0 ? _LaserColorA.rgb : _LaserColorB.rgb;
                    float turn = t * 0.11 + e * 1.7;
                    float nb = clamp(round(_LaserBeams), 1.0, 3.0);         // beams per emitter, evenly round it
                    [branch] if (on > 0.001)                              // a show is off 70 % of the time: no cost then
                    {
                        [unroll] for (int k = 0; k < 3; k++)
                        {
                            [branch] if (k >= nb) break;
                            float psi = turn + k * (6.2831853 / nb);
                            float th = radians(78.0 + 6.0 * sin(t * 0.23 + k * 1.3 + e * 2.0));
                            float3 d = float3(cos(th) * sin(psi), sin(th), cos(th) * cos(psi));
                            acc += lc * ((BeamGlow(v, P, d, 0.45, 0.0006, 6000.0) * 1.6 + BeamSpot(v, P, d, 9.0) * 0.8) * on);
                        }
                    }
                }
                return acc;
            }

            // one cloud-to-ground bolt per strike: a channel from the cloud base (1.2-3.5 km out: its top 32-61 degrees up, so it
            // shows over the mesh skyline from the roof) down to the horizon, plus a crawler running sideways along the cloud
            // base from its top (what a city sees best of a strike); the channel's
            // azimuth wanders with height (four noise octaves), plus two forks. The shape comes from the strike's azimuth
            // (the Udon storm picks a new one per strike), the brightness from the flash envelope. ty = tan(elevation).
            float BoltJag(float y, float seed)
            {
                float j = 0.0, amp = 0.028, fr = 3.0;
                [unroll] for (int o = 0; o < 4; o++) { j += (vnoise1(y * fr + seed * (o + 1.3)) - 0.5) * amp; amp *= 0.5; fr *= 2.3; }
                return j;
            }

            float LightningBolt(float az, float ty, float boltAz)
            {
                float seed = frac(boltAz * 7.137) * 97.0 + 3.0;
                float D = lerp(1200.0, 3500.0, hash11(seed));
                float y = ty / (_CloudBaseHeight / D);                 // 1 at the cloud base, 0 at the horizon
                if (y < -0.05 || y > 1.12) return 0.0;
                float lean = (hash11(seed + 2.0) - 0.5) * 0.08;
                float cosE = rsqrt(1.0 + ty * ty);
                float w = max(0.0009, 5.5 / D);
                float da = az - (boltAz + lean * (1.0 - y) + BoltJag(y, seed));
                da -= 6.2831853 * floor(da / 6.2831853 + 0.5);
                float dx = abs(da) * cosE;
                float m = exp(-(dx * dx) / (w * w)) + exp(-dx / (w * 12.0)) * 0.22;
                [unroll] for (int k = 0; k < 2; k++)
                {
                    float ys = lerp(0.35, 0.85, hash11(seed + 10.0 + k));
                    float len = lerp(0.22, 0.5, hash11(seed + 20.0 + k));
                    float sgn = hash11(seed + 30.0 + k) < 0.5 ? -1.0 : 1.0;
                    float yb = (ys - y) / len;                       // 0 at the fork, 1 where it dies out
                    float ab = boltAz + lean * (1.0 - ys) + BoltJag(ys, seed) + sgn * 0.05 * yb + BoltJag(yb * 0.7, seed + 40.0 + k) * 0.6;
                    float db = az - ab;
                    db -= 6.2831853 * floor(db / 6.2831853 + 0.5);
                    float dxb = abs(db) * cosE;
                    float inb = step(0.0, yb) * step(yb, 1.0) * (1.0 - yb);
                    m += (exp(-(dxb * dxb) / (w * w * 0.5)) + exp(-dxb / (w * 8.0)) * 0.12) * inb * 0.6;
                }
                m *= smoothstep(1.05, 0.9, y);                       // out of the cloud base
                // the crawler: from the channel's top 0.15-0.4 rad of azimuth to one side, just under the deck, wandering
                float sgnC = hash11(seed + 50.0) < 0.5 ? -1.0 : 1.0;
                float Lc = lerp(0.15, 0.4, hash11(seed + 51.0));
                float dc = az - (boltAz + BoltJag(1.0, seed));
                dc -= 6.2831853 * floor(dc / 6.2831853 + 0.5);
                float u = dc * sgnC / Lc;                            // 0 at the channel, 1 at its end
                float eTopT = _CloudBaseHeight / D;
                // its height wanders with two noise octaves. The thin core follows the detailed line, measured across it (the
                // vertical gap / the local slope); the soft glow follows the smooth course only: measured to the detailed line,
                // the glow brightened in columns wherever the line zig-zags (vertical streaks over the crawler)
                float cLow = eTopT * (0.97 + (vnoise1(u * 5.0 + seed) - 0.5) * 0.10);
                float cTy = cLow + eTopT * (vnoise1(u * 11.0 + seed * 2.0) - 0.5) * 0.035;
                float u2 = u + 0.01;
                float cTy2 = eTopT * (0.97 + (vnoise1(u2 * 5.0 + seed) - 0.5) * 0.10 + (vnoise1(u2 * 11.0 + seed * 2.0) - 0.5) * 0.035);
                float slope = min(abs(cTy2 - cTy) / (0.01 * Lc), 4.0);
                float sec2C = 1.0 + ty * ty;
                float dCore = abs(ty - cTy) / (sec2C * sqrt(1.0 + slope * slope));
                float dHalo = abs(ty - cLow) / sec2C;
                float inC = step(0.0, u) * step(u, 1.0) * (1.0 - 0.7 * u);
                m += (exp(-(dCore * dCore) / (w * w * 0.6)) + exp(-dHalo / (w * 6.0)) * 0.12) * inC * 0.7;
                return m;
            }

            // district glow: the colour of the city below by azimuth from the apartment (atan2(x, z) of the district
            // centres in blender_city.py): downtown north (cool white), red-light north-east (pink), market east (red-gold),
            // industrial west (sodium), residential south (warm white)
            // cs = (cos az, sin az): cos(az + a) by the angle sum, the constants fold (2026-10-31: was five cos and five pow)
            float DistrictWeight(float2 cs, float a)
            {
                float x = saturate(0.5 + 0.5 * (cs.x * cos(a) - cs.y * sin(a)));
                x *= x; x *= x;
                return x * x;
            }

            float3 DistrictTint(float2 cs)
            {
                float w0 = DistrictWeight(cs, 3.009);
                float w1 = DistrictWeight(cs, -2.356);
                float w2 = DistrictWeight(cs, -1.264);
                float w3 = DistrictWeight(cs, 1.780);
                float w4 = DistrictWeight(cs, 0.434);
                float3 c = float3(0.45, 0.80, 0.92) * w0 + float3(1.0, 0.32, 0.62) * w1 + float3(1.0, 0.55, 0.22) * w2
                         + float3(1.0, 0.62, 0.28) * w3 + float3(0.85, 0.78, 0.62) * w4;
                return c / max(w0 + w1 + w2 + w3 + w4, 0.35);
            }

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos   : SV_POSITION;
                float3 dir   : TEXCOORD0;
                float3 sun   : TEXCOORD1;
                float4 drift : TEXCOORD2;   // xy deck drift, z veil scroll, w lightning flash amount
                float4 bolt  : TEXCOORD3;   // xy lightning azimuth dir, z fog bank scroll, w overlay rotation (rad)
                float3 wx    : TEXCOORD4;   // weather: x wind clock, y rain amount, z wind
                float2 wf    : TEXCOORD5;   // weather: x fog, y lightning
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                o.sun = normalize(_SunDir.xyz);

                float bake = step(0.001, _SkyBakeTime);
                float t = lerp(_Time.y, _SkyBakeTime, bake);
                float4 W = UdonWeather();                    // x rain, y wind, z lightning, w far traffic
                float tc = lerp(UdonWindClock(), _SkyBakeTime, bake);   // what drifts with the wind runs on this
                // hashed lightning, paced by the weather: none with STORM off (L 0), every _LightningPeriod at
                // _LightningChance (L 1), in RAIN STORM (L 2.5) every 8.8 s at 0.88 with a third pulse
                float L = W.z;
                float per = _LightningPeriod / max(L, 0.5);
                float cell = floor(t / per);
                float3 h = hash33(float3(cell, 17.3, cell * 0.37));
                float active = step(h.x, saturate(_LightningChance * (0.6 + 0.4 * L))) * step(0.02, L);
                float dt = (frac(t / per) - h.y * 0.8) * per;
                float flash = exp(-dt * 14.0) + 0.7 * exp(-abs(dt - 0.16) * 12.0) + 0.55 * saturate(L - 1.5) * exp(-abs(dt - 0.45) * 10.0);
                flash *= active * step(0.0, dt);
                float ba = h.z * 6.2831853;
                float ext = saturate(_UdonLightningFlash);
                ba = lerp(ba, _UdonLightningAzimuth, step(flash, ext) * step(0.001, ext));
                flash = max(flash, ext) * (1.0 - step(0.5, _SkyNoFx));   // never a flash in a baked cubemap

                // the deck drifts DOWNWIND (2026-10-02, user: "make sure the sky shader wind direction matches where the
                // fog moves, its opposite right now"): the cloud uv is the view direction's xz, so adding a growing offset
                // moved the clouds toward -x while the rain, the rain bands and the fog flow toward +x (wind (1, 0, 0.35)).
                // The offset now shrinks with the clock, mirrored about SkyBakes.BakeTime (7600 s): a bake still sees the
                // cloud layout the sky light and the probes were picked with
                o.drift = float4((2.0 * 7600.0 - tc) * _CloudSpeed * float2(1.0, 0.4), tc * _RainVeilSpeed * 0.08, saturate(flash));
                o.bolt = float4(sin(ba), cos(ba), tc * _FogBankSpeed, radians(_OverlayRotation));
                o.wx = float3(tc, W.x, W.y);
                o.wf = float2(UdonWeatherFog(), L);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 dir = normalize(i.dir);
                float up = saturate(dir.y);
                float az = atan2(dir.x, dir.z);

                // gradient with a bright rain-haze band on the horizon, fog-like floor below it
                fixed3 col = lerp(_HorizonColor.rgb, _ZenithColor.rgb, pow(up, 0.6));
                float haze = saturate(exp(-abs(dir.y) * _HazeHeight));
                col = lerp(col, _HazeColor.rgb, haze);
                col = lerp(_GroundColor.rgb, col, smoothstep(-0.12, 0.0, dir.y));

                // city light pollution: azimuthal warm / cool quarters, strongest at the horizon
                float band = lerp(1.0, 0.5 + 0.5 * sin(az * 3.0 + 1.3), _CityBands);
                float mixc = saturate(0.6 + 0.6 * sin(az * 5.0 - 2.1));
                float glow = exp(-max(dir.y, 0.0) / _CityHeight) * smoothstep(-0.25, 0.02, dir.y);
                col += lerp(_CityWarm.rgb, _CityCool.rgb, mixc) * (glow * _CityGlow * band);

                // hidden sun: broad glow only, the deck hides the disc
                float sd = saturate(dot(dir, i.sun));
                float sunGlow = pow(sd, _SunSpread) * _SunGlow;
                col += _SunColor.rgb * sunGlow;

                // the weather (WeatherState.cginc, read in the vertex stage): a storm thickens the deck, dry weather opens
                // a few more breaks
                float rainA = i.wx.y, windA = i.wx.z;
                float gale = WeatherGale(windA);
                float coverage = saturate(_CloudCoverage + 0.06 * gale - 0.07 * (1.0 - saturate(rainA)));

                // cloud deck on a virtual plane; horizon fade keeps the seam clean
                float2 cuv = dir.xz / (abs(dir.y) + 0.12) * (_CloudScale * 0.1);
                float4 nA = tex2D(_CloudTex, cuv + i.drift.xy);
                float4 nB = tex2D(_CloudTex, cuv * 2.9 - i.drift.xy * 1.6);
                float4 nC = tex2D(_CloudTex, cuv * 6.1 + i.drift.xy * 2.3);
                float shape = nA.r * (1.0 - 0.45 * _CloudDetail) + nB.g * (0.3 * _CloudDetail) + nC.b * (0.15 * _CloudDetail);
                shape = saturate((shape - 0.5) * _CloudContrast + 0.5);
                // v2 (2026-10-06): fronts - a very low frequency of the same noise moves the coverage across the sky, so
                // one quarter is heavier and another more broken; erosion - the fine octave eats into the thin cloud, so
                // the breaks get ragged edges instead of soft blobs
                float big = tex2D(_CloudTex, cuv * 0.23 + i.drift.xy * 0.4).g;
                float coverV = saturate(coverage + _CloudVariation * (big - 0.5) * 0.55);
                shape = saturate(shape - _CloudErosion * 0.4 * (nC.b - 0.35) * (1.0 - smoothstep(0.45, 0.9, shape)));
                float cover = smoothstep(1.0 - coverV - _CloudSoftness,
                                         1.0 - coverV + _CloudSoftness, shape);
                float hmask = smoothstep(0.0, 0.14, dir.y);
                cover *= hmask;

                // dark cores, lit rims where the deck thins, brighter sky showing through breaks
                float dense = smoothstep(0.30, 0.95, shape);
                float rim = smoothstep(0.55, 0.15, shape) * smoothstep(0.02, 0.25, shape);
                fixed3 cloud = lerp(_CloudLit.rgb, _CloudShadow.rgb, dense);
                cloud += _CloudLit.rgb * rim * 0.25;
                cloud = saturate(cloud + _SunColor.rgb * (pow(sd, 4.0) * 0.15 * _SunGlow));
                // v2 lighting: the hidden sun grazes the deck from its side of the sky - the thin cloud toward it glows
                // with its colour (translucency), the cloud bases away from it stay grey; overhead the bases darken (the
                // deck is thickest where it is nearest); a silver lining where a break's edge faces the sun
                float2 sxz = normalize(i.sun.xz + float2(1e-4, 0.0));
                float sunSide = pow(saturate(dot(normalize(dir.xz + float2(1e-4, 0.0)), sxz) * 0.5 + 0.5), 2.0) * smoothstep(0.9, 0.2, up);
                float thin = 1.0 - dense;
                cloud += _SunColor.rgb * (sunSide * thin * (0.22 * _CloudSunSide + 0.3 * _CloudThin * (1.0 - cover)));
                cloud *= 1.0 - 0.18 * _CloudSunSide * (1.0 - sunSide) * dense;
                cloud *= 1.0 - _CloudBaseDark * 0.4 * dense * smoothstep(0.1, 0.75, up);
                float edge = pow(1.0 - abs(cover * 2.0 - 1.0), 3.0) * hmask;
                cloud += _SunColor.rgb * (edge * (0.25 + 0.75 * sunSide) * 0.45 * _CloudSilver);
                cloud *= 1.0 - 0.2 * gale;                               // a storm's deck is darker
                // district glow: the cloud undersides (strongest low over the districts) and the horizon glow take the colour
                // of the city below them
                float rxz = length(dir.xz);
                float3 dTint = DistrictTint(rxz > 1e-6 ? float2(dir.z, dir.x) / rxz : float2(1.0, 0.0));
                cloud += dTint * (_DistrictGlow * exp(-max(dir.y, 0.0) / 0.32) * (0.45 + 0.55 * dense));
                col += dTint * (_DistrictGlow * 0.5 * glow);
                float breakMask = (1.0 - cover) * hmask * smoothstep(0.3, 0.7, coverage);
                col = lerp(col, _CloudBreak.rgb, breakMask * 0.5);
                col = lerp(col, cloud, cover * 0.96);
                // the hidden light source scattered through the deck: a luminous patch of cloud behind the skyline
                col += _SunColor.rgb * (sunGlow * _GlowThrough * (0.35 + 0.65 * cover));

                // low scud: faster, darker fragments under the deck
                float sc = tex2D(_CloudTex, cuv * 1.7 + i.drift.xy * 3.2).b;
                float scud = saturate(smoothstep(0.58 - 0.08 * gale, 0.8, sc) * _ScudAmount * (1.0 + 0.8 * gale)) * hmask;
                col = lerp(col, _CloudShadow.rgb * 0.85, scud);

                // lightning lights the deck from one side of the sky
                float2 dxz = normalize(dir.xz + float2(1e-4, 0.0));
                float side = 0.35 + 0.65 * pow(saturate(dot(dxz, i.bolt.xy)), 2.0);
                col += fixed3(0.80, 0.86, 1.0) * (i.drift.w * _LightningStrength * side * (0.25 + 0.75 * cover));

                float ty = dir.y / max(length(dir.xz), 1e-4);          // tan(elevation)
                float fx = 1.0 - step(0.5, _SkyNoFx);                   // the bakes switch the moving lights off
                // every moving light goes into fxAdd: the far skyline hides it (x 1 - its alpha) and so do the horizon fog
                // banks, but the rain veils blended over the sky do not stripe it (they cut combs into the bolt's glow)
                float3 fxAdd = 0.0;
                // the lightning bolt during a flash (the preview draws a test bolt)
                float boltFlash = max(i.drift.w, _SkyFxPreview);
                [branch] if (_LightningBolt > 0.001 && fx > 0.5 && boltFlash > 0.02 && dir.y > -0.02)
                {
                    float bAz = (_SkyFxPreview > 0.5 && i.drift.w < 0.02) ? 0.6 : atan2(i.bolt.x, i.bolt.y);
                    fxAdd += float3(0.85, 0.90, 1.0) * (LightningBolt(az, ty, bAz) * boltFlash * _LightningBolt);
                }

                // rain bands behind the skyline: far shafts, streaked, lit by the city from below and by lightning; as
                // many and as strong as the weather's rain (none when dry), a storm's darker
                float rb = 0.0;
                fixed3 rbCol = _RainBandColor.rgb * (1.0 - 0.2 * gale);
                float rbGain = WeatherRainGain(rainA);
                float dAzX = ddx(az), dAzY = ddy(az);
                dAzX -= 6.2831853 * round(dAzX / 6.2831853);              // across the atan2 seam
                dAzY -= 6.2831853 * round(dAzY / 6.2831853);
                float4 rbG = float4(dAzX, dAzY, ddx(ty), ddy(ty));
                [branch] if (_RainBands > 0.001 && rbGain > 0.001 && ty < _RainBandTop)
                {
                    rb = RainBandMask(az, ty, i.wx.x, _SkyBakeTime > 0.001 ? _SkyBakeTime : _Time.y, rainA, windA, rbG) * rbGain;
                    rbCol += fixed3(0.80, 0.86, 1.0) * (i.drift.w * _LightningStrength * side * 0.6);
                    // v3: the shaft is a curtain a little darker than the sky behind it (the band colour sits close to the haze,
                    // so without v2's hard stripes the shafts vanished); over the skyline the lighter veil below stays rbCol
                    col = lerp(col, min(rbCol, col * 0.55), saturate(rb * _RainBands * 1.3));
                }

                // searchlights and lasers from the far city, in front of the rain shafts, behind the skyline
                [branch] if (fx > 0.5 && dir.y > -0.05 && (_Searchlights > 0.001 || _Lasers > 0.001))
                    fxAdd += Searchlights(dir, _Time.y, cover) * _Searchlights + Lasers(dir, _Time.y) * _Lasers;

                // overlay cubemap (rendered skyline etc.) in front of the clouds, behind the fog banks
                float cr = cos(i.bolt.w), sr = sin(i.bolt.w);
                float3 rdir = float3(dir.x * cr - dir.z * sr, dir.y, dir.x * sr + dir.z * cr);
                fixed4 ov = texCUBE(_OverlayCube, rdir) * _OverlayTint;
                float ovHaze = _OverlayHazeFade * saturate(exp(-max(dir.y, 0.0) / _OverlayHazeHeight));
                fixed3 ovCol = lerp(ov.rgb, _HazeColor.rgb, ovHaze);
                float ovA = ov.a * _OverlayAlpha;
                col = lerp(col, ovCol, ovA);
                fxAdd *= 1.0 - ovA;

                // drifting fog banks hugging the horizon (two scrolling layers, patchy)
                float fb1 = tex2D(_CloudTex, float2(az * 0.8 + i.bolt.z, dir.y * 6.0 + i.bolt.z * 0.2)).r;
                float fb2 = tex2D(_CloudTex, float2(az * 1.7 - i.bolt.z * 0.6, dir.y * 9.0)).g;
                float fogPatch = smoothstep(0.35, 0.75, fb1 * 0.6 + fb2 * 0.4);
                float fogBand = exp(-abs(dir.y + 0.02) / _FogBankHeight) * smoothstep(-0.25, -0.05, dir.y);
                float fogMix = saturate(fogBand * (0.4 + 0.6 * fogPatch) * _FogBank * i.wf.x);   // FOG off: thinner
                col = lerp(col, _FogBankColor.rgb, fogMix);
                fxAdd *= 1.0 - fogMix;

                // rain veil: drifting vertical sheets near the horizon
                float veil = tex2D(_CloudTex, float2(az * 0.95, dir.y * 2.0 - i.drift.z)).a - 0.5;
                col *= 1.0 + veil * (_RainVeil * rbGain) * smoothstep(0.35, 0.0, dir.y) * smoothstep(-0.1, 0.0, dir.y);
                // the rain bands again over the far skyline, weaker: rain falls between the camera and those towers too
                col = lerp(col, rbCol, saturate(rb * _RainBands * _RainBandFront));
                col += fxAdd;

                // interleaved gradient noise (Jimenez) kills 8-bit gradient banding
                float grain = frac(52.9829189 * frac(dot(i.pos.xy, float2(0.06711056, 0.00583715))));
                col += (grain - 0.5) * (1.5 / 255.0);

                return fixed4(saturate(col), 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
