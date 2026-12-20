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

Shader "OTT Labs/City Tower Atlas"
{
    // City Tower with its facade work looked up in the tower atlas instead of computed per pixel (CityTowerAtlas.cginc,
    // made by the tower atlas baker): cell hashes -> the cell noise, rooms -> the room atlas, frames / sills /
    // spandrels / seams -> the wall atlas.
    // Night-city towers for the mid distance (60..550 m), bridging the world to the skybox panorama.
    // Every facade is built from the mesh's uv sets and vertex colour (plus NeonGlyphs.png for the signs):
    //   uv0 = (building seed, building top y)      uv1 = (facade type, parameter)
    //   uv2 = (metres along the wall from the viewer's left edge, wall width): the window bays are laid out
    //   per wall, centred, with at least _CornerMargin of solid wall at both edges (no windows wrapping
    //   around corners; chamfers and round towers get proper bays). Rows follow world y (_FloorH).
    //   colour = (district / 8, neon level, retrofit, 1) from the city generator (see CityDistricts.cginc)
    // Facade types: 0 punched concrete (piers, wet streaks)  1 curtain wall (1.5 m mullions, spandrels)
    //   2 ribbon windows  3 panel cladding (seams, small windows)  4 gold glass (banks)  5 arcology
    //   (green windows, terrace rim on every tier)  6 glass (param 1 = glass crown: pyramids and wedges on their own
    //   panel frame, _CrownStyle; param 2 / 3 = dome / dome crown: ribs on the dome frame from uv2 / uv3, see below)  7 spire (metal, vertical light strips)  8 emissive accent
    //   (parameter = hue: 0 gold 1 cyan 2 green 3 magenta 4 the building's neon 5 white) for rings and light
    //   bands  9 LED screen box  10 trim (param 0 dark metal, 1 louvres, 2 stone, 3 chrome reflecting the
    //   sky) for cornices, fins, piers, ledges and roof plant  12 blade sign face (param = glyph cell + 100 x style,
    //   uv3 = the sign's (bottom y, height))  13 the underside of a walkway deck or skybridge (downlights). Common: per-panel tone variation, grime near the fog sea, district rooms behind
    //   the windows, whole lit office floors, stairwells, a podium street of shop fronts, wall signs and neon, industrial
    //   wall packs, AC units and conduits, an animated media band on some towers, roof neon rims, lightning from the
    //   strike's side.
    // Haze is done HERE, not by Unity fog: the body blends toward a blurred skybox sample along the view
    // ray over _HazeRange (the same curve the panorama is rendered with), lights reach _LightReach x
    // further, and below _SeaLevel the facades sink into the fog sea colour. Opaque, target 3.0.

    Properties
    {
        _Concrete   ("Concrete",              Color) = (0.055, 0.058, 0.072, 1)
        _Glass      ("Glass Tower Tint",      Color) = (0.03, 0.045, 0.07, 1)
        _Roof       ("Roof",                  Color) = (0.035, 0.036, 0.045, 1)
        _Gold       ("Gold Glass / Accent",   Color) = (1.0, 0.78, 0.38, 1)
        _WindowWarm ("Window Warm",           Color) = (1.0, 0.72, 0.42, 1)
        _WindowCool ("Window Cool",           Color) = (0.62, 0.78, 1.0, 1)
        _WindowWhite("Window White",          Color) = (0.92, 0.94, 1.0, 1)
        _WarmShare  ("Warm Window Share (min, max per building)", Vector) = (0.35, 0.85, 0, 0)
        _WindowGain ("Window Brightness",     Range(0, 6)) = 2.0
        _WindowW    ("Window Pitch (m)",      Range(1, 8)) = 3.0
        _FloorH     ("Floor Height (m)",      Range(2, 6)) = 3.6
        _CornerMargin ("Corner Wall (m, mirrors the generator's CORNER_M)", Range(0, 3)) = 0.75
        _LitMin     ("Lit Fraction Min",      Range(0, 1)) = 0.16
        _LitMax     ("Lit Fraction Max",      Range(0, 1)) = 0.48
        _Flicker    ("Flicker Depth",         Range(0, 1)) = 0.25
        _FlickerCells ("Flicker Cells (fraction)", Range(0, 0.05)) = 0.004
        _NeonGain   ("Roof / Wall Neon Brightness",  Range(0, 6)) = 2.5
        _NeonChance ("Roof Neon Chance",      Range(0, 1)) = 0.45
        _NeonA      ("Building Neon A (35 %)", Color) = (1.0, 0.2, 0.7, 1)
        _NeonB      ("Building Neon B (25 %)", Color) = (0.15, 0.9, 1.0, 1)
        _NeonC      ("Building Neon C (25 %)", Color) = (1.0, 0.55, 0.15, 1)
        _NeonD      ("Building Neon D (15 %)", Color) = (0.15, 0.9, 1.0, 1)
        _MediaChance("Media Band Chance",     Range(0, 1)) = 0.15
        _MediaGain  ("Media Band Brightness", Range(0, 6)) = 1.8
        [Header(LED walls)]
        [NoScaleOffset] _SignAtlas ("Sign Atlas (logos shown on the LED walls)", 2D) = "black" {}
        _SignCells  ("Sign Atlas Cells (columns, rows)", Vector) = (4, 8, 0, 0)
        _LedPitch   ("LED Pixel Pitch (m)",   Range(0.04, 0.5)) = 0.12
        _LedGain    ("LED Brightness",        Range(0, 6)) = 2.2
        _LedSpeed   ("LED Scroll Speed (m/s)",Range(0, 6)) = 1.5
        [Header(Districts)]
        [NoScaleOffset] _GlyphAtlas ("Neon Glyphs (NeonGlyphs.png: SDF, R vertical signs, G horizontal, B icons)", 2D) = "black" {}
        _NeonLevel  ("District Neon Level (x each building's own)", Range(0, 2)) = 1
        _RoomMix    ("Room Variety (0 = the generic cool windows, 1 = district rooms)", Range(0, 1)) = 1
        _FarWin     ("Flat Windows Below (window height px, 0 = off)", Range(0, 24)) = 9
        _SignGain   ("Sign Brightness",       Range(0, 4)) = 1.3
        _ShopGain   ("Shop Front Brightness", Range(0, 4)) = 1
        _ShutterTags ("Shutter Tags (0 none, 1 painted tags, 2 scribbles)", Range(0, 2)) = 1
        _CrownStyle ("Glass Crown (1 night glass, 2 lit atrium, 3 dark frame)", Range(1, 3)) = 1
        _CrownMirror ("Glass Roof Mirror (0 plain glass, 1 mirror panes, 2 + the city in the glass, 3 + cool coating)", Range(0, 3)) = 2
        _SimpleDepth ("Simple Shading Deeper Than (m under the fog sea, 0 = off)", Float) = 50
        _FarBreakTo ("Fog Breaks Only Within (m, 0 = everywhere)", Float) = 0
        _FarGlowFrom ("Windows Glow Beyond (m, 0 = off)", Float) = 0
        _FarVinesFrom ("Coarse Vine Curtains Beyond (m, 0 = off)", Float) = 0
        _WallPackGain ("Industrial Wall Lights", Range(0, 4)) = 1
        _PodiumY    ("Street Deck Level (world y, a floor line)", Float) = -3.6
        _DeckLevels ("Walkway Deck Levels (street, sky 1, 2, 3; the city generator's DECK_LEVELS)", Vector) = (-3.6, 18, 54, 90)
        [Header(Haze)]
        _HazeColor  ("Haze Colour (fallback)", Color) = (0.33, 0.33, 0.39, 1)
        _SkyHaze    ("Haze from Skybox (0 colour, 1 sky sample)", Range(0, 1)) = 1
        _SkyBlur    ("Sky Sample Blur (mip)", Range(0, 6)) = 1.5
        _HazeRange  ("Haze Range (m)",        Range(100, 3000)) = 1000
        _HazeNear   ("Haze Near Range (m, linear term)", Range(100, 20000)) = 20000
        _LightReach ("Light Reach (x range)", Range(1, 4)) = 1.3
        _SeaLevel   ("Fog Sea Level (world y)", Float) = -6
        _SeaDepth   ("Fog Sea Depth (m to full)", Range(5, 400)) = 90
        _SeaColor   ("Fog Sea Colour",        Color) = (0.24, 0.25, 0.30, 1)
        _SeaDeepen  ("Under closed fog: sea colour (0) or the deep haze (1)", Range(0, 1)) = 1
        _SkyLight   ("Sky Fill",              Color) = (0.30, 0.29, 0.36, 1)
        _SkyDirect  ("Sky Light by Wall Direction", Range(0, 1)) = 0.6
        _SkyRef     ("Sky Reference Luminance (linear, from the sky reflection bake)", Float) = 0.08
        _EdgeLight  ("Wall Edge Highlight",   Range(0, 2)) = 0.5
        [Header(Under the fog deck)]
        [NoScaleOffset] _BreakTex ("Break Noise (RainCloudNoise)", 2D) = "gray" {}
        _Break      ("Breaks (tile m, threshold, softness, drift m/s)", Vector) = (260, 2, 0.05, 1.5)
        _BreakWind  ("Break Wind (xz)", Vector) = (0.35, 0, 0.15, 0)
        _DeepHaze   ("Haze Under the Deck", Color) = (0.045, 0.07, 0.075, 1)
        _DeepSky    ("Sky Light Under the Deck", Range(0, 1)) = 0.35
        _DeckAir    ("Light Reach Under the Deck (m, 0 = off)", Float) = 0
        _GroundY    ("City Floor (world y)", Float) = -400
        _StreetGlow ("Street Light on the Lower Walls (rgb, a = strength)", Color) = (1.0, 0.55, 0.3, 0.5)
        _StreetGlowRange ("Street Light Height (m)", Float) = 70
        [Header(Atlas)]
        [NoScaleOffset] _RoomAtlas ("Room Atlas (lit rooms through their panes)", 2DArray) = "" {}
        [NoScaleOffset] _WallAtlas ("Wall Atlas (one bay x one floor per facade type)", 2DArray) = "" {}
        [NoScaleOffset] _CellNoise ("Cell Noise (256 x 256, point sampled)", 2D) = "gray" {}
        [NoScaleOffset] _ShopFronts ("Shop Fronts (one per shop: door / frame / base, a = front; then shutters, dock doors)", 2DArray) = "" {}
        [NoScaleOffset] _ShopRooms ("Shop Rooms (one per trade, mapped as a box behind the glass)", 2DArray) = "" {}
        _WallDetail ("Generated Walls: brightness x their facade colour", Range(0.5, 16)) = 8
        _PromenadeY ("Promenade level (a walkway level; on the walls the mesh marks, wall signs start above its mezzanine)", Float) = 3.6
        _TrimDetail ("Generated Trims (stone piers, beams, ledges): brightness x their colour", Range(0.5, 16)) = 3
        [NoScaleOffset] _TowerDetail ("Detail (r leaves, g smooth noise, b ragged edge, a gaps; 9.6 m)", 2D) = "gray" {}
        [Toggle(_TOWER_SIMPLE)] _TowerSimple ("Simple shading everywhere (as under the fog sea)", Float) = 0
        [Toggle(_TOWER_BARE)] _TowerBare ("Bare: no signs, tubes, wall packs or special faces (a measurement)", Float) = 0
        _Debug      ("Debug (0 off, 1 type, 2 cell hash, 3 normal, 4 seed, 5 body x10, 6 haze, 7 lights, 8 haze colour, 9 district, 10 shop kind, 11 flat windows r / mean-window LOD g, 12 the deal: front slice r + 8 g, unit b)", Range(0, 12)) = 0
    }

    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" }
        Cull Back

        // depth prepass: the mesh's own depth first, so the forward pass shades each pixel once - the big combined meshes
        // overdraw themselves 1.2-1.9x in draw order; measured 0.11 ms mean, 0.26 ms per eye where the chunks' towers overlap
        Pass
        {
            Name "ZPREPASS"
            ZWrite On ZTest LEqual ColorMask 0
            CGPROGRAM
            #pragma vertex vertZ
            #pragma fragment fragZ
            #pragma target 3.0
            #include "UnityCG.cginc"
            struct v2fz { float4 pos : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            v2fz vertZ(appdata_base v)
            {
                v2fz o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }
            fixed4 fragZ(v2fz i) : SV_Target { return 0; }
            ENDCG
        }

        Pass
        {
            Tags { "LightMode" = "ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "CityDepths.cginc"
            #pragma shader_feature_local _TOWER_SIMPLE
            #pragma shader_feature_local _TOWER_BARE

            fixed4 _Concrete, _Glass, _Roof, _Gold, _WindowWarm, _WindowCool, _WindowWhite, _HazeColor, _SkyLight, _SeaColor;
            float _WindowGain, _WindowW, _FloorH, _CornerMargin, _LitMin, _LitMax, _Flicker, _FlickerCells, _NeonGain, _NeonChance, _MediaChance, _MediaGain;
            float _SeaDeepen;
            float _HazeRange, _HazeNear, _LightReach, _Debug, _SkyHaze, _SkyBlur, _SeaLevel, _SeaDepth, _SkyDirect, _SkyRef, _EdgeLight;
            sampler2D _SignAtlas; float4 _SignCells;
            float _LedPitch, _LedGain, _LedSpeed;
            float4 _WarmShare;
            fixed4 _DeepHaze, _StreetGlow; float _DeepSky, _GroundY, _StreetGlowRange, _DeckAir;
            float _NeonLevel, _RoomMix, _SignGain, _ShopGain, _WallPackGain, _PodiumY, _FarWin, _ShutterTags, _SimpleDepth, _FarBreakTo, _FarGlowFrom, _FarVinesFrom, _CrownStyle, _CrownMirror;
            float4 _DeckLevels;
            uniform float _UdonLightningFlash;
            uniform float _UdonLightningAzimuth;
            UNITY_DECLARE_TEX2DARRAY(_RoomAtlas);
            UNITY_DECLARE_TEX2DARRAY(_WallAtlas);
            UNITY_DECLARE_TEX2DARRAY(_ShopRooms);
            UNITY_DECLARE_TEX2DARRAY(_ShopFronts);
            float _WallDetail, _TrimDetail, _PromenadeY;
            sampler2D _CellNoise, _TowerDetail;
            #ifdef _TOWER_BARE
                #define TOWER_FULL false
                #define TOWER_LIGHTS false
            #elif defined(_TOWER_SIMPLE)
                #define TOWER_FULL false
                #define TOWER_LIGHTS true
            #else
                #define TOWER_FULL true
                #define TOWER_LIGHTS true
            #endif

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 color  : COLOR;       // district / 8, neon level, retrofit, wall band (1 plain, 0.5 shop floor, 0.75 mezzanine, 0.25 corridor)
                float2 uv     : TEXCOORD0;   // x building seed, y building top (world y)
                float2 uv1    : TEXCOORD1;   // x facade type, y parameter
                float2 uv2    : TEXCOORD2;   // x metres along the wall from the viewer's left edge, y wall width
                float2 uv3    : TEXCOORD3;   // x tier top (world y), y green: vine curtains hang from the tier top
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos  : SV_POSITION;
                float3 wp   : TEXCOORD0;
                float3 wn   : TEXCOORD1;
                float4 data : TEXCOORD2;
                float3 wall : TEXCOORD3;                   // uv2, z = the wall's sky light over _SkyRef (skyRel, interpolated)
                float2 grow : TEXCOORD4;
                float4 dist : TEXCOORD5;
                nointerpolation float3 face : TEXCOORD6;   // per-face hash inputs: wall orientation, floor(grow.x), floor(grow.x * 4)
                // per building / wall, from vert: programme, neon level, lit share, warm share | lit and lit-floor factors, the
                // stairwell's two hashes | stairwell chance, LED band on and its floor, roof neon on | mezzanine neon rooms, neon
                // frame chance, lanterns on, room table row
                nointerpolation float4 bA : TEXCOORD7;
                nointerpolation float4 bB : TEXCOORD8;
                nointerpolation float4 bC : TEXCOORD9;
                nointerpolation float4 bD : TEXCOORD10;
                nointerpolation float4 bE : TEXCOORD11;    // noise offsets: xy per wall (the cells), zw per building (lit floors, panel tone)
                nointerpolation float3 bF : TEXCOORD12;    // the building's mean lit window (the distance LOD)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
            float hash31(float3 p) { return hash21(float2(hash21(p.xy), p.z)); }

            fixed4 _NeonA, _NeonB, _NeonC, _NeonD;
            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p); f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(hash21(i), hash21(i + float2(1, 0)), f.x), lerp(hash21(i + float2(0, 1)), hash21(i + float2(1, 1)), f.x), f.y);
            }
            float vnoise3(float3 p)
            {
                float3 i = floor(p), f = frac(p); f = f * f * (3.0 - 2.0 * f);
                float a = lerp(lerp(hash31(i), hash31(i + float3(1, 0, 0)), f.x), lerp(hash31(i + float3(0, 1, 0)), hash31(i + float3(1, 1, 0)), f.x), f.y);
                float b = lerp(lerp(hash31(i + float3(0, 0, 1)), hash31(i + float3(1, 0, 1)), f.x), lerp(hash31(i + float3(0, 1, 1)), hash31(i + float3(1, 1, 1)), f.x), f.y);
                return lerp(a, b, f.z);
            }

            #include "CityDistricts.cginc"
            #include "CityTowerAtlas.cginc"

            // leaf clumps: round leaves on a jittered 0.3 m grid, x = coverage-ish brightness 0..1.4
            float leafy(float2 p)
            {
                p += (float2(vnoise(p * 0.9), vnoise(p * 0.9 + 17.3)) - 0.5) * 0.45;      // warp: no visible grid
                float2 c = floor(p / 0.3); float2 f = frac(p / 0.3);
                float2 o = float2(hash21(c + 3.1), hash21(c + 7.7)) - 0.5;
                float d = length(f - 0.5 - o * 0.35);
                return (1.0 - smoothstep(0.22, 0.5, d)) * (0.55 + 0.85 * hash21(c + 17.0));
            }

            // the building's own neon colour (roof rims, type 8 parameter 4 accents, wall tubes): the material's four
            // colours on generic towers, the district's palette elsewhere
            // _CrownMirror, for the glass crowns and the glass domes (0: plain glass with a sky fresnel, no mirror).
            // What reads as a mirror at night is not a brighter pane but what moves
            // in it. 1: coated glass (16 % head-on to 90 % at grazing angles instead of 4-40 %, the tint fading as the
            // mirror takes over), a sharp sky, and every pane a little out of plane (h2 = two random numbers of the pane,
            // lod = 0 where panes are a pixel or less), so neighbours mirror different parts of the sky and the lattice
            // breaks the picture. 2: + the city in the glass - its glow along the horizon of the mirrored direction and
            // lit windows and neon as points in rows. 3: 2 with a cool coating (26 % head-on, teal).
            float3 neonHue(float bseed, float did);
            float3 glassMirror(float3 tint, float3 n, float3 viewDir, float2 h2, float lod, float2 dots, float3 hazeCol, float bseed, float did)
            {
                float3 uAx = float3(-n.z, 0.0, n.x) / max(length(n.xz), 1e-3);
                float3 vAx = cross(n, uAx);
                float2 tilt = (h2 - 0.5) * 0.10 * lod;
                float3 nP = normalize(n + uAx * tilt.x + vAx * tilt.y);
                float3 r = reflect(viewDir, nP);
                float f0 = _CrownMirror < 2.5 ? 0.16 : 0.26;
                float fr = f0 + (0.9 - f0) * pow(1.0 - saturate(-dot(viewDir, nP)), 4.0);
                float3 refl = DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, r, 0.0), unity_SpecCube0_HDR);
                if (_CrownMirror > 1.5)
                {
                    float el = r.y / max(length(r.xz), 1e-3);
                    float az = atan2(r.x, r.z + 1e-5);
                    refl += hazeCol * 0.55 * exp(-abs(el + 0.06) * 4.5);
                    float2 cg = float2(az * 64.0, el * 80.0) * dots.x;      // dots = (scale of the rows, fade): a curved roof sweeps the mirrored direction fast, its points are larger and fade before they glitter
                    float2 ci = floor(cg), cf = frac(cg) - 0.5;
                    float hc = hash21(ci + 17.3);
                    float3 lc = hc < 0.55 ? float3(1.0, 0.72, 0.4) : (hc < 0.8 ? float3(0.45, 0.85, 1.0) : neonHue(bseed + ci.x * 0.013, did));
                    float lit = step(0.66, hash21(ci * 1.7 + 3.1)) * smoothstep(0.42, 0.12, max(abs(cf.x), abs(cf.y) * 1.5));
                    refl += lc * lit * saturate(1.0 - abs(el + 0.1) * 1.8) * (0.5 + 1.2 * hc) * lod * dots.y;
                }
                refl *= _CrownMirror > 2.5 ? float3(0.62, 0.92, 1.0) : float3(1.0, 1.0, 1.0);
                return tint * (1.0 - fr) + refl * fr;
            }

            float3 neonHue(float bseed, float did)
            {
                float hue = hash21(float2(bseed, 9.9));
                float3 own = hue < 0.35 ? _NeonA.rgb : (hue < 0.6 ? _NeonB.rgb : (hue < 0.85 ? _NeonC.rgb : _NeonD.rgb));
                return did > 0.5 ? dNeon(did, floor(hue * 4.0)) : own;
            }

            float3 sampleCell(float cell, float2 luv, float mip)
            {
                float col = fmod(cell, _SignCells.x); float row = floor(cell / _SignCells.x);
                float2 uv = float2((col + luv.x) / _SignCells.x, 1.0 - (row + 1.0 - luv.y) / _SignCells.y);
                return tex2Dlod(_SignAtlas, float4(uv, 0.0, mip)).rgb;
            }

            // LED wall content: um metres along the wall (reading direction), vn 0..1 up the screen, H screen
            // height in metres, cellA = forced logo cell or -1 (hashed). Programme (loops): logo A, colour wash
            // bars, logo B, chevrons. Rendered as a dot matrix (_LedPitch) that resolves up close
            // and averages at distance, on 1.2 m panel tiles with brightness spread and seams,
            // plus a slow refresh sweep. (No ticker of hashed white blocks: the dot matrix makes random blocks read as
            // glyphs, like code.)
            float3 ledContent(float um, float vn, float H, float bseed, float cellA, float pxm)
            {
                float p = _LedPitch;
                float2 g = float2(um, vn * H) / p;
                float2 gi = floor(g); float2 gf = frac(g);
                float2 c = (gi + 0.5) * p;
                float t = _Time.y;
                float hA = hash21(float2(bseed, 21.3)), hB = hash21(float2(bseed, 22.7)), hc = hash21(float2(bseed, 16.4));
                float adN = _SignCells.x * _SignCells.y - 1.0;       // every commercial of the atlas but cell 0 (OT&T's own)
                float cA = cellA >= 0.0 ? cellA : 1.0 + floor(hA * adN);
                float cB = 1.0 + floor(hB * adN);
                if (abs(cB - cA) < 0.5) cB = fmod(cB, adN) + 1.0;
                float3 mA = hc < 0.25 ? float3(0.15, 0.85, 1.0) : (hc < 0.5 ? float3(1.0, 0.25, 0.7) : (hc < 0.75 ? float3(1.0, 0.6, 0.15) : float3(0.4, 1.0, 0.5)));
                float3 mB = hc < 0.25 ? float3(1.0, 0.3, 0.8) : (hc < 0.5 ? float3(0.2, 0.9, 1.0) : (hc < 0.75 ? float3(0.95, 0.95, 1.0) : float3(1.0, 0.85, 0.3)));
                float segL = 2.0 * H, segW = 0.6 * H;
                float L = 2.0 * (segL + segW);
                float sPos = fmod(c.x - t * _LedSpeed + bseed * 37.0, L); sPos += (sPos < 0.0) ? L : 0.0;
                float y01 = saturate(c.y / H);
                float mip = clamp(log2(max(pxm, 1e-4) / (2.0 * H / 1024.0)), 0.0, 8.0);
                float3 col;
                if (sPos < segL)
                    col = sampleCell(cA, float2(sPos / segL, y01), mip) + mA * 0.06;
                else if (sPos < segL + segW)
                {
                    float q = (sPos - segL) / segW;
                    float bar = step(0.5, frac(q * 4.0 + y01 * 1.5 - t * 0.4));
                    col = lerp(mA, mB, bar) * 0.7;
                }
                else if (sPos < 2.0 * segL + segW)
                    col = sampleCell(cB, float2((sPos - segL - segW) / segL, y01), mip) + mB * 0.06;
                else
                {
                    float q = (sPos - 2.0 * segL - segW) / segW;
                    float chev = step(frac(q * 3.0 - t * 0.5 + abs(y01 - 0.5)), 0.5);
                    col = lerp(mB, mA, chev) * 0.7;
                }
                float dots = 1.0 - smoothstep(0.30, 0.46, length(gf - 0.5));
                float visible = 1.0 - smoothstep(0.3, 1.2, pxm / p);
                float mask = lerp(0.6, dots, visible);
                float2 tile = floor(float2(um, vn * H) / 1.2);
                float tb = 0.9 + 0.2 * hash21(tile + bseed);
                // (no dead tiles: even 1.5 % of the 1.2 m tiles at 8 % read as dark squares on the screens, and
                // neighbouring rows of the hash can black out 1.2 x 2.4 m holes)
                float seam = saturate(step(0.985, frac(um / 1.2)) + step(0.985, frac(vn * H / 1.2))) * visible;
                float sweep = 1.0 + 0.3 * (1.0 - smoothstep(0.0, 0.05, abs(frac(t * 0.12 + bseed) - y01)));
                return col * mask * tb * (1.0 - 0.6 * seam) * sweep * _LedGain;
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.wn = UnityObjectToWorldNormal(v.normal);
                o.data = float4(v.uv, v.uv1);
                o.grow = v.uv3;
                o.dist = v.color;
                // per-face constants for the hashes, NOT interpolated: an interpolated normal flips a wall facing -z
                // between atan2 +pi and -pi (orientation 32 / 0) in its last bits, so the shop kinds, units, signs,
                // stairwells and conduits hashed from it would change from pixel to pixel (it looks like z-fighting);
                // floor() of an exact tier top in grow.x jitters the same way. Orientation 0 (just past -pi) is folded
                // into 32: the same direction, so exact axis-aligned north walls get 32 too.
                float2 fxz = length(o.wn.xz) < 1e-3 ? float2(0.0, 1.0) : o.wn.xz;
                float fid = floor(atan2(fxz.x, fxz.y) * 5.093 + 16.5);
                o.face = float3(fid < 0.5 ? 32.0 : fid, floor(v.uv3.x), floor(v.uv3.x * 4.0));
                // per-building and per-wall constants: hashed once per vertex on the exact vertex values instead of for every
                // pixel, and passed to the fragment flat
                float seed = floor(v.uv.x * 1024.0 + 0.5) / 1024.0;
                float bseed = seed * 97.13;
                float did = floor(v.color.r * 8.0); did = did > 5.5 ? 0.0 : did;
                float faceId = o.face.x, growTop = o.face.y;
                float prog = buildingProgram(did, hash21(float2(bseed, 11.7)));
                float dLit = prog < 0.5 ? 1.0 : (prog < 1.5 ? 1.2 : (prog < 2.5 ? 1.1 : (prog < 3.5 ? 1.35 : 0.7)));
                float dFloor = prog < 0.5 ? 0.86 : (prog < 1.5 ? 0.8 : (prog < 2.5 ? 0.97 : (prog < 3.5 ? 0.95 : 0.9)));
                dLit = lerp(1.0, dLit, _RoomMix); dFloor = lerp(0.86, dFloor, _RoomMix);
                float stairCh = did < 0.5 ? 0.12 : (did < 1.5 ? 0.25 : (did < 2.5 ? 0.2 : (did < 3.5 ? 0.35 : (did < 4.5 ? 0.3 : 0.5))));
                float streetTop = _PodiumY + 2.0 * _FloorH;
                float bandY0 = floor(lerp(streetTop + 26.0, v.uv.y - 30.0, hash21(float2(bseed, 13.1))) / _FloorH) * _FloorH;
                float bandH = 3.0 * _FloorH;
                float4 bOv = step(_DeckLevels - 0.7, bandY0 + bandH + 0.5) * step(bandY0 - 0.5, _DeckLevels + 2.0 * _FloorH + 0.3);
                o.bA = float4(prog, saturate(v.color.g) * _NeonLevel * step(0.5, did) * programNeon(prog),
                              lerp(_LitMin, _LitMax, hash21(float2(bseed, 3.3))), lerp(_WarmShare.x, _WarmShare.y, hash21(float2(bseed, 6.1))));
                o.bB = float4(dLit, dFloor, hash21(float2(faceId + growTop * 0.37, bseed + 71.0)), hash21(float2(faceId, bseed + 72.0)));
                o.bC = float4(stairCh * _RoomMix, step(1.0 - _MediaChance, hash21(float2(bseed, 12.3))) * (1.0 - saturate(bOv.x + bOv.y + bOv.z + bOv.w)),
                              bandY0, step(1.0 - _NeonChance, hash21(float2(bseed, 8.8))));
                o.bD = float4(did < 0.5 ? 0.15 : (did < 1.5 ? 0.2 : (did < 2.5 ? 0.6 : (did < 3.5 ? 0.45 : (did < 4.5 ? 0.1 : 0.25)))),
                              did < 1.5 ? 0.0 : (did < 2.5 ? 0.22 : (did < 3.5 ? 0.12 : (did < 4.5 ? 0.0 : 0.04))),
                              step(1.5, did) * step(did, 3.5) * step(hash21(float2(bseed, 70.0)), did > 2.5 ? 0.75 : 0.45), kindRow(prog, did));
                // the atlas: where this wall and this building start in the cell noise, and the building's mean lit window
                float cseedV = bseed + faceId * 0.173;
                o.bE = float4(floor(hash21(float2(cseedV, 3.71)) * 256.0), floor(hash21(float2(cseedV, 5.93)) * 256.0),
                              floor(hash21(float2(bseed, 4.17)) * 256.0), floor(hash21(float2(bseed, 7.31)) * 256.0));
                float3 coolMeanV = lerp(lerp(_WindowCool.rgb, _WindowWhite.rgb, 0.12), _WindowWarm.rgb, o.bA.w * 0.8);
                o.bF = lerp(coolMeanV * 0.77, kindMean(o.bD.w, coolMeanV), _RoomMix) / 0.77 * 0.72;
                // each wall takes the sky's light from its own direction (see frag); interpolated, so round walls stay smooth
                float3 skyN = DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, normalize(o.wn), 6.0), unity_SpecCube0_HDR);
                o.wall = float3(v.uv2, dot(skyN, float3(0.3, 0.59, 0.11)) / max(_SkyRef, 1e-3));    // _SkyRef = mean sky luminance around the horizon
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 n = normalize(i.wn);
                // interpolated per-vertex constants jitter in their last bits (hash hairlines): quantise
                float seed = floor(i.data.x * 1024.0 + 0.5) / 1024.0;
                float top = i.data.y;
                float ftype = floor(i.data.z + 0.5);
                float fparam = floor(i.data.w + 0.5);
                float bseed = seed * 97.13;
                float v = i.wp.y;
                float wallL = floor(i.wall.y * 64.0 + 0.5) / 64.0;          // wall width, quantised like the seed
                // 32 wall orientations, from the vertex stage (not interpolated, see vert); horizontal faces (n.xz = 0) take
                // 16: atan2 of a zero vector returns NaN, every hash below would inherit it and the roofs would render black
                float faceId = i.face.x;
                float growTop = i.face.y;                                    // floor(grow.x) per face
                float cseed = bseed + faceId * 0.173;                        // per-wall seed for the cell hashes
                // the district (vertex colour; a mesh without colours reads white = generic) and this building's share of
                // wall neon and retrofit clutter
                float did = floor(i.dist.r * 8.0); did = did > 5.5 ? 0.0 : did;
                // the building's programme: offices, homes, entertainment (the district's neon mix) or industry - most towers
                // are plain offices and homes, only some carry the neon
                float prog = i.bA.x;
                float nLvl = i.bA.y;
                float retro = saturate(i.dist.b) * step(0.5, did);
                // wall bands from the walkway decks (the city generator): the shop floor over a deck, the mezzanine above it, the
                // glass of a covered skybridge
                float bandA = i.dist.a;
                float fShop = step(abs(bandA - 0.5), 0.1), fMezz = step(abs(bandA - 0.75), 0.1), fCorr = step(abs(bandA - 0.25), 0.1);
                // a wall of a tower that carries the promenade (the walkway level at _PromenadeY: the city generator marks
                // the tower's walls in this channel - plain 0.9, shop floor 0.44, mezzanine 0.69): the flat wall signs start
                // above that level's mezzanine there, so they do not hang across the promenade's shop fronts and their
                // signs. Elsewhere they start right above the STREET deck's mezzanine
                float fProm = saturate(step(abs(bandA - 0.9), 0.03) + step(abs(bandA - 0.44), 0.03) + step(abs(bandA - 0.69), 0.03));
                float signLow = max(_PodiumY + 2.0 * _FloorH, fProm * (_PromenadeY + 2.0 * _FloorH));
                float t = _Time.y;

                // ---- haze / sea (needed early for the accent early-out)
                float3 toFrag = i.wp - _WorldSpaceCameraPos;
                float dist = length(toFrag);
                float3 viewDir = toFrag / max(dist, 1e-3);
                float3 skyBehind = DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, viewDir, _SkyBlur), unity_SpecCube0_HDR);
                float3 hazeCol = lerp(_HazeColor.rgb, skyBehind, _SkyHaze);
                // aerial haze: a linear near term (megapolis air thickens right away) plus the far gaussian
                float hz = 1.0 - exp(-dist / _HazeNear - pow(dist / _HazeRange, 2.0) * 3.0);
                float hzLight = 1.0 - exp(-dist / (_HazeNear * _LightReach) - pow(dist / (_HazeRange * _LightReach), 2.0) * 3.0);
                float depth = saturate((_SeaLevel - v) / _SeaDepth);
                float sea = 1.0 - exp(-depth * depth * 4.0);
                float seaLight = 1.0 - exp(-pow(depth * 0.7, 2.0) * 4.0);
                // through a break in the fog sea the lower city is seen as it is: no sea colour, the air under the deck
                float brk = 0.0;
                // far-city option: beyond _FarBreakTo the sea counts as closed - no lookup, and the lower city there
                // keeps the simple shading (the breaks barely show at that distance through the haze)
                float brkFar = _FarBreakTo > 0.0 ? 1.0 - smoothstep(_FarBreakTo * 0.8, _FarBreakTo, dist) : 1.0;
                [branch] if (_Break.y < 1.5 && v < _SeaLevel && brkFar > 0.0) brk = fogBreakOnRay(i.wp, _SeaLevel) * brkFar;
                sea *= 1.0 - brk; seaLight *= 1.0 - brk;
                float under = saturate((_SeaLevel - 12.0 - v) / 40.0);          // 0 above / inside the deck, 1 below it
                hazeCol = lerp(hazeCol, _DeepHaze.rgb, under);
                // the deck air (as City Depths): the part of the view ray under the deck thickens the haze, so the
                // walls seen down through a break sink into the dark with depth instead of staying lit to the floor
                float camY = _WorldSpaceCameraPos.y;
                float underLen = camY > _SeaLevel ? dist * saturate((_SeaLevel - v) / max(camY - v, 1e-3)) : dist;
                float deckT = _DeckAir > 0.0 ? exp(-underLen / _DeckAir) : 1.0;
                hz = 1.0 - (1.0 - hz) * deckT; hzLight = 1.0 - (1.0 - hzLight) * deckT;
                // under closed fog a face deeper than the sea's own layer is the dark deck air, not the pale sea colour:
                // the sheet is thin in places, and a pale face behind it would read as a flat slab at the bounds of the world
                float3 seaCol = lerp(_SeaColor.rgb, _DeepHaze.rgb, under * _SeaDeepen);
                float pxMetres = 2.0 * dist / (unity_CameraProjection._m11 * _ScreenParams.y);   // metres per screen pixel here
                // simple shading under the closed fog sea (the full shading reaches _SimpleDepth metres down): flat windows,
                // no rooms, facade micro detail, AC units,
                // conduits, vine curtains, leaves, roof puddles or shops - every light source stays (windows, signs, neon, LED
                // bands, wall packs); seen through a break in the sea the lower city keeps the full shading
                bool fullP = TOWER_FULL && (_SimpleDepth <= 0.0 || v >= _SeaLevel - _SimpleDepth || brk > 0.0);

                if (_Debug > 8.5 && _Debug < 9.5)                              // district: grey generic, blue downtown, pink red-light,
                {                                                              // gold market, orange industrial, green residential
                    float3 dc = did < 0.5 ? float3(0.3, 0.3, 0.3) : (did < 1.5 ? float3(0.2, 0.6, 1.0) : (did < 2.5 ? float3(1.0, 0.2, 0.55) :
                                (did < 3.5 ? float3(1.0, 0.8, 0.1) : (did < 4.5 ? float3(1.0, 0.45, 0.05) : float3(0.3, 1.0, 0.45)))));
                    return fixed4(dc * (0.35 + 0.65 * saturate(i.dist.g)), 1.0);
                }

                // ---- type 8: emissive accent (rings, bands)
                if (abs(ftype - 8.0) < 0.5)
                {
                    float3 ac = fparam < 0.5 ? _Gold.rgb : (fparam < 1.5 ? float3(0.2, 0.9, 1.0) : (fparam < 2.5 ? float3(0.35, 1.0, 0.5) :
                                (fparam < 3.5 ? float3(1.0, 0.25, 0.75) : (fparam < 4.5 ? neonHue(bseed, did) : float3(1.0, 0.96, 0.88)))));
                    float breathe = 0.85 + 0.15 * sin(t * 0.5 + v * 0.03);
                    float3 light = ac * _NeonGain * breathe;
                    return fixed4(hazeCol * hz * 0.3 + light * (1.0 - hzLight) * (1.0 - seaLight), 1.0);
                }

                // ---- type 12: a blade sign's face (the city generator's blade box): a lightbox or a neon panel on
                // brackets perpendicular to the wall, the text from NeonGlyphs.png R; uv2 = (metres across from the viewer's
                // left, sign width), uv3 = (sign bottom y, height), param = atlas cell + 100 x style
                if (TOWER_LIGHTS && abs(ftype - 12.0) < 0.5)
                {
                    float cellB = fmod(fparam, 100.0), styleB = floor(fparam / 100.0 + 0.01);
                    float Wb = max(wallL, 0.1), Hb = max(i.grow.y, 0.1);
                    float2 suv = float2(i.wall.x / Wb, (v - i.grow.x) / Hb);
                    float sid = hash21(float2(bseed + cellB * 0.37, i.face.z));
                    float3 ncol = dNeon(did, floor(sid * 4.0));
                    float3 sBody;
                    float3 sE = vsign(cellB, suv, Wb, Hb, styleB, ncol, pxMetres, sBody) * signLevel(sid, t) * _SignGain;
                    float3 skyN12 = DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, n, 6.0), unity_SpecCube0_HDR);
                    sBody += skyN12 * 0.02;
                    if (_Debug > 0.5 && _Debug < 1.5) return fixed4(frac(ftype / 8.0), fparam / 300.0, 0.0, 1.0);
                    if (_Debug > 4.5 && _Debug < 5.5) return fixed4(sBody * 10.0, 1.0);
                    if (_Debug > 6.5 && _Debug < 7.5) return fixed4(sE, 1.0);
                    float3 body12 = lerp(lerp(sBody, hazeCol, hz), seaCol, sea);
                    return fixed4(body12 + sE * (1.0 - hzLight) * (1.0 - seaLight), 1.0);
                }

                // ---- type 13: the underside of a walkway deck or a skybridge: dark concrete, recessed downlights on a 2.4 m world
                // grid with a soft glow round each (warm in the neon districts and homes, cool white elsewhere)
                if (TOWER_LIGHTS && abs(ftype - 13.0) < 0.5)
                {
                    float2 gq = (frac(i.wp.xz / 2.4) - 0.5) * 2.4;
                    float dl = length(gq);
                    float lamp13 = (1.0 - smoothstep(0.05, 0.08 + pxMetres * 0.5, dl)) * saturate(0.08 / max(pxMetres, 0.08));
                    float3 lc13 = (did > 1.5 && did < 3.5) || prog > 1.5 && prog < 2.5 ? float3(1.0, 0.78, 0.55) : float3(0.85, 0.93, 1.0);
                    float3 skyN13 = DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, n, 6.0), unity_SpecCube0_HDR);
                    float3 body13 = _Concrete.rgb * 0.45 + skyN13 * 0.01;
                    float3 e13 = lc13 * (lamp13 * 2.2 + exp(-dl / 0.45) * 0.12);
                    if (_Debug > 6.5 && _Debug < 7.5) return fixed4(e13, 1.0);
                    body13 = lerp(lerp(body13, hazeCol, hz), seaCol, sea);
                    return fixed4(body13 + e13 * (1.0 - hzLight) * (1.0 - seaLight), 1.0);
                }

                // ---- type 11: foliage (roof gardens, hedges, tree canopies): dark wet leaf clumps, a sky sheen
                if (TOWER_LIGHTS && abs(ftype - 11.0) < 0.5)
                {
                    float3 p = i.wp;
                    float2 p2 = p.xz + p.y * float2(0.37, 0.61);
                    float ln = tex2Dlod(_TowerDetail, float4(p2 * 1.1 / 32.0, 0.0, 0.0)).g * 0.6 + tex2Dlod(_TowerDetail, float4(p2 * 3.7 / 32.0 + 0.37, 0.0, 0.0)).g * 0.4;
                    float3 leaf = lerp(float3(0.006, 0.016, 0.009), float3(0.024, 0.055, 0.028), ln);
                    float3 skyL = DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, n, 6.0), unity_SpecCube0_HDR);
                    float3 col = leaf * (0.55 + 0.7 * saturate(n.y * 0.5 + 0.5)) + leaf * skyL * 1.5;
                    float fr11 = 0.03 + 0.25 * pow(1.0 - saturate(-dot(viewDir, n)), 4.0);
                    col += DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, reflect(viewDir, n), 3.0), unity_SpecCube0_HDR) * fr11 * 0.3;
                    // (no warm lamps in the leaves: no light dots on the greens)
                    float3 body11 = lerp(lerp(col, hazeCol, hz), seaCol, sea);
                    return fixed4(body11, 1.0);
                }

                // ---- type 6 parameter 2 / 3: domes (glass dome on the arena and the arcology, glass dome crowns on tube
                // towers). The generator writes the dome's own frame: uv2 = centre xz, uv3 = (base y, radius), uv0.y = apex.
                // Ribs run along meridians and parallels of that frame (widths in metres, energy kept when they go
                // sub-pixel); half the meridians stop at the half-way ring and again at the three-quarter ring so they
                // never crowd at the apex, a small cap panel closes the top. (The per-wall window grid would draw a
                // tank-tile lattice on every facet, and the flat-roof code would puddle the top.)
                if (TOWER_LIGHTS && abs(ftype - 6.0) < 0.5 && fparam > 1.5)
                {
                    float crownD = step(2.5, fparam);
                    float2 dc = i.wp.xz - i.wall;
                    float y0 = i.grow.x, rad = max(i.grow.y, 0.5), ry = max(top - y0, 0.5);
                    // the normal of the ellipsoid itself instead of the facet's, so a dome of few facets shades and mirrors
                    // as one smooth curve
                    n = normalize(float3(dc.x / (rad * rad), max(v - y0, 0.0) / (ry * ry), dc.y / (rad * rad)) + float3(0.0, 1e-5, 0.0));
                    float lon = atan2(dc.y, dc.x);                                          // -pi..pi around the axis
                    float sl = saturate((v - y0) / ry);
                    float lat = asin(sl); float cl = max(cos(lat), 1e-3);
                    float pw = lerp(2.6, 5.5, saturate((rad - 8.0) / 70.0));               // panel pitch: crowns 2.6 m, arena 5.5 m
                    float nM = 8.0 * max(1.0, floor(6.2832 * rad / (8.0 * pw) + 0.5));   // meridians at the base (a multiple of 8)
                    float nR = max(3.0, floor(1.5708 * 0.5 * (rad + ry) / pw + 0.5));    // rings base..apex
                    float dLat = 1.5708 / nR;
                    float ring = lat / dLat;                                                // continuous ring index
                    float b1 = floor(nR * 0.5), b2 = floor(nR * 0.75), b3 = nR - 1.0;     // rings where meridians thin out / the cap
                    float div = ring < b1 ? 1.0 : (ring < b2 ? 2.0 : (ring < b3 ? 4.0 : 8.0));
                    float cap = step(b3, ring);
                    float mCount = nM / div;
                    float mer = lon / 6.2832 * mCount;                                      // continuous meridian index
                    float mIdx = floor(mer + 0.5), rIdx = floor(ring + 0.5);
                    float mSp = 6.2832 * rad * cl / mCount;                                 // metres between meridians here
                    float rSp = sqrt(rad * rad * sl * sl + ry * ry * cl * cl) * dLat;       // metres between rings here
                    float dM = min(frac(mer), 1.0 - frac(mer)) * mSp;
                    float dR = min(frac(ring), 1.0 - frac(ring)) * rSp;
                    float majorM = step(fmod(mIdx * div + 4000.5, 8.0), 1.0);              // every 8th base meridian runs to the cap
                    float majorR = max(step(fmod(rIdx + 4000.5, 4.0), 1.0), max(step(abs(rIdx - b1), 0.5), max(step(abs(rIdx - b2), 0.5), step(abs(rIdx - b3), 0.5))));
                    float px6 = pxMetres;
                    float wMin = clamp(0.03 * pw, 0.08, 0.16);
                    float wM = wMin * lerp(1.0, 2.2, majorM), wR = wMin * lerp(1.0, 2.2, majorR);
                    float lwM = max(wM, px6 * 0.8), lwR = max(wR, px6 * 0.8);
                    float ribM = (1.0 - smoothstep(0.5 * lwM, lwM, dM)) * saturate(wM / lwM) * (1.0 - cap);
                    float ribR = (1.0 - smoothstep(0.5 * lwR, lwR, dR)) * saturate(wR / lwR);
                    float ribs = max(ribM, ribR);
                    float major = max(ribM * majorM, ribR * majorR);
                    // dark tinted glass panels with a per-panel tone, the sky in them at grazing angles, light metal ribs
                    float tone6 = 0.88 + 0.24 * hash21(float2(mIdx * div * (1.0 - cap), rIdx) + bseed);
                    // a sharp sky sample (mip 1.3) and a strong reflectance (0.045 + 0.31 x the fresnel term), about 40 % more
                    // than the walls' glass (0.03 + 0.22 x the fresnel term, mip 2)
                    float3 skyR6 = DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, reflect(viewDir, n), 1.3), unity_SpecCube0_HDR);
                    float fr6 = 0.045 + 0.31 * pow(1.0 - saturate(-dot(viewDir, n)), 3.0);
                    float3 glass6 = _Glass.rgb * 1.2 * tone6 + skyR6 * fr6 * 0.9;
                    glass6 = lerp(glass6, _Concrete.rgb * 1.1 + skyR6 * fr6 * 0.3, ribs);
                    float fill6 = 0.6 + 0.6 * saturate(n.y * 0.5 + 0.5) + 0.35 * saturate((v - top + 60.0) / 60.0);   // sky fill
                    float3 skyN6 = DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, n, 6.0), unity_SpecCube0_HDR);
                    fill6 *= lerp(1.0, clamp(dot(skyN6, float3(0.3, 0.59, 0.11)) / max(_SkyRef, 1e-3), 0.4, 2.0), _SkyDirect);
                    glass6 *= fill6;
                    if (_CrownMirror > 0.5)                                                 // the mirror takes no sky fill: it is the sky
                    {
                        float3 m6 = glassMirror(_Glass.rgb * 1.2 * tone6 * fill6, n, viewDir, float2(tone6 * 4.1667 - 3.6667, hash21(float2(rIdx, mIdx * div * (1.0 - cap)) + bseed + 5.3)),
                                                saturate(1.6 - 1.6 * px6 / pw), float2(0.4, saturate((rad * 0.0195 / max(px6, 1e-3) - 1.5) / 2.0)), hazeCol, bseed, did);
                        glass6 = lerp(m6, glass6, ribs);
                    }
                    glass6 *= lerp(1.0, _DeepSky, under);
                    float2 bdir6 = float2(sin(_UdonLightningAzimuth), cos(_UdonLightningAzimuth));
                    glass6 += float3(0.8, 0.86, 1.0) * saturate(_UdonLightningFlash) * saturate(dot(normalize(n.xz + 1e-4), bdir6) * 0.5 + 0.5) * 0.35;
                    // lights: the arena / greenhouse glows from inside (stronger low, in soft patches), crowns glow toward the
                    // apex; the rib lattice is lit in the building's own tint
                    float3 glowCol = lerp(lerp(float3(0.5, 0.78, 0.8), neonHue(bseed, did), 0.3), lerp(float3(1.0, 0.92, 0.8), neonHue(bseed, did), 0.45), crownD);
                    float patch = 0.75 + 0.5 * vnoise(float2(lon * rad, lat * ry) / 14.0 + bseed);
                    float innerA = (0.04 + 0.10 * (1.0 - sl)) * patch * tone6;
                    float innerC = 0.012 + 0.045 * sl * sl;                                   // crowns glow toward their apex
                    float3 lights6 = glowCol * (lerp(innerA, innerC, crownD) + lerp(0.22, 0.26, crownD) * ribs + 0.18 * major);
                    if (_Debug > 0.5 && _Debug < 1.5) return fixed4(frac(ftype / 8.0), fparam / 4.0, 0.0, 1.0);
                    if (_Debug > 2.5 && _Debug < 3.5) return fixed4(n * 0.5 + 0.5, 1.0);
                    if (_Debug > 4.5 && _Debug < 5.5) return fixed4(glass6 * 10.0, 1.0);
                    if (_Debug > 6.5 && _Debug < 7.5) return fixed4(lights6, 1.0);
                    float3 body6 = lerp(lerp(glass6, hazeCol, hz), seaCol, sea);
                    return fixed4(body6 + lights6 * (1.0 - hzLight) * (1.0 - seaLight), 1.0);
                }

                // ---- type 6 parameter 1: glass crowns (the glass pyramids and slanted glass wedges on glass and deco towers).
                // They do not take the wall path, whose grid runs in metres along the wall by 3.6 m of HEIGHT (stretched panels
                // on a slope), whose sky fill and wall-direction light multiply the sky mirror again (x 2-3 on a face that
                // looks up: a pale matte slab from above), and whose roof-neon rim smears 1.2 m of height down the slope.
                // They have their own frame like the domes:
                // square panels on the slope (bays from the face's centre line, rows down the slope from the ridge / apex in
                // uv0.y), dark tinted glass with a tone per panel that mirrors the sky by a glass fresnel alone, slim ribs with
                // every fourth a main rib, one line of neon on the ridge. _CrownStyle: 1 night glass (ribs lit in the
                // building's tint), 2 lit atrium (dark ribs, rooms under the glass light clusters of panels), 3 dark frame
                // (steel ribs, only the ridge line is lit).
                if (TOWER_LIGHTS && abs(ftype - 6.0) < 0.5 && fparam > 0.5)
                {
                    float sinT = max(length(n.xz), 0.2);                                   // the face's slope: 1 on a wall
                    float pw = 2.6;                                                        // panel size (m), as the dome crowns
                    float nB = max(2.0, 2.0 * floor(wallL / (2.0 * pw) + 0.5));            // even: a rib on the centre line and both edges
                    float bw = wallL > 0.01 ? wallL / nB : pw;
                    float uc = (i.wall.x - 0.5 * wallL) / bw;                              // bays from the centre line
                    float sr = (top - v) / (sinT * pw);                                    // rows down the slope from the ridge
                    float kU = floor(uc + 0.5), kR = floor(sr + 0.5);
                    float dU = abs(uc - kU) * bw, dR = abs(sr - kR) * pw;
                    float majU = max(step(fmod(abs(kU) + 0.5, 4.0), 1.0), step(nB * 0.5 - 0.5, abs(kU)));
                    float majR = step(fmod(kR + 0.5, 4.0), 1.0);
                    // rib widths in metres; under a pixel a rib widens and keeps its energy. The pixel's footprint along each
                    // axis of the face from the view angle (no screen derivatives: they would run for every tower pixel), at
                    // half weight for the foreshortening as the wall grid has it
                    float cosC = saturate(-dot(viewDir, n));
                    float3 uAxC = float3(-n.z, 0.0, n.x) / max(length(n.xz), 1e-3);
                    float2 fsC = float2(dot(viewDir, uAxC), dot(viewDir, cross(n, uAxC))) / max(cosC, 0.05);
                    float pxU = pxMetres * max(1.0, 0.5 * sqrt(1.0 + fsC.x * fsC.x)), pxR = pxMetres * max(1.0, 0.5 * sqrt(1.0 + fsC.y * fsC.y));
                    float wU = 0.07 * lerp(1.0, 2.2, majU), wR = 0.07 * lerp(1.0, 2.2, majR);
                    float lwU = max(wU, pxU * 0.8), lwR = max(wR, pxR * 0.8);
                    float ribU = (1.0 - smoothstep(0.5 * lwU, lwU, dU)) * saturate(wU / lwU) * step(0.01, wallL);
                    float ribR = (1.0 - smoothstep(0.5 * lwR, lwR, dR)) * saturate(wR / lwR);
                    float ribs = max(ribU, ribR), majorC = max(ribU * majU, ribR * majR);
                    float2 pc = float2(floor(uc), floor(sr));
                    float hp = hash21(pc + float2(bseed, faceId * 7.31));
                    float toneC = 0.86 + 0.28 * hp;
                    // the glass: a dark tint under the sky's light (the wall-direction term capped: uncapped, a face that
                    // looks up takes twice the light) plus the mirrored sky, 4 % head-on rising to 40 % at grazing angles
                    float3 skyRc = DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, reflect(viewDir, n), 1.3), unity_SpecCube0_HDR);
                    float frC = 0.04 + 0.36 * pow(1.0 - cosC, 4.0);
                    float lightC = (0.6 + 0.6 * saturate(n.y * 0.5 + 0.5)) * lerp(1.0, clamp(i.wall.z, 0.4, 1.3), _SkyDirect);
                    float3 glassC = _Glass.rgb * 1.2 * toneC * lightC + skyRc * frC;
                    if (_CrownMirror > 0.5)
                        glassC = glassMirror(_Glass.rgb * 1.2 * toneC * lightC, n, viewDir, float2(hp, hash21(pc.yx + float2(faceId * 3.17, bseed))),
                                             saturate(1.6 - 1.6 * max(pxU, pxR) / pw), float2(1.0, 1.0), hazeCol, bseed, did);
                    float steel = step(2.5, _CrownStyle);                                  // the dark frame's ribs are bare wet steel
                    glassC = lerp(glassC, _Concrete.rgb * lerp(1.1, 2.6, steel) * lightC + skyRc * lerp(frC * 0.3, 0.05 + frC * 0.6, steel), ribs);
                    glassC *= lerp(1.0, _DeepSky, under);
                    float2 bdirC = float2(sin(_UdonLightningAzimuth), cos(_UdonLightningAzimuth));
                    glassC += float3(0.8, 0.86, 1.0) * saturate(_UdonLightningFlash) * saturate(dot(normalize(n.xz + 1e-4), bdirC) * 0.5 + 0.5) * 0.35;
                    // lights
                    float3 hueC = neonHue(bseed, did);
                    float3 lightsC = float3(0.0, 0.0, 0.0);
                    float ridgeOn = i.bC.w;                                                 // buildings with roof neon
                    if (_CrownStyle < 1.5)
                        lightsC = lerp(float3(1.0, 0.92, 0.8), hueC, 0.45) * (0.2 * ribs + 0.3 * majorC);
                    else if (_CrownStyle < 2.5)
                    {
                        // rooms under the glass: soft pools of light a few panels wide (warm, some cool), each pane at its
                        // own level, the ribs dark in front of them
                        float2 pq = float2(uc, sr);
                        float pool = smoothstep(0.42, 0.78, vnoise(pq * 0.38 + bseed * 3.7 + faceId));
                        float3 roomC = lerp(float3(1.0, 0.56, 0.24), float3(0.4, 0.78, 1.0), smoothstep(0.56, 0.68, vnoise(pq * 0.21 + bseed * 9.1 + faceId * 2.0)));
                        float2 q = float2(frac(uc), frac(sr));
                        float inP = smoothstep(0.0, 0.12, min(min(q.x, 1.0 - q.x) * bw, min(q.y, 1.0 - q.y) * pw));
                        float lodP = smoothstep(0.25, 0.9, max(pxU, pxR) / pw);            // panes under a few pixels show their mean
                        lightsC = roomC * pool * lerp(step(0.22, hp) * (0.45 + 0.9 * hp) * inP, 0.66, lodP) * 0.26 * (1.0 - ribs);
                    }
                    else ridgeOn = 1.0;
                    float lwT = max(0.14, pxR * 0.8);
                    float ridge = (1.0 - smoothstep(0.5 * lwT, lwT, (top - v) / sinT)) * saturate(0.14 / lwT);
                    lightsC += hueC * _NeonGain * 0.6 * ridge * ridgeOn;
                    if (_Debug > 0.5 && _Debug < 1.5) return fixed4(frac(ftype / 8.0), fparam / 4.0, 0.0, 1.0);
                    if (_Debug > 2.5 && _Debug < 3.5) return fixed4(n * 0.5 + 0.5, 1.0);
                    if (_Debug > 4.5 && _Debug < 5.5) return fixed4(glassC * 10.0, 1.0);
                    if (_Debug > 6.5 && _Debug < 7.5) return fixed4(lightsC, 1.0);
                    float3 bodyC = lerp(lerp(glassC, hazeCol, hz), seaCol, sea);
                    return fixed4(bodyC + lightsC * (1.0 - hzLight) * (1.0 - seaLight), 1.0);
                }

                // ---- facade type parameters
                float pitch = _WindowW; float2 winMin = float2(0.16, 0.22), winMax = float2(0.84, 0.78);
                float3 base = _Concrete.rgb; float glassy = 0.0, spandrel = 0.0, seams = 0.0, piers = 1.0, streaky = 1.0, litMul = 1.0, noWin = 0.0, chrome = 0.0;
                float3 tint = float3(1, 1, 1);
                if (abs(ftype - 1.0) < 0.5)      { pitch = 1.5; winMin = float2(0.06, 0.12); winMax = float2(0.94, 0.86); base = _Glass.rgb; glassy = 1.0; spandrel = 1.0; piers = 0.0; streaky = 0.0; }
                else if (abs(ftype - 2.0) < 0.5) { pitch = 2.0; winMin = float2(0.03, 0.32); winMax = float2(0.97, 0.80); base = lerp(_Concrete.rgb, _Glass.rgb, 0.5); glassy = 0.5; piers = 0.0; streaky = 0.4; }
                else if (abs(ftype - 3.0) < 0.5) { pitch = 2.4; winMin = float2(0.30, 0.32); winMax = float2(0.70, 0.70); base = _Concrete.rgb * 1.35; seams = 1.0; piers = 0.0; streaky = 0.5; }
                else if (abs(ftype - 4.0) < 0.5) { pitch = 1.5; winMin = float2(0.06, 0.12); winMax = float2(0.94, 0.86); base = _Gold.rgb * 0.07; glassy = 1.0; spandrel = 1.0; piers = 0.0; streaky = 0.0; litMul = 1.6; tint = lerp(_Gold.rgb, float3(1, 1, 1), 0.35); }
                else if (abs(ftype - 5.0) < 0.5) { base = _Concrete.rgb * 0.9; tint = float3(0.75, 1.0, 0.8); litMul = 1.2; }
                else if (abs(ftype - 6.0) < 0.5) { pitch = 4.0; base = _Glass.rgb * 1.3; seams = 1.0; piers = 0.0; streaky = 0.0; noWin = 1.0; glassy = 1.0; }
                else if (abs(ftype - 7.0) < 0.5) { pitch = 2.0; base = _Concrete.rgb * 1.6; piers = 0.0; streaky = 0.0; litMul = 0.3; }
                else if (abs(ftype - 10.0) < 0.5)                                        // trim: 0 dark metal, 1 louvres, 2 stone, 3 chrome
                {
                    float stone = abs(fparam - 2.0) < 0.5 ? 1.0 : 0.0;
                    chrome = abs(fparam - 3.0) < 0.5 ? 1.0 : 0.0;
                    base = _Concrete.rgb * lerp(lerp(1.3, 2.4, stone), 0.8, chrome); noWin = 1.0; piers = 0.0; streaky = 0.6 * stone;
                }
                float clean = step(0.5, fparam) * step(ftype, 3.5);                     // param 1 on 0-3: no random band, no podium

                // ---- facade grid per wall (uv2): u metres from the viewer's left edge, v up; whole bays centred on the
                // wall with at least _CornerMargin of solid wall at both edges (faces without wall coords get no bays)
                float u = i.wall.x;
                float nBays = max(floor((wallL - 2.0 * _CornerMargin) / pitch + 1e-3), 0.0);
                float ub = u - 0.5 * (wallL - nBays * pitch);
                float inBays = step(0.0, ub) * step(ub, nBays * pitch);
                float2 cell = float2(floor(ub / pitch), floor(v / _FloorH));
                float2 f = float2(frac(ub / pitch), frac(v / _FloorH));
                // detail LOD from the pixel footprint at this distance (angle independent): screen derivatives
                // blow up at grazing angles and alone would blend whole facades to a flat grey mean when seen edge-on
                float cellPx = pxMetres / min(pitch, _FloorH);             // cells per pixel
                float cellPxAA = max(fwidth(u / pitch), fwidth(v / _FloorH));   // screen footprint (large at grazing angles)
                float lod = smoothstep(0.12, 0.5, max(cellPx, cellPxAA * 0.5));  // foreshortened cells also blend to the mean

                // ---- overgrowth (uv3): vine curtains hang from the tier top in 0.55 m columns of random length, ragged
                // tips, climbing patches lower down; at distance the coverage averages out
                float gOver = 0.0; float3 leafCol = float3(0, 0, 0);
                if (i.grow.y > 0.01 && n.y < 0.5)
                {
                    float green = i.grow.y; float dy = i.grow.x - v;
                    float gFar = saturate(green * (0.22 + 0.45 * saturate(1.0 - dy / (10.0 * green + 0.01))));
                    float gNear = gFar;
                    // curtains, climbing patches and leaves from the detail texture (r leaf clumps, g smooth noise, b ragged edge, a gaps)
                    float2 lp = float2(u, v);
                    float4 fo = tex2Dgrad(_TowerDetail, lp / 9.6, ddx(lp) / 9.6, ddy(lp) / 9.6);
                    if (fullP)
                    {
                        // curtains: wavy 0.5 m columns of random length hanging from the tier top, ragged leafy tips
                        float uw = u + (tex2Dlod(_TowerDetail, float4(float2(u * 0.7, v * 0.45) / 32.0, 0.0, 0.0)).g - 0.5) * 0.5;
                        float colI = floor(uw / 0.5);
                        float2 cr = tex2Dlod(_CellNoise, float4((float2(colI, 41.0) + i.bE.zw + 0.5) / 256.0, 0.0, 0.0)).rg;
                        float hc = cr.x;
                        float len = (1.0 + 18.0 * hc * hc) * green * (0.35 + 0.65 * cr.y);
                        float edgeN = fo.b;
                        float colEdge = abs(frac(uw / 0.5) - 0.5) * 2.0;
                        float curtain = step(0.0, dy) * step(dy, len + edgeN * 1.4) * step(0.25, hc) * step(colEdge, 0.75 + 0.35 * edgeN);
                        // climbing patches: 3-4 m blobs, more of them near the wall corners, ragged edges
                        float edgeD = min(u, wallL - u);
                        float pn = tex2Dlod(_TowerDetail, float4((float2(u * 0.3, v * 0.2) + i.bE.zw) / 32.0, 0.0, 0.0)).g * 0.75 + edgeN * 0.25;
                        float thr = 0.78 - 0.16 * green - 0.14 * (1.0 - smoothstep(0.0, 5.0, edgeD));
                        float climb = step(thr, pn) * step(v, i.grow.x - 2.0);
                        gNear = saturate(max(curtain, climb * step(0.2, green)));
                    }
                    gOver = lerp(gNear, gFar, lod) * (1.0 - fShop);
                    // leaves: two scales of leaf clumps over a dark base, some gaps where the wall shows through (the mips
                    // average them out before they alias)
                    float2 q = float2(u * 0.8 - v * 0.6, u * 0.6 + v * 0.8) * 1.7 + 11.0;
                    float lf = 0.55, gap = 0.0;
                    if (fullP)
                    {
                        lf = (fo.r * 0.6 + tex2Dgrad(_TowerDetail, q / 9.6, ddx(q) / 9.6, ddy(q) / 9.6).r * 0.4) * 1.5;
                        gap = fo.a * (1.0 - lod);
                    }
                    gOver *= 1.0 - 0.8 * gap;
                    float lt = lerp(lf, 0.55, lod);
                    leafCol = lerp(float3(0.004, 0.011, 0.007), float3(0.03, 0.068, 0.034), lt);
                }

                // ---- type 9: an explicit LED screen box (uv0.y = its top, param = height + 1000 * (logo cell + 1))
                if (abs(ftype - 9.0) < 0.5)
                {
                    float H9 = fmod(fparam, 1000.0); float cA = floor(fparam / 1000.0) - 1.0;
                    float vn9 = 1.0 - saturate((top - v) / max(H9, 0.1));
                    float3 led = ledContent(u, vn9, H9, bseed, cA, pxMetres);        // u runs to the viewer's right: text reads correctly
                    return fixed4(hazeCol * hz * 0.3 + led * 1.7 * (1.0 - hzLight) * (1.0 - 0.5 * seaLight), 1.0);   // a big LED wall glows through the fog sea
                }
                float roof = step(0.5, n.y);
                // the wall's tangent frame and the view in it (room parallax, shop interiors)
                float3 uAxis = float3(-n.z, 0.0, n.x) / max(length(n.xz), 1e-3);     // the wall's u direction (viewer's right)
                float2 vt = float2(dot(viewDir, uAxis), viewDir.y);
                float vn = max(-dot(viewDir, n), 0.35);
                float3 refl = reflect(viewDir, n);
                float3 skyRefl = DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, refl, 2.0), unity_SpecCube0_HDR);
                float fres = 0.03 + 0.22 * pow(1.0 - saturate(-dot(viewDir, n)), 3.0);   // capped: uncapped, edge-on facades turn grey

                // ---- shop fronts, only where a walkway runs: the generator's
                // walkway decks run round the towers on shared levels and flag the wall floor over each deck strip as the shop
                // floor (kerb, a shop window with a parallaxed interior, a fascia sign) and the floor above it as the mezzanine
                // (its windows lean to neon rooms). Shop units span whole window bays.
                float podWall = (1.0 - roof) * (1.0 - noWin) * step(0.01, wallL);
                float inShop = fShop * podWall;
                float mezz = fMezz * podWall;
                float pY0 = floor((v - 0.02) / _FloorH) * _FloorH, pY1 = pY0 + _FloorH;      // this band's floor lines
                // the shop units: along the wall the units take their shops from the deal one after another
                // - every district has a list with each front in it once, a unit takes the entry at the building's start +
                // its wall's + its level's + its own number along the wall (walls turn through the list with their
                // direction, a level two floors up starts half the list on, a wall of less than 4 m of bays - the chamfer
                // between two long walls - takes the last place of the long wall's share) - each as many bays as its
                // front is wide at its real size, so the front shows whole; the last unit takes what is left. Corners: no
                // unit ends in the last 4 m of a wall of 8 m or more - that floor has the building's windows - so round a
                // convex corner only the next wall's first room stands behind it
                // (CityTowerAtlas.cginc shopUnit; here only whether this floor is a shop - the shop itself works it out
                // again below, so nothing of it is held across the window grid: holding it costs 0.6 - 0.9 ms on a GTX 1070 Ti)
                [branch] if (inShop > 0.5)
                {
                    float uId0, uS0, unitW0, shop0, baysW0 = nBays * pitch;
                    shopUnit(ub, baysW0, pitch, did, faceId, floor(pY0 / _FloorH + 0.5), i.bE.z, uId0, uS0, unitW0, shop0);
                    if (wallL >= 8.0) inShop *= 1.0 - step(wallL - 4.0, 0.5 * (wallL - baysW0) + min(uS0 + unitW0, baysW0));
                    // a lobby or the sauna in a unit narrower than 80 % of its front: the building's windows instead
                    inShop *= step(SHOP_WHOLE[(int)(shop0 + 0.5)] * 0.8 * unitW0, baysW0 - uS0);
                }
                float streetTop = _PodiumY + 2.0 * _FloorH;                                   // above the street deck's mezzanine
                float inXfer = 0.0;
                // LED wall band on some towers (three whole floors, with bezels in the spandrels): windows and the podium stay out
                // of it; snapped to the floor grid so no window row is cut in half by the screen
                float mediaOn = i.bC.y * (1.0 - roof) * step(ftype, 5.5) * (1.0 - noWin) * (1.0 - clean);     // bC.y: the building has a band, clear of the decks
                float bandY0 = i.bC.z;
                float bandH = 3.0 * _FloorH;
                float4 dkl = _DeckLevels;
                float inBand = step(bandY0, v) * step(v, bandY0 + bandH) * mediaOn;
                float bezel = (step(bandY0 - 0.5, v) * step(v, bandY0) + step(bandY0 + bandH, v) * step(v, bandY0 + bandH + 0.5)) * mediaOn;

                // ---- no flat wall signs (tate-kanban): the blade signs (type 12 above) are the walls' signs, and the
                // flat sign terms below stay zero
                float sgIn = 0.0; float3 sgE = float3(0, 0, 0), sgBody = float3(0, 0, 0), sgHalo = float3(0, 0, 0);

                // ---- windows: everything that replaces the window grid (podium, LED band, a wall sign) keeps its cells dark
                // (hidden lit cells would spill soft window-sized ghosts over the halls)
                float solidBand = (1.0 - inShop) * (1.0 - inXfer) * (1.0 - inBand) * (1.0 - bezel) * (1.0 - sgIn);
                // far-city option: beyond _FarGlowFrom the windows fade to their building's mean light (the distance
                // LOD's own end state) and past 1.5 x it the cells are not drawn at all - no per-window hashes, rooms or frames
                float glowF = _FarGlowFrom > 0.0 ? smoothstep(_FarGlowFrom, _FarGlowFrom * 1.5, dist) : 0.0;
                float lodW = max(lod, glowF);
                float3 window = float3(0, 0, 0), spillLight = float3(0, 0, 0), frameE = float3(0, 0, 0), pane = float3(0, 0, 0);
                float sill = 0.0, farW = 1.0, h1 = 0.0, frameMask = 0.0;
                // ---- windows from the atlas: the cell's random numbers come from the cell noise, a lit room is a tile of the
                // room atlas behind the glass of the wall tile (frame, mullion and sill are painted into that tile)
                float2 wuv = float2(ub / pitch, v / _FloorH);
                float2 wdx = ddx(wuv), wdy = ddy(wuv);
                float windowed = (1.0 - noWin) * inBays * solidBand;
                float4 wallT;
                {
                    float2 nuv = (cell + i.bE.xy + 0.5) / 256.0;
                    float4 rA = tex2Dlod(_CellNoise, float4(nuv, 0.0, 0.0)) * 0.996;                                   // lit | stairwell, flicker | brightness | blind, curtain
                    float4 rB = tex2Dlod(_CellNoise, float4(nuv + float2(0.37109375, 0.61328125), 0.0, 0.0)) * 0.996;  // room kind | mezzanine, generic-mix colour | two variant numbers
                    float4 rF = tex2Dlod(_CellNoise, float4((float2(i.bE.z, cell.y + i.bE.w) + 0.5) / 256.0, 0.0, 0.0));   // per floor of the building
                    // the cell's wall tile: its facade type's plain one or - the more the block is retrofitted - one with
                    // things fixed to the wall (the wall generator), mirrored in half the cells; a glass curtain wall has
                    // one module per floor of the building. A generated tile is stored against the wall's own mean: the
                    // type's wall colour and _WallDetail come in here
                    float wRel;
                    float wSl = abs(ftype - 1.0) < 0.5
                        ? wallSliceFloor(ftype, windowed, frac(i.bE.z * 0.6180339 + i.bE.w * 0.3819660), rF.a, wRel)
                        : wallSlice(ftype, fparam, windowed, frac(rA.g * 13.7 + rB.b * 7.9), 0.12 + 0.78 * retro, wRel);
                    wallT = _WallAtlas.SampleGrad(sampler_WallAtlas, float3(frac(rA.b * 9.3 + rB.a * 5.1) < 0.5 ? wuv.x : cell.x + 1.0 - f.x, wuv.y, wSl), wdx, wdy);
                    float wTone = lerp(1.0, min(dot(wallT.rgb, float3(0.3333, 0.3333, 0.3333)) * WALL_STORE, 2.5), wRel);   // the tone of what is on the wall, near 1
                    wallT.rgb = wRel > 0.5 ? wallT.rgb * base * (WALL_STORE * (abs(ftype - 10.0) < 0.5 ? _TrimDetail : _WallDetail)) : wallT.rgb;
                    float rFloor = rF.g;
                    h1 = rA.r; float h2 = rA.g; float h3 = rA.a;
                    // light levels by programme: whole lit office floors, homes lit here and there, busy entertainment, a quiet industry
                    float dLit = i.bB.x, dFloor = i.bB.y;
                    float floorLit = step(dFloor, rFloor);
                    float litFrac = saturate(i.bA.z * litMul * dLit * (1.0 + 0.8 * mezz));
                    // a stairwell: one bay column per wall lit dimly on (almost) every floor
                    float stairOn = step(i.bB.z, i.bC.x) * step(4.0, nBays);
                    float stairBay = floor(i.bB.w * nBays);
                    float inStair = stairOn * step(abs(cell.x - stairBay), 0.5) * step(pY1 + _FloorH, v);
                    float lit = max(max(step(h1, litFrac), floorLit * step(h1, 0.9)), max(inStair * step(h2, 0.93), fCorr * step(0.06, h1)));
                    float hasW = (1.0 - noWin) * inBays * (1.0 - gOver) * solidBand;
                    lit *= hasW;
                    // a neon-framed window is a venue: it is lit, and what it shows is a neon room (a lit frame round an
                    // unlit window reads as a tube round a dark hole)
                    float frameCh = i.bD.y;
                    // (only where the tube has room in its bay: on a glass wall or a ribbon the pane fills the bay, the tube
                    // would run outside its cell, lose one or two of its sides and light a box)
                    float nfFit = step(0.14, min(min(winMin.x, 1.0 - winMax.x) * pitch, min(winMin.y, 1.0 - winMax.y) * _FloorH));
                    float nfOn = nfFit * step(frac(rB.g * 11.3), frameCh * nLvl) * step(streetTop - _FloorH, v) * step(v, streetTop + 6.0 * _FloorH) * inBays * (1.0 - noWin) * solidBand * (1.0 - roof) * (1.0 - fCorr);
                    lit = max(lit, nfOn * hasW);
                    // a few cells breathe slowly instead of blinking
                    float flCell = step(1.0 - _FlickerCells, h2);
                    float breath = 1.0 - _Flicker * (0.5 + 0.5 * sin(t * (0.5 + h2 * 0.9) + h1 * 6.2832));
                    lit *= lerp(1.0, breath, flCell);
                    // what the lit room is: drawn from the district's mix; mezzanines lean to neon rooms, whole lit floors
                    // downtown are offices, the stairwell column is a stairwell
                    float kind = roomKind(i.bD.w, rB.r);
                    float hm = rB.g;
                    float mezzNeon = i.bD.x;
                    kind = (mezz > 0.5 && hm < mezzNeon) ? ((did > 1.5 && did < 2.5 && hm < mezzNeon * 0.4) ? 8.0 : 3.0) : kind;
                    kind = (floorLit > 0.5 && prog > 0.5 && prog < 1.5) ? 0.0 : kind;
                    kind = nfOn > 0.5 ? 3.0 : kind;
                    kind = inStair > 0.5 ? 10.0 : kind;
                    kind = fCorr > 0.5 ? 9.0 : kind;                                         // a corridor: the plain ceiling-strip light
                    float slice = roomSlice(kind, did, rB.b, rB.a, rB.g, i.bA.w, t);
                    // an open-plan floor: a floor lit as a whole - whatever room kinds its cells drew, homes and offices
                    // alike - and an office behind a glass wall or a ribbon window are ONE deep office floor: no walls
                    // between the panes, one picture per floor of the building laid along the wall by metres, so a long row
                    // of panes does not repeat one room. Stairwells and corridor glass stay what they are; single lit rooms
                    // behind punched windows keep their boxes
                    float open = saturate(floorLit + step(kind, 0.5) * step(0.4, glassy)) * (1.0 - inStair) * (1.0 - fCorr);
                    kind = lerp(kind, 0.0, open);
                    slice = lerp(slice, ROOM_OPEN0 + floor(frac(rF.b * 13.7) * 3.999), open);

                    // the pane: the room behind the glass (a shoji screen sits in the pane)
                    float2 wsize = winMax - winMin;
                    float2 w01 = (f - winMin) / wsize;
                    float2 rOff = clamp(vt / vn, -1.6, 1.6) * 0.12;
                    float2 wp2 = w01 + rOff;
                    float shoji = step(6.5, kind) * step(kind, 7.5);
                    // the room is a box, not a flat tile sliding with the eye: ROOM_BOX_K panes wide and high, ROOM_BOX_D m
                    // deep, the pane in the middle of its front, traced from the eye with the view ray itself; its tile is
                    // that room in one-point perspective (the baker's RoomsInto)
                    float2 paneM = wsize * float2(pitch, _FloorH);
                    float3 bd = float3(vt * 2.0 / (ROOM_BOX_K * paneM), max(-dot(viewDir, n), 0.01) * 2.0 / lerp(ROOM_BOX_D, ROOM_OPEN_D, open));
                    bd.x *= 1.0 - open;                                          // (no side walls to meet)
                    bd.xy += (1.0 - step(1e-5, abs(bd.xy))) * 1e-5;
                    float3 bp = float3(clamp((w01 * 2.0 - 1.0) / ROOM_BOX_K, -0.999, 0.999), -1.0);
                    float3 bi = 1.0 / bd;
                    float3 bk = abs(bi) - bp * bi;
                    float bt = min(min(bk.x, bk.y), bk.z);                         // (the ray's length to the hit, in metres per unit view)
                    bp += bt * bd;
                    float2 buv = bp.xy / (1.0 + saturate(bp.z * 0.5 + 0.5) / ROOM_BOX_DE) * 0.5 + 0.5;
                    float openP = ROOM_OPEN_ASPECT * ROOM_BOX_K.y * paneM.y;       // metres of wall one picture covers
                    buv.x = lerp(buv.x, abs(frac((ub + bt * vt.x) / (2.0 * openP) + rF.b * 7.0) * 2.0 - 1.0), open);
                    float2 bg = lerp(ROOM_BOX_GRAD, 1.0, shoji) / wsize;           // tile uv per cell
                    bg.x = lerp(bg.x, pitch / openP, open);
                    float3 tile = _RoomAtlas.SampleGrad(sampler_RoomAtlas, float3(lerp(buv, w01, shoji), slice), wdx * bg, wdy * bg).rgb * ROOM_GAIN;
                    float3 kt = UNITY_SAMPLE_TEX2DARRAY_LOD(_RoomAtlas, float3(0.5, 0.5, slice), ROOM_MEAN_MIP).rgb * ROOM_GAIN;   // the room's mean: what it spills
                    // corridor glass (the covered bridges, the stair halls, the stops' halls: vertex alpha 0.25) is a few metres of
                    // structure, not a room, so it takes no box projection: plain lit panes in the slice's own light, brighter
                    // toward the ceiling - no room behind
                    tile = lerp(tile, kt * lerp(0.7, 1.25, smoothstep(0.0, 0.9, w01.y)), fCorr);
                    float aa = min(cellPxAA * 1.5 / max(min(wsize.x, wsize.y), 0.05), 0.35);
                    float3 room = tile;                                          // (its walls, floor and ceiling are in the tile)
                    // blinds and curtains on homes and offices; the workshop's faulty tube
                    float winPxY = wsize.y * _FloorH / max(pxMetres, 1e-4), winPxX = wsize.x * pitch / max(pxMetres, 1e-4);
                    float slatOK = smoothstep(28.0, 56.0, winPxY), foldOK = smoothstep(18.0, 36.0, winPxX);
                    float blindK = (step(kind, 2.5) + step(8.5, kind) * step(kind, 9.5)) * (1.0 - fCorr);
                    float blind = step(0.55, h3) * lerp(0.2, 0.75, frac(h3 * 13.7)) * blindK;
                    float slats = lerp(0.775, 0.55 + 0.45 * step(0.5, frac(wp2.y * 14.0)), slatOK);
                    room = lerp(room, room * slats * 0.45, smoothstep(-aa, aa, wp2.y - (1.0 - blind)) * step(0.001, blind));
                    float curtain = step(0.85, h3) * blindK;
                    float3 curtCol = lerp(float3(1.0, 1.0, 1.0), lerp(float3(1.0, 0.5, 0.4), float3(0.55, 0.9, 0.65), step(0.5, rB.a)), step(0.4, rB.b) * step(0.5, did));
                    room = lerp(room, (0.55 + 0.1 * lerp(0.5, step(0.5, frac(w01.x * 9.0)), foldOK)) * kt * 1.3 * curtCol, curtain);
                    room *= 1.0 - 0.7 * step(5.5, kind) * step(kind, 6.5) * step(0.85, h2) * step(0.35, frac(sin(t * 23.0 + rB.b * 90.0) * 43758.5));
                    // ---- the pane's dressing: blinds, roller blinds, drawn curtains and curtains drawn back to the sides are
                    // tiles of the wall atlas (picked by wallSlice for a share of the plain cells; a lit room shows through them
                    // by the tile's glass alpha), the things standing at lit windows are dressed copies of the office and home
                    // rooms in the room atlas (roomSlice). They are baked, not computed here: computing them costs 0.4 - 0.8 ms
                    // on a GTX 1070 Ti whether the code runs or not
                    float bright = lerp(lerp(0.45, 1.0, rA.b), lerp(0.7, 1.0, rF.b), open);   // an open floor has one brightness
                    window = room * tint * bright * lit * wallT.a * _WindowGain;
                    // distance LOD: blend to the building's mean before the cells alias into speckle
                    float cover = wsize.x * wsize.y;
                    window = lerp(window, i.bF * tint * (litFrac + 0.07) * cover * _WindowGain * hasW, lod);
                    // light spill from lit windows onto the surrounding wall, in metres, faded out before the cell border
                    float2 dOut = max(max(winMin - f, f - winMax), 0.0) * float2(pitch, _FloorH);
                    float2 eOut = min(f, 1.0 - f) * float2(pitch, _FloorH);
                    float spill = exp(-dot(dOut, dOut) * 9.0) * smoothstep(0.0, 0.35, min(eOut.x, eOut.y)) * step(1e-5, dOut.x + dOut.y) * lit * (1.0 - lod) * (1.0 - roof);
                    // (on a glass wall the spill would follow the module's sheets and caps - a lit box over and under the
                    // pane: glass and metal catch little of it)
                    spillLight = kt / 0.77 * bright * 0.12 * spill * _WindowGain * lerp(1.0, wTone, lerp(0.8, 0.25, glassy)) * (1.0 - 0.8 * glassy);
                    // neon window frames (red-light and market, the low floors): a tube 10 cm outside the window frame
                    [branch] if (nfOn > 0.5)
                    {
                        float2 wm = (f - (winMin + winMax) * 0.5) * float2(pitch, _FloorH);
                        float2 q = abs(wm) - (winMax - winMin) * 0.5 * float2(pitch, _FloorH) - 0.1;
                        float sd = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0);
                        float wT = max(0.035, pxMetres * 0.7);
                        float tubeN = (1.0 - smoothstep(0.5 * wT, wT, abs(sd))) * saturate(0.035 / wT);
                        float3 fc = dNeon(did, floor(rB.b * 4.0));                      // the colour of the neon room it frames (roomSlice)
                        frameE = fc * (tubeN * 1.8 + exp(-abs(sd) / 0.25) * 0.15 * (1.0 - lod) * smoothstep(0.0, 0.3, min(eOut.x, eOut.y))) * signLevel(h2, t) * (1.0 - gOver);
                    }
                    // unlit glass reflects the sky and skyline (fresnel), a faint dark room behind it
                    float dark = 1.0 - lerp(lit, litFrac * hasW, lod);
                    float3 paneNear = (skyRefl * fres * (0.35 + 0.35 * glassy) + _SkyLight.rgb * 0.02) * wallT.a * dark;
                    float3 paneFar = _SkyLight.rgb * (0.05 + 0.10 * glassy) * cover * hasW * dark;
                    pane = lerp(paneNear, paneFar, lod);
                }

                // ---- podium shop fronts
                float3 shopBody = float3(0, 0, 0), shopE = float3(0, 0, 0);
                float dbgShop = -1.0;                                           // _Debug 10: the shop kind
                float3 dbgDeal = float3(0.0, 0.0, 0.0);                         // _Debug 12: the deal - the front slice (r + 8 g) and the unit (b), in eighths
                [branch] if (fullP && inShop > 0.5)
                {
                    float sy = v - pY0;
                    // the unit and its shop ("the shop units", CityTowerAtlas.cginc shopUnit); the corner walls outside
                    // the bays stay solid piers
                    float uId, uS, unitW, shop;
                    shopUnit(ub, nBays * pitch, pitch, did, faceId, floor(pY0 / _FloorH + 0.5), i.bE.z, uId, uS, unitW, shop);
                    float uu = ub - uS;
                    float uwE = max(min(unitW, nBays * pitch - uS), 0.5);        // the last unit may be shorter
                    float4 uR = tex2Dlod(_CellNoise, float4((float2(uId + 44.0, fmod(floor(pY0 / _FloorH) + 512.0, 64.0)) + i.bE.xy + 0.5) / 256.0, 0.0, 0.0)) * 0.996;
                    // the shop kind the code below asks for: 0-5 as they are, 6 a shutter, 7 a dock, 8 love hotel, 9 workshop
                    float kO = floor(shop / SHOP_PER_KIND + 1e-3);
                    float sk = shop < SHOP_OPEN - 0.5 ? (kO < 5.5 ? kO : kO + 2.0) : (shop < SHOP_DOCK0 - 0.5 ? 6.0 : 7.0);
                    dbgShop = sk;
                    dbgDeal = float3((fmod(shop, 8.0) + 0.5) / 8.0, (floor(shop / 8.0) + 0.5) / 8.0, (fmod(uId, 8.0) + 0.5) / 8.0);
                    float hs2 = uR.y;
                    float hs3 = uR.z;
                    float3 nc = dNeon(did, floor(hs2 * 4.0));
                    float pierS = saturate((1.0 - step(0.18, uu) * step(uu, uwE - 0.18)) + (1.0 - inBays));
                    float kerb = step(sy, 0.22);
                    float fasc = step(2.72, sy) * step(sy, 3.44);
                    float capS = step(3.44, sy);
                    float glassZ = (1.0 - pierS) * (1.0 - kerb) * (1.0 - fasc) * (1.0 - capS);
                    shopBody = lerp(_Concrete.rgb * 1.25, _Concrete.rgb * 0.7, kerb);
                    shopBody = lerp(shopBody, float3(0.018, 0.018, 0.02), capS);
                    // the storefront: glass, a door at one end, mullions every 1.9 m on wide units, the interior 2.6 m deep
                    float gx = uu - 0.18, gw = uwE - 0.36;
                    float dx0 = hs3 < 0.5 ? 0.15 : gw - 1.15;
                    float inDoor = step(dx0, gx) * step(gx, dx0 + 1.0) * step(sy, 2.35);
                    float mw = max(0.035, pxMetres * 0.6);
                    float mullS = saturate((1.0 - smoothstep(0.0, mw, abs(gx - dx0))) * step(sy, 2.35) + (1.0 - smoothstep(0.0, mw, abs(gx - dx0 - 1.0))) * step(sy, 2.35)
                                + (1.0 - smoothstep(0.0, mw, abs(sy - 2.35))) + (1.0 - smoothstep(0.0, mw, abs(frac(gx / 1.9 + 0.5) - 0.5) * 1.9)) * step(3.6, gw)) * (1.0 - lod);
                    float io = gx + vt.x / vn * 2.6, jo = sy + vt.y / vn * 2.6;
                    float sdet = smoothstep(2.5, 7.0, 0.15 / max(pxMetres, 1e-4));    // 15 cm details resolve / average out
                    float3 ie = float3(0, 0, 0);
                    float3 gb = _Glass.rgb * 0.5 + skyRefl * fres * 0.6;
                    float shut = step(5.5, sk) * step(sk, 7.5);
                    float mir = hs3 < 0.5 ? 1.0 : -1.0;                              // mirrored on half the units
                    [branch] if (shut < 0.5)
                    {
                        // a room behind the glass: the shop's room (a picture of its trade seen straight on in one-point
                        // perspective) is mapped onto a box, so the walls, the floor and the ceiling move
                        // with the view. The box is the unit's glass wide and high; its depth follows from how small the
                        // picture's back wall is
                        float sl = SHOP_ROOM_OF[(int)(shop + 0.5)];
                        float farF = SHOP_FAR[(int)(sl + 0.5)];
                        float dS = farF / (1.0 - farF);
                        // the room at its real size: its back wall rH high, twice as wide or the glass's
                        // width; the glass a window at its floor in the middle of its front
                        float rH = max(SHOP_ROOM_H[(int)(sl + 0.5)], 0.5 * gw), rW = 2.0 * rH;
                        float2 ruv = float2((gx - 0.5 * gw) / rW + 0.5, (sy - 0.22) / rH);
                        ruv.x = mir > 0.0 ? ruv.x : 1.0 - ruv.x;
                        float dE = dS;                                               // the box is rH / dE deep: its picture's depth
                        float vz = max(-dot(viewDir, n), 0.01);
                        float3 rd = float3(vt.x * mir * 2.0 / rW, vt.y * 2.0 / rH, vz * 2.0 / rH * dE);   // the view ray in the box's units
                        rd.xy += (1.0 - step(1e-5, abs(rd.xy))) * 1e-5;
                        float3 rp = float3(ruv * 2.0 - 1.0, -1.0);
                        float3 rid = 1.0 / rd;
                        float3 rk = abs(rid) - rp * rid;
                        rp += min(min(rk.x, rk.y), rk.z) * rd;
                        float it = saturate(rp.z * 0.5 + 0.5);                       // 0 at the glass, 1 at the back wall
                        float2 iuv = rp.xy / (1.0 + it / dE) * 0.5 + 0.5;            // the picture's perspective, as deep as the box
                        float lodS = max(log2(max(pxMetres, 1e-4) * SHOP_ROOM_W / rW), 0.0);
                        ie = UNITY_SAMPLE_TEX2DARRAY_LOD(_ShopRooms, float3(iuv, sl), lodS).rgb * SHOP_ROOM_GAIN;
                    }
                    if (shut > 0.5)        // a closed shop or a dock: its shutter or door is a generated picture
                    {                      // with its own lamps, the front below; a gap in one would show warm
                        gb = float3(0.012, 0.012, 0.014);                            // light
                        ie = lerp(float3(1.0, 0.7, 0.4) * 0.6, float3(1.0, 0.5, 0.15) * 0.8, step(6.5, sk));
                        mullS = 0.0;
                    }
                    // the generated shop front (door, frame, base) over the kerb and the glass: the room shows
                    // through its panes. A unit as wide as the front shows it whole (a wider one stretches it a little), a
                    // narrower one the part round its door
                    float frontZ = (1.0 - pierS) * (1.0 - capS);                  // the fascia is part of the front picture
                    float4 fr = float4(0.0, 0.0, 0.0, 0.0);
                    float ownNeon = 0.0;
                    [branch] if (frontZ > 0.5)
                    {
                        // the shop's own front, or the closed unit's shutter or dock door: the slice the deal gave
                        float3 fit = SHOP_FRONT_FIT[(int)(shop + 0.5)];
                        ownNeon = fit.z;
                        float fx01 = gx / gw;                                          // never mirrored: the sign is in it
                        float2 fuv = float2(fit.y + (fx01 - fit.y) * min(1.0, gw / (2.72 * fit.x)), sy / SHOP_FRONT_TOP);
                        float lodF = max(log2(max(pxMetres, 1e-4) * max(SHOP_FRONT_W / (2.72 * fit.x), SHOP_FRONT_H / SHOP_FRONT_TOP)), 0.0);
                        fr = UNITY_SAMPLE_TEX2DARRAY_LOD(_ShopFronts, float3(fuv, shop), lodF);
                    }
                    float3 fl = fr.rgb * SHOP_FRONT_GAIN * lerp(1.0, signLevel(hs2 + uId * 0.13, t) * _SignGain, fasc * (1.0 - shut));   // the front's light; the sign flickers
                    float hole = lerp(glassZ * (1.0 - mullS), 1.0 - fr.a, frontZ);                    // where the interior shows
                    shopBody = lerp(shopBody, lerp(gb, float3(0.02, 0.02, 0.025), mullS), glassZ * (1.0 - frontZ));
                    shopBody = lerp(shopBody, gb * (1.0 - fr.a) + min(fl, lerp(SHOP_FRONT_LIT, 0.03, fasc) * fr.a), frontZ);
                    shopE += (ie * hole * lerp(1.0 - 0.25 * inDoor * (1.0 - frontZ), 1.0, shut) + fl * frontZ) * _ShopGain;
                    // the fascia board and its sign are part of the front picture
                }
                // ---- the transfer band under the shop floor: dark concrete, downlights under the slab, hazard stripes on the
                // industrial ones, a neon strip along the slab edge in the neon districts
                float3 xferBody = float3(0, 0, 0), xferE = float3(0, 0, 0);
                [branch] if (fullP && inXfer > 0.5)
                {
                    float sx = v - (pY0 - _FloorH);
                    xferBody = _Concrete.rgb * 0.6;
                    float2 dl = float2((frac(u / 2.4 + 0.5) - 0.5) * 2.4, sx - 3.3);
                    float3 dlc = lerp(float3(1.0, 0.75, 0.5), float3(0.7, 0.9, 1.0), step(0.5, hash21(float2(bseed, 52.0))));
                    xferE += dlc * ((1.0 - smoothstep(0.05, 0.08, length(dl))) * 1.5 + exp(-dl.x * dl.x / pow(0.2 + 0.3 * max(-dl.y, 0.0), 2.0)) * saturate(-dl.y) * 0.08) * (1.0 - lod * 0.7);
                    float ind = step(3.5, did) * step(did, 4.5);
                    float stripes = step(0.5, frac((u + sx) / 0.6));
                    xferBody = lerp(xferBody, lerp(float3(0.02, 0.02, 0.02), float3(0.36, 0.26, 0.03), stripes), ind * step(0.6, sx) * step(sx, 1.6));
                    float wT = max(0.05, pxMetres * 0.7);
                    xferE += neonHue(bseed, did) * step(1.5, did) * step(did, 3.5) * (1.0 - smoothstep(0.5 * wT, wT, abs(sx - 3.5))) * saturate(0.05 / wT) * 1.5;
                }

                // ---- body
                float3 facade = wallT.rgb + pane;                                                         // the wall tile: base, frame, sill, spandrels, seams, louvres
                float bezelEdge = 1.0 - smoothstep(0.0, 0.08, min(abs(v - bandY0), abs(v - bandY0 - bandH)));
                facade = lerp(facade, _Concrete.rgb * 1.4 * (1.0 + 0.8 * bezelEdge), bezel);               // LED wall bezel, lit edge
                facade = lerp(facade, float3(0.006, 0.006, 0.008), inBand);                                // the wall behind the LEDs
                float dtl = fullP ? 1.0 - lod : 0.0;                       // the sub-cell detail below: off in simple shading
                float seam = seams * max(step(f.x, 0.03), step(f.y, 0.03)) * dtl * step(0.01, wallL);   // (the glass towers' lit seams, below)
                float pierCol = step(fmod(cell.x + 4000.0, 4.0), 0.5) * piers;                           // concrete piers
                facade *= 1.0 + 0.3 * pierCol * step(f.x, winMin.x) * dtl;
                // per-panel tone and wet streaks: a noise lookup each
                float tone = tex2Dlod(_CellNoise, float4((float2(floor(u / 6.0), floor(v / 7.2)) + i.bE.zw + 0.5) / 256.0, 0.0, 0.0)).b;
                float streak = tex2Dlod(_CellNoise, float4((float2(floor(u * 1.7), 77.0) + i.bE.zw + 0.5) / 256.0, 0.0, 0.0)).a;
                facade *= lerp(1.0, 0.85 + 0.3 * tone, dtl);
                facade *= lerp(1.0, 0.85 + 0.3 * streak, streaky * dtl);
                facade *= lerp(0.55, 1.0, saturate((v - _SeaLevel) / 60.0));                              // grime near the sea
                // the podium, the transfer band and the wall signs replace the wall they sit on
                facade = lerp(facade, shopBody, inShop);
                facade = lerp(facade, xferBody, inXfer);
                facade = lerp(facade, sgBody, sgIn);
                // ---- retrofit (things fixed to the outside of the buildings): AC units under some windows, conduits up the
                // piers, on the residential, market and red-light blocks
                float3 acE = float3(0, 0, 0);
                // (the air conditioners under some windows are in the wall tiles)
                [branch] if (fullP && retro > 0.25 && lod < 0.6 && wallL > 6.0 && roof < 0.5 && noWin < 0.5 && nBays >= 3.0 && pitch > 2.3)
                {
                    [loop] for (int pi = 0; pi < 2; pi++)
                    {
                        float4 cP = tex2Dlod(_CellNoise, float4((float2(181.0 + pi, fmod(growTop + 512.0, 64.0)) + i.bE.xy + 0.5) / 256.0, 0.0, 0.0)) * 0.996;
                        float hp = cP.x;
                        if (hp < retro * 0.6)
                        {
                            float kbp = 1.0 + floor(cP.y * (nBays - 1.0));
                            float up = 0.5 * (wallL - nBays * pitch) + kbp * pitch + (hp < retro * 0.3 ? -0.3 : 0.3);
                            float rp = lerp(0.05, 0.11, cP.z);
                            float xq = (u - up) / rp;
                            float ptop = lerp(streetTop + 8.0, i.grow.x - 1.0, cP.w);
                            if (abs(xq) < 1.0 && v > _PodiumY && v < ptop && fShop < 0.5)
                            {
                                float shp = sqrt(saturate(1.0 - xq * xq));
                                float3 pc = float3(0.035, 0.038, 0.04) * (0.5 + 0.8 * shp) + skyRefl * 0.12 * pow(shp, 6.0);
                                pc *= 1.0 - 0.4 * step(frac(v / 1.8), 0.04);                         // clamps every 1.8 m
                                facade = lerp(facade, pc, 1.0 - lod);
                            }
                        }
                    }
                }
                facade = lerp(facade, facade * 0.6 + skyRefl * (0.025 + 0.4 * fres), chrome);               // chrome trim mirrors the sky
                // ---- roofs: wet membrane / gravel in 5 m bays with a finer grain, a damp sheen that mirrors the sky at
                // grazing angles (lower roofs are seen that way from a high viewpoint) and puddles that mirror it outright
                [branch] if (roof > 0.5)
                {
                    float roofTone = 0.9 + 0.2 * tex2Dlod(_CellNoise, float4((floor(i.wp.xz / 5.0) + i.bE.zw + 0.5) / 256.0, 0.0, 0.0)).r;
                    float roofGrain = 1.0, puddle = 0.0;
                    if (fullP)
                    {
                        roofGrain = lerp(0.85 + 0.3 * tex2Dlod(_CellNoise, float4((floor(i.wp.xz / 0.8) + i.bE.zw + 0.5) / 256.0, 0.0, 0.0)).g, 1.0, lod);
                        float pud = tex2Dlod(_TowerDetail, float4((i.wp.xz * 0.35 + i.bE.zw) / 32.0, 0.0, 0.0)).g * 0.65
                                  + tex2Dlod(_TowerDetail, float4((i.wp.xz * 1.3 + i.bE.wz) / 32.0, 0.0, 0.0)).g * 0.35;
                        puddle = smoothstep(0.56, 0.64, pud) * (1.0 - lod);
                    }
                    float roofFres = 0.04 + 0.5 * pow(1.0 - saturate(-dot(viewDir, n)), 4.0);
                    float3 roofCol = _Roof.rgb * roofTone * roofGrain + skyRefl * roofFres * 0.35;
                    roofCol = lerp(roofCol, skyRefl * (0.2 + 0.8 * roofFres) + _Roof.rgb * 0.3, puddle);
                    facade = lerp(facade, roofCol, roof);
                }
                facade *= 0.6 + 0.6 * saturate(n.y * 0.5 + 0.5) + 0.35 * saturate((v - top + 60.0) / 60.0);  // sky fill
                // each wall takes the sky's light from its own direction, so walls facing the city glow read lighter than
                // the others and the massing reads in 3D; wall edges catch a little light (a bevel read)
                float skyRel = i.wall.z;
                facade *= lerp(1.0, clamp(skyRel, 0.4, 2.0), _SkyDirect);
                float edgeD = min(u, wallL - u);
                facade *= 1.0 + _EdgeLight * (1.0 - smoothstep(0.0, 0.3 + pxMetres, edgeD)) * step(0.01, wallL) * (1.0 - roof) * (1.0 - 0.5 * lod);
                float3 leafShade = leafCol * (0.6 + 0.5 * saturate(n.y * 0.5 + 0.5)) * lerp(1.0, clamp(skyRel, 0.4, 2.0), 0.6);
                facade = lerp(facade, leafShade, gOver);
                facade *= lerp(1.0, _DeepSky, under);                                   // the deck shades the lower city
                float2 bdir = float2(sin(_UdonLightningAzimuth), cos(_UdonLightningAzimuth));
                float litSide = saturate(dot(normalize(n.xz + 1e-4), bdir) * 0.5 + 0.5);
                facade += float3(0.8, 0.86, 1.0) * saturate(_UdonLightningFlash) * litSide * 0.35;

                // ---- extra lights
                float3 lights = window * (1.0 - roof);
                // the lower city: walls near the floor catch the street light (warm, flickering signs mixed in)
                float sgl = exp(-max(v - _GroundY, 0.0) / _StreetGlowRange) * (1.0 - roof);
                lights += _StreetGlow.rgb * _StreetGlow.a * sgl * (0.75 + 0.25 * tex2Dlod(_CellNoise, float4((float2(floor(u / 9.0), 9.0) + i.bE.zw + 0.5) / 256.0, 0.0, 0.0)).r);
                // (no fairy lights in the vine curtains: no light dots on the greens)
                lights += spillLight + frameE * (1.0 - roof) + acE;
                // the podium: shop fronts and signs, the transfer band, the wall signs and their glow on the wall
                lights += (shopE * inShop + xferE * inXfer) * (1.0 - roof);
                lights += (sgE * sgIn + sgHalo * (1.0 - sgIn) * (1.0 - lod)) * _SignGain;
                // the band's three floors only, so its two lookups do not run on every pixel of every tower
                [branch] if (TOWER_LIGHTS && inBand > 0.0) lights += ledContent(u, (v - bandY0) / bandH, bandH, bseed, -1.0, pxMetres) * inBand;
                float strips = (abs(ftype - 7.0) < 0.5 ? 1.0 : 0.0) * step(0.85, frac(u / 3.0)) * (1.0 - roof);
                lights += float3(0.3, 0.9, 1.0) * strips * 1.2;
                lights += float3(0.5, 0.78, 0.8) * (0.06 + 0.3 * seam) * noWin * (abs(ftype - 6.0) < 0.5 ? 1.0 : 0.0);   // glass (type 6 parameter 0) inner glow + lit seams
                float neonOn = max(i.bC.w, step(4.5, ftype) * step(ftype, 5.5)) * (1.0 - roof);
                float rim = neonOn * step(top - v, 1.2) * step(0.0, top - v);
                [branch] if (rim > 0.0)
                {
                    float3 neon = neonHue(bseed, did);
                    neon = abs(ftype - 5.0) < 0.5 ? float3(0.35, 1.0, 0.5) : (abs(ftype - 4.0) < 0.5 ? _Gold.rgb : neon);
                    lights += neon * rim * _NeonGain;
                }
                // ---- wall neon in the districts: ribbons of their own (City Wall Neon.shader, placed by this shader's
                // rules), so the wall pass draws none

                // ---- lanterns: painted into the fronts of the shops that hang them, drawn with the front; the mezzanines
                // hang none

                // ---- industrial: sodium wall packs in rows every few floors, each with its pool of light down the wall
                [branch] if (TOWER_LIGHTS && did > 3.5 && did < 4.5 && roof < 0.5 && wallL > 3.0 && lod < 0.995 && noWin < 0.5)
                {
                    float2 wp5 = tex2Dlod(_CellNoise, float4((float2(50.0, 0.0) + i.bE.zw + 0.5) / 256.0, 0.0, 0.0)).rg * 0.996;
                    float rowH = (4.0 + floor(wp5.x * 4.0)) * _FloorH;
                    float yl = ceil((v - 2.9) / rowH) * rowH + 2.9;                          // the next lamp row above
                    float nL = max(floor(wallL / (7.0 + 5.0 * wp5.y)), 1.0);
                    float Lr = wallL / nL;
                    float ul = (min(floor(u / Lr), nL - 1.0) + 0.5) * Lr;                   // the nearest lamp along the wall
                    float dyl = yl - v, dxl = u - ul;
                    float rowOK = step(streetTop - _FloorH + 1.0, yl) * step(yl, i.grow.x - 1.0) * (1.0 - fShop);
                    float pool = exp(-dxl * dxl / pow(0.35 + 0.42 * dyl, 2.0)) * exp(-dyl / 4.0) * smoothstep(0.0, 0.35, dyl);
                    float fixt = (1.0 - smoothstep(0.17, 0.22 + pxMetres * 0.5, abs(dxl))) * (1.0 - smoothstep(0.07, 0.1 + pxMetres * 0.5, abs(v - yl - 0.04)));
                    lights += float3(1.0, 0.5, 0.15) * rowOK * (pool * 0.5 * (1.0 - gOver * 0.6) * (1.0 - lod) + fixt * 3.5) * _WallPackGain;
                }

                if (_Debug > 0.5)
                {
                    if (_Debug < 1.5) return fixed4(frac(ftype / 8.0), fparam / 4.0, 0.0, 1.0);
                    if (_Debug < 2.5) return fixed4(h1.xxx, 1.0);
                    if (_Debug < 3.5) return fixed4(n * 0.5 + 0.5, 1.0);
                    if (_Debug < 4.5) return fixed4(frac(seed * 37.0).xxx, 1.0);
                    if (_Debug < 5.5) return fixed4(facade * 10.0, 1.0);           // body before haze, x10
                    if (_Debug < 6.5) return fixed4(hz.xxx, 1.0);                   // haze amount
                    if (_Debug < 7.5) return fixed4(lights, 1.0);                   // added lights
                    if (_Debug > 11.5) return fixed4(dbgDeal, 1.0);
                    if (_Debug > 10.5) return fixed4(farW, lod, 0.0, 1.0);         // flat windows red, the mean-window LOD green
                    if (_Debug > 9.5)                                               // shop kind: 0 lobby white, 1 noodle orange, 2 bar
                    {                                                               // magenta, 3 store cyan, 4 pharmacy green, 5 arcade
                        float k = dbgShop;                                          // violet, 6 shutter grey, 7 dock yellow, 8 hotel
                        float3 kc = float3(0.6, 1.0, 0.1);                          // pink, 9 workshop lime, black: no shop
                        if (k < 8.5) kc = float3(1.0, 0.5, 0.7);
                        if (k < 7.5) kc = float3(1.0, 0.9, 0.1);
                        if (k < 6.5) kc = float3(0.45, 0.45, 0.45);
                        if (k < 5.5) kc = float3(0.5, 0.2, 1.0);
                        if (k < 4.5) kc = float3(0.1, 1.0, 0.3);
                        if (k < 3.5) kc = float3(0.1, 0.9, 1.0);
                        if (k < 2.5) kc = float3(1.0, 0.1, 0.8);
                        if (k < 1.5) kc = float3(1.0, 0.5, 0.1);
                        if (k < 0.5) kc = float3(1.0, 1.0, 1.0);
                        if (k < -0.5) kc = float3(0.0, 0.0, 0.0);
                        return fixed4(kc, 1.0);
                    }
                    return fixed4(hazeCol, 1.0);                                    // haze colour
                }

                float3 body = lerp(lerp(facade, hazeCol, hz), seaCol, sea);
                float3 col = body + lights * (1.0 - hzLight) * (1.0 - seaLight);
                return fixed4(col, 1.0);
            }
            ENDCG
        }

        // depth only: the camera depth texture is rendered with the ShadowCaster pass; without one these renderers
        // are invisible to every depth-reading shader (fog volumes, rain bands, Rooftop Fog soft cuts) and the fog
        // draws over them. No vertex displacement in this shader, so the plain caster matches the geometry.
        Pass
        {
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            CGPROGRAM
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #pragma multi_compile_shadowcaster
            #include "UnityCG.cginc"
            struct v2fShadow { V2F_SHADOW_CASTER; UNITY_VERTEX_OUTPUT_STEREO };
            v2fShadow vertShadow(appdata_base v)
            {
                v2fShadow o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
                return o;
            }
            float4 fragShadow(v2fShadow i) : SV_Target { SHADOW_CASTER_FRAGMENT(i) }
            ENDCG
        }
    }
    Fallback Off
}
