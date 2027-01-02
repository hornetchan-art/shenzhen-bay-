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

float4 _WorldOrigin;   // floating origin (PeakRoadGame): render position + this = world metres

// The Bank of China Tower's underground garage (merged maps, CorridorGarage.cs): the baked
// surface is cut away over the entrance ramp trench (u -58..-10, |v| <= 6.5 in the footprint
// frame, above the ramp) and inside the 60 x 60 garage box below the plaza slab, so the
// ramp and the garage interior are open. wp is in true world metres.
void PR_GarageClip(float3 wp, float clipBox = 1.0)
{
    float2 d = wp.xz - float2(12528.7, -13364.2);
    float u = dot(d, float2(0.962, -0.274));
    float v = dot(d, float2(0.274, 0.962));
    if (u >= -58.0 && u <= -10.0 && abs(v) <= 6.5) {
        float t = saturate((u + 58.0) / 48.0);
        float ramp = lerp(-15.7, -21.0, t * t * (3.0 - 2.0 * t));
        if (wp.y > ramp + 0.04) clip(-1);
    } else if (clipBox > 0.5 && abs(u) <= 30.0 && abs(v) <= 30.0 && wp.y < -17.45) clip(-1);
}

// Additional lights (the player headlights at night, lan 2027-01-02
// 车灯解决方案): the custom shaders only took the main light, so the
// beam lit the PBR road but not facades/terrain/foliage. Diffuse loop
// over the per-object additional lights (URP asset limit 2 = the two
// headlight spots, no shadows); zero iterations by day (lights off).
half3 PR_AdditionalDiffuse(float3 positionWS, half3 normalWS)
{
    half3 sum = 0;
#if defined(_ADDITIONAL_LIGHTS)
    uint count = GetAdditionalLightsCount();
    for (uint i = 0; i < count; i++) {
        Light l = GetAdditionalLight(i, positionWS, half4(1, 1, 1, 1));
        half ndl = saturate(dot(normalWS, l.direction));
        sum += l.color * (l.distanceAttenuation * l.shadowAttenuation * ndl);
    }
#endif
    return sum;
}

half3 PR_Lambert(half3 albedo, float3 positionWS, half3 normalWS)
{
    Light light = GetMainLight(TransformWorldToShadowCoord(positionWS));
    half ndl = saturate(dot(normalWS, light.direction));
    half3 direct = light.color * (light.distanceAttenuation * light.shadowAttenuation * ndl);
    return albedo * (direct + PR_AdditionalDiffuse(positionWS, normalWS) + SampleSH(normalWS));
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

// Lighting of the reflective surfaces (glass curtain walls, sea water): the colour behind or under
// the surface (albedo, lit by the sky and the sun), the reflection probe weighted by Schlick's
// Fresnel on f0, and the sun's highlight (URP's mobile GGX, Fresnel on the half vector). The
// reflections never go darker than skyMin times the sky light in that direction (towers that
// reflect each other in the probe would turn black), and with keepUp they stay above the horizon
// (waves tilted towards the camera would mirror the shore and the bridge decks under the probe).
// fresnelMax caps the reflectance at grazing angles (water: the waves shadow and hide each other,
// so a real sea keeps some of its colour towards the horizon).
half3 PR_Reflective(half3 albedo, half3 f0, half smoothness, half3 n, half3 v, float3 positionWS, half skyMin, bool keepUp, half fresnelMax = 1)
{
    half nv = saturate(dot(n, v));
    half3 fresnel = min(f0 + (1 - f0) * pow(1 - nv, 5), fresnelMax);
    half perceptual = 1 - smoothness;
    half3 r = reflect(-v, n);
    if (keepUp) r.y = max(r.y, 0.03);
    half3 env = GlossyEnvironmentReflection(normalize(r), perceptual, 1);
    env = max(env, SampleSH(r) * skyMin);

    Light l = GetMainLight(TransformWorldToShadowCoord(positionWS));
    half nl = saturate(dot(n, l.direction));
    half3 radiance = l.color * (l.distanceAttenuation * l.shadowAttenuation * nl);
    float rough = max(perceptual * perceptual, HALF_MIN_SQRT), rough2 = max(rough * rough, HALF_MIN);
    float3 h = SafeNormalize(float3(l.direction) + float3(v));
    float nh = saturate(dot(float3(n), h));
    half lh = saturate(dot(l.direction, h));
    float d = nh * nh * (rough2 - 1) + 1.00001;
    half spec = min(rough2 / ((d * d) * max(0.1h, lh * lh) * (rough * 4 + 2)), 100);
    half3 fs = f0 + (1 - f0) * pow(1 - lh, 5);

    half3 diffuse = albedo * (SampleSH(n) + radiance + PR_AdditionalDiffuse(positionWS, n));
    return diffuse * (1 - fresnel) + env * fresnel + spec * fs * radiance;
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
