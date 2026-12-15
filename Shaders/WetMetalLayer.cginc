// COPY of WetMetalLayer.cginc of Cyrus Appartment, made by Docs/Scene/port_wet.py, with this world's edits of the wet layer
// (SHADER_EDITS in that tool: what the rain reaches). Do not edit here.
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

// The wet layer of "OTT Labs/Wet Metal" (2026-09-30, user: "all outside metal needs to get the same wet effect like the
// walls and floors - the stair cases, the trussings; the drone port also needs a wet effect"): the Standard LV surface
// (same properties, lighting, light volumes, lightmapped MonoSH, door motion) plus a wet layer for metal in the rain:
//  - water film: smoother, a little darker (metal has little diffuse to darken), streaky on walls, slowly running down
//  - beads: round drops on flat tops, teardrops hanging on walls (Voronoi cells in the surface frame, spherical-cap
//    normals, faded out by the pixel footprint so they never sparkle at a distance)
//  - rivulets on walls and rain rings on flat tops, in step with the facade and the splash decals (WetCommon.cginc)
//  - puddles on flat tops (_PuddleAmount, the drone pad) with flat water, dark and mirror-glossy, rings on top
//  - dry indoors: up to four world boxes (_DryNMin / _DryNMax, w = on) keep the rooms dry, so a window frame or door
//    leaf that is inside and outside at once only gets wet on its outside faces; undersides stay damp
// Nothing of it reaches the lightmap bake: the META pass sees the dry surface.
// Wear (2026-10-02, user: "Facade Kit should also have wear and [tear] on the metal parts"): _MetalWear > 0 adds rust
// patches (more on the tops and undersides, where water stays), rust runs down the walls, paint chips that show bare
// steel with a rusty rim (_PaintChips, painted parts) and grime on the tops; rust is matte and dulls the rain film.
// v2 (same day, user: "it still looks like paint running down, create a better generator for rust/wear"): noise blobs and
// stripes across flat faces read as paint. Rust grows from where water and damage are: the kit's generator gives every
// face its metric frame (uv2 = metres across / up the face, uv3 = its size; -1 = a cylinder strip, -2 = a disc cap), so
// here the edges, corners and the bottom edge are exact. Painted edges rub through to bare steel; rust blooms from
// edges and corners, pools along the bottom edge, pits the faces; below it thin translucent stains run down (a stain, not
// paint: it tints what is under it). Galvanized steel (_Galvanized) gets white zinc rust on its faces. In every pass -
// META included, so a bake sees the rusty albedo. "<name> Wet Worn" materials by WetMetal.cs, on the facade kit.

// WetMetalLayer.cginc (2026-10-02, draw calls): the layer as a function over WetMetalParams, so OTT Labs/Standard LV
// Atlas (_WET) draws Wet Metal materials as rows of its table; WetMetal.cginc is the shader's surface around it.

#ifndef CYRUS_WET_METAL_LAYER_INCLUDED
#define CYRUS_WET_METAL_LAYER_INCLUDED

#include "StandardLVLighting.cginc"
#include "WetCommon.cginc"
#include "WeatherState.cginc"       // OTT City Streets (round 119): the rain amount above heavy, for the beads' number
#include "DoorAnim.cginc"           // CyrusDoorPatternShift: the wear and the water ride along on a sliding door leaf

float _Wetness, _WetDarken, _WetGloss, _UndersideWet, _FilmFlow;
float _BeadDensity, _BeadSize, _BeadStrength, _BeadGloss;
float _RivWidth, _RivStrength, _RivGloss;
float _PuddleAmount, _PuddleDark, _PuddleGloss, _RippleStrength;
float4 _Dry0Min, _Dry0Max, _Dry1Min, _Dry1Max, _Dry2Min, _Dry2Max, _Dry3Min, _Dry3Max;
float4 _Dry4Min, _Dry4Max, _Dry5Min, _Dry5Max;   // OTT City Streets: boxes 4 and 5 (the lanes' cloths)
float4 _Dry6Min, _Dry6Max, _Dry7Min, _Dry7Max;   // OTT City Streets: boxes 6 and 7 (Wash Court's cloth, the spawn alley's)
float4 _Dry8Min, _Dry8Max, _Dry9Min, _Dry9Max, _Dry10Min, _Dry10Max;   // OTT City Streets: boxes 8 to 10 (the Lot's cloths on poles)
// the vault's barrel (2026-10-20, the generated skyroof, VaultSpec.ApplyDryVault): box 1 then dries only what lies under
// the glass between the gables, or inside the side walls below the springing - the frame's caps, ridge, eaves and gable
// sills outside the glass get wet. A = (axis x, axis y, radius of the facet corners, springing y), B = (gable z, gable z,
// the east springing's angle, facets); A.z <= 0 = off (box 1 alone)
float4 _DryVaultA, _DryVaultB;
float _WetDebug;
// OTT City Streets: a bead's glint of the light volumes' light. wm_glint: x = how much of a bead the pixel is, y = the
// glint's lobe (GGX alpha); wm_glintN = the bead's normal in the world; _BeadGlintWidth = the least width of a glint
// in pixels; wm_beadMirror = how much of a bead the surface's reflection shows (1 = the Appartment's bead, 0 = the
// reflection runs on under it; the atlas shader sets it from its slider _BeadMirror before it calls the layer)
float _BeadGlintWidth;
static float wm_beadMirror = 1.0;
static float2 wm_glint = float2(0.0, 0.0);
static float3 wm_glintN = float3(0.0, 1.0, 0.0);
// OTT City Streets (round 119): 1 = the number of beads follows the rain (0 = always the row's number)
float _BeadRain;
float _MetalWear, _MetalRust, _PaintChips, _MetalGrime, _Galvanized, _BareSmoothness, _RustSmoothness, _ZincSpread;
float4 _MetalRustTint, _BareColor;

