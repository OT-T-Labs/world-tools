// OTT Labs/Wet Facade: wear and tear on the dry concrete (2026-10-02, user: "add some wear and tear to outside surfaces
// with concrete like the walls and balcony and roof tops"). Wear() returns what the dry surface turns into - an albedo
// multiplier and a smoothness lerp - before ApplyWet() wets it, so every stain stays visible in the rain. The META pass
// applies the same albedo, so Bakery bounces off the worn facade.
//   - drip streaks: dirty water runs over every exposed top edge (parapets, copings, sills, ledges, the bottom of an
//     opening) and down the face below: 7.5 cm runs of different length and strength, more of them under the ends of
//     a sill, wide fainter washes and a dark band right under the edge; a share of the runs are pale lime
//     (_WearMask.r = distance below the edge, .a = closeness to the edge's ends)
//   - soot: sheltered walls and soffits (low rain exposure, _WetMask.g) are darker, no rain washes them
//   - base grime: splash-back dirt with a ragged top on the lowest ~30 cm of a wall standing on a floor (_WetMask.a)
//   - floors: sediment along the walls (_WetMask.a); tide marks round the puddles live in ApplyWet (they follow the
//     water level noise)
//   - worn edges: convex edges (_WearMask.g = closeness, 30 cm) wear in a soft band that shows the paler concrete
//     (v2: no tiled pattern, _ChipSoft blurs the outline)
//   - cracks: traced by WearMaskBaker (from the corners of openings, up and down the walls, across the slabs; they
//     taper, branch and stop at edges): a ragged core, a damp halo, lime runs below the leaking wall cracks
//   - spots (_SpotStyle): damp stains with tide lines, mould colonies, lichen crusts, or all of them
//   - joints: dirt in the 1 m slab joints, short seepage runs below the 1.5 m wall panel joints
//   - rust: orange-brown runs below the steel fixtures (_WearMask.b, 2.5 m)
//   - mottling: slow tone variation of the pours
// _WearMask comes from WearMaskBaker (Assets/Cyrus/Editor). Without one (black) only the procedural parts show (the
// roof stair bulkhead's X Roof Concrete). Docs/Wet/README.md "Wear and tear".

#ifndef FACADE_WEAR_INCLUDED
#define FACADE_WEAR_INCLUDED

#include "WetCommon.cginc"

sampler2D _WetMask;
sampler2D _WearMask;
sampler2D _CrackMask;
sampler2D _MacroMap;      // Wet Facade's macro layer (CYRUS_FACADE_MACRO, 2026-10-12): read through the mask uv like the masks
float _WearAmount, _StreakAmount, _StreakLength, _LimeShare, _SootAmount, _GrimeAmount;
float _ChipAmount, _ChipWidth, _ChipSoft, _CrackAmount, _RustAmount, _MottleAmount, _WearDebug, _SpotStyle, _SpotAmount, _JointsOn;
float _TideAmount, _TideRise;
float4 _RustTint;

struct WearResult
{
    float3 albedoMul;
    float smoothMul, smoothAdd;   // smoothness' = smoothness * smoothMul + smoothAdd (a chain of lerps)
    float dull;                   // 0..1: how much duller the rain film is over the dirt (ApplyWet). Wet walls at night
                                  // are mostly reflection, so a stain only reads where the film mirrors less of the sky
    float spotTh;                 // the damp stains' threshold (fw_damp): the bake stores it, the outline stays live
    float3 debug;
};

void fw_lerpSmooth(inout WearResult o, float target, float amount)
{
    o.smoothMul *= 1.0 - amount;
    o.smoothAdd = o.smoothAdd * (1.0 - amount) + target * amount;
}

float fw_vnoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = wf_hash22(i).x, b = wf_hash22(i + float2(1, 0)).x, c = wf_hash22(i + float2(0, 1)).x, d = wf_hash22(i + 1.0).x;
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

// the detail noise inside a branch: no implicit derivatives there, the mip comes from the pixel footprint instead
// (freq = noise tiles per metre along the finer axis; the texture is 512 px)
float4 fw_noiseLod(float2 uv, float freq, float pxm)
{
    return tex2Dlod(_WetNoise, float4(uv, 0, max(0.0, log2(pxm * freq * 512.0))));
}

