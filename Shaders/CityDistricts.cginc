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

// District dressing for the City Tower shader (2026-09-29, user: "more variety to the window lights, more neon on the
// walls - red light districts, industrial areas and such - have a look at Blade Runner's city style").
// Docs/City/blender_city.py writes every tower's district into the vertex colour: r = id / 8 (0 generic, 1 downtown,
// 2 red-light, 3 market, 4 industrial, 5 residential), g = the building's neon level, b = retrofit clutter (AC units,
// conduits). Everything here is a pure function of that, the wall coordinates and hashes:
//   dNeon           the district's four neon colours
//   roomKind        what a lit window shows, drawn from the district's mix: office, warm home with a lamp, TV glow,
//                   neon room, grow lights, sodium plant floor, fluorescent workshop, shoji screen, red lamp, the old
//                   cool mix, stairwell; roomLight = its light through the window, kindTint = the colour it spills
//   vsign / hsign   vertical / horizontal signs from NeonGlyphs.png (Docs/City/gen_city_glyphs.py): signed distance
//                   fields, drawn as neon tubes on a dark panel or as lightboxes, averaged when the letters get small
//   shopKind        the podium's shop fronts (lobby, noodle bar, bar, convenience store, pharmacy, arcade, shutter,
//                   loading dock, love hotel, workshop) and the text / icon sets their fascias pick from
// Needs hash21 / vnoise and _NeonA.._NeonD from City Tower.shader (include after them).

#ifndef CITY_DISTRICTS_INCLUDED
#define CITY_DISTRICTS_INCLUDED

sampler2D _GlyphAtlas;

// ---------------------------------------------------------------- palettes
float3 dNeon(float did, float k)
{
    k = floor(k + 0.01);
    float3 a, b, c, d;
    if (did < 0.5)      { a = _NeonA.rgb; b = _NeonB.rgb; c = _NeonC.rgb; d = _NeonD.rgb; }
    else if (did < 1.5) { a = float3(0.15, 0.85, 1.0); b = float3(0.75, 0.95, 1.0); c = float3(0.3, 0.45, 1.0); d = float3(1.0, 0.3, 0.75); }   // downtown: cyan, ice, electric blue, magenta
    else if (did < 2.5) { a = float3(1.0, 0.16, 0.5);  b = float3(1.0, 0.1, 0.12);  c = float3(0.7, 0.25, 1.0); d = float3(1.0, 0.42, 0.3); }   // red-light: hot pink, red, violet, coral
    else if (did < 3.5) { a = float3(1.0, 0.14, 0.08); b = float3(1.0, 0.72, 0.18); c = float3(0.25, 1.0, 0.45); d = float3(0.2, 0.85, 1.0); }  // market: lantern red, gold, jade, cyan
    else if (did < 4.5) { a = float3(1.0, 0.5, 0.12);  b = float3(1.0, 0.68, 0.22); c = float3(0.6, 1.0, 0.7);  d = float3(1.0, 0.12, 0.06); }  // industrial: sodium, amber, fluoro green, warning red
    else                { a = float3(0.15, 0.9, 0.85); b = float3(1.0, 0.35, 0.65); c = float3(1.0, 0.8, 0.55); d = float3(0.35, 0.55, 1.0); }   // residential: teal, pink, warm white, blue
    return k < 0.5 ? a : (k < 1.5 ? b : (k < 2.5 ? c : d));
}

float3 dNeonMean(float did) { return (dNeon(did, 0.0) + dNeon(did, 1.0) + dNeon(did, 2.0) + dNeon(did, 3.0)) * 0.25; }

// ---------------------------------------------------------------- room kinds
// 0 office  1 warm home  2 TV  3 neon room  4 grow lights  5 sodium  6 fluorescent  7 shoji  8 red lamp  9 the old cool
// mix  10 stairwell (per wall column, not drawn from the mix). Cumulative probabilities per district.
// rows 0-5: generic and the districts' entertainment mix (bars, clubs, hotels, karaoke - the neon), 6 offices, 7 homes, 8 industry
static const float4 KCUM0[9] = { float4(0.25, 0.42, 0.52, 0.54), float4(0.10, 0.35, 0.45, 0.70), float4(0.03, 0.21, 0.30, 0.52),
                                 float4(0.05, 0.36, 0.49, 0.60), float4(0.05, 0.30, 0.40, 0.60), float4(0.03, 0.35, 0.50, 0.70),
                                 float4(0.70, 0.74, 0.75, 0.75), float4(0.03, 0.50, 0.78, 0.79), float4(0.10, 0.14, 0.15, 0.15) };
