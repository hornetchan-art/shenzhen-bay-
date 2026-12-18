// Ground: texture blended into rock on steep slopes (URP).
// Vertex colour: rgb = tint (darker under canopy), a = rock amount (from slope).
// World-space UVs so chunks tile seamlessly; rock uses a triplanar lookup so steep
// cuttings do not stretch.
Shader "PeakRoad/TerrainBlend" {
    Properties {
        _Ground ("Ground", 2D) = "white" {}
        _Ground2 ("Ground 2", 2D) = "white" {}
        _Rock ("Rock", 2D) = "white" {}
        _Scale ("Metres per tile", Float) = 6
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #include "PeakRoadURP.hlsl"
        TEXTURE2D(_Ground); SAMPLER(sampler_Ground);
        TEXTURE2D(_Ground2); SAMPLER(sampler_Ground2);
        TEXTURE2D(_Rock); SAMPLER(sampler_Rock);
        CBUFFER_START(UnityPerMaterial)
            float _Scale;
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
                o.color = half4(PR_VertexColor(v.color.rgb), v.color.a);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }
            half4 frag(Varyings i) : SV_Target {
                PR_GarageClip(i.positionWS + _WorldOrigin.xyz);
                float3 p = (i.positionWS + _WorldOrigin.xyz) / _Scale;
                // two ground textures at different scales break up visible tiling
                half3 g1 = SAMPLE_TEXTURE2D(_Ground, sampler_Ground, p.xz).rgb;
                half3 g2 = SAMPLE_TEXTURE2D(_Ground2, sampler_Ground2, p.xz * 0.37 + 0.21).rgb;
                half mixG = saturate(SAMPLE_TEXTURE2D(_Ground2, sampler_Ground2, p.xz * 0.05).g * 2.2 - 0.6);
                half3 ground = lerp(g1, g2, mixG);
                half3 nrm = normalize(i.normalWS);
                half3 w = abs(nrm); w /= (w.x + w.y + w.z);
                half3 rock = SAMPLE_TEXTURE2D(_Rock, sampler_Rock, p.zy).rgb * w.x
                           + SAMPLE_TEXTURE2D(_Rock, sampler_Rock, p.xz).rgb * w.y
                           + SAMPLE_TEXTURE2D(_Rock, sampler_Rock, p.xy).rgb * w.z;
                half3 albedo = lerp(ground, rock, i.color.a) * i.color.rgb;
                return half4(MixFog(PR_Lambert(albedo, i.positionWS, nrm), i.fog), 1);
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
            half4 frag(Varyings i) : SV_Target { PR_GarageClip(i.positionWS + _WorldOrigin.xyz); return 0; }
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
            half4 frag(Varyings i) : SV_Target { PR_GarageClip(i.positionWS + _WorldOrigin.xyz); return 0; }
            ENDHLSL
        }
    }
}