// metres per pixel at P (the distance footprint; fwidth explodes at grazing angles)
float WearPixelMetres(float3 P)
{
    return 2.0 * distance(P, _WorldSpaceCameraPos) / (unity_CameraProjection._m11 * _ScreenParams.y);
}

// where design_textures.py painted the joints: floors every 1 m of world x / z, walls every 2 m along the face and
// 1.5 m of height (debug view 5 draws them over the scene to check the alignment)
float3 fw_seamDebug(float3 P, float2 mp, bool flatTop)
{
    float2 period = flatTop ? float2(1.0, 1.0) : float2(2.0, 1.5);
    float2 d = abs(frac(mp / period + 0.5) - 0.5) * period;
    float l = 1.0 - smoothstep(0.004, 0.012, min(d.x, d.y));
    return float3(l, 0.15, 0.15);
}

// ---------------------------------------------------------------- cracks (traced by WearMaskBaker, _CrackMask)
// v2 (2026-10-02, user: "build a better crack generator"): the cell-border network read as a regular polygon net.
// The baker traces real paths - diagonally away from the corners of openings, up and down the walls, across the
// slabs - as random walks that taper, branch and stop at the edges, and stores a SIGNED distance to them (exact
// under bilinear filtering). Here: a ragged core of the stored width, a damp halo (water wicks into the concrete
// round a crack: that band is what reads from a few metres on), pale lime runs below the leaking wall cracks.
// A function of its own since 2026-11-18: the cracks stay live over the baked wear (WearBaked) - a crack is
// millimetres wide, a texel of the bake a centimetre. Multiplies the albedo; returns what it adds to the dull sum
// (before the amount). Call it outside branches (the mask read takes its derivatives).
float fw_cracks(inout WearResult o, float2 uv, float2 mp, float2 wallUV, float wallW, float pxm, float amt, out float crack)
{
    float4 Cm = tex2D(_CrackMask, uv);
    float halo = 0, efflo = 0;
    crack = 0;
    [branch] if ((Cm.g > 0.004 || Cm.a > 0.004) && _CrackAmount > 0)
    {
        float cd = abs(Cm.r * 2.0 - 1.0) * 0.04;                           // m to the centre line (WearMaskBaker CrackReach)
        float hw = Cm.g * 0.003;                                           // half width (CrackMaxHalf)
        float jag = (fw_vnoise(mp * 240.0) - 0.5) * 0.0011 + (fw_vnoise(mp * 61.0 + 3.7) - 0.5) * 0.0016;
        float wv = max(hw, pxm * 0.6);
        crack = saturate(1.0 - max(cd + jag, 0.0) / wv) * saturate(hw / wv * 1.3);
        halo = exp(-cd / (0.007 + hw * 5.0)) * Cm.a * saturate(0.04 / pxm);
    }
    [branch] if (Cm.b > 0.004 && wallW > 0.3 && _CrackAmount > 0)
    {
        float ld = (1.0 - Cm.b) * 0.5;                                     // m below the crack (WearMaskBaker LimeReach)
        float cw = 0.035, cid = floor(wallUV.x / cw);
        float3 h = wf_hash32(float2(cid, 41.3));
        float t = saturate(ld / (0.5 * lerp(0.3, 1.0, h.y)));
        float run = step(h.x, 0.55) * lerp(0.5, 1.0, h.z) * smoothstep(lerp(0.4, 0.15, t), 0.05, abs(frac(wallUV.x / cw) - 0.5))
                  * (1.0 - smoothstep(0.2, 1.0, t)) * saturate((cw / pxm - 1.5) * 0.5);
        efflo = saturate(run + 0.25 * exp(-ld / 0.05));
    }
    o.albedoMul *= 1.0 - 0.9 * saturate(crack * _CrackAmount * amt);
    o.albedoMul *= 1.0 - 0.5 * saturate(halo * _CrackAmount * amt);
    o.albedoMul *= 1.0 + 2.0 * saturate(efflo * _CrackAmount * amt);
    return (1.2 * crack + 0.7 * halo + 0.6 * efflo) * _CrackAmount;
}