static const float4 KCUM1[9] = { float4(0.55, 0.55, 0.60, 0.60), float4(0.72, 0.72, 0.74, 0.74), float4(0.54, 0.54, 0.56, 0.68),
                                 float4(0.63, 0.68, 0.78, 0.90), float4(0.62, 0.75, 0.85, 0.85), float4(0.74, 0.74, 0.78, 0.86),
                                 float4(0.75, 0.75, 0.82, 0.82), float4(0.80, 0.80, 0.82, 0.86), float4(0.17, 0.60, 0.95, 0.95) };
static const float KCUM2[9] = { 0.60, 0.80, 0.94, 0.95, 0.92, 0.92, 0.82, 0.86, 0.95 };

// the building's programme from its district: 0 the old mix (generic towers), 1 offices, 2 homes, 3 entertainment, 4 industry
float buildingProgram(float did, float h)
{
    float4 c = did < 1.5 ? float4(0.70, 0.88, 1.0, 1.0) : (did < 2.5 ? float4(0.15, 0.45, 1.0, 1.0) : (did < 3.5 ? float4(0.15, 0.60, 1.0, 1.0) :
               (did < 4.5 ? float4(0.25, 0.35, 0.40, 1.0) : float4(0.12, 0.88, 1.0, 1.0))));
    float p = h < c.x ? 1.0 : (h < c.y ? 2.0 : (h < c.z ? 3.0 : 4.0));
    return did < 0.5 ? 0.0 : p;
}

// the share of wall neon (tubes, frames, flat signs) a programme carries
float programNeon(float prog)
{
    return prog < 0.5 ? 0.0 : (prog < 1.5 ? 0.15 : (prog < 2.5 ? 0.35 : (prog < 3.5 ? 1.0 : 0.5)));
}

// the room table row of a building
float kindRow(float prog, float did)
{
    return prog < 0.5 ? 0.0 : (prog < 1.5 ? 6.0 : (prog < 2.5 ? 7.0 : (prog < 3.5 ? did : 8.0)));
}

float roomKind(float row, float r)
{
    int d = (int)row;
    float4 c0 = KCUM0[d], c1 = KCUM1[d]; float c2 = KCUM2[d];
    return r < c0.x ? 0.0 : (r < c0.y ? 1.0 : (r < c0.z ? 2.0 : (r < c0.w ? 3.0 : (r < c1.x ? 4.0 : (r < c1.y ? 5.0 :
           (r < c1.z ? 6.0 : (r < c1.w ? 7.0 : (r < c2 ? 8.0 : 9.0))))))));
}

// the TV's picture changes with every cut; its colour and level (shared by the room and the light it spills)
float3 tvLight(float ha, float hb, float t)
{
    float cut = floor(t * (0.35 + 0.5 * hb) + ha * 17.0);
    float hc = hash21(float2(cut, ha * 91.0));
    float3 tv = hc < 0.55 ? float3(0.5, 0.68, 1.0) : (hc < 0.75 ? float3(0.85, 0.9, 1.0) : (hc < 0.9 ? float3(0.55, 1.0, 0.7) : float3(1.0, 0.55, 0.45)));
    return tv * (0.62 + 0.18 * sin(t * 6.1 + ha * 40.0) * sin(t * 2.3 + hb * 20.0) + 0.25 * (hc - 0.5));
}

