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

// Shared by the fog sea (Rooftop Fog), the city floor (City Depths), the towers (City Tower) and the traffic:
//   the street grid of the city floor (the tower generator's rings: one 17 degree rotation, block pitch 46 / 50 / 54 m
//   inside 170 / 340 / 540 m, ring roads on the ring borders), and the drifting BREAKS in the fog sea through which
//   the lower city shows. Every material that uses the breaks must carry the same _BreakTex / _Break / _BreakWind
//   values (Docs/City/palette_megapolis.py sets them together).

#ifndef CITY_DEPTHS_INCLUDED
#define CITY_DEPTHS_INCLUDED

sampler2D _BreakTex;       // RainCloudNoise (rgba fbm, repeat)
float4 _Break;             // x tile (m), y threshold (0.61 = a quarter of the sea open), z edge softness, w drift (m/s)
float4 _BreakWind;         // xz = wind direction

// world xz -> city grid coordinates (the generator places towers at R(17 deg) * (i, j) * pitch)
float2 cityGrid(float2 xz)
{
    const float c = 0.95630476, s = 0.29237170;
    return float2(xz.x * c + xz.y * s, -xz.x * s + xz.y * c);
}

float cityPitch(float r) { return r < 170.0 ? 46.0 : (r < 340.0 ? 50.0 : 54.0); }

// offsets (signed, m) from the two nearest street centre lines along the grid axes, and the tower slot (block) id.
// Streets run halfway between the tower rows.
float4 cityCell(float2 xz, float pitch)
{
    float2 g = cityGrid(xz) / pitch - 0.5;
    float2 k = floor(g + 0.5);
    return float4((g - k) * pitch, floor(g) + 1.0);
}

// soft grid of street light for glow terms (1 on a street centre, falling off over w metres): both grid axes and the ring
// roads each on their own, the brightest wins. Until 2026-10-10 it took the NEAREST street per pixel and lit ring roads
// 1.6x: the ring glow broke off along straight lines wherever a grid street was nearer, and from above the fog sea showed
// a broken, angular pale ring round the penthouse at 170 m (user: "artefacts in the shadow that is in a circle around the
// pent house") - the same per-pixel partition that once broke the floor's streets.
float cityStreetGlow(float2 xz, float w)
{
    float r = length(xz);
    float4 c = cityCell(xz, cityPitch(r));
    float3 rr = abs(r - float3(170.0, 340.0, 540.0));
    float iw = 1.0 / (w * w);
    return exp(-min(min(c.x * c.x, c.y * c.y), pow(min(min(rr.x, rr.y), rr.z), 2.0)) * iw);
}

// 1 where the fog sea is broken open above this point, 0 under closed fog
float fogBreak(float2 xz)
{
    float2 w = normalize(_BreakWind.xz + float2(1e-4, 0.0)) * (_Break.w * _Time.y);
    float n = tex2Dlod(_BreakTex, float4((xz - w) / _Break.x, 0, 0)).r * 0.75
            + tex2Dlod(_BreakTex, float4((xz - w * 1.3) / (_Break.x * 0.31) + 0.37, 0, 0)).g * 0.25;
    return smoothstep(_Break.y - _Break.z, _Break.y + _Break.z, n);
}

// the fog break seen along the view ray: where the ray from the camera to wp crosses the sea level plane
float fogBreakOnRay(float3 wp, float seaLevel)
{
    float3 cam = _WorldSpaceCameraPos;
    if (cam.y <= seaLevel) return 1.0;      // under the deck nothing of it lies on the ray: the lower city as it is (was 0 = closed fog)
    if (wp.y >= seaLevel) return 0.0;
    float t = (cam.y - seaLevel) / max(cam.y - wp.y, 1e-3);
    return fogBreak(lerp(cam.xz, wp.xz, t));
}

#endif