// ---------------------------------------------------------------- damp stains (_SpotStyle 1 / 4)
// irregular stains of 15-80 cm with a faint tide line; th = where the field breaks through (lower where water comes
// from: under the drip edges, the foot of a wall, sheltered faces, round the puddles). A function of its own since
// 2026-11-18: over the baked wear the outline stays live against the baked threshold - baked, the 2 cm tide line and
// the ragged outline went soft within a few metres. Two-layer noise, not the stochastic lattice (2026-10-02):
// thresholded, the lattice's kinks drew zig-zags along the copings, one row of 32 cm triangles down every edge.
// Call it outside branches (the noise reads take their derivatives).
float fw_damp(float2 mp, float th, float pxm)
{
    float fA = wf_noise_2l(mp * 0.9 + 3.3).g, fB = wf_noise_2l(mp * 2.3 + 7.1).g;
    // with the noise spread (std ~0.11) the threshold leaves ~2 % of a dry face and ~15 % of a wet one stained
    float f = fA * 0.65 + fB * 0.35;
    float inside = smoothstep(th, th + 0.1, f);                            // soft: damp fades out into the dry concrete
    float rimS = smoothstep(th - 0.008, th + 0.004, f) * (1.0 - smoothstep(th + 0.008, th + 0.03, f));
    float lines = saturate(0.04 / pxm);                                    // the tide line is ~2 cm: gone when sub-pixel
    return saturate(inside * 0.6 + rimS * 0.22 * lines);
}
float fw_dampOn() { return ((_SpotStyle > 0.5 && _SpotStyle < 1.5) || _SpotStyle > 3.5) ? 1.0 : 0.0; }

