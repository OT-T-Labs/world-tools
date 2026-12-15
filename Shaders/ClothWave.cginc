// OTT City Streets - cloth that hangs from a straight line and moves in the world's wind, in the vertex shader (round
// 104, the user: "please add an animated vertex shader to BathsFlag"): the baths' flag in its sleeve on the pole. No
// script runs; the motion is the clock's. Docs/Reference/ClothWave.md.
// The material says where the cloth hangs from, in the model's own space (PropLibrary writes it from the material's
// "cloth" in Docs/Models/models.json): _ClothHoist a point of the hoist line, _ClothAlong its direction, _ClothHang how
// far the fly end hangs under it. A vertex hangs straight down from the point of the line over it, L metres under it,
// and turns about that point:
//   across the cloth (about the line's level direction): the wind's push across it, and a swing whose phase lags with
//   depth, so the cloth bends as it swings and the swing runs down it;
//   along the cloth (about the level direction across it): the push along it a third as strong (the cloth is edge on
//   to that wind) and a slower swing.
// Before it turns, a ripple across the cloth runs down it and with the wind along it, growing toward the fly end. The
// normal turns with the vertex and tilts with the ripple's slopes and the bend.
// The weather as the plants' sway reads it (WeatherState.cginc; wind calm 0.6, gusty 1 = the default, gale 2.2): the
// push grows with the wind squared, the swing and the ripple with its 1.5th power; the clock runs half on real time,
// half on the wind clock, so a change of weather quickens or slows it without a jump. A gust rises and falls over 9 and
// 22 s. _WindDir is the world's wind (0.35, 0, 0.15), as the rain bands, the plants and the signs have it.
// _TimeOverride > 0 stops the clock there, for a picture.
// What moves in its vertex shader is drawn where its mesh's bounds say: PropLibrary widens them by 0.7 x the hang
// across and along. A batch would lose the model's space: the shader turns batching off.

#ifndef OTT_CLOTH_WAVE_INCLUDED
#define OTT_CLOTH_WAVE_INCLUDED

#include "WeatherState.cginc"

float4 _ClothHoist, _ClothAlong, _ClothMotion, _ClothRate, _WindDir;
float _ClothHang, _TimeOverride;

// v turned by the angle with sine s / cosine c about the unit axis a
float3 ClothTurn(float3 v, float3 a, float s, float c)
{
    return v * c + cross(a, v) * s + a * (dot(a, v) * (1.0 - c));
}

void ClothWave(inout float4 vertex, inout float3 normal)
{
    float3 along = normalize(_ClothAlong.xyz);
    float3 level = normalize(float3(along.x, 0.0, along.z) + float3(1e-5, 0.0, 0.0));
    float3 across = float3(-level.z, 0.0, level.x);
    float run = max(dot(along, level), 0.05);
    // the point of the hoist line over the vertex, and how far under it the vertex hangs
    float s = dot(vertex.xyz - _ClothHoist.xyz, level) / run;
    float3 hoist = _ClothHoist.xyz + along * s;
    float L = max(hoist.y - vertex.y, 0.0);
    float depth = saturate(L / max(_ClothHang, 0.01));

    // the wind in the model's space: across the cloth and along it
    float3 w = mul((float3x3)unity_WorldToObject, float3(_WindDir.x, 0.0, _WindDir.z));
    w = normalize(float3(w.x, 0.0, w.z) + float3(1e-5, 0.0, 0.0));
    float wAcross = dot(w, across), wAlong = dot(w, level);

    float wind = UdonWeather().y;
    float t = _TimeOverride > 0.0 ? _TimeOverride : 0.5 * (_Time.y + UdonWindClock());
    t += dot(unity_ObjectToWorld._m03_m13_m23, float3(0.37, 0.0, 0.61));
    float gust = saturate(0.55 + 0.3 * sin(t * 0.29 + 1.3) + 0.25 * sin(t * 0.71 + 4.1));
    float push = _ClothMotion.x * wind * wind * gust;
    float swing = _ClothMotion.y * wind * sqrt(wind) * (0.45 + 0.55 * gust);
    float ripple = _ClothMotion.z * wind * sqrt(wind) * (0.4 + 0.6 * gust) * depth * sqrt(depth);

    // across: the push and a swing in two waves that lag with depth; bend = L x d(angle)/dL
    float lag = 1.3 * depth;
    float a1 = _ClothRate.x * t - lag;
    float a2 = 1.73 * _ClothRate.x * t - 2.0 * lag + 1.1;
    float turnAcross = push * wAcross + swing * (0.7 * sin(a1) + 0.3 * sin(a2));
    float bend = -lag * swing * (0.7 * cos(a1) + 0.6 * cos(a2));
    // along: a third of the push, a slower swing
    float a3 = 0.83 * _ClothRate.x * t - lag + 2.1;
    float turnAlong = 0.35 * push * wAlong + 0.3 * swing * sin(a3);
    // the ripple, down the cloth and with the wind along it; its slopes down (L) and level along the cloth (h)
    float k = 6.2832 / max(_ClothRate.z, 0.05);
    float sp, cp;
    sincos(_ClothRate.y * t - k * L - 0.7 * k * wAlong * s, sp, cp);
    float rip = ripple * sp;
    float ripL = 1.5 * ripple * sp / max(L, 0.001) - ripple * k * cp;
    float ripS = -ripple * 0.7 * k * wAlong * cp;
    float ripH = (ripL * along.y + ripS) / run;

    // the vertex: rippled, then turned about its hoist point, across first, then along
    float sx, cx, sa, ca;
    sincos(turnAcross, sx, cx);
    sincos(turnAlong, sa, ca);
    float3 r = vertex.xyz - hoist + across * rip;
    r = ClothTurn(ClothTurn(r, -level, sx, cx), across, sa, ca);
    vertex.xyz = hoist + r;

    // the normal: tilted by the ripple's slopes, turned as the vertex and by the bend
    float3 n = normal - dot(normal, across) * (ripL * float3(0.0, -1.0, 0.0) + ripH * level);
    sincos(turnAcross + bend, sx, cx);
    n = ClothTurn(ClothTurn(n, -level, sx, cx), across, sa, ca);
    normal = normalize(n);
}

#endif
