// COPY of WetFacade.cginc of Cyrus Appartment, made by Docs/Scene/port_wet.py, with this world's edits of the wet layer
// (SHADER_EDITS in that tool: what the rain reaches). Do not edit here.
// OTT Labs/Wet Facade: the wet layer over Bakery/Standard (MonoSH) for the exterior shell.
// ApplyWet() edits the FragmentCommonData that FRAGMENT_SETUP built from the facade textures:
//   - wetness from the baked rain exposure (_WetMask.g): darker albedo, a glossy water film that slowly runs down
//   - running drops on walls (RainRunners.cginc): 3-6 mm drops gather, slide down in hops and stop, their trails a
//     wet line in a darker soaked band that dries back
//   - moss (_WetMask.r) broken up by world-space noise, cushions from a moss scan (v3), never under standing water
//   - puddles on floors (_WetMask.b = depth, _PuddleLevel = water level) with flat water and rain ripples
// The mask comes from WetFacadeBaker (Assets/Cyrus/Editor), the noise from Docs/Wet/gen_wet_noise.py. The rain helpers
// (hashes, stochastic noise, rivulets, rain rings) live in WetCommon.cginc, shared with OTT Labs/Wet Metal.
// Rain amount: RainState.cginc (TerminalController's RAIN, faded: impacts in seconds, flow in ~25 s, wetness in ~90 s).
// v2 (2026-09-28): the detail noise is sampled stochastically (wf_noise_st) wherever it covers metres of surface -
// film patches, pools, moss patches, algae - so nothing repeats every noise tile any more (user: "the wetness on the
// concrete looks too repeating"); pools also follow a 11 m field so the water gathers in a few irregular pools.

#ifndef WET_FACADE_INCLUDED
#define WET_FACADE_INCLUDED

#if defined(_FACADE_PIECES)
// One material for the facade's three tile pieces (2026-10-12, optimization round; FacadePieces.cs). The wall /
// concrete / edge submeshes are one, and each piece's uv0 sits PIECE_SPAN x its index further along u - constant per
// triangle, so derivatives and filtering are untouched (the facade's own uv0 stays within +-128). The fragment takes the
// index back and samples that piece's maps with its tiling, everything through the wall albedo's sampler (the Standard
// maps are not sampled then). Matches Standard's MetallicSetup / PerPixelWorldNormal / Emission for _METALLICGLOSSMAP,
// _NORMALMAP and _EMISSION.
#define PIECE_SPAN 256.0
UNITY_DECLARE_TEX2D(_Piece0Tex);
UNITY_DECLARE_TEX2D_NOSAMPLER(_Piece0Bump); UNITY_DECLARE_TEX2D_NOSAMPLER(_Piece0MS);
UNITY_DECLARE_TEX2D_NOSAMPLER(_Piece1Tex); UNITY_DECLARE_TEX2D_NOSAMPLER(_Piece1Bump); UNITY_DECLARE_TEX2D_NOSAMPLER(_Piece1MS);
UNITY_DECLARE_TEX2D_NOSAMPLER(_Piece2Tex); UNITY_DECLARE_TEX2D_NOSAMPLER(_Piece2Bump); UNITY_DECLARE_TEX2D_NOSAMPLER(_Piece2MS);
UNITY_DECLARE_TEX2D_NOSAMPLER(_Piece2Emi);
float4 _Piece0ST, _Piece1ST, _Piece2ST;
half4 _Piece2EmiColor;