// WEAR_BAKE_PASS (Hidden/Cyrus/Wear Bake, WearBake.cs): everything but the cracks and the damp stains' outline, the
// dull sum closed without them
WearResult Wear(float3 P, float3 gN, float2 uv, float pxm)
{
    WearResult o;
    o.albedoMul = 1; o.smoothMul = 1; o.smoothAdd = 0; o.dull = 0; o.debug = 0; o.spotTh = 0.73;
#if defined(WETV_NOWEAR)                                                   // (WETV_*: cost variants, PerfLayerProbeSetup "wetv")
    return o;
#endif
    float amt = _WearAmount;                                               // every part scales with it (0 = none)
    float4 M = tex2D(_WetMask, uv);
    float4 Wm = tex2D(_WearMask, uv);
    float up = gN.y;
    float wallW = 1 - smoothstep(0.55, 0.75, abs(up));
    bool flatTop = up > 0.9;
    // the wall frame's horizontal axis, snapped to the world axes (WetCommon.cginc wf_wallAxis, 2026-10-02: the columns of
    // a coping sheared into chevrons at every segment joint)
    float3 T = wf_wallAxis(gN);
    float2 wallUV = float2(dot(P, T), P.y);
    float2 mp = abs(up) > 0.9 ? P.xz : wallUV;                              // soffits too (the wall frame is 1-D there)
    pxm = max(pxm, 1e-5);

    // ---------------------------------------------------------------- mottling: the pours differ a little in tone
    float4 nm = wf_noise_st(mp * 0.19 + 5.7);
    float mot = nm.g;
    o.albedoMul *= 1.0 + (mot - 0.5) * 2.0 * _MottleAmount * amt;
    // blotches: old stains and worn spots that hold less of the rain film - on wet concrete the patchy sheen is what
    // reads, mostly on the floors
    float blot = smoothstep(0.6, 0.8, mot) * (flatTop ? 1.0 : 0.4);      // the darkest pours (round Worley blobs read as spots)
    o.albedoMul *= 1.0 - 0.3 * blot * amt;
    o.dull += 0.55 * blot;

    // ---------------------------------------------------------------- soot on sheltered walls and soffits
    float sootW = up < -0.3 ? 1.0 : wallW;
    float soot = (1.0 - M.g) * sootW * lerp(0.6, 1.25, mot) * _SootAmount * amt;
    o.albedoMul *= 1.0 - 0.5 * saturate(soot);
    o.dull += 0.5 * saturate(soot);

    // ---------------------------------------------------------------- drip streaks under the edges
    float streakD = 0, streakL = 0;
    [branch] if (Wm.r > 0.004 && wallW > 0.3)
    {
        float dist = (1.0 - Wm.r) * 4.0;                                   // m below the edge (WearMaskBaker DripReach)
        float ends = Wm.a;
        float s = wallUV.x, y = P.y;
        float cw = 0.11;
        float cid = floor(s / cw);
        float3 h = wf_hash32(float2(cid, 3.7));
        float present = step(h.x, 0.55 + 0.4 * ends);                     // a sill sheds its water at the ends
        float L = _StreakLength * lerp(0.25, 1.0, h.y) * (1.0 + 0.6 * ends);
        float strength = lerp(0.55, 1.0, h.z);
        float wander = (fw_vnoise(float2(y * 0.9, cid * 1.37)) - 0.5) * 0.24;
        float t = saturate(dist / L);
        float halfW = lerp(0.42, 0.2, t);                                  // wide where it leaves the edge, thinning out
        float prof = smoothstep(halfW, halfW * 0.25, abs(frac(s / cw) - 0.5 - wander));
        float fade = 1.0 - smoothstep(0.35, 1.0, t);                       // strong, then it runs out
        float brk = lerp(0.55, 1.0, fw_noiseLod(float2(s * 3.1, y * 0.37), 3.1, pxm).b);
        float run = present * strength * prof * fade * brk;
        run = lerp(0.2 * fade, run, saturate((cw / pxm - 1.5) * 0.5));    // under ~2 px per run: the average, no moire
        // thin dribbles between the runs: 2.5 cm columns, shorter
        float cw3 = 0.025, cid3 = floor(s / cw3);
        float3 h3 = wf_hash32(float2(cid3, 21.7));
        float t3 = saturate(dist / (_StreakLength * lerp(0.08, 0.5, h3.y)));
        float drib = step(h3.x, 0.3) * lerp(0.4, 0.9, h3.z) * smoothstep(0.3, 0.08, abs(frac(s / cw3) - 0.5)) * pow(1.0 - t3, 1.5);
        drib *= saturate((cw3 / pxm - 1.5) * 0.5);
        run = max(run, drib * brk);
        bool lime = wf_hash32(float2(cid, 9.1)).x < _LimeShare;
        // wide fainter washes, 42 cm columns. v2 (2026-10-02): a straight-sided profile times the depth fade drew V tips
        // that all started at the edge in a fixed grid - on a 30 cm coping face only the tips show, a row of chevrons
        // down the whole roof edge. Now each wash builds up from its own depth below the edge (0-25 cm), its centre is
        // jittered and its profile round (zero at the column border)
        float cw2 = 0.42, cid2 = floor(s / cw2);
        float3 h2 = wf_hash32(float2(cid2, 5.9));
        float3 h2b = wf_hash32(float2(cid2, 15.3));
        float t2 = saturate(dist / (_StreakLength * lerp(0.25, 0.9, h2.y)));
        float x2 = (frac(s / cw2) - 0.5 - (h2b.y - 0.5) * 0.2) / lerp(0.15, 0.19, h2b.z);
        float onset = smoothstep(lerp(0.0, 0.15, h2b.x), lerp(0.06, 0.25, h2b.x), dist);
        float wash = step(h2.x, 0.7) * lerp(0.35, 0.8, h2.z) * exp(-x2 * x2) * onset * (1.0 - smoothstep(0.25, 1.0, t2));
        float band = exp(-dist / 0.25) * 0.6;
        float water = lerp(0.35, 1.0, M.g);                                // how much rain the face gets
        streakD = saturate((lime ? 0.0 : run) + wash * 0.45 + band) * water;
        streakL = lime ? run * water : 0.0;
    }
    o.albedoMul *= 1.0 - 0.8 * saturate(streakD * _StreakAmount * amt);
    o.albedoMul *= 1.0 + 2.2 * saturate(streakL * _StreakAmount * amt);
    o.dull += 1.2 * streakD * _StreakAmount + 0.6 * streakL * _StreakAmount;

    // ---------------------------------------------------------------- panel joints (painted by design_textures.py: floors
    // every 1 m of world x / z, walls every 1.5 m of height - debug view 5 checks the alignment)
    float joint = 0, seep = 0, seepL = 0;
    [branch] if (flatTop && _JointsOn > 0.5)
    {
        // dirt packed into the slab joints, ragged
        float2 jd = abs(frac(P.xz + 0.5) - 0.5);
        [branch] if (min(jd.x, jd.y) < max(0.03, pxm))                 // farther from a joint than its widest (w <= 0.03) it is 0
        {
            float w = 0.01 + 0.02 * fw_vnoise(P.xz * 3.7);
            float wv = max(w, pxm);
            joint = saturate(1.0 - min(jd.x, jd.y) / wv) * (w / wv) * lerp(0.45, 1.0, fw_vnoise(P.xz * 9.3 + 1.7));
        }
    }
    else if (wallW > 0.3 && up > -0.3 && _JointsOn > 0.5)
    {
        // seepage below the horizontal panel joints: short dark runs and pale lime runs
        float jy = floor(P.y / 1.5);
        float below = 1.5 * (1.0 - frac(P.y / 1.5));                       // m below the joint above
        float cw = 0.06, cid = floor(wallUV.x / cw);
        float3 h = wf_hash32(float2(cid, jy + 31.7));
        [branch] if (h.x <= 0.16)                                       // one column in six runs (step(h.x, 0.16))
        {
            float t = saturate(below / lerp(0.12, 0.65, h.y));
            float run = lerp(0.5, 1.0, h.z) * smoothstep(lerp(0.35, 0.15, t), 0.05, abs(frac(wallUV.x / cw) - 0.5))
                      * (1.0 - smoothstep(0.3, 1.0, t)) * saturate((cw / pxm - 1.5) * 0.5);
            run *= lerp(0.5, 1.0, M.g);
            bool limeJ = wf_hash32(float2(cid, jy + 7.3)).x < 0.5;
            seep = limeJ ? 0.0 : run;
            seepL = limeJ ? run : 0.0;
        }
    }
    o.albedoMul *= lerp(float3(1, 1, 1), float3(0.5, 0.5, 0.42), saturate(joint * _GrimeAmount * amt));
    o.albedoMul *= 1.0 - 0.6 * saturate(seep * _StreakAmount * amt);
    o.albedoMul *= 1.0 + 2.2 * saturate(seepL * _StreakAmount * amt);
    o.dull += 0.8 * joint * _GrimeAmount + (0.9 * seep + 0.6 * seepL) * _StreakAmount;

    // ---------------------------------------------------------------- splash-back grime, floor sediment
    float grime = 0, sed = 0;
    [branch] if (M.a > 0.004 && wallW > 0.3)
    {
        float h = (1.0 - sqrt(M.a)) * 0.35;                                // m above the floor (WetFacadeBaker corner)
        float top = 0.16 + 0.12 * fw_vnoise(float2(wallUV.x * 3.3, 7.1)) + 0.05 * fw_vnoise(float2(wallUV.x * 13.0, 2.3));
        float band = smoothstep(top + 0.04, top - 0.06, h);
        float spk = step(0.7, fw_noiseLod(mp * 2.9, 2.9, pxm).a) * smoothstep(top + 0.18, top, h);
        grime = saturate(band * 0.8 + spk * 0.5);
    }
    [branch] if (flatTop && M.a > 0.2)
    {
        float d = (1.0 - sqrt(M.a)) * 0.3;                                 // m from the wall (WetFacadeBaker corner)
        float w = 0.05 + 0.06 * fw_vnoise(P.xz * 2.7);
        sed = smoothstep(w + 0.03, w - 0.02, d) * lerp(0.5, 1.0, fw_noiseLod(P.xz * 1.9, 1.9, pxm).g);
    }
    o.albedoMul *= 1.0 - 0.6 * saturate(grime * _GrimeAmount * amt);
    o.albedoMul *= lerp(float3(1, 1, 1), float3(0.62, 0.56, 0.48), saturate(sed * _GrimeAmount * amt));
    o.dull += 0.7 * (grime + sed) * _GrimeAmount;

    // ---------------------------------------------------------------- rust below steel fixtures
    float rust = 0;
    [branch] if (Wm.b > 0.004 && wallW > 0.3)
    {
        float rd = (1.0 - Wm.b) * 2.5;                                     // m below the fixture (WearMaskBaker RustReach)
        float cw = 0.045, cid = floor(wallUV.x / cw);
        float3 h = wf_hash32(float2(cid, 13.3));
        float t = saturate(rd / (2.5 * lerp(0.15, 1.0, h.y)));
        float x = frac(wallUV.x / cw) - 0.5 - (fw_vnoise(float2(P.y * 1.3, cid)) - 0.5) * 0.25;
        float col = step(h.x, 0.6) * lerp(0.4, 1.0, h.z) * smoothstep(lerp(0.4, 0.15, t), 0.05, abs(x)) * pow(1.0 - t, 1.6);
        col = lerp(0.18 * pow(1.0 - t, 1.6), col, saturate((cw / pxm - 1.5) * 0.5));
        rust = saturate(col + exp(-rd / 0.22) * 0.7);
    }
    o.albedoMul *= lerp(float3(1, 1, 1), _RustTint.rgb, saturate(rust * _RustAmount * amt));
    o.dull += 0.9 * rust * _RustAmount;

    // ---------------------------------------------------------------- worn convex edges
    // v2 (2026-10-02, user: "the wear on the edges of the roof look too repeating, it should be more blurred"): the pale
    // aggregate came from the noise texture tiled every 16 cm and thresholded into crisp patches with black holes - the
    // same camo stamped along every edge. Now a soft worn band: its depth wanders in slow runs, its outline spreads by
    // _ChipSoft (0 = a crisp break, 1 = a blurred one), and the paler concrete inside is mottled by hash value noise
    // (5 and 2 cm, no period along an edge, the finer one fading out under ~2 cm per pixel); no holes.
    float chip = 0, chipTone = 1;
    [branch] if (Wm.g > 0.75 && _ChipAmount > 0)                           // within 7.5 cm of a convex edge
    {
        float e = (1.0 - Wm.g) * 0.3;                                      // m to the edge (WearMaskBaker EdgeReach)
        float wv = _ChipWidth * lerp(0.2, 1.5, smoothstep(0.2, 0.9, fw_vnoise(mp * 2.3 + 1.9)));
        float rag = (fw_vnoise(mp * 17.0 + 3.1) - 0.5) * 0.8 + (fw_vnoise(mp * 41.0 + 4.3) - 0.5) * 0.35 * (1.0 - _ChipSoft);
        float spread = lerp(0.15, 0.9, _ChipSoft);                        // the outline's spread, in band depths
        chip = smoothstep(wv * spread, -wv * spread * 0.7, e - wv * (1.0 + rag));
        chip *= saturate(_ChipWidth * 1.2 / pxm);                         // a band thinner than ~a pixel fades out
        float detail = saturate(0.02 / pxm);
        float m = fw_vnoise(mp * 19.0 + 7.7) * 0.65 + lerp(0.5, fw_vnoise(mp * 53.0 + 2.9), detail) * 0.35;
        chipTone = lerp(1.5, 2.8, smoothstep(0.2, 0.8, m));               // the paler concrete under the worn skin
    }
    o.albedoMul *= lerp(1.0, chipTone, saturate(chip * _ChipAmount * amt));
    fw_lerpSmooth(o, 0.2, 0.6 * saturate(chip * amt));
    o.dull += 0.9 * chip * _ChipAmount;                                    // a worn edge stays matte in the rain

    // ---------------------------------------------------------------- cracks (fw_cracks above; not in the bake)
    float crack = 0;
#if !defined(WEAR_BAKE_PASS)
    o.dull += fw_cracks(o, uv, mp, wallUV, wallW, pxm, amt, crack);
#endif

    // ---------------------------------------------------------------- spots (user, same day: "one that generates these spots")
    // The spots the user saw were round cell blobs of a first blotch layer. _SpotStyle:
    //   1 damp stains: irregular stains of 15-80 cm with a faint tide line where the water comes from (under the drip
    //     edges, the foot of a wall, sheltered faces, round the puddles)
    //   2 mould colonies: soft dark round colonies of 2-15 cm with fuzzy outlines, overlapping in clusters, satellite
    //     speckle round them - the natural form of those spots
    //   3 lichen: pale crusts of 2-5 cm with a lighter rim on the exposed faces and the tops, a few orange ones
    //   4 mixed: all three
    float dampS = 0, lichen = 0, mould = 0;
#if !defined(WETV_NOSPOTS)
    float sMould = ((_SpotStyle > 1.5 && _SpotStyle < 2.5) || _SpotStyle > 3.5) ? 1.0 : 0.0;
    float sLichen = (_SpotStyle > 2.5) ? 1.0 : 0.0;
    float src = saturate(0.35 * Wm.r + 0.8 * sqrt(M.a) + 0.35 * (1.0 - M.g) + (flatTop ? 0.6 * M.b : 0.0));
    o.spotTh = 0.73 - 0.13 * src * smoothstep(0.3, 0.7, mot) * _SpotAmount;
  #if !defined(WEAR_BAKE_PASS)
    dampS = fw_damp(mp, o.spotTh, pxm) * fw_dampOn();                      // (fw_damp above; not in the bake)
  #endif
#if defined(_WEAR_GROWTH)                                                  // styles 2 - 4: compiled in by the material's toggle
    [branch] if (sMould > 0.5)
    {
        float cluster = smoothstep(0.35, 0.75, fw_vnoise(mp * 1.1 + 2.7)) * lerp(0.35, 1.0, src) * (up < -0.3 ? 0.6 : 1.0);
        [branch] if (cluster > 0.02)
        {
            float fuzz = fw_vnoise(mp * 23.0 + 9.1) - 0.5;                 // one outline noise for all colonies (4 cm)
            float2 g = mp / 0.2, n = floor(g), f = frac(g);
            float acc = 0;
            [unroll] for (int j = -1; j <= 1; j++)
            [unroll] for (int i = -1; i <= 1; i++)
            {
                float2 cell = n + float2(i, j);
                float3 h = wf_hash32(cell + 61.7);
                if (h.x > 0.85 * cluster * _SpotAmount) continue;
                float r = lerp(0.12, 0.75, h.y * h.y);                     // 2.4-15 cm, mostly small
                float2 dv = f - (float2(i, j) + 0.15 + 0.7 * wf_hash22(cell + 4.3));
                float d = length(dv) / r + fuzz * 0.45;
                float b = smoothstep(1.0, 0.45, d) * lerp(0.55, 1.0, h.z);
                acc = 1.0 - (1.0 - acc) * (1.0 - b);                       // overlapping colonies merge
            }
            mould = lerp(0.25 * cluster, acc, saturate((0.2 / pxm - 2.0) * 0.5));
            // satellite speckle round the colonies: 1.2 cm cells
            float2 g2 = mp / 0.012, n2 = floor(g2), f2 = frac(g2);
            float3 h2 = wf_hash32(n2 + 5.9);
            float sp = step(h2.x, 0.35 * cluster * _SpotAmount) * smoothstep(lerp(0.12, 0.26, h2.y), lerp(0.06, 0.14, h2.y), length(f2 - (0.25 + 0.5 * h2.yz)));
            mould = max(mould, lerp(0.05 * cluster, sp, saturate((0.012 / pxm - 1.5) * 0.5)));
            o.albedoMul *= lerp(float3(1, 1, 1), float3(0.32, 0.36, 0.3), saturate(mould * amt));
            o.dull += 0.75 * mould;
        }
    }
    [branch] if (sLichen > 0.5)
    {
        float clusterL = smoothstep(0.45, 0.75, fw_vnoise(mp * 0.75 + 5.1)) * lerp(0.2, 1.0, M.g) * (flatTop ? 1.0 : (up < -0.3 ? 0.0 : 0.6));
        [branch] if (clusterL > 0.01)
        {
            float fuzz = fw_vnoise(mp * 90.0 + 1.3) - 0.5;                 // crusty outline (1 cm)
            float2 g = mp / 0.07, n = floor(g), f = frac(g);
            float body = 0, rimL = 0, yel = 0;
            [unroll] for (int j = -1; j <= 1; j++)
            [unroll] for (int i = -1; i <= 1; i++)
            {
                float2 cell = n + float2(i, j);
                float3 h = wf_hash32(cell + 17.3);
                if (h.x > 0.75 * clusterL * _SpotAmount) continue;
                float2 dv = f - (float2(i, j) + 0.2 + 0.6 * h.yz);
                float r = lerp(0.22, 0.65, wf_hash22(cell + 3.1).x);
                float d = length(dv) / r + fuzz * 0.3;
                float b = smoothstep(1.0, 0.82, d);
                body = max(body, b);
                rimL = max(rimL, smoothstep(0.62, 0.9, d) * b);
                yel = max(yel, b * step(0.85, h.z));
            }
            float aa = saturate((0.07 / pxm - 2.0) * 0.5);                // under ~2 px per cell: the average cover
            lichen = lerp(0.18 * clusterL, body, aa);
            // pale enough to read on the wet wall: the crust keeps most of the rain sheen (a dull crust read dark)
            float3 tint = lerp(float3(3.0, 3.2, 2.5), float3(3.8, 2.8, 1.2), yel) * (0.85 + 0.35 * rimL * aa);
            o.albedoMul *= lerp(float3(1, 1, 1), tint, saturate(lichen * amt));
            o.dull += 0.15 * lichen;
        }
    }
#endif
#endif
    o.albedoMul *= 1.0 - 0.4 * saturate(dampS * amt);
    o.dull += 0.6 * dampS;
    o.dull = saturate(o.dull * amt);

    o.debug = 0;
#if defined(_WET_DEBUG)                                                    // the debug views: compiled in by the material's toggle
    [branch] if (_WearDebug > 0.5)                                       // (fw_seamDebug ran on every pixel before 2026-10-31)
    o.debug = _WearDebug < 1.5 ? Wm.rgb : (_WearDebug < 2.5 ? float3(streakD + streakL, chip, crack) :
              (_WearDebug < 3.5 ? float3(rust, saturate(soot), grime + sed) :
              (_WearDebug < 4.5 ? float3(o.dull, o.albedoMul.g * 0.5, 0) :
              (_WearDebug < 5.5 ? fw_seamDebug(P, mp, flatTop) : float3(dampS, lichen, mould)))));
#endif
    return o;
}