// the colour a lit room spills onto the wall around its window (and its mean through the pane)
float3 kindTint(float kind, float did, float ha, float hb, float t, float3 cool)
{
    float3 c = float3(0.37, 0.49, 0.44);                                                                  // stairwell
    if (kind < 0.5) c = float3(0.57, 0.72, 0.72);
    else if (kind < 1.5) c = float3(0.62, 0.43, 0.26);
    else if (kind < 2.5) c = float3(0.14, 0.11, 0.08) + tvLight(ha, hb, t) * 0.65;
    else if (kind < 3.5) c = lerp(dNeon(did, floor(ha * 4.0)), float3(0.75, 0.7, 0.75), 0.25) * 0.6;
    else if (kind < 4.5) c = lerp(float3(0.85, 0.2, 1.0), float3(1.0, 0.3, 0.62), ha) * 0.7;
    else if (kind < 5.5) c = float3(0.63, 0.31, 0.09);
    else if (kind < 6.5) c = float3(0.37, 0.52, 0.41);
    else if (kind < 7.5) c = float3(0.7, 0.59, 0.42);
    else if (kind < 8.5) c = lerp(float3(1.0, 0.1, 0.12), float3(1.0, 0.25, 0.45), hb) * 0.55;
    else if (kind < 9.5) c = cool * 0.77;
    return c;
}

// the mean window colour of a room table row (lit rooms, pattern and tint averaged) for the distance LOD; the neon rooms of
// rows 6-8 take the generic palette mean
float3 kindMean(float row, float3 cool)
{
    int d = (int)row;
    float did = row > 5.5 ? 0.0 : row;
    float4 c0 = KCUM0[d], c1 = KCUM1[d]; float c2 = KCUM2[d];
    float3 m = c0.x * float3(0.57, 0.72, 0.72) + (c0.y - c0.x) * float3(0.62, 0.43, 0.26) + (c0.z - c0.y) * float3(0.4, 0.43, 0.49)
             + (c0.w - c0.z) * lerp(dNeonMean(did), float3(0.75, 0.7, 0.75), 0.25) * 0.6 + (c1.x - c0.w) * float3(0.65, 0.18, 0.57) + (c1.y - c1.x) * float3(0.63, 0.31, 0.09)
             + (c1.z - c1.y) * float3(0.37, 0.52, 0.41) + (c1.w - c1.z) * float3(0.7, 0.59, 0.42) + (c2 - c1.w) * float3(0.54, 0.1, 0.17)
             + (1.0 - c2) * cool * 0.77;
    return m;
}