FragmentCommonData FacadePieceSetup(float4 i_tex, float3 i_eyeVec, float4 tangentToWorld[3], float3 i_posWorld, out float piece, out float2 puv)
{
    piece = floor(i_tex.x / PIECE_SPAN + 0.5);
    float2 uv = float2(i_tex.x - piece * PIECE_SPAN, i_tex.y);
    half4 alb, ms, nrm;
    [branch] if (piece < 0.5)
    {
        puv = uv * _Piece0ST.xy + _Piece0ST.zw;
        alb = UNITY_SAMPLE_TEX2D(_Piece0Tex, puv);
        ms = UNITY_SAMPLE_TEX2D_SAMPLER(_Piece0MS, _Piece0Tex, puv);
        nrm = UNITY_SAMPLE_TEX2D_SAMPLER(_Piece0Bump, _Piece0Tex, puv);
    }
    else if (piece < 1.5)
    {
        puv = uv * _Piece1ST.xy + _Piece1ST.zw;
        alb = UNITY_SAMPLE_TEX2D_SAMPLER(_Piece1Tex, _Piece0Tex, puv);
        ms = UNITY_SAMPLE_TEX2D_SAMPLER(_Piece1MS, _Piece0Tex, puv);
        nrm = UNITY_SAMPLE_TEX2D_SAMPLER(_Piece1Bump, _Piece0Tex, puv);
    }
    else
    {
        puv = uv * _Piece2ST.xy + _Piece2ST.zw;
        alb = UNITY_SAMPLE_TEX2D_SAMPLER(_Piece2Tex, _Piece0Tex, puv);
        ms = UNITY_SAMPLE_TEX2D_SAMPLER(_Piece2MS, _Piece0Tex, puv);
        nrm = UNITY_SAMPLE_TEX2D_SAMPLER(_Piece2Bump, _Piece0Tex, puv);
    }
    FragmentCommonData o = (FragmentCommonData)0;
    half oneMinusReflectivity;
    half3 specColor;
    o.diffColor = DiffuseAndSpecularFromMetallic(_Color.rgb * alb.rgb, ms.r, /*out*/ specColor, /*out*/ oneMinusReflectivity);
    o.specColor = specColor;
    o.oneMinusReflectivity = oneMinusReflectivity;
    o.smoothness = ms.a * _GlossMapScale;
    half3 n = UnpackScaleNormal(nrm, _BumpScale);
    o.normalWorld = NormalizePerPixelNormal(tangentToWorld[0].xyz * n.x + tangentToWorld[1].xyz * n.y + tangentToWorld[2].xyz * n.z);
    o.eyeVec = NormalizePerPixelNormal(i_eyeVec);
    o.posWorld = i_posWorld;
    o.alpha = 1;
    return o;
}

half3 FacadePieceEmission(float piece, float2 puv)
{
    [branch] if (piece < 1.5) return 0;
    return UNITY_SAMPLE_TEX2D_SAMPLER(_Piece2Emi, _Piece0Tex, puv).rgb * _Piece2EmiColor.rgb;
}
#endif

#include "WetCommon.cginc"
#include "FacadeWear.cginc"                           // declares _WetMask, the wear parameters (_TideAmount, _TideRise)

float _Wetness, _WetDarken, _WetGloss, _WallWetMin, _FloorWetMin, _WetFlow;
float _RivWidth, _RivStrength, _RivGloss;
float4 _MossColor, _MossTip;
float _MossAmount, _MossContrast, _MossScale, _MossGloss, _MossBump;
// OTT City Streets (port_wet.py, round 178): the moss scan's three maps share one sampler, the albedo's (they are
// imported alike in every material: repeat, bilinear, aniso 8). The forward pass without a lightmap reads the light
// volumes as well and went over Direct3D's 16 samplers ("maximum ps_4_0 sampler register index (16) exceeded").
UNITY_DECLARE_TEX2D(_MossTex); UNITY_DECLARE_TEX2D_NOSAMPLER(_MossNormal); UNITY_DECLARE_TEX2D_NOSAMPLER(_MossMask);
#if defined(UNITY_SEPARATE_TEXTURE_SAMPLER)
#define MOSS_GRAD(tex, uv, dx, dy) tex.SampleGrad(sampler_MossTex, uv, dx, dy)
#else
#define MOSS_GRAD(tex, uv, dx, dy) tex2Dgrad(tex, uv, dx, dy)
#endif
float _MossScan, _MossTile, _MossCover, _MossNormalScale;

// The cushion-moss scan (v3, 2026-10-02; ambientCG Moss003, CC0, prepared by Docs/Wet/prep_moss.py): colour stored as
// 0.35 x the scan's colour over its mean (so `albedo` averages 1 and the tints set the level), the OpenGL normal, and a
// mask with the height (mean 0.5), the ambient occlusion and the smoothness.
struct MossScan { float3 albedo; float3 nrm; float height, ao, gloss; };