// ---------------------------------------------------------------- the baked wear (2026-11-18, WearBake.cs)
// Wear() depends on the world position, the masks and the pixel footprint only, and it was 0.8 ms of the exterior's
// 1.45 ms at lounge_east on the GTX 1070 Ti. WearBake renders it once into the mask uv (the footprint = a texel):
//   _WearBaked   rgb = the albedo factor / WEAR_BAKE_RANGE (sRGB), a = the dull sum, closed
//   _WearBaked2  r = the worn edge's smoothness lerp, g = the moss's static noise sum (WetFacade.cginc ApplyWet:
//                (n1 - 0.5) * 0.6 + (algae - 0.5) * 0.45 * wallW, x WEAR_BAKE_MOSS + 0.5), b = n1 (the tip tint),
//                a = the damp stains' threshold, (th - WEAR_BAKE_TH) / WEAR_BAKE_TH
// The cracks and the damp stains' outline stay live over it (fw_cracks, fw_damp: what is finer than a texel).
// Rebake after the masks or a wear value change: WearBake.Check tells.
#define WEAR_BAKE_RANGE 4.0
#define WEAR_BAKE_MOSS 0.9
#define WEAR_BAKE_TH 0.4
#if defined(_WEAR_BAKED)
UNITY_DECLARE_TEX2D(_WearBaked);
UNITY_DECLARE_TEX2D_NOSAMPLER(_WearBaked2);

