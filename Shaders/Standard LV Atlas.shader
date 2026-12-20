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

Shader "OTT Labs/Standard LV Atlas"
{
    // Many materials in one, so a renderer needs one material slot. The atlas tool turns every source material (a
    // flat or textured OTT Labs/Standard LV or Bakery/Standard material of a renderer, or a row of a manifest) into a
    // row of _AtlasTable and its textures into slices of Texture2DArrays at their own size (A 512, B 1024, C 2048:
    // tiling and mips work as in the source); the mesh copy carries the row in the vertex colour's red channel (alpha
    // stays the vertex AO). Lighting = OTT Labs/Standard LV: VRC Light Volumes when probe-lit, Bakery MonoSH (the
    // non-linear L1 of BAKERY_SHNONLINEAR) when lightmapped, the door motion of DoorAnim.cginc.
    // _AtlasTable row i (RGBAFloat: half precision moves the wet rows' world-space bead lattice; Load(x, i)):
    //   0 albedo colour (linear, as the shader saw _Color)     1 emission (shader-side linear), w = 1 if the source was
    //   2 _MainTex scale / offset                                baked emissive (only those light Bakery's meta pass)
    //   3 metallic (shader-side; 1 with a map), smoothness (_Glossiness, or _GlossMapScale with a map), bump scale,
    //     occlusion strength
    //   4 class of albedo, metallic-gloss, normal, emission (-1 none, 0 A, 1 B, 2 C)     5 their slices
    //   6 occlusion class, occlusion slice, smoothness from albedo alpha, glossy reflections off
    //   7 x = 1: the source was Bakery/Standard: its meta pass (what Bakery bakes the bounce with) used Unity Standard's
    //     lightmapping albedo (diffuse after metallic + specular x roughness / 2); a surface shader's meta writes the raw
    //     albedo, so those rows get the Standard formula here (Standard LV rows keep the raw one)
    //     y = 1: the source had BAKERY_LMSPEC: lightmapped, the MonoSH lightmap's dominant direction adds a GGX
    //     highlight to the indirect specular as in Bakery.cginc's BakeryMonoSH (the sheen of LED strips on a glossy
    //     floor); probe-lit rows ignore it
    //   8..15 the wet layer and wear of an OTT Labs/Wet Metal source, in WetMetalParams order (WetMetalLayer.cginc);
    //     zero for the other rows. Only the _WET variant reads them (the wet material, on the renderers that have a Wet
    //     Metal row): rows with wetness and wear 0 skip the layer, so the dry rows of a wet renderer look as in the
    //     plain atlas. The values every Wet Metal material shares (noise, runner shape, rain rings, the dry boxes) are
    //     the wet material's own properties below.
    // Vertex colour green 0 = the mesh travels and carries its water along (a vehicle): the _WET layer runs in the
    // renderer's own frame (WetMetalRide, WetMetalLayer.cginc). Every other mesh has green 1.
    // Vertex colour blue = how much the model itself keeps the rain off the face (its generator casts the rain at the
    // model itself): the wetness is taken times 1 - blue, so blue 0 is wet in full. _VertexShelter 0 leaves blue
    // unread, every face as wet as its row (for meshes whose blue holds something else).
    // uv3 z, w = a picture that lies on a surface: its decal pull and its layer (AtlasVert). _DecalPullUV3 0 leaves
    // them unread (for meshes whose uv3 holds something else).
    Properties
    {
        [NoScaleOffset] _AtlasTable ("Material table", 2D) = "black" {}
        [NoScaleOffset] _AlbA ("Albedo 512", 2DArray) = "" {}
        [NoScaleOffset] _AlbB ("Albedo 1024", 2DArray) = "" {}
        [NoScaleOffset] _AlbC ("Albedo 2048", 2DArray) = "" {}
        [NoScaleOffset] _MetA ("Metallic-gloss 512", 2DArray) = "" {}
        [NoScaleOffset] _MetB ("Metallic-gloss 1024", 2DArray) = "" {}
        [NoScaleOffset] _MetC ("Metallic-gloss 2048", 2DArray) = "" {}
        [NoScaleOffset] _NrmA ("Normal 512", 2DArray) = "" {}
        [NoScaleOffset] _NrmB ("Normal 1024", 2DArray) = "" {}
        [NoScaleOffset] _NrmC ("Normal 2048", 2DArray) = "" {}
        [NoScaleOffset] _EmiA ("Emission 512", 2DArray) = "" {}
        [NoScaleOffset] _EmiB ("Emission 1024", 2DArray) = "" {}
        [NoScaleOffset] _EmiC ("Emission 2048", 2DArray) = "" {}
        [NoScaleOffset] _OccA ("Occlusion 512", 2DArray) = "" {}
        [NoScaleOffset] _OccB ("Occlusion 1024", 2DArray) = "" {}
        [NoScaleOffset] _OccC ("Occlusion 2048", 2DArray) = "" {}
        _VertexAO ("Vertex AO (vertex colour alpha)", Range(0, 1)) = 1.0
        [Toggle] _LightVolumes ("Use VRC Light Volumes", Float) = 1
        _LightVolumesBias ("Light Volumes bias (m along the normal)", Float) = 0
        _AlbedoGain ("Albedo gain (makes up for a dim sky light; 1 = none)", Range(0.25, 8)) = 1
        [ToggleUI] _DecalPullUV3 ("Decal pull from uv3 z and w (off: uv3 z and w are not read)", Float) = 1
        [Header(Wet layer of the Wet Metal rows)]
        [Toggle(_WET)] _Wet ("Wet Metal rows (texels 8 to 15)", Float) = 0
        [Toggle(_WETLITE)] _WetLite ("Wet layer in its light form (film and beads; no running drops, no rings)", Float) = 0
        _BeadGlint ("Beads' glint of the light volumes' light (0 = none)", Range(0, 8)) = 0
        _BeadGlintWidth ("Glint's least width in pixels (0 = as sharp as a lamp in a bead)", Range(0, 4)) = 1.5
        _BeadMirror ("How much a rain bead shows in the surface's reflection (0 = not at all, 1 = its whole normal and gloss)", Range(0, 1)) = 0.35
        [ToggleUI] _BeadRain ("Number of beads follows the rain (off = always the row's number)", Float) = 0
        [ToggleUI] _VertexShelter ("Rain shelter from the vertex colour's blue (off: blue is not read)", Float) = 1
        [NoScaleOffset] _WetNoise ("Detail Noise (the facade's)", 2D) = "gray" {}
        _RivDrop ("Runner Drop Radius (m)", Float) = 0.002
        _RivSpeed ("Runner Slide Speed (m per s)", Float) = 0.1
        _RivStick ("Runner Stick-Slip", Float) = 0.3
        _RivDry ("Runner Trail Stays Wet", Float) = 0.3
        _RivPorous ("Runner Porous", Float) = 0
        _RingCell ("Ring Cell (m)", Float) = 0.28
        _RingRate ("Ring Impact Rate", Float) = 1.0
        _RingLife ("Ring Life (s)", Float) = 0.5
        _RingSize ("Ring Radius (cells)", Float) = 0.42
        _Dry0Min ("Dry box 0 min", Vector) = (0, 0, 0, 0)
        _Dry0Max ("Dry box 0 max", Vector) = (0, 0, 0, 0)
        _Dry1Min ("Dry box 1 min", Vector) = (0, 0, 0, 0)
        _Dry1Max ("Dry box 1 max", Vector) = (0, 0, 0, 0)
        _Dry2Min ("Dry box 2 min", Vector) = (0, 0, 0, 0)
        _Dry2Max ("Dry box 2 max", Vector) = (0, 0, 0, 0)
        _Dry3Min ("Dry box 3 min", Vector) = (0, 0, 0, 0)
        _Dry3Max ("Dry box 3 max", Vector) = (0, 0, 0, 0)
        _Dry4Min ("Dry box 4 min", Vector) = (0, 0, 0, 0)
        _Dry4Max ("Dry box 4 max", Vector) = (0, 0, 0, 0)
        _Dry5Min ("Dry box 5 min", Vector) = (0, 0, 0, 0)
        _Dry5Max ("Dry box 5 max", Vector) = (0, 0, 0, 0)
        _Dry6Min ("Dry box 6 min", Vector) = (0, 0, 0, 0)
        _Dry6Max ("Dry box 6 max", Vector) = (0, 0, 0, 0)
        _Dry7Min ("Dry box 7 min", Vector) = (0, 0, 0, 0)
        _Dry7Max ("Dry box 7 max", Vector) = (0, 0, 0, 0)
        _Dry8Min ("Dry box 8 min", Vector) = (0, 0, 0, 0)
        _Dry8Max ("Dry box 8 max", Vector) = (0, 0, 0, 0)
        _Dry9Min ("Dry box 9 min", Vector) = (0, 0, 0, 0)
        _Dry9Max ("Dry box 9 max", Vector) = (0, 0, 0, 0)
        _Dry10Min ("Dry box 10 min", Vector) = (0, 0, 0, 0)
        _Dry10Max ("Dry box 10 max", Vector) = (0, 0, 0, 0)
        _DryVaultA ("Vault barrel: axis x, axis y, radius, springing y (radius 0 = off)", Vector) = (0, 0, 0, 0)
        _DryVaultB ("Vault barrel: gable z, gable z, springing angle, facets", Vector) = (0, 0, 0, 0)
        _WetTimeOverride ("Wet Time Override (0 = live)", Float) = 0
        [ToggleUI] _WetDebug ("Wet Debug View", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        LOD 300

        // depth prepass: the mesh's own depth first, so the forward pass shades each pixel once: big combined meshes
        // overdraw themselves 1.2-1.9x in draw order; +0.06 ms mean, up to 0.2 ms per eye in the widest views
        Pass
        {
            Name "ZPREPASS"
            ZWrite On ZTest LEqual ColorMask 0
            CGPROGRAM
            #pragma vertex vertZ
            #pragma multi_compile_instancing         // a row is the vertex colour, nothing per renderer: instanced draws work
            #pragma fragment fragZ
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "DoorAnim.cginc"
            struct v2fz { float4 pos : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            v2fz vertZ(appdata_full v)
            {
                v2fz o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                DoorAnimDeform(v.vertex, v.normal, v.tangent);
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }
            fixed4 fragZ(v2fz i) : SV_Target { return 0; }
            ENDCG
        }

        CGPROGRAM
        #pragma surface surf StandardLVAtlas fullforwardshadows addshadow vertex:AtlasVert exclude_path:deferred exclude_path:prepass nolppv
        #pragma multi_compile_instancing             // a row is the vertex colour, nothing per renderer: one mesh placed many times can draw instanced
        #pragma target 4.5
        #pragma shader_feature_local _WET
        #pragma shader_feature_local _WETLITE        // the wet layer's light form (WetMetalLayer.cginc)
        #include "StandardLVLighting.cginc"
        #include "DoorAnim.cginc"
        #ifdef _WET
            #include "WetMetalLayer.cginc"
        #endif

        half _VertexAO, _AlbedoGain;
        half _BeadGlint;        // the beads' glint of the light volumes' light (LightingStandardLVAtlas_GI)
        half _BeadMirror;       // how much of a bead's normal and gloss the reflection takes (wm_beadMirror)
        float _VertexShelter, _DecalPullUV3;   // 0: the vertex colour's blue, uv3 z and w are not read (AtlasVert)
        static half3 atlas_glint = half3(0.0, 0.0, 0.0);

        #if !defined(SHADER_TARGET_SURFACE_ANALYSIS)
        Texture2D _AtlasTable;
        // one sampler (the 1024 albedo array's: trilinear, repeat, its anisotropy) for every array
        UNITY_DECLARE_TEX2DARRAY(_AlbB);
        UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_AlbA); UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_AlbC);
        UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_MetA); UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_MetB); UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_MetC);
        UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_NrmA); UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_NrmB); UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_NrmC);
        UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_EmiA); UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_EmiB); UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_EmiC);
        UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_OccA); UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_OccB); UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_OccC);
        #endif

        // implicit derivatives (not SampleGrad, the slower gradient path): the atlas tool gives every triangle one row,
        // and a 2 x 2 quad, its helper pixels included, belongs to one triangle, so the class branches are uniform
        // inside it
        #define ATLAS_PICK(A, B, C, cls, slice, uv, c) \
            UNITY_BRANCH if ((cls) > 1.5) c = C.Sample(sampler_AlbB, float3(uv, slice)); \
            else if ((cls) > 0.5) c = B.Sample(sampler_AlbB, float3(uv, slice)); \
            else if ((cls) > -0.5) c = A.Sample(sampler_AlbB, float3(uv, slice));

        struct SurfaceOutputStandardLVA
        {
            fixed3 Albedo;
            float3 Normal;
            half3 Emission;
            half Metallic;
            half Smoothness;
            half Occlusion;
            fixed Alpha;
            half NoReflect;         // the source had _GLOSSYREFLECTIONS_OFF: ambient specular colour, no probe
            half LmSpec;            // the source had BAKERY_LMSPEC: lightmap specular when lightmapped
            half2 Glint;            // x = how much of a rain bead the pixel is, y = its glint's lobe
            float3 GlintNormal;     // the bead's normal in the world
        };

        inline SurfaceOutputStandardLV ToLV(SurfaceOutputStandardLVA s)
        {
            SurfaceOutputStandardLV o;
            o.Albedo = s.Albedo; o.Normal = s.Normal; o.Emission = s.Emission; o.Metallic = s.Metallic;
            o.Smoothness = s.Smoothness; o.Occlusion = s.Occlusion; o.Alpha = s.Alpha;
            return o;
        }

        inline half4 LightingStandardLVAtlas(SurfaceOutputStandardLVA s, float3 viewDir, UnityGI gi)
        {
            half4 c;
            UNITY_BRANCH if (any(gi.light.color)) c = LightingStandardLV(ToLV(s), viewDir, gi);
            else
            {
                // no realtime light on the pixel (its colour is 0: a world lit by its bakes and the volumes has realtime
                // lights only on some layers or for a moment), so BRDF1's light terms would be finite x 0: its indirect
                // part alone, as LightingStandard + BRDF1_Unity_PBS compute it (linear space, GGX)
                float3 n = normalize(s.Normal);
                half oneMinusReflectivity; half3 specColor;
                half3 diffColor = DiffuseAndSpecularFromMetallic(s.Albedo, s.Metallic, specColor, oneMinusReflectivity);
                float perceptualRoughness = SmoothnessToPerceptualRoughness(s.Smoothness);
                half nv = abs(dot(n, viewDir));
                float roughness = max(PerceptualRoughnessToRoughness(perceptualRoughness), 0.002);
                half surfaceReduction = 1.0 / (roughness * roughness + 1.0);
                half grazingTerm = saturate(s.Smoothness + (1 - oneMinusReflectivity));
                half3 color = diffColor * gi.indirect.diffuse + surfaceReduction * gi.indirect.specular * FresnelLerp(specColor, grazingTerm, nv);
                c = half4(color, s.Alpha);
            }
            c.rgb += atlas_glint;   // a rain bead's glint (LightingStandardLVAtlas_GI)
            return c;
        }

        inline void LightingStandardLVAtlas_GI(SurfaceOutputStandardLVA s, UnityGIInput data, inout UnityGI gi)
        {
            LightingStandardLV_GI(ToLV(s), data, gi);
        #if defined(_WET) && !defined(LIGHTMAP_ON)
            // a rain bead glints in the light the volumes hold where it sits (only on a bead's pixels; WetBeadGlint),
            // and shows its shape in the diffuse light where the surface's own normal is not the bead's (_BeadMirror under 1)
            atlas_glint = 0;
            UNITY_BRANCH if (s.Glint.x > 0.001 && _LightVolumes > 0.5 && LightVolumesEnabled() > 0.5)
            {
                float3 gL0, gL1r, gL1g, gL1b;
                float3 bn = normalize(s.GlintNormal);
                LightVolumeSHOffset(data.worldPos, gL0, gL1r, gL1g, gL1b, s.Normal * _LightVolumesBias);
                if (_BeadMirror < 0.999) gi.indirect.diffuse = max(LightVolumeEvaluate(bn, gL0, gL1r, gL1g, gL1b), 0.0) * s.Occlusion;
                float fres = 1.0 - saturate(dot(bn, data.worldViewDir));
                fres = lerp(0.04, 1.0, fres * fres * fres * fres * fres);
                atlas_glint = WetBeadGlint(bn, data.worldViewDir, gL1r, gL1g, gL1b, s.Glint.y) * (s.Glint.x * _BeadGlint * s.Occlusion * fres);
            }
        #endif
            if (s.NoReflect > 0.5) gi.indirect.specular = unity_IndirectSpecColor.rgb * s.Occlusion;   // as Unity Standard
        #if defined(LIGHTMAP_ON) && defined(DIRLIGHTMAP_COMBINED)
            // Bakery's lightmap specular for MonoSH (Bakery.cginc BakeryMonoSH with BAKERY_LMSPEC): a GGX lobe towards the
            // lightmap's dominant direction, scaled by the irradiance seen from there, on top of the probe's reflection
            UNITY_BRANCH if (s.LmSpec > 0.5)
            {
                float2 lmUV = data.lightmapUV.xy;
                float3 nL1 = UNITY_SAMPLE_TEX2D_SAMPLER(unity_LightmapInd, unity_Lightmap, lmUV).xyz * 2 - 1;
                float3 L0 = DecodeLightmap(UNITY_SAMPLE_TEX2D(unity_Lightmap, lmUV));
                half3 halfDir = Unity_SafeNormalize(normalize(nL1) + data.worldViewDir);
                half nh = saturate(dot(s.Normal, halfDir));
                half roughness = PerceptualRoughnessToRoughness(SmoothnessToPerceptualRoughness(s.Smoothness));
                float3 sh = L0 + (nL1.x * nL1.x + nL1.y * nL1.y + nL1.z * nL1.z) * L0 * 2;     // L0 + dominant . L1
                gi.indirect.specular += max(GGXTerm(nh, roughness) * sh, 0.0);
            }
        #endif
        }

        struct Input
        {
            float3 atl;             // uv0, table row
            float vao;              // vertex AO
        #ifdef _WET
            float4 faceUV;          // the kit's face frame for the wear: uv2 (metres across / up), uv3 (size)
            float2 ride;            // x: 1 on a mesh that carries its water along (vertex colour green 0, WetMetalRide)
                                    // y: how much of the rain reaches the face: 1 - the vertex colour's blue (1 with _VertexShelter 0)
            float3 worldPos;
            float3 worldNormal;
            INTERNAL_DATA
        #endif
        };

        void AtlasVert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            DoorAnimDeform(v.vertex, v.normal, v.tangent);
            // a picture that lies on a surface (a poster, a sticker) is drawn nearer the eye along the ray of sight, as
            // OTT Labs/Standard LV Cutout draws it with _DecalPull: the row's pull in uv3 z, its layer (1 on the surface,
            // 2 pasted over a 1) in uv3 w, both 0 on every other mesh (_DecalPullUV3 0: not read). The depth
            // prepass draws the mesh where it lies
            UNITY_BRANCH if (_DecalPullUV3 > 0.5 && v.texcoord3.z > 0.0 && v.texcoord3.w > 0.5)
            {
                float3 world = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz;
                float3 toEye = _WorldSpaceCameraPos - world;
                world += toEye * min(0.5, v.texcoord3.z * v.texcoord3.w * length(toEye));
                v.vertex.xyz = mul(unity_WorldToObject, float4(world, 1.0)).xyz;
            }
            o.atl = float3(v.texcoord.xy, floor(v.color.r * 255.0 + 0.5));
            o.vao = v.color.a;
        #ifdef _WET
            o.faceUV = float4(v.texcoord2.xy, v.texcoord3.xy);
            o.ride = float2(WetMetalRide(v.color), 1.0 - v.color.b * _VertexShelter);
        #endif
        }

        #if defined(SHADER_TARGET_SURFACE_ANALYSIS)
        // the surface analysis pass has no DX11 texture objects (2D arrays pass as cubemaps there): a stand-in that
        // reads the same inputs and writes the same outputs, so the generated passes carry them
        void surf(Input IN, inout SurfaceOutputStandardLVA o)
        {
            o.Albedo = IN.atl; o.Alpha = 1; o.Metallic = IN.vao; o.Smoothness = IN.vao; o.Normal = float3(0, 0, 1);
            o.Occlusion = IN.vao; o.Emission = IN.atl; o.NoReflect = 0; o.LmSpec = 0; o.Glint = 0; o.GlintNormal = float3(0, 1, 0);
        #ifdef _WET
            o.Albedo += IN.faceUV.xyz * IN.worldPos * IN.ride.x * IN.ride.y;
            o.Emission += WorldNormalVector(IN, float3(0, 0, 1));
        #endif
        }
        #else
        void surf(Input IN, inout SurfaceOutputStandardLVA o)
        {
            int row = (int)(IN.atl.z + 0.5);
            float4 cAlb = _AtlasTable.Load(int3(0, row, 0));
            float4 cEmi = _AtlasTable.Load(int3(1, row, 0));
            float4 st = _AtlasTable.Load(int3(2, row, 0));
            float4 mp = _AtlasTable.Load(int3(3, row, 0));
            float4 cls = _AtlasTable.Load(int3(4, row, 0));
            float4 slc = _AtlasTable.Load(int3(5, row, 0));
            float4 ex = _AtlasTable.Load(int3(6, row, 0));
            float4 fl = _AtlasTable.Load(int3(7, row, 0));
            float2 uv = IN.atl.xy * st.xy + st.zw;

            half4 alb = half4(1, 1, 1, 1);
            ATLAS_PICK(_AlbA, _AlbB, _AlbC, cls.x, slc.x, uv, alb)
            o.Albedo = alb.rgb * cAlb.rgb;
            o.Alpha = 1;
            o.Glint = 0; o.GlintNormal = float3(0, 1, 0);

            half4 mg = half4(1, 1, 1, 1);
            ATLAS_PICK(_MetA, _MetB, _MetC, cls.y, slc.y, uv, mg)
            o.Metallic = mg.r * mp.x;
            o.Smoothness = lerp(mg.a, alb.a, ex.z) * mp.y;

            o.Normal = float3(0, 0, 1);
            UNITY_BRANCH if (cls.z > -0.5)
            {
                half4 nm = half4(0.5, 0.5, 1, 0.5);
                ATLAS_PICK(_NrmA, _NrmB, _NrmC, cls.z, slc.z, uv, nm)
                o.Normal = UnpackScaleNormal(nm, mp.z);
            }

            half4 oc = half4(1, 1, 1, 1);
            ATLAS_PICK(_OccA, _OccB, _OccC, ex.x, ex.y, uv, oc)
            o.Occlusion = LerpOneTo(oc.g, mp.w) * LerpOneTo(IN.vao, _VertexAO);

            half4 em = half4(1, 1, 1, 1);
            UNITY_BRANCH if (dot(cEmi.rgb, 1) > 0)
            {
                ATLAS_PICK(_EmiA, _EmiB, _EmiC, cls.w, slc.w, uv, em)
            }
            o.Emission = em.rgb * cEmi.rgb;
            #ifdef _WET
            {
                // the Wet Metal rows: wear (every pass, META too) and the wet layer, as OTT Labs/Wet Metal draws them
                WetMetalParams wp = WetMetalRowParams(_AtlasTable.Load(int3(8, row, 0)), _AtlasTable.Load(int3(9, row, 0)),
                    _AtlasTable.Load(int3(10, row, 0)), _AtlasTable.Load(int3(11, row, 0)), _AtlasTable.Load(int3(12, row, 0)),
                    _AtlasTable.Load(int3(13, row, 0)), _AtlasTable.Load(int3(14, row, 0)), _AtlasTable.Load(int3(15, row, 0)));
                // a face its own model keeps the rain off is not wet (under a stand's roof, an underside, an inside);
                // its wear stays
                wp.wetness *= IN.ride.y;
                UNITY_BRANCH if (wp.wetness > 0.0 || wp.metalWear > 0.001)
                {
                    SurfaceOutputStandardLV lv = ToLV(o);
                    float3 wT = WorldNormalVector(IN, float3(1, 0, 0));
                    float3 wB = WorldNormalVector(IN, float3(0, 1, 0));
                    float3 gN = normalize(WorldNormalVector(IN, float3(0, 0, 1)));
                    wm_beadMirror = _BeadMirror;                     // how much of a bead the reflection shows (WetMetalLayer.cginc)
                    WetMetalLayer(lv, IN.worldPos, wT, wB, gN, IN.faceUV, wp, IN.ride.x);
                    o.Glint = wm_glint; o.GlintNormal = wm_glintN;   // where a bead is, for its glint
                    o.Albedo = lv.Albedo; o.Normal = lv.Normal; o.Emission = lv.Emission;
                    o.Metallic = lv.Metallic; o.Smoothness = lv.Smoothness; o.Occlusion = lv.Occlusion;
                }
            }
            #endif
            o.Albedo *= _AlbedoGain;
            #ifdef UNITY_PASS_META
                o.Emission *= cEmi.w;
                if (fl.x > 0.5)
                {
                    half3 specColor; half oneMinusReflectivity;
                    half3 diffColor = DiffuseAndSpecularFromMetallic(o.Albedo, o.Metallic, specColor, oneMinusReflectivity);
                    o.Albedo = diffColor + specColor * SmoothnessToRoughness(o.Smoothness) * 0.5;   // UnityLightmappingAlbedo
                }
            #endif
            o.NoReflect = ex.w;
            o.LmSpec = fl.y;                // a flag (> 0.5), not scaled by _AlbedoGain: a gain under 0.5 would switch it off
        }
        #endif
        ENDCG
    }
    FallBack "OTT Labs/Standard LV"
}
