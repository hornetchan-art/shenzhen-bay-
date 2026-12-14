// Shared code of the project's URP shaders: diffuse (Lambert) lighting from the main light with
// its shadows plus ambient light, as the built-in surface shaders did, and the shadow-caster
// position with URP's shadow bias.
#ifndef PEAKROAD_URP_INCLUDED
#define PEAKROAD_URP_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

// vertex colours are authored in sRGB (measured photo colours, tints); lighting runs in linear
half3 PR_VertexColor(half3 c)
{
#if defined(UNITY_COLORSPACE_GAMMA)
    return c;
#else
    return SRGBToLinear(c);
#endif
}

half3 PR_Lambert(half3 albedo, float3 positionWS, half3 normalWS)
{
    Light light = GetMainLight(TransformWorldToShadowCoord(positionWS));
    half ndl = saturate(dot(normalWS, light.direction));
    half3 direct = light.color * (light.distanceAttenuation * light.shadowAttenuation * ndl);
    return albedo * (direct + SampleSH(normalWS));
}

// shadow caster pass: _LightDirection is set by URP for the light being rendered
float3 _LightDirection;
float4 PR_ShadowPositionCS(float3 positionWS, float3 normalWS)
{
    float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, _LightDirection));
    return ApplyShadowClamping(positionCS);
}

// ordered dither threshold in [0, 1) per screen pixel (interleaved gradient noise)
float PR_Dither(float2 pixel)
{
    return frac(52.9829189 * frac(dot(floor(pixel), float2(0.06711056, 0.00583715))));
}

// pseudo-random numbers in [0, 1) from a 2D cell id (Dave Hoskins' hash without sine)
float4 PR_Hash42(float2 p)
{
    float4 p4 = frac(float4(p.xyxy) * float4(0.1031, 0.1030, 0.0973, 0.1099));
    p4 += dot(p4, p4.wzxy + 33.33);
    return frac((p4.xxyz + p4.yzzw) * p4.zywx);
}

// How much of a pixel covers a line pattern: the band [0, a) of every unit period along x,
// box-filtered over the pixel footprint fw (in periods). Exact for any footprint, so thin lines
// fade to their average coverage a in the distance instead of shimmering.
float PR_PulseTrain(float x, float a, float fw)
{
    fw = max(fw, 1e-4);
    float x0 = x - 0.5 * fw, x1 = x + 0.5 * fw;
    float i0 = floor(x0) * a + min(frac(x0), a);
    float i1 = floor(x1) * a + min(frac(x1), a);
    return saturate((i1 - i0) / fw);
}

#endif
