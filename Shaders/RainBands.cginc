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

// The rain-band field shared by City Rain Bands (which draws it on its ring sheets) and the emissive city shaders
// (traffic glow, lane lights, holograms, neon signs), which attenuate their light by the rings that lie between the
// camera and the fragment. Transparent objects are not in the depth texture the ring shader softens against and
// queue order cannot sort concentric sheets around the viewer, so before this a ring BEHIND a hologram veiled it
// as much as one in front (2026-09-28, user: "the koi renders behind the fog"). The emissive shaders now draw
// after the rings and multiply by rbTransmittance(): the product of (1 - ring alpha) over every ring the segment
// camera -> point crosses, evaluated with exactly this field, so a band in front veils a light and a band behind
// never does.
//
// Ring layout mirrors CityRainBandsGenerator: 7 cylinders around RB_CENTRE, bottom -590 m (hf 0 at -30), top 110 + 0.32 R,
// streak tiles of ~24 m (an integer count per ring), ring index 0 = outermost. Every material that includes this
// carries the same band properties; RainBandSync.Apply copies them from City Rain Bands.mat (the hologram build
// calls it). The including shader declares _SeaLevel before the include. Define RB_VERTEX before including to
// sample with tex2Dlod (vertex shaders); the ring shader's fragment keeps tex2D and its mip selection.
//
// 2026-10-01 (user: "add another rain level: Storm: High winds, lots of lightning and rain"): the field follows the
// world's weather (WeatherState.cginc): the rain bands' opacity and coverage scale with the rain amount (none when dry,
// more and denser in a storm), the fog masses thin out with FOG off, and the bands, fog masses and ragged tops move on
// the wind clock (faster in a gale, slower in a calm, never jumping); the streaks' slant grows with the wind and they
// keep falling at their own pace.
#ifndef RAIN_BANDS_INCLUDED
#define RAIN_BANDS_INCLUDED

#include "WeatherState.cginc"

sampler2D _NoiseTex;
float4 _WindDir;
uniform float _RbTimeOverride;      // global, > 0 replaces _Time.y (frame sequences for screenshots; 0 = live)
float _RainAmount, _BandSpeed, _BandLength, _BandWidth, _RainCoverage, _FallSpeed, _Slant, _Streaks, _StreakBreak;
float _FogAmount, _FogSpeed, _FogScale, _FogCoverage, _FogHeight, _CloudAmount;
float _TopFade, _SoftDepth, _NearRing;

#define RB_CENTRE float2(-1.25, 7.0)
#define RB_BOTTOM (-30.0)          // height-fraction reference (the top fade is measured from here)
#define RB_MESH_BOTTOM (-590.0)    // the sheets reach the city floor
static const float RB_RADII[7] = { 880.0, 700.0, 540.0, 410.0, 300.0, 210.0, 150.0 };

#ifdef RB_VERTEX
#define RB_TEX(uv) tex2Dlod(_NoiseTex, float4(uv, 0.0, 0.0))
#else
#define RB_TEX(uv) tex2D(_NoiseTex, uv)
#endif

float rbHash11(float x) { return frac(sin(x * 127.1 + 311.7) * 43758.5453); }