// The per-material values of the wet layer and the wear. OTT Labs/Wet Metal reads them from its uniforms
// (WetMetalUniformParams); OTT Labs/Standard LV Atlas (_WET) from its table row, texels 8..15 in this order
// (WetMetalRowParams, MaterialAtlas.cs writes them so).
struct WetMetalParams
{
    float wetness, wetDarken, wetGloss, undersideWet;              // texel 8
    float filmFlow, beadDensity, beadSize, beadStrength;           // 9
    float beadGloss, rivDensity, rivWidth, rivStrength;            // 10
    float rivGloss, puddleAmount, puddleDark, puddleGloss;         // 11
    float rippleStrength, metalWear, metalRust, paintChips;        // 12
    float metalGrime, galvanized, zincSpread, bareSmoothness;      // 13
    float3 bareColor; float rustSmoothness;                        // 14
    float3 rustTint;                                               // 15 (w unused)
};

WetMetalParams WetMetalUniformParams()
{
    WetMetalParams p;
    p.wetness = _Wetness; p.wetDarken = _WetDarken; p.wetGloss = _WetGloss; p.undersideWet = _UndersideWet;
    p.filmFlow = _FilmFlow; p.beadDensity = _BeadDensity; p.beadSize = _BeadSize; p.beadStrength = _BeadStrength;
    p.beadGloss = _BeadGloss; p.rivDensity = _RivDensity; p.rivWidth = _RivWidth; p.rivStrength = _RivStrength;
    p.rivGloss = _RivGloss; p.puddleAmount = _PuddleAmount; p.puddleDark = _PuddleDark; p.puddleGloss = _PuddleGloss;
    p.rippleStrength = _RippleStrength; p.metalWear = _MetalWear; p.metalRust = _MetalRust; p.paintChips = _PaintChips;
    p.metalGrime = _MetalGrime; p.galvanized = _Galvanized; p.zincSpread = _ZincSpread; p.bareSmoothness = _BareSmoothness;
    p.bareColor = _BareColor.rgb; p.rustSmoothness = _RustSmoothness;
    p.rustTint = _MetalRustTint.rgb;
    return p;
}

WetMetalParams WetMetalRowParams(float4 t8, float4 t9, float4 t10, float4 t11, float4 t12, float4 t13, float4 t14, float4 t15)
{
    WetMetalParams p;
    p.wetness = t8.x; p.wetDarken = t8.y; p.wetGloss = t8.z; p.undersideWet = t8.w;
    p.filmFlow = t9.x; p.beadDensity = t9.y; p.beadSize = t9.z; p.beadStrength = t9.w;
    p.beadGloss = t10.x; p.rivDensity = t10.y; p.rivWidth = t10.z; p.rivStrength = t10.w;
    p.rivGloss = t11.x; p.puddleAmount = t11.y; p.puddleDark = t11.z; p.puddleGloss = t11.w;
    p.rippleStrength = t12.x; p.metalWear = t12.y; p.metalRust = t12.z; p.paintChips = t12.w;
    p.metalGrime = t13.x; p.galvanized = t13.y; p.zincSpread = t13.z; p.bareSmoothness = t13.w;
    p.bareColor = t14.rgb; p.rustSmoothness = t14.w;
    p.rustTint = t15.rgb;
    return p;
}

// 1 inside the box (soft 2 cm edge), 0 outside or when the box is off (min.w = 0)
float wm_inBox(float3 p, float4 mn, float4 mx)
{
    float3 d = min(p - mn.xyz, mx.xyz - p);
    // OTT City Streets: max.w = the width of the box's edge in metres (a tarp's hem; 0 = the Appartment's 2 cm)
    return saturate(min(min(d.x, d.y), d.z) / max(mx.w, 0.02) + 0.5) * step(0.5, mn.w);
}