// light of a lit room seen through its window, before the cell brightness, the lit flag and _WindowGain.
// rp = the room's back wall (parallaxed, 0..1 across the pane), w01 = the pane itself, ha / hb / hc cell hashes,
// det = detail fade (1 near .. 0 when the window is a few pixels), stripOK = the ceiling strip's own fade
float3 roomLight(float kind, float2 rp, float2 w01, float ha, float hb, float hc, float did, float t, float det, float stripOK, float3 cool)
{
    float3 c;
    if (kind < 0.5)            // office: ceiling strip, desks, monitor glows
    {
        float g = lerp(0.4, 1.0, smoothstep(0.0, 0.9, rp.y)) + lerp(0.05, 0.6 * smoothstep(0.86, 0.9, rp.y) * step(rp.y, 0.97), stripOK);
        float desk = step(0.2, rp.y) * step(rp.y, 0.31) * det;
        float mon = step(0.33, rp.y) * step(rp.y, 0.41) * step(abs(frac(rp.x * 3.0 + ha) - 0.5), 0.14) * det;
        c = float3(0.74, 0.93, 0.93) * g * (1.0 - 0.55 * desk) + float3(0.35, 0.65, 1.0) * mon * 0.9;
    }
    else if (kind < 1.5)       // warm home: a lamp in the room, the rest in its glow
    {
        float2 lp = float2(0.15 + 0.7 * ha, 0.3 + 0.25 * hb);
        float2 dd = (rp - lp) * float2(1.0, 1.35);
        float lamp = exp(-dot(dd, dd) * 7.0);
        float shade = (1.0 - smoothstep(0.035, 0.06, length((rp - lp - float2(0.0, 0.05)) * float2(1.0, 1.7)))) * det;
        c = float3(1.0, 0.7, 0.42) * (0.3 + 0.95 * lamp + 1.2 * shade);
    }
    else if (kind < 2.5)       // TV: a dim room lit by a screen that changes with every cut, a sofa back against it
    {
        float2 tp = float2(0.2 + 0.6 * hb, 0.3);
        float gl = exp(-dot(rp - tp, rp - tp) * 2.5);
        float couch = step(rp.y, 0.3) * step(0.14, rp.y) * step(abs(rp.x - (1.0 - tp.x)), 0.28) * det;
        c = (float3(1.0, 0.78, 0.55) * 0.14 + tvLight(ha, hb, t) * (0.35 + 0.75 * gl)) * (1.0 - 0.7 * couch);
    }
    else if (kind < 3.5)       // neon room (bars, clubs, studios): a saturated wash, a tube near the ceiling or on one side
    {
        float3 nc = lerp(dNeon(did, floor(ha * 4.0)), float3(0.75, 0.7, 0.75), 0.25);      // a room washed in it, not the tube itself
        float tube = (1.0 - smoothstep(0.012, 0.03, abs(rp.y - 0.86))) * det;
        float side = step(0.5, hb) * (1.0 - smoothstep(0.012, 0.03, abs(rp.x - 0.12 - 0.76 * step(0.75, hb)))) * step(0.15, rp.y) * det;
        c = nc * (0.45 + 0.25 * rp.y) + lerp(nc, float3(1.0, 1.0, 1.0), 0.5) * saturate(tube + side) * 1.6;
    }
    else if (kind < 4.5)       // grow lights: magenta-violet LED bars over dark plant silhouettes
    {
        float3 gc = lerp(float3(0.85, 0.2, 1.0), float3(1.0, 0.3, 0.62), ha);
        float bars = saturate((1.0 - smoothstep(0.01, 0.025, abs(rp.y - 0.82))) + (1.0 - smoothstep(0.01, 0.025, abs(rp.y - 0.92)))) * det;
        float leaf = step(rp.y, 0.22 + 0.2 * vnoise(float2(rp.x * 11.0 + ha * 30.0, hb * 7.0))) * det;
        c = gc * (0.7 + 1.5 * bars) * (1.0 - 0.85 * leaf);
    }
    else if (kind < 5.5)       // sodium: a plant floor under high-bay lamps
    {
        float lampsS = (1.0 - smoothstep(0.02, 0.05, length(float2((frac(rp.x * 3.0 + ha) - 0.5) / 3.0, rp.y - 0.9)))) * det;
        c = float3(1.0, 0.5, 0.14) * (0.45 + 0.35 * smoothstep(0.0, 0.9, rp.y) + 2.0 * lampsS);
    }
    else if (kind < 6.5)       // fluorescent workshop: green-white tubes, shelving, now and then a faulty tube
    {
        float tubes = saturate((1.0 - smoothstep(0.008, 0.02, abs(rp.y - 0.9))) + (1.0 - smoothstep(0.008, 0.02, abs(rp.y - 0.84)))) * det;
        float shelf = step(frac(rp.x * 3.0 + hb), 0.55) * step(rp.y, 0.5) * det;
        float faulty = step(0.85, hc) * step(0.35, frac(sin(t * 23.0 + ha * 90.0) * 43758.5));
        c = float3(0.7, 1.0, 0.78) * (0.55 + 1.2 * tubes) * (1.0 - 0.55 * shelf) * (1.0 - 0.7 * faulty);
    }
    else if (kind < 7.5)       // shoji: a paper screen in the window (not parallaxed) lit from behind, sometimes a silhouette
    {
        float2 lp = float2(0.2 + 0.6 * ha, 0.4);
        float paper = 0.55 + 0.45 * exp(-dot(w01 - lp, w01 - lp) * 5.0);
        float kum = saturate(step(abs(frac(w01.x * 4.0) - 0.5), 0.035) + step(abs(frac(w01.y * 5.0) - 0.5), 0.03)) * det;
        float2 sp = w01 - float2(0.25 + 0.5 * hb, 0.62);
        float sil = step(0.6, hc) * saturate((1.0 - smoothstep(0.075, 0.09, length(sp * float2(1.0, 0.9))))
                  + (1.0 - smoothstep(0.16, 0.19, length((sp + float2(0.0, 0.3)) * float2(0.7, 1.2))))) * det;
        c = float3(1.0, 0.84, 0.6) * paper * (1.0 - 0.8 * kum) * (1.0 - 0.6 * sil);
    }
    else if (kind < 8.5)       // red lamp behind a sheer curtain
    {
        float2 lp = float2(0.2 + 0.6 * ha, 0.35 + 0.2 * hb);
        float lamp = exp(-dot(rp - lp, rp - lp) * 6.0);
        float folds = lerp(0.85, 0.72 + 0.28 * (0.5 + 0.5 * sin(w01.x * 38.0 + ha * 9.0)), det);
        c = lerp(float3(1.0, 0.1, 0.12), float3(1.0, 0.25, 0.45), hb) * (0.35 + 0.95 * lamp) * folds;
    }
    else if (kind < 9.5)       // the city's old cool / white / warm mix under a ceiling strip
    {
        c = cool * (lerp(0.35, 1.0, smoothstep(0.0, 0.9, rp.y)) + lerp(0.054, 0.6 * smoothstep(0.86, 0.9, rp.y) * step(rp.y, 0.97), stripOK));
    }
    else                       // stairwell: dim green-white, the flights as dark diagonals
    {
        float flight = (1.0 - smoothstep(0.06, 0.1, abs(frac(rp.x * 0.9 - rp.y * 1.1 + ha) - 0.5))) * det;
        c = float3(0.72, 0.95, 0.85) * (0.42 + 0.2 * rp.y) * (1.0 - 0.7 * flight);
    }
    return c;
}