// Non-repeating like wf_noise_st (WetCommon.cginc): three taps at random offsets on a triangle lattice, but with sharpened
// weights (cubed: mostly one tap, narrow seams - the scan is structured, a wide three-way blend would ghost its cushions)
// and the colour / height blended variance-preserving around their means, the normals by weight. The mip derivatives come
// from the unbroken uv.
struct MossTaps { float2 o1, o2, o3, dx, dy; float3 w; };

// the mask taps: height, ao, gloss (2026-10-31: split from the colour and normal taps, which only the pixels where the moss
// breaks through need - SampleMossColour)
MossScan SampleMossMask(float2 uv, out MossTaps L)
{
    float2 duvdx = ddx(uv), duvdy = ddy(uv);
    float2 sk = mul(float2x2(1.0, 0.0, -0.57735027, 1.15470054), uv * 3.4641016);
    float2 base = floor(sk), f = frac(sk);
    float3 w; float2 v1, v2, v3;
    if (f.x + f.y < 1.0) { w = float3(1.0 - f.x - f.y, f.x, f.y); v1 = base; v2 = base + float2(1, 0); v3 = base + float2(0, 1); }
    else { w = float3(f.x + f.y - 1.0, 1.0 - f.y, 1.0 - f.x); v1 = base + 1.0; v2 = base + float2(1, 0); v3 = base + float2(0, 1); }
    w = w * w * w; w /= (w.x + w.y + w.z);
    float2 o1 = uv + wf_hash22(v1), o2 = uv + wf_hash22(v2), o3 = uv + wf_hash22(v3);
    float3 m1 = MOSS_GRAD(_MossMask, o1, duvdx, duvdy).rgb, m2 = MOSS_GRAD(_MossMask, o2, duvdx, duvdy).rgb, m3 = MOSS_GRAD(_MossMask, o3, duvdx, duvdy).rgb;
    float k = rsqrt(dot(w, w));
    MossScan o = (MossScan)0;
    float3 mm = m1 * w.x + m2 * w.y + m3 * w.z;
    o.height = saturate(((m1.r - 0.5) * w.x + (m2.r - 0.5) * w.y + (m3.r - 0.5) * w.z) * k + 0.5);
    o.ao = mm.g; o.gloss = mm.b;
    L.o1 = o1; L.o2 = o2; L.o3 = o3; L.dx = duvdx; L.dy = duvdy; L.w = w;
    return o;
}

// the colour and normal taps at the same lattice points and derivatives
void SampleMossColour(inout MossScan o, MossTaps L)
{
    float3 c1 = MOSS_GRAD(_MossTex, L.o1, L.dx, L.dy).rgb, c2 = MOSS_GRAD(_MossTex, L.o2, L.dx, L.dy).rgb, c3 = MOSS_GRAD(_MossTex, L.o3, L.dx, L.dy).rgb;
    float3 n1 = UnpackNormal(MOSS_GRAD(_MossNormal, L.o1, L.dx, L.dy));
    float3 n2 = UnpackNormal(MOSS_GRAD(_MossNormal, L.o2, L.dx, L.dy));
    float3 n3 = UnpackNormal(MOSS_GRAD(_MossNormal, L.o3, L.dx, L.dy));
    float3 w = L.w;
    float k = rsqrt(dot(w, w));
    float3 cm = (c1 - 0.35) * w.x + (c2 - 0.35) * w.y + (c3 - 0.35) * w.z;
    o.albedo = max(cm * k + 0.35, 0) / 0.35;
    o.nrm = normalize(n1 * w.x + n2 * w.y + n3 * w.z);
}
float _PuddleLevel, _PuddleEdge, _PuddleDark, _PuddleGloss;
float _RippleStrength, _FilmRipple;
float _LmSpecWet, _WetDebug;

struct WetResult
{
    float wet;       // 0..1 water film
    float moss;
    float puddle;
    float3 debug;
};