// 1 under the vault's glass (soft 4 mm edge: the frame's members keep 2 mm or more off the glass), 1 everywhere when off
float wm_inVault(float3 p)
{
    float inV = 1.0;
    [branch] if (_DryVaultA.z > 0.0)
    {
        float zIn = saturate(min(p.z - _DryVaultB.x, _DryVaultB.y - p.z) / 0.004 + 0.5);
        float2 v = p.xy - _DryVaultA.xy;
        float a0 = _DryVaultB.z, n = max(_DryVaultB.w, 1.0);
        float da = (UNITY_PI - 2.0 * a0) / n;                              // one facet; the arc runs a0 .. pi - a0 over the top
        float k = clamp(floor((atan2(v.y, v.x) - a0) / da), 0.0, n - 1.0);
        float mid = a0 + (k + 0.5) * da;
        float d = dot(v, float2(cos(mid), sin(mid))) - _DryVaultA.z * cos(0.5 * da);   // > 0: outside that facet's plane
        float halfW = _DryVaultA.z * cos(a0);                              // the side walls' inner faces
        float below = step(p.y, _DryVaultA.w) * saturate((halfW - abs(v.x)) / 0.004 + 0.5);
        inV = zIn * max(below, saturate(-d / 0.004 + 0.5));
    }
    return inV;
}

float wm_outside(float3 p)
{
    float box1 = wm_inBox(p, _Dry1Min, _Dry1Max);
    float vault1 = 0.0;
    [branch] if (box1 > 0.0) vault1 = box1 * wm_inVault(p);              // (2026-10-31: ran on every wet-metal pixel)
    float inside = max(max(wm_inBox(p, _Dry0Min, _Dry0Max), vault1),
                       max(wm_inBox(p, _Dry2Min, _Dry2Max), wm_inBox(p, _Dry3Min, _Dry3Max)));
    inside = max(inside, max(wm_inBox(p, _Dry4Min, _Dry4Max), wm_inBox(p, _Dry5Min, _Dry5Max)));   // OTT City Streets
    inside = max(inside, max(wm_inBox(p, _Dry6Min, _Dry6Max), wm_inBox(p, _Dry7Min, _Dry7Max)));   // OTT City Streets
    inside = max(inside, max(wm_inBox(p, _Dry8Min, _Dry8Max), max(wm_inBox(p, _Dry9Min, _Dry9Max), wm_inBox(p, _Dry10Min, _Dry10Max))));   // OTT City Streets
    return 1.0 - inside;
}

// distance (m) to the face's nearest edge from the kit's face frame F (uv2.xy, uv3.xy); bottom = height above the face's
// lowest edge (walls), corner = distance to the nearest corner (both edges near); has = 0 without a frame
float wm_edges(float4 F, out float bottom, out float corner, out float has, out float dim)
{
    has = step(1e-4, abs(F.z) + abs(F.w));
    bottom = 1e3; corner = 1e3; dim = 1e3;
    if (F.w < -1.5) { dim = F.z; return F.z - length(F.xy); }              // disc cap: its rim
    if (F.w < -0.5) { dim = F.z; return min(F.x, F.z - F.x); }             // cylinder strip: its two ends
    float du = min(F.x, F.z - F.x), dv = min(F.y, F.w - F.y);
    bottom = F.w > 0.12 ? F.y : 1e3;                                       // only a real panel pools water at its foot
    corner = length(float2(du, dv));
    dim = min(F.z, F.w);
    return min(du, dv);
}

// A disc face frame (FaceSize.y = -2: the satellite dishes' bowls and rims, cylinder caps) carries one continuous plane
// frame in metres, x along cross(up, n), y up the plane. Curved discs use it for the noise instead of the snapped wall
// frame (2026-10-04, user: "the right sat dish is still showing some issue with the UV"): past wf_wallAxis's 21.6 deg snap
// every facet of a bowl took its own frame, and the film, pits and rust jumped at the facet edges, with a seam where
// the snap let go. The radius offsets the noise, so two discs of different sizes do not repeat each other.
float2 wm_DiscFrame(float4 F)
{
    return F.xy + F.z * float2(113.7, 71.3);
}

float wm_vnoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = wf_hash22(i).x, b = wf_hash22(i + float2(1, 0)).x, c = wf_hash22(i + float2(0, 1)).x, d = wf_hash22(i + 1.0).x;
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

// broad warped hash noise (no texture, no period): two octaves, the domain bent by a third - a bloom with no repeat
float wm_fbm(float2 p)
{
    float2 w = float2(wm_vnoise(p * 0.7 + 3.1), wm_vnoise(p * 0.7 + 8.7)) - 0.5;
    p += w * 1.3;
    return wm_vnoise(p) * 0.65 + wm_vnoise(p * 2.3 + 5.3) * 0.35;
}

