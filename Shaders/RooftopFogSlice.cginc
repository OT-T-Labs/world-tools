// COPY of RooftopFogSlice.cginc of Cyrus Appartment, made by Docs/Scene/port_weather.py: the walls that stand in the fog can
// come from a mask (SHADER_EDITS in that tool). Do not edit here.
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

// One Rooftop Fog slice, included twice by Rooftop Fog.shader (2026-10-31, merged slices): FOG_SLICE_FN names the function,
// FOG_SAMPLE(uv, k) samples _NoiseTex - tex2D for a slice the GPU draws (hardware derivatives), tex2Dgrad with the slice's
// footprint gx / gy times k for a slice evaluated along the ray inside the loop (no implicit derivatives there). No include
// guard on purpose.

// one slice at world point wp (r = distance from the stack centre in xz, restY = its rest height, frac = its slice
// fraction): its colour (Unity fog applied) and opacity, as it blends. eyeZ = its eye depth, sceneZ = the depth
// texture's, clipZ = its clip-space z (Unity fog), wn = its normal; gx / gy = the slice's xz footprint per pixel along
// screen x / y, for FOG_SAMPLE
float4 FOG_SLICE_FN(float3 wp, float r, float restY, float frac, float aboveX, float eyeZ, float sceneZ, float clipZ,
                    float3 wn, float2 gx, float2 gy)
{
    float3 view = wp - _WorldSpaceCameraPos;
    float dist = length(view);
    view /= max(dist, 1e-4);

    // ---- pattern: three octaves at different speeds, boiled by a slow domain warp, plus rolling banks
    // the offsets are added to the sample position, which moves a pattern the OTHER way: with +wind here the
    // main octave and the banks drifted upwind, against the rain, the breaks and the sky (2026-10-02, user:
    // the sky ran opposite to the fog). The sign makes the main octave, the detail and the banks flow downwind;
    // the second octave still runs against them (the churn)
    float2 wind = normalize(_WindDir.xz + float2(1e-4, 0.0)) * (-_Speed * _Time.y);
    // stacked slices sample different patterns - by their REST height: the undulated height (0.6 m x layer shift 3,
    // linear per 36 m triangle) shoved the pattern around at up to 0.6 m/s with a different speed in every triangle,
    // straight harsh seams where the fog seemed to speed up (2026-10-08, user)
    float2 base = wp.xz + restY * _LayerShift * float2(1.0, -0.62);
    // (FOGV_*: cost variants, Docs/Rendering/tools/fog_variants.py + probe set "fogv"; inert without a define.
    // FOG_BEHIND is set for the slices evaluated along the ray, so a variant can thin those alone)
    float2 uvW = (base - wind * 0.45) / (_Scale * 2.7);
  #if defined(FOGV_NOWARP) || (defined(FOG_BEHIND) && defined(FOGV_BEHIND_PLAIN))
    float2 warp = 0;
  #else
    float4 tW = FOG_SAMPLE(uvW, 1.0 / (_Scale * 2.7));
    float2 warp = (tW.ba - 0.5) * (_Warp * _Scale * 0.9);
  #endif
    float2 uv1 = (base + wind + warp) / _Scale;
    float2 uv2 = (base - wind * 1.6 + warp * 0.6) / (_Scale * 0.41);
    float2 uv3 = (base + wind * 2.4 - warp * 0.3) / (_Scale * 0.15);
    float2 uvB = (base + wind * 0.2 + 37.0) / _BankScale;
    float4 t1 = FOG_SAMPLE(uv1, 1.0 / _Scale);
    float4 t2 = FOG_SAMPLE(uv2, 1.0 / (_Scale * 0.41));
  #if defined(FOGV_NODETAIL) || (defined(FOG_BEHIND) && defined(FOGV_BEHIND_PLAIN))
    float4 t3 = 0.47;
  #else
    float4 t3 = FOG_SAMPLE(uv3, 1.0 / (_Scale * 0.15));
  #endif
  #if defined(FOGV_NOBANK)
    float4 tB = 0.51;
  #else
    float4 tB = FOG_SAMPLE(uvB, 1.0 / _BankScale);
  #endif
    float n = 0.5 + 0.55 * (t1.r - 0.51)
                  + 0.32 * (t2.g - 0.38)
                  + 0.50 * _Detail * (t3.b - 0.47);
    float bank = tB.r;
    float cov = saturate(_Coverage + (bank - 0.51) * _BankAmount - frac * _TopFade * 0.5);
    float pat = smoothstep(1.0 - cov - _Softness, 1.0 - cov + _Softness, n);

    // ---- slab opacity: path length through the layer, cut by opaque geometry inside it
    float vy = max(abs(view.y), 0.05);
    float path = min(_Thickness / vy, _Thickness * _Grazing);   // capped so grazing views keep the pattern
    float behind = 1e4;
    if (_UseDepth > 0.5 || _WallMaskRect.z > 0.0)
    {
        behind = max(sceneZ - eyeZ, 0.0) * (dist / max(eyeZ, 1e-3));   // ray length from the sheet to the geometry
        path = min(path, behind);
    }
  #if defined(FOGV_S3)
    path *= 5.0 / 3.0;                                          // candidate: three slices stand for the five
  #endif
    float a = 1.0 - exp(-_Density * (1.0 - frac * _TopFade * 0.6) * pat * path);
    // drifting breaks: one mask for every slice, so the whole sea opens and the lower city shows through
  #if defined(FOGV_NOBREAK)
    float brk = 0.0;
  #else
    float brk = _Break.y < 1.5 ? fogBreak(wp.xz) * _BreakClear : 0.0;
  #endif
    // closed fog is a closed deck from above (2026-10-01, user: "the bounds of the world poking through the fog"):
    // the slices alone leave gaps, and the deep tower faces and the city floor showed through them as flat pale
    // slabs; the bottom slice now closes wherever the sea is not broken open, soft where geometry stands in it
    if (_ClosedFloor > 0.0 && frac < 0.02 && aboveX > 0.5)
        a = max(a, _ClosedFloor * saturate(behind / _FloorSoft));
    a *= 1.0 - brk;

    if (_Fresnel > 0.0) a *= pow(saturate(abs(dot(normalize(wn), view))), _Fresnel);
    a *= 1.0 - smoothstep(_Radius - _EdgeFade, _Radius, r);
    a *= smoothstep(_NearFade * 0.35, _NearFade, dist);
    if (_ClipA1.w > 0.5 && all(wp > _ClipA0.xyz) && all(wp < _ClipA1.xyz)) a = 0.0;

    fixed4 col = lerp(_ColorBottom, _Color, aboveX);
    col.rgb *= 1.0 + _EdgeLight * 0.6 * (1.0 - pat);          // thin fringes catch the sky
    // lit from below by the streets 400 m down: a soft grid of light through the deck, stronger in the lower
    // slices and at the rims of the breaks where the light escapes
  #if !defined(FOGV_NOGLOW)
    if (_UnderGlow.a > 0.0)
  #else
    if (false)
  #endif
    {
        float g = cityStreetGlow(wp.xz, _UnderGlowWidth) * 0.75 + 0.25;
        float rim = brk * (1.0 - brk) * 4.0;
        col.rgb += _UnderGlow.rgb * _UnderGlow.a * g * (0.55 + 0.45 * (1.0 - frac)) * (1.0 + 0.8 * rim);
    }
    col.a = a * _Color.a;
    float2 fogZ = float2(clipZ, 0.0);
    UNITY_APPLY_FOG(fogZ, col);
    return col;
}
