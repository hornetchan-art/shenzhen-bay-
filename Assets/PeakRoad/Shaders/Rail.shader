// Guardrails and railings (URP, GPU instancing: Rails.cs draws thousands of 4 m sections with
// Graphics.DrawMeshInstanced). Galvanised or painted steel: colour per vertex (sRGB), TEXCOORD0 =
// metalness, smoothness, TEXCOORD1.x = emission (reflectors). The sheet gets a fine zinc spangle
// and some road grime towards the bottom from its position, so the sections do not look cloned.
// Lit with PR_Reflective: the sky and the surroundings in the steel, the sun's highlight, shadows.
Shader "PeakRoad/Rail" {
    Properties {
        _Grime ("Road grime at the bottom", Range(0, 1)) = 0.35
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #include "PeakRoadURP.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half _Grime;
        CBUFFER_END
        struct Attributes {
            float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR;
            float2 surface : TEXCOORD0; float2 extra : TEXCOORD1;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        ENDHLSL

        Pass {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            struct Varyings {
                float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half3 normalWS : TEXCOORD1;
                half4 color : COLOR; half3 surface : TEXCOORD2; float3 local : TEXCOORD3; half fog : TEXCOORD4;
            };
            Varyings vert(Attributes v) {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = half4(PR_VertexColor(v.color.rgb), 1);
                o.surface = half3(v.surface, v.extra.x);
                o.local = float3(p.positionWS.x + p.positionWS.z, v.positionOS.y, 0);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }
            half4 frag(Varyings i) : SV_Target {
                half3 n = normalize(i.normalWS);
                half3 v = GetWorldSpaceNormalizeViewDir(i.positionWS);
                // zinc spangle (a few cm) and grime rising from the road
                half spangle = PR_Hash42(floor(i.positionWS.xz * 14.0 + i.positionWS.y * 9.0)).x;
                half grime = saturate(1.0 - i.local.y / 0.7) * _Grime;
                half metal = i.surface.x, gloss = i.surface.y * (0.85 + 0.3 * spangle) * (1 - grime * 0.6);
                half3 base = i.color.rgb * (0.92 + 0.16 * spangle) * (1 - grime * 0.45);
                half3 c = PR_Reflective(base * (1 - metal), lerp(half3(0.04, 0.04, 0.04), base, metal), saturate(gloss), n, v, i.positionWS, 0.5, false);
                c += i.color.rgb * i.surface.z;                                   // reflectors
                return half4(MixFog(c, i.fog), 1);
            }
            ENDHLSL
        }

        Pass {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            float4 vert(Attributes v) : SV_POSITION {
                UNITY_SETUP_INSTANCE_ID(v);
                return PR_ShadowPositionCS(TransformObjectToWorld(v.positionOS.xyz), TransformObjectToWorldNormal(v.normalOS));
            }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            float4 vert(Attributes v) : SV_POSITION { UNITY_SETUP_INSTANCE_ID(v); return TransformObjectToHClip(v.positionOS.xyz); }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