// wear on the dry metal (before the wet layer): returns how much it dulls the rain film
float wm_wear(inout SurfaceOutputStandardLV o, float3 P, float3 gN, float pxm, float4 F, WetMetalParams wp)
{
    float up = gN.y;
    bool disc = F.w < -1.5;                                                // a disc face frame: wm_DiscFrame
    bool flat = abs(up) > (disc ? 0.97 : 0.9);                             // tops AND undersides on world xz: on the wall
    float3 T = wf_wallAxis(gN);                                            // frame a downward face has one constant y, and
    float2 mp = flat ? P.xz : (disc ? wm_DiscFrame(F) : float2(dot(P, T), P.y));   // its noise ran in long lines (user: "a long line")
    float wallW = 1.0 - smoothstep(0.55, 0.75, abs(up));
    float amt = wp.metalWear;
    float bottom, corner, has, dim;
    float e = wm_edges(F, bottom, corner, has, dim);
    e = lerp(1e3, e, has);
    // breakup: a ragged outline (1-3 cm) and slow runs of wear along the edges - most of an edge stays sound. Its noises
    // only near an edge (2026-10-31): farther than 8 cm from one and 22 cm above the bottom edge everything they feed (the
    // bare edge, edge rust, pool, zinc tide and seam) is exactly 0 - the defaults below reproduce those zeros
    float rag = 0.5, gate = 0.0, gateR = 0.0, gateC = 0.0;
    bool nearEdge = e < 0.08 || bottom < 0.22;
    [branch] if (nearEdge)
    {
        rag = wm_vnoise(mp * 70.0) * 0.6 + wm_vnoise(mp * 190.0) * 0.4;
        gate = smoothstep(0.45, 0.85, wm_vnoise(mp * 3.1 + 7.7));
        gateR = smoothstep(0.5, 0.85, wm_vnoise(mp * 2.2 + 3.1));
        gateC = step(0.5, wm_vnoise(mp * 1.3 + 9.9));
    }
    float band = 0.22 * dim;                                               // a thin slat or rail is no wide panel
    // the patch noise (zinc bloom, grime, the rust's grain): two layers, no period (2026-10-02, user: "The pattern on the
    // technical boxes on the roof is too repeating, i think its also the case for cable trussing" - the plain texture
    // repeated every 43 cm across every face)
    float4 nz = wf_noise_2l(mp * 2.3);
    float grain = nz.a;

    // painted edges rub through to bare steel (1-2.5 cm, in runs)
    float bareW = max(min(lerp(0.0, 0.02, gate), band), 1e-4);
    float bare = (1.0 - smoothstep(bareW * 0.5, bareW, e + (rag - 0.5) * 0.008)) * step(0.001, bareW) * wp.paintChips * amt * has;
    // rust blooms from the edges (wider in runs and at corners) and pools along the bottom edge of a wall
    float rustW = max(min(0.03 * gateR + 0.04 * exp(-corner / 0.02) * gateC, band), 1e-4);
    float edgeRust = (1.0 - smoothstep(rustW * 0.4, rustW, e + (rag - 0.5) * 0.012)) * step(0.002, rustW);
    float pool = 0.0;
    [branch] if (nearEdge)
    {
        float poolH = max(lerp(0.0, 0.09, smoothstep(0.35, 0.8, wm_vnoise(float2(mp.x * 4.3, 1.7)))), 1e-4);
        pool = (1.0 - smoothstep(poolH * 0.5, poolH, bottom + (rag - 0.5) * 0.02)) * wallW * step(0.004, poolH);
    }
    // pits: sparse 2-6 mm rust spots, more near the edges
    float2 pc = mp / 0.018;
    float2 pn = floor(pc), pf = frac(pc);
    float3 ph = wf_hash32(pn + 3.3);
    float pitR = lerp(0.08, 0.2, ph.y);
    float pit = step(ph.x, 0.025 + 0.12 * exp(-e / 0.06)) * smoothstep(pitR, pitR * 0.4, length(pf - (0.3 + 0.4 * ph.yz)));
    pit *= saturate(0.012 / pxm);
    float rust = saturate(max(max(edgeRust, pool), pit) * has) * saturate(wp.metalRust * amt * 1.25);
    // run-off stains below: 1.2 cm columns across the face; a column carries a stain from a source above it (the top
    // edge, a corner, a pit row) down a random length; narrow, tapering, translucent
    float stain = 0.0;
    [branch] if (has > 0.5 && F.w > 0.0 && wallW > 0.5)
    {
        float cw = 0.012, cid = floor(F.x / cw);
        float3 h = wf_hash32(float2(cid, 71.3));
        float nearSide = exp(-min(F.x, F.z - F.x) / 0.05);                  // water runs off at the face's sides
        float src = F.w * lerp(0.55, 1.0, h.y);                             // where the stain starts (m up the face)
        float below = src - F.y;
        float L = lerp(0.04, 0.35, h.z * h.z) * (1.0 + nearSide);
        float t = saturate(below / L);
        float w = lerp(0.35, 0.12, t);
        float col = step(h.x, 0.16 + 0.5 * nearSide) * step(0.0, below) * (1.0 - smoothstep(0.4, 1.0, t))
                  * smoothstep(w, w * 0.3, abs(frac(F.x / cw) - 0.5 + (wm_vnoise(float2(F.y * 9.0, cid)) - 0.5) * 0.3));
        stain = col * saturate((cw / pxm - 1.5) * 0.5) * wp.metalRust * amt;
    }
    // zinc bloom (white rust on galvanized steel), v3 (2026-10-02 late, user: "the pattern is still too repeating"): noise
    // patches spread over every face read as a printed camouflage, however the noise was tiled. White rust grows where
    // the water stands and runs, so it follows the face frame: a ragged tide up from a face's bottom edge (2-20 cm, its
    // height wandering along the face), sparse 2.5 cm runs down from the top edge, a seam along the edges, puddle patches
    // on the tops - and on the open face only wp.zincSpread of a broad warped bloom
    float zinc = 0.0;
    [branch] if (wp.galvanized > 0.001)
    {
        float zf = 0.0, zr = 0.0;
        if (has > 0.5 && wallW > 0.5 && bottom < 0.22)                  // (the tide reaches 21 cm; it tested < 100 m)
        {
            float tideH = lerp(0.02, 0.2, smoothstep(0.2, 0.85, wm_vnoise(float2(mp.x * 2.3, 4.7))));
            zf = 1.0 - smoothstep(tideH * 0.5, tideH, bottom + (rag - 0.5) * 0.025);
        }
        if (has > 0.5 && F.w > 0.12 && wallW > 0.5)
        {
            float cw = 0.025, cid = floor(F.x / cw);
            float3 h = wf_hash32(float2(cid, 133.7));
            float t = saturate((F.w - F.y) / lerp(0.04, 0.35, h.y * h.y));   // m under the top edge, per run length
            zr = step(h.x, 0.22) * (1.0 - smoothstep(0.3, 1.0, t)) * smoothstep(lerp(0.4, 0.15, t), 0.05, abs(frac(F.x / cw) - 0.5))
               * saturate((cw / pxm - 1.5) * 0.5) * 0.8;
        }
        float ze = (1.0 - smoothstep(0.003, lerp(0.006, 0.03, gate), e + (rag - 0.5) * 0.006)) * 0.75;
        float b = wm_fbm(mp * 1.6 + 2.9);
        float zp = flat ? smoothstep(0.55, 0.8, b) * 0.8 : 0.0;
        float zo = smoothstep(0.62, 0.9, b) * wp.zincSpread;
        zinc = saturate(max(max(zf, zr), max(ze, max(zp, zo)))) * wp.galvanized * amt * (1.0 - rust);
    }
    // grime on the tops: broad and warped, where the puddles dried (no texture pattern)
    // on up-facing faces; a ramp, not a step at 0.5 (2026-10-04): on a curved face (a dish bowl, a pipe) the step drew
    // the normal's 0.5 contour as a hard dark edge. Box faces (up 0 / 1) are unchanged.
    float grime = 0.0;
    [branch] if (up > 0.3) grime = smoothstep(0.3, 0.7, up) * smoothstep(0.45, 0.8, wm_fbm(mp * 1.1 + 7.3)) * wp.metalGrime * amt;

    float3 rustCol = wp.rustTint * lerp(0.55, 1.5, grain);
    o.Albedo = lerp(o.Albedo, wp.bareColor, bare);                        // bare steel under the paint
    o.Metallic = lerp(o.Metallic, 0.85, bare);
    o.Smoothness = lerp(o.Smoothness, wp.bareSmoothness, bare);
    // zinc bloom: matte, a shade paler - mostly a change of sheen (a dielectric patch on bright metal read as white
    // camouflage at night, where the metal itself only reflects the dark sky)
    o.Albedo = lerp(o.Albedo, o.Albedo * 1.1 + 0.02, zinc * 0.6);
    o.Metallic = lerp(o.Metallic, o.Metallic * 0.7, zinc);
    o.Smoothness = lerp(o.Smoothness, 0.25, zinc * 0.8);
    o.Albedo = lerp(o.Albedo, rustCol, rust);
    o.Metallic = lerp(o.Metallic, 0.0, rust);
    o.Smoothness = lerp(o.Smoothness, wp.rustSmoothness, rust);
    // the stain tints what is under it (lighter, more orange than the rust itself) and leaves it half metallic
    o.Albedo = lerp(o.Albedo, o.Albedo * 0.45 + wp.rustTint * 1.6, stain * 0.55);
    o.Metallic = lerp(o.Metallic, o.Metallic * 0.5, stain);
    o.Albedo *= 1.0 - 0.5 * saturate(grime);
    return saturate(rust + 0.5 * stain + 0.6 * zinc + 0.5 * grime);
}

