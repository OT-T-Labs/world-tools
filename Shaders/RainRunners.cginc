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

// Running drops on walls and glass (2026-10-01, user: "the concrete shows issues with the running droplets, they look
// too big, sometimes their head is cut ... Make them more realistic and apply the same look to the windows that have
// rain on them"). One model for OTT Labs/Wet Facade and Wet Metal (WetCommon.cginc WallRunners) and OTT Labs/Rain
// Glass, everything in metres:
//  - Size: a running drop is 3-6 mm wide (head radius `radius` x 0.7..1.35), its trail a third of that. The old layers
//    drew heads a fifth of a column wide - 2.5 to 7 cm on the walls, 3 to 6 cm on the windows.
//  - No cuts: the surface is cut into columns `cw` wide and, per column, segments 0.5-1.4 m tall at their own offset. A
//    segment hosts one drop at a time: it gathers (grows in place), slides down - stick-slip hops on rough concrete, a
//    stuttering creep on glass - stops as a bead and dries up before the segment's next drop. Its start, path and stop
//    keep a margin of the drop's own size to every edge of the segment and the column, so no cell edge ever cuts it.
//    The old runners were drawn in passes that wrapped at the pass length and meandered past the column edge: a head
//    at the wrap or the edge was cut straight.
//  - Glass (porous 0): the trail breaks up into a line of tiny beads, and the drop sweeps a clear lane through the
//    static beads that only fills again slowly (Rain Glass multiplies its bead layers by 1 - clear).
//  - Porous concrete (porous 1): the trail is a continuous wet line inside a darker soaked band that dries back from
//    its edges, the head a small glossy bulge rather than a lens.
//  - Thin features never go under a pixel: lines keep half a pixel and their energy, beads under a pixel blend into a
//    faint line, edges are anti-aliased over `fpx` (metres per pixel).

#ifndef RAIN_RUNNERS_INCLUDED
#define RAIN_RUNNERS_INCLUDED

float rr_hash11(float p) { p = frac(p * 0.1031); p *= p + 33.33; p *= p + p; return frac(p); }
float2 rr_hash22(float2 p)
{
    float3 p3 = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.xx + p3.yz) * p3.zy);
}
float4 rr_hash42(float2 p)
{
    float4 p4 = frac(p.xyxy * float4(0.1031, 0.1030, 0.0973, 0.1099));
    p4 += dot(p4, p4.wzxy + 33.33);
    return frac((p4.xxyz + p4.yzzw) * p4.zywx);
}

struct RainRunner
{
    float film;     // water on the surface: head and trail, 0..1
    float head;     // the drop itself, 0..1
    float soak;     // darker soaked band round the trail (porous surfaces), 0..1
    float clear;    // lane the drop swept through the static beads (glass), 0..1
    float2 tilt;    // the water surface's outward tilt (along, down), about 1 at a drop's rim
};

RainRunner RainRunnerMerge(RainRunner a, RainRunner b)
{
    RainRunner o;
    o.film = max(a.film, b.film);
    o.head = max(a.head, b.head);
    o.soak = max(a.soak, b.soak);
    o.clear = max(a.clear, b.clear);
    o.tilt = a.tilt + b.tilt;
    return o;
}

