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

Shader "OTT Labs/Rooftop Fog"
{
    // Moving fog layer, depth aware. A horizontal sheet (Unity Plane, scaled) or a closed mesh
    // that undulates in the vertex shader and shows drifting, turbulent fog: three noise octaves
    // scrolled at different speeds, a slow domain warp that makes the pattern boil instead of slide,
    // and very large, slowly rolling coverage "banks".
    //
    // Opacity is a slab model: the sheet stands for a fog layer of _Thickness metres, so the ray
    // path through it grows at grazing angles (dense towards the horizon, thin straight down) and,
    // with the depth texture, is cut where opaque geometry sits inside the slab - geometry just
    // behind the sheet stays visible and fades in with depth (fake volume, like Xiexe's depth-blended
    // fog in Floaty Island) and every intersection with walls, towers or floors is soft.
    // The depth texture needs a realtime directional light with shadows in the scene (VRChat:
    // "Depth Light", intensity 0.01, hard shadows, culling mask = an unused layer).
    // Fades at its rim and near the camera (crossing it never shows a slice); an optional dry world
    // box keeps a low mist sheet out of the interior; _Fresnel > 0 fades the silhouette of closed
    // meshes (puffs). Fog aware, LDR, stereo macros, target 3.0.
    //
    // Merged slices: a stack of N slices (uv0.x = slice fraction, slices from object y 0 to _SliceSpan) costs N blended
    // full-screen layers, and drawing a layer is about half of the fog's cost. With _Slices = N only the nearest slice
    // below and the nearest above the camera draw (the others collapse in the vertex shader); each walks the slices
    // behind it along its view ray, farthest first, with the same per-slice maths (the plane at the slice's rest height
    // plus the shared undulation, one refinement step), one depth read for all of them, their texture footprint from the
    // drawn slice's (parallel planes: the footprint scales with the distance along the ray), and composites them the way
    // the GPU would blend them. _Slices 0 = every slice draws itself.
    // Their lookups are tex2Dlod at the footprint's geometric-mean mip: tex2Dgrad runs at a fraction of the sample rate
    // and eats the saving (0.015 ms per eye), the mip choice changes nothing visible. Against every slice drawing (same-
    // frame A/B, 4 views): mean 0.15-0.27 of an 8-bit level, 0.23-0.54 % of pixels > 2 levels; the larger ones are cars
    // inside the sea (not in the depth texture, so the slices behind a car veil it as well). RTX 5090, 2160 x 2400
    // MSAA 4: -0.036 ms per eye mean over 11 views, up to -0.08..-0.15 looking down onto the sea or up into the wisps.
    // A slice that lies nearer to the camera's height than _SliceGap is cut by the near plane for every ray that is not
    // nearly level, so it draws itself alone and the nearest slices beyond _SliceGap paint the others (_SliceGap 0:
    // the nearest slices under and over the camera paint).
    // Which colour a slice shows, _Color seen from above or _ColorBottom seen from below, is taken slice by slice,
    // blended over 6 m of height round each slice, so nothing jumps while the camera rises through the stack;
    // _FOG_ABOVE_ONCE takes it once for the whole stack (the camera over its foot), for a stack the camera stays far
    // over or far under.
    //
    // Walls without a depth texture: with _WallMaskRect.z > 0 the walls that stand in the sheet come from a mask
    // (_WallMask: R the step that is safe, G B the two nearest buildings; _WallBoxes: the buildings' boxes). Its
    // answer goes where the depth texture's goes (sceneZ), so a slab ends at the wall and the slices behind the wall
    // are not drawn. _WallMaskRect.z 0 (the default) draws without a mask.

    Properties
    {
        _Color       ("Fog Colour (top, a = opacity)", Color) = (0.68, 0.72, 0.78, 0.85)
        _ColorBottom ("Fog Colour (underside)",        Color) = (0.42, 0.46, 0.54, 1)
        [Toggle(_FOG_ABOVE_ONCE)] _AboveOnce ("Top or Underside Colour Once for the Stack (the camera over its foot; off = slice by slice)", Float) = 0
        _EdgeLight   ("Bank Edge Brightening",         Range(0, 1)) = 0.2
        [NoScaleOffset] _NoiseTex ("Noise (RGBA, independent channels)", 2D) = "gray" {}
        [Header(Pattern)]
        _Scale     ("Noise Tile (m)",        Range(5, 400)) = 90
        _Coverage  ("Coverage",              Range(0, 1)) = 0.5
        _Softness  ("Softness",              Range(0.02, 0.6)) = 0.3
        _Detail    ("Fine Detail",           Range(0, 1)) = 0.5
        _BankScale ("Fog Bank Tile (m)",     Range(50, 3000)) = 600
        _BankAmount("Fog Bank Variation",    Range(0, 1)) = 0.35
        [Header(Stacked slices uv0.x is the slice fraction 0 bottom 1 top)]
        _LayerShift("Pattern Shift per m of Height", Range(0, 20)) = 3
        _TopFade   ("Thinning towards the Top Slice", Range(0, 1)) = 0
        [Header(Motion)]
        _Speed     ("Drift Speed (m/s)",     Range(0, 5)) = 0.8
        _WindDir   ("Wind Direction (x, z)", Vector) = (1, 0, 0.35, 0)
        _Warp      ("Turbulence",            Range(0, 1)) = 0.35
        _Wave      ("Undulation (m)",        Range(0, 3)) = 0.6
        [Header(Slab and depth)]
        _Thickness ("Layer Thickness (m)",   Range(0.2, 60)) = 10
        _Density   ("Density (1 per m)",     Range(0.01, 3)) = 0.25
        _Grazing   ("Grazing Path Limit (x thickness)", Range(1, 6)) = 3
        [Toggle] _UseDepth ("Depth Blend (needs depth texture)", Float) = 1
        _Fresnel   ("Silhouette Fade (closed meshes, 0 = sheet)", Range(0, 8)) = 0
        [Header(Extent)]
        _Radius    ("Sheet Radius (m)",      Range(10, 1000)) = 200
        _EdgeFade  ("Rim Fade (m)",          Range(1, 500)) = 80
        _NearFade  ("Camera Near Fade (m)",  Range(0.5, 50)) = 8
        _ClipA0    ("Dry Box Min (world)",   Vector) = (0, 0, 0, 0)
        _ClipA1    ("Dry Box Max (w enables)", Vector) = (0, 0, 0, 0)
        [Header(Breaks and city light from below via CityDepths cginc)]
        [NoScaleOffset] _BreakTex ("Break Noise (RainCloudNoise)", 2D) = "gray" {}
        _Break      ("Breaks (tile m, threshold, softness, drift m/s; threshold > 1 = none)", Vector) = (260, 2, 0.05, 1.5)
        _BreakWind  ("Break Wind (xz)", Vector) = (0.35, 0, 0.15, 0)
        _BreakClear ("Break Clearness", Range(0, 1)) = 1
        _ClosedFloor ("Closed Deck Opacity (bottom slice, seen from above)", Range(0, 1)) = 0
        _FloorSoft   ("Closed Deck Softness at Geometry (m)", Range(0.5, 30)) = 6
        _UnderGlow  ("City Light From Below (rgb, a = strength)", Color) = (0.3, 0.5, 0.48, 0)
        _UnderGlowWidth ("Street Glow Width (m)", Range(2, 60)) = 16
        [Header(Merged slices)]
        _Slices    ("Merged Slice Count (0 = every slice draws)", Float) = 0
        _SliceSpan ("Slice Span (object m, bottom to top slice)", Float) = 11
        _SliceGap  ("Slice Gap (m; a slice nearer the camera's height draws alone; 0 = the nearest slices paint)", Range(0, 1)) = 0.15
        [Header(Walls that stand in the fog without a depth texture)]
        [NoScaleOffset] _WallMask ("Wall Mask (R the step that is safe, G B the two nearest buildings; no blending)", 2D) = "black" {}
        [NoScaleOffset] _WallBoxes ("Wall Boxes (a column each: centre x z, half size x z; cos, sin, bottom, top)", 2D) = "black" {}
        _WallMaskRect ("Wall Mask Rect (x0, z0, 1 / width, 1 / depth; z 0 = no mask)", Vector) = (0, 0, 0, 0)
        _WallMaskRange ("Wall Mask Range (m at R = 1)", Float) = 128
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-10" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fog
            #pragma shader_feature_local _FOG_ABOVE_ONCE
            #include "UnityCG.cginc"
            #include "CityDepths.cginc"

            fixed4 _Color, _ColorBottom;
            sampler2D _NoiseTex;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            #include "DepthGate.cginc"        // _UdonDepthOff can switch the depth texture off
            float _Scale, _Coverage, _Softness, _Detail, _BankScale, _BankAmount, _LayerShift, _TopFade;
            float _Speed, _Warp, _Wave, _Thickness, _Density, _Grazing, _UseDepth, _Fresnel, _EdgeLight;
            float _Radius, _EdgeFade, _NearFade;
            float4 _WindDir, _ClipA0, _ClipA1;
            float _BreakClear, _UnderGlowWidth; fixed4 _UnderGlow;
            float _ClosedFloor, _FloorSoft;
            float _Slices, _SliceSpan;
            float _SliceGap;
            sampler2D _WallMask, _WallBoxes;
            float4 _WallMaskRect;
            float _WallMaskRange;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv     : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos   : SV_POSITION;
                float4 wp    : TEXCOORD0;   // xyz world position, w radial distance from the sheet centre
                float4 spos  : TEXCOORD1;   // screen position, z = eye depth of the fragment
                float3 wn    : TEXCOORD3;
                float2 above : TEXCOORD4;   // x: 1 = camera above the slice, 0 = below (_FOG_ABOVE_ONCE: the stack); y: slice fraction (uv0.x)
                float restY  : TEXCOORD5;   // world height before the undulation (the pattern's layer shift)
                float side   : TEXCOORD6;   // merged slices: -1 the drawn slice below the camera, +1 above
                float3 camWS : TEXCOORD7;   // the camera, for the wall walk
                UNITY_FOG_COORDS(2)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float pSin(float x) { return sin(frac(x * 0.15915494) * 6.2831853); }

            // the undulation at world xz: two short waves plus a long slow swell
            float FogWave(float2 xz, float t)
            {
                return (pSin(t * 0.35 + xz.x * 0.045) + 0.6 * pSin(t * 0.27 + xz.y * 0.06)
                      + 0.5 * pSin(t * 0.11 + (xz.x + xz.y) * 0.012)) * _Wave;
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.camWS = _WorldSpaceCameraPos;
                float3 wp = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz;
                float3 centre = float3(unity_ObjectToWorld._m03, unity_ObjectToWorld._m13, unity_ObjectToWorld._m23);
                float t = _Time.y;
                o.restY = wp.y;
                wp.y += FogWave(wp.xz, t);
                o.pos = UnityWorldToClipPos(wp);
                o.wp = float4(wp, distance(wp.xz, centre.xz));
                o.spos = ComputeScreenPos(o.pos);
                o.spos.z = -UnityWorldToViewPos(wp).z;                    // eye depth of the moved vertex
                o.wn = UnityObjectToWorldNormal(v.normal);
                // seen from above slice by slice (the camera over this slice, blended over 6 m of height), so the camera
                // can stand among the slices; with _FOG_ABOVE_ONCE once for the whole stack (the camera over its foot)
            #if defined(_FOG_ABOVE_ONCE)
                o.above = float2(step(centre.y, _WorldSpaceCameraPos.y), v.uv.x);
            #else
                o.above = float2(saturate((_WorldSpaceCameraPos.y - o.restY) / 6.0 + 0.5), v.uv.x);
            #endif
                UNITY_TRANSFER_FOG(o, o.pos);
                if (_Slices >= 2.0)
                {
                    // merged: only the nearest slice below (side -1) and above (+1) the camera draw, by rest heights
                    float N = _Slices;
                    float dY = unity_ObjectToWorld._m11 * _SliceSpan / (N - 1.0);
                    float k = round(v.uv.x * (N - 1.0));
                    // the slices that paint lie _SliceGap and more from the camera's height (the near plane cuts a
                    // nearer one for most rays, and then nothing would paint the slices beyond it); a nearer one draws
                    // itself alone (side 2)
                    float camK = (_WorldSpaceCameraPos.y - unity_ObjectToWorld._m13) / dY;
                    float epsK = _SliceGap / dY;
                    float kb = clamp(ceil(camK - epsK) - 1.0, -1.0, N - 1.0);
                    float ka = clamp(floor(camK + epsK) + 1.0, 0.0, N);
                    o.side = k == kb ? -1.0 : (k == ka ? 1.0 : (abs(k - camK) <= epsK ? 2.0 : 0.0));
                    if (o.side == 0.0) o.pos = float4(0.0, 0.0, -1.0, 1.0);   // the whole slice collapses
                }
                return o;
            }

            #define FOG_SLICE_FN FogSliceHW
            #define FOG_SAMPLE(uv, k) tex2D(_NoiseTex, uv)
            #include "RooftopFogSlice.cginc"
            #undef FOG_SLICE_FN
            #undef FOG_SAMPLE
            #define FOG_SLICE_FN FogSliceGrad
            #define FOG_BEHIND 1
            // full-rate lookups at the footprint's geometric-mean mip (explicit gradients sample at a fraction of the rate)
            float4 _NoiseTex_TexelSize;
            float FogLod(float2 a, float2 b) { return 0.5 * log2(max(length(a) * length(b), 1e-20)) + log2(_NoiseTex_TexelSize.z); }
            #define FOG_SAMPLE(uv, k) tex2Dlod(_NoiseTex, float4(uv, 0.0, FogLod(gx * (k), gy * (k))))
            #include "RooftopFogSlice.cginc"
            #undef FOG_SLICE_FN
            #undef FOG_SAMPLE

            // what the depth texture would say about the walls that stand in the sheet, without a depth texture.
            // One building against a ray (from cam along dir in the ground plane, climbing rise a metre): how far
            // along the ray enters one of its boxes, through a side, the top or the underside; 1e9 if it enters
            // none. A building is one box or a few in neighbouring columns (a negative top says: the next column is
            // this building's too). A camera inside a box is not cut by it; skip then says where the ray leaves it.
            float FogWallBox(float id, float3 cam, float2 dir, float rise, inout float skip)
            {
                float hit = 1e9;
                float r = abs(rise) < 1e-6 ? 1e-6 : rise;
                [loop] for (int k = 0; k < 8; k++)
                {
                    float u = (id + k + 0.5) / 256.0;
                    float4 b0 = tex2Dlod(_WallBoxes, float4(u, 0.25, 0.0, 0.0));   // centre x z, half size x z
                    float4 b1 = tex2Dlod(_WallBoxes, float4(u, 0.75, 0.0, 0.0));   // cos and sin of its turn, bottom, top
                    float2 o = cam.xz - b0.xy;
                    float2 lo = float2(o.x * b1.x - o.y * b1.y, o.x * b1.y + o.y * b1.x);
                    float2 ld = float2(dir.x * b1.x - dir.y * b1.y, dir.x * b1.y + dir.y * b1.x);
                    ld = float2(abs(ld.x) < 1e-6 ? 1e-6 : ld.x, abs(ld.y) < 1e-6 ? 1e-6 : ld.y);
                    float3 ta = float3((-b0.zw - lo) / ld, (b1.z - cam.y) / r);
                    float3 tb = float3((b0.zw - lo) / ld, (abs(b1.w) - cam.y) / r);
                    float3 tn = min(ta, tb), tf = max(ta, tb);
                    float t0 = max(tn.x, max(tn.y, tn.z)), t1 = min(tf.x, min(tf.y, tf.z));
                    if (t0 <= t1 && t1 > 0.0)
                    {
                        if (t0 > 0.0) hit = min(hit, t0); else skip = max(skip, t1 + 0.1);
                    }
                    if (b1.w >= 0.0) break;
                }
                return hit;
            }

            // the eye depth at which the view ray through wp meets the first of those walls, 1e9 if it meets none.
            // A walk from the camera in the ground plane: at every stop the mask names the two buildings that
            // are nearest (they are cut exactly, each once) and how far one may go on without meeting a third.
            // It ends when the wall found lies within that reach, behind the walker, or beyond the sheet.
            // (cam: the camera from the vertex stage, i.camWS: read here, its per-eye array makes the Direct3D
            // compiler fail on the VR variants)
            float FogWallDepth(float3 wp, float eyeZ, float3 cam)
            {
                float2 dir = wp.xz - cam.xz;
                float h = length(dir);
                if (h < 1e-3) return 1e9;
                dir /= h;
                float up = wp.y - cam.y;
                up = abs(up) < 1e-3 ? 1e-3 : up;
                float rise = up / h;
                // as far as the sheet's farthest slice lies along this ray, and the slab behind it
                float y0 = unity_ObjectToWorld._m13, y1 = y0 + unity_ObjectToWorld._m11 * _SliceSpan;
                float yFar = up > 0.0 ? y1 : y0;
                float tMax = h * max((yFar - cam.y) / up, 1.0) + _Thickness * _Grazing;
                float t = 0.0, best = 1e9, skip = 0.0, la = -1.0, lb = -1.0;
                [loop] for (int s = 0; s < 12; s++)
                {
                    float3 wm = tex2Dlod(_WallMask, float4((cam.xz + dir * t - _WallMaskRect.xy) * _WallMaskRect.zw, 0.0, 0.0)).rgb;
                    float2 id = floor(wm.gb * 255.0 + 0.5);
                    if (id.x != la && id.x != lb) { lb = la; la = id.x; best = min(best, FogWallBox(id.x, cam, dir, rise, skip)); }
                    if (id.y != la && id.y != lb) { lb = la; la = id.y; best = min(best, FogWallBox(id.y, cam, dir, rise, skip)); }
                    float safe = wm.r * _WallMaskRange;
                    if (best - t <= safe) break;
                    t = max(t + max(safe, 1.5), skip);
                    if (t >= best || t > tMax) break;
                }
                return best < 1e8 ? eyeZ * best / h : 1e9;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            #if defined(FOGV_FLAT)
                return fixed4(_Color.rgb, 0.3);                           // a plain veil: what blending the drawn slices costs
            #endif
            #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                float clipZ = i.fogCoord.x;
            #else
                float clipZ = 0.0;
            #endif
                float sceneZ = 1e9;
                if (_UseDepth > 0.5 && !DEPTH_OFF)
                    sceneZ = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(i.spos)));
                if (_WallMaskRect.z > 0.0)
                    sceneZ = min(sceneZ, FogWallDepth(i.wp.xyz, i.spos.z, i.camWS));
                fixed4 col = FogSliceHW(i.wp.xyz, i.wp.w, i.restY, i.above.y, i.above.x, i.spos.z, sceneZ, clipZ, i.wn, 0.0, 0.0);
            #if defined(FOGV_ONE)
                return col;                                                // the drawn slice alone, none behind it
            #endif
                [branch] if (_Slices < 2.0 || i.side > 1.5)             // a slice at the camera's height paints no other
                    return col;

                // ---- merged: the slices behind this one along the view ray, farthest first, then this one over them
                float N = _Slices;
                float3 cam = _WorldSpaceCameraPos;
                float3 centre = float3(unity_ObjectToWorld._m03, unity_ObjectToWorld._m13, unity_ObjectToWorld._m23);
                float dY = unity_ObjectToWorld._m11 * _SliceSpan / (N - 1.0);
                float k = round(i.above.y * (N - 1.0));
                float yc = centre.y + dY * k;                              // this slice's rest height
                float3 rd = normalize(i.wp.xyz - cam);
                float2 gcx = ddx(i.wp.xz), gcy = ddy(i.wp.xz);             // this slice's footprint (uniform flow)
                float t = _Time.y;
                float stepK = i.side < 0.0 ? 1.0 : -1.0;                   // below: from slice 0 up; above: from the top down
                float j = i.side < 0.0 ? 0.0 : N - 1.0;
                float ry = abs(rd.y) > 1e-5 ? rd.y : 1e-5;
                float4 acc = 0.0;                                          // premultiplied colour, coverage
                [loop] for (int s = 0; s < 16; s++)
                {
                    if (j * stepK >= k * stepK) break;                    // reached this slice
                    float Yj = centre.y + dY * j;
                    float frJ = j / (N - 1.0);
                #if defined(FOGV_S3)
                    float jWas = j;
                    j += stepK;
                    if (fmod(jWas, 2.0) > 0.5) continue;                  // every second slice behind the drawn one only
                #else
                    j += stepK;
                #endif
                    float tj = (Yj - cam.y) / ry;
                    float3 p = cam + rd * tj;
                    [unroll] for (int it = 0; it < 1; it++)                // onto the undulated surface
                    {
                        tj = (Yj + FogWave(p.xz, t) - cam.y) / ry;
                        p = cam + rd * tj;
                    }
                    if (tj <= 0.0) continue;                              // behind the camera
                    float eyeZ = -UnityWorldToViewPos(p).z;
                    if (eyeZ >= sceneZ || eyeZ >= _ProjectionParams.z) continue;   // hidden by the opaque scene / beyond the far clip
                    float sc = (Yj - cam.y) / (yc - cam.y);               // the footprint grows with the distance along the ray
                #if defined(_FOG_ABOVE_ONCE)
                    float aboveJ = i.above.x;
                #else
                    float aboveJ = saturate((cam.y - Yj) / 6.0 + 0.5);
                #endif
                    fixed4 f = FogSliceGrad(p, distance(p.xz, centre.xz), Yj, frJ, aboveJ, eyeZ, sceneZ,
                                            UnityWorldToClipPos(p).z, float3(0.0, 1.0, 0.0), gcx * sc, gcy * sc);
                    acc = acc * (1.0 - f.a) + float4(f.rgb * f.a, f.a);
                }
                acc = acc * (1.0 - col.a) + float4(col.rgb * col.a, col.a);
                return fixed4(acc.rgb / max(acc.a, 1e-6), acc.a);         // straight colour for the SrcAlpha blend
            }
            ENDCG
        }
    }
    Fallback Off
}