// one neighbour cell o of the pixel's cell c (f = the pixel in its cell): its bead, when it covers the pixel more
void wm_beadCell(float2 c, float2 o, float2 f, float wall, WetMetalParams wp, inout float3 best)
{
    float3 h = wf_hash32(c + o + 17.0);
    if (h.z > wp.beadDensity) return;
    float2 centre = o + 0.2 + 0.6 * h.xy;
    float r = lerp(0.14, 0.34, frac(h.x * 7.13 + h.y * 3.1));
    // OTT City Streets: a bead the rain has just brought (its threshold in the last sixth under the number) is small yet
    r *= lerp(1.0, lerp(0.4, 1.0, saturate((wp.beadDensity - h.z) / max(0.16 * wp.beadDensity, 1e-4))), _BeadRain);
    float2 d = f - centre;
    // teardrop: the water sags, the lower half is fuller than the upper
    d.y *= lerp(1.0, d.y < 0.0 ? 0.62 : 1.35, wall);
    float rr = dot(d, d) / (r * r);
    if (rr >= 1.0) return;
    float hgt = sqrt(1.0 - rr);
    // spherical cap: the normal leans away from the centre, most at the rim
    float2 tilt = d / r * 0.85;
    float cover = smoothstep(1.0, 0.8, rr);
    if (cover > best.z) best = float3(tilt, cover);
}

