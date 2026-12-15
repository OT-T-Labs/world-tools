// COPY of WetCommon.cginc of Cyrus Appartment, made by Docs/Scene/port_wet.py, with this world's edits of the wet layer
// (SHADER_EDITS in that tool: what the rain reaches). Do not edit here.
// Rain helpers shared by OTT Labs/Wet Facade (WetFacade.cginc) and OTT Labs/Wet Metal (WetMetal.cginc): hashes, the
// wet time, stochastic sampling of the detail noise, running drops (RainRunners.cginc) and the rain rings that run in step with
// OTT Labs/Rain Splash Rings. Moved out of WetFacade.cginc unchanged on 2026-09-30 when the outdoor metal got its own
// wet shader (user: "all outside metal needs the same wet effect like the walls and floors").
// The rain amount comes from RainState.cginc (TerminalController globals, faded per speed class).

#ifndef WET_COMMON_INCLUDED
#define WET_COMMON_INCLUDED

#include "RainRunners.cginc"
#include "RainState.cginc"

sampler2D _WetNoise;
float _RivDensity, _RivSpeed;
float _RingCell, _RingRate, _RingLife, _RingSize;
float _WetTimeOverride;


float wf_hash11(float p) { p = frac(p * 0.1031); p *= p + 33.33; p *= p + p; return frac(p); }
float2 wf_hash22(float2 p)
{
    float3 p3 = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.xx + p3.yz) * p3.zy);
}
float3 wf_hash32(float2 p)
{
    float3 p3 = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    p3 += dot(p3, p3.yxz + 33.33);
    return frac((p3.xxy + p3.yzz) * p3.zyx);
}

float WetTime() { return _WetTimeOverride > 0 ? _WetTimeOverride : _Time.y; }

// Stochastic (non-repeating) sampling of the tiling detail noise: three taps of the texture at random offsets on a
// triangle lattice, blended with variance-preserving weights (Heitz & Neyret 2018); the mip derivatives come from the
// unbroken uv so the lattice seams never show. Direct tiling repeated every 2.7-3.3 m on the roofs and the deck,
// which read as wallpaper from above.
float4 wf_noise_st_grad(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 sk = mul(float2x2(1.0, 0.0, -0.57735027, 1.15470054), uv * 3.4641016);
    float2 base = floor(sk), f = frac(sk);
    float3 w; float2 v1, v2, v3;
    if (f.x + f.y < 1.0) { w = float3(1.0 - f.x - f.y, f.x, f.y); v1 = base; v2 = base + float2(1, 0); v3 = base + float2(0, 1); }
    else { w = float3(f.x + f.y - 1.0, 1.0 - f.y, 1.0 - f.x); v1 = base + 1.0; v2 = base + float2(1, 0); v3 = base + float2(0, 1); }
    float4 s1 = tex2Dgrad(_WetNoise, uv + wf_hash22(v1), duvdx, duvdy);
    float4 s2 = tex2Dgrad(_WetNoise, uv + wf_hash22(v2), duvdx, duvdy);
    float4 s3 = tex2Dgrad(_WetNoise, uv + wf_hash22(v3), duvdx, duvdy);
    float4 m = (s1 - 0.5) * w.x + (s2 - 0.5) * w.y + (s3 - 0.5) * w.z;
    return saturate(m * rsqrt(dot(w, w)) + 0.5);
}
// the same with its own derivatives - outside branches; inside one, take ddx / ddy of the uv before it and use _grad
float4 wf_noise_st(float2 uv) { return wf_noise_st_grad(uv, ddx(uv), ddy(uv)); }

// A wall's horizontal axis for the world-space patterns (2026-10-02): from the normal, snapped to the world axis within
// ~22 degrees of one. Straight from an interpolated normal, a few tenths of a degree of smoothing wobble times the 6-10 m
// lever arm of the world position moved s = dot(P, T) by centimetres to decimetres - column patterns sheared into chevrons
// along the copings. Axis-aligned walls get exactly the old axis.
float3 wf_wallAxis(float3 gN)
{
    float2 nh = normalize(gN.xz + float2(1e-5, 0));
    return abs(nh.y) > 0.93 ? float3(sign(nh.y), 0, 0) : (abs(nh.x) > 0.93 ? float3(0, 0, -sign(nh.x)) : float3(nh.y, 0, -nh.x));
}