// One layer. p = (metres along the surface, metres DOWN it), t = seconds, cw = column width (m), seed = layer seed,
// density = share of the drops that run, speed = mean slide speed (m/s), stick 0 = creep (glass) .. 1 = hops (rough
// concrete), dry = how long a trail stays wet (share of its segment's period), radius = mean head radius (m),
// porous 0 = glass .. 1 = concrete, fpx = metres per pixel.
RainRunner RainRunnerLayer(float2 p, float t, float cw, float seed, float density, float speed, float stick, float dry,
                           float radius, float porous, float fpx)
{
    RainRunner o = (RainRunner)0;
    // ---- the column and its segment
    float cc = p.x / cw;
    float col = floor(cc);
    float fx = (cc - col - 0.5) * cw;                                   // metres from the column centre
    float ci = col + seed * 131.0;
    float4 hc = rr_hash42(float2(ci, 1.7 + seed));
    float segH = lerp(0.5, 1.4, hc.x);
    float sv = (p.y + hc.y * segH) / segH;
    float seg = floor(sv);
    float y = (sv - seg) * segH;                                        // metres down inside the segment
    float4 hs = rr_hash42(float2(ci + 7.3, seg));

    // ---- the segment's drop: size, speed, start and stop are the segment's own, the drops repeat with its period
    float r = radius * lerp(0.7, 1.35, hs.x);
    float spd = max(speed * lerp(0.55, 1.5, hs.y) * lerp(0.8, 1.2, hs.x), 1e-3);   // big drops run faster
    float aa = max(fpx, 1e-5);
    float halo = porous * 2.0 * r;                                      // soaked band beyond the trail (concrete)
    float side = max(r * 1.3, r * 0.5 + halo) + aa;                     // half width of everything round the path
    float latMax = max(cw * 0.5 - side, 0.0);                           // room for the path in the column
    float y0 = r * 2.2 + aa + hs.z * 0.25 * segH;                       // where it gathers
    float y1 = segH - r * 1.3 - aa - hs.w * 0.3 * segH;                 // where it stops
    float D = max(y1 - y0, 0.01);
    float tGather = lerp(0.6, 1.6, hs.z);
    float tRun = D / spd;
    float period = (tGather + tRun) * lerp(1.6, 3.2, hc.z) + 1.0;       // s from one drop to the next
    float ph = t / period + hc.w + seg * 0.618;
    float k = floor(ph);
    float tau = (ph - k) * period;                                      // s into this drop's life
    float4 he = rr_hash42(float2(ci + 3.1, seg * 7.7 + fmod(k, 251.0)));
    [branch] if (he.x >= density) return o;                             // this one stays a static bead / never forms

    // ---- motion: gather, run (stick-slip hops or a stuttering creep), stop; dry up before the next drop
    float grow = smoothstep(0.0, tGather, tau);
    float runT = max(tau - tGather, 0.0);
    float pr = saturate(runT / tRun);
    float hops = 3.0 + floor(he.y * 4.0);
    float xh = pr * hops;
    float hopP = (floor(xh) + smoothstep(0.3, 0.95, frac(xh))) / hops;
    float creep = pr + 0.025 * sin(pr * 6.2832 * (2.0 + he.z * 2.0)) * sin(pr * 3.1416);
    float yh = y0 + D * lerp(creep, hopP, stick);                       // the head, metres down the segment
    // nothing of this drop reaches a pixel outside these bounds (2026-10-31: the path's sines and the drop and trail maths
    // ran for every pixel of the column): the head and its soak within r + halo + aa of it (0.6 x squeezed above it), the
    // trail, its lane and soak from y0 - r down to the head, within 1.5 r + halo + aa of the path - every term is exactly 0
    // beyond (their smoothsteps saturate)
    float reachH = r + halo + aa;
    [branch] if (y < min(y0 - r, yh - reachH / 0.6) || y > yh + reachH) return o;
    float fade = 1.0 - smoothstep(0.78, 0.98, tau / period);

    // ---- path: nearly straight down - a slight slant over the run, a long gentle meander and a faint roughness kink -
    // always inside latMax (|centre| + |slant| + amplitudes <= 0.95 latMax). A quicker wiggle read as worms.
    float centre = (he.z - 0.5) * latMax * 0.6;
    float slant = (he.w - 0.5) * latMax * 0.5 / D;                     // per metre of run
    float a1 = he.w * 6.2832, a2 = he.y * 9.0;
    float f1 = 6.2832 / lerp(0.5, 1.3, he.w), f2 = 6.2832 / lerp(0.04, 0.07, he.z);
    float xAtY = centre + slant * (y - y0) + latMax * (0.3 * sin(y * f1 + a1) + 0.02 * sin(y * f2 + a2));
    float xAtH = centre + slant * (yh - y0) + latMax * (0.3 * sin(yh * f1 + a1) + 0.02 * sin(yh * f2 + a2));
    [branch] if (abs(fx - xAtY) >= 1.5 * r + halo + aa && abs(fx - xAtH) >= reachH) return o;

    // ---- the drop: a round front, its back drawn out into the trail; it gathers, then loses water to the trail
    float rr = r * lerp(0.45, 1.0, grow) * (1.0 - 0.3 * pr);
    float2 q = float2(fx - xAtH, y - yh) / rr;
    q.y *= q.y < 0.0 ? 0.6 : 1.0;
    float e = aa / rr;
    float head = (1.0 - smoothstep(1.0 - e, 1.0 + e, dot(q, q))) * fade;
    // a drop under a pixel keeps its energy instead of sparkling: coverage scaled by its share of the pixel
    head *= saturate(rr / aa);

    // ---- the trail between where it gathered and the head
    float age = max(runT - saturate((y - y0) / D) * tRun, 0.0);         // s since the head passed this height
    float life = saturate(1.0 - age / max(dry * period, 0.3));
    float inRun = step(y0, y) * step(y, yh) * smoothstep(y0 - r, y0 + 2.0 * r, y) * fade;
    float tw = rr * (0.32 + 0.18 * porous) * (0.45 + 0.55 * life);     // half width, thinner as it dries
    float du = fx - xAtY;
    // a line that never goes under half a pixel (energy kept)
    float wl = max(tw, aa * 0.5);
    float tline = (1.0 - smoothstep(wl - aa * 0.5, wl + aa * 0.5, abs(du))) * (tw / wl);
    // glass: the line breaks up into tiny beads (Plateau-Rayleigh), each inside its own stretch of the trail
    float lam = max(tw * 7.0, 1e-4);
    float sb = (y - y0) / lam;
    float bi = floor(sb);
    float2 hb = rr_hash22(float2(ci * 1.37 + bi, seg + fmod(k, 251.0) * 0.37));
    float rb = tw * lerp(0.5, 1.25, hb.x) * step(0.25, hb.y);
    float2 bq = float2(du, (frac(sb) - 0.5 + (hb.y - 0.5) * 0.3) * lam) / max(rb, 1e-6);
    float be = aa / max(rb, 1e-6);
    float bead = (1.0 - smoothstep(1.0 - be, 1.0 + be, dot(bq, bq))) * step(1e-6, rb);
    float beadsOrLine = lerp(tline * 0.4, bead, saturate(rb / aa - 0.5));   // beads under a pixel: a faint line
    float trail = lerp(beadsOrLine, tline, porous) * life * inRun;

    o.head = head;
    o.film = saturate(max(head, trail));
    // concrete: the soaked band round the trail and the head, drying back from its edges
    float sw = tw + halo * sqrt(life);
    float soakLine = (1.0 - smoothstep(sw * 0.4, sw, abs(du))) * sqrt(life) * inRun;
    float soakHead = (1.0 - smoothstep(0.6, 1.0, length(q) * rr / (rr + halo))) * fade;
    o.soak = saturate(max(soakLine, soakHead)) * porous;
    // glass: the lane the drop swept, filling again over most of the period
    float laneLife = saturate(1.0 - age / max(period * 0.85, 0.5));
    o.clear = (1.0 - smoothstep(rr * 1.0, rr * 1.5, abs(du))) * laneLife * step(y0 - r, y) * step(y, yh + rr) * fade * (1.0 - porous);
    // the water surface's tilt: the drop's dome, the trail beads' domes (glass) or the line's cross slope (concrete)
    float2 tiltTrail = lerp(bq * bead * saturate(rb / aa - 0.5), float2(clamp(du / wl, -1.0, 1.0), 0.0) * tline, porous);
    // the drop is a steep dome (contact angle ~70 deg), the trail a flat film: the head tilts far more
    o.tilt = q * head * 1.6 + tiltTrail * life * inRun * 0.5;
    return o;
}

#endif
