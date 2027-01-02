// Facade texture x vertex colour, diffuse lit, two-sided (URP). Also used for lane markings
// (white texture, colour from the vertices).
Shader "ShenzhenBay/FacadeVertexColor" {
    Properties { _MainTex ("Facade", 2D) = "white" {} }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Off
        HLSLINCLUDE
        #include "Assets/PeakRoad/Shaders/PeakRoadURP.hlsl"
        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        CBUFFER_START(UnityPerMaterial)
            float4 _MainTex_ST;
        CBUFFER_END
        float _PR_Night;
        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; half4 color : COLOR; };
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
                float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2; half4 color : COLOR; half fog : TEXCOORD3;
            };
            Varyings vert(Attributes v) {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = half4(PR_VertexColor(v.color.rgb), 1);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }
            half4 frag(Varyings i) : SV_Target {
                PR_GarageClip(i.positionWS + _WorldOrigin.xyz);
                half3 raw = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb;
                half3 albedo = raw * i.color.rgb;
                half3 c = PR_Lambert(albedo, i.positionWS, normalize(i.normalWS));
                if (_PR_Night > 0.01) {
                    // First-version lit windows (lan 2027-01-01): dark panes
                    // in the facade texture, ~20% of the 18x18 cells warm (was 35%,
                    // bright block inset to 80% of the cell area, plus a
                    // little moonlight fill.
                    float2 g = i.uv * float2(18, 18);
                    float2 cell = floor(g);
                    float2 sub = frac(g);
                    float h = frac(sin(dot(cell, float2(127.1, 311.7))) * 43758.5453);
                    half lum = dot(raw, half3(0.299, 0.587, 0.114));
                    half pane80 = step(0.05, sub.x) * step(sub.x, 0.95)
                                * step(0.055, sub.y) * step(sub.y, 0.945);
                    half win = step(lum, 0.16) * step(raw.b, raw.r + 0.12) * step(h, 0.20) * pane80;
                    c += albedo * half3(0.05, 0.06, 0.09) * _PR_Night;   // a little moonlight
                    c += half3(1.0, 0.72, 0.42) * win * (0.55 + 0.65 * frac(h * 13.0)) * _PR_Night;
                }
                return half4(MixFog(c, i.fog), 1);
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