// Non-repeating and smooth (2026-10-02): the noise plus a copy rotated by 36.9 degrees at 1.31x with an offset, summed
// variance-preserving. The two never line up again (the scale is incommensurate), and unlike the triangle lattice above
// the sum has no seams in its gradient, so a threshold keeps round contours (the facade's damp stains, FacadeWear.cginc).
// Implicit derivatives: call it outside branches.
float4 wf_noise_2l(float2 uv)
{
    float2 uv2 = mul(float2x2(0.8, -0.6, 0.6, 0.8), uv) * 1.31 + float2(0.37, 0.71);
    float4 a = tex2D(_WetNoise, uv), b = tex2D(_WetNoise, uv2);
    return saturate((a + b - 1.0) * 0.70710678 + 0.5);
}

// The moss's two static fields (WetFacade.cginc ApplyWet): x = the patch noise, y = the algae streaks down the walls.
// Six filtered reads on every pixel when live; WearBake stores them with the wear (2026-11-18). Implicit derivatives:
// call it outside branches.
float2 wf_mossFields(float2 mp, float mossScale)
{
    return float2(wf_noise_st(mp / mossScale).g, wf_noise_st(float2(mp.x * 1.3, mp.y * 0.1)).b);
}

// QUALITY (TerminalController _u_ApplyQuality, 2026-11-18): 0 FULL, 1 BALANCED, 2 PERFORMANCE; never set = FULL.
// The running drops follow it: both layers, the first one, none (0.28 / 0.63 ms of the exterior's 1.45 at lounge_east)
float _UdonQuality;

// Running drops on walls: RainRunners.cginc (2026-10-01, user: "the concrete shows issues with the running droplets,
// they look too big, sometimes their head is cut ... Make them more realistic"), shared with OTT Labs/Rain Glass. The
// layer before it (the Rain Glass v9 port of the same morning) sized the drop by its column - heads 2.5-7 cm wide - and
// cut them at its pass wrap and column edges. _RivDrop = head radius (m), _RivPorous 1 = a soaked band round a
// continuous trail (concrete), 0 = a beaded trail (metal); _RivStick 0 = creep .. 1 = hops; _RivDry = how long a trail
// stays wet (share of its segment's period).
float _RivStick, _RivDry, _RivDrop, _RivPorous;

// both layers on a wall: wallUV = (metres along the wall, height), cw = column width (m), fpx = metres per pixel
// density = the share of running drops (_RivDensity; a table row's value in the atlas's _WET variant)
RainRunner WallRunnersD(float2 wallUV, float t, float cw, float flow, float fpx, float rivDensity)
{
    float2 p = float2(wallUV.x, -wallUV.y);
    float density = rivDensity * saturate(flow);
    float speed = _RivSpeed * lerp(0.5, 1.0, saturate(flow));
    RainRunner a = RainRunnerLayer(p, t, cw, 0.0, density, speed, _RivStick, _RivDry, _RivDrop, _RivPorous, fpx);
    [branch] if (_UdonQuality > 0.5) return a;            // BALANCED: the first layer only
    RainRunner b = RainRunnerLayer(p + float2(0.37, 0.0), t, cw * 1.7, 9.0, density * 0.7, speed, _RivStick, _RivDry,
                                   _RivDrop * 1.15, _RivPorous, fpx);
    return RainRunnerMerge(a, b);
}

RainRunner WallRunners(float2 wallUV, float t, float cw, float flow, float fpx)
{
    return WallRunnersD(wallUV, t, cw, flow, fpx, _RivDensity);
}

// Rain rings, in step with OTT Labs/Rain Splash Rings (same cells, hash, periods and centres) and the splash crowns
// (which fire at the same cell centres): every impact is one crown, one decal ring and this ripple. _RingCell,
// _RingRate, _RingLife and _RingSize must mirror Rain Splash Rings.mat. Returns the water height gradient.
float wf_rhash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
float2 wf_rhash22(float2 p) { float h = wf_rhash21(p); return float2(h, wf_rhash21(p + h + 7.13)); }