// dull: the wear's dirt (FacadeWear.cginc WearResult.dull) - the rain film over a stain mirrors less
// bakedMoss: with _WEAR_BAKED the moss's static noise sum (x) and its patch noise (y) from the bake (WearBaked)
WetResult ApplyWet(inout FragmentCommonData s, float2 uv, float3 gN, float dull, float2 bakedMoss)
{
    WetResult o = (WetResult)0;
    float4 M = tex2D(_WetMask, uv);
    float3 P = s.posWorld;
    float t = WetTime();
    float3 rainNow = UdonRainNow();                   // x impacts, y running water, z wetness (RainState.cginc)
    float rain = rainNow.z;
    float flow = lerp(0.25, 1.0, rainNow.y);

    // frames: floors run on world xz, walls on (along the wall, height)
    float up = gN.y;
    // flat tops (up > 0.9) run on world xz and nothing flows there; walls AND slopes run on (along the edge, height),
    // so water always runs downhill (a slope on world xz made the film slide along the side cornices)
    float wallW = 1 - smoothstep(0.55, 0.75, abs(up));
    bool flatTop = up > 0.9;
    bool flatAny = abs(up) > 0.9;                     // soffits on xz too: the wall frame has one constant y there
    float3 T = wf_wallAxis(gN);                                          // snapped to the world axes (2026-10-02)
    float2 wallUV = float2(dot(P, T), P.y);
    float2 mp = flatAny ? P.xz : wallUV;
    float3 mT = flatAny ? float3(1, 0, 0) : T;
    float3 mB = flatAny ? float3(0, 0, 1) : normalize(cross(T, gN));

    // ---------------------------------------------------------------- wetness
    float expo = M.g;
    float wet = lerp(_WallWetMin, 1, expo) * wallW + lerp(_FloorWetMin, 1, expo) * (1 - wallW);
    wet = up < -0.3 ? 0.08 : wet;
    wet = saturate(wet + 0.35 * M.a) * _Wetness;
    wet *= lerp(0.55, 1, rain);                       // dries back to damp when the rain is off

    // film variation: flat tops = unrepeated 3 m patches under a 16 m drift (drier crowns, wetter dips) with fine
    // grain; walls = unrepeated streak columns that slowly run down
    // (2026-10-31: the noise reads take their derivatives before the branch - with them inside, fxc flattened it and
    // every pixel paid both sides, 12 filtered reads)
    float streak;
    float2 uA = mp * 0.3, uB = mp * 0.061 + 7.3, uC = mp * 1.7 + 2.9, uW = float2(mp.x * 0.45, mp.y * 0.08 + t * 0.025 * _WetFlow * flow);
    float2 dAx = ddx(uA), dAy = ddy(uA), dBx = ddx(uB), dBy = ddy(uB), dCx = ddx(uC), dCy = ddy(uC), dWx = ddx(uW), dWy = ddy(uW);
#if defined(WETV_NOFILM)
    streak = 0.6;
#else
    [branch] if (flatTop)
    {
        float sA = wf_noise_st_grad(uA, dAx, dAy).g;
        float sB = wf_noise_st_grad(uB, dBx, dBy).g;
        streak = saturate(lerp(sA, sB, 0.45) + (wf_noise_st_grad(uC, dCx, dCy).a - 0.5) * 0.25);
    }
    else streak = wf_noise_st_grad(uW, dWx, dWy).b;
#endif
    float film = wet * lerp(0.55, 1.0, streak);
    float porous = 1 - s.smoothness;                  // rough concrete darkens more than the glossy stains
    s.diffColor *= lerp(1, _WetDarken, saturate(film * (0.6 + 0.4 * porous + 0.4 * dull)));   // dirt soaks up more water
    s.smoothness = lerp(s.smoothness, max(s.smoothness, _WetGloss * lerp(0.82, 1.0, streak) * (1.0 - 0.45 * dull)), film);

    // ---------------------------------------------------------------- rivulets (walls)
    float3 n = s.normalWorld;
    // metres per pixel along the wall: the distance footprint, never the raw fwidth (it explodes at grazing angles)
    float pxm = 2.0 * distance(P, _WorldSpaceCameraPos) / (unity_CameraProjection._m11 * _ScreenParams.y);
    float fw = clamp(fwidth(wallUV.x), pxm, pxm * 3.0);
    // sheltered walls still carry some drops (seeping from joints and the cornice), exposed ones the most
    float rivGate = wallW * lerp(0.45, 1.0, saturate(expo * 2)) * _Wetness * saturate((_RivWidth / fw - 2) / 4);
#if !defined(WETV_NORUNNERS)
    [branch] if (rivGate > 0.01 && _RivDensity > 0 && _UdonQuality < 1.5)      // QUALITY PERFORMANCE: no running drops
    {
        RainRunner rv = WallRunners(wallUV, t, _RivWidth, flow, fw);
        float rf = rv.film * rivGate, rs = rv.soak * rivGate;
        s.diffColor *= lerp(1, 0.86, rs) * lerp(1, 0.9, rf);           // soaked band a little darker, the water barely
        s.smoothness = lerp(s.smoothness, max(s.smoothness, _WetGloss), rs * 0.6);
        s.smoothness = lerp(s.smoothness, _RivGloss, saturate(rf * 1.5));
        n = normalize(n + (T * rv.tilt.x + mB * rv.tilt.y) * _RivStrength * rivGate);
    }
#endif

    // ---------------------------------------------------------------- puddles (floors)
    float puddle = 0, rim = 0, tide = 0;
    float flatW = smoothstep(0.85, 0.95, up);
    // pools: unrepeated 2.7 m detail under an 11 m field, so the water gathers in a few irregular pools per roof
    // instead of one blob per noise tile
    // (read in the branch since 2026-10-31: walls and dry floors paid its 6 filtered reads)
    float2 uP1 = P.xz * 0.37, uP2 = P.xz * 0.09 + 3.1;
    float2 dP1x = ddx(uP1), dP1y = ddy(uP1), dP2x = ddx(uP2), dP2y = ddy(uP2);
#if !defined(WETV_NOPUDDLE)
    [branch] if (flatW > 0 && M.b > 0.01)
    {
        float pn = lerp(wf_noise_st_grad(uP1, dP1x, dP1y).g, wf_noise_st_grad(uP2, dP2x, dP2y).g, 0.55);
        float depth = M.b + (pn - 0.5) * 0.2 - (1 - _PuddleLevel);
        puddle = smoothstep(0.0, _PuddleEdge, depth) * flatW;
        rim = smoothstep(-0.1, 0.0, depth) * flatW;
        // wear: the high-water line of the pool (_TideRise above the water level) leaves a sediment line, and the band
        // between it and the water a faint film (2026-10-02, FacadeWear.cginc)
        float hiW = depth + _TideRise;
        tide = (smoothstep(-0.012, 0.0, hiW) * (1.0 - smoothstep(0.0, 0.025, hiW)) * 0.8 + smoothstep(0.0, 0.06, hiW) * 0.3) * flatW;
    }
#endif
    s.diffColor *= 1.0 - 0.5 * saturate(tide * _TideAmount * _WearAmount) * (1.0 - puddle);

    // ---------------------------------------------------------------- moss
    // the baked field says how dense; the moss itself is made of cushions: only the highest cushions at the fringe,
    // closing up toward the core but always with dark gaps; algae streaks run down walls.
    // v3 (2026-10-02, user: "add some more moss to the texture, try to find a better mossy look"): the cushions come from
    // the moss scan (SampleMossScan) - its height decides which cushion tops break through, its colour (tip / base tints
    // over the scan's own variation, darkened in its occlusion) and its normal (on the frame's dP/du, dP/dv) make them.
    // _MossScan 0 = v2's procedural cushions (_WetNoise.r)
#if defined(WETV_NOMOSS)
    float moss = 0;
#else
    // the patch noise and the algae streaks are static: from the bake with _WEAR_BAKED (six filtered reads less on
    // every pixel, 0.21 ms of the exterior's 1.45 at lounge_east, 2026-11-18)
  #if defined(_WEAR_BAKED)
    float n1 = bakedMoss.y;
    float mossF = M.r * _MossAmount + bakedMoss.x - 0.1;
  #else
    float2 mf = wf_mossFields(mp, _MossScale);
    float n1 = mf.x;
    float mossF = M.r * _MossAmount + (n1 - 0.5) * 0.6 + (mf.y - 0.5) * 0.45 * wallW - 0.1;
  #endif
    float density = smoothstep(0.3, 0.3 + _MossContrast * 2, mossF) * (1 - puddle) * saturate(1 - rim * 0.6);
    float moss = 0;
    // (_MOSSSCAN_ON: the [Toggle]'s keyword, a shader feature since 2026-11-18 - the other path is not compiled)
  #if defined(_MOSSSCAN_ON)
    {
        [branch] if (density > 0.001)
        {
            MossTaps mt;
            MossScan ms = SampleMossMask(mp / _MossTile, mt);
            moss = saturate((ms.height - (1 - density) * 0.95) * 3.5) * min(density * 1.6, _MossCover);
            [branch] if (moss > 0.001)
            {
                SampleMossColour(ms, mt);
                // the light tips at the fringe and on the high cushions; the dense cores (the walls behind the ivy) deep
                // and dark like the old moss there - lighter cores lit whole ivy walls up as pale green clouds
                float tipT = saturate((ms.height - 0.5) * 1.6 + 0.5 - (density - 0.5) * 0.8 + (n1 - 0.5) * 0.5);
                float3 mcol = ms.albedo * lerp(_MossColor.rgb, _MossTip.rgb, tipT) * lerp(0.55, 1.0, ms.ao);
                mcol *= lerp(1.0, 0.62, smoothstep(0.55, 1.0, density));
                float3 dv = flatAny ? float3(0, 0, 1) : float3(0, 1, 0);          // dP/dv: walls run v up the height
                float3 mn = normalize((mT * ms.nrm.x + dv * ms.nrm.y) * _MossNormalScale + n * ms.nrm.z);
                s.diffColor = lerp(s.diffColor, mcol * s.oneMinusReflectivity, moss);
                s.smoothness = lerp(s.smoothness, _MossGloss * lerp(0.35, 1.0, wet) * lerp(0.55, 1.2, ms.gloss), moss);
                n = normalize(lerp(n, mn, moss));
            }
        }
    }
  #else
    {
        float2 cuv = mp / (_MossScale * 0.6);
        // warp by about half a cushion so the Worley bumps stop reading as circles
        cuv += (float2(tex2D(_WetNoise, cuv * 1.7).a, tex2D(_WetNoise, cuv * 1.7 + 0.5).a) - 0.5) * 0.045;
        float2 cdx = ddx(cuv), cdy = ddy(cuv);
        float n2 = tex2D(_WetNoise, cuv).r;
        moss = saturate((n2 - (1 - density) * 0.95) * 3.5) * min(density * 1.6, 0.82);
        [branch] if (moss > 0.001)
        {
            float grain = tex2Dgrad(_WetNoise, mp * 7.3, cdx * 7.3 * _MossScale * 0.6, cdy * 7.3 * _MossScale * 0.6).a;
            float3 mcol = lerp(_MossColor.rgb, _MossTip.rgb, saturate(n2 * 1.4 - 0.45 + (density - 0.5) * 0.5 + (grain - 0.5) * 0.6));
            mcol *= lerp(0.7, 1.05, n2);                  // cushion flanks a little darker than their tops
            float o = 1.0 / 512.0;
            float hx = tex2Dgrad(_WetNoise, cuv + float2(o, 0), cdx, cdy).r - n2;
            float hy = tex2Dgrad(_WetNoise, cuv + float2(0, o), cdx, cdy).r - n2;
            float k = _MossBump / (_MossScale * 0.6 * o);
            float3 mn = normalize(n - (mT * hx + mB * hy) * k);
            s.diffColor = lerp(s.diffColor, mcol * s.oneMinusReflectivity, moss);
            s.smoothness = lerp(s.smoothness, _MossGloss * lerp(0.35, 1.0, wet) * lerp(0.6, 1.0, n2), moss);
            n = normalize(lerp(n, mn, moss));
        }
    }
  #endif
    // algae film around and beyond the cushions: darker, greener concrete fading out past the moss
    float halo = smoothstep(0.05, 0.55, mossF) * (1 - puddle);
    s.diffColor *= lerp(float3(1, 1, 1), float3(0.62, 0.78, 0.55), halo * (1 - moss));
#endif

    // ---------------------------------------------------------------- standing water, rain rings
#if !defined(WETV_NOPUDDLE)
    [branch] if (rim > 0.001)
    {
        s.diffColor *= lerp(1, 0.78, rim * (1 - puddle));
        s.smoothness = lerp(s.smoothness, max(s.smoothness, 0.88), rim);
        s.diffColor *= lerp(1, _PuddleDark, puddle);
        s.smoothness = lerp(s.smoothness, _PuddleGloss, puddle);
        n = normalize(lerp(n, gN, puddle));
    }
    // rings on the puddles, fainter ones in the water film on every floor the rain reaches
    float ringAmp = _RippleStrength * rainNow.x * flatW * max(puddle + 0.25 * rim * (1 - puddle), _FilmRipple * saturate((expo - 0.4) * 2.5) * (1 - moss));
    // a ring's crest is ~2 cm wide: below ~1 px it only sparkles (the aliasing probe lit the puddles beyond ~8 m), so
    // the ripple normal fades out with the pixel footprint (the decal rings carry their own distance fade)
    // (pxm: the distance footprint from the rivulet section above)
    ringAmp *= smoothstep(0.7, 2.0, 0.06 * _RingCell / max(pxm, 1e-5));
  #if defined(WETV_NORINGS)
    ringAmp = 0;
  #endif
    [branch] if (ringAmp > 0.001)
    {
        float2 g = RippleGrad(P.xz, t);
        n = normalize(n - float3(g.x, 0, g.y) * ringAmp);
    }
    // OTT City Streets: where a fall of water lands the floor is rippled: in full where water stands, faintly in the
    // film beside it, as the rain's rings are (SplashGrad, WetCommon.cginc); it fades with the pixel's footprint as they do
    float splashAmount;
    float2 splashG = SplashGrad(P.xz, t, splashAmount);
    [branch] if (splashAmount > 0.0)
        n = normalize(n - float3(splashG.x, 0, splashG.y) * (_RippleStrength * flatW * max(puddle, 0.3) * smoothstep(0.7, 2.0, 0.03 * _RingCell / max(pxm, 1e-5))));
#endif

    s.normalWorld = n;
    o.wet = saturate(film + puddle);
    o.moss = moss;
    o.puddle = puddle;
    o.debug = 0;
#if defined(_WET_DEBUG)                               // the debug views: compiled in by the material's toggle
    [branch] if (_WetDebug > 0.5) o.debug = _WetDebug < 1.5 ? M.rgb : (_WetDebug < 2.5 ? float3(moss, film, puddle) : M.aaa);
#endif
    return o;
}

