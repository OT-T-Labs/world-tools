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

// The tower atlas (2026-11-12, user: "we need to rebuild that into a shader that uses predefined texture ... proper
// atlassing"): what City Tower Atlas.shader looks up instead of computing it for every pixel. Three textures, baked by
// Assets/Cyrus/Editor/CityTowerAtlas.cs in exactly this layout (change both together):
//   _RoomAtlas   Texture2DArray, one slice per lit room: the room as a box in one-point perspective (2026-11-19) - its
//                back wall the middle ROOM_BOX_FAR of the tile, the room ROOM_BOX_K panes wide / high with the pane in
//                the middle of its front, ROOM_BOX_D metres deep; the shader traces the box from the eye. A shoji slice
//                is the flat pane (0..1). Linear light / ROOM_GAIN, sRGB, mips; the 4 x 4 mip read at its middle is the
//                back wall's mean = the light the room spills
//   _WallAtlas   Texture2DArray, one bay x one floor of a facade (repeats): rgb the wall - base colour, window frame and
//                mullion, sill, spandrel bands, panel seams, louvres - and a = the glass. Per facade type and (with the
//                window | solid wall: corners, the walls behind signs and LED bands) one tile from the bake shader, or
//                the generated ones of Docs/City/tools/tower_wall_gen.py: variant 0 plain, the others with what people
//                fixed to the wall; then the four trims. The table below is written by CityTowerAtlas.BakeWalls
//   _CellNoise   256 x 256 random numbers, point sampled at the cell index: the cell hashes of the old shader
//   _TowerDetail 9.6 m of leaves, smooth noise, ragged edges and leaf gaps (vines, roofs, foliage)
//   _ShopFronts / _ShopSigns / _ShopRooms   the shop catalogue (Docs/City/tools/tower_shop_catalogue.py), see below

#ifndef CITY_TOWER_ATLAS_INCLUDED
#define CITY_TOWER_ATLAS_INCLUDED

#define ROOM_GAIN 3.0
#define ROOM_MEAN_MIP 6.0      // 256 x 256 tiles: the 4 x 4 mip, read at its middle
#define ROOM_BOX_K float2(2.0, 1.4)       // CityTowerAtlas.cs BoxKx, BoxKy
#define ROOM_BOX_FAR 0.7                  // CityTowerAtlas.cs BoxFar
#define ROOM_BOX_DE 2.33333               // ROOM_BOX_FAR / (1 - ROOM_BOX_FAR)
#define ROOM_BOX_GRAD float2(0.35, 0.5)   // ROOM_BOX_FAR / ROOM_BOX_K: tile uv per pane, seen head-on
#define ROOM_BOX_D 3.0                    // metres
// open-plan floors (2026-11-19): a lit office floor behind a glass wall, a ribbon window or on a whole lit floor is ONE
// floor - no walls between its panes. Its tile (ROOM_OPEN0 + 0..3, one per floor of a building) is the long back wall
// across the tile's whole width with the floor below and the ceiling above; it lies along the wall by metres,
// ROOM_OPEN_ASPECT room heights long, mirrored every other time
#define ROOM_OPEN0 163.0                  // CityTowerAtlas.cs: after the rooms and the dressed rooms
#define ROOM_OPEN_D 6.0                   // metres deep
#define ROOM_OPEN_ASPECT 2.0

// first slice of each room kind (CityDistricts.cginc: 0 office, 1 warm home, 2 TV, 3 neon room, 4 grow lights, 5 sodium,
// 6 workshop, 7 shoji, 8 red lamp, 9 the old cool mix, 10 stairwell) and how its variants are laid out:
//   office 4 (monitors) | home 4 lamp x 2 lamp height | TV 4 pictures x 3 places | neon 6 districts x 4 colours x 3 tubes
//   (none, left, right) | grow 4 | sodium 3 | workshop 4 | shoji 4 lamps x 2 (plain, a silhouette) | red lamp 3 x 2 |
//   old mix 3 (warm, cool, white) | stairwell 3
// then the dressed rooms (2026-11-18): every office and every home slice three more times with something standing at
// the window (a silhouette of Docs/City/window_props.png composited in by CityTowerAtlas.Bake): offices from ROOM_DRESS0,
// homes 12 later; ROOM_DRESSED of the lit offices and homes show one
#define ROOM_SLICES 167
#define ROOM_DRESS0 127.0
#define ROOM_DRESSED 0.62