// alpha of the band field at a point on ring `ring` (0 = outermost) of radius R: arc = streak tiles along the ring,
// hf = height fraction (0 bottom .. 1 top), soft = the soft cut against whatever is behind (1 = none), streakVis = how
// much of the streak lines to show (the ring shader: 1 with open air behind the sheet, 0 against a facade close behind
// it); band = the squall-line mask (the ring shader lightens its colour with it)
float rbAlpha(float3 wp, float arc, float hf, float ring, float R, float soft, float streakVis, out float band)
{
    float t = _RbTimeOverride > 0.0 ? _RbTimeOverride : _Time.y;
    float tw = _RbTimeOverride > 0.0 ? _RbTimeOverride : UdonWindClock();     // the wind's pace
    float4 W = UdonWeather();
    float gale = WeatherGale(W.y);
    float hs = max(wp.y - _SeaLevel, 0.0);
    float2 w = normalize(_WindDir.xz + float2(1e-4, 0.0)); float2 pw = float2(-w.y, w.x);
    float along = dot(wp.xz, w), across = dot(wp.xz, pw);

    // ---- rain bands: squall lines stretched across the wind, moving along it. Calmer since 2026-10-01 (user: "the
    // rain bands are shifting shape too fast ... reduce sharp edges or flickering states"): the 2.7x finer detail
    // octave drifts at 0.37 of the band speed (at the full speed its shapes turned over 2.7x faster than the bands'
    // and popped in and out at the coverage edge), it weighs less, and the edge is soft (+-0.2, was +-0.12)
    float2 qb = float2((along - tw * _BandSpeed) / _BandLength, across / _BandWidth);
    float2 qd = float2((along - tw * _BandSpeed * 0.37) / _BandLength, across / _BandWidth) * 2.7 + 0.31;
    // (RBV_*: cost variants of the ring shader, Docs/Rendering/tools/rb_variants.py + probe set "fogv"; inert without a
    // define. RBV_NOTEX keeps the arithmetic and drops every lookup: what the lookups cost against the arithmetic)
  #if defined(RBV_NOTEX) || defined(RBV_NOBAND)
    float b = 0.62;
  #else
    float b = RB_TEX(qb).r * 0.75 + RB_TEX(qd).g * 0.25;
  #endif
    float coverage = _RainCoverage * (0.75 + 0.25 * saturate(W.x)) + 0.12 * gale;
    band = smoothstep(1.0 - coverage - 0.2, 1.0 - coverage + 0.2, b);
    // falling streaks, slanted with the wind (arc tiles are ~24 m, one texture tile = 4 of them)
    float2 qs = float2(arc * 0.25 + hs * _Slant * (0.55 + 0.45 * W.y) / 96.0, wp.y / 90.0 + t * _FallSpeed / 90.0);
  #if defined(RBV_NOTEX) || defined(RBV_NOSTREAK)
    float streak = 0.5;
    float pieces = 1.0;
  #else
    float streak = RB_TEX(qs).a;
    // the lines broken into falling pieces (a slow second noise along the fall), so no line spans the whole sheet
    float pieces = smoothstep(0.3, 0.7, RB_TEX(float2(arc * 0.11 + ring * 0.3, wp.y / 260.0 + t * _FallSpeed / 260.0)).b);
  #endif
    streak *= lerp(1.0, pieces, _StreakBreak);
    float rain = band * lerp(1.0, 0.45 + 1.1 * streak, _Streaks * streakVis);

    // ---- fog masses: slower, rounder, thick near the fog sea, ragged top
    float2 qf = (wp.xz - w * tw * _FogSpeed) / _FogScale;
  #if defined(RBV_NOFOG)
    float fogMass = 0.0, fogProfile = 0.0;
  #else
   #if defined(RBV_NOTEX)
    float f = 0.55, ragged = 0.5;
   #else
    float f = RB_TEX(qf + 0.5).b * 0.65 + RB_TEX(qf * 2.3 + 0.17).r * 0.35;
    float ragged = RB_TEX(float2(arc * 0.05 + tw * 0.004, hs / 140.0)).g;
   #endif
    float fogMass = smoothstep(1.0 - _FogCoverage - 0.15, 1.0 - _FogCoverage + 0.15, f);
    float fogProfile = exp(-hs / (_FogHeight * (0.6 + 0.8 * ragged))) * saturate(1.0 + (wp.y - _SeaLevel) / 40.0);   // fog masses sit on the sea, none 40 m under it
  #endif

    // ---- a thin cloud layer per ring at mid height, drifting between the towers
  #if defined(RBV_NOCLOUD)
    float cl = 0.0;
  #else
    float hk = lerp(60.0, 210.0, rbHash11(ring + 3.7));
    float cl = exp(-pow((wp.y - hk) / (14.0 + 10.0 * rbHash11(ring + 9.1)), 2.0));
   #if defined(RBV_NOTEX)
    cl *= 0.5;
   #else
    cl *= smoothstep(0.42, 0.72, RB_TEX(qf * 1.6 + ring * 0.137).g);
   #endif
  #endif

    float dens = _RainAmount * WeatherRainGain(W.x) * rain + _FogAmount * UdonWeatherFog() * fogMass * fogProfile + _CloudAmount * cl;

    // ---- shape: ragged top, soft cut, lighter nearest rings
  #if defined(RBV_NOTEX) || defined(RBV_NOTOP)
    float topN = 0.5;
  #else
    float topN = RB_TEX(float2(arc * 0.03 - tw * 0.003, ring * 0.21)).r;
  #endif
    float top = 1.0 - smoothstep(1.0 - _TopFade, 1.0, hf + (topN - 0.5) * 0.35);
    float ringFade = lerp(_NearRing, 1.0, saturate((R - 150.0) / 450.0));
    return saturate(dens) * top * soft * ringFade;
}