float2 RippleGrad(float2 wxz, float t)
{
    float2 uv = wxz / _RingCell;
    float2 g = 0;
    float impacts = UdonRainNow().x;                      // light rain: half the sites, off: none (RainState.cginc)
    // 2026-10-31: the 2 x 2 cells on the pixel's side (centres sit 0.1 inside their cell, so the far ones are 0.6 away and a
    // ring reaches _RingSize + 0.11; 3 x 3 above _RingSize 0.25), and the age test before the site hash (fxc evaluated both
    // sides of the old '||' for all 18 sites)
    float span = _RingSize <= 0.25 ? 2.0 : 3.0;
    [unroll] for (int k = 0; k < 2; k++)
    {
        float2 q = uv + (k == 0 ? 0.0 : 0.5);
        float2 c0 = floor(q) - (span > 2.5 ? 1.0 : float2(frac(q.x) < 0.5 ? 1.0 : 0.0, frac(q.y) < 0.5 ? 1.0 : 0.0));
        [loop] for (float j = 0.0; j < span; j += 1.0)
        [loop] for (float n = 0.0; n < span; n += 1.0)
        {
            float2 c = c0 + float2(n, j);
            float2 h = wf_rhash22(c + 41.0 + k * 13.0);
            float period = lerp(1.0, 4.0, h.x) / _RingRate;
            float age = frac(t / period + h.y) * period;
            // most sites are between drops, or off in light rain: their amp is exactly zero (2026-10-08)
            [branch] if (age <= _RingLife)
            {
                [branch] if (RainSiteOn(wf_rhash21(c * 1.913 + 7.0 + k), impacts) > 0.0)   // the same site test as the decal rings and crowns
                {
                    float2 h2 = wf_rhash22(c * 0.77 + 5.0 + k);
                    float nr = saturate(age / _RingLife);
                    float2 d = q - (c + 0.5 + (h2 - 0.5) * 0.8);
                    float rr = length(d);
                    float w = 0.06 + 0.05 * nr;
                    float x = (rr - _RingSize * sqrt(nr)) / w;
                    float amp = (1.0 - nr) * (1.0 - nr) * lerp(0.6, 1.0, h2.y);
                    // a crest on the decal's band with a trough just inside it
                    g += d / max(rr, 1e-4) * (-2.0 * x * exp(-x * x) * amp * 0.1 / w);
                }
            }
        }
    }
    return g;
}

// OTT City Streets: where a fall of water lands (a tarp's run-off). x, z, radius in metres, strength; radius 0 = off.
// The surface there is hit all the time: the rain's rings, smaller and faster, in two layers that do not move in
// step, and waves that run outward from the landing. Returns the water height gradient; amount = how much of it
// a point has (1 at the landing, 0 from the radius on).
float4 _Splash0, _Splash1, _Splash2, _Splash3, _Splash4, _Splash5, _Splash6, _Splash7, _Splash8;
float2 SplashGrad(float2 wxz, float t, out float amount)
{
    float2 g = 0;
    amount = 0;
    float4 S[9] = { _Splash0, _Splash1, _Splash2, _Splash3, _Splash4, _Splash5, _Splash6, _Splash7, _Splash8 };
    [unroll] for (int k = 0; k < 9; k++)
    {
        float2 d = wxz - S[k].xy;
        float r = length(d);
        float a = saturate(1.0 - r / max(S[k].z, 1e-3)) * step(1e-3, S[k].z) * S[k].w;
        [branch] if (a > 0.0)
        {
            // waves 17 cm long that run outward at 0.6 m/s and die with the distance; none in the landing's middle
            float ph = r * 37.0 - t * 22.0 + k * 1.7 + 0.45 * sin(3.0 * atan2(d.y, d.x) + t * 0.6);   // not quite round
            g += d / max(r, 1e-3) * (cos(ph) * 0.9 * a * a * saturate(r / 0.1));
            amount = max(amount, a);
        }
    }
    [branch] if (amount > 0.0)
        g += (RippleGrad(wxz * 2.3, t * 3.1) + RippleGrad(wxz * 1.4 + 11.7, t * 2.2 + 3.0)) * (amount * 1.5);
    return g;
}

#endif
