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

// Door motion in the vertex shader (ApartmentDoor, KitchenHob): no script runs per frame. On a state change the script
// writes one record into each renderer's MaterialPropertyBlock and the shader plays the swing out on its own. The
// KitchenHob flap's transform never moves (the record runs 0 -> 1 to open); an ApartmentDoor leaf jumps to its new
// pose and the record draws the way INTO it (the remaining progress -> 0, with the turn / slide pointing back to
// where the door was), so the collider and VRChat's interact outline sit where the door ends up (2026-10-01):
//   _DoorPivot.xyz  hinge point (world)             _DoorAxis.xyz  hinge axis (world, unit), .w = angle at ease 1 (radians)
//   _DoorSlide.xyz  offset at ease 1 (world)        _DoorAnim  x = progress at time z, y = target (0 closed, 1 open),
//                                                              z = start (_Time.y, which is Time.timeSinceLevelLoad in
//                                                              Udon), w = progress per second (1 / seconds)
// The progress runs from x toward y and eases with a smoothstep, like the per-frame Udon doors did; the vertex turns
// by angle * ease around the axis through the pivot and moves by slide * ease (a door uses one or the other). The
// renderers need bounds that cover the whole swing (the script sets them) - see the vertex-shader bounds rule.
// Every renderer without the block (all other objects on these shaders) has _DoorAnim = 0: ease 0, vertex untouched.

#ifndef CYRUS_DOOR_ANIM_INCLUDED
#define CYRUS_DOOR_ANIM_INCLUDED

float4 _DoorPivot, _DoorAxis, _DoorSlide, _DoorAnim;

float CyrusDoorEase()
{
    float reach = max(_Time.y - _DoorAnim.z, 0.0) * _DoorAnim.w;
    float p = _DoorAnim.x + clamp(_DoorAnim.y - _DoorAnim.x, -reach, reach);
    return p * p * (3.0 - 2.0 * p);
}

// Rodrigues: v turned by the angle with sine s / cosine c around the unit axis a (Unity's Quaternion.AngleAxis sense)
float3 CyrusDoorTurn(float3 v, float3 a, float s, float c)
{
    return v * c + cross(a, v) * s + a * (dot(a, v) * (1.0 - c));
}

// Added to a pixel's world position, this keeps world-space procedural patterns (rain on the glass, the wet metal's
// wear and beads) on a SLIDING leaf instead of in the world (2026-10-03, user: the deck door's glass texture stayed in
// place while the frame moved). It moves the leaf as drawn back to its closed pose, whose origin is the pivot
// (ApartmentDoor writes leaf.position at Init): a closed leaf at rest gets 0 and looks exactly as before. Exact for a
// renderer at the leaf's origin (the leaf, ProbeSides' outside half); a child elsewhere keeps its pattern on the leaf
// too, offset by its local position. 0 without a door block and on swinging doors (no slide), as before.
float3 CyrusDoorPatternShift()
{
    if (dot(_DoorSlide.xyz, _DoorSlide.xyz) < 1e-8) return 0;
    return _DoorPivot.xyz - unity_ObjectToWorld._m03_m13_m23 - _DoorSlide.xyz * CyrusDoorEase();
}

// object-space vertex, normal and tangent of a door part at the current ease (the motion itself is in world space,
// so a scaled or rotated part under the hinge turns correctly)
void CyrusDoorDeform(inout float4 vertex, inout float3 normal, inout float4 tangent)
{
    float e = CyrusDoorEase();
    if (e <= 0.0) return;
    float s, c;
    sincos(_DoorAxis.w * e, s, c);
    float3 a = _DoorAxis.xyz;
    float3 wp = mul(unity_ObjectToWorld, float4(vertex.xyz, 1.0)).xyz;
    wp = _DoorPivot.xyz + CyrusDoorTurn(wp - _DoorPivot.xyz, a, s, c) + _DoorSlide.xyz * e;
    vertex.xyz = mul(unity_WorldToObject, float4(wp, 1.0)).xyz;
    float3 wn = mul(normal, (float3x3)unity_WorldToObject);                   // object -> world normal (inverse transpose)
    normal = mul(CyrusDoorTurn(wn, a, s, c), (float3x3)unity_ObjectToWorld);  // and back (transpose of object -> world)
    float3 wt = mul((float3x3)unity_ObjectToWorld, tangent.xyz);
    tangent.xyz = mul((float3x3)unity_WorldToObject, CyrusDoorTurn(wt, a, s, c));
}

#endif