// ---- candidates (2026-11-19, RB_SPLIT: the ring shader with RBV_VERT or RBV_COLS; not used otherwise) ----------------
// On a ring every lookup position of the field is affine in the world position along a column quad and everything else
// is the same for the whole frame or ring. rbColumn works that out per VERTEX, rbAlphaSplit is what is left for the
// fragment: the lookups and the shaping - the same picture (RBV_VERT). With RB_COLS (RBV_COLS) the three slow, round
// fields that do not depend on the height at all (fog masses, the cloud layer's gaps, the ragged top's noise) are also
// looked up per vertex, a column of 12 - 14 m apart, and interpolated: five lookups left of nine, the fields a little
// smoother along the ring.
#ifdef RB_SPLIT
struct RbCol
{
    float4 qbd;     // band lookups: the bands, their detail octave
    float4 qsp;     // streak lookup (without the height's slant), the pieces' lookup
    float4 qfx;     // fog lookup, the ragged noise's arc coordinate, the top noise's
    float4 k0;      // coverage, rain amount x gain, fog amount, slant per m of height above the sea
    float4 k1;      // cloud layer height, 1 / its thickness, ring fade, the top noise's row
    float4 tex;     // RB_COLS: fog mass noise, cloud noise, top noise
};

RbCol rbColumn(float3 wp, float arc, float ring, float R)
{
    RbCol c;
    float t = _RbTimeOverride > 0.0 ? _RbTimeOverride : _Time.y;
    float tw = _RbTimeOverride > 0.0 ? _RbTimeOverride : UdonWindClock();
    float4 W = UdonWeather();
    float gale = WeatherGale(W.y);
    float2 w = normalize(_WindDir.xz + float2(1e-4, 0.0)); float2 pw = float2(-w.y, w.x);
    float along = dot(wp.xz, w), across = dot(wp.xz, pw);
    float2 qb = float2((along - tw * _BandSpeed) / _BandLength, across / _BandWidth);
    float2 qd = float2((along - tw * _BandSpeed * 0.37) / _BandLength, across / _BandWidth) * 2.7 + 0.31;
    c.qbd = float4(qb, qd);
    c.qsp = float4(arc * 0.25, wp.y / 90.0 + t * _FallSpeed / 90.0, arc * 0.11 + ring * 0.3, wp.y / 260.0 + t * _FallSpeed / 260.0);
    float2 qf = (wp.xz - w * tw * _FogSpeed) / _FogScale;
    c.qfx = float4(qf, arc * 0.05 + tw * 0.004, arc * 0.03 - tw * 0.003);
    c.k0 = float4(_RainCoverage * (0.75 + 0.25 * saturate(W.x)) + 0.12 * gale, _RainAmount * WeatherRainGain(W.x),
                  _FogAmount * UdonWeatherFog(), _Slant * (0.55 + 0.45 * W.y) / 96.0);
    c.k1 = float4(lerp(60.0, 210.0, rbHash11(ring + 3.7)), 1.0 / (14.0 + 10.0 * rbHash11(ring + 9.1)),
                  lerp(_NearRing, 1.0, saturate((R - 150.0) / 450.0)), ring * 0.21);
    c.tex = 0.0;
  #ifdef RB_COLS
    // a column every 12 - 14 m: the mip whose texel is about a column wide (fog tile 300 m = 82 texels a column, ...)
    c.tex.x = tex2Dlod(_NoiseTex, float4(qf + 0.5, 0.0, 6.5)).b * 0.65 + tex2Dlod(_NoiseTex, float4(qf * 2.3 + 0.17, 0.0, 7.5)).r * 0.35;
    c.tex.y = tex2Dlod(_NoiseTex, float4(qf * 1.6 + ring * 0.137, 0.0, 7.0)).g;
    c.tex.z = tex2Dlod(_NoiseTex, float4(c.qfx.w, c.k1.w, 0.0, 5.0)).r;
  #endif
    return c;
}

