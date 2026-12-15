// A surface material's textures from the atlas arrays (keyword _ATLAS_SLICE; CitySurfaces.cs sets the arrays and the
// slices). The grey box's surfaces use the same pieces as the props' atlas: their materials read those slices, so a
// piece ships once. _AtlasSlice: x the albedo slice, y the metal-gloss slice, z the normal slice (y or z below 0: none,
// read as white metal-gloss and a flat normal). The three arrays are read through the albedo array's sampler. The
// normal slices are stored as Unity's DXT5 normal maps (x in alpha, y in green), which UnpackScaleNormal reads.
// Included by StandardLV.cginc and OTT Labs/Wet Facade (port_wet.py SHADER_EDITS).

#ifndef OTT_ATLAS_SLICE_INCLUDED
#define OTT_ATLAS_SLICE_INCLUDED

UNITY_DECLARE_TEX2DARRAY(_SliceAlb);
UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_SliceMS);
UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_SliceNrm);
float4 _AtlasSlice;

half4 AtlasSliceAlbedo(float2 uv)
{
    return UNITY_SAMPLE_TEX2DARRAY(_SliceAlb, float3(uv, _AtlasSlice.x));
}

half4 AtlasSliceMetalGloss(float2 uv)
{
    if (_AtlasSlice.y < 0.0) return half4(1, 1, 1, 1);
    return UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_SliceMS, _SliceAlb, float3(uv, _AtlasSlice.y));
}

half4 AtlasSliceNormal(float2 uv)
{
    if (_AtlasSlice.z < 0.0) return half4(1, 0.5, 1, 0.5);
    return UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_SliceNrm, _SliceAlb, float3(uv, _AtlasSlice.z));
}

#if defined(UNITY_STANDARD_CORE_INCLUDED)
// the Standard core's FragmentCommonData from the slices, as its MetallicSetup and PerPixelWorldNormal make it with
// _METALLICGLOSSMAP and _NORMALMAP
FragmentCommonData AtlasSliceSetup(float4 i_tex, float3 i_eyeVec, float4 tangentToWorld[3], float3 i_posWorld)
{
    half4 alb = AtlasSliceAlbedo(i_tex.xy);
    half4 mg = AtlasSliceMetalGloss(i_tex.xy);
    FragmentCommonData o = (FragmentCommonData)0;
    half oneMinusReflectivity;
    half3 specColor;
    o.diffColor = DiffuseAndSpecularFromMetallic(_Color.rgb * alb.rgb, mg.r, /*out*/ specColor, /*out*/ oneMinusReflectivity);
    o.specColor = specColor;
    o.oneMinusReflectivity = oneMinusReflectivity;
    o.smoothness = mg.a * _GlossMapScale;
    half3 n = UnpackScaleNormal(AtlasSliceNormal(i_tex.xy), _BumpScale);
    o.normalWorld = NormalizePerPixelNormal(tangentToWorld[0].xyz * n.x + tangentToWorld[1].xyz * n.y + tangentToWorld[2].xyz * n.z);
    o.eyeVec = NormalizePerPixelNormal(i_eyeVec);
    o.posWorld = i_posWorld;
    o.alpha = 1;
    return o;
}
#endif

#endif