// moss: x = the noise sum of the moss field, y = n1 (decoded)
WearResult WearBaked(float3 P, float3 gN, float2 uv, float pxm, out float2 moss)
{
    WearResult o;
    float4 a = UNITY_SAMPLE_TEX2D(_WearBaked, uv);
    float4 b = UNITY_SAMPLE_TEX2D_SAMPLER(_WearBaked2, _WearBaked, uv);
    o.albedoMul = a.rgb * WEAR_BAKE_RANGE;
    o.smoothMul = 1.0 - b.r; o.smoothAdd = 0.2 * b.r;
    o.dull = a.a; o.debug = 0;
    o.spotTh = b.a * WEAR_BAKE_TH + WEAR_BAKE_TH;
    moss = float2((b.g - 0.5) / WEAR_BAKE_MOSS, b.b);
    float up = gN.y;
    float wallW = 1 - smoothstep(0.55, 0.75, abs(up));
    float3 T = wf_wallAxis(gN);
    float2 wallUV = float2(dot(P, T), P.y);
    float2 mp = abs(up) > 0.9 ? P.xz : wallUV;
    pxm = max(pxm, 1e-5);
    float crack;
    float more = fw_cracks(o, uv, mp, wallUV, wallW, pxm, _WearAmount, crack);
    float dampS = fw_damp(mp, o.spotTh, pxm) * fw_dampOn();
    o.albedoMul *= 1.0 - 0.4 * saturate(dampS * _WearAmount);
    o.dull = saturate(o.dull + (more + 0.6 * dampS) * _WearAmount);
    return o;
}
#endif

#endif
