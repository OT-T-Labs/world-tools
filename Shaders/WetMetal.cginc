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

// Surface code of "OTT Labs/Wet Metal" (2026-09-30, user: "all outside metal needs to get the same wet effect like the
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

// Since 2026-10-02 the layer itself lives in WetMetalLayer.cginc (shared with OTT Labs/Standard LV Atlas, _WET).

#ifndef CYRUS_WET_METAL_INCLUDED
#define CYRUS_WET_METAL_INCLUDED

#include "StandardLVLighting.cginc"
#include "DoorAnim.cginc"
#include "WetMetalLayer.cginc"

sampler2D _MainTex, _MetallicGlossMap, _BumpMap, _OcclusionMap, _EmissionMap;
fixed4 _Color, _EmissionColor;
half _Glossiness, _GlossMapScale, _Metallic, _BumpScale, _OcclusionStrength, _VertexAO;

struct Input
{
    float2 uv_MainTex;
    float3 worldPos;
    float3 worldNormal;
    float4 faceUV;          // the kit's face frame: uv2 (metres across / up), uv3 (size; -1 strip, -2 disc)
    float vao;              // baked vertex AO (vertex colour alpha, VertexAO.cs; white without colours)
    float ride;             // 1 on a mesh that carries its water along (vertex colour green 0, WetMetalRide)
    INTERNAL_DATA
};

void WetMetalVert(inout appdata_full v, out Input o)
{
    UNITY_INITIALIZE_OUTPUT(Input, o);
    CyrusDoorDeform(v.vertex, v.normal, v.tangent);
    o.faceUV = float4(v.texcoord2.xy, v.texcoord3.xy);
    o.vao = v.color.a;
    o.ride = WetMetalRide(v.color);
}

void surf(Input IN, inout SurfaceOutputStandardLV o)
{
    fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
    o.Albedo = c.rgb;
    o.Alpha = c.a;
    #ifdef _METALLICGLOSSMAP
        fixed4 mg = tex2D(_MetallicGlossMap, IN.uv_MainTex);
        o.Metallic = mg.r;
        o.Smoothness = mg.a * _GlossMapScale;
    #else
        o.Metallic = _Metallic;
        o.Smoothness = _Glossiness;
    #endif
    #ifdef _NORMALMAP
        float3 tn = UnpackScaleNormal(tex2D(_BumpMap, IN.uv_MainTex), _BumpScale);
    #else
        float3 tn = float3(0, 0, 1);
    #endif
    o.Occlusion = LerpOneTo(tex2D(_OcclusionMap, IN.uv_MainTex).g, _OcclusionStrength) * LerpOneTo(IN.vao, _VertexAO);
    #ifdef _EMISSION
        o.Emission = tex2D(_EmissionMap, IN.uv_MainTex).rgb * _EmissionColor.rgb;
    #else
        o.Emission = 0;
    #endif
    o.Normal = tn;

    // world frame of this pixel: tangent-space basis -> world (the mesh normal is the (0, 0, 1) column)
    float3 wT = WorldNormalVector(IN, float3(1, 0, 0));
    float3 wB = WorldNormalVector(IN, float3(0, 1, 0));
    float3 gN = normalize(WorldNormalVector(IN, float3(0, 0, 1)));
    WetMetalLayer(o, IN.worldPos, wT, wB, gN, IN.faceUV, WetMetalUniformParams(), IN.ride);
}

#endif