// Specular from the MonoSH lightmap's dominant direction (Bakery's lightmap specular, for water only):
// the warm window light and the neon show up as highlights in the wet floor and walls.
float3 WetLightmapSpecular(float2 lmUV, float3 n, float3 eyeVec, float smoothness)
{
#if defined(LIGHTMAP_ON) && defined(DIRLIGHTMAP_COMBINED)
    float3 dominantDir = unity_LightmapInd.Sample(bakery_trilinear_clamp_sampler, lmUV).xyz;
    float3 L0 = DecodeLightmap(unity_Lightmap.Sample(bakery_trilinear_clamp_sampler, lmUV));
    float3 nL1 = dominantDir * 2 - 1;
    float focus = saturate(length(nL1));
    float3 dir = normalize(nL1 + 1e-5);
    half3 halfDir = Unity_SafeNormalize(dir - eyeVec);
    half nh = saturate(dot(n, halfDir));
    half roughness = max(PerceptualRoughnessToRoughness(SmoothnessToPerceptualRoughness(smoothness)), 0.14);
    half spec = GGXTerm(nh, roughness);
    float3 sh = L0 + dir.x * nL1.x * L0 * 2 + dir.y * nL1.y * L0 * 2 + dir.z * nL1.z * L0 * 2;
    return min(max(spec * sh, 0) * focus, L0 * 5);
#else
    return 0;
#endif
}

#endif
