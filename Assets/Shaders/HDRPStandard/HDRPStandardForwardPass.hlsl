#ifndef IRB_HDRP_STANDARD_FORWARD_PASS_INCLUDED
#define IRB_HDRP_STANDARD_FORWARD_PASS_INCLUDED

#include "HDRPStandardLighting.hlsl"
#if defined(LOD_FADE_CROSSFADE)
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#endif

struct Attributes
{
    float4 positionOS        : POSITION;
    float3 normalOS          : NORMAL;
    float4 tangentOS         : TANGENT;
    float2 texcoord          : TEXCOORD0;
    float2 staticLightmapUV  : TEXCOORD1;
    float2 dynamicLightmapUV : TEXCOORD2;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float2 uv                        : TEXCOORD0;
    float3 positionWS                : TEXCOORD1;
    half3 normalWS                   : TEXCOORD2;
    half4 tangentWS                  : TEXCOORD3;
    #if defined(_ADDITIONAL_LIGHTS_VERTEX)
        half4 fogFactorAndVertexLight : TEXCOORD4;
    #else
        half fogFactor                : TEXCOORD4;
    #endif
    #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
        float4 shadowCoord           : TEXCOORD5;
    #endif
    DECLARE_LIGHTMAP_OR_SH(staticLightmapUV, vertexSH, 6);
    #ifdef DYNAMICLIGHTMAP_ON
        float2 dynamicLightmapUV     : TEXCOORD7;
    #endif
    #if defined(REQUIRES_VERTEX_PROBE_SHADOW_MASK)
        half4 probeShadowMask        : TEXCOORD8;
    #endif
    float4 positionCS                : SV_POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

void InitializeHDRPStandardInputData(Varyings input, half3 normalTS, out InputData inputData)
{
    inputData = (InputData)0;

    inputData.positionWS = input.positionWS;

    float sgn = input.tangentWS.w;
    float3 bitangent = sgn * cross(input.normalWS.xyz, input.tangentWS.xyz);
    half3x3 tangentToWorld = half3x3(input.tangentWS.xyz, bitangent, input.normalWS.xyz);

    inputData.normalWS = NormalizeNormalPerPixel(TransformTangentToWorld(normalTS, tangentToWorld));
    inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

    #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
        inputData.shadowCoord = input.shadowCoord;
    #elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
        inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);
    #else
        inputData.shadowCoord = float4(0.0, 0.0, 0.0, 0.0);
    #endif

    #if defined(_ADDITIONAL_LIGHTS_VERTEX)
        inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogFactorAndVertexLight.x);
        inputData.vertexLighting = input.fogFactorAndVertexLight.yzw;
    #else
        inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogFactor);
    #endif

    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
    inputData.shadowMask = SAMPLE_SHADOWMASK(input.staticLightmapUV);

    #if defined(DYNAMICLIGHTMAP_ON)
        inputData.bakedGI = SAMPLE_GI(input.staticLightmapUV, input.dynamicLightmapUV, input.vertexSH, inputData.normalWS);
    #elif defined(USE_PROBE_SYSTEM) && !defined(LIGHTMAP_ON)
        #if defined(EVALUATE_SH_VERTEX)
            inputData.bakedGI = input.vertexSH;
            #if defined(REQUIRES_VERTEX_PROBE_SHADOW_MASK)
                inputData.shadowMask = input.probeShadowMask;
            #else
                inputData.shadowMask = 1.0;
            #endif
        #else
            inputData.bakedGI = SAMPLE_GI(inputData.positionWS, inputData.normalWS, inputData.normalizedScreenSpaceUV, inputData.shadowMask);
        #endif
    #else
        inputData.bakedGI = SAMPLE_GI(input.staticLightmapUV, input.vertexSH, inputData.normalWS);
    #endif
}

Varyings HDRPStandardVertex(Attributes input)
{
    Varyings output = (Varyings)0;

    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
    VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);

    output.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
    output.positionWS = vertexInput.positionWS;
    output.normalWS = normalInput.normalWS;

    real sign = input.tangentOS.w * GetOddNegativeScale();
    output.tangentWS = half4(normalInput.tangentWS.xyz, sign);

    half fogFactor = 0.0h;
    #if !defined(_FOG_FRAGMENT)
        fogFactor = ComputeFogFactor(vertexInput.positionCS.z);
    #endif

    #if defined(_ADDITIONAL_LIGHTS_VERTEX)
        half3 vertexLight = VertexLighting(vertexInput.positionWS, normalInput.normalWS);
        output.fogFactorAndVertexLight = half4(fogFactor, vertexLight);
    #else
        output.fogFactor = fogFactor;
    #endif

    OUTPUT_LIGHTMAP_UV(input.staticLightmapUV, unity_LightmapST, output.staticLightmapUV);
    #ifdef DYNAMICLIGHTMAP_ON
        output.dynamicLightmapUV = input.dynamicLightmapUV.xy * unity_DynamicLightmapST.xy + unity_DynamicLightmapST.zw;
    #endif
    #if defined(USE_PROBE_SYSTEM) && defined(EVALUATE_SH_VERTEX) && !defined(LIGHTMAP_ON)
        // Vertex SH is sampled below, once positionCS is known.
    #else
        OUTPUT_SH(output.normalWS, output.vertexSH);
    #endif

    #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
        output.shadowCoord = GetShadowCoord(vertexInput);
    #endif

    output.positionCS = vertexInput.positionCS;

    #if defined(USE_PROBE_SYSTEM) && defined(EVALUATE_SH_VERTEX) && !defined(LIGHTMAP_ON)
        float2 positionSS = GetNormalizedScreenSpaceUV(output.positionCS);
        #if defined(REQUIRES_VERTEX_PROBE_SHADOW_MASK)
            output.vertexSH = SampleAdaptiveProbeSystem(vertexInput.positionWS, normalInput.normalWS, positionSS, output.probeShadowMask);
        #else
            float4 unusedShadowMask;
            output.vertexSH = SampleAdaptiveProbeSystem(vertexInput.positionWS, normalInput.normalWS, positionSS, unusedShadowMask);
        #endif
    #endif

    return output;
}

#endif