// r1, r2: the cell's two variant numbers; wsel / warmBias pick the old mix's colour; the TV's picture changes with its cuts
float roomSlice(float kind, float did, float r1, float r2, float wsel, float warmBias, float t)
{
    float s;
    float dsel = frac(r1 * 7.31 + r2 * 3.17);
    if (kind < 0.5) s = dsel < ROOM_DRESSED ? ROOM_DRESS0 + floor(r1 * 4.0) * 3.0 + floor(frac(dsel * 29.0) * 3.0) : floor(r1 * 4.0);
    else if (kind < 1.5)
    {
        float hs = floor(r1 * 4.0) * 2.0 + floor(r2 * 2.0);
        s = dsel < ROOM_DRESSED ? ROOM_DRESS0 + 12.0 + hs * 3.0 + floor(frac(dsel * 29.0) * 3.0) : 4.0 + hs;
    }
    else if (kind < 2.5)
    {
        float cut = floor(t * (0.35 + 0.5 * r2) + r1 * 17.0);
        float hc = hash21(float2(cut, r1 * 91.0));
        s = 12.0 + (hc < 0.55 ? 0.0 : (hc < 0.75 ? 1.0 : (hc < 0.9 ? 2.0 : 3.0))) * 3.0 + floor(r2 * 3.0);
    }
    else if (kind < 3.5) s = 24.0 + (did * 4.0 + floor(r1 * 4.0)) * 3.0 + (r2 < 0.5 ? 0.0 : (r2 < 0.75 ? 1.0 : 2.0));
    else if (kind < 4.5) s = 96.0 + floor(r1 * 4.0);
    else if (kind < 5.5) s = 100.0 + floor(r1 * 3.0);
    else if (kind < 6.5) s = 103.0 + floor(r2 * 4.0);
    else if (kind < 7.5) s = 107.0 + floor(r1 * 4.0) * 2.0;        // the plain screen: its second slice has someone's shadow on the
                                                                   // paper (user 2026-11-17: "remove the people from the windows")
    else if (kind < 8.5) s = 115.0 + floor(r1 * 3.0) * 2.0 + floor(r2 * 2.0);
    else if (kind < 9.5) s = 121.0 + (wsel < warmBias * 0.8 ? 0.0 : (wsel < 0.9 ? 1.0 : 2.0));
    else s = 124.0 + floor(r1 * 3.0);
    return s;
}

// the wall tiles by facade type x 2 + (0 with the window, 1 solid): the first slice, how many variants, and whether they
// are stored against the wall's own mean (generated tiles: rgb x WALL_STORE x the type's wall colour x _WallDetail)
static const float WALL_FIRST[16] = { 0, 7, 10, 18, 19, 25, 28, 35, 38, 39, 0, 7, 40, 41, 42, 43 };
static const float WALL_COUNT[16] = { 7, 3, 8, 1, 6, 3, 7, 3, 1, 1, 7, 3, 1, 1, 1, 1 };
static const float WALL_TRIM_REL[4] = { 0, 0, 1, 0 };
static const float WALL_REL[16] = { 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 1, 1, 0, 0, 0, 0 };
#define WALL_TRIMS 44.0
#define WALL_SLICES 65
#define WALL_STORE 4.0
// the windows' dressing (2026-11-18, Docs/City/tools/tower_window_dress.py): per facade type its first dressed tile (a
// copy of the plain windowed tile with blinds or curtains in the glass) and how many; DRESS_SHARE of the plain cells
// of a type that has them show one. Written by CityTowerAtlas.BakeWalls
static const float DRESS_FIRST[8] = { 48, 55, 55, 58, 65, 48, 65, 65 };
static const float DRESS_COUNT[8] = { 7, 0, 3, 7, 0, 7, 0, 0 };
#define DRESS_SHARE 0.7

