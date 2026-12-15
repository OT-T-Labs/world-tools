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

// The world's rain amount for the surfaces that show rain (Rain Glass, the splash rings and crowns, the wet entrance
// decal, Wet Facade, Wet Metal). TerminalController (TerminalApplication.sbn _u_RainGlobals) sets, when RAIN changes:
//   _UdonRainOff   the target off-ness: 0 heavy (also when nobody set it), 0.5 light, 1 off
//   _UdonRainFrom  each speed class's off-ness at that moment (x, y, z)
//   _UdonRainAt    the moment (_Time.y = Time.timeSinceLevelLoad in Udon)
// Each class then runs to the target on its own clock, so the glass does not pop dry or wet at the click (2026-10-01,
// user: "make the rain density setting on the window scale with the rain setting in the world"):
//   x impacts (rings, crowns, the glass's hits, the mist)  wetting 2 s, drying 4 s
//   y running water (runners, the walls' flow)              wetting 8 s, drying 25 s
//   z what stays (beads on the glass, the walls' wetness)   wetting 20 s, drying 90 s
// The same seconds are in the template; change both. The first apply after loading snaps (no fade at join).

#ifndef RAIN_STATE_INCLUDED
#define RAIN_STATE_INCLUDED

float _UdonRainOff, _UdonRainAt;
float4 _UdonRainFrom;

// rain amount now per class: 1 heavy, 0.5 light, 0 off
float3 UdonRainNow()
{
    float3 from = saturate(_UdonRainFrom.xyz);
    float to = saturate(_UdonRainOff);
    float3 dur = float3(to < from.x ? 2.0 : 4.0, to < from.y ? 8.0 : 25.0, to < from.z ? 20.0 : 90.0);
    float3 off = lerp(from, to.xxx, saturate((_Time.y - _UdonRainAt) / dur));
    return 1.0 - off;
}

// whether an impact site fires at this rain amount: each site has its own threshold, so light rain keeps half of the
// sites and the rings, crowns and ripples of one site (they share their cell hash) come and go together
float RainSiteOn(float siteHash, float amount)
{
    return step(siteHash, amount);
}

#endif
