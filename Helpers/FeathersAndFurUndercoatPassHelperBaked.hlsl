#pragma once

#include "FeathersAndFurCommonHelperBaked.hlsl"
#include "FeathersAndFurLightingHelperBaked.hlsl"
#include "FeathersAndFurForkHelperBaked.hlsl"

//Structs ------------------------------------------------------------------------------------------

struct BaseVertexInput
{
    float3 position : POSITION;
    float2 uv : TEXCOORD0;
    float3 normal : NORMAL;
    float4 tangent : TANGENT;
    // Note(Torvid): parameters here now mean different things depending on if it's cards or not
    float2 uv1 : TEXCOORD1; // feather uv
    float2 uv2 : TEXCOORD2; // selfShadowDensity, flipbookFrame
    float2 uv3 : TEXCOORD3; // cardAtlasUV
    // Note(Torvid): color decides whether it's cards ot not
    float4 color : COLOR0;

    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct BasePixelInput
{
    float4 rasterPosition : SV_POSITION;
    float2 uv : TEXCOORD0;
    float3 worldPosition : TEXCOORD1;
    float3 worldNormal : TEXCOORD2;
    float4 worldTangent : TEXCOORD3;
    // Note(Torvid): whether it's card or not
    float isCard : TEXCOORD4;
    
    // Note(Torvid): Data that was extracted from the geometry shader and baked down to mesh data
    float3 relativePositionToOccludingUnitSphere : TEXCOORD5;
    nointerpolation float2 baseUv : TEXCOORD6;
    nointerpolation float4 worldTangent_coat : TEXCOORD7;
    nointerpolation uint flipbookFrame : TEXCOORD8;
    nointerpolation float selfShadowDensity : TEXCOORD9;
    float2 cardAtlasUv : TEXCOORD10;
    
    UNITY_VERTEX_OUTPUT_STEREO
};

//Shader Functions ---------------------------------------------------------------------------------

BasePixelInput BaseVertexShader(BaseVertexInput input)
{
    BasePixelInput output = (BasePixelInput)0;

    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_INITIALIZE_OUTPUT(BasePixelInput, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
    
    output.uv = input.uv1;
    
    // Note(Torvid): Figure out if it's a card or not
    output.isCard = 0;
    if(input.color.r ==0 && input.color.g == 0 && input.color.b ==1 && input.color.a ==1)
        output.isCard = 1;

    output.worldPosition = mul(unity_ObjectToWorld, float4(input.position, 1.0));
    output.rasterPosition = UnityWorldToClipPos(output.worldPosition);

    output.worldNormal = UnityObjectToWorldNormal(input.normal);
    // Note(Torvid): If card, write out the data differently!
    if(output.isCard)
    {
        output.uv = input.uv;
        output.baseUv = input.uv1;
        output.cardAtlasUv = input.uv;
        output.flipbookFrame = input.uv2.y;
        output.selfShadowDensity = input.uv2.x;
        output.relativePositionToOccludingUnitSphere = input.normal;
        
        float2 clothingMask = GetClothingMask(output.baseUv);
        if(clothingMask.x < 0.01)
            output.rasterPosition = 1.0f / 0.0f; // YEET
    }
    output.worldTangent.xyz = UnityObjectToWorldDir(input.tangent.xyz);
    output.worldTangent.w = input.tangent.w;
    output.worldTangent_coat = output.worldTangent;
    
    return output;
}

// Note(Torvid): Copied over helper function
//transform the UVs to sample a given texture in the atlas
float2 GetCardTextureAtlasUv(float2 baseUv, uint textureIndex)
{
    //if the texture atlas dosn't have multiple textures in it, just return the original UV
    if (_CardAtlasTextureCount <= 1)
    {
        return baseUv;
    }
    
    textureIndex = min(textureIndex, _CardAtlasTextureCount - 1); //shouldn't be necessary, but just in case

    uint texturesPerRow = clamp(_CardAtlasTexturesPerRow, 1, _CardAtlasTextureCount);
    uint texturesPerColumn = (_CardAtlasTextureCount + texturesPerRow - 1) / texturesPerRow; //round up

    uint2 atlasTextureCoordinate = uint2(textureIndex % texturesPerRow, textureIndex / texturesPerRow);
    return (baseUv + atlasTextureCoordinate) / float2(texturesPerRow, texturesPerColumn);
}

// Note(Torvid): Copied over helper function
//apply the card detail color to the base coat color using one of a variety of blend modes
float3 BlendCardColor(float3 baseColor, float4 detailColor, uint blendMode)
{
    float3 compositedColor = baseColor;

    switch (blendMode)
    {
        case 0: //off
            compositedColor = baseColor;
            break;

        case 1: //override
            compositedColor = detailColor.rgb;
            break;

        case 2: //additive
            compositedColor = baseColor + detailColor.rgb;
            break;

        case 3: //subtractive
            compositedColor = baseColor - detailColor.rgb;
            break;

        case 4: //tint
            compositedColor = baseColor * detailColor.rgb;
            break;

        case 5: //alpha
            compositedColor = lerp(baseColor, detailColor.rgb, detailColor.a);
            break;

        case 6: //premultiplied alpha
            compositedColor = (baseColor * saturate(1.0 - detailColor.a)) + detailColor.rgb;
            break;
    }

    return compositedColor; //clamped to the valid range outside of this function
}

// Note(Torvid): Copied over helper function
//apply the card detail material parameter to the base coat material parameter using one of a variety of blend modes
float BlendCardMaterialParameter(float baseValue, float detailValue, uint blendMode, float2 alphas)
{
    float compositedValue = baseValue;
    
    switch (blendMode)
    {
        case 0: //off
            compositedValue = baseValue;
            break;

        case 1: //override
            compositedValue = detailValue;
            break;

        case 2: //additive
            compositedValue = baseValue + detailValue;
            break;

        case 3: //subtractive
            compositedValue = baseValue - detailValue;
            break;

        case 4: //multiply
            compositedValue = baseValue * detailValue;
            break;

        case 5: //screen
            compositedValue = baseValue + detailValue - (detailValue * baseValue);
            break;

        case 6: //min
            compositedValue = min(baseValue, detailValue);
            break;

        case 7: //max
            compositedValue = max(baseValue, detailValue);
            break;

        case 8: //albedo alpha
            compositedValue = lerp(baseValue, detailValue, alphas.x);
            break;

        case 9: //emissive alpha
            compositedValue = lerp(baseValue, detailValue, alphas.y);
            break;
    }

    return saturate(compositedValue);
}

// Note(Torvid): Ran out of samplers, hacking it with this
SamplerState my_Trilinear_Aniso8_Clamp_sampler;

float4 BasePixelShader(BasePixelInput input, bool isFrontFace : SV_IsFrontFace) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    
    float fadeFactor = GetFadeFactor(input.worldPosition);
    // Note(Torvid): Copied the feather pixel shader into here, similar concept to how the shadow pass already worked.
    if(input.isCard)
    {
        //float2 cardAtlasUv = GetCardTextureAtlasUv(input.uv, input.flipbookFrame);
        float2 cardAtlasUv = input.cardAtlasUv;//GetCardTextureAtlasUv(input.uv, input.flipbookFrame);
        //return float4(cardAtlasUv,0,1);
        //the the distance fadeout ammount for this card

    #ifdef BASE_LIGHTING_PASS //only do the cutout on the base pass, otherwise we can just test if the depth is the same as the base pass
        float2 cardOpacityUv = _CardCutoutTextureAtlasEnabled ? cardAtlasUv : input.uv;
        float cardOpacity = _CardCutoutTexture.Sample(my_Trilinear_Aniso8_Clamp_sampler, TRANSFORM_TEX(cardOpacityUv, _CardCutoutTexture)).a;

        float ditherValue = BayerDither16(input.rasterPosition.xy);

        if ((cardOpacity < _CardCutoutThreshold) || (fadeFactor < ditherValue))
        {
            discard;
        }
    #endif

        //sample all the textures

        //sample albedo textures

        float3 baseAlbedo = 0.0;
        [branch]
        if (_CardAlbedoBlendMode != 1) //if the base albedo is used
        {
            baseAlbedo = _CoatAlbedoTexture.SampleLevel(my_Trilinear_Aniso8_Clamp_sampler, TRANSFORM_TEX(input.baseUv, _CoatAlbedoTexture), 0.0).rgb;
        }

        float4 detailAlbedo = 0.0;
        [branch]
        if (_CardAlbedoBlendMode != 0) //if the detail texture is used
        {
            float2 cardAlbedoUv = _CardAlbedoTextureAtlasEnabled ? cardAtlasUv : input.uv;
            detailAlbedo = _CardAlbedoTexture.Sample(my_Trilinear_Aniso8_Clamp_sampler, TRANSFORM_TEX(cardAlbedoUv, _CardAlbedoTexture));
        }

        //sample emission textures

        float3 baseEmission = 0.0;
        [branch]
        if (_CardEmissionBlendMode != 1)
        {
            baseEmission = _CoatEmissionTexture.SampleLevel(my_Trilinear_Aniso8_Clamp_sampler, TRANSFORM_TEX(input.baseUv, _CoatEmissionTexture), 0.0).rgb;
        }

        float4 detailEmission = 0.0;
        [branch]
        if (_CardEmissionBlendMode != 0)
        {
            float2 cardEmissionUv = _CardEmissionTextureAtlasEnabled ? cardAtlasUv : input.uv;
            detailEmission = _CardEmissionTexture.Sample(my_Trilinear_Aniso8_Clamp_sampler, TRANSFORM_TEX(cardEmissionUv, _CardEmissionTexture));
        }

        //sample material paramter textures

        float4 baseMaterialParameters = 0.0;
        [branch]
        if (_CardRoughnessBlendMode != 1
            || _CardReflectivenessBlendMode != 1
            || _CardIridescentThicknessBlendMode != 1
            || _CardAmbientOcclusionBlendMode != 1) //if any of these blend modes is not a full override
        {
            baseMaterialParameters = _CoatMaterialParametersTexture.SampleLevel(my_Trilinear_Aniso8_Clamp_sampler, TRANSFORM_TEX(input.baseUv, _CoatMaterialParametersTexture), 0.0);
        }

        float4 detailMaterialParameters = 0.0;
        [branch]
        if (_CardRoughnessBlendMode != 0
            || _CardReflectivenessBlendMode != 0
            || _CardIridescentThicknessBlendMode != 0
            || _CardAmbientOcclusionBlendMode != 0) //if the detail texture is used
        {
            float2 cardMaterialParametersUv = _CardMaterialParametersTextureAtlasEnabled ? cardAtlasUv : input.uv;
            detailMaterialParameters = _CardMaterialParametersTexture.Sample(my_Trilinear_Aniso8_Clamp_sampler, TRANSFORM_TEX(cardMaterialParametersUv, _CardMaterialParametersTexture));
        }

        //sample additional material parameter textures

        float4 additionalMaterialParameters = _CoatAdditionalMaterialParametersTexture.SampleLevel(my_Trilinear_Aniso8_Clamp_sampler, TRANSFORM_TEX(input.baseUv, _CoatAdditionalMaterialParametersTexture),0.0);
        
        //sample normal and anisotropy maps

        float2 cardNormalUv = _CardNormalTextureAtlasEnabled ? cardAtlasUv : input.uv;
        float4 normalMap = _CardNormalTexture.Sample(sampler_CardNormalTexture, TRANSFORM_TEX(cardNormalUv, _CardNormalTexture));

        float2 cardAnisotropyUv = _CardAnisotropyTextureAtlasEnabled ? cardAtlasUv : input.uv;
        float4 anisotropyMap = _CardAnisotropyTexture.Sample(sampler_CardAnisotropyTexture, TRANSFORM_TEX(cardAnisotropyUv, _CardAnisotropyTexture));
        if (all(anisotropyMap == 0.0))
        {
            //the anisotropy map value should only be 0 in all channels if it is the default texture, so override the default with something more appropriate
            anisotropyMap = float4(0.5, 1.0, 0.0, 1.0);
        }

        //process all the material inputs

        //tint and blend albedo

        baseAlbedo *= _CoatAlbedoTint.rgb;
        detailAlbedo *= _CardAlbedoTint;
        float3 albedo = saturate(BlendCardColor(baseAlbedo, detailAlbedo, _CardAlbedoBlendMode));
        
        albedo = ForkColorAdjust(albedo);
        //tint and blend emission
        
#ifdef BASE_LIGHTING_PASS
        baseEmission *= _CoatEmissionTint;
        detailEmission *= _CardEmissionTint;
        float3 emission = max(0.0, BlendCardColor(baseEmission, detailEmission, _CardEmissionBlendMode));
        emission = ForkColorAdjust(emission);
        
        #ifdef _PURPZIE_GRYPHON_AUDIOLINK_ON
            emission += PurpzieGryphonAudiolinkEmission(input.baseUv, albedo);
        #endif
#else
        float3 emission = 0;
#endif
        //remap and blend material parameters

        float2 materialBlendAlphas = float2(detailAlbedo.a, detailEmission.a);

        float baseReflectiveness = saturate(lerp(_CoatReflectivenessMin, _CoatReflectivenessMax, baseMaterialParameters.r));
        float detailReflectiveness = saturate(lerp(_CardReflectivenessMin, _CardReflectivenessMax, detailMaterialParameters.r));
        float reflectiveness = BlendCardMaterialParameter(baseReflectiveness, detailReflectiveness, _CardReflectivenessBlendMode, materialBlendAlphas);

        float baseRoughness = saturate(lerp(_CoatRoughnessMin, _CoatRoughnessMax, baseMaterialParameters.g));
        float detailRoughness = saturate(lerp(_CardRoughnessMin, _CardRoughnessMax, detailMaterialParameters.g));
        float roughness = BlendCardMaterialParameter(baseRoughness, detailRoughness, _CardRoughnessBlendMode, materialBlendAlphas);
        roughness = PerceptualRoughnessToRoughness(roughness);

        float baseIridescentThickness = saturate(lerp(_CoatIridescentThicknessMin, _CoatIridescentThicknessMax, baseMaterialParameters.b));
        float detailIridescentThickness = saturate(lerp(_CardIridescentThicknessMin, _CardIridescentThicknessMax, detailMaterialParameters.b));
        float iridescentThickness = BlendCardMaterialParameter(baseIridescentThickness, detailIridescentThickness, _CardIridescentThicknessBlendMode, materialBlendAlphas);

        float baseAmbientOcclusion = saturate(lerp(_CoatAmbientOcclusionMin, _CoatAmbientOcclusionMax, baseMaterialParameters.a));
        float detailAmbientOcclusion = saturate(lerp(_CardAmbientOcclusionMin, _CardAmbientOcclusionMax, detailMaterialParameters.a));
        float ambientOcclusion = BlendCardMaterialParameter(baseAmbientOcclusion, detailAmbientOcclusion, _CardAmbientOcclusionBlendMode, materialBlendAlphas);

        //remap additional material parameters

        float furness = saturate(lerp(_CoatFurnessMin, _CoatFurnessMax, additionalMaterialParameters.r));
        float selfShadowStrength = saturate(lerp(_CoatSelfShadowMaskMin, _CoatSelfShadowMaskMax, additionalMaterialParameters.b));
        float ambientTransmissionOcclusion = saturate(lerp(_CoatAmbientTransmissionOcclusionMin, _CoatAmbientTransmissionOcclusionMax, additionalMaterialParameters.a));

        //calculate tangent space

        float3 worldNormal = normalize(cross(ddy(input.worldPosition), ddx(input.worldPosition)));
        float3 worldBitangent = cross(worldNormal, input.worldTangent.xyz) * input.worldTangent.w * unity_WorldTransformParams.w;
        worldBitangent = isFrontFace ? worldBitangent : -worldBitangent;
        
        LightingSurface surface = GetLightingSurface(worldNormal,
                                                     input.worldTangent.xyz,
                                                     worldBitangent,
                                                     normalMap,
                                                     _CardNormalStrength,
                                                     anisotropyMap,
                                                     _CardAnisotropyFlattenFurTangents,
                                                     _CardAnisotropyStrength,
                                                     _CardNormalFurInfluence);
        
        //calculate self shadowing parameters
        float2 selfShadowParams = HairGetSelfShadowTerms(input.uv.y,
                                                         input.selfShadowDensity * selfShadowStrength * fadeFactor,
                                                         input.relativePositionToOccludingUnitSphere);
        float3 selfShadowNormal = UnityObjectToWorldNormal(input.relativePositionToOccludingUnitSphere);
        
        //return float4(input.relativePositionToOccludingUnitSphere, 1);
        
        //evaluate the material

        float3 lighting = GetFullLightingModel(input.worldPosition,
                                               surface.normal,
                                               surface.anisotropyStrength,
                                               surface.anisotropyTangent,
                                               surface.anisotropyBitangent,
                                               surface.hairTangent,
                                               albedo,
                                               emission,
                                               roughness,
                                               reflectiveness,
                                               iridescentThickness,
                                               ambientOcclusion,
                                               furness,
                                               selfShadowParams,
                                               selfShadowNormal,
                                               ambientTransmissionOcclusion,
                                               _CoatFurRootNormalDiffuseInfluence);

        return float4(lighting, 1.0);
    }
    else
    {
        //get cutout parameters
        // Note(Torvid): Replicate cull behaviour here
        if (isFrontFace && _UndercoatCullMode == 1)
            discard;
        if (!isFrontFace && _UndercoatCullMode == 2)
            discard;
        
        float4 colorAndAlpha = _UndercoatAlbedoTexture.Sample(my_Trilinear_Aniso8_Clamp_sampler, TRANSFORM_TEX(input.uv, _UndercoatAlbedoTexture));
        float2 clothingMask = GetClothingMask(input.uv);

#ifdef BASE_LIGHTING_PASS //only do the cutout on the base pass, otherwise we can just test if the depth is the same as the base pass
        if((_UndercoatCutoutEnabled && colorAndAlpha.a < _UndercoatCutoutThreshold) || (clothingMask.y < _ClothingMaskCutoutThreshold))
        {
            discard;
        }
#endif //BASE_LIGHTING_PASS

        //get albedo

        float3 albedo = colorAndAlpha.rgb;
        albedo = ForkColorAdjust(albedo);
        albedo *= _UndercoatAlbedoTint;

        //get emission

#ifdef BASE_LIGHTING_PASS
        float3 emission = _UndercoatEmissionTexture.Sample(sampler_UndercoatEmissionTexture, TRANSFORM_TEX(input.uv, _UndercoatEmissionTexture)).rgb * _UndercoatEmissionTint;
        emission = ForkColorAdjust(emission);
#ifdef _PURPZIE_GRYPHON_AUDIOLINK_ON
        emission += PurpzieGryphonAudiolinkEmission(input.uv, albedo);
#endif
#else
        float3 emission = 0;
#endif

        //get material parameters

        float4 materialParameters = _UndercoatMaterialParametersTexture.Sample(my_Trilinear_Aniso8_Clamp_sampler, TRANSFORM_TEX(input.uv, _UndercoatMaterialParametersTexture));

        float reflectiveness = saturate(lerp(_UndercoatReflectivenessMin, _UndercoatReflectivenessMax, materialParameters.r));
        float roughness = PerceptualRoughnessToRoughness(saturate(lerp(_UndercoatRoughnessMin, _UndercoatRoughnessMax, materialParameters.g)));
        float iridescentThickness = saturate(lerp(_UndercoatIridescentThicknessMin, _UndercoatIridescentThicknessMax, materialParameters.b));
        float ambientOcclusion = saturate(lerp(_UndercoatAmbientOcclusionMin, _UndercoatAmbientOcclusionMax, materialParameters.a));

        //get additional material parameters

        float4 additionalMaterialParameters = _UndercoatAdditionalMaterialParametersTexture.Sample(my_Trilinear_Aniso8_Clamp_sampler, TRANSFORM_TEX(input.uv, _UndercoatAdditionalMaterialParametersTexture));
        float4 coatParameters = _CoatParametersTexture.SampleLevel(my_Trilinear_Aniso8_Clamp_sampler, TRANSFORM_TEX(input.uv, _CoatParametersTexture), 0.0);
    
        float furness = saturate(lerp(_UndercoatFurnessMin, _UndercoatFurnessMax, _UndercoatFurnessReadCoatParametersMask ? coatParameters.a : additionalMaterialParameters.r));
        float selfShadowStrength = saturate(lerp(_UndercoatSelfShadowMaskMin, _UndercoatSelfShadowMaskMax, additionalMaterialParameters.b));
        float ambientTransmissionOcclusion = saturate(lerp(_UndercoatAmbientTransmissionOcclusionMin, _UndercoatAmbientTransmissionOcclusionMax, additionalMaterialParameters.a));

        //get normal and anisotropy maps
        
        float4 normalMap = _UndercoatNormalTexture.Sample(my_Trilinear_Aniso8_Clamp_sampler, TRANSFORM_TEX(input.uv, _UndercoatNormalTexture));
        float4 anisotropyMap = _UndercoatAnisotropyTexture.Sample(my_Trilinear_Aniso8_Clamp_sampler, TRANSFORM_TEX(input.uv, _UndercoatAnisotropyTexture));

        //calculate tangent space

        float3 backfaceCorrectedWorldNormal = isFrontFace ? input.worldNormal : -input.worldNormal;
        float3 worldBitangent = cross(input.worldNormal, input.worldTangent.xyz) * input.worldTangent.w * unity_WorldTransformParams.w;

        LightingSurface surface = GetLightingSurface(backfaceCorrectedWorldNormal,
                                                     input.worldTangent.xyz,
                                                     worldBitangent,
                                                     normalMap,
                                                     _UndercoatNormalStrength,
                                                     anisotropyMap,
                                                     _UndercoatAnisotropyFlattenFurTangents,
                                                     _UndercoatAnisotropyStrength,
                                                     _UndercoatNormalFurInfluence);

        //get self shadowing paraameters

        float cardSpacing = GetCardSpacing(coatParameters.x);
        float2 cardSize = GetCardShape(coatParameters.x) * cardSpacing;
        float coatDensity = coatParameters.w * clothingMask.x * cardSize.x * cardSize.y / (cardSpacing * cardSpacing);

        //float2 selfShadowParams = HairGetSelfShadowTerms(0.0, coatDensity * selfShadowStrength * GetFadeFactor(input.worldPosition), 0.0);
        float2 selfShadowParams = HairGetSelfShadowTerms(0.0, coatDensity * selfShadowStrength * fadeFactor, 0.0);

        //float3 selfShadowNormal = UnpackNormalWithScale(_UndercoatFurRootNormalTexture.Sample(sampler_UndercoatFurRootNormalTexture, TRANSFORM_TEX(input.uv, _UndercoatFurRootNormalTexture)), _UndercoatFurRootNormalStrength);
        float3 selfShadowNormal = UnpackNormalWithScale(_UndercoatFurRootNormalTexture.Sample(my_Trilinear_Aniso8_Clamp_sampler, TRANSFORM_TEX(input.uv, _UndercoatFurRootNormalTexture)), _UndercoatFurRootNormalStrength);
        
        selfShadowNormal = (selfShadowNormal.x * input.worldTangent.xyz)
                         + (selfShadowNormal.y * worldBitangent)
                         + (selfShadowNormal.z * input.worldNormal);
        selfShadowNormal = normalize(selfShadowNormal);

        //evaluate lighting
        float3 lighting = GetFullLightingModel(input.worldPosition,
                                               surface.normal,
                                               surface.anisotropyStrength,
                                               surface.anisotropyTangent,
                                               surface.anisotropyBitangent,
                                               surface.hairTangent,
                                               albedo,
                                               emission,
                                               roughness,
                                               reflectiveness,
                                               iridescentThickness,
                                               ambientOcclusion,
                                               furness,
                                               selfShadowParams,
                                               selfShadowNormal,
                                               ambientTransmissionOcclusion,
                                               _UndercoatFurRootNormalDiffuseInfluence);
    
        return float4(lighting, 1.0);
    }
}