float rbAlphaSplit(RbCol c, float3 wp, float hf, float ring, float soft, float streakVis, out float band)
{
    float hs = max(wp.y - _SeaLevel, 0.0);
    float b = tex2D(_NoiseTex, c.qbd.xy).r * 0.75 + tex2D(_NoiseTex, c.qbd.zw).g * 0.25;
    band = smoothstep(1.0 - c.k0.x - 0.2, 1.0 - c.k0.x + 0.2, b);
    float streak = tex2D(_NoiseTex, c.qsp.xy + float2(hs * c.k0.w, 0.0)).a;
    float pieces = smoothstep(0.3, 0.7, tex2D(_NoiseTex, c.qsp.zw).b);
    streak *= lerp(1.0, pieces, _StreakBreak);
    float rain = band * lerp(1.0, 0.45 + 1.1 * streak, _Streaks * streakVis);
  #ifdef RB_COLS
    float f = c.tex.x, cloudN = c.tex.y, topN = c.tex.z;
  #else
    float f = tex2D(_NoiseTex, c.qfx.xy + 0.5).b * 0.65 + tex2D(_NoiseTex, c.qfx.xy * 2.3 + 0.17).r * 0.35;
    float cloudN = tex2D(_NoiseTex, c.qfx.xy * 1.6 + ring * 0.137).g;
    float topN = tex2D(_NoiseTex, float2(c.qfx.w, c.k1.w)).r;
  #endif
    float fogMass = smoothstep(1.0 - _FogCoverage - 0.15, 1.0 - _FogCoverage + 0.15, f);
    float ragged = tex2D(_NoiseTex, float2(c.qfx.z, hs / 140.0)).g;
    float fogProfile = exp(-hs / (_FogHeight * (0.6 + 0.8 * ragged))) * saturate(1.0 + (wp.y - _SeaLevel) / 40.0);
    float cl = exp(-pow((wp.y - c.k1.x) * c.k1.y, 2.0)) * smoothstep(0.42, 0.72, cloudN);
    float dens = c.k0.y * rain + c.k0.z * fogMass * fogProfile + _CloudAmount * cl;
    float top = 1.0 - smoothstep(1.0 - _TopFade, 1.0, hf + (topN - 0.5) * 0.35);
    return saturate(dens) * top * soft * c.k1.z;
}
#endif

// light transmitted from world point p to the camera through the ring sheets: the product of (1 - alpha) at every
// crossing of the segment cam -> p with a ring cylinder (0, 1 or 2 per ring), each sampled where the ring shader
// would draw it, with the ring's own soft cut against the point behind it
float rbTransmittance(float3 cam, float3 p)
{
    float3 seg = p - cam;
    float len = length(seg);
    float2 d = seg.xz, m = cam.xz - RB_CENTRE;
    float a = dot(d, d);
    if (a < 1e-4) return 1.0;
    float bq = 2.0 * dot(m, d), c0 = dot(m, m);
    float T = 1.0;
    [loop] for (int k = 0; k < 7; k++)
    {
        float R = RB_RADII[k];
        float disc = bq * bq - 4.0 * a * (c0 - R * R);
        [branch] if (disc <= 0.0) continue;
        float sq = sqrt(disc);
        float tiles = floor(6.2832 * R / 24.0 + 0.5), top = 110.0 + 0.32 * R;
        float2 tt = float2(-bq - sq, -bq + sq) / (2.0 * a);
        [unroll] for (int j = 0; j < 2; j++)
        {
            float t = tt[j];
            [branch] if (t <= 0.0 || t >= 1.0) continue;
            float3 h = cam + seg * t;
            float hf = (h.y - RB_BOTTOM) / (top - RB_BOTTOM);
            [branch] if (h.y <= RB_MESH_BOTTOM || hf >= 1.0) continue;
            float arc = frac(atan2(h.z - RB_CENTRE.y, h.x - RB_CENTRE.x) / 6.2832) * tiles;
            float soft = saturate((1.0 - t) * len / _SoftDepth);
            float band;
            T *= 1.0 - rbAlpha(h, arc, hf, (float)k, R, soft, 1.0, band);
        }
    }
    return T;
}

#endif
