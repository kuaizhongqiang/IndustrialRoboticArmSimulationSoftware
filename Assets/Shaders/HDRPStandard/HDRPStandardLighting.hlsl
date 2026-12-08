#ifndef IRB_HDRP_STANDARD_LIGHTING_INCLUDED
#define IRB_HDRP_STANDARD_LIGHTING_INCLUDED

#include "HDRPStandardInput.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

// Diffuse and specular are kept separate so transparent variants can premultiply the diffuse
// term while preserving highlights (Blend One OneMinusSrcAlpha).
struct HDRPStandardLighting
{
    half3 diffuse;
    half3 specular;
};

#if defined(_CLEARCOAT)
    #define HDRP_STANDARD_COAT_PARAMS , BRDFData coatBRDF, half coatMask, half coatAtten
    #define HDRP_STANDARD_COAT_ARGS , coatBRDF, coatMask, coatAtten
#else
    #define HDRP_STANDARD_COAT_PARAMS
    #define HDRP_STANDARD_COAT_ARGS
#endif

half3 SampleStandardEnvironment(half3 reflectVector, float3 positionWS, half perceptualRoughness, float2 normalizedScreenSpaceUV)
{
#if defined(_CUBEMAPREFLECTION)
    return SampleReflectionCubemap(reflectVector, perceptualRoughness);
#else
    return GlossyEnvironmentReflection(reflectVector, positionWS, perceptualRoughness, 1.0h,
                                       normalizedScreenSpaceUV UNITY_GDRP_INSTANCE_ARGUMENT);
#endif
}

void AddHDRPStandardLight(inout HDRPStandardLighting lighting, Light light, BRDFData brdfData
                          HDRP_STANDARD_COAT_PARAMS
                          , half3 normalWS, half3 viewDirectionWS)
{
    half3 radiance = light.color * (light.distanceAttenuation * light.shadowAttenuation);
    half NdotL = saturate(dot(normalWS, light.direction));

    half3 diffuseTerm = brdfData.diffuse
    #if defined(_CLEARCOAT)
        * coatAtten
    #endif
        ;
    lighting.diffuse += diffuseTerm * radiance * NdotL;

    #ifndef _SPECULARHIGHLIGHTS_OFF
    half3 specularTerm = brdfData.specular * DirectBRDFSpecular(brdfData, normalWS, light.direction, viewDirectionWS)
    #if defined(_CLEARCOAT)
        * coatAtten + kDielectricSpec.r * DirectBRDFSpecular(coatBRDF, normalWS, light.direction, viewDirectionWS) * coatMask
    #endif
        ;
    lighting.specular += specularTerm * radiance * NdotL;
    #endif
}

HDRPStandardLighting EvaluateHDRPStandardLighting(InputData inputData, SurfaceData surfaceData,
                                                  half4 shadowMask, AmbientOcclusionFactor aoFactor)
{
    HDRPStandardLighting lighting = (HDRPStandardLighting)0;

    BRDFData brdfData;
    InitializeBRDFData(surfaceData, brdfData);

    #if defined(_CLEARCOAT)
        BRDFData coatBRDF = CreateClearCoatBRDFData(surfaceData, brdfData);
        half coatMask = saturate(surfaceData.clearCoatMask);
    #endif

    half3 normalWS = inputData.normalWS;
    half3 viewDirectionWS = inputData.viewDirectionWS;
    half NoV = saturate(dot(normalWS, viewDirectionWS));
    half fresnelTerm = Pow4(1.0h - NoV);

    // Thin film sits in the clear coat when present, otherwise on the base specular.
    #if defined(_THINFILM)
        #if defined(_CLEARCOAT)
            half3 iridescence = saturate(EvalIridescence(1.0h, NoV, _ThinFilmThickness, coatBRDF.specular));
            coatBRDF.specular = lerp(coatBRDF.specular, iridescence, saturate(_ThinFilmMask));
        #else
            half3 iridescence = saturate(EvalIridescence(1.0h, NoV, _ThinFilmThickness, brdfData.specular));
            brdfData.specular = lerp(brdfData.specular, iridescence, saturate(_ThinFilmMask));
        #endif
    #endif

    uint meshRenderingLayers = GetMeshRenderingLayer();
    Light mainLight = GetMainLight(inputData, shadowMask, aoFactor);
    MixRealtimeAndBakedGI(mainLight, normalWS, inputData.bakedGI);

    // Indirect: ambient diffuse plus env specular from the cubemap or the reflection probe.
    half3 reflectVector = reflect(-viewDirectionWS, normalWS);
    half3 indirectSpecular = SampleStandardEnvironment(reflectVector, inputData.positionWS,
                                                       brdfData.perceptualRoughness,
                                                       inputData.normalizedScreenSpaceUV);

    lighting.diffuse = inputData.bakedGI * brdfData.diffuse;
    lighting.specular = indirectSpecular * EnvironmentBRDFSpecular(brdfData, fresnelTerm);

    #if defined(_CLEARCOAT)
        half3 coatIndirectSpecular = SampleStandardEnvironment(reflectVector, inputData.positionWS,
                                                               coatBRDF.perceptualRoughness,
                                                               inputData.normalizedScreenSpaceUV);
        half3 coatColor = EnvironmentBRDFClearCoat(coatBRDF, coatMask, coatIndirectSpecular, fresnelTerm);
        half coatFresnel = kDielectricSpec.x + kDielectricSpec.a * fresnelTerm;
        half coatAtten = saturate(1.0h - coatMask * coatFresnel);

        lighting.diffuse *= coatAtten;
        lighting.specular *= coatAtten;
        lighting.specular += coatColor;
    #endif

    half occlusion = aoFactor.indirectAmbientOcclusion;
    lighting.diffuse *= occlusion;
    lighting.specular *= occlusion;

    // Direct lights.
    #ifdef _LIGHT_LAYERS
    if (IsMatchingLightLayer(mainLight.layerMask, meshRenderingLayers))
    #endif
    {
        AddHDRPStandardLight(lighting, mainLight, brdfData HDRP_STANDARD_COAT_ARGS, normalWS, viewDirectionWS);
    }

    #if defined(_ADDITIONAL_LIGHTS)
    uint pixelLightCount = GetAdditionalLightsCount();

    #if USE_CLUSTERED_LIGHTING
    for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
    {
        FORWARD_PLUS_SUBTRACTIVE_LIGHT_CHECK

        Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor);
        #ifdef _LIGHT_LAYERS
        if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers))
        #endif
        {
            AddHDRPStandardLight(lighting, light, brdfData HDRP_STANDARD_COAT_ARGS, normalWS, viewDirectionWS);
        }
    }
    #endif

    LIGHT_LOOP_BEGIN(pixelLightCount)
        Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor);
        #ifdef _LIGHT_LAYERS
        if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers))
        #endif
        {
            AddHDRPStandardLight(lighting, light, brdfData HDRP_STANDARD_COAT_ARGS, normalWS, viewDirectionWS);
        }
    LIGHT_LOOP_END
    #endif

    #if defined(_ADDITIONAL_LIGHTS_VERTEX)
        lighting.diffuse += inputData.vertexLighting * brdfData.diffuse;
    #endif

    return lighting;
}

#endif