// ---------------------------------------------------------------- signs (NeonGlyphs.png)
// the sign's buzz, rare dropouts and slow breathing (sid = the sign's own hash)
float signLevel(float sid, float t)
{
    float buzz = 1.0 - 0.05 * (0.5 + 0.5 * sin(t * (57.0 + sid * 30.0))) * step(0.3, frac(t * 1.7 + sid));
    float slot = floor(t * 0.4 + sid * 10.0);
    float outage = 1.0 - step(0.97, hash21(float2(slot, sid))) * step(frac(t * 0.4 + sid * 10.0), 0.3);
    return buzz * outage * (0.94 + 0.06 * sin(t * (0.4 + sid) + sid * 6.0));
}

// shared shading of a sign from its distance field d (0.5 = the letter edge, sdfU = distance units per texel):
// style 0 neon tubes on a dark panel, 1 white lightbox with coloured letters, 2 coloured lightbox with white letters.
// small = 1 when the letters are only a few pixels tall (they average out). Returns the emission; body = the panel.
float3 signShade(float d, float tpp, float sdfU, float style, float3 ncol, float small, out float3 body)
{
    float aa = clamp(0.5 * tpp * sdfU, 0.012, 0.3);
    float fill = smoothstep(0.5 - aa, 0.5 + aa, d);
    float tube = smoothstep(0.58 - aa, 0.64 + aa, d);
    float core = smoothstep(0.68 - aa, 0.74 + aa, d);
    float glow = pow(saturate((d - 0.08) / 0.42), 2.2);
    fill = lerp(fill, 0.22, small); tube = lerp(tube, 0.14, small); core = lerp(core, 0.05, small); glow = lerp(glow, 0.3, small);
    float3 e;
    if (style < 0.5)
    {
        e = ncol * (tube * 1.25 + glow * 0.35 + fill * 0.25) + lerp(ncol, float3(1.0, 1.0, 1.0), 0.6) * core * 0.9;
        body = float3(0.01, 0.01, 0.012) + ncol * glow * 0.04;
    }
    else if (style < 1.5)
    {
        e = lerp(float3(0.95, 0.93, 0.86) * 0.5, ncol * 0.95, fill);
        body = float3(0.05, 0.05, 0.05);
    }
    else
    {
        e = lerp(ncol * 0.42, float3(1.0, 0.97, 0.92) * 0.85, fill);
        body = float3(0.03, 0.03, 0.03);
    }
    return e;
}

