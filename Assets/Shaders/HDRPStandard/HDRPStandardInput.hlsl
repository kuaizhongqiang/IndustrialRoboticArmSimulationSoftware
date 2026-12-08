#ifndef IRB_HDRP_STANDARD_INPUT_INCLUDED
#define IRB_HDRP_STANDARD_INPUT_INCLUDED

// Shared texture and parameter layout for the IRB HDRP-standard shader family.
//
// Texture conventions (HDRP Lit):
//   BaseMap   : RGB = base color (sRGB), A = opacity
//   MaskMap   : R = metallic, G = ambient occlusion, B = detail mask (reserved), A = smoothness
//   NormalMap : tangent-space normal
//
// Every variant includes this file so the channel packing and the constant buffer stay identical.
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/ImageBasedLighting.hlsl"

TEXTURE2D(_MaskMap);    SAMPLER(sampler_MaskMap);
TEXTURE2D(_NormalMap);  SAMPLER(sampler_NormalMap);
TEXTURECUBE(_CubeMap);  SAMPLER(sampler_CubeMap);

CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    half4 _BaseColor;
    half4 _CubeColor;
    half _Metallic;
    half _Smoothness;
    half _OcclusionStrength;
    half _NormalScale;
    half _CubeIntensity;
    half _CubeRotation;
    half _Transmission;
    half _ClearCoatMask;
    half _ClearCoatSmoothness;
    half _ThinFilmMask;
    half _ThinFilmThickness;
CBUFFER_END

half3 SampleStandardNormalTS(float2 uv, half scale)
{
    half4 packedNormal = SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uv);
    #if BUMP_SCALE_NOT_SUPPORTED
        return UnpackNormal(packedNormal);
    #else
        return UnpackNormalScale(packedNormal, scale);
    #endif
}

half3 RotateReflectionAroundUp(half3 directionWS, half angleRadians)
{
    half s, c;
    sincos(angleRadians, s, c);
    return half3(directionWS.x * c - directionWS.z * s,
                 directionWS.y,
                 directionWS.x * s + directionWS.z * c);
}

half3 SampleReflectionCubemap(half3 reflectVectorWS, half perceptualRoughness)
{
    half3 directionWS = RotateReflectionAroundUp(reflectVectorWS, radians(_CubeRotation));
    half mip = PerceptualRoughnessToMipmapLevel(perceptualRoughness);
    half3 radiance = SAMPLE_TEXTURECUBE_LOD(_CubeMap, sampler_CubeMap, directionWS, mip).rgb;
    return radiance * _CubeColor.rgb * _CubeIntensity;
}

// opacity: BaseMap.a * _BaseColor.a, matching HDRP Lit. Opaque variants ignore it.
void InitializeHDRPStandardSurface(float2 uv, out SurfaceData surfaceData, out half opacity)
{
    half4 baseSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv);
    half4 maskMap = SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, uv);

    opacity = saturate(baseSample.a * _BaseColor.a);

    surfaceData = (SurfaceData)0;
    surfaceData.alpha = 1.0h;
    // _Transmission suppresses diffuse so glass reads as transmitted light instead of frosted plastic.
    surfaceData.albedo = baseSample.rgb * _BaseColor.rgb * (1.0h - saturate(_Transmission));
    surfaceData.metallic = saturate(maskMap.r * _Metallic);
    surfaceData.specular = half3(0.0h, 0.0h, 0.0h);
    surfaceData.smoothness = saturate(maskMap.a * _Smoothness);
    surfaceData.occlusion = lerp(half(1.0), maskMap.g, _OcclusionStrength);
    surfaceData.normalTS = SampleStandardNormalTS(uv, _NormalScale);
    surfaceData.emission = half3(0.0h, 0.0h, 0.0h);
    surfaceData.clearCoatMask = saturate(_ClearCoatMask);
    surfaceData.clearCoatSmoothness = saturate(_ClearCoatSmoothness);
}

#endif