// Beads in the surface frame p (metres): cells of 2.5 bead sizes, one bead per cell (present with wp.beadDensity), a
// random radius; on walls (wall = 1) they sag into teardrops. Returns (tilt along x, tilt along y, cover).
float3 wm_beads(float2 p, float wall, WetMetalParams wp)
{
    float cell = wp.beadSize * 2.5;
    float2 q = p / cell;
    float2 c = floor(q);
    float2 f = frac(q);
    float3 best = 0;
    // a bead sits 0.2-0.8 into its cell with r <= 0.34, its sagging lower half reaching 0.34 / 0.62 = 0.55 below the
    // centre: a neighbour reaches at most 0.14 across the left, right and bottom edges and 0.35 down across the top one,
    // so the 2 x 2 cells on the pixel's side hold every bead that can cover it - visited in the 3 x 3 walk's order, so
    // ties resolve the same (exact, 2026-10-08)
    float2 o0 = float2(f.x < 0.5 ? -1.0 : 0.0, f.y < 0.5 ? -1.0 : 0.0);
    [unroll] for (int j = 0; j <= 1; j++)
    [unroll] for (int i = 0; i <= 1; i++)
        wm_beadCell(c, o0 + float2(i, j), f, wall, wp, best);
    return best;
}

// The wear and the wet layer on a surface whose Standard LV base is set (o.Normal in tangent space, on entry and on exit).
// P = world position, wT / wB / gN = the pixel's tangent frame in world space (WorldNormalVector of x, y, z; gN
// normalised), faceUV = the kit's face frame (uv2.xy, uv3.xy), ride = WetMetalRide of the vertex colour.
// META: only the wear (the bake sees the rusty albedo).
// The patterns run on Pp, P moved with a sliding door leaf (DoorAnim.cginc; Pp = P everywhere else); the dry boxes and
// the pixel footprint stay on P.
// ride > 0.5 (2026-11-16, the roof car; user: "the raindrops are fixed in world space and dont move with the vehicle"):
// a mesh that travels carries its water along. Its vertex colours have green 0 (WetMetalRide; RoofCarBuilder.PartMesh
// writes it, every other mesh has green 1), and the whole layer then runs in the renderer's own frame: Pp in object
// space, in metres (a uniform scale is taken out), and the pixel's tangent frame turned into object space with it, so
// the beads, runners and rings keep their place on the body through every turn, bank and pitch, and "down" is the
// body's own down. The frame comes back out in tangent space, so nothing has to be turned back.
float WetMetalRide(float4 vertexColour) { return step(vertexColour.g, 0.5); }

// OTT City Streets: the glint of a bead (n its normal in the world, v towards the eye) in the light volumes' light.
// ONE lobe for all three colours, towards where most of the light comes from (the channels' L1 summed by how bright
// the eye takes each). A lobe a channel (round 118's first form) drew a white lamp as a red, a green and a blue dot
// wherever the three directions differ, and they differ nearly everywhere (the sky's blue comes from elsewhere than
// the lamps' red); the user, round 120: "being very close to e.g. a white light source gives a rainbow pattern on
// the drops". Its colour is the three channels' own amounts (a lamp's irradiance is about twice its L1's length, a
// lobe passes a quarter of it), all three less by as much as the channels disagree: light from all round is no
// glint. Without Fresnel: the caller's.
float wm_ggx(float nh, float a)
{
    float a2 = a * a, d = (nh * a2 - nh) * nh + 1.0;
    return a2 / (UNITY_PI * d * d + 1e-7);
}
float3 WetBeadGlint(float3 n, float3 v, float3 L1r, float3 L1g, float3 L1b, float alpha)
{
    float3 len = float3(length(L1r), length(L1g), length(L1b));
    float3 lum = float3(0.2126, 0.7152, 0.0722);
    float3 sum = L1r * lum.r + L1g * lum.g + L1b * lum.b;
    float sl = length(sum);
    float agree = sl / max(dot(len, lum), 1e-6);
    float nh = saturate(dot(n, normalize(sum / max(sl, 1e-6) + v)));
    return wm_ggx(nh, alpha) * len * (0.5 * agree);
}