// a vertical sign: atlas R, cell 0..15 tall (1 : 8), 16..47 short (1 : 4); suv 0..1 on the sign (u from the viewer's
// left, v up), W x H metres, pxm = metres per screen pixel here
float3 vsign(float cellI, float2 suv, float W, float H, float style, float3 ncol, float pxm, out float3 body)
{
    float tall = step(cellI, 15.5);
    float ci = cellI - 16.0 * (1.0 - tall);
    float colA = tall > 0.5 ? ci : fmod(ci, 16.0);
    float rowA = floor(ci / 16.0);
    float2 uv = float2((colA + saturate(suv.x)) / 16.0,
                       tall > 0.5 ? 0.5 + 0.5 * saturate(suv.y) : (rowA < 0.5 ? 0.25 : 0.0) + 0.25 * saturate(suv.y));
    float tpp = pxm * 128.0 / max(W, 0.1);                            // atlas texels per screen pixel
    float d = tex2Dlod(_GlyphAtlas, float4(uv, 0.0, log2(max(tpp, 1.0)))).r;
    float small = 1.0 - smoothstep(3.0, 9.0, W * 0.88 / max(pxm, 1e-4));
    float3 e = signShade(d, tpp, 1.0 / 20.0, style, ncol, small, body);
    // a dark metal frame 5 cm round the panel
    float ed = min(min(suv.x, 1.0 - suv.x) * W, min(suv.y, 1.0 - suv.y) * H);
    float frame = (1.0 - smoothstep(0.04, 0.06 + pxm * 0.5, ed)) * (1.0 - small);
    body = lerp(body, float3(0.02, 0.02, 0.022), frame);
    return e * (1.0 - frame);
}

// a horizontal sign: atlas G, cell 0..63 (4 x 16, 4 : 1)
float3 hsign(float cellI, float2 suv, float W, float style, float3 ncol, float pxm, out float3 body)
{
    float colA = fmod(cellI, 4.0), rowA = floor(cellI / 4.0);
    float2 uv = float2((colA + saturate(suv.x)) / 4.0, 1.0 - (rowA + 1.0 - saturate(suv.y)) / 16.0);
    float tpp = pxm * 512.0 / max(W, 0.1);
    float d = tex2Dlod(_GlyphAtlas, float4(uv, 0.0, log2(max(tpp, 1.0)))).g;
    float small = 1.0 - smoothstep(3.0, 9.0, W * 0.2 / max(pxm, 1e-4));
    return signShade(d, tpp, 1.0 / 16.0, style, ncol, small, body);
}

// an icon: atlas B, cell 0..63 (8 x 8, 1 : 1); returns the distance field value
float iconSDF(float cellI, float2 suv, float W, float pxm)
{
    float colA = fmod(cellI, 8.0), rowA = floor(cellI / 8.0);
    float2 uv = float2((colA + saturate(suv.x)) / 8.0, 1.0 - (rowA + 1.0 - saturate(suv.y)) / 8.0);
    float tpp = pxm * 256.0 / max(W, 0.05);
    return tex2Dlod(_GlyphAtlas, float4(uv, 0.0, log2(max(tpp, 1.0)))).b;
}

// vertical sign cells that suit a district (the generator's BLADE_TALL / BLADE_SHORT)
static const float VT_RL[8] = { 1, 2, 5, 6, 7, 3, 15, 8 };
static const float VT_MK[9] = { 0, 9, 12, 13, 14, 3, 4, 10, 11 };
static const float VT_RS[5] = { 0, 12, 9, 14, 3 };
static const float VT_DT[5] = { 3, 4, 10, 11, 8 };
static const float VS_RL[14] = { 0, 1, 5, 6, 11, 13, 14, 23, 24, 27, 28, 29, 31, 15 };
static const float VS_MK[18] = { 2, 3, 4, 7, 8, 9, 10, 12, 17, 18, 19, 20, 21, 22, 25, 26, 30, 16 };
static const float VS_RS[11] = { 0, 2, 3, 4, 7, 10, 12, 13, 17, 21, 30 };
static const float VS_DT[5] = { 8, 16, 13, 1, 26 };

float vsignCell(float did, float tall, float h)
{
    float cell;
    if (tall > 0.5)
        cell = (did > 1.5 && did < 2.5) ? VT_RL[(int)(h * 7.999)] : ((did > 2.5 && did < 3.5) ? VT_MK[(int)(h * 8.999)] :
               (did > 4.5 ? VT_RS[(int)(h * 4.999)] : VT_DT[(int)(h * 4.999)]));
    else
        cell = 16.0 + ((did > 1.5 && did < 2.5) ? VS_RL[(int)(h * 13.999)] : ((did > 2.5 && did < 3.5) ? VS_MK[(int)(h * 17.999)] :
               (did > 4.5 ? VS_RS[(int)(h * 10.999)] : VS_DT[(int)(h * 4.999)])));
    return cell;
}