// the wall tile of a cell: its facade type's plain one (variant 0) or, with the chance `clutter`, one of the others;
// a plain windowed cell is dressed (blinds, curtains) with the chance DRESS_SHARE where the type has dressed tiles;
// rnd = the cell's random number; the trims (type 10) by their parameter
float wallSlice(float ftype, float fparam, float windowed, float rnd, float clutter, out float rel)
{
    float slice;
    if (abs(ftype - 10.0) < 0.5)
    {
        float tp = clamp(floor(fparam + 0.5), 0.0, 3.0);
        rel = WALL_TRIM_REL[(int)tp];
        slice = WALL_TRIMS + tp;
    }
    else
    {
        int k = (int)(clamp(floor(ftype + 0.5), 0.0, 7.0) * 2.0 + (windowed > 0.5 ? 0.0 : 1.0));
        float n = WALL_COUNT[k];
        rel = WALL_REL[k];
        float var = rnd < clutter ? 1.0 + floor(frac(rnd * 37.0) * (n - 1.0)) : 0.0;
        slice = WALL_FIRST[k] + min(var, n - 1.0);
        int t = (int)clamp(floor(ftype + 0.5), 0.0, 7.0);
        float dn = DRESS_COUNT[t], dr = frac(rnd * 53.17);
        if (var < 0.5 && windowed > 0.5 && dn > 0.5 && dr < DRESS_SHARE) slice = DRESS_FIRST[t] + min(floor(frac(dr * 11.3) * dn), dn - 1.0);
    }
    return slice;
}

// the module of a glass curtain wall cell (facade type 1, tower_wall_gen.py curtain_tile): one per floor of a building -
// the building's own (the plain variant 0 for two towers in five, else one of 2 .. n - 1), and on one floor in eight
// the louvred spandrel (variant 1). rBuilding, rFloor = the building's and the floor's random numbers
float wallSliceFloor(float ftype, float windowed, float rBuilding, float rFloor, out float rel)
{
    int k = (int)(clamp(floor(ftype + 0.5), 0.0, 7.0) * 2.0 + (windowed > 0.5 ? 0.0 : 1.0));
    float n = WALL_COUNT[k];
    rel = WALL_REL[k];
    float own = rBuilding < 0.4 ? 0.0 : 2.0 + floor(frac(rBuilding * 23.0) * max(n - 2.0, 1.0));
    float var = rFloor < 0.125 ? 1.0 : own;
    return WALL_FIRST[k] + min(var, n - 1.0);
}

// ---------------------------------------------------------------- the shops (2026-11-17, tower_shop_catalogue.py)
// Every open shop is one designed triple: its sign (a real word), its own front, a room of its trade.
// _ShopFronts: Texture2DArray, one slice per open shop - the front without its glass (door, frame, base and what says
// the trade: a hover engine by the door, a tooth, an awning), from the pavement to the top of the windows: rgb the front's light /
// SHOP_FRONT_GAIN times a (its picture as a night street lights it, its tubes and lamps brighter), a = the front (0 = a
// pane the room shows through) - then the closed units' shutters and dock doors.
// _ShopSigns: Texture2DArray, one slice per open shop in the fronts' order (its word in neon or as a lightbox on black,
// 4 : 1), light on the fascia.
// _ShopRooms: Texture2DArray, one slice per trade (words of one trade share a room): a room seen straight on in
// one-point perspective; the shader maps it onto a box behind the glass, so the walls, the floor and the ceiling move
// with the view.
// Which shop a unit is comes from the deal (City Tower Atlas.shader "the deal"): the district's list below, walked along
// the wall. The tables between the two marks are written by `tower_shop_catalogue.py deal`.
#define SHOP_FRONT_W 768.0
#define SHOP_FRONT_H 384.0
#define SHOP_FRONT_TOP 3.44     // a front picture: kerb to the top of its fascia, the board and the sign in it (2026-11-18)
#define SHOP_FRONT_GAIN 2.5
#define SHOP_FRONT_LIT 0.3       // of the picture: what the front's light is at most where nothing glows (its albedo follows from it)
#define SHOP_SIGN_W 512.0
#define SHOP_SIGN_GAIN 1.8       // a tube's core; a lightbox is stored x 0.27 (tower_sign_gen.py)
#define SHOP_ROOM_W 512.0
#define SHOP_ROOM_GAIN 1.5