void WetMetalLayer(inout SurfaceOutputStandardLV o, float3 P, float3 wT, float3 wB, float3 gN, float4 faceUV, WetMetalParams wp, float ride)
{
    float3 tn = o.Normal;
    float wornDull = 0.0;
    wm_glint = 0.0; wm_glintN = float3(0.0, 1.0, 0.0);    // OTT City Streets
    float3 Pp = P + CyrusDoorPatternShift();
    [branch] if (ride > 0.5)
    {
        float3x3 m = (float3x3)unity_ObjectToWorld;
        float s = length(float3(m._m00, m._m10, m._m20));
        Pp = mul(unity_WorldToObject, float4(P, 1.0)).xyz * s;
        wT = mul(wT, m) / s; wB = mul(wB, m) / s; gN = normalize(mul(gN, m));   // row vector x matrix = the inverse turn
    }
#if defined(UNITY_PASS_META)
    [branch] if (wp.metalWear > 0.001) wornDull = wm_wear(o, Pp, gN, 0.03, faceUV, wp);   // the bake sees the rusty albedo
#else
  #if !defined(WETV_NOMWEAR)                            // (WETV_*: cost variants, PerfLayerProbeSetup "wetv")
    [branch] if (wp.metalWear > 0.001)
        wornDull = wm_wear(o, Pp, gN, 2.0 * distance(P, _WorldSpaceCameraPos) / (unity_CameraProjection._m11 * _ScreenParams.y), faceUV, wp);
  #endif
    float outside = wm_outside(P);
    float t = WetTime();
    float3 rainNow = UdonRainNow();                   // x impacts, y running water, z wetness (RainState.cginc)
    float flow = lerp(0.25, 1.0, rainNow.y);
    float up = gN.y;
    // surface frame: flat tops AND undersides on world xz, walls and slopes on (along the edge, height) so water runs
    // downhill. An underside on the wall frame has one constant y: its beads stood in a single row along the whole cable
    // tray (user 2026-10-02: "from below the trussing shows a long line")
    // a disc face (the dish bowls, wm_DiscFrame) keeps its own continuous frame: x along cross(up, n), as the dish's
    // FaceUV runs, y up its plane, so the runners still run downhill
    bool disc = faceUV.w < -1.5;
    bool flatAny = abs(up) > (disc ? 0.97 : 0.9);
    float3 T = disc ? normalize(float3(gN.z, 0, -gN.x) + float3(1e-5, 0, 0)) : wf_wallAxis(gN);   // snapped to the world axes (2026-10-02)
    float2 wallUV = disc ? wm_DiscFrame(faceUV) : float2(dot(Pp, T), Pp.y);
    float2 mp = flatAny ? Pp.xz : wallUV;
    // the noise reads' derivatives before the per-pixel return below (2026-10-31): taken after it, a quad straddling a dry
    // box's edge differenced against the returned pixels' stale values - mip noise along those edges
    float2 uS1 = mp * 0.8, uS2 = float2(mp.x * 1.2, mp.y * 0.25 + t * 0.03 * wp.filmFlow * flow);
    float2 dS1x = ddx(uS1), dS1y = ddy(uS1), dS2x = ddx(uS2), dS2y = ddy(uS2);
    float2 uP1 = Pp.xz * 0.37, uP2 = Pp.xz * 0.09 + 3.1;
    float2 dP1x = ddx(uP1), dP1y = ddy(uP1), dP2x = ddx(uP2), dP2y = ddy(uP2);
    [branch] if (outside * wp.wetness < 0.001)
        return;

    float3 n = normalize(wT * tn.x + wB * tn.y + gN * tn.z);
    float rain = rainNow.z;
    float wallW = 1.0 - smoothstep(0.55, 0.75, abs(up));
    float flatW = smoothstep(0.85, 0.95, up);
    bool flatTop = up > 0.9;
    float3 mT = flatAny ? float3(1, 0, 0) : T;
    float3 mB = flatAny ? float3(0, 0, 1) : normalize(cross(T, gN));
    // metres per pixel (a clamped distance footprint: fwidth explodes at grazing angles)
    float pxm = 2.0 * distance(P, _WorldSpaceCameraPos) / (unity_CameraProjection._m11 * _ScreenParams.y);

    // ---------------------------------------------------------------- film
    // undersides stay drier: ramped across up -0.45 .. -0.15 (a step at -0.3 drew a hard edge across curved backs)
    float under = smoothstep(-0.45, -0.15, up);
    float wet = wp.wetness * outside * lerp(wp.undersideWet, 1.0, under) * lerp(0.55, 1.0, rain);
    float streak;
  #if defined(_WETLITE)
    // OTT City Streets, the light form: one read of the noise (a prop is smaller than the 3 m at which its tiling shows)
    [branch] if (flatAny) streak = tex2Dgrad(_WetNoise, uS1, dS1x, dS1y).g;
    else streak = tex2Dgrad(_WetNoise, uS2, dS2x, dS2y).b;
  #else
    [branch] if (flatAny) streak = wf_noise_st_grad(uS1, dS1x, dS1y).g;     // (both sides were read until 2026-10-31)
    else streak = wf_noise_st_grad(uS2, dS2x, dS2y).b;
  #endif
    float film = wet * lerp(0.6, 1.0, streak);
    o.Albedo *= lerp(1.0, wp.wetDarken, film * (1.0 - 0.6 * o.Metallic));
    o.Smoothness = lerp(o.Smoothness, max(o.Smoothness, wp.wetGloss * lerp(0.85, 1.0, streak) * (1.0 - 0.5 * wornDull)), film);

    // ---------------------------------------------------------------- beads
    float beadPx = wp.beadSize / max(pxm, 1e-5);
    // OTT City Streets: the number of beads follows the rain: none when it is off, half in light rain, the row's in
    // heavy rain, a third more in storm rain
    wp.beadDensity *= lerp(1.0, rain * (1.0 + 0.35 * saturate((UdonWeather().x - 1.0) / 0.45)), _BeadRain);
    float beadAmp = wet * smoothstep(1.2, 3.0, beadPx) * lerp(0.35, 1.0, under);
  #if !defined(WETV_NOMBEADS)
    [branch] if (beadAmp > 0.01 && wp.beadDensity > 0.0)
    {
        float3 b = wm_beads(mp + (flatTop ? 0.0 : float2(0.0, 0.0)), wallW, wp);
        float cover = b.z * beadAmp;
        // OTT City Streets: the bead's normal and its glint's lobe for the atlas shader's light (a bead is 0.6 of its
        // size in radius on the mean and its normal turns by 0.75 across that); the surface's reflection takes
        // wm_beadMirror of the bead's normal and gloss (0: it runs on under the bead)
        float3 beadN = normalize(n + (mT * b.x + mB * b.y) * wp.beadStrength * cover);
        wm_glint = float2(cover, max(0.06, 1.25 * _BeadGlintWidth / max(beadPx, 1e-3)));
        wm_glintN = ride > 0.5 ? normalize(mul((float3x3)unity_ObjectToWorld, beadN)) : beadN;
        [branch] if (wm_beadMirror > 0.001)
        {
            n = normalize(lerp(n, beadN, wm_beadMirror));
            o.Smoothness = lerp(o.Smoothness, wp.beadGloss, cover * wm_beadMirror);
        }
        o.Albedo *= lerp(1.0, 0.9, cover);
    }
  #endif
    // far away the beads average into a slightly glossier film
    o.Smoothness = lerp(o.Smoothness, max(o.Smoothness, wp.beadGloss * 0.9), wet * wp.beadDensity * 0.35 * (1.0 - smoothstep(1.2, 3.0, beadPx))
                                                                                 * wm_beadMirror);   // OTT City Streets

    // ---------------------------------------------------------------- rivulets (walls)
    float rivGate = wallW * wet * saturate((wp.rivWidth / max(pxm, 1e-5) - 2.0) / 4.0);
  #if !defined(WETV_NOMRUNNERS) && !defined(_WETLITE)   // OTT City Streets: no running drops in the light form
    [branch] if (rivGate > 0.01 && wp.rivDensity > 0.0 && _UdonQuality < 1.5)   // QUALITY PERFORMANCE: no running drops (WetCommon.cginc)
    {
        RainRunner rv = WallRunnersD(wallUV, t, wp.rivWidth, flow, max(pxm, 1e-5), wp.rivDensity);   // RainRunners.cginc, metres
        float rf = rv.film * rivGate, rs = rv.soak * rivGate;
        o.Albedo *= lerp(1.0, 0.88, rs) * lerp(1.0, 0.9, rf);
        o.Smoothness = lerp(o.Smoothness, wp.rivGloss, saturate(rf * 1.5));
        n = normalize(n + (T * rv.tilt.x + mB * rv.tilt.y) * wp.rivStrength * rivGate);
    }
  #endif

    // ---------------------------------------------------------------- puddles and rain rings (flat tops)
    float puddle = 0.0;
  #if !defined(_WETLITE)                                // OTT City Streets: no standing water and no rings in the light form
    [branch] if (flatW > 0.0 && wp.puddleAmount > 0.0)
    {
        float pn = lerp(wf_noise_st_grad(uP1, dP1x, dP1y).g, wf_noise_st_grad(uP2, dP2x, dP2y).g, 0.55);
        puddle = smoothstep(0.0, 0.035, pn - (1.0 - wp.puddleAmount) * 0.75 - 0.1) * flatW * wet;
        o.Albedo *= lerp(1.0, wp.puddleDark, puddle);
        o.Smoothness = lerp(o.Smoothness, wp.puddleGloss, puddle);
        n = normalize(lerp(n, gN, puddle));
    }
    float ringAmp = wp.rippleStrength * rainNow.x * flatW * wet * lerp(0.3, 1.0, puddle);
    ringAmp *= smoothstep(0.7, 2.0, 0.06 * _RingCell / max(pxm, 1e-5));
    [branch] if (ringAmp > 0.001)
    {
        float2 g = RippleGrad(Pp.xz, t);
        n = normalize(n - float3(g.x, 0, g.y) * ringAmp);
    }
  #endif

    // back to tangent space for the lighting (the basis columns are orthonormal enough for a pixel)
    o.Normal = normalize(float3(dot(n, wT), dot(n, wB), dot(n, gN)));
    if (_WetDebug > 0.5)
    {
        o.Albedo = float3(film, puddle, outside);
        o.Emission = o.Albedo * 0.5;
    }
#endif
}

#endif