// ---------------------------------------------------------------- shop fronts on the podium
// 0 corporate lobby  1 noodle bar  2 bar / club  3 convenience store  4 pharmacy  5 arcade  6 shutter (closed)
// 7 loading dock  8 love hotel  9 workshop. Cumulative per district.
static const float4 SCUM0[6] = { float4(0.45, 0.55, 0.60, 0.70), float4(0.40, 0.52, 0.58, 0.72), float4(0.04, 0.18, 0.46, 0.52),
                                 float4(0.02, 0.32, 0.40, 0.52), float4(0.02, 0.08, 0.10, 0.14), float4(0.10, 0.30, 0.35, 0.53) };
static const float4 SCUM1[6] = { float4(0.72, 0.74, 0.92, 0.92), float4(0.80, 0.86, 0.95, 0.95), float4(0.55, 0.67, 0.78, 0.78),
                                 float4(0.62, 0.70, 0.84, 0.84), float4(0.14, 0.14, 0.40, 0.82), float4(0.61, 0.65, 0.88, 0.88) };
static const float SCUM2[6] = { 0.92, 0.95, 0.95, 0.87, 0.82, 0.88 };

float shopKind(float did, float r)
{
    int d = (int)did;
    float4 c0 = SCUM0[d], c1 = SCUM1[d]; float c2 = SCUM2[d];
    return r < c0.x ? 0.0 : (r < c0.y ? 1.0 : (r < c0.z ? 2.0 : (r < c0.w ? 3.0 : (r < c1.x ? 4.0 : (r < c1.y ? 5.0 :
           (r < c1.z ? 6.0 : (r < c1.w ? 7.0 : (r < c2 ? 8.0 : 9.0))))))));
}

// fascia texts (atlas G) and icons (atlas B) per shop kind, so a pharmacy says PHARMACY
static const float TX_FOOD[16] = { 2, 11, 12, 24, 26, 27, 35, 40, 42, 43, 48, 49, 51, 56, 57, 62 };
static const float TX_BAR[15]  = { 0, 4, 7, 8, 17, 18, 19, 22, 25, 37, 47, 59, 63, 3, 44 };
static const float TX_SHOP[6]  = { 5, 6, 39, 41, 46, 16 };
static const float TX_MED[5]   = { 10, 32, 61, 31, 23 };
static const float TX_PLAY[7]  = { 20, 21, 28, 38, 52, 54, 50 };
static const float TX_HOTEL[5] = { 1, 29, 30, 34, 45 };
static const float TX_TECH[9]  = { 9, 13, 14, 15, 33, 36, 55, 60, 53 };
static const float IC_FOOD[4] = { 3, 23, 5, 6 };
static const float IC_BAR[4]  = { 2, 24, 22, 45 };
static const float IC_PLAY[4] = { 1, 13, 16, 46 };
static const float IC_HOTEL[4] = { 0, 44, 9, 10 };
static const float IC_TECH[4] = { 18, 26, 36, 37 };

float shopText(float sk, float h)
{
    return sk < 1.5 ? TX_FOOD[(int)(h * 15.999)] : (sk < 2.5 ? TX_BAR[(int)(h * 14.999)] : (sk < 3.5 ? TX_SHOP[(int)(h * 5.999)] :
           (sk < 4.5 ? TX_MED[(int)(h * 4.999)] : (sk < 5.5 ? TX_PLAY[(int)(h * 6.999)] : (sk < 8.5 ? TX_HOTEL[(int)(h * 4.999)] : TX_TECH[(int)(h * 8.999)])))));
}

float shopIcon(float sk, float h)
{
    return sk < 1.5 ? IC_FOOD[(int)(h * 3.999)] : (sk < 2.5 ? IC_BAR[(int)(h * 3.999)] : (sk < 3.5 ? 34.0 : (sk < 4.5 ? 4.0 :   // 24 / the pharmacy cross
           (sk < 5.5 ? IC_PLAY[(int)(h * 3.999)] : (sk < 8.5 ? IC_HOTEL[(int)(h * 3.999)] : IC_TECH[(int)(h * 3.999)])))));
}

#endif