// ---- SHOP TABLES (written by Docs/City/tools/tower_shop_catalogue.py deal - not by hand)
// A front slice = an open shop (kind slot x SHOP_PER_KIND + its word; the sign array has the same order), then the
// closed units: shutters from SHOP_OPEN, dock doors from SHOP_DOCK0.
#define SHOP_OPEN 24.0
#define SHOP_PER_KIND 3.0
#define SHOP_DOCK0 34.0
#define SHOP_FRONTS 38
#define SHOP_ROOMS 24
// per front: x = its own width / height (every slice is stored 2.25 : 1), y = the part a unit narrower than the front
// keeps (0 its left end, 0.5 the middle, 1 its right end: where the door is, or the thing that says the trade),
// z = 1: it has lamps or neon of its own (no computed outline round a bar's, an arcade's, a hotel's window)
static const float3 SHOP_FRONT_FIT[38] = { float3(1.94, 0.5, 1), float3(2.02, 0.5, 1), float3(2.48, 0.5, 1), float3(2.19, 0.5, 1), float3(2.28, 0.5, 1), float3(2.04, 0.5, 1), float3(2.04, 0.5, 1), float3(2.06, 0.5, 1), float3(2.43, 0.41, 1), float3(2.39, 0.5, 1), float3(2.04, 0.49, 1), float3(2.33, 0.5, 1), float3(2.19, 0.42, 1), float3(2.12, 0.5, 1), float3(2.04, 0.46, 1), float3(2.04, 0.5, 1), float3(2.14, 0.5, 1), float3(2.33, 0.48, 1), float3(2.33, 0.49, 1), float3(1.97, 0.5, 1), float3(2.47, 0.46, 1), float3(2.17, 0.5, 1), float3(2.42, 0.5, 1), float3(2.19, 0.5, 1), float3(1.84, 0.5, 0), float3(1.74, 0.5, 0), float3(2.27, 0.5, 0), float3(1.67, 0.5, 0), float3(1.72, 0.5, 0), float3(1.79, 0.5, 0), float3(1.78, 0.5, 0), float3(1.62, 0.5, 0), float3(1.51, 0.5, 0), float3(1.97, 0.5, 0), float3(1.67, 0.5, 0), float3(1.93, 0.5, 0), float3(1.58, 0.5, 0), float3(1.37, 0.5, 0) };
// per open shop its room's slice; per room how much of the picture's width its back wall takes
static const float SHOP_ROOM_OF[24] = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23 };
static const float SHOP_FAR[24] = { 0.51, 0.62, 0.46, 0.43, 0.5, 0.5, 0.41, 0.44, 0.59, 0.6, 0.52, 0.47, 0.43, 0.44, 0.54, 0.41, 0.43, 0.44, 0.44, 0.49, 0.53, 0.49, 0.5, 0.44 };
// per front 1: a unit narrower than 80 % of its width is no shop (WHOLE: the lobbies, the sauna)
static const float SHOP_WHOLE[38] = { 1, 1, 1, 0, 0, 0, 0, 1, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
// per room the height of its back wall in metres (ROOM_H: its real size; the room is twice as wide)
static const float SHOP_ROOM_H[24] = { 4.2, 4.2, 3.4, 3, 4, 2.8, 2.8, 3.2, 4.2, 3.6, 4, 3.2, 3, 3.2, 2.8, 2.8, 3, 3.2, 3.2, 3.8, 4.5, 3.8, 4, 3 };
// the deal: per district (0 generic, 1 downtown, 2 red-light, 3 market, 4 industrial, 5 residential) its list of
// front slices - SHOP_DEAL_M entries from SHOP_DEAL_AT on
static const float SHOP_DEAL_M[6] = { 28, 26, 21, 25, 42, 26 };
static const float SHOP_DEAL_AT[6] = { 0, 28, 54, 75, 100, 142 };
static const float SHOP_DEAL[168] = { 15, 29, 4, 19, 22, 7, 14, 2, 21, 27, 5, 0, 28, 17, 11, 26, 20, 6, 24, 13, 1, 3, 31, 9, 23, 12, 25, 18, 1, 5, 21, 25, 11, 18, 30, 8, 22, 10, 4, 2, 14, 20, 24, 15, 0, 7, 3, 12, 19, 17, 6, 13, 28, 9, 3, 15, 12, 8, 23, 16, 26, 6, 20, 4, 32, 14, 1, 18, 27, 11, 7, 30, 17, 22, 33, 32, 15, 22, 29, 20, 3, 1, 16, 24, 11, 18, 2, 7, 31, 9, 5, 14, 6, 27, 23, 4, 17, 26, 21, 13, 28, 25, 24, 23, 35, 36, 17, 37, 34, 30, 10, 33, 27, 35, 36, 13, 37, 34, 22, 31, 36, 14, 35, 32, 4, 37, 34, 21, 29, 36, 3, 35, 34, 11, 37, 26, 1, 35, 36, 18, 37, 34, 20, 23, 24, 15, 18, 27, 9, 3, 31, 14, 32, 1, 29, 12, 18, 26, 6, 4, 28, 17, 30, 19, 11, 33, 5, 25 };
// ---- END SHOP TABLES

// The shop unit under ub along a shop floor (City Tower Atlas.shader "the shop units", 2026-11-18): the deal's entries one
// after another from the wall's start (the building's bEz + its wall's + its level's: sfl the floor number), each as
// many bays as its front is wide at its real size (SHOP_FRONT_FIT x 2.72 m), the last what is left. ub = metres from
// the first bay, baysW = the bays' width. Called twice by the shader on purpose (the corner rule before the window grid,
// the shop itself after it), so its results are not held across the window code: held there they cost the GTX 1070 Ti
// 0.6 - 0.9 ms (two more registers, Docs/City/README.md)
void shopUnit(float ub, float baysW, float pitch, float did, float faceId, float sfl, float bEz,
              out float uId, out float uS, out float unitW, out float shop)
{
    float dM = SHOP_DEAL_M[(int)did];
    float lvAt = fmod(floor(sfl * 0.5) + 64.0, 2.0) * floor(dM * 0.5) + floor(fmod(floor((sfl + 3.0) / 8.0) + 64.0, 8.0) * dM / 8.0)
               + (fmod(sfl + 64.0, 2.0) < 0.5 ? floor(dM * 0.25) : 0.0);
    float faceAt = baysW < 4.0 ? floor((faceId + 4.0) * dM / 32.0) - 1.0 : floor(faceId * dM / 32.0);
    float at0 = SHOP_DEAL_AT[(int)did] + 0.5, deal0 = bEz + faceAt + lvAt + dM;
    uId = 0.0; uS = 0.0; unitW = pitch; shop = 0.0;
    [loop] for (int k = 0; k < 16; k++)
    {
        shop = SHOP_DEAL[(int)(at0 + fmod(deal0 + uId, dM))];
        unitW = max(1.0, floor((SHOP_FRONT_FIT[(int)(shop + 0.5)].x * 2.72 + 0.36) / pitch + 0.5)) * pitch;
        if (ub < uS + unitW || uS + unitW >= baysW - 1e-3) break;
        uS += unitW; uId += 1.0;
    }
}

#endif
