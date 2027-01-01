// Road surfaces (asphalt, sidewalks, concrete) with CC0 PBR texture sets (ambientCG): albedo,
// normal map, ambient occlusion and roughness, lit by URP's physically based lighting (sun with
// shadows, sky light, reflection probe). Texture coordinates come from the world position (with
// the floating origin), so neighbouring chunks line up and no mesh UVs or tangents are needed:
// the tangent frame is built from the surface normal and the world x axis. With _Walls (bridge
// parapets, decks, piers) vertical faces take the texture on the plane they face (along the
// wall and up) instead of the ground plane.
Shader "PeakRoad/PBRSurface" {
    Properties {
        [MainTexture] _BaseMap ("Albedo", 2D) = "white" {}
        [MainColor] _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        [Normal][NoScaleOffset] _NormalMap ("Normal map (OpenGL)", 2D) = "bump" {}
        _NormalScale ("Normal strength", Float) = 1
        [NoScaleOffset] _MaskMap ("Mask (R occlusion, G roughness)", 2D) = "white" {}
        _Tiling ("Metres per texture tile", Float) = 3
        _SmoothMin ("Smoothness at roughness 1", Range(0, 1)) = 0.05
        _SmoothMax ("Smoothness at roughness 0", Range(0, 1)) = 0.7
        _Macro ("Large-scale brightness variation", Range(0, 1)) = 0.35
        _Walls ("Vertical faces textured upright", Float) = 0
        _GarageClipBox ("Cut inside BOC garage box", Float) = 1
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #include "PeakRoadURP.hlsl"
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap);
        TEXTURE2D(_MaskMap); SAMPLER(sampler_MaskMap);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            float _NormalScale, _Tiling, _SmoothMin, _SmoothMax, _Macro, _Walls, _GarageClipBox;
        CBUFFER_END
        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; };
        ENDHLSL

        Pass {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            struct Varyings {
                float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half3 normalWS : TEXCOORD1;
                half4 color : COLOR; half fog : TEXCOORD2;
            };
            Varyings vert(Attributes v) {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = half4(PR_VertexColor(v.color.rgb), 1);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }
            half4 frag(Varyings i) : SV_Target {
                PR_GarageClip(i.positionWS + _WorldOrigin.xyz, _GarageClipBox);
                half3 n = normalize(i.normalWS);
                float3 wp = i.positionWS + _WorldOrigin.xyz;
                float2 uv = wp.xz / _Tiling;
                half3 t = half3(1, 0, 0) - n * n.x;              // texture u runs along world x
                t = dot(t, t) > 1e-4 ? normalize(t) : half3(0, 0, 1);   // (a wall facing x: any tangent)
                half3 b = cross(t, n);                            // texture v along world z
                UNITY_BRANCH
                if (_Walls > 0.5 && abs(n.y) < 0.7) {             // walls: u along the wall, v up
                    if (abs(n.x) > abs(n.z)) { half s = n.x >= 0 ? 1 : -1; uv = float2(wp.z * s, wp.y) / _Tiling; t = half3(0, 0, s); }
                    else { half s = n.z >= 0 ? 1 : -1; uv = float2(-wp.x * s, wp.y) / _Tiling; t = half3(-s, 0, 0); }
                    b = half3(0, 1, 0);
                }
                half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb;
                // break up the tiling: the same texture about 9x larger and blurred, as a brightness
                // ratio to the texture's average (its last mip level)
                half macro = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, uv * 0.113 + 0.37, 3).g;
                half mean = SAMPLE_TEXTURE2D_LOD(_BaseMap, sampler_BaseMap, float2(0.5, 0.5), 12).g;
                albedo *= lerp(1, macro / max(mean, 0.01), _Macro);
                half4 mask = SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, uv);
                half3 nTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uv), _NormalScale);
                half3 nWS = normalize(t * nTS.x + b * nTS.y + n * nTS.z);

                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.positionCS = i.positionCS;
                inputData.normalWS = nWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                inputData.fogCoord = i.fog;
                inputData.bakedGI = SampleSH(nWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData s = (SurfaceData)0;
                s.albedo = saturate(albedo * _BaseColor.rgb * i.color.rgb);
                s.smoothness = lerp(_SmoothMax, _SmoothMin, mask.g);
                s.normalTS = nTS;
                s.occlusion = mask.r;
                s.alpha = 1;
                half4 c = UniversalFragmentPBR(inputData, s);
                return half4(MixFog(c.rgb, i.fog), 1);
            }
            ENDHLSL
        }

        Pass {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };
            Varyings vert(Attributes v) {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = PR_ShadowPositionCS(o.positionWS, TransformObjectToWorldNormal(v.normalOS));
                return o;
            }
            half4 frag(Varyings i) : SV_Target { PR_GarageClip(i.positionWS + _WorldOrigin.xyz, _GarageClipBox); return 0; }
            ENDHLSL
        }

        Pass {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };
            Varyings vert(Attributes v) {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { PR_GarageClip(i.positionWS + _WorldOrigin.xyz, _GarageClipBox); return 0; }
            ENDHLSL
        }
    }
}
